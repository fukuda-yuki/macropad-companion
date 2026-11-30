using MacropadCompanion.Core.Input;

namespace MacropadCompanion.Core.Config;

/// <summary>
/// Reads config.jsonc and checks it (requirement 02, chapters 4 to 9). Every problem gets a line number
/// and a plain Japanese message. Unknown items are errors, so that typing mistakes are found.
/// The JSON Schema is only for the editor; this reader is the real check (requirement 02, chapter 9).
/// </summary>
public static class ConfigReader
{
    public const string FileName = "config.jsonc";

    static readonly string[] RootKeys = ["$schema", "version", "pad", "global", "profiles", "status", "options"];
    static readonly string[] PadKeys = ["name", "inputs", "lighting"];
    static readonly string[] GlobalKeys = ["bindings"];
    static readonly string[] ProfileKeys = ["id", "name", "match", "launch", "focusInput", "sendButton", "dictation", "effort", "bindings"];
    static readonly string[] ProfileSections = ["launch", "focusInput", "sendButton", "dictation", "effort"];
    static readonly string[] MatchKeys = ["process"];
    static readonly string[] BindingKeys = ["input", "on", "action"];
    static readonly string[] OptionKeys = ["doublePressMs", "holdMs", "hooksPort", "knobPulsesPerClick"];
    static readonly string[] LaunchKeys = ["path", "appId", "args"];
    static readonly string[] FocusInputKeys = ["uia", "fallback"];
    static readonly string[] UiaKeys = ["controlType", "className", "name", "namePrefix", "nameContains"];
    static readonly string[] EffortKeys = ["levels", "names", "ends", "settleMs", "apply", "read"];
    static readonly string[] EffortMenuKeys = ["type", "open", "submenu", "items"];
    static readonly string[] EffortItemsKeys = ["controlType"];
    static readonly string[] EffortStepKeys = ["type", "down", "up", "waitMs"];
    static readonly string[] EffortReadKeys = ["uia", "hooks"];
    static readonly string[] EffortActionKeys = ["type", "step", "set"];
    static readonly string[] BringToFrontKeys = ["type", "profile", "launch", "whenFront"];
    static readonly string[] SnippetsActionKeys = ["type", "prev", "next", "choose"];
    static readonly string[] SnippetActionKeys = ["type", "name", "enter"];
    static readonly string[] ApproveActionKeys = ["type", "decision", "confirm"];
    static readonly string[] SendKeysActionKeys = ["type", "keys"];
    static readonly string[] PressButtonActionKeys = ["type", "uia"];
    static readonly string[] DictationKeys = ["uia", "stop", "focusFirst"];
    static readonly string[] StopActionKeys = ["type", "keys"];

    public static ConfigResult Read(string text)
    {
        var ctx = new Context();
        JNode root;
        try
        {
            root = JsonTree.Parse(text);
        }
        catch (JsonSyntaxError e)
        {
            ctx.Error(e.Line, e.Message);
            return ctx.Result(null);
        }

        if (!ctx.Expect(root, JKind.Object, "設定の全体")) return ctx.Result(null);
        ctx.CheckKeys(root, RootKeys, "設定の一番外側");

        JNode? version = root["version"];
        if (version is null) ctx.Error(root.Line, "「version」がありません。今の版は 1 です。");
        else if (version.Kind != JKind.Number || version.Number != 1) ctx.Error(version.Line, "「version」は 1 にしてください。");

        // Names written in pad.inputs, also those with a wrong key, so that one wrong key gives one error.
        var declared = new HashSet<string>();
        PadConfig? pad = ReadPad(ctx, root, declared);
        IReadOnlyCollection<string> inputs = declared;
        ctx.Inputs = declared;

        var global = new List<Binding>();
        JNode? g = root["global"];
        if (g is not null && ctx.Expect(g, JKind.Object, "「global」"))
        {
            ctx.CheckKeys(g, GlobalKeys, "「global」");
            global = ReadBindings(ctx, g["bindings"], inputs, allowNullAction: false);
        }

        var profiles = new List<Profile>();
        JNode? ps = root["profiles"];
        bool profilesRead = ps is null;
        if (ps is not null && ctx.Expect(ps, JKind.Array, "「profiles」"))
        {
            profilesRead = true;
            foreach (JNode p in ps.Items)
            {
                Profile? profile = ReadProfile(ctx, p, inputs);
                if (profile is null) continue;
                if (profiles.Any(x => x.Id == profile.Id))
                    ctx.Error(p.Line, $"プロファイルの id「{profile.Id}」が 2 つあります。");
                foreach (string proc in profile.Processes)
                {
                    Profile? earlier = profiles.FirstOrDefault(x => x.Matches(proc));
                    if (earlier is not null)
                        ctx.Warn(p.Line, $"「{proc}」は上のプロファイル「{earlier.Id}」にもあります。上のものが使われ、このプロファイルは「{proc}」では使われません。");
                }
                profiles.Add(profile);
            }
        }

        // When "profiles" itself is wrong, the references cannot be checked; that error is enough.
        foreach ((BringToFrontAction a, JNode node) in profilesRead ? ctx.BringToFronts : [])
        {
            Profile? target = profiles.FirstOrDefault(x => x.Id == a.ProfileId);
            JNode at = node["profile"]!;
            if (target is null)
                ctx.Error(at.Line, NameSuggester.WithHint($"プロファイル「{a.ProfileId}」はありません。", a.ProfileId, profiles.Select(x => x.Id)));
            else if (a.Launch && target.Launch is null)
                ctx.Error(at.Line, $"「launch」が true ですが、プロファイル「{a.ProfileId}」に起動のしかた（「launch」の「path」か「appId」）がありません。");
        }

        StatusNotify notify = StatusNotify.Default;
        JNode? status = root["status"];
        // Only "notify" is read. Other items (and typing mistakes) load, but do nothing: say so (#99).
        if (status is { Kind: JKind.Object }) WarnUnknown(ctx, status, ["notify"], "「status」");
        if (status is not null && ctx.Expect(status, JKind.Object, "「status」")
            && status["notify"] is { } n && ctx.Expect(n, JKind.Object, "「status」の「notify」"))
        {
            WarnUnknown(ctx, n, ["permission", "input", "done", "error"], "「status」の「notify」");
            notify = new StatusNotify(
                ctx.OptionalBool(n, "permission", "「notify」の「permission」") ?? notify.Permission,
                ctx.OptionalBool(n, "input", "「notify」の「input」") ?? notify.Input,
                ctx.OptionalBool(n, "done", "「notify」の「done」") ?? notify.Done,
                ctx.OptionalBool(n, "error", "「notify」の「error」") ?? notify.Error);
        }

        ConfigOptions options = ReadOptions(ctx, root["options"]);

        if (ctx.HasErrors || pad is null) return ctx.Result(null);
        return ctx.Result(new AppConfig(1, pad, global, profiles, options) { Notify = notify });
    }

