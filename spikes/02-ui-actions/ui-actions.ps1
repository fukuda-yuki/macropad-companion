<#
.SYNOPSIS
    Try the UI actions that the companion app needs, on Claude Desktop and the GitHub Copilot app.

.DESCRIPTION
    Spike for macropad-companion issues #32 (UI Automation on Claude Desktop), #36 (effort menu
    and effort keys) and #39 (Japanese IME). Unlike docs/research/scripts/inspect-apps.ps1, this
    script acts: it moves the focus, opens menus, presses keys and types text.

    Steps (choose with -Steps; the default runs all of them):
      claude-find        Find the Claude window and measure how long the input box takes to appear.
      claude-focus       Move the focus to the input box with UI Automation (U4).
      claude-menu        Open the model button's menu with UI Automation, list the items, close it.
      claude-keys        Press Ctrl+Shift+E, then Ctrl+Shift+I, and see whether a menu opens.
      claude-effort      Select another effort item, then the original one again (-AllowEffortChange).
      claude-dictation   Turn the record button on and off, open the dictation settings (-AllowDictation).
      ime-form           Type into a test text box of this script, with the IME off and on.
      ime-claude         Type a test snippet into an empty Claude input box and delete it (-AllowTyping).
      copilot-effort     Step the Copilot effort with Ctrl+Shift+8 / 9, measure, and restore it.
      copilot-typing     Type a test snippet into an empty Copilot input box, step once, delete it (-AllowTyping).

    Safety rules:
      - It never sends a message. It never presses Enter in Claude or Copilot.
      - It types only into an input box whose send button is disabled (the box is empty), and it
        deletes its own text afterwards. It never reads text that it did not type (D-021).
      - It presses Esc only when it has checked that a menu is open, and never while an app
        shows a stop button (Esc stops a running response).
      - It puts back what it changed: the effort, the IME state, the record button, the
        Copilot window placement, and the window that was in front.

    Privacy: the log can contain model names and menu labels. It does not contain conversation
    text. Paths under the user profile are shortened. The log stays in -OutDir.

    Requirements: Windows 10 or 11, Windows PowerShell 5.1, no admin rights, no modules.

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File .\ui-actions.ps1 -AllowEffortChange -AllowDictation -AllowTyping

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File .\ui-actions.ps1 -Steps claude-find,claude-menu
#>
[CmdletBinding()]
param(
    [string[]]$Steps = @('claude-find', 'claude-focus', 'claude-menu', 'claude-keys', 'claude-effort',
        'claude-dictation', 'ime-form', 'ime-claude', 'copilot-effort', 'copilot-typing'),
    [string]$OutDir = (Join-Path $env:TEMP 'macropad-companion-check'),
    [switch]$AllowEffortChange,
    [switch]$AllowDictation,
    [switch]$AllowTyping,
    # Menu item names that are effort levels. Override after reading the log if the default misses.
    [string]$EffortItemPattern = '(?i)^\s*(low|medium|high|x-?high|extra\s*high|max(imum)?|minimal|none)\b|^\s*(\u4f4e|\u4e2d|\u9ad8|\u6700\u5927|\u6700\u9ad8|\u8d85\u9ad8)',
    [int[]]$CopilotIntervalsMs = @(1000, 600, 300),
    [int]$WaitChangeMs = 4000,
    [string]$Snippet = "macropad test: /effort high, abc 123 \u30c6\u30b9\u30c8 \u78ba\u8a8d"
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'
$ScriptVersion = '0.3.0'

# PowerShell 5.1 does not expand \u escapes in strings. Expand them here.
function Expand-U([string]$s) { return [regex]::Replace($s, '\\u([0-9a-fA-F]{4})', { param($m) [string][char][Convert]::ToInt32($m.Groups[1].Value, 16) }) }
$Snippet = Expand-U $Snippet
# powershell -File passes "a,b,c" as one string. Split it.
$Steps = @($Steps | ForEach-Object { $_ -split ',' } | ForEach-Object { $_.Trim() } | Where-Object { $_ })

Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
Add-Type -AssemblyName System.Windows.Forms

$AE       = [System.Windows.Automation.AutomationElement]
$CT       = [System.Windows.Automation.ControlType]
$Scope    = [System.Windows.Automation.TreeScope]
$TrueCond = [System.Windows.Automation.Condition]::TrueCondition

Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

public static class McAct {
    [StructLayout(LayoutKind.Sequential)] struct KEYBDINPUT { public ushort wVk; public ushort wScan; public uint dwFlags; public uint time; public IntPtr dwExtraInfo; }
    [StructLayout(LayoutKind.Sequential)] struct MOUSEINPUT { public int dx; public int dy; public uint mouseData; public uint dwFlags; public uint time; public IntPtr dwExtraInfo; }
    [StructLayout(LayoutKind.Explicit)] struct InputUnion { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; }
    [StructLayout(LayoutKind.Sequential)] struct INPUT { public uint type; public InputUnion u; }
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] public struct WINDOWPLACEMENT { public int length; public int flags; public int showCmd; public POINT ptMinPosition; public POINT ptMaxPosition; public RECT rcNormalPosition; }
    [StructLayout(LayoutKind.Sequential)] public struct GUITHREADINFO { public int cbSize; public int flags; public IntPtr hwndActive; public IntPtr hwndFocus; public IntPtr hwndCapture; public IntPtr hwndMenuOwner; public IntPtr hwndMoveSize; public IntPtr hwndCaret; public RECT rcCaret; }
    public delegate bool EnumProc(IntPtr hwnd, IntPtr lparam);

    [DllImport("user32.dll", SetLastError = true)] static extern uint SendInput(uint n, INPUT[] inputs, int size);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern bool BringWindowToTop(IntPtr h);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr h);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] static extern bool AttachThreadInput(uint a, uint b, bool attach);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);
    [DllImport("user32.dll")] static extern bool GetWindowPlacement(IntPtr h, ref WINDOWPLACEMENT p);
    [DllImport("user32.dll")] static extern bool SetWindowPlacement(IntPtr h, ref WINDOWPLACEMENT p);
    [DllImport("user32.dll")] static extern bool GetGUIThreadInfo(uint tid, ref GUITHREADINFO info);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc proc, IntPtr lparam);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder sb, int max);
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
    [DllImport("imm32.dll")] static extern IntPtr ImmGetDefaultIMEWnd(IntPtr h);
    [DllImport("imm32.dll")] static extern IntPtr ImmGetContext(IntPtr h);
    [DllImport("imm32.dll")] static extern bool ImmReleaseContext(IntPtr h, IntPtr ctx);
    [DllImport("imm32.dll", CharSet = CharSet.Unicode)] static extern int ImmGetCompositionStringW(IntPtr ctx, int index, byte[] buf, int len);

    const uint KEYUP = 0x2, UNICODE = 0x4, EXTENDED = 0x1;
    const uint WM_IME_CONTROL = 0x283;

    static INPUT Key(ushort vk, ushort scan, uint flags) {
        INPUT i = new INPUT(); i.type = 1; i.u.ki.wVk = vk; i.u.ki.wScan = scan; i.u.ki.dwFlags = flags; return i;
    }
    static uint Send(List<INPUT> list) { return SendInput((uint)list.Count, list.ToArray(), Marshal.SizeOf(typeof(INPUT))); }
    static bool IsExtended(ushort vk) { return vk == 0x2E || vk == 0x2D || (vk >= 0x21 && vk <= 0x28); }

    // Press a key with modifiers, for example Chord(new ushort[]{0x11,0x10}, 0x45) = Ctrl+Shift+E.
    public static uint Chord(ushort[] mods, ushort vk) {
        List<INPUT> l = new List<INPUT>();
        foreach (ushort m in mods) l.Add(Key(m, 0, 0));
        uint ext = IsExtended(vk) ? EXTENDED : 0;
        l.Add(Key(vk, 0, ext)); l.Add(Key(vk, 0, ext | KEYUP));
        for (int k = mods.Length - 1; k >= 0; k--) l.Add(Key(mods[k], 0, KEYUP));
        return Send(l);
    }
    public static uint TypeUnicode(string s) {
        List<INPUT> l = new List<INPUT>();
        foreach (char c in s) { l.Add(Key(0, c, UNICODE)); l.Add(Key(0, c, UNICODE | KEYUP)); }
        return Send(l);
    }
    // Ordinary key strokes (virtual keys), which the IME sees, unlike TypeUnicode.
    public static uint TypeVk(string lettersOrDigits) {
        List<INPUT> l = new List<INPUT>();
        foreach (char c in lettersOrDigits.ToUpperInvariant()) { ushort vk = (ushort)c; l.Add(Key(vk, 0, 0)); l.Add(Key(vk, 0, KEYUP)); }
        return Send(l);
    }

    public static bool ModifiersDown() {
        int[] vks = { 0x10, 0x11, 0x12, 0x5B, 0x5C };
        foreach (int vk in vks) if ((GetAsyncKeyState(vk) & 0x8000) != 0) return true;
        return false;
    }
    public static bool WaitModifiersUp(int timeoutMs) {
        int waited = 0;
        while (ModifiersDown()) { if (waited >= timeoutMs) return false; Thread.Sleep(20); waited += 20; }
        return true;
    }

    public static uint ThreadOf(IntPtr h) { uint pid; return GetWindowThreadProcessId(h, out pid); }
    public static uint PidOf(IntPtr h) { uint pid; GetWindowThreadProcessId(h, out pid); return pid; }
    public static string ClassOf(IntPtr h) { StringBuilder sb = new StringBuilder(256); GetClassName(h, sb, 256); return sb.ToString(); }

    // Bring a window to the front. Returns a short note on which way worked.
    public static string ForceForeground(IntPtr h) {
        if (GetForegroundWindow() == h) return "already";
        if (IsIconic(h)) ShowWindow(h, 9);
        if (SetForegroundWindow(h)) { Thread.Sleep(150); if (GetForegroundWindow() == h) return "SetForegroundWindow"; }
        IntPtr fg = GetForegroundWindow();
        uint fgThread = ThreadOf(fg), me = GetCurrentThreadId();
        bool attached = fgThread != 0 && fgThread != me && AttachThreadInput(me, fgThread, true);
        BringWindowToTop(h); SetForegroundWindow(h);
        if (attached) AttachThreadInput(me, fgThread, false);
        Thread.Sleep(150);
        if (GetForegroundWindow() == h) return "AttachThreadInput";
        return "failed";
    }

    public static WINDOWPLACEMENT GetPlacement(IntPtr h) { WINDOWPLACEMENT p = new WINDOWPLACEMENT(); p.length = Marshal.SizeOf(typeof(WINDOWPLACEMENT)); GetWindowPlacement(h, ref p); return p; }
    public static bool SetPlacement(IntPtr h, WINDOWPLACEMENT p) { p.length = Marshal.SizeOf(typeof(WINDOWPLACEMENT)); return SetWindowPlacement(h, ref p); }

    // The window that has the keyboard focus in the foreground thread (thread id 0). A WebView2
    // app keeps its focus window in another process, so the app's own thread is not enough.
    public static IntPtr FocusWindowOf(IntPtr top) {
        GUITHREADINFO gi = new GUITHREADINFO(); gi.cbSize = Marshal.SizeOf(typeof(GUITHREADINFO));
        if (!GetGUIThreadInfo(0, ref gi)) return IntPtr.Zero;
        return gi.hwndFocus;
    }

    // IME state of a window in any process, through its default IME window.
    // Returns -1 when the window has no IME window.
    public static int ImeOpen(IntPtr h) {
        IntPtr ime = ImmGetDefaultIMEWnd(h); if (ime == IntPtr.Zero) return -1;
        return (int)SendMessage(ime, WM_IME_CONTROL, (IntPtr)0x5, IntPtr.Zero);
    }
    public static bool SetImeOpen(IntPtr h, bool open) {
        IntPtr ime = ImmGetDefaultIMEWnd(h); if (ime == IntPtr.Zero) return false;
        SendMessage(ime, WM_IME_CONTROL, (IntPtr)0x6, (IntPtr)(open ? 1 : 0)); return true;
    }
    public static int ImeMode(IntPtr h) {
        IntPtr ime = ImmGetDefaultIMEWnd(h); if (ime == IntPtr.Zero) return -1;
        return (int)SendMessage(ime, WM_IME_CONTROL, (IntPtr)0x1, IntPtr.Zero);
    }
    public static bool SetImeMode(IntPtr h, int mode) {
        IntPtr ime = ImmGetDefaultIMEWnd(h); if (ime == IntPtr.Zero) return false;
        SendMessage(ime, WM_IME_CONTROL, (IntPtr)0x2, (IntPtr)mode); return true;
    }
    // Length in characters of the unconfirmed text in a window of this process. -1 when unknown.
    public static int CompositionLength(IntPtr h) {
        IntPtr ctx = ImmGetContext(h); if (ctx == IntPtr.Zero) return -1;
        int bytes = ImmGetCompositionStringW(ctx, 0x8, null, 0);
        ImmReleaseContext(h, ctx);
        return bytes < 0 ? -1 : bytes / 2;
    }

    public static string CompositionText(IntPtr h) {
        IntPtr ctx = ImmGetContext(h); if (ctx == IntPtr.Zero) return "";
        int bytes = ImmGetCompositionStringW(ctx, 0x8, null, 0);
        string text = "";
        if (bytes > 0) { byte[] buf = new byte[bytes]; ImmGetCompositionStringW(ctx, 0x8, buf, bytes); text = Encoding.Unicode.GetString(buf); }
        ImmReleaseContext(h, ctx);
        return text;
    }

    public static List<IntPtr> TopWindowsOf(uint pid) {
        List<IntPtr> list = new List<IntPtr>();
        EnumProc p = (h, l) => { if (PidOf(h) == pid) list.Add(h); return true; };
        EnumWindows(p, IntPtr.Zero); GC.KeepAlive(p); return list;
    }
}
'@

