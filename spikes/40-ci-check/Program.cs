// Spike for #40: which GUI checks work on a GitHub-hosted Windows runner.
// Prints one line per check ("PASS"/"FAIL"/"INFO") and always exits 0,
// because this is an investigation, not a gate.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Automation;
using WinForms = System.Windows.Forms;

namespace CiCheck;

internal static class Program
{
    private static readonly List<string> Lines = new();

    [STAThread]
    private static int Main()
    {
        Info("os", RuntimeInformation.OSDescription);
        Info("dotnet", RuntimeInformation.FrameworkDescription);
        Info("interactive", $"Environment.UserInteractive={Environment.UserInteractive}, SystemInformation.UserInteractive={WinForms.SystemInformation.UserInteractive}");
        Info("session", $"session id={Process.GetCurrentProcess().SessionId}");
        Info("input desktop", Native.OpenInputDesktop(0, false, 0x0001) is var d && d != IntPtr.Zero ? "can open" : $"cannot open (error {Marshal.GetLastWin32Error()})");

        Run("RegisterHotKey F13-F24", CheckRegisterAll);
        Run("SendInput F13 reaches WM_HOTKEY", CheckHotkeyRoundTrip);
        Run("show a form and make it foreground", CheckForeground);
        Run("UI Automation finds and invokes a button", CheckUia);

        Console.WriteLine(string.Join(Environment.NewLine, Lines));
        string? summary = Environment.GetEnvironmentVariable("GITHUB_STEP_SUMMARY");
        if (!string.IsNullOrEmpty(summary))
        {
            var md = new List<string> { "| result | check | detail |", "|---|---|---|" };
            foreach (var l in Lines)
            {
                var p = l.Split('\t');
                md.Add($"| {p[0]} | {p[1]} | {(p.Length > 2 ? p[2].Replace("|", "\\|") : "")} |");
            }
            System.IO.File.AppendAllLines(summary, md);
        }
        return 0;
    }

    private static void Info(string name, string detail) => Lines.Add($"INFO\t{name}\t{detail}");

    private static void Run(string name, Func<(bool Ok, string Detail)> check)
    {
        try
        {
            var (ok, detail) = check();
            Lines.Add($"{(ok ? "PASS" : "FAIL")}\t{name}\t{detail}");
        }
        catch (Exception ex)
        {
            Lines.Add($"FAIL\t{name}\t{ex.GetType().Name}: {ex.Message}");
        }
    }

    private static (bool, string) CheckRegisterAll()
    {
        using var w = new MessageWindow();
        int ok = 0;
        var errors = new List<string>();
        for (int i = 0; i < 12; i++)
        {
            if (Native.RegisterHotKey(w.Handle, i + 1, Native.MOD_NOREPEAT, (uint)(Native.VK_F13 + i))) ok++;
            else errors.Add($"F{13 + i}:{Marshal.GetLastWin32Error()}");
        }
        for (int i = 0; i < 12; i++) Native.UnregisterHotKey(w.Handle, i + 1);
        return (ok == 12, $"{ok}/12 registered {string.Join(" ", errors)}");
    }

    private static (bool, string) CheckHotkeyRoundTrip()
    {
        using var w = new MessageWindow();
        if (!Native.RegisterHotKey(w.Handle, 1, Native.MOD_NOREPEAT, Native.VK_F13))
            return (false, $"register failed {Marshal.GetLastWin32Error()}");
        try
        {
            var inputs = new[] { Native.Key(Native.VK_F13, 0), Native.Key(Native.VK_F13, Native.KEYEVENTF_KEYUP) };
            uint sent = Native.SendInput(2, inputs, Marshal.SizeOf<Native.INPUT>());
            int sendErr = Marshal.GetLastWin32Error();
            var sw = Stopwatch.StartNew();
            while (!w.GotHotkey && sw.ElapsedMilliseconds < 2000)
            {
                WinForms.Application.DoEvents();
                Thread.Sleep(10);
            }
            return (w.GotHotkey, $"SendInput returned {sent} (error {sendErr}), WM_HOTKEY {(w.GotHotkey ? $"after {sw.ElapsedMilliseconds} ms" : "not received in 2 s")}");
        }
        finally { Native.UnregisterHotKey(w.Handle, 1); }
    }

