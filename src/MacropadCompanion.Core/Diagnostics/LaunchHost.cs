namespace MacropadCompanion.Core.Diagnostics;

/// <summary>
/// Finds out whether the app was started from inside a Store-style (MSIX) app such as Claude Desktop (#66).
/// Such a start has two effects the owner does not see: Windows writes the app's files under %APPDATA% and
/// %LOCALAPPDATA% into that app's own folder, and closing that app stops this app too.
/// Windows does not give the started process a package name (GetCurrentPackageFullName fails), so the check
/// walks up the parent processes and looks for one installed under "WindowsApps".
/// </summary>
public static class LaunchHost
{
    const int MaxDepth = 16;

    /// <summary>The path of the nearest parent process that is a Store-style app, or null.</summary>
    /// <param name="self">The id of this process.</param>
    /// <param name="parents">The parent id of each running process.</param>
    /// <param name="pathOf">The program file of a process, or null when it cannot be read.</param>
    /// <param name="match">Which Store-style apps count; all of them when null.</param>
    public static string? PackagedAncestor(int self, IReadOnlyDictionary<int, int> parents, Func<int, string?> pathOf,
        Func<string, bool>? match = null)
    {
        var seen = new HashSet<int> { self };
        int pid = self;
        for (int i = 0; i < MaxDepth && parents.TryGetValue(pid, out int parent) && parent != 0 && seen.Add(parent); i++)
        {
            string? path = pathOf(parent);
            if (IsPackaged(path) && (match is null || match(path!))) return path;
            pid = parent;
        }
        return null;
    }

    /// <summary>
    /// True for Claude Desktop. Only Claude Desktop is known to move the files of the programs it starts (#66).
    /// Other Store-style apps such as Windows Terminal start ordinary programs, so a start from them is fine.
    /// </summary>
    public static bool IsClaudeDesktop(string path) => IsPackaged(path) && AppName(path) == "Claude";

    /// <summary>
    /// The name to show for a Store-style app: the start of its folder under WindowsApps ("Claude" from
    /// "Claude_6.28899.6.0_x64__pzs8sxrjxfjjc"). Windows gives the file name in lower case, so the folder is better.
    /// </summary>
    public static string AppName(string path)
    {
        const string Apps = @"\WindowsApps\";
        int at = path.IndexOf(Apps, StringComparison.OrdinalIgnoreCase);
        if (at >= 0)
        {
            string folder = path[(at + Apps.Length)..].Split('\\')[0];
            string name = folder.Split('_')[0];
            if (name.Length > 0) return name;
        }
        // Windows paths on any OS (the tests run on Linux too): cut at the last backslash and the last dot.
        string file = path[(path.LastIndexOfAny(['\\', '/']) + 1)..];
        int dot = file.LastIndexOf('.');
        return dot > 0 ? file[..dot] : file;
    }

    /// <summary>True for a program installed as a Store-style app (under C:\Program Files\WindowsApps).</summary>
    public static bool IsPackaged(string? path) =>
        path is not null && path.Contains(@"\WindowsApps\", StringComparison.OrdinalIgnoreCase);
}
