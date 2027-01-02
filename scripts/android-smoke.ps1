# Plan 20's Android smoke test: ci.yml's `android` job runs it on an emulator, and it runs the same
# way at the desk against an emulator or a device:
#
#   pwsh scripts/android-smoke.ps1 -Clip <video> [-Serial emulator-5554] [-Out artifacts/android-smoke]
#
# It installs the Debug APKs of the spike (spikes/AndroidHello) and Aperture, each built with
# -p:HultUIAndroid=true -p:EmbedAssembliesIntoApk=true (docs/ANDROID.md), and checks:
#   1. the spike draws its first frame with GL ES, not the software fallback, and a tap clicks
#   2. the Fluent sample (-e sample fluent) draws and keeps running
#   3. video (-e sample video -e file): the APK's libmpv plays -Clip, and frames keep coming
#   4. Aperture's made-up library (-e demo 1, no server) draws, and a launch by another intent
#      brings back the same process (one activity per task, HultUIActivity.LaunchMode)
#   5. Aperture keeps its process through a new theme colour (Android 12) and contrast level
#      (Android 14), which HultUI.Platform.Android.targets puts in the manifest
#   6. printing (-e sample printing): the pages are made with Android's print screen over the app, Back
#      cancels, and "Save as PDF" leaves a PDF in Downloads
# The clip is a file because the trimmed libmpv has no lavfi, so the sample's own default
# (av://lavfi:testsrc2) fails. A short H.264 test pattern does:
#   ffmpeg -f lavfi -i testsrc2=size=1280x720:rate=30:duration=10 -c:v libx264 -pix_fmt yuv420p -an smoke.mp4
# The startup trace (HULTUI_STARTUP, "first frame shown") is read with run-as, which a Debug build
# allows. Screenshots and the whole logcat go to -Out for the job's artifacts.
param([Parameter(Mandatory)] [string] $Clip, [string] $Serial = 'emulator-5554', [string] $Out = 'artifacts/android-smoke')
$ErrorActionPreference = 'Stop'

$adb = (Get-Command adb -ErrorAction SilentlyContinue).Source
if (-not $adb -and $env:ANDROID_HOME) { $adb = Join-Path $env:ANDROID_HOME 'platform-tools/adb' }
if (-not $adb) { $adb = Join-Path $env:LOCALAPPDATA 'Android/Sdk/platform-tools/adb.exe' }
$root = Split-Path $PSScriptRoot -Parent
$spikeApk = Join-Path $root 'spikes/AndroidHello/bin/Debug/net11.0-android/org.hultui.spike.androidhello-Signed.apk'
$apertureApk = Join-Path $root 'apps/Aperture/Aperture.Android/bin/Debug/net11.0-android/org.hultui.aperture-Signed.apk'
$spike = 'org.hultui.spike.androidhello'
$spikeActivity = "$spike/crc64ea9bba10985cac6f.MainActivity"
$aperture = 'org.hultui.aperture'
$apertureActivity = "$aperture/crc64a74877e600b1fa64.MainActivity"
New-Item -ItemType Directory -Force $Out | Out-Null

