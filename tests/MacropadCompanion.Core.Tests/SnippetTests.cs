using MacropadCompanion.Core.Config;
using MacropadCompanion.Core.Input;
using MacropadCompanion.Core.Snippets;

namespace MacropadCompanion.Core.Tests;

[TestClass]
public sealed class SnippetTests
{
    static readonly Snippet[] Three = [new("a", "A", false), new("b", "B", true), new("c", "C", false)];

    static string Config(string action, string sendButton = "") => $$"""
        {
          "version": 1,
          "pad": { "inputs": { "snippets": "F24", "knob.left": "F13", "knob.right": "F14", "knob.press": "F15" } },
          "global": { "bindings": [ { "input": "snippets", "action": {{action}} } ] },
          "profiles": [ { "id": "app", "match": { "process": ["app.exe"] }, {{sendButton}} "bindings": [] } ]
        }
        """.ReplaceLineEndings("\n");

    const string GoodAction = """{ "type": "snippets", "prev": "knob.left", "next": "knob.right", "choose": "knob.press" }""";

    [TestMethod]
    public void ReadsTheInputsOfTheSnippetsAction()
    {
        ConfigResult r = ConfigReader.Read(Config(GoodAction));
        Assert.IsTrue(r.Ok, string.Join("\n", r.Errors));
        var a = (SnippetsAction)r.Config!.Global[0].Action!.Details!;
        Assert.AreEqual(new SnippetsAction("knob.left", "knob.right", "knob.press"), a);
    }

    [TestMethod]
    public void AnInputThatIsNotInThePadIsAnErrorWithAHint()
    {
        ConfigResult r = ConfigReader.Read(Config("""{ "type": "snippets", "prev": "knob.lfet", "next": "knob.right", "choose": "knob.press" }"""));
        Assert.HasCount(1, r.Errors, string.Join("\n", r.Errors));
        StringAssert.Contains(r.Errors[0].Text, "knob.lfet");
        StringAssert.Contains(r.Errors[0].Text, "「knob.left」ですか");
        Assert.AreEqual(4, r.Errors[0].Line);
    }

    [TestMethod]
    public void AMissingInputIsAnError()
    {
        ConfigResult r = ConfigReader.Read(Config("""{ "type": "snippets", "prev": "knob.left", "next": "knob.right" }"""));
        Assert.HasCount(1, r.Errors, string.Join("\n", r.Errors));
        StringAssert.Contains(r.Errors[0].Text, "choose");
    }

    [TestMethod]
    public void ReadsTheSendButton()
    {
        ConfigResult r = ConfigReader.Read(Config(GoodAction, """ "sendButton": { "uia": { "controlType": "Button", "name": "送信" } }, """));
        Assert.IsTrue(r.Ok, string.Join("\n", r.Errors));
        UiaQuery send = r.Config!.Profiles[0].SendButton!;
        Assert.AreEqual("Button", send.ControlType);
        CollectionAssert.AreEqual(new[] { "送信" }, send.Name.ToArray());
    }

