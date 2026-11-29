// Spike for #31 (does an unsigned exe run on the company PC), #33 (F13-F24 via
// RegisterHotKey without modifiers) and #35 (bring Claude / Copilot to the front
// right after a hotkey). Not product code. It writes no files, adds no startup
// entry and changes no settings. All logs avoid user names, machine names and
// window titles, so the owner can paste them into a public issue.

using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;

namespace PcCheck;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        using var mutex = new Mutex(true, "macropad-pc-check-spike", out bool first);
        if (!first)
        {
            MessageBox.Show("試しの exe は、もう動いています。タスクトレイを見てください。", "macropad-pc-check");
            return;
        }
        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm());
    }
}

internal sealed class MainForm : Form
{
    private const int WM_HOTKEY = 0x0312;
    private const uint MOD_ALT = 0x0001, MOD_CONTROL = 0x0002, MOD_SHIFT = 0x0004, MOD_NOREPEAT = 0x4000;
    private const int VK_F1 = 0x70, VK_F13 = 0x7C;
    private const int TestIdBase = 100;

    private readonly TextBox _log = new() { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill, Font = new Font("Consolas", 9f) };
    private readonly NotifyIcon _tray = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly Dictionary<int, int> _hotkeyCounts = new();
    private readonly List<int> _registeredIds = new();

    // F17/F18/F19 and the test keys Ctrl+Alt+Shift+F1/F2/F3 bring these to the front.
    private static readonly (string Label, string[] Processes)[] Targets =
    {
        ("Claude", new[] { "claude" }),
        ("Copilot", new[] { "github" }),
        ("ブラウザー", new[] { "chrome", "msedge" }),
    };

    public MainForm()
    {
        Text = "macropad-pc-check 0.1.0（試しの exe）";
        Width = 760;
        Height = 560;
        StartPosition = FormStartPosition.CenterScreen;

        var buttons = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(4) };
        buttons.Controls.Add(MakeButton("結果をコピー", (_, _) => CopyLog()));
        buttons.Controls.Add(MakeButton("3 秒後に F13〜F24 を自分で送る", async (_, _) => await SendAllAfterDelay()));
        buttons.Controls.Add(MakeButton("3 秒後に F17（Claude を前に）", async (_, _) => await SendOneAfterDelay(VK_F13 + 4)));
        buttons.Controls.Add(MakeButton("3 秒後に F18（Copilot を前に）", async (_, _) => await SendOneAfterDelay(VK_F13 + 5)));
        buttons.Controls.Add(MakeButton("終了", (_, _) => Close()));
        Controls.Add(_log);
        Controls.Add(buttons);

