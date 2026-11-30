using MacropadCompanion.Core.Input;

namespace MacropadCompanion.Core.Config;

/// <summary>
/// The settings read from config.jsonc (requirement 02). Immutable: a reload builds a new one and
/// swaps it in whole (D-031).
/// </summary>
public sealed record AppConfig(
    int Version,
    PadConfig Pad,
    IReadOnlyList<Binding> Global,
    IReadOnlyList<Profile> Profiles,
    ConfigOptions Options)
{
    /// <summary>The states of a session that show a Windows notification ("status" → "notify").</summary>
    public StatusNotify Notify { get; init; } = StatusNotify.Default;

    /// <summary>The inputs that have a binding with the given press kind, in any list.</summary>
    public bool HasBinding(string input, PressKind on) =>
        Global.Any(b => b.Input == input && b.On == on) ||
        Profiles.Any(p => p.Bindings.Any(b => b.Input == input && b.On == on));

    /// <summary>
    /// The inputs whose release matters as well as their press: the dictation key records for as long as it is
    /// held (D-043).
    /// </summary>
    public bool WantsRelease(string input) =>
        Global.Concat(Profiles.SelectMany(p => p.Bindings)).Any(b => b.Input == input && b.Action?.Type == "dictation");

    /// <summary>
    /// The inputs that are knob turns: those bound to an effort step, and those that move in the snippet list.
    /// Their keys can arrive more than once per click (options.knobPulsesPerClick, #69).
    /// </summary>
    public IReadOnlySet<string> KnobInputs()
    {
        var set = new HashSet<string>();
        foreach (Binding b in Global.Concat(Profiles.SelectMany(p => p.Bindings)))
        {
            switch (b.Action?.Details)
            {
                case EffortAction { Set: null } e when e.Step != 0: set.Add(b.Input); break;
                case SnippetsAction s: set.Add(s.Prev); set.Add(s.Next); break;
            }
        }
        return set;
    }
}

/// <summary>Names for the keys the pad sends, and the pad's lighting (opaque for now).</summary>
public sealed record PadConfig(string? Name, IReadOnlyDictionary<string, KeyChord> Inputs, JNode? Lighting);

/// <summary>
/// A profile: the foreground apps it matches, and its bindings. App-specific sections
/// (launch, focusInput, effort, dictation) are kept as nodes until the issues that use them.
/// </summary>
public sealed record Profile(
    string Id,
    string Name,
    IReadOnlyList<string> Processes,
    IReadOnlyList<Binding> Bindings,
    IReadOnlyDictionary<string, JNode> Sections,
    int Line)
{
    /// <summary>How to start the app when it is not running, or null when the profile does not say.</summary>
    public LaunchSpec? Launch { get; init; }

    /// <summary>How to find the input box, or null when the profile does not say.</summary>
    public FocusInputSpec? FocusInput { get; init; }

    /// <summary>How to change the reasoning level, or null when the profile does not say.</summary>
    public EffortConfig? Effort { get; init; }

    /// <summary>
    /// The send button, or null. It can be pressed only when the input box has text, so it tells whether the box
    /// was empty without reading the text (D-021). A snippet presses Enter only when the box was empty before.
    /// </summary>
    public UiaQuery? SendButton { get; init; }

    /// <summary>How dictation starts and stops (U6), or null: the record button, and what to do before it is pressed.</summary>
    public DictationSpec? Dictation { get; init; }

    /// <summary>True when the process name matches. "claude", "claude.exe" and "Claude.EXE" are the same.</summary>
    public bool Matches(string processName)
    {
        string p = Normalize(processName);
        return Processes.Any(x => Normalize(x) == p);
    }

    internal static string Normalize(string name)
    {
        string n = name.Trim().ToLowerInvariant();
        return n.EndsWith(".exe", StringComparison.Ordinal) ? n[..^4] : n;
    }
}

/// <summary>An input and how it is pressed, mapped to an action. A null action turns a global binding off.</summary>
public sealed record Binding(string Input, PressKind On, ActionSpec? Action, int Line);

