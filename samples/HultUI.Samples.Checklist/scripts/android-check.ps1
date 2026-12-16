# The checklist app's device checks (plan 21 §4.2): a reminder's buttons and the "Today" widget on the
# same list, with the app closed and open. Reminders are pressed in the real shade and the widget in the
# real launcher, both found with uiautomator, which also reads the app's own screen (HultUI's TalkBack
# bridge). The app logs every change to logcat (tag Checklist), and the file is read with run-as, so
# the APK must be a Debug one:
#
#   dotnet build samples/HultUI.Samples.Checklist.Android -c Debug -p:HultUIAndroid=true -p:EmbedAssembliesIntoApk=true
#   pwsh samples/HultUI.Samples.Checklist/scripts/android-check.ps1 -Serial emulator-5590 -Apk <...-Signed.apk>
#
# Puts the widget on the home screen through the launcher's pin dialog if it isn't there. Grants the
# app its notification and exact-alarm permissions. Ends with the seed list and no reminder shown or
# scheduled. About five minutes.
param(
    [Parameter(Mandatory)] [string] $Serial,
    [string] $Apk
)
$ErrorActionPreference = 'Stop'
$adbExe = "$env:LOCALAPPDATA\Android\Sdk\platform-tools\adb.exe"
$pkg = 'org.hultui.samples.checklist'
$failed = 0

function Adb { & $adbExe -s $Serial @args }
function Check([bool] $ok, [string] $what) {
    if ($ok) { "PASS  $what" } else { "FAIL  $what"; $script:failed++ }
}
function Log([string] $pattern) { @(Adb logcat -d -s Checklist:I | Select-String -SimpleMatch $pattern) }
function Wait-Log([string] $pattern, [int] $seconds = 20) {
    for ($i = 0; $i -lt $seconds * 4 -and -not (Log $pattern); $i++) { Start-Sleep -Milliseconds 250 }
    [bool](Log $pattern)
}
function Running { [bool](Adb shell pidof $pkg) }
function App-Pid { ((Adb shell pidof $pkg) -join '').Trim() }
function Activity { ((Adb shell cmd package resolve-activity --brief $pkg) | Select-Object -Last 1).Trim() }
function InFront { [bool]((Adb shell dumpsys activity activities) | Select-String -Pattern "(mResumedActivity|topResumedActivity).*$([regex]::Escape($pkg))") }
function Wait-Front { for ($i = 0; $i -lt 20 -and -not (InFront); $i++) { Start-Sleep -Milliseconds 250 }; InFront }
function Close-App {
    # What swiping the app away does on stock Android: the process ends, its alarms and notifications
    # stay. Home only from the app: Home on the home screen goes back to its first page.
    if (InFront) { Adb shell input keyevent KEYCODE_HOME; Start-Sleep -Seconds 1 }
    Adb shell am kill $pkg
    for ($i = 0; $i -lt 20 -and (Running); $i++) { Start-Sleep -Milliseconds 250 }
}
# A fresh start, never one Android rebuilds from an earlier intent (WIDGETS.md §13.3), with the
# script's words (ChecklistScript) run once the app listens.
function Start-App([string] $words) {
    Close-App
    Adb logcat -c
    if ($words) { Adb shell am start -W --activity-clear-task -n (Activity) -e run "'$words'" | Out-Null }
    else { Adb shell am start -W --activity-clear-task -n (Activity) | Out-Null }
    Wait-Log 'app: listening' | Out-Null
}
function Line([string] $id) { @(Adb shell run-as $pkg cat files/checklist.txt) | Where-Object { $_ -like "$id|*" } | Select-Object -First 1 }

# --- The screen, read through uiautomator -------------------------------------------------------------
function Screen {
    Adb shell uiautomator dump /sdcard/checklist.xml | Out-Null
    [xml](Adb exec-out cat /sdcard/checklist.xml)
}
function Nodes { (Screen).SelectNodes('//node') }
function Same([string] $a, [string] $b) { ($a -replace '\s+', ' ') -eq ($b -replace '\s+', ' ') }
function Has([string] $text) { [bool](Nodes | Where-Object { (Same $_.text $text) -or (Same $_.'content-desc' $text) }) }
function Wait-Has([string] $text, [int] $seconds = 10) {
    $clock = [Diagnostics.Stopwatch]::StartNew()
    while ($clock.Elapsed.TotalSeconds -lt $seconds) { if (Has $text) { return $true } }
    $false
}
function Tap($node) {
    if ($node.bounds -match '\[(\d+),(\d+)\]\[(\d+),(\d+)\]') {
        Adb shell input tap ([int](([int]$Matches[1] + [int]$Matches[3]) / 2)) ([int](([int]$Matches[2] + [int]$Matches[4]) / 2))
    }
}