        _tray.Icon = SystemIcons.Application;
        _tray.Text = "macropad-pc-check（試し）";
        _tray.Visible = true;
        var menu = new ContextMenuStrip();
        menu.Items.Add("開く", null, (_, _) => { Show(); WindowState = FormWindowState.Normal; Activate(); });
        menu.Items.Add("結果をコピー", null, (_, _) => CopyLog());
        menu.Items.Add("終了", null, (_, _) => Close());
        _tray.ContextMenuStrip = menu;
        _tray.DoubleClick += (_, _) => { Show(); WindowState = FormWindowState.Normal; Activate(); };
    }

    private static Button MakeButton(string text, EventHandler onClick)
    {
        var b = new Button { Text = text, AutoSize = true, Margin = new Padding(4) };
        b.Click += onClick;
        return b;
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Log("== 起動 ==");
        LogEnvironment();
        RegisterAll();
        CheckLoopback();
        _tray.ShowBalloonTip(3000, "macropad-pc-check", "試しの exe が起動しました（通知の試し）", ToolTipIcon.Info);
        Log("通知: タスクトレイの通知を 1 回出した。画面の右下に出たかを見てください。");
        Log("");
        Log("== 次にすること ==");
        Log("1. 「3 秒後に F13〜F24 を自分で送る」を押す。12 個とも「受けた」と出れば #33 の第一段は OK。");
        Log("2. 「3 秒後に F17（Claude を前に）」を押し、3 秒以内に別のアプリ（メモ帳など）をクリックする。Claude が前に出るかを見る。F18 も同じ。");
        Log("3. 別のアプリを見ているときに、キーボードで Ctrl+Alt+Shift+F1（Claude）、F2（Copilot）、F3（ブラウザー）を押す。");
        Log("4. Copilot を閉じてタスクトレイにしまった状態で、3 の F2 をもう一度押す。");
        Log("5. 「結果をコピー」を押して、スレッドに貼る。");
    }

    private void LogEnvironment()
    {
        Log($"Windows: {RuntimeInformation.OSDescription} ({RuntimeInformation.OSArchitecture})");
        Log($".NET: {RuntimeInformation.FrameworkDescription}");
        Log($"プロセス: {RuntimeInformation.ProcessArchitecture}, 管理者として実行: {(IsElevated() ? "はい" : "いいえ")}");
        string exe = Environment.ProcessPath ?? "(不明)";
        Log($"exe の場所: {Sanitize(Path.GetDirectoryName(exe) ?? "")}");
        Log($"ダウンロードの印（Zone.Identifier）: {ReadZone(exe)}");
        Log($"画面の数: {Screen.AllScreens.Length}, 入力の言語: {InputLanguage.CurrentInputLanguage.Culture.Name}");
    }

    private void RegisterAll()
    {
        Log("== F13〜F24 の登録（修飾キーなし） ==");
        int ok = 0;
        for (int i = 0; i < 12; i++)
        {
            int id = i + 1;
            if (NativeMethods.RegisterHotKey(Handle, id, MOD_NOREPEAT, (uint)(VK_F13 + i)))
            {
                ok++;
                _registeredIds.Add(id);
                Log($"F{13 + i}: 登録できた");
            }
            else
            {
                int err = Marshal.GetLastWin32Error();
                Log($"F{13 + i}: 登録できない（エラー {err}{(err == 1409 ? "、ほかのアプリが使っている" : "")}）");
            }
        }
        Log($"F13〜F24: {ok} / 12 個を登録した");

        for (int i = 0; i < Targets.Length; i++)
        {
            int id = TestIdBase + i;
            bool r = NativeMethods.RegisterHotKey(Handle, id, MOD_CONTROL | MOD_ALT | MOD_SHIFT | MOD_NOREPEAT, (uint)(VK_F1 + i));
            if (r) _registeredIds.Add(id);
            Log($"試しのキー Ctrl+Alt+Shift+F{i + 1}（{Targets[i].Label} を前に）: {(r ? "登録できた" : $"登録できない（エラー {Marshal.GetLastWin32Error()}）")}");
        }
    }

    private void CheckLoopback()
    {
        Log("== 127.0.0.1 の受け口 ==");
        try
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;
            var accept = listener.AcceptTcpClientAsync();
            using (var client = new TcpClient())
            {
                client.Connect(IPAddress.Loopback, port);
                using var server = accept.Wait(2000) ? accept.Result : null;
                if (server is null) { Log($"ポート {port} を開いたが、つながらなかった"); }
                else
                {
                    client.GetStream().Write("ping"u8);
                    var buf = new byte[4];
                    int n = server.GetStream().Read(buf, 0, 4);
                    Log($"ポート {port} を開き、自分からつないで 4 バイト届いた: {(n == 4 ? "OK" : $"{n} バイトだけ")}");
                }
            }
            listener.Stop();
            Log("受け口は閉じた。ファイアウォールの確認の画面が出たら、そのことも書いてください。");
        }
        catch (Exception ex)
        {
            Log($"受け口を開けない: {ex.GetType().Name}: {ex.Message}");
        }
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_HOTKEY)
        {
            int id = (int)m.WParam;
            long lp = m.LParam.ToInt64();
            int mods = (int)(lp & 0xFFFF);
            int vk = (int)((lp >> 16) & 0xFFFF);
            OnHotkey(id, vk, mods);
        }
        base.WndProc(ref m);
    }

    private void OnHotkey(int id, int vk, int mods)
    {
        long t0 = _clock.ElapsedMilliseconds;
        string fg = ForegroundProcessName();
        if (id >= 1 && id <= 12)
        {
            _hotkeyCounts[id] = _hotkeyCounts.GetValueOrDefault(id) + 1;
            Log($"受けた: F{12 + id}（前面: {fg}）");
            if (id >= 5 && id <= 7) BringToFront(id - 5, t0);
        }
        else if (id >= TestIdBase && id < TestIdBase + Targets.Length)
        {
            Log($"受けた: Ctrl+Alt+Shift+F{id - TestIdBase + 1}（前面: {fg}）");
            BringToFront(id - TestIdBase, t0);
        }
    }

    private void BringToFront(int targetIndex, long t0)
    {
        var (label, names) = Targets[targetIndex];
        IntPtr hwnd = FindAppWindow(names, out string how);
        if (hwnd == IntPtr.Zero)
        {
            Log($"  {label}: ウィンドウが見つからない（{how}）");
            return;
        }
        bool wasHidden = !NativeMethods.IsWindowVisible(hwnd);
        bool wasMin = NativeMethods.IsIconic(hwnd);
        if (wasHidden) NativeMethods.ShowWindow(hwnd, NativeMethods.SW_SHOW);
        if (wasMin || wasHidden) NativeMethods.ShowWindow(hwnd, NativeMethods.SW_RESTORE);
        bool set = NativeMethods.SetForegroundWindow(hwnd);
        // Check a little later: the switch is not always immediate.
        var timer = new System.Windows.Forms.Timer { Interval = 250 };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            timer.Dispose();
            bool front = NativeMethods.GetForegroundWindow() == hwnd;
            Log($"  {label}: {how}。隠れていた={Yes(wasHidden)}、最小化={Yes(wasMin)}、SetForegroundWindow={Yes(set)}、"
                + $"前に出た={Yes(front)}（{_clock.ElapsedMilliseconds - t0} ms）");
        };
        timer.Start();
    }

    private static IntPtr FindAppWindow(string[] processNames, out string how)
    {
        var pids = new HashSet<uint>();
        foreach (var name in processNames)
            foreach (var p in Process.GetProcessesByName(name))
                pids.Add((uint)p.Id);
        if (pids.Count == 0) { how = "プロセスが動いていない"; return IntPtr.Zero; }

        IntPtr visible = IntPtr.Zero, hidden = IntPtr.Zero;
        int hiddenArea = 0;
        NativeMethods.EnumWindows((h, _) =>
        {
            NativeMethods.GetWindowThreadProcessId(h, out uint pid);
            if (!pids.Contains(pid)) return true;
            if (NativeMethods.GetWindow(h, NativeMethods.GW_OWNER) != IntPtr.Zero) return true;
            if (NativeMethods.GetWindowTextLength(h) == 0) return true;
            if (NativeMethods.IsWindowVisible(h)) { visible = h; return false; }
            NativeMethods.GetWindowRect(h, out var r);
            int area = Math.Max(0, r.Right - r.Left) * Math.Max(0, r.Bottom - r.Top);
            if (area > hiddenArea) { hidden = h; hiddenArea = area; }
            return true;
        }, IntPtr.Zero);

        if (visible != IntPtr.Zero) { how = "見えているウィンドウ"; return visible; }
        if (hidden != IntPtr.Zero) { how = "隠れているウィンドウ（タスクトレイ）"; return hidden; }
        how = "題名のあるウィンドウがない";
        return IntPtr.Zero;
    }

    private async Task SendAllAfterDelay()
    {
        _hotkeyCounts.Clear();
        Log("3 秒後に F13〜F24 を送ります。F17〜F19 は、アプリを前に出します。");
        await Task.Delay(3000);
        for (int i = 0; i < 12; i++)
        {
            SendKey((ushort)(VK_F13 + i));
            await Task.Delay(150);
        }
        await Task.Delay(500);
        int got = Enumerable.Range(1, 12).Count(id => _hotkeyCounts.ContainsKey(id));
        Log($"自分で送った 12 個のうち、受けたのは {got} 個");
        Activate();
    }

    private async Task SendOneAfterDelay(int vk)
    {
        Log($"3 秒後に F{vk - VK_F13 + 13} を送ります。今のうちに別のアプリをクリックしてください。");
        await Task.Delay(3000);
        SendKey((ushort)vk);
    }

    private static void SendKey(ushort vk)
    {
        ushort scan = (ushort)NativeMethods.MapVirtualKey(vk, 0);
        var inputs = new[]
        {
            NativeMethods.KeyInput(vk, scan, 0),
            NativeMethods.KeyInput(vk, scan, NativeMethods.KEYEVENTF_KEYUP),
        };
        NativeMethods.SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<NativeMethods.INPUT>());
    }

    private static string ForegroundProcessName()
    {
        IntPtr h = NativeMethods.GetForegroundWindow();
        if (h == IntPtr.Zero) return "なし";
        NativeMethods.GetWindowThreadProcessId(h, out uint pid);
        try { return Process.GetProcessById((int)pid).ProcessName; } catch { return "不明"; }
    }

    private static bool IsElevated()
    {
        using var id = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
    }

    private static string ReadZone(string exe)
    {
        try
        {
            string zone = File.ReadAllText(exe + ":Zone.Identifier");
            var line = zone.Split('\n').FirstOrDefault(l => l.StartsWith("ZoneId=", StringComparison.OrdinalIgnoreCase));
            return line is null ? "あり" : $"あり（{line.Trim()}）";
        }
        catch (FileNotFoundException) { return "なし"; }
        catch (Exception ex) { return $"読めない（{ex.GetType().Name}）"; }
    }

    // Replace the user's own folders with variables so no user name reaches a log.
    private static string Sanitize(string path)
    {
        (string Var, Environment.SpecialFolder Folder)[] map =
        {
            ("%LOCALAPPDATA%", Environment.SpecialFolder.LocalApplicationData),
            ("%APPDATA%", Environment.SpecialFolder.ApplicationData),
            ("%USERPROFILE%", Environment.SpecialFolder.UserProfile),
        };
        foreach (var (v, f) in map)
        {
            string p = Environment.GetFolderPath(f);
            if (p.Length > 0 && path.StartsWith(p, StringComparison.OrdinalIgnoreCase))
                return v + path[p.Length..];
        }
        return path;
    }

    private static string Yes(bool b) => b ? "はい" : "いいえ";

    private void Log(string line)
    {
        string stamp = line.Length == 0 ? "" : $"[{_clock.Elapsed:mm\\:ss\\.fff}] ";
        _log.AppendText(stamp + line + Environment.NewLine);
    }

    private void CopyLog()
    {
        var sb = new StringBuilder();
        sb.AppendLine("macropad-pc-check 0.1.0 の結果");
        sb.Append(_log.Text);
        Clipboard.SetText(sb.ToString());
        Log("結果をクリップボードにコピーした");
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        foreach (int id in _registeredIds) NativeMethods.UnregisterHotKey(Handle, id);
        _tray.Visible = false;
        _tray.Dispose();
        base.OnFormClosed(e);
    }
}

