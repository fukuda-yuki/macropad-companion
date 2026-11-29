<#
.SYNOPSIS
    Inspect Claude Desktop and the GitHub Copilot app from outside, and read a few PC facts.

.DESCRIPTION
    Research tool for macropad-companion issues #3 and #4 (and the PC facts of #14).

    It writes: window facts and the UI Automation tree of each app window, the URL handlers
    that are registered (claude://, ghapp:// and others), file names in the apps' settings
    folders, the PowerShell execution policy, the Smart App Control state, and a short
    summary of Claude Code managed settings if the PC has them.

    Read-only. It does not click, type, move the focus, start or stop apps, or change any
    setting. It never reads the text inside an input box, and it never reads file contents
    except the Claude Code managed settings (key names and a few hook-related values only).

    Privacy. The output can contain text that is on screen: conversation text, session
    titles, file names. Paths under the user profile are shortened to %USERPROFILE% and
    similar, and the user name is replaced with <user>. Other text is kept, so the output
    stays in a local folder (default: %TEMP%\macropad-companion-check). Do not paste it
    into the public repository or an issue as is. Summarize it with placeholders such as
    <session title>.

    Requirements: Windows 10 or 11, Windows PowerShell 5.1, no admin rights, no modules.
    If a group policy blocks scripts, the script does not run. Do not work around the
    policy. Report it instead.

.EXAMPLE
    powershell -NoProfile -File .\inspect-apps.ps1

.EXAMPLE
    powershell -NoProfile -File .\inspect-apps.ps1 -ProcessPattern '(?i)copilot' -SkipTree
#>
[CmdletBinding()]
param(
    [string]$OutDir = (Join-Path $env:TEMP 'macropad-companion-check'),
    # Regex matched against process names. Claude Desktop runs as "claude" and the GitHub
    # Copilot app as "github". A looser pattern such as 'copilot' also matches Microsoft Copilot.
    [string]$ProcessPattern = '(?i)^(claude|github)$',
    [int]$MaxDepth = 80,
    [int]$MaxNodes = 30000,
    [int]$MaxInventory = 8000,
    [int]$MaxSecondsPerWindow = 180,
    [int]$NameMaxLength = 100,
    # Chromium-based apps build their accessibility tree after the first UI Automation request.
    [int]$WarmupMilliseconds = 2000,
    # Extra window handles (decimal) to inspect, for windows that the automatic search misses.
    [long[]]$ExtraHandles = @(),
    # An inventory with fewer elements than this is retried once, because Chromium builds its tree late.
    [int]$MinInventory = 20,
    [switch]$SkipTree,
    [switch]$SkipSettingsFolders
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'
$ScriptVersion = '0.2.0'

Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes

$AE        = [System.Windows.Automation.AutomationElement]
$CT        = [System.Windows.Automation.ControlType]
$Scope     = [System.Windows.Automation.TreeScope]
$TrueCond  = [System.Windows.Automation.Condition]::TrueCondition
$CtlWalker = [System.Windows.Automation.TreeWalker]::ControlViewWalker

# Win32 window enumeration (read-only). UI Automation lists only visible top-level windows, so a
# window closed to the tray (the GitHub Copilot app does this) is found through its child windows.
Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
public static class McWin32 {
    public delegate bool EnumProc(IntPtr hwnd, IntPtr lparam);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc proc, IntPtr lparam);
    [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr parent, EnumProc proc, IntPtr lparam);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr hwnd, StringBuilder name, int max);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr hwnd);
    public static string ClassOf(IntPtr hwnd) { var sb = new StringBuilder(256); GetClassName(hwnd, sb, 256); return sb.ToString(); }
    public static uint PidOf(IntPtr hwnd) { uint pid; GetWindowThreadProcessId(hwnd, out pid); return pid; }
    public static List<IntPtr> TopLevel() { var list = new List<IntPtr>(); EnumProc p = (h, l) => { list.Add(h); return true; }; EnumWindows(p, IntPtr.Zero); GC.KeepAlive(p); return list; }
    public static List<IntPtr> Children(IntPtr parent) { var list = new List<IntPtr>(); EnumProc p = (h, l) => { list.Add(h); return true; }; EnumChildWindows(parent, p, IntPtr.Zero); GC.KeepAlive(p); return list; }
}
'@

