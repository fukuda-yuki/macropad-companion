using System.Text.RegularExpressions;

namespace MacropadCompanion.Core.Tests;

/// <summary>
/// Checks the source for things the app must not do (requirement 06, chapter 2; design 01, chapter 10):
/// no global keyboard hooks, no raw input, no writing into other processes, no outbound network.
/// </summary>
[TestClass]
public sealed partial class RulesTests
{
    static readonly string[] Forbidden =
    [
        "SetWindowsHookEx", "RegisterRawInputDevices", "WriteProcessMemory", "CreateRemoteThread",
        "HttpClient", "WebClient", "WebRequest", "System.Net.Http",
        // The hooks receiver listens on 127.0.0.1 only (D-008).
        "IPAddress.Any", "IPAddress.IPv6Any", "HttpListener",
    ];

    static string RepoRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "AGENTS.md"))) dir = Path.GetDirectoryName(dir);
        return dir ?? throw new InvalidOperationException("The repository root was not found.");
    }

    static IEnumerable<(string Path, string Code)> Sources()
    {
        string src = Path.Combine(RepoRoot(), "src");
        foreach (string file in Directory.EnumerateFiles(src, "*.cs", SearchOption.AllDirectories))
        {
            if (file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")) continue;
            yield return (Path.GetRelativePath(src, file), StripComments(File.ReadAllText(file)));
        }
    }

    static string StripComments(string code) => Comments().Replace(code, "");

    [GeneratedRegex(@"//[^\n]*|/\*.*?\*/", RegexOptions.Singleline)]
    private static partial Regex Comments();

    [TestMethod]
    public void TheSourceIsFound() => Assert.IsGreaterThan(5, Sources().Count());

    [TestMethod]
    public void NoForbiddenApis()
    {
        var found = Sources()
            .SelectMany(s => Forbidden.Where(f => s.Code.Contains(f, StringComparison.Ordinal)).Select(f => $"{s.Path}: {f}"))
            .ToList();
        Assert.IsEmpty(found, string.Join("\n", found));
    }

    [TestMethod]
    public void GetAsyncKeyStateIsInOneFileAtMost()
    {
        var files = Sources().Where(s => s.Code.Contains("GetAsyncKeyState", StringComparison.Ordinal)).Select(s => s.Path).ToList();
        Assert.IsLessThanOrEqualTo(1, files.Count, string.Join("\n", files));
    }

    [TestMethod]
    public void CoreDoesNotCallWindows()
    {
        var found = Sources()
            .Where(s => s.Path.StartsWith("MacropadCompanion.Core", StringComparison.Ordinal))
            .Where(s => s.Code.Contains("DllImport", StringComparison.Ordinal) || s.Code.Contains("LibraryImport", StringComparison.Ordinal))
            .Select(s => s.Path).ToList();
        Assert.IsEmpty(found, string.Join("\n", found));
    }

    [TestMethod]
    public void TheAppAsksForNoAdministratorRights()
    {
        string manifest = File.ReadAllText(Path.Combine(RepoRoot(), "src", "MacropadCompanion", "app.manifest"));
        StringAssert.Contains(manifest, "level=\"asInvoker\"");
        Assert.DoesNotContain("requireAdministrator", manifest);
    }
}
