using System.Runtime.InteropServices;
using System.Text;
using MacropadCompanion.Core.Diagnostics;
using static MacropadCompanion.Native.NativeMethods;

namespace MacropadCompanion.Apps;

/// <summary>Which app started this app, when it matters (#66). See <see cref="LaunchHost"/>.</summary>
internal static class LaunchContext
{
    /// <summary>
    /// The name of the Store-style app this app was started from, such as "Claude", or null.
    /// Read once at start. A failure to read gives null: the warning is a help, not a must.
    /// </summary>
    public static string? PackagedHost()
    {
        string? path = LaunchHost.PackagedAncestor(Environment.ProcessId, Parents(), ImagePath, LaunchHost.IsClaudeDesktop);
        return path is null ? null : LaunchHost.AppName(path);
    }

    internal static Dictionary<int, int> Parents()
    {
        var parents = new Dictionary<int, int>();
        IntPtr snapshot = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0);
        if (snapshot == INVALID_HANDLE_VALUE) return parents;
        try
        {
            var entry = new PROCESSENTRY32W { dwSize = (uint)Marshal.SizeOf<PROCESSENTRY32W>() };
            for (bool ok = Process32FirstW(snapshot, ref entry); ok; ok = Process32NextW(snapshot, ref entry))
                parents[(int)entry.th32ProcessID] = (int)entry.th32ParentProcessID;
        }
        finally
        {
            CloseHandle(snapshot);
        }
        return parents;
    }

    internal static string? ImagePath(int pid)
    {
        IntPtr process = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, (uint)pid);
        if (process == IntPtr.Zero) return null;
        try
        {
            var name = new StringBuilder(1024);
            uint size = (uint)name.Capacity;
            return QueryFullProcessImageNameW(process, 0, name, ref size) ? name.ToString(0, (int)size) : null;
        }
        finally
        {
            CloseHandle(process);
        }
    }
}
