# Android's checks for system notifications (docs/design/NOTIFICATIONS.md §5), on spikes/AndroidHello,
# which runs samples/HultUI.Samples.Notifications with `-e sample notifications` and makes its calls from
# `-e run "<words>"` (NotificationsDemo.Run). What shows is read from `dumpsys notification`; clicks are
# real taps on the shade's rows, found with uiautomator; the app logs each call and click to logcat.
#
#   dotnet build spikes/AndroidHello -c Debug -p:HultUIAndroid=true -p:EmbedAssembliesIntoApk=true
#   pwsh samples/HultUI.Samples.Notifications/scripts/android-check.ps1 -Serial emulator-5570 -Apk <...-Signed.apk>
#
# Reboots the device: use an emulator of the check's own. About six minutes.
#
# -GracefulReboot reboots through Android's own shutdown, as the power menu does (`adb root`, then
# `svc power reboot`; an emulator's google_apis image allows it). `adb reboot` skips that shutdown, so
# Android loses what it hadn't saved yet: the app's recent use, and for about ten seconds after a start
# that the app is no longer stopped. On Android 10 and 11 the app then wakes in standby's "never used"
# bucket, which holds back even an exact alarm by a day.
param(
    [Parameter(Mandatory)] [string] $Serial,
    [Parameter(Mandatory)] [string] $Apk,
    [switch] $GracefulReboot
)
$ErrorActionPreference = 'Stop'
$adbExe = "$env:LOCALAPPDATA\Android\Sdk\platform-tools\adb.exe"
$pkg = 'org.hultui.spike.androidhello'
$failed = 0

function Adb { & $adbExe -s $Serial @args }
function Check([bool] $ok, [string] $what) {
    if ($ok) { "PASS  $what" } else { "FAIL  $what"; $script:failed++ }
}
# A live notification's record (dumpsys also lists removed ones, in other shapes).
function Records([string] $tag) { @((Adb shell dumpsys notification) | Select-String -Pattern ('NotificationRecord\(.*' + [regex]::Escape("|$pkg|1|$tag|"))).Count }
function Shown([string] $tag) { (Records $tag) -gt 0 }
# The app's pending alarms aimed at HultUI's receiver, as dumpsys prints them (no tag: it doesn't show an
# intent's data), each as the line after the receiver's: "type=… window=…" from Android 12 (window=0 is
# exact), "type=… expectedWhenElapsed=… expectedMaxWhenElapsed=…" before it (exact when the two match).
function Alarms {
    $lines = @(Adb shell dumpsys alarm)
    for ($i = 0; $i -lt $lines.Count - 2; $i++) {
        if ($lines[$i] -match "Alarm\{.* $([regex]::Escape($pkg))\}" -and $lines[$i + 1] -match 'org\.hultui\.notifications\.AlarmReceiver') {
            $lines[$i + 2].Trim()
        }
    }
}
function Log([string] $pattern) { @(Adb logcat -d -s HultUISpike:I HultUI:I | Select-String -SimpleMatch $pattern) }
function Exact([string] $alarm) {
    ($alarm -match 'window=0 ') -or
        ($alarm -match 'expectedWhenElapsed=(\S+) expectedMaxWhenElapsed=(\S+)' -and $Matches[1] -eq $Matches[2])
}
function Running { [bool](Adb shell pidof $pkg) }
function Activity { ((Adb shell cmd package resolve-activity --brief $pkg) | Select-Object -Last 1).Trim() }
function Start-Sample([string] $words) {
    Adb logcat -c
    Adb shell am start -S -W -n (Activity) -e sample notifications -e run "'$words'" | Out-Null
    for ($i = 0; $i -lt 60 -and -not (Log 'notifications sample made'); $i++) { Start-Sleep -Milliseconds 500 }
}
function Close-App {
    # What swiping the app away does on stock Android: the process ends; its alarms stay (a force-stop
    # would cancel them, which HultUI can't help).
    Adb shell input keyevent KEYCODE_HOME
    Start-Sleep -Seconds 1
    Adb shell am kill $pkg
    for ($i = 0; $i -lt 20 -and (Running); $i++) { Start-Sleep -Milliseconds 500 }
}
function Wait-Shown([string] $tag, [int] $seconds) {
    for ($i = 0; $i -lt $seconds -and -not (Shown $tag); $i++) { Start-Sleep -Seconds 1 }
    Shown $tag
}
function Boot-Id { try { ((Adb shell cat /proc/sys/kernel/random/boot_id 2>$null) -join '').Trim() } catch { '' } }
function Wait-Boot([string] $before) {
    # Until the device is a new boot (it may still answer for a moment after the reboot was asked).
    for ($i = 0; $i -lt 120 -and ((Boot-Id) -in @('', $before)); $i++) { Start-Sleep -Seconds 1 }
    Adb wait-for-device
    for ($i = 0; $i -lt 180 -and ((Adb shell getprop sys.boot_completed) -join '').Trim() -ne '1'; $i++) { Start-Sleep -Seconds 1 }
    Start-Sleep -Seconds 5
}
function Tap-Notification([string] $tag) {
    # The shade's row for the tag: its text says "Tag <tag>", as NotificationsDemo.Run writes it.
    Adb shell cmd statusbar expand-notifications
    Start-Sleep -Seconds 2
    Adb shell uiautomator dump /sdcard/shade.xml | Out-Null
    $xml = [xml](Adb shell cat /sdcard/shade.xml)
    $node = $xml.SelectNodes('//node') | Where-Object { $_.text -like "Tag $tag,*" } | Select-Object -First 1
    if (-not $node) { Adb shell cmd statusbar collapse; return $false }
    $b = [regex]::Matches($node.bounds, '\d+') | ForEach-Object { [int]$_.Value }
    Adb shell input tap ([int](($b[0] + $b[2]) / 2)) ([int](($b[1] + $b[3]) / 2))
    return $true
}

