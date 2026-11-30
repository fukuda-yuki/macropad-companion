using MacropadCompanion.Core.Config;
using MacropadCompanion.Core.Input;

namespace MacropadCompanion.Core.Tests;

[TestClass]
public sealed class ConfigReaderTests
{
    const string MinimalText = """
        {
          "version": 1,
          "pad": { "inputs": { "focusKey": "F16", "front.claude": "F17" } },
          "global": { "bindings": [
            { "input": "front.claude", "action": { "type": "bringToFront", "profile": "claude" } }
          ] },
          "profiles": [
            { "id": "claude", "match": { "process": ["claude.exe"] }, "focusInput": { "uia": { "controlType": "Edit" } },
              "bindings": [ { "input": "focusKey", "action": { "type": "focusInput" } } ] }
          ]
        }
        """;

    static ConfigResult Read(string text) => ConfigReader.Read(text);

    /// <summary>The minimal config with "\n" line ends. Git may check the source out with "\r\n" on Windows.</summary>
    static readonly string Minimal = MinimalText.ReplaceLineEndings("\n");

    static ConfigMessage SingleError(string text)
    {
        ConfigResult r = Read(text);
        Assert.IsFalse(r.Ok, "the config should be rejected");
        Assert.HasCount(1, r.Errors, string.Join("\n", r.Errors));
        return r.Errors[0];
    }

    [TestMethod]
    public void TheSampleWrittenOnTheFirstStartHasNoErrorsOrWarnings()
    {
        ConfigResult r = Read(DefaultConfig.Text);
        Assert.IsTrue(r.Ok, string.Join("\n", r.Errors));
        Assert.IsEmpty(r.Warnings, string.Join("\n", r.Warnings));
        Assert.HasCount(12, r.Config!.Pad.Inputs); // F21 is the stop key since D-044
        Assert.IsTrue(r.Config.Pad.Inputs.Values.All(k => k.IsRecommendedPadKey));
        Assert.AreEqual(new ConfigOptions(350, 600, 47613), r.Config.Options);
        Assert.AreEqual("claude", r.Config.Profiles[0].Id);
        // Knob C turns the level in both AI profiles and moves in the snippet list (#69).
        CollectionAssert.AreEquivalent(new[] { "knobC.left", "knobC.right" }, r.Config.KnobInputs().ToArray());
    }

    [TestMethod]
    public void ReadsAMinimalConfig()
    {
        ConfigResult r = Read(Minimal);
        Assert.IsTrue(r.Ok, string.Join("\n", r.Errors));
        AppConfig c = r.Config!;
        Assert.AreEqual(0x7F, c.Pad.Inputs["focusKey"].VirtualKey);
        Assert.HasCount(1, c.Global);
        Assert.AreEqual(PressKind.Press, c.Global[0].On);
        Assert.AreEqual("bringToFront", c.Global[0].Action!.Type);
        Assert.AreEqual(5, c.Global[0].Line);
        Assert.AreEqual(ConfigOptions.Default, c.Options);
    }

    [TestMethod]
    public void UnknownItemGetsItsLineAndASuggestion()
    {
        string text = Minimal.Replace("\"match\"", "\"focusImput\": {},\n      \"match\"");
        ConfigMessage e = SingleError(text);
        Assert.AreEqual(8, e.Line);
        StringAssert.Contains(e.Text, "「focusImput」");
        StringAssert.Contains(e.Text, "「focusInput」ですか");
        StringAssert.StartsWith(e.ToString(), "config.jsonc の 8 行目: ");
    }

    [TestMethod]
    public void UnknownInputNameGetsASuggestion()
    {
        ConfigMessage e = SingleError(Minimal.Replace("\"input\": \"focusKey\"", "\"input\": \"focuskey2\""));
        Assert.AreEqual(9, e.Line);
        StringAssert.Contains(e.Text, "「focusKey」ですか");
    }

    [TestMethod]
    public void UnknownActionTypeGetsASuggestion()
    {
        ConfigMessage e = SingleError(Minimal.Replace("\"focusInput\" }", "\"focusInptu\" }"));
        StringAssert.Contains(e.Text, "「focusInput」ですか");
    }

    [TestMethod]
    public void SyntaxErrorGetsItsLine()
    {
        ConfigMessage e = SingleError(Minimal.Replace("\"version\": 1,", "\"version\": 1"));
        Assert.AreEqual(3, e.Line);
    }

    [TestMethod]
    public void WrongVersionIsAnError() => StringAssert.Contains(SingleError(Minimal.Replace("\"version\": 1", "\"version\": 2")).Text, "version");

    [TestMethod]
    public void MissingPadIsAnError() =>
        StringAssert.Contains(SingleError("{ \"version\": 1 }").Text, "「pad」");

    [TestMethod]
    public void UnknownKeyNameIsAnError()
    {
        ConfigMessage e = SingleError(Minimal.Replace("\"F16\"", "\"F99\""));
        Assert.AreEqual(3, e.Line);
        StringAssert.Contains(e.Text, "F99");
    }

