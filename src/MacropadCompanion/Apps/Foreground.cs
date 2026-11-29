using System.Diagnostics;
using MacropadCompanion.Native;

namespace MacropadCompanion.Apps;

/// <summary>The foreground window and its process (design 01, chapter 2.2).</summary>
internal static class Foreground
{
    /// <summary>The file name of the foreground process, such as "claude.exe", or null when it cannot be read.</summary>
    public static string? ProcessName()
    {
        IntPtr hwnd = NativeMethods.GetForegroundWindow();
        if (hwnd == IntPtr.Zero) return null;
        NativeMethods.GetWindowThreadProcessId(hwnd, out uint pid);
        if (pid == 0) return null;
        try
        {
            using Process p = Process.GetProcessById((int)pid);
            return p.ProcessName + ".exe";
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return null;
        }
    }
}
