using MacropadCompanion.Core.Input;
using MacropadCompanion.Core.Config;
using MacropadCompanion.Core.Status;

namespace MacropadCompanion.Core.Tests;

[TestClass]
public sealed class ApprovalsTests
{
    static readonly ApproveAction Allow = new(ApproveDecision.AllowOnce, Confirm: true);
    static readonly ApproveAction Deny = new(ApproveDecision.Deny, Confirm: true);

    static PendingPermission Add(Approvals a, string session, long at, string tool = "Bash", string? preview = "npm test") =>
        a.Add(new HookEvent("Claude", "PermissionRequest", session, ToolName: tool) { Preview = preview }, "app", at);

    [TestMethod]
    public void TheFirstPressAsksAndTheSecondAllowsOnce()
    {
        var a = new Approvals();
        PendingPermission p = Add(a, "s1", 0);
        var ask = (ApproveConfirm)a.Press(Allow, 1000, null);
        Assert.AreEqual("Claude（app）: Bash npm test を 1 回だけ許可しますか。もう一度押すと許可します", ask.Text);
        var answer = (ApproveAnswer)a.Press(Allow, 2000, null);
        Assert.AreEqual(p, answer.Permission);
        Assert.AreEqual(ApproveDecision.AllowOnce, answer.Decision);
        Assert.AreEqual("Claude（app）: 許可しました", answer.Text);
        Assert.IsEmpty(a.Pending);
    }

    [TestMethod]
    public void ASecondPressAfterThreeSecondsAsksAgain()
    {
        var a = new Approvals();
        Add(a, "s1", 0);
        Assert.IsInstanceOfType<ApproveConfirm>(a.Press(Allow, 0, null));
        Assert.IsInstanceOfType<ApproveConfirm>(a.Press(Allow, Approvals.ConfirmMs + 1, null));
        Assert.HasCount(1, a.Pending);
    }

    [TestMethod]
    public void AllowThenDenyDoesNotAnswer()
    {
        var a = new Approvals();
        Add(a, "s1", 0);
        a.Press(Allow, 0, null);
        Assert.IsInstanceOfType<ApproveConfirm>(a.Press(Deny, 100, null));
        var answer = (ApproveAnswer)a.Press(Deny, 200, null);
        Assert.AreEqual(ApproveDecision.Deny, answer.Decision);
    }

    [TestMethod]
    public void TheOldestFirstAndTheRestAreCounted()
    {
        var a = new Approvals();
        Add(a, "s2", 50, preview: "second");
        Add(a, "s1", 10, preview: "first");
        var ask = (ApproveConfirm)a.Press(Allow, 100, null);
        StringAssert.Contains(ask.Text, "first");
        StringAssert.EndsWith(ask.Text, "（ほかに 1 件）");
    }

    [TestMethod]
    public void AnAnswerOnTheScreenWinsOverTheSecondPress()
    {
        var a = new Approvals();
        Add(a, "s1", 0);
        a.Press(Allow, 0, null);
        IReadOnlyList<PendingPermission> gone = a.OnSessionEvent("Claude", "s1", "PostToolUse");
        Assert.HasCount(1, gone);
        Assert.AreEqual("許可待ちはありません", a.Press(Allow, 100, null).Text);
    }

    [TestMethod]
    public void AnotherPermissionArrivingBetweenPressesIsNotAnsweredBlindly()
    {
        var a = new Approvals();
        PendingPermission first = Add(a, "s1", 0);
        a.Press(Allow, 0, null);
        a.Remove(first.Id); // its request timed out
        Add(a, "s2", 500);
        var r = a.Press(Allow, 1000, null);
        Assert.IsInstanceOfType<ApproveConfirm>(r); // the new one is shown first, not answered
    }

    [TestMethod]
    public void TheLateNotificationDoesNotCloseThePermission()
    {
        var a = new Approvals();
        Add(a, "s1", 0);
        Assert.IsEmpty(a.OnSessionEvent("Claude", "s1", "Notification"));
        Assert.HasCount(1, a.Pending);
    }

