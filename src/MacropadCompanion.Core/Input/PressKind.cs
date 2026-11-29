namespace MacropadCompanion.Core.Input;

/// <summary>How a pad key was pressed (requirement 02, chapter 5).</summary>
public enum PressKind { Press, Double, Hold }

public static class PressKindNames
{
    public static string ToConfig(this PressKind kind) => kind switch
    {
        PressKind.Double => "double",
        PressKind.Hold => "hold",
        _ => "press",
    };

    public static string ToJapanese(this PressKind kind) => kind switch
    {
        PressKind.Double => "2 回押し",
        PressKind.Hold => "長押し",
        _ => "1 回押し",
    };
}
