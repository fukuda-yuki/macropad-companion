namespace MacropadCompanion.Core.Input;

/// <summary>
/// How a pad key was pressed (requirement 02, chapter 5). <see cref="Release"/> is not a way to press: it reports that
/// the key went up, for the actions that last as long as the key is down (D-043). A binding cannot name it.
/// </summary>
public enum PressKind { Press, Double, Hold, Release }

public static class PressKindNames
{
    public static string ToConfig(this PressKind kind) => kind switch
    {
        PressKind.Double => "double",
        PressKind.Hold => "hold",
        PressKind.Release => "release",
        _ => "press",
    };

    public static string ToJapanese(this PressKind kind) => kind switch
    {
        PressKind.Double => "2 回押し",
        PressKind.Hold => "長押し",
        PressKind.Release => "離した",
        _ => "1 回押し",
    };
}
