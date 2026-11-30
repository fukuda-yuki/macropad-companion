using System.Text.Json.Nodes;
using MacropadCompanion.Core.Status;

namespace MacropadCompanion.Core.Tests;

[TestClass]
public sealed class HooksInstallerTests
{
    const string Other = """
        {
          "model": "opus",
          "hooks": {
            "Stop": [ { "hooks": [ { "type": "command", "command": "other-tool notify" } ] } ]
          }
        }
        """;

    [TestMethod]
    public void InstallsAllEventsAndKeepsOtherHooks()
    {
        (string? text, string? error) = HooksInstaller.Install(Other, 47613, "tok");
        Assert.IsNull(error);
        JsonObject root = JsonNode.Parse(text!)!.AsObject();
        Assert.AreEqual("opus", (string?)root["model"]);
        JsonObject hooks = root["hooks"]!.AsObject();
        Assert.HasCount(HookProtocol.Events.Count, hooks);
        Assert.HasCount(2, hooks["Stop"]!.AsArray()); // the other tool's group stays
        JsonNode ours = hooks["PermissionRequest"]![0]!["hooks"]![0]!;
        Assert.AreEqual("http://127.0.0.1:47613/macropad-companion/v1/PermissionRequest", (string?)ours["url"]);
        Assert.AreEqual(600, (int)ours["timeout"]!);
        Assert.AreEqual("tok", (string?)ours["headers"]![HookProtocol.TokenHeader]);
        Assert.AreEqual(3, (int)hooks["Stop"]![1]!["hooks"]![0]!["timeout"]!);
        Assert.IsTrue(HooksInstaller.IsInstalled(text));
    }

    [TestMethod]
    public void InstallingTwiceDoesNotAddTwice()
    {
        string once = HooksInstaller.Install(Other, 47613, "a").Text!;
        string twice = HooksInstaller.Install(once, 47614, "b").Text!;
        JsonObject hooks = JsonNode.Parse(twice)!["hooks"]!.AsObject();
        Assert.HasCount(2, hooks["Stop"]!.AsArray());
        Assert.HasCount(1, hooks["UserPromptSubmit"]!.AsArray());
        Assert.DoesNotContain("47613", twice);
    }

    [TestMethod]
    public void UninstallLeavesTheRestAsItWas()
    {
        string installed = HooksInstaller.Install(Other, 47613, "a").Text!;
        (string? text, string? error) = HooksInstaller.Uninstall(installed);
        Assert.IsNull(error);
        Assert.IsFalse(HooksInstaller.IsInstalled(text));
        Assert.IsTrue(JsonNode.DeepEquals(JsonNode.Parse(Other), JsonNode.Parse(text!)));
    }

    [TestMethod]
    public void AMissingFileGetsOnlyTheHooks()
    {
        string text = HooksInstaller.Install(null, 47613, "a").Text!;
        Assert.HasCount(1, JsonNode.Parse(text)!.AsObject());
        Assert.AreEqual("{}", HooksInstaller.Uninstall(text).Text!.Trim());
    }

    [TestMethod]
    public void ABrokenFileIsNotTouched()
    {
        (string? text, string? error) = HooksInstaller.Install("{\n  \"hooks\": {\n", 47613, "a");
        Assert.IsNull(text);
        StringAssert.Contains(error, "触りませんでした");
        Assert.IsNull(HooksInstaller.Install("""{ "hooks": [] }""", 47613, "a").Text);
    }

    [TestMethod]
    public void TheStateSaysWhenTheTokenOrPortIsOld()
    {
        string installed = HooksInstaller.Install(Other, 47613, "tok").Text!;
        Assert.AreEqual(HooksFileState.NotInstalled, HooksInstaller.StateOf(Other, 47613, "tok"));
        Assert.AreEqual(HooksFileState.NotInstalled, HooksInstaller.StateOf(null, 47613, "tok"));
        Assert.AreEqual(HooksFileState.Current, HooksInstaller.StateOf(installed, 47613, "tok"));
        // #66: settings.json has the token of another copy of the app.
        Assert.AreEqual(HooksFileState.Stale, HooksInstaller.StateOf(installed, 47613, "other"));
        Assert.AreEqual(HooksFileState.Stale, HooksInstaller.StateOf(installed, 47614, "tok"));
        // Installing again with the current token makes it current, and keeps the other tool's hook.
        string repaired = HooksInstaller.Install(installed, 47613, "other").Text!;
        Assert.AreEqual(HooksFileState.Current, HooksInstaller.StateOf(repaired, 47613, "other"));
        Assert.Contains("other-tool notify", repaired);
    }

    [TestMethod]
    public void AMissingEventIsStale()
    {
        JsonObject root = JsonNode.Parse(HooksInstaller.Install(Other, 47613, "tok").Text!)!.AsObject();
        root["hooks"]!.AsObject().Remove("SessionEnd");
        Assert.AreEqual(HooksFileState.Stale, HooksInstaller.StateOf(root.ToJsonString(), 47613, "tok"));
    }

    /// <summary>#96: the text "/macropad-companion/" outside the hooks, such as a permission rule for a folder.</summary>
    [TestMethod]
    [DataRow("""{ "permissions": { "allow": ["Read(//c/Users/me/src/macropad-companion/**)"] } }""")]
    [DataRow("""{ "permissions": { "allow": ["Read(//c/x/macropad-companion/**)"] }, "hooks": { "Stop": [ { "hooks": [ { "type": "command", "command": "echo /macropad-companion/" } ] } ] } }""")]
    [DataRow("""{ "env": { "NOTE": "/macropad-companion/" }, "hooks": "broken" }""")]
    public void TheTextElsewhereIsNotTheHooks(string text)
    {
        Assert.IsFalse(HooksInstaller.IsInstalled(text));
        Assert.AreEqual(HooksFileState.NotInstalled, HooksInstaller.StateOf(text, 47613, "tok"));
    }

    [TestMethod]
    public void InstalledHooksNextToSuchTextAreFound()
    {
        string text = """{ "permissions": { "allow": ["Read(//c/x/macropad-companion/**)"] } }""";
        string installed = HooksInstaller.Install(text, 47613, "tok").Text!;
        Assert.IsTrue(HooksInstaller.IsInstalled(installed));
        Assert.AreEqual(HooksFileState.Current, HooksInstaller.StateOf(installed, 47613, "tok"));
        string removed = HooksInstaller.Uninstall(installed).Text!;
        Assert.IsFalse(HooksInstaller.IsInstalled(removed));
        StringAssert.Contains(removed, "Read(//c/x/macropad-companion/**)");
    }
}