# ---------------------------------------------------------------- logging

New-Item -ItemType Directory -Force -Path $OutDir | Out-Null
$Stamp   = Get-Date -Format 'yyyyMMdd-HHmmss'
$LogPath = Join-Path $OutDir "ui-actions-$Stamp.log"
$Clock   = [System.Diagnostics.Stopwatch]::StartNew()
$Log     = New-Object System.Collections.Generic.List[string]
$Results = New-Object System.Collections.Generic.List[object]

function Hide-UserPath([string]$Text) {
    if ([string]::IsNullOrEmpty($Text)) { return $Text }
    foreach ($pair in @(@($env:LOCALAPPDATA, '%LOCALAPPDATA%'), @($env:APPDATA, '%APPDATA%'), @($env:USERPROFILE, '%USERPROFILE%'))) {
        if ($pair[0]) { $Text = $Text -ireplace [regex]::Escape($pair[0]), $pair[1] }
    }
    $Text = $Text -ireplace '\\Users\\[^\\/:*?"<>|\s]+', '\Users\<user>'
    if ($env:USERNAME -and $env:USERNAME.Length -ge 4) { $Text = $Text -ireplace [regex]::Escape($env:USERNAME), '<user>' }
    if ($env:COMPUTERNAME -and $env:COMPUTERNAME.Length -ge 4) { $Text = $Text -ireplace [regex]::Escape($env:COMPUTERNAME), '<computer>' }
    return $Text
}
function Short([string]$t, [int]$max = 90) {
    if ([string]::IsNullOrEmpty($t)) { return '' }
    $t = ($t -replace '[\r\n\t]+', ' ').Trim()
    if ($t.Length -gt $max) { $t = $t.Substring(0, $max) + '...' }
    return (Hide-UserPath $t)
}
function Say([string]$step, [string]$msg) {
    $line = ('{0,7:N0} ms  [{1}] {2}' -f $Clock.ElapsedMilliseconds, $step, (Hide-UserPath $msg))
    $Log.Add($line); Write-Host $line
}
function Result([string]$step, [string]$outcome, [string]$detail) {
    $Results.Add([pscustomobject]@{ Step = $step; Outcome = $outcome; Detail = (Hide-UserPath $detail) })
    Say $step ("RESULT {0}: {1}" -f $outcome, $detail)
}
function Pump([int]$ms) {
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    while ($sw.ElapsedMilliseconds -lt $ms) { [System.Windows.Forms.Application]::DoEvents(); Start-Sleep -Milliseconds 15 }
}

# ---------------------------------------------------------------- UI Automation helpers

