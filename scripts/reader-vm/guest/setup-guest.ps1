# HultUI reader VM: one-time guest setup (Windows PowerShell 5.1, in the guest only).
#
# Run by Install-GuestTools.ps1 over PowerShell Direct, as the guest's own account "reader", elevated, in a
# service session. Expects the payload in C:\harness\payload (see Install-GuestTools.ps1). Idempotent.
# docs/plans/24-reader-vm.md, sections 2.4 and 3.2.

param([string]$Payload = 'C:\harness\payload')
$ErrorActionPreference = 'Stop'
$log = 'C:\harness\setup.log'
function Say($m) { $line = '{0:HH:mm:ss} {1}' -f (Get-Date), $m; Write-Output $line; Add-Content -Path $log -Value $line }
function Set-Reg($path, $name, $value, $type = 'DWord') {
    if (-not (Test-Path $path)) { New-Item -Path $path -Force | Out-Null }
    New-ItemProperty -Path $path -Name $name -Value $value -PropertyType $type -Force | Out-Null
}

foreach ($d in 'C:\harness\out', 'C:\harness\inbox', 'C:\harness\outbox', 'C:\tools', 'C:\apps', 'C:\fixtures') {
    New-Item -ItemType Directory -Force -Path $d | Out-Null
}
Set-ExecutionPolicy -Scope LocalMachine -ExecutionPolicy Bypass -Force

# --- quiet guest: no prompts, no lock, no sleep, no toasts, fewer idle jobs --------------------------------
Say 'policies'
# UAC stays on (apps run at normal integrity, as on real hardware); an admin's elevation needs no prompt.
Set-Reg 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System' 'ConsentPromptBehaviorAdmin' 0
Set-Reg 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System' 'PromptOnSecureDesktop' 0
Set-Reg 'HKLM:\SOFTWARE\Policies\Microsoft\Windows\Personalization' 'NoLockScreen' 1
Set-Reg 'HKCU:\Control Panel\Desktop' 'ScreenSaveActive' '0' 'String'
Set-Reg 'HKCU:\Control Panel\Desktop' 'ForegroundLockTimeout' 0
Set-Reg 'HKCU:\Software\Microsoft\Windows\CurrentVersion\PushNotifications' 'ToastEnabled' 0
Set-Reg 'HKCU:\Software\Policies\Microsoft\Windows\CurrentVersion\PushNotifications' 'NoToastApplicationNotification' 1
Set-Reg 'HKCU:\Software\Microsoft\Windows\CurrentVersion\UserProfileEngagement' 'ScoobeSystemSettingEnabled' 0
foreach ($n in 'SubscribedContent-310093Enabled', 'SubscribedContent-338389Enabled', 'SoftLandingEnabled', 'SystemPaneSuggestionsEnabled') {
    Set-Reg 'HKCU:\Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager' $n 0
}
# OneDrive's setup at the first sign-in starts OneDrive, whose empty window takes the foreground from the app of
# a run's first check (plan 24, 2.7). With its own policy against its use it opens no window and ends.
Set-Reg 'HKLM:\SOFTWARE\Policies\Microsoft\Windows\OneDrive' 'DisableFileSyncNGSC' 1
& powercfg.exe /hibernate off
foreach ($s in 'monitor-timeout-ac', 'standby-timeout-ac', 'disk-timeout-ac', 'hibernate-timeout-ac') { & powercfg.exe /change $s 0 }
foreach ($svc in 'WSearch', 'SysMain', 'DiagTrack', 'wuauserv', 'MapsBroker', 'XblAuthManager', 'XblGameSave') {
    try { Stop-Service -Name $svc -Force -ErrorAction Stop } catch { }
    try { Set-Service -Name $svc -StartupType Disabled -ErrorAction Stop } catch { Say "  cannot disable $svc" }
}
try {
    Add-MpPreference -ExclusionPath 'C:\harness', 'C:\tools', 'C:\apps', 'C:\fixtures'
    Set-MpPreference -ScanScheduleDay 8 -DisableCatchupFullScan $true -DisableCatchupQuickScan $true
} catch { Say "  Defender settings: $_" }

# --- tools ----------------------------------------------------------------------------------------------
Say 'ffmpeg'
if (-not (Test-Path 'C:\tools\ffmpeg\bin\ffmpeg.exe')) {
    $tmp = 'C:\harness\x-ffmpeg'
    Expand-Archive -Path (Join-Path $Payload 'ffmpeg.zip') -DestinationPath $tmp -Force
    $top = Get-ChildItem $tmp -Directory | Select-Object -First 1
    Move-Item $top.FullName 'C:\tools\ffmpeg'
    Remove-Item $tmp -Recurse -Force
}
Say 'git'
if (-not (Test-Path 'C:\tools\git\cmd\git.exe')) {
    New-Item -ItemType Directory -Force -Path 'C:\tools\git' | Out-Null
    & tar.exe -xf (Join-Path $Payload 'git.tar') -C 'C:\tools\git'
    if ($LASTEXITCODE -ne 0) { throw "tar git: $LASTEXITCODE" }
}
$machinePath = [Environment]::GetEnvironmentVariable('Path', 'Machine')
foreach ($p in 'C:\tools\ffmpeg\bin', 'C:\tools\git\cmd') {
    if ($machinePath -notlike "*$p*") { $machinePath = "$machinePath;$p" }
}
[Environment]::SetEnvironmentVariable('Path', $machinePath, 'Machine')
& 'C:\tools\git\cmd\git.exe' config --system user.name 'Fixture Author'
& 'C:\tools\git\cmd\git.exe' config --system user.email 'fixture@example.invalid'
& 'C:\tools\git\cmd\git.exe' config --system init.defaultBranch main

