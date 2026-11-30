using MacropadCompanion.Core.Config;

namespace MacropadCompanion.Core.Input;

/// <summary>A decided press: which input, how it was pressed, and when it was decided (milliseconds).</summary>
public sealed record PressEvent(string Input, PressKind Kind, long AtMs)
{
    /// <summary>For <see cref="PressKind.Release"/>: how long the key was down.</summary>
    public long HeldMs { get; init; }
}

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
/// Tells a single press, a double press and a hold apart (requirement 02, chapter 5; design 01, chapter 4).
/// <para>
/// An input that has no double or hold binding in any list is decided at once, on every key event.
/// An input with such a binding waits: for a second press up to doublePressMs, and for the hold up to holdMs.
/// </para>
/// <para>
/// There are two ways to see the end of a press. With <c>seesRelease</c> (D-043) the app tells the detector when
/// the key went up (<see cref="OnRelease"/>): a short press is decided the moment the key goes up, and a hold
/// when the key has been down for holdMs. Without it, Windows only says that a key went down and repeats that
/// while it is held, so a hold is seen as a run of repeats and a release as the end of them; a short press of a
/// key with a hold binding is then decided only after the repeat delay (about 0.65 s).
/// </para>
/// The times come from outside (no clock inside), so tests can give any times.
/// Not thread-safe: call it from one thread (the UI thread, D-029).
/// </summary>
public sealed class PressDetector
{
    /// <summary>How early the first repeat may come before the repeat delay, because of timing jitter.</summary>
    internal const int EarlyRepeatSlackMs = 60;
    /// <summary>How late a repeat may come after it was due.</summary>
    internal const int LateRepeatSlackMs = 150;

    readonly Func<string, PressKind, bool> hasBinding;
    readonly Func<string, bool> wantsRelease;
    readonly bool seesRelease;
    readonly int doubleMs;
    readonly int holdMs;
    readonly KeyRepeat repeat;
    readonly Dictionary<string, State> states = [];

    /// <param name="seesRelease">True when the caller reports every key that goes up with <see cref="OnRelease"/>.</param>
    /// <param name="wantsRelease">The inputs that also get a <see cref="PressKind.Release"/> event (only with seesRelease).</param>
    public PressDetector(Func<string, PressKind, bool> hasBinding, ConfigOptions options, KeyRepeat repeat,
        bool seesRelease = false, Func<string, bool>? wantsRelease = null)
    {
        this.hasBinding = hasBinding;
        this.seesRelease = seesRelease;
        this.wantsRelease = wantsRelease ?? (_ => false);
        doubleMs = options.DoublePressMs;
        holdMs = options.HoldMs;
        this.repeat = repeat;
    }

    public PressDetector(AppConfig config, KeyRepeat repeat, bool seesRelease = false)
        : this(config.HasBinding, config.Options, repeat, seesRelease, config.WantsRelease) { }

