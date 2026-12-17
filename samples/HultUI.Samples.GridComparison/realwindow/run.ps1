<#
.SYNOPSIS
  The end-to-end comparison: HultUI, FerroUI and GPUI grids in real windows on one monitor, each
  scrolling itself every frame at the display's pace, measured from outside.

.DESCRIPTION
  The web grids (../web, ../Browser.cs) run in a Microsoft Edge app window through the sample's
  --browser-window, which places the window itself and prints Edge's processes ("PIDS ..."): their
  CPU and GPU time is summed, every process of that Edge (browser, renderer, GPU, utilities).

  Every app follows one contract (see ../RealWindow.cs): it scrolls its grid S px after every
  presented frame, prints "START <unix ms>" after the warm-up frames and "END <unix ms> <N>" after
  N more, and exits. This script starts each app on the measurement monitor, sets its client
  rectangle exactly (SetWindowPos, during the warm-up), and samples, every 200 ms, the process's
  CPU time (all threads) and its GPU time (the sum of Windows' "GPU Engine / Running Time"
  counters for its pid, every engine). The values at START and END are interpolated from the
  samples; per frame = (END - START) / N. No administrator rights, no tool to download.

  Runs are round-robin: repetition r of every configuration before repetition r + 1 of any, so
  drift lands on all alike. Before each run it waits for the machine to be quiet and logs what
  else used the CPU. Results: one CSV row per run, and a Markdown table of the medians.

  The GPUI and FerroUI apps are looked for in $env:CARGO_TARGET_DIR\release, the cargo target
  they were built into; -Gpui and -FerroUI name them instead.
#>
param(
    [string]$HultUI = "$PSScriptRoot\..\bin\Release\net11.0\HultUI.Samples.GridComparison.exe",
    [string]$Gpui = "$env:CARGO_TARGET_DIR\release\realwindow-gpui.exe",
    [string]$FerroUI = "$env:CARGO_TARGET_DIR\release\realwindow-ferroui.exe",
    [string]$Out = "$PSScriptRoot\..\results\realwindow-$(Get-Date -Format yyyy-MM-dd-HHmm)",
    [int]$Repetitions = 3,
    [int]$Warmup = 600,
    [int]$Frames = 3000,
    # The measurement monitor's top-left in physical pixels (the 2560x1440 one at 100 %).
    [int]$MonitorX = -2560,
    [int]$MonitorY = 314,
    # Where the pointer waits during a run: off every window when another monitor has room.
    [int]$CursorX = 1920,
    [int]$CursorY = 1080,
    [string[]]$Only = @()   # substrings of configuration names; empty = all
)
$ErrorActionPreference = 'Stop'
New-Item -ItemType Directory -Force -Path $Out | Out-Null
$log = Join-Path $Out 'run.log'
function Log([string]$text) { $line = "$(Get-Date -Format 'HH:mm:ss') $text"; Write-Host $line; Add-Content $log $line }

