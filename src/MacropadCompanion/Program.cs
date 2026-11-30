using MacropadCompanion.Logging;
using MacropadCompanion.Native;
using MacropadCompanion.UI;

namespace MacropadCompanion;

internal static class Program
{
    /// <summary>True once the app has started to quit. An error after that is logged, but no dialog is shown.</summary>
    internal static volatile bool Exiting;

    [STAThread]
    static int Main()
    {
        // One app per signed-in user.
        using var mutex = new Mutex(initiallyOwned: true, @"Local\macropad-companion", out bool first);
        ApplicationConfiguration.Initialize();
        if (!first)
        {
            MessageBox.Show("macropad-companion は、もう動いています。タスクトレイのアイコンを見てください。",
                "macropad-companion", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return 1;
        }

        if (InsidePackage())
        {
            // #66: started from inside Claude Desktop (an MSIX app). Windows would save our files in Claude Desktop's
            // own folder, and would stop the app when Claude Desktop closes. Do not run like that.
            Log.Write("start", ("version", AppPaths.Version), ("result", "refused"), ("reason", "inside-package"));
            MessageBox.Show(
                "macropad-companion が、Claude Desktop などのアプリの中から起動されました。" + Environment.NewLine +
                "このままでは、設定が別の場所に保存され、そのアプリを閉じると一緒に止まります。" + Environment.NewLine + Environment.NewLine +
                "スタートメニュー、エクスプローラー、または Win+R から起動し直してください。",
                "macropad-companion", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return 2;
        }

        Application.ThreadException += (_, e) => Fail(e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Fail(e.ExceptionObject as Exception);
        using var app = new TrayApp();
        Application.Run(app);
        return 0;
    }

    /// <summary>
    /// True when this process runs as part of a packaged (MSIX) app, such as a child of Claude Desktop.
    /// A program started by Claude Code inside Claude Desktop gets no package name (GetCurrentPackageFullName
    /// gave 15700 there on the owner's PC), but its files are still moved and it still stops with Claude Desktop.
    /// So a parent process installed under WindowsApps counts too.
    /// </summary>
    static bool InsidePackage()
    {
        uint length = 0;
        if (NativeMethods.GetCurrentPackageFullName(ref length, IntPtr.Zero) != NativeMethods.APPMODEL_ERROR_NO_PACKAGE) return true;
        try { return Apps.LaunchContext.PackagedHost() is not null; }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or EntryPointNotFoundException) { return false; }
    }

    static void Fail(Exception? e)
    {
        // The type and the place only. The message could hold text from other apps.
        Log.Write("crash", ("type", e?.GetType().FullName), ("at", e?.TargetSite?.Name),
            ("in", e?.TargetSite?.DeclaringType?.FullName), ("own", e is null ? null : Actions.ActionRunner.OwnFrame(e)),
            ("exiting", Exiting));
        // While quitting, the owner has already chosen to stop the app; a dialog would only alarm them.
        if (Exiting) return;
        MessageBox.Show($"思わぬ誤りが起きました（{e?.GetType().Name}）。ログのフォルダに記録しました。",
            "macropad-companion", MessageBoxButtons.OK, MessageBoxIcon.Error);
    }
}
