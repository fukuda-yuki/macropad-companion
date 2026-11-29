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
}