    static PadConfig? ReadPad(Context ctx, JNode root, HashSet<string> declared)
    {
        JNode? pad = root["pad"];
        if (pad is null) { ctx.Error(root.Line, "「pad」がありません。パッドから届くキーに名前を付けるところです。"); return null; }
        if (!ctx.Expect(pad, JKind.Object, "「pad」")) return null;
        ctx.CheckKeys(pad, PadKeys, "「pad」");

        string? name = ctx.OptionalString(pad, "name", "「pad」の「name」");
        JNode? lighting = pad["lighting"];
        if (lighting is not null && ctx.Expect(lighting, JKind.Object, "「pad」の「lighting」"))
            ctx.Warn(lighting.Line, "「pad」の「lighting」（パッドの光）は、この版では読みません。書いても効きません（#38）。");

        var inputs = new Dictionary<string, KeyChord>();
        JNode? inNode = pad["inputs"];
        if (inNode is null) { ctx.Error(pad.Line, "「pad」に「inputs」がありません。例: \"inputs\": { \"focusKey\": \"F16\" }"); return null; }
        if (!ctx.Expect(inNode, JKind.Object, "「pad」の「inputs」")) return null;
        foreach (JProperty p in inNode.Properties)
        {
            declared.Add(p.Name);
            if (p.Value.Kind != JKind.String) { ctx.Error(p.Line, $"入力「{p.Name}」のキーは文字で書いてください。例: \"F13\""); continue; }
            KeyChord? chord = KeyChord.TryParse(p.Value.Text!, out string? err);
            if (chord is null) { ctx.Error(p.Line, $"入力「{p.Name}」: {err}"); continue; }
            string? same = inputs.FirstOrDefault(kv => kv.Value.Modifiers == chord.Modifiers && kv.Value.VirtualKey == chord.VirtualKey).Key;
            if (same is not null) { ctx.Error(p.Line, $"入力「{p.Name}」と「{same}」が同じキー（{chord.Text}）です。"); continue; }
            if (!chord.IsRecommendedPadKey)
                ctx.Warn(p.Line, $"入力「{p.Name}」のキー「{chord.Text}」は、F13〜F24 ではありません。ふだん使うキーと重なると、そのキーが効かなくなります。");
            inputs[p.Name] = chord;
        }
        return new PadConfig(name, inputs, lighting);
    }

