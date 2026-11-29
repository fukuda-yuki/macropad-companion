using MacropadCompanion.Core.Config;
using MacropadCompanion.Core.Diagnostics;
using MacropadCompanion.Core.Input;
using MacropadCompanion.Input;

namespace MacropadCompanion.UI;

/// <summary>
/// Shows the last 20 inputs and what came of them, the problems of the settings, and the keys that
/// could not be registered (U13; requirement 06, chapter 3.4). A test button sends F13 to F24 from here,
/// so the keys can be checked before the pad is set up.
/// </summary>
internal sealed class DiagnosticsWindow : Form
{
    readonly AppController app;
    readonly Label status = new() { AutoSize = true, Dock = DockStyle.Top, Padding = new Padding(8, 8, 8, 4) };
    readonly ListView list = new()
    {
        Dock = DockStyle.Fill,
        View = View.Details,
        FullRowSelect = true,
        GridLines = true,
        HeaderStyle = ColumnHeaderStyle.Nonclickable,
    };
    readonly TextBox problems = new()
    {
        Dock = DockStyle.Bottom,
        Multiline = true,
        ReadOnly = true,
        ScrollBars = ScrollBars.Vertical,
        Height = 120,
    };
    readonly ComboBox testKey = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 90 };

    public DiagnosticsWindow(AppController app)
    {
        this.app = app;
        Text = $"直近の入力 - macropad-companion {AppPaths.Version}";
        Icon = TrayApp.AppIcon;
        StartPosition = FormStartPosition.CenterScreen;
        Size = new Size(980, 560);
        MinimumSize = new Size(600, 360);
        AutoScaleMode = AutoScaleMode.Dpi;

        foreach ((string title, int width) in new[]
        {
            ("時刻", 90), ("入力", 110), ("キー", 60), ("押し方", 80), ("前面のアプリ", 130),
            ("プロファイル", 90), ("アクション", 110), ("結果", 260),
        })
            list.Columns.Add(title, width);

        for (int f = 13; f <= 24; f++) testKey.Items.Add($"F{f}");
        testKey.SelectedIndex = 0;
        var send = new Button { Text = "このキーを送って試す", AutoSize = true };
        send.Click += (_, _) => SendTestKey();
        var testRow = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(8, 0, 8, 4), WrapContents = false };
        testRow.Controls.Add(new Label { Text = "パッドの代わりに:", AutoSize = true, Anchor = AnchorStyles.Left, Padding = new Padding(0, 6, 0, 0) });
        testRow.Controls.Add(testKey);
        testRow.Controls.Add(send);

        Controls.Add(list);
        Controls.Add(problems);
        Controls.Add(testRow);
        Controls.Add(status);

        app.Recent.Changed += RefreshList;
        app.Config.Loaded += OnConfigLoaded;
        app.HotkeysChanged += RefreshProblems;
        app.SetupChanged += RefreshProblems;
        RefreshList();
        RefreshProblems();
    }

    void OnConfigLoaded(ConfigResult result, bool changed) => RefreshProblems();

    void SendTestKey()
    {
        string name = (string)testKey.SelectedItem!;
        int vk = KeyChord.VirtualKeyOf(name);
        if (!InputSender.Tap(vk))
            MessageBox.Show(this, "キーを送れませんでした。Windows に止められた可能性があります。", "macropad-companion", MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }

    void RefreshList()
    {
        if (IsDisposed) return;
        list.BeginUpdate();
        list.Items.Clear();
        foreach (InputRecord r in app.Recent.Items)
        {
            list.Items.Add(new ListViewItem(
            [
                r.At.ToLocalTime().ToString("HH:mm:ss.fff"), r.Input, r.Key, r.Kind.ToJapanese(),
                r.Process ?? "?", r.ProfileId ?? "（なし）", r.ActionType ?? "", r.Result,
            ]));
        }
        list.EndUpdate();
    }

    void RefreshProblems()
    {
        if (IsDisposed) return;
        ConfigResult? result = app.Config.LastResult;
        string state = result switch
        {
            null => "設定: まだ読んでいません",
            { Ok: true } => "設定: 読めました",
            _ when app.Config.Current is not null => "設定: 誤りがあります。前の設定のまま動いています",
            _ => "設定: 誤りがあります。割り当てなしで動いています",
        };
        status.Text = $"{state}　｜　受け取るキー: {app.Config.Current?.Pad.Inputs.Count ?? 0} 個　｜　"
            + $"キーの繰り返し: {app.Repeat.DelayMs} ミリ秒後から {app.Repeat.IntervalMs} ミリ秒ごと　｜　{app.Config.ConfigPath}";

        var lines = new List<string>();
        if (result is not null)
        {
            lines.AddRange(result.Errors.Select(e => "誤り: " + e));
            lines.AddRange(result.Warnings.Select(w => "注意: " + w));
        }
        lines.AddRange(app.HotkeyFailures.Select(f => "キー: " + f.Text));
        lines.AddRange(app.SetupProblems.Select(p => "注意: " + p));
        problems.Text = lines.Count == 0 ? "問題はありません。" : string.Join(Environment.NewLine, lines);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        app.Recent.Changed -= RefreshList;
        app.Config.Loaded -= OnConfigLoaded;
        app.HotkeysChanged -= RefreshProblems;
        app.SetupChanged -= RefreshProblems;
        base.OnFormClosed(e);
    }
}
