using System.Diagnostics;
using System.Windows.Automation;
using MacropadCompanion.Automation;
using MacropadCompanion.Core.Config;
using MacropadCompanion.Core.Effort;
using MacropadCompanion.Input;

namespace MacropadCompanion.Apps;

/// <summary>What came of a change of the reasoning level.</summary>
/// <param name="Level">The level now: read in the app, or the level sent when it could not be read; null when nothing changed.</param>
/// <param name="Confirmed">True when the level was read in the app.</param>
/// <param name="Problem">Why it stopped, or null.</param>
internal sealed record EffortOutcome(string? Level, bool Confirmed, string? Problem);

/// <summary>
/// Changes the reasoning level in the app (U3; requirement 04, chapter 5). Runs on the action thread.
/// Claude: opens the model menu with UI Automation and picks the level by name; no keys are sent (D-026).
/// Copilot: sends the step keys one at a time and waits for the shown level to change (provisional, #36).
/// </summary>
internal static class EffortDriver
{
    const int MenuWaitMs = 1500;
    const int ReadWaitMs = 2000;

    public static EffortOutcome Apply(IntPtr window, Profile profile, EffortConfig config, EffortRequest request)
    {
        if (WindowFinder.ForegroundRoot() != window) return new(null, false, "前面のアプリが変わったので、やめました");
        try
        {
            return config.Apply switch
            {
                EffortMenuApply menu => ByMenu(window, config, menu, request),
                EffortStepKeysApply keys => ByKeys(window, profile, config, keys, request),
                _ => new(null, false, "この変え方は、まだ作っていません"),
            };
        }
        catch (ElementNotAvailableException)
        {
            return new(null, false, "画面が変わったので、やめました");
        }
    }

    /// <summary>Read the level from the name of the part in "read", or null.</summary>
    public static string? Read(IntPtr window, EffortConfig config)
    {
        if (config.Read is null) return null;
        AutomationElement? e = UiaDriver.Pick(UiaDriver.FindAll(window, config.Read));
        return e is null ? null : config.LevelAtEnd(NameOf(e));
    }

    static EffortOutcome ByMenu(IntPtr window, EffortConfig config, EffortMenuApply menu, EffortRequest request)
    {
        AutomationElement? button = UiaDriver.Pick(UiaDriver.FindAll(window, menu.Open));
        if (button is null) return new(null, false, $"推論のメニューのボタンが見つかりませんでした（{menu.Open.Describe()}）");
        if (!Expand(button)) return new(null, false, "推論のメニューが開きませんでした");
        string target;
        try
        {
            if (menu.Submenu is not null)
            {
                AutomationElement? sub = WaitFor(() => UiaDriver.Pick(UiaDriver.FindAll(window, menu.Submenu)));
                if (sub is null) return new(null, false, $"メニューに推論の欄がありませんでした（{menu.Submenu.Describe()}）");
                if (!Expand(sub)) return new(null, false, "推論の欄が開きませんでした");
            }

            var itemQuery = new UiaQuery(menu.ItemControlType, null, [], [], []);
            List<(AutomationElement Element, string Level)> items = [];
            WaitFor(() =>
            {
                items = [.. UiaDriver.FindAll(window, itemQuery)
                    .Select(e => (Element: e, Level: config.LevelOfItem(NameOf(e))))
                    .Where(x => x.Level is not null)
                    .Select(x => (x.Element, x.Level!))];
                return items.Count > 0 ? items[0].Element : null;
            });
            if (items.Count == 0) return new(null, false, "推論の段の選択肢が見つかりませんでした");

            string? actual = items.FirstOrDefault(x => IsSelected(x.Element)).Level;
            target = request.TargetFrom(actual ?? request.From, config);
            if (target == actual) return new(actual, true, null);

            AutomationElement? item = items.FirstOrDefault(x => x.Level == target).Element;
            if (item is null) return new(actual, actual is not null, $"メニューに「{config.NameOf(target)}」がありませんでした");
            Choose(item);
        }
        finally
        {
            Collapse(button);
        }

        // The button name shows the new level within about 1.4 s (#36).
        string? now = WaitForLevel(window, config, target, menu.Open);
        return now is null ? new(target, false, null) : new(now, true, null);
    }

