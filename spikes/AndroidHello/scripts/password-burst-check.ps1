# A burst of keys into a password field while a password manager's list shows under it
# (docs/design/AUTOFILL.md §8). Starts the spike's sign-in form (-e sample password), makes the
# test autofill service (spikes/AutofillTestService, installed) the device's for the run, and
# through `adb shell input text`, which sends a key down and up per character with no delay:
#   1. a fresh focus on the token field: the list shows, and 64 characters arrive intact;
#   2. the list hides once the burst is over;
#   3. focus moved from the address field with the keyboard up: 64 characters arrive intact;
#   4. Android dropped no key on the way;
#   5. the login picked from the list fills the field.
# Before the fix a third of the burst was lost (§8). Reads the spike's logcat lines (tag HultUISpike).
#   pwsh spikes/AndroidHello/scripts/password-burst-check.ps1 [-Serial emulator-5554]
param([string] $Serial = 'emulator-5554')
$ErrorActionPreference = 'Stop'
$adb = "$env:LOCALAPPDATA\Android\Sdk\platform-tools\adb.exe"
$package = 'org.hultui.spike.androidhello'
$activity = "$package/crc64ea9bba10985cac6f.MainActivity"
$service = 'org.hultui.autofilltest/org.hultui.autofilltest.TestAutofillService'
# Lower and upper case, digits, '-' and '_': what an API token holds.
$token = 'aB3-xY_9qWe7-Rt_Zu1o-Pk2_Lm4n-Hj5_Gf6d-Sa8_Qw0e-Rt1_Yu2i-Op3_As4'
function Adb { & $adb -s $Serial @args }
function Lines { @(Adb logcat -d -s HultUISpike:I | Where-Object { $_ -match 'HultUISpike' } | ForEach-Object { ($_ -split 'HultUISpike\s*:\s*', 2)[1] }) }
$failed = 0
function Check([string] $what, [bool] $ok, [string] $detail) {
    if (-not $ok) { $script:failed++ }
    Write-Output ("{0}  {1}  {2}" -f ($(if ($ok) { 'PASS' } else { 'FAIL' })), $what, $detail)
}
# The list's window, as [left, top, right, bottom], or $null while none shows.
function ListFrame {
    $windows = @(Adb shell dumpsys window windows)
    $at = ($windows | Select-String 'Window\{[0-9a-f]+ u0 Autofill UI\}:' | Select-Object -First 1).LineNumber
    if (-not $at) { return $null }
    $frame = $windows[$at..([Math]::Min($at + 80, $windows.Count - 1))] | Select-String 'frame=\[(\d+),(\d+)\]\[(\d+),(\d+)\]' | Select-Object -First 1
    if (-not $frame) { return $null }
    @(1..4 | ForEach-Object { [int]$frame.Matches[0].Groups[$_].Value })
}
function WaitForList {
    foreach ($i in 1..15) { if ($frame = ListFrame) { return $frame }; Start-Sleep -Milliseconds 200 }
    $null
}
# Starts the sample and returns the two fields' centres in pixels: address x, y, token x, y.
function Open-Form {
    Adb shell am force-stop $package
    Adb logcat -c
    $started = Adb shell am start -W -n $activity -e sample password 2>&1
    if (-not ($started | Select-String 'Status: ok')) { throw "start failed: $started" }
    Start-Sleep -Seconds 4
    $fields = Lines | Where-Object { $_ -match '^fields' } | Select-Object -Last 1
    $scaleLine = Lines | Where-Object { $_ -match 'display scale' } | Select-Object -Last 1
    if (-not $fields -or -not $scaleLine) { throw "no field geometry in logcat: $(Lines -join "`n")" }
    $scale = [double]::Parse(($scaleLine -replace '.*display scale\s*', ''), [Globalization.CultureInfo]::InvariantCulture)
    $n = [regex]::Matches($fields, '-?[\d.]+') | ForEach-Object { [double]::Parse($_.Value, [Globalization.CultureInfo]::InvariantCulture) }
    @([int](($n[0] + $n[2] / 2) * $scale), [int](($n[1] + $n[3] / 2) * $scale),
      [int](($n[4] + $n[6] / 2) * $scale), [int](($n[5] + $n[7] / 2) * $scale))
}
function Token { (Lines | Where-Object { $_ -match '^token ' } | Select-Object -Last 1) -replace '^token \d+ "(.*)"$', '$1' }
function Burst([int[]] $at) {
    Adb shell input tap $at[2] $at[3]
    $list = WaitForList
    Start-Sleep -Milliseconds 500
    Adb shell input text "'$token'"
    Start-Sleep -Milliseconds 2500
    return $list
}

$before = (Adb shell settings get secure autofill_service).Trim()
Adb shell settings put secure autofill_service $service
try {
    # 1 and 2. A fresh focus.
    $at = Open-Form
    $list = Burst $at
    Check 'the list shows under the token field' ($null -ne $list) "frame $($list -join ',')"
    $got = Token
    Check 'a 64-character burst arrives intact (fresh focus)' ($got -ceq $token) "got $($got.Length): $got"
    Check 'the list hides after the burst' ($null -eq (ListFrame)) ''
    $dropped = @(Adb logcat -d | Select-String 'Dropping event \(no window focus\)|Not creating InputTarget for .*Autofill UI').Count

    # 3. Focus moved from the address field, the keyboard up.
    $at = Open-Form
    Adb shell input tap $at[0] $at[1]
    Start-Sleep -Milliseconds 1500
    Adb shell input text "'http://10.0.2.2:5080'"
    Start-Sleep -Milliseconds 800
    $list = Burst $at
    $got = Token
    Check 'a 64-character burst arrives intact (focus moved)' ($null -ne $list -and $got -ceq $token) "list $($null -ne $list), got $($got.Length): $got"
    $dropped += @(Adb logcat -d | Select-String 'Dropping event \(no window focus\)|Not creating InputTarget for .*Autofill UI').Count

    # 4. Nothing dropped on the way.
    Check 'Android dropped no key' ($dropped -eq 0) "$dropped dropped-key lines in logcat"

    # 5. The login picked from the list.
    $at = Open-Form
    Adb shell input tap $at[2] $at[3]
    $list = WaitForList
    # A tap the moment the list appears does nothing; a second later it picks.
    Start-Sleep -Milliseconds 1000
    if ($list) { Adb shell input tap ([int](($list[0] + $list[2]) / 2)) ([int](($list[1] + $list[3]) / 2)) }
    Start-Sleep -Milliseconds 2000
    $got = Token
    Check 'the login picked from the list fills the field' ($got -ceq 'test-secret') "got '$got'"
}
finally {
    Adb shell am force-stop $package
    if ($before -and $before -ne 'null') { Adb shell settings put secure autofill_service $before }
    else { Adb shell settings delete secure autofill_service | Out-Null }
}

if ($failed) { Write-Output "$failed check(s) failed"; exit 1 }
Write-Output 'all password burst checks passed'
