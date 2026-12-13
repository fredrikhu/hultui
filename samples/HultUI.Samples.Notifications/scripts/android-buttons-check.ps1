# Android's checks for buttons on notifications (docs/design/NOTIFICATION-BUTTONS.md §5, §9), on
# spikes/AndroidHello, which runs samples/HultUI.Samples.Notifications with `-e sample notifications` and
# makes its calls from `-e run "<words>"` (NotificationsDemo.Run). Buttons are pressed in the real shade,
# found with uiautomator; the app logs each press to logcat, through its ButtonPressed handler when it
# runs and through the spike's ButtonPressedWhileClosed hook (HelloApplication) when it doesn't.
#
#   dotnet build spikes/AndroidHello -c Debug -p:HultUIAndroid=true -p:EmbedAssembliesIntoApk=true
#   pwsh samples/HultUI.Samples.Notifications/scripts/android-buttons-check.ps1 -Serial emulator-5590 -Apk <...-Signed.apk>
#
# Doesn't reboot. -Lock also checks NeedsUnlock on the lock screen (Android 12 and later): it sets the
# PIN 1234 for the check and clears it afterwards, so use an emulator of the check's own. About four
# minutes.
param(
    [Parameter(Mandatory)] [string] $Serial,
    [Parameter(Mandatory)] [string] $Apk,
    [switch] $Lock
)
$ErrorActionPreference = 'Stop'
$adbExe = "$env:LOCALAPPDATA\Android\Sdk\platform-tools\adb.exe"
$pkg = 'org.hultui.spike.androidhello'
$failed = 0

function Adb { & $adbExe -s $Serial @args }
function Check([bool] $ok, [string] $what) {
    if ($ok) { "PASS  $what" } else { "FAIL  $what"; $script:failed++ }
}
function Records([string] $tag) { @((Adb shell dumpsys notification) | Select-String -Pattern ('NotificationRecord\(.*' + [regex]::Escape("|$pkg|1|$tag|"))).Count }
function Shown([string] $tag) { (Records $tag) -gt 0 }
function Log([string] $pattern) { @(Adb logcat -d -s HultUISpike:I HultUI:I | Select-String -SimpleMatch $pattern) }
function Wait-Log([string] $pattern, [int] $seconds = 20) {
    for ($i = 0; $i -lt $seconds * 2 -and -not (Log $pattern); $i++) { Start-Sleep -Milliseconds 500 }
    [bool](Log $pattern)
}
function Running { [bool](Adb shell pidof $pkg) }
function App-Pid { ((Adb shell pidof $pkg) -join '').Trim() }
function Activity { ((Adb shell cmd package resolve-activity --brief $pkg) | Select-Object -Last 1).Trim() }
# Whether the spike's activity is the one on screen.
function InFront { [bool]((Adb shell dumpsys activity activities) | Select-String -Pattern "(mResumedActivity|topResumedActivity).*$([regex]::Escape($pkg))") }
function Start-Sample([string] $words) {
    Adb logcat -c
    Adb shell am start -S -W -n (Activity) -e sample notifications -e run "'$words'" | Out-Null
    for ($i = 0; $i -lt 60 -and -not (Log 'notifications sample made'); $i++) { Start-Sleep -Milliseconds 500 }
}
function Close-App {
    # What swiping the app away does on stock Android: the process ends; its alarms and notifications stay.
    Adb shell input keyevent KEYCODE_HOME
    Start-Sleep -Seconds 1
    Adb shell am kill $pkg
    for ($i = 0; $i -lt 20 -and (Running); $i++) { Start-Sleep -Milliseconds 500 }
}
function Wait-Shown([string] $tag, [int] $seconds) {
    for ($i = 0; $i -lt $seconds -and -not (Shown $tag); $i++) { Start-Sleep -Seconds 1 }
    Shown $tag
}
function Wait-Gone([string] $tag, [int] $seconds = 10) {
    for ($i = 0; $i -lt $seconds * 2 -and (Shown $tag); $i++) { Start-Sleep -Milliseconds 500 }
    -not (Shown $tag)
}
function Shade-Nodes {
    Adb shell uiautomator dump /sdcard/shade.xml | Out-Null
    ([xml](Adb shell cat /sdcard/shade.xml)).SelectNodes('//node')
}
function Tap-Node($node) {
    $b = [regex]::Matches($node.bounds, '\d+') | ForEach-Object { [int]$_.Value }
    Adb shell input tap ([int](($b[0] + $b[2]) / 2)) ([int](($b[1] + $b[3]) / 2))
}
# The notification's own buttons: not the shade's (Manage, Clear all), which are System UI's views.
function Own-Buttons($nodes) {
    @($nodes | Where-Object { $_.class -eq 'android.widget.Button' -and $_.text -and $_.'resource-id' -notlike 'com.android.systemui:*' })
}
# The shade's nodes with the tag's notification open (its row's text says "Tag <tag>,", as
# NotificationsDemo writes it), expanded if it showed collapsed (the lock screen shows them so); null
# if it isn't there.
function Open-Notification([string] $tag) {
    Adb shell cmd statusbar expand-notifications
    Start-Sleep -Seconds 2
    $nodes = Shade-Nodes
    if (-not ($nodes | Where-Object { $_.text -like "Tag $tag,*" })) { return $null }
    if ((Own-Buttons $nodes).Count -eq 0 -and ($expand = $nodes | Where-Object { $_.'content-desc' -eq 'Expand' } | Select-Object -First 1)) {
        Tap-Node $expand
        Start-Sleep -Seconds 2
        $nodes = Shade-Nodes
    }
    $nodes
}
# The labels of the buttons on the tag's notification, with the shade left open.
function Shade-Buttons([string] $tag) {
    if (-not ($nodes = Open-Notification $tag)) { return @() }
    @(Own-Buttons $nodes | ForEach-Object { $_.text })
}
# Presses the button labelled $label on the tag's notification. One notification shows at a time, so
# the shade's one button by that label is its.
function Press([string] $tag, [string] $label, [switch] $LeaveOpen) {
    if (-not ($nodes = Open-Notification $tag)) { Adb shell cmd statusbar collapse; return $false }
    $button = Own-Buttons $nodes | Where-Object { $_.text -eq $label } | Select-Object -First 1
    if (-not $button) { Adb shell cmd statusbar collapse; return $false }
    Tap-Node $button
    Start-Sleep -Seconds 1
    if (-not $LeaveOpen) { Adb shell cmd statusbar collapse }
    return $true
}

