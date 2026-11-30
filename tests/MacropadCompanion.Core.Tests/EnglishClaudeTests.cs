using MacropadCompanion.Core.Config;

namespace MacropadCompanion.Core.Tests;

/// <summary>
/// The default settings work with Claude Desktop shown in English as well as in Japanese (#88).
/// The English names come from the app's own text tables (en-US.json in Claude Desktop 8.19396).
/// </summary>
[TestClass]
public sealed class EnglishClaudeTests
{
    static readonly AppConfig Sample = ConfigReader.Read(DefaultConfig.Text).Config!;
    static readonly Profile Claude = Sample.Profiles.Single(p => p.Id == "claude");

    [TestMethod]
    [DataRow("送信")]
    [DataRow("Send")]
    public void FindsTheSendButton(string name) => Assert.IsTrue(Claude.SendButton!.NameMatches(name));

    [TestMethod]
    [DataRow("長押しして録音")]
    [DataRow("音声入力を停止")]
    [DataRow("Press and hold to record")]
    [DataRow("Stop dictation")]
    public void FindsTheRecordButton(string name) => Assert.IsTrue(Claude.Dictation!.Button.NameMatches(name));

    [TestMethod]
    [DataRow("セッションレール")]
    [DataRow("サイドパネルの表示を切り替え")]
    [DataRow("Session rail")]
    [DataRow("Toggle side panel")]
    public void FindsThePanelButton(string name)
    {
        var press = (PressButtonAction)Claude.Bindings.Single(b => b.Input == "panel").Action!.Details!;
        Assert.IsTrue(press.Uia.NameMatches(name));
    }

    [TestMethod]
    public void FindsTheModelButtonAndTheEffortItem()
    {
        var menu = (EffortMenuApply)Claude.Effort!.Apply;
        Assert.IsTrue(menu.Open.NameMatches("モデル：Opus 5.5 高"));
        Assert.IsTrue(menu.Open.NameMatches("Model: Opus 5.5 High"));
        Assert.IsTrue(menu.Submenu!.NameMatches("エフォート"));
        Assert.IsTrue(menu.Submenu!.NameMatches("Effort"));
        Assert.IsTrue(Claude.Effort.Read!.NameMatches("Model: Opus 5.5 High"));
        Assert.IsFalse(menu.Open.NameMatches("Models"));
    }

    [TestMethod]
    [DataRow("Model: Opus 5.5 Low", "low")]
    [DataRow("Model: Opus 5.5 Medium", "medium")]
    [DataRow("Model: Opus 5.5 High", "high")]
    [DataRow("Model: Opus 5.5 Extra high", "xhigh")]
    [DataRow("Model: Opus 5.5 Max", "max")]
    [DataRow("モデル：Opus 5.5 超高", "xhigh")]
    [DataRow("モデル：Opus 5.5 高", "high")]
    [DataRow("Model: Opus 5.5", null)]
    public void ReadsTheLevelInBothLanguages(string name, string? level) => Assert.AreEqual(level, Claude.Effort!.LevelAtEnd(name));

    [TestMethod]
    [DataRow("Medium · Recommended", "medium")]
    [DataRow("Extra high", "xhigh")]
    [DataRow("High", "high")]
    [DataRow("中 おすすめ", "medium")]
    [DataRow("超高", "xhigh")]
    public void ReadsTheMenuItemsInBothLanguages(string item, string level) => Assert.AreEqual(level, Claude.Effort!.LevelOfItem(item));

    [TestMethod]
    public void MessagesUseTheFirstName() => Assert.AreEqual("超高", Claude.Effort!.NameOf("xhigh"));

    [TestMethod]
    public void OneNameOrAListOfNamesIsAccepted()
    {
        string config = DefaultConfig.Text.Replace("\"xhigh\": [\"超高\", \"Extra high\"]", "\"xhigh\": \"超高\"");
        Assert.AreNotEqual(DefaultConfig.Text, config);
        ConfigResult r = ConfigReader.Read(config);
        Assert.IsTrue(r.Ok, string.Join("\n", r.Errors));

        ConfigResult bad = ConfigReader.Read(DefaultConfig.Text.Replace("\"xhigh\": [\"超高\", \"Extra high\"]", "\"xhigh\": []"));
        Assert.HasCount(1, bad.Errors, string.Join("\n", bad.Errors));
        StringAssert.Contains(bad.Errors[0].Text, "xhigh");
    }
}
