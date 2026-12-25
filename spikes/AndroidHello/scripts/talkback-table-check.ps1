# Plan 25 step 3.2 (docs/design/TALKBACK.md, "A table"): TalkBack on the spike's table samples, one of 40 rows,
# whose rows are nodes, and one of 3,000 (`-e sample table-long`), whose rows the bridge serves on demand. Both have to
# sound the same: a row with each column's title and its place, "Selected" as a double tap chooses it, on
# past the edge of the screen, and the sort.
#   pwsh spikes/AndroidHello/scripts/talkback-table-check.ps1 [-Serial emulator-5554] [-Sample table,table-long] [-LeaveOn]
#
# About a minute a sample. Two emulators take one each: `-Serial emulator-5556 -Sample table-long`.
# Emulator only, with adb root: talkback-lib.ps1 says why, and why keyboard-check.ps1 runs first.
param([string] $Serial = 'emulator-5554', [string[]] $Sample = @('table', 'table-long'), [switch] $LeaveOn)
. "$PSScriptRoot\talkback-lib.ps1"

function Said { @(Heard | Where-Object { $_ -match '^said: ' } | ForEach-Object { $_ -replace '^said: ', '' }) -join ' | ' }
# What was said once it has $pattern in it, or after $seconds. "Selected" and the sort are said after a row's name where
# the row is a node: TalkBack says the name first, which takes it some seconds.
function Said-Until([string] $pattern, [int] $seconds = 10) {
    $until = [DateTime]::Now.AddSeconds($seconds)
    while (($said = Said) -notmatch $pattern -and [DateTime]::Now -lt $until) { Start-Sleep -Milliseconds 300 }
    $said
}
function Box([string] $pattern) {
    $m = [regex]::Match($script:dump, "<node [^>]*text=`"$pattern`"[^>]*bounds=`"\[(\d+),(\d+)\]\[(\d+),(\d+)\]`"")
    if (-not $m.Success) { throw "no $pattern in the dump: $script:dump" }
    $n = 1..4 | ForEach-Object { [int]$m.Groups[$_].Value }
    @{ X = ($n[0] + $n[2]) / 2; Y = ($n[1] + $n[3]) / 2 }
}

Start-TalkBack
try {
    foreach ($name in $Sample) {
        $count = $name -eq 'table' ? 40 : 3000
        Start-Spike @('-e', 'sample', $name)
        Read-Tree

        $row = Box 'File 3, [^"]*'
        Adb logcat -c
        Hold $row.X $row.Y
        $said = Said
        Check "$name, a finger on a row: its cells with their columns, its place, the table" `
            ($said -match "File 3, Size 22 KB, Kind Picture\. Row 3\. In grid Files\. $count rows\. 3 columns") $said

        Adb logcat -c
        DoubleTap $row.X $row.Y
        $said = Said-Until '(^| )Selected( |$)'
        Check "$name, a double tap chooses it, and says so" ([bool]((Heard) -match '^app: chose File 3$') -and $said -cmatch '(^| )Selected( |$)') $said

        Adb logcat -c
        SwipeRight
        $said = Said
        Check "$name, a swipe right: the next row, not selected" ($said -match 'File 4, Size 29 KB, Kind Text\. Row 4' -and $said -notmatch 'selected') $said
        Adb logcat -c
        SwipeLeft
        $said = Said
        Check "$name, a swipe back: the chosen row says that it is" ($said -match 'selected.*File 3, .*Row 3') $said

        $row = Box 'File 13, [^"]*'
        Hold $row.X $row.Y
        Adb logcat -c
        foreach ($i in 14..17) { SwipeRight }
        $said = Said
        Check "$name, swipes past the edge scroll, row after row" ($said -match 'Row 14\b.*Row 15\b.*Row 16\b.*Row 17\b') $said

        # The drag takes the row TalkBack is on off the top, and TalkBack goes on to the first one in sight.
        Adb logcat -c
        Swipe ($W * 0.3) ($H * 0.7) ($W * 0.3) ($H * 0.4) -fingers 2 -steps 12 -ms 20
        $said = Said
        Check "$name, two fingers scroll it, and TalkBack stays in it" ($said -match 'Row (1[89]|2\d)$') $said

        $size = Box 'Size'
        Hold $size.X $size.Y
        Adb logcat -c
        DoubleTap $size.X $size.Y
        $said = Said-Until 'Sorted by'
        Check "$name, a double tap on a column's header sorts, and says how" ($said -match 'Sorted by Size, ascending') $said
        SwipeRight
        Adb logcat -c
        SwipeLeft
        $said = Said
        Check "$name, the header says that it is sorted" ($said -match 'Size, sorted ascending\. ') $said
    }
}
finally {
    if (-not $LeaveOn) { Stop-TalkBack }
}
if ($failed) { throw "$failed check(s) failed" }
Write-Output 'all TalkBack table checks passed'
