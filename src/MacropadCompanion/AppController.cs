using MacropadCompanion.Actions;
using MacropadCompanion.Apps;
using MacropadCompanion.Config;
using MacropadCompanion.Core.Bindings;
using MacropadCompanion.Core.Config;
using MacropadCompanion.Core.Diagnostics;
using MacropadCompanion.Core.Effort;
using MacropadCompanion.Core.Input;
using MacropadCompanion.Core.Snippets;
using MacropadCompanion.Input;
using MacropadCompanion.Logging;

namespace MacropadCompanion;

/// <summary>
/// Connects the pad keys, the press detector, the bindings and the settings (design 01, chapter 4).
/// Everything here runs on the UI thread (D-029). Actions on other apps go to the action thread.
/// Built so far: bringToFront (#49), focusInput (#50), effort (#51), snippets (#52), dictation (#55). The other action types come in later issues.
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

    readonly EffortStepper effort = new();
    readonly System.Windows.Forms.Timer effortTimer = new();
    readonly Dictionary<string, (Profile Profile, IntPtr Window)> effortWaiting = [];
    readonly StateStore state;
    readonly UI.Overlay overlay = new();

    readonly SnippetPicker picker = new();
    readonly System.Windows.Forms.Timer pickerTimer = new();
    (SnippetsAction Action, IntPtr Window, Profile? Profile)? pickerTarget;

    public AppController(ConfigService configService, Action<Action> post)
    {
        state = new StateStore(AppPaths.SettingsFolder);
        state.Load();
        foreach ((string profile, string level) in state.Effort) effort.Restore(profile, level);
        effortTimer.Tick += (_, _) => OnEffortTimer();
        pickerTimer.Tick += (_, _) => OnPickerTimer();
        Snippets = new SnippetStore(AppPaths.SettingsFolder);
        Config = configService;
        this.post = post;
        runner = new ActionRunner(post);
        hotkeys.KeyDown += OnKeyDown;
        pressTimer.Tick += (_, _) => OnPressTimer();
        Config.Loaded += OnConfigLoaded;
    }

    public ConfigService Config { get; }

    /// <summary>The snippets (app-settings.json), shared with the settings window.</summary>
    public SnippetStore Snippets { get; }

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

            if (picker.IsOpen && pickerTarget is { } pt && OnPickerInput(e.Input, r.Action?.Details is SnippetsAction, pt, Record)) continue;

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
                case EffortAction ea:
                    OnEffort(r.Profile, ea, Record);
                    break;
                case SnippetsAction sa:
                    OnSnippets(sa, r.Profile, Record);
                    break;
                case null when r.Action.Type == "dictation":
                    if (r.Profile is null) { Record("前面のアプリに合うプロファイルがないので、録音のボタンがわかりません", "no-profile"); break; }
                    Profile recorder = r.Profile;
                    IntPtr recordWindow = WindowFinder.ForegroundRoot();
                    runner.Enqueue(r.Action.Type,
                        () => DictationDriver.Toggle(recordWindow, recorder),
                        (outcome, ms) =>
                        {
                            Record(outcome.Message, outcome.Ok ? "ok" : "failed", ms);
                            if (outcome.Ok) overlay.ShowText(outcome.Message, recordWindow, 1500);
                            else Notice?.Invoke(outcome.Message, true);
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

    /// <summary>The knob turned or was pressed (U3; requirement 04). The overlay shows the change; the app changes after the hand stops.</summary>
    void OnEffort(Profile? profile, EffortAction action, Action<string, string, long?> record)
    {
        if (profile?.Effort is not { } cfg)
        {
            record("前面のアプリに、推論の変え方の設定がありません", "no-effort", null);
            return;
        }
        IntPtr window = WindowFinder.ForegroundRoot();
        long now = Environment.TickCount64;
        if (action.Set is not null)
        {
            EffortRequest? request = effort.Set(profile, cfg, action.Set);
            overlay.ShowText($"{profile.Name} 推論: → {action.Set}", window, null);
            if (request is not null) RunEffort(profile, cfg, request, window);
            record($"推論を {action.Set} にします", "effort-set", null);
            return;
        }
        EffortUpdate update = effort.Step(profile, cfg, action.Step, now);
        overlay.ShowText(update.Display, window, update.ApplyAtMs is null ? 1500 : null);
        if (update.ApplyAtMs is long at)
        {
            effortWaiting[profile.Id] = (profile, window);
            ScheduleEffort(at);
        }
        record(update.Display, "effort-step", null);
    }

    void ScheduleEffort(long atMs)
    {
        effortTimer.Stop();
        effortTimer.Interval = (int)Math.Clamp(atMs - Environment.TickCount64, 1, int.MaxValue);
        effortTimer.Start();
    }

    void OnEffortTimer()
    {
        effortTimer.Stop();
        long now = Environment.TickCount64;
        foreach ((string id, (Profile profile, IntPtr window)) in effortWaiting.ToList())
        {
            EffortConfig cfg = profile.Effort!;
            EffortRequest? request = effort.TakeRequest(profile, cfg, now);
            if (request is null)
            {
                // Still turning, or a change is running: look again soon.
                if (effort.HasPending(id)) ScheduleEffort(now + 100);
                continue;
            }
            effortWaiting.Remove(id);
            RunEffort(profile, cfg, request, window);
        }
    }

    void RunEffort(Profile profile, EffortConfig cfg, EffortRequest request, IntPtr window)
    {
        runner.Enqueue("effort",
            () => EffortDriver.Apply(window, profile, cfg, request),
            problem => new EffortOutcome(null, false, problem),
            (outcome, ms) =>
            {
                string text = effort.Finished(profile, cfg, outcome.Level, outcome.Confirmed);
                if (outcome.Problem is not null) text += $"（{outcome.Problem}）";
                overlay.ShowText(text, window, effort.HasPending(profile.Id) ? null : 1500);
                state.SetEffort(effort.Snapshot());
                Recent.Add(new InputRecord(DateTimeOffset.Now, "（推論）", "", PressKind.Press, null, profile.Id, "effort", text));
                Log.Write("effort", ("profile", profile.Id), ("level", outcome.Level), ("confirmed", outcome.Confirmed),
                    ("result", outcome.Problem is null ? "ok" : "failed"), ("ms", ms));
                if (effort.HasPending(profile.Id))
                {
                    effortWaiting[profile.Id] = (profile, window);
                    ScheduleEffort(Environment.TickCount64);
                }
            });
    }

    /// <summary>The snippets key (F24): open the list, or close it when it is open (U12; requirement 01, chapter 4).</summary>
    void OnSnippets(SnippetsAction action, Profile? profile, Action<string, string, long?> record)
    {
        if (picker.IsOpen)
        {
            ClosePicker();
            record("決まり文句の一覧を閉じました", "snippets-close", null);
            return;
        }
        IReadOnlyList<ConfigMessage> problems = Snippets.Load();
        if (problems.Count > 0)
            Notice?.Invoke("決まり文句のファイルに誤りがあります。前の決まり文句を使います。" + Environment.NewLine + string.Join(Environment.NewLine, problems.Take(2)), true);
        IntPtr window = WindowFinder.ForegroundRoot();
        long now = Environment.TickCount64;
        if (!picker.Toggle(Snippets.Current.Snippets, now))
        {
            overlay.ShowText("決まり文句がありません。タスクトレイのメニューの「設定」で足せます", window, 3000);
            record("決まり文句がありません", "snippets-empty", null);
            return;
        }
        pickerTarget = (action, window, profile);
        overlay.ShowText(picker.Render(), window, null);
        SchedulePicker();
        record("決まり文句の一覧を出しました", "snippets-open", null);
    }

    /// <summary>
    /// A key while the list is open. The knob moves and chooses; the snippets key goes on to close the list.
    /// Any other key closes the list and then does its own work. Returns true when the key was used here.
    /// </summary>
    bool OnPickerInput(string input, bool isSnippetsKey, (SnippetsAction Action, IntPtr Window, Profile? Profile) target, Action<string, string, long?> record)
    {
        long now = Environment.TickCount64;
        SnippetsAction a = target.Action;
        if (input == a.Prev || input == a.Next)
        {
            picker.Move(input == a.Prev ? -1 : 1, now);
            overlay.ShowText(picker.Render(), target.Window, null);
            SchedulePicker();
            record($"決まり文句: {picker.Current?.Name} を選んでいます", "snippets-move", null);
            return true;
        }
        if (input == a.Choose)
        {
            Snippet? chosen = picker.Choose();
            ClosePicker();
            if (chosen is null) return true;
            runner.Enqueue("snippets",
                () => SnippetTyper.Type(target.Window, target.Profile, chosen),
                (outcome, ms) =>
                {
                    record(outcome.Message, outcome.Ok ? "ok" : "failed", ms);
                    if (outcome.Ok) overlay.ShowText(outcome.Message, target.Window, 1500);
                    else Notice?.Invoke(outcome.Message, true);
                });
            return true;
        }
        // Not a key of the list. The snippets key itself closes the list through its binding.
        if (!isSnippetsKey) ClosePicker();
        return false;
    }

    void SchedulePicker()
    {
        pickerTimer.Stop();
        if (picker.CloseAtMs is not long at) return;
        pickerTimer.Interval = (int)Math.Clamp(at - Environment.TickCount64, 1, int.MaxValue);
        pickerTimer.Start();
    }

    void OnPickerTimer()
    {
        pickerTimer.Stop();
        if (picker.Tick(Environment.TickCount64)) ClosePicker();
        else SchedulePicker();
    }

    void ClosePicker()
    {
        picker.Close();
        pickerTarget = null;
        pickerTimer.Stop();
        overlay.Hide();
    }

    /// <summary>Raise <see cref="Notice"/> from any thread.</summary>
    void Notify(string text, bool failure) => post(() => Notice?.Invoke(text, failure));

    public void Dispose()
    {
        pressTimer.Dispose();
        hotkeys.Dispose();
        runner.Dispose();
        effortTimer.Dispose();
        pickerTimer.Dispose();
        state.Dispose();
        overlay.Dispose();
    }
}
