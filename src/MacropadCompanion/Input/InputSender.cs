using System.Runtime.InteropServices;
using MacropadCompanion.Native;

namespace MacropadCompanion.Input;

/// <summary>
/// Sends keys to Windows (design 01, chapter 2.2). The only place that sends input.
/// For now it only sends one key for the test button of the diagnostics window.
/// </summary>
internal static class InputSender
{
    /// <summary>Press and release a key without modifiers, in one SendInput call. Returns false when Windows blocked it.</summary>
    public static bool Tap(int virtualKey)
    {
        NativeMethods.INPUT[] inputs = [Key(virtualKey, 0), Key(virtualKey, NativeMethods.KEYEVENTF_KEYUP)];
        return NativeMethods.SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<NativeMethods.INPUT>()) == inputs.Length;
    }

    static NativeMethods.INPUT Key(int vk, uint flags) => new()
    {
        type = NativeMethods.INPUT_KEYBOARD,
        u = new NativeMethods.InputUnion { ki = new NativeMethods.KEYBDINPUT { wVk = (ushort)vk, dwFlags = flags } },
    };
}
