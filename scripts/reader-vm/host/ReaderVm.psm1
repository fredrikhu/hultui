# HultUI reader VM: the host side. docs/plans/24-reader-vm.md, section 2.
#
# Rules this module keeps:
# - Nothing here opens a window on the host, captures the host's screen or sends input to it. Keys and
#   clicks go to the VM's virtual keyboard and mouse (WMI root\virtualization\v2), never to SendInput.
# - The machine-wide timing lock Global\HultUI-timing is held while the VM runs (not paused) and for heavy
#   work; holds stay under 60 minutes with at least 2 minutes between them (plan 17 times runs here).
# - Processes are stopped only by the PIDs this harness started.

Set-StrictMode -Version Latest

$script:VmName = 'HultUI-Reader'
$script:Root = 'D:\HultUI-ReaderVM'
$script:LockName = 'Global\HultUI-timing'
$script:Mutex = $null
$script:LockTaken = $null
$script:LockReleased = $null
$script:Session = $null
$script:HoldLimit = [TimeSpan]::FromMinutes(55)
$script:Gap = [TimeSpan]::FromMinutes(2)

function Get-ReaderVmConfig {
    [pscustomobject]@{
        VmName     = $script:VmName
        Root       = $script:Root
        Downloads  = Join-Path $script:Root 'downloads'
        VmDir      = Join-Path $script:Root 'vm'
        Runs       = Join-Path $script:Root 'runs'
        Build      = Join-Path $script:Root 'build'
        Credential = Join-Path $script:Root 'vm\guest-credential.xml'
        Repo       = (Resolve-Path (Join-Path $PSScriptRoot '..\..\..')).Path
    }
}

function Write-HarnessLog {
    param([string]$Message)
    $line = '{0:HH:mm:ss} {1}' -f (Get-Date), $Message
    Write-Host $line
    $log = Join-Path $script:Root 'harness.log'
    if (Test-Path $script:Root) { Add-Content -Path $log -Value $line }
}

# ---------------------------------------------------------------- timing lock

function Enter-TimingLock {
    <#
    .SYNOPSIS
    Takes Global\HultUI-timing, waiting for plan 17 to release it. Keeps the 2-minute gap after this
    harness's own last release. An AbandonedMutexException means the lock is ours.
    #>
    param([string]$Who = 'reader-vm', [int]$WaitMinutes = 240)
    if ($script:LockTaken) { return }
    if (-not $script:Mutex) { $script:Mutex = [System.Threading.Mutex]::new($false, $script:LockName) }
    $start = Get-Date
    $deadline = $start.AddMinutes($WaitMinutes)
    Write-HarnessLog "timing lock: $Who waiting"
    while ($true) {
        # The gap belongs to the harness, not to one process: every harness process writes its release time
        # to one file. Wait out the gap before waiting on the mutex...
        $since = (Get-Date) - (Get-HarnessLastRelease)
        if ($since -lt $script:Gap) { Start-Sleep -Seconds ([int]($script:Gap - $since).TotalSeconds + 1) }
        $held = $false
        $left = $deadline - (Get-Date)
        if ($left -le [TimeSpan]::Zero) { throw "timing lock: not free after $WaitMinutes min" }
        try { $held = $script:Mutex.WaitOne($left) }
        catch [System.Threading.AbandonedMutexException] { $held = $true }
        if (-not $held) { throw "timing lock: not free after $WaitMinutes min" }
        # ...and again after getting it: another harness process may have released it a moment ago, with
        # this one already queued. Then give it back, so plan 17 can take it during the gap.
        if (((Get-Date) - (Get-HarnessLastRelease)) -ge $script:Gap) { break }
        $script:Mutex.ReleaseMutex()
    }
    $script:LockTaken = Get-Date
    Write-HarnessLog ("timing lock: $Who holds it after {0:n0} s" -f ((Get-Date) - $start).TotalSeconds)
}

