using System.Windows.Automation;
using MacropadCompanion.Automation;
using MacropadCompanion.Core.Config;

namespace MacropadCompanion.Apps;

/// <summary>
/// Presses one button of the app in front, found by UI Automation (the pressButton action; D-046).
/// For a part of the screen that has no key, or whose key differs from view to view: the right panel of
/// Claude Desktop is one button in a project and another in a session. Sends no keys. Runs on the action thread.
/// </summary>
internal static class ButtonPresser
{
    /// <param name="window">The foreground window when the pad key arrived. Nothing else is pressed.</param>
    public static ActionOutcome Press(IntPtr window, UiaQuery query)
    {
        if (window == IntPtr.Zero || WindowFinder.ForegroundRoot() != window)
            return ActionOutcome.Failed("前面のアプリが変わったので、ボタンを押しませんでした");
        try
        {
            AutomationElement? button = UiaDriver.Pick(UiaDriver.FindAllWaiting(window, query));
            if (button is null) return ActionOutcome.Failed($"押すボタンが、今の画面に見つかりませんでした（{query.Describe()}）");
            if (!button.Current.IsEnabled) return ActionOutcome.Failed($"ボタンが、今は押せない状態です（{query.Describe()}）");

            // A button shows what it can do in one of three ways. An "open or closed" button is switched to the other state.
            if (button.TryGetCurrentPattern(InvokePattern.Pattern, out object i))
            {
                ((InvokePattern)i).Invoke();
                return ActionOutcome.Done("ボタンを押しました", "invoke");
            }
            if (button.TryGetCurrentPattern(TogglePattern.Pattern, out object t))
            {
                ((TogglePattern)t).Toggle();
                return ActionOutcome.Done("ボタンを押しました", "toggle");
            }
            if (button.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out object x))
            {
                var ec = (ExpandCollapsePattern)x;
                if (ec.Current.ExpandCollapseState == ExpandCollapseState.Collapsed) { ec.Expand(); return ActionOutcome.Done("ボタンを押しました（開く）", "expand"); }
                ec.Collapse();
                return ActionOutcome.Done("ボタンを押しました（閉じる）", "collapse");
            }
            return ActionOutcome.Failed($"ボタンを、外から押せませんでした（{query.Describe()}）");
        }
        catch (Exception e) when (e is ElementNotAvailableException or InvalidOperationException)
        {
            return ActionOutcome.Failed($"ボタンを押せませんでした（{e.GetType().Name}）");
        }
    }
}
