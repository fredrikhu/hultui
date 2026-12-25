# What TalkBack says as something is chosen (docs/design/TALKBACK.md, "A choice"): "Selected" and nothing else for what
# TalkBack is on (a tab, a swatch), the name of another one a button or a search field's arrow keys choose; and a
# table by a keyboard: its name on Tab, each row on the arrow keys, Home and End.
#   pwsh spikes/AndroidHello/scripts/talkback-selected-check.ps1 [-Serial emulator-5554] [-Sample selected,table,table-long] [-LeaveOn]
#
# About half a minute a sample. Emulator only, with adb root: talkback-lib.ps1 says why, and why keyboard-check.ps1
# runs first.
param([string] $Serial = 'emulator-5554', [string[]] $Sample = @('selected', 'table', 'table-long'), [switch] $LeaveOn)
. "$PSScriptRoot\talkback-lib.ps1"

function Said { @(Heard | Where-Object { $_ -match '^said: ' } | ForEach-Object { $_ -replace '^said: ', '' }) -join ' | ' }
# What was said once it has $pattern in it and a second more has gone, or after $seconds.
function Said-Until([string] $pattern, [int] $seconds = 8) {
    $until = [DateTime]::Now.AddSeconds($seconds)
    while ((Said) -cnotmatch $pattern -and [DateTime]::Now -lt $until) { Start-Sleep -Milliseconds 300 }
    Start-Sleep -Seconds 1
    Said
}
function Middle([string] $text) {
    $m = [regex]::Match($script:dump, "text=`"$text`"[^>]*bounds=`"\[(\d+),(\d+)\]\[(\d+),(\d+)\]`"")
    if (-not $m.Success) { throw "no $text in the dump: $script:dump" }
    $n = 1..4 | ForEach-Object { [int]$m.Groups[$_].Value }
    @{ X = ($n[0] + $n[2]) / 2; Y = ($n[1] + $n[3]) / 2 }
}
function Key([string] $key, [int] $times = 1) {
    foreach ($i in 1..$times) { Adb shell input keyevent "KEYCODE_$key"; if ($i -lt $times) { Start-Sleep -Milliseconds 700 } }
}

if ((Adb shell settings get secure enabled_accessibility_services) -notmatch 'talkback') { Start-TalkBack }
try {
    foreach ($name in $Sample) {
        Start-Spike @('-e', 'sample', $name)
        if ($name -eq 'selected') {
            Read-Tree
            foreach ($text in 'Second', 'Blue') {
                $at = Middle $text
                Hold $at.X $at.Y
                Adb logcat -c
                DoubleTap $at.X $at.Y
                $said = Said-Until '(^| )Selected( |$)'
                Check "a double tap on ${text}: Selected, without its name" ($said -cmatch '(^| )Selected( |$)' -and $said -notmatch $text) $said
            }
            $at = Middle 'Choose Green'
            Hold $at.X $at.Y
            Adb logcat -c
            DoubleTap $at.X $at.Y
            $said = Said-Until 'Green'
            Check 'a button that chooses Green: its name' ($said -match '(^| )Green( |$)' -and $said -cnotmatch 'Selected') $said

            Key 'TAB' 5   # the tabs, Blue, Green, Choose Green, the field
            Start-Sleep -Seconds 4   # the soft keyboard says itself
            foreach ($town in 'Paris', 'Quito') {
                Adb logcat -c
                Key 'DPAD_DOWN'
                $said = Said-Until $town
                Check "the field's arrow key: $town in the list" ($said -match $town) $said
            }
            continue
        }
        $count = $name -eq 'table' ? 40 : 3000
        Key 'TAB' 3   # the three headers
        Start-Sleep -Seconds 1
        foreach ($step in @(
                @{ Key = 'TAB'; Says = '(^| )Files$' },
                @{ Key = 'DPAD_DOWN'; Says = "selected\. File 1, Size 8 KB, Kind Text\. Row 1\. In grid Files\. $count rows\. 3 columns$" },
                @{ Key = 'DPAD_DOWN'; Says = 'selected\. File 2, Size 15 KB, Kind Text\. Row 2\b[^|]*$' },
                @{ Key = 'MOVE_END'; Says = "selected\. File $count, [^|]*\. Row $count\b[^|]*$" },
                @{ Key = 'MOVE_HOME'; Says = 'selected\. File 1, [^|]*\. Row 1\b[^|]*$' })) {
            Adb logcat -c
            Key $step.Key
            $said = Said-Until $step.Says
            Check "$name, $($step.Key)" (($said -replace ' \| Double-tap.*$', '') -cmatch $step.Says) $said
        }
    }
}
finally {
    if (-not $LeaveOn) { Stop-TalkBack }
}
if ($failed) { throw "$failed check(s) failed" }
Write-Output 'all TalkBack selection checks passed'
