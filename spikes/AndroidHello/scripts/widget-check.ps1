# The widgets spike's checks and numbers (plan 21 §3.4 step 1; HelloWidget.cs). Puts the widget on the
# home screen through the launcher's own pin dialog if it isn't there, presses its parts in the
# launcher (found with uiautomator), and times its updates with the process gone and running.
#
#   dotnet build spikes/AndroidHello -c Debug -p:HultUIAndroid=true -p:EmbedAssembliesIntoApk=true
#   pwsh spikes/AndroidHello/scripts/widget-check.ps1 -Serial emulator-5590 -Apk <...-Signed.apk> -Probes -Out <folder>
#
# -Probes also sends the limit probes (poster sizes, nesting depth, a Skia-drawn poster) and puts the
# widget back afterwards. -Out keeps a screenshot in light and dark. The widget's count isn't reset:
# the checks count from what the widget shows.
param(
    [Parameter(Mandatory)] [string] $Serial,
    [string] $Apk,
    [int] $Runs = 5,
    [switch] $Probes,
    [string] $Out
)
$ErrorActionPreference = 'Stop'
$adbExe = "$env:LOCALAPPDATA\Android\Sdk\platform-tools\adb.exe"
$pkg = 'org.hultui.spike.androidhello'
$receiver = "$pkg/org.hultui.spike.HelloWidget"
$failed = 0

function Adb { & $adbExe -s $Serial @args }
function Check([bool] $ok, [string] $what) {
    if ($ok) { "PASS  $what" } else { "FAIL  $what"; $script:failed++ }
}
function Log([string] $pattern) { @(Adb logcat -d -s HultUISpike:I | Select-String -SimpleMatch $pattern) }
function Wait-Log([string] $pattern, [int] $seconds = 20) {
    for ($i = 0; $i -lt $seconds * 4 -and -not (Log $pattern); $i++) { Start-Sleep -Milliseconds 250 }
    [bool](Log $pattern)
}
# The first number a log line matching $pattern has after $before (" ms" follows it).
function Ms([string] $pattern, [string] $before) {
    $line = Log $pattern | Select-Object -Last 1
    if ($line -and "$line" -match ([regex]::Escape($before) + ' (\d+) ms')) { [int]$Matches[1] } else { $null }
}
function Running { [bool](Adb shell pidof $pkg) }
function Activity { ((Adb shell cmd package resolve-activity --brief $pkg) | Select-Object -Last 1).Trim() }
function InFront { [bool]((Adb shell dumpsys activity activities) | Select-String -Pattern "(mResumedActivity|topResumedActivity).*$([regex]::Escape($pkg))") }
function Kill-App {
    # Home only from the app: Home on the home screen goes back to its first page, and the launcher
    # may have put the widget on another.
    if (InFront) { Adb shell input keyevent KEYCODE_HOME; Start-Sleep -Milliseconds 500 }
    Adb shell am kill $pkg
    for ($i = 0; $i -lt 20 -and (Running); $i++) { Start-Sleep -Milliseconds 250 }
}
function Nodes {
    Adb shell uiautomator dump /sdcard/widget.xml | Out-Null
    ([xml](Adb exec-out cat /sdcard/widget.xml)).SelectNodes('//node')
}
function Find([string] $text) { Nodes | Where-Object { $_.text -match $text } | Select-Object -First 1 }
function Tap($node) {
    if ($node.bounds -match '\[(\d+),(\d+)\]\[(\d+),(\d+)\]') {
        Adb shell input tap ([int](([int]$Matches[1] + [int]$Matches[3]) / 2)) ([int](([int]$Matches[2] + [int]$Matches[4]) / 2))
    }
}
function Wait-Node([string] $text, [int] $seconds = 15) {
    for ($i = 0; $i -lt $seconds; $i++) { if ($n = Find $text) { return $n }; Start-Sleep -Milliseconds 500 }
    $null
}
# The home page the widget is on: the launcher puts a pinned widget on the first page with room.
function Go-Widget {
    $mark = '^(HultUI spike|Poster \d+ .*|Depth \d+)$'
    if (Find $mark) { return $true }
    Adb shell input keyevent KEYCODE_HOME
    Start-Sleep -Seconds 1
    $size = ((Adb shell wm size) | Select-Object -Last 1) -replace '.*: ', ''
    $w, $h = $size.Split('x') | ForEach-Object { [int]$_ }
    for ($page = 0; $page -lt 4; $page++) {
        if (Find $mark) { return $true }
        Adb shell input swipe ([int]($w * 0.85)) ([int]($h / 2)) ([int]($w * 0.15)) ([int]($h / 2)) 250
        Start-Sleep -Milliseconds 800
    }
    [bool](Find $mark)
}
function Count { if ((Find '^Count \d+$').text -match '(\d+)') { [int]$Matches[1] } else { -1 } }
function Widget-Ids { @((Adb shell dumpsys appwidget) -join "`n" | Select-String -Pattern "id=(\d+)\s+host=[^\n]*\n\s+provider=[^\n]*$([regex]::Escape('org.hultui.spike.HelloWidget'))" -AllMatches | ForEach-Object { $_.Matches } | ForEach-Object { $_.Groups[1].Value }) }
function Update-Widget { Adb shell am broadcast -a org.hultui.spike.widget.UPDATE -n $receiver | Out-Null }
function Send([string] $action, [string[]] $extra) { Adb shell am broadcast -a $action -n $receiver @extra | Out-Null }

