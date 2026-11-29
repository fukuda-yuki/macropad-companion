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
        UiaQuery q = r.Config!.Profiles[0].Dictation!;
        Assert.IsTrue(q.NameMatches("長押しして録音"));
        Assert.IsTrue(q.NameMatches("音声入力を停止"));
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
        UiaQuery q = r.Config!.Profiles.Single(p => p.Id == "claude").Dictation!;
        Assert.IsTrue(q.NameMatches("音声入力を停止"));
        Assert.IsNull(r.Config.Profiles.Single(p => p.Id == "copilot").Dictation); // Copilot keeps Ctrl+Space in VIA
    }
}