$api = [int]((Adb shell getprop ro.build.version.sdk) -join '').Trim()
"Device $Serial, API $api"
Adb install -r -t $Apk | Out-Null
if ($api -ge 33) { Adb shell pm grant $pkg android.permission.POST_NOTIFICATIONS }
if ($api -ge 31) { Adb shell appops set $pkg SCHEDULE_EXACT_ALARM allow }
Adb shell run-as $pkg rm -f files/no-button-hook
Adb shell input keyevent KEYCODE_WAKEUP
Adb shell wm dismiss-keyguard

# ── Showing: three buttons, in order ──
Start-Sample 'cancel-all show-buttons warm'
Adb shell input keyevent KEYCODE_HOME
Start-Sleep -Seconds 1
$labels = Shade-Buttons 'warm'
Adb shell cmd statusbar collapse
"      buttons: $($labels -join ', ')"
Check (($labels -join '|') -eq 'Done|Snooze 10 s|Open') 'the notification shows Done, Snooze and Open, in order'

# ── App running, in the background ──
$before = App-Pid
Check (Press 'warm' 'Done') 'pressed Done with the app in the background'
Check (Wait-Log 'notifications: button warm done, app running') 'ButtonPressed reached the running app'
Check (Wait-Gone 'warm') 'a pressed notification goes'
Check (-not (InFront)) 'a button that does not open the app leaves it in the background'
Check ((App-Pid) -eq $before) 'in the same process'

Start-Sample 'cancel-all show-buttons warm'
Adb shell input keyevent KEYCODE_HOME
Start-Sleep -Seconds 1
Check (Press 'warm' 'Snooze 10 s') 'pressed Snooze with the app in the background'
Check (Wait-Log 'notifications: button warm snooze, app running') 'ButtonPressed reached the running app, which snoozed it'
Check (Wait-Gone 'warm') 'the snoozed notification went'
Check (Wait-Shown 'warm' 20) 'and came back ten seconds later, with its buttons'
$labels = Shade-Buttons 'warm'
Adb shell cmd statusbar collapse
Check (($labels -join '|') -eq 'Done|Snooze 10 s|Open') "the snoozed one has its buttons ($($labels -join ', '))"

