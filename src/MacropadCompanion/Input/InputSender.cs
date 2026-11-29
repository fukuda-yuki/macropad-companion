using System.Diagnostics;
using System.Runtime.InteropServices;
using MacropadCompanion.Core.Input;
using MacropadCompanion.Native;

namespace MacropadCompanion.Input;

/// <summary>
/// Sends keys to Windows (design 01, chapter 2.2). The only place that sends input, and the only place
/// that reads the state of the modifier keys (GetAsyncKeyState; requirement 06).
/// A key press and its release always go in one SendInput call, so no key is left pressed (D-015).
/// </summary>
internal static class InputSender
{
    const int VK_SHIFT = 0x10, VK_CONTROL = 0x11, VK_MENU = 0x12, VK_LWIN = 0x5B, VK_RWIN = 0x5C;

    [DllImport("user32.dll")]
    static extern short GetAsyncKeyState(int vk);

    /// <summary>Press and release a key without modifiers. Returns false when Windows blocked it.</summary>
    public static bool Tap(int virtualKey)
    {
        NativeMethods.INPUT[] inputs = [Key(virtualKey, 0), Key(virtualKey, NativeMethods.KEYEVENTF_KEYUP)];
        return Send(inputs);
    }

    /// <summary>Press the modifiers and the key, then release them in reverse order, in one call.</summary>
    public static bool Chord(KeyChord chord)
    {
        var mods = new List<int>();
        if (chord.Modifiers.HasFlag(Modifiers.Ctrl)) mods.Add(VK_CONTROL);
        if (chord.Modifiers.HasFlag(Modifiers.Shift)) mods.Add(VK_SHIFT);
        if (chord.Modifiers.HasFlag(Modifiers.Alt)) mods.Add(VK_MENU);
        if (chord.Modifiers.HasFlag(Modifiers.Win)) mods.Add(VK_LWIN);
        var inputs = new List<NativeMethods.INPUT>();
        inputs.AddRange(mods.Select(m => Key(m, 0)));
        inputs.Add(Key(chord.VirtualKey, 0));
        inputs.Add(Key(chord.VirtualKey, NativeMethods.KEYEVENTF_KEYUP));
        inputs.AddRange(Enumerable.Reverse(mods).Select(m => Key(m, NativeMethods.KEYEVENTF_KEYUP)));
        return Send([.. inputs]);
    }

    /// <summary>Wait until the owner has let go of Ctrl, Shift, Alt and Win. False when they are still held.</summary>
    public static bool WaitForModifiersReleased(int timeoutMs)
    {
        var sw = Stopwatch.StartNew();
        while (true)
        {
            bool held = new[] { VK_SHIFT, VK_CONTROL, VK_MENU, VK_LWIN, VK_RWIN }.Any(vk => (GetAsyncKeyState(vk) & 0x8000) != 0);
            if (!held) return true;
            if (sw.ElapsedMilliseconds > timeoutMs) return false;
            Thread.Sleep(20);
        }
    }

    static bool Send(NativeMethods.INPUT[] inputs) =>
        NativeMethods.SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<NativeMethods.INPUT>()) == inputs.Length;

    static NativeMethods.INPUT Key(int vk, uint flags) => new()
    {
        type = NativeMethods.INPUT_KEYBOARD,
        u = new NativeMethods.InputUnion { ki = new NativeMethods.KEYBDINPUT { wVk = (ushort)vk, dwFlags = flags } },
    };
}