$sdk = [int]((Adb shell getprop ro.build.version.sdk) -join '').Trim()
$launcher = ((Adb shell cmd shortcut get-default-launcher) -join '') -replace '.*\{([^/]+)/.*', '$1'
"device: $(((Adb shell getprop ro.product.model) -join '').Trim()), API $sdk, launcher $launcher"
if ($Apk) { Adb install -r $Apk | Select-Object -Last 1 }
Adb shell input keyevent KEYCODE_WAKEUP
Adb shell wm dismiss-keyguard
Adb shell input keyevent KEYCODE_HOME
Start-Sleep -Seconds 2

# --- On the home screen, through the launcher's pin dialog -------------------------------------------
if (-not (Widget-Ids)) {
    Adb logcat -c
    Adb shell am start -S -W -n (Activity) -e widget pin | Out-Null
    # The launcher's button: "Add to home screen" (Pixel, Android 12+), "Add automatically" under an
    # "Add to Home screen" title (Pixel, Android 10), "Add" (One UI).
    for ($i = 0; $i -lt 20 -and -not ($add = Nodes | Where-Object { $_.clickable -eq 'true' -and $_.text -match '^(Add to home screen|Add automatically|Add|ADD)$' } | Select-Object -First 1); $i++) { Start-Sleep -Milliseconds 500 }
    Check ([bool]$add) "the launcher asked whether to add the widget ($($add.text))"
    if ($add) { Tap $add }
    Start-Sleep -Seconds 3
    Adb shell input keyevent KEYCODE_HOME
    # One UI dropped a tap on the new widget that came within a few seconds of adding it.
    Start-Sleep -Seconds 5
}
Start-Sleep -Seconds 2
Update-Widget
Go-Widget | Out-Null
Check ([bool](Wait-Node '^HultUI spike$')) "the widget is on the home screen ($(@(Widget-Ids).Count) placed: $((Widget-Ids) -join ', '))"
$parts = Nodes
Check ([bool]($parts | Where-Object { $_.text -eq '+1' -and $_.'content-desc' -eq 'Add one' })) "its button reads +1, described as Add one"
# Only the large tree (190 dp tall) has the poster. Android 10 pins a widget at its minimum, 2 × 1,
# which One UI 2 reports as 198 × 148 dp: that shows the medium tree until the widget is resized.
Wait-Log 'sizes of' 10 | Out-Null
$sizes = (Log 'sizes of' | Select-Object -Last 1) -replace '.*sizes of \d+: ', ''
if ($parts | Where-Object { $_.'content-desc' -eq 'A poster' }) { Check $true "its poster is there, described" }
elseif ($sdk -lt 31 -and "$sizes" -match 'max \d+×(\d+)' -and [int]$Matches[1] -lt 190) {
    "SKIP  its poster: the widget is $sizes, too short for the large tree; resize it to 2 × 2 to check it"
}
else { Check $false "its poster is there, described ($sizes)" }
$checkClass = if ($sdk -ge 31) { 'android.widget.CheckBox' } else { 'android.widget.TextView' }
Check ([bool]($parts | Where-Object { $_.text -eq 'Done' -and $_.class -eq $checkClass })) "its tick is a $checkClass"

