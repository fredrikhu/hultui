# Plan 25 step 1.5b (docs/design/TALKBACK.md, "A form's fields"): TalkBack on the spike's fields sample
# (`-e sample fields`): what it says of a field's label, that it is required and what is wrong with it, when a
# finger is on it and when it turns wrong while text is typed in it.
#   pwsh spikes/AndroidHello/scripts/talkback-fields-check.ps1 [-Serial emulator-5554] [-LeaveOn]
#
# Emulator only, with adb root: talkback-lib.ps1 says why, and why keyboard-check.ps1 runs first.
param([string] $Serial = 'emulator-5554', [switch] $LeaveOn)
. "$PSScriptRoot\talkback-lib.ps1"

function Centre([string] $pattern) {
    $m = [regex]::Match($script:dump, "<node [^>]*$pattern[^>]*bounds=`"\[(\d+),(\d+)\]\[(\d+),(\d+)\]`"")
    if (-not $m.Success) { throw "no $pattern in the dump: $script:dump" }
    $n = 1..4 | ForEach-Object { [int]$m.Groups[$_].Value }
    @{ X = ($n[0] + $n[2]) / 2; Y = ($n[1] + $n[3]) / 2 }
}
function Said { @(Heard | Where-Object { $_ -match '^said: ' } | ForEach-Object { $_ -replace '^said: ', '' }) -join ' | ' }

Start-TalkBack
try {
    Start-Spike @('-e', 'sample', 'fields')
    Read-Tree
    $field = Centre 'class="android.widget.EditText"'

    Adb logcat -c
    Hold $field.X $field.Y
    $said = Said
    Check 'the field: its label once, required, its description' (([regex]::Matches($said, '\bAge\b').Count -eq 1) -and $said -match 'Required' -and $said -match 'In years' -and $said -notmatch 'Enter only digits') $said

    # Typed in: the letter makes it wrong.
    DoubleTap $field.X $field.Y
    Start-Sleep -Seconds 3   # the keyboard up, and what TalkBack says of it
    Adb logcat -c
    Adb shell input text x
    Start-Sleep -Seconds 3
    $got = Heard
    $said = Said
    Check 'it turns wrong as it is typed in: the message is said' ([bool]($got -match '^app: field: x, error Enter only digits') -and $said -match 'Enter only digits') $said
    Adb logcat -c
    Adb shell input keyevent KEYCODE_DEL
    Start-Sleep -Seconds 3
    $said = Said
    Check 'and right again: it is not' ([bool]((Heard) -match 'error none') -and $said -notmatch 'Enter only digits') $said
    Adb shell input text x
    Start-Sleep -Seconds 2
    Adb shell input keyevent KEYCODE_BACK   # the keyboard down
    Start-Sleep -Seconds 2

    Read-Tree
    $terms = Centre 'class="android.widget.CheckBox"'
    Adb logcat -c
    Hold $terms.X $terms.Y
    $said = Said
    Check 'the check box: not checked, required, and its message' ($said -match 'Not checked' -and $said -match 'Required' -and $said -match 'Terms' -and $said -match 'Accept the terms') $said
    $field = Centre 'class="android.widget.EditText"'
    Adb logcat -c
    Hold $field.X $field.Y
    $said = Said
    Check 'back at the field: its message' ($said -match 'Age' -and $said -match 'Enter only digits') $said
    Hold $terms.X $terms.Y   # a double tap acts on what TalkBack is on
    DoubleTap $terms.X $terms.Y
    Hold $field.X $field.Y
    Adb logcat -c
    Hold $terms.X $terms.Y
    $said = Said
    Check 'the terms accepted: no message' ($said -cmatch 'Checked' -and $said -notmatch 'Accept the terms') $said
}
finally {
    if (-not $LeaveOn) { Stop-TalkBack }
}
if ($failed) { throw "$failed check(s) failed" }
Write-Output 'all TalkBack field checks passed'
