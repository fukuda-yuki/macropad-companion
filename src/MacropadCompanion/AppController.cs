using MacropadCompanion.Actions;
using MacropadCompanion.Apps;
using MacropadCompanion.Config;
using MacropadCompanion.Core.Bindings;
using MacropadCompanion.Core.Config;
using MacropadCompanion.Core.Diagnostics;
using MacropadCompanion.Core.Effort;
using MacropadCompanion.Core.Input;
using MacropadCompanion.Core.Snippets;
using MacropadCompanion.Core.Status;
using MacropadCompanion.Hooks;
using MacropadCompanion.Input;
using MacropadCompanion.Logging;

namespace MacropadCompanion;

/// <summary>
/// Connects the pad keys, the press detector, the bindings and the settings (design 01, chapter 4).
/// Everything here runs on the UI thread (D-029). Actions on other apps go to the action thread.
/// Built so far: bringToFront (#49), focusInput (#50), effort (#51), snippets (#52), snippet (D-039), dictation (#55),
/// the status from the hooks and goToWaiting (#53), approve (#54), sendKeys (#82), clearInput and stop (D-044),
/// pressButton (D-046).
/// The other action types come in later issues.
/// The app shows a notice only for an error (D-045): a success is seen in the other app itself.
/// </summary>
internal sealed class AppController : IDisposable
{
    readonly HotkeyListener hotkeys = new();
    readonly System.Windows.Forms.Timer pressTimer = new();
    readonly KeyRepeat repeat = KeyRepeat.FromWindows(SystemInformation.KeyboardDelay, SystemInformation.KeyboardSpeed);
    readonly Dictionary<string, KeyChord> keysOfInputs = [];
    KnobPulseFilter knobFilter = new(ConfigOptions.Default.KnobPulsesPerClick);
    IReadOnlySet<string> knobInputs = new HashSet<string>();
    PressDetector? detector;
    AppConfig? config;

    // Seeing the moment a pad key goes up (D-043): while a key the detector waits for is down, look at it every 15 ms.
    readonly System.Windows.Forms.Timer releaseTimer = new() { Interval = 15 };
    readonly Dictionary<string, (long AtMs, int Run)> repeatsWhileUp = [];
    bool releaseBlind;
    bool blindNoticed;
    /// <summary>The dictation keys that are down: where their press started recording, to stop it when a held key goes up.</summary>
    readonly Dictionary<string, (IntPtr Window, Profile Profile)> dictationHeld = [];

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

    readonly string hookToken = SecretStore.LoadOrCreate(AppPaths.SettingsFolder);
    HookServer? hooks;
    readonly System.Windows.Forms.Timer statusTimer = new() { Interval = 1000 };
    (string App, long SinceMs)? frontApp;
    readonly Approvals approvals = new();
    readonly Dictionary<long, HookServer.PermissionWait> permissionWaits = [];
    long lastStatusTickMs;

