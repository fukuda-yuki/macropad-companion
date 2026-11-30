using System.Diagnostics;

namespace MacropadCompanion.Setup;

/// <summary>
/// The files the app leaves on the PC, and their removal for "アンインストールの準備" (requirement 07, chapter 4.5).
/// Only files the app writes itself are deleted, by name. A folder is removed only when it is empty after that,
/// because the owner may keep other files there, such as a saved VIA layout (chapter 4.6).
/// The exe is never touched: the owner deletes it.
/// </summary>
internal static class LeftoverFiles
{
    /// <summary>Files that are useless without the app: the remembered effort levels and the hooks token.</summary>
    public static readonly string[] AlwaysDeleted = ["state.json", "secret.json"];

    /// <summary>Files the owner may want to keep. Deleted only when the owner says yes.</summary>
    public static readonly string[] OwnerFiles = ["config.jsonc", "config.schema.json", "app-settings.json", "config-*.jsonc.bak"];

    /// <summary>Delete the files that are useless without the app. Returns the names that could not be deleted.</summary>
    public static List<string> DeleteAppState(string settingsFolder) => Delete(settingsFolder, AlwaysDeleted);

    /// <summary>
    /// Delete the settings, the snippets, the logs and the copy of Claude's settings.json. Returns the names that
    /// could not be deleted.
    /// </summary>
    public static List<string> DeleteOwnerFiles(string settingsFolder, string logFolder, string claudeSettingsBackup)
    {
        List<string> failed = Delete(settingsFolder, OwnerFiles);
        failed.AddRange(Delete(logFolder, ["*.log"]));
        if (!TryDelete(claudeSettingsBackup)) failed.Add(Path.GetFileName(claudeSettingsBackup));
        RemoveIfEmpty(logFolder);
        RemoveIfEmpty(Path.GetDirectoryName(logFolder)!);
        RemoveIfEmpty(settingsFolder);
        return failed;
    }

    /// <summary>Open the folder of the exe in Explorer with the exe selected, so the owner can delete it.</summary>
    public static void ShowExe(string exe)
    {
        try { Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{exe}\"") { UseShellExecute = true })?.Dispose(); }
        catch (System.ComponentModel.Win32Exception) { }
    }

    static List<string> Delete(string folder, string[] patterns)
    {
        var failed = new List<string>();
        if (!Directory.Exists(folder)) return failed;
        foreach (string pattern in patterns)
        {
            IEnumerable<string> files;
            try { files = Directory.EnumerateFiles(folder, pattern, SearchOption.TopDirectoryOnly).ToList(); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { failed.Add(pattern); continue; }
            foreach (string file in files)
                if (!TryDelete(file)) failed.Add(Path.GetFileName(file));
        }
        return failed;
    }

    static bool TryDelete(string file)
    {
        // File.Delete throws when the folder is missing, and a missing file is already gone.
        try { if (File.Exists(file)) File.Delete(file); return true; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    static void RemoveIfEmpty(string folder)
    {
        try
        {
            if (Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any()) Directory.Delete(folder);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
