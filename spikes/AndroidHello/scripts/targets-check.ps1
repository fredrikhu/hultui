# Plan 25 step 2.6 (docs/ELEMENTS.md, "Small targets"): the spike's small controls (`-e sample targets`),
# pressed by touch just outside their drawn box and just outside their 24 x 24.
#   pwsh spikes/AndroidHello/scripts/targets-check.ps1 [-Serial emulator-5554] [-Picture file.png]
param([string] $Serial = 'emulator-5554', [string] $Package = 'org.hultui.spike.androidhello', [string] $Picture)
$ErrorActionPreference = 'Stop'
$adb = "$env:LOCALAPPDATA\Android\Sdk\platform-tools\adb.exe"
$inv = [Globalization.CultureInfo]::InvariantCulture
function Adb { & $adb -s $Serial @args }
function Lines { @(Adb logcat -d -s HultUISpike:I | Where-Object { $_ -match 'HultUISpike' } | ForEach-Object { ($_ -split 'HultUISpike\s*:\s*', 2)[1] }) }
function Px([double] $dip) { [int][math]::Round($dip * $script:scale) }
$failed = 0
function Check([string] $what, [bool] $ok, [string] $detail) {
    if (-not $ok) { $script:failed++ }
    Write-Output ("{0}  {1}  {2}" -f ($(if ($ok) { 'PASS' } else { 'FAIL' })), $what, $detail)
}

# What the app logs for one touch: a tap, or with a second point a slow drag.
function Touch([double] $x, [double] $y, $x2 = $null, $y2 = $null) {
    $n = (Lines).Count
    if ($null -eq $x2) { Adb shell input tap (Px $x) (Px $y) } else { Adb shell input swipe (Px $x) (Px $y) (Px $x2) (Px $y2) 1500 }
    Start-Sleep -Milliseconds 900
    $all = Lines
    if ($all.Count -gt $n) { $all[$n..($all.Count - 1)] }
}

Adb shell am force-stop $Package
Adb logcat -c
$started = Adb shell am start -W -n "$Package/crc64ea9bba10985cac6f.MainActivity" -e sample targets 2>&1
if (-not ($started | Select-String 'Status: ok')) { throw "start failed: $started" }
Start-Sleep -Seconds 5

$lines = Lines
$scaleLine = $lines | Where-Object { $_ -match '^display scale' } | Select-Object -Last 1
if (-not $scaleLine) { throw "no geometry in logcat: $($lines -join "`n")" }
$scale = [double]::Parse(($scaleLine -replace '^display scale ([\d.]+).*', '$1'), $inv)
$box = @{}
foreach ($line in $lines) {
    if ($line -notmatch '^geometry (.+): (\S+)$') { continue }
    $n = $Matches[2] -split ',' | ForEach-Object { [double]::Parse($_, $inv) }
    $box[$Matches[1]] = @{ X = $n[0]; Y = $n[1]; W = $n[2]; H = $n[3]; R = $n[0] + $n[2]; B = $n[1] + $n[3]; CX = $n[0] + $n[2] / 2; CY = $n[1] + $n[3] / 2 }
}
Write-Output $scaleLine

# A tap half a unit inside the 24 x 24, on each side where the drawn box is smaller, and one 2 units past it.
$does = [ordered]@{
    'checkbox' = '^checkbox (True|False)$'; 'switch' = '^switch (True|False)$'; 'other radio button' = '^other radio button True$'
    'slider' = '^slider \d+$'; "tab's close button" = '^closed First$'
}
foreach ($name in $does.Keys) {
    $b = $box[$name]
    $spare = @{ W = (24 - $b.W) / 2; H = (24 - $b.H) / 2 }
    $points = @()
    if ($spare.W -gt 0.6) { $points += , @('left', ($b.X - $spare.W + 0.5), $b.CY, ($b.X - $spare.W - 2), $b.CY) }
    if ($spare.H -gt 0.6) { $points += , @('below', $b.CX, ($b.B + $spare.H - 0.5), $b.CX, ($b.B + $spare.H + 2)) }
    if (-not $points) { Check "$name is smaller than 24" $false "$($b.W) x $($b.H)" }
    foreach ($p in $points) {
        # A radio button that is on stays on: the first one takes it back.
        if ($name -eq 'other radio button') { $null = Touch $box['radio button'].CX $box['radio button'].CY }
        $got = @(Touch $p[1] $p[2])
        Check "$name, inside its 24 $($p[0])" ([bool]($got -match $does[$name]) -and [bool]($got -match "^press Touch: $([regex]::Escape($name)), [\d.]+ outside$")) ($got -join ' | ')
        $got = @(Touch $p[3] $p[4])
        Check "$name, past its 24 $($p[0])" (-not ($got -match $does[$name]) -and [bool]($got -match '^press Touch: ') -and -not ($got -match 'FAULT')) ($got -join ' | ')
    }
}

$b = $box['splitter']
# There and back: the second drag starts where the first one left it.
foreach ($drag in @{ From = $b.X - 8; By = 60; Size = 210 }, @{ From = $b.X + 52; By = -60; Size = 150 }) {
    $got = @(Touch $drag.From $b.CY ($drag.From + $drag.By) $b.CY)
    $to = $got | Where-Object { $_ -match '^splitter \d+$' } | Select-Object -Last 1
    Check "splitter, dragged by $($drag.By) from 8 beside it" ([bool]$to -and [math]::Abs([int]($to -replace '\D') - $drag.Size) -le 3 `
        -and [bool]($got -match '^press Touch: splitter, [78][\d.]* outside$')) ($got -join ' | ')
}
$b = $box['slider']
$got = @(Touch $b.CX ($b.Y - (24 - $b.H) / 2 + 0.5) ($b.CX + 80) ($b.Y - 1))
Check 'slider, dragged from above it' (@($got -match '^slider \d+$').Count -gt 2) ($got -join ' | ')

# The button beside the checkbox starts 1 to its right, so the checkbox's 24 reach into it.
$b = $box['checkbox beside the button']
$got = @(Touch ($b.R + 2) $b.CY)
Check "a button in a checkbox's 24 keeps the press" ([bool]($got -match '^button clicked$') -and -not ($got -match '^checkbox beside the button (True|False)$')) ($got -join ' | ')
$got = @(Touch ($b.X - 2) $b.CY)
Check 'the checkbox has its free side' ([bool]($got -match '^checkbox beside the button (True|False)$')) ($got -join ' | ')

# Through cmd: PowerShell's redirection re-encodes binary output.
if ($Picture) { cmd /c "`"$adb`" -s $Serial exec-out screencap -p > `"$Picture`"" }
if ($failed) { Write-Output "$failed check(s) failed"; exit 1 }
Write-Output 'all small target checks passed'
