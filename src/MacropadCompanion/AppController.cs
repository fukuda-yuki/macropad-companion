using MacropadCompanion.Apps;
using MacropadCompanion.Config;
using MacropadCompanion.Core.Bindings;
using MacropadCompanion.Core.Config;
using MacropadCompanion.Core.Diagnostics;
using MacropadCompanion.Core.Input;
using MacropadCompanion.Input;
using MacropadCompanion.Logging;

namespace MacropadCompanion;

/// <summary>
/// Connects the pad keys, the press detector, the bindings and the settings (design 01, chapter 4).
/// Everything here runs on the UI thread (D-029). Actions are not run yet: issue #49 and later add them.
/// </summary>
internal sealed class AppController : IDisposable
{
    readonly HotkeyListener hotkeys = new();
    readonly System.Windows.Forms.Timer pressTimer = new();
    readonly KeyRepeat repeat = KeyRepeat.FromWindows(SystemInformation.KeyboardDelay, SystemInformation.KeyboardSpeed);
    readonly Dictionary<string, KeyChord> keysOfInputs = [];
    PressDetector? detector;
    AppConfig? config;

    public AppController(ConfigService configService)
    {
        Config = configService;
        hotkeys.KeyDown += OnKeyDown;
        pressTimer.Tick += (_, _) => OnPressTimer();
        Config.Loaded += OnConfigLoaded;
    }

    public ConfigService Config { get; }

    public RecentInputs Recent { get; } = new();

    /// <summary>Keys that could not be registered by the last registration.</summary>
    public IReadOnlyList<HotkeyFailure> HotkeyFailures { get; private set; } = [];

    /// <summary>The keys and the times Windows repeats them, for the diagnostics window.</summary>
    public KeyRepeat Repeat => repeat;

    /// <summary>Hotkey failures changed.</summary>
    public event Action? HotkeysChanged;

    void OnConfigLoaded(ConfigResult result, bool changed)
    {
        if (!changed || result.Config is null) return;
        config = result.Config;
        detector = new PressDetector(config, repeat);
        pressTimer.Stop();

        keysOfInputs.Clear();
        foreach ((string input, KeyChord key) in config.Pad.Inputs) keysOfInputs[input] = key;
        if (!hotkeys.Has(config.Pad.Inputs))
        {
            HotkeyFailures = hotkeys.Register(config.Pad.Inputs);
            foreach (HotkeyFailure f in HotkeyFailures) Log.Write("hotkey", ("input", f.Input), ("key", f.Key.Text), ("error", f.Error));
            Log.Write("hotkey", ("registered", hotkeys.Registered.Count));
            HotkeysChanged?.Invoke();
        }
    }

    void OnKeyDown(string input, KeyChord key, long nowMs)
    {
        if (detector is null) return;
        Handle(detector.OnKey(input, nowMs));
        ScheduleTimer();
    }

    void OnPressTimer()
    {
        pressTimer.Stop();
        if (detector is null) return;
        Handle(detector.OnTick(Environment.TickCount64));
        ScheduleTimer();
    }

    void ScheduleTimer()
    {
        pressTimer.Stop();
        if (detector?.NextDeadlineMs is not long deadline) return;
        pressTimer.Interval = (int)Math.Clamp(deadline - Environment.TickCount64, 1, int.MaxValue);
        pressTimer.Start();
    }

    void Handle(IReadOnlyList<PressEvent> events)
    {
        if (config is null) return;
        foreach (PressEvent e in events)
        {
            string? process = Foreground.ProcessName();
            Resolution r = BindingResolver.Resolve(config, e.Input, e.Kind, process);
            (string result, string logResult) = r.Source switch
            {
                BindingOrigin.None => ("割り当てなし", "no-binding"),
                BindingOrigin.TurnedOff => ("このアプリでは止めてあります", "turned-off"),
                _ => ("受け取りました。アクションはまだ作っていません", "not-implemented"),
            };
            string key = keysOfInputs.TryGetValue(e.Input, out KeyChord? k) ? k.Text : "?";
            Recent.Add(new InputRecord(DateTimeOffset.Now, e.Input, key, e.Kind, process, r.Profile?.Id, r.Action?.Type, result));
            // The process name is not written to the log: only safe fields (D-015).
            Log.Write("input", ("input", e.Input), ("on", e.Kind.ToConfig()), ("profile", r.Profile?.Id),
                ("source", r.Source), ("action", r.Action?.Type), ("result", logResult));
        }
    }

    public void Dispose()
    {
        pressTimer.Dispose();
        hotkeys.Dispose();
    }
}
