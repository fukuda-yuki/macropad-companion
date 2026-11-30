using MacropadCompanion.Config;
using MacropadCompanion.Core.Config;

namespace MacropadCompanion.Windows.Tests;

[TestClass]
[DoNotParallelize]
public sealed class ConfigServiceTests
{
    string folder = "";

    [TestInitialize]
    public void Init()
    {
        folder = Path.Combine(Path.GetTempPath(), "macropad-companion-test-" + Guid.NewGuid().ToString("N"));
        Logging.Log.UseFolder(Path.Combine(folder, "logs"));
    }

    [TestCleanup]
    public void Cleanup()
    {
        try { Directory.Delete(folder, recursive: true); } catch (IOException) { }
    }

    [TestMethod]
    public void WritesTheSampleAndReadsIt() => Sta.Run(() =>
    {
        using var invoker = new Control();
        _ = invoker.Handle;
        using var service = new ConfigService(folder, a => invoker.BeginInvoke(a));
        service.Start();
        Assert.IsTrue(File.Exists(Path.Combine(folder, "config.jsonc")));
        Assert.IsTrue(File.Exists(Path.Combine(folder, "config.schema.json")));
        Assert.IsNotNull(service.Current, string.Join("\n", service.LastResult!.Errors));
        Assert.AreEqual(DefaultConfig.Text, File.ReadAllText(service.ConfigPath));
        Assert.IsEmpty(Directory.GetFiles(folder, "*.tmp-*"));
    });

    [TestMethod]
    public void DoesNotOverwriteTheOwnersFile() => Sta.Run(() =>
    {
        Directory.CreateDirectory(folder);
        string own = "{ \"version\": 1, \"pad\": { \"inputs\": { \"a\": \"F13\" } } }";
        File.WriteAllText(Path.Combine(folder, "config.jsonc"), own);
        using var invoker = new Control();
        _ = invoker.Handle;
        using var service = new ConfigService(folder, a => invoker.BeginInvoke(a));
        service.Start();
        Assert.AreEqual(own, File.ReadAllText(service.ConfigPath));
        Assert.HasCount(1, service.Current!.Pad.Inputs);
    });

    [TestMethod]
    public void ASavedFileIsReadAgainAndABadOneKeepsThePreviousSettings() => Sta.Run(() =>
    {
        using var invoker = new Control();
        _ = invoker.Handle;
        using var service = new ConfigService(folder, a => invoker.BeginInvoke(a));
        var results = new List<ConfigResult>();
        service.Loaded += (r, _) => results.Add(r);
        service.Start();
        AppConfig first = service.Current!;
        Assert.HasCount(1, results);

        // A typing mistake: the previous settings stay, and the error has its line.
        File.WriteAllText(service.ConfigPath, "{\n  \"version\": 1,\n  \"pda\": {}\n}");
        Assert.IsTrue(Sta.PumpUntil(() => results.Count >= 2, 5000), "the saved file was not read again");
        Sta.PumpUntil(() => false, 500); // let further events of the same save settle
        ConfigResult bad = results[^1];
        Assert.IsFalse(bad.Ok);
        Assert.IsTrue(bad.Errors.Any(e => e.Line == 3 && e.Text.Contains("「pad」ですか")), string.Join("\n", bad.Errors));
        Assert.AreSame(first, service.Current);

        // Fixed: the new settings replace the old ones.
        int before = results.Count;
        File.WriteAllText(service.ConfigPath, "{ \"version\": 1, \"pad\": { \"inputs\": { \"a\": \"F13\" } } }");
        Assert.IsTrue(Sta.PumpUntil(() => results.Count > before && results[^1].Ok, 5000), "the fixed file was not read again");
        Assert.HasCount(1, service.Current!.Pad.Inputs);
    });

    /// <summary>#84: the file was deleted, or moved out of the folder, while the app runs.</summary>
    [TestMethod]
    public void ADeletedFileComesBackInItsFirstForm() => Sta.Run(() =>
    {
        using var invoker = new Control();
        _ = invoker.Handle;
        using var service = new ConfigService(folder, a => invoker.BeginInvoke(a));
        service.Start();
        File.WriteAllText(service.ConfigPath, "{ \"version\": 1, \"pad\": { \"inputs\": { \"a\": \"F13\" } } }");
        Assert.IsTrue(Sta.PumpUntil(() => service.Current?.Pad.Inputs.Count == 1, 5000), "the owner's file was not read");

        File.Delete(service.ConfigPath);
        Assert.IsTrue(Sta.PumpUntil(() => File.Exists(service.ConfigPath) && service.Current?.Pad.Inputs.Count > 1, 5000),
            "the first form was not written back and read");
        Assert.AreEqual(DefaultConfig.Text, File.ReadAllText(service.ConfigPath));
        Assert.IsTrue(service.LastResult!.Ok, string.Join("\n", service.LastResult.Errors));
    });

    [TestMethod]
    public void SeveralWritesInAShortTimeAreReadOnce() => Sta.Run(() =>
    {
        using var invoker = new Control();
        _ = invoker.Handle;
        using var service = new ConfigService(folder, a => invoker.BeginInvoke(a));
        int loads = 0;
        service.Loaded += (_, _) => loads++;
        service.Start();
        for (int i = 0; i < 5; i++)
        {
            File.WriteAllText(service.ConfigPath, DefaultConfig.Text);
            Sta.PumpUntil(() => false, 30);
        }
        Sta.PumpUntil(() => false, 1500);
        Assert.AreEqual(2, loads, "one read at the start and one after the writes");
    });
}
