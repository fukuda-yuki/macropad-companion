using System.Diagnostics;
using MacropadCompanion.Config;
using MacropadCompanion.Core.Config;
using MacropadCompanion.Logging;

namespace MacropadCompanion.UI;

/// <summary>The task tray icon and its menu (design 01, chapter 7). Owns the app while it runs.</summary>
internal sealed class TrayApp : ApplicationContext
{
    readonly Control invoker = new();
    readonly NotifyIcon tray;
    readonly ConfigService config;
    readonly AppController app;
    readonly Apps.ForegroundWatcher foreground = new();
    DiagnosticsWindow? diagnostics;
    SettingsWindow? settings;

    public static Icon AppIcon { get; } = LoadIcon();

    public TrayApp()
    {
        _ = invoker.Handle; // create the handle, so BeginInvoke works from other threads
        Action<Action> post = a => { if (!invoker.IsDisposed) invoker.BeginInvoke(a); };
        config = new ConfigService(AppPaths.SettingsFolder, post);
        app = new AppController(config, post);

        var menu = new ContextMenuStrip();
        menu.Items.Add(new ToolStripMenuItem($"macropad-companion {AppPaths.Version}") { Enabled = false });
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("設定（決まり文句）", null, (_, _) => ShowSettings());
        menu.Items.Add("直近の入力を見る", null, (_, _) => ShowDiagnostics());
        menu.Items.Add("設定ファイルを開く", null, (_, _) => Open(config.ConfigPath));
        menu.Items.Add("設定を読み直す", null, (_, _) => config.Reload());
        menu.Items.Add("設定のフォルダを開く", null, (_, _) => Open(AppPaths.SettingsFolder));
        menu.Items.Add("ログのフォルダを開く", null, (_, _) => { Directory.CreateDirectory(AppPaths.LogFolder); Open(AppPaths.LogFolder); });
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("終了", null, (_, _) => ExitThread());

        tray = new NotifyIcon
        {
            Icon = AppIcon,
            Text = "macropad-companion",
            ContextMenuStrip = menu,
            Visible = true,
        };
        tray.DoubleClick += (_, _) => ShowDiagnostics();
        tray.BalloonTipClicked += (_, _) => ShowDiagnostics();

        bool first = true;
        config.Loaded += (result, _) => { Notify(result, first); first = false; };
        app.HotkeysChanged += NotifyHotkeys;
        app.Notice += (text, failure) => Balloon(failure ? "うまくいきませんでした" : "macropad-companion", text, failure ? ToolTipIcon.Warning : ToolTipIcon.Info);
        foreground.Changed += _ => ShowProfile();
        config.Loaded += (_, _) => ShowProfile();
        foreground.Check();

        Log.DeleteOld();
        Log.Write("start", ("version", AppPaths.Version));
        config.Start();
    }

    void Notify(ConfigResult result, bool first)
    {
        if (!result.Ok)
        {
            string head = config.Current is null ? "設定に誤りがあります。割り当てなしで動いています。" : "設定に誤りがあります。前の設定のまま動いています。";
            Balloon("設定の誤り", head + Environment.NewLine + Summary(result.Errors), ToolTipIcon.Warning);
        }
        else if (result.Warnings.Count > 0)
            Balloon("設定を読みました（注意があります）", Summary(result.Warnings), ToolTipIcon.Info);
        else if (!first)
            Balloon("設定を読み直しました", "保存した設定を使っています。", ToolTipIcon.Info);
    }

    void NotifyHotkeys()
    {
        if (app.HotkeyFailures.Count > 0)
            Balloon("受け取れないキーがあります", string.Join(Environment.NewLine, app.HotkeyFailures.Take(2).Select(f => f.Text)), ToolTipIcon.Warning);
    }

    /// <summary>Show the profile of the foreground app in the tooltip of the tray icon (U2).</summary>
    void ShowProfile()
    {
        AppConfig? c = app.Current;
        string? process = foreground.Current;
        Profile? p = c is null ? null : Core.Bindings.BindingResolver.FindProfile(c, process);
        string text = $"macropad-companion: {(p is null ? "共通の割り当てだけ" : p.Name)}";
        tray.Text = text.Length > 120 ? text[..120] : text;
    }

    static string Summary(IReadOnlyList<ConfigMessage> messages)
    {
        string text = string.Join(Environment.NewLine, messages.Take(2));
        if (messages.Count > 2) text += $"{Environment.NewLine}ほかに {messages.Count - 2} 件。「直近の入力を見る」で全部見られます。";
        return text;
    }

    void Balloon(string title, string text, ToolTipIcon icon)
    {
        // Windows shows at most about 255 characters.
        if (text.Length > 250) text = text[..247] + "…";
        tray.ShowBalloonTip(5000, title, text, icon);
    }

    void ShowDiagnostics()
    {
        if (diagnostics is null || diagnostics.IsDisposed)
        {
            diagnostics = new DiagnosticsWindow(app);
            diagnostics.Show();
        }
        if (diagnostics.WindowState == FormWindowState.Minimized) diagnostics.WindowState = FormWindowState.Normal;
        diagnostics.Activate();
    }

    void ShowSettings()
    {
        if (settings is null || settings.IsDisposed)
        {
            settings = new SettingsWindow(app.Snippets);
            settings.Show();
        }
        if (settings.WindowState == FormWindowState.Minimized) settings.WindowState = FormWindowState.Normal;
        settings.Activate();
    }

    internal static void Open(string path)
    {
        try
        {
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })?.Dispose();
        }
        catch (System.ComponentModel.Win32Exception)
        {
            // No app is set for .jsonc files: use Notepad.
            if (File.Exists(path)) Process.Start(new ProcessStartInfo("notepad.exe", $"\"{path}\"") { UseShellExecute = true })?.Dispose();
        }
    }

    static Icon LoadIcon()
    {
        using Stream? s = typeof(TrayApp).Assembly.GetManifestResourceStream("MacropadCompanion.app.ico");
        return s is null ? SystemIcons.Application : new Icon(s, SystemInformation.SmallIconSize);
    }

    protected override void ExitThreadCore()
    {
        Log.Write("exit");
        tray.Visible = false;
        diagnostics?.Close();
        settings?.Close();
        base.ExitThreadCore();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            tray.Dispose();
            foreground.Dispose();
            app.Dispose();
            config.Dispose();
            invoker.Dispose();
        }
        base.Dispose(disposing);
    }
}
