<#
.SYNOPSIS
    Read and write the DOIO KB16-01 keymap without the VIA window (raw HID, the same commands VIA sends).

.DESCRIPTION
    Commands:
      info    Print the VIA protocol version, the layer count and the macro count.
      dump    Read every key, every knob and the macro buffer, and write them to -Out as JSON (numbers).
      apply   Read the pad (backup to -Backup), write only the keys and knobs in -Plan that differ,
              read the pad again (to -Out) and check that every planned value is there.

    The plan and the dump use QMK keycode numbers. tools/via/via_layout.py turns a VIA layout file
    (.layout.json) into a plan, and a dump back into names.

    Safety rules:
      - Only these VIA commands can be sent: 0x01 protocol version, 0x04 get key, 0x0C macro count,
        0x0D macro buffer size, 0x0E get macro buffer, 0x11 layer count, 0x14 get knob,
        and, only with "apply", 0x05 set key and 0x15 set knob.
        Never reset, never jump to the bootloader, never touch the macros or the lighting.
      - "apply" stops before writing when the backup cannot be written, or when a plan entry is
        outside the pad's layers, rows, columns or knobs.
      - The VIA window can stay open. Close it, or press its reload, before you look at the keys
        there, because it does not see changes made by this script.

    Keep this file ASCII-only: Windows PowerShell 5.1 reads a file without a BOM as the ANSI code page.

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File via-pad.ps1 dump -Out C:\Users\me\Downloads\kb16-dump.json
.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File via-pad.ps1 apply -Plan plan.json -Backup before.json -Out after.json
#>
param(
    [Parameter(Mandatory = $true, Position = 0)][ValidateSet('info', 'dump', 'apply')][string]$Command,
    [string]$Out,
    [string]$Plan,
    [string]$Backup,
    [int]$VendorId = 0xD010,
    [int]$ProductId = 0x1601,
    [int]$Rows = 4,
    [int]$Cols = 5,
    [int]$Encoders = 3
)

$ErrorActionPreference = 'Stop'

Add-Type -Language CSharp -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