# --- The widget ---------------------------------------------------------------------------------------
function Widget-Ids { @((Adb shell dumpsys appwidget) -join "`n" | Select-String -Pattern "id=(\d+)\s+host=[^\n]*\n\s+provider=[^\n]*$([regex]::Escape($pkg))/[^\n]*TodayWidgetReceiver" -AllMatches | ForEach-Object { $_.Matches } | ForEach-Object { $_.Groups[1].Value }) }
# The widget's own views: their ids are the app's (other apps' widgets may read the same, the spike's
# checklist among them).
function Widget-Nodes { Nodes | Where-Object { $_.'resource-id' -like "${pkg}:id/hultui_widget_*" } }
# The seed has three items, so the widget's count reads N/3.
function On-Widget { [bool](Widget-Nodes | Where-Object { $_.text -match '^[0-3]/3$' }) }
# The home page the widget is on: the launcher puts a pinned widget on the first page with room.
function Go-Widget {
    if ((-not (InFront)) -and (On-Widget)) { return $true }
    Adb shell input keyevent KEYCODE_HOME
    Start-Sleep -Seconds 1
    $size = ((Adb shell wm size) | Select-Object -Last 1) -replace '.*: ', ''
    $w, $h = $size.Split('x') | ForEach-Object { [int]$_ }
    for ($page = 0; $page -lt 5; $page++) {
        if (On-Widget) { return $true }
        Adb shell input swipe ([int]($w * 0.85)) ([int]($h / 2)) ([int]($w * 0.15)) ([int]($h / 2)) 250
        Start-Sleep -Milliseconds 800
    }
    On-Widget
}
function Count { (Widget-Nodes | Where-Object { $_.text -match '^[0-3]/3$' } | Select-Object -First 1).text }
# An item's check box: a CheckBox on Android 12 and later; before, a drawn box whose row says
# "<label>, ticked" or "<label>, not ticked" (WIDGETS.md §6.5).
function Check-Row([string] $label) {
    if ($sdk -ge 31) { Widget-Nodes | Where-Object { $_.class -eq 'android.widget.CheckBox' -and (Same $_.text $label) } | Select-Object -First 1 }
    else { Widget-Nodes | Where-Object { ($_.'content-desc' -replace '\s+', ' ') -like "$($label -replace '\s+', ' '), *" } | Select-Object -First 1 }
}
function Ticked([string] $label) {
    $row = Check-Row $label
    if (-not $row) { return $null }
    if ($sdk -ge 31) { $row.checked -eq 'true' } else { $row.'content-desc' -like '*, ticked' }
}
function Wait-Ticked([string] $label, [bool] $want, [int] $seconds = 10) {
    $clock = [Diagnostics.Stopwatch]::StartNew()
    while ($clock.Elapsed.TotalSeconds -lt $seconds) { if ((Ticked $label) -eq $want) { return $true } }
    $false
}

