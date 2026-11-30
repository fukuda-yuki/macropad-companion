using System.Windows.Automation;
using MacropadCompanion.Automation;
using MacropadCompanion.Core.Config;

namespace MacropadCompanion.Apps;

/// <summary>
/// Starts and stops dictation by pressing the app's record button (U6; design 01, chapter 5).
/// Claude Desktop has no key for it; its button toggles, and its name changes while it records (#32).
/// Sends no keys and does not touch the input box. Runs on the action thread.
/// </summary>
internal static class DictationDriver
{
    /// <summary>
    /// The key was held and has gone up: stop the recording that its press started (D-043). Does nothing when the
    /// button is not recording, or when it cannot tell (a button that does not report on or off).
    /// It does not need the app in front: stopping a recording is the safe direction.
    /// </summary>
    public static ActionOutcome StopIfRecording(IntPtr window, Profile profile)
    {
        if (profile.Dictation is not { } query) return ActionOutcome.Done("録音のボタンの設定がありません", "none");
        try
        {
            AutomationElement? button = UiaDriver.Pick(UiaDriver.FindAll(window, query));
            if (button is null || !button.TryGetCurrentPattern(TogglePattern.Pattern, out object t))
                return ActionOutcome.Done($"{profile.Name} の録音が続いているかわからないので、何もしませんでした", "unknown");
            var toggle = (TogglePattern)t;
            if (toggle.Current.ToggleState != ToggleState.On) return ActionOutcome.Done($"{profile.Name} は録音していません", "off");
            toggle.Toggle();
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (toggle.Current.ToggleState == ToggleState.On && sw.ElapsedMilliseconds < 500) Thread.Sleep(30);
            return toggle.Current.ToggleState == ToggleState.On
                ? ActionOutcome.Failed($"{profile.Name} の録音を止められませんでした。録音のボタンを押してください")
                : ActionOutcome.Done($"{profile.Name} の録音を止めました", "stopped");
        }
        catch (Exception e) when (e is ElementNotAvailableException or InvalidOperationException)
        {
            return ActionOutcome.Failed($"{profile.Name} の録音を止められませんでした（{e.GetType().Name}）。録音のボタンを押してください");
        }
    }

    public static ActionOutcome Toggle(IntPtr window, Profile profile)
    {
        if (profile.Dictation is not { } query)
            return ActionOutcome.Failed($"{profile.Name} には、録音のボタンの探し方（「dictation」）が設定にありません");
        if (WindowFinder.ForegroundRoot() != window)
            return ActionOutcome.Failed("前面のアプリが途中で変わったので、やめました");

        try
        {
            AutomationElement? button = UiaDriver.Pick(UiaDriver.FindAllWaiting(window, query));
            if (button is null) return ActionOutcome.Failed($"{profile.Name} の録音のボタンが見つかりませんでした（{query.Describe()}）");

            if (button.TryGetCurrentPattern(TogglePattern.Pattern, out object t))
            {
                var toggle = (TogglePattern)t;
                ToggleState before = toggle.Current.ToggleState;
                toggle.Toggle();
                // The app can change the state a moment later: wait a little for it.
                var sw = System.Diagnostics.Stopwatch.StartNew();
                ToggleState now = toggle.Current.ToggleState;
                while (now == before && sw.ElapsedMilliseconds < 500)
                {
                    Thread.Sleep(30);
                    now = toggle.Current.ToggleState;
                }
                if (now == before) return ActionOutcome.Done($"{profile.Name} の録音のボタンを押しました（変わったか確かめられませんでした）");
                return now == ToggleState.On
                    ? ActionOutcome.Done($"{profile.Name} の録音を始めました。もう一度押すと止まります")
                    : ActionOutcome.Done($"{profile.Name} の録音を止めました");
            }
            if (button.TryGetCurrentPattern(InvokePattern.Pattern, out object i))
            {
                ((InvokePattern)i).Invoke();
                return ActionOutcome.Done($"{profile.Name} の録音のボタンを押しました");
            }
            return ActionOutcome.Failed($"{profile.Name} の録音のボタンを押せませんでした");
        }
        catch (Exception e) when (e is ElementNotAvailableException or InvalidOperationException)
        {
            return ActionOutcome.Failed($"{profile.Name} の録音のボタンを押せませんでした（{e.GetType().Name}）");
        }
    }
}