function Get-HarnessLastRelease {
    $f = Join-Path $script:Root 'timing-lock-released.txt'
    if (-not (Test-Path $f)) { return [DateTime]::MinValue }
    try { return [DateTime]::Parse((Get-Content $f -Raw).Trim(), $null, [Globalization.DateTimeStyles]::RoundtripKind).ToLocalTime() }
    catch { return [DateTime]::MinValue }
}

function Exit-TimingLock {
    if (-not $script:LockTaken) { return }
    $script:LockReleased = Get-Date
    Set-Content -Path (Join-Path $script:Root 'timing-lock-released.txt') -Value $script:LockReleased.ToUniversalTime().ToString('o')
    $script:Mutex.ReleaseMutex()
    $held = (Get-Date) - $script:LockTaken
    $script:LockTaken = $null
    Write-HarnessLog ("timing lock: released after {0:n1} min" -f $held.TotalMinutes)
}

function Test-TimingLockBudget {
    <#
    .SYNOPSIS
    True when the current hold has used its time (55 of the 60 minutes). The caller pauses the VM,
    calls Exit-TimingLock, and takes the lock again (Enter-TimingLock keeps the 2-minute gap).
    #>
    if (-not $script:LockTaken) { return $false }
    return ((Get-Date) - $script:LockTaken) -ge $script:HoldLimit
}

function Use-TimingLock {
    <#
    .SYNOPSIS
    Runs a script with the timing lock held. Where the caller holds it already, the script runs in that
    hold, and the lock stays the caller's.
    #>
    param([Parameter(Mandatory)][scriptblock]$Script, [string]$Who = 'reader-vm')
    $mine = -not $script:LockTaken
    Enter-TimingLock -Who $Who
    try { & $Script } finally { if ($mine) { Exit-TimingLock } }
}

# ---------------------------------------------------------------- VM state

function Get-ReaderVm { Get-VM -Name $script:VmName -ErrorAction Stop }

function Start-ReaderVmBurst {
    <#
    .SYNOPSIS
    Takes the timing lock, then starts or resumes the VM and waits for its heartbeat.
    #>
    param([string]$Who = 'reader-vm')
    Enter-TimingLock -Who $Who
    $vm = Get-ReaderVm
    switch ($vm.State) {
        'Paused' { Resume-VM -VM $vm }
        'Off' { Start-VM -VM $vm }
        'Saved' { Start-VM -VM $vm }
        default { }
    }
    Wait-ReaderVmHeartbeat
}

function Stop-ReaderVmBurst {
    <#
    .SYNOPSIS
    Pauses the VM (or saves it with -Save) and releases the timing lock.
    #>
    param([switch]$Save)
    $vm = Get-ReaderVm
    if ($vm.State -eq 'Running') {
        if ($Save) { Save-VM -VM $vm } else { Suspend-VM -VM $vm }
    }
    if ($script:Session) { Remove-PSSession $script:Session -ErrorAction SilentlyContinue; $script:Session = $null }
    Exit-TimingLock
}

function Reset-ReaderGuest {
    <#
    .SYNOPSIS
    Restores the checkpoint "ready" and starts the guest from it, inside a burst (the caller holds the
    timing lock). The evaluation is never activated (no network), so its license monitor shuts Windows
    down an hour after boot; "ready" was made a minute after boot, so a run restores it before that.
    #>
    if ($script:Session) { Remove-PSSession $script:Session -ErrorAction SilentlyContinue; $script:Session = $null }
    $vm = Get-ReaderVm
    if ($vm.State -ne 'Off') { Stop-VM -VM $vm -TurnOff -Force }
    Restore-VMSnapshot -VMName $script:VmName -Name 'ready' -Confirm:$false
    Start-VM -VMName $script:VmName
    Wait-ReaderVmHeartbeat
}