    [TestMethod]
    public void TwoInputsOnTheSameKeyIsAnError() =>
        StringAssert.Contains(SingleError(Minimal.Replace("\"F17\"", "\"F16\"")).Text, "同じキー");

    [TestMethod]
    public void KeyOutsideF13ToF24IsAWarning()
    {
        ConfigResult r = Read(Minimal.Replace("\"F16\"", "\"Ctrl+Shift+8\""));
        Assert.IsTrue(r.Ok);
        Assert.HasCount(1, r.Warnings);
        StringAssert.Contains(r.Warnings[0].Text, "F13〜F24");
    }

    [TestMethod]
    public void NullActionIsAllowedOnlyInProfiles()
    {
        Assert.IsTrue(Read(Minimal.Replace("{ \"type\": \"focusInput\" }", "null")).Ok);
        StringAssert.Contains(SingleError(Minimal.Replace("{ \"type\": \"bringToFront\", \"profile\": \"claude\" }", "null")).Text, "null");
    }

    [TestMethod]
    public void DuplicateBindingIsAnError()
    {
        string text = Minimal.Replace(
            "\"bindings\": [ { \"input\": \"focusKey\", \"action\": { \"type\": \"focusInput\" } } ]",
            "\"bindings\": [ { \"input\": \"focusKey\", \"action\": { \"type\": \"focusInput\" } },\n { \"input\": \"focusKey\", \"on\": \"press\", \"action\": { \"type\": \"sendKeys\", \"keys\": \"Ctrl+B\" } } ]");
        StringAssert.Contains(SingleError(text).Text, "2 つ");
    }

    [TestMethod]
    public void SendKeysReadsOneKeyOrSeveral()
    {
        const string one = "{ \"type\": \"focusInput\" }";
        var single = (SendKeysAction)Read(Minimal.Replace(one, "{ \"type\": \"sendKeys\", \"keys\": \"Ctrl+Alt+B\" }")).Config!.Profiles[0].Bindings[0].Action!.Details!;
        Assert.AreEqual("Ctrl+Alt+B", single.Keys.Single().Text);
        var several = (SendKeysAction)Read(Minimal.Replace(one, "{ \"type\": \"sendKeys\", \"keys\": [\"Ctrl+A\", \"Backspace\"] }")).Config!.Profiles[0].Bindings[0].Action!.Details!;
        CollectionAssert.AreEqual(new[] { 0x41, 0x08 }, several.Keys.Select(k => k.VirtualKey).ToArray());

        StringAssert.Contains(SingleError(Minimal.Replace(one, "{ \"type\": \"sendKeys\" }")).Text, "keys");
        StringAssert.Contains(SingleError(Minimal.Replace(one, "{ \"type\": \"sendKeys\", \"keys\": \"Ctrl+Nope\" }")).Text, "Nope");
        StringAssert.Contains(SingleError(Minimal.Replace(one, "{ \"type\": \"sendKeys\", \"keys\": 5 }")).Text, "keys");
    }

    /// <summary>D-046: the button to press is found by UI Automation, with the same conditions as the other sections.</summary>
    [TestMethod]
    public void PressButtonReadsTheButtonToPress()
    {
        const string one = "{ \"type\": \"focusInput\" }";
        var press = (PressButtonAction)Read(Minimal.Replace(one,
            "{ \"type\": \"pressButton\", \"uia\": { \"controlType\": \"Button\", \"name\": [\"セッションレール\", \"サイドパネルの表示を切り替え\"] } }"))
            .Config!.Profiles[0].Bindings[0].Action!.Details!;
        Assert.AreEqual("Button", press.Uia.ControlType);
        Assert.IsTrue(press.Uia.NameMatches("セッションレール"));
        Assert.IsTrue(press.Uia.NameMatches("サイドパネルの表示を切り替え"));
        Assert.IsFalse(press.Uia.NameMatches("サイドバーを非表示"));

        StringAssert.Contains(SingleError(Minimal.Replace(one, "{ \"type\": \"pressButton\" }")).Text, "uia");
        StringAssert.Contains(SingleError(Minimal.Replace(one, "{ \"type\": \"pressButton\", \"uia\": {} }")).Text, "探す条件");
        StringAssert.Contains(SingleError(Minimal.Replace(one, "{ \"type\": \"pressButton\", \"uia\": { \"name\": \"x\" }, \"keys\": \"Ctrl+B\" }")).Text, "keys");
    }

    /// <summary>The right panel of Claude is one button in a project and another in a session: the default presses whichever is there.</summary>
    [TestMethod]
    public void TheDefaultClaudeProfilePressesThePanelButtonOfTheViewInFront()
    {
        ConfigResult r = Read(DefaultConfig.Text);
        Assert.IsTrue(r.Ok, string.Join("\n", r.Errors));
        Assert.AreEqual("F15", r.Config!.Pad.Inputs["panel"].Text);
        Binding b = r.Config.Profiles.Single(p => p.Id == "claude").Bindings.Single(x => x.Input == "panel");
        var press = (PressButtonAction)b.Action!.Details!;
        Assert.IsTrue(press.Uia.NameMatches("セッションレール"));
        Assert.IsTrue(press.Uia.NameMatches("サイドパネルの表示を切り替え"));
        Assert.IsFalse(r.Config.Profiles.Single(p => p.Id == "copilot").Bindings.Any(x => x.Input == "panel")); // Copilot keeps Ctrl+Alt+B in VIA
    }