# Short names that look like UI labels: approval, stop, send, voice, effort, model, mode, state.
# The \uXXXX parts are Japanese UI words (allow, deny, stop, send, voice, reasoning, thinking,
# mode, model, approve, input).
$Interesting = '(?i)\b(allow|deny|always|once|approve|reject|stop|send|submit|dictat\w*|voice|mic\w*|effort|reason\w*|thinking|model|mode|plan|auto|manual|bypass|accept|interactive|autopilot|low|medium|high|xhigh|max|opus|sonnet|haiku|fable|gpt\S*|permission\w*|waiting|running|working|done|error)\b|\u8a31\u53ef|\u62d2\u5426|\u505c\u6b62|\u9001\u4fe1|\u97f3\u58f0|\u63a8\u8ad6|\u8003\u3048\u4e2d|\u30e2\u30fc\u30c9|\u30e2\u30c7\u30eb|\u627f\u8a8d|\u5165\u529b'

$InteractiveTypes = @(
    $CT::Edit, $CT::Document, $CT::Button, $CT::SplitButton, $CT::MenuItem, $CT::Menu,
    $CT::MenuBar, $CT::ComboBox, $CT::CheckBox, $CT::RadioButton, $CT::Tab, $CT::TabItem,
    $CT::List, $CT::ListItem, $CT::Tree, $CT::TreeItem, $CT::ToolBar, $CT::Slider,
    $CT::Spinner, $CT::Hyperlink
)

# Folders that hold caches, transcripts or history. Their names are listed, their contents are not.
$SkipDirs = '(?i)^(Cache|Code Cache|GPUCache|DawnCache|DawnGraphiteCache|DawnWebGPUCache|GrShaderCache|ShaderCache|IndexedDB|Local Storage|Session Storage|blob_storage|Service Worker|WebStorage|Crashpad|EBWebView|managed-settings|Network|Partitions|session-state|projects|history|file-history|shell-snapshots|todos|transcripts?)$'

New-Item -ItemType Directory -Force -Path $OutDir | Out-Null
$Problems = New-Object System.Collections.Generic.List[string]

function Write-Lines([string]$Name, $Lines) {
    Set-Content -LiteralPath (Join-Path $OutDir $Name) -Value $Lines -Encoding UTF8
}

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

function Format-Text([string]$Text, [int]$Max = $NameMaxLength) {
    if ([string]::IsNullOrEmpty($Text)) { return '' }
    $t = ($Text -replace '[\r\n\t]+', ' ').Trim()
    if ($t.Length -gt $Max) { $t = $t.Substring(0, $Max) + '...(' + $Text.Length + ' chars)' }
    return (Hide-UserPath $t)
}

function Get-OptionalProperty($Object, [string]$Name) {
    if ($null -eq $Object) { return $null }
    $p = $Object.PSObject.Properties[$Name]
    if ($null -eq $p) { return $null }
    return $p.Value
}

$ProcCache = @{}
function Get-ProcInfo([int]$ProcId) {
    if ($ProcCache.ContainsKey($ProcId)) { return $ProcCache[$ProcId] }
    $info = [ordered]@{ Name = '?'; Path = ''; FileVersion = ''; ProductVersion = ''; Description = ''; Company = ''; Packaged = $false }
    try {
        $p = Get-Process -Id $ProcId -ErrorAction Stop
        $info.Name = $p.ProcessName
        try {
            $exe = $p.Path
            if ($exe) {
                $info.Path = Hide-UserPath $exe
                $info.Packaged = ($exe -match '\\WindowsApps\\')
                $vi = [System.Diagnostics.FileVersionInfo]::GetVersionInfo($exe)
                $info.FileVersion = $vi.FileVersion
                $info.ProductVersion = $vi.ProductVersion
                $info.Description = $vi.FileDescription
                $info.Company = $vi.CompanyName
            }
        } catch { }
    } catch { }
    $ProcCache[$ProcId] = $info
    return $info
}

function Get-ShortType($Element) {
    return ($Element.Current.ControlType.ProgrammaticName -replace '^ControlType\.', '')
}