    static Profile? ReadProfile(Context ctx, JNode p, IReadOnlyCollection<string> inputs)
    {
        if (!ctx.Expect(p, JKind.Object, "プロファイル")) return null;
        ctx.CheckKeys(p, ProfileKeys, "プロファイル");
        string? id = ctx.RequiredString(p, "id", "プロファイル");
        string name = ctx.OptionalString(p, "name", "プロファイルの「name」") ?? id ?? "";

        var processes = new List<string>();
        JNode? match = p["match"];
        if (match is null) ctx.Error(p.Line, $"プロファイル「{id}」に「match」がありません。例: \"match\": {{ \"process\": [\"claude.exe\"] }}");
        else if (ctx.Expect(match, JKind.Object, "「match」"))
        {
            ctx.CheckKeys(match, MatchKeys, "「match」");
            JNode? proc = match["process"];
            if (proc is null) ctx.Error(match.Line, "「match」に「process」がありません。");
            else if (ctx.Expect(proc, JKind.Array, "「process」"))
            {
                foreach (JNode item in proc.Items)
                {
                    if (item.Kind == JKind.String && !string.IsNullOrWhiteSpace(item.Text)) processes.Add(item.Text!);
                    else ctx.Error(item.Line, "「process」には、実行ファイルの名前を文字で書いてください。例: \"claude.exe\"");
                }
                if (proc.Items.Count == 0) ctx.Error(proc.Line, "「process」が空です。");
            }
        }

        var sections = new Dictionary<string, JNode>();
        foreach (string key in ProfileSections)
        {
            JNode? s = p[key];
            if (s is not null && ctx.Expect(s, JKind.Object, $"「{key}」")) sections[key] = s;
        }
        LaunchSpec? launch = sections.TryGetValue("launch", out JNode? l) ? ReadLaunch(ctx, l) : null;
        FocusInputSpec? focus = sections.TryGetValue("focusInput", out JNode? f) ? ReadFocusInput(ctx, f) : null;
        EffortConfig? effort = sections.TryGetValue("effort", out JNode? e) ? ReadEffort(ctx, e) : null;
        UiaQuery? send = sections.TryGetValue("sendButton", out JNode? sb) ? ReadUiaHolder(ctx, sb, "「sendButton」") : null;
        DictationSpec? dictation = sections.TryGetValue("dictation", out JNode? dn) ? ReadDictation(ctx, dn) : null;
        if (dictation is { FocusFirst: true } && focus is null && !sections.ContainsKey("focusInput"))
            ctx.Error(dn!["focusFirst"]!.Line, $"「focusFirst」がありますが、プロファイル「{id}」に入力欄の探し方（「focusInput」）がありません。");

        List<Binding> bindings = ReadBindings(ctx, p["bindings"], inputs, allowNullAction: true);
        foreach (Binding b in bindings.Where(b => b.Action?.Details is EffortAction))
        {
            var a = (EffortAction)b.Action!.Details!;
            if (effort is null && !sections.ContainsKey("effort"))
                ctx.Error(b.Line, $"「effort」の割り当てがありますが、プロファイル「{id}」に推論の変え方（「effort」）がありません。");
            else if (effort is not null && a.Set is not null && !effort.Levels.Contains(a.Set))
                ctx.Error(b.Action.Node["set"]!.Line, NameSuggester.WithHint($"段「{a.Set}」は「levels」にありません。", a.Set, effort.Levels));
        }
        foreach (Binding b in bindings.Where(b => b.Action?.Type == "focusInput"))
            if (focus is null && !sections.ContainsKey("focusInput"))
                ctx.Error(b.Line, $"「focusInput」の割り当てがありますが、プロファイル「{id}」に入力欄の探し方（「focusInput」）がありません。");
        foreach (Binding b in bindings.Where(b => b.Action?.Type == "dictation"))
            if (!sections.ContainsKey("dictation"))
                ctx.Error(b.Line, $"「dictation」の割り当てがありますが、プロファイル「{id}」に録音のボタンの探し方（「dictation」）がありません。");
        return id is null ? null : new Profile(id, name, processes, bindings, sections, p.Line) { Launch = launch, FocusInput = focus, Effort = effort, SendButton = send, Dictation = dictation };
    }