    [TestMethod]
    public void OnlyErrorsNotifyUnlessTheSettingsSayMore()
    {
        StatusNotify byDefault = Read(Minimal).Config!.Notify;
        Assert.AreEqual(new StatusNotify(false, false, false, true), byDefault);
        Assert.IsTrue(byDefault.Wants(Core.Status.AgentState.Error));
        Assert.IsFalse(byDefault.Wants(Core.Status.AgentState.NeedsPermission));

        string more = Minimal.Replace("\"version\": 1,", "\"version\": 1, \"status\": { \"notify\": { \"permission\": true, \"done\": true }, \"tray\": { \"enabled\": true } },");
        Assert.AreNotEqual(Minimal, more);
        Assert.AreEqual(new StatusNotify(true, false, true, true), Read(more).Config!.Notify);

        StringAssert.Contains(SingleError(Minimal.Replace("\"version\": 1,", "\"version\": 1, \"status\": { \"notify\": { \"error\": \"yes\" } },")).Text, "true か false");
    }

    [TestMethod]
    public void PressKindsAreRead()
    {
        string text = Minimal.Replace("\"input\": \"focusKey\",", "\"input\": \"focusKey\", \"on\": \"hold\",");
        Assert.AreEqual(PressKind.Hold, Read(text).Config!.Profiles[0].Bindings[0].On);
        StringAssert.Contains(SingleError(Minimal.Replace("\"input\": \"focusKey\",", "\"input\": \"focusKey\", \"on\": \"long\",")).Text, "\"hold\"");
    }

    [TestMethod]
    public void DuplicateProfileIdIsAnError()
    {
        string profile = "{ \"id\": \"claude\", \"match\": { \"process\": [\"other.exe\"] } }";
        string text = Minimal.Replace("\"profiles\": [", $"\"profiles\": [ {profile},");
        StringAssert.Contains(SingleError(text).Text, "2 つ");
    }

    [TestMethod]
    public void AProcessInTwoProfilesIsAWarning()
    {
        string profile = "{ \"id\": \"first\", \"match\": { \"process\": [\"Claude\"] } }";
        ConfigResult r = Read(Minimal.Replace("\"profiles\": [", $"\"profiles\": [ {profile},"));
        Assert.IsTrue(r.Ok, string.Join("\n", r.Errors));
        Assert.HasCount(1, r.Warnings);
        StringAssert.Contains(r.Warnings[0].Text, "「first」");
    }

    [TestMethod]
    public void MissingMatchIsAnError() =>
        StringAssert.Contains(SingleError(Minimal.Replace("\"match\": { \"process\": [\"claude.exe\"] },", "")).Text, "「match」");

    [TestMethod]
    [DataRow("\"doublePressMs\": 50")]
    [DataRow("\"holdMs\": 600.5")]
    [DataRow("\"hooksPort\": 80")]
    [DataRow("\"holdMs\": \"600\"")]
    public void OptionsOutOfRangeAreErrors(string option)
    {
        string text = Minimal.Replace("\"version\": 1,", $"\"version\": 1,\n  \"options\": {{ {option} }},");
        Assert.AreEqual(3, SingleError(text).Line);
    }

    [TestMethod]
    public void OptionsAreRead()
    {
        string text = Minimal.Replace("\"version\": 1,", "\"version\": 1, \"options\": { \"doublePressMs\": 300, \"holdMs\": 800, \"hooksPort\": 50000 },");
        Assert.AreEqual(new ConfigOptions(300, 800, 50000), Read(text).Config!.Options);
    }

    [TestMethod]
    public void KnobPulsesPerClickIsReadAndChecked()
    {
        string text = Minimal.Replace("\"version\": 1,", "\"version\": 1, \"options\": { \"knobPulsesPerClick\": 1 },");
        Assert.AreEqual(1, Read(text).Config!.Options.KnobPulsesPerClick);
        Assert.AreEqual(2, Read(Minimal).Config!.Options.KnobPulsesPerClick);
        Assert.IsFalse(Read(text.Replace("\"knobPulsesPerClick\": 1", "\"knobPulsesPerClick\": 9")).Ok);
    }

    [TestMethod]
    public void WrongKindSaysWhatWasExpected()
    {
        ConfigMessage e = SingleError(Minimal.Replace("\"profiles\": [", "\"profiles\": {\"x\": [").Replace("  ]\n}", "  ]}\n}"));
        StringAssert.Contains(e.Text, "並び");
    }

    [TestMethod]
    public void CollectsSeveralErrors()
    {
        string text = Minimal.Replace("\"F16\"", "\"F99\"").Replace("\"focusInput\" }", "\"nothing\" }");
        ConfigResult r = Read(text);
        Assert.IsFalse(r.Ok);
        Assert.IsGreaterThanOrEqualTo(2, r.Errors.Count);
    }
}
