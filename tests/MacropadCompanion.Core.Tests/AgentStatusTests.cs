using MacropadCompanion.Core.Status;

namespace MacropadCompanion.Core.Tests;

[TestClass]
public sealed class AgentStatusTests
{
    const string Cwd = @"C:\work\macropad-companion";

    static HookEvent E(string name, string session = "s1", string? tool = null, string? notification = null, string? error = null, string? title = null) =>
        new("Claude", name, session, Cwd, title, tool, notification, error);

    [TestMethod]
    public void APromptThinksAndAPermissionWaitsAndNotifies()
    {
        var status = new AgentStatus();
        Assert.IsNull(status.OnEvent(E("UserPromptSubmit"), 0));
        Assert.AreEqual(AgentState.Thinking, status.Top);

        StatusNotice? n = status.OnEvent(E("PermissionRequest", tool: "Bash"), 1000);
        Assert.AreEqual(AgentState.NeedsPermission, status.Top);
        Assert.AreEqual("Claude（macropad-companion）が許可を待っています: Bash", n!.Text);

        // The late Notification for the same question changes nothing and is not notified again.
        Assert.IsNull(status.OnEvent(E("Notification", notification: "permission_prompt"), 7000));
        Assert.AreEqual("Bash", status.Sessions[0].Detail);

        // The tool ran: the owner answered on the screen.
        Assert.IsNull(status.OnEvent(E("PostToolUse", tool: "Bash"), 8000));
        Assert.AreEqual(AgentState.Thinking, status.Top);
    }

    [TestMethod]
    public void QuestionsAndFormsWaitForInput()
    {
        var status = new AgentStatus();
        Assert.AreEqual("Claude（macropad-companion）が質問しています", status.OnEvent(E("PreToolUse", tool: "AskUserQuestion"), 0)!.Text);
        Assert.AreEqual(AgentState.NeedsInput, status.Top);
        status.OnEvent(E("Notification", "s2", notification: "elicitation_dialog"), 0);
        Assert.AreEqual(AgentState.NeedsInput, status.Sessions.Single(s => s.SessionId == "s2").State);
        status.OnEvent(E("PreToolUse", "s3", tool: "ExitPlanMode"), 0);
        Assert.AreEqual(AgentState.NeedsPermission, status.Top);
        Assert.AreEqual("計画の承認", status.Sessions[0].Detail);
    }

    [TestMethod]
    public void DoneIsNotifiedOnlyAfterALongAnswer()
    {
        var status = new AgentStatus();
        status.OnEvent(E("UserPromptSubmit"), 0);
        Assert.IsNull(status.OnEvent(E("Stop"), 5_000)); // short: no notice
        Assert.AreEqual(AgentState.Done, status.Top);

        status.OnEvent(E("UserPromptSubmit"), 100_000);
        status.OnEvent(E("PreToolUse", tool: "Read"), 110_000);
        StatusNotice? n = status.OnEvent(E("Stop"), 130_000);
        Assert.AreEqual("Claude（macropad-companion）が終わりました", n!.Text);
    }

    [TestMethod]
    public void ErrorsSayWhy()
    {
        var status = new AgentStatus();
        status.OnEvent(E("UserPromptSubmit"), 0);
        StatusNotice? n = status.OnEvent(E("StopFailure", error: "rate_limit"), 1000);
        Assert.AreEqual("Claude（macropad-companion）が止まりました: 使用量の上限", n!.Text);
        Assert.AreEqual(AgentState.Error, status.Top);
    }

    [TestMethod]
    public void TheSameStateIsNotNotifiedTwiceInAMinute()
    {
        var status = new AgentStatus();
        Assert.IsNotNull(status.OnEvent(E("PermissionRequest", tool: "Bash"), 0));
        status.OnEvent(E("PostToolUse"), 1000);
        Assert.IsNull(status.OnEvent(E("PermissionRequest", tool: "Edit"), 2000));
        status.OnEvent(E("PostToolUse"), 3000);
        Assert.IsNotNull(status.OnEvent(E("PermissionRequest", tool: "Edit"), 70_000));
    }

