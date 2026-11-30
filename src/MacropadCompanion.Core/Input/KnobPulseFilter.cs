namespace MacropadCompanion.Core.Input;

/// <summary>
/// Counts one knob click as one step when the pad sends the key more than once per click (#69).
/// The DOIO KB16-01 sends the same key twice for one click of knob C, 60 to 120 ms apart.
/// The first key of a click passes at once, so the knob still feels quick; the others of the same click are dropped.
/// The count starts again when the knob turns the other way, or after a pause.
/// Not thread-safe: the UI thread owns it.
/// </summary>
public sealed class KnobPulseFilter
{
    /// <summary>A pause longer than this starts a new click. Longer than the time between the keys of one click.</summary>
    public const int ResetMs = 600;

    readonly int pulsesPerClick;
    string? lastInput;
    long lastMs;
    int count;

    /// <param name="pulsesPerClick">How many keys the pad sends for one click (1 = no filtering).</param>
    public KnobPulseFilter(int pulsesPerClick) => this.pulsesPerClick = Math.Max(1, pulsesPerClick);

    /// <summary>True when this key starts a click and counts; false for the other keys of the same click.</summary>
    public bool Pass(string input, long nowMs)
    {
        if (pulsesPerClick == 1) return true;
        if (input != lastInput || nowMs - lastMs > ResetMs) count = 0;
        lastInput = input;
        lastMs = nowMs;
        bool pass = count % pulsesPerClick == 0;
        count++;
        return pass;
    }
}
