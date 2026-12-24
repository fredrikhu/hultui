# Plan 25 step 3.4 (docs/design/TALKBACK.md, "The language of text"): TalkBack on the spike's language sample
# (`-e sample language`). TalkBack takes the language off a text and gives it to its speech engine, and its log says
# which: the app's for a text, a part's own for one in French, and none for what a field holds unless the field has one.
#   pwsh spikes/AndroidHello/scripts/talkback-language-check.ps1 [-Serial emulator-5554] [-LeaveOn]
#
# The API 35 image's speech engine crashes as it loads its French voice (Google's libtts_android.so, SIGSEGV), after
# TalkBack has set the language. TalkBack starts it again, which the pause between two texts leaves time for.
#
# Emulator only, with adb root: talkback-lib.ps1 says why, and why keyboard-check.ps1 runs first.
param([string] $Serial = 'emulator-5554', [switch] $LeaveOn)
. "$PSScriptRoot\talkback-lib.ps1"

Start-TalkBack
try {
    Start-Spike @('-e', 'sample', 'language')
    Read-Tree
    foreach ($case in @(
            @{ Text = 'Reports'; Class = 'android.widget.TextView'; Language = 'en' },
            @{ Text = 'Tout est bien'; Class = 'android.widget.TextView'; Language = 'fr' },
            @{ Text = 'God natt'; Class = 'android.widget.EditText'; Language = $null },
            @{ Text = 'Bonne nuit'; Class = 'android.widget.EditText'; Language = 'fr' })) {
        $at = Find $case.Text $case.Class
        if (-not $at) { throw "no $($case.Text) in the dump: $dump" }
        Adb logcat -c
        Hold $at.X $at.Y
        $log = Adb logcat -d
        $said = [bool]($log -match "Speaking fragment text=`"$([regex]::Escape($case.Text))")
        $set = @($log | ForEach-Object { if ($_ -match 'FailoverTextToSpeech: Set locale to (\S+)') { $Matches[1] } })
        Check "$($case.Text): $($case.Language ?? 'no language')" ($said -and "$set" -eq "$($case.Language)") "said $said, set '$set'"
        Start-Sleep -Seconds 8
    }
}
finally {
    if (-not $LeaveOn) { Stop-TalkBack }
}
if ($failed) { throw "$failed check(s) failed" }
Write-Output 'all TalkBack language checks passed'