internal static class NativeMethods
{
    public const int SW_SHOW = 5, SW_RESTORE = 9;
    public const uint GW_OWNER = 4;
    public const uint INPUT_KEYBOARD = 1, KEYEVENTF_KEYUP = 0x0002;

    public delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    public struct KEYBDINPUT { public ushort wVk; public ushort wScan; public uint dwFlags; public uint time; public IntPtr dwExtraInfo; }

    [StructLayout(LayoutKind.Sequential)]
    public struct MOUSEINPUT { public int dx; public int dy; public uint mouseData; public uint dwFlags; public uint time; public IntPtr dwExtraInfo; }

    [StructLayout(LayoutKind.Explicit)]
    public struct InputUnion
    {
        [FieldOffset(0)] public MOUSEINPUT mi;
        [FieldOffset(0)] public KEYBDINPUT ki;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct INPUT { public uint type; public InputUnion u; }

    public static INPUT KeyInput(ushort vk, ushort scan, uint flags) =>
        new() { type = INPUT_KEYBOARD, u = new InputUnion { ki = new KEYBDINPUT { wVk = vk, wScan = scan, dwFlags = flags } } };

    [DllImport("user32.dll", SetLastError = true)] public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);
    [DllImport("user32.dll", SetLastError = true)] public static extern bool UnregisterHotKey(IntPtr hWnd, int id);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
    [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern bool EnumWindows(EnumWindowsProc cb, IntPtr lParam);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
    [DllImport("user32.dll")] public static extern IntPtr GetWindow(IntPtr hWnd, uint cmd);
    [DllImport("user32.dll")] public static extern int GetWindowTextLength(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);
    [DllImport("user32.dll")] public static extern uint MapVirtualKey(uint code, uint mapType);
    [DllImport("user32.dll", SetLastError = true)] public static extern uint SendInput(uint n, INPUT[] inputs, int size);
}
