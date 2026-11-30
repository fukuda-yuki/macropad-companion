namespace MacropadCompanion.Core.Status;

/// <summary>
/// What the pad key answers: allow once, deny, or allow and do not ask again in this session (D-044).
/// A rule that outlives the session is never sent.
/// </summary>
public enum ApproveDecision { AllowOnce, Deny, AllowSession }

/// <summary>The approve action of the settings: { "type": "approve", "decision": "allowOnce" | "allowSession" | "deny", "confirm": true }.</summary>
public sealed record ApproveAction(ApproveDecision Decision, bool Confirm);

/// <summary>A permission whose hook request is still open, so the pad can answer it.</summary>
public sealed record PendingPermission(long Id, string App, string SessionId, string Name, string? ToolName, string? Preview, long ReceivedMs)
{
    /// <summary>What "do not ask again in this session" would send, or null when Claude offered nothing the pad may send.</summary>
    public SessionGrant? Grant { get; init; }
}

/// <summary>What a press of the approve or deny key leads to.</summary>
public abstract record ApproveResult(string Text);

/// <summary>Show the question; the next press within the time answers it.</summary>
public sealed record ApproveConfirm(string Text, PendingPermission Permission) : ApproveResult(Text);

/// <summary>Send this answer to the waiting hook request.</summary>
public sealed record ApproveAnswer(string Text, PendingPermission Permission, ApproveDecision Decision) : ApproveResult(Text);

/// <summary>Nothing to answer; only show the text.</summary>
public sealed record ApproveNothing(string Text) : ApproveResult(Text);

/// <summary>Cannot be answered from the pad: show the text and bring the app to the front.</summary>
public sealed record ApproveOnScreen(string Text, string App) : ApproveResult(Text);

/// <summary>
/// The rules of the approve key (requirement 05, chapter 4; D-011, D-044): the first press shows what would be allowed,
/// a second press within 3 seconds answers the oldest open permission. A short second press allows once; a held
/// second press allows for the session, when Claude offered that. Plans and questions are never
/// answered from the pad. Times come from outside. Use it from one thread.
/// </summary>
public sealed class Approvals
{
    public const long ConfirmMs = 3000;
    readonly List<PendingPermission> pending = [];
    long nextId = 1;
    (ApproveDecision Decision, long Id, long UntilMs)? confirming;

    public IReadOnlyList<PendingPermission> Pending => pending;

    /// <summary>A PermissionRequest arrived and its request waits for an answer. Returns its id.</summary>
    public PendingPermission Add(HookEvent e, string name, long nowMs)
    {
        var p = new PendingPermission(nextId++, e.App, e.SessionId, name, e.ToolName, e.Preview, nowMs) { Grant = e.Grant };
        pending.Add(p);
        return p;
    }

    /// <summary>
    /// Another event of the session arrived: the owner answered on the screen, or Claude went on.
    /// Returns the permissions that can no longer be answered, so their requests are closed without an answer.
    /// </summary>
    public IReadOnlyList<PendingPermission> OnSessionEvent(string app, string sessionId, string eventName)
    {
        if (eventName == "PermissionRequest") return [];
        // The late Notification for the same question does not mean it was answered.
        if (eventName == "Notification") return [];
        var gone = pending.Where(p => p.App == app && p.SessionId == sessionId).ToList();
        foreach (PendingPermission p in gone) Remove(p.Id);
        return gone;
    }

    /// <summary>The request closed or timed out: it can no longer be answered.</summary>
    public void Remove(long id)
    {
        pending.RemoveAll(p => p.Id == id);
        if (confirming?.Id == id) confirming = null;
    }