# The hosted emulator's connection to adb drops for a moment now and then (run 51989202287: 0.4 s). adb then
# says "device offline" and has not run the command, so this waits for the device and gives it again.
function Adb {
    for ($i = 1; ; $i++) {
        $said = @(& $adb -s $Serial @args 2>&1)
        $offline = $LASTEXITCODE -ne 0 -and "$($said | Where-Object { $_ -is [Management.Automation.ErrorRecord] })" -match 'device offline'
        if (-not $offline -or $i -ge 5) { break }
        Write-Host "the device was offline, so again: adb $args"
        & $adb -s $Serial wait-for-device
    }
    foreach ($line in $said) {
        if ($line -is [Management.Automation.ErrorRecord]) { Write-Error -ErrorRecord $line -ErrorAction Continue } else { $line }
    }
}
$failed = 0
function Check([string] $what, [bool] $ok, [string] $detail = '') {
    if (-not $ok) { $script:failed++ }
    Write-Output ('{0}  {1}  {2}' -f $(if ($ok) { 'PASS' } else { 'FAIL' }), $what, $detail)
}
# The spike's own lines (tag HultUISpike), message text only.
function SpikeLines { @(Adb logcat -d -s HultUISpike:I | Where-Object { $_ -match 'HultUISpike' } | ForEach-Object { ($_ -split 'HultUISpike\s*:\s*', 2)[1] }) }
# A package's startup trace, through run-as: empty until the app has written it.
function Trace([string] $package) { @(Adb shell run-as $package cat files/startup.txt 2>$null) }
# Polls until a line matches, or the time runs out: an emulator in CI is slower than the desk's.
function WaitFor([scriptblock] $lines, [string] $pattern, [int] $seconds) {
    $deadline = (Get-Date).AddSeconds($seconds)
    while ($true) {
        $hit = & $lines | Where-Object { $_ -match $pattern } | Select-Object -First 1
        if ($hit -or (Get-Date) -gt $deadline) { return $hit }
        Start-Sleep -Milliseconds 500
    }
}
function Shot([string] $name) {
    Adb shell screencap -p "/sdcard/$name.png" | Out-Null
    Adb pull "/sdcard/$name.png" (Join-Path $Out "$name.png") 2>&1 | Out-Null
}
# -S stops a running copy first: with one activity per task, a running app would come back as it
# was and not read the extras.
function Launch([string] $activity, [string[]] $extras) {
    $result = Adb shell am start -S -W -n $activity @extras 2>&1
    if (-not ($result | Select-String 'Status: ok')) { throw "start of $activity failed: $result" }
}
function ProcessId([string] $package) { "$(Adb shell pidof $package)".Trim() }
# How often Android has told the running app about a change (onConfigurationChanged), or made its
# activity anew instead, which ends the process.
function ActivityChanges { @(Adb logcat -d -s SDL:V | Where-Object { $_ -match 'onConfigurationChanged\(\)|onDestroy\(\)' }).Count }
# Changes one of the system's secure settings under Aperture, expects the change to reach it and
# its process to stay, and puts the setting back.
function CheckSetting([string] $what, [string] $setting, [string] $value) {
    $old = "$(Adb shell settings get secure $setting)".Trim()
    if (-not (ProcessId $aperture)) { Launch $apertureActivity @('-e', 'demo', '1'); Start-Sleep -Seconds 5 } # closed by the check before
    $before = ProcessId $aperture
    $seen = ActivityChanges
    try {
        Adb shell "settings put secure $setting '$value'"
        $told = WaitFor { (ActivityChanges) -gt $seen } 'True' 20
        Start-Sleep -Seconds 3
        $after = ProcessId $aperture
        Check "aperture: $what leaves it running" ($told -and $before -and $before -eq $after) "pid $before -> $after$(if (-not $told) { ', but the change never reached the app' })"
    }
    finally {
        if ($old -eq 'null') { Adb shell settings delete secure $setting | Out-Null } else { Adb shell "settings put secure $setting '$old'" }
        Start-Sleep -Seconds 3
    }
}
# Where to tap the Wait of a system "<app> isn't responding" dialog in a uiautomator dump: nothing
# when there is no such dialog, no X when it has no Wait.
function SystemDialogWait([string] $xml) {
    try { $nodes = @(([xml]$xml).SelectNodes('//node')) } catch { return }
    $title = $nodes | Where-Object { $_.GetAttribute('text') -match "isn.t responding" } | Select-Object -First 1
    if (-not $title) { return }
    $wait = $nodes | Where-Object { $_.GetAttribute('resource-id') -eq 'android:id/aerr_wait' -or $_.GetAttribute('text') -eq 'Wait' } | Select-Object -First 1
    $box = if ($wait) { [regex]::Match($wait.GetAttribute('bounds'), '^\[(\d+),(\d+)\]\[(\d+),(\d+)\]$') }
    if (-not $box.Success) { return [pscustomobject]@{ Title = $title.GetAttribute('text'); X = $null; Y = $null } }
    $n = 1..4 | ForEach-Object { [int]$box.Groups[$_].Value }
    [pscustomobject]@{ Title = $title.GetAttribute('text'); X = [int](($n[0] + $n[2]) / 2); Y = [int](($n[1] + $n[3]) / 2) }
}
# The screen's uiautomator dump. GitHub's hosted emulator now and then puts a system "Pixel Launcher
# isn't responding" dialog over the app (runs 47072034089, 47167930652): the dump is then the
# dialog's, and it takes the app's taps. Its Wait closes it and leaves the app running, so this taps
# Wait, says so, and reads again, up to 3 times. The old dump goes first: a dump that fails reads
# as an empty screen, not as the last one, whose dialog may be gone.
function ReadScreen {
    for ($i = 0; ; $i++) {
        Adb shell rm -f /sdcard/ui.xml 2>&1 | Out-Null
        Adb shell uiautomator dump /sdcard/ui.xml 2>&1 | Out-Null
        $xml = "$(Adb shell cat /sdcard/ui.xml 2>$null)"
        $wait = SystemDialogWait $xml
        if (-not $wait -or $i -ge 3) { return $xml }
        if ($null -eq $wait.X) { Write-Host "a system dialog covers the screen, with no Wait to tap: $($wait.Title)"; return $xml }
        Write-Host "a system dialog covered the screen: $($wait.Title); tapped its Wait at $($wait.X),$($wait.Y)"
        Adb shell input tap $wait.X $wait.Y
        Start-Sleep -Seconds 1
    }
}

