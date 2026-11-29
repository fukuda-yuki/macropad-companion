using MacropadCompanion.Core.Config;

namespace MacropadCompanion.Core.Tests;

[TestClass]
public sealed class BringToFrontConfigTests
{
    static string Config(string action, string launch = "\"launch\": { \"path\": \"%LOCALAPPDATA%\\\\Programs\\\\App\\\\app.exe\" },") => $$"""
        {
          "version": 1,
          "pad": { "inputs": { "front": "F17" } },
          "global": { "bindings": [
            { "input": "front", "action": {{action}} }
          ] },
          "profiles": [
            { "id": "app", "name": "App", "match": { "process": ["app.exe"] },
              {{launch}}
              "bindings": [] }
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
    public void ReadsTheItems()
    {
        ConfigResult r = ConfigReader.Read(Config("{ \"type\": \"bringToFront\", \"profile\": \"app\", \"launch\": true, \"whenFront\": \"nextWindow\" }"));
        Assert.IsTrue(r.Ok, string.Join("\n", r.Errors));
        var b = (BringToFrontAction)r.Config!.Global[0].Action!.Details!;
        Assert.AreEqual(new BringToFrontAction("app", true, WhenFront.NextWindow), b);
        Assert.AreEqual(new LaunchSpec("%LOCALAPPDATA%\\Programs\\App\\app.exe", null, null), r.Config.Profiles[0].Launch);
    }

    [TestMethod]
    public void DefaultsAreNoLaunchAndNothing()
    {
        var b = (BringToFrontAction)ConfigReader.Read(Config("{ \"type\": \"bringToFront\", \"profile\": \"app\" }")).Config!.Global[0].Action!.Details!;
        Assert.AreEqual(new BringToFrontAction("app", false, WhenFront.Nothing), b);
    }

    [TestMethod]
    public void UnknownProfileGetsASuggestion()
    {
        ConfigMessage e = SingleError(Config("{ \"type\": \"bringToFront\", \"profile\": \"apq\" }"));
        Assert.AreEqual(5, e.Line);
        StringAssert.Contains(e.Text, "「app」ですか");
    }

    [TestMethod]
    public void MissingProfileIsAnError() =>
        StringAssert.Contains(SingleError(Config("{ \"type\": \"bringToFront\" }")).Text, "「profile」");

    [TestMethod]
    public void UnknownItemGetsASuggestion() =>
        StringAssert.Contains(SingleError(Config("{ \"type\": \"bringToFront\", \"profile\": \"app\", \"lanch\": true }")).Text, "「launch」ですか");

    [TestMethod]
    public void WrongWhenFrontIsAnError() =>
        StringAssert.Contains(SingleError(Config("{ \"type\": \"bringToFront\", \"profile\": \"app\", \"whenFront\": \"next\" }")).Text, "nextWindow");

    [TestMethod]
    public void LaunchMustBeTrueOrFalse() =>
        StringAssert.Contains(SingleError(Config("{ \"type\": \"bringToFront\", \"profile\": \"app\", \"launch\": \"yes\" }")).Text, "true か false");

    [TestMethod]
    public void LaunchNeedsAWayToStart() =>
        StringAssert.Contains(SingleError(Config("{ \"type\": \"bringToFront\", \"profile\": \"app\", \"launch\": true }", launch: "")).Text, "起動のしかた");

    [TestMethod]
    public void LaunchTakesPathOrAppIdButNotBoth()
    {
        StringAssert.Contains(SingleError(Config("{ \"type\": \"bringToFront\", \"profile\": \"app\" }",
            "\"launch\": { \"path\": \"a.exe\", \"appId\": \"x!y\" },")).Text, "どちらか 1 つ");
        StringAssert.Contains(SingleError(Config("{ \"type\": \"bringToFront\", \"profile\": \"app\" }",
            "\"launch\": { },")).Text, "どちらか 1 つ");
        ConfigResult r = ConfigReader.Read(Config("{ \"type\": \"bringToFront\", \"profile\": \"app\", \"launch\": true }",
            "\"launch\": { \"appId\": \"Vendor.App_abc!App\", \"args\": \"--x\" },"));
        Assert.IsTrue(r.Ok, string.Join("\n", r.Errors));
        Assert.AreEqual(new LaunchSpec(null, "Vendor.App_abc!App", "--x"), r.Config!.Profiles[0].Launch);
    }

    [TestMethod]
    public void OtherActionTypesHaveNoDetailsYet()
    {
        ConfigResult r = ConfigReader.Read(Config("{ \"type\": \"goToWaiting\" }"));
        Assert.IsTrue(r.Ok);
        Assert.IsNull(r.Config!.Global[0].Action!.Details);
    }
}