    static EffortConfig? ReadEffort(Context ctx, JNode e)
    {
        int before = ctx.ErrorCount;
        ctx.CheckKeys(e, EffortKeys, "「effort」");
        var levels = new List<string>();
        JNode? lv = e["levels"];
        if (lv is null) ctx.Error(e.Line, "「effort」に「levels」（段の並び）がありません。例: [\"low\", \"medium\", \"high\"]");
        else if (lv.Kind != JKind.Array || lv.Items.Count < 2 || !lv.Items.All(i => i.Kind == JKind.String && !string.IsNullOrWhiteSpace(i.Text)))
            ctx.Error(lv.Line, "「levels」は、2 つ以上の段の名前の並びにしてください。例: [\"low\", \"medium\", \"high\"]");
        else
        {
            levels.AddRange(lv.Items.Select(i => i.Text!));
            if (levels.Distinct().Count() != levels.Count) ctx.Error(lv.Line, "「levels」に同じ段が 2 回あります。");
        }

        var names = new Dictionary<string, IReadOnlyList<string>>();
        JNode? nm = e["names"];
        if (nm is not null && ctx.Expect(nm, JKind.Object, "「names」"))
        {
            foreach (JProperty p in nm.Properties)
            {
                if (levels.Count > 0 && !levels.Contains(p.Name))
                    ctx.Error(p.Line, NameSuggester.WithHint($"「names」の「{p.Name}」は「levels」にありません。", p.Name, levels));
                else if (p.Value.Kind == JKind.String && !string.IsNullOrWhiteSpace(p.Value.Text))
                    names[p.Name] = [p.Value.Text!];
                // Several names: one for each language of the app (#88).
                else if (p.Value.Kind == JKind.Array && p.Value.Items.Count > 0 && p.Value.Items.All(i => i.Kind == JKind.String && !string.IsNullOrWhiteSpace(i.Text)))
                    names[p.Name] = p.Value.Items.Select(i => i.Text!).ToList();
                else
                    ctx.Error(p.Line, $"「names」の「{p.Name}」は、画面に出る段の名前を文字か、文字の並びで書いてください。例: \"高\" か [\"高\", \"High\"]");
            }
        }

        EffortEnds ends = EffortEnds.Stop;
        JNode? en = e["ends"];
        if (en is not null)
        {
            switch (en.Kind == JKind.String ? en.Text : null)
            {
                case "stop": break;
                case "wrap": ends = EffortEnds.Wrap; break;
                default: ctx.Error(en.Line, "「ends」は \"stop\"（端で止まる）か \"wrap\"（一周する）にしてください。"); break;
            }
        }
        int settle = ctx.IntInRange(e, "settleMs", 0, 3000, 300);

        EffortApply? apply = null;
        JNode? ap = e["apply"];
        if (ap is null) ctx.Error(e.Line, "「effort」に「apply」（段の変え方）がありません。");
        else if (ctx.Expect(ap, JKind.Object, "「apply」"))
        {
            string? type = ctx.RequiredString(ap, "type", "「apply」");
            switch (type)
            {
                case "menu":
                {
                    ctx.CheckKeys(ap, EffortMenuKeys, "「apply」（menu）");
                    UiaQuery? open = ap["open"] is { } o ? ReadUiaHolder(ctx, o, "「apply」の「open」") : null;
                    if (ap["open"] is null) ctx.Error(ap.Line, "「apply」に「open」（メニューを開くボタン）がありません。");
                    UiaQuery? sub = ap["submenu"] is { } sm ? ReadUiaHolder(ctx, sm, "「apply」の「submenu」") : null;
                    string itemType = "RadioButton";
                    if (ap["items"] is { } it && ctx.Expect(it, JKind.Object, "「apply」の「items」"))
                    {
                        ctx.CheckKeys(it, EffortItemsKeys, "「apply」の「items」");
                        string? ct = ctx.OptionalString(it, "controlType", "「items」の「controlType」");
                        if (ct is not null && !UiaQuery.ControlTypes.Contains(ct))
                            ctx.Error(it["controlType"]!.Line, NameSuggester.WithHint($"「{ct}」という部品の種類はありません。", ct, UiaQuery.ControlTypes));
                        else if (ct is not null) itemType = ct;
                    }
                    if (open is not null) apply = new EffortMenuApply(open, sub, itemType);
                    break;
                }
                case "stepKeys":
                {
                    ctx.CheckKeys(ap, EffortStepKeys, "「apply」（stepKeys）");
                    Input.KeyChord? down = ReadChord(ctx, ap, "down");
                    Input.KeyChord? up = ReadChord(ctx, ap, "up");
                    int wait = ctx.IntInRange(ap, "waitMs", 100, 10000, 2000);
                    if (down is not null && up is not null) apply = new EffortStepKeysApply(down, up, wait);
                    break;
                }
                case null: break;
                default:
                    ctx.Error(ap["type"]!.Line, NameSuggester.WithHint($"「{type}」という変え方はありません。使えるのは \"menu\" と \"stepKeys\" です。", type, ["menu", "stepKeys"]));
                    break;
            }
        }

        UiaQuery? read = null;
        JNode? rd = e["read"];
        if (rd is not null && ctx.Expect(rd, JKind.Object, "「read」"))
        {
            ctx.CheckKeys(rd, EffortReadKeys, "「read」");
            ctx.OptionalBool(rd, "hooks", "「read」の「hooks」");
            if (rd["uia"] is { } u) read = ReadUia(ctx, u, "「read」の「uia」");
        }

        if (ctx.ErrorCount > before || apply is null || levels.Count < 2) return null;
        return new EffortConfig(levels, names, ends, settle, apply, read);
    }

    /// <summary>Read an object that holds a "uia" query, such as "open": { "uia": { ... } }.</summary>
    static UiaQuery? ReadUiaHolder(Context ctx, JNode holder, string where)
    {
        if (!ctx.Expect(holder, JKind.Object, where)) return null;
        ctx.CheckKeys(holder, ["uia"], where);
        if (holder["uia"] is not { } u) { ctx.Error(holder.Line, $"{where}に「uia」がありません。"); return null; }
        return ReadUia(ctx, u, $"{where}の「uia」");
    }

    /// <summary>The record button, the button that ends a recording (if another), and whether to go to the input box first (D-047).</summary>
    static DictationSpec? ReadDictation(Context ctx, JNode d)
    {
        int before = ctx.ErrorCount;
        ctx.CheckKeys(d, DictationKeys, "「dictation」");
        UiaQuery? button = null;
        if (d["uia"] is { } u) button = ReadUia(ctx, u, "「dictation」の「uia」");
        else ctx.Error(d.Line, "「dictation」に「uia」がありません。");
        UiaQuery? stop = d["stop"] is { } s ? ReadUiaHolder(ctx, s, "「dictation」の「stop」") : null;
        bool focusFirst = ctx.OptionalBool(d, "focusFirst", "「dictation」の「focusFirst」") ?? false;
        return button is null || ctx.ErrorCount > before ? null : new DictationSpec(button, stop, focusFirst);
    }