    private static (bool, string) CheckForeground()
    {
        using var form = new WinForms.Form { Text = "ci-check", Width = 300, Height = 200, StartPosition = WinForms.FormStartPosition.CenterScreen };
        form.Show();
        form.Activate();
        bool set = Native.SetForegroundWindow(form.Handle);
        Pump(300);
        bool front = Native.GetForegroundWindow() == form.Handle;
        return (front, $"SetForegroundWindow={set}, foreground is the form={front}, visible={form.Visible}");
    }

    private static (bool, string) CheckUia()
    {
        using var form = new WinForms.Form { Text = "ci-check-uia", Width = 300, Height = 200 };
        bool clicked = false;
        var button = new WinForms.Button { Text = "PressMe", Name = "PressMe", Left = 20, Top = 20, Width = 120 };
        button.Click += (_, _) => clicked = true;
        form.Controls.Add(button);
        form.Show();
        Pump(300);

        // Query UIA from another thread, as the companion app would query another process.
        string detail = "";
        bool invoked = false;
        IntPtr hwnd = form.Handle;
        var t = new Thread(() =>
        {
            try
            {
                var root = AutomationElement.FromHandle(hwnd);
                var el = root.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.NameProperty, "PressMe"));
                if (el is null) { detail = "button not found"; return; }
                ((InvokePattern)el.GetCurrentPattern(InvokePattern.Pattern)).Invoke();
                invoked = true;
                detail = $"found {el.Current.ControlType.ProgrammaticName}";
            }
            catch (Exception ex) { detail = $"{ex.GetType().Name}: {ex.Message}"; }
        });
        t.SetApartmentState(ApartmentState.MTA);
        t.Start();
        var sw = Stopwatch.StartNew();
        while ((t.IsAlive || !clicked) && sw.ElapsedMilliseconds < 5000) Pump(20);
        return (invoked && clicked, $"{detail}, invoked={invoked}, click event={clicked}");
    }

    private static void Pump(int ms)
    {
        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < ms) { WinForms.Application.DoEvents(); Thread.Sleep(10); }
    }
}

internal sealed class MessageWindow : WinForms.NativeWindow, IDisposable
{
    public bool GotHotkey { get; private set; }
    public MessageWindow() => CreateHandle(new WinForms.CreateParams());
    protected override void WndProc(ref WinForms.Message m)
    {
        if (m.Msg == 0x0312) GotHotkey = true;
        base.WndProc(ref m);
    }
    public void Dispose() => DestroyHandle();
}

internal static class Native
{
    public const uint MOD_NOREPEAT = 0x4000, INPUT_KEYBOARD = 1, KEYEVENTF_KEYUP = 0x0002;
    public const ushort VK_F13 = 0x7C;

    [StructLayout(LayoutKind.Sequential)]
    public struct KEYBDINPUT { public ushort wVk; public ushort wScan; public uint dwFlags; public uint time; public IntPtr dwExtraInfo; }
    [StructLayout(LayoutKind.Sequential)]
    public struct MOUSEINPUT { public int dx; public int dy; public uint mouseData; public uint dwFlags; public uint time; public IntPtr dwExtraInfo; }
    [StructLayout(LayoutKind.Explicit)]
    public struct InputUnion { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; }
    [StructLayout(LayoutKind.Sequential)]
    public struct INPUT { public uint type; public InputUnion u; }

    public static INPUT Key(ushort vk, uint flags) => new() { type = INPUT_KEYBOARD, u = new InputUnion { ki = new KEYBDINPUT { wVk = vk, dwFlags = flags } } };

    [DllImport("user32.dll", SetLastError = true)] public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint mods, uint vk);
    [DllImport("user32.dll", SetLastError = true)] public static extern bool UnregisterHotKey(IntPtr hWnd, int id);
    [DllImport("user32.dll", SetLastError = true)] public static extern uint SendInput(uint n, INPUT[] inputs, int size);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll", SetLastError = true)] public static extern IntPtr OpenInputDesktop(uint flags, bool inherit, uint access);
}