# --- The button, with the app running and with it closed ---------------------------------------------
Update-Widget
Start-Sleep -Seconds 1
$n = Count
Adb logcat -c
$clock = [Diagnostics.Stopwatch]::StartNew()
Tap (Find '^\+1$')
$shown = Wait-Node "^Count $($n + 1)$"
Check ([bool]$shown) "+1 with the app running: Count $n -> $($n + 1), seen in the launcher after $($clock.ElapsedMilliseconds) ms"

Kill-App
Check (-not (Running)) "the app's process is gone"
Adb logcat -c
$clock.Restart()
Tap (Find '^\+1$')
$shown = Wait-Node "^Count $($n + 2)$"
Check ([bool]$shown) "+1 with the app closed: Count $($n + 2), seen in the launcher after $($clock.ElapsedMilliseconds) ms"
"      Application.OnCreate at $(Ms 'process: Application.OnCreate' 'OnCreate at') ms, receiver at $(Ms 'ADD at' 'ADD at') ms; $((Log 'updated' | Select-Object -Last 1) -replace '.*widget: ', '')"

# --- The tick ---------------------------------------------------------------------------------------
Adb logcat -c
$done = Find '^Done$'
$was = if ($sdk -ge 31) { $done.checked -eq 'true' } else { $done.'content-desc' -eq 'Done, ticked' }
Tap $done
Check (Wait-Log "done $(-not $was)") "a tap on Done told the app it is now $(-not $was)"
Start-Sleep -Seconds 1
$done = Find '^Done$'
$now = if ($sdk -ge 31) { $done.checked -eq 'true' } else { $done.'content-desc' -eq 'Done, ticked' }
Check ($now -ne $was) "and the widget shows it ($now)"

# --- A tap that opens the app ------------------------------------------------------------------------
Kill-App
Adb logcat -c
Tap (Find '^HultUI spike$')
Check (Wait-Log 'opened the app from root') "a tap on the widget started the app, which saw where from"
for ($i = 0; $i -lt 20 -and -not (InFront); $i++) { Start-Sleep -Milliseconds 250 }
Check (InFront) "and the app is in front"
Adb shell input keyevent KEYCODE_HOME
Start-Sleep -Seconds 1
Go-Widget | Out-Null

# --- How long an update takes ------------------------------------------------------------------------
$adbAlone = (1..3 | ForEach-Object { (Measure-Command { Adb shell true }).TotalMilliseconds } | Measure-Object -Minimum).Minimum
"update broadcast to updateAppWidget (am broadcast waits for the receiver; adb alone ~$([int]$adbAlone) ms):"
foreach ($cold in @($true, $false)) {
    $rows = @()
    for ($r = 0; $r -lt $Runs; $r++) {
        if ($cold) { Kill-App } else { Update-Widget; Start-Sleep -Milliseconds 500 }
        Adb logcat -c
        $wall = (Measure-Command { Update-Widget }).TotalMilliseconds
        Wait-Log 'updated' 10 | Out-Null
        $rows += [pscustomobject]@{
            App = if ($cold) { Ms 'process: Application.OnCreate' 'OnCreate at' } else { $null }
            Receiver = Ms 'widget.UPDATE at' 'UPDATE at'
            Built = Ms 'updated' 'built in'
            Updated = Ms 'updated' 'sent in'
            Done = (Log 'updated' | Select-Object -Last 1) -replace '.*, (\d+) ms after the process started.*', '$1'
            Wall = [int]$wall
        }
    }
    $label = if ($cold) { 'closed' } else { 'running' }
    foreach ($row in $rows) { "      $label  Application.OnCreate $($row.App) ms, receiver $($row.Receiver) ms, built in $($row.Built) ms, updated at $($row.Done) ms after the process started; am broadcast $($row.Wall) ms" }
    if ($cold) { Check (@($rows | Where-Object { $_.App -ne $null }).Count -eq $Runs) "each cold update started a new process" }
}

