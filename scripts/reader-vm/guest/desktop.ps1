# HultUI reader VM: helpers for jobs that run in the guest's desktop session (dot-sourced by agent jobs).
# Windows PowerShell 5.1, in the guest only. docs/plans/24-reader-vm.md, section 2.4.

if (-not ('ReaderGuest.Win' -as [type])) {
    Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
using System.Text;
namespace ReaderGuest {
public static class Win {
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct DEVMODE {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmDeviceName;
        public short dmSpecVersion, dmDriverVersion, dmSize, dmDriverExtra; public int dmFields;
        public int dmPositionX, dmPositionY, dmDisplayOrientation, dmDisplayFixedOutput;
        public short dmColor, dmDuplex, dmYResolution, dmTTOption, dmCollate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmFormName;
        public short dmLogPixels; public int dmBitsPerPel, dmPelsWidth, dmPelsHeight, dmDisplayFlags, dmDisplayFrequency;
        public int dmICMMethod, dmICMIntent, dmMediaType, dmDitherType, dmReserved1, dmReserved2, dmPanningWidth, dmPanningHeight;
    }
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern bool BringWindowToTop(IntPtr h);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] public static extern bool AttachThreadInput(uint a, uint b, bool attach);
    [DllImport("kernel32.dll")] public static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern bool EnumDisplaySettings(string dev, int mode, ref DEVMODE dm);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int ChangeDisplaySettings(ref DEVMODE dm, int flags);

    public static bool Activate(IntPtr h) {
        IntPtr fg = GetForegroundWindow();
        uint pid;
        uint fgThread = GetWindowThreadProcessId(fg, out pid);
        uint me = GetCurrentThreadId();
        bool attached = fg != IntPtr.Zero && fgThread != me && AttachThreadInput(me, fgThread, true);
        ShowWindow(h, 9);   // SW_RESTORE
        BringWindowToTop(h);
        bool ok = SetForegroundWindow(h);
        if (attached) AttachThreadInput(me, fgThread, false);
        return ok && GetForegroundWindow() == h;
    }
    public static string Title(IntPtr h) { var s = new StringBuilder(512); GetWindowText(h, s, 512); return s.ToString(); }
    public static int SetResolution(int w, int h) {
        var dm = new DEVMODE(); dm.dmSize = (short)Marshal.SizeOf(typeof(DEVMODE));
        if (!EnumDisplaySettings(null, -1, ref dm)) return -100;
        dm.dmPelsWidth = w; dm.dmPelsHeight = h; dm.dmFields = 0x80000 | 0x100000;
        return ChangeDisplaySettings(ref dm, 1);   // CDS_UPDATEREGISTRY
    }
}
}
'@
}

function Set-GuestResolution([int]$Width = 1920, [int]$Height = 1080) { [ReaderGuest.Win]::SetResolution($Width, $Height) }

function Wait-MainWindow {
    param([int]$ProcessId, [int]$TimeoutSec = 60)
    $deadline = (Get-Date).AddSeconds($TimeoutSec)
    while ((Get-Date) -lt $deadline) {
        $p = Get-Process -Id $ProcessId -ErrorAction SilentlyContinue
        if (-not $p) { throw "process $ProcessId exited" }
        $p.Refresh()
        if ($p.MainWindowHandle -ne [IntPtr]::Zero) { return $p.MainWindowHandle }
        Start-Sleep -Milliseconds 200
    }
    throw "no main window for $ProcessId after $TimeoutSec s"
}

function Start-GuestApp {
    <#
    .SYNOPSIS
    Starts an app in this desktop session, waits for its window and brings it to the front.
    Prints one JSON line: pid, window title, rectangle, and whether it is in front.
    #>
    param([string]$Exe, [string[]]$ArgumentList = @(), [hashtable]$Environment = @{}, [string]$WorkingDirectory)
    foreach ($k in $Environment.Keys) { [Environment]::SetEnvironmentVariable($k, $Environment[$k], 'Process') }
    $sp = @{ FilePath = $Exe; PassThru = $true }
    if ($ArgumentList.Count) { $sp.ArgumentList = $ArgumentList }
    if ($WorkingDirectory) { $sp.WorkingDirectory = $WorkingDirectory }
    $p = Start-Process @sp
    $h = Wait-MainWindow -ProcessId $p.Id
    Start-Sleep -Milliseconds 500
    $front = [ReaderGuest.Win]::Activate($h)
    $r = New-Object ReaderGuest.Win+RECT
    [void][ReaderGuest.Win]::GetWindowRect($h, [ref]$r)
    @{ pid = $p.Id; title = [ReaderGuest.Win]::Title($h); front = $front
       rect = @{ left = $r.Left; top = $r.Top; right = $r.Right; bottom = $r.Bottom } } | ConvertTo-Json -Compress
}

function Get-ForegroundInfo {
    $h = [ReaderGuest.Win]::GetForegroundWindow()
    $owner = [uint32]0
    [void][ReaderGuest.Win]::GetWindowThreadProcessId($h, [ref]$owner)
    @{ hwnd = [int64]$h; pid = $owner; title = [ReaderGuest.Win]::Title($h) } | ConvertTo-Json -Compress
}

function Start-GuestRecorder {
    <#
    .SYNOPSIS
    Records the guest's screen (gdigrab) and the cable's audio (dshow) with wall-clock timestamps, so a
    step mark's time finds its place in the file. Prints the ffmpeg PID.
    #>
    param([string]$Path, [int]$MaxSeconds = 1500, [switch]$AudioOnly, [int]$Fps = 15)
    $dev = 'audio=CABLE Output (VB-Audio Virtual Cable)'
    $a = @('-hide_banner', '-loglevel', 'warning', '-y')
    if (-not $AudioOnly) {
        $a += @('-use_wallclock_as_timestamps', '1', '-thread_queue_size', '512', '-f', 'gdigrab', '-framerate', "$Fps", '-draw_mouse', '1', '-i', 'desktop')
    }
    $a += @('-use_wallclock_as_timestamps', '1', '-thread_queue_size', '1024', '-f', 'dshow', '-audio_buffer_size', '50', '-i', "`"$dev`"")
    $a += @('-t', "$MaxSeconds", '-copyts')
    if (-not $AudioOnly) { $a += @('-c:v', 'libx264', '-preset', 'ultrafast', '-crf', '30', '-pix_fmt', 'yuv420p') }
    $a += @('-c:a', 'pcm_s16le', '-ar', '48000', '-ac', '1', "`"$Path`"")
    $p = Start-Process -FilePath 'C:\tools\ffmpeg\bin\ffmpeg.exe' -ArgumentList $a -WindowStyle Hidden -PassThru `
        -RedirectStandardError ($Path + '.log')
    $p.Id
}

function Stop-GuestProcess {
    <#
    .SYNOPSIS
    Stops processes by the PIDs this harness started, never by name.
    #>
    param([int[]]$Id)
    foreach ($i in $Id) { if (Get-Process -Id $i -ErrorAction SilentlyContinue) { Stop-Process -Id $i -Force } }
}