function Get-Prop($el, [string]$name) { try { return $el.Current.$name } catch { return $null } }
function Get-Pattern($el, $pattern) {
    $p = $null
    if ($el.TryGetCurrentPattern($pattern, [ref]$p)) { return $p }
    return $null
}
function RidOf($el) { try { return ($el.GetRuntimeId() -join '.') } catch { return '' } }
function Center($el) {
    $r = Get-Prop $el 'BoundingRectangle'
    if ($null -eq $r -or $r.IsEmpty) { return $null }
    return @(($r.Left + $r.Width / 2), ($r.Top + $r.Height / 2))
}
function Distance($a, $b) {
    $ca = Center $a; $cb = Center $b
    if ($null -eq $ca -or $null -eq $cb) { return [double]::MaxValue }
    return [math]::Sqrt([math]::Pow($ca[0] - $cb[0], 2) + [math]::Pow($ca[1] - $cb[1], 2))
}
function Find-ByType($root, $type) {
    $cond = New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty, $type)
    try { return @($root.FindAll($Scope::Descendants, $cond)) } catch { return @() }
}
function Find-Named($root, $type, [string]$pattern) {
    return @(Find-ByType $root $type | Where-Object { (Get-Prop $_ 'Name') -match $pattern })
}
function States($el) {
    $s = @()
    $t = Get-Pattern $el ([System.Windows.Automation.TogglePattern]::Pattern); if ($t) { $s += ('toggle=' + $t.Current.ToggleState) }
    $x = Get-Pattern $el ([System.Windows.Automation.SelectionItemPattern]::Pattern); if ($x) { $s += ('selected=' + $x.Current.IsSelected) }
    $e = Get-Pattern $el ([System.Windows.Automation.ExpandCollapsePattern]::Pattern); if ($e) { $s += ('expand=' + $e.Current.ExpandCollapseState) }
    if (Get-Pattern $el ([System.Windows.Automation.InvokePattern]::Pattern)) { $s += 'invoke' }
    if (-not (Get-Prop $el 'IsEnabled')) { $s += 'disabled' }
    $k = Get-Prop $el 'AcceleratorKey'; if ($k) { $s += ('key=' + $k) }
    $h = Get-Prop $el 'HelpText'; if ($h) { $s += ('help=' + (Short $h 40)) }
    return ($s -join ' ')
}
function Describe($el) {
    $type = (Get-Prop $el 'ControlType'); $tn = if ($type) { $type.ProgrammaticName -replace '^ControlType\.', '' } else { '?' }
    return ('{0} "{1}" {2}' -f $tn, (Short (Get-Prop $el 'Name') 70), (States $el))
}
function Invoke-El($el) {
    $p = Get-Pattern $el ([System.Windows.Automation.InvokePattern]::Pattern)
    if ($p) { $p.Invoke(); return 'Invoke' }
    $p = Get-Pattern $el ([System.Windows.Automation.ExpandCollapsePattern]::Pattern)
    if ($p) { if ($p.Current.ExpandCollapseState -eq 'Expanded') { $p.Collapse() } else { $p.Expand() }; return 'ExpandCollapse' }
    $p = Get-Pattern $el ([System.Windows.Automation.SelectionItemPattern]::Pattern)
    if ($p) { $p.Select(); return 'Select' }
    $p = Get-Pattern $el ([System.Windows.Automation.TogglePattern]::Pattern)
    if ($p) { $p.Toggle(); return 'Toggle' }
    return ''
}
# Elements that look like an open menu: menu items, and options of a list box.
function Get-MenuItems($window, [int]$procId) {
    $items = @(Find-ByType $window $CT::MenuItem)
    try {
        $pc = New-Object System.Windows.Automation.PropertyCondition($AE::ProcessIdProperty, $procId)
        foreach ($w in @($AE::RootElement.FindAll($Scope::Children, $pc))) {
            if ((Get-Prop $w 'NativeWindowHandle') -ne (Get-Prop $window 'NativeWindowHandle')) { $items += @(Find-ByType $w $CT::MenuItem) }
        }
    } catch { }
    return $items
}
function Wait-MenuItems($window, [int]$procId, [int]$before, [int]$timeoutMs) {
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    do {
        $items = @(Get-MenuItems $window $procId)
        if ($items.Count -gt $before) { return $items }
        Start-Sleep -Milliseconds 150
    } while ($sw.ElapsedMilliseconds -lt $timeoutMs)
    return
}

# ---------------------------------------------------------------- app discovery

function Get-AppWindow([string]$procName) {
    foreach ($p in @(Get-Process -Name $procName -ErrorAction SilentlyContinue)) {
        if ($p.MainWindowHandle -ne [IntPtr]::Zero) { return [pscustomobject]@{ Pid = $p.Id; Hwnd = $p.MainWindowHandle; Hidden = $false } }
    }
    # A window closed to the tray has no main window handle. Look through the process's windows.
    foreach ($p in @(Get-Process -Name $procName -ErrorAction SilentlyContinue)) {
        foreach ($h in [McAct]::TopWindowsOf([uint32]$p.Id)) {
            $cls = [McAct]::ClassOf($h)
            if ($cls -match 'Chrome_WidgetWin_1|Tauri Window') {
                $el = $null; try { $el = $AE::FromHandle($h) } catch { }
                if ($el -and (Get-Prop $el 'Name')) { return [pscustomobject]@{ Pid = $p.Id; Hwnd = $h; Hidden = -not [McAct]::IsWindowVisible($h) } }
            }
        }
    }
    return $null
}
function Get-Version([int]$procId) {
    try { $p = Get-Process -Id $procId; return ([System.Diagnostics.FileVersionInfo]::GetVersionInfo($p.Path)).ProductVersion } catch { return '?' }
}

$Original = [McAct]::GetForegroundWindow()
$Claude = $null; $ClaudeEl = $null
$Copilot = $null; $CopilotEl = $null

function Get-ClaudeParts {
    $edits = @(Find-ByType $ClaudeEl $CT::Edit | Where-Object { (Get-Prop $_ 'ClassName') -match 'ProseMirror' })
    $inBox = $null
    foreach ($e in $edits) { if (Get-Prop $e 'HasKeyboardFocus') { $inBox = $e } }
    if (-not $inBox -and $edits.Count -gt 0) { $inBox = ($edits | Sort-Object { (Get-Prop $_ 'BoundingRectangle').Left } | Select-Object -Last 1) }
    $buttons = @(Find-ByType $ClaudeEl $CT::Button)
    $send = $null; $model = $null; $stop = $null
    if ($inBox) {
        $send  = $buttons | Where-Object { (Get-Prop $_ 'Name') -match '^(\u9001\u4fe1|Send)' } | Sort-Object { Distance $_ $inBox } | Select-Object -First 1
        $model = $buttons | Where-Object { (Get-Prop $_ 'Name') -match '^(\u30e2\u30c7\u30eb|Model)' } | Sort-Object { Distance $_ $inBox } | Select-Object -First 1
    }
    $stop = $buttons | Where-Object { (Get-Prop $_ 'Name') -match '^(\u505c\u6b62|Stop)' } | Select-Object -First 1
    return [pscustomobject]@{ Edits = $edits.Count; Input = $inBox; Send = $send; Model = $model; Stop = $stop }
}
function Get-EffortFromName([string]$name) {
    if ([string]::IsNullOrEmpty($name)) { return '' }
    $head = ($name -split ',')[0].Trim()
    $parts = @($head -split '\s+')
    return $parts[$parts.Count - 1]
}

function Ensure-Claude([string]$step) {
    if ($script:ClaudeEl) { return $true }
    $script:Claude = Get-AppWindow 'claude'
    if (-not $script:Claude) { Result $step 'skip' 'Claude Desktop is not running'; return $false }
    $script:ClaudeEl = $AE::FromHandle($script:Claude.Hwnd)
    return $true
}
function Front-Claude([string]$step) {
    $how = [McAct]::ForceForeground($Claude.Hwnd)
    Say $step "bring Claude to front: $how"
    return ($how -ne 'failed')
}
function Close-Menu([string]$step, $window, [int]$procId, [int]$baseline, $opener, [IntPtr]$hwnd) {
    $e = if ($opener) { Get-Pattern $opener ([System.Windows.Automation.ExpandCollapsePattern]::Pattern) } else { $null }
    if ($e -and $e.Current.ExpandCollapseState -eq 'Expanded') { try { $e.Collapse(); Start-Sleep -Milliseconds 400 } catch { } }
    $esc = 0
    while (@(Get-MenuItems $window $procId).Count -gt $baseline -and $esc -lt 3) {
        if ([McAct]::GetForegroundWindow() -ne $hwnd) { Say $step 'menu still open, but the app is not in front, so no Esc was sent'; break }
        [void][McAct]::Chord(@(), 0x1B); Start-Sleep -Milliseconds 400; $esc++
    }
    Say $step ("menu closed check: open items={0}, Esc sent={1}" -f (@(Get-MenuItems $window $procId).Count - $baseline), $esc)
    return (@(Get-MenuItems $window $procId).Count -le $baseline)
}