    static Input.KeyChord? ReadChord(Context ctx, JNode obj, string key)
    {
        string? text = ctx.RequiredString(obj, key, "「apply」");
        if (text is null) return null;
        Input.KeyChord? chord = Input.KeyChord.TryParse(text, out string? err);
        if (chord is null) ctx.Error(obj[key]!.Line, $"「{key}」: {err}");
        return chord;
    }

    static FocusInputSpec? ReadFocusInput(Context ctx, JNode f)
    {
        ctx.CheckKeys(f, FocusInputKeys, "「focusInput」");
        JNode? u = f["uia"];
        if (u is null) { ctx.Error(f.Line, "「focusInput」に「uia」（入力欄の探し方）がありません。例: \"uia\": { \"controlType\": \"Edit\" }"); return null; }
        UiaQuery? query = ReadUia(ctx, u, "「focusInput」の「uia」");
        FocusFallback fallback = FocusFallback.None;
        JNode? fb = f["fallback"];
        if (fb is not null)
        {
            if (fb.Kind == JKind.String && fb.Text == "typeToFocus") fallback = FocusFallback.TypeToFocus;
            else { ctx.Error(fb.Line, "「fallback」に書けるのは \"typeToFocus\" だけです。"); return null; }
        }
        return query is null ? null : new FocusInputSpec(query, fallback);
    }

    /// <summary>Read a "uia" object: how to find a part of a window.</summary>
    static UiaQuery? ReadUia(Context ctx, JNode u, string where)
    {
        if (!ctx.Expect(u, JKind.Object, where)) return null;
        int before = ctx.ErrorCount;
        ctx.CheckKeys(u, UiaKeys, where);
        string? controlType = ctx.OptionalString(u, "controlType", $"{where}の「controlType」");
        if (controlType is not null && !UiaQuery.ControlTypes.Contains(controlType))
            ctx.Error(u["controlType"]!.Line, NameSuggester.WithHint($"「{controlType}」という部品の種類はありません。", controlType, UiaQuery.ControlTypes));
        string? className = ctx.OptionalString(u, "className", $"{where}の「className」");
        IReadOnlyList<string> name = ctx.StringOrList(u, "name", where);
        IReadOnlyList<string> prefix = ctx.StringOrList(u, "namePrefix", where);
        IReadOnlyList<string> contains = ctx.StringOrList(u, "nameContains", where);
        if (ctx.ErrorCount == before && controlType is null && className is null && name.Count + prefix.Count + contains.Count == 0)
            ctx.Error(u.Line, $"{where}に、探す条件が 1 つもありません。「controlType」「className」「name」などを書いてください。");
        return ctx.ErrorCount > before ? null : new UiaQuery(controlType, className, name, prefix, contains);
    }

    static LaunchSpec? ReadLaunch(Context ctx, JNode l)
    {
        ctx.CheckKeys(l, LaunchKeys, "「launch」");
        string? path = ctx.OptionalString(l, "path", "「launch」の「path」");
        string? appId = ctx.OptionalString(l, "appId", "「launch」の「appId」");
        string? args = ctx.OptionalString(l, "args", "「launch」の「args」");
        if (string.IsNullOrWhiteSpace(path) == string.IsNullOrWhiteSpace(appId))
        {
            ctx.Error(l.Line, "「launch」には、「path」（exe の場所）か「appId」（アプリの ID）の、どちらか 1 つを書いてください。");
            return null;
        }
        return new LaunchSpec(string.IsNullOrWhiteSpace(path) ? null : path, string.IsNullOrWhiteSpace(appId) ? null : appId, args);
    }