# Taps what has a resource id, or a text, in the system's own screens, once it is there.
function TapOn([string] $what, [int] $seconds) {
    $deadline = (Get-Date).AddSeconds($seconds)
    do {
        $node = try { ([xml](ReadScreen)).SelectNodes('//node') | Where-Object { ($_.GetAttribute('resource-id') -match $what -or $_.GetAttribute('text') -match $what) -and $_.GetAttribute('enabled') -eq 'true' } | Select-Object -First 1 } catch { }
        $box = if ($node) { [regex]::Match($node.GetAttribute('bounds'), '^\[(\d+),(\d+)\]\[(\d+),(\d+)\]$') }
        if ($box -and $box.Success) {
            $n = 1..4 | ForEach-Object { [int]$box.Groups[$_].Value }
            Adb shell input tap ([int](($n[0] + $n[2]) / 2)) ([int](($n[1] + $n[3]) / 2))
            return $true
        }
        Start-Sleep -Milliseconds 500
    } while ((Get-Date) -lt $deadline)
    # What was there instead. The view tree is read from the activity: uiautomator has no dump of a screen that keeps moving.
    Write-Host "nothing to tap for '$what'. uiautomator: $(Adb shell uiautomator dump /sdcard/ui.xml 2>&1)"
    try {
        ([xml](ReadScreen)).SelectNodes('//node') | Where-Object { $_.GetAttribute('text') -or $_.GetAttribute('content-desc') } |
            ForEach-Object { Write-Host "  $($_.GetAttribute('resource-id')) '$($_.GetAttribute('text'))' '$($_.GetAttribute('content-desc'))' enabled $($_.GetAttribute('enabled')) $($_.GetAttribute('bounds'))" }
    } catch { Write-Host "  no dump: $_" }
    Adb shell dumpsys activity top | Where-Object { $_ -match '^\s*(ACTIVITY|View Hierarchy)|id/' } | Select-Object -Last 60 | ForEach-Object { Write-Host $_ }
    $false
}

