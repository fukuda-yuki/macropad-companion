using System.Drawing.Drawing2D;
using MacropadCompanion.Core.Status;

namespace MacropadCompanion.UI;

/// <summary>
/// Tray icons drawn in the app, so the exe stays one file (requirement 05, chapter 3.3). The colors are provisional
/// (chapter 2.1): blue thinking, yellow waiting, green done, red error. "!" and "×" are drawn too, so the state
/// does not rest on color alone.
/// </summary>
internal static class StatusIcon
{
    static readonly Dictionary<AgentState, Icon> Cache = [];

    public static Color ColorOf(AgentState s) => s switch
    {
        AgentState.Thinking => Color.FromArgb(0x2F, 0x6F, 0xDE),
        AgentState.NeedsPermission or AgentState.NeedsInput => Color.FromArgb(0xF2, 0xB7, 0x05),
        AgentState.Done => Color.FromArgb(0x2E, 0xA0, 0x43),
        AgentState.Error => Color.FromArgb(0xD7, 0x3A, 0x2F),
        _ => Color.Gray,
    };

    /// <summary>The icon for a state. Idle uses the app's own icon.</summary>
    public static Icon For(AgentState s, Icon idle)
    {
        if (s == AgentState.Idle) return idle;
        if (Cache.TryGetValue(s, out Icon? cached)) return cached;
        Size size = SystemInformation.SmallIconSize;
        using var bitmap = new Bitmap(size.Width, size.Height);
        using (Graphics g = Graphics.FromImage(bitmap))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);
            using var fill = new SolidBrush(ColorOf(s));
            g.FillEllipse(fill, 1, 1, size.Width - 2, size.Height - 2);
            string? mark = s switch
            {
                AgentState.NeedsPermission or AgentState.NeedsInput => "!",
                AgentState.Error => "×",
                _ => null,
            };
            if (mark is not null)
            {
                using var font = new Font("Segoe UI", size.Height * 0.55f, FontStyle.Bold, GraphicsUnit.Pixel);
                using var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                g.DrawString(mark, font, s == AgentState.Error ? Brushes.White : Brushes.Black, new RectangleF(0, 0, size.Width, size.Height), format);
            }
        }
        Icon icon = Icon.FromHandle(bitmap.GetHicon());
        Cache[s] = icon;
        return icon;
    }
}
