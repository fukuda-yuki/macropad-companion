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

    [TestMethod]
    public void TheAnswerJsonNeverAllowsAlways()
    {
        StringAssert.Contains(Approvals.ResponseJson(ApproveDecision.AllowOnce), "\"behavior\":\"allow\"");
        Assert.DoesNotContain("updatedPermissions", Approvals.ResponseJson(ApproveDecision.AllowOnce));
        StringAssert.Contains(Approvals.ResponseJson(ApproveDecision.Deny), "パッドで拒否しました");
        Assert.DoesNotContain("interrupt", Approvals.ResponseJson(ApproveDecision.Deny));
    }

    [TestMethod]
    public void TheConfigReadsTheApproveActions()
    {
        ConfigResult r = ConfigReader.Read(DefaultConfig.Text);
        Assert.IsTrue(r.Ok, string.Join("\n", r.Errors));
        // One key: a press allows once, a hold denies without the second press (D-040).
        Assert.AreEqual(Allow, r.Config!.Global.Single(b => b.Input == "approve" && b.On == PressKind.Press).Action!.Details);
        Assert.AreEqual(new ApproveAction(ApproveDecision.Deny, Confirm: false),
            r.Config.Global.Single(b => b.Input == "approve" && b.On == PressKind.Hold).Action!.Details);
        Assert.AreEqual("F20", r.Config.Pad.Inputs["approve"].Text);

        ConfigResult bad = ConfigReader.Read(DefaultConfig.Text.Replace("\"decision\": \"deny\"", "\"decision\": \"allowAlways\""));
        Assert.HasCount(1, bad.Errors, string.Join("\n", bad.Errors));
        StringAssert.Contains(bad.Errors[0].Text, "allowOnce");
    }
}
