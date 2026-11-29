using MacropadCompanion.Native;

namespace MacropadCompanion.Apps;

/// <summary>
/// Tells when the foreground app changes, for the display only (requirement 03, chapter 2.4).
/// The keys never use this: they ask for the foreground when they arrive. Checks again every 2 seconds
/// in case an event is lost. The taskbar, the Start menu and similar windows are skipped (chapter 2.3).
/// Create it on the UI thread.
/// </summary>
internal sealed class ForegroundWatcher : IDisposable
{
    static readonly HashSet<string> ShellClasses = new(StringComparer.Ordinal)
    {
        "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "Progman", "WorkerW", "MultitaskingViewFrame",
        "XamlExplorerHostIslandWindow", "Windows.UI.Core.CoreWindow", "NotifyIconOverflowWindow",
        "TopLevelWindowForOverflowXamlIsland", "ForegroundStaging",
    };

    readonly NativeMethods.WinEventProc callback; // kept, so the delegate is not collected
    readonly IntPtr hook;
    readonly System.Windows.Forms.Timer timer = new() { Interval = 2000 };
    string? last;

    /// <summary>The process name of the new foreground app, such as "claude.exe", or null when it cannot be read.</summary>
    public event Action<string?>? Changed;

    public ForegroundWatcher()
    {
        callback = (_, _, _, _, _, _, _) => Check();
        hook = NativeMethods.SetWinEventHook(NativeMethods.EVENT_SYSTEM_FOREGROUND, NativeMethods.EVENT_SYSTEM_FOREGROUND,
            IntPtr.Zero, callback, 0, 0, NativeMethods.WINEVENT_OUTOFCONTEXT | NativeMethods.WINEVENT_SKIPOWNPROCESS);
        timer.Tick += (_, _) => Check();
        timer.Start();
    }

    public string? Current => last;

    public void Check()
    {
        IntPtr h = NativeMethods.GetForegroundWindow();
        if (h == IntPtr.Zero || ShellClasses.Contains(WindowFinder.ClassName(h))) return;
        if (WindowFinder.ProcessIdOf(h) == (uint)Environment.ProcessId) return;
        string? name = Foreground.ProcessName();
        if (name == last) return;
        last = name;
        Changed?.Invoke(name);
    }

    public void Dispose()
    {
        timer.Dispose();
        if (hook != IntPtr.Zero) NativeMethods.UnhookWinEvent(hook);
    }
}
