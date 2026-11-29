using MacropadCompanion.Apps;
using MacropadCompanion.Native;

namespace MacropadCompanion.UI;

/// <summary>
/// A small text in the lower right of the foreground window, such as "Claude 推論: high → xhigh"
/// (requirement 04, chapter 3.3; design 01, chapter 7). It never takes the keyboard focus and lets clicks through,
/// so keys still go to the app. Create and use it on the UI thread.
/// </summary>
internal sealed class Overlay : Form
{
    const int WS_EX_TOPMOST = 0x8, WS_EX_TRANSPARENT = 0x20, WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000;
    readonly Label label = new() { AutoSize = true, Padding = new Padding(12, 8, 12, 8), Font = new Font("Yu Gothic UI", 12f) };
    readonly System.Windows.Forms.Timer hide = new();

    public Overlay()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        BackColor = Color.FromArgb(32, 48, 72);
        ForeColor = Color.White;
        Opacity = 0.92;
        TopMost = true;
        Controls.Add(label);
        hide.Tick += (_, _) => { hide.Stop(); Hide(); };
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            CreateParams p = base.CreateParams;
            p.ExStyle |= WS_EX_TOPMOST | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE;
            return p;
        }
    }

    /// <summary>Show a text. With <paramref name="hideAfterMs"/>, hide it after that time; else keep it until the next call.</summary>
    public void ShowText(string text, IntPtr window, int? hideAfterMs)
    {
        label.Text = text;
        PerformLayout();
        Rectangle area = Screen.FromHandle(window == IntPtr.Zero ? Handle : window).WorkingArea;
        if (window != IntPtr.Zero && GetRect(window) is Rectangle r && r.Width > 0)
            area = Rectangle.Intersect(area, r);
        Location = new Point(area.Right - Width - 24, area.Bottom - Height - 72);
        if (!Visible) Show();
        hide.Stop();
        if (hideAfterMs is int ms)
        {
            hide.Interval = Math.Max(1, ms);
            hide.Start();
        }
    }

    static Rectangle? GetRect(IntPtr window) =>
        NativeMethods.GetWindowRect(window, out NativeMethods.RECT r) ? Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom) : null;

    protected override void Dispose(bool disposing)
    {
        if (disposing) hide.Dispose();
        base.Dispose(disposing);
    }
}
