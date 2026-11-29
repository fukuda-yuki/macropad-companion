using MacropadCompanion.Core.Config;

namespace MacropadCompanion.Core.Tests;

[TestClass]
public sealed class FocusInputConfigTests
{
    static string Config(string focusInput, string binding = "{ \"input\": \"focusKey\", \"action\": { \"type\": \"focusInput\" } }") => $$"""
        {
          "version": 1,
          "pad": { "inputs": { "focusKey": "F16" } },
          "profiles": [
            { "id": "app", "match": { "process": ["app.exe"] },
              {{focusInput}}
              "bindings": [ {{binding}} ] }
          ]
        }
        """.ReplaceLineEndings("\n");

    static ConfigMessage SingleError(string text)
    {
        ConfigResult r = ConfigReader.Read(text);
        Assert.IsFalse(r.Ok);
        Assert.HasCount(1, r.Errors, string.Join("\n", r.Errors));
        return r.Errors[0];
    }

    [TestMethod]
    public void ReadsTheQuery()
    {
        ConfigResult r = ConfigReader.Read(Config(
            "\"focusInput\": { \"uia\": { \"controlType\": \"Edit\", \"className\": \"ProseMirror\", \"name\": [\"入力\", \"Message\"], \"namePrefix\": \"モデル：\" }, \"fallback\": \"typeToFocus\" },"));
        Assert.IsTrue(r.Ok, string.Join("\n", r.Errors));
        FocusInputSpec spec = r.Config!.Profiles[0].FocusInput!;
        Assert.AreEqual(FocusFallback.TypeToFocus, spec.Fallback);
        Assert.AreEqual("Edit", spec.Uia.ControlType);
        Assert.AreEqual("ProseMirror", spec.Uia.ClassName);
        CollectionAssert.AreEqual(new[] { "入力", "Message" }, spec.Uia.Name.ToArray());
        CollectionAssert.AreEqual(new[] { "モデル：" }, spec.Uia.NamePrefix.ToArray());
    }

    [TestMethod]
    public void TheSampleHasInputBoxesForClaudeAndCopilot()
    {
        AppConfig c = ConfigReader.Read(DefaultConfig.Text).Config!;
        Assert.AreEqual("ProseMirror", c.Profiles.Single(p => p.Id == "claude").FocusInput!.Uia.ClassName);
        Assert.AreEqual(FocusFallback.TypeToFocus, c.Profiles.Single(p => p.Id == "copilot").FocusInput!.Fallback);
    }

    [TestMethod]
    public void BindingWithoutTheSectionIsAnError() =>
        StringAssert.Contains(SingleError(Config("")).Text, "入力欄の探し方");

    [TestMethod]
    public void UnknownControlTypeGetsASuggestion() =>
        StringAssert.Contains(SingleError(Config("\"focusInput\": { \"uia\": { \"controlType\": \"Edti\" } },")).Text, "「Edit」ですか");

    [TestMethod]
    public void UnknownUiaItemGetsASuggestion() =>
        StringAssert.Contains(SingleError(Config("\"focusInput\": { \"uia\": { \"clasName\": \"X\" } },")).Text, "「className」ですか");

    [TestMethod]
    public void EmptyQueryIsAnError() =>
        StringAssert.Contains(SingleError(Config("\"focusInput\": { \"uia\": { } },")).Text, "条件が 1 つもありません");

    [TestMethod]
    public void MissingUiaIsAnError() =>
        StringAssert.Contains(SingleError(Config("\"focusInput\": { },")).Text, "「uia」");

    [TestMethod]
    public void WrongFallbackIsAnError() =>
        StringAssert.Contains(SingleError(Config("\"focusInput\": { \"uia\": { \"controlType\": \"Edit\" }, \"fallback\": \"type\" },")).Text, "typeToFocus");

    [TestMethod]
    public void NameMustBeTextOrTexts() =>
        StringAssert.Contains(SingleError(Config("\"focusInput\": { \"uia\": { \"name\": 3 } },")).Text, "文字の並び");

    [TestMethod]
    [DataRow("送信", true)]
    [DataRow("Send", true)]
    [DataRow("送信する", false)]
    public void NameMatchesAnyOfTheTexts(string name, bool expected) =>
        Assert.AreEqual(expected, new UiaQuery(null, null, ["送信", "Send"], [], []).NameMatches(name));

    [TestMethod]
    public void PrefixAndContainsIgnoreCase()
    {
        var q = new UiaQuery("Button", null, [], ["model"], ["REASONING"]);
        Assert.IsTrue(q.NameMatches("Model x, model and reasoning"));
        Assert.IsFalse(q.NameMatches("x model reasoning"));
        Assert.AreEqual("Button、名前が「model」で始まる、名前に「REASONING」を含む", q.Describe());
    }
}
