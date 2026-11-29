using MacropadCompanion.Core.Diagnostics;

namespace MacropadCompanion.Core.Tests;

[TestClass]
public sealed class LaunchHostTests
{
    const string ClaudeDesktop = @"C:\Program Files\WindowsApps\Claude_6.0.0.0_x64__abc\app\Claude.exe";

    // The chain seen on the owner's PC on 2026-11-29: app <- pwsh <- cmd <- claude-code <- Claude Desktop <- Explorer.
    static readonly Dictionary<int, int> Parents = new() { [10] = 11, [11] = 12, [12] = 13, [13] = 14, [14] = 15, [15] = 1 };
    static readonly Dictionary<int, string> Paths = new()
    {
        [11] = @"C:\Program Files\PowerShell\7\pwsh.exe",
        [12] = @"C:\WINDOWS\System32\cmd.exe",
        [13] = @"C:\Users\me\AppData\Local\Claude-Data\claude-code\claude.exe",
        [14] = ClaudeDesktop,
        [15] = @"C:\WINDOWS\Explorer.EXE",
    };

    static string? PathOf(int pid) => Paths.GetValueOrDefault(pid);

    [TestMethod]
    public void FindsClaudeDesktopAboveTheShell() =>
        Assert.AreEqual(ClaudeDesktop, LaunchHost.PackagedAncestor(10, Parents, PathOf));

    [TestMethod]
    public void AStartFromExplorerIsFine() =>
        Assert.IsNull(LaunchHost.PackagedAncestor(20, new Dictionary<int, int> { [20] = 15, [15] = 1 }, PathOf));

    [TestMethod]
    public void AnUnreadableParentIsPassedOver()
    {
        var parents = new Dictionary<int, int> { [30] = 31, [31] = 14, [14] = 0 };
        Assert.AreEqual(ClaudeDesktop, LaunchHost.PackagedAncestor(30, parents, PathOf));
    }

    [TestMethod]
    public void ALoopOfParentsEnds() =>
        Assert.IsNull(LaunchHost.PackagedAncestor(40, new Dictionary<int, int> { [40] = 41, [41] = 40 }, PathOf));

    [TestMethod]
    public void TheNameComesFromTheFolder()
    {
        // Windows gives the file name in lower case (seen on the owner's PC).
        Assert.AreEqual("Claude", LaunchHost.AppName(@"C:\Program Files\WindowsApps\Claude_6.28899.6.0_x64__pzs8sxrjxfjjc\app\claude.exe"));
        Assert.AreEqual("tool", LaunchHost.AppName(@"C:\Tools\tool.exe"));
    }

    [TestMethod]
    public void AStartFromWindowsTerminalIsFine()
    {
        // Windows Terminal is a Store-style app too, but the programs it starts are ordinary ones.
        const string Terminal = @"C:\Program Files\WindowsApps\Microsoft.WindowsTerminal_1.22.0.0_x64__8wekyb3d8bbwe\WindowsTerminal.exe";
        var parents = new Dictionary<int, int> { [50] = 51, [51] = 52, [52] = 15, [15] = 1 };
        string? PathOfWithTerminal(int pid) => pid switch { 51 => @"C:\Program Files\PowerShell\7\pwsh.exe", 52 => Terminal, _ => PathOf(pid) };
        Assert.AreEqual(Terminal, LaunchHost.PackagedAncestor(50, parents, PathOfWithTerminal));
        Assert.IsNull(LaunchHost.PackagedAncestor(50, parents, PathOfWithTerminal, LaunchHost.IsClaudeDesktop));
        Assert.AreEqual(ClaudeDesktop, LaunchHost.PackagedAncestor(10, Parents, PathOf, LaunchHost.IsClaudeDesktop));
    }

    [TestMethod]
    public void OnlyWindowsAppsCounts()
    {
        Assert.IsTrue(LaunchHost.IsPackaged(ClaudeDesktop));
        Assert.IsFalse(LaunchHost.IsPackaged(@"C:\Users\me\AppData\Local\Programs\macropad-companion\macropad-companion.exe"));
        Assert.IsFalse(LaunchHost.IsPackaged(null));
    }
}
