using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Automation;
using MacropadCompanion.Automation;
using MacropadCompanion.Core.Config;
using MacropadCompanion.Input;
using MacropadCompanion.Native;

namespace MacropadCompanion.Apps;

/// <summary>
/// Puts a snippet into the input box of the app in front (U12; requirement 01, chapter 4; design 01, chapter 5).
/// <list type="number">
/// <item>Moves to the input box with the profile's "focusInput", when there is one.</item>
/// <item>Looks at the send button: when it cannot be pressed, the box is empty (D-021). The text is never read.</item>
/// <item>Turns the IME off, types the text as Unicode characters, and puts the IME back (D-027, provisional).</item>
/// <item>Presses Enter only when the snippet says so, the box was empty before, and the text arrived.</item>
/// </list>
/// Runs on the action thread.
/// </summary>
internal static class SnippetTyper
{
    const int ArriveWaitMs = 800;
    const int SettleMs = 120;
    const int SentWaitMs = 1500;
    // A short wait for the send button before typing: in some views it is missing on purpose while the box is empty.
    const int FirstLookMs = 300;

    /// <summary>Whether the input box was empty, as the send button shows it.</summary>
    /// <remarks>
    /// <see cref="NoButton"/>: the profile names a send button, but none is on the screen. Some views of Claude Desktop
    /// show the send button only once the box has text (seen on the owner's PC, 2026-11-30), so this counts as "empty"
    /// when an enabled send button appears after the text goes in. A box with a draft always showed its send button.
    /// </remarks>
    internal enum BoxState { Empty, HasText, NoButton, Unknown }

    public static ActionOutcome Type(IntPtr window, Profile? profile, Snippet snippet)
    {
        if (WindowFinder.ForegroundRoot() != window)
            return ActionOutcome.Failed("前面のアプリが変わったので、決まり文句を入れませんでした");

        if (profile?.FocusInput is not null)
        {
            ActionOutcome focus = InputFocuser.Focus(window, profile);
            if (!focus.Ok) return focus;
        }

        // Look for the send button, waiting a little in case the parts are still coming. Not long: in some views
        // of Claude it is missing on purpose while the box is empty (2026-11-30; a 1.5 s wait only made typing late).
        BoxState before = ReadBox(window, profile, FirstLookMs);
        if (!InputSender.WaitForModifiersReleased(1000))
            return ActionOutcome.Failed("Ctrl などのキーが押されたままなので、決まり文句を入れませんでした");
        if (WindowFinder.ForegroundRoot() != window)
            return ActionOutcome.Failed("前面のアプリが変わったので、決まり文句を入れませんでした");

        bool typed;
        using (ImeOff.ForForeground())
            typed = InputSender.TypeText(snippet.Text);
        if (!typed) return ActionOutcome.Failed("Windows が文字の送信を止めました（管理者の権限で動くアプリには送れません）");

        string name = $"「{snippet.Name}」";
        if (!snippet.Enter) return ActionOutcome.Done($"{name}を入れました", "typed");
        if (before is not (BoxState.Empty or BoxState.NoButton))
        {
            return before == BoxState.HasText
                ? ActionOutcome.Done($"{name}を入れました。書きかけの文があったので、送信はしませんでした", "draft")
                : ActionOutcome.Failed($"{name}を入れました。送信ボタンが見つからず、入力欄が空だったかわからないので、送信はしませんでした", "box-unknown");
        }
        if (!WaitForText(window, profile!))
        {
            return before == BoxState.NoButton
                ? ActionOutcome.Failed($"{name}を入れましたが、送信ボタンが見つからないので、送信はしませんでした", "box-unknown")
                : ActionOutcome.Failed($"{name}を入れましたが、入力欄に入ったことを確かめられないので、送信はしませんでした", "not-arrived");
        }
        // Let the editor finish with the typed text before Enter (2026-11-30: the text went in, but Enter did not send it).
        Thread.Sleep(SettleMs);
        if (WindowFinder.ForegroundRoot() != window)
            return ActionOutcome.Done($"{name}を入れましたが、前面のアプリが変わったので、送信はしませんでした", "front-changed");
        InputSender.Enter();
        // Sent when the box is empty again, or the send button has gone (the stop button takes its place).
        // Enter is never pressed twice: after a send, the focus can move to the stop button, and Enter would stop the answer.
        if (!WaitForSent(window, profile!))
            return ActionOutcome.Failed($"{name}を入れて Enter を押しましたが、送られませんでした。Enter を押してください", "send-unconfirmed");
        return ActionOutcome.Done($"{name}を入れて、送信しました", "sent");
    }

