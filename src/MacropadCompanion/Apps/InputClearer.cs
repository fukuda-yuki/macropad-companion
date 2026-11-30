using System.Diagnostics;
using System.Windows.Automation;
using MacropadCompanion.Automation;
using MacropadCompanion.Core.Config;
using MacropadCompanion.Core.Input;
using MacropadCompanion.Input;

namespace MacropadCompanion.Apps;

/// <summary>
/// Empties the input box of the app in front (the clearInput action; D-044), for a draft that dictation heard wrong.
/// The text is never read (D-021): the send button tells whether the box has text.
/// <list type="number">
/// <item>Finds the input box with the profile's "focusInput" and moves the focus to it.</item>
/// <item>Goes on only when the box really has the focus and the send button shows that it has text.</item>
/// <item>Sends Ctrl+A and Backspace, then looks at the send button again.</item>
/// </list>
/// When any of this cannot be confirmed, it sends no key: Ctrl+A and Backspace in the wrong place could delete
/// something else. Runs on the action thread.
/// </summary>
internal static class InputClearer
{
    const int FocusWaitMs = 500;
    const int ClearedWaitMs = 800;
    static readonly KeyChord SelectAll = KeyChord.TryParse("Ctrl+A", out _)!;
    static readonly KeyChord Backspace = KeyChord.TryParse("Backspace", out _)!;

    public static ActionOutcome Clear(IntPtr window, Profile profile)
    {
        if (profile.FocusInput is not { } spec)
            return ActionOutcome.Failed($"{profile.Name} には、入力欄の探し方（「focusInput」）が設定にありません");
        if (profile.SendButton is null)
            return ActionOutcome.Failed($"{profile.Name} には、送信ボタンの探し方（「sendButton」）が設定にないので、入力欄を空にしませんでした");
        if (WindowFinder.ForegroundRoot() != window)
            return ActionOutcome.Failed("前面のアプリが途中で変わったので、やめました");

        switch (SnippetTyper.ReadBox(window, profile, 300))
        {
            case SnippetTyper.BoxState.HasText: break;
            // No send button also means an empty box in some views of Claude (see SnippetTyper.BoxState).
            case SnippetTyper.BoxState.Empty or SnippetTyper.BoxState.NoButton:
                return ActionOutcome.Done($"{profile.Name} の入力欄は空です", "empty");
            default:
                return ActionOutcome.Failed($"{profile.Name} の入力欄に文があるかわからないので、空にしませんでした");
        }

        AutomationElement? box = UiaDriver.Pick(UiaDriver.FindAllWaiting(window, spec.Uia));
        if (box is null)
            return ActionOutcome.Failed($"{profile.Name} の入力欄が見つからないので、空にしませんでした（{spec.Uia.Describe()}）");
        try
        {
            box.SetFocus();
        }
        catch (Exception e) when (e is InvalidOperationException or ElementNotAvailableException)
        {
            return ActionOutcome.Failed($"{profile.Name} の入力欄へ移れないので、空にしませんでした（{e.GetType().Name}）");
        }
        if (!WaitFor(() => UiaDriver.HasFocus(box), FocusWaitMs))
            return ActionOutcome.Failed($"{profile.Name} の入力欄へ移れたか確かめられないので、空にしませんでした");

        if (!InputSender.WaitForModifiersReleased(1000))
            return ActionOutcome.Failed("Ctrl などのキーが押されたままなので、入力欄を空にしませんでした");
        // Look once more just before the keys: the owner may have clicked somewhere else.
        if (WindowFinder.ForegroundRoot() != window || !UiaDriver.HasFocus(box))
            return ActionOutcome.Failed("前面のアプリか、キーの行き先が変わったので、入力欄を空にしませんでした");

        if (!InputSender.Chords([SelectAll, Backspace]))
            return ActionOutcome.Failed("Windows がキーの送信を止めました（管理者の権限で動くアプリには送れません）");

        return WaitFor(() => SnippetTyper.ReadBox(window, profile) != SnippetTyper.BoxState.HasText, ClearedWaitMs)
            ? ActionOutcome.Done($"{profile.Name} の入力欄を空にしました", "cleared")
            : ActionOutcome.Failed($"{profile.Name} の入力欄を空にするキーを送りましたが、まだ文が残っています");
    }

    static bool WaitFor(Func<bool> condition, int timeoutMs)
    {
        var sw = Stopwatch.StartNew();
        while (true)
        {
            if (condition()) return true;
            if (sw.ElapsedMilliseconds >= timeoutMs) return false;
            Thread.Sleep(20);
        }
    }
}
