using System.Text;
using MacropadCompanion.Core.Status;
using MacropadCompanion.Logging;

namespace MacropadCompanion.Hooks;

/// <summary>
/// Puts the app's hooks into %USERPROFILE%\.claude\settings.json, or takes them out (research 05, chapter 4.3).
/// Only when the owner chooses it in the tray menu. The file before the change is kept next to it, and it is
/// written through a temporary file and a rename. A broken file is not touched.
/// </summary>
internal static class ClaudeHooksFile
{
    public static string SettingsPath { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude", "settings.json");

    public static string BackupPath => SettingsPath + ".macropad-companion.bak";

    public static bool IsInstalled()
    {
        try { return File.Exists(SettingsPath) && HooksInstaller.IsInstalled(File.ReadAllText(SettingsPath)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>Whether the app's hooks are there and carry this port and token (#66).</summary>
    public static HooksFileState State(int port, string token)
    {
        try { return File.Exists(SettingsPath) ? HooksInstaller.StateOf(File.ReadAllText(SettingsPath), port, token) : HooksFileState.NotInstalled; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return HooksFileState.NotInstalled; }
    }

    /// <summary>Write the app's hooks again with this port and token. Only for hooks the owner already installed (D-036).</summary>
    public static string? Repair(int port, string token) => Change(text => HooksInstaller.Install(text, port, token), "repair");

    /// <summary>Returns null when done, or the problem.</summary>
    public static string? Install(int port, string token) => Change(text => HooksInstaller.Install(text, port, token), "install");

    public static string? Uninstall() => Change(HooksInstaller.Uninstall, "uninstall");

    static string? Change(Func<string?, (string? Text, string? Error)> change, string what)
    {
        string tmp = SettingsPath + ".tmp-" + Guid.NewGuid().ToString("N");
        try
        {
            string? before = File.Exists(SettingsPath) ? File.ReadAllText(SettingsPath) : null;
            (string? after, string? error) = change(before);
            if (after is null) return error;
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
            if (before is not null) File.WriteAllText(BackupPath, before, new UTF8Encoding(false));
            File.WriteAllText(tmp, after, new UTF8Encoding(false));
            File.Move(tmp, SettingsPath, overwrite: true);
            Log.Write("hooks-file", ("change", what), ("result", "ok"));
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Write("hooks-file", ("change", what), ("result", "failed"), ("type", e.GetType().Name));
            return $"settings.json を書き換えられませんでした（{e.GetType().Name}）";
        }
        finally
        {
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch (IOException) { }
        }
    }
}
