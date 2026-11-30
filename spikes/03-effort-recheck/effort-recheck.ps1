<#
.SYNOPSIS
    Re-check, on the owner's PC, the Claude Desktop actions that failed in the pad test of 2026-11-30.

.DESCRIPTION
    Spike for macropad-companion issue #69 (knob C and the focus key did not work with v0.8.1).
    The app logged these failures:
      - focusInput failed in about 15 ms every time (the input box was not found).
      - effort: the first change failed at once; later changes "succeeded" without seeing the new level,
        and every change after that threw InvalidOperationException until the owner closed the menu.

    Steps (choose with -Steps; the default runs tree, focus and menu):
      tree    Bring Claude to the front. Count the parts, and list the input boxes and the model buttons.
      focus   Find the input box as the app does (class exactly "ProseMirror") and by a class word,
              then move the focus to it.
      menu    Change the effort one step with UI Automation, the way the app will do it after the fix:
              open the model menu, open the effort submenu, choose the level with Invoke, and then
              close nothing. Watch for 3 s whether the level changes and the menu closes by itself.
              Then put the level back the same way.
      keys    Only with -AllowKeys. Change the effort one step with keys (Ctrl+Shift+E, arrows, Enter),
              and put it back. Enter is sent only when the focus is on an effort item of the open menu.

    Safety rules:
      - It never types text and never sends Esc. It sends Enter only inside the open effort menu.
      - It puts back the effort level and the window that was in front.

    Privacy: the log can contain model names and menu labels. It does not contain conversation text.
    The log stays in -OutDir.

    Windows PowerShell 5.1 reads a file without a BOM in the local code page, so this file is ASCII only.
    Japanese text is written as hex code points and built at run time (function C).

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File .\effort-recheck.ps1 -Steps tree,focus,menu,keys -AllowKeys
#>
[CmdletBinding()]
param(
    [string[]]$Steps = @('tree', 'focus', 'menu'),
    [string]$OutDir = (Join-Path ([Environment]::GetFolderPath('UserProfile')) 'Downloads\macropad-diag'),
    [switch]$AllowKeys
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'
$ScriptVersion = '0.1.0'

# Text from UTF-16 code points written in hex, such as C '30e2 30c7 30eb'.
function C([string]$hex) { return -join (@($hex -split '\s+' | Where-Object { $_ }) | ForEach-Object { [char][Convert]::ToInt32($_, 16) }) }
$Steps = @($Steps | ForEach-Object { $_ -split ',' } | ForEach-Object { $_.Trim() } | Where-Object { $_ })

$ModelPrefix = C '30e2 30c7 30eb'            # "model"; the button is "<model>: <name> <level>"
$EffortWord  = C '30a8 30d5 30a9 30fc 30c8' # "effort"
$StopWord    = C '505c 6b62'                  # "stop"
# Levels in menu order, low to max, as Claude Desktop shows them in Japanese.
$LevelNames  = @((C '4f4e'), (C '4e2d'), (C '9ad8'), (C '8d85 9ad8'), (C '6700 5927'))
$LevelIds    = @('low', 'medium', 'high', 'xhigh', 'max')

Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes

$AE       = [System.Windows.Automation.AutomationElement]
$CT       = [System.Windows.Automation.ControlType]
$Scope    = [System.Windows.Automation.TreeScope]
$TrueCond = [System.Windows.Automation.Condition]::TrueCondition

Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

public static class McRe {
    [StructLayout(LayoutKind.Sequential)] struct KEYBDINPUT { public ushort wVk; public ushort wScan; public uint dwFlags; public uint time; public IntPtr dwExtraInfo; }
    [StructLayout(LayoutKind.Sequential)] struct MOUSEINPUT { public int dx; public int dy; public uint mouseData; public uint dwFlags; public uint time; public IntPtr dwExtraInfo; }
    [StructLayout(LayoutKind.Explicit)] struct InputUnion { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; }
    [StructLayout(LayoutKind.Sequential)] struct INPUT { public uint type; public InputUnion u; }

    [DllImport("user32.dll", SetLastError = true)] static extern uint SendInput(uint n, INPUT[] inputs, int size);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern bool BringWindowToTop(IntPtr h);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] static extern bool AttachThreadInput(uint a, uint b, bool attach);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);

    const uint KEYUP = 0x2, EXTENDED = 0x1;
    static INPUT Key(ushort vk, uint flags) { INPUT i = new INPUT(); i.type = 1; i.u.ki.wVk = vk; i.u.ki.dwFlags = flags; return i; }
    static bool IsExtended(ushort vk) { return vk == 0x2E || vk == 0x2D || (vk >= 0x21 && vk <= 0x28); }

    public static uint Chord(ushort[] mods, ushort vk) {
        List<INPUT> l = new List<INPUT>();
        foreach (ushort m in mods) l.Add(Key(m, 0));
        uint ext = IsExtended(vk) ? EXTENDED : 0;
        l.Add(Key(vk, ext)); l.Add(Key(vk, ext | KEYUP));
        for (int k = mods.Length - 1; k >= 0; k--) l.Add(Key(mods[k], KEYUP));
        return SendInput((uint)l.Count, l.ToArray(), Marshal.SizeOf(typeof(INPUT)));
    }
    public static bool WaitModifiersUp(int timeoutMs) {
        int[] vks = { 0x10, 0x11, 0x12, 0x5B, 0x5C };
        int waited = 0;
        while (true) {
            bool down = false;
            foreach (int vk in vks) if ((GetAsyncKeyState(vk) & 0x8000) != 0) down = true;
            if (!down) return true;
            if (waited >= timeoutMs) return false;
            Thread.Sleep(20); waited += 20;
        }
    }
    static uint ThreadOf(IntPtr h) { uint pid; return GetWindowThreadProcessId(h, out pid); }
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
        return GetForegroundWindow() == h ? "AttachThreadInput" : "failed";
    }
}
'@