# --- Limits ------------------------------------------------------------------------------------------
if ($Probes) {
    "poster sizes (N x 1.5N pixels, 4 bytes each):"
    foreach ($px in 256, 512, 1024, 1448, 2048, 2896) {
        Adb logcat -c
        Send org.hultui.spike.widget.POSTER @('--ei', 'px', "$px")
        Wait-Log "poster $px" 15 | Out-Null
        $result = (Log "poster $px" | Select-Object -Last 1) -replace '.*widget: ', ''
        Start-Sleep -Seconds 1
        $title = Find "^Poster $px "
        $errors = @(Adb logcat -d '*:E' | Select-String -Pattern 'RemoteViews|AppWidget|TransactionTooLarge|Binder' | Select-Object -First 2) -join ' | '
        "      $([math]::Round($px * $px * 1.5 * 4 / 1MB, 1)) MB: $result; launcher shows it: $([bool]$title)$(if ($errors) { "; errors: $errors" })"
    }
    "nesting depth:"
    foreach ($depth in 4, 8, 9, 10, 11, 16) {
        Adb logcat -c
        Send org.hultui.spike.widget.DEPTH @('--ei', 'depth', "$depth")
        Wait-Log "depth $depth" 15 | Out-Null
        $result = (Log "depth $depth" | Select-Object -Last 1) -replace '.*widget: ', ''
        Start-Sleep -Seconds 1
        $errors = @(Adb logcat -d '*:E' | Select-String -Pattern 'RemoteViews|AppWidget|nest' | Select-Object -First 2) -join ' | '
        "      $result; launcher shows it: $([bool](Find "^Depth $depth$"))$(if ($errors) { "; errors: $errors" })"
    }
    "a poster drawn with SkiaSharp in the receiver's process:"
    $px = [int][math]::Ceiling(64 * [double](((Adb shell wm density) | Select-Object -Last 1) -replace '.*: ', '') / 160)
    foreach ($cold in @($true, $false, $false)) {
        if ($cold) { Kill-App }
        Adb logcat -c
        Send org.hultui.spike.widget.SKIA @('--ei', 'px', "$px")
        Wait-Log "skia poster $px" 15 | Out-Null
        "      $(if ($cold) { 'closed ' } else { 'running' }) $((Log 'skia drew' | Select-Object -Last 1) -replace '.*widget: ', ''); $((Log "skia poster $px" | Select-Object -Last 1) -replace '.*widget: ', '')"
    }
    Update-Widget
    Start-Sleep -Seconds 1
    Check ([bool](Wait-Node '^\+1$')) "the widget is back after the probes"
}

# --- Light and dark ----------------------------------------------------------------------------------
if ($Out) {
    New-Item -ItemType Directory -Force $Out | Out-Null
    $model = (((Adb shell getprop ro.product.model) -join '').Trim()) -replace '\W', ''
    function Shot([string] $name) { Adb shell screencap -p /sdcard/widget.png; Adb pull /sdcard/widget.png "$Out\widget-$model-$sdk-$name.png" | Out-Null }
    # The device's own setting is put back afterwards: a phone's owner may keep it dark.
    $was = ((Adb shell cmd uimode night) -join '') -replace '.*:\s*', ''
    if ($was -in 'yes', 'no') {
        $other = if ($was -eq 'yes') { 'no' } else { 'yes' }
        Shot $(if ($was -eq 'yes') { 'dark' } else { 'light' })
        Adb shell cmd uimode night $other | Out-Null
        Start-Sleep -Seconds 4
        Shot $(if ($other -eq 'yes') { 'dark' } else { 'light' })
        Adb shell cmd uimode night $was | Out-Null
        "screenshots in $Out (night mode back to $was)"
    } else {
        Shot current
        "one screenshot in ${Out}: night mode is $was, left alone"
    }
}

if ($failed) { "FAILED: $failed" } else { 'ALL PASSED' }
