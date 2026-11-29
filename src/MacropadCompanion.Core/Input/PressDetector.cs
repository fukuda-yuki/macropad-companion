using MacropadCompanion.Core.Config;

namespace MacropadCompanion.Core.Input;

/// <summary>A decided press: which input, how it was pressed, and when it was decided (milliseconds).</summary>
public sealed record PressEvent(string Input, PressKind Kind, long AtMs);

/// <summary>
/// The key repeat settings of Windows. The first repeat comes after <see cref="DelayMs"/>, and the next
/// ones every <see cref="IntervalMs"/>, while the key is held down.
/// </summary>
public sealed record KeyRepeat(int DelayMs, int IntervalMs)
{
    /// <summary>Windows defaults: keyboard delay 1 (about 500 ms) and speed 31 (about 33 ms).</summary>
    public static readonly KeyRepeat Default = new(500, 33);

    /// <summary>From the values of SystemInformation.KeyboardDelay (0 to 3) and KeyboardSpeed (0 to 31).</summary>
    public static KeyRepeat FromWindows(int delaySetting, int speedSetting)
    {
        int delay = (Math.Clamp(delaySetting, 0, 3) + 1) * 250;
        // Speed 0 is about 2.5 repeats a second and 31 about 30 (SystemParametersInfo, SPI_GETKEYBOARDSPEED).
        double perSecond = 2.5 + Math.Clamp(speedSetting, 0, 31) * (30 - 2.5) / 31;
        return new KeyRepeat(delay, (int)Math.Round(1000 / perSecond));
    }
}

/// <summary>
/// Tells a single press, a double press and a hold apart from the times the key events arrive
/// (requirement 02, chapter 5; design 01, chapter 4). Windows only says that a key went down, and
/// repeats that while the key is held, so a hold is seen as a run of repeats and a release as the end of them.
/// <para>
/// An input that has no double or hold binding in any list is decided at once, on every event.
/// An input with such a binding waits: for a second press up to doublePressMs, and for the first
/// repeat up to the repeat delay. The times come from outside (no clock inside), so tests can give any times.
/// </para>
/// Not thread-safe: call it from one thread (the UI thread, D-029).
/// </summary>
public sealed class PressDetector
{
    /// <summary>How early the first repeat may come before the repeat delay, because of timing jitter.</summary>
    internal const int EarlyRepeatSlackMs = 60;
    /// <summary>How late a repeat may come after it was due.</summary>
    internal const int LateRepeatSlackMs = 150;

    readonly Func<string, PressKind, bool> hasBinding;
    readonly int doubleMs;
    readonly int holdMs;
    readonly KeyRepeat repeat;
    readonly Dictionary<string, State> states = [];

    public PressDetector(Func<string, PressKind, bool> hasBinding, ConfigOptions options, KeyRepeat repeat)
    {
        this.hasBinding = hasBinding;
        doubleMs = options.DoublePressMs;
        holdMs = options.HoldMs;
        this.repeat = repeat;
    }

    public PressDetector(AppConfig config, KeyRepeat repeat) : this(config.HasBinding, config.Options, repeat) { }

    /// <summary>A key event for the input arrived at the given time (one WM_HOTKEY, including repeats).</summary>
    public IReadOnlyList<PressEvent> OnKey(string input, long nowMs)
    {
        var output = new List<PressEvent>();
        bool canDouble = hasBinding(input, PressKind.Double);
        bool canHold = hasBinding(input, PressKind.Hold);
        if (!canDouble && !canHold)
        {
            output.Add(new PressEvent(input, PressKind.Press, nowMs));
            return output;
        }

        if (!states.TryGetValue(input, out State? s))
        {
            states[input] = State.NewTap(nowMs);
            return output;
        }

        // A second press inside the double-press window. This is checked before the repeat, so that a
        // double press still works when the Windows repeat delay is shorter than doublePressMs.
        if (!s.Decided && canDouble && nowMs - s.TapStartMs <= doubleMs)
        {
            output.Add(new PressEvent(input, PressKind.Double, nowMs));
            State next = State.NewTap(nowMs);
            next.Decided = true; // the second press is used up; its repeats are ignored
            states[input] = next;
            return output;
        }

        if (IsRepeat(s, nowMs))
        {
            s.InRepeat = true;
            s.LastMs = nowMs;
            if (!s.Decided && canHold && nowMs - s.TapStartMs >= holdMs)
            {
                output.Add(new PressEvent(input, PressKind.Hold, nowMs));
                s.Decided = true;
            }
            return output;
        }

        // A new press of the key.
        if (!s.Decided) output.Add(new PressEvent(input, PressKind.Press, nowMs));
        states[input] = State.NewTap(nowMs);
        return output;
    }

    /// <summary>Decide what can be decided by now. Call it at <see cref="NextDeadlineMs"/>.</summary>
    public IReadOnlyList<PressEvent> OnTick(long nowMs)
    {
        var output = new List<PressEvent>();
        foreach ((string input, State s) in states.ToList())
        {
            if (!s.Decided && nowMs >= DecisionOf(input, s))
            {
                output.Add(new PressEvent(input, PressKind.Press, nowMs));
                s.Decided = true;
            }
            if (s.Decided && nowMs >= EndOf(s)) states.Remove(input);
        }
        return output;
    }

    /// <summary>The earliest time at which <see cref="OnTick"/> has something to do, or null when nothing waits.</summary>
    public long? NextDeadlineMs =>
        states.Count == 0 ? null : states.Min(kv => kv.Value.Decided ? EndOf(kv.Value) : DecisionOf(kv.Key, kv.Value));

    /// <summary>True when an input waits for a decision.</summary>
    public bool IsWaiting(string input) => states.TryGetValue(input, out State? s) && !s.Decided;

    bool IsRepeat(State s, long nowMs)
    {
        long gap = nowMs - s.LastMs;
        if (s.InRepeat) return gap <= repeat.IntervalMs + LateRepeatSlackMs;
        long sinceTap = nowMs - s.TapStartMs;
        return sinceTap >= repeat.DelayMs - EarlyRepeatSlackMs && sinceTap <= repeat.DelayMs + LateRepeatSlackMs;
    }

    /// <summary>When a single press can be decided: no second press came, and the key was not held long enough.</summary>
    long DecisionOf(string input, State s)
    {
        long t = s.TapStartMs;
        if (hasBinding(input, PressKind.Double)) t = Math.Max(t, s.TapStartMs + doubleMs);
        if (hasBinding(input, PressKind.Hold)) t = Math.Max(t, EndOf(s)); // released before holdMs
        return t;
    }

    /// <summary>When the key counts as released: the repeats stopped, or the first repeat did not come.</summary>
    long EndOf(State s) => s.InRepeat
        ? s.LastMs + repeat.IntervalMs + LateRepeatSlackMs
        : s.TapStartMs + repeat.DelayMs + LateRepeatSlackMs;

    sealed class State
    {
        public long TapStartMs;
        public long LastMs;
        public bool InRepeat;
        public bool Decided;

        public static State NewTap(long nowMs) => new() { TapStartMs = nowMs, LastMs = nowMs };
    }
}