# ---------------------------------------------------------------- steps

function Step-ClaudeFind {
    $s = 'claude-find'
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    if (-not (Ensure-Claude $s)) { return }
    Say $s ("Claude {0}, window hidden={1}, class={2}" -f (Get-Version $Claude.Pid), $Claude.Hidden, [McAct]::ClassOf($Claude.Hwnd))
    $first = -1; $parts = $null
    while ($sw.ElapsedMilliseconds -lt 20000) {
        $parts = Get-ClaudeParts
        if ($parts.Input) { $first = $sw.ElapsedMilliseconds; break }
        Start-Sleep -Milliseconds 300
    }
    if ($first -lt 0) { Result $s 'ng' 'input box not found in 20 s'; return }
    $all = @($ClaudeEl.FindAll($Scope::Descendants, $TrueCond)).Count
    Say $s "input boxes: $($parts.Edits); elements now: $all"
    if ($parts.Send)  { Say $s ('send button: ' + (Describe $parts.Send)) }
    if ($parts.Model) { Say $s ('model button: ' + (Describe $parts.Model)) }
    if ($parts.Stop)  { Say $s ('stop button is shown: ' + (Describe $parts.Stop)) }
    foreach ($r in @(Find-ByType $ClaudeEl $CT::RadioButton) + @(Find-ByType $ClaudeEl $CT::TabItem)) { Say $s ('mode/tab: ' + (Describe $r)) }
    Result $s 'ok' ("input box found after {0} ms (first query from this script)" -f $first)
}

function Step-ClaudeFocus {
    $s = 'claude-focus'
    if (-not (Ensure-Claude $s)) { return }
    $parts = Get-ClaudeParts
    if (-not $parts.Input) { Result $s 'ng' 'input box not found'; return }
    $before = [McAct]::GetForegroundWindow()
    Say $s ("Claude in front before: {0}" -f ($before -eq $Claude.Hwnd))
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    try { $parts.Input.SetFocus() } catch { Say $s ('SetFocus threw: ' + $_.Exception.Message) }
    Start-Sleep -Milliseconds 300
    $fg = ([McAct]::GetForegroundWindow() -eq $Claude.Hwnd)
    $has = Get-Prop $parts.Input 'HasKeyboardFocus'
    Say $s ("SetFocus only: front={0} inputHasFocus={1} ({2} ms)" -f $fg, $has, $sw.ElapsedMilliseconds)
    if (-not ($fg -and $has)) {
        $how = Front-Claude $s
        try { $parts.Input.SetFocus() } catch { }
        Start-Sleep -Milliseconds 300
        $fg = ([McAct]::GetForegroundWindow() -eq $Claude.Hwnd); $has = Get-Prop $parts.Input 'HasKeyboardFocus'
        Say $s ("after bringing to front + SetFocus: front={0} inputHasFocus={1}" -f $fg, $has)
    }
    $fh = [McAct]::FocusWindowOf($Claude.Hwnd)
    Say $s ("focused native window class: {0}" -f [McAct]::ClassOf($fh))
    if ($fg -and $has) { Result $s 'ok' 'the input box has the keyboard focus' } else { Result $s 'ng' "front=$fg inputHasFocus=$has" }
}

$script:ClaudeMenu = $null
function Open-ClaudeModelMenu([string]$s) {
    $parts = Get-ClaudeParts
    if (-not $parts.Model) { Say $s 'model button not found'; return $null }
    $baseline = @(Get-MenuItems $ClaudeEl $Claude.Pid).Count
    $before = @{}; foreach ($e in @($ClaudeEl.FindAll($Scope::Descendants, $TrueCond))) { $before[(RidOf $e)] = 1 }
    $how = Invoke-El $parts.Model
    Say $s ("opened the model button with {0}: {1}" -f $how, (Describe $parts.Model))
    $items = @(Wait-MenuItems $ClaudeEl $Claude.Pid $baseline 2500)
    if ($items.Count -eq 0) {
        Start-Sleep -Milliseconds 500
        $new = @($ClaudeEl.FindAll($Scope::Descendants, $TrueCond) | Where-Object { -not $before.ContainsKey((RidOf $_)) })
        Say $s ("no menu items; new elements after opening: {0}" -f $new.Count)
        foreach ($n in ($new | Select-Object -First 40)) { Say $s ('  new: ' + (Describe $n)) }
    }
    return [pscustomobject]@{ Opener = $parts.Model; Baseline = $baseline; Items = $items; How = $how }
}
function Show-Items([string]$s, $items) {
    foreach ($i in $items) { Say $s ('  item: ' + (Describe $i)) }
}
function Get-EffortItems($items) {
    return @($items | Where-Object { (Get-Prop $_ 'Name') -match $EffortItemPattern })
}
function Expand-EffortSubmenu([string]$s, $menu) {
    # The effort list can sit in a submenu ("<effort word> <level>"). Expand it, and take its new items.
    $items = @($menu.Items)
    $direct = @(Get-EffortItems $items)
    if ($direct.Count -ge 2) { return [pscustomobject]@{ All = $items; Effort = $direct } }
    $sub = $items | Where-Object { (Get-Prop $_ 'Name') -match '(?i)effort|reason|thinking|\u63a8\u8ad6|\u601d\u8003|\u8003\u3048|\u30a8\u30d5\u30a9\u30fc\u30c8' } | Select-Object -First 1
    if (-not $sub) { return [pscustomobject]@{ All = $items; Effort = $direct } }
    $before = @{}; foreach ($i in $items) { $before[(RidOf $i)] = 1 }
    $treeBefore = @{}; foreach ($e in @($ClaudeEl.FindAll($Scope::Descendants, $TrueCond))) { $treeBefore[(RidOf $e)] = 1 }
    $how = Invoke-El $sub
    Say $s ("opened the submenu {0} with {1}" -f (Describe $sub), $how)
    $more = @(Wait-MenuItems $ClaudeEl $Claude.Pid $items.Count 2000)
    if ($more.Count -eq 0) { $more = $items }
    $new = @($more | Where-Object { -not $before.ContainsKey((RidOf $_)) })
    Say $s ("submenu now: {0}; new menu items: {1}" -f (Describe $sub), $new.Count)
    Show-Items $s $new
    if ($new.Count -lt 2) {
        # The submenu did not add menu items. Show every new element, of any type.
        Start-Sleep -Milliseconds 300
        $newAny = @($ClaudeEl.FindAll($Scope::Descendants, $TrueCond) | Where-Object { -not $treeBefore.ContainsKey((RidOf $_)) })
        Say $s ("new elements of any type after opening the submenu: {0}" -f $newAny.Count)
        foreach ($n in ($newAny | Select-Object -First 40)) { Say $s ('  new: ' + (Describe $n)) }
        $cand = @($newAny | Where-Object { (Get-Prop $_ 'IsEnabled') -and ((Get-Pattern $_ ([System.Windows.Automation.InvokePattern]::Pattern)) -or (Get-Pattern $_ ([System.Windows.Automation.SelectionItemPattern]::Pattern)) -or (Get-Pattern $_ ([System.Windows.Automation.TogglePattern]::Pattern))) -and (Get-Prop $_ 'Name') -match $EffortItemPattern })
        if ($cand.Count -ge 2) { $new = $cand }
    }
    $eff = if ($new.Count -ge 2) { $new } else { @(Get-EffortItems $more) }
    return [pscustomobject]@{ All = $more; Effort = $eff }
}