function Get-ElementLine($Element, [int]$Depth, [bool]$Full) {
    $c = $Element.Current
    $parts = New-Object System.Collections.Generic.List[string]
    $parts.Add((' ' * (2 * $Depth)) + ($c.ControlType.ProgrammaticName -replace '^ControlType\.', ''))
    $parts.Add('"' + (Format-Text $c.Name) + '"')
    if ($c.AutomationId)   { $parts.Add('id=' + (Format-Text $c.AutomationId 60)) }
    if ($c.ClassName)      { $parts.Add('class=' + (Format-Text $c.ClassName 60)) }
    if ($c.AcceleratorKey) { $parts.Add('accel="' + (Format-Text $c.AcceleratorKey 40) + '"') }
    if ($c.AccessKey)      { $parts.Add('access="' + (Format-Text $c.AccessKey 40) + '"') }
    $flags = New-Object System.Collections.Generic.List[string]
    if ($c.IsKeyboardFocusable) { $flags.Add('focusable') }
    if ($c.HasKeyboardFocus)    { $flags.Add('FOCUSED') }
    if (-not $c.IsEnabled)      { $flags.Add('disabled') }
    if ($c.IsOffscreen)         { $flags.Add('offscreen') }
    if ($flags.Count -gt 0) { $parts.Add('[' + ($flags -join ',') + ']') }
    if ($Full) {
        if ($c.FrameworkId) { $parts.Add('fw=' + $c.FrameworkId) }
        if ($c.HelpText)    { $parts.Add('help="' + (Format-Text $c.HelpText 60) + '"') }
        if ($c.ItemStatus)  { $parts.Add('status="' + (Format-Text $c.ItemStatus 40) + '"') }
        $patterns = @()
        try { $patterns = @($Element.GetSupportedPatterns() | ForEach-Object { $_.ProgrammaticName -replace 'PatternIdentifiers\.Pattern$', '' }) } catch { }
        if ($patterns.Count -gt 0) { $parts.Add('patterns=' + ($patterns -join ',')) }
    }
    return ($parts -join ' ')
}

# Path from the window down to the element: control type plus automation id or class name. No names.
function Get-AncestorPath($Element, $Window, [int]$MaxUp = 6) {
    $labels = New-Object System.Collections.Generic.List[string]
    $cur = $Element
    for ($i = 0; $i -lt $MaxUp; $i++) {
        try { $cur = $CtlWalker.GetParent($cur) } catch { break }
        if ($null -eq $cur) { break }
        if ([System.Windows.Automation.Automation]::Compare($cur, $Window)) { $labels.Add('Window'); break }
        try {
            $c = $cur.Current
            $label = ($c.ControlType.ProgrammaticName -replace '^ControlType\.', '')
            if ($c.AutomationId) { $label += '#' + (Format-Text $c.AutomationId 40) }
            elseif ($c.ClassName) { $label += '.' + (Format-Text $c.ClassName 40) }
            $labels.Add($label)
        } catch { $labels.Add('?') }
    }
    $labels.Reverse()
    return ($labels -join ' > ')
}

# Which patterns an input box offers. The value itself is never read.
function Get-EditDetails($Element) {
    $d = New-Object System.Collections.Generic.List[string]
    try {
        $vp = $Element.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern)
        $d.Add('value.readOnly=' + $vp.Current.IsReadOnly)
    } catch { $d.Add('value=none') }
    try {
        $null = $Element.GetCurrentPattern([System.Windows.Automation.TextPattern]::Pattern)
        $d.Add('textPattern=yes')
    } catch { $d.Add('textPattern=none') }
    return ($d -join ' ')
}

function New-TypeCondition($Types) {
    $conds = New-Object System.Collections.Generic.List[System.Windows.Automation.Condition]
    foreach ($t in $Types) { $conds.Add((New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty, $t))) }
    if ($conds.Count -eq 1) { return $conds[0] }
    return (New-Object System.Windows.Automation.OrCondition(, $conds.ToArray()))
}

function Export-Inventory($Window, [string]$FileName) {
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    $lines = New-Object System.Collections.Generic.List[string]
    $byType = @{}
    $edits = New-Object System.Collections.Generic.List[string]
    $keys = New-Object System.Collections.Generic.List[string]
    $labels = New-Object System.Collections.Generic.List[string]
    $n = 0
    $found = $null
    try { $found = $Window.FindAll($Scope::Descendants, (New-TypeCondition $InteractiveTypes)) } catch { $lines.Add('FindAll failed: ' + $_.Exception.Message) }
    if ($null -ne $found) {
        $lines.Add('# interactive elements: ' + $found.Count)
        foreach ($el in $found) {
            if ($n -ge $MaxInventory) { $lines.Add('...(stopped at MaxInventory=' + $MaxInventory + ')'); break }
            if ($sw.Elapsed.TotalSeconds -ge $MaxSecondsPerWindow) { $lines.Add('...(stopped at MaxSecondsPerWindow=' + $MaxSecondsPerWindow + ')'); break }
            $n++
            try {
                $c = $el.Current
                $type = ($c.ControlType.ProgrammaticName -replace '^ControlType\.', '')
                if ($byType.ContainsKey($type)) { $byType[$type]++ } else { $byType[$type] = 1 }
                $line = Get-ElementLine $el 0 $true
                $path = Get-AncestorPath $el $Window
                if (($type -eq 'Edit' -or $type -eq 'Document') -and $c.IsKeyboardFocusable) {
                    $line += ' ' + (Get-EditDetails $el)
                    $edits.Add($line + '  @ ' + $path)
                }
                if ($c.AcceleratorKey -or $c.AccessKey) { $keys.Add($line + '  @ ' + $path) }
                if ($c.Name -and $c.Name.Length -le 40 -and $c.Name -match $Interesting -and $type -ne 'ListItem' -and $type -ne 'TreeItem' -and $type -ne 'Hyperlink') { $labels.Add($line + '  @ ' + $path) }
                $lines.Add($line)
                $lines.Add('    @ ' + $path)
            } catch { $lines.Add('<element not available>') }
        }
    }
    Write-Lines $FileName $lines
    return @{ Count = $n; ByType = $byType; Edits = $edits; Keys = $keys; Labels = $labels; Seconds = $sw.Elapsed.TotalSeconds }
}

