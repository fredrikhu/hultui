# The release APK's smoke test: aperture-android.yml runs it on an emulator before the APK is signed
# with the release key, and it runs the same way at the desk:
#
#   pwsh scripts/android-release-smoke.ps1 -Apk <apk> [-Serial emulator-5554] [-Out artifacts/android-release-smoke]
#
# The APK is Aperture's Release build (trimmed, not debuggable), so none of the Debug switches
# scripts/android-smoke.ps1 relies on are there: no made-up library (-e demo), no -e env, no run-as.
# What it can check without a server:
#   1. the APK holds the app for both ABIs, libmpv for both, and libmpv's licence reports
#   2. it installs (any earlier Aperture is uninstalled first: a differently signed one would refuse),
#      and Android grants it the network: a Release build has only the permissions the app asks
#      for, where a Debug build has INTERNET from .NET for Android whether it asks or not
#   3. it starts and draws the sign-in page, read from the screen's accessibility tree (uiautomator),
#      which is also the TalkBack bridge working in the trimmed build
#   4. it is still running a few seconds on, with no crash in logcat
# Playback and the Keystore store under trimming were checked at the desk on the spike's Release
# build (docs/ANDROID.md, Releases). Screenshots and the whole logcat go to -Out.
param([Parameter(Mandatory)] [string] $Apk, [string] $Serial = 'emulator-5554', [string] $Out = 'artifacts/android-release-smoke')
$ErrorActionPreference = 'Stop'

$adb = (Get-Command adb -ErrorAction SilentlyContinue).Source
if (-not $adb -and $env:ANDROID_HOME) { $adb = Join-Path $env:ANDROID_HOME 'platform-tools/adb' }
if (-not $adb) { $adb = Join-Path $env:LOCALAPPDATA 'Android/Sdk/platform-tools/adb.exe' }
$package = 'org.hultui.aperture'
$activity = "$package/crc64a74877e600b1fa64.MainActivity"
# The sign-in page's lead line (ApertureApp's sign-in view): there before any server is known.
$signInText = 'Sign in to your Jellyfin server.'
New-Item -ItemType Directory -Force $Out | Out-Null

function Adb { & $adb -s $Serial @args }
$failed = 0
function Check([string] $what, [bool] $ok, [string] $detail = '') {
    if (-not $ok) { $script:failed++ }
    Write-Output ('{0}  {1}  {2}' -f $(if ($ok) { 'PASS' } else { 'FAIL' }), $what, $detail)
}
function Shot([string] $name) {
    Adb shell screencap -p "/sdcard/$name.png" | Out-Null
    Adb pull "/sdcard/$name.png" (Join-Path $Out "$name.png") 2>&1 | Out-Null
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
# The texts and descriptions on screen, from a uiautomator dump.
function ScreenTexts {
    $xml = ReadScreen
    @([regex]::Matches($xml, '(?:text|content-desc)="([^"]+)"') | ForEach-Object { [Net.WebUtility]::HtmlDecode($_.Groups[1].Value) })
}

# 1. What the APK holds.
Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip = [IO.Compression.ZipFile]::OpenRead((Resolve-Path $Apk))
try { $entries = @($zip.Entries | ForEach-Object FullName) } finally { $zip.Dispose() }
foreach ($abi in 'arm64-v8a', 'x86_64') {
    Check "apk: libmpv for $abi" ($entries -contains "lib/$abi/libmpv.so")
    Check "apk: libmpv's licence report for $abi" ($entries -contains "assets/licences/mpv-$abi.txt")
}

try {
    Adb wait-for-device
    # 2. Install.
    Adb uninstall $package 2>&1 | Out-Null
    $install = Adb install $Apk 2>&1
    Check 'install' ([bool]($install | Select-String 'Success')) ("$install" -replace '\s+', ' ')
    $permissions = "$(Adb shell dumpsys package $package)"
    Check 'the network permission (INTERNET) is granted' ($permissions -match 'android\.permission\.INTERNET: granted=true')

    # 3. The sign-in page. A first start in CI's emulator takes a while: poll.
    Adb logcat -c
    $start = Adb shell am start -W -n $activity 2>&1
    Check 'start' ([bool]($start | Select-String 'Status: ok')) ("$start" -replace '\s+', ' ')
    $deadline = (Get-Date).AddSeconds(120)
    do {
        Start-Sleep -Seconds 2
        $texts = ScreenTexts
    } until ($texts -contains $signInText -or (Get-Date) -gt $deadline)
    Check 'the sign-in page shows' ($texts -contains $signInText) ($texts -join ' | ')
    Shot 'sign-in'

    # 4. Still running, nothing crashed.
    Start-Sleep -Seconds 5
    $alive = "$(Adb shell pidof $package)".Trim()
    $crash = Adb logcat -d -v brief | Select-String 'FATAL EXCEPTION|HultUI failed|Fatal signal|Unhandled exception' | Select-Object -First 3
    Check 'still running, no crash' ([bool]$alive -and -not $crash) "pid $alive $crash"
}
finally {
    Adb logcat -d -v threadtime | Set-Content -Path (Join-Path $Out 'logcat.txt')
}

if ($failed) { Write-Output "$failed check(s) failed"; exit 1 }
Write-Output 'all release smoke checks passed'