/// <summary>
/// How to start an app (requirement 03, chapter 3.2): an exe path (environment variables allowed),
/// or the app ID of a packaged app such as Claude Desktop.
/// </summary>
public sealed record LaunchSpec(string? Path, string? AppId, string? Args);

/// <summary>What bringToFront does when the app is already in front.</summary>
public enum WhenFront { Nothing, NextWindow }

/// <summary>The items of a bringToFront action (requirement 03, chapter 3.3).</summary>
public sealed record BringToFrontAction(string ProfileId, bool Launch, WhenFront WhenFront);

/// <summary>An action: its type and its node. Types that are already built also have their items read into <see cref="Details"/>.</summary>
public sealed record ActionSpec(string Type, JNode Node)
{
    /// <summary>The checked items, for example a <see cref="BringToFrontAction"/>. Null for types not built yet.</summary>
    public object? Details { get; init; }

    public static readonly IReadOnlyList<string> KnownTypes =
    [
        "bringToFront", "focusInput", "effort", "sendKeys", "typeText", "sequence",
        "approve", "goToWaiting", "snippets", "snippet", "dictation", "clearInput", "stop", "pressButton", "profile", "run",
    ];

    /// <summary>Types that the settings may name but this version does not do yet (#82, #99).</summary>
    public static readonly IReadOnlyList<string> NotBuiltTypes = ["typeText", "sequence", "profile", "run"];
}

/// <summary>
/// The pressButton action: press one button of the app in front, found by UI Automation (D-046). For a part of the
/// screen that has no key, or whose key differs from view to view (the right panel of Claude Desktop).
/// </summary>
public sealed record PressButtonAction(UiaQuery Uia);

/// <summary>The keys of a sendKeys action, sent to the app in front one after another (requirement 02, chapter 6).</summary>
public sealed record SendKeysAction(IReadOnlyList<KeyChord> Keys)
{
    public const int MaxKeys = 8;
}

/// <summary>
/// The stop action (D-044): refuse the permission that waits, or, when none waits, send <see cref="Keys"/>
/// (Esc) to the app in front to stop its answer.
/// </summary>
public sealed record StopAction(KeyChord Keys);

/// <summary>Timing and port options (requirement 02, chapters 4 and 5; design 01, chapter 6).</summary>
/// <param name="KnobPulsesPerClick">How many keys the pad sends for one click of a knob. The DOIO KB16-01 sends 2 (#69).</param>
public sealed record ConfigOptions(int DoublePressMs, int HoldMs, int HooksPort, int KnobPulsesPerClick = 2)
{
    public static readonly ConfigOptions Default = new(350, 600, 47613, 2);
}

/// <summary>
/// Which states of a session show a Windows notification (requirement 05, chapter 3.4). Without a setting, only
/// an error does: the app shows no notice except for errors (D-045). The tray icon shows every state by its colour.
/// </summary>
public sealed record StatusNotify(bool Permission, bool Input, bool Done, bool Error)
{
    public static readonly StatusNotify Default = new(false, false, false, true);

    public bool Wants(Status.AgentState state) => state switch
    {
        Status.AgentState.NeedsPermission => Permission,
        Status.AgentState.NeedsInput => Input,
        Status.AgentState.Done => Done,
        Status.AgentState.Error => Error,
        _ => false,
    };
}

/// <summary>A message about the settings, with the line it refers to (0 when it has no line).</summary>
public sealed record ConfigMessage(string File, int Line, string Text)
{
    public override string ToString() => Line > 0 ? $"{File} の {Line} 行目: {Text}" : $"{File}: {Text}";
}

/// <summary>The result of reading config.jsonc. Config is null when there is at least one error.</summary>
public sealed record ConfigResult(AppConfig? Config, IReadOnlyList<ConfigMessage> Errors, IReadOnlyList<ConfigMessage> Warnings)
{
    public bool Ok => Config is not null;
}