function Export-ShortTexts($Window, [string]$FileName) {
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    $lines = New-Object System.Collections.Generic.List[string]
    $hits = 0
    $seen = 0
    $found = $null
    try { $found = $Window.FindAll($Scope::Descendants, (New-TypeCondition @($CT::Text))) } catch { $lines.Add('FindAll failed: ' + $_.Exception.Message) }
    if ($null -ne $found) {
        $lines.Add('# text elements: ' + $found.Count + '. Listed: short names that look like UI labels.')
        foreach ($el in $found) {
            $seen++
            if ($seen -gt 20000 -or $sw.Elapsed.TotalSeconds -ge $MaxSecondsPerWindow) { $lines.Add('...(stopped)'); break }
            try {
                $name = $el.Current.Name
                if ($name -and $name.Length -le 40 -and $name -match $Interesting) {
                    $hits++
                    $lines.Add((Get-ElementLine $el 0 $false) + '  @ ' + (Get-AncestorPath $el $Window 4))
                }
            } catch { }
        }
    }
    Write-Lines $FileName $lines
    return $hits
}

function Export-Tree($Window, [string]$FileName) {
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    $lines = New-Object System.Collections.Generic.List[string]
    $stack = New-Object System.Collections.Stack
    $stack.Push(@($Window, 0))
    $count = 0
    $stop = 'complete'
    while ($stack.Count -gt 0) {
        $item = $stack.Pop()
        $el = $item[0]
        $depth = [int]$item[1]
        try { $lines.Add((Get-ElementLine $el $depth $false)) } catch { $lines.Add((' ' * (2 * $depth)) + '<element not available>'); continue }
        $count++
        if ($count -ge $MaxNodes) { $stop = 'stopped at MaxNodes=' + $MaxNodes; break }
        if ($sw.Elapsed.TotalSeconds -ge $MaxSecondsPerWindow) { $stop = 'stopped at MaxSecondsPerWindow=' + $MaxSecondsPerWindow; break }
        if ($depth -ge $MaxDepth) { continue }
        $kids = New-Object System.Collections.Generic.List[object]
        try {
            $k = $CtlWalker.GetFirstChild($el)
            while ($null -ne $k -and $kids.Count -lt 5000) { $kids.Add($k); $k = $CtlWalker.GetNextSibling($k) }
        } catch { }
        for ($i = $kids.Count - 1; $i -ge 0; $i--) { $stack.Push(@($kids[$i], ($depth + 1))) }
    }
    $lines.Insert(0, ('# nodes={0}  {1}  seconds={2:N1}' -f $count, $stop, $sw.Elapsed.TotalSeconds))
    Write-Lines $FileName $lines
    return ('nodes={0} {1}' -f $count, $stop)
}

