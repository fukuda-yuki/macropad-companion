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
/// <param name="Steps">What was done, with times, for the log: only step names and level ids, never text from the app (D-015).</param>
internal sealed record EffortOutcome(string? Level, bool Confirmed, string? Problem, string? Steps = null);

/// <summary>
/// Changes the reasoning level in the app (U3; requirement 04, chapter 5). Runs on the action thread.
/// Claude: opens the model menu with UI Automation and picks the level by name; no keys are sent (D-026).
/// Copilot: sends the step keys one at a time and waits for the shown level to change (provisional, #36).
/// </summary>
internal static class EffortDriver
{
    const int MenuWaitMs = 1500;
    const int ReadWaitMs = 2000;
    /// <summary>How long the menu may stay open after the new level shows, before the app closes it.</summary>
    const int CloseWaitMs = 600;

    /// <summary>The steps of one change and when each happened, for the log.</summary>
    sealed class StepLog
    {
        readonly Stopwatch clock = Stopwatch.StartNew();
        readonly List<string> steps = [];
        public void Add(string step) => steps.Add($"{step}@{clock.ElapsedMilliseconds}");
        public override string ToString() => string.Join(" ", steps);
    }

    public static EffortOutcome Apply(IntPtr window, Profile profile, EffortConfig config, EffortRequest request)
    {
        if (WindowFinder.ForegroundRoot() != window) return new(null, false, "前面のアプリが変わったので、やめました");
        var log = new StepLog();
        try
        {
            EffortOutcome o = config.Apply switch
            {
                EffortMenuApply menu => ByMenu(window, config, menu, request, log),
                EffortStepKeysApply keys => ByKeys(window, profile, config, keys, request),
                _ => new(null, false, "この変え方は、まだ作っていません"),
            };
            return o with { Steps = o.Steps ?? log.ToString() };
        }
        catch (ElementNotAvailableException)
        {
            log.Add("gone");
            return new(null, false, "画面が変わったので、やめました", log.ToString());
        }
        catch (InvalidOperationException)
        {
            // The app refused an operation of UI Automation, for example opening a menu that is already open (#69).
            log.Add("refused");
            return new(null, false, "推論のメニューの操作を、アプリが受け付けませんでした", log.ToString());
        }
    }

    /// <summary>Read the level from the name of the part in "read", or null.</summary>
    public static string? Read(IntPtr window, EffortConfig config)
    {
        if (config.Read is null) return null;
        return LevelOn(UiaDriver.FindAll(window, config.Read), config).Level;
    }

    /// <summary>
    /// The part that shows a level, and that level. Claude Desktop shows the level only on the model button of the
    /// session in use, so a part that shows a level comes first (research 03, chapter 4.1).
    /// </summary>
    static (AutomationElement? Element, string? Level) LevelOn(List<AutomationElement> found, EffortConfig config)
    {
        var withLevel = found.Select(e => (Element: e, Level: config.LevelAtEnd(NameOf(e)))).Where(x => x.Level is not null).ToList();
        if (withLevel.Count == 0) return (UiaDriver.Pick(found), null);
        AutomationElement? picked = UiaDriver.Pick([.. withLevel.Select(x => x.Element)]);
        return (picked, withLevel.First(x => x.Element == picked).Level);
    }

