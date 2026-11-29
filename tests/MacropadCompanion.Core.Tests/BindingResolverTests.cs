using MacropadCompanion.Core.Bindings;
using MacropadCompanion.Core.Config;
using MacropadCompanion.Core.Input;

namespace MacropadCompanion.Core.Tests;

[TestClass]
public sealed class BindingResolverTests
{
    const string Text = """
        {
          "version": 1,
          "pad": { "inputs": { "a": "F13", "b": "F14", "c": "F15" } },
          "global": { "bindings": [
            { "input": "a", "action": { "type": "sendKeys", "keys": "Ctrl+A" } },
            { "input": "b", "action": { "type": "sendKeys", "keys": "Ctrl+B" } },
            { "input": "b", "on": "double", "action": { "type": "goToWaiting" } }
          ] },
          "profiles": [
            { "id": "claude", "match": { "process": ["claude.exe"] }, "focusInput": { "uia": { "controlType": "Edit" } }, "dictation": { "uia": { "controlType": "Button" } }, "bindings": [
              { "input": "a", "action": { "type": "focusInput" } },
              { "input": "b", "action": null },
              { "input": "c", "on": "hold", "action": { "type": "dictation" } }
            ] },
            { "id": "copilot", "match": { "process": ["github.exe", "Claude"] }, "bindings": [] }
          ]
        }
        """;

    static readonly AppConfig Config = Load();

    static AppConfig Load()
    {
        ConfigResult r = ConfigReader.Read(Text);
        Assert.IsTrue(r.Ok, string.Join("\n", r.Errors));
        return r.Config!;
    }

    [TestMethod]
    [DataRow("claude.exe")]
    [DataRow("claude")]
    [DataRow("CLAUDE.EXE")]
    public void ProfileMatchesTheProcessNameInAnyCase(string process) =>
        Assert.AreEqual("claude", BindingResolver.FindProfile(Config, process)!.Id);

    [TestMethod]
    public void TheFirstMatchingProfileWins() =>
        Assert.AreEqual("claude", BindingResolver.FindProfile(Config, "Claude.exe")!.Id);

    [TestMethod]
    public void ProfileBindingWinsOverTheCommonOne()
    {
        Resolution r = BindingResolver.Resolve(Config, "a", PressKind.Press, "claude.exe");
        Assert.AreEqual(BindingOrigin.Profile, r.Source);
        Assert.AreEqual("focusInput", r.Action!.Type);
    }

    [TestMethod]
    public void NullActionTurnsTheCommonBindingOff()
    {
        Resolution r = BindingResolver.Resolve(Config, "b", PressKind.Press, "claude.exe");
        Assert.AreEqual(BindingOrigin.TurnedOff, r.Source);
        Assert.IsNull(r.Action);
        // Only the press of b is turned off; the double press still uses the common binding.
        Assert.AreEqual("goToWaiting", BindingResolver.Resolve(Config, "b", PressKind.Double, "claude.exe").Action!.Type);
    }

    [TestMethod]
    public void ProfileWithoutTheBindingUsesTheCommonOne()
    {
        Resolution r = BindingResolver.Resolve(Config, "a", PressKind.Press, "github.exe");
        Assert.AreEqual("copilot", r.Profile!.Id);
        Assert.AreEqual(BindingOrigin.Global, r.Source);
        Assert.AreEqual("sendKeys", r.Action!.Type);
    }

    [TestMethod]
    [DataRow("notepad.exe")]
    [DataRow(null)]
    [DataRow("")]
    public void UnmatchedAppGetsOnlyTheCommonBindings(string? process)
    {
        Resolution r = BindingResolver.Resolve(Config, "a", PressKind.Press, process);
        Assert.IsNull(r.Profile);
        Assert.AreEqual(BindingOrigin.Global, r.Source);
        Assert.AreEqual(BindingOrigin.None, BindingResolver.Resolve(Config, "c", PressKind.Hold, process).Source);
    }

    [TestMethod]
    public void NoBinding() =>
        Assert.AreEqual(BindingOrigin.None, BindingResolver.Resolve(Config, "c", PressKind.Press, "claude.exe").Source);

    [TestMethod]
    public void HasBindingLooksInEveryList()
    {
        Assert.IsTrue(Config.HasBinding("c", PressKind.Hold));
        Assert.IsTrue(Config.HasBinding("b", PressKind.Double));
        Assert.IsFalse(Config.HasBinding("a", PressKind.Double));
    }
}