    [TestMethod]
    public void TheDefaultConfigHasOneKeyPerSnippetAndSendButtons()
    {
        // The command row R3 (D-039, D-040): R3C2 (F24) 続けて, R3C3 (F21) ほかの案も出して, R3C4 (F22) 日本語で説明.
        // A press puts the text in and sends it; a hold only puts it in.
        ConfigResult r = ConfigReader.Read(DefaultConfig.Text);
        Assert.IsTrue(r.Ok, string.Join("\n", r.Errors));
        (string Input, string Key, string Name)[] row = [("snippet1", "F24", "続けて"), ("snippet3", "F21", "ほかの案も出して"), ("snippet2", "F22", "日本語で説明")];
        foreach ((string input, string key, string name) in row)
        {
            Assert.AreEqual(key, r.Config!.Pad.Inputs[input].Text);
            Assert.AreEqual(new SnippetAction(name, Enter: true), r.Config.Global.Single(x => x.Input == input && x.On == PressKind.Press).Action!.Details);
            Assert.AreEqual(new SnippetAction(name, Enter: false), r.Config.Global.Single(x => x.Input == input && x.On == PressKind.Hold).Action!.Details);
        }
        // The names are those of the first snippets, so the keys work on the first start.
        foreach (Binding b in r.Config!.Global.Where(x => x.Action?.Details is SnippetAction))
            Assert.IsTrue(AppSettings.Sample.Snippets.Any(s => s.Name == ((SnippetAction)b.Action!.Details!).Name), b.Input);
        Assert.IsFalse(r.Config.Global.Any(x => x.Action?.Details is SnippetsAction));
        Assert.IsNotNull(r.Config.Profiles.Single(p => p.Id == "claude").SendButton);
        Assert.IsNotNull(r.Config.Profiles.Single(p => p.Id == "copilot").SendButton);
    }

    [TestMethod]
    public void AKeyFindsItsSnippetAndItsEnterWins()
    {
        var mine = new AppSettings([new("続けて", "どうぞ続けて", Enter: false)]);
        // The owner's own text is used; the key's "enter" wins over the snippet's.
        Assert.AreEqual(new Snippet("続けて", "どうぞ続けて", true), mine.Resolve(new SnippetAction("続けて", Enter: true)));
        Assert.AreEqual(new Snippet("続けて", "どうぞ続けて", false), mine.Resolve(new SnippetAction("続けて")));
        // A name the owner's file does not have yet comes from the first snippets (a key added in a newer version).
        Assert.AreEqual(new Snippet("ほかの案も出して", "ほかの案も出して", false), mine.Resolve(new SnippetAction("ほかの案も出して", Enter: false)));
        Assert.IsNull(mine.Resolve(new SnippetAction("ない名前")));
    }

    [TestMethod]
    public void ReadsTheOneSnippetAction()
    {
        ConfigResult r = ConfigReader.Read(Config("""{ "type": "snippet", "name": "続けて" }"""));
        Assert.IsTrue(r.Ok, string.Join("\n", r.Errors));
        Assert.AreEqual(new SnippetAction("続けて"), r.Config!.Global.Single().Action!.Details);
    }

    [TestMethod]
    public void TheOneSnippetActionNeedsAName()
    {
        ConfigResult missing = ConfigReader.Read(Config("""{ "type": "snippet" }"""));
        Assert.IsFalse(missing.Ok);
        StringAssert.Contains(missing.Errors[0].Text, "「name」がありません");

        ConfigResult extra = ConfigReader.Read(Config("""{ "type": "snippet", "name": "続けて", "send": true }"""));
        Assert.IsTrue(extra.Errors.Concat(extra.Warnings).Any(m => m.Text.Contains("send")), "an unknown key is reported");

        ConfigResult enter = ConfigReader.Read(Config("""{ "type": "snippet", "name": "続けて", "enter": false }"""));
        Assert.IsTrue(enter.Ok, string.Join("\n", enter.Errors));
        Assert.AreEqual(new SnippetAction("続けて", Enter: false), enter.Config!.Global.Single().Action!.Details);
    }

    [TestMethod]
    public void SettingsRoundTrip()
    {
        var settings = new AppSettings([new("続けて", "続けて", true), new("改行", "1 行目\n2 行目 \"引用\"", false)]);
        (AppSettings? read, IReadOnlyList<ConfigMessage> errors) = AppSettings.Read(settings.ToJson());
        Assert.IsEmpty(errors);
        CollectionAssert.AreEqual(settings.Snippets.ToArray(), read!.Snippets.ToArray());
        StringAssert.Contains(settings.ToJson(), "続けて"); // Japanese is not escaped
    }