# ---------------------------------------------------------------- logging

New-Item -ItemType Directory -Force -Path $OutDir | Out-Null
$LogPath = Join-Path $OutDir ("effort-recheck-{0}.log" -f (Get-Date -Format 'yyyyMMdd-HHmmss'))
$Clock   = [System.Diagnostics.Stopwatch]::StartNew()
$Log     = New-Object System.Collections.Generic.List[string]

function Hide-UserPath([string]$Text) {
    if ([string]::IsNullOrEmpty($Text)) { return $Text }
    if ($env:USERPROFILE) { $Text = $Text -ireplace [regex]::Escape($env:USERPROFILE), '%USERPROFILE%' }
    if ($env:USERNAME -and $env:USERNAME.Length -ge 4) { $Text = $Text -ireplace [regex]::Escape($env:USERNAME), '<user>' }
    return $Text
}
function Short([string]$t, [int]$max = 80) {
    if ([string]::IsNullOrEmpty($t)) { return '' }
    $t = ($t -replace '[\r\n\t]+', ' ').Trim()
    if ($t.Length -gt $max) { $t = $t.Substring(0, $max) + '...' }
    return $t
}
function Say([string]$step, [string]$msg) {
    $line = ('{0,7:N0} ms  [{1}] {2}' -f $Clock.ElapsedMilliseconds, $step, (Hide-UserPath $msg))
    $Log.Add($line); Write-Host $line
    [System.IO.File]::AppendAllText($LogPath, $line + [Environment]::NewLine, [System.Text.Encoding]::UTF8)
}
function Result([string]$step, [string]$outcome, [string]$detail) { Say $step ("RESULT {0}: {1}" -f $outcome, $detail) }

# ---------------------------------------------------------------- UI Automation helpers