    /// <summary>A key event for the input arrived at the given time (one WM_HOTKEY, including repeats).</summary>
    public IReadOnlyList<PressEvent> OnKey(string input, long nowMs)
    {
        if (seesRelease) return OnKeyWithRelease(input, nowMs);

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

    /// <summary>The key of the input went up (only with seesRelease). A release nobody waits for is ignored.</summary>
    public IReadOnlyList<PressEvent> OnRelease(string input, long nowMs)
    {
        var output = new List<PressEvent>();
        if (!seesRelease || !states.TryGetValue(input, out State? s) || !s.Down) return output;
        Release(input, s, nowMs, output);
        return output;
    }

    /// <summary>Decide what can be decided by now. Call it at <see cref="NextDeadlineMs"/>.</summary>
    public IReadOnlyList<PressEvent> OnTick(long nowMs)
    {
        var output = new List<PressEvent>();
        foreach ((string input, State s) in states.ToList())
        {
            if (seesRelease)
            {
                if (s.Decided || DeadlineWithRelease(input, s) is not long at || nowMs < at) continue;
                // Still down after holdMs is a hold. Otherwise no second press came in time: a single press.
                bool hold = s.Down && hasBinding(input, PressKind.Hold);
                output.Add(new PressEvent(input, hold ? PressKind.Hold : PressKind.Press, nowMs));
                s.Decided = true;
                if (!s.Down) states.Remove(input);
                continue;
            }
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
    public long? NextDeadlineMs
    {
        get
        {
            if (states.Count == 0) return null;
            if (!seesRelease) return states.Min(kv => kv.Value.Decided ? EndOf(kv.Value) : DecisionOf(kv.Key, kv.Value));
            long? first = null;
            foreach ((string input, State s) in states)
            {
                if (s.Decided || DeadlineWithRelease(input, s) is not long at) continue;
                if (first is null || at < first) first = at;
            }
            return first;
        }
    }

    /// <summary>
    /// True when the detector must see how the input is pressed: it has a double or hold binding, or its release
    /// is wanted. Every other input is a press at once, on every key event.
    /// </summary>
    public bool Tracks(string input) =>
        hasBinding(input, PressKind.Double) || hasBinding(input, PressKind.Hold) || wantsRelease(input);

    /// <summary>True when an input waits for a decision.</summary>
    public bool IsWaiting(string input) => states.TryGetValue(input, out State? s) && !s.Decided;

    /// <summary>The inputs whose key is down now (only with seesRelease). The caller watches these keys for the release.</summary>
    public IReadOnlyList<string> DownInputs => seesRelease ? [.. states.Where(kv => kv.Value.Down).Select(kv => kv.Key)] : [];

    // ---- with release (D-043)

    IReadOnlyList<PressEvent> OnKeyWithRelease(string input, long nowMs)
    {
        var output = new List<PressEvent>();
        bool canDouble = hasBinding(input, PressKind.Double);
        bool canHold = hasBinding(input, PressKind.Hold);
        bool wants = wantsRelease(input);
        if (!canDouble && !canHold && !wants)
        {
            // Nothing to tell apart: every key event is a press at once, as a fast knob needs.
            output.Add(new PressEvent(input, PressKind.Press, nowMs));
            return output;
        }

        if (states.TryGetValue(input, out State? s))
        {
            if (s.Down)
            {
                // A repeat of the key that is still down. When the gap is too long for a repeat, the release was
                // missed: close the old press first, so the key cannot get stuck.
                long gap = nowMs - s.LastMs;
                bool repeatDue = s.InRepeat ? gap <= repeat.IntervalMs + LateRepeatSlackMs : gap <= repeat.DelayMs + LateRepeatSlackMs;
                if (repeatDue)
                {
                    s.InRepeat = true;
                    s.LastMs = nowMs;
                    return output;
                }
                Release(input, s, s.LastMs, output);
                states.TryGetValue(input, out s);
            }
            if (s is not null && !s.Decided)
            {
                // The first press was released and waits for a second one.
                if (canDouble && nowMs - s.TapStartMs <= doubleMs)
                {
                    output.Add(new PressEvent(input, PressKind.Double, nowMs));
                    State second = State.NewTap(nowMs);
                    second.Down = true;
                    second.Decided = true; // the second press is used up
                    states[input] = second;
                    return output;
                }
                output.Add(new PressEvent(input, PressKind.Press, nowMs));
            }
        }

        State tap = State.NewTap(nowMs);
        tap.Down = true;
        states[input] = tap;
        if (!canDouble && !canHold)
        {
            // Only the release is wanted: the press itself is decided at once.
            output.Add(new PressEvent(input, PressKind.Press, nowMs));
            tap.Decided = true;
        }
        return output;
    }

    void Release(string input, State s, long nowMs, List<PressEvent> output)
    {
        s.Down = false;
        long held = Math.Max(0, nowMs - s.TapStartMs);
        if (!s.Decided)
        {
            // Released before holdMs. With a double binding, wait for the rest of the double-press window.
            bool waitForSecond = hasBinding(input, PressKind.Double) && held < doubleMs;
            if (!waitForSecond)
            {
                output.Add(new PressEvent(input, PressKind.Press, nowMs));
                s.Decided = true;
            }
        }
        if (wantsRelease(input)) output.Add(new PressEvent(input, PressKind.Release, nowMs) { HeldMs = held });
        if (s.Decided) states.Remove(input);
    }

    /// <summary>When an undecided press is decided without another key event, or null when only a release decides it.</summary>
    long? DeadlineWithRelease(string input, State s)
    {
        if (s.Down)
        {
            if (hasBinding(input, PressKind.Hold)) return s.TapStartMs + holdMs;
            // No hold binding: nothing more can come after the double-press window, even while the key is down.
            return hasBinding(input, PressKind.Double) ? s.TapStartMs + doubleMs : null;
        }
        return s.TapStartMs + doubleMs;
    }

    // ---- without release (the repeats of Windows)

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
        public bool Down;

        public static State NewTap(long nowMs) => new() { TapStartMs = nowMs, LastMs = nowMs };
    }
}
