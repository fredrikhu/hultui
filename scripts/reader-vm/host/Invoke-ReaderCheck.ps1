<#
.SYNOPSIS
Runs reader checks in the reader VM, in NVDA, Narrator or both, and asserts what they said.
docs/plans/24-reader-vm.md, sections 4 and 5.

.DESCRIPTION
For each run: takes the timing lock, restores the VM to its "ready" checkpoint, copies the published apps
in, makes the fixtures, then for each check and reader starts the reader, a recording and the app, sends
each step's keys or click to the VM's virtual keyboard or mouse, and waits for the reader to finish. Speech
is cut into steps by marks written with the guest's clock. After the VM is paused and the lock released,
Narrator's audio is transcribed (the lock taken again, once for all the checks) and every step is asserted.

A check whose app loses the foreground to another program is started once more; one that loses it again
fails, with that program's name.

Writes D:\HultUI-ReaderVM\runs\<run>\result.json and report.md. Exit code 0 when every check passed.

.EXAMPLE
pwsh -File scripts/reader-vm/host/Invoke-ReaderCheck.ps1 -Checks known-good, round22-first-character -Reader both
#>
param(
    [Parameter(Mandatory)][string[]]$Checks,
    [string[]]$Only,          # check names within the files (comma-separated), to run part of a file
    [string]$RepeatsFrom,     # a run whose repeats.json gives Narrator NVDA's press counts (a Narrator-only run)
    [ValidateSet('nvda', 'narrator', 'both')][string]$Reader = 'both',
    [string]$Build,
    [string]$RunName = ('{0:yyyyMMdd-HHmmss}' -f (Get-Date)),
    [switch]$Record,
    [switch]$DebugNvda,       # nvda.log then tells what NVDA does with each UI Automation event, and why it drops one
    [switch]$NoRestore,
    [switch]$KeepRunning
)
$ErrorActionPreference = 'Stop'
Import-Module (Join-Path $PSScriptRoot 'ReaderVm.psm1') -Force
Import-Module (Join-Path $PSScriptRoot 'ReaderSpeech.psm1') -Force
$c = Get-ReaderVmConfig
$checksDir = Join-Path $PSScriptRoot '..\checks'
$runDir = Join-Path $c.Runs $RunName
New-Item -ItemType Directory -Force -Path $runDir | Out-Null

# --- what to run ----------------------------------------------------------------------------------------
$Checks = @($Checks | ForEach-Object { $_ -split ',' } | ForEach-Object Trim | Where-Object { $_ })   # pwsh -File passes "a,b" as one string
$checkList = foreach ($name in $Checks) {
    $path = if (Test-Path $name) { $name } else { Join-Path $checksDir "$name.json" }
    $doc = Get-Content $path -Raw | ConvertFrom-Json
    foreach ($ch in @($doc.checks)) { $ch }    # a file holds one or more checks
}
$Only = @($Only | ForEach-Object { $_ -split ',' } | ForEach-Object Trim | Where-Object { $_ })
if ($Only.Count) {
    $checkList = @($checkList | Where-Object { $_.name -in $Only })
    if (-not $checkList.Count) { throw "no check named $($Only -join ', ')" }
}
if (-not $Build) {
    $Build = (Get-ChildItem $c.Build -Filter 'apps-*.tar' | Sort-Object LastWriteTime -Descending | Select-Object -First 1).BaseName -replace '^apps-', ''
}
$pack = Join-Path $c.Build "apps-$Build.tar"
if (-not (Test-Path $pack)) { throw "no published apps at $($pack); run Publish-GuestApps.ps1" }
$manifest = Get-Content (Join-Path $c.Build "apps-$Build.json") -Raw | ConvertFrom-Json