function Get-FolderListing([string]$Root, [int]$Depth, [int]$MaxEntries = 300) {
    $out = New-Object System.Collections.Generic.List[string]
    if (-not (Test-Path -LiteralPath $Root -PathType Container)) { return $out }
    $out.Add('[' + (Hide-UserPath $Root) + ']')
    $queue = New-Object System.Collections.Queue
    $queue.Enqueue(@($Root, 1))
    while ($queue.Count -gt 0) {
        $item = $queue.Dequeue()
        $dir = [string]$item[0]
        $level = [int]$item[1]
        $children = @()
        try { $children = @(Get-ChildItem -LiteralPath $dir -Force -ErrorAction Stop) } catch { $out.Add('  (cannot list ' + (Hide-UserPath $dir) + ')'); continue }
        foreach ($ch in $children) {
            if ($out.Count -ge $MaxEntries) { $out.Add('  ...(stopped at ' + $MaxEntries + ' entries)'); return $out }
            $rel = Hide-UserPath ($ch.FullName.Substring($Root.Length).TrimStart('\'))
            if ($ch.PSIsContainer) {
                $out.Add('  ' + $rel + '\')
                $isLink = [bool]($ch.Attributes -band [System.IO.FileAttributes]::ReparsePoint)
                if ($level -lt $Depth -and $ch.Name -notmatch $SkipDirs -and -not $isLink) { $queue.Enqueue(@($ch.FullName, ($level + 1))) }
            } else {
                $out.Add(('  {0}  {1} bytes  {2:yyyy-MM-dd HH:mm}' -f $rel, $ch.Length, $ch.LastWriteTime))
            }
        }
    }
    return $out
}

# ---- Environment -----------------------------------------------------------------------------

$summary = New-Object System.Collections.Generic.List[string]
$summary.Add('macropad-companion UI check, script ' + $ScriptVersion)
$summary.Add('LOCAL ONLY. This folder can contain on-screen text. Do not paste it into the public repository as is.')
$summary.Add('date: ' + (Get-Date -Format 'yyyy-MM-dd HH:mm:ss zzz'))
try {
    $cv = Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion'
    $build = [int](Get-OptionalProperty $cv 'CurrentBuild')
    $osName = 'Windows 10'
    if ($build -ge 22000) { $osName = 'Windows 11' }
    $summary.Add(('os: {0} {1} build {2}.{3} (registry ProductName: {4})' -f $osName, (Get-OptionalProperty $cv 'DisplayVersion'), $build, (Get-OptionalProperty $cv 'UBR'), (Get-OptionalProperty $cv 'ProductName')))
} catch { $Problems.Add('os version: ' + $_.Exception.Message) }
$summary.Add('ui culture: ' + (Get-UICulture).Name)
$summary.Add('powershell: ' + $PSVersionTable.PSVersion + '  language mode: ' + $ExecutionContext.SessionState.LanguageMode)

try {
    $f = $AE::FocusedElement
    if ($null -ne $f) {
        $fp = Get-ProcInfo $f.Current.ProcessId
        $summary.Add('foreground (focused element): process=' + $fp.Name + '  type=' + (Get-ShortType $f))
    }
} catch { $Problems.Add('focused element: ' + $_.Exception.Message) }

# ---- PC facts (read-only) ---------------------------------------------------------------------

try {
    $policies = @(Get-ExecutionPolicy -List | ForEach-Object { [string]$_.Scope + '=' + [string]$_.ExecutionPolicy }) -join ', '
    $summary.Add('execution policy: ' + $policies)
} catch { $Problems.Add('execution policy: ' + $_.Exception.Message) }

# Smart App Control: 0 = off, 1 = on (blocks unsigned apps without reputation), 2 = evaluation.
try {
    $ci = Get-ItemProperty -LiteralPath 'HKLM:\SYSTEM\CurrentControlSet\Control\CI\Policy' -ErrorAction Stop
    $sac = Get-OptionalProperty $ci 'VerifiedAndReputablePolicyState'
    $sacText = switch ([string]$sac) { '0' { 'off' } '1' { 'on' } '2' { 'evaluation' } default { 'unknown (' + $sac + ')' } }
    $summary.Add('smart app control: ' + $sacText)
} catch { $summary.Add('smart app control: could not read (' + $_.Exception.GetType().Name + ')') }

function Get-ManagedSettingsFacts([string]$Json, [string]$Source) {
    $facts = New-Object System.Collections.Generic.List[string]
    $o = $null
    try { $o = $Json | ConvertFrom-Json } catch { $facts.Add('  ' + $Source + ': present, but not valid JSON'); return $facts }
    $names = @($o.PSObject.Properties | ForEach-Object { $_.Name })
    $facts.Add('  ' + $Source + ': present. top-level keys: ' + ($names -join ', '))
    foreach ($k in @('allowManagedHooksOnly', 'disableAllHooks')) {
        $v = Get-OptionalProperty $o $k
        if ($null -ne $v) { $facts.Add('    ' + $k + '=' + $v) }
    }
    $urls = Get-OptionalProperty $o 'allowedHttpHookUrls'
    if ($null -ne $urls) {
        $list = @($urls)
        $local = @($list | Where-Object { [string]$_ -match '127\.0\.0\.1|localhost' }).Count
        $facts.Add('    allowedHttpHookUrls: ' + $list.Count + ' entries, ' + $local + ' of them for 127.0.0.1 or localhost')
    }
    $hooks = Get-OptionalProperty $o 'hooks'
    if ($null -ne $hooks) { $facts.Add('    hooks: set for ' + (@($hooks.PSObject.Properties | ForEach-Object { $_.Name }) -join ', ')) }
    return $facts
}

# Claude Code managed settings (where a company can limit hooks). Values other than the hook
# switches above are not written, because they can hold company host names.
$summary.Add('claude code managed settings:')
$managedFound = 0
$programFiles = $env:ProgramFiles
if ($programFiles) {
    $mf = Join-Path $programFiles 'ClaudeCode\managed-settings.json'
    if (Test-Path -LiteralPath $mf) {
        $managedFound++
        try { foreach ($l in @(Get-ManagedSettingsFacts (Get-Content -LiteralPath $mf -Raw) 'managed-settings.json')) { $summary.Add($l) } } catch { $summary.Add('  managed-settings.json: present, but could not read (' + $_.Exception.GetType().Name + ')') }
    }
    $md = Join-Path $programFiles 'ClaudeCode\managed-settings.d'
    if (Test-Path -LiteralPath $md) {
        foreach ($f in @(Get-ChildItem -LiteralPath $md -Filter '*.json' -ErrorAction SilentlyContinue)) {
            $managedFound++
            try { foreach ($l in @(Get-ManagedSettingsFacts (Get-Content -LiteralPath $f.FullName -Raw) ('managed-settings.d\' + $f.Name))) { $summary.Add($l) } } catch { $summary.Add('  managed-settings.d\' + $f.Name + ': present, but could not read') }
        }
    }
}
foreach ($hive in @('HKLM', 'HKCU')) {
    try {
        $reg = Get-ItemProperty -LiteralPath ($hive + ':\SOFTWARE\Policies\ClaudeCode') -ErrorAction Stop
        $json = Get-OptionalProperty $reg 'Settings'
        if ($json) { $managedFound++; foreach ($l in @(Get-ManagedSettingsFacts ([string]$json) ($hive + '\SOFTWARE\Policies\ClaudeCode'))) { $summary.Add($l) } }
    } catch { }
}
if ($managedFound -eq 0) { $summary.Add('  none found on this PC (settings sent from claude.ai to an organization are not visible here)') }

# ---- URL handlers ------------------------------------------------------------------------------

$urlLines = New-Object System.Collections.Generic.List[string]
foreach ($s in @('claude', 'claude-cli', 'ghapp', 'github-app', 'gh', 'copilot', 'vscode')) {
    $value = $null
    $where = ''
    foreach ($root in @('HKCU:\Software\Classes', 'Registry::HKEY_CLASSES_ROOT')) {
        try {
            $v = (Get-Item -LiteralPath (Join-Path $root ($s + '\shell\open\command')) -ErrorAction Stop).GetValue('')
            if ($v) { $value = $v; $where = $root; break }
        } catch { }
    }
    $choice = ''
    try {
        $uc = Get-ItemProperty -LiteralPath ('HKCU:\Software\Microsoft\Windows\Shell\Associations\UrlAssociations\' + $s + '\UserChoice') -ErrorAction Stop
        $choice = '  user choice=' + (Get-OptionalProperty $uc 'ProgId')
    } catch { }
    if ($value) { $urlLines.Add(('  {0}://  ->  {1}  ({2}){3}' -f $s, (Hide-UserPath $value), $where, $choice)) }
    else { $urlLines.Add(('  {0}://  ->  not found in HKCU or HKCR (packaged apps can register elsewhere){1}' -f $s, $choice)) }
}
$summary.Add('url handlers:')
$summary.AddRange([string[]]$urlLines)

# ---- Windows -----------------------------------------------------------------------------------

$allLines = New-Object System.Collections.Generic.List[string]
$allLines.Add('# top-level windows. * = matches ProcessPattern. Titles are left out on purpose.')
$targets = New-Object System.Collections.Generic.List[object]
$targetHandles = @{}
function Add-Target($Element, [string]$Note) {
    try { $h = [long]$Element.Current.NativeWindowHandle } catch { $h = 0 }
    if ($h -ne 0 -and $targetHandles.ContainsKey($h)) { return }
    if ($h -ne 0) { $targetHandles[$h] = $true }
    $targets.Add(@{ Element = $Element; Note = $Note })
}
try {
    $top = $AE::RootElement.FindAll($Scope::Children, $TrueCond)
    foreach ($w in $top) {
        try {
            $c = $w.Current
            $proc = Get-ProcInfo $c.ProcessId
            $state = ''
            try { $state = [string]$w.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Current.WindowVisualState } catch { }
            $mark = ' '
            if ($proc.Name -match $ProcessPattern) { $mark = '*'; Add-Target $w 'visible top-level window' }
            $allLines.Add(('{0} process={1}  class={2}  state={3}' -f $mark, $proc.Name, (Format-Text $c.ClassName 60), $state))
        } catch { $Problems.Add('window list: ' + $_.Exception.Message) }
    }
} catch { $Problems.Add('top-level windows: ' + $_.Exception.Message) }

# Hidden top-level windows of the target processes (for example closed to the tray). For each one,
# inspect its first Chromium child window (Chrome_WidgetWin_1, which holds the web content).
$allLines.Add('')
$allLines.Add('# top-level windows of matching processes, from Win32 (visible and hidden)')
$targetPids = @{}
foreach ($p in @(Get-Process -ErrorAction SilentlyContinue)) { if ($p.ProcessName -match $ProcessPattern) { $targetPids[[uint32]$p.Id] = $p.ProcessName } }
try {
    foreach ($hwnd in [McWin32]::TopLevel()) {
        $ownerPid = [McWin32]::PidOf($hwnd)
        if (-not $targetPids.ContainsKey($ownerPid)) { continue }
        $visible = [McWin32]::IsWindowVisible($hwnd)
        $iconic = [McWin32]::IsIconic($hwnd)
        $cls = [McWin32]::ClassOf($hwnd)
        $allLines.Add(('  process={0}  class={1}  visible={2}  minimized={3}  hwnd=0x{4:X}' -f $targetPids[$ownerPid], (Format-Text $cls 60), $visible, $iconic, $hwnd.ToInt64()))
        if ($visible) { continue }
        foreach ($child in [McWin32]::Children($hwnd)) {
            if ([McWin32]::ClassOf($child) -eq 'Chrome_WidgetWin_1') {
                try { Add-Target ($AE::FromHandle($child)) ('web content of a hidden window of ' + $targetPids[$ownerPid] + ' (class ' + (Format-Text $cls 40) + ')') } catch { $Problems.Add(('hidden window 0x{0:X}: {1}' -f $child.ToInt64(), $_.Exception.Message)) }
                break
            }
        }
    }
} catch { $Problems.Add('win32 window list: ' + $_.Exception.Message) }
foreach ($h in $ExtraHandles) {
    try { Add-Target ($AE::FromHandle([IntPtr]$h)) ('extra handle ' + $h) } catch { $Problems.Add(('handle 0x{0:X}: {1}' -f $h, $_.Exception.Message)) }
}
Write-Lines 'windows-all.txt' $allLines

$index = 0
foreach ($t in $targets) {
    $index++
    $w = $t.Element
    try {
        $c = $w.Current
        $proc = Get-ProcInfo $c.ProcessId
        $state = ''
        try { $state = [string]$w.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Current.WindowVisualState } catch { }
        $rect = $c.BoundingRectangle
        $summary.Add('')
        $summary.Add(('[window {0}] process={1}  file version={2}  product version={3}  packaged={4}' -f $index, $proc.Name, $proc.FileVersion, $proc.ProductVersion, $proc.Packaged))
        $summary.Add('  found as: ' + $t.Note)
        $summary.Add('  description: ' + $proc.Description + '  company: ' + $proc.Company)
        $summary.Add('  path: ' + $proc.Path)
        $summary.Add('  class: ' + (Format-Text $c.ClassName 60) + '  framework: ' + $c.FrameworkId + '  hwnd: 0x' + ('{0:X}' -f $c.NativeWindowHandle))
        $summary.Add('  title: "' + (Format-Text $c.Name 80) + '"')
        $summary.Add(('  state: {0}  size: {1:N0} x {2:N0}' -f $state, $rect.Width, $rect.Height))

        # Warm-up: ask for the web documents, so that Chromium builds its accessibility tree.
        try { $null = $w.FindAll($Scope::Descendants, (New-TypeCondition @($CT::Document))) } catch { }
        Start-Sleep -Milliseconds $WarmupMilliseconds

        $inv = Export-Inventory $w ('interactive-' + $index + '.txt')
        if ($inv.Count -lt $MinInventory) {
            Start-Sleep -Milliseconds $WarmupMilliseconds
            $inv = Export-Inventory $w ('interactive-' + $index + '.txt')
            $summary.Add('  (inventory retried once: the first pass found fewer than ' + $MinInventory + ' elements)')
        }
        $types = @($inv.ByType.GetEnumerator() | Sort-Object Name | ForEach-Object { $_.Name + '=' + $_.Value }) -join ', '
        $summary.Add(('  interactive elements: {0} in {1:N1} s ({2})  -> interactive-{3}.txt' -f $inv.Count, $inv.Seconds, $types, $index))
        $summary.Add('  focusable Edit/Document (candidate input boxes):')
        if ($inv.Edits.Count -eq 0) { $summary.Add('    (none)') }
        foreach ($e in ($inv.Edits | Select-Object -First 20)) { $summary.Add('    ' + $e) }
        $summary.Add('  elements with accelerator or access keys:')
        if ($inv.Keys.Count -eq 0) { $summary.Add('    (none)') }
        foreach ($e in ($inv.Keys | Select-Object -First 60)) { $summary.Add('    ' + $e) }
        $summary.Add('  interactive elements with UI-like short names:')
        if ($inv.Labels.Count -eq 0) { $summary.Add('    (none)') }
        foreach ($e in ($inv.Labels | Select-Object -First 80)) { $summary.Add('    ' + $e) }

        $hits = Export-ShortTexts $w ('texts-' + $index + '.txt')
        $summary.Add('  text elements with UI-like short names: ' + $hits + '  -> texts-' + $index + '.txt')

        if (-not $SkipTree) {
            $treeResult = Export-Tree $w ('tree-' + $index + '.txt')
            $summary.Add('  tree: ' + $treeResult + '  -> tree-' + $index + '.txt')
        }
    } catch { $Problems.Add(('window {0}: {1}' -f $index, $_.Exception.Message)) }
}
if ($targets.Count -eq 0) {
    $summary.Add('')
    $summary.Add('No top-level window matched ProcessPattern ' + $ProcessPattern + '. See windows-all.txt for process names.')
}

# ---- Settings folders (names only) -------------------------------------------------------------

if (-not $SkipSettingsFolders) {
    $roots = New-Object System.Collections.Generic.List[object]
    $roots.Add(@((Join-Path $env:APPDATA 'Claude'), 2))
    $roots.Add(@((Join-Path $env:LOCALAPPDATA 'AnthropicClaude'), 1))
    $roots.Add(@((Join-Path $env:USERPROFILE '.claude'), 1))
    $roots.Add(@((Join-Path $env:USERPROFILE '.copilot'), 1))
    foreach ($pattern in @(
            (Join-Path $env:APPDATA '*Copilot*'),
            (Join-Path $env:LOCALAPPDATA '*Copilot*'),
            (Join-Path $env:LOCALAPPDATA 'Programs\*Copilot*'),
            (Join-Path $env:LOCALAPPDATA 'Packages\*Claude*'),
            (Join-Path $env:LOCALAPPDATA 'Packages\*Copilot*'),
            (Join-Path $env:LOCALAPPDATA 'Claude-Data\*'),
            (Join-Path $env:APPDATA 'com.github.githubapp'),
            (Join-Path $env:LOCALAPPDATA 'com.github.githubapp'),
            (Join-Path $env:LOCALAPPDATA 'copilot'))) {
        foreach ($d in @(Get-Item -Path $pattern -Force -ErrorAction SilentlyContinue | Where-Object { $_.PSIsContainer })) { $roots.Add(@($d.FullName, 2)) }
    }
    $folderLines = New-Object System.Collections.Generic.List[string]
    $folderLines.Add('# file names only. Contents are not read. Cache, transcript and history folders are not opened.')
    foreach ($r in $roots) {
        try { foreach ($l in @(Get-FolderListing ([string]$r[0]) ([int]$r[1]))) { $folderLines.Add($l) } } catch { $Problems.Add('folder ' + (Hide-UserPath ([string]$r[0])) + ': ' + $_.Exception.Message) }
    }
    Write-Lines 'settings-folders.txt' $folderLines
    $summary.Add('')
    $summary.Add('settings folders: names only -> settings-folders.txt')
}

# ---- Done --------------------------------------------------------------------------------------

$summary.Add('')
$summary.Add('problems: ' + $Problems.Count)
foreach ($p in $Problems) { $summary.Add('  ' + (Hide-UserPath $p)) }
Write-Lines 'summary.txt' $summary

Write-Host ('Done. Output folder: ' + $OutDir)
Write-Host 'Start with summary.txt. The folder is local only: it can contain on-screen text.'