function Get-Prop($el, [string]$name) { try { return $el.Current.$name } catch { return $null } }
function Get-Pattern($el, $pattern) {
    $p = $null
    try { if ($el.TryGetCurrentPattern($pattern, [ref]$p)) { return $p } } catch { }
    return $null
}
function Find-ByType($root, $type) {
    $cond = New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty, $type)
    try { return @($root.FindAll($Scope::Descendants, $cond)) } catch { return @() }
}
function Expand-State($el) {
    $e = Get-Pattern $el ([System.Windows.Automation.ExpandCollapsePattern]::Pattern)
    if (-not $e) { return 'none' }
    try { return [string]$e.Current.ExpandCollapseState } catch { return 'gone' }
}
function States($el) {
    $s = @()
    $t = Get-Pattern $el ([System.Windows.Automation.TogglePattern]::Pattern); if ($t) { try { $s += ('toggle=' + $t.Current.ToggleState) } catch { } }
    $x = Get-Pattern $el ([System.Windows.Automation.SelectionItemPattern]::Pattern); if ($x) { try { $s += ('selected=' + $x.Current.IsSelected) } catch { } }
    $ex = Expand-State $el; if ($ex -ne 'none') { $s += ('expand=' + $ex) }
    if (Get-Pattern $el ([System.Windows.Automation.InvokePattern]::Pattern)) { $s += 'invoke' }
    if (-not (Get-Prop $el 'IsEnabled')) { $s += 'disabled' }
    if (Get-Prop $el 'IsOffscreen') { $s += 'offscreen' }
    if (Get-Prop $el 'HasKeyboardFocus') { $s += 'focused' }
    $r = Get-Prop $el 'BoundingRectangle'; if ($r -and -not $r.IsEmpty) { $s += ('x=' + [int]$r.Left) }
    return ($s -join ' ')
}
function Describe($el) {
    $type = Get-Prop $el 'ControlType'; $tn = if ($type) { $type.ProgrammaticName -replace '^ControlType\.', '' } else { '?' }
    return ('{0} "{1}" class="{2}" {3}' -f $tn, (Short (Get-Prop $el 'Name') 60), (Short (Get-Prop $el 'ClassName') 50), (States $el))
}
function Level-Of-Button([string]$name) {
    if ([string]::IsNullOrEmpty($name)) { return -1 }
    $head = ($name -split ',')[0].Trim()
    # Longest name first, so that "very high" is not read as "high".
    foreach ($i in @(3, 4, 0, 1, 2)) { if ($head -eq $LevelNames[$i] -or $head.EndsWith(' ' + $LevelNames[$i])) { return $i } }
    return -1
}
function Level-Of-Item([string]$name) {
    if ([string]::IsNullOrEmpty($name)) { return -1 }
    foreach ($i in @(3, 4, 0, 1, 2)) { if ($name -eq $LevelNames[$i] -or $name.StartsWith($LevelNames[$i] + ' ')) { return $i } }
    return -1
}
function Get-ModelButtons { return @(Find-ByType $script:Win $CT::Button | Where-Object { (Get-Prop $_ 'Name') -like ($ModelPrefix + '*') }) }
function Get-ModelButton {
    $all = @(Get-ModelButtons)
    $withLevel = @($all | Where-Object { (Level-Of-Button (Get-Prop $_ 'Name')) -ge 0 })
    $pool = if ($withLevel.Count -gt 0) { $withLevel } else { $all }
    return ($pool | Sort-Object { $r = Get-Prop $_ 'BoundingRectangle'; if ($r) { $r.Left } else { 0 } } | Select-Object -Last 1)
}
function Get-EffortSub { return @(Find-ByType $script:Win $CT::MenuItem | Where-Object { (Get-Prop $_ 'Name') -like ($EffortWord + '*') }) | Select-Object -First 1 }
function Get-EffortItems { return @(Find-ByType $script:Win $CT::RadioButton | Where-Object { (Level-Of-Item (Get-Prop $_ 'Name')) -ge 0 }) }
function Menu-Snapshot {
    $b = Get-ModelButton
    $name = if ($b) { Get-Prop $b 'Name' } else { '' }
    $lvl = Level-Of-Button $name
    $lvlText = if ($lvl -ge 0) { $LevelIds[$lvl] } else { '?' }
    $menuItems = @(Find-ByType $script:Win $CT::MenuItem).Count
    $radios = @(Get-EffortItems).Count
    $exp = if ($b) { Expand-State $b } else { 'no-button' }
    return [pscustomobject]@{
        Level = $lvlText; MenuItems = $menuItems; EffortItems = $radios
        Text = ('level={0} button={1} menuItems={2} effortItems={3}' -f $lvlText, $exp, $menuItems, $radios)
    }
}
function Watch([string]$step, [int]$ms, [scriptblock]$done) {
    $sw = [System.Diagnostics.Stopwatch]::StartNew(); $lastText = ''; $snap = $null
    while ($sw.ElapsedMilliseconds -lt $ms) {
        $snap = Menu-Snapshot
        if ($snap.Text -ne $lastText) { Say $step ('  +{0} ms: {1}' -f $sw.ElapsedMilliseconds, $snap.Text); $lastText = $snap.Text }
        if ($done -and (& $done $snap)) { return $snap }
        Start-Sleep -Milliseconds 100
    }
    return $snap
}
function Wait-For([int]$ms, [scriptblock]$find) {
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    while ($sw.ElapsedMilliseconds -lt $ms) {
        $r = & $find
        if ($r) { return @($r, $sw.ElapsedMilliseconds) }
        Start-Sleep -Milliseconds 50
    }
    return @($null, $sw.ElapsedMilliseconds)
}
function Try-Do([string]$step, [string]$what, [scriptblock]$action) {
    try { & $action; Say $step ("{0}: ok" -f $what); return $true }
    catch {
        $ex = $_.Exception; while ($ex.InnerException) { $ex = $ex.InnerException }
        Say $step ("{0}: {1}: {2}" -f $what, $ex.GetType().FullName, (Short $ex.Message 120)); return $false
    }
}