    [TestMethod]
    public void PlansAndQuestionsGoToTheScreen()
    {
        var a = new Approvals();
        var waiting = new SessionView("Claude", "s1", "app", AgentState.NeedsInput, null, 0);
        var r = (ApproveOnScreen)a.Press(Allow, 0, waiting);
        Assert.AreEqual("Claude", r.App);
        Assert.AreEqual("パッドからは答えられません。画面で答えてください", r.Text);
        var copilot = (ApproveOnScreen)a.Press(Allow, 0, waiting with { App = "Copilot" });
        StringAssert.Contains(copilot.Text, "Copilot は画面で");
    }

    [TestMethod]
    public void WithoutConfirmOnePressAnswers()
    {
        var a = new Approvals();
        Add(a, "s1", 0);
        Assert.IsInstanceOfType<ApproveAnswer>(a.Press(Allow with { Confirm = false }, 0, null));
    }

    static readonly ApproveAction Session = new(ApproveDecision.AllowSession, Confirm: true);
    static readonly SessionGrant Grant = new("""[{"type":"addRules","rules":[{"toolName":"Bash","ruleContent":"npm test:*"}],"behavior":"allow","destination":"session"}]""", "Bash(npm test:*)", "addRules");

    static PendingPermission AddWithGrant(Approvals a, string session, long at) =>
        a.Add(new HookEvent("Claude", "PermissionRequest", session, ToolName: "Bash") { Preview = "npm test", Grant = Grant }, "app", at);

    [TestMethod]
    public void AHeldSecondPressAllowsForTheSession()
    {
        var a = new Approvals();
        AddWithGrant(a, "s1", 0);
        var ask = (ApproveConfirm)a.Press(Allow, 0, null);
        StringAssert.Contains(ask.Text, "長押しすると、このセッションではもう聞きません");
        var answer = (ApproveAnswer)a.Press(Session, 1000, null);
        Assert.AreEqual(ApproveDecision.AllowSession, answer.Decision);
        Assert.AreEqual("Claude（app）: 許可しました。このセッションでは、同じ操作をもう聞きません", answer.Text);
        Assert.AreEqual(Grant, answer.Permission.Grant);
    }

    [TestMethod]
    public void AHoldAsksFirstAndShowsWhatWillNotBeAskedAgain()
    {
        var a = new Approvals();
        AddWithGrant(a, "s1", 0);
        var ask = (ApproveConfirm)a.Press(Session, 0, null);
        StringAssert.Contains(ask.Text, "Bash(npm test:*)");
        StringAssert.Contains(ask.Text, "もう一度長押しすると決まります");
        // A short second press is the smaller answer: once.
        Assert.AreEqual(ApproveDecision.AllowOnce, ((ApproveAnswer)a.Press(Allow, 500, null)).Decision);
    }

    [TestMethod]
    public void WithoutASuggestionFromClaudeTheHoldAllowsOnce()
    {
        var a = new Approvals();
        Add(a, "s1", 0);
        var ask = (ApproveConfirm)a.Press(Session, 0, null);
        Assert.AreEqual("Claude（app）: Bash npm test を 1 回だけ許可しますか。もう一度押すと許可します", ask.Text);
        var answer = (ApproveAnswer)a.Press(Session, 500, null);
        Assert.AreEqual(ApproveDecision.AllowOnce, answer.Decision);
        Assert.AreEqual("Claude（app）: 許可しました", answer.Text);
    }

    [TestMethod]
    public void ADenyNeverConfirmsAnAllowForTheSession()
    {
        var a = new Approvals();
        AddWithGrant(a, "s1", 0);
        a.Press(Deny, 0, null);
        Assert.IsInstanceOfType<ApproveConfirm>(a.Press(Session, 100, null));
        a.Press(Session, 200, null);
        Assert.IsEmpty(a.Pending);
    }

    [TestMethod]
    public void TheStopKeyDeniesTheOldestAtOnce()
    {
        var a = new Approvals();
        Assert.IsNull(a.DenyOldest(null));
        Add(a, "s2", 50);
        PendingPermission first = Add(a, "s1", 10);
        Assert.IsNull(a.DenyOldest("copilot"));
        ApproveAnswer answer = a.DenyOldest("claude")!;
        Assert.AreEqual(first, answer.Permission);
        Assert.AreEqual(ApproveDecision.Deny, answer.Decision);
        Assert.HasCount(1, a.Pending);
        Assert.IsNotNull(a.DenyOldest(null));
        Assert.IsEmpty(a.Pending);
    }