# --- Reminders ----------------------------------------------------------------------------------------
function Shown([string] $tag) { [bool]((Adb shell dumpsys notification) | Select-String -Pattern ('NotificationRecord\(.*' + [regex]::Escape("|$pkg|") + '\d+' + [regex]::Escape("|$tag|"))) }
function Wait-Shown([string] $tag, [int] $seconds = 30) {
    for ($i = 0; $i -lt $seconds -and -not (Shown $tag); $i++) { Start-Sleep -Seconds 1 }
    Shown $tag
}
function Wait-Gone([string] $tag, [int] $seconds = 10) {
    for ($i = 0; $i -lt $seconds * 2 -and (Shown $tag); $i++) { Start-Sleep -Milliseconds 500 }
    -not (Shown $tag)
}
# Presses the button labelled $label on the reminder titled $title, in the shade: the button nearest the
# title, so another app's notification with a button of that label isn't pressed. Expands the reminder if
# it showed collapsed. $label empty: taps the reminder's title, which opens the app.
function Press([string] $title, [string] $label) {
    Adb shell cmd statusbar expand-notifications
    Start-Sleep -Seconds 2
    $doc = Screen
    $titleNode = $doc.SelectSingleNode("//node[@text='$title']")
    if (-not $titleNode) { Adb shell cmd statusbar collapse; return $false }
    if (-not $label) { Tap $titleNode; Start-Sleep -Seconds 1; return $true }
    $button = "node[@class='android.widget.Button' and @text='$label']"
    $path = "//node[@text='$title']/ancestor::node[.//$button][1]//$button"
    if (-not ($node = $doc.SelectSingleNode($path)) -and
        ($expand = $doc.SelectSingleNode("//node[@text='$title']/ancestor::node[.//node[@content-desc='Expand']][1]//node[@content-desc='Expand']"))) {
        Tap $expand
        Start-Sleep -Seconds 2
        $node = (Screen).SelectSingleNode($path)
    }
    if (-not $node) { Adb shell cmd statusbar collapse; return $false }
    Tap $node
    Start-Sleep -Seconds 1
    Adb shell cmd statusbar collapse
    $true
}

# --- Set up -------------------------------------------------------------------------------------------
$sdk = [int]((Adb shell getprop ro.build.version.sdk) -join '').Trim()
$launcher = ((Adb shell cmd shortcut get-default-launcher) -join '') -replace '.*\{([^/]+)/.*', '$1'
"device: $(((Adb shell getprop ro.product.model) -join '').Trim()), API $sdk, launcher $launcher"
if ($Apk) { Adb install -r $Apk | Select-Object -Last 1 }
if ($sdk -ge 33) { Adb shell pm grant $pkg android.permission.POST_NOTIFICATIONS }
if ($sdk -ge 31) { Adb shell appops set $pkg SCHEDULE_EXACT_ALARM allow }
Adb shell input keyevent KEYCODE_WAKEUP
Adb shell wm dismiss-keyguard
Adb shell input keyevent KEYCODE_HOME
Start-Sleep -Seconds 1

if (-not (Widget-Ids)) {
    Start-App 'reset quiet pin'
    # The launcher's button: "Add to home screen" (Pixel, Android 12+), "Add automatically" (Pixel,
    # Android 10), "Add" (One UI).
    for ($i = 0; $i -lt 20 -and -not ($add = Nodes | Where-Object { $_.clickable -eq 'true' -and $_.text -match '^(Add to home screen|Add automatically|Add|ADD)$' } | Select-Object -First 1); $i++) { Start-Sleep -Milliseconds 500 }
    Check ([bool]$add) "the launcher asked whether to add the widget ($($add.text))"
    if ($add) { Tap $add }
    Start-Sleep -Seconds 3
    Adb shell input keyevent KEYCODE_HOME
    # One UI dropped a tap on a new widget that came within a few seconds of adding it.
    Start-Sleep -Seconds 5
}
Check ([bool](Widget-Ids)) "the widget is on the home screen ($((Widget-Ids) -join ', '))"
# The checks tick items on the widget, which only its large tree shows (190 dp tall). Android 10 pins a
# widget at its minimum, 2 × 1, which One UI 2 reports as 198 × 148 dp: then it shows only the next item.
Go-Widget | Out-Null
if (-not (Widget-Nodes | Where-Object { $_.class -eq 'android.widget.CheckBox' -or $_.'content-desc' -match ', (not )?ticked$' })) {
    "STOP  the widget shows no items, so it is too short for its large tree. Resize it to 2 × 2 and run the check again."
    exit 1
}

# --- 1. Done in the shade with the app closed ---------------------------------------------------------
Start-App 'reset quiet remind 2 8'
Wait-Log 'reminder for Walk in 8 s' | Out-Null
Close-App
Check (Wait-Shown 'item-2') "a reminder scheduled for 8 s on came with the app closed"
Adb shell am kill $pkg
Check (-not (Running)) "the app's process is gone"
Check (Press 'Walk' 'Done') "pressed Done on the reminder"
Check (Wait-Log 'done: Walk (from the reminder, app closed)') "the press ran in the background"
Check (Wait-Gone 'item-2') "and the reminder went"
Check ((Line '2') -eq '2|1|12:30|Walk') "the item is done in the file ($(Line '2'))"
Go-Widget | Out-Null
Check (Wait-Ticked '12:30  Walk' $true) "the widget ticked it"
Check ((Count) -eq '1/3') "and counts 1/3"
Start-App ''
Check ([bool](Log 'app: listening, 1 of 3 done')) "the app showed it at the next open"
Check (Wait-Has '1 of 3 done') "on its screen"

