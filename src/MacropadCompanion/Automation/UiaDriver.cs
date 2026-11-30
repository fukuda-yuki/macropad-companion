using System.Windows.Automation;
using MacropadCompanion.Core.Config;

namespace MacropadCompanion.Automation;

/// <summary>
/// Finds parts of another app's window with UI Automation, as written in the settings (design 01, chapter 5).
/// Searches once for each action and keeps nothing, because the apps rebuild their screens often.
/// Call it from the action thread, never from the UI thread: a call can wait for the other app.
/// </summary>
internal static class UiaDriver
{
    /// <summary>How long to wait for a part when the app has only just started to show its parts.</summary>
    public const int WarmUpMs = 1500;

    /// <summary>All parts under the window that meet the query.</summary>
    public static List<AutomationElement> FindAll(IntPtr window, UiaQuery query)
    {
        AutomationElement root = AutomationElement.FromHandle(window);
        Condition condition = ConditionFor(query);
        var found = new List<AutomationElement>();
        foreach (AutomationElement e in root.FindAll(TreeScope.Descendants, condition))
        {
            // The class is checked here, not in the condition: it matches one word of the class (#69).
            if (query.ClassName is not null && !query.ClassMatches(TryGet(() => e.Current.ClassName))) continue;
            string? name = TryGet(() => e.Current.Name);
            if (query.NameMatches(name)) found.Add(e);
        }
        return found;
    }

    /// <summary>
    /// Like <see cref="FindAll"/>, but waits up to <paramref name="waitMs"/> while nothing is found.
    /// A Chromium app such as Claude Desktop shows only a few parts to the first question after a while;
    /// the rest appear a moment later (research 03, chapter 4.1; #69).
    /// </summary>
    public static List<AutomationElement> FindAllWaiting(IntPtr window, UiaQuery query, int waitMs = WarmUpMs)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (true)
        {
            List<AutomationElement> found;
            try { found = FindAll(window, query); }
            catch (ElementNotAvailableException) { found = []; }
            if (found.Count > 0 || sw.ElapsedMilliseconds >= waitMs) return found;
            Thread.Sleep(100);
        }
    }

    /// <summary>
    /// The part to use when several meet the query: the one with the keyboard focus, else the rightmost one
    /// (Claude Desktop can show two input boxes; the right one is the session in use, #32).
    /// </summary>
    public static AutomationElement? Pick(List<AutomationElement> found)
    {
        if (found.Count <= 1) return found.FirstOrDefault();
        AutomationElement? focused = found.FirstOrDefault(e => TryGet(() => e.Current.HasKeyboardFocus));
        if (focused is not null) return focused;
        return found
            .Where(e => !TryGet(() => e.Current.IsOffscreen))
            .OrderByDescending(e => TryGet(() => e.Current.BoundingRectangle.Left))
            .FirstOrDefault() ?? found[0];
    }

    /// <summary>True when the part has the keyboard focus now.</summary>
    public static bool HasFocus(AutomationElement e) => TryGet(() => e.Current.HasKeyboardFocus);

    static Condition ConditionFor(UiaQuery q)
    {
        var parts = new List<Condition>();
        if (q.ControlType is not null) parts.Add(new PropertyCondition(AutomationElement.ControlTypeProperty, ControlTypeOf(q.ControlType)));
        if (q.Name.Count == 1) parts.Add(new PropertyCondition(AutomationElement.NameProperty, q.Name[0]));
        return parts.Count switch
        {
            0 => Condition.TrueCondition,
            1 => parts[0],
            _ => new AndCondition([.. parts]),
        };
    }

    static ControlType ControlTypeOf(string name) => name switch
    {
        "Button" => ControlType.Button, "Calendar" => ControlType.Calendar, "CheckBox" => ControlType.CheckBox,
        "ComboBox" => ControlType.ComboBox, "Custom" => ControlType.Custom, "DataGrid" => ControlType.DataGrid,
        "DataItem" => ControlType.DataItem, "Document" => ControlType.Document, "Edit" => ControlType.Edit,
        "Group" => ControlType.Group, "Header" => ControlType.Header, "HeaderItem" => ControlType.HeaderItem,
        "Hyperlink" => ControlType.Hyperlink, "Image" => ControlType.Image, "List" => ControlType.List,
        "ListItem" => ControlType.ListItem, "Menu" => ControlType.Menu, "MenuBar" => ControlType.MenuBar,
        "MenuItem" => ControlType.MenuItem, "Pane" => ControlType.Pane, "ProgressBar" => ControlType.ProgressBar,
        "RadioButton" => ControlType.RadioButton, "ScrollBar" => ControlType.ScrollBar, "Separator" => ControlType.Separator,
        "Slider" => ControlType.Slider, "Spinner" => ControlType.Spinner, "SplitButton" => ControlType.SplitButton,
        "StatusBar" => ControlType.StatusBar, "Tab" => ControlType.Tab, "TabItem" => ControlType.TabItem,
        "Table" => ControlType.Table, "Text" => ControlType.Text, "Thumb" => ControlType.Thumb,
        "TitleBar" => ControlType.TitleBar, "ToolBar" => ControlType.ToolBar, "ToolTip" => ControlType.ToolTip,
        "Tree" => ControlType.Tree, "TreeItem" => ControlType.TreeItem, "Window" => ControlType.Window,
        _ => throw new ArgumentException($"Unknown control type {name}", nameof(name)),
    };

    /// <summary>Read a property; parts can vanish while they are read.</summary>
    static T? TryGet<T>(Func<T> read)
    {
        try { return read(); }
        catch (ElementNotAvailableException) { return default; }
    }
}