    static EffortOutcome ByMenu(IntPtr window, EffortConfig config, EffortMenuApply menu, EffortRequest request, StepLog log)
    {
        // Claude Desktop shows only a few parts to the first question; wait for the button (#69).
        (AutomationElement? button, string? shown) = LevelOn(UiaDriver.FindAllWaiting(window, menu.Open), config);
        if (button is null) { log.Add("no-button"); return new(null, false, $"推論のメニューのボタンが見つかりませんでした（{menu.Open.Describe()}）", log.ToString()); }
        if (config.Read is not null && !SameQuery(config.Read, menu.Open)) shown = Read(window, config);
        log.Add($"read={shown ?? "?"}");

        // The level shown on the button comes first. The menu opens only when the level changes.
        string target = request.TargetFrom(shown ?? request.From, config);
        if (shown is not null && target == shown) { log.Add("same"); return new(shown, true, null, log.ToString()); }

        // Never send "open" to a menu that is open: the app refuses it (#69).
        if (StateOf(button) != ExpandCollapseState.Expanded) { Expand(button); log.Add("open"); }
        else log.Add("was-open");

        if (menu.Submenu is not null)
        {
            AutomationElement? sub = WaitFor(() => UiaDriver.Pick(UiaDriver.FindAll(window, menu.Submenu)));
            if (sub is null) { log.Add("no-submenu"); CloseIfOpen(window, button, menu, log); return new(shown, shown is not null, $"メニューに推論の欄がありませんでした（{menu.Submenu.Describe()}）", log.ToString()); }
            if (StateOf(sub) != ExpandCollapseState.Expanded) { Expand(sub); log.Add("submenu"); }
        }

        List<(AutomationElement Element, string Level)> items = [];
        WaitFor(() =>
        {
            items = Items(window, config, menu);
            return items.Count > 0 ? items[0].Element : null;
        });
        if (items.Count == 0) { log.Add("no-items"); CloseIfOpen(window, button, menu, log); return new(shown, shown is not null, "推論の段の選択肢が見つかりませんでした", log.ToString()); }
        log.Add($"items={items.Count}");

        if (shown is null)
        {
            // The button does not show the level: use the item that is selected in the menu.
            string? selected = items.FirstOrDefault(x => IsSelected(x.Element)).Level;
            target = request.TargetFrom(selected ?? request.From, config);
            if (selected is not null && target == selected) { log.Add("same"); CloseIfOpen(window, button, menu, log); return new(selected, true, null, log.ToString()); }
        }

        AutomationElement? item = items.FirstOrDefault(x => x.Level == target).Element;
        if (item is null) { log.Add("no-target"); CloseIfOpen(window, button, menu, log); return new(shown, shown is not null, $"メニューに「{config.NameOf(target)}」がありませんでした", log.ToString()); }

        // Choose, and then close nothing: choosing closes the menu in the app. Closing it at the same time
        // undid the choice and left the menu open, so that the owner had to click (#69).
        Choose(item);
        log.Add($"chose={target}");

        string? now = null;
        bool open = true;
        var sw = Stopwatch.StartNew();
        long seenAt = -1;
        while (sw.ElapsedMilliseconds < ReadWaitMs + CloseWaitMs)
        {
            now = LevelOn(UiaDriver.FindAll(window, config.Read ?? menu.Open), config).Level;
            open = Items(window, config, menu).Count > 0;
            if (now == target && seenAt < 0) { seenAt = sw.ElapsedMilliseconds; log.Add($"shown={now}"); }
            if (now == target && (!open || sw.ElapsedMilliseconds - seenAt >= CloseWaitMs)) break;
            if (now != target && sw.ElapsedMilliseconds >= ReadWaitMs) break;
            Thread.Sleep(100);
        }
        log.Add(open ? "still-open" : "closed");
        if (open) CloseIfOpen(window, button, menu, log);

        if (now == target) return new(target, true, null, log.ToString());
        if (now is not null) return new(now, true, $"「{config.NameOf(target)}」を選びましたが、{config.NameOf(now)} のままでした", log.ToString());
        return new(target, false, null, log.ToString());
    }

    static List<(AutomationElement Element, string Level)> Items(IntPtr window, EffortConfig config, EffortMenuApply menu)
    {
        var itemQuery = new UiaQuery(menu.ItemControlType, null, [], [], []);
        try
        {
            return [.. UiaDriver.FindAll(window, itemQuery)
                .Select(e => (Element: e, Level: config.LevelOfItem(NameOf(e))))
                .Where(x => x.Level is not null)
                .Select(x => (x.Element, x.Level!))];
        }
        catch (ElementNotAvailableException) { return []; }
    }

    /// <summary>
    /// Close the menu with its button, only when the levels still show and the button says it is open.
    /// Never with Esc: Esc stops Claude's answer (requirement 04, chapter 9).
    /// </summary>
    static void CloseIfOpen(IntPtr window, AutomationElement button, EffortMenuApply menu, StepLog log)
    {
        try
        {
            if (StateOf(button) != ExpandCollapseState.Expanded) return;
            if (button.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out object p)) ((ExpandCollapsePattern)p).Collapse();
            log.Add("collapse");
        }
        catch (Exception e) when (e is ElementNotAvailableException or InvalidOperationException) { log.Add("collapse-refused"); }
    }

    static ExpandCollapseState? StateOf(AutomationElement e)
    {
        try
        {
            return e.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out object p) ? ((ExpandCollapsePattern)p).Current.ExpandCollapseState : null;
        }
        catch (ElementNotAvailableException) { return null; }
    }

    static bool SameQuery(UiaQuery a, UiaQuery b) =>
        a.ControlType == b.ControlType && a.ClassName == b.ClassName && a.Name.SequenceEqual(b.Name)
        && a.NamePrefix.SequenceEqual(b.NamePrefix) && a.NameContains.SequenceEqual(b.NameContains);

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
