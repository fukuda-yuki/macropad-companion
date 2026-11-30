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
/// the status from the hooks and goToWaiting (#53),
/// approve (#54). The other action types come in later issues.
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
        detector = new PressDetector(config, repeat);
        pressTimer.Stop();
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
                if (outcome.Ok) overlay.ShowText(outcome.Message, window, 1500);
                else Notice?.Invoke(outcome.Message, true);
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
        else Notice?.Invoke("Claude の知らせの設定（settings.json）の合言葉が古かったので、今の合言葉に直しました。", false);
    }

    void OnHookRefused(string reason)
    {
        // A wrong token: settings.json may have changed while the app ran. Look again, at most once a minute.
        if (reason == "token" && Environment.TickCount64 - lastRepairCheckMs >= 60_000) RepairHooksFile();
    }

    void OnHookEvent(HookEvent e, HookServer.PermissionWait? wait)
    {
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
        if (notice is not null && AppInFront() != notice.Session.App) StatusNoticed?.Invoke(notice);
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

    /// <summary>F20 / F21 (U5): the first press shows what would be answered, the second answers once (requirement 05, chapter 4.3).</summary>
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
                if (permissionWaits.Remove(a.Permission.Id, out HookServer.PermissionWait? w))
                    w.Answer.TrySetResult(Approvals.ResponseJson(a.Decision));
                if (a.Decision == ApproveDecision.AllowOnce) Status.OnAnswered(a.Permission.App, a.Permission.SessionId, now);
                StatusChanged?.Invoke();
                overlay.ShowText(a.Text, window, 1500);
                // The tool name only, never the command (D-015).
                Log.Write("approve", ("decision", a.Decision), ("tool", a.Permission.ToolName));
                record(a.Text);
                break;
            case ApproveOnScreen o:
                overlay.ShowText(o.Text, window, 2000);
                BringAppToFront(o.App);
                record(o.Text);
                break;
            default:
                overlay.ShowText(result.Text, window, 1500);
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
            overlay.ShowText("待っているセッションはありません", WindowFinder.ForegroundRoot(), 1500);
            record("待っているセッションはありません");
            return;
        }
        BringAppToFront(waiting.App);
        record($"{waiting.App}（{waiting.Name}）を前に出します");
    }

    /// <summary>The token and port for the hooks in Claude's settings.json.</summary>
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
            () => WindowActivator.BringToFront(profile, action, text => Notify(text, false)),
            (outcome, ms) => { if (!outcome.Ok) Notice?.Invoke(outcome.Message, true); });
    }

    /// <summary>Raise <see cref="Notice"/> from any thread.</summary>
    void Notify(string text, bool failure) => post(() => Notice?.Invoke(text, failure));

    bool disposed;

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        pressTimer.Dispose();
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