# ---------------------------------------------------------------- the Claude window

function Find-ClaudeWindow {
    foreach ($p in @(Get-Process -Name claude -ErrorAction SilentlyContinue)) {
        if ($p.MainWindowHandle -ne [IntPtr]::Zero) { return $p.MainWindowHandle }
    }
    return [IntPtr]::Zero
}

$script:Hwnd = Find-ClaudeWindow
if ($script:Hwnd -eq [IntPtr]::Zero) { Result 'start' 'ng' 'Claude Desktop is not running or has no window'; exit 1 }
$script:Win = $AE::FromHandle($script:Hwnd)
$Original = [McRe]::GetForegroundWindow()
Say 'start' ("effort-recheck {0}; PowerShell {1}; steps: {2}; log: {3}" -f $ScriptVersion, $PSVersionTable.PSVersion, ($Steps -join ','), $LogPath)

function Front([string]$step) {
    $how = [McRe]::ForceForeground($script:Hwnd)
    Say $step ("Claude to the front: {0}" -f $how)
    return ($how -ne 'failed')
}

# ---------------------------------------------------------------- steps

function Step-Tree {
    $s = 'tree'
    [void](Front $s)
    foreach ($wait in @(0, 500, 1500)) {
        Start-Sleep -Milliseconds $wait
        $sw = [System.Diagnostics.Stopwatch]::StartNew()
        $n = @($script:Win.FindAll($Scope::Descendants, $TrueCond)).Count
        Say $s ("parts in the window: {0} (read in {1} ms, after waiting {2} ms)" -f $n, $sw.ElapsedMilliseconds, $wait)
    }
    foreach ($e in @(Find-ByType $script:Win $CT::Edit)) { Say $s ('input: ' + (Describe $e)) }
    foreach ($b in @(Get-ModelButtons)) { Say $s ('model button: ' + (Describe $b)) }
    $stop = @(Find-ByType $script:Win $CT::Button | Where-Object { (Get-Prop $_ 'Name') -like ($StopWord + '*') -or (Get-Prop $_ 'Name') -like 'Stop*' })
    Say $s ("stop buttons shown: {0}" -f $stop.Count)
    Say $s ('menu now: ' + (Menu-Snapshot).Text)
    Result $s 'ok' 'listed'
}

