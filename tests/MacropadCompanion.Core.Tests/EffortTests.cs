using MacropadCompanion.Core.Config;
using MacropadCompanion.Core.Effort;

namespace MacropadCompanion.Core.Tests;

[TestClass]
public sealed class EffortTests
{
    static readonly AppConfig Sample = ConfigReader.Read(DefaultConfig.Text).Config!;
    static readonly Profile Claude = Sample.Profiles.Single(p => p.Id == "claude");
    static readonly EffortConfig C = Claude.Effort!;

    [TestMethod]
    public void TheSampleHasEffortForClaudeAndCopilot()
    {
        Assert.IsInstanceOfType<EffortMenuApply>(C.Apply);
        Assert.AreEqual("超高", C.NameOf("xhigh"));
        Assert.AreEqual(300, C.SettleMs);
        var copilot = Sample.Profiles.Single(p => p.Id == "copilot").Effort!;
        var keys = (EffortStepKeysApply)copilot.Apply;
        Assert.AreEqual(0x39, keys.Up.VirtualKey);
        Assert.AreEqual(2000, keys.WaitMs);
    }

    [TestMethod]
    [DataRow("モデル：Opus 5.5 高", "high")]
    [DataRow("モデル：Opus 5.5 超高", "xhigh")]
    [DataRow("モデル：Opus 5.5 最大", "max")]
    [DataRow("モデル：Opus 5.5", null)]
    [DataRow(null, null)]
    public void ReadsTheLevelAtTheEndOfAName(string? name, string? level) => Assert.AreEqual(level, C.LevelAtEnd(name));

    [TestMethod]
    public void ReadsCopilotNamesBeforeTheComma()
    {
        EffortConfig copilot = Sample.Profiles.Single(p => p.Id == "copilot").Effort!;
        Assert.AreEqual("xhigh", copilot.LevelAtEnd("GPT-5 Extra High, model and reasoning, Ctrl + Shift + E"));
        Assert.AreEqual("high", copilot.LevelAtEnd("GPT-5 High, model and reasoning, Ctrl + Shift + E"));
    }

    [TestMethod]
    [DataRow("中 おすすめ", "medium")]
    [DataRow("最大 3.5×以上の使用量", "max")]
    [DataRow("超高", "xhigh")]
    [DataRow("Ultracode", null)]
    public void ReadsTheLevelOfAMenuItem(string item, string? level) => Assert.AreEqual(level, C.LevelOfItem(item));

    [TestMethod]
    public void TurningShowsTheTargetAndAppliesAfterTheHandStops()
    {
        var s = new EffortStepper();
        s.Confirm("claude", "high");
        EffortUpdate u1 = s.Step(Claude, C, +1, 1000);
        Assert.AreEqual("Claude 推論: high → xhigh", u1.Display);
        Assert.AreEqual(1300, u1.ApplyAtMs);
        EffortUpdate u2 = s.Step(Claude, C, +1, 1100);
        Assert.AreEqual("Claude 推論: high → max", u2.Display);
        Assert.IsNull(s.TakeRequest(Claude, C, 1300), "the hand moved at 1100, so wait until 1400");
        EffortRequest r = s.TakeRequest(Claude, C, 1400)!;
        Assert.AreEqual(new EffortRequest("claude", "high", 2, null), r);
        Assert.AreEqual("max", r.TargetFrom("high", C));
        Assert.AreEqual("Claude 推論: max", s.Finished(Claude, C, "max", confirmed: true));
    }

    [TestMethod]
    public void ClicksPastTheEndAreNotCounted()
    {
        var s = new EffortStepper();
        s.Confirm("claude", "xhigh");
        s.Step(Claude, C, +1, 0);
        s.Step(Claude, C, +1, 10);
        s.Step(Claude, C, +1, 20);
        Assert.AreEqual("Claude 推論: xhigh", s.Step(Claude, C, -1, 30).Display, "max, then one down is xhigh: no change");
        Assert.IsNull(s.TakeRequest(Claude, C, 1000));
    }

    [TestMethod]
    public void AtTheEndWithAConfirmedLevelNothingIsSent()
    {
        var s = new EffortStepper();
        s.Confirm("claude", "max");
        EffortUpdate u = s.Step(Claude, C, +1, 0);
        Assert.AreEqual("Claude 推論: max（いちばん上）", u.Display);
        Assert.IsNull(u.ApplyAtMs);
        Assert.IsNull(s.TakeRequest(Claude, C, 1000));
    }

    [TestMethod]
    public void AtTheEndWithAnEstimateTheEndLevelIsSentToConfirm()
    {
        var s = new EffortStepper();
        s.Restore("claude", "low");
        EffortUpdate u = s.Step(Claude, C, -1, 0);
        Assert.AreEqual("Claude 推論: low（推定）（いちばん下）", u.Display);
        Assert.AreEqual(300, u.ApplyAtMs);
        Assert.AreEqual(new EffortRequest("claude", "low", 0, "low"), s.TakeRequest(Claude, C, 300));
    }

    [TestMethod]
    public void TheCountStartsAgainFromTheLevelReadInTheApp()
    {
        var s = new EffortStepper();
        s.Restore("claude", "high");
        s.Step(Claude, C, +1, 0);
        EffortRequest r = s.TakeRequest(Claude, C, 300)!;
        // The app showed medium: one step up from medium is high.
        Assert.AreEqual("high", r.TargetFrom("medium", C));
    }

    [TestMethod]
    public void AnUnknownProfileStartsFromTheMiddleAsAnEstimate()
    {
        var s = new EffortStepper();
        Assert.AreEqual("Claude 推論: high（推定） → xhigh", s.Step(Claude, C, +1, 0).Display);
    }