    /// <summary>Wait until the box no longer has text after Enter. False when the text is still there.</summary>
    static bool WaitForSent(IntPtr window, Profile profile)
    {
        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < SentWaitMs)
        {
            if (ReadBox(window, profile) != BoxState.HasText) return true;
            Thread.Sleep(50);
        }
        return false;
    }

    /// <summary>The send button can be pressed only when the input box has text (D-021).</summary>
    internal static BoxState ReadBox(IntPtr window, Profile? profile, int waitMs = 0)
    {
        if (profile?.SendButton is not { } query) return BoxState.Unknown;
        try
        {
            AutomationElement? button = UiaDriver.Pick(waitMs > 0 ? UiaDriver.FindAllWaiting(window, query, waitMs) : UiaDriver.FindAll(window, query));
            if (button is null) return BoxState.NoButton;
            return button.Current.IsEnabled ? BoxState.HasText : BoxState.Empty;
        }
        catch (ElementNotAvailableException)
        {
            return BoxState.Unknown;
        }
    }

    /// <summary>Wait until the send button can be pressed, which shows that the text is in the box.</summary>
    static bool WaitForText(IntPtr window, Profile profile)
    {
        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < ArriveWaitMs)
        {
            if (ReadBox(window, profile) == BoxState.HasText) return true;
            Thread.Sleep(50);
        }
        return false;
    }

    /// <summary>
    /// Turns the IME of the focused window off, and back on when disposed, but only when it was on (D-027).
    /// With the IME on, characters typed from outside can be taken by the IME and left unconfirmed (#39).
    /// </summary>
    internal sealed class ImeOff : IDisposable
    {
        readonly IntPtr ime;

        ImeOff(IntPtr ime) => this.ime = ime;

        public static ImeOff ForForeground()
        {
            IntPtr focus = FocusedWindow();
            IntPtr ime = focus == IntPtr.Zero ? IntPtr.Zero : NativeMethods.ImmGetDefaultIMEWnd(focus);
            if (ime == IntPtr.Zero || Control(ime, NativeMethods.IMC_GETOPENSTATUS, 0) == 0) return new ImeOff(IntPtr.Zero);
            Control(ime, NativeMethods.IMC_SETOPENSTATUS, 0);
            Thread.Sleep(30);
            return new ImeOff(ime);
        }

        public void Dispose()
        {
            if (ime == IntPtr.Zero) return;
            Thread.Sleep(30); // let the app take the last characters first
            Control(ime, NativeMethods.IMC_SETOPENSTATUS, 1);
        }

        static IntPtr FocusedWindow()
        {
            var info = new NativeMethods.GUITHREADINFO { cbSize = Marshal.SizeOf<NativeMethods.GUITHREADINFO>() };
            if (!NativeMethods.GetGUIThreadInfo(0, ref info)) return NativeMethods.GetForegroundWindow();
            return info.hwndFocus != IntPtr.Zero ? info.hwndFocus : info.hwndActive;
        }

        static long Control(IntPtr ime, int command, int value)
        {
            NativeMethods.SendMessageTimeout(ime, NativeMethods.WM_IME_CONTROL, command, (IntPtr)value,
                NativeMethods.SMTO_ABORTIFHUNG, 500, out IntPtr result);
            return (long)result;
        }
    }
}