Adb logcat -c
Check (Press 'warm' 'Open') 'pressed Open with the app in the background'
Check (Wait-Log 'notifications: button warm open, app running') 'ButtonPressed reached the running app (OnNewIntent)'
Start-Sleep -Seconds 1
Check (InFront) 'a button that opens the app brought it forward'
Check (Wait-Gone 'warm') 'and its notification went'
Check (-not (Log 'activated warm')) 'a press is not a tap: Activated was not raised'

# ── App closed: a button that opens it ──
Start-Sample 'cancel-all show-buttons cold'
Close-App
Check (-not (Running)) 'the app is not running'
Adb logcat -c
Check (Press 'cold' 'Open') 'pressed Open with the app closed'
Check (Wait-Log 'notifications: button cold open, app running' 40) 'the press started the app, and ButtonPressed reached it once its handler subscribed'
Check (Wait-Gone 'cold') 'its notification went'

# ── App closed: the hook ──
Start-Sample 'cancel-all show-buttons closed'
Close-App
Adb logcat -c
Check (Press 'closed' 'Done') 'pressed Done with the app closed'
Check (Wait-Log 'notifications: button closed done, app closed') 'ButtonPressedWhileClosed ran'
Check (Wait-Log 'notifications: closed, pressed closed done') 'and its await resumed: the shared press code ran'
Check (Wait-Gone 'closed') 'its notification went'
Start-Sleep -Seconds 2
Check (-not (Log 'notifications sample made')) 'the app did not open'
Check (-not (InFront)) 'nothing came forward'

Start-Sample 'cancel-all show-buttons closed'
Close-App
Adb logcat -c
Check (Press 'closed' 'Snooze 10 s') 'pressed Snooze with the app closed'
Check (Wait-Log 'notifications: closed, schedule closed at') 'the hook scheduled it again, through Notifications.Default in the receiver''s process'
Close-App
Check (Wait-Shown 'closed' 25) 'the snoozed one came back with the app closed'
$labels = Shade-Buttons 'closed'
Adb shell cmd statusbar collapse
Check (($labels -join '|') -eq 'Done|Snooze 10 s|Open') "with its buttons, read back from the list on disk ($($labels -join ', '))"

# ── App closed, no hook ──
Start-Sample 'cancel-all show-buttons nohook'
Adb shell run-as $pkg touch files/no-button-hook
Close-App
Adb logcat -c
Check (Press 'nohook' 'Done') 'pressed Done with the app closed and no hook'
Check (Wait-Log 'pressed with the app closed and no ButtonPressedWhileClosed set; dropped') 'the press was logged as dropped'
Check (Wait-Gone 'nohook') 'its notification went all the same'
Adb shell run-as $pkg rm -f files/no-button-hook

# ── A scheduled one keeps its buttons ──
Start-Sample 'cancel-all schedule-buttons later 15'
Close-App
Check (Wait-Shown 'later' 45) 'a scheduled notification with buttons showed with the app closed'
$labels = Shade-Buttons 'later'
Adb shell cmd statusbar collapse
Check (($labels -join '|') -eq 'Done|Snooze 10 s|Open') "with its buttons ($($labels -join ', '))"
Adb logcat -c
Check (Press 'later' 'Done') 'pressed its Done'
Check (Wait-Log 'notifications: closed, pressed later done') 'the hook ran for it'

# ── NeedsUnlock on the lock screen ──
if ($Lock -and $api -ge 31) {
    Start-Sample 'cancel-all show-locked locked'
    Close-App
    Adb shell locksettings set-pin 1234 | Out-Null
    Adb shell input keyevent KEYCODE_SLEEP
    Start-Sleep -Seconds 2
    Adb shell input keyevent KEYCODE_WAKEUP
    Start-Sleep -Seconds 2
    Adb logcat -c
    Check (Press 'locked' 'Done' -LeaveOpen) 'pressed Done on the lock screen'
    Start-Sleep -Seconds 3
    Check ([bool]((Shade-Nodes) | Where-Object { $_.text -eq 'Enter PIN' })) 'Android asked for the PIN'
    Check (-not (Log 'pressed locked done')) 'nothing ran before the unlock'
    Adb shell input text 1234
    Adb shell input keyevent KEYCODE_ENTER
    Check (Wait-Log 'notifications: closed, pressed locked done') 'after the PIN, the press ran'
    Adb shell locksettings clear --old 1234 | Out-Null
}

Start-Sample 'cancel-all'
Adb shell am force-stop $pkg
if ($failed) { "FAILED: $failed"; exit 1 } else { "ALL PASSED" }