public sealed class ViaPad : IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    struct SP_DEVICE_INTERFACE_DATA { public int cbSize; public Guid InterfaceClassGuid; public int Flags; public IntPtr Reserved; }

    [StructLayout(LayoutKind.Sequential)]
    struct HIDD_ATTRIBUTES { public int Size; public ushort VendorID; public ushort ProductID; public ushort VersionNumber; }

    [StructLayout(LayoutKind.Sequential)]
    struct HIDP_CAPS
    {
        public ushort Usage; public ushort UsagePage; public ushort InputReportByteLength; public ushort OutputReportByteLength;
        public ushort FeatureReportByteLength;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 17)] public ushort[] Reserved;
        public ushort NumberLinkCollectionNodes; public ushort NumberInputButtonCaps; public ushort NumberInputValueCaps;
        public ushort NumberInputDataIndices; public ushort NumberOutputButtonCaps; public ushort NumberOutputValueCaps;
        public ushort NumberOutputDataIndices; public ushort NumberFeatureButtonCaps; public ushort NumberFeatureValueCaps;
        public ushort NumberFeatureDataIndices;
    }

    [DllImport("hid.dll")] static extern void HidD_GetHidGuid(out Guid guid);
    [DllImport("hid.dll")] static extern bool HidD_GetAttributes(SafeFileHandle h, ref HIDD_ATTRIBUTES a);
    [DllImport("hid.dll")] static extern bool HidD_GetPreparsedData(SafeFileHandle h, out IntPtr data);
    [DllImport("hid.dll")] static extern bool HidD_FreePreparsedData(IntPtr data);
    [DllImport("hid.dll")] static extern int HidP_GetCaps(IntPtr data, ref HIDP_CAPS caps);
    [DllImport("setupapi.dll", SetLastError = true)] static extern IntPtr SetupDiGetClassDevs(ref Guid g, IntPtr e, IntPtr w, int flags);
    [DllImport("setupapi.dll", SetLastError = true)] static extern bool SetupDiEnumDeviceInterfaces(IntPtr set, IntPtr info, ref Guid g, int i, ref SP_DEVICE_INTERFACE_DATA d);
    [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Auto)]
    static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr set, ref SP_DEVICE_INTERFACE_DATA d, IntPtr detail, int size, out int required, IntPtr info);
    [DllImport("setupapi.dll")] static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);
    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Auto)]
    static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr sec, uint disposition, uint flags, IntPtr template);

    const int DIGCF_PRESENT = 0x2, DIGCF_DEVICEINTERFACE = 0x10;
    const uint GENERIC_READ = 0x80000000, GENERIC_WRITE = 0x40000000, SHARE_RW = 3, OPEN_EXISTING = 3, FILE_FLAG_OVERLAPPED = 0x40000000;
    const ushort RawUsagePage = 0xFF60, RawUsage = 0x61;
    const int ReportLength = 32;

    // The commands this class may send. Everything else (resets, bootloader jump, lighting, macro writes) is refused.
    static readonly HashSet<byte> ReadCommands = new HashSet<byte> { 0x01, 0x04, 0x0C, 0x0D, 0x0E, 0x11, 0x14 };
    static readonly HashSet<byte> WriteCommands = new HashSet<byte> { 0x05, 0x15 };

    readonly SafeFileHandle handle;
    readonly FileStream stream;
    public bool AllowWrites;
    public int TimeoutMs = 1000;
    public string Path;

    ViaPad(string path, SafeFileHandle handle)
    {
        Path = path;
        this.handle = handle;
        stream = new FileStream(handle, FileAccess.ReadWrite, ReportLength + 1, true);
    }

    public static ViaPad Open(int vendorId, int productId)
    {
        foreach (string path in DevicePaths())
        {
            using (SafeFileHandle probe = CreateFile(path, 0, SHARE_RW, IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero))
            {
                if (probe.IsInvalid) continue;
                HIDD_ATTRIBUTES a = new HIDD_ATTRIBUTES();
                a.Size = Marshal.SizeOf(typeof(HIDD_ATTRIBUTES));
                if (!HidD_GetAttributes(probe, ref a) || a.VendorID != vendorId || a.ProductID != productId) continue;
                IntPtr data;
                if (!HidD_GetPreparsedData(probe, out data)) continue;
                HIDP_CAPS caps = new HIDP_CAPS();
                try { HidP_GetCaps(data, ref caps); } finally { HidD_FreePreparsedData(data); }
                if (caps.UsagePage != RawUsagePage || caps.Usage != RawUsage) continue;
            }
            SafeFileHandle h = CreateFile(path, GENERIC_READ | GENERIC_WRITE, SHARE_RW, IntPtr.Zero, OPEN_EXISTING, FILE_FLAG_OVERLAPPED, IntPtr.Zero);
            if (h.IsInvalid) throw new IOException("The pad's VIA interface was found but could not be opened (error " + Marshal.GetLastWin32Error() + ").");
            return new ViaPad(path, h);
        }
        throw new IOException("The pad was not found. Check the USB cable and the vendor and product IDs.");
    }

    static List<string> DevicePaths()
    {
        List<string> paths = new List<string>();
        Guid hid;
        HidD_GetHidGuid(out hid);
        IntPtr set = SetupDiGetClassDevs(ref hid, IntPtr.Zero, IntPtr.Zero, DIGCF_PRESENT | DIGCF_DEVICEINTERFACE);
        try
        {
            SP_DEVICE_INTERFACE_DATA d = new SP_DEVICE_INTERFACE_DATA();
            d.cbSize = Marshal.SizeOf(typeof(SP_DEVICE_INTERFACE_DATA));
            for (int i = 0; SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref hid, i, ref d); i++)
            {
                int required;
                SetupDiGetDeviceInterfaceDetail(set, ref d, IntPtr.Zero, 0, out required, IntPtr.Zero);
                IntPtr detail = Marshal.AllocHGlobal(required);
                try
                {
                    // cbSize of SP_DEVICE_INTERFACE_DETAIL_DATA_W: 8 on 64-bit, 6 on 32-bit.
                    Marshal.WriteInt32(detail, IntPtr.Size == 8 ? 8 : 6);
                    if (SetupDiGetDeviceInterfaceDetail(set, ref d, detail, required, out required, IntPtr.Zero))
                        paths.Add(Marshal.PtrToStringAuto(new IntPtr(detail.ToInt64() + 4)));
                }
                finally { Marshal.FreeHGlobal(detail); }
            }
        }
        finally { SetupDiDestroyDeviceInfoList(set); }
        return paths;
    }

    /// <summary>Send one VIA command and return the 32-byte answer. The pad echoes the command id in byte 0.</summary>
    public byte[] Send(params byte[] command)
    {
        byte id = command[0];
        if (!ReadCommands.Contains(id) && !(AllowWrites && WriteCommands.Contains(id)))
            throw new InvalidOperationException("Refused VIA command 0x" + id.ToString("X2") + ".");
        byte[] report = new byte[ReportLength + 1];
        Array.Copy(command, 0, report, 1, command.Length);
        stream.Write(report, 0, report.Length);
        stream.Flush();
        DateTime until = DateTime.UtcNow.AddMilliseconds(TimeoutMs);
        while (true)
        {
            byte[] answer = new byte[ReportLength + 1];
            int left = (int)(until - DateTime.UtcNow).TotalMilliseconds;
            Task<int> read = stream.ReadAsync(answer, 0, answer.Length);
            if (left <= 0 || !read.Wait(left)) throw new TimeoutException("The pad did not answer VIA command 0x" + id.ToString("X2") + ".");
            byte[] payload = new byte[ReportLength];
            Array.Copy(answer, 1, payload, 0, ReportLength);
            if (payload[0] == 0xFF) throw new InvalidOperationException("The pad does not know VIA command 0x" + id.ToString("X2") + ".");
            if (payload[0] == id) return payload;
        }
    }

    public int ProtocolVersion() { byte[] r = Send(0x01); return (r[1] << 8) | r[2]; }
    public int LayerCount() { return Send(0x11)[1]; }
    public int MacroCount() { return Send(0x0C)[1]; }
    public int MacroBufferSize() { byte[] r = Send(0x0D); return (r[1] << 8) | r[2]; }

    public int GetKey(int layer, int row, int col)
    {
        byte[] r = Send(0x04, (byte)layer, (byte)row, (byte)col);
        return (r[4] << 8) | r[5];
    }

    public void SetKey(int layer, int row, int col, int code)
    {
        Send(0x05, (byte)layer, (byte)row, (byte)col, (byte)(code >> 8), (byte)(code & 0xFF));
    }

    /// <summary>clockwise: 0 = turned left, 1 = turned right.</summary>
    public int GetEncoder(int layer, int encoder, int clockwise)
    {
        byte[] r = Send(0x14, (byte)layer, (byte)encoder, (byte)clockwise);
        return (r[4] << 8) | r[5];
    }

    public void SetEncoder(int layer, int encoder, int clockwise, int code)
    {
        Send(0x15, (byte)layer, (byte)encoder, (byte)clockwise, (byte)(code >> 8), (byte)(code & 0xFF));
    }

    public byte[] MacroBuffer(int size)
    {
        byte[] all = new byte[size];
        for (int offset = 0; offset < size; offset += 28)
        {
            int n = Math.Min(28, size - offset);
            byte[] r = Send(0x0E, (byte)(offset >> 8), (byte)(offset & 0xFF), (byte)n);
            Array.Copy(r, 4, all, offset, n);
        }
        return all;
    }

    public void Dispose() { stream.Dispose(); handle.Dispose(); }
}
'@