    public AppController(ConfigService configService, Action<Action> post)
    {
        state = new StateStore(AppPaths.SettingsFolder);
        state.Load();
        foreach ((string profile, string level) in state.Effort) effort.Restore(profile, level);
        effortTimer.Tick += (_, _) => OnEffortTimer();
        pickerTimer.Tick += (_, _) => OnPickerTimer();
        Snippets = new SnippetStore(AppPaths.SettingsFolder);
        statusTimer.Tick += (_, _) => OnStatusTimer();
        statusTimer.Start();
        Config = configService;
        this.post = post;
        runner = new ActionRunner(post);
        hotkeys.KeyDown += OnKeyDown;
        pressTimer.Tick += (_, _) => OnPressTimer();
        releaseTimer.Tick += (_, _) => OnReleaseTimer();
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

    /// <summary>Something went wrong and the owner should see it now (a balloon): the text, and true when it is a failure.</summary>
    public event Action<string, bool>? Notice;

    /// <summary>The state of each Claude session, from the hooks (requirement 05).</summary>
    public AgentStatus Status { get; } = new();

    /// <summary>The status changed: redraw the tray icon and its menu.</summary>
    public event Action? StatusChanged;

    /// <summary>A session needs the owner, finished or stopped, and its app is not in front.</summary>
    public event Action<StatusNotice>? StatusNoticed;

    /// <summary>The settings in use, or null.</summary>
    public AppConfig? Current => config;

    void OnConfigLoaded(ConfigResult result, bool changed)
    {
        if (!changed || result.Config is null) return;
        config = result.Config;
        detector = new PressDetector(config, repeat, seesRelease: !releaseBlind);
        pressTimer.Stop();
        releaseTimer.Stop();
        dictationHeld.Clear();
        knobFilter = new KnobPulseFilter(config.Options.KnobPulsesPerClick);
        knobInputs = config.KnobInputs();

        StartHooks(config.Options.HooksPort);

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
        // The pad sends a knob key twice for one click: count the click once (#69).
        if (knobInputs.Contains(input) && !knobFilter.Pass(input, nowMs))
        {
            Recent.Add(new InputRecord(DateTimeOffset.Now, input, key.Text, PressKind.Press, null, null, null, "1 目盛りの 2 回目なので、数えません"));
            Log.Write("input", ("input", input), ("result", "knob-extra-pulse"));
            return;
        }
        if (detector.Tracks(input) && !CanSeeRelease(input, key, nowMs)) return;
        Handle(detector.OnKey(input, nowMs));
        ScheduleTimer();
        if (detector.DownInputs.Count > 0) releaseTimer.Start();
    }

    /// <summary>
    /// A guard for D-043. Windows repeats a key only while it is down. So a run of repeats for a key that reads as
    /// "up" means that Windows does not show the app the state of that key now (for example while an app that runs
    /// as administrator is in front). Such a repeat is dropped, because it would count as a new press: this returns
    /// false. After three in a row the app goes back to telling a hold from the repeats, until a key reads "down" again.
    /// </summary>
    bool CanSeeRelease(string input, KeyChord key, long nowMs)
    {
        if (InputSender.IsKeyDown(key.VirtualKey))
        {
            repeatsWhileUp.Remove(input);
            // The state can be read again, and no press is half decided: tell a hold by the release again.
            if (releaseBlind && detector!.NextDeadlineMs is null)
            {
                releaseBlind = false;
                detector = new PressDetector(config!, repeat, seesRelease: true);
                Log.Write("release", ("result", "seen-again"));
            }
            return true;
        }
        if (releaseBlind) return true;
        bool afterAnother = repeatsWhileUp.TryGetValue(input, out var last) && nowMs - last.AtMs <= repeat.IntervalMs + 20;
        int run = afterAnother ? last.Run + 1 : 0;
        repeatsWhileUp[input] = (nowMs, run);
        if (run < 3) return run == 0;

        releaseBlind = true;
        repeatsWhileUp.Clear();
        releaseTimer.Stop();
        dictationHeld.Clear();
        detector = new PressDetector(config!, repeat);
        Log.Write("release", ("result", "blind"));
        if (!blindNoticed)
            Notice?.Invoke("キーを離した瞬間が、今は Windows からわかりません。長押しの見分けを、前のやり方（押してから少し待つ）に戻しました。「話す」を押している間だけ録音する動きは、その間は使えません。", true);
        blindNoticed = true;
        return false;
    }

    /// <summary>Look at the keys that are down. A key that went up is told to the detector, which decides the press.</summary>
    void OnReleaseTimer()
    {
        if (detector is null)
        {
            releaseTimer.Stop();
            return;
        }
        long now = Environment.TickCount64;
        foreach (string input in detector.DownInputs)
        {
            if (keysOfInputs.TryGetValue(input, out KeyChord? key) && InputSender.IsKeyDown(key.VirtualKey)) continue;
            Handle(detector.OnRelease(input, now));
        }
        if (detector.DownInputs.Count == 0) releaseTimer.Stop();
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
            if (e.Kind == PressKind.Release)
            {
                OnReleased(e);
                continue;
            }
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
                        () => WindowActivator.BringToFront(target, b, _ => { }),
                        (outcome, ms) =>
                        {
                            Record(outcome.Message, outcome.Ok ? "ok" : "failed", ms);
                            if (!outcome.Ok) Notice?.Invoke(outcome.Message, true);
                        });
                    break;
                case SendKeysAction sk:
                    IntPtr keysWindow = WindowFinder.ForegroundRoot();
                    runner.Enqueue(r.Action.Type,
                        () => KeySender.Send(keysWindow, sk.Keys),
                        (outcome, ms) =>
                        {
                            Record(outcome.Message, outcome.Ok ? "ok" : "failed", ms);
                            if (!outcome.Ok) Notice?.Invoke(outcome.Message, true);
                        });
                    break;
                case PressButtonAction pb:
                    IntPtr buttonWindow = WindowFinder.ForegroundRoot();
                    runner.Enqueue(r.Action.Type,
                        () => ButtonPresser.Press(buttonWindow, pb.Uia),
                        (outcome, ms) =>
                        {
                            Record(outcome.Message, outcome.Code ?? (outcome.Ok ? "ok" : "failed"), ms);
                            if (!outcome.Ok) Notice?.Invoke(outcome.Message, true);
                        });
                    break;
                case StopAction stop:
                    OnStop(stop, r.Profile, Record);
                    break;
                case null when r.Action.Type == "clearInput":
                    if (r.Profile is null) { Record("前面のアプリに合うプロファイルがないので、入力欄がわかりません", "no-profile"); break; }
                    Profile clearing = r.Profile;
                    IntPtr clearWindow = WindowFinder.ForegroundRoot();
                    runner.Enqueue(r.Action.Type,
                        () => InputClearer.Clear(clearWindow, clearing),
                        (outcome, ms) =>
                        {
                            Record(outcome.Message, outcome.Code ?? (outcome.Ok ? "ok" : "failed"), ms);
                            if (!outcome.Ok) Notice?.Invoke(outcome.Message, true);
                        });
                    break;
                case EffortAction ea:
                    OnEffort(r.Profile, ea, Record);
                    break;
                case SnippetsAction sa:
                    OnSnippets(sa, r.Profile, Record);
                    break;
                case SnippetAction one:
                    OnSnippet(one, r.Profile, Record);
                    break;
                case ApproveAction aa:
                    OnApprove(aa, text => Record(text, "approve", null));
                    break;
                case null when r.Action.Type == "goToWaiting":
                    GoToWaiting(text => Record(text, "goToWaiting", null));
                    break;
                case null when r.Action.Type == "dictation":
                    if (r.Profile is null) { Record("前面のアプリに合うプロファイルがないので、録音のボタンがわかりません", "no-profile"); break; }
                    Profile recorder = r.Profile;
                    IntPtr recordWindow = WindowFinder.ForegroundRoot();
                    // Remember where the press started recording: when the key is held and then goes up, stop there (D-043).
                    if (detector?.DownInputs.Contains(e.Input) == true) dictationHeld[e.Input] = (recordWindow, recorder);
                    runner.Enqueue(r.Action.Type,
                        () => DictationDriver.Toggle(recordWindow, recorder),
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

    /// <summary>
    /// A dictation key went up. A short press toggles and is done. A key held for holdMs or longer was
    /// "record while I hold": stop the recording that its press started (D-043).
    /// </summary>
    void OnReleased(PressEvent e)
    {
        if (!dictationHeld.Remove(e.Input, out var held) || config is null || e.HeldMs < config.Options.HoldMs) return;
        string key = keysOfInputs.TryGetValue(e.Input, out KeyChord? k) ? k.Text : "?";
        runner.Enqueue("dictation",
            () => DictationDriver.StopIfRecording(held.Window, held.Profile),
            (outcome, ms) =>
            {
                Recent.Add(new InputRecord(DateTimeOffset.Now, e.Input, key, PressKind.Release, null, held.Profile.Id, "dictation", outcome.Message));
                Log.Write("input", ("input", e.Input), ("on", PressKind.Release.ToConfig()), ("profile", held.Profile.Id),
                    ("action", "dictation"), ("result", outcome.Code ?? (outcome.Ok ? "ok" : "failed")), ("ms", ms));
                if (!outcome.Ok) Notice?.Invoke(outcome.Message, true);
            });
    }

    /// <summary>
    /// The stop key held (D-044). A permission of the app in front that waits for the pad is refused.
    /// When no app with a profile is in front, the oldest waiting permission is refused.
    /// Otherwise the stop key of the settings (Esc) goes to the app in front, which stops its answer.
    /// </summary>
    void OnStop(StopAction action, Profile? profile, Action<string, string, long?> record)
    {
        long now = Environment.TickCount64;
        ApproveAnswer? denied = approvals.DenyOldest(profile?.Id) ?? (profile is null ? approvals.DenyOldest(null) : null);
        if (denied is not null)
        {
            Answer(denied, now);
            overlay.Hide();
            record(denied.Text, "stop-deny", null);
            return;
        }
        if (profile is null)
        {
            record("許可待ちがなく、前面のアプリに合うプロファイルもないので、何もしませんでした", "stop-nothing", null);
            return;
        }
        IntPtr window = WindowFinder.ForegroundRoot();
        runner.Enqueue("stop",
            () => KeySender.Send(window, [action.Keys]),
            (outcome, ms) =>
            {
                record(outcome.Message, outcome.Ok ? "stop-keys" : "failed", ms);
                if (!outcome.Ok) Notice?.Invoke(outcome.Message, true);
            });
    }

    /// <summary>Send the answer to the hook request that waits, and update the status.</summary>
    void Answer(ApproveAnswer a, long now)
    {
        if (permissionWaits.Remove(a.Permission.Id, out HookServer.PermissionWait? w))
            w.Answer.TrySetResult(Approvals.ResponseJson(a.Decision, a.Permission.Grant));
        if (a.Decision != ApproveDecision.Deny) Status.OnAnswered(a.Permission.App, a.Permission.SessionId, now);
        StatusChanged?.Invoke();
        // The tool name and the kinds of session rules only, never the command or the rules (D-015).
        Log.Write("approve", ("decision", a.Decision), ("tool", a.Permission.ToolName),
            ("rules", a.Decision == ApproveDecision.AllowSession ? a.Permission.Grant?.Types : null));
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
                // The problem is the app's own text; the steps hold only step names and level ids (D-015).
                Log.Write("effort", ("profile", profile.Id), ("level", outcome.Level), ("confirmed", outcome.Confirmed),
                    ("result", outcome.Problem is null ? "ok" : "failed"), ("ms", ms), ("problem", outcome.Problem), ("steps", outcome.Steps));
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

    /// <summary>A key for one snippet (D-039, D-040): put that snippet in at once, found by its name in app-settings.json.</summary>
    void OnSnippet(SnippetAction action, Profile? profile, Action<string, string, long?> record)
    {
        IReadOnlyList<ConfigMessage> problems = Snippets.Load();
        if (problems.Count > 0)
            Notice?.Invoke("決まり文句のファイルに誤りがあります。前の決まり文句を使います。" + Environment.NewLine + string.Join(Environment.NewLine, problems.Take(2)), true);
        IntPtr window = WindowFinder.ForegroundRoot();
        // A press sends and a hold only puts the text in, as the key says (D-040).
        Snippet? snippet = Snippets.Current.Resolve(action);
        if (snippet is null)
        {
            string text = $"決まり文句「{action.Name}」がありません。タスクトレイのメニューの「設定（決まり文句）」で、同じ名前の決まり文句を作ってください";
            Notice?.Invoke(text, true);
            record(text, "snippet-missing", null);
            return;
        }
        runner.Enqueue("snippet",
            () => SnippetTyper.Type(window, profile, snippet),
            (outcome, ms) =>
            {
                record(outcome.Message, outcome.Code ?? (outcome.Ok ? "ok" : "failed"), ms);
                if (!outcome.Ok) Notice?.Invoke(outcome.Message, true);
            });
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
                    record(outcome.Message, outcome.Code ?? (outcome.Ok ? "ok" : "failed"), ms);
                    if (!outcome.Ok) Notice?.Invoke(outcome.Message, true);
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

    void StartHooks(int port)
    {
        if (hooks?.Port == port) return;
        hooks?.Dispose();
        hooks = new HookServer(port, hookToken, post);
        hooks.Received += OnHookEvent;
        hooks.Refused += OnHookRefused;
        if (hooks.Start() is string problem)
        {
            hooks.Dispose();
            hooks = null;
            Notice?.Invoke(problem, true);
            return;
        }
        RepairHooksFile();
    }

    long lastRepairCheckMs = long.MinValue;

    /// <summary>
    /// The hooks in Claude's settings.json carry another token or port, for example the token of a copy of the app
    /// that ran inside Claude Desktop (#66). Write them again with ours, so Claude's events are taken (D-036).
    /// Hooks the owner did not install are never added.
    /// </summary>
    void RepairHooksFile()
    {
        lastRepairCheckMs = Environment.TickCount64;
        (int port, string token) = HookAddress;
        if (ClaudeHooksFile.State(port, token) != HooksFileState.Stale) return;
        if (ClaudeHooksFile.Repair(port, token) is string problem) Notice?.Invoke(problem, true);
        else Log.Write("hooks", ("result", "token-repaired")); // no notice for a repair that worked (D-045)
    }

    void OnHookRefused(string reason)
    {
        // A wrong token: settings.json may have changed while the app ran. Look again, at most once a minute.
        if (reason == "token" && Environment.TickCount64 - lastRepairCheckMs >= 60_000) RepairHooksFile();
    }

    void OnHookEvent(HookEvent e, HookServer.PermissionWait? wait)
    {
        lastHookEventAt = DateTimeOffset.Now;
        long now = Environment.TickCount64;
        // A later event of the session means the permission was answered on the screen: close those requests.
        foreach (PendingPermission gone in approvals.OnSessionEvent(e.App, e.SessionId, e.EventName))
            if (permissionWaits.Remove(gone.Id, out HookServer.PermissionWait? w)) w.Answer.TrySetResult("");
        StatusNotice? notice = Status.OnEvent(e, now);
        if (wait is not null) HoldPermission(e, wait, now);
        AgentState after = Status.Sessions.FirstOrDefault(s => s.App == e.App && s.SessionId == e.SessionId)?.State ?? AgentState.Idle;
        Recent.Add(new InputRecord(DateTimeOffset.Now, "（Claude の知らせ）", e.EventName, PressKind.Press, null, null, "status", after.ToJapanese()));
        Log.Write("status", ("app", e.App), ("event", e.EventName), ("state", after), ("top", Status.Top));
        StatusChanged?.Invoke();
        // No notice while that app is in front: the owner sees it (requirement 05, chapter 3.4).
        // Only the states the settings name: without a setting, only an error (D-045).
        if (notice is not null && (config?.Notify ?? StatusNotify.Default).Wants(notice.Session.State) && AppInFront() != notice.Session.App)
            StatusNoticed?.Invoke(notice);
    }

    /// <summary>
    /// Keep a permission open for the pad. Plans and questions are not answered from the pad (requirement 05, chapter 4.5):
    /// they get "no decision" at once, and Claude asks on the screen.
    /// </summary>
    void HoldPermission(HookEvent e, HookServer.PermissionWait wait, long now)
    {
        if (e.ToolName is "AskUserQuestion" or "ExitPlanMode")
        {
            wait.Answer.TrySetResult("");
            return;
        }
        string name = Status.Sessions.FirstOrDefault(s => s.App == e.App && s.SessionId == e.SessionId)?.Name ?? "名前なし";
        PendingPermission p = approvals.Add(e, name, now);
        permissionWaits[p.Id] = wait;
        wait.Gone = () =>
        {
            approvals.Remove(p.Id);
            permissionWaits.Remove(p.Id);
        };
    }

    /// <summary>
    /// F20 (U5): the first press shows what would be answered, the second answers (requirement 05, chapter 4.3).
    /// The question is the only thing shown: after the answer it goes away, and Claude itself shows the result (D-045).
    /// </summary>
    void OnApprove(ApproveAction action, Action<string> record)
    {
        long now = Environment.TickCount64;
        IntPtr window = WindowFinder.ForegroundRoot();
        var open = approvals.Pending.Select(p => (p.App, p.SessionId)).ToHashSet();
        SessionView? screenOnly = Status.Sessions
            .Where(s => s.State is AgentState.NeedsPermission or AgentState.NeedsInput && !open.Contains((s.App, s.SessionId)))
            .OrderBy(s => s.SinceMs).FirstOrDefault();
        ApproveResult result = approvals.Press(action, now, screenOnly);
        switch (result)
        {
            case ApproveConfirm c:
                overlay.ShowText(c.Text, window, (int)Approvals.ConfirmMs);
                record("確認を出しました");
                break;
            case ApproveAnswer a:
                Answer(a, now);
                overlay.Hide();
                record(a.Text);
                break;
            case ApproveOnScreen o:
                overlay.ShowText(o.Text, window, 2000);
                BringAppToFront(o.App);
                record(o.Text);
                break;
            default:
                // Nothing waits: nothing to show.
                record(result.Text);
                break;
        }
    }

    /// <summary>The app name of the foreground app ("Claude"), from the profile that matches it.</summary>
    string? AppInFront()
    {
        if (config is null) return null;
        Profile? p = BindingResolver.FindProfile(config, Foreground.ProcessName());
        if (p is null) return null;
        return Status.Sessions.Select(s => s.App).FirstOrDefault(a => a.Equals(p.Id, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Every second: an app in front for 2 seconds counts as seen; every minute, stale sessions go idle.</summary>
    void OnStatusTimer()
    {
        long now = Environment.TickCount64;
        bool changed = false;
        string? app = AppInFront();
        if (app is null) frontApp = null;
        else if (frontApp?.App != app) frontApp = (app, now);
        else if (now - frontApp.Value.SinceMs >= 2000) changed |= Status.OnAppSeen(app, now);
        if (now - lastStatusTickMs >= 60_000)
        {
            lastStatusTickMs = now;
            changed |= Status.Tick(now);
        }
        if (changed) StatusChanged?.Invoke();
    }

    /// <summary>F22 (U9): bring the app of the session that waits to the front.</summary>
    void GoToWaiting(Action<string> record)
    {
        // Permission first, then a question, then done; the oldest first in each (requirement 05, chapter 4.6).
        SessionView? waiting = Status.Sessions
            .Where(s => s.State is AgentState.NeedsPermission or AgentState.NeedsInput or AgentState.Done)
            .OrderByDescending(s => s.State == AgentState.NeedsPermission)
            .ThenByDescending(s => s.State == AgentState.NeedsInput)
            .ThenBy(s => s.SinceMs).FirstOrDefault();
        if (waiting is null)
        {
            record("待っているセッションはありません");
            return;
        }
        BringAppToFront(waiting.App);
        record($"{waiting.App}（{waiting.Name}）を前に出します");
    }

    /// <summary>The token and port for the hooks in Claude's settings.json.</summary>
    DateTimeOffset? lastHookEventAt;

    /// <summary>
    /// One line for the diagnostics window (requirement 06, chapter 3.4; #103): whether the receiver listens,
    /// whether the hooks are in Claude's settings.json with this port and token, and when the last event came.
    /// </summary>
    public string HooksSummary
    {
        get
        {
            (int port, string token) = HookAddress;
            string listening = hooks is null ? "受け口: 動いていません" : $"受け口: 127.0.0.1:{port} で待っています";
            string file = Hooks.ClaudeHooksFile.State(port, token) switch
            {
                HooksFileState.Current => "Claude の hooks: 入っています",
                HooksFileState.Stale => "Claude の hooks: 入っていますが、合言葉かポートが古いです",
                _ => "Claude の hooks: 入っていません（メニューで入れられます）",
            };
            string last = lastHookEventAt is DateTimeOffset at ? $"最後の知らせ: {at.ToLocalTime():HH:mm:ss}" : "最後の知らせ: まだありません";
            return $"{listening}　｜　{file}　｜　{last}";
        }
    }

    public (int Port, string Token) HookAddress => (config?.Options.HooksPort ?? ConfigOptions.Default.HooksPort, hookToken);

    /// <summary>Bring the app of a session to the front, with the profile whose id is the app's name.</summary>
    public void BringAppToFront(string app)
    {
        Profile? profile = config?.Profiles.FirstOrDefault(p => p.Id.Equals(app, StringComparison.OrdinalIgnoreCase));
        if (profile is null)
        {
            Notice?.Invoke($"設定に「{app.ToLowerInvariant()}」のプロファイルがないので、{app} を前に出せません", true);
            return;
        }
        var action = new BringToFrontAction(profile.Id, false, WhenFront.Nothing);
        runner.Enqueue("goToWaiting",
            () => WindowActivator.BringToFront(profile, action, _ => { }),
            (outcome, ms) => { if (!outcome.Ok) Notice?.Invoke(outcome.Message, true); });
    }

    bool disposed;

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        pressTimer.Dispose();
        releaseTimer.Dispose();
        hotkeys.Dispose();
        runner.Dispose();
        effortTimer.Dispose();
        pickerTimer.Dispose();
        statusTimer.Dispose();
        foreach (HookServer.PermissionWait w in permissionWaits.Values) w.Answer.TrySetResult("");
        hooks?.Dispose();
        state.Dispose();
        overlay.Dispose();
    }
}
