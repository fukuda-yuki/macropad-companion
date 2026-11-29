using System.Runtime.InteropServices;
using MacropadCompanion.Core.Input;
using MacropadCompanion.Native;

namespace MacropadCompanion.Input;

/// <summary>A key that could not be registered, with the Windows error code.</summary>
internal sealed record HotkeyFailure(string Input, KeyChord Key, int Error)
{
    public string Text => Error == NativeMethods.ERROR_HOTKEY_ALREADY_REGISTERED
        ? $"入力「{Input}」のキー {Key.Text} は、ほかのアプリが使っています。"
        : $"入力「{Input}」のキー {Key.Text} を受け取れません（Windows のエラー {Error}）。";
}

/// <summary>
/// Registers the pad keys with RegisterHotKey and reports each key event (design 01, chapter 2.2).
/// MOD_NOREPEAT is not used, so a held key sends repeats, which the press detector uses to see a hold.
/// Must be created and used on a thread with a message loop (the UI thread).
/// </summary>
internal sealed class HotkeyListener : NativeWindow, IDisposable
{
    readonly Dictionary<int, (string Input, KeyChord Key)> registered = [];

    /// <summary>A registered key went down (or repeated). The time is Environment.TickCount64.</summary>
    public event Action<string, KeyChord, long>? KeyDown;

    public HotkeyListener() => CreateHandle(new CreateParams());

    public IReadOnlyDictionary<string, KeyChord> Registered => registered.Values.ToDictionary(v => v.Input, v => v.Key);

    /// <summary>Replace the registered keys. Returns the keys that could not be registered.</summary>
    public IReadOnlyList<HotkeyFailure> Register(IReadOnlyDictionary<string, KeyChord> inputs)
    {
        UnregisterAll();
        var failures = new List<HotkeyFailure>();
        int id = 1;
        foreach ((string input, KeyChord key) in inputs)
        {
            if (NativeMethods.RegisterHotKey(Handle, id, (uint)key.Modifiers, (uint)key.VirtualKey))
                registered[id] = (input, key);
            else
                failures.Add(new HotkeyFailure(input, key, Marshal.GetLastWin32Error()));
            id++;
        }
        return failures;
    }

    /// <summary>True when the same inputs are registered with the same keys.</summary>
    public bool Has(IReadOnlyDictionary<string, KeyChord> inputs)
    {
        IReadOnlyDictionary<string, KeyChord> now = Registered;
        return now.Count == inputs.Count && inputs.All(kv =>
            now.TryGetValue(kv.Key, out KeyChord? k) && k.Modifiers == kv.Value.Modifiers && k.VirtualKey == kv.Value.VirtualKey);
    }

    public void UnregisterAll()
    {
        foreach (int id in registered.Keys) NativeMethods.UnregisterHotKey(Handle, id);
        registered.Clear();
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == NativeMethods.WM_HOTKEY && registered.TryGetValue((int)m.WParam, out var entry))
            KeyDown?.Invoke(entry.Input, entry.Key, Environment.TickCount64);
        base.WndProc(ref m);
    }

    public void Dispose()
    {
        UnregisterAll();
        DestroyHandle();
    }
}
