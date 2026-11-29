using MacropadCompanion.Actions;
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
/// Everything here runs on the UI thread (D-029). Actions on other apps go to the action thread.
/// Built so far: bringToFront (#49), focusInput (#50). The other action types come in later issues.
/// </summary>
internal sealed class AppController : IDisposable
{
    readonly HotkeyListener hotkeys = new();
    readonly System.Windows.Forms.Timer pressTimer = new();
    readonly KeyRepeat repeat = KeyRepeat.FromWindows(SystemInformation.KeyboardDelay, SystemInformation.KeyboardSpeed);
    readonly Dictionary<string, KeyChord> keysOfInputs = [];
    PressDetector? detector;
    AppConfig? config;

    readonly ActionRunner runner;
    readonly Action<Action> post;

    public AppController(ConfigService configService, Action<Action> post)
    {
        Config = configService;
        this.post = post;
        runner = new ActionRunner(post);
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

    /// <summary>Something the owner should see now (a balloon): the text, and true when it is a failure.</summary>
    public event Action<string, bool>? Notice;

    /// <summary>The settings in use, or null.</summary>
    public AppConfig? Current => config;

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
            string key = keysOfInputs.TryGetValue(e.Input, out KeyChord? k) ? k.Text : "?";
            var at = DateTimeOffset.Now;
            void Record(string result, string logResult, long? ms = null)
            {
                Recent.Add(new InputRecord(at, e.Input, key, e.Kind, process, r.Profile?.Id, r.Action?.Type, result));
                // The process name is not written to the log: only safe fields (D-015).
                Log.Write("input", ("input", e.Input), ("on", e.Kind.ToConfig()), ("profile", r.Profile?.Id),
                    ("source", r.Source), ("action", r.Action?.Type), ("result", logResult), ("ms", ms));
            }

            switch (r.Source)
            {
                case BindingOrigin.None: Record("割り当てなし", "no-binding"); continue;
                case BindingOrigin.TurnedOff: Record("このアプリでは止めてあります", "turned-off"); continue;
            }

            AppConfig used = config; // an action keeps the settings it started with (D-031)
            switch (r.Action!.Details)
            {
                case BringToFrontAction b:
                    Profile target = used.Profiles.First(p => p.Id == b.ProfileId);
                    runner.Enqueue(r.Action.Type,
                        () => WindowActivator.BringToFront(target, b, text => Notify(text, false)),
                        (outcome, ms) =>
                        {
                            Record(outcome.Message, outcome.Ok ? "ok" : "failed", ms);
                            if (!outcome.Ok) Notice?.Invoke(outcome.Message, true);
                        });
                    break;
                case null when r.Action.Type == "focusInput":
                    if (r.Profile is null) { Record("前面のアプリに合うプロファイルがないので、入力欄がわかりません", "no-profile"); break; }
                    Profile current = r.Profile;
                    IntPtr window = WindowFinder.ForegroundRoot();
                    runner.Enqueue(r.Action.Type,
                        () => InputFocuser.Focus(window, current),
                        (outcome, ms) =>
                        {
                            Record(outcome.Message, outcome.Ok ? "ok" : "failed", ms);
                            if (!outcome.Ok) Notice?.Invoke(outcome.Message, true);
                        });
                    break;
                default:
                    Record("受け取りました。このアクションはまだ作っていません", "not-implemented");
                    break;
            }
        }
    }

    /// <summary>Raise <see cref="Notice"/> from any thread.</summary>
    void Notify(string text, bool failure) => post(() => Notice?.Invoke(text, failure));

    public void Dispose()
    {
        pressTimer.Dispose();
        hotkeys.Dispose();
        runner.Dispose();
    }
}