try {
    Adb wait-for-device
    Check 'install the spike' ((Adb install -r $spikeApk 2>&1 | Select-String 'Success') -ne $null)
    Check 'install Aperture' ((Adb install -r $apertureApk 2>&1 | Select-String 'Success') -ne $null)

    # 1. The spike: first frame on GL ES, then a tap on its button.
    Adb logcat -c
    Adb shell run-as $spike rm -f files/startup.txt 2>$null | Out-Null
    Launch $spikeActivity @('-e', 'ticker', '0')
    $first = WaitFor { Trace $spike } 'first frame shown' 90
    Check 'spike: first frame shown' ([bool]$first) $first
    $trace = Trace $spike
    Check 'spike: GL ES, no software fallback' ([bool]($trace -match 'gl context') -and -not ($trace -match 'fell back to software')) (($trace -match 'SDL_CreateWindow|gl context') -join ' | ')
    $geometry = WaitFor { SpikeLines } '^geometry button' 30
    $scaleLine = SpikeLines | Where-Object { $_ -match 'display scale' } | Select-Object -Last 1
    if ($geometry -and $scaleLine) {
        $null = ReadScreen
        $scale = [double]::Parse(($scaleLine -replace '.*display scale\s*', ''), [Globalization.CultureInfo]::InvariantCulture)
        $nums = [regex]::Matches($geometry, '-?[\d.]+') | ForEach-Object { [double]::Parse($_.Value, [Globalization.CultureInfo]::InvariantCulture) }
        $x = [int][math]::Round(($nums[0] + $nums[2] / 2) * $scale)
        $y = [int][math]::Round(($nums[1] + $nums[3] / 2) * $scale)
        Adb shell input tap $x $y
        $click = WaitFor { SpikeLines } '^click 1$' 15
        $taps = 'one tap'
        # A system dialog that came up in the meantime takes the tap: close it and tap once more.
        # A late first click still counts, as "click 1" is read from the whole log.
        if (-not $click) {
            $null = ReadScreen
            Adb shell input tap $x $y
            $click = WaitFor { SpikeLines } '^click 1$' 15
            $taps = 'no click in 15 s, so tapped again'
        }
        Check 'spike: a tap clicks the button' ([bool]$click) "tap at $x,$y (scale $scale), $taps"
    }
    else { Check 'spike: geometry logged' $false (SpikeLines -join ' | ') }
    Shot 'spike'

    # 2. The Fluent sample: it draws, and is still running a few seconds on.
    Adb logcat -c
    Adb shell run-as $spike rm -f files/startup.txt 2>$null | Out-Null
    Launch $spikeActivity @('-e', 'sample', 'fluent')
    $first = WaitFor { Trace $spike } 'first frame shown' 90
    Check 'fluent: first frame shown' ([bool]$first) $first
    Start-Sleep -Seconds 5
    $failure = SpikeLines | Where-Object { $_ -match 'HultUI failed' } | Select-Object -First 1
    Check 'fluent: still running, no failure' ([bool](ProcessId $spike) -and -not $failure) $failure
    Shot 'fluent'

    # 3. Video: the clip through the APK's libmpv, onto GL ES. It goes in through run-as, which a
    # debuggable app allows on any device: the shell reads it, the app's own user writes it.
    $name = Split-Path $Clip -Leaf
    Adb push (Resolve-Path $Clip) "/data/local/tmp/$name" 2>&1 | Out-Null
    Adb shell "cat /data/local/tmp/$name | run-as $spike sh -c 'mkdir -p files && cat > files/$name'"
    Adb logcat -c
    Launch $spikeActivity @('-e', 'sample', 'video', '-e', 'file', "/data/user/0/$spike/files/$name")
    $first = WaitFor { SpikeLines } '^video: (first frame at|libmpv not available)' 90
    Check 'video: libmpv loads and a first frame arrives' ($first -match 'first frame') $first
    # Playing, at 10 frames in 2 s or more: the first report after the start can be slow.
    $report = WaitFor { SpikeLines } '^video: Playing at .*, ([1-9]\d|\d{3,}) frames in 2 s' 30
    $last = SpikeLines | Where-Object { $_ -match '^video: ' } | Select-Object -Last 1
    Check 'video: plays on' ([bool]$report) $(if ($report) { $report } else { $last })
    Shot 'video'
    Adb shell am force-stop $spike

    # 4. Aperture's made-up library, and a launch by another intent: the same process comes back.
    Adb logcat -c
    Adb shell run-as $aperture rm -f files/startup.txt 2>$null | Out-Null
    Launch $apertureActivity @('-e', 'demo', '1', '-e', 'env', "HULTUI_STARTUP=/data/user/0/$aperture/files/startup.txt")
    $first = WaitFor { Trace $aperture } 'first frame shown' 120
    Check 'aperture: first frame shown' ([bool]$first) $first
    Start-Sleep -Seconds 5
    Shot 'aperture'
    $before = ProcessId $aperture
    Adb shell input keyevent KEYCODE_HOME
    Start-Sleep -Seconds 3
    Adb shell am start -W -a android.intent.action.MAIN -c android.intent.category.LAUNCHER -n $apertureActivity | Out-Null
    Start-Sleep -Seconds 3
    $after = ProcessId $aperture
    $exited = Adb logcat -d -s SDL:V | Select-String 'activity finished'
    Check 'aperture: a launch by another intent resumes it' ($before -and $before -eq $after -and -not $exited) "pid $before -> $after"

    # 5. The system's colours change under the open app.
    $api = [int]"$(Adb shell getprop ro.build.version.sdk)".Trim()
    if ($api -ge 31) {
        CheckSetting 'a new theme colour' 'theme_customization_overlay_packages' '{"android.theme.customization.system_palette":"B3261E","android.theme.customization.color_source":"preset","android.theme.customization.theme_style":"TONAL_SPOT"}'
    }
    if ($api -ge 34) { CheckSetting 'a new contrast level' 'contrast_level' '1.0' }

    # 6. Printing: Android's print screen covers the app, which makes the pages from behind it.
    foreach ($way in 'cancelled', 'printed') {
        Adb logcat -c
        Launch $spikeActivity @('-e', 'sample', 'printing')
        $made = WaitFor { SpikeLines } '^printing: (page 3 of 3|failed|a print screen: False)' 90
        $over = WaitFor { Adb shell dumpsys activity activities } 'ResumedActivity.*printspooler' 20
        Check "printing: three pages, made behind the print screen ($way)" ($over -and $made -match 'page 3 of 3') $made
        if ($way -eq 'printed') {
            # A new device says "Select a printer", and has no print button until one is picked. Then the system asks where the PDF goes.
            Adb shell 'rm -f /sdcard/Download/HultUI\ smoke\ test*.pdf' | Out-Null
            $printer = (TapOn 'printspooler:id/destination_spinner$|^Select a printer$' 30) -and (TapOn '^Save as PDF$' 15)
            $button = TapOn 'printspooler:id/print_button$' 30
            Shot 'printing'
            $save = TapOn '^android:id/button1$' 30
            $detail = "printer: $printer, print button: $button, save button: $save"
        }
        else {
            Start-Sleep -Seconds 2
            Adb shell input keyevent KEYCODE_BACK
            $detail = ''
        }
        $heard = WaitFor { SpikeLines } '^printing: (printed|cancelled|failed)' 30
        Check "printing: the app hears that it was $way" ($heard -eq "printing: $way") "$heard $detail"
        if ($heard -ne "printing: $way") {
            Adb shell dumpsys print | Select-Object -First 60 | ForEach-Object { Write-Host $_ }
            # What the print screen's own process says, and the app, without what each uiautomator dump adds.
            $spooler = ProcessId 'com.android.printspooler'
            Adb logcat -d -v threadtime | Where-Object { ($_ -match "^\S+ \S+ +$spooler " -or $_ -match 'print|pdf|HultUI') -and $_ -notmatch 'AccessibilityNodeInfoDumper|accessibility o|report=' } |
                Select-Object -Last 80 | ForEach-Object { Write-Host $_ }
        }
    }
    $pdf = WaitFor { Adb shell 'head -c 4 /sdcard/Download/HultUI\ smoke\ test*.pdf 2>/dev/null' } '%PDF' 20
    Check 'printing: "Save as PDF" writes one' ([bool]$pdf) "$pdf"
    Shot 'printed'
}
finally {
    Adb logcat -d -v threadtime | Set-Content -Path (Join-Path $Out 'logcat.txt')
}

if ($failed) { Write-Output "$failed check(s) failed"; exit 1 }
Write-Output 'all Android smoke checks passed'