function Get-GuestAudioPeakDb {
    <#
    .SYNOPSIS
    The loudest sample, in dB, of the last LastMs of the recorder's live audio (C:\harness\out\live.raw:
    raw 16-bit mono at 16 kHz), and the file's length: @{ Db; Length }. Db is -200 when the file is missing
    or shorter than that. The cable sends nothing while nothing plays, so the file stops growing when a
    reader falls silent: a caller treats a length that has not changed as quiet too.
    #>
    param([int]$LastMs = 1200, [string]$Path = 'C:\harness\out\live.raw')
    $r = Invoke-Guest -ArgumentList $LastMs, $Path -Script {
        param($ms, $path)
        if (-not ('ReaderGuest.Peak' -as [type])) {
            Add-Type -TypeDefinition @'
using System;
using System.IO;
namespace ReaderGuest {
public static class Peak {
    public static string Probe(string path, int ms) {
        if (!File.Exists(path)) return "-200|0";
        using (var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) {
            long want = 16000L * 2 * ms / 1000; want -= want % 2;
            long len = f.Length - f.Length % 2;
            if (len < want) return "-200|" + len;
            var buf = new byte[want];
            f.Seek(len - want, SeekOrigin.Begin);
            int got = 0; while (got < want) { int n = f.Read(buf, got, (int)want - got); if (n <= 0) break; got += n; }
            int max = 0;
            for (int i = 0; i + 1 < got; i += 2) { int s = Math.Abs((int)BitConverter.ToInt16(buf, i)); if (s > max) max = s; }
            double db = max == 0 ? -200 : 20 * Math.Log10(max / 32768.0);
            return db.ToString(System.Globalization.CultureInfo.InvariantCulture) + "|" + len;
        }
    }
}
}
'@
        }
        [ReaderGuest.Peak]::Probe($path, $ms)
    }
    $x = ([string]$r).Split('|')
    [pscustomobject]@{ Db = [double]::Parse($x[0], [cultureinfo]::InvariantCulture); Length = [int64]$x[1] }
}

function Get-GuestUptimeMinutes {
    # The guest's own performance counter: it stops while the VM is paused or saved, as the license monitor's
    # hour does. The guest runs Windows PowerShell 5.1, where a property that .NET Framework lacks (such as
    # [Environment]::TickCount64) reads as nothing and not as an error: no number here is an error, never 0.
    $s = Invoke-Guest -Script { [Diagnostics.Stopwatch]::GetTimestamp() / [Diagnostics.Stopwatch]::Frequency }
    if ($s -isnot [double] -or $s -le 0) { throw "the guest's uptime could not be read: got '$s'" }
    [math]::Round($s / 60.0, 1)
}

function Wait-ReaderVmHeartbeat {
    param([int]$TimeoutSec = 600)
    $deadline = (Get-Date).AddSeconds($TimeoutSec)
    while ((Get-Date) -lt $deadline) {
        $hb = Get-VMIntegrationService -VMName $script:VmName -Name 'Heartbeat' -ErrorAction SilentlyContinue
        if ($hb -and "$($hb.PrimaryStatusDescription)" -eq 'OK') { return }
        Start-Sleep -Seconds 2
    }
    throw "VM heartbeat not OK after $TimeoutSec s"
}

# ---------------------------------------------------------------- PowerShell Direct

function Get-ReaderCredential {
    $c = Get-ReaderVmConfig
    if (-not (Test-Path $c.Credential)) { throw "no guest credential at $($c.Credential): run New-ReaderVm.ps1" }
    Import-Clixml $c.Credential
}

function Get-ReaderSession {
    <#
    .SYNOPSIS
    The PowerShell Direct session into the guest (over the VM bus; the guest has no network).
    It runs in a service session: no desktop. Use Invoke-GuestDesktop for anything with a window.
    #>
    param([int]$TimeoutSec = 300)
    if ($script:Session -and $script:Session.State -eq 'Opened') { return $script:Session }
    $cred = Get-ReaderCredential
    $deadline = (Get-Date).AddSeconds($TimeoutSec)
    $last = $null
    while ((Get-Date) -lt $deadline) {
        try {
            $script:Session = New-PSSession -VMName $script:VmName -Credential $cred -ErrorAction Stop
            return $script:Session
        }
        catch { $last = $_; Start-Sleep -Seconds 3 }
    }
    throw "PowerShell Direct not ready after $TimeoutSec s: $last"
}