function Step-ClaudeMenu {
    $s = 'claude-menu'
    if (-not (Ensure-Claude $s)) { return }
    $parts = Get-ClaudeParts
    if ($parts.Stop) { Result $s 'skip' 'Claude shows a stop button (a response is running)'; return }
    $menu = Open-ClaudeModelMenu $s
    if (-not $menu -or $menu.Items.Count -eq 0) { Result $s 'ng' 'no menu opened from the model button'; if ($menu) { [void](Close-Menu $s $ClaudeEl $Claude.Pid $menu.Baseline $menu.Opener $Claude.Hwnd) }; return }
    Show-Items $s $menu.Items
    $x = Expand-EffortSubmenu $s $menu
    $eff = @($x.Effort)
    Say $s ("effort items found: {0}" -f (($eff | ForEach-Object { Short (Get-Prop $_ 'Name') 30 }) -join ' | '))
    $closed = Close-Menu $s $ClaudeEl $Claude.Pid $menu.Baseline $menu.Opener $Claude.Hwnd
    Result $s ($(if ($eff.Count -ge 2) { 'ok' } else { 'partial' })) ("menu opened with {0}; {1} items; {2} effort items; closed={3}" -f $menu.How, $menu.Items.Count, $eff.Count, $closed)
}

function Step-ClaudeKeys {
    $s = 'claude-keys'
    if (-not (Ensure-Claude $s)) { return }
    foreach ($k in @(@('Ctrl+Shift+E', 0x45), @('Ctrl+Shift+I', 0x49))) {
        $parts = Get-ClaudeParts
        if ($parts.Stop) { Result $s 'skip' 'Claude shows a stop button'; return }
        if (-not (Front-Claude $s)) { Result $s 'ng' 'could not bring Claude to front'; return }
        if ($parts.Input) { try { $parts.Input.SetFocus() } catch { } }
        Start-Sleep -Milliseconds 300
        [void][McAct]::WaitModifiersUp(2000)
        $baseline = @(Get-MenuItems $ClaudeEl $Claude.Pid).Count
        if ($baseline -gt 0) { Result $s 'skip' ("{0}: a menu is already open ({1} items); not testing" -f $k[0], $baseline); continue }
        [void][McAct]::Chord(@([uint16]0x11, [uint16]0x10), [uint16]$k[1])
        $items = @(Wait-MenuItems $ClaudeEl $Claude.Pid $baseline 2000)
        if ($items.Count -gt 0) {
            Show-Items $s $items
            $closed = Close-Menu $s $ClaudeEl $Claude.Pid $baseline $parts.Model $Claude.Hwnd
            Result $s 'ok' ("{0} opened a menu with {1} items; closed={2}" -f $k[0], $items.Count, $closed)
        } else {
            $m = if ($parts.Model) { Describe $parts.Model } else { '' }
            Result $s 'ng' ("{0}: no menu items appeared in 2 s ({1})" -f $k[0], $m)
        }
        Start-Sleep -Milliseconds 500
    }
}

function Step-ClaudeEffort {
    $s = 'claude-effort'
    if (-not $AllowEffortChange) { Result $s 'skip' 'needs -AllowEffortChange'; return }
    if (-not (Ensure-Claude $s)) { return }
    $parts = Get-ClaudeParts
    if ($parts.Stop) { Result $s 'skip' 'Claude shows a stop button'; return }
    $origName = Get-Prop $parts.Model 'Name'
    $orig = Get-EffortFromName $origName
    Say $s ("before: {0} (effort word: {1})" -f (Short $origName), $orig)
    $menu = Open-ClaudeModelMenu $s
    if (-not $menu -or $menu.Items.Count -eq 0) { Result $s 'ng' 'menu did not open'; return }
    $x = Expand-EffortSubmenu $s $menu
    $eff = @($x.Effort)
    if ($eff.Count -lt 2) { [void](Close-Menu $s $ClaudeEl $Claude.Pid $menu.Baseline $menu.Opener $Claude.Hwnd); Result $s 'ng' 'fewer than 2 effort items; rerun with -EffortItemPattern'; return }
    $cur = $eff | Where-Object { (States $_) -match 'toggle=On|selected=True' } | Select-Object -First 1
    Say $s ("selected item from the menu: {0}" -f $(if ($cur) { Describe $cur } else { '(not readable)' }))
    if (-not $cur -and $orig) {
        # The menu does not mark the selected item. Use the word on the model button instead.
        $cur = $eff | Where-Object { (Get-Prop $_ 'Name') -match ('(?i)^\s*' + [regex]::Escape($orig) + '\b') } | Select-Object -First 1
        if ($cur) { Say $s ("matched the model button word to: {0}" -f (Describe $cur)) }
    }
    if (-not $cur) {
        [void](Close-Menu $s $ClaudeEl $Claude.Pid $menu.Baseline $menu.Opener $Claude.Hwnd)
        Result $s 'ng' 'the current effort item is not readable, so nothing was changed (it could not be put back)'; return
    }
    $curIdx = [array]::IndexOf($eff, $cur)
    # Read the name now: the element is gone once the menu closes.
    $origItemName = Get-Prop $cur 'Name'
    $targetIdx = if ($curIdx -gt 0) { $curIdx - 1 } else { 1 }
    $targetName = Get-Prop $eff[$targetIdx] 'Name'
    $how = Invoke-El $eff[$targetIdx]
    Say $s ("selected {0} with {1}" -f (Short $targetName), $how)
    Start-Sleep -Milliseconds 1200
    [void](Close-Menu $s $ClaudeEl $Claude.Pid $menu.Baseline $menu.Opener $Claude.Hwnd)
    $after = Get-Prop (Get-ClaudeParts).Model 'Name'
    Say $s ("after: {0}" -f (Short $after))
    $changed = ($after -ne $origName)
    # Put the original level back.
    $restored = $false
    if ($true) {
        $menu2 = Open-ClaudeModelMenu $s
        if ($menu2 -and $menu2.Items.Count -gt 0) {
            $x2 = Expand-EffortSubmenu $s $menu2
            $back = @($x2.Effort) | Where-Object { (Get-Prop $_ 'Name') -eq $origItemName } | Select-Object -First 1
            if ($back) { [void](Invoke-El $back); Start-Sleep -Milliseconds 1200 }
            [void](Close-Menu $s $ClaudeEl $Claude.Pid $menu2.Baseline $menu2.Opener $Claude.Hwnd)
        }
        $final = Get-Prop (Get-ClaudeParts).Model 'Name'
        $restored = ($final -eq $origName)
        Say $s ("restored: {0} ({1})" -f $restored, (Short $final))
    }
    Result $s ($(if ($changed -and $restored) { 'ok' } else { 'ng' })) ("model button changed={0}; restored={1}" -f $changed, $restored)
}

