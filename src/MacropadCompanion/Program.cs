using MacropadCompanion.Logging;
using MacropadCompanion.UI;

namespace MacropadCompanion;

internal static class Program
{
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

        Application.ThreadException += (_, e) => Fail(e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Fail(e.ExceptionObject as Exception);
        using var app = new TrayApp();
        Application.Run(app);
        return 0;
    }

    static void Fail(Exception? e)
    {
        // The type and the place only. The message could hold text from other apps.
        Log.Write("crash", ("type", e?.GetType().FullName), ("at", e?.TargetSite?.Name));
        MessageBox.Show($"思わぬ誤りが起きました（{e?.GetType().Name}）。ログのフォルダに記録しました。",
            "macropad-companion", MessageBoxButtons.OK, MessageBoxIcon.Error);
    }
}