function Invoke-Guest {
    param([Parameter(Mandatory)][scriptblock]$Script, [object[]]$ArgumentList = @())
    Invoke-Command -Session (Get-ReaderSession) -ScriptBlock $Script -ArgumentList $ArgumentList
}

function Invoke-GuestDesktop {
    <#
    .SYNOPSIS
    Runs a script in the guest's signed-in desktop session through the guest agent (guest\agent.ps1),
    and waits for it unless -NoWait. Returns @{ ExitCode; Out; Err }.
    #>
    param(
        [Parameter(Mandatory)][string]$ScriptText,
        [int]$TimeoutSec = 120,
        [switch]$NoWait
    )
    $id = '{0:yyyyMMdd-HHmmss-fff}-{1}' -f (Get-Date), ([guid]::NewGuid().ToString('N').Substring(0, 6))
    Invoke-Guest -ArgumentList $id, $ScriptText -Script {
        param($id, $text)
        $tmp = "C:\harness\inbox\$id.tmp"
        [IO.File]::WriteAllText($tmp, $text, [Text.UTF8Encoding]::new($true))
        Move-Item $tmp "C:\harness\inbox\$id.ps1"
    }
    if ($NoWait) { return $id }
    Wait-GuestDesktopJob -Id $id -TimeoutSec $TimeoutSec
}

function Wait-GuestDesktopJob {
    param([Parameter(Mandatory)][string]$Id, [int]$TimeoutSec = 120)
    $r = Invoke-Guest -ArgumentList $Id, $TimeoutSec -Script {
        param($id, $timeout)
        $done = "C:\harness\outbox\$id.done"
        $deadline = (Get-Date).AddSeconds($timeout)
        while (-not (Test-Path $done) -and (Get-Date) -lt $deadline) { Start-Sleep -Milliseconds 100 }
        if (-not (Test-Path $done)) { return [pscustomobject]@{ ExitCode = $null; Out = ''; Err = "timeout after $timeout s" } }
        $d = Get-Content $done -Raw | ConvertFrom-Json
        $read = { param($p) if (Test-Path $p) { Get-Content $p -Raw } else { '' } }
        [pscustomobject]@{
            ExitCode = $d.exitCode
            Out      = & $read "C:\harness\outbox\$id.out"
            Err      = & $read "C:\harness\outbox\$id.err"
        }
    }
    return $r
}

