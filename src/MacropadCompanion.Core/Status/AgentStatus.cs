namespace MacropadCompanion.Core.Status;

/// <summary>The state of one session (requirement 05, chapter 2.1). Higher numbers are more urgent.</summary>
public enum AgentState { Idle = 0, Thinking = 1, Done = 2, Error = 3, NeedsInput = 4, NeedsPermission = 5 }

public static class AgentStateText
{
    public static string ToJapanese(this AgentState s) => s switch
    {
        AgentState.Idle => "待機",
        AgentState.Thinking => "考え中",
        AgentState.Done => "完了",
        AgentState.Error => "エラー",
        AgentState.NeedsInput => "入力待ち",
        AgentState.NeedsPermission => "許可待ち",
        _ => s.ToString(),
    };
}

/// <summary>
/// The parts of one hook event that the app uses (design 01, chapter 6). Prompts, file contents and
/// answers are never kept: <see cref="HookEvent"/> holds only names.
/// </summary>
public sealed record HookEvent(
    string App,
    string EventName,
    string SessionId,
    string? Cwd = null,
    string? SessionTitle = null,
    string? ToolName = null,
    string? NotificationType = null,
    string? ErrorKind = null)
{
    /// <summary>The start of the command or file of a permission, for the approval overlay only (requirement 05, chapter 1).</summary>
    public string? Preview { get; init; }

    /// <summary>What "do not ask again in this session" would send for a permission, or null (D-044). Never logged.</summary>
    public SessionGrant? Grant { get; init; }
}

/// <summary>One session as the tray menu shows it.</summary>
public sealed record SessionView(string App, string SessionId, string Name, AgentState State, string? Detail, long SinceMs);

/// <summary>A notification to show: the session, and the text (requirement 05, chapter 3.4).</summary>
public sealed record StatusNotice(SessionView Session, string Text);

/// <summary>
/// Decides the state of each session from hook events, and the most urgent state of all
/// (requirement 05, chapter 2; research 05, chapter 1.4). Times come from outside. Use it from one thread.
/// </summary>
public sealed class AgentStatus
{
    /// <summary>Thinking with no event this long goes back to idle (the app may have closed).</summary>
    public const long StaleThinkingMs = 60 * 60 * 1000;
    /// <summary>Done is notified only after thinking at least this long.</summary>
    public const long ShortAnswerMs = 20 * 1000;
    /// <summary>The same state of the same session is not notified twice within this time.</summary>
    public const long RepeatNoticeMs = 60 * 1000;

    sealed class Session
    {
        public required string App;
        public required string Id;
        public string? Cwd;
        public string? Title;
        public AgentState State;
        public string? Detail;
        public long SinceMs;
        public long LastEventMs;
        public long? ThinkingSinceMs;
        public readonly Dictionary<AgentState, long> Notified = [];
    }

    readonly Dictionary<(string App, string Id), Session> sessions = [];

    public IReadOnlyList<SessionView> Sessions =>
        [.. sessions.Values.OrderByDescending(s => s.State).ThenBy(s => s.SinceMs).Select(View)];

    /// <summary>The most urgent state of all sessions (requirement 05, chapter 2.4).</summary>
    public AgentState Top => sessions.Count == 0 ? AgentState.Idle : sessions.Values.Max(s => s.State);

    /// <summary>For the tooltip: "許可待ち 1・考え中 2", or "待機" when nothing goes on.</summary>
    public string Summary
    {
        get
        {
            var parts = sessions.Values.Where(s => s.State != AgentState.Idle)
                .GroupBy(s => s.State).OrderByDescending(g => g.Key)
                .Select(g => $"{g.Key.ToJapanese()} {g.Count()}").ToList();
            return parts.Count == 0 ? "待機" : string.Join("・", parts);
        }
    }

    /// <summary>
    /// Take one hook event. Returns a notice when the session newly needs the owner, finished, or stopped;
    /// the caller drops it when that app is in front.
    /// </summary>
    public StatusNotice? OnEvent(HookEvent e, long nowMs)
    {
        var key = (e.App, e.SessionId);
        if (e.EventName == "SessionEnd")
        {
            sessions.Remove(key);
            return null;
        }
        if (!sessions.TryGetValue(key, out Session? s))
        {
            s = new Session { App = e.App, Id = e.SessionId, SinceMs = nowMs };
            sessions[key] = s;
        }
        s.LastEventMs = nowMs;
        if (!string.IsNullOrWhiteSpace(e.Cwd)) s.Cwd = e.Cwd;
        if (!string.IsNullOrWhiteSpace(e.SessionTitle)) s.Title = e.SessionTitle;

        (AgentState State, string? Detail)? next = Decide(e, s.State);
        if (next is not { } n) return null;
        AgentState before = s.State;
        if (n.State == before && n.Detail == s.Detail) return null;

        long? thoughtMs = s.ThinkingSinceMs is long t ? nowMs - t : null;
        s.State = n.State;
        s.Detail = n.Detail;
        if (n.State != before) s.SinceMs = nowMs;
        if (n.State == AgentState.Thinking) s.ThinkingSinceMs ??= nowMs;
        else if (n.State is AgentState.Done or AgentState.Error or AgentState.Idle) s.ThinkingSinceMs = null;

        if (n.State == before) return null;
        return NoticeFor(s, before, thoughtMs, nowMs);
    }