function Tap-Text([string] $text) {
    # A view of the system's (its permission question), by its text: HultUI's own controls are drawn
    # on one surface and are not views.
    Adb shell uiautomator dump /sdcard/screen.xml | Out-Null
    $node = ([xml](Adb shell cat /sdcard/screen.xml)).SelectNodes('//node') |
        Where-Object { $_.text -eq $text -or $_.'content-desc' -eq $text } | Select-Object -First 1
    if (-not $node) { return $false }
    $b = [regex]::Matches($node.bounds, '\d+') | ForEach-Object { [int]$_.Value }
    Adb shell input tap ([int](($b[0] + $b[2]) / 2)) ([int](($b[1] + $b[3]) / 2))
    return $true
}

$api = [int]((Adb shell getprop ro.build.version.sdk) -join '').Trim()
"Device $Serial, API $api"
Adb install -r -t $Apk | Out-Null

# ── Permission: Android's question, from RequestPermissionAsync (through HultUI.Permissions) ──
if ($api -ge 33) {
    Adb shell pm revoke $pkg android.permission.POST_NOTIFICATIONS
    Adb shell pm clear-permission-flags $pkg android.permission.POST_NOTIFICATIONS user-set user-fixed
    Adb shell run-as $pkg rm -f shared_prefs/org.hultui.notifications.xml
    Start-Sample 'facts'
    Check ([bool](Log 'permission=Unknown')) 'before any question: Unknown'
    Adb logcat -c
    Adb shell am start -S -W -n (Activity) -e sample notifications -e ask 1 | Out-Null
    $tapped = $false
    for ($i = 0; $i -lt 30 -and -not $tapped; $i++) { Start-Sleep -Seconds 1; $tapped = Tap-Text 'Allow' }
    Check $tapped "Android's question showed, and Allow was tapped"
    for ($i = 0; $i -lt 20 -and -not (Log 'notifications: asked'); $i++) { Start-Sleep -Milliseconds 500 }
    $answer = (Log 'notifications: asked') | Select-Object -Last 1
    "      $answer"
    Check ($answer -match 'asked, Allowed') 'RequestPermissionAsync answered Allowed'
}
if ($api -ge 33) { Adb shell pm grant $pkg android.permission.POST_NOTIFICATIONS }
if ($api -ge 31) { Adb shell appops set $pkg SCHEDULE_EXACT_ALARM default }

# ── Exact or approximate ──
Start-Sample 'cancel-all facts'
$facts = (Log 'notifications: supported=') | Select-Object -Last 1
"      $facts"
if ($api -ge 34) {
    # Off by default for a new install from Android 14 (SCHEDULE_EXACT_ALARM declared, not granted).
    Check ($facts -match 'scheduling=WhenClosedApproximate') 'without exact alarms allowed: WhenClosedApproximate'
    Start-Sample 'schedule approx 600'
    $alarm = @(Alarms)
    "      $alarm"
    Check ($alarm.Count -eq 1 -and -not (Exact $alarm[0])) 'its alarm is inexact (a window)'
    Start-Sample 'cancel-all'
    Check (@(Alarms).Count -eq 0) 'cancel-all removed the alarm' 
    Adb shell appops set $pkg SCHEDULE_EXACT_ALARM allow
    Start-Sleep -Seconds 2
}
Start-Sample 'cancel-all facts schedule exact 600'
$facts = (Log 'notifications: supported=') | Select-Object -Last 1
"      $facts"
Check ($facts -match 'scheduling=WhenClosed\b' -and $facts -notmatch 'Approximate') 'with exact alarms allowed: WhenClosed'
$alarm = @(Alarms)
"      $alarm"
Check ($alarm.Count -eq 1 -and (Exact $alarm[0])) 'its alarm is exact' 
Check ($facts -match 'permission=Allowed') 'permission reads Allowed once granted'