    [TestMethod]
    public void PressSetsAtOnceAndDropsTheCount()
    {
        var s = new EffortStepper();
        s.Confirm("claude", "low");
        s.Step(Claude, C, +1, 0);
        Assert.AreEqual(new EffortRequest("claude", "low", 0, "high"), s.Set(Claude, C, "high"));
        Assert.IsFalse(s.HasPending("claude"));
        Assert.IsNull(s.Set(Claude, C, "high"), "a change is running");
    }

    [TestMethod]
    public void ClicksDuringAChangeWaitForIt()
    {
        var s = new EffortStepper();
        s.Confirm("claude", "low");
        s.Step(Claude, C, +1, 0);
        Assert.IsNotNull(s.TakeRequest(Claude, C, 300));
        s.Step(Claude, C, +1, 400);
        Assert.IsNull(s.TakeRequest(Claude, C, 800), "the first change is still running");
        Assert.AreEqual("Claude 推論: medium → high", s.Finished(Claude, C, "medium", confirmed: true));
        Assert.AreEqual(new EffortRequest("claude", "medium", 1, null), s.TakeRequest(Claude, C, 800));
    }

    [TestMethod]
    public void AFailedChangeKeepsTheLevel()
    {
        var s = new EffortStepper();
        s.Confirm("claude", "high");
        s.Step(Claude, C, +1, 0);
        s.TakeRequest(Claude, C, 300);
        Assert.AreEqual("Claude 推論: high", s.Finished(Claude, C, null, confirmed: false));
        Assert.AreEqual(("high", false), s.Get("claude"));
    }

    [TestMethod]
    public void WrapGoesRound()
    {
        EffortConfig wrap = C with { Ends = EffortEnds.Wrap };
        Assert.AreEqual("low", EffortStepper.Move(wrap, "max", 1));
        Assert.AreEqual("max", EffortStepper.Move(wrap, "low", -1));
        Assert.AreEqual("max", EffortStepper.Move(C, "max", 3));
    }

    static ConfigResult ReadWith(string effort, string binding = "{ \"input\": \"k\", \"action\": { \"type\": \"effort\", \"step\": 1 } }") =>
        ConfigReader.Read($$"""
            {
              "version": 1,
              "pad": { "inputs": { "k": "F13" } },
              "profiles": [ { "id": "a", "match": { "process": ["a.exe"] }, {{effort}} "bindings": [ {{binding}} ] } ]
            }
            """);

    const string GoodEffort = "\"effort\": { \"levels\": [\"low\", \"high\"], \"apply\": { \"type\": \"stepKeys\", \"down\": \"Ctrl+Shift+8\", \"up\": \"Ctrl+Shift+9\" } },";

    [TestMethod]
    public void ReadsAMinimalEffort()
    {
        ConfigResult r = ReadWith(GoodEffort);
        Assert.IsTrue(r.Ok, string.Join("\n", r.Errors));
        Assert.AreEqual(new EffortAction(1, null), r.Config!.Profiles[0].Bindings[0].Action!.Details);
    }

    [TestMethod]
    [DataRow("", "推論の変え方")]
    [DataRow("\"effort\": { \"levels\": [\"low\"], \"apply\": { \"type\": \"stepKeys\", \"down\": \"F1\", \"up\": \"F2\" } },", "2 つ以上")]
    [DataRow("\"effort\": { \"levels\": [\"low\", \"high\"] },", "「apply」")]
    [DataRow("\"effort\": { \"levels\": [\"low\", \"high\"], \"apply\": { \"type\": \"menus\" } },", "「menu」ですか")]
    [DataRow("\"effort\": { \"levels\": [\"low\", \"high\"], \"apply\": { \"type\": \"stepKeys\", \"down\": \"Ctrl+Shift+88\", \"up\": \"F2\" } },", "88")]
    [DataRow("\"effort\": { \"levels\": [\"low\", \"high\"], \"names\": { \"hihg\": \"高\" }, \"apply\": { \"type\": \"stepKeys\", \"down\": \"F1\", \"up\": \"F2\" } },", "「high」ですか")]
    [DataRow("\"effort\": { \"levels\": [\"low\", \"high\"], \"ends\": \"loop\", \"apply\": { \"type\": \"stepKeys\", \"down\": \"F1\", \"up\": \"F2\" } },", "wrap")]
    [DataRow("\"effort\": { \"levels\": [\"low\", \"high\"], \"apply\": { \"type\": \"menu\" } },", "「open」")]
    public void EffortErrors(string effort, string expected)
    {
        ConfigResult r = ReadWith(effort);
        Assert.IsFalse(r.Ok);
        Assert.IsTrue(r.Errors.Any(e => e.Text.Contains(expected)), string.Join("\n", r.Errors));
    }

    [TestMethod]
    [DataRow("{ \"type\": \"effort\", \"step\": 2 }", "1（上げる）")]
    [DataRow("{ \"type\": \"effort\" }", "どちらか 1 つ")]
    [DataRow("{ \"type\": \"effort\", \"step\": 1, \"set\": \"low\" }", "どちらか 1 つ")]
    [DataRow("{ \"type\": \"effort\", \"set\": \"hihg\" }", "「high」ですか")]
    public void EffortActionErrors(string action, string expected)
    {
        ConfigResult r = ReadWith(GoodEffort, $"{{ \"input\": \"k\", \"action\": {action} }}");
        Assert.IsFalse(r.Ok);
        Assert.IsTrue(r.Errors.Any(e => e.Text.Contains(expected)), string.Join("\n", r.Errors));
    }
}