    [TestMethod]
    public void TheAnswerJsonAllowsForTheSessionOnlyWithAGrant()
    {
        StringAssert.Contains(Approvals.ResponseJson(ApproveDecision.AllowOnce), "\"behavior\":\"allow\"");
        Assert.DoesNotContain("updatedPermissions", Approvals.ResponseJson(ApproveDecision.AllowOnce));
        Assert.DoesNotContain("updatedPermissions", Approvals.ResponseJson(ApproveDecision.AllowOnce, Grant));
        Assert.DoesNotContain("updatedPermissions", Approvals.ResponseJson(ApproveDecision.AllowSession, null));
        Assert.DoesNotContain("updatedPermissions", Approvals.ResponseJson(ApproveDecision.Deny, Grant));
        string session = Approvals.ResponseJson(ApproveDecision.AllowSession, Grant);
        using var doc = System.Text.Json.JsonDocument.Parse(session);
        var decision = doc.RootElement.GetProperty("hookSpecificOutput").GetProperty("decision");
        Assert.AreEqual("allow", decision.GetProperty("behavior").GetString());
        Assert.AreEqual("session", decision.GetProperty("updatedPermissions")[0].GetProperty("destination").GetString());
        StringAssert.Contains(Approvals.ResponseJson(ApproveDecision.Deny), "パッドで拒否しました");
        Assert.DoesNotContain("interrupt", Approvals.ResponseJson(ApproveDecision.Deny));
    }

    [TestMethod]
    public void TheConfigReadsTheApproveActions()
    {
        ConfigResult r = ConfigReader.Read(DefaultConfig.Text);
        Assert.IsTrue(r.Ok, string.Join("\n", r.Errors));
        // One key: a press allows once, a hold allows for the session, both after the question (D-044).
        Assert.AreEqual(Allow, r.Config!.Global.Single(b => b.Input == "approve" && b.On == PressKind.Press).Action!.Details);
        Assert.AreEqual(Session, r.Config.Global.Single(b => b.Input == "approve" && b.On == PressKind.Hold).Action!.Details);
        Assert.AreEqual("F20", r.Config.Pad.Inputs["approve"].Text);

        ConfigResult bad = ConfigReader.Read(DefaultConfig.Text.Replace("\"decision\": \"allowSession\"", "\"decision\": \"allowAlways\""));
        Assert.HasCount(1, bad.Errors, string.Join("\n", bad.Errors));
        StringAssert.Contains(bad.Errors[0].Text, "allowOnce");

        // "For the session" is never answered without the question.
        ConfigResult blind = ConfigReader.Read(DefaultConfig.Text.Replace(
            "\"decision\": \"allowSession\", \"confirm\": true", "\"decision\": \"allowSession\", \"confirm\": false"));
        Assert.HasCount(1, blind.Errors, string.Join("\n", blind.Errors));
        StringAssert.Contains(blind.Errors[0].Text, "confirm");
    }

    [TestMethod]
    public void TheConfigReadsTheStopKey()
    {
        ConfigResult r = ConfigReader.Read(DefaultConfig.Text);
        Assert.AreEqual("F21", r.Config!.Pad.Inputs["stop"].Text);
        Assert.AreEqual("clearInput", r.Config.Global.Single(b => b.Input == "stop" && b.On == PressKind.Press).Action!.Type);
        var stop = (StopAction)r.Config.Global.Single(b => b.Input == "stop" && b.On == PressKind.Hold).Action!.Details!;
        Assert.AreEqual(0x1B, stop.Keys.VirtualKey);

        ConfigResult bad = ConfigReader.Read(DefaultConfig.Text.Replace("{ \"type\": \"stop\" }", "{ \"type\": \"stop\", \"keys\": \"Nope\" }"));
        Assert.HasCount(1, bad.Errors, string.Join("\n", bad.Errors));
    }
}
