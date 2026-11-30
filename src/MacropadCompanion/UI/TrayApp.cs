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

    readonly EventWaitHandle quitSignal;
    readonly RegisteredWaitHandle quitWait;

    /// <summary>The tray item: ask, then put the first form of config.jsonc back and keep the old file (D-039).</summary>
    void ResetConfig()
    {
        DialogResult answer = MessageBox.Show(
            "設定ファイル（config.jsonc）を、このバージョンの最初の形に戻します。" + Environment.NewLine +
            "今のファイルは、同じフォルダに「config-<日時>.jsonc.bak」として残します。" + Environment.NewLine +
            "決まり文句（設定画面で変えた分）は、そのままです。戻しますか。",
            "macropad-companion", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);
        if (answer != DialogResult.Yes) return;
        string? kept = config.ResetToDefault(out string? error);
        // Only a failure is shown (D-045). The question above already says where the old file is kept.
        if (kept is null) Balloon("macropad-companion", error!, ToolTipIcon.Warning);
    }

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
        menu.Opening += (_, _) => hooksItem.Text = Hooks.ClaudeHooksFile.IsInstalled()
            ? "Claude の知らせを止める（hooks を外す）"
            : "Claude の知らせを受け取る（hooks を入れる）";
        menu.Items.Add(hooksItem);
        var startupItem = new ToolStripMenuItem("サインインのときに起動する");
        startupItem.Click += (_, _) => ToggleStartup();
        menu.Opening += (_, _) => ShowStartup(startupItem);
        menu.Items.Add(startupItem);
        menu.Items.Add("直近の入力を見る", null, (_, _) => ShowDiagnostics());
        menu.Items.Add("設定ファイルを開く", null, (_, _) => Open(config.ConfigPath));
        menu.Items.Add("設定を読み直す", null, (_, _) => config.Reload());
        menu.Items.Add("設定ファイルを最初の形に戻す", null, (_, _) => ResetConfig());
        menu.Items.Add("設定のフォルダを開く", null, (_, _) => Open(AppPaths.SettingsFolder));
        menu.Items.Add("ログのフォルダを開く", null, (_, _) => { Directory.CreateDirectory(AppPaths.LogFolder); Open(AppPaths.LogFolder); });
        menu.Items.Add("アンインストールの準備", null, (_, _) => invoker.BeginInvoke(PrepareUninstall));
        menu.Items.Add(new ToolStripSeparator());
        // Quit after the menu has finished its own click work. Quitting inside the click disposed the menu
        // while it was still closing, and .NET threw ObjectDisposedException (2026-11-30, v0.8.1).
        menu.Items.Add("終了", null, (_, _) => invoker.BeginInvoke(ExitThread));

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

        config.Loaded += (result, _) => Notify(result);
        app.HotkeysChanged += NotifyHotkeys;
        // The app shows a notice only when something went wrong (D-045).
        app.Notice += (text, failure) => { if (failure) Balloon("うまくいきませんでした", text, ToolTipIcon.Warning); };
        app.StatusChanged += ShowStatus;
        app.StatusNoticed += notice =>
        {
            Balloon(notice.Session.App, notice.Text, notice.Session.State == Core.Status.AgentState.Error ? ToolTipIcon.Warning : ToolTipIcon.Info);
            balloonApp = notice.Session.App;
        };
        foreground.Changed += _ => ShowProfile();
        config.Loaded += (_, _) => ShowProfile();
        foreground.Check();

        // "macropad-companion.exe --quit" sets this event: quit the same way as the menu item (D-053).
        quitSignal = new EventWaitHandle(false, EventResetMode.AutoReset, Program.QuitEventName);
        quitWait = ThreadPool.RegisterWaitForSingleObject(quitSignal, (_, _) => post(() => { Log.Write("quit", ("by", "command")); ExitThread(); }), null, Timeout.Infinite, executeOnlyOnce: true);

        Log.DeleteOld();
        Log.Write("start", ("version", AppPaths.Version));
        config.Start();
    }

    void Notify(ConfigResult result)
    {
        if (!result.Ok)
        {
            string head = config.Current is null ? "設定に誤りがあります。割り当てなしで動いています。" : "設定に誤りがあります。前の設定のまま動いています。";
            Balloon("設定の誤り", head + Environment.NewLine + Summary(result.Errors), ToolTipIcon.Warning);
        }
        else if (result.Warnings.Count > 0)
            Balloon("設定を読みました（注意があります）", Summary(result.Warnings), ToolTipIcon.Info);
        // A reload without a problem shows nothing (D-045).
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
        bool installed = Hooks.ClaudeHooksFile.IsInstalled();
        string path = Hooks.ClaudeHooksFile.SettingsPath;
        string question = installed
            ? $"Claude Code の設定（{path}）から、この常駐アプリの hooks を外します。ほかの hooks と設定はそのままです。外しますか。"
            : $"Claude Code の設定（{path}）に、この常駐アプリへ知らせを送る hooks を足します。" + Environment.NewLine +
              "ほかの hooks と設定はそのままです。変える前のファイルは settings.json.macropad-companion.bak に残します。" + Environment.NewLine +
              "許可のカードは、画面でもパッド（F20 を 2 回）でも答えられます。パッドからは、1 回だけの許可か、そのセッションの間だけの許可しか返しません。" + Environment.NewLine +
              "これから始める Claude のセッションから知らせが届きます。届かないときは Claude を起動し直してください。足しますか。";
        if (MessageBox.Show(question, "macropad-companion", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        (int port, string token) = app.HookAddress;
        string? problem = installed ? Hooks.ClaudeHooksFile.Uninstall() : Hooks.ClaudeHooksFile.Install(port, token);
        // Only a failure is shown (D-045). The menu item shows whether the hooks are in.
        if (problem is not null) Balloon("うまくいきませんでした", problem, ToolTipIcon.Warning);
    }

    static void ShowStartup(ToolStripMenuItem item)
    {
        Setup.StartupState state = Setup.StartupEntry.Default.StateFor(Setup.StartupEntry.CurrentExe);
        item.Checked = state == Setup.StartupState.On;
        item.Text = state == Setup.StartupState.OtherPlace
            ? "サインインのときに起動する（前の場所の exe を指しています。選ぶと、この exe に直します）"
            : "サインインのときに起動する";
    }

    /// <summary>
    /// Start the app at sign-in, or stop that (requirement 07, chapter 4.2). The owner's click is the consent, and the
    /// same item undoes it, so there is no question. Only a failure is shown (D-045); the check mark shows the state.
    /// </summary>
    void ToggleStartup()
    {
        string exe = Setup.StartupEntry.CurrentExe;
        Setup.StartupEntry entry = Setup.StartupEntry.Default;
        string? problem = entry.StateFor(exe) == Setup.StartupState.On ? entry.Disable() : entry.Enable(exe);
        if (problem is not null) Balloon("うまくいきませんでした", problem, ToolTipIcon.Warning);
    }

    /// <summary>What to delete after the app has stopped, when the owner chose "アンインストールの準備".</summary>
    (bool AppState, bool OwnerFiles)? uninstall;

    /// <summary>
    /// "アンインストールの準備" (requirement 07, chapter 4.5): take out the hooks and the sign-in start, ask whether to
    /// delete the settings and the logs too (no by default), then quit and show the exe, which the owner deletes.
    /// The app never deletes itself. The files are deleted after the app has stopped, so nothing writes them again.
    /// </summary>
    void PrepareUninstall()
    {
        string nl = Environment.NewLine;
        DialogResult go = MessageBox.Show(
            "アンインストールの準備をします。次のことを行います。" + nl + nl +
            "・Claude Code の設定から、この常駐アプリの hooks を外す（ほかの hooks はそのまま）" + nl +
            "・サインインのときの起動を外す" + nl +
            "・推論の段の覚えと、hooks の合言葉のファイルを消す" + nl +
            "・設定とログも消すかを聞く（「いいえ」なら残す）" + nl +
            "・常駐アプリを終わらせて、exe のあるフォルダを開く。exe は、そこで消してください" + nl + nl +
            "パッドの割り当ては変えません。元に戻すときは、VIA で保存しておいた割り当てを読み込んでください。" + nl +
            "進めますか。",
            "macropad-companion", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);
        if (go != DialogResult.Yes) return;

        var problems = new List<string>();
        bool hooksOut = true;
        if (Hooks.ClaudeHooksFile.IsInstalled() && Hooks.ClaudeHooksFile.Uninstall() is string hookProblem)
        {
            problems.Add(hookProblem);
            hooksOut = false;
        }
        if (Setup.StartupEntry.Default.Disable() is string startupProblem) problems.Add(startupProblem);

        bool ownerFiles = MessageBox.Show(
            "設定ファイル（config.jsonc）、決まり文句、ログ、Claude Code の settings.json の写しも消しますか。" + nl +
            "「いいえ」を選ぶと残します。あとでまた使うときや、ほかの PC へ写すときは、残してください。",
            "macropad-companion", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes;

        if (problems.Count > 0)
        {
            // Errors only (D-045): say what is left, and still go on with the rest.
            MessageBox.Show("次のことができませんでした。手で直してください。" + nl + string.Join(nl, problems),
                "macropad-companion", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        Log.Write("uninstall", ("hooks", hooksOut ? "removed" : "failed"), ("ownerFiles", ownerFiles ? "delete" : "keep"));
        // The token goes only when the hooks are out; hooks that still carry it would fail without it anyway.
        uninstall = (hooksOut, ownerFiles);
        ExitThread();
    }

    /// <summary>Runs after everything has stopped and saved its files.</summary>
    void FinishUninstall()
    {
        if (uninstall is not (bool appState, bool ownerFiles)) return;
        var failed = new List<string>();
        if (appState) failed.AddRange(Setup.LeftoverFiles.DeleteAppState(AppPaths.SettingsFolder));
        if (ownerFiles)
        {
            Log.Stop();
            failed.AddRange(Setup.LeftoverFiles.DeleteOwnerFiles(AppPaths.SettingsFolder, AppPaths.LogFolder, Hooks.ClaudeHooksFile.BackupPath));
        }
        if (failed.Count > 0)
            MessageBox.Show("次のファイルを消せませんでした。手で消してください。" + Environment.NewLine + string.Join(Environment.NewLine, failed),
                "macropad-companion", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        Setup.LeftoverFiles.ShowExe(Setup.StartupEntry.CurrentExe);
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
        Program.Exiting = true;
        tray.Visible = false;
        diagnostics?.Close();
        settings?.Close();
        base.ExitThreadCore();
    }

    bool disposed;

    protected override void Dispose(bool disposing)
    {
        // Runs more than once at exit; the second time, ActionRunner threw ObjectDisposedException (log, 2026-11-30).
        if (disposing && !disposed)
        {
            disposed = true;
            quitWait.Unregister(null);
            quitSignal.Dispose();
            tray.Dispose();
            foreground.Dispose();
            app.Dispose();
            config.Dispose();
            invoker.Dispose();
            FinishUninstall();
        }
        base.Dispose(disposing);
    }
}
