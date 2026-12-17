# Windows' closed-app checks for system notifications (docs/design/NOTIFICATIONS.md §3), on a published
# sample: a scheduled toast arrives with the app closed, and a click on it, made as the shell makes one
# (create the app's CustomActivator class, call Activate), starts the app, which raises Activated. Then
# a press on a background button of a toast, with the app closed again, starts it and raises
# ButtonPressed (docs/design/NOTIFICATION-BUTTONS.md §6).
#
#   dotnet publish samples/HultUI.Samples.Notifications -c Release -r win-x64 -o <dir>
#   powershell.exe -NoProfile -ExecutionPolicy Bypass -File scripts\windows-check.ps1 -Exe <dir>\HultUI.Samples.Notifications.exe
#
# Windows PowerShell 5.1, for its WinRT types. Run it from a normal shell: a packaged host (an MSIX
# app's terminal) keeps HKCU\Software\Classes writes in a private copy, so COM never sees the class and
# the click fails with REGDB_E_CLASSNOTREG. The toast pops up on screen; the click starts the app's
# window, which this script leaves open.
param([Parameter(Mandatory)][string]$Exe, [int]$Seconds = 15)
$ErrorActionPreference = 'Stop'
$aumid = 'org.hultui.samples.Notifications'
$log = Join-Path $env:TEMP 'hultui-notifications-sample.log'
Remove-Item $log -ErrorAction SilentlyContinue
$failed = $false
function Check([bool]$ok, [string]$what) {
    if ($ok) { "PASS  $what" } else { "FAIL  $what"; $script:failed = $true }
}

[void][Windows.UI.Notifications.ToastNotificationManager, Windows.UI.Notifications, ContentType = WindowsRuntime]
function Scheduled { @([Windows.UI.Notifications.ToastNotificationManager]::CreateToastNotifier($aumid).GetScheduledToastNotifications() | ForEach-Object { $_.Tag }) }
function Shown { @([Windows.UI.Notifications.ToastNotificationManager]::History.GetHistory($aumid) | ForEach-Object { $_.Tag }) }

& $Exe --run cancel-all facts schedule closed-check $Seconds
Check ($LASTEXITCODE -eq 0) "the sample scheduled and exited"
Check (@(Get-Process HultUI.Samples.Notifications -ErrorAction SilentlyContinue).Count -eq 0) "no sample is running"
Check ((Scheduled) -contains 'closed-check') "Windows holds the scheduled toast"

Start-Sleep -Seconds ($Seconds + 6)
Check (-not ((Scheduled) -contains 'closed-check')) "it left the schedule at its time"
Check ((Shown) -contains 'closed-check') "it is in Action Center, with the app closed (shown: $((Shown) -join ', '))"

$clsid = (Get-ItemProperty "HKCU:\Software\Classes\AppUserModelId\$aumid").CustomActivator
"      CustomActivator $clsid -> $((Get-ItemProperty "HKCU:\Software\Classes\CLSID\$clsid\LocalServer32").'(default)')"
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
[ComImport, Guid("53E31837-6600-4A81-9395-75CFFE746F94"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface INotificationActivationCallback
{
    void Activate([MarshalAs(UnmanagedType.LPWStr)] string appUserModelId,
        [MarshalAs(UnmanagedType.LPWStr)] string invokedArgs, IntPtr data, uint count);
}
public static class Shell
{
    public static void Click(Guid clsid, string appId, string launch)
    {
        var callback = (INotificationActivationCallback)Activator.CreateInstance(Type.GetTypeFromCLSID(clsid));
        callback.Activate(appId, launch, IntPtr.Zero, 0);
        Marshal.ReleaseComObject(callback);
    }
}
'@
$t = [Diagnostics.Stopwatch]::StartNew()
[Shell]::Click([Guid]$clsid, $aumid, 'closed-check')
"      Activate returned after $($t.ElapsedMilliseconds) ms"
for ($i = 0; $i -lt 60 -and -not (Test-Path $log); $i++) { Start-Sleep -Milliseconds 250 }
Check (Test-Path $log) "the click started the app and raised Activated, $($t.ElapsedMilliseconds) ms after it"
Get-Content $log -ErrorAction SilentlyContinue | ForEach-Object { "      $_" }
Get-CimInstance Win32_Process -Filter "Name='HultUI.Samples.Notifications.exe'" | ForEach-Object { "      running: pid $($_.ProcessId) $($_.CommandLine)" }

# ── A press on a background button, with the app closed ──
Get-Process HultUI.Samples.Notifications -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Seconds 1
Remove-Item $log -ErrorAction SilentlyContinue
& $Exe --run cancel-all show-buttons press-check
Check ($LASTEXITCODE -eq 0) "the sample showed a toast with buttons and exited"
Check ((Shown) -contains 'press-check') "the toast with buttons is in Action Center"
$t = [Diagnostics.Stopwatch]::StartNew()
[Shell]::Click([Guid]$clsid, $aumid, 'hultui-button:b:done:press-check')
function Logged([string]$text) { (Test-Path $log) -and [bool](Select-String -Path $log -SimpleMatch $text -Quiet) }
for ($i = 0; $i -lt 60 -and -not (Logged 'pressed press-check done'); $i++) { Start-Sleep -Milliseconds 250 }
Check (Logged 'pressed press-check done') "the press started the app and raised ButtonPressed, $($t.ElapsedMilliseconds) ms after it"
Check (-not (Logged 'activated')) "and not Activated"
Get-Content $log -ErrorAction SilentlyContinue | ForEach-Object { "      $_" }
Get-CimInstance Win32_Process -Filter "Name='HultUI.Samples.Notifications.exe'" | ForEach-Object { "      running: pid $($_.ProcessId) $($_.CommandLine)" }
if ($failed) { "FAILED"; exit 1 } else { "ALL PASSED" }