    static List<Binding> ReadBindings(Context ctx, JNode? node, IReadOnlyCollection<string> inputs, bool allowNullAction)
    {
        var list = new List<Binding>();
        if (node is null || !ctx.Expect(node, JKind.Array, "「bindings」")) return list;
        foreach (JNode b in node.Items)
        {
            if (!ctx.Expect(b, JKind.Object, "割り当て")) continue;
            ctx.CheckKeys(b, BindingKeys, "割り当て");
            string? input = ctx.RequiredString(b, "input", "割り当て");
            if (input is not null && !inputs.Contains(input))
            {
                ctx.Error(b["input"]!.Line, NameSuggester.WithHint($"入力「{input}」は「pad」の「inputs」にありません。", input, inputs));
                input = null;
            }

            PressKind on = PressKind.Press;
            JNode? onNode = b["on"];
            if (onNode is not null)
            {
                string? o = onNode.Kind == JKind.String ? onNode.Text : null;
                switch (o)
                {
                    case "press": on = PressKind.Press; break;
                    case "double": on = PressKind.Double; break;
                    case "hold": on = PressKind.Hold; break;
                    default: ctx.Error(onNode.Line, "「on」は \"press\"、\"double\"、\"hold\" のどれかにしてください。"); break;
                }
            }

            ActionSpec? action = null;
            JNode? a = b["action"];
            bool actionOk = true;
            if (a is null) { ctx.Error(b.Line, "割り当てに「action」がありません。"); actionOk = false; }
            else if (a.Kind == JKind.Null)
            {
                if (!allowNullAction) { ctx.Error(a.Line, "「action」を null にできるのは、プロファイルの割り当てだけです（共通の割り当てを、そのアプリで止めるため）。"); actionOk = false; }
            }
            else
            {
                action = ReadAction(ctx, a);
                actionOk = action is not null;
            }

            if (input is null || !actionOk) continue;
            if (list.Any(x => x.Input == input && x.On == on))
            {
                ctx.Error(b.Line, $"入力「{input}」の{on.ToJapanese()}が、同じ並びに 2 つあります。");
                continue;
            }
            list.Add(new Binding(input, on, action, b.Line));
        }
        return list;
    }

    /// <summary>A warning for each item this version does not read: it loads, but has no effect (#99).</summary>
    static void WarnUnknown(Context ctx, JNode obj, string[] known, string where)
    {
        foreach (JProperty p in obj.Properties)
            if (!known.Contains(p.Name))
                ctx.Warn(p.Line, NameSuggester.WithHint($"{where}の「{p.Name}」は、この版では読みません。書いても効きません。", p.Name, known));
    }

    static ActionSpec? ReadAction(Context ctx, JNode a)
    {
        if (!ctx.Expect(a, JKind.Object, "「action」")) return null;
        string? type = ctx.RequiredString(a, "type", "「action」");
        if (type is null) return null;
        if (!ActionSpec.KnownTypes.Contains(type))
        {
            ctx.Error(a["type"]!.Line, NameSuggester.WithHint($"「{type}」という種類のアクションはありません。", type, ActionSpec.KnownTypes));
            return null;
        }
        if (ActionSpec.NotBuiltTypes.Contains(type))
            ctx.Warn(a["type"]!.Line, $"「{type}」のアクションは、まだ作っていません。このキーを押しても何も起きません。");
        return type switch
        {
            "bringToFront" => ReadBringToFront(ctx, a) is { } b ? new ActionSpec(type, a) { Details = b } : null,
            "effort" => ReadEffortAction(ctx, a) is { } e ? new ActionSpec(type, a) { Details = e } : null,
            "snippets" => ReadSnippetsAction(ctx, a) is { } sn ? new ActionSpec(type, a) { Details = sn } : null,
            "snippet" => ReadSnippetAction(ctx, a) is { } one ? new ActionSpec(type, a) { Details = one } : null,
            "approve" => ReadApproveAction(ctx, a) is { } ap ? new ActionSpec(type, a) { Details = ap } : null,
            "sendKeys" => ReadSendKeysAction(ctx, a) is { } sk ? new ActionSpec(type, a) { Details = sk } : null,
            "pressButton" => ReadPressButtonAction(ctx, a) is { } pb ? new ActionSpec(type, a) { Details = pb } : null,
            "stop" => ReadStopAction(ctx, a) is { } st ? new ActionSpec(type, a) { Details = st } : null,
            _ => new ActionSpec(type, a),
        };
    }

    /// <summary>The button to press in the app in front (D-046).</summary>
    static PressButtonAction? ReadPressButtonAction(Context ctx, JNode a)
    {
        ctx.CheckKeys(a, PressButtonActionKeys, "「pressButton」のアクション");
        if (a["uia"] is not { } u)
        {
            ctx.Error(a.Line, "「pressButton」のアクションに「uia」（押すボタンの探し方）がありません。例: \"uia\": { \"controlType\": \"Button\", \"name\": \"セッションレール\" }");
            return null;
        }
        return ReadUia(ctx, u, "「pressButton」の「uia」") is { } query ? new PressButtonAction(query) : null;
    }

    /// <summary>Keys to send to the app in front: one key such as "Ctrl+Alt+B", or several to send one after another.</summary>
    static SendKeysAction? ReadSendKeysAction(Context ctx, JNode a)
    {
        ctx.CheckKeys(a, SendKeysActionKeys, "「sendKeys」のアクション");
        JNode? k = a["keys"];
        if (k is null) { ctx.Error(a.Line, "「sendKeys」のアクションに「keys」（送るキー）がありません。例: \"keys\": \"Ctrl+Alt+B\""); return null; }
        IReadOnlyList<string> names = ctx.StringOrList(a, "keys", "「sendKeys」のアクション");
        if (names.Count == 0) return null;
        if (names.Count > SendKeysAction.MaxKeys)
        {
            ctx.Error(k.Line, $"「keys」に書けるキーは {SendKeysAction.MaxKeys} 個までです。");
            return null;
        }
        var chords = new List<Input.KeyChord>();
        foreach (string name in names)
        {
            Input.KeyChord? chord = Input.KeyChord.TryParse(name, out string? err);
            if (chord is null) { ctx.Error(k.Line, $"「keys」: {err}"); return null; }
            chords.Add(chord);
        }
        return new SendKeysAction(chords);
    }