Add-Type -TypeDefinition @'
using System; using System.Runtime.InteropServices;
public static class U32 {
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
  [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
  [DllImport("user32.dll")] public static extern IntPtr SetThreadDpiAwarenessContext(IntPtr c);
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern bool GetClientRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern bool ClientToScreen(IntPtr h, ref POINT p);
  [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int hgt, uint flags);
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr hdc, uint flags);
  [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
  public delegate bool EnumProc(IntPtr h, IntPtr l);
  [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc f, IntPtr l);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern int GetWindowText(IntPtr h, System.Text.StringBuilder s, int n);
  public static IntPtr FindWindowOf(uint pid, string titlePrefix) {
    IntPtr found = IntPtr.Zero;
    EnumWindows((h, l) => {
      uint p; GetWindowThreadProcessId(h, out p);
      if (p != pid || !IsWindowVisible(h)) return true;
      var sb = new System.Text.StringBuilder(256); GetWindowText(h, sb, 256);
      if (!sb.ToString().StartsWith(titlePrefix)) return true;
      found = h; return false;
    }, IntPtr.Zero);
    return found;
  }
}
'@
Add-Type -AssemblyName System.Drawing

# The window's own content (not the screen), saved as a PNG: the proof that the run drew its grid.
# Returns how many colours a sample of its pixels holds; a blank window has one or two.
function Capture-Window([IntPtr]$hwnd, [int]$w, [int]$h, [string]$path) {
    $bmp = [System.Drawing.Bitmap]::new($w, $h)
    $g = [System.Drawing.Graphics]::FromImage($bmp); $hdc = $g.GetHdc()
    [U32]::PrintWindow($hwnd, $hdc, 3) | Out-Null   # PW_CLIENTONLY | PW_RENDERFULLCONTENT
    $g.ReleaseHdc($hdc); $g.Dispose()
    $colors = @{}
    for ($y = 3; $y -lt $h; $y += 11) { for ($x = 3; $x -lt $w; $x += 11) { $colors[$bmp.GetPixel($x, $y).ToArgb()] = 1 } }
    $bmp.Save($path, [System.Drawing.Imaging.ImageFormat]::Png); $bmp.Dispose()
    return $colors.Count
}

# Per-monitor aware, so every rectangle below is in physical pixels.
[U32]::SetThreadDpiAwarenessContext([IntPtr]-4) | Out-Null

# The configurations: framework x target x size x step.
$sizes = @(
    @{ Name = '800x500';   W = 800;  H = 500;  Columns = 12; X = $MonitorX + 80; Y = $MonitorY + 80 },
    @{ Name = '2560x1440'; W = 2560; H = 1440; Columns = 26; X = $MonitorX;      Y = $MonitorY }
)
$apps = @(
    @{ Fw = 'HultUI';  Target = 'table'; Exe = $HultUI;  Pre = @('--window'); Title = 'realwindow-hultui-table' },
    @{ Fw = 'HultUI';  Target = 'list';  Exe = $HultUI;  Pre = @('--window'); Title = 'realwindow-hultui-list' },
    @{ Fw = 'FerroUI'; Target = 'table'; Exe = $FerroUI; Pre = @();           Title = 'realwindow-ferroui-table' },
    @{ Fw = 'GPUI';    Target = 'table'; Exe = $Gpui;    Pre = @();           Title = 'realwindow-gpui-table' },
    @{ Fw = 'GPUI';    Target = 'list';  Exe = $Gpui;    Pre = @();           Title = 'realwindow-gpui-list' },
    @{ Fw = 'Web';     Target = 'table'; Exe = $HultUI;  Pre = @('--browser-window'); Title = 'realwindow-web-table'; Web = $true },
    @{ Fw = 'Web';     Target = 'list';  Exe = $HultUI;  Pre = @('--browser-window'); Title = 'realwindow-web-list';  Web = $true }
)
$configs = foreach ($a in $apps) { foreach ($s in $sizes) { foreach ($step in 1, 24) {
    [pscustomobject]@{ Name = "$($a.Fw)-$($a.Target)-$($s.Name)-step$step"; App = $a; Size = $s; Step = $step }
} } }
if ($Only.Count) { $configs = $configs | Where-Object { $n = $_.Name; $Only | Where-Object { $n -like "*$_*" } } }
foreach ($a in $apps) { if (-not (Test-Path $a.Exe)) { Log "MISSING $($a.Fw) app: $($a.Exe) - its configurations are skipped" } }
$configs = $configs | Where-Object { Test-Path $_.App.Exe }
Log "configurations: $($configs.Count), repetitions: $Repetitions, warm-up $Warmup + $Frames frames"

function Wait-Quiet {
    # Up to two minutes for the CPU to settle under 12 % (three readings in a row).
    $deadline = (Get-Date).AddMinutes(2); $quiet = 0
    while ((Get-Date) -lt $deadline -and $quiet -lt 3) {
        $load = (Get-CimInstance Win32_Processor | Measure-Object LoadPercentage -Average).Average
        if ($load -lt 12) { $quiet++ } else { $quiet = 0 }
        Start-Sleep -Milliseconds 700
    }
    return "load $load%"
}

function Gpu-Time([int[]]$procIds, [bool]$refresh) {
    # Sum of every GPU engine's running time for the processes, in milliseconds (counter: 100 ns).
    # The engines are looked up now and then (a list of every process's engines is slow to get),
    # and their counters kept; an engine first seen during the measured frames is flagged.
    if ($refresh) {
        $prefixes = @($procIds | ForEach-Object { "pid_${_}_" })
        foreach ($name in $script:gpuCategory.GetInstanceNames()) {
            if ($script:gpuCounters.ContainsKey($name)) { continue }
            foreach ($prefix in $prefixes) {
                if ($name.StartsWith($prefix)) {
                    $script:gpuCounters[$name] = [System.Diagnostics.PerformanceCounter]::new('GPU Engine', 'Running Time', $name, $true)
                    break
                }
            }
        }
    }
    $sum = [long]0
    foreach ($c in @($script:gpuCounters.Values)) { try { $sum += $c.RawValue } catch { } }
    return $sum / 10000.0
}
$script:gpuCategory = [System.Diagnostics.PerformanceCounterCategory]::new('GPU Engine')
$script:gpuCounters = @{}

function Interpolate($samples, [double]$t, [string]$field) {
    for ($i = 1; $i -lt $samples.Count; $i++) {
        $a = $samples[$i - 1]; $b = $samples[$i]
        if ($b.T -ge $t) {
            if ($b.T -eq $a.T) { return $b.$field }
            return $a.$field + ($b.$field - $a.$field) * ($t - $a.T) / ($b.T - $a.T)
        }
    }
    return $samples[-1].$field
}

$csv = Join-Path $Out 'runs.csv'
'config,rep,frames,seconds,fps,cpu_ms_per_frame,gpu_ms_per_frame,client,status' | Set-Content $csv

# The Edge profile of the web runs, made once before any is measured (Edge's first start does
# first-run work in it).
$edgeProfile = Join-Path $Out 'edge-profile'
if ($configs | Where-Object { $_.App.Web }) {
    Log "web: a first Edge start in $edgeProfile"
    $first = Start-Process -FilePath $HultUI -ArgumentList @('--browser-window', '--target', 'table', '--warmup', 120, '--frames', 120,
        '--x', ($MonitorX + 80), '--y', ($MonitorY + 80), '--profile', $edgeProfile) -PassThru -WindowStyle Hidden `
        -RedirectStandardOutput (Join-Path $Out 'edge-first.out') -RedirectStandardError (Join-Path $Out 'edge-first.err')
    if (-not $first.WaitForExit(90000)) { $first.Kill() }
    Start-Sleep -Seconds 3
}

for ($rep = 1; $rep -le $Repetitions; $rep++) {
    foreach ($cfg in $configs) {
        $a = $cfg.App; $s = $cfg.Size; $script:blank = ''
        $quiet = Wait-Quiet
        [U32]::SetCursorPos($CursorX, $CursorY) | Out-Null
        $appArgs = @($a.Pre) + @('--target', $a.Target, '--width', $s.W, '--height', $s.H, '--columns', $s.Columns,
            '--rows', 10000, '--step', $cfg.Step, '--warmup', $Warmup, '--frames', $Frames, '--x', $s.X, '--y', $s.Y)
        if ($a.Web) { $appArgs += @('--profile', $edgeProfile) }
        $stdout = Join-Path $Out "$($cfg.Name)-r$rep.out"
        $p = Start-Process -FilePath $a.Exe -ArgumentList $appArgs -RedirectStandardOutput $stdout `
            -RedirectStandardError "$stdout.err" -PassThru -WindowStyle Normal
        try { $p.ProcessorAffinity = [IntPtr]0xFFFF } catch { }

        # The window: placed so its client area is exactly the size's rectangle on the monitor.
        $hwnd = [IntPtr]::Zero; $deadline = (Get-Date).AddSeconds(30)
        $measured = @($p.Id)
        $client = 'no window'
        $text = @()
        if ($a.Web) {
            # The driver places Edge's window itself; it names the window and Edge's processes.
            while (-not ($text -match '^PIDS ') -and -not $p.HasExited -and (Get-Date) -lt $deadline) {
                Start-Sleep -Milliseconds 100; $text = @(Get-Content $stdout -ErrorAction SilentlyContinue)
            }
            if ($text -match '^PIDS ') {
                $measured = @((@($text -match '^PIDS ')[0] -replace '^PIDS ', '') -split ' ' | ForEach-Object { [int]$_ })
                $hwnd = [IntPtr][long](@($text -match '^HWND ')[0] -replace '^HWND ', '')
                $client = @($text -match '^CLIENT ')[0] -replace '^CLIENT ', ''
            }
        } else {
            while ($hwnd -eq [IntPtr]::Zero -and -not $p.HasExited -and (Get-Date) -lt $deadline) {
                Start-Sleep -Milliseconds 100; $hwnd = [U32]::FindWindowOf([uint32]$p.Id, $a.Title)
            }
        }
        if ($hwnd -ne [IntPtr]::Zero -and -not $a.Web) {
            for ($k = 0; $k -lt 3; $k++) {
                $wr = New-Object U32+RECT; $cr = New-Object U32+RECT; $pt = New-Object U32+POINT
                [U32]::GetWindowRect($hwnd, [ref]$wr) | Out-Null; [U32]::GetClientRect($hwnd, [ref]$cr) | Out-Null
                [U32]::ClientToScreen($hwnd, [ref]$pt) | Out-Null
                if ($pt.X -eq $s.X -and $pt.Y -eq $s.Y -and $cr.R -eq $s.W -and $cr.B -eq $s.H) { break }
                $left = $pt.X - $wr.L; $top = $pt.Y - $wr.T
                $right = ($wr.R - $wr.L) - $left - $cr.R; $bottom = ($wr.B - $wr.T) - $top - $cr.B
                # HWND_TOPMOST, SWP_NOACTIVATE: above every other window, without taking the keyboard.
                [U32]::SetWindowPos($hwnd, [IntPtr]-1, $s.X - $left, $s.Y - $top, $s.W + $left + $right, $s.H + $top + $bottom, 0x0010) | Out-Null
                Start-Sleep -Milliseconds 300
            }
            $cr = New-Object U32+RECT; $pt = New-Object U32+POINT
            [U32]::GetClientRect($hwnd, [ref]$cr) | Out-Null; [U32]::ClientToScreen($hwnd, [ref]$pt) | Out-Null
            $client = "$($cr.R)x$($cr.B)@$($pt.X)/$($pt.Y)"
        }
        if ($hwnd -ne [IntPtr]::Zero) {
            if ($rep -eq 1) {
                # During the warm-up: what the window shows, and whether it shows anything.
                Start-Sleep -Milliseconds 1500
                $shot = Join-Path $Out "$($cfg.Name).png"
                $colours = Capture-Window $hwnd $s.W $s.H $shot
                if ($colours -lt 4) { $script:blank = "BLANK? ($colours colours)" } else { $script:blank = "" }
                Log "$($cfg.Name): capture $colours colours $script:blank"
            } else { $script:blank = "" }
        }

        # Samples until the process ends (at most the warm-up and the frames at 30 fps, plus a minute).
        $samples = New-Object System.Collections.Generic.List[object]
        foreach ($c in @($script:gpuCounters.Values)) { $c.Dispose() }
        $script:gpuCounters = @{}
        $sampleIndex = 0
        $limit = (Get-Date).AddSeconds(($Warmup + $Frames) / 30 + 60)
        $procs = @($measured | ForEach-Object { try { Get-Process -Id $_ -ErrorAction Stop } catch { } })
        $lastCpu = @{}
        $addedDuring = 0
        while (-not $p.HasExited -and (Get-Date) -lt $limit) {
            try {
                if ($a.Web -and ($sampleIndex % 5 -eq 0)) {
                    # Processes Edge started during the run, as the driver names them.
                    foreach ($line in @(@(Get-Content $stdout -ErrorAction SilentlyContinue) -match '^PIDS-ADD ')) {
                        foreach ($id in @(($line -replace '^PIDS-ADD ', '') -split ' ' | ForEach-Object { [int]$_ })) {
                            if ($measured -notcontains $id) {
                                $measured += $id; $addedDuring++
                                try { $procs += Get-Process -Id $id -ErrorAction Stop } catch { }
                            }
                        }
                    }
                }
                $cpuNow = 0.0
                foreach ($q in $procs) {
                    # A process that has exited keeps its last reading, so the sum never drops.
                    try { $q.Refresh(); $lastCpu[$q.Id] = $q.TotalProcessorTime.TotalMilliseconds } catch { }
                    if ($lastCpu.ContainsKey($q.Id)) { $cpuNow += $lastCpu[$q.Id] }
                }
                $gpuNow = Gpu-Time $measured ($sampleIndex % 5 -eq 0)
                $samples.Add([pscustomobject]@{
                    T = [DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()
                    Cpu = $cpuNow
                    Gpu = $gpuNow
                    Engines = $script:gpuCounters.Count
                })
                $sampleIndex++
            } catch { }
            Start-Sleep -Milliseconds 200
        }
        if (-not $p.HasExited) { $p.Kill(); $status = 'TIMEOUT' } else { $status = "exit $($p.ExitCode)" }
        if ($script:blank) { $status += " $script:blank" }

        $text = Get-Content $stdout -ErrorAction SilentlyContinue
        $start = $text | Where-Object { $_ -match '^START (\d+)' } | ForEach-Object { [double]$Matches[1] } | Select-Object -First 1
        $endLine = $text | Where-Object { $_ -match '^END (\d+) (\d+)' } | Select-Object -First 1
        if ($start -and $endLine -and $samples.Count -ge 3 -and $endLine -match '^END (\d+) (\d+)') {
            $end = [double]$Matches[1]; $n = [int]$Matches[2]
            $seconds = ($end - $start) / 1000
            $cpu = ((Interpolate $samples $end 'Cpu') - (Interpolate $samples $start 'Cpu')) / $n
            $gpu = ((Interpolate $samples $end 'Gpu') - (Interpolate $samples $start 'Gpu')) / $n
            $enginesAtStart = ($samples | Where-Object { $_.T -le $start } | Select-Object -Last 1).Engines
            $enginesAtEnd = ($samples | Where-Object { $_.T -le $end } | Select-Object -Last 1).Engines
            if ($enginesAtStart -ne $enginesAtEnd) { $status += " engines $enginesAtStart->$enginesAtEnd" }
            if ($a.Web) {
                $after = @($text -match '^PIDS-END ')
                if ($after.Count -gt 0) {
                    $n2 = @(($after[0] -replace '^PIDS-END ', '') -split ' ').Count
                    if ($n2 -ne $measured.Count) { $status += " processes $($measured.Count)->$n2" }
                }
                $status += " ($($measured.Count) processes"
                if ($addedDuring) { $status += ", $addedDuring started during the run" }
                $status += ")"
            }
            $inv = [Globalization.CultureInfo]::InvariantCulture
            $row = [string]::Format($inv, '{0},{1},{2},{3:0.000},{4:0.0},{5:0.000},{6:0.000},{7},{8}',
                $cfg.Name, $rep, $n, $seconds, ($n / $seconds), $cpu, $gpu, $client, $status)
        } else {
            $row = "$($cfg.Name),$rep,,,,,,$client,NO START/END ($status)"
        }
        Add-Content $csv $row
        Log "$row  [$quiet]"
    }
}

# Medians per configuration.
$rows = Import-Csv $csv | Where-Object { $_.fps } | Group-Object config | ForEach-Object {
    $g = $_.Group
    function Median($v) { $s = $v | ForEach-Object { [double]::Parse($_, [Globalization.CultureInfo]::InvariantCulture) } | Sort-Object; if ($s.Count % 2) { $s[[int][math]::Floor($s.Count / 2)] } else { ($s[$s.Count / 2 - 1] + $s[$s.Count / 2]) / 2 } }
    [pscustomobject]@{
        Config = $_.Name; Runs = $g.Count
        Fps = (Median $g.fps).ToString('0.0', [Globalization.CultureInfo]::InvariantCulture)
        CpuMsPerFrame = (Median $g.cpu_ms_per_frame).ToString('0.000', [Globalization.CultureInfo]::InvariantCulture)
        GpuMsPerFrame = (Median $g.gpu_ms_per_frame).ToString('0.000', [Globalization.CultureInfo]::InvariantCulture)
        Client = $g[0].client
    }
}
$md = @('| Configuration | Runs | fps | CPU ms/frame | GPU ms/frame | Client |', '|---|---:|---:|---:|---:|---|')
$md += $rows | ForEach-Object { "| $($_.Config) | $($_.Runs) | $($_.Fps) | $($_.CpuMsPerFrame) | $($_.GpuMsPerFrame) | $($_.Client) |" }
$md | Set-Content (Join-Path $Out 'summary.md')
Log "done: $(Join-Path $Out 'summary.md')"
