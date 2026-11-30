using MacropadCompanion.Core.Config;

namespace MacropadCompanion.Core.Tests;

[TestClass]
public sealed class DictationConfigTests
{
    static string Config(string dictation) => $$"""
        {
          "version": 1,
          "pad": { "inputs": { "dictation": "F23" } },
          "profiles": [
            { "id": "app", "match": { "process": ["app.exe"] },
              {{dictation}}
              "bindings": [ { "input": "dictation", "action": { "type": "dictation" } } ] }
          ]
        }
        """.ReplaceLineEndings("\n");

    [TestMethod]
    public void ReadsTheRecordButtonWithBothNames()
    {
        ConfigResult r = ConfigReader.Read(Config("""
            "dictation": { "uia": { "controlType": "Button", "name": ["長押しして録音", "音声入力を停止"] } },
            """));
        Assert.IsTrue(r.Ok, string.Join("\n", r.Errors));
        DictationSpec d = r.Config!.Profiles[0].Dictation!;
        Assert.IsTrue(d.Button.NameMatches("長押しして録音"));
        Assert.IsTrue(d.Button.NameMatches("音声入力を停止"));
        Assert.IsNull(d.Stop);
        Assert.IsFalse(d.FocusFirst);
    }

    [TestMethod]
    public void ABindingWithoutTheSectionIsAnError()
    {
        ConfigResult r = ConfigReader.Read(Config(""));
        Assert.HasCount(1, r.Errors, string.Join("\n", r.Errors));
        StringAssert.Contains(r.Errors[0].Text, "録音のボタン");
        Assert.AreEqual(7, r.Errors[0].Line); // the line of the binding
    }

    [TestMethod]
    public void TheDefaultClaudeProfileFindsTheButtonWhileRecording()
    {
        ConfigResult r = ConfigReader.Read(DefaultConfig.Text);
        Assert.IsTrue(r.Ok, string.Join("\n", r.Errors));
        DictationSpec d = r.Config!.Profiles.Single(p => p.Id == "claude").Dictation!;
        Assert.IsTrue(d.Button.NameMatches("音声入力を停止"));
        Assert.IsNull(d.Stop);
        Assert.IsFalse(d.FocusFirst);
    }

    /// <summary>D-047: Copilot swaps its record button for "Use transcript" while it records, and needs the focus in its input box.</summary>
    [TestMethod]
    public void TheDefaultCopilotProfileGoesToTheInputBoxFirstAndHasItsOwnStopButton()
    {
        ConfigResult r = ConfigReader.Read(DefaultConfig.Text);
        Assert.IsTrue(r.Ok, string.Join("\n", r.Errors));
        Profile copilot = r.Config!.Profiles.Single(p => p.Id == "copilot");
        DictationSpec d = copilot.Dictation!;
        Assert.IsTrue(d.Button.NameMatches("Start voice recording, Control + Space"));
        Assert.IsFalse(d.Button.NameMatches("Use transcript"));
        Assert.IsTrue(d.Stop!.NameMatches("Use transcript"));
        Assert.IsFalse(d.Stop.NameMatches("Cancel recording")); // the stop keeps what was said
        Assert.IsTrue(d.FocusFirst);
        Assert.IsTrue(copilot.Bindings.Any(b => b.Input == "dictation" && b.Action!.Type == "dictation"));
        Assert.IsTrue(r.Config.WantsRelease("dictation"));
    }

    [TestMethod]
    public void ReadsTheStopButtonAndFocusFirst()
    {
        ConfigResult r = ConfigReader.Read(Config("""
            "focusInput": { "uia": { "controlType": "Edit" } },
            "dictation": { "uia": { "controlType": "Button", "namePrefix": "Start" }, "stop": { "uia": { "name": "Use transcript" } }, "focusFirst": true },
            """));
        Assert.IsTrue(r.Ok, string.Join("\n", r.Errors));
        DictationSpec d = r.Config!.Profiles[0].Dictation!;
        Assert.IsTrue(d.Stop!.NameMatches("Use transcript"));
        Assert.IsTrue(d.FocusFirst);
    }

    [TestMethod]
    public void FocusFirstNeedsTheInputBoxOfTheProfile()
    {
        ConfigResult r = ConfigReader.Read(Config("""
            "dictation": { "uia": { "controlType": "Button", "namePrefix": "Start" }, "focusFirst": true },
            """));
        Assert.HasCount(1, r.Errors, string.Join("\n", r.Errors));
        StringAssert.Contains(r.Errors[0].Text, "focusInput");
        Assert.AreEqual(6, r.Errors[0].Line);
    }

    [TestMethod]
    public void MistakesInTheSectionAreErrors()
    {
        StringAssert.Contains(ConfigReader.Read(Config("\"dictation\": { \"stop\": { \"uia\": { \"name\": \"x\" } } },")).Errors[0].Text, "uia");
        StringAssert.Contains(ConfigReader.Read(Config("\"dictation\": { \"uia\": { \"name\": \"x\" }, \"focusFirst\": \"yes\" },")).Errors[0].Text, "true か false");
        StringAssert.Contains(ConfigReader.Read(Config("\"dictation\": { \"uia\": { \"name\": \"x\" }, \"stopp\": {} },")).Errors[0].Text, "stop");
    }
}
