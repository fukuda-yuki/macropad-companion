namespace MacropadCompanion.Core.Config;

/// <summary>
/// How to find a part of an app's window with UI Automation (requirement 02, chapter 7; design 01, chapter 5).
/// Every condition that is given must hold. Each name condition may list several texts, any of which may match,
/// because names change with the language of the app.
/// </summary>
public sealed record UiaQuery(
    string? ControlType,
    string? ClassName,
    IReadOnlyList<string> Name,
    IReadOnlyList<string> NamePrefix,
    IReadOnlyList<string> NameContains)
{
    /// <summary>The control types that can be written in "controlType" (the UI Automation names, without "ControlType.").</summary>
    public static readonly IReadOnlyList<string> ControlTypes =
    [
        "Button", "Calendar", "CheckBox", "ComboBox", "Custom", "DataGrid", "DataItem", "Document", "Edit", "Group",
        "Header", "HeaderItem", "Hyperlink", "Image", "List", "ListItem", "Menu", "MenuBar", "MenuItem", "Pane",
        "ProgressBar", "RadioButton", "ScrollBar", "Separator", "Slider", "Spinner", "SplitButton", "StatusBar", "Tab",
        "TabItem", "Table", "Text", "Thumb", "TitleBar", "ToolBar", "ToolTip", "Tree", "TreeItem", "Window",
    ];

    /// <summary>True when the name meets the name conditions. Case is ignored for the prefix and the contained text.</summary>
    public bool NameMatches(string? name)
    {
        name ??= "";
        if (Name.Count > 0 && !Name.Contains(name, StringComparer.Ordinal)) return false;
        if (NamePrefix.Count > 0 && !NamePrefix.Any(p => name.StartsWith(p, StringComparison.OrdinalIgnoreCase))) return false;
        if (NameContains.Count > 0 && !NameContains.Any(p => name.Contains(p, StringComparison.OrdinalIgnoreCase))) return false;
        return true;
    }

    /// <summary>
    /// True when the class meets the "className" condition: the same text, or one of its words.
    /// A web app gives a part all its HTML classes, such as "tiptap ProseMirror" (#69).
    /// </summary>
    public bool ClassMatches(string? className)
    {
        if (ClassName is null) return true;
        if (string.IsNullOrEmpty(className)) return false;
        if (className.Equals(ClassName, StringComparison.Ordinal)) return true;
        return className.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Contains(ClassName, StringComparer.Ordinal);
    }

    /// <summary>A short text for messages, such as "Edit、クラス ProseMirror".</summary>
    public string Describe()
    {
        var parts = new List<string>();
        if (ControlType is not null) parts.Add(ControlType);
        if (ClassName is not null) parts.Add($"クラス {ClassName}");
        if (Name.Count > 0) parts.Add($"名前「{string.Join("」か「", Name)}」");
        if (NamePrefix.Count > 0) parts.Add($"名前が「{string.Join("」か「", NamePrefix)}」で始まる");
        if (NameContains.Count > 0) parts.Add($"名前に「{string.Join("」か「", NameContains)}」を含む");
        return string.Join("、", parts);
    }
}

/// <summary>What to do when the input box is not found.</summary>
public enum FocusFallback
{
    /// <summary>Stop and tell the owner.</summary>
    None,
    /// <summary>The app puts typed text into its input box anyway (Copilot), so only say so.</summary>
    TypeToFocus,
}

/// <summary>The "focusInput" section of a profile: how to find the input box (U4).</summary>
public sealed record FocusInputSpec(UiaQuery Uia, FocusFallback Fallback);