function Step-ClaudeDictation {
    $s = 'claude-dictation'
    if (-not $AllowDictation) { Result $s 'skip' 'needs -AllowDictation'; return }
    if (-not (Ensure-Claude $s)) { return }
    $parts = Get-ClaudeParts
    $rec = @(Find-ByType $ClaudeEl $CT::Button) + @(Find-ByType $ClaudeEl $CT::CheckBox) |
        Where-Object { (Get-Prop $_ 'Name') -match '(?i)\u9332\u97f3|record|dictat' -and (Get-Prop $_ 'Name') -notmatch '\u8a2d\u5b9a|setting' } |
        Sort-Object { if ($parts.Input) { Distance $_ $parts.Input } else { 0 } } | Select-Object -First 1
    $set = @(Find-ByType $ClaudeEl $CT::Button) | Where-Object { (Get-Prop $_ 'Name') -match '(?i)\u97f3\u58f0\u5165\u529b\u8a2d\u5b9a|dictation setting|voice setting' } | Select-Object -First 1
    if ($set) { Say $s ('settings button: ' + (Describe $set)) }
    if (-not $rec) { Result $s 'ng' 'record button not found'; return }
    Say $s ('record button: ' + (Describe $rec))
    if ($parts.Send -and (Get-Prop $parts.Send 'IsEnabled')) { Result $s 'skip' 'the input box is not empty; not recording into a draft'; return }
    $t = Get-Pattern $rec ([System.Windows.Automation.TogglePattern]::Pattern)
    $how = Invoke-El $rec
    Start-Sleep -Milliseconds 1500
    $on = Describe $rec
    $recording = @(Find-ByType $ClaudeEl $CT::Button) | Where-Object { (Get-Prop $_ 'Name') -match '(?i)\u505c\u6b62|stop|\u9332\u97f3\u4e2d|recording' } | ForEach-Object { Short (Get-Prop $_ 'Name') 40 }
    Say $s ("after {0}: {1}; buttons that look like stop/recording: {2}" -f $how, $on, ($recording -join ' | '))
    [void](Invoke-El $rec)
    Start-Sleep -Milliseconds 1500
    $off = Describe $rec
    Say $s ("after the second press: {0}" -f $off)
    $p2 = Get-ClaudeParts
    $draft = ($p2.Send -and (Get-Prop $p2.Send 'IsEnabled'))
    Say $s ("the input box has text now: {0}" -f $draft)
    if ($draft -and $p2.Input) {
        # The text came from this test's recording. Delete it without reading it. Never press Enter.
        if (Front-Claude $s) { Clear-AppInput $p2.Input $Claude.Hwnd }
        $draft = (Get-Prop (Get-ClaudeParts).Send 'IsEnabled')
        Say $s ("deleted the dictation text; text left: {0}" -f $draft)
    }
    $result = if ($t) { "toggle states: $on -> $off" } else { "no toggle pattern; pressed with $how" }
    if ($set) {
        $baseline = @(Get-MenuItems $ClaudeEl $Claude.Pid).Count
        $before = @{}; foreach ($e in @($ClaudeEl.FindAll($Scope::Descendants, $TrueCond))) { $before[(RidOf $e)] = 1 }
        $h2 = Invoke-El $set
        Start-Sleep -Milliseconds 1200
        $new = @($ClaudeEl.FindAll($Scope::Descendants, $TrueCond) | Where-Object { -not $before.ContainsKey((RidOf $_)) })
        Say $s ("opened dictation settings with {0}; new elements: {1}" -f $h2, $new.Count)
        foreach ($n in ($new | Select-Object -First 40)) { Say $s ('  new: ' + (Describe $n)) }
        [void](Close-Menu $s $ClaudeEl $Claude.Pid $baseline $set $Claude.Hwnd)
        if ($new.Count -gt 0 -and [McAct]::GetForegroundWindow() -eq $Claude.Hwnd) {
            $still = @($new | Where-Object { try { (Get-Prop $_ 'IsOffscreen') -eq $false } catch { $false } })
            if ($still.Count -gt 0) { [void][McAct]::Chord(@(), 0x1B); Start-Sleep -Milliseconds 400; Say $s 'sent Esc to close the dictation settings' }
        }
    }
    Result $s ($(if ($draft) { 'warn' } else { 'ok' })) ("$result; text left in the input box: $draft")
}

function Test-ImeTyping([string]$s, [string]$label, [IntPtr]$hwnd, [scriptblock]$ReadText, [scriptblock]$Clear, [IntPtr]$compHwnd) {
    $origOpen = [McAct]::ImeOpen($hwnd); $origMode = [McAct]::ImeMode($hwnd)
    Say $s ("{0}: IME open={1} mode=0x{2:X}" -f $label, $origOpen, $origMode)
    if ($origOpen -lt 0) { Say $s "${label}: no IME window; cannot test the IME"; return }
    $out = @()
    foreach ($want in @($false, $true)) {
        [void][McAct]::SetImeOpen($hwnd, $want)
        if ($want -and (([McAct]::ImeMode($hwnd)) -band 1) -eq 0) { [void][McAct]::SetImeMode($hwnd, 0x19) }
        Pump 300
        $state = "open=$([McAct]::ImeOpen($hwnd)) mode=0x$('{0:X}' -f [McAct]::ImeMode($hwnd))"
        & $Clear; Pump 300
        [void][McAct]::WaitModifiersUp(2000)
        [void][McAct]::TypeUnicode($Snippet); Pump 600
        $got = & $ReadText
        $ok = ($got -eq $Snippet)
        $comp = if ($compHwnd -ne [IntPtr]::Zero) { [McAct]::CompositionLength($compHwnd) } else { -1 }
        Say $s ("{0} IME {1} ({2}): Unicode typing exact={3} unconfirmed={4}" -f $label, $(if ($want) { 'ON' } else { 'OFF' }), $state, $ok, $comp)
        if (-not $ok) {
            # Only the script's own test text is printed here.
            $ctext = if ($compHwnd -ne [IntPtr]::Zero) { [McAct]::CompositionText($compHwnd) } else { '?' }
            Say $s ("  expected {0} chars, got {1} chars: [{2}] unconfirmed text: [{3}]" -f $Snippet.Length, $(if ($got) { $got.Length } else { 0 }), $got, $ctext)
        }
        $out += ("IME {0}: unicode exact={1}" -f $(if ($want) { 'on' } else { 'off' }), $ok)
        & $Clear; Pump 300
    }
    [void][McAct]::SetImeOpen($hwnd, ($origOpen -eq 1)); if ($origMode -ge 0) { [void][McAct]::SetImeMode($hwnd, $origMode) }
    Say $s ("{0}: IME put back to open={1} mode=0x{2:X}" -f $label, [McAct]::ImeOpen($hwnd), [McAct]::ImeMode($hwnd))
    return ($out -join '; ')
}

