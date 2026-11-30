using System.Windows.Automation;
using MacropadCompanion.Automation;
using MacropadCompanion.Core.Config;

namespace MacropadCompanion.Apps;

/// <summary>
/// Starts and stops dictation by pressing the app's record button (U6; design 01, chapter 5).
/// Claude Desktop has no key for it; its button toggles, and its name changes while it records (#32).
/// Copilot swaps its record button for other buttons while it records: the "stop" button of the settings ends the
/// recording and keeps what was said (D-047). With "focusFirst" the keyboard focus goes to the input box before a
/// recording starts, because Copilot records wrongly when the focus is elsewhere.
/// Sends no keys and does not read or change the text of the input box. Runs on the action thread.
/// </summary>
internal static class DictationDriver
{
    /// <summary>How long to wait for the app to show its new state after a button was pressed.</summary>
    const int SettleMs = 1000;

    /// <summary>
    /// The key was held and has gone up: stop the recording that its press started (D-043). Does nothing when the
    /// app is not recording, or when it cannot tell (a button that does not report on or off).
    /// It does not need the app in front: stopping a recording is the safe direction.
    /// </summary>
    public static ActionOutcome StopIfRecording(IntPtr window, Profile profile)
    {
        if (profile.Dictation is not { } spec) return ActionOutcome.Done("録音のボタンの設定がありません", "none");
        try
        {
            if (spec.Stop is { } stopQuery)
            {
                AutomationElement? stop = UiaDriver.Pick(UiaDriver.FindAll(window, stopQuery));
                if (stop is null) return ActionOutcome.Done($"{profile.Name} は録音していません", "off");
                return PressStop(window, profile, stop, stopQuery);
            }

            AutomationElement? button = UiaDriver.Pick(UiaDriver.FindAll(window, spec.Button));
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
        if (profile.Dictation is not { } spec)
            return ActionOutcome.Failed($"{profile.Name} には、録音のボタンの探し方（「dictation」）が設定にありません");
        if (WindowFinder.ForegroundRoot() != window)
            return ActionOutcome.Failed("前面のアプリが途中で変わったので、やめました");

        try
        {
            // An app with its own stop button records exactly while that button is on the screen.
            if (spec.Stop is { } stopQuery && UiaDriver.Pick(UiaDriver.FindAll(window, stopQuery)) is { } stop)
                return PressStop(window, profile, stop, stopQuery);

            AutomationElement? button = UiaDriver.Pick(UiaDriver.FindAllWaiting(window, spec.Button));
            if (button is null) return ActionOutcome.Failed($"{profile.Name} の録音のボタンが見つかりませんでした（{spec.Button.Describe()}）");

            TogglePattern? toggle = button.TryGetCurrentPattern(TogglePattern.Pattern, out object t) ? (TogglePattern)t : null;
            bool starts = spec.Stop is not null || toggle is null || toggle.Current.ToggleState != ToggleState.On;
            if (starts && spec.FocusFirst)
            {
                // Copilot records wrongly when the focus is not in its input box (D-047): go there first.
                ActionOutcome focus = InputFocuser.Focus(window, profile);
                if (!focus.Ok) return ActionOutcome.Failed($"{focus.Message}。録音は始めませんでした");
            }

            if (toggle is not null)
            {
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
                if (spec.Stop is null) return ActionOutcome.Done($"{profile.Name} の録音のボタンを押しました");
                return WaitUntil(() => UiaDriver.FindAll(window, spec.Stop).Count > 0)
                    ? ActionOutcome.Done($"{profile.Name} の録音を始めました。もう一度押すと止まります")
                    : ActionOutcome.Done($"{profile.Name} の録音のボタンを押しました（始まったか確かめられませんでした）");
            }
            return ActionOutcome.Failed($"{profile.Name} の録音のボタンを押せませんでした");
        }
        catch (Exception e) when (e is ElementNotAvailableException or InvalidOperationException)
        {
            return ActionOutcome.Failed($"{profile.Name} の録音のボタンを押せませんでした（{e.GetType().Name}）");
        }
    }

    /// <summary>Press the button that ends the recording, and wait until it has left the screen.</summary>
    static ActionOutcome PressStop(IntPtr window, Profile profile, AutomationElement stop, UiaQuery stopQuery)
    {
        if (!stop.TryGetCurrentPattern(InvokePattern.Pattern, out object i))
            return ActionOutcome.Failed($"{profile.Name} の録音を止めるボタンを押せませんでした。画面のボタンで止めてください");
        ((InvokePattern)i).Invoke();
        return WaitUntil(() => UiaDriver.FindAll(window, stopQuery).Count == 0)
            ? ActionOutcome.Done($"{profile.Name} の録音を止めました", "stopped")
            : ActionOutcome.Failed($"{profile.Name} の録音を止められませんでした。画面のボタンで止めてください");
    }

    /// <summary>Ask again until the answer is yes, for up to <see cref="SettleMs"/>. A part that vanishes while it is read counts as "not yet".</summary>
    static bool WaitUntil(Func<bool> done)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (true)
        {
            try { if (done()) return true; }
            catch (ElementNotAvailableException) { }
            if (sw.ElapsedMilliseconds >= SettleMs) return false;
            Thread.Sleep(50);
        }
    }
}
