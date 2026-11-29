using MacropadCompanion.Core.Config;

namespace MacropadCompanion.Core.Snippets;

/// <summary>
/// The list of snippets shown by F24 (U12; requirement 01, chapter 4; design 01, chapter 7).
/// The knob moves the choice and its press chooses. F24 again closes the list, and so do 5 seconds without
/// a touch. Esc is not used, because Esc would reach Claude and stop its answer. Times come from outside.
/// </summary>
public sealed class SnippetPicker(int idleCloseMs = 5000)
{
    IReadOnlyList<Snippet> items = [];
    long lastTouchMs;

    public bool IsOpen { get; private set; }
    public int Index { get; private set; }
    public IReadOnlyList<Snippet> Items => items;
    public Snippet? Current => IsOpen && items.Count > 0 ? items[Index] : null;

    /// <summary>When the list closes by itself, or null when it is closed.</summary>
    public long? CloseAtMs => IsOpen ? lastTouchMs + idleCloseMs : null;

    /// <summary>F24: open the list, or close it when it is open. Returns false when there is nothing to show.</summary>
    public bool Toggle(IReadOnlyList<Snippet> snippets, long nowMs)
    {
        if (IsOpen) { Close(); return true; }
        if (snippets.Count == 0) return false;
        items = snippets;
        Index = 0;
        IsOpen = true;
        lastTouchMs = nowMs;
        return true;
    }

    /// <summary>The knob turned: move the choice. Stops at the ends.</summary>
    public void Move(int step, long nowMs)
    {
        if (!IsOpen) return;
        Index = Math.Clamp(Index + step, 0, items.Count - 1);
        lastTouchMs = nowMs;
    }

    /// <summary>The knob was pressed: take the chosen snippet and close.</summary>
    public Snippet? Choose()
    {
        Snippet? s = Current;
        Close();
        return s;
    }

    /// <summary>Close when nothing was touched for a while. Returns true when it closed now.</summary>
    public bool Tick(long nowMs)
    {
        if (!IsOpen || nowMs < lastTouchMs + idleCloseMs) return false;
        Close();
        return true;
    }

    /// <summary>
    /// The text of the list for the overlay: a title, then up to <paramref name="rows"/> names around the choice.
    /// The choice has a mark, and a snippet that sends has "（送信）".
    /// </summary>
    public string Render(int rows = 7)
    {
        if (!IsOpen) return "";
        int first = Math.Clamp(Index - rows / 2, 0, Math.Max(0, items.Count - rows));
        var lines = new List<string> { $"決まり文句 {Index + 1}/{items.Count}（回して選ぶ・押して入れる）" };
        if (first > 0) lines.Add("　　…");
        for (int i = first; i < Math.Min(items.Count, first + rows); i++)
            lines.Add((i == Index ? "▶ " : "　 ") + items[i].Name + (items[i].Enter ? "（送信）" : ""));
        if (first + rows < items.Count) lines.Add("　　…");
        return string.Join("\n", lines);
    }

    public void Close()
    {
        IsOpen = false;
        items = [];
        Index = 0;
    }
}