    [TestMethod]
    public void TheMostUrgentStateWinsAndTheSummaryCounts()
    {
        var status = new AgentStatus();
        status.OnEvent(E("UserPromptSubmit", "a"), 0);
        status.OnEvent(E("UserPromptSubmit", "b"), 0);
        status.OnEvent(E("StopFailure", "c", error: "server_error"), 0);
        Assert.AreEqual(AgentState.Error, status.Top);
        status.OnEvent(E("PermissionRequest", "a", tool: "Bash"), 0);
        Assert.AreEqual(AgentState.NeedsPermission, status.Top);
        Assert.AreEqual("許可待ち 1・エラー 1・考え中 1", status.Summary);
        Assert.AreEqual("a", status.Sessions[0].SessionId); // the most urgent first
    }

    [TestMethod]
    public void SeeingTheAppClearsDoneAndErrorOfThatAppOnly()
    {
        var status = new AgentStatus();
        status.OnEvent(E("Stop", "a"), 0);
        status.OnEvent(new HookEvent("Copilot", "Stop", "x"), 0);
        status.OnEvent(E("PermissionRequest", "b", tool: "Bash"), 0);
        Assert.IsTrue(status.OnAppSeen("Claude", 10));
        Assert.AreEqual(AgentState.Idle, status.Sessions.Single(s => s.SessionId == "a").State);
        Assert.AreEqual(AgentState.NeedsPermission, status.Sessions.Single(s => s.SessionId == "b").State);
        Assert.AreEqual(AgentState.Done, status.Sessions.Single(s => s.SessionId == "x").State);
    }

    [TestMethod]
    public void IdlePromptEndsAnAnswerStoppedOnTheScreen()
    {
        var status = new AgentStatus();
        status.OnEvent(E("UserPromptSubmit"), 0);
        status.OnEvent(E("Notification", notification: "idle_prompt"), 60_000);
        Assert.AreEqual(AgentState.Idle, status.Top);

        status.OnEvent(E("Stop"), 70_000);
        status.OnEvent(E("Notification", notification: "idle_prompt"), 130_000);
        Assert.AreEqual(AgentState.Done, status.Top); // idle_prompt does not hide a done
    }

    [TestMethod]
    public void ThinkingWithoutEventsForAnHourGoesIdle()
    {
        var status = new AgentStatus();
        status.OnEvent(E("UserPromptSubmit"), 0);
        Assert.IsFalse(status.Tick(AgentStatus.StaleThinkingMs - 1));
        Assert.IsTrue(status.Tick(AgentStatus.StaleThinkingMs));
        Assert.AreEqual(AgentState.Idle, status.Top);
    }

    [TestMethod]
    public void SessionEndRemovesTheSession()
    {
        var status = new AgentStatus();
        status.OnEvent(E("PermissionRequest", tool: "Bash"), 0);
        status.OnEvent(E("SessionEnd"), 1);
        Assert.IsEmpty(status.Sessions);
        Assert.AreEqual(AgentState.Idle, status.Top);
        Assert.AreEqual("待機", status.Summary);
    }

    [TestMethod]
    public void TheNameIsTheTitleOrTheLastFolder()
    {
        var status = new AgentStatus();
        status.OnEvent(E("UserPromptSubmit", "a"), 0);
        status.OnEvent(E("UserPromptSubmit", "b", title: "レビュー"), 0);
        status.OnEvent(new HookEvent("Claude", "UserPromptSubmit", "c", "/home/me/app/"), 0);
        status.OnEvent(new HookEvent("Claude", "UserPromptSubmit", "d"), 0);
        string NameOf(string id) => status.Sessions.Single(s => s.SessionId == id).Name;
        Assert.AreEqual("macropad-companion", NameOf("a"));
        Assert.AreEqual("レビュー", NameOf("b"));
        Assert.AreEqual("app", NameOf("c"));
        Assert.AreEqual("名前なし", NameOf("d"));
    }

    [TestMethod]
    public void AnsweringFromThePadGoesBackToThinking()
    {
        var status = new AgentStatus();
        status.OnEvent(E("PermissionRequest", tool: "Bash"), 0);
        status.OnAnswered("Claude", "s1", 10);
        Assert.AreEqual(AgentState.Thinking, status.Top);
    }
}
