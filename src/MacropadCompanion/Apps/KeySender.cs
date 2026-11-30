using MacropadCompanion.Core.Input;
using MacropadCompanion.Input;

namespace MacropadCompanion.Apps;

/// <summary>
/// Sends keys to the app in front (the sendKeys action, and the key of the stop action; requirement 02, chapter 6).
/// Runs on the action thread.
/// </summary>
internal static class KeySender
{
    /// <param name="window">The foreground window when the pad key arrived. The keys go nowhere else.</param>
    public static ActionOutcome Send(IntPtr window, IReadOnlyList<KeyChord> keys)
    {
        string names = string.Join("、", keys.Select(k => k.Text));
        if (!InputSender.WaitForModifiersReleased(1000))
            return ActionOutcome.Failed($"Ctrl などのキーが押されたままなので、{names} を送りませんでした");
        if (window == IntPtr.Zero || WindowFinder.ForegroundRoot() != window)
            return ActionOutcome.Failed($"前面のアプリが変わったので、{names} を送りませんでした");
        return InputSender.Chords(keys)
            ? ActionOutcome.Done($"{names} を送りました")
            : ActionOutcome.Failed("Windows がキーの送信を止めました（管理者の権限で動くアプリには送れません）");
    }
}
