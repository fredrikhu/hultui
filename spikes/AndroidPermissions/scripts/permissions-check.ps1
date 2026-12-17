<#
.SYNOPSIS
  HultUI.Permissions on a device (docs/design/PERMISSIONS.md §7): first question, Allow and Don't
  allow, the second refusal (Blocked, then no question), resets, notifications, an undeclared
  permission, requests together, a request open when the activity goes, and SDL's own request.

.DESCRIPTION
  Drives spikes/AndroidPermissions (installed first) with `am start -e do <steps>`, answers Android's
  question by its buttons' resource ids from `uiautomator dump`, and reads the answers the app logs
  under PermCheck. Each check prints PASS or FAIL; the script exits 1 on any FAIL.

  Clears the app's data and permissions between checks (pm clear). Run it on an emulator: on a
  phone it would answer whatever permission question is on screen.

.EXAMPLE
  ./permissions-check.ps1 -Serial emulator-5556
#>
param(
    [string]$Serial = 'emulator-5556',
    [string]$Apk = "$PSScriptRoot/../bin/Debug/net11.0-android/android-x64/org.hultui.spike.permissions-Signed.apk",
    [string[]]$Only = @()
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
# -File hands a list over as one string.
$Only = @($Only | ForEach-Object { $_ -split ',' } | Where-Object { $_ })
$adb = Join-Path $env:LOCALAPPDATA 'Android/Sdk/platform-tools/adb.exe'
$pkg = 'org.hultui.spike.permissions'
$activity = "$pkg/crc64" # completed below from the package's launcher
$failed = 0

function Adb { & $adb -s $Serial @args }
function Sdk { [int](Adb shell getprop ro.build.version.sdk).Trim() }

function Launch([string]$steps, [switch]$Fresh) {
    Adb logcat -c | Out-Null
    if (-not $Fresh) {
        Adb shell am start -W -n $script:component -e do $steps | Out-Null
        return
    }
    # Right after pm clear a start is sometimes lost: wait for the app's first line, and start again.
    for ($try = 0; $try -lt 3; $try++) {
        Adb shell am start -S -W -n $script:component -e do $steps | Out-Null
        if (WaitLine 'PermCheck: ready' 10) { return }
        Write-Host "  (the app did not start; again)"
    }
    throw 'the app does not start'
}

# The app's PermCheck lines and HultUI's Permissions lines since the last Launch.
function Lines { Adb logcat -d -s 'PermCheck:I' 'HultUI:*' | Where-Object { $_ -match 'PermCheck|Permissions:' } }

function WaitLine([string]$pattern, [int]$seconds = 15) {
    $until = (Get-Date).AddSeconds($seconds)
    while ((Get-Date) -lt $until) {
        $hit = Lines | Where-Object { $_ -match $pattern } | Select-Object -First 1
        if ($hit) { return $hit }
        Start-Sleep -Milliseconds 300
    }
    return $null
}

# The permission question's button with this resource id (a regex on the part after ':id/'), or null.
function FindButton([string]$id, [int]$seconds = 10) {
    $until = (Get-Date).AddSeconds($seconds)
    while ((Get-Date) -lt $until) {
        Adb shell uiautomator dump /sdcard/perm-ui.xml 2>$null | Out-Null
        $xml = Adb shell cat /sdcard/perm-ui.xml 2>$null
        $m = [regex]::Match("$xml", "resource-id=""[^""]*:id/(?<id>$id)""[^>]*bounds=""\[(?<x1>\d+),(?<y1>\d+)\]\[(?<x2>\d+),(?<y2>\d+)\]""")
        if ($m.Success) {
            $g = $m.Groups
            return @{ Id = $g['id'].Value; X = ([int]$g['x1'].Value + [int]$g['x2'].Value) / 2; Y = ([int]$g['y1'].Value + [int]$g['y2'].Value) / 2 }
        }
        Start-Sleep -Milliseconds 400
    }
    return $null
}

function QuestionShowing { return [bool](FindButton 'permission_(allow|deny)[a-z_]*button' 4) }

function Tap([string]$id) {
    $b = FindButton $id
    if (-not $b) { throw "no question button matching $id" }
    Adb shell input tap ([int]$b.X) ([int]$b.Y) | Out-Null
    return $b.Id
}

$allow = 'permission_allow_(foreground_only_)?button'
$deny = 'permission_deny_(and_dont_ask_again_)?button'

function Check([string]$name, [bool]$ok, [string]$detail) {
    if ($ok) { Write-Host "PASS  $name" -ForegroundColor Green }
    else { Write-Host "FAIL  $name  $detail" -ForegroundColor Red; $script:failed++ }
}

function Expect([string]$name, [string]$pattern, [int]$seconds = 15) {
    $line = WaitLine $pattern $seconds
    Check $name ([bool]$line) "(no line matching '$pattern'; got: $((Lines | Select-Object -Last 6) -join ' | '))"
    return $line
}

function Reset-App { Adb shell pm clear $pkg | Out-Null }

function Want([string]$check) { return $Only.Count -eq 0 -or $Only -contains $check }

# ── Setup ──
Adb install -r $Apk | Out-Null
$script:component = (Adb shell cmd package resolve-activity --brief $pkg | Select-Object -Last 1).Trim()
$api = Sdk
Write-Host "device API $api, activity $component"

if (Want 'first') {
    Reset-App
    Launch 'check' -Fresh
    Expect 'fresh: microphone Denied' 'check Microphone = Denied' | Out-Null
    Expect 'fresh: camera NotDeclared' 'check Camera = NotDeclared' | Out-Null
    if ($api -ge 33) { Expect 'fresh: notifications Denied' 'check Notifications = Denied' | Out-Null }
    else { Expect 'API < 33: notifications Granted' 'check Notifications = Granted' | Out-Null }

    Launch 'mic'
    $button = Tap $allow
    Expect "first question, Allow ($button): Granted on the UI thread" 'request Microphone = Granted \(ui thread True\)' | Out-Null

    Adb shell pm revoke $pkg android.permission.RECORD_AUDIO | Out-Null
    Launch 'check' -Fresh
    Expect 'pm revoke: back to Denied' 'check Microphone = Denied' | Out-Null
}

if (Want 'blocked') {
    Reset-App
    Launch 'mic' -Fresh
    Tap $deny | Out-Null
    Expect 'first Don''t allow: Denied' 'request Microphone = Denied' | Out-Null
    Launch 'check'
    Expect 'check after one no: Denied' 'check Microphone = Denied' | Out-Null

    Launch 'mic'
    # The second question's last no: Android 11+ has only that button; Android 10 shows "Deny" and
    # "Deny & don't ask again" side by side.
    FindButton $deny | Out-Null
    $button = if (FindButton 'permission_deny_and_dont_ask_again_button' 2) { Tap 'permission_deny_and_dont_ask_again_button' } else { Tap $deny }
    Expect "second Don't allow ($button): Blocked" 'request Microphone = Blocked' | Out-Null
    Launch 'check'
    Expect 'check after two noes: Blocked' 'check Microphone = Blocked' | Out-Null

    Launch 'mic'
    $line = Expect 'asked again: Blocked' 'request Microphone = Blocked'
    Check 'asked again: no question shown' (-not (QuestionShowing)) 'a question is on screen'
    Expect 'asked again: Android answered at once' 'Permissions: android.permission.RECORD_AUDIO: Blocked after \d{1,3} ms' | Out-Null

    Adb shell pm revoke $pkg android.permission.RECORD_AUDIO | Out-Null
    Launch 'check' -Fresh
    $line = WaitLine 'check Microphone = ' 10
    Write-Host "  after pm revoke on a blocked permission: $line"
    Reset-App
    Launch 'check' -Fresh
    Expect 'pm clear: back to Denied' 'check Microphone = Denied' | Out-Null
}

if (Want 'dismiss') {
    Reset-App
    Launch 'mic' -Fresh
    FindButton $deny | Out-Null
    Adb shell input keyevent KEYCODE_BACK | Out-Null
    if ($api -lt 30) {
        # Android 10's question ignores Back: the request rightly waits; answer it.
        Start-Sleep -Seconds 2
        Check 'Android 10: Back leaves the question open, the request waits' ((QuestionShowing) -and -not (WaitLine 'request Microphone = ' 1)) 'the question went'
        Tap $deny | Out-Null
    }
    Expect 'question closed with Back: Denied' 'request Microphone = Denied' | Out-Null
    Launch 'check'
    Expect 'check after Back: Denied' 'check Microphone = Denied' | Out-Null
    Launch 'mic'
    Check 'asked after Back: the question shows again' ([bool](FindButton $deny)) 'no question'
    Tap $allow | Out-Null
    Expect 'asked after Back, Allow: Granted' 'request Microphone = Granted' | Out-Null
}

if (Want 'notifications') {
    Reset-App
    Launch 'notifications' -Fresh
    if ($api -ge 33) {
        Tap $allow | Out-Null
        Expect 'notifications, Allow: Granted' 'request Notifications = Granted' | Out-Null
    } else {
        Expect 'API < 33: notifications Granted' 'request Notifications = Granted' | Out-Null
        Check 'API < 33: no question' (-not (QuestionShowing)) 'a question is on screen'
    }
}

if (Want 'undeclared') {
    Reset-App
    Launch 'camera,location' -Fresh
    Expect 'camera (not in the manifest): NotDeclared' 'request Camera = NotDeclared' | Out-Null
    Expect 'raw undeclared name: NotDeclared' 'request android.permission.ACCESS_FINE_LOCATION = NotDeclared' | Out-Null
    Expect 'undeclared: a clear log line' 'android.permission.CAMERA is not in this app''s manifest' | Out-Null
    Check 'undeclared: no question' (-not (QuestionShowing)) 'a question is on screen'
}

if (Want 'together') {
    Reset-App
    Launch 'both' -Fresh
    Tap $allow | Out-Null
    if ($api -ge 33) { Tap $allow | Out-Null }
    Expect 'together: microphone Granted' 'request Microphone = Granted' | Out-Null
    Expect 'together: notifications Granted' 'request Notifications = Granted' | Out-Null

    Reset-App
    Launch 'twice' -Fresh
    Tap $deny | Out-Null
    Start-Sleep -Seconds 2
    $answers = @(Lines | Where-Object { $_ -match 'request Microphone = Denied' })
    Check 'the same permission twice: one question, both answered' ($answers.Count -eq 2 -and -not (QuestionShowing)) "($($answers.Count) answers)"
}

if (Want 'destroy') {
    Reset-App
    Launch 'finish-mic' -Fresh
    FindButton $deny | Out-Null
    if (-not (WaitLine 'finish-mic: task completed' 8) -and (QuestionShowing)) {
        # Android 10 destroys a finishing activity only once the question over it closes.
        Write-Host '  (the activity waits under the question to be destroyed: answering it)'
        Tap $deny | Out-Null
    }
    Expect 'activity finished with the question open: the request completes' 'finish-mic: task completed: Denied' 25 | Out-Null
    Expect 'activity finished: HultUI says so' 'the activity went with the request open: Denied' 5 | Out-Null
    # Whatever question is left on screen goes with Back.
    if (QuestionShowing) { Adb shell input keyevent KEYCODE_BACK | Out-Null }
}

if (Want 'sdl') {
    Reset-App
    Launch 'sdl-mic' -Fresh
    Tap $allow | Out-Null
    Expect 'SDL''s own request: answered, SDL records' 'sdl: recording device \d+ open|sdl: recording refused' | Out-Null
    Launch 'check'
    Expect 'after SDL''s own request: Granted here too' 'check Microphone = Granted' | Out-Null

    Reset-App
    Launch 'sdl-then-mic' -Fresh
    Tap $allow | Out-Null
    Expect 'SDL and HultUI together: HultUI''s request Granted' 'request Microphone = Granted' 20 | Out-Null
    Expect 'SDL and HultUI together: SDL records' 'sdl: recording device \d+ open|sdl: recording refused' | Out-Null
    Write-Host ("  " + ((Lines | Where-Object { $_ -match 'another question|sdl:|RECORD_AUDIO' }) -join "`n  "))

    # SDL asks while HultUI's question is open: Android cancels SDL's, which SDL takes for a no.
    Reset-App
    Launch 'mic-then-sdl' -Fresh
    FindButton $allow | Out-Null
    Start-Sleep -Seconds 3
    Tap $allow | Out-Null
    Expect 'SDL under HultUI''s question: HultUI''s request Granted' 'request Microphone = Granted' | Out-Null
    $sdl = WaitLine 'sdl: recording device \d+ open|sdl: recording refused' 10
    Write-Host "  SDL's request, made under HultUI's question: $sdl"

    # Both at once: whichever Android cancels, HultUI's still completes.
    Reset-App
    Launch 'sdl-and-mic' -Fresh
    Tap $allow | Out-Null
    if (FindButton $allow 3) { Tap $allow | Out-Null }
    Expect 'SDL and HultUI at once: HultUI''s request Granted' 'request Microphone = Granted' 20 | Out-Null
    $sdl = WaitLine 'sdl: recording device \d+ open|sdl: recording refused' 10
    Write-Host ("  " + ((Lines | Where-Object { $_ -match 'another question|sdl:|RECORD_AUDIO' }) -join "`n  "))
}

if (Want 'cancelled') {
    # HultUI's question cancelled by Android (another was open): asked again when the activity is back.
    Reset-App
    Launch 'app-then-mic' -Fresh
    Tap $allow | Out-Null
    Expect 'cancelled by another question: asked again' 'RECORD_AUDIO: another question was open; asking again later' | Out-Null
    Expect 'cancelled by another question: then Granted' 'request Microphone = Granted' 20 | Out-Null
    Check 'cancelled by another question: no second question' (-not (QuestionShowing)) 'a question is on screen'
}

if (Want 'revoke-blocked') {
    Reset-App
    Launch 'mic' -Fresh
    Tap $deny | Out-Null
    WaitLine 'request Microphone = Denied' | Out-Null
    Launch 'mic'
    FindButton $deny | Out-Null
    if (FindButton 'permission_deny_and_dont_ask_again_button' 2) { Tap 'permission_deny_and_dont_ask_again_button' | Out-Null } else { Tap $deny | Out-Null }
    Expect 'blocked again' 'request Microphone = Blocked' | Out-Null
    Adb shell pm revoke $pkg android.permission.RECORD_AUDIO | Out-Null
    Launch 'check' -Fresh
    $said = WaitLine 'check Microphone = ' 10
    Launch 'mic'
    $shows = [bool](FindButton $deny 4)
    Write-Host "  blocked, then pm revoke: $said; a request shows a question: $shows"
    Check 'blocked, then pm revoke: Check agrees with whether Android asks' (($said -match 'Blocked') -ne $shows) "($said, question $shows)"
    if ($shows) { Adb shell input keyevent KEYCODE_BACK | Out-Null }
}

Adb shell am force-stop $pkg | Out-Null
if ($failed -gt 0) { Write-Host "$failed FAILED" -ForegroundColor Red; exit 1 }
Write-Host 'all passed' -ForegroundColor Green
