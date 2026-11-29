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
    public void CheckTellsMissingCurrentAndStale()
    {
        Assert.AreEqual(HooksState.None, HooksInstaller.Check(null, 47613, "a"));
        Assert.AreEqual(HooksState.None, HooksInstaller.Check(Other, 47613, "a"));
        string installed = HooksInstaller.Install(Other, 47613, "a").Text!;
        Assert.AreEqual(HooksState.Current, HooksInstaller.Check(installed, 47613, "a"));
        // #66: the hooks were written by a copy of the app with another token.
        Assert.AreEqual(HooksState.Stale, HooksInstaller.Check(installed, 47613, "b"));
        Assert.AreEqual(HooksState.Stale, HooksInstaller.Check(installed, 47614, "a"));
        // Installing again with the current token makes them current.
        string again = HooksInstaller.Install(installed, 47613, "b").Text!;
        Assert.AreEqual(HooksState.Current, HooksInstaller.Check(again, 47613, "b"));
    }

    [TestMethod]
    public void CheckFindsAMissingOrDoubledEvent()
    {
        JsonObject root = JsonNode.Parse(HooksInstaller.Install(null, 47613, "a").Text!)!.AsObject();
        JsonObject hooks = root["hooks"]!.AsObject();
        hooks.Remove("SessionEnd");
        Assert.AreEqual(HooksState.Stale, HooksInstaller.Check(root.ToJsonString(), 47613, "a"));

        root = JsonNode.Parse(HooksInstaller.Install(null, 47613, "a").Text!)!.AsObject();
        JsonArray stop = root["hooks"]!["Stop"]!.AsArray();
        stop.Add(stop[0]!.DeepClone());
        Assert.AreEqual(HooksState.Stale, HooksInstaller.Check(root.ToJsonString(), 47613, "a"));
    }

    [TestMethod]
    public void CheckCallsABrokenFileWithOurHooksStale()
    {
        // Install will refuse to touch it and say why, so the menu offers to fix it and the owner sees the reason.
        Assert.AreEqual(HooksState.Stale, HooksInstaller.Check("{ \"x\": \"/macropad-companion/\" ", 47613, "a"));
    }

    [TestMethod]
    public void ABrokenFileIsNotTouched()
    {
        (string? text, string? error) = HooksInstaller.Install("{\n  \"hooks\": {\n", 47613, "a");
        Assert.IsNull(text);
        StringAssert.Contains(error, "触りませんでした");
        Assert.IsNull(HooksInstaller.Install("""{ "hooks": [] }""", 47613, "a").Text);
    }
}
