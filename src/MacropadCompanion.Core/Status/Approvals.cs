namespace MacropadCompanion.Core.Status;

/// <summary>What the pad key answers: allow once, or deny. "Always allow" is never sent (D-011).</summary>
public enum ApproveDecision { AllowOnce, Deny }

/// <summary>The approve action of the settings: { "type": "approve", "decision": "allowOnce" | "deny", "confirm": true }.</summary>
public sealed record ApproveAction(ApproveDecision Decision, bool Confirm);

/// <summary>A permission whose hook request is still open, so the pad can answer it.</summary>
public sealed record PendingPermission(long Id, string App, string SessionId, string Name, string? ToolName, string? Preview, long ReceivedMs);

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
/// The rules of the approve key (requirement 05, chapter 4; D-011): the first press shows what would be allowed,
/// a second press within 3 seconds answers the oldest open permission, once. Plans and questions are never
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
        var p = new PendingPermission(nextId++, e.App, e.SessionId, name, e.ToolName, e.Preview, nowMs);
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

        bool second = confirming is { } c && c.Decision == action.Decision && nowMs <= c.UntilMs;
        if (action.Confirm && !second)
        {
            confirming = (action.Decision, first.Id, nowMs + ConfirmMs);
            return new ApproveConfirm(Question(first, action.Decision), first);
        }

        // The second press: answer the permission that was shown, if it is still open.
        PendingPermission? target = action.Confirm ? pending.FirstOrDefault(p => p.Id == confirming!.Value.Id) : first;
        confirming = null;
        if (target is null) return new ApproveNothing("もう答えてあります");
        Remove(target.Id);
        string done = action.Decision == ApproveDecision.AllowOnce ? "許可しました" : "拒否しました";
        return new ApproveAnswer($"{target.App}（{target.Name}）: {done}", target, action.Decision);
    }

    string Question(PendingPermission p, ApproveDecision d)
    {
        string what = p.Preview is null ? p.ToolName ?? "ツール" : $"{p.ToolName} {p.Preview}";
        string verb = d == ApproveDecision.AllowOnce ? " 1 回だけ許可しますか。もう一度押すと許可します" : "拒否しますか。もう一度押すと拒否します";
        int others = pending.Count - 1;
        return $"{p.App}（{p.Name}）: {what} を{verb}" + (others > 0 ? $"（ほかに {others} 件）" : "");
    }

    /// <summary>The body of the answer to the hook (research 05, chapter 1.5). A deny tells Claude why, and does not stop it.</summary>
    public static string ResponseJson(ApproveDecision d) => d == ApproveDecision.AllowOnce
        ? """{"hookSpecificOutput":{"hookEventName":"PermissionRequest","decision":{"behavior":"allow"}}}"""
        : """{"hookSpecificOutput":{"hookEventName":"PermissionRequest","decision":{"behavior":"deny","message":"パッドで拒否しました"}}}""";
}
