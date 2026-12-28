# Plan 25 step 2.3 (docs/design/TALKBACK.md, "Links in a text"): TalkBack on the spike's links sample
# (`-e sample links`): a finger on a link hears it as a link, one beside it hears the text, a double tap
# opens it, and TalkBack follows a keyboard's Tab from one to the next.
#   pwsh spikes/AndroidHello/scripts/talkback-links-check.ps1 [-Serial emulator-5554] [-LeaveOn]
#
# Emulator only, with adb root: talkback-lib.ps1 says why, and why keyboard-check.ps1 runs first.
param([string] $Serial = 'emulator-5554', [switch] $LeaveOn)
. "$PSScriptRoot\talkback-lib.ps1"

function Box([string] $pattern) {
    $m = [regex]::Match($script:dump, "<node [^>]*$pattern[^>]*bounds=`"\[(\d+),(\d+)\]\[(\d+),(\d+)\]`"")
    if (-not $m.Success) { throw "no $pattern in the dump: $script:dump" }
    $n = 1..4 | ForEach-Object { [int]$m.Groups[$_].Value }
    @{ L = $n[0]; T = $n[1]; R = $n[2]; B = $n[3]; X = ($n[0] + $n[2]) / 2; Y = ($n[1] + $n[3]) / 2 }
}
function Said { @(Heard | Where-Object { $_ -match '^said: ' } | ForEach-Object { $_ -replace '^said: ', '' }) -join ' | ' }

Start-TalkBack
try {
    Start-Spike @('-e', 'sample', 'links')
    Read-Tree
    $terms = Box '(?:text|content-desc)="terms of use"'
    $policy = Box '(?:text|content-desc)="what we wrote in the privacy policy"'

    Adb logcat -c
    Hold $terms.X $terms.Y
    $said = Said
    Check 'a finger on the link: its words, as a link' ($said -match 'terms of use' -and $said -match 'link' -and $said -notmatch 'signing up') $said

    Adb logcat -c
    DoubleTap $terms.X $terms.Y
    Start-Sleep -Seconds 2
    $got = Heard
    Check 'a double tap opens it' ([bool]($got -match '^app: opened terms of use')) ($got -join ' | ')

    # The second link wraps: its first line starts well into the row, so the start of that row is the text's.
    Adb logcat -c
    Hold $policy.X ($policy.B - 10)
    $said = Said
    Check 'a finger on the second line of a link that wraps: the link' ($said -match 'privacy policy' -and $said -match 'link') $said
    Adb logcat -c
    Hold ($policy.L + 20) ($policy.T + 10)
    $said = Said
    Check 'beside its first line: the text' ($said -match 'You accept' -and $said -match 'signing up') $said

    # A keyboard's Tab, from the start: TalkBack goes where the keyboard is.
    Start-Spike @('-e', 'sample', 'links')
    foreach ($words in 'terms of use', 'what we wrote in the privacy policy') {
        Adb logcat -c
        Adb shell input keyevent KEYCODE_TAB
        Start-Sleep -Seconds 3
        $said = Said
        Check "Tab: $words" ($said -match "$words\. Link" -and $said -notmatch 'signing up') $said
    }
    Adb logcat -c
    Adb shell input keyevent KEYCODE_ENTER
    Start-Sleep -Seconds 2
    $got = Heard
    Check 'Enter opens the one it is on' ([bool]($got -match '^app: opened what we wrote')) ($got -join ' | ')
}
finally {
    if (-not $LeaveOn) { Stop-TalkBack }
}
if ($failed) { throw "$failed check(s) failed" }
Write-Output 'all TalkBack link checks passed'
