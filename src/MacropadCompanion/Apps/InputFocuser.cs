using System.Diagnostics;
using System.Windows.Automation;
using MacropadCompanion.Automation;
using MacropadCompanion.Core.Config;

namespace MacropadCompanion.Apps;

/// <summary>
/// Moves the keyboard focus to the input box of the app in front (U4; design 01, chapter 5).
/// Uses the "focusInput" of the profile. Sends no keys. Runs on the action thread.
/// </summary>
internal static class InputFocuser
{
    const int VerifyMs = 500;

    /// <param name="window">The foreground window when the key arrived.</param>
    public static ActionOutcome Focus(IntPtr window, Profile profile)
    {
        if (profile.FocusInput is not { } spec)
            return ActionOutcome.Failed($"{profile.Name} には、入力欄の探し方（「focusInput」）が設定にありません");
        if (WindowFinder.ForegroundRoot() != window)
            return ActionOutcome.Failed("前面のアプリが途中で変わったので、やめました");

        List<AutomationElement> found;
        try
        {
            found = UiaDriver.FindAll(window, spec.Uia);
        }
        catch (ElementNotAvailableException)
        {
            found = [];
        }
        AutomationElement? box = UiaDriver.Pick(found);
        if (box is null)
        {
            return spec.Fallback == FocusFallback.TypeToFocus
                ? ActionOutcome.Done("入力欄が見つかりませんでした。そのまま文字を打てば、入力欄に入ります")
                : ActionOutcome.Failed($"{profile.Name} の入力欄が見つかりませんでした（{spec.Uia.Describe()}）");
        }

        try
        {
            box.SetFocus();
        }
        catch (Exception e) when (e is InvalidOperationException or ElementNotAvailableException)
        {
            return ActionOutcome.Failed($"{profile.Name} の入力欄へ移れませんでした（{e.GetType().Name}）");
        }

        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < VerifyMs)
        {
            if (UiaDriver.HasFocus(box)) return ActionOutcome.Done($"{profile.Name} の入力欄へ移りました");
            Thread.Sleep(20);
        }
        // Some apps do not report the focus at once. The focus was set without an error, so count it as done.
        return ActionOutcome.Done($"{profile.Name} の入力欄へ移りました（確かめられませんでした）");
    }
}
