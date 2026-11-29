using System.Diagnostics;
using System.Text;
using MacropadCompanion.Core.Config;
using MacropadCompanion.Native;

namespace MacropadCompanion.Apps;

/// <summary>A top-level window of an app.</summary>
internal sealed record AppWindow(IntPtr Handle, uint ProcessId, bool Visible, bool Cloaked, bool Minimized);

/// <summary>Finds the windows of the app of a profile (requirement 03, chapter 3.1).</summary>
internal static class WindowFinder
{
    /// <summary>The ids of the running processes that the profile matches.</summary>
    public static HashSet<uint> ProcessIds(Profile profile)
    {
        var ids = new HashSet<uint>();
        foreach (Process p in Process.GetProcesses())
        {
            using (p)
            {
                try
                {
                    if (profile.Matches(p.ProcessName)) ids.Add((uint)p.Id);
                }
                catch (InvalidOperationException) { } // the process has ended
            }
        }
        return ids;
    }

    /// <summary>
    /// The main windows of the processes, top of the stack first (the most recently used first).
    /// Only windows with a title and no owner count, so dialogs and tool windows are left out.
    /// </summary>
    public static List<AppWindow> Windows(IReadOnlySet<uint> processIds)
    {
        var list = new List<AppWindow>();
        if (processIds.Count == 0) return list;
        NativeMethods.EnumWindows((h, _) =>
        {
            NativeMethods.GetWindowThreadProcessId(h, out uint pid);
            if (!processIds.Contains(pid)) return true;
            if (NativeMethods.GetWindow(h, NativeMethods.GW_OWNER) != IntPtr.Zero) return true;
            if (NativeMethods.GetWindowTextLength(h) == 0) return true;
            list.Add(new AppWindow(h, pid, NativeMethods.IsWindowVisible(h), IsCloaked(h), NativeMethods.IsIconic(h)));
            return true;
        }, IntPtr.Zero);
        return list;
    }

    /// <summary>
    /// The window to bring to the front: a visible one on this virtual desktop, else a visible one on another
    /// virtual desktop (Windows switches to it), else a hidden one (the app was closed to the task tray).
    /// </summary>
    public static AppWindow? Best(List<AppWindow> windows) =>
        windows.FirstOrDefault(w => w.Visible && !w.Cloaked)
        ?? windows.FirstOrDefault(w => w.Visible)
        ?? windows.FirstOrDefault();

    /// <summary>The top-level window in front, without its owned dialogs.</summary>
    public static IntPtr ForegroundRoot()
    {
        IntPtr h = NativeMethods.GetForegroundWindow();
        return h == IntPtr.Zero ? h : NativeMethods.GetAncestor(h, NativeMethods.GA_ROOTOWNER);
    }

    public static uint ProcessIdOf(IntPtr hwnd)
    {
        NativeMethods.GetWindowThreadProcessId(hwnd, out uint pid);
        return pid;
    }

    public static string ClassName(IntPtr hwnd)
    {
        var sb = new StringBuilder(256);
        NativeMethods.GetClassName(hwnd, sb, sb.Capacity);
        return sb.ToString();
    }

    /// <summary>True for a window that is hidden by the window manager, such as one on another virtual desktop.</summary>
    static bool IsCloaked(IntPtr h) =>
        NativeMethods.DwmGetWindowAttribute(h, NativeMethods.DWMWA_CLOAKED, out int cloaked, sizeof(int)) == 0 && cloaked != 0;
}