function Read-Pad([ViaPad]$pad) {
    $layers = $pad.LayerCount()
    $keys = @()
    for ($l = 0; $l -lt $layers; $l++) {
        $row = @()
        for ($r = 0; $r -lt $Rows; $r++) { for ($c = 0; $c -lt $Cols; $c++) { $row += $pad.GetKey($l, $r, $c) } }
        $keys += , $row
    }
    $enc = @()
    for ($e = 0; $e -lt $Encoders; $e++) {
        $perLayer = @()
        for ($l = 0; $l -lt $layers; $l++) { $perLayer += , @($pad.GetEncoder($l, $e, 0), $pad.GetEncoder($l, $e, 1)) }
        $enc += , $perLayer
    }
    $size = $pad.MacroBufferSize()
    $macro = $pad.MacroBuffer($size)
    [ordered]@{
        tool            = 'via-pad.ps1'
        readAt          = (Get-Date).ToString('o')
        vendorProductId = ($VendorId * 65536 + $ProductId)
        protocol        = $pad.ProtocolVersion()
        layers          = $layers
        rows            = $Rows
        cols            = $Cols
        keymap          = $keys
        encoders        = $enc
        macroCount      = $pad.MacroCount()
        macroBufferSize = $size
        macroBufferHex  = (($macro | ForEach-Object { $_.ToString('x2') }) -join '')
    }
}