function Step-Focus {
    $s = 'focus'
    [void](Front $s)
    $exact = New-Object System.Windows.Automation.AndCondition(
        (New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty, $CT::Edit)),
        (New-Object System.Windows.Automation.PropertyCondition($AE::ClassNameProperty, 'ProseMirror')))
    $byExact = @($script:Win.FindAll($Scope::Descendants, $exact))
    $byWord = @(Find-ByType $script:Win $CT::Edit | Where-Object { @(([string](Get-Prop $_ 'ClassName')) -split '\s+') -contains 'ProseMirror' })
    Say $s ("input boxes found with class exactly ProseMirror (as v0.8.1 does): {0}; with the word ProseMirror in the class: {1}" -f $byExact.Count, $byWord.Count)
    if ($byWord.Count -eq 0) { Result $s 'ng' 'no input box with the word ProseMirror in its class'; return }
    $box = $byWord | Where-Object { Get-Prop $_ 'HasKeyboardFocus' } | Select-Object -First 1
    if (-not $box) { $box = $byWord | Where-Object { -not (Get-Prop $_ 'IsOffscreen') } | Sort-Object { (Get-Prop $_ 'BoundingRectangle').Left } | Select-Object -Last 1 }
    if (-not $box) { $box = $byWord[0] }
    Say $s ('chosen: ' + (Describe $box))
    [void](Try-Do $s 'SetFocus' { $box.SetFocus() })
    Start-Sleep -Milliseconds 300
    $has = Get-Prop $box 'HasKeyboardFocus'
    if ($has) { Result $s 'ok' 'the input box has the keyboard focus' } else { Result $s 'ng' 'SetFocus gave no error, but the input box does not have the focus' }
}