# --- audio: the only sound device ----------------------------------------------------------------------
Say 'VB-CABLE'
$haveCable = @(Get-CimInstance Win32_SoundDevice -ErrorAction SilentlyContinue | Where-Object { $_.Name -like '*VB-Audio*' }).Count -gt 0
if (-not $haveCable) {
    $tmp = 'C:\harness\x-vbcable'
    Expand-Archive -Path (Join-Path $Payload 'vbcable.zip') -DestinationPath $tmp -Force
    $sys = Get-ChildItem $tmp -Recurse -Filter '*.cat' | Select-Object -First 1
    if ($sys) {
        $cert = (Get-AuthenticodeSignature $sys.FullName).SignerCertificate
        if ($cert) {
            $store = [System.Security.Cryptography.X509Certificates.X509Store]::new('TrustedPublisher', 'LocalMachine')
            $store.Open('ReadWrite'); $store.Add($cert); $store.Close()
        }
    }
    $setup = Get-ChildItem $tmp -Recurse -Filter 'VBCABLE_Setup_x64.exe' | Select-Object -First 1
    $p = Start-Process -FilePath $setup.FullName -ArgumentList '-i', '-h' -Wait -PassThru
    Say "  setup exit $($p.ExitCode)"
}
Get-CimInstance Win32_SoundDevice | ForEach-Object { Say "  sound device: $($_.Name) ($($_.Status))" }

# --- NVDA ----------------------------------------------------------------------------------------------
Say 'NVDA'
$nvdaExe = 'C:\Program Files\NVDA\nvda.exe'
if (-not (Test-Path $nvdaExe)) {
    $before = @(Get-Process -Name nvda -ErrorAction SilentlyContinue | ForEach-Object Id)
    $p = Start-Process -FilePath (Join-Path $Payload 'nvda.exe') -ArgumentList '--install-silent' -Wait -PassThru
    Say "  install exit $($p.ExitCode)"
    Start-Sleep -Seconds 5
    # The installer may start NVDA in this service session; stop only the copies it started.
    Get-Process -Name nvda, nvda_slave -ErrorAction SilentlyContinue | Where-Object { $before -notcontains $_.Id } |
        ForEach-Object { Say "  stopping installer-started $($_.Name) $($_.Id)"; Stop-Process -Id $_.Id -Force }
}
$nvdaCfg = Join-Path $env:APPDATA 'nvda'
New-Item -ItemType Directory -Force -Path (Join-Path $nvdaCfg 'scratchpad\globalPlugins') | Out-Null
Copy-Item (Join-Path $Payload 'speechSpy.py') (Join-Path $nvdaCfg 'scratchpad\globalPlugins\speechSpy.py') -Force
# configobj format, tab-indented, checked against NVDA 2026.3's configSpec.py. IO logging puts every spoken
# sequence and every key in nvda.log too. Typed-character echo: 1 = in edit controls (NVDA's default).
# NVDA's key: NVDAModifierKeys default 6 = numpad Insert + extended Insert (the virtual keyboard's Insert).
$ini = @"
[general]
	language = en
	showWelcomeDialogAtStartup = False
	askToExit = False
	loggingLevel = IO
[update]
	autoCheck = False
	startupNotification = False
	allowUsageStats = False
	askedAllowUsageStats = True
[development]
	enableScratchpadDir = True
[speech]
	synth = oneCore
[keyboard]
	speakTypedCharacters = 1
	speakTypedWords = 0
"@
[IO.File]::WriteAllText((Join-Path $nvdaCfg 'nvda.ini'), $ini.Replace("`r`n", "`n"))

# --- Narrator: no first-run screens ---------------------------------------------------------------------
Say 'Narrator'
# Measured on build 26300: Narrator's first start opens "Narrator updates" (five pages, which takes the
# focus and is read aloud for half a minute) unless these say it was seen. No other first-run screen
# showed.
Set-Reg 'HKCU:\Software\Microsoft\Narrator' 'DiscoverabilityDialogRegistryReset' 6
Set-Reg 'HKCU:\Software\Microsoft\Narrator' 'DiscoverabilityDialogDoneCount' 1

# --- the agent, at sign-in, in the desktop session, not elevated ----------------------------------------
Say 'agent task'
Copy-Item (Join-Path $Payload 'agent.ps1') 'C:\harness\agent.ps1' -Force
Copy-Item (Join-Path $Payload 'fixtures.ps1') 'C:\harness\fixtures.ps1' -Force
Copy-Item (Join-Path $Payload 'desktop.ps1') 'C:\harness\desktop.ps1' -Force
$action = New-ScheduledTaskAction -Execute 'powershell.exe' -Argument '-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File C:\harness\agent.ps1'
$trigger = New-ScheduledTaskTrigger -AtLogOn -User "$env:COMPUTERNAME\reader"
$principal = New-ScheduledTaskPrincipal -UserId "$env:COMPUTERNAME\reader" -LogonType Interactive -RunLevel Limited
$settings = New-ScheduledTaskSettingsSet -ExecutionTimeLimit ([TimeSpan]::Zero) -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -MultipleInstances IgnoreNew
Register-ScheduledTask -TaskName 'HultUI reader agent' -Action $action -Trigger $trigger -Principal $principal -Settings $settings -Force | Out-Null

Say 'done'
