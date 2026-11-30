using Microsoft.Win32;
using MacropadCompanion.Logging;

namespace MacropadCompanion.Setup;

/// <summary>Whether the app starts when the owner signs in to Windows.</summary>
internal enum StartupState
{
    /// <summary>No entry, or the owner turned it off in Task Manager.</summary>
    Off,
    /// <summary>The entry starts this exe.</summary>
    On,
    /// <summary>The entry starts an exe in another place (the exe was moved). Choosing the item again fixes it.</summary>
    OtherPlace,
}

/// <summary>
/// The value under HKCU\...\Run that starts the app at sign-in (requirement 07, chapter 4.2; D-008, D-016).
/// Only when the owner chooses it in the tray menu. No startup folder, no scheduled task.
/// </summary>
internal sealed class StartupEntry(string runKey, string approvedKey, string valueName)
{
    public const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";

    /// <summary>Where Task Manager keeps "Disabled" for the startup apps of the user.</summary>
    public const string ApprovedKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";

    public static StartupEntry Default { get; } = new(RunKeyPath, ApprovedKeyPath, AppPaths.Name);

    /// <summary>The exe that runs now.</summary>
    public static string CurrentExe => Environment.ProcessPath ?? Application.ExecutablePath;

    public static string CommandFor(string exe) => $"\"{exe}\"";

    public StartupState StateFor(string exe)
    {
        try
        {
            using RegistryKey? run = Registry.CurrentUser.OpenSubKey(runKey);
            if (run?.GetValue(valueName) is not string command) return StartupState.Off;
            if (DisabledInTaskManager()) return StartupState.Off;
            return SamePath(Unquote(command), exe) ? StartupState.On : StartupState.OtherPlace;
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return StartupState.Off;
        }
    }

    /// <summary>Start this exe at sign-in. Returns null when done, or the problem.</summary>
    public string? Enable(string exe)
    {
        try
        {
            using (RegistryKey run = Registry.CurrentUser.CreateSubKey(runKey, writable: true))
                run.SetValue(valueName, CommandFor(exe), RegistryValueKind.String);
            // When the owner turned it off in Task Manager before, Windows would still skip it. The owner asked for it now.
            using (RegistryKey? approved = Registry.CurrentUser.OpenSubKey(approvedKey, writable: true))
                approved?.DeleteValue(valueName, throwOnMissingValue: false);
            Log.Write("startup", ("change", "on"), ("result", "ok"));
            return null;
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            Log.Write("startup", ("change", "on"), ("result", "failed"), ("type", e.GetType().Name));
            return $"サインインのときの起動を入れられませんでした（{e.GetType().Name}）";
        }
    }

    /// <summary>Do not start at sign-in. Removes only the app's own values. Returns null when done, or the problem.</summary>
    public string? Disable()
    {
        try
        {
            using (RegistryKey? run = Registry.CurrentUser.OpenSubKey(runKey, writable: true))
                run?.DeleteValue(valueName, throwOnMissingValue: false);
            using (RegistryKey? approved = Registry.CurrentUser.OpenSubKey(approvedKey, writable: true))
                approved?.DeleteValue(valueName, throwOnMissingValue: false);
            Log.Write("startup", ("change", "off"), ("result", "ok"));
            return null;
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            Log.Write("startup", ("change", "off"), ("result", "failed"), ("type", e.GetType().Name));
            return $"サインインのときの起動を外せませんでした（{e.GetType().Name}）";
        }
    }

    /// <summary>
    /// Task Manager writes 12 bytes; the first byte is even (2) when the app may start, odd (3) when it is turned off.
    /// </summary>
    bool DisabledInTaskManager()
    {
        using RegistryKey? approved = Registry.CurrentUser.OpenSubKey(approvedKey);
        return approved?.GetValue(valueName) is byte[] { Length: > 0 } flags && (flags[0] & 1) == 1;
    }

    static string Unquote(string command)
    {
        command = command.Trim();
        if (command.StartsWith('"'))
        {
            int end = command.IndexOf('"', 1);
            return end > 0 ? command[1..end] : command.Trim('"');
        }
        return command;
    }

    static bool SamePath(string a, string b)
    {
        try { return string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase); }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { return false; }
    }
}