    /// <summary>The stop key: refuse a waiting permission, or send the key that stops the answer (Esc unless "keys" says another).</summary>
    static StopAction? ReadStopAction(Context ctx, JNode a)
    {
        ctx.CheckKeys(a, StopActionKeys, "「stop」のアクション");
        string text = ctx.OptionalString(a, "keys", "「stop」の「keys」") ?? "Esc";
        Input.KeyChord? chord = Input.KeyChord.TryParse(text, out string? err);
        if (chord is null)
        {
            ctx.Error((a["keys"] ?? a).Line, $"「keys」: {err}");
            return null;
        }
        return new StopAction(chord);
    }

    static EffortAction? ReadEffortAction(Context ctx, JNode a)
    {
        ctx.CheckKeys(a, EffortActionKeys, "「effort」のアクション");
        JNode? step = a["step"];
        string? set = ctx.OptionalString(a, "set", "「set」");
        if ((step is null) == (set is null))
        {
            ctx.Error(a.Line, "「effort」のアクションには、「step」（1 か -1）か「set」（段の名前）の、どちらか 1 つを書いてください。");
            return null;
        }
        if (step is not null)
        {
            if (step.Kind != JKind.Number || (step.Number != 1 && step.Number != -1))
            {
                ctx.Error(step.Line, "「step」は 1（上げる）か -1（下げる）にしてください。");
                return null;
            }
            return new EffortAction((int)step.Number, null);
        }
        return new EffortAction(0, set);
    }

    /// <summary>The approve key: allow once or deny; "always allow" does not exist (D-011).</summary>
    static Status.ApproveAction? ReadApproveAction(Context ctx, JNode a)
    {
        ctx.CheckKeys(a, ApproveActionKeys, "「approve」のアクション");
        string? decision = ctx.RequiredString(a, "decision", "「approve」のアクション");
        bool confirm = ctx.OptionalBool(a, "confirm", "「confirm」") ?? true;
        switch (decision)
        {
            case null: return null;
            case "allowOnce": return new Status.ApproveAction(Status.ApproveDecision.AllowOnce, confirm);
            case "allowSession":
                // Wider than one answer, so it is always asked first (D-044).
                if (!confirm)
                {
                    ctx.Error(a["confirm"]!.Line, "\"allowSession\"（このセッションではもう聞かない）は、確かめずには返しません。「confirm」を true にするか、消してください。");
                    return null;
                }
                return new Status.ApproveAction(Status.ApproveDecision.AllowSession, true);
            case "deny": return new Status.ApproveAction(Status.ApproveDecision.Deny, confirm);
            default:
                ctx.Error(a["decision"]!.Line, "「decision」は \"allowOnce\"（1 回だけ許可）、\"allowSession\"（許可して、このセッションではもう聞かない）、\"deny\"（拒否）のどれかにしてください。設定ファイルに残る「いつも許可」は返しません。");
                return null;
        }
    }

    /// <summary>The inputs that move and choose in the snippet list while it is open (usually the knob).</summary>
    static SnippetsAction? ReadSnippetsAction(Context ctx, JNode a)
    {
        ctx.CheckKeys(a, SnippetsActionKeys, "「snippets」のアクション");
        string? Input(string key, string what)
        {
            string? name = ctx.RequiredString(a, key, "「snippets」のアクション");
            if (name is null) return null;
            if (!ctx.Inputs.Contains(name))
            {
                ctx.Error(a[key]!.Line, NameSuggester.WithHint($"{what}の入力「{name}」は「pad」の「inputs」にありません。", name, ctx.Inputs));
                return null;
            }
            return name;
        }
        string? prev = Input("prev", "上へ動かす");
        string? next = Input("next", "下へ動かす");
        string? choose = Input("choose", "選ぶ");
        if (prev is null || next is null || choose is null) return null;
        return new SnippetsAction(prev, next, choose);
    }

    /// <summary>One key, one snippet: the name of a snippet in app-settings.json (D-039). The name is checked when the key is pressed.</summary>
    static SnippetAction? ReadSnippetAction(Context ctx, JNode a)
    {
        ctx.CheckKeys(a, SnippetActionKeys, "「snippet」のアクション");
        string? name = ctx.RequiredString(a, "name", "「snippet」のアクション");
        if (name is null) return null;
        if (string.IsNullOrWhiteSpace(name) || name.Length > AppSettings.MaxNameLength)
        {
            ctx.Error(a["name"]!.Line, $"「name」は、設定画面の決まり文句の名前（1〜{AppSettings.MaxNameLength} 文字）にしてください。");
            return null;
        }
        bool? enter = ctx.OptionalBool(a, "enter", "「enter」");
        return new SnippetAction(name, enter);
    }