# Change the level with UI Automation, as the fixed app will. Returns the level index read afterwards, or -1.
function Set-ByMenu([string]$s, [int]$target) {
    $b = Get-ModelButton
    if (-not $b) { Say $s 'model button not found'; return -1 }
    Say $s ('model button: ' + (Describe $b))
    $before = Menu-Snapshot
    $base = $before.MenuItems
    Say $s ('before: ' + $before.Text)
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    if ((Expand-State $b) -ne 'Expanded') {
        [void](Try-Do $s 'open the model menu (Expand)' { (Get-Pattern $b ([System.Windows.Automation.ExpandCollapsePattern]::Pattern)).Expand() })
    } else { Say $s 'the model menu is already open' }
    $r = Wait-For 1500 { Get-EffortSub }
    $sub = $r[0]
    if (-not $sub) {
        Say $s ("no effort item in {0} ms; menu items: {1}" -f $r[1], ((@(Find-ByType $script:Win $CT::MenuItem) | ForEach-Object { Short (Get-Prop $_ 'Name') 30 }) -join ' | '))
        return -1
    }
    Say $s ("effort item after {0} ms: {1}" -f $r[1], (Describe $sub))
    if ((Expand-State $sub) -ne 'Expanded') {
        [void](Try-Do $s 'open the effort submenu (Expand)' { (Get-Pattern $sub ([System.Windows.Automation.ExpandCollapsePattern]::Pattern)).Expand() })
    }
    $r = Wait-For 1500 { $i = @(Get-EffortItems); if ($i.Count -ge 2) { $i } }
    $items = @($r[0])
    if ($items.Count -lt 2) { Say $s ("no effort levels in {0} ms" -f $r[1]); return -1 }
    Say $s ("effort levels after {0} ms:" -f $r[1])
    foreach ($i in $items) { Say $s ('  ' + (Describe $i)) }
    $item = $items | Where-Object { (Level-Of-Item (Get-Prop $_ 'Name')) -eq $target } | Select-Object -First 1
    if (-not $item) { Say $s ("level {0} is not in the menu" -f $LevelIds[$target]); return -1 }
    $how = 'none'
    if (Get-Pattern $item ([System.Windows.Automation.InvokePattern]::Pattern)) {
        if (Try-Do $s ("choose {0} (Invoke)" -f $LevelIds[$target]) { (Get-Pattern $item ([System.Windows.Automation.InvokePattern]::Pattern)).Invoke() }) { $how = 'Invoke' }
    } elseif (Get-Pattern $item ([System.Windows.Automation.SelectionItemPattern]::Pattern)) {
        if (Try-Do $s ("choose {0} (Select)" -f $LevelIds[$target]) { (Get-Pattern $item ([System.Windows.Automation.SelectionItemPattern]::Pattern)).Select() }) { $how = 'Select' }
    }
    Say $s ("chosen with {0} at {1} ms from the start; watching without closing anything:" -f $how, $sw.ElapsedMilliseconds)
    $want = $LevelIds[$target]
    $last = Watch $s 3000 { param($snap) $snap.Level -eq $want -and $snap.EffortItems -eq 0 -and $snap.MenuItems -le $base }
    if ($last.EffortItems -gt 0 -or $last.MenuItems -gt $base) {
        Say $s 'the menu is still open after 3 s; closing it with the model button (Collapse)'
        $b2 = Get-ModelButton
        if ($b2 -and (Expand-State $b2) -eq 'Expanded') { [void](Try-Do $s 'Collapse' { (Get-Pattern $b2 ([System.Windows.Automation.ExpandCollapsePattern]::Pattern)).Collapse() }) }
        $last = Watch $s 1500 { param($snap) $snap.EffortItems -eq 0 -and $snap.MenuItems -le $base }
    }
    $b3 = Get-ModelButton
    return (Level-Of-Button $(if ($b3) { Get-Prop $b3 'Name' } else { '' }))
}

function Step-Menu {
    $s = 'menu'
    if (-not (Front $s)) { Result $s 'ng' 'could not bring Claude to the front'; return }
    $b = Get-ModelButton
    $orig = Level-Of-Button $(if ($b) { Get-Prop $b 'Name' } else { '' })
    if ($orig -lt 0) { Result $s 'ng' ('the level is not readable from the model button: ' + $(if ($b) { Describe $b } else { 'no button' })); return }
    $target = if ($orig -gt 0) { $orig - 1 } else { $orig + 1 }
    Say $s ("level now: {0}; changing to {1}" -f $LevelIds[$orig], $LevelIds[$target])
    $got = Set-ByMenu $s $target
    $changed = ($got -eq $target)
    Say $s ("after the change: {0}" -f $(if ($got -ge 0) { $LevelIds[$got] } else { '?' }))
    Start-Sleep -Milliseconds 500
    Say $s ("putting back {0}" -f $LevelIds[$orig])
    $back = Set-ByMenu $s $orig
    $restored = ($back -eq $orig)
    Result $s $(if ($changed -and $restored) { 'ok' } else { 'ng' }) ("changed={0} restored={1} (menu: {2})" -f $changed, $restored, (Menu-Snapshot).Text)
}