function Get-GuestTimeMs {
    Invoke-Guest -Script { [DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds() }
}

function Write-GuestMark {
    <#
    .SYNOPSIS
    Writes a step mark with the guest's own clock to C:\harness\out\marks.jsonl; returns its time (ms).
    Speech between one mark and the next belongs to the first mark's step (plan 24, 5.1).
    #>
    param([Parameter(Mandatory)][string]$Step)
    Invoke-Guest -ArgumentList $Step -Script {
        param($step)
        $t = [DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()
        $line = (@{ step = $step; t = $t } | ConvertTo-Json -Compress)
        [IO.File]::AppendAllText('C:\harness\out\marks.jsonl', $line + "`n")
        $t
    }
}

# ---------------------------------------------------------------- virtual keyboard and mouse

$script:Vk = @{
    backspace = 0x08; tab = 0x09; enter = 0x0D; return = 0x0D; shift = 0x10; ctrl = 0x11; control = 0x11
    alt = 0x12; menu = 0x12; pause = 0x13; capslock = 0x14; escape = 0x1B; esc = 0x1B; space = 0x20
    pageup = 0x21; pagedown = 0x22; end = 0x23; home = 0x24; left = 0x25; up = 0x26; right = 0x27; down = 0x28
    printscreen = 0x2C; insert = 0x2D; ins = 0x2D; delete = 0x2E; del = 0x2E; win = 0x5B; lwin = 0x5B; apps = 0x5D; contextmenu = 0x5D
    f1 = 0x70; f2 = 0x71; f3 = 0x72; f4 = 0x73; f5 = 0x74; f6 = 0x75; f7 = 0x76; f8 = 0x77; f9 = 0x78
    f10 = 0x79; f11 = 0x7A; f12 = 0x7B; numlock = 0x90
    comma = 0xBC; period = 0xBE; minus = 0xBD; semicolon = 0xBA; slash = 0xBF; backslash = 0xDC
    nvda = 0x2D        # Insert: NVDA's key (and Narrator's)
    narrator = 0x2D
}

# Numpad keys as NVDA's desktop layout means them (NumLock off): sent as their own scan codes, with no
# E0 prefix, so Windows sees the numpad key and not the arrow or Home/End key of the same name.
# Invoke-ReaderCheck turns NumLock off before a run.
$script:NumpadScan = @{
    numpad7 = 0x47; numpad8 = 0x48; numpad9 = 0x49; numpad4 = 0x4B; numpad5 = 0x4C; numpad6 = 0x4D
    numpad1 = 0x4F; numpad2 = 0x50; numpad3 = 0x51; numpad0 = 0x52; numpaddecimal = 0x53
    numpadenter = 0xE01C   # the one with the prefix: without it the code is the other Enter's
}

function Get-VmComputerSystem {
    Get-CimInstance -Namespace root\virtualization\v2 -ClassName Msvm_ComputerSystem -Filter "ElementName='$($script:VmName)'"
}

function Get-VmKeyboard {
    Get-CimAssociatedInstance -InputObject (Get-VmComputerSystem) -ResultClassName Msvm_Keyboard | Select-Object -First 1
}

function Get-VmMouse {
    Get-CimAssociatedInstance -InputObject (Get-VmComputerSystem) -ResultClassName Msvm_SyntheticMouse | Select-Object -First 1
}

function ConvertTo-VirtualKey {
    param([Parameter(Mandatory)][string]$Name)
    $n = $Name.Trim().ToLowerInvariant()
    if ($script:Vk.ContainsKey($n)) { return [uint32]$script:Vk[$n] }
    if ($n.Length -eq 1) {
        $ch = [char]::ToUpperInvariant($n[0])
        if (($ch -ge 'A' -and $ch -le 'Z') -or ($ch -ge '0' -and $ch -le '9')) { return [uint32][int]$ch }
    }
    throw "unknown key '$Name'"
}

function Invoke-KeyboardMethod {
    param($Keyboard, [string]$Method, [uint32]$Key)
    $r = Invoke-CimMethod -InputObject $Keyboard -MethodName $Method -Arguments @{ keyCode = $Key }
    if ($r.ReturnValue -ne 0) { throw "Msvm_Keyboard.$Method($Key) returned $($r.ReturnValue)" }
}

function Send-VmKey {
    <#
    .SYNOPSIS
    Sends one chord to the VM's virtual keyboard, as hardware keys: "Down", "Shift+Tab", "Insert+T",
    "Ctrl+Win+Enter". Modifiers are pressed in order and released in reverse.
    #>
    param([Parameter(Mandatory)][string]$Chord, [int]$HoldMs = 40)
    $kbd = Get-VmKeyboard
    $names = @($Chord.Split('+') | ForEach-Object { $_.Trim().ToLowerInvariant() })
    $mods = @(if ($names.Count -gt 1) { $names[0..($names.Count - 2)] | ForEach-Object { ConvertTo-VirtualKey $_ } })
    foreach ($m in $mods) { Invoke-KeyboardMethod $kbd 'PressKey' $m; Start-Sleep -Milliseconds 20 }
    if ($script:NumpadScan.ContainsKey($names[-1])) {
        # TypeScancodes sends make then break (the code with bit 7 set).
        $scan = [int]$script:NumpadScan[$names[-1]]
        $sc = $scan -band 0xFF
        $codes = if ($scan -gt 0xFF) { @(0xE0, $sc, 0xE0, ($sc -bor 0x80)) } else { @($sc, ($sc -bor 0x80)) }
        $r = Invoke-CimMethod -InputObject $kbd -MethodName 'TypeScancodes' -Arguments @{ scanCodes = [byte[]]$codes }
        if ($r.ReturnValue -ne 0) { throw "Msvm_Keyboard.TypeScancodes($sc) returned $($r.ReturnValue)" }
    }
    else {
        $main = ConvertTo-VirtualKey $names[-1]
        Invoke-KeyboardMethod $kbd 'PressKey' $main
        Start-Sleep -Milliseconds $HoldMs
        Invoke-KeyboardMethod $kbd 'ReleaseKey' $main
    }
    for ($i = $mods.Count - 1; $i -ge 0; $i--) { Start-Sleep -Milliseconds 20; Invoke-KeyboardMethod $kbd 'ReleaseKey' $mods[$i] }
}

function Send-VmText {
    <#
    .SYNOPSIS
    Types letters, digits and spaces one key at a time with a gap, as a person would (typing echo).
    #>
    param([Parameter(Mandatory)][string]$Text, [int]$GapMs = 400)
    # US layout (the guest's): the few punctuation keys a path or a URL needs.
    $punct = @{ ' ' = 'space'; '.' = 'period'; ',' = 'comma'; '-' = 'minus'; '/' = 'slash'; '\' = 'backslash'
        ';' = 'semicolon'; ':' = 'shift+semicolon'; '_' = 'shift+minus' }
    foreach ($ch in $Text.ToCharArray()) {
        $s = [string]$ch
        if ($punct.ContainsKey($s)) { Send-VmKey $punct[$s] }
        elseif ([char]::IsUpper($ch)) { Send-VmKey "shift+$s" }
        else { Send-VmKey $s }
        Start-Sleep -Milliseconds $GapMs
    }
}

function Send-VmClick {
    <#
    .SYNOPSIS
    Moves the VM's virtual mouse to a point in guest screen pixels and clicks the left button, or with
    -Count 2 double-clicks it.
    #>
    param([Parameter(Mandatory)][int]$X, [Parameter(Mandatory)][int]$Y, [int]$Button = 1, [int]$Count = 1)
    $mouse = Get-VmMouse
    $r = Invoke-CimMethod -InputObject $mouse -MethodName SetAbsolutePosition -Arguments @{ horizontalPosition = $X; verticalPosition = $Y }
    if ($r.ReturnValue -ne 0) { throw "SetAbsolutePosition returned $($r.ReturnValue)" }
    Start-Sleep -Milliseconds 120
    for ($i = 0; $i -lt $Count; $i++) {
        $r = Invoke-CimMethod -InputObject $mouse -MethodName ClickButton -Arguments @{ buttonIndex = [uint16]$Button }
        if ($r.ReturnValue -ne 0) { throw "ClickButton returned $($r.ReturnValue)" }
    }
}

function Send-VmDrag {
    <#
    .SYNOPSIS
    Drags with the VM's virtual mouse from one point in guest screen pixels to another, in steps, with the
    left button down.
    #>
    param([Parameter(Mandatory)][int]$X, [Parameter(Mandatory)][int]$Y, [Parameter(Mandatory)][int]$ToX,
        [Parameter(Mandatory)][int]$ToY, [int]$Steps = 12)
    $mouse = Get-VmMouse
    $move = {
        param($px, $py)
        $r = Invoke-CimMethod -InputObject $mouse -MethodName SetAbsolutePosition -Arguments @{ horizontalPosition = [int]$px; verticalPosition = [int]$py }
        if ($r.ReturnValue -ne 0) { throw "SetAbsolutePosition returned $($r.ReturnValue)" }
    }
    & $move $X $Y
    Start-Sleep -Milliseconds 120
    $r = Invoke-CimMethod -InputObject $mouse -MethodName PressButton -Arguments @{ buttonIndex = [uint16]1 }
    if ($r.ReturnValue -ne 0) { throw "PressButton returned $($r.ReturnValue)" }
    try {
        for ($i = 1; $i -le $Steps; $i++) {
            & $move ($X + ($ToX - $X) * $i / $Steps) ($Y + ($ToY - $Y) * $i / $Steps)
            Start-Sleep -Milliseconds 40
        }
    }
    finally {
        $r = Invoke-CimMethod -InputObject $mouse -MethodName ReleaseButton -Arguments @{ buttonIndex = [uint16]1 }
    }
    if ($r.ReturnValue -ne 0) { throw "ReleaseButton returned $($r.ReturnValue)" }
}

# ---------------------------------------------------------------- looking at the guest's screen

function Save-VmThumbnail {
    <#
    .SYNOPSIS
    Saves the VM's screen as a 24-bit BMP through Hyper-V's thumbnail call: no window, the guest only.
    #>
    param([Parameter(Mandatory)][string]$Path, [int]$Width = 1280, [int]$Height = 720)
    $svc = Get-CimInstance -Namespace root\virtualization\v2 -ClassName Msvm_VirtualSystemManagementService
    $cs = Get-VmComputerSystem
    $vssd = Get-CimAssociatedInstance -InputObject $cs -ResultClassName Msvm_VirtualSystemSettingData |
        Where-Object { $_.VirtualSystemType -eq 'Microsoft:Hyper-V:System:Realized' } | Select-Object -First 1
    $r = Invoke-CimMethod -InputObject $svc -MethodName GetVirtualSystemThumbnailImage -Arguments @{
        TargetSystem = $vssd; WidthPixels = [uint16]$Width; HeightPixels = [uint16]$Height }
    if ($r.ReturnValue -ne 0) { throw "GetVirtualSystemThumbnailImage returned $($r.ReturnValue)" }
    if (-not ('ReaderVm.Rgb565' -as [type])) {
        Add-Type -TypeDefinition @'
namespace ReaderVm {
public static class Rgb565 {
    // Hyper-V's thumbnail is RGB565, little-endian, top row first; a BMP of 24 bits, top-down.
    public static byte[] ToBmp(byte[] src, int w, int h) {
        int row = (w * 3 + 3) & ~3;
        var bmp = new byte[54 + row * h];
        System.BitConverter.GetBytes((ushort)0x4D42).CopyTo(bmp, 0);
        System.BitConverter.GetBytes(bmp.Length).CopyTo(bmp, 2);
        System.BitConverter.GetBytes(54).CopyTo(bmp, 10);
        System.BitConverter.GetBytes(40).CopyTo(bmp, 14);
        System.BitConverter.GetBytes(w).CopyTo(bmp, 18);
        System.BitConverter.GetBytes(-h).CopyTo(bmp, 22);
        System.BitConverter.GetBytes((ushort)1).CopyTo(bmp, 26);
        System.BitConverter.GetBytes((ushort)24).CopyTo(bmp, 28);
        for (int y = 0; y < h; y++) {
            int o = 54 + y * row;
            for (int x = 0; x < w; x++) {
                int i = (y * w + x) * 2;
                int p = src[i] | (src[i + 1] << 8);
                bmp[o++] = (byte)((p & 0x1F) * 255 / 31);
                bmp[o++] = (byte)(((p >> 5) & 0x3F) * 255 / 63);
                bmp[o++] = (byte)(((p >> 11) & 0x1F) * 255 / 31);
            }
        }
        return bmp;
    }
}
}
'@
    }
    [IO.File]::WriteAllBytes($Path, [ReaderVm.Rgb565]::ToBmp([byte[]]$r.ImageData, $Width, $Height))
}

Export-ModuleMember -Function Get-ReaderVmConfig, Write-HarnessLog, Enter-TimingLock, Exit-TimingLock,
    Test-TimingLockBudget, Use-TimingLock, Get-ReaderVm, Start-ReaderVmBurst, Stop-ReaderVmBurst,
    Wait-ReaderVmHeartbeat, Get-ReaderCredential, Get-ReaderSession, Invoke-Guest, Invoke-GuestDesktop,
    Wait-GuestDesktopJob, Get-GuestTimeMs, Write-GuestMark, Get-VmComputerSystem, Get-VmKeyboard, Get-VmMouse,
    ConvertTo-VirtualKey, Send-VmKey, Send-VmText, Send-VmClick, Send-VmDrag, Save-VmThumbnail, Reset-ReaderGuest, Get-GuestAudioPeakDb,
    Get-GuestUptimeMinutes