    /// <param name="screenOnly">The oldest session that waits for something the pad does not answer (a plan, a question,
    /// a permission whose request is gone, a Copilot permission), or null.</param>
    public ApproveResult Press(ApproveAction action, long nowMs, SessionView? screenOnly)
    {
        PendingPermission? first = pending.OrderBy(p => p.ReceivedMs).FirstOrDefault();
        if (first is null)
        {
            confirming = null;
            if (screenOnly is not null)
            {
                string what = screenOnly.App == "Claude" ? "画面で答えてください" : $"{screenOnly.App} は画面で答えてください";
                return new ApproveOnScreen($"パッドからは答えられません。{what}", screenOnly.App);
            }
            return new ApproveNothing("許可待ちはありません");
        }

        // The second press answers with its own way of pressing: short = once, held = for the session.
        // An allow never confirms a deny, and a deny never confirms an allow.
        bool second = confirming is { } c && IsAllow(c.Decision) == IsAllow(action.Decision) && nowMs <= c.UntilMs;
        if (action.Confirm && !second)
        {
            confirming = (action.Decision, first.Id, nowMs + ConfirmMs);
            return new ApproveConfirm(Question(first, Effective(first, action.Decision)), first);
        }

        // The second press: answer the permission that was shown, if it is still open.
        PendingPermission? target = action.Confirm ? pending.FirstOrDefault(p => p.Id == confirming!.Value.Id) : first;
        confirming = null;
        if (target is null) return new ApproveNothing("もう答えてあります");
        Remove(target.Id);
        ApproveDecision decision = Effective(target, action.Decision);
        string done = decision switch
        {
            ApproveDecision.AllowOnce => "許可しました",
            ApproveDecision.AllowSession => "許可しました。このセッションでは、同じ操作をもう聞きません",
            _ => "拒否しました",
        };
        return new ApproveAnswer($"{target.App}（{target.Name}）: {done}", target, decision);
    }

    /// <summary>
    /// Deny the oldest open permission at once, for the stop key (D-044). With an app name, only a permission of that app.
    /// Null when there is none.
    /// </summary>
    public ApproveAnswer? DenyOldest(string? app)
    {
        PendingPermission? target = pending
            .Where(p => app is null || p.App.Equals(app, StringComparison.OrdinalIgnoreCase))
            .OrderBy(p => p.ReceivedMs).FirstOrDefault();
        if (target is null) return null;
        Remove(target.Id);
        return new ApproveAnswer($"{target.App}（{target.Name}）: 拒否しました", target, ApproveDecision.Deny);
    }

    static bool IsAllow(ApproveDecision d) => d != ApproveDecision.Deny;

    /// <summary>"For the session" becomes "once" when Claude offered nothing for the session. No notice is shown for that (D-045).</summary>
    static ApproveDecision Effective(PendingPermission p, ApproveDecision d) =>
        d == ApproveDecision.AllowSession && p.Grant is null ? ApproveDecision.AllowOnce : d;

    string Question(PendingPermission p, ApproveDecision d)
    {
        string what = p.Preview is null ? p.ToolName ?? "ツール" : $"{p.ToolName} {p.Preview}";
        string verb = d switch
        {
            ApproveDecision.AllowOnce => " 1 回だけ許可しますか。もう一度押すと許可します。長押しすると、このセッションではもう聞きません",
            ApproveDecision.AllowSession => $"許可して、このセッションではもう聞かないようにしますか（{p.Grant!.Summary}）。もう一度長押しすると決まります。短く押すと 1 回だけ許可します",
            _ => "拒否しますか。もう一度押すと拒否します",
        };
        if (d == ApproveDecision.AllowOnce && p.Grant is null)
            verb = " 1 回だけ許可しますか。もう一度押すと許可します";
        int others = pending.Count - 1;
        return $"{p.App}（{p.Name}）: {what} を{verb}" + (others > 0 ? $"（ほかに {others} 件）" : "");
    }

    /// <summary>
    /// The body of the answer to the hook (research 05, chapter 1.5). A deny tells Claude why, and does not stop it.
    /// "For the session" adds the session rules that were made from Claude's own suggestions (D-044).
    /// </summary>
    public static string ResponseJson(ApproveDecision d, SessionGrant? grant = null) => d switch
    {
        ApproveDecision.AllowSession when grant is not null =>
            """{"hookSpecificOutput":{"hookEventName":"PermissionRequest","decision":{"behavior":"allow","updatedPermissions":""" + grant.Json + "}}}",
        ApproveDecision.Deny =>
            """{"hookSpecificOutput":{"hookEventName":"PermissionRequest","decision":{"behavior":"deny","message":"パッドで拒否しました"}}}""",
        _ => """{"hookSpecificOutput":{"hookEventName":"PermissionRequest","decision":{"behavior":"allow"}}}""",
    };
}
