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
    -WindowOf: the window is another process's, of that name (wt.exe starts Windows Terminal and ends).
    #>
    param([string]$Exe, [string[]]$ArgumentList = @(), [hashtable]$Environment = @{}, [string]$WorkingDirectory, [string]$WindowOf)
    foreach ($k in $Environment.Keys) { [Environment]::SetEnvironmentVariable($k, $Environment[$k], 'Process') }
    # CreateNoWindow: a console-subsystem app (the Fluent sample) gets no console window, which a reader
    # would read and which would take the focus; a windowed app is not affected.
    $psi = [Diagnostics.ProcessStartInfo]::new($Exe)
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    if ($ArgumentList.Count) { $psi.Arguments = ($ArgumentList | ForEach-Object { if ($_ -match '\s') { '"' + $_ + '"' } else { $_ } }) -join ' ' }
    $psi.WorkingDirectory = if ($WorkingDirectory) { $WorkingDirectory } else { Split-Path $Exe }
    $p = [Diagnostics.Process]::Start($psi)
    if ($WindowOf) {
        $deadline = (Get-Date).AddSeconds(60)
        while (-not ($own = Get-Process -Name $WindowOf -ErrorAction SilentlyContinue | Select-Object -First 1) -and (Get-Date) -lt $deadline) { Start-Sleep -Milliseconds 200 }
        if (-not $own) { throw "no process $WindowOf" }
        $p = $own
    }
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
    Records the cable's audio (dshow) and the guest's screen (gdigrab) in two ffmpeg processes, each with
    wall-clock timestamps, so a step mark's time finds its place in either file. Prints both PIDs.

    .DESCRIPTION
    Two processes, not one: in one, encoding the screen starved the audio input ("real-time buffer too
    full, frame dropped") and a third of the speech was lost. The audio process also writes the same
    audio as raw 16 kHz samples as they come (live.raw): the host reads its tail to wait until the reader
    is quiet. -t goes on the input: with -copyts an output's times are wall-clock seconds, so an output
    -t (counted from 0) would cut everything.
    #>
    param([string]$Dir = 'C:\harness\out', [int]$MaxSeconds = 1500, [switch]$AudioOnly, [int]$Fps = 10)
    $ff = 'C:\tools\ffmpeg\bin\ffmpeg.exe'
    $dev = 'audio=CABLE Output (VB-Audio Virtual Cable)'
    $audio = Join-Path $Dir 'audio.mkv'; $live = Join-Path $Dir 'live.raw'; $video = Join-Path $Dir 'video.mkv'
    $a = @('-hide_banner', '-loglevel', 'warning', '-y', '-rtbufsize', '64M',
        '-use_wallclock_as_timestamps', '1', '-t', "$MaxSeconds", '-f', 'dshow', '-audio_buffer_size', '50', '-i', "`"$dev`"",
        '-copyts',
        '-map', '0:a', '-c:a', 'pcm_s16le', '-ar', '48000', '-ac', '1', "`"$audio`"",
        '-map', '0:a', '-c:a', 'pcm_s16le', '-ar', '16000', '-ac', '1', '-f', 's16le', '-flush_packets', '1', "`"$live`"")
    $pa = Start-Process -FilePath $ff -ArgumentList $a -WindowStyle Hidden -PassThru -RedirectStandardError ($audio + '.log')
    $ids = @($pa.Id)
    if (-not $AudioOnly) {
        $v = @('-hide_banner', '-loglevel', 'warning', '-y',
            '-use_wallclock_as_timestamps', '1', '-t', "$MaxSeconds", '-f', 'gdigrab', '-framerate', "$Fps", '-draw_mouse', '1', '-i', 'desktop',
            '-copyts', '-vf', 'scale=1280:-2', '-c:v', 'libx264', '-preset', 'ultrafast', '-crf', '28', '-pix_fmt', 'yuv420p', '-g', "$($Fps * 2)",
            "`"$video`"")
        $pv = Start-Process -FilePath $ff -ArgumentList $v -WindowStyle Hidden -PassThru -RedirectStandardError ($video + '.log')
        $ids += $pv.Id
    }
    $ids -join ','
}

if (-not ('ReaderGuest.Con' -as [type])) {
    Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
namespace ReaderGuest {
public static class Con {
    [DllImport("kernel32.dll")] static extern bool AttachConsole(uint pid);
    [DllImport("kernel32.dll")] static extern bool FreeConsole();
    [DllImport("kernel32.dll")] static extern bool SetConsoleCtrlHandler(IntPtr h, bool add);
    [DllImport("kernel32.dll")] static extern bool GenerateConsoleCtrlEvent(uint ev, uint group);
    // Ctrl+C to a console process (ffmpeg), so it finishes its file; this process ignores the event.
    public static bool CtrlC(uint pid) {
        FreeConsole();
        if (!AttachConsole(pid)) return false;
        SetConsoleCtrlHandler(IntPtr.Zero, true);
        bool ok = GenerateConsoleCtrlEvent(0, 0);
        System.Threading.Thread.Sleep(300);
        FreeConsole();
        return ok;
    }
}
}
"@
}

function Stop-GuestRecorder {
    <#
    .SYNOPSIS
    Stops the recorder's processes (by their PIDs) with Ctrl+C, so ffmpeg writes each file's end; kills one after 15 s.
    #>
    param([int[]]$Id)
    $out = foreach ($i in $Id) {
        $p = Get-Process -Id $i -ErrorAction SilentlyContinue
        if (-not $p) { "$i gone"; continue }
        $sent = [ReaderGuest.Con]::CtrlC([uint32]$i)
        if ($p.WaitForExit(15000)) { "$i stopped (ctrl+c sent: $sent)" }
        else { Stop-Process -Id $i -Force; "$i killed (ctrl+c sent: $sent)" }
    }
    $out -join '; '
}

function Stop-GuestProcess {
    <#
    .SYNOPSIS
    Stops processes by the PIDs this harness started, never by name.
    #>
    param([int[]]$Id)
    foreach ($i in $Id) { if (Get-Process -Id $i -ErrorAction SilentlyContinue) { Stop-Process -Id $i -Force } }
}
