using MacropadCompanion.Core.Config;

namespace MacropadCompanion.Core.Effort;

/// <summary>What the stepper wants done after a knob event.</summary>
/// <param name="Display">The text for the overlay, such as "Claude 推論: high → xhigh".</param>
/// <param name="ApplyAtMs">When to apply the pending change (after the hand stops), or null for nothing to apply.</param>
public sealed record EffortUpdate(string Display, long? ApplyAtMs);

/// <summary>A change to make in the app: from the level the stepper believes, by a number of steps or to a level.</summary>
/// <param name="From">The level the count started from (the app may show another; then the count starts again there).</param>
/// <param name="Delta">Steps to move, used when <paramref name="Set"/> is null.</param>
/// <param name="Set">The level to set (the knob press).</param>
public sealed record EffortRequest(string ProfileId, string From, int Delta, string? Set)
{
    /// <summary>The level to go to, counting from the level that was read in the app.</summary>
    public string TargetFrom(string actual, EffortConfig config) =>
        Set ?? EffortStepper.Move(config, actual, Delta);
}

/// <summary>
/// Remembers the reasoning level of each app and counts the knob clicks (requirement 04; D-013).
/// While the knob turns, only the display changes. When the hand stops for settleMs, one change is applied.
/// A press of the knob sets a level at once. The level is "estimated" until the app or hooks confirm it.
/// Not thread-safe: the UI thread owns it (D-029).
/// </summary>
public sealed class EffortStepper
{
    sealed class State
    {
        public required string Level;
        public bool Estimated = true;
        public int Pending;        // clicks counted, not applied yet
        public long LastClickMs;
        public bool Applying;      // a change is running on the action thread
        public bool ConfirmEnd;    // send the end level to confirm an estimate
    }

    readonly Dictionary<string, State> states = [];

    /// <summary>Levels remembered from the last run (state.json): used as estimates.</summary>
    public void Restore(string profileId, string level) => states[profileId] = new State { Level = level, Estimated = true };

    /// <summary>The level and whether it is an estimate, or null when nothing is known for the profile.</summary>
    public (string Level, bool Estimated)? Get(string profileId) =>
        states.TryGetValue(profileId, out State? s) ? (s.Level, s.Estimated) : null;

    /// <summary>The levels to save, by profile.</summary>
    public IReadOnlyDictionary<string, string> Snapshot() => states.ToDictionary(kv => kv.Key, kv => kv.Value.Level);

    State StateOf(Profile profile, EffortConfig config)
    {
        if (!states.TryGetValue(profile.Id, out State? s) || !config.Levels.Contains(s.Level))
        {
            // Nothing known: start from the middle level, as an estimate. A read before the change corrects it.
            s = new State { Level = config.Levels[config.Levels.Count / 2] };
            states[profile.Id] = s;
        }
        return s;
    }

    /// <summary>The knob turned by one click (+1 or -1).</summary>
    public EffortUpdate Step(Profile profile, EffortConfig config, int step, long nowMs)
    {
        State s = StateOf(profile, config);
        string from = s.Level;
        int before = s.Pending;
        if (config.Ends == EffortEnds.Wrap) s.Pending += step;
        // Clicks past the end are not counted (requirement 04, chapter 2).
        else s.Pending = IndexOf(config, Move(config, from, s.Pending + step)) - IndexOf(config, from);
        s.LastClickMs = nowMs;

        string head = $"{profile.Name} 推論: {from}{(s.Estimated ? "（推定）" : "")}";
        if (s.Pending != 0)
            return new EffortUpdate($"{head} → {Move(config, from, s.Pending)}", nowMs + config.SettleMs);

        bool atEnd = before == 0 && step != 0 && config.Ends == EffortEnds.Stop;
        string end = atEnd ? (step > 0 ? "（いちばん上）" : "（いちばん下）") : "";
        // At the end with a confirmed level, nothing is sent. With an estimate, the end level is sent to confirm it.
        s.ConfirmEnd = atEnd && s.Estimated;
        return new EffortUpdate($"{head}{end}", s.ConfirmEnd ? nowMs + config.SettleMs : null);
    }

    /// <summary>
    /// The change to apply now, when the hand has stopped for settleMs and no change is running; else null.
    /// The pending clicks are taken.
    /// </summary>
    public EffortRequest? TakeRequest(Profile profile, EffortConfig config, long nowMs)
    {
        State s = StateOf(profile, config);
        if (s.Applying || nowMs - s.LastClickMs < config.SettleMs) return null;
        if (s.Pending == 0 && !s.ConfirmEnd) return null;
        var request = s.Pending == 0
            ? new EffortRequest(profile.Id, s.Level, 0, s.Level)
            : new EffortRequest(profile.Id, s.Level, s.Pending, null);
        s.Pending = 0;
        s.ConfirmEnd = false;
        s.Applying = true;
        return request;
    }

    /// <summary>The knob was pressed: set a level at once. Clicks counted so far are dropped (chapter 4).</summary>
    public EffortRequest? Set(Profile profile, EffortConfig config, string level)
    {
        State s = StateOf(profile, config);
        s.Pending = 0;
        s.ConfirmEnd = false;
        if (s.Applying) return null;
        s.Applying = true;
        return new EffortRequest(profile.Id, s.Level, 0, level);
    }

    /// <summary>True when clicks wait to be applied for the profile.</summary>
    public bool HasPending(string profileId) => states.TryGetValue(profileId, out State? s) && s.Pending != 0;

    /// <summary>A change finished. <paramref name="level"/> is the level read in the app afterwards, or the level sent when it could not be read.</summary>
    public string Finished(Profile profile, EffortConfig config, string? level, bool confirmed)
    {
        State s = StateOf(profile, config);
        s.Applying = false;
        if (level is not null && config.Levels.Contains(level))
        {
            s.Level = level;
            s.Estimated = !confirmed;
        }
        string text = $"{profile.Name} 推論: {s.Level}{(s.Estimated ? "（推定）" : "")}";
        if (s.Pending != 0) text += $" → {Move(config, s.Level, s.Pending)}";
        return text;
    }

    /// <summary>The app or hooks showed the level: use it (requirement 04, chapter 6).</summary>
    public void Confirm(string profileId, string level)
    {
        if (!states.TryGetValue(profileId, out State? s)) states[profileId] = s = new State { Level = level };
        s.Level = level;
        s.Estimated = false;
    }

    /// <summary>The level after moving by delta steps from a level, stopping or wrapping at the ends.</summary>
    public static string Move(EffortConfig config, string from, int delta)
    {
        int n = config.Levels.Count;
        int i = Math.Max(0, IndexOf(config, from));
        int j = config.Ends == EffortEnds.Wrap ? ((i + delta) % n + n) % n : Math.Clamp(i + delta, 0, n - 1);
        return config.Levels[j];
    }

    static int IndexOf(EffortConfig config, string level)
    {
        for (int i = 0; i < config.Levels.Count; i++)
            if (config.Levels[i] == level) return i;
        return -1;
    }
}
