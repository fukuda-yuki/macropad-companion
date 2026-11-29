using System.Diagnostics;
using MacropadCompanion.Config;
using MacropadCompanion.Core.Config;
using MacropadCompanion.Core.Status;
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
    readonly ToolStripSeparator sessionsEnd = new();
    readonly List<ToolStripItem> sessionItems = [];
    string? balloonApp; // the app of the status balloon shown last, opened by a click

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
        menu.Items.Add(sessionsEnd);
        menu.Opening += (_, _) => FillSessions(menu);
        menu.Items.Add("設定（決まり文句）", null, (_, _) => ShowSettings());
        var hooksItem = new ToolStripMenuItem("Claude の知らせを受け取る（hooks を入れる）");
        hooksItem.Click += (_, _) => ToggleHooks();
        menu.Opening += (_, _) => hooksItem.Text = app.CheckHooksFile(notify: false) switch
        {
            HooksState.Current => "Claude の知らせを止める（hooks を外す）",
            HooksState.Stale => "Claude の知らせを直す（hooks を入れ直す）",
            _ => "Claude の知らせを受け取る（hooks を入れる）",
        };
        menu.Items.Add(hooksItem);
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
        tray.BalloonTipClicked += (_, _) =>
        {
            if (balloonApp is not null) app.BringAppToFront(balloonApp);
            else ShowDiagnostics();
        };

        bool first = true;
        config.Loaded += (result, _) => { Notify(result, first); first = false; };
        app.HotkeysChanged += NotifyHotkeys;
        app.Notice += (text, failure) => Balloon(failure ? "うまくいきませんでした" : "macropad-companion", text, failure ? ToolTipIcon.Warning : ToolTipIcon.Info);
        app.StatusChanged += ShowStatus;
        app.StatusNoticed += notice =>
        {
            Balloon(notice.Session.App, notice.Text, notice.Session.State == Core.Status.AgentState.Error ? ToolTipIcon.Warning : ToolTipIcon.Info);
            balloonApp = notice.Session.App;
        };
        foreground.Changed += _ => ShowProfile();
        config.Loaded += (_, _) => ShowProfile();
        foreground.Check();

        Log.DeleteOld();
        Log.Write("start", ("version", AppPaths.Version));
        if (app.StartedFrom is not null) Log.Write("start-context", ("host", app.StartedFrom));
        config.Start();
        // Shown last, so no balloon of the settings hides it: it explains every other odd thing (#66).
        if (app.StartedFrom is not null)
            Balloon("起動のしかたを変えてください", AppController.StartedFromText(app.StartedFrom), ToolTipIcon.Warning);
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
        if (app.Status.Top != Core.Status.AgentState.Idle) text += $"{Environment.NewLine}{app.Status.Summary}";
        tray.Text = text.Length > 120 ? text[..120] : text;
    }

    /// <summary>
    /// Put the app's hooks into Claude's settings.json, or take them out, after the owner says yes
    /// (a change on the owner's PC; research 05, chapter 4.3).
    /// </summary>
    void ToggleHooks()
    {
        HooksState state = app.CheckHooksFile(notify: false);
        string path = Hooks.ClaudeHooksFile.SettingsPath;
        string keep = "ほかの hooks と設定はそのままです。変える前のファイルは settings.json.macropad-companion.bak に残します。";
        string question = state switch
        {
            HooksState.Current => $"Claude Code の設定（{path}）から、この常駐アプリの hooks を外します。ほかの hooks と設定はそのままです。外しますか。",
            HooksState.Stale => $"Claude Code の設定（{path}）にある、この常駐アプリの hooks は、合言葉（トークン）か宛先が古くなっています。" + Environment.NewLine +
                "今の合言葉と宛先で書き直します。" + keep + Environment.NewLine + "書き直しますか。",
            _ => $"Claude Code の設定（{path}）に、この常駐アプリへ知らせを送る hooks を足します。" + Environment.NewLine + keep + Environment.NewLine +
                "許可のカードは、画面でもパッド（F20 を 2 回）でも答えられます。パッドからは 1 回だけの許可しか返しません。足しますか。",
        };
        if (MessageBox.Show(question, "macropad-companion", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        (int port, string token) = app.HookAddress;
        string? problem = state == HooksState.Current ? Hooks.ClaudeHooksFile.Uninstall() : Hooks.ClaudeHooksFile.Install(port, token);
        app.CheckHooksFile(notify: false);
        if (problem is not null) Balloon("うまくいきませんでした", problem, ToolTipIcon.Warning);
        else if (state == HooksState.Current) Balloon("hooks を外しました", "Claude の知らせは届かなくなります。", ToolTipIcon.Info);
        else Balloon(state == HooksState.Stale ? "hooks を入れ直しました" : "hooks を入れました",
            "これから Claude の知らせが届きます。届かないときは Claude を起動し直してください。", ToolTipIcon.Info);
    }

    /// <summary>The icon shows the most urgent state of all sessions (requirement 05, chapter 2.4).</summary>
    void ShowStatus()
    {
        tray.Icon = StatusIcon.For(app.Status.Top, AppIcon);
        ShowProfile();
    }

    /// <summary>One menu line per session: "Claude・my-app・許可待ち: Bash". Choosing one brings the app to the front.</summary>
    void FillSessions(ContextMenuStrip menu)
    {
        foreach (ToolStripItem item in sessionItems) { menu.Items.Remove(item); item.Dispose(); }
        sessionItems.Clear();
        int at = menu.Items.IndexOf(sessionsEnd);
        var sessions = app.Status.Sessions;
        if (sessions.Count == 0)
        {
            sessionItems.Add(new ToolStripMenuItem("Claude のセッションの知らせはまだありません") { Enabled = false });
        }
        foreach (Core.Status.SessionView s in sessions.Take(10))
        {
            string text = $"{s.App}・{s.Name}・{s.State.ToJapanese()}{(s.Detail is null ? "" : ": " + s.Detail)}";
            var item = new ToolStripMenuItem(text, StatusIcon.For(s.State, AppIcon).ToBitmap());
            string appName = s.App;
            item.Click += (_, _) => app.BringAppToFront(appName);
            sessionItems.Add(item);
        }
        foreach (ToolStripItem item in sessionItems) menu.Items.Insert(at++, item);
    }

    static string Summary(IReadOnlyList<ConfigMessage> messages)
    {
        string text = string.Join(Environment.NewLine, messages.Take(2));
        if (messages.Count > 2) text += $"{Environment.NewLine}ほかに {messages.Count - 2} 件。「直近の入力を見る」で全部見られます。";
        return text;
    }

    void Balloon(string title, string text, ToolTipIcon icon)
    {
        balloonApp = null;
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
