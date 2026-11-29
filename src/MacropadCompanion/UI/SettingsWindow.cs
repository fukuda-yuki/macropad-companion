using MacropadCompanion.Config;
using MacropadCompanion.Core.Config;

namespace MacropadCompanion.UI;

/// <summary>
/// The settings window: add, change, delete and reorder the snippets (U12; D-023; requirement 02, chapter 10).
/// "保存" writes app-settings.json, and the next list uses it. Other settings stay in config.jsonc.
/// </summary>
internal sealed class SettingsWindow : Form
{
    readonly SnippetStore store;
    readonly List<Snippet> items;
    readonly ListBox list = new() { Dock = DockStyle.Fill, IntegralHeight = false };
    readonly TextBox nameBox = new() { Dock = DockStyle.Top, MaxLength = AppSettings.MaxNameLength };
    readonly TextBox textBox = new() { Dock = DockStyle.Fill, Multiline = true, AcceptsReturn = true, ScrollBars = ScrollBars.Vertical, MaxLength = AppSettings.MaxTextLength };
    readonly CheckBox enterBox = new() { Dock = DockStyle.Top, Text = "入れたあと Enter を押して送る（入力欄が空だったときだけ）", AutoSize = true };
    readonly Label status = new() { Dock = DockStyle.Bottom, AutoSize = false, Height = 24, TextAlign = ContentAlignment.MiddleLeft };
    bool filling;
    bool dirty;

    public SettingsWindow(SnippetStore store)
    {
        this.store = store;
        IReadOnlyList<ConfigMessage> problems = store.Load();
        items = [.. store.Current.Snippets];

        Text = "macropad-companion の設定（決まり文句）";
        Icon = TrayApp.AppIcon;
        Font = new Font("Yu Gothic UI", 10f);
        Size = new Size(760, 480);
        MinimumSize = new Size(560, 360);
        StartPosition = FormStartPosition.CenterScreen;

        var left = new Panel { Dock = DockStyle.Left, Width = 240, Padding = new Padding(8) };
        var listButtons = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 72, FlowDirection = FlowDirection.LeftToRight };
        listButtons.Controls.Add(MakeButton("足す", Add));
        listButtons.Controls.Add(MakeButton("消す", Remove));
        listButtons.Controls.Add(MakeButton("上へ", () => MoveItem(-1)));
        listButtons.Controls.Add(MakeButton("下へ", () => MoveItem(1)));
        left.Controls.Add(list);
        left.Controls.Add(listButtons);

        var right = new Panel { Dock = DockStyle.Fill, Padding = new Padding(8) };
        right.Controls.Add(textBox);
        right.Controls.Add(new Label { Dock = DockStyle.Top, Text = "文面（改行は Shift+Enter として入れます）", AutoSize = true, Padding = new Padding(0, 8, 0, 2) });
        right.Controls.Add(enterBox);
        right.Controls.Add(nameBox);
        right.Controls.Add(new Label { Dock = DockStyle.Top, Text = "名前（一覧に出る名前）", AutoSize = true, Padding = new Padding(0, 0, 0, 2) });

        var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 44, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(8, 4, 8, 4) };
        bottom.Controls.Add(MakeButton("閉じる", Close));
        bottom.Controls.Add(MakeButton("保存", () => Save()));
        bottom.Controls.Add(MakeButton("ファイルを開く", () => TrayApp.Open(store.FilePath)));

        Controls.Add(right);
        Controls.Add(left);
        Controls.Add(status);
        Controls.Add(bottom);

        list.SelectedIndexChanged += (_, _) => ShowSelected();
        nameBox.TextChanged += (_, _) => Edit();
        textBox.TextChanged += (_, _) => Edit();
        enterBox.CheckedChanged += (_, _) => Edit();

        FillList(items.Count > 0 ? 0 : -1);
        status.Text = problems.Count > 0
            ? $"ファイルに誤りがあるので、前の決まり文句を出しています: {problems[0]}"
            : $"{items.Count} 個。最大 {AppSettings.MaxSnippets} 個です。";
    }

    static Button MakeButton(string text, Action click)
    {
        var b = new Button { Text = text, AutoSize = true, MinimumSize = new Size(80, 30) };
        b.Click += (_, _) => click();
        return b;
    }

    void FillList(int select)
    {
        filling = true;
        list.BeginUpdate();
        list.Items.Clear();
        foreach (Snippet s in items) list.Items.Add(s.Name + (s.Enter ? "（送信）" : ""));
        list.EndUpdate();
        filling = false;
        list.SelectedIndex = Math.Min(select, items.Count - 1);
        ShowSelected();
    }

    void ShowSelected()
    {
        if (filling) return;
        filling = true;
        int i = list.SelectedIndex;
        bool any = i >= 0;
        nameBox.Enabled = textBox.Enabled = enterBox.Enabled = any;
        nameBox.Text = any ? items[i].Name : "";
        textBox.Text = any ? items[i].Text.ReplaceLineEndings("\r\n") : "";
        enterBox.Checked = any && items[i].Enter;
        filling = false;
    }

    void Edit()
    {
        if (filling || list.SelectedIndex < 0) return;
        int i = list.SelectedIndex;
        items[i] = new Snippet(nameBox.Text, textBox.Text.ReplaceLineEndings("\n"), enterBox.Checked);
        filling = true;
        list.Items[i] = items[i].Name + (items[i].Enter ? "（送信）" : "");
        filling = false;
        dirty = true;
        status.Text = "まだ保存していません。";
    }

    void Add()
    {
        if (items.Count >= AppSettings.MaxSnippets) { status.Text = $"決まり文句は {AppSettings.MaxSnippets} 個までです。"; return; }
        items.Add(new Snippet($"新しい決まり文句 {items.Count + 1}", "", false));
        dirty = true;
        FillList(items.Count - 1);
        nameBox.Focus();
        nameBox.SelectAll();
        status.Text = "名前と文面を書いて、「保存」を押してください。";
    }

    void Remove()
    {
        int i = list.SelectedIndex;
        if (i < 0) return;
        items.RemoveAt(i);
        dirty = true;
        FillList(i);
        status.Text = "消しました。まだ保存していません。";
    }

    void MoveItem(int step)
    {
        int i = list.SelectedIndex, j = i + step;
        if (i < 0 || j < 0 || j >= items.Count) return;
        (items[i], items[j]) = (items[j], items[i]);
        dirty = true;
        FillList(j);
        status.Text = "並べ替えました。まだ保存していません。";
    }

    /// <summary>Check like the file reader does, then save. Returns true when saved.</summary>
    bool Save()
    {
        for (int i = 0; i < items.Count; i++)
        {
            Snippet s = items[i];
            string? problem = string.IsNullOrWhiteSpace(s.Name) ? "名前が空です"
                : string.IsNullOrEmpty(s.Text) ? "文面が空です"
                : null;
            if (problem is null) continue;
            list.SelectedIndex = i;
            status.Text = $"{i + 1} 番目の決まり文句の{problem}。直してから保存してください。";
            return false;
        }
        string? error = store.Save(new AppSettings([.. items]));
        if (error is not null) { status.Text = error; return false; }
        dirty = false;
        status.Text = $"保存しました（{items.Count} 個）。次に一覧を出すときから使います。";
        return true;
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (dirty && e.CloseReason == CloseReason.UserClosing)
        {
            DialogResult answer = MessageBox.Show(this, "変えたところを保存しますか。", Text, MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
            if (answer == DialogResult.Cancel || (answer == DialogResult.Yes && !Save())) e.Cancel = true;
        }
        base.OnFormClosing(e);
    }
}