function Step-ImeForm {
    $s = 'ime-form'
    $form = New-Object System.Windows.Forms.Form
    $form.Text = 'macropad-companion IME test'; $form.TopMost = $true; $form.Width = 520; $form.Height = 120
    $form.StartPosition = 'CenterScreen'
    $tb = New-Object System.Windows.Forms.TextBox
    $tb.Width = 480; $tb.Left = 10; $tb.Top = 10
    $form.Controls.Add($tb)
    $script:EnterCount = 0
    $tb.Add_KeyDown({ param($sender, $e) if ($e.KeyCode -eq [System.Windows.Forms.Keys]::Return) { $script:EnterCount++ } })
    $form.Show(); Pump 400
    $how = [McAct]::ForceForeground($form.Handle)
    $tb.Focus() | Out-Null; Pump 300
    Say $s ("test window in front: {0}" -f $how)
    if ([McAct]::GetForegroundWindow() -ne $form.Handle) { Result $s 'ng' 'the test window could not come to the front'; $form.Close(); return }
    $h = $tb.Handle
    $sum = Test-ImeTyping $s 'test box' $h { $tb.Text } { $tb.Clear() } $h
    # Enter and ordinary keys with the IME on.
    $origOpen = [McAct]::ImeOpen($h); $origMode = [McAct]::ImeMode($h)
    foreach ($want in @($false, $true)) {
        [void][McAct]::SetImeOpen($h, $want); if ($want) { [void][McAct]::SetImeMode($h, 0x19) }; Pump 300
        $tb.Clear(); $script:EnterCount = 0; Pump 100
        [void][McAct]::TypeUnicode('abc'); Pump 200
        [void][McAct]::Chord(@(), 0x0D); Pump 400
        $enterAfterUnicode = $script:EnterCount
        $tb.Clear(); $script:EnterCount = 0; Pump 100
        [void][McAct]::TypeVk('abc'); Pump 400
        $comp = [McAct]::CompositionLength($h); $textVk = $tb.Text
        [void][McAct]::Chord(@(), 0x0D); Pump 400
        $enterAfterVk = $script:EnterCount; $textAfterEnter = $tb.Text
        if ([McAct]::CompositionLength($h) -gt 0) { [void][McAct]::Chord(@(), 0x1B); Pump 200; [void][McAct]::Chord(@(), 0x1B); Pump 200 }
        Say $s ("IME {0}: Enter after Unicode text reached the box {1} time(s). Key strokes 'abc': unconfirmed={2}, text before Enter={3} chars, Enter reached the box {4} time(s), text after Enter={5}" -f `
            $(if ($want) { 'ON' } else { 'OFF' }), $enterAfterUnicode, $comp, $textVk.Length, $enterAfterVk, (Short $textAfterEnter 20))
        $sum += ("; IME {0}: Enter after unicode={1}, after key strokes={2} (unconfirmed {3})" -f $(if ($want) { 'on' } else { 'off' }), $enterAfterUnicode, $enterAfterVk, $comp)
        $tb.Clear()
    }
    [void][McAct]::SetImeOpen($h, ($origOpen -eq 1)); if ($origMode -ge 0) { [void][McAct]::SetImeMode($h, $origMode) }
    $form.Close(); $form.Dispose()
    Result $s 'ok' $sum
}

function Clear-AppInput($inBoxEl, [IntPtr]$hwnd) {
    try { $inBoxEl.SetFocus() } catch { }
    Start-Sleep -Milliseconds 150
    if ([McAct]::GetForegroundWindow() -ne $hwnd) { return }
    [void][McAct]::WaitModifiersUp(1000)
    [void][McAct]::Chord(@([uint16]0x11), [uint16]0x41)   # Ctrl+A inside the input box
    Start-Sleep -Milliseconds 100
    [void][McAct]::Chord(@(), [uint16]0x2E)                # Delete
    Start-Sleep -Milliseconds 200
}
function Read-AppInput($inBoxEl) {
    $v = Get-Pattern $inBoxEl ([System.Windows.Automation.ValuePattern]::Pattern)
    if ($v) { return $v.Current.Value }
    return ''
}

function Step-ImeClaude {
    $s = 'ime-claude'
    if (-not $AllowTyping) { Result $s 'skip' 'needs -AllowTyping'; return }
    if (-not (Ensure-Claude $s)) { return }
    $parts = Get-ClaudeParts
    if (-not $parts.Input -or -not $parts.Send) { Result $s 'ng' 'input box or send button not found'; return }
    if (Get-Prop $parts.Send 'IsEnabled') { Result $s 'skip' 'the input box is not empty (send button enabled)'; return }
    if (-not (Front-Claude $s)) { Result $s 'ng' 'could not bring Claude to front'; return }
    $parts.Input.SetFocus(); Start-Sleep -Milliseconds 300
    $fh = [McAct]::FocusWindowOf($Claude.Hwnd)
    $inBoxEl = $parts.Input; $sendEl = $parts.Send
    $sum = Test-ImeTyping $s 'Claude' $fh { $e = $sendEl; Say 'ime-claude' ("  send button enabled after typing: {0}" -f (Get-Prop $e 'IsEnabled')); Read-AppInput $inBoxEl } { Clear-AppInput $inBoxEl $Claude.Hwnd } ([IntPtr]::Zero)
    $empty = -not (Get-Prop (Get-ClaudeParts).Send 'IsEnabled')
    Say $s ("input box empty again (send button disabled): {0}" -f $empty)
    Result $s ($(if ($empty) { 'ok' } else { 'warn' })) ("$sum; empty again=$empty")
}

# ---------------------------------------------------------------- Copilot

function Ensure-Copilot([string]$s) {
    if ($script:CopilotEl) { return $true }
    $script:Copilot = Get-AppWindow 'github'
    if (-not $script:Copilot) { Result $s 'skip' 'GitHub Copilot app is not running'; return $false }
    $script:CopilotEl = $AE::FromHandle($script:Copilot.Hwnd)
    $script:CopilotPlacement = [McAct]::GetPlacement($script:Copilot.Hwnd)
    $script:CopilotWasHidden = $script:Copilot.Hidden
    $script:CopilotWasIconic = [McAct]::IsIconic($script:Copilot.Hwnd)
    Say $s ("Copilot {0}, hidden={1}, minimized={2}" -f (Get-Version $Copilot.Pid), $CopilotWasHidden, $CopilotWasIconic)
    return $true
}
function Get-CopilotParts {
    $inBox = Find-ByType $CopilotEl $CT::Edit | Where-Object { (Get-Prop $_ 'Name') -match '^Message' } | Select-Object -First 1
    $buttons = @(Find-ByType $CopilotEl $CT::Button)
    $model = $buttons | Where-Object { (Get-Prop $_ 'Name') -match '(?i)model and reasoning' } | Select-Object -First 1
    $send  = $buttons | Where-Object { (Get-Prop $_ 'Name') -match '(?i)^send( message)?$' } | Select-Object -First 1
    $stop  = $buttons | Where-Object { (Get-Prop $_ 'Name') -match '(?i)^(stop|cancel)' } | Select-Object -First 1
    return [pscustomobject]@{ Input = $inBox; Model = $model; Send = $send; Stop = $stop }
}
function Read-CopilotEffort {
    $p = Get-CopilotParts
    if (-not $p.Model) { return '' }
    return (Get-EffortFromName (Get-Prop $p.Model 'Name'))
}
function Count-EffortNotes {
    $n = 0; $last = ''
    foreach ($t in @(Find-ByType $CopilotEl $CT::Text)) {
        $name = Get-Prop $t 'Name'
        if ($name -match '(?i)Reasoning effort changed from (\S+) to (\S+)') { $n++; $last = "$($Matches[1])->$($Matches[2])" }
    }
    return [pscustomobject]@{ Count = $n; Last = $last }
}
function Front-Copilot([string]$s) {
    if (-not [McAct]::IsWindowVisible($Copilot.Hwnd)) { [void][McAct]::ShowWindow($Copilot.Hwnd, 5) }
    $how = [McAct]::ForceForeground($Copilot.Hwnd)
    $p = Get-CopilotParts
    if ($p.Input) { try { $p.Input.SetFocus() } catch { } }
    Start-Sleep -Milliseconds 300
    $ok = ([McAct]::GetForegroundWindow() -eq $Copilot.Hwnd) -and $p.Input -and (Get-Prop $p.Input 'HasKeyboardFocus')
    Say $s ("Copilot to front: {0}; input focused: {1}" -f $how, $ok)
    return $ok
}
# Press one effort key and wait until the button shows another level. Returns the new level or '' on no change.
function Step-CopilotOnce([string]$s, [int]$dir) {
    $before = Read-CopilotEffort
    if ([McAct]::GetForegroundWindow() -ne $Copilot.Hwnd) { [void](Front-Copilot $s) }
    [void][McAct]::WaitModifiersUp(2000)
    $vk = if ($dir -lt 0) { 0x38 } else { 0x39 }
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    [void][McAct]::Chord(@([uint16]0x11, [uint16]0x10), [uint16]$vk)
    while ($sw.ElapsedMilliseconds -lt $WaitChangeMs) {
        Start-Sleep -Milliseconds 100
        $now = Read-CopilotEffort
        if ($now -and $now -ne $before) { return [pscustomobject]@{ Level = $now; Ms = $sw.ElapsedMilliseconds } }
    }
    return [pscustomobject]@{ Level = ''; Ms = $sw.ElapsedMilliseconds }
}
function Move-CopilotTo([string]$s, [string]$target, [string[]]$levels) {
    for ($i = 0; $i -lt 10; $i++) {
        $now = Read-CopilotEffort
        if ($now -eq $target) { return $true }
        $dir = if ([array]::IndexOf($levels, $now) -gt [array]::IndexOf($levels, $target)) { -1 } else { 1 }
        $r = Step-CopilotOnce $s $dir
        if (-not $r.Level) { return $false }
    }
    return ((Read-CopilotEffort) -eq $target)
}
function Restore-CopilotWindow([string]$s) {
    if (-not $Copilot) { return }
    [void][McAct]::SetPlacement($Copilot.Hwnd, $CopilotPlacement)
    if ($CopilotWasHidden) { [void][McAct]::ShowWindow($Copilot.Hwnd, 0) }
    Say $s ("Copilot window put back (hidden={0})" -f $CopilotWasHidden)
}

function Step-CopilotEffort {
    $s = 'copilot-effort'
    if (-not $AllowEffortChange) { Result $s 'skip' 'needs -AllowEffortChange'; return }
    if (-not (Ensure-Copilot $s)) { return }
    if (-not (Front-Copilot $s)) { Result $s 'ng' 'could not focus the Copilot input box'; return }
    $p = Get-CopilotParts
    if ($p.Stop) { Result $s 'skip' 'Copilot shows a stop button'; return }
    if (-not $p.Model) { Result $s 'ng' 'model button not found'; return }
    Say $s ('model button: ' + (Describe $p.Model))
    $orig = Read-CopilotEffort
    $notes0 = Count-EffortNotes
    Say $s ("start level: {0}; effort notes in the conversation: {1}" -f $orig, $notes0.Count)

    # 1. Walk down to the bottom, then up to the top, one step at a time, waiting for each change.
    $down = @($orig); $lat = @()
    for ($i = 0; $i -lt 8; $i++) { $r = Step-CopilotOnce $s -1; if (-not $r.Level) { break }; $down += $r.Level; $lat += $r.Ms }
    Say $s ("down: {0} (ms: {1}); at the bottom one more press changed nothing" -f ($down -join ' > '), ($lat -join ', '))
    $up = @($down[$down.Count - 1]); $lat2 = @()
    for ($i = 0; $i -lt 10; $i++) { $r = Step-CopilotOnce $s 1; if (-not $r.Level) { break }; $up += $r.Level; $lat2 += $r.Ms }
    Say $s ("up: {0} (ms: {1}); at the top one more press changed nothing" -f ($up -join ' > '), ($lat2 -join ', '))
    $levels = $up
    $notes1 = Count-EffortNotes
    Say $s ("effort notes now: {0} (last {1})" -f $notes1.Count, $notes1.Last)

    # 2. Fixed intervals without waiting: three presses down from the top, then read.
    $fixed = @()
    foreach ($gap in $CopilotIntervalsMs) {
        [void](Move-CopilotTo $s $levels[$levels.Count - 1] $levels)
        $start = Read-CopilotEffort; $n0 = (Count-EffortNotes).Count
        if ([McAct]::GetForegroundWindow() -ne $Copilot.Hwnd) { [void](Front-Copilot $s) }
        [void][McAct]::WaitModifiersUp(2000)
        for ($k = 0; $k -lt 3; $k++) { [void][McAct]::Chord(@([uint16]0x11, [uint16]0x10), [uint16]0x38); Start-Sleep -Milliseconds $gap }
        $shown1 = Read-CopilotEffort
        Start-Sleep -Milliseconds $WaitChangeMs
        $shown2 = Read-CopilotEffort; $n1 = Count-EffortNotes
        $expectIdx = [math]::Max(0, [array]::IndexOf($levels, $start) - 3)
        $line = ("gap {0} ms: {1} -> expected {2}; shown right after {3}, after {4} ms {5}; notes +{6} (last {7})" -f $gap, $start, $levels[$expectIdx], $shown1, $WaitChangeMs, $shown2, ($n1.Count - $n0), $n1.Last)
        Say $s $line; $fixed += ("{0}ms: {1}" -f $gap, $(if ($shown2 -eq $levels[$expectIdx]) { 'ok' } else { "got $shown2" }))
    }
    # 3. Put the original level back.
    $back = Move-CopilotTo $s $orig $levels
    Say $s ("restored to {0}: {1}" -f $orig, $back)

    # 4. The menu of the model button (Ctrl+Shift+E): can effort be chosen directly?
    $baseline = @(Get-MenuItems $CopilotEl $Copilot.Pid).Count
    $how = Invoke-El (Get-CopilotParts).Model
    $items = @(Wait-MenuItems $CopilotEl $Copilot.Pid $baseline 2000)
    if ($items.Count -eq 0) {
        $opts = @(Find-ByType $CopilotEl $CT::ListItem) + @(Find-ByType $CopilotEl $CT::RadioButton)
        Say $s ("model button opened with {0}; no menu items; list items/radio buttons visible: {1}" -f $how, $opts.Count)
        foreach ($o in ($opts | Select-Object -First 30)) { Say $s ('  option: ' + (Describe $o)) }
    } else { Show-Items $s $items }
    $closed = Close-Menu $s $CopilotEl $Copilot.Pid $baseline (Get-CopilotParts).Model $Copilot.Hwnd
    Result $s ($(if ($back) { 'ok' } else { 'warn' })) ("levels: {0}; waited step ms: {1}; fixed gaps: {2}; restored={3}; menu items={4} closed={5}" -f ($levels -join ' > '), (($lat + $lat2) -join ','), ($fixed -join ', '), $back, $items.Count, $closed)
}

function Step-CopilotTyping {
    $s = 'copilot-typing'
    if (-not $AllowTyping) { Result $s 'skip' 'needs -AllowTyping'; return }
    if (-not (Ensure-Copilot $s)) { return }
    if (-not (Front-Copilot $s)) { Result $s 'ng' 'could not focus the Copilot input box'; return }
    $p = Get-CopilotParts
    if (-not $p.Send) { Result $s 'ng' 'send button not found'; return }
    if (Get-Prop $p.Send 'IsEnabled') { Result $s 'skip' 'the input box is not empty'; return }
    $fh = [McAct]::FocusWindowOf($Copilot.Hwnd)
    $inBoxEl = $p.Input; $sendEl = $p.Send
    $sum = Test-ImeTyping $s 'Copilot' $fh { Say 'copilot-typing' ("  send button enabled after typing: {0}" -f (Get-Prop $sendEl 'IsEnabled')); Read-AppInput $inBoxEl } { Clear-AppInput $inBoxEl $Copilot.Hwnd } ([IntPtr]::Zero)
    # An effort key while the box has text: the text must stay the same.
    $keep = ''
    if ($AllowEffortChange) {
        [void][McAct]::TypeUnicode('draft text'); Start-Sleep -Milliseconds 400
        $lv0 = Read-CopilotEffort
        $r = Step-CopilotOnce $s -1
        if (-not $r.Level) { $r = Step-CopilotOnce $s 1; $dir = -1 } else { $dir = 1 }
        $text = Read-AppInput $inBoxEl
        $keep = ("draft kept={0} (effort {1} -> {2})" -f ($text -eq 'draft text'), $lv0, $r.Level)
        Say $s $keep
        if ($r.Level) { [void](Step-CopilotOnce $s $dir) }
        Clear-AppInput $inBoxEl $Copilot.Hwnd
        Say $s ("effort back to {0}: {1}" -f $lv0, ((Read-CopilotEffort) -eq $lv0))
    }
    $empty = -not (Get-Prop (Get-CopilotParts).Send 'IsEnabled')
    Result $s ($(if ($empty) { 'ok' } else { 'warn' })) ("$sum; $keep; empty again=$empty")
}

# ---------------------------------------------------------------- run

Say 'start' ("ui-actions {0}; Windows {1}; PowerShell {2}; steps: {3}; allow effort={4} dictation={5} typing={6}" -f `
    $ScriptVersion, [Environment]::OSVersion.Version, $PSVersionTable.PSVersion, ($Steps -join ','), [bool]$AllowEffortChange, [bool]$AllowDictation, [bool]$AllowTyping)
Say 'start' ("keyboard layout: {0}" -f [System.Windows.Forms.InputLanguage]::CurrentInputLanguage.Culture.Name)

$map = [ordered]@{
    'claude-find' = { Step-ClaudeFind }; 'claude-focus' = { Step-ClaudeFocus }; 'claude-menu' = { Step-ClaudeMenu }
    'claude-keys' = { Step-ClaudeKeys }; 'claude-effort' = { Step-ClaudeEffort }; 'claude-dictation' = { Step-ClaudeDictation }
    'ime-form' = { Step-ImeForm }; 'ime-claude' = { Step-ImeClaude }; 'copilot-effort' = { Step-CopilotEffort }; 'copilot-typing' = { Step-CopilotTyping }
}
try {
    foreach ($name in $map.Keys) {
        if ($Steps -notcontains $name) { continue }
        try { & $map[$name] } catch {
            Result $name 'error' ($_.Exception.Message + ' at line ' + $_.InvocationInfo.ScriptLineNumber)
            if ($ClaudeEl) { try { [void](Close-Menu $name $ClaudeEl $Claude.Pid 0 (Get-ClaudeParts).Model $Claude.Hwnd) } catch { } }
        }
        [void][McAct]::WaitModifiersUp(2000)
    }
} finally {
    try { Restore-CopilotWindow 'end' } catch { Say 'end' ('could not put the Copilot window back: ' + $_.Exception.Message) }
    if ([McAct]::IsWindow($Original)) { Say 'end' ('front window put back: ' + [McAct]::ForceForeground($Original)) }
    Say 'end' 'summary:'
    foreach ($r in $Results) { $Log.Add(('  {0,-17} {1,-7} {2}' -f $r.Step, $r.Outcome, $r.Detail)); Write-Host ('  {0,-17} {1,-7} {2}' -f $r.Step, $r.Outcome, $r.Detail) }
    Set-Content -LiteralPath $LogPath -Value $Log -Encoding UTF8
    Write-Host "log: $(Hide-UserPath $LogPath)"
}
