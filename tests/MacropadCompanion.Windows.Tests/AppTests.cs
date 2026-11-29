using System.Diagnostics;
using System.Reflection;

namespace MacropadCompanion.Windows.Tests;

[TestClass]
public sealed class AppTests
{
    static readonly Assembly App = typeof(AppPaths).Assembly;

    [TestMethod]
    public void TheAppHasAVersion()
    {
        string? v = App.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        Assert.IsNotNull(v);
        StringAssert.Matches(v, new System.Text.RegularExpressions.Regex(@"^\d+\.\d+\.\d+"));
        Assert.AreEqual(v.Split('+')[0], AppPaths.Version);
        FileVersionInfo info = FileVersionInfo.GetVersionInfo(App.Location);
        Assert.AreEqual("macropad-companion", info.ProductName);
    }

    [TestMethod]
    public void TheIconIsInside()
    {
        using Stream? s = App.GetManifestResourceStream("MacropadCompanion.app.ico");
        Assert.IsNotNull(s);
        Assert.IsGreaterThan(1000, s.Length);
    }

    [TestMethod]
    public void TheSettingsAreInAppDataAndTheLogsInLocalAppData()
    {
        StringAssert.StartsWith(AppPaths.SettingsFolder, Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData));
        StringAssert.StartsWith(AppPaths.LogFolder, Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
    }
}
