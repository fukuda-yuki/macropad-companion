using System.IO;
using MacropadCompanion.Core.Config;

namespace MacropadCompanion.Core.Tests;

/// <summary>#99: settings that load but do nothing are reported as warnings, so the owner knows.</summary>
[TestClass]
public sealed class UnreadSettingsTests
{
    const string Base = """
        {
          "version": 1,
          "pad": { "inputs": { "focusKey": "F16" } },
          STATUS
          "profiles": [
            { "id": "claude", "match": { "process": ["claude.exe"] },
              "bindings": [ { "input": "focusKey", "action": ACTION } ] }
          ]
        }
        """;

    static ConfigResult Read(string action = """{ "type": "sendKeys", "keys": "Ctrl+N" }""", string status = "") =>
        ConfigReader.Read(Base.Replace("ACTION", action).Replace("STATUS", status).ReplaceLineEndings("\n"));

    [TestMethod]
    public void TheDefaultSettingsHaveNoWarnings()
    {
        ConfigResult r = ConfigReader.Read(DefaultConfig.Text);
        Assert.IsTrue(r.Ok, string.Join("\n", r.Errors));
        Assert.IsEmpty(r.Warnings, string.Join("\n", r.Warnings));
    }

    [TestMethod]
    [DataRow("typeText")]
    [DataRow("sequence")]
    [DataRow("profile")]
    [DataRow("run")]
    public void AnActionNotBuiltYetLoadsWithAWarning(string type)
    {
        ConfigResult r = Read($$"""{ "type": "{{type}}" }""");
        Assert.IsTrue(r.Ok, string.Join("\n", r.Errors));
        Assert.HasCount(1, r.Warnings);
        StringAssert.Contains(r.Warnings[0].Text, "まだ作っていません");
        Assert.AreEqual(7, r.Warnings[0].Line); // the line of the binding
    }

    [TestMethod]
    public void AMistypedStatusItemIsReported()
    {
        ConfigResult r = Read(status: """ "status": { "notfy": { "done": true } }, """);
        Assert.IsTrue(r.Ok, string.Join("\n", r.Errors));
        Assert.HasCount(1, r.Warnings);
        StringAssert.Contains(r.Warnings[0].Text, "notfy");
        StringAssert.Contains(r.Warnings[0].Text, "notify"); // the hint
    }

    [TestMethod]
    public void AnUnreadNotifyItemIsReported()
    {
        ConfigResult r = Read(status: """ "status": { "notify": { "done": true, "showName": true } }, """);
        Assert.IsTrue(r.Ok, string.Join("\n", r.Errors));
        Assert.HasCount(1, r.Warnings);
        StringAssert.Contains(r.Warnings[0].Text, "showName");
        Assert.IsTrue(r.Config!.Notify.Done);
    }
}

/// <summary>#99: the guide for users (docs/config.md) names every action type and every section the app reads.</summary>
[TestClass]
public sealed class ConfigGuideTests
{
    static string Guide()
    {
        DirectoryInfo? d = new(AppContext.BaseDirectory);
        while (d is not null && !File.Exists(Path.Combine(d.FullName, "MacropadCompanion.slnx"))) d = d.Parent;
        Assert.IsNotNull(d, "the repository root was not found");
        return File.ReadAllText(Path.Combine(d.FullName, "docs", "config.md"));
    }

    [TestMethod]
    public void TheGuideNamesEveryActionType()
    {
        string guide = Guide();
        foreach (string type in ActionSpec.KnownTypes)
            StringAssert.Contains(guide, $"`{type}`", $"docs/config.md does not name the action \"{type}\"");
    }

    [TestMethod]
    public void TheGuideNamesEveryProfileSectionAndOption()
    {
        string guide = Guide();
        foreach (string key in new[] { "match", "launch", "focusInput", "sendButton", "dictation", "effort", "bindings",
                     "holdMs", "doublePressMs", "knobPulsesPerClick", "hooksPort", "levels", "names", "ends", "settleMs", "apply", "read" })
            StringAssert.Contains(guide, $"`{key}`", $"docs/config.md does not name \"{key}\"");
    }
}