    static EffortOutcome ByKeys(IntPtr window, Profile profile, EffortConfig config, EffortStepKeysApply keys, EffortRequest request)
    {
        string? actual = Read(window, config);
        string target = request.TargetFrom(actual ?? request.From, config);
        string current = actual ?? request.From;
        if (target == current) return new(current, actual is not null, null);

        // The step keys work only while the input box has the focus (requirement 04, chapter 5.2).
        ActionOutcome focus = InputFocuser.Focus(window, profile);
        if (!focus.Ok || focus.Message.Contains("見つかりませんでした")) return new(null, false, "入力欄が見つからないので、推論を変えられませんでした");
        if (!InputSender.WaitForModifiersReleased(1000)) return new(null, false, "Ctrl などのキーが押されたままなので、送りませんでした");

        int index(string l) => config.Levels.ToList().IndexOf(l);
        while (current != target)
        {
            if (WindowFinder.ForegroundRoot() != window) return new(current, actual is not null, "前面のアプリが変わったので、途中でやめました");
            bool up = index(target) > index(current);
            InputSender.Chord(up ? keys.Up : keys.Down);
            string expected = config.Levels[index(current) + (up ? 1 : -1)];
            if (config.Read is null)
            {
                Thread.Sleep(keys.WaitMs);
                current = expected;
                continue;
            }
            string? read = WaitForLevel(window, config, expected, config.Read, keys.WaitMs);
            if (read is null) return new(Read(window, config) ?? current, true, $"表示が {config.NameOf(expected)} に変わりませんでした");
            current = read;
        }
        return new(current, config.Read is not null, null);
    }

    static string? WaitForLevel(IntPtr window, EffortConfig config, string expected, UiaQuery query, int timeoutMs = ReadWaitMs)
    {
        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < timeoutMs)
        {
            AutomationElement? e = UiaDriver.Pick(UiaDriver.FindAll(window, query));
            string? level = e is null ? null : config.LevelAtEnd(NameOf(e));
            if (level == expected) return level;
            Thread.Sleep(100);
        }
        return null;
    }

    static T? WaitFor<T>(Func<T?> find) where T : class
    {
        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < MenuWaitMs)
        {
            T? found = find();
            if (found is not null) return found;
            Thread.Sleep(50);
        }
        return null;
    }

    static bool Expand(AutomationElement e)
    {
        if (e.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out object p))
        {
            ((ExpandCollapsePattern)p).Expand();
            return true;
        }
        if (e.TryGetCurrentPattern(InvokePattern.Pattern, out object i))
        {
            ((InvokePattern)i).Invoke();
            return true;
        }
        return false;
    }

    /// <summary>Close the menu with the button, never with Esc: Esc stops Claude's answer (requirement 04, chapter 9).</summary>
    static void Collapse(AutomationElement button)
    {
        try
        {
            if (button.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out object p))
            {
                var ec = (ExpandCollapsePattern)p;
                if (ec.Current.ExpandCollapseState != ExpandCollapseState.Collapsed) ec.Collapse();
            }
        }
        catch (Exception e) when (e is ElementNotAvailableException or InvalidOperationException) { }
    }

    static void Choose(AutomationElement item)
    {
        if (item.TryGetCurrentPattern(InvokePattern.Pattern, out object i)) ((InvokePattern)i).Invoke();
        else if (item.TryGetCurrentPattern(SelectionItemPattern.Pattern, out object s)) ((SelectionItemPattern)s).Select();
        else if (item.TryGetCurrentPattern(TogglePattern.Pattern, out object t)) ((TogglePattern)t).Toggle();
    }

    static bool IsSelected(AutomationElement e)
    {
        try
        {
            if (e.TryGetCurrentPattern(SelectionItemPattern.Pattern, out object s)) return ((SelectionItemPattern)s).Current.IsSelected;
            if (e.TryGetCurrentPattern(TogglePattern.Pattern, out object t)) return ((TogglePattern)t).Current.ToggleState == ToggleState.On;
        }
        catch (ElementNotAvailableException) { }
        return false;
    }

    static string? NameOf(AutomationElement e)
    {
        try { return e.Current.Name; }
        catch (ElementNotAvailableException) { return null; }
    }
}
