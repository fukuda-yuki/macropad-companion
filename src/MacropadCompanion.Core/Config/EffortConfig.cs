namespace MacropadCompanion.Core.Config;

/// <summary>What the knob does at the first or last level.</summary>
public enum EffortEnds { Stop, Wrap }

/// <summary>How the level is changed in the app (requirement 04, chapter 5).</summary>
public abstract record EffortApply;

/// <summary>Open a menu and pick the level by its name with UI Automation (Claude, D-026).</summary>
/// <param name="Open">The button that opens the menu.</param>
/// <param name="Submenu">The menu item that opens the list of levels, or null when the levels are in the first menu.</param>
/// <param name="ItemControlType">The control type of the level items, such as RadioButton.</param>
public sealed record EffortMenuApply(UiaQuery Open, UiaQuery? Submenu, string ItemControlType) : EffortApply;

/// <summary>Send a key for each step and wait for the shown level to change (Copilot; requirement 04, chapter 5.2).</summary>
public sealed record EffortStepKeysApply(Input.KeyChord Down, Input.KeyChord Up, int WaitMs) : EffortApply;

/// <summary>
/// The "effort" section of a profile (requirement 04, chapter 7): the levels in order, the names the app shows
/// for them, how to change the level, and where to read it.
/// </summary>
public sealed record EffortConfig(
    IReadOnlyList<string> Levels,
    IReadOnlyDictionary<string, string> Names,
    EffortEnds Ends,
    int SettleMs,
    EffortApply Apply,
    UiaQuery? Read)
{
    /// <summary>The name the app shows for a level, or the level itself.</summary>
    public string NameOf(string level) => Names.TryGetValue(level, out string? n) ? n : level;

    /// <summary>
    /// The level at the end of a shown text, such as "モデル：Opus 高" or "GPT-5 Extra High, model and reasoning".
    /// Only the text before the first comma counts. The longest name wins ("超高" before "高").
    /// </summary>
    public string? LevelAtEnd(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        string head = text.Split(',')[0].Trim();
        foreach (string level in Levels.OrderByDescending(l => NameOf(l).Length))
        {
            string name = NameOf(level);
            if (head.Equals(name, StringComparison.OrdinalIgnoreCase) || head.EndsWith(" " + name, StringComparison.OrdinalIgnoreCase))
                return level;
        }
        return null;
    }

    /// <summary>The level of a menu item, such as "中 おすすめ" (the first word is the level).</summary>
    public string? LevelOfItem(string? itemName)
    {
        if (string.IsNullOrWhiteSpace(itemName)) return null;
        foreach (string level in Levels.OrderByDescending(l => NameOf(l).Length))
        {
            string name = NameOf(level);
            if (itemName.Equals(name, StringComparison.OrdinalIgnoreCase) || itemName.StartsWith(name + " ", StringComparison.OrdinalIgnoreCase))
                return level;
        }
        return null;
    }
}

/// <summary>The items of an effort action: a step (+1 or -1) or a level to set.</summary>
public sealed record EffortAction(int Step, string? Set);
