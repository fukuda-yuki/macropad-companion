using System.Diagnostics;
using System.Runtime.InteropServices;
using MacropadCompanion.Core.Config;
using MacropadCompanion.Native;

namespace MacropadCompanion.Apps;

/// <summary>What came of an action, in words for the owner.</summary>
/// <param name="Code">A short word for the log, such as "sent" or "draft", when "ok" or "failed" says too little. No text from other apps.</param>
internal sealed record ActionOutcome(bool Ok, string Message, string? Code = null)
{
    public static ActionOutcome Done(string message, string? code = null) => new(true, message, code);
    public static ActionOutcome Failed(string message, string? code = null) => new(false, message, code);
}

/// <summary>
/// Brings an app to the front, and starts it when it is not running (U1; requirement 03, chapter 3; D-014).
/// Does not move windows, does not switch virtual desktops, and does not get around the rules Windows
/// has for the foreground (no AttachThreadInput). Runs on the action thread.
/// </summary>
internal static class WindowActivator
{
    const int LaunchWaitMs = 20_000;
    const int FrontWaitMs = 1_000;

    /// <param name="starting">Called before an app is started, to tell the owner.</param>
    public static ActionOutcome BringToFront(Profile profile, BringToFrontAction action, Action<string> starting)
    {
        HashSet<uint> pids = WindowFinder.ProcessIds(profile);
        List<AppWindow> windows = WindowFinder.Windows(pids);
        IntPtr front = WindowFinder.ForegroundRoot();

        AppWindow? current = windows.FirstOrDefault(w => w.Handle == front);
        if (current is not null)
        {
            if (action.WhenFront == WhenFront.Nothing) return ActionOutcome.Done($"{profile.Name} は、もう前にあります");
            // The window at the bottom of the stack, so that pressing again goes round all windows.
            AppWindow? next = windows.LastOrDefault(w => w.Visible && !w.Cloaked && w.Handle != front);
            return next is null
                ? ActionOutcome.Done($"{profile.Name} のウィンドウは 1 つだけです")
                : Activate(next.Handle, profile.Name);
        }

        AppWindow? best = WindowFinder.Best(windows);
        if (best is not null) return Activate(best.Handle, profile.Name);

        if (!action.Launch)
            return ActionOutcome.Failed($"{profile.Name} は起動していません（起動するには、割り当てに \"launch\": true を書きます）");
        if (profile.Launch is null)
            return ActionOutcome.Failed($"{profile.Name} の起動のしかたが、設定にありません");

        starting($"{profile.Name} を起動しています");
        ActionOutcome? failed = Launch(profile.Launch, profile.Name);
        if (failed is not null) return failed;

        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < LaunchWaitMs)
        {
            Thread.Sleep(200);
            AppWindow? w = WindowFinder.Best(WindowFinder.Windows(WindowFinder.ProcessIds(profile)));
            if (w is not null && w.Visible)
            {
                if (WindowFinder.ForegroundRoot() == w.Handle) return ActionOutcome.Done($"{profile.Name} を起動しました");
                return Activate(w.Handle, profile.Name, launched: true);
            }
        }
        return ActionOutcome.Failed($"{profile.Name} を起動しましたが、20 秒たってもウィンドウが出ません");
    }

    /// <summary>Show the window if hidden or minimized, and bring it to the front. Tries twice.</summary>
    public static ActionOutcome Activate(IntPtr hwnd, string name, bool launched = false)
    {
        if (!NativeMethods.IsWindowVisible(hwnd)) NativeMethods.ShowWindow(hwnd, NativeMethods.SW_SHOW);
        if (NativeMethods.IsIconic(hwnd)) NativeMethods.ShowWindow(hwnd, NativeMethods.SW_RESTORE);
        for (int attempt = 1; attempt <= 2; attempt++)
        {
            NativeMethods.SetForegroundWindow(hwnd);
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < FrontWaitMs / 2)
            {
                if (WindowFinder.ForegroundRoot() == hwnd)
                    return ActionOutcome.Done(launched ? $"{name} を起動して、前に出しました" : $"{name} を前に出しました");
                Thread.Sleep(20);
            }
        }
        // Windows refused: the taskbar button flashes instead (SetForegroundWindow).
        return ActionOutcome.Failed($"{name} を前に出せませんでした。タスクバーのボタンが点滅していれば、押してください");
    }

    /// <summary>Start the app. Returns null when it started.</summary>
    static ActionOutcome? Launch(LaunchSpec launch, string name)
    {
        try
        {
            if (launch.AppId is not null)
            {
                var manager = (NativeMethods.IApplicationActivationManager)new NativeMethods.ApplicationActivationManager();
                try
                {
                    int hr = manager.ActivateApplication(launch.AppId, launch.Args, 0, out _);
                    return hr >= 0 ? null : ActionOutcome.Failed($"{name} を起動できませんでした。「launch」の「appId」を確かめてください（エラー 0x{hr:X8}）");
                }
                finally { Marshal.ReleaseComObject(manager); }
            }

            string path = Environment.ExpandEnvironmentVariables(launch.Path!);
            if (!File.Exists(path))
                return ActionOutcome.Failed($"{name} を起動できませんでした。「launch」の「path」の場所に exe がありません");
            var info = new ProcessStartInfo(path) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(path) ?? "" };
            if (launch.Args is not null) info.Arguments = launch.Args;
            using Process? p = Process.Start(info);
            // Let the new app take the front when its window appears (requirement 03, chapter 3.1).
            if (p is not null) NativeMethods.AllowSetForegroundWindow((uint)p.Id);
            return null;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or COMException or InvalidCastException)
        {
            return ActionOutcome.Failed($"{name} を起動できませんでした（{e.GetType().Name}）");
        }
    }
}