$appDefs = @{
    junction = @{ Exe = $manifest.exe.junction; Env = @{ XDG_CONFIG_HOME = 'C:\fixtures\config' }; Args = @() }
    meridian = @{ Exe = $manifest.exe.meridian; Env = @{ XDG_CONFIG_HOME = 'C:\fixtures\config' }; Args = @() }
    fluent   = @{ Exe = $manifest.exe.fluent; Env = @{}; Args = @() }
    walk     = @{ Exe = $manifest.exe.walk; Env = @{}; Args = @() }
    # The same page in a Godot game, and the sample game (docs/GODOT.md). On ANGLE: the VM has no graphics card.
    'walk-godot' = @{ Exe = $manifest.exe.'walk-godot'; Env = @{}; Args = @('--rendering-driver', 'opengl3_angle') }
    # Godot's own controls, no HultUI, to compare with.
    'godot-native' = @{ Exe = $manifest.exe.'walk-godot'; Env = @{}; Args = @('--rendering-driver', 'opengl3_angle', '--', 'native') }
    coinfield = @{ Exe = $manifest.exe.coinfield; Env = @{}
                   Args = @('--rendering-method', 'gl_compatibility', '--rendering-driver', 'opengl3_angle') }
    # The terminal sample on its own demo shell, whose output is the same every time.
    terminal = @{ Exe = $manifest.exe.terminal; Env = @{}; Args = @('--demo') }
    # On an assembly every Windows has: 8 namespaces, 11 edges.
    lattice  = @{ Exe = $manifest.exe.lattice; Env = @{}; Args = @('C:\Windows\Microsoft.NET\Framework64\v4.0.30319\Microsoft.Activities.Build.dll') }
    # The native reference (guest\native-reference.ps1): Windows Forms in Windows PowerShell 5.1, no HultUI.
    native   = @{ Exe = 'C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe'; Env = @{}
                  Args = @('-NoProfile', '-STA', '-ExecutionPolicy', 'Bypass', '-File', 'C:\harness\native-reference.ps1') }
    # The plain Win32 reference (guest\win32-reference.ps1): the system's own EDIT and menu bar, no framework.
    win32    = @{ Exe = 'C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe'; Env = @{}
                  Args = @('-NoProfile', '-STA', '-ExecutionPolicy', 'Bypass', '-File', 'C:\harness\win32-reference.ps1') }
    # The WPF reference (guest\wpf-reference.ps1): WPF's own UIA providers, a TextBox with the Text pattern.
    wpf      = @{ Exe = 'C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe'; Env = @{}
                  Args = @('-NoProfile', '-STA', '-ExecutionPolicy', 'Bypass', '-File', 'C:\harness\wpf-reference.ps1') }
    # The native tables (guest\table-reference.ps1): WPF's list with columns, its data grid, and the Open dialog's files.
    'table-list'  = @{ Exe = 'C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe'; Env = @{}
                       Args = @('-NoProfile', '-STA', '-ExecutionPolicy', 'Bypass', '-File', 'C:\harness\table-reference.ps1', 'list') }
    'table-grid'  = @{ Exe = 'C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe'; Env = @{}
                       Args = @('-NoProfile', '-STA', '-ExecutionPolicy', 'Bypass', '-File', 'C:\harness\table-reference.ps1', 'grid') }
    'table-files' = @{ Exe = 'C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe'; Env = @{}
                       Args = @('-NoProfile', '-STA', '-ExecutionPolicy', 'Bypass', '-File', 'C:\harness\table-reference.ps1', 'files') }
    # Native windows with nothing focused (guest\nofocus-reference.ps1): Windows Forms, WPF and plain Win32.
    'nofocus-forms' = @{ Exe = 'C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe'; Env = @{}
                         Args = @('-NoProfile', '-STA', '-ExecutionPolicy', 'Bypass', '-File', 'C:\harness\nofocus-reference.ps1', 'forms') }
    'nofocus-wpf'   = @{ Exe = 'C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe'; Env = @{}
                         Args = @('-NoProfile', '-STA', '-ExecutionPolicy', 'Bypass', '-File', 'C:\harness\nofocus-reference.ps1', 'wpf') }
    'nofocus-win32' = @{ Exe = 'C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe'; Env = @{}
                         Args = @('-NoProfile', '-STA', '-ExecutionPolicy', 'Bypass', '-File', 'C:\harness\nofocus-reference.ps1', 'win32') }
    # The terminal references (guest\console-reference.ps1): one small shell in the console host's window and in Windows Terminal's.
    conhost  = @{ Exe = 'C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe'; Env = @{}
                  Args = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', 'C:\harness\console-reference.ps1', 'console') }
    wt       = @{ Exe = 'C:\Users\reader\AppData\Local\Microsoft\WindowsApps\wt.exe'; Env = @{}; WindowOf = 'WindowsTerminal'
                  Args = @('powershell.exe', '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', 'C:\harness\console-reference.ps1', 'shell') }
    # An app in the tray (guest\tray-app), and the same in Windows Forms with the system's menu (guest\tray-reference.ps1).
    tray     = @{ Exe = $manifest.exe.tray; Env = @{}; Args = @() }
    'tray-native' = @{ Exe = 'C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe'; Env = @{}
                       Args = @('-NoProfile', '-STA', '-ExecutionPolicy', 'Bypass', '-File', 'C:\harness\tray-reference.ps1') }
    # The WinUI reference (guest\winui-reference): Windows' own XAML controls with heading levels.
    winui    = @{ Exe = $manifest.exe.winui; Env = @{}; Args = @() }
    # Its form: labelled, required and invalid fields.
    'winui-form' = @{ Exe = $manifest.exe.winui; Env = @{}; Args = @('--form') }
    # Its texts that can be selected.
    'winui-text' = @{ Exe = $manifest.exe.winui; Env = @{}; Args = @('--text') }
}

$script:QuietDb = -45    # quieter than this is silence (the transcript's gate too)

function Q([string]$s) { "'" + $s.Replace("'", "''") + "'" }   # a PowerShell single-quoted literal

function Get-Field($obj, [string]$name, $default) {
    if ($null -ne $obj -and $obj.PSObject.Properties[$name]) { return $obj.$name } else { return $default }
}

function Get-GuestSpeechState {
    Invoke-Guest -Script {
        $now = [DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()
        $f = 'C:\harness\out\nvda-speech.jsonl'
        $last = 0
        if (Test-Path $f) {
            $l = @(Get-Content $f -Tail 30 | Where-Object { $_ } | ForEach-Object { $_ | ConvertFrom-Json } |
                Where-Object { $_.kind -in 'speak', 'synth' } | Select-Object -Last 1)
            if ($l.Count) { $last = [int64]$l[0].t }
        }
        [pscustomobject]@{ Now = $now; Last = $last }
    }
}

function Wait-ReaderQuiet {
    param([string]$ReaderName, [int64]$MarkT, $Step, [int]$DefaultWait)
    $minMs = [int](Get-Field $Step 'waitMs' $DefaultWait)
    $quietMs = [int](Get-Field $Step 'quietMs' 1200)
    $start = Get-Date
    if ($ReaderName -eq 'narrator') {
        # Narrator's own text is not known until the transcript: wait until the cable has been quiet for
        # quietMs (the recorder's live audio), at most maxWaitMs. Narrator is slower than NVDA.
        $maxMs = [int](Get-Field $Step 'maxWaitMs' 20000)
        Start-Sleep -Milliseconds ([math]::Max($minMs, 1000))
        $lastLen = -1; $sameSince = $null
        while (((Get-Date) - $start).TotalMilliseconds -lt $maxMs) {
            $a = Get-GuestAudioPeakDb -LastMs $quietMs
            if ($a.Db -lt $script:QuietDb) { return }
            # No new audio at all for quietMs: the cable has stopped, so the reader is silent.
            if ($a.Length -ne $lastLen) { $lastLen = $a.Length; $sameSince = Get-Date }
            elseif (((Get-Date) - $sameSince).TotalMilliseconds -ge $quietMs) { return }
            Start-Sleep -Milliseconds 300
        }
        Write-HarnessLog "  narrator still speaking after $maxMs ms"
        return
    }
    $maxMs = [int](Get-Field $Step 'maxWaitMs' 10000)
    Start-Sleep -Milliseconds $minMs
    while (((Get-Date) - $start).TotalMilliseconds -lt $maxMs) {
        $s = Get-GuestSpeechState
        if ($s.Now - [math]::Max($s.Last, $MarkT) -ge $quietMs) { return }
        Start-Sleep -Milliseconds 250
    }
}

function Invoke-StepInput {
    param($Step, $AppInfo, [string]$ReaderName)
    $gap = [int](Get-Field $Step 'keyGapMs' 350)
    # A reader's own command differs by reader: "nvdaKeys" or "narratorKeys" replaces "keys" for that reader.
    # (A function returning an empty array returns nothing: filter, so no empty key is sent.)
    $keys = @(Get-Field $Step "$($ReaderName)Keys" (Get-Field $Step 'keys' $null)) | Where-Object { $_ }
    foreach ($k in @($keys)) { Send-VmKey $k; Start-Sleep -Milliseconds $gap }
    $text = Get-Field $Step 'type' $null
    if ($text) { Send-VmText $text -GapMs ([int](Get-Field $Step 'typeGapMs' 600)) }
    $click = Get-Field $Step 'click' $null
    if ($click) {
        $x = [int]$click.x; $y = [int]$click.y
        if ((Get-Field $click 'of' 'window') -eq 'window') { $x += $AppInfo.rect.left; $y += $AppInfo.rect.top }
        Send-VmClick -X $x -Y $y
    }
}

function Get-GuestSpeechSince {
    # NVDA's spoken text since a guest time, joined (the speech spy's "speak" records).
    param([int64]$Since)
    $recs = Invoke-Guest -ArgumentList $Since -Script {
        param($since)
        $f = 'C:\harness\out\nvda-speech.jsonl'
        if (Test-Path $f) {
            Get-Content $f -Tail 200 | Where-Object { $_ } | ForEach-Object { $_ | ConvertFrom-Json } |
                Where-Object { $_.kind -eq 'speak' -and [int64]$_.t -ge $since }
        }
    }
    Join-NvdaSpeech @($recs) 'speak'
}

# How many times a "repeatUntil" step pressed its keys in NVDA, by check and step: Narrator, which has
# no live text, presses them as many times. NVDA runs a check before Narrator does.
$script:Repeats = @{}
if ($RepeatsFrom) {
    $rf = Join-Path (Join-Path $c.Runs $RepeatsFrom) 'repeats.json'
    (Get-Content $rf -Raw | ConvertFrom-Json).PSObject.Properties | ForEach-Object { $script:Repeats[$_.Name] = [int]$_.Value }
}

function Get-RepeatId($Check, $Step) { "$($Check.name)/$($Step.name)" }

function Assert-RepeatCounts {
    # Narrator cannot count for itself, and a wrong count puts it somewhere else than the check says: a run that
    # would come to such a step in Narrator with no count of NVDA's is refused before the VM starts.
    $known = [System.Collections.Generic.HashSet[string]]::new([string[]]@($script:Repeats.Keys))
    $missing = foreach ($ch in $checkList) {
        foreach ($rd in (& $readersOf $ch)) {
            foreach ($st in @($ch.steps | Where-Object { (Get-Field $_ 'repeatUntil' $null) -and $rd -in @(Get-Field $_ 'readers' @('nvda', 'narrator')) })) {
                $id = Get-RepeatId $ch $st
                if ($rd -eq 'nvda') { [void]$known.Add($id) } elseif (-not $known.Contains($id)) { $id }
            }
        }
    }
    if ($missing) { throw "Narrator needs NVDA's press count for $(@($missing) -join ', '): use -Reader both, or -RepeatsFrom <a run that had NVDA>" }
}

function Invoke-RepeatedStep {
    <#
    A step whose key path has an unknown length, such as Tab to a button: { "keys": ["Tab"],
    "repeatUntil": { "says": "add self-managed host", "max": 12 } }. In NVDA it presses the keys until
    NVDA says the phrase (or max); in Narrator as many times as NVDA needed (Assert-RepeatCounts has made
    sure that there is a count).
    #>
    param($Check, $Step, $AppInfo, [string]$ReaderName)
    $until = $Step.repeatUntil
    $max = [int](Get-Field $until 'max' 10)
    $id = Get-RepeatId $Check $Step
    if ($ReaderName -eq 'nvda') {
        for ($n = 1; $n -le $max; $n++) {
            $t = Get-GuestTimeMs
            Invoke-StepInput -Step $Step -AppInfo $AppInfo -ReaderName $ReaderName
            Wait-ReaderQuiet -ReaderName $ReaderName -MarkT $t -Step $Step -DefaultWait 800
            $heard = ConvertTo-SpeechTokens (Get-GuestSpeechSince $t)
            if (Find-Phrase -Tokens $heard -Phrase $until.says) { break }
        }
        $script:Repeats[$id] = [math]::Min($n, $max)
        Write-HarnessLog "  $id took $($script:Repeats[$id]) presses in NVDA"
    }
    else {
        for ($n = 1; $n -le $script:Repeats[$id]; $n++) {
            Invoke-StepInput -Step $Step -AppInfo $AppInfo -ReaderName $ReaderName
            Start-Sleep -Milliseconds ([int](Get-Field $Step 'repeatGapMs' 1500))
        }
    }
}

function Get-ForegroundLoss {
    # The first window of another process that had the foreground since a guest time (guest\foreground.ps1 writes
    # each change down), or $null: the keys of a check all go to its app. The one in front at that time counts.
    # -Also: processes that the check goes to on purpose.
    param([int]$AppPid, [int64]$Since, [string[]]$Also = @())
    $recs = @(Invoke-Guest {
        $f = 'C:\harness\out\foreground.jsonl'
        if (Test-Path $f) { Get-Content $f -Encoding UTF8 | Where-Object { $_ } | ForEach-Object { $_ | ConvertFrom-Json } }
    })
    if (-not $recs.Count) { throw 'the foreground log is empty: guest\foreground.ps1 did not run' }
    $before = @($recs | Where-Object { $_.t -lt $Since } | Select-Object -Last 1)
    $before + @($recs | Where-Object { $_.t -ge $Since }) | Where-Object { $_.pid -ne $AppPid -and $_.process -notin $Also } | Select-Object -First 1
}

function Invoke-OneCheck {
    <#
    Runs one check in one reader. Returns @{ Dir; Lost }: the folder of its files, and the window that took the
    foreground from the app ($null when none did).
    #>
    param($Check, [string]$ReaderName)
    $dir = Join-Path $runDir ("{0}-{1}" -f $Check.name, $ReaderName)
    New-Item -ItemType Directory -Force -Path $dir | Out-Null
    $lost = $null
    Write-HarnessLog "check $($Check.name) in $ReaderName"
    $app = $appDefs[$Check.app]
    $wantVideo = $Record -or ($ReaderName -eq 'narrator') -or @($Check.steps | Where-Object { Get-Field (Get-Field $_ 'expect' $null) 'judgment' $null }).Count -gt 0

    Invoke-Guest { Get-ChildItem 'C:\harness\out' -File | Remove-Item -Force }
    $nvdaIni = @(Get-Field $Check 'nvdaIni' $null | Where-Object { $_ }) -join "`n"
    $started = @(); $recorderPids = @()
    try {
        $r = Invoke-GuestDesktop -ScriptText "(Start-Process powershell.exe -ArgumentList '-NoProfile -ExecutionPolicy Bypass -File C:\harness\foreground.ps1' -WindowStyle Hidden -PassThru).Id"
        $started += [int]($r.Out.Trim())
        # The recorder before Narrator, so the wait for Narrator's start-up speech can hear it; the reader
        # before the app, so the app's window is announced as it appears.
        if ($wantVideo) {
            $r = Invoke-GuestDesktop -ScriptText ". C:\harness\desktop.ps1; Start-GuestRecorder"
            $recorderPids = @($r.Out.Trim().Split(',') | ForEach-Object { [int]$_ }); $started += $recorderPids
            Start-Sleep -Seconds 2
        }
        if ($ReaderName -eq 'nvda') {
            if ($DebugNvda) {
                Invoke-Guest {
                    $f = 'C:\Users\reader\AppData\Roaming\nvda\nvda.ini'
                    $ini = [IO.File]::ReadAllText($f) -replace 'loggingLevel = IO', 'loggingLevel = DEBUG'
                    if ($ini -notmatch '\[debugLog\]') { $ini += "`n[debugLog]`n`tUIA = True`n`tevents = True`n" }
                    [IO.File]::WriteAllText($f, $ini)
                }
            }
            # A check's own "nvdaIni": lines added to NVDA's settings, for that check alone.
            if ($nvdaIni) {
                Invoke-Guest -ArgumentList $nvdaIni -Script {
                    param($lines)
                    $f = 'C:\Users\reader\AppData\Roaming\nvda\nvda.ini'
                    Copy-Item $f "$f.before" -Force
                    [IO.File]::AppendAllText($f, "`n$lines`n")
                }
            }
            $r = Invoke-GuestDesktop -ScriptText "(Start-Process 'C:\Program Files\NVDA\nvda.exe' -PassThru).Id"
            $readerPid = [int]($r.Out.Trim()); $started += $readerPid
            $deadline = (Get-Date).AddSeconds(60)
            do {
                Start-Sleep -Milliseconds 500
                $up = Invoke-Guest { (Test-Path 'C:\harness\out\nvda-speech.jsonl') -and (Select-String -Path 'C:\harness\out\nvda-speech.jsonl' -Pattern '"spy-start"' -Quiet) }
            } while (-not $up -and (Get-Date) -lt $deadline)
            if (-not $up) { throw 'NVDA started but the speech spy did not' }
            Start-Sleep -Seconds 3
        }
        else {
            $r = Invoke-GuestDesktop -ScriptText "(Start-Process 'C:\Windows\System32\Narrator.exe' -PassThru).Id"
            $readerPid = [int]($r.Out.Trim()); $started += $readerPid
            # Narrator's start-up speech (and a first-run tip, every run, as the checkpoint is its first
            # start) finishes before the app starts.
            Wait-ReaderQuiet -ReaderName 'narrator' -MarkT 0 -Step ([pscustomobject]@{ waitMs = 4000; quietMs = 2500; maxWaitMs = 45000 }) -DefaultWait 4000
        }
        # A check's own "env" (such as another fixture settings folder) goes over the app's.
        $envAll = @{} + $app.Env
        $own = Get-Field $Check 'env' $null
        if ($own) { foreach ($p in $own.PSObject.Properties) { $envAll[$p.Name] = [string]$p.Value } }
        $envText = ($envAll.GetEnumerator() | ForEach-Object { "$($_.Key) = $(Q $_.Value)" }) -join '; '
        $argText = ($app.Args | ForEach-Object { Q $_ }) -join ', '
        $exe = if ([IO.Path]::IsPathRooted($app.Exe)) { $app.Exe } else { "C:\apps\$Build\$($app.Exe)" }
        # The launch step starts before the app does: a window is read as it comes to the front, which is
        # before Start-GuestApp returns, and those words belonged to no step.
        $null = Write-GuestMark 'launch'
        $r = Invoke-GuestDesktop -TimeoutSec 120 -ScriptText ". C:\harness\desktop.ps1; Start-GuestApp -Exe $(Q $exe) -ArgumentList @($argText) -Environment @{ $envText } -WindowOf $(Q ([string]$app.WindowOf))"
        if ($r.ExitCode -ne 0) { throw "app start failed: $($r.Err)" }
        $appInfo = $r.Out.Trim() | ConvertFrom-Json
        $started += [int]$appInfo.pid
        $appInfo | ConvertTo-Json -Compress | Set-Content (Join-Path $dir 'app.json')

        $t = Get-GuestTimeMs
        Wait-ReaderQuiet -ReaderName $ReaderName -MarkT $t -Step ([pscustomobject]@{ waitMs = [int](Get-Field $Check 'settleMs' 6000) }) -DefaultWait 6000
        Save-VmThumbnail -Path (Join-Path $dir 'launch.bmp')
        $launchT = $t
        # No step has pressed anything yet, so here even a check with "alsoInFront" has only its app in front.
        $lost = Get-ForegroundLoss -AppPid $appInfo.pid -Since $launchT
        $i = 0
        foreach ($step in @(if (-not $lost) { $Check.steps })) {
            $i++
            # A step for one reader only (a reader's own command) is skipped, with no mark, for the other.
            if ($ReaderName -notin @(Get-Field $step 'readers' @('nvda', 'narrator'))) { continue }
            $t = Write-GuestMark $step.name
            if (Get-Field $step 'repeatUntil' $null) {
                Invoke-RepeatedStep -Check $Check -Step $step -AppInfo $appInfo -ReaderName $ReaderName
                if ($ReaderName -eq 'narrator') { Wait-ReaderQuiet -ReaderName $ReaderName -MarkT $t -Step $step -DefaultWait 1500 }
            }
            else {
                Invoke-StepInput -Step $step -AppInfo $appInfo -ReaderName $ReaderName
                Wait-ReaderQuiet -ReaderName $ReaderName -MarkT $t -Step $step -DefaultWait 1500
            }
            if (Get-Field $step 'shot' $false) { Save-VmThumbnail -Path (Join-Path $dir ('step{0:d2}.bmp' -f $i)) }
            # An Inspect-style dump of the focused element and its ancestors (guest\uia-dump.ps1), after the
            # step's speech: it moves nothing, so it adds nothing to the step's speech.
            if (Get-Field $step 'dump' $false) {
                $r = Invoke-GuestDesktop -TimeoutSec 90 -ScriptText '& C:\harness\uia-dump.ps1'
                ($r.Out, $r.Err | Where-Object { $_ }) -join "
" | Set-Content (Join-Path $dir ('step{0:d2}-{1}-uia.txt' -f $i, $step.name))
            }
            # The whole window's control view: each element's type, name, heading level and text styles.
            if (Get-Field $step 'dumpTree' $false) {
                $r = Invoke-GuestDesktop -TimeoutSec 90 -ScriptText '& C:\harness\uia-dump.ps1 -Tree'
                ($r.Out, $r.Err | Where-Object { $_ }) -join "
" | Set-Content (Join-Path $dir ('step{0:d2}-{1}-tree.txt' -f $i, $step.name))
            }
        }
        $null = Write-GuestMark 'end'
        if (-not $lost) { $lost = Get-ForegroundLoss -AppPid $appInfo.pid -Since $launchT -Also @(Get-Field $Check 'alsoInFront' @()) }
        Start-Sleep -Milliseconds 800
    }
    finally {
        # Stop what this check started, by PID: the recorder first with Ctrl+C (so its file is whole), NVDA
        # by its own quit switch.
        if ($recorderPids.Count) {
            try { $r = Invoke-GuestDesktop -TimeoutSec 60 -ScriptText ". C:\harness\desktop.ps1; Stop-GuestRecorder -Id $($recorderPids -join ',')"; Write-HarnessLog "  recorder $($r.Out.Trim())" } catch { }
        }
        if ($ReaderName -eq 'nvda') {
            try { $null = Invoke-GuestDesktop -TimeoutSec 30 -ScriptText "& 'C:\Program Files\NVDA\nvda.exe' -q" } catch { }
            Start-Sleep -Seconds 2
        }
        Invoke-Guest -ArgumentList (, [int[]]$started) -Script {
            param($ids)
            foreach ($i in ($ids | Sort-Object -Descending)) { if (Get-Process -Id $i -ErrorAction SilentlyContinue) { Stop-Process -Id $i -Force } }
        }
        if ($ReaderName -eq 'nvda' -and $nvdaIni) {
            # After NVDA has ended: it writes its settings as it goes.
            Invoke-Guest {
                $f = 'C:\Users\reader\AppData\Roaming\nvda\nvda.ini'
                if (Test-Path "$f.before") { Move-Item "$f.before" $f -Force }
            }
        }
        Start-Sleep -Seconds 1
        $s = Get-ReaderSession
        foreach ($f in Invoke-Guest { Get-ChildItem 'C:\harness\out' -File | ForEach-Object FullName }) {
            Copy-Item -FromSession $s -Path $f -Destination $dir -Force
        }
        if ($ReaderName -eq 'nvda') {
            try { Copy-Item -FromSession $s -Path 'C:\Users\reader\AppData\Local\Temp\nvda.log' -Destination $dir -Force -ErrorAction Stop } catch { }
        }
    }
    if ($lost) {
        $when = if ($lost.t -lt $launchT) { 'before the launch' } else { "$([math]::Round(($lost.t - $launchT) / 1000.0, 1)) s after the launch" }
        Write-HarnessLog "  the foreground went to $($lost.process) ($($lost.class), '$($lost.title)') $when"
    }
    return [pscustomobject]@{ Dir = $dir; Lost = $lost }
}

# --- the VM burst ----------------------------------------------------------------------------------------
$readersOf = {
    param($ch)
    $own = @(Get-Field $ch 'readers' @('nvda', 'narrator'))
    if ($Reader -eq 'both') { $own } else { @($own | Where-Object { $_ -eq $Reader }) }
}
Assert-RepeatCounts
$done = [System.Collections.Generic.List[object]]::new()
function Start-GuestRun {
    # The lock first: until it is ours, the VM may be another run's, and restoring takes its guest away.
    Enter-TimingLock -Who "reader-vm:run-$RunName"
    if (-not $NoRestore) {
        $vm = Get-ReaderVm
        if ($vm.State -eq 'Paused') { Stop-VM -VM $vm -TurnOff -Force }
        Restore-VMSnapshot -VMName $c.VmName -Name 'ready' -Confirm:$false
    }
    Start-ReaderVmBurst -Who "reader-vm:run-$RunName"
}
function Initialize-GuestRun {
    # The checkpoint's clock is old until Hyper-V's time sync catches up.
    $deadline = (Get-Date).AddSeconds(90)
    do {
        Start-Sleep -Seconds 2
        $skew = [math]::Abs((Get-GuestTimeMs) - [DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds())
    } while ($skew -gt 2000 -and (Get-Date) -lt $deadline)
    Write-HarnessLog "guest clock within $skew ms of the host"

    # Two things that take the foreground from the app: Narrator's "Narrator updates" dialog, marked seen, and
    # OneDrive's empty window, kept away by its policy (setup-guest.ps1 does both too; the first checkpoint predates it).
    Invoke-Guest -Script {
        $k = 'HKLM:\SOFTWARE\Policies\Microsoft\Windows\OneDrive'
        if (-not (Test-Path $k)) { New-Item $k -Force | Out-Null }
        New-ItemProperty -Path $k -Name 'DisableFileSyncNGSC' -Value 1 -PropertyType DWord -Force | Out-Null
        $k = 'HKCU:\Software\Microsoft\Narrator'
        if (-not (Test-Path $k)) { New-Item $k -Force | Out-Null }
        New-ItemProperty -Path $k -Name 'DiscoverabilityDialogRegistryReset' -Value 6 -PropertyType DWord -Force | Out-Null
        New-ItemProperty -Path $k -Name 'DiscoverabilityDialogDoneCount' -Value 1 -PropertyType DWord -Force | Out-Null
    }

    $s = Get-ReaderSession
    # The guest scripts as committed, over the checkpoint's copies (the agent itself stays as it is).
    foreach ($g in 'desktop.ps1', 'foreground.ps1', 'fixtures.ps1', 'native-reference.ps1', 'win32-reference.ps1', 'wpf-reference.ps1', 'console-reference.ps1', 'table-reference.ps1', 'nofocus-reference.ps1', 'tray-reference.ps1', 'uia-dump.ps1') {
        Copy-Item -ToSession $s -Path (Join-Path $PSScriptRoot "..\guest\$g") -Destination "C:\harness\$g" -Force
    }
    Copy-Item -ToSession $s -Path $pack -Destination "C:\harness\apps-$Build.tar" -Force
    Invoke-Guest -ArgumentList $Build -Script {
        param($b)
        New-Item -ItemType Directory -Force -Path "C:\apps\$b" | Out-Null
        & tar.exe -xf "C:\harness\apps-$b.tar" -C "C:\apps\$b"
        Remove-Item "C:\harness\apps-$b.tar"
        & C:\harness\fixtures.ps1
    } | ForEach-Object { Write-HarnessLog "  $_" }

    # NVDA's desktop numpad commands need NumLock off; a checkpoint keeps whatever it had.
    $nl = (Invoke-GuestDesktop -ScriptText '[Console]::NumberLock').Out.Trim()
    if ($nl -eq 'True') { Send-VmKey 'NumLock'; Write-HarnessLog 'NumLock was on: turned off' }
}

# The unactivated evaluation shuts down an hour after boot (plan 24, 9): past this much guest time a
# check starts from "ready" again.
$maxGuestMinutes = 45
try {
    Start-GuestRun
    Initialize-GuestRun
    foreach ($ch in $checkList) {
        foreach ($rd in (& $readersOf $ch)) {
            if (Test-TimingLockBudget) {
                Stop-ReaderVmBurst
                Start-GuestRun
                # Another run may have had the VM meanwhile, so this one's apps are copied in again.
                if (-not $NoRestore) { Initialize-GuestRun }
            }
            $up = Get-GuestUptimeMinutes
            if ($up -gt $maxGuestMinutes) {
                Write-HarnessLog "guest up $up min: restoring ready (the license monitor's hour)"
                Reset-ReaderGuest
                Initialize-GuestRun
                $up = Get-GuestUptimeMinutes
            }
            Write-HarnessLog "guest up $up min"
            $one = Invoke-OneCheck -Check $ch -ReaderName $rd
            if ($one.Lost) {
                Write-HarnessLog "  starting $($ch.name) in $rd again"
                Move-Item $one.Dir ('{0}-lost-{1:HHmmss}' -f $one.Dir, (Get-Date))
                $one = Invoke-OneCheck -Check $ch -ReaderName $rd
            }
            $done.Add([pscustomobject]@{ Check = $ch; Reader = $rd; Dir = $one.Dir; Lost = $one.Lost })
        }
    }
}
finally {
    # A run that never got the lock leaves the VM alone.
    if ($KeepRunning) { Exit-TimingLock } elseif (Test-TimingLockHeld) { Stop-ReaderVmBurst }
}

# --- speech per step, assertions -------------------------------------------------------------------------
try {
    $runs = foreach ($d in $done) {
        $marks = @(Get-Content (Join-Path $d.Dir 'marks.jsonl') | Where-Object { $_ } | ForEach-Object { $_ | ConvertFrom-Json })
        $speechByStep = @{}
        $own = @($d.Check.steps | Where-Object { $d.Reader -in @(Get-Field $_ 'readers' @('nvda', 'narrator')) })
        $toHear = @([pscustomobject]@{ name = 'launch'; expect = (Get-Field $d.Check 'launchExpect' $null) }) + $own
        if ($d.Reader -eq 'nvda') {
            $recs = @(Get-Content (Join-Path $d.Dir 'nvda-speech.jsonl') | Where-Object { $_ } | ForEach-Object { $_ | ConvertFrom-Json })
            for ($i = 0; $i -lt $marks.Count - 1; $i++) {
                $in = @($recs | Where-Object { $_.t -ge $marks[$i].t -and $_.t -lt $marks[$i + 1].t })
                $speechByStep[$marks[$i].step] = [pscustomobject]@{
                    speech = Join-NvdaSpeech $in 'speak'; synth = Join-NvdaSpeech $in 'synth'
                    cancels = @($in | Where-Object kind -eq 'cancel').Count; t0 = $marks[$i].t; t1 = $marks[$i + 1].t
                }
            }
        }
        else {
            # A step that only lacks a wanted phrase is transcribed again without Whisper's prompt, which can make it
            # write a line nobody said. The second text counts only when it is all the step wants.
            $wants = @{}
            foreach ($st in $toHear) { $wants[$st.name] = Merge-Expectation (Get-Field $st 'expect' $null) 'narrator' }
            $doubt = { param($step, $text) $wants.ContainsKey($step) -and (Test-OnlyMissing (Test-StepSpeech -Speech $text -Expect $wants[$step] -Fuzzy)) }.GetNewClosure()
            # The lock is taken at the first of the run's transcripts and kept for the others, for as long as a hold may last.
            if (Test-TimingLockBudget) { Exit-TimingLock }
            Enter-TimingLock -Who 'reader-vm:transcribe'
            $transcript = & (Join-Path $PSScriptRoot 'ConvertTo-Transcript.ps1') -RunDir $d.Dir -Doubt $doubt
            Write-HarnessLog "  transcribed $($d.Check.name): $(@($transcript).Count) steps"
            foreach ($tr in $transcript) {
                $text = $tr.text; $other = $tr.plain
                if ($tr.plain -and (Test-StepSpeech -Speech $tr.plain -Expect $wants[$tr.step] -Fuzzy).Pass) { $text = $tr.plain; $other = $tr.text }
                $speechByStep[$tr.step] = [pscustomobject]@{ speech = $text; otherTranscript = $other; maxVolumeDb = $tr.maxVolumeDb; t0 = $tr.t0; t1 = $tr.t1 }
            }
        }
        $steps = foreach ($st in $toHear) {
            $sp = $speechByStep[$st.name]
            $exp = Merge-Expectation (Get-Field $st 'expect' $null) $d.Reader
            $res = Test-StepSpeech -Speech ([string](Get-Field $sp 'speech' '')) -Expect $exp -Fuzzy:($d.Reader -eq 'narrator')
            [pscustomobject]@{
                name = $st.name; speech = (Get-Field $sp 'speech' ''); synth = (Get-Field $sp 'synth' $null)
                otherTranscript = (Get-Field $sp 'otherTranscript' $null); maxVolumeDb = (Get-Field $sp 'maxVolumeDb' $null); t0 = (Get-Field $sp 't0' $null); t1 = (Get-Field $sp 't1' $null)
                expect = $exp; pass = $res.Pass; failures = $res.Failures; judgment = $res.Judgment
            }
        }
        [pscustomobject]@{
            check = $d.Check.name; reader = $d.Reader; finding = (Get-Field $d.Check 'finding' $null)
            proves = (Get-Field $d.Check 'proves' $null); dir = $d.Dir
            foregroundLost = $d.Lost
            pass = (-not $d.Lost -and @($steps | Where-Object { -not $_.pass }).Count -eq 0); steps = @($steps)
        }
    }
}
finally { Exit-TimingLock }
$result = [pscustomobject]@{ run = $RunName; build = $Build; commit = $manifest.commit; finished = (Get-Date).ToString('o'); runs = @($runs) }
$result | ConvertTo-Json -Depth 8 | Set-Content (Join-Path $runDir 'result.json')
$script:Repeats | ConvertTo-Json | Set-Content (Join-Path $runDir 'repeats.json')

$md = [System.Text.StringBuilder]::new()
[void]$md.AppendLine("# Reader VM run $RunName").AppendLine().AppendLine("Apps at $($manifest.commit). Result: ``$runDir\result.json``.").AppendLine()
[void]$md.AppendLine('| Check | Reader | Finding | Proves | Result |').AppendLine('|---|---|---|---|---|')
foreach ($r in $runs) { [void]$md.AppendLine("| $($r.check) | $($r.reader) | $($r.finding) | $($r.proves) | $(if ($r.pass) { 'pass' } else { '**fail**' }) |") }
foreach ($r in $runs) {
    [void]$md.AppendLine().AppendLine("## $($r.check) in $($r.reader)").AppendLine()
    if ($r.foregroundLost) { [void]$md.AppendLine("**The foreground went to $($r.foregroundLost.process) ($($r.foregroundLost.class)), twice: its steps prove nothing.**").AppendLine() }
    foreach ($st in $r.steps) {
        $mark = if ($st.pass) { 'pass' } else { 'FAIL: ' + ($st.failures -join '; ') }
        $other = if ($st.otherTranscript) { ' (Whisper''s other transcript: "{0}")' -f $st.otherTranscript }
        [void]$md.AppendLine("- **$($st.name)**: ""$($st.speech)"" — $mark$(if ($st.judgment) { " (judgment: $($st.judgment))" })$other")
    }
}
$md.ToString() | Set-Content (Join-Path $runDir 'report.md')
Write-HarnessLog "report: $runDir\report.md"
foreach ($r in $runs) { Write-HarnessLog ("{0,-5} {1} in {2}" -f $(if ($r.pass) { 'pass' } else { 'FAIL' }), $r.check, $r.reader) }
exit ([int](@($runs | Where-Object { -not $_.pass }).Count -gt 0))
