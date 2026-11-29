using MacropadCompanion.Core.Input;

namespace MacropadCompanion.Core.Diagnostics;

/// <summary>One input and what came of it, for the diagnostics window (U13; requirement 06, chapter 3.4).</summary>
public sealed record InputRecord(
    DateTimeOffset At,
    string Input,
    string Key,
    PressKind Kind,
    string? Process,
    string? ProfileId,
    string? ActionType,
    string Result);

/// <summary>The last inputs, newest first. Keeps at most <see cref="Capacity"/> records.</summary>
public sealed class RecentInputs(int capacity = 20)
{
    readonly LinkedList<InputRecord> records = new();

    public int Capacity { get; } = capacity;

    public event Action? Changed;

    public void Add(InputRecord record)
    {
        records.AddFirst(record);
        while (records.Count > Capacity) records.RemoveLast();
        Changed?.Invoke();
    }

    public IReadOnlyList<InputRecord> Items => [.. records];
}
