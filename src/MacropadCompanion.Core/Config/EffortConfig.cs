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
/// for them, how to change the level, and where to read it. A level may have several names, one for each
/// language of the app (#88); the first one is used in messages.
/// </summary>
public sealed record EffortConfig(
    IReadOnlyList<string> Levels,
    IReadOnlyDictionary<string, IReadOnlyList<string>> Names,
    EffortEnds Ends,
    int SettleMs,
    EffortApply Apply,
    UiaQuery? Read)
{
    /// <summary>One name for each level.</summary>
    public EffortConfig(IReadOnlyList<string> levels, IReadOnlyDictionary<string, string> names, EffortEnds ends, int settleMs, EffortApply apply, UiaQuery? read)
        : this(levels, names.ToDictionary(p => p.Key, p => (IReadOnlyList<string>)[p.Value]), ends, settleMs, apply, read) { }

    /// <summary>The name the app shows for a level (the first one), or the level itself.</summary>
    public string NameOf(string level) => Names.TryGetValue(level, out IReadOnlyList<string>? n) && n.Count > 0 ? n[0] : level;

    /// <summary>Every name of every level, longest first, so that "超高" is tried before "高" and "Extra high" before "High".</summary>
    IEnumerable<(string Level, string Name)> AllNames() =>
        Levels.SelectMany(l => Names.TryGetValue(l, out IReadOnlyList<string>? n) && n.Count > 0 ? n.Select(x => (l, x)) : [(l, l)])
            .OrderByDescending(x => x.Item2.Length);

    /// <summary>
    /// The level at the end of a shown text, such as "モデル：Opus 高", "Model: Opus Extra high" or
    /// "GPT-5 Extra High, model and reasoning". Only the text before the first comma counts. The longest name wins.
    /// </summary>
    public string? LevelAtEnd(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        string head = text.Split(',')[0].Trim();
        foreach ((string level, string name) in AllNames())
        {
            if (head.Equals(name, StringComparison.OrdinalIgnoreCase) || head.EndsWith(" " + name, StringComparison.OrdinalIgnoreCase))
                return level;
        }
        return null;
    }

    /// <summary>The level of a menu item, such as "中 おすすめ" or "Medium · Recommended" (the first word is the level).</summary>
    public string? LevelOfItem(string? itemName)
    {
        if (string.IsNullOrWhiteSpace(itemName)) return null;
        foreach ((string level, string name) in AllNames())
        {
            if (itemName.Equals(name, StringComparison.OrdinalIgnoreCase) || itemName.StartsWith(name + " ", StringComparison.OrdinalIgnoreCase))
                return level;
        }
        return null;
    }
}

/// <summary>The items of an effort action: a step (+1 or -1) or a level to set.</summary>
public sealed record EffortAction(int Step, string? Set);