    static BringToFrontAction? ReadBringToFront(Context ctx, JNode a)
    {
        ctx.CheckKeys(a, BringToFrontKeys, "「bringToFront」");
        string? profile = ctx.RequiredString(a, "profile", "「bringToFront」");
        bool launch = ctx.OptionalBool(a, "launch", "「launch」") ?? false;
        WhenFront when = WhenFront.Nothing;
        JNode? w = a["whenFront"];
        if (w is not null)
        {
            switch (w.Kind == JKind.String ? w.Text : null)
            {
                case "nothing": when = WhenFront.Nothing; break;
                case "nextWindow": when = WhenFront.NextWindow; break;
                default: ctx.Error(w.Line, "「whenFront」は \"nothing\" か \"nextWindow\" にしてください。"); return null;
            }
        }
        if (profile is null) return null;
        var result = new BringToFrontAction(profile, launch, when);
        ctx.BringToFronts.Add((result, a));
        return result;
    }

    static ConfigOptions ReadOptions(Context ctx, JNode? o)
    {
        ConfigOptions d = ConfigOptions.Default;
        if (o is null || !ctx.Expect(o, JKind.Object, "「options」")) return d;
        ctx.CheckKeys(o, OptionKeys, "「options」");
        return new ConfigOptions(
            ctx.IntInRange(o, "doublePressMs", 100, 2000, d.DoublePressMs),
            ctx.IntInRange(o, "holdMs", 200, 5000, d.HoldMs),
            ctx.IntInRange(o, "hooksPort", 1025, 65535, d.HooksPort),
            ctx.IntInRange(o, "knobPulsesPerClick", 1, 4, d.KnobPulsesPerClick));
    }

    sealed class Context
    {
        readonly List<ConfigMessage> errors = [];
        readonly List<ConfigMessage> warnings = [];

        public bool HasErrors => errors.Count > 0;
        public int ErrorCount => errors.Count;

        /// <summary>bringToFront actions, checked against the profiles after all profiles are read.</summary>
        public List<(BringToFrontAction Action, JNode Node)> BringToFronts { get; } = [];
        /// <summary>The names in pad.inputs, for actions that name other inputs.</summary>
        public IReadOnlyCollection<string> Inputs { get; set; } = [];
        public void Error(int line, string text) => errors.Add(new ConfigMessage(FileName, line, text));
        public void Warn(int line, string text) => warnings.Add(new ConfigMessage(FileName, line, text));
        public ConfigResult Result(AppConfig? config) => new(config, errors, warnings);

        public bool Expect(JNode node, JKind kind, string what)
        {
            if (node.Kind == kind) return true;
            Error(node.Line, $"{what}は{new JNode(kind, 0).KindName}で書いてください（今は{node.KindName}）。");
            return false;
        }

        public void CheckKeys(JNode obj, string[] known, string where)
        {
            foreach (JProperty p in obj.Properties)
                if (!known.Contains(p.Name))
                    Error(p.Line, NameSuggester.WithHint($"{where}に「{p.Name}」という項目はありません。", p.Name, known));
        }

        public string? RequiredString(JNode obj, string key, string where)
        {
            JNode? v = obj[key];
            if (v is null) { Error(obj.Line, $"{where}に「{key}」がありません。"); return null; }
            if (v.Kind != JKind.String || string.IsNullOrWhiteSpace(v.Text)) { Error(v.Line, $"{where}の「{key}」は文字で書いてください。"); return null; }
            return v.Text;
        }

        public string? OptionalString(JNode obj, string key, string what)
        {
            JNode? v = obj[key];
            if (v is null) return null;
            if (v.Kind != JKind.String) { Error(v.Line, $"{what}は文字で書いてください。"); return null; }
            return v.Text;
        }

        /// <summary>A text, or a list of texts. Empty when the item is not written.</summary>
        public IReadOnlyList<string> StringOrList(JNode obj, string key, string where)
        {
            JNode? v = obj[key];
            if (v is null) return [];
            if (v.Kind == JKind.String && !string.IsNullOrEmpty(v.Text)) return [v.Text];
            if (v.Kind == JKind.Array && v.Items.Count > 0 && v.Items.All(i => i.Kind == JKind.String && !string.IsNullOrEmpty(i.Text)))
                return [.. v.Items.Select(i => i.Text!)];
            Error(v.Line, $"{where}の「{key}」は、文字か、文字の並びで書いてください。例: \"送信\" または [\"送信\", \"Send\"]");
            return [];
        }

        public bool? OptionalBool(JNode obj, string key, string what)
        {
            JNode? v = obj[key];
            if (v is null) return null;
            if (!v.IsBool) { Error(v.Line, $"{what}は true か false にしてください。"); return null; }
            return v.Kind == JKind.True;
        }

        public int IntInRange(JNode obj, string key, int min, int max, int fallback)
        {
            JNode? v = obj[key];
            if (v is null) return fallback;
            if (v.Kind != JKind.Number || v.Number != Math.Floor(v.Number) || v.Number < min || v.Number > max)
            {
                Error(v.Line, $"「{key}」は {min} から {max} までの整数にしてください。");
                return fallback;
            }
            return (int)v.Number;
        }
    }
}