# Change the level with keys. Returns the level index read afterwards, or -1.
function Set-ByKeys([string]$s, [int]$target) {
    if (-not (Front $s)) { return -1 }
    if (-not [McRe]::WaitModifiersUp(2000)) { Say $s 'a modifier key is held; no keys sent'; return -1 }
    $before = Menu-Snapshot
    $base = $before.MenuItems
    Say $s ('before: ' + $before.Text)
    [void][McRe]::Chord(@([uint16]0x11, [uint16]0x10), [uint16]0x45) # Ctrl+Shift+E
    $r = Wait-For 1500 { Get-EffortSub }
    if (-not $r[0]) { Say $s ("Ctrl+Shift+E: no effort item in {0} ms" -f $r[1]); return -1 }
    Say $s ("Ctrl+Shift+E: menu open after {0} ms" -f $r[1])
    for ($k = 0; $k -lt 3; $k++) {
        $f = $AE::FocusedElement
        Say $s ('  focus: ' + (Describe $f))
        if ((Get-Prop $f 'Name') -like ($EffortWord + '*')) { break }
        [void][McRe]::Chord(@(), [uint16]0x28); Start-Sleep -Milliseconds 150 # Down
    }
    $fe = $AE::FocusedElement
    if ((Get-Prop $fe 'Name') -notlike ($EffortWord + '*')) { Say $s 'the effort item did not get the focus; stopping'; return -1 }
    [void][McRe]::Chord(@(), [uint16]0x27) # Right
    $r = Wait-For 1500 { $i = @(Get-EffortItems); if ($i.Count -ge 2) { $i } }
    if (-not $r[0]) { Say $s 'Right: the effort levels did not appear'; return -1 }
    Start-Sleep -Milliseconds 150
    for ($k = 0; $k -lt 6; $k++) {
        $f = $AE::FocusedElement
        $at = Level-Of-Item (Get-Prop $f 'Name')
        Say $s ('  focus: ' + (Describe $f))
        if ($at -lt 0) { Say $s 'the focus is not on an effort level; stopping'; return -1 }
        if ($at -eq $target) {
            [void][McRe]::Chord(@(), [uint16]0x0D) # Enter, on an effort level of the open menu
            Say $s 'Enter sent; watching:'
            $want = $LevelIds[$target]
            [void](Watch $s 3000 { param($snap) $snap.Level -eq $want -and $snap.EffortItems -eq 0 -and $snap.MenuItems -le $base })
            $b = Get-ModelButton
            return (Level-Of-Button $(if ($b) { Get-Prop $b 'Name' } else { '' }))
        }
        [void][McRe]::Chord(@(), [uint16]$(if ($at -lt $target) { 0x28 } else { 0x26 })); Start-Sleep -Milliseconds 120
    }
    Say $s 'could not reach the level with the arrows'
    return -1
}

function Step-Keys {
    $s = 'keys'
    if (-not $AllowKeys) { Result $s 'skip' 'needs -AllowKeys'; return }
    if (-not (Front $s)) { Result $s 'ng' 'could not bring Claude to the front'; return }
    if ((Menu-Snapshot).EffortItems -gt 0) { Result $s 'skip' 'a menu is open; not sending keys'; return }
    $b = Get-ModelButton
    $orig = Level-Of-Button $(if ($b) { Get-Prop $b 'Name' } else { '' })
    if ($orig -lt 0) { Result $s 'ng' 'the level is not readable from the model button'; return }
    $target = if ($orig -gt 0) { $orig - 1 } else { $orig + 1 }
    Say $s ("level now: {0}; changing to {1} with keys" -f $LevelIds[$orig], $LevelIds[$target])
    $got = Set-ByKeys $s $target
    $changed = ($got -eq $target)
    Start-Sleep -Milliseconds 500
    $back = Set-ByKeys $s $orig
    if ($back -ne $orig) { Say $s 'keys did not put the level back; using the menu'; $back = Set-ByMenu $s $orig }
    Result $s $(if ($changed -and $back -eq $orig) { 'ok' } else { 'ng' }) ("changed={0} restored={1}" -f $changed, ($back -eq $orig))
}

try {
    foreach ($step in $Steps) {
        switch ($step) {
            'tree'  { Step-Tree }
            'focus' { Step-Focus }
            'menu'  { Step-Menu }
            'keys'  { Step-Keys }
            default { Say 'start' "unknown step: $step" }
        }
    }
} finally {
    if ($Original -ne [IntPtr]::Zero -and $Original -ne $script:Hwnd) { [void][McRe]::ForceForeground($Original) }
    Say 'end' ("done; log: {0}" -f $LogPath)
}