# --- 2. A tick on the widget with the app closed -------------------------------------------------------
Start-App 'reset quiet remind 3'
Wait-Log 'reminder for Read now' | Out-Null
Check (Wait-Shown 'item-3' 10) "the reminder for Read shows"
Close-App
Go-Widget | Out-Null
Check (Wait-Ticked '21:00  Read' $false) "the widget shows Read not ticked"
Tap (Check-Row '21:00  Read')
Check (Wait-Log 'done: Read (from the widget, app closed)') "a tick on the widget ran in the background"
Check (Wait-Gone 'item-3') "and cancelled the item's reminder"
Check (Wait-Ticked '21:00  Read' $true) "the widget shows it ticked"
Check ((Line '3') -eq '3|1|21:00|Read') "the item is done in the file"

# --- 3. Both with the app open ------------------------------------------------------------------------
Start-App 'reset quiet remind 1'
Wait-Log 'reminder for Water the plants now' | Out-Null
$appPid = App-Pid
Check (Press 'Water the plants' 'Done') "pressed Done on the reminder, the app in front"
Check (Wait-Log 'done: Water the plants (from the reminder, app open)') "the running app took the press"
Check (Wait-Has '1 of 3 done' 5) "and its screen changed"
Check (Wait-Gone 'item-1') "the reminder went"
Go-Widget | Out-Null
Check (Wait-Ticked '09:00  Water the plants' $true) "the app updated the widget"
Tap (Check-Row '12:30  Walk')
Check (Wait-Log 'done: Walk (from the widget, app open)') "the running app took the widget's tick"
Check ((App-Pid) -eq $appPid) "in the same process ($appPid)"
Check (Wait-Ticked '12:30  Walk' $true) "the widget shows it ticked"
Adb shell am start -W -n (Activity) | Out-Null
Check (Wait-Front) "back in the app"
Check (Wait-Has '2 of 3 done' 5) "its screen shows both"

# --- 4. Opening the app ---------------------------------------------------------------------------------
Start-App 'reset quiet remind 3'
Wait-Log 'reminder for Read now' | Out-Null
Close-App
Adb logcat -c
Check (Press 'Read' 'Open') "pressed Open on the reminder, the app closed"
Check (Wait-Log "app: opened from the reminder's Open, item 3 (Read)") "the app started on the item"
Check (Wait-Front) "in front"
Check (Wait-Has 'From your reminder: 21:00  Read') "showing what the reminder was for"

Start-App 'reset quiet remind 2'
Wait-Log 'reminder for Walk now' | Out-Null
Close-App
Adb logcat -c
Check (Press 'Walk' '') "tapped the reminder, the app closed"
Check (Wait-Log 'app: opened from the reminder, item 2 (Walk)') "the app started on the item"

Close-App
Go-Widget | Out-Null
Adb logcat -c
Tap (Widget-Nodes | Where-Object { $_.text -eq 'Today' } | Select-Object -First 1)
Check (Wait-Log 'app: opened from the widget') "a tap on the widget's title started the app"
Check (Wait-Front) "in front"

# --- 5. Snooze with the app closed --------------------------------------------------------------------
Start-App 'reset quiet remind 1'
Wait-Log 'reminder for Water the plants now' | Out-Null
Close-App
Check (Press 'Water the plants' 'Snooze 10 min') "pressed Snooze 10 min, the app closed"
Check (Wait-Log 'snoozed: Water the plants until') "the press ran in the background: $((Log 'snoozed:' | Select-Object -Last 1) -replace '.*Checklist\s*:\s*', '')"
Check (Wait-Gone 'item-1') "and the reminder went until then"
Check ((Line '1') -eq '1|0|09:00|Water the plants') "the item is still to do"

# --- Clean up ------------------------------------------------------------------------------------------
Start-App 'reset quiet'
Wait-Log 'script: every reminder cancelled' | Out-Null
Close-App
Adb shell input keyevent KEYCODE_HOME

if ($failed) { "FAILED: $failed" } else { 'ALL PASSED' }
