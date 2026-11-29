namespace MacropadCompanion.Core.Input;

/// <summary>Modifier keys, with the same values as the Windows MOD_* flags for RegisterHotKey.</summary>
[Flags]
public enum Modifiers { None = 0, Alt = 0x1, Ctrl = 0x2, Shift = 0x4, Win = 0x8 }

/// <summary>A key with modifiers, for example "F13" or "Ctrl+Shift+8".</summary>
public sealed record KeyChord(Modifiers Modifiers, int VirtualKey, string Text)
{
    /// <summary>Parse a key name such as "F13". Returns null and an error text when the name is not known.</summary>
    public static KeyChord? TryParse(string text, out string? error)
    {
        error = null;
        string[] parts = text.Split('+', StringSplitOptions.TrimEntries);
        var mods = Modifiers.None;
        for (int i = 0; i < parts.Length - 1; i++)
        {
            Modifiers m = parts[i].ToLowerInvariant() switch
            {
                "ctrl" or "control" => Modifiers.Ctrl,
                "shift" => Modifiers.Shift,
                "alt" => Modifiers.Alt,
                "win" => Modifiers.Win,
                _ => Modifiers.None,
            };
            if (m == Modifiers.None)
            {
                error = $"「{parts[i]}」は修飾キーとして使えません。使えるのは Ctrl、Shift、Alt、Win です。";
                return null;
            }
            mods |= m;
        }
        int vk = VirtualKeyOf(parts[^1]);
        if (vk == 0)
        {
            error = $"「{parts[^1]}」というキーはありません。例: F13、A、1、Enter。";
            return null;
        }
        return new KeyChord(mods, vk, text);
    }

    /// <summary>The Windows virtual-key code of a key name, or 0.</summary>
    public static int VirtualKeyOf(string name)
    {
        string n = name.Trim();
        if (n.Length == 0) return 0;
        if (n.Length == 1)
        {
            char c = char.ToUpperInvariant(n[0]);
            return c is >= 'A' and <= 'Z' or >= '0' and <= '9' ? c : 0;
        }
        if ((n[0] == 'F' || n[0] == 'f') && int.TryParse(n[1..], out int f) && f is >= 1 and <= 24)
            return 0x70 + f - 1;
        return n.ToLowerInvariant() switch
        {
            "enter" => 0x0D, "esc" or "escape" => 0x1B, "tab" => 0x09, "space" => 0x20,
            "backspace" => 0x08, "delete" => 0x2E, "home" => 0x24, "end" => 0x23,
            "pageup" => 0x21, "pagedown" => 0x22, "up" => 0x26, "down" => 0x28, "left" => 0x25, "right" => 0x27,
            _ => 0,
        };
    }

    /// <summary>True for F13 to F24 without modifiers, the keys the pad should send (D-008).</summary>
    public bool IsRecommendedPadKey => Modifiers == Modifiers.None && VirtualKey is >= 0x7C and <= 0x87;
}