function Save-Json($value, [string]$path) {
    if (-not $path) { throw 'Give a file name with -Out (and -Backup for apply).' }
    $json = $value | ConvertTo-Json -Depth 8 -Compress
    [System.IO.File]::WriteAllText($path, $json, (New-Object System.Text.UTF8Encoding($false)))
    Write-Host "Wrote $path"
}

$pad = [ViaPad]::Open($VendorId, $ProductId)
try {
    switch ($Command) {
        'info' {
            Write-Host ("protocol={0} layers={1} macros={2} macroBuffer={3}" -f $pad.ProtocolVersion(), $pad.LayerCount(), $pad.MacroCount(), $pad.MacroBufferSize())
        }
        'dump' {
            Save-Json (Read-Pad $pad) $Out
        }
        'apply' {
            if (-not $Plan) { throw 'Give the plan with -Plan.' }
            $p = Get-Content -Raw -Encoding UTF8 $Plan | ConvertFrom-Json
            if ($p.vendorProductId -ne ($VendorId * 65536 + $ProductId)) { throw 'The plan is for another device.' }
            $before = Read-Pad $pad
            Save-Json $before $Backup
            $layers = $before.layers
            foreach ($k in @($p.keys)) {
                if ($k.layer -lt 0 -or $k.layer -ge $layers -or $k.row -lt 0 -or $k.row -ge $Rows -or $k.col -lt 0 -or $k.col -ge $Cols -or $k.code -lt 0 -or $k.code -gt 0xFFFF) { throw "Bad key entry: $($k | ConvertTo-Json -Compress)" }
            }
            foreach ($e in @($p.encoders)) {
                if ($e.layer -lt 0 -or $e.layer -ge $layers -or $e.encoder -lt 0 -or $e.encoder -ge $Encoders -or ($e.clockwise -ne 0 -and $e.clockwise -ne 1) -or $e.code -lt 0 -or $e.code -gt 0xFFFF) { throw "Bad knob entry: $($e | ConvertTo-Json -Compress)" }
            }
            $pad.AllowWrites = $true
            $written = 0
            foreach ($k in @($p.keys)) {
                $old = $before.keymap[$k.layer][$k.row * $Cols + $k.col]
                if ($old -ne $k.code) { $pad.SetKey($k.layer, $k.row, $k.col, $k.code); $written++; Write-Host ("key L{0} R{1}C{2}: 0x{3:X4} -> 0x{4:X4}" -f $k.layer, ($k.row + 1), ($k.col + 1), $old, [int]$k.code) }
            }
            foreach ($e in @($p.encoders)) {
                $old = $before.encoders[$e.encoder][$e.layer][$e.clockwise]
                if ($old -ne $e.code) { $pad.SetEncoder($e.layer, $e.encoder, $e.clockwise, $e.code); $written++; Write-Host ("knob {0} L{1} {2}: 0x{3:X4} -> 0x{4:X4}" -f $e.encoder, $e.layer, @('left', 'right')[$e.clockwise], $old, [int]$e.code) }
            }
            $pad.AllowWrites = $false
            $after = Read-Pad $pad
            Save-Json $after $Out
            $bad = 0
            foreach ($k in @($p.keys)) { if ($after.keymap[$k.layer][$k.row * $Cols + $k.col] -ne $k.code) { $bad++; Write-Host "MISMATCH key L$($k.layer) R$($k.row + 1)C$($k.col + 1)" } }
            foreach ($e in @($p.encoders)) { if ($after.encoders[$e.encoder][$e.layer][$e.clockwise] -ne $e.code) { $bad++; Write-Host "MISMATCH knob $($e.encoder) L$($e.layer)" } }
            Write-Host "written=$written mismatches=$bad"
            if ($bad -gt 0) { exit 2 }
        }
    }
}
finally {
    $pad.Dispose()
}
