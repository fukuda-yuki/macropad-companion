using Microsoft.Win32;
using MacropadCompanion.Setup;

namespace MacropadCompanion.Windows.Tests;

/// <summary>The sign-in start and "アンインストールの準備" (#87). The registry tests use a test key, never the real Run key.</summary>
[TestClass]
[DoNotParallelize]
public sealed class SetupTests
{
    string root = "";
    string folder = "";

    [TestInitialize]
    public void Init()
    {
        string id = Guid.NewGuid().ToString("N");
        root = @"Software\macropad-companion-test-" + id;
        folder = Path.Combine(Path.GetTempPath(), "macropad-companion-test-" + id);
        Directory.CreateDirectory(folder);
        Logging.Log.UseFolder(Path.Combine(folder, "testlogs"));
    }

    [TestCleanup]
    public void Cleanup()
    {
        Registry.CurrentUser.DeleteSubKeyTree(root, throwOnMissingSubKey: false);
        try { Directory.Delete(folder, recursive: true); } catch (IOException) { }
    }

    StartupEntry Entry() => new(root + @"\Run", root + @"\Approved", "macropad-companion");

    [TestMethod]
    public void StartupGoesInAndOut()
    {
        string exe = @"C:\Users\someone\AppData\Local\Programs\macropad-companion\macropad-companion.exe";
        StartupEntry entry = Entry();
        Assert.AreEqual(StartupState.Off, entry.StateFor(exe));

        Assert.IsNull(entry.Enable(exe));
        Assert.AreEqual(StartupState.On, entry.StateFor(exe));
        using (RegistryKey run = Registry.CurrentUser.OpenSubKey(root + @"\Run")!)
            Assert.AreEqual("\"" + exe + "\"", run.GetValue("macropad-companion"));

        Assert.IsNull(entry.Disable());
        Assert.AreEqual(StartupState.Off, entry.StateFor(exe));
    }

    [TestMethod]
    public void AnotherValueInTheRunKeyStays()
    {
        using (RegistryKey run = Registry.CurrentUser.CreateSubKey(root + @"\Run"))
            run.SetValue("OtherApp", "\"C:\\other.exe\"");
        StartupEntry entry = Entry();
        entry.Enable(@"C:\a\macropad-companion.exe");
        entry.Disable();
        using RegistryKey after = Registry.CurrentUser.OpenSubKey(root + @"\Run")!;
        Assert.AreEqual("\"C:\\other.exe\"", after.GetValue("OtherApp"));
        Assert.IsNull(after.GetValue("macropad-companion"));
    }

    [TestMethod]
    public void AMovedExeIsShownAndFixed()
    {
        StartupEntry entry = Entry();
        entry.Enable(@"C:\old\macropad-companion.exe");
        Assert.AreEqual(StartupState.OtherPlace, entry.StateFor(@"C:\new\macropad-companion.exe"));
        entry.Enable(@"C:\new\macropad-companion.exe");
        Assert.AreEqual(StartupState.On, entry.StateFor(@"C:\NEW\macropad-companion.exe"));
    }

    [TestMethod]
    public void TurnedOffInTaskManagerCountsAsOffAndEnableTurnsItOn()
    {
        string exe = @"C:\a\macropad-companion.exe";
        StartupEntry entry = Entry();
        entry.Enable(exe);
        using (RegistryKey approved = Registry.CurrentUser.CreateSubKey(root + @"\Approved"))
            approved.SetValue("macropad-companion", new byte[] { 3, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }, RegistryValueKind.Binary);
        Assert.AreEqual(StartupState.Off, entry.StateFor(exe));

        entry.Enable(exe);
        Assert.AreEqual(StartupState.On, entry.StateFor(exe));
    }

    [TestMethod]
    public void UninstallDeletesOnlyTheAppsFiles()
    {
        string settings = Path.Combine(folder, "Roaming", "macropad-companion");
        string logs = Path.Combine(folder, "Local", "macropad-companion", "logs");
        Directory.CreateDirectory(settings);
        Directory.CreateDirectory(logs);
        foreach (string name in new[] { "config.jsonc", "config.schema.json", "app-settings.json", "state.json", "secret.json", "config-20261201-010203.jsonc.bak", "kb16-layout.json" })
            File.WriteAllText(Path.Combine(settings, name), "{}");
        File.WriteAllText(Path.Combine(logs, "2026-12-01.log"), "x");
        string backup = Path.Combine(folder, "settings.json.macropad-companion.bak");
        File.WriteAllText(backup, "{}");

        CollectionAssert.AreEqual(new List<string>(), LeftoverFiles.DeleteAppState(settings));
        Assert.IsFalse(File.Exists(Path.Combine(settings, "secret.json")));
        Assert.IsFalse(File.Exists(Path.Combine(settings, "state.json")));
        Assert.IsTrue(File.Exists(Path.Combine(settings, "config.jsonc")));

        CollectionAssert.AreEqual(new List<string>(), LeftoverFiles.DeleteOwnerFiles(settings, logs, backup));
        // The owner's own file (a saved VIA layout) stays, and so does its folder.
        CollectionAssert.AreEqual(new[] { "kb16-layout.json" }, Directory.GetFiles(settings).Select(Path.GetFileName).ToArray());
        Assert.IsFalse(Directory.Exists(Path.Combine(folder, "Local", "macropad-companion")));
        Assert.IsFalse(File.Exists(backup));
    }

    [TestMethod]
    public void UninstallWithoutFilesDoesNothing()
    {
        string missing = Path.Combine(folder, "missing");
        CollectionAssert.AreEqual(new List<string>(), LeftoverFiles.DeleteAppState(missing));
        CollectionAssert.AreEqual(new List<string>(), LeftoverFiles.DeleteOwnerFiles(missing, Path.Combine(missing, "logs"), Path.Combine(missing, "x.bak")));
    }
}