# ── Show, replace, cancel ──
Start-Sample 'cancel-all show one show two show one'
Check ((Shown 'one') -and (Shown 'two')) 'show: both tags show'
Check ((Records 'one') -eq 1) 'the same tag replaced its notification: one record'
# In one start: `am start -S` force-stops the app, which takes its notifications down too.
Start-Sample 'cancel-all show one show two cancel one'
Check (-not (Shown 'one') -and (Shown 'two')) 'cancel: only that tag went'

# ── Schedule, app swiped away ──
Start-Sample 'cancel-all schedule swiped 25 schedule dropped 25 cancel dropped'
Close-App
Check (-not (Running)) 'the app is not running'
Check (@(Alarms).Count -eq 1) 'one alarm set, the cancelled one gone'
Check (Wait-Shown 'swiped' 60) 'a scheduled notification shows with the app swiped away'
Check (-not (Shown 'dropped')) 'the cancelled one never shows'

# ── A tap: cold start, then while it runs ──
Close-App
Check (Tap-Notification 'swiped') 'tapped the notification in the shade (app not running)'
for ($i = 0; $i -lt 40 -and -not (Log 'notifications: activated swiped'); $i++) { Start-Sleep -Milliseconds 500 }
Check ([bool](Log 'notifications: activated swiped')) 'the tap started the app and raised Activated'
Check (-not (Shown 'swiped')) 'a tapped notification goes'
Adb logcat -c
Adb shell am start -W -n (Activity) | Out-Null   # still the sample, as the tap left it
Start-Sleep -Seconds 2
Start-Sample 'show warm'
Adb shell input keyevent KEYCODE_HOME
Start-Sleep -Seconds 1
Check (Tap-Notification 'warm') 'tapped a notification while the app runs'
for ($i = 0; $i -lt 30 -and -not (Log 'notifications: activated warm'); $i++) { Start-Sleep -Milliseconds 500 }
Check ([bool](Log 'notifications: activated warm')) 'a tap on a running app raised Activated (OnNewIntent)'

# ── Reboot: one due after it, one due while the device was off ──
Start-Sample 'cancel-all schedule while-off 30 schedule after-boot 180'   # the first falls due while the device is off
Close-App
$bootId = Boot-Id
if ($GracefulReboot) {
    Adb root | Out-Null
    Start-Sleep -Seconds 2
    Adb wait-for-device
    $sent = Get-Date
    Adb shell svc power reboot
} else {
    Start-Sleep -Seconds 15   # for Android to save that the app is no longer stopped
    $sent = Get-Date
    Adb reboot
}
Wait-Boot $bootId
"      booted after $([int]((Get-Date) - $sent).TotalSeconds) s ($(if ($GracefulReboot) { 'svc power reboot' } else { 'adb reboot' })), standby bucket $((Adb shell am get-standby-bucket $pkg) -join '')"
Check (Wait-Shown 'while-off' 60) 'one due while the device was off shows after the boot'
Check (@(Alarms).Count -eq 1) 'the later one has its alarm again'
$left = 180 - [int]((Get-Date) - $sent).TotalSeconds
Check (Wait-Shown 'after-boot' ([Math]::Max($left, 0) + 60)) 'it shows at its time, the app never opened since the boot'

# ── An update ──
Start-Sample 'cancel-all schedule after-update 60'
Close-App
$sent = Get-Date
Adb install -r -t $Apk | Out-Null
Start-Sleep -Seconds 5
Check (@(Alarms).Count -eq 1) 'after an update the alarm is set'
$left = 60 - [int]((Get-Date) - $sent).TotalSeconds
Check (Wait-Shown 'after-update' ([Math]::Max($left, 0) + 60)) 'it shows at its time after the update'
Adb logcat -d -s HultUI:I | Select-String 'restoring after' | Select-Object -Last 3 | ForEach-Object { "      $_" }

Start-Sample 'cancel-all'
Adb shell am force-stop $pkg
if ($failed) { "FAILED: $failed"; exit 1 } else { "ALL PASSED" }