    /// <summary>
    /// The app was in front for a while (2 seconds, provisional): the owner has seen it, so its done and
    /// error sessions go back to idle. Which session in the app is open cannot be known (requirement 05, chapter 2.2).
    /// </summary>
    public bool OnAppSeen(string app, long nowMs)
    {
        bool changed = false;
        foreach (Session s in sessions.Values.Where(s => s.App == app && s.State is AgentState.Done or AgentState.Error))
        {
            s.State = AgentState.Idle;
            s.Detail = null;
            s.SinceMs = nowMs;
            changed = true;
        }
        return changed;
    }

    /// <summary>The owner answered a permission from the pad: the session goes on thinking.</summary>
    public void OnAnswered(string app, string sessionId, long nowMs)
    {
        if (!sessions.TryGetValue((app, sessionId), out Session? s) || s.State != AgentState.NeedsPermission) return;
        s.State = AgentState.Thinking;
        s.Detail = null;
        s.SinceMs = nowMs;
    }

    /// <summary>Thinking with no events for an hour goes back to idle. Returns true when something changed.</summary>
    public bool Tick(long nowMs)
    {
        bool changed = false;
        foreach (Session s in sessions.Values.Where(s => s.State == AgentState.Thinking && nowMs - s.LastEventMs >= StaleThinkingMs))
        {
            s.State = AgentState.Idle;
            s.ThinkingSinceMs = null;
            s.SinceMs = nowMs;
            changed = true;
        }
        return changed;
    }

    /// <summary>The table of research 05, chapter 1.4, with the rules of requirement 05, chapter 2.2. Null: no change.</summary>
    static (AgentState, string?)? Decide(HookEvent e, AgentState current)
    {
        switch (e.EventName)
        {
            case "UserPromptSubmit":
            case "PostToolUse":
            case "PostToolUseFailure":
            case "SubagentStart":
            case "SubagentStop":
                return (AgentState.Thinking, null);
            case "PreToolUse":
                return e.ToolName switch
                {
                    "AskUserQuestion" => (AgentState.NeedsInput, null),
                    "ExitPlanMode" => (AgentState.NeedsPermission, "計画の承認"),
                    _ => (AgentState.Thinking, null),
                };
            case "PermissionRequest":
                return e.ToolName == "AskUserQuestion" ? (AgentState.NeedsInput, null) : (AgentState.NeedsPermission, e.ToolName);
            case "Notification":
                return e.NotificationType switch
                {
                    // Comes about 6 seconds after the question; keep the tool name from PermissionRequest if there was one.
                    "permission_prompt" => current == AgentState.NeedsPermission ? null : (AgentState.NeedsPermission, null),
                    "elicitation_dialog" or "elicitation_url_dialog" => (AgentState.NeedsInput, null),
                    // About 60 seconds after an answer ended with nothing typed: an answer stopped with the screen button ends here.
                    "idle_prompt" => current == AgentState.Thinking ? (AgentState.Idle, null) : null,
                    _ => null,
                };
            case "Stop":
                return (AgentState.Done, null);
            case "StopFailure":
                return (AgentState.Error, ErrorText(e.ErrorKind));
            default:
                return null;
        }
    }

    static string ErrorText(string? kind) => kind switch
    {
        "rate_limit" => "使用量の上限",
        "server_error" => "サーバーの誤り",
        "authentication_failed" => "サインインの失敗",
        null or "" => "原因はわかりません",
        _ => kind,
    };

    StatusNotice? NoticeFor(Session s, AgentState before, long? thoughtMs, long nowMs)
    {
        if (s.State is AgentState.Idle or AgentState.Thinking) return null;
        if (s.State == AgentState.Done && (thoughtMs is null || thoughtMs < ShortAnswerMs)) return null;
        if (s.Notified.TryGetValue(s.State, out long last) && nowMs - last < RepeatNoticeMs) return null;
        s.Notified[s.State] = nowMs;
        SessionView v = View(s);
        string who = $"{s.App}（{v.Name}）";
        string text = s.State switch
        {
            AgentState.NeedsPermission => s.Detail is null ? $"{who}が許可を待っています" : $"{who}が許可を待っています: {s.Detail}",
            AgentState.NeedsInput => $"{who}が質問しています",
            AgentState.Done => $"{who}が終わりました",
            AgentState.Error => $"{who}が止まりました: {s.Detail}",
            _ => who,
        };
        return new StatusNotice(v, text);
    }

    static SessionView View(Session s) => new(s.App, s.Id, NameOf(s), s.State, s.Detail, s.SinceMs);

    /// <summary>The name the owner gave, else the last folder of the working folder (research 05, chapter 5).</summary>
    static string NameOf(Session s)
    {
        if (!string.IsNullOrWhiteSpace(s.Title)) return s.Title!;
        if (string.IsNullOrWhiteSpace(s.Cwd)) return "名前なし";
        string trimmed = s.Cwd!.TrimEnd('\\', '/');
        int cut = trimmed.LastIndexOfAny(['\\', '/']);
        return cut < 0 ? trimmed : trimmed[(cut + 1)..];
    }
}