    [TestMethod]
    public void TheSampleIsValid()
    {
        (AppSettings? read, IReadOnlyList<ConfigMessage> errors) = AppSettings.Read(AppSettings.Sample.ToJson());
        Assert.IsEmpty(errors);
        Assert.HasCount(AppSettings.Sample.Snippets.Count, read!.Snippets);
    }

    [TestMethod]
    public void BadSettingsGiveLineNumbers()
    {
        string text = """
            {
              "version": 1,
              "snippets": [
                { "name": "", "text": "x" },
                { "name": "ok", "text": "y", "enter": "yes" },
                { "name": "ok2", "txet": "z" }
              ]
            }
            """.ReplaceLineEndings("\n");
        (AppSettings? read, IReadOnlyList<ConfigMessage> errors) = AppSettings.Read(text);
        Assert.IsNull(read);
        CollectionAssert.IsSubsetOf(new[] { 4, 5, 6 }, errors.Select(e => e.Line).ToArray(), string.Join("\n", errors));
        Assert.IsTrue(errors.Any(e => e.Text.Contains("「text」ですか")), string.Join("\n", errors));
    }

    [TestMethod]
    public void BrokenJsonIsAnError()
    {
        (AppSettings? read, IReadOnlyList<ConfigMessage> errors) = AppSettings.Read("{ \"snippets\": [ ");
        Assert.IsNull(read);
        Assert.HasCount(1, errors);
    }

    [TestMethod]
    public void PickerMovesStopsAtTheEndsAndChooses()
    {
        var picker = new SnippetPicker();
        Assert.IsTrue(picker.Toggle(Three, 0));
        Assert.AreEqual("a", picker.Current!.Name);
        picker.Move(-1, 10);
        Assert.AreEqual(0, picker.Index);
        picker.Move(1, 20);
        picker.Move(1, 30);
        picker.Move(1, 40);
        Assert.AreEqual("c", picker.Current!.Name);
        Assert.AreEqual("c", picker.Choose()!.Name);
        Assert.IsFalse(picker.IsOpen);
    }

    [TestMethod]
    public void PickerClosesOnToggleAndAfterIdle()
    {
        var picker = new SnippetPicker(5000);
        picker.Toggle(Three, 0);
        Assert.IsTrue(picker.Toggle(Three, 100));
        Assert.IsFalse(picker.IsOpen);

        picker.Toggle(Three, 1000);
        picker.Move(1, 3000);
        Assert.AreEqual(8000, picker.CloseAtMs);
        Assert.IsFalse(picker.Tick(7999));
        Assert.IsTrue(picker.Tick(8000));
        Assert.IsFalse(picker.IsOpen);
        Assert.IsNull(picker.CloseAtMs);
    }

    [TestMethod]
    public void PickerDoesNotOpenWithoutSnippets()
    {
        var picker = new SnippetPicker();
        Assert.IsFalse(picker.Toggle([], 0));
        Assert.IsFalse(picker.IsOpen);
        Assert.IsNull(picker.Choose());
    }

    [TestMethod]
    public void RenderMarksTheChoiceAndShowsAWindowOfRows()
    {
        var many = Enumerable.Range(1, 10).Select(i => new Snippet($"s{i}", "x", i == 5)).ToArray();
        var picker = new SnippetPicker();
        picker.Toggle(many, 0);
        string[] top = picker.Render(3).Split('\n');
        CollectionAssert.AreEqual(new[] { "決まり文句 1/10（回して選ぶ・押して入れる）", "▶ s1", "　 s2", "　 s3", "　　…" }, top);
        for (int i = 0; i < 4; i++) picker.Move(1, 0);
        string[] middle = picker.Render(3).Split('\n');
        CollectionAssert.AreEqual(new[] { "決まり文句 5/10（回して選ぶ・押して入れる）", "　　…", "　 s4", "▶ s5（送信）", "　 s6", "　　…" }, middle);
        for (int i = 0; i < 9; i++) picker.Move(1, 0);
        Assert.EndsWith("▶ s10", picker.Render(3));
    }
}
