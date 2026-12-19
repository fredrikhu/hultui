<#
.SYNOPSIS
Makes the reader VM from the Windows 11 evaluation ISO, unattended. docs/plans/24-reader-vm.md, 2.1 and 3.2.

.DESCRIPTION
Needs Hyper-V on and the user in "Hyper-V Administrators" (no elevation). Holds the timing lock while the VM
runs. Opens no window on the host: the install is driven by the answer file, and the one key Setup needs
("Press any key to boot from CD or DVD") goes to the VM's virtual keyboard.

The guest has no network adapter. Its account is "reader", with a random password kept DPAPI-protected in
D:\HultUI-ReaderVM\vm\guest-credential.xml.
#>
param(
    [string]$IsoPath,
    [int]$MemoryGB = 8,
    [int]$ProcessorCount = 4,
    [int]$DiskGB = 64,
    [int]$InstallTimeoutMinutes = 120
)
$ErrorActionPreference = 'Stop'
Import-Module (Join-Path $PSScriptRoot 'ReaderVm.psm1') -Force
$c = Get-ReaderVmConfig
$name = $c.VmName

if (Get-VM -Name $name -ErrorAction SilentlyContinue) { throw "VM $name exists; delete it first to rebuild (plan 24, 3.4)" }
if (-not $IsoPath) {
    $IsoPath = Get-ChildItem (Join-Path $c.Downloads 'win11') -Filter '*.iso' | Select-Object -First 1 -ExpandProperty FullName
}
if (-not (Test-Path $IsoPath)) { throw "no ISO at '$IsoPath'" }

$vmDir = Join-Path $c.VmDir $name
New-Item -ItemType Directory -Force -Path $vmDir | Out-Null

# --- the guest's test credential ------------------------------------------------------------------------
$chars = [char[]]'ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnpqrstuvwxyz23456789'
$bytes = [byte[]]::new(20); [Security.Cryptography.RandomNumberGenerator]::Fill($bytes)
$password = -join ($bytes | ForEach-Object { $chars[$_ % $chars.Length] })
$cred = [pscredential]::new('reader', (ConvertTo-SecureString $password -AsPlainText -Force))
$cred | Export-Clixml -Path $c.Credential

# --- the answer file, on an ISO of its own (IMAPI2, built into Windows) ----------------------------------
$stage = Join-Path $vmDir 'unattend-stage'
New-Item -ItemType Directory -Force -Path $stage | Out-Null
$xml = (Get-Content (Join-Path $PSScriptRoot 'autounattend.xml') -Raw).Replace('@@PASSWORD@@', $password)
[IO.File]::WriteAllText((Join-Path $stage 'autounattend.xml'), $xml)
$unattendIso = Join-Path $vmDir 'unattend.iso'
if (-not ('ReaderVm.IsoWriter' -as [type])) {
    Add-Type -TypeDefinition @'
using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
namespace ReaderVm {
public static class IsoWriter {
    public static void Write(object imageStream, string path) {
        var s = (IStream)imageStream;
        var buf = new byte[1 << 16];
        IntPtr read = Marshal.AllocHGlobal(sizeof(int));
        try {
            using (var f = File.Create(path)) {
                while (true) {
                    s.Read(buf, buf.Length, read);
                    int n = Marshal.ReadInt32(read);
                    if (n <= 0) break;
                    f.Write(buf, 0, n);
                }
            }
        } finally { Marshal.FreeHGlobal(read); }
    }
}
}
'@
}
$fsi = New-Object -ComObject IMAPI2FS.MsftFileSystemImage
$fsi.FileSystemsToCreate = 3      # ISO 9660 + Joliet
$fsi.VolumeName = 'UNATTEND'
$fsi.Root.AddTree($stage, $false)
[ReaderVm.IsoWriter]::Write($fsi.CreateResultImage().ImageStream, $unattendIso)
Remove-Item $stage -Recurse -Force    # the password stays only in the ISO (deleted after the install)

Enter-TimingLock -Who 'reader-vm:create'
try {
    $vhd = Join-Path $vmDir 'os.vhdx'
    New-VM -Name $name -Generation 2 -MemoryStartupBytes ([int64]$MemoryGB * 1GB) -NewVHDPath $vhd `
        -NewVHDSizeBytes ([int64]$DiskGB * 1GB) -Path $c.VmDir | Out-Null
    Get-VMNetworkAdapter -VMName $name | Remove-VMNetworkAdapter          # no network at all
    Set-VMProcessor -VMName $name -Count $ProcessorCount
    Set-VMMemory -VMName $name -DynamicMemoryEnabled $false
    Set-VM -Name $name -CheckpointType Standard -AutomaticCheckpointsEnabled $false -AutomaticStartAction Nothing `
        -AutomaticStopAction Save
    Set-VMFirmware -VMName $name -EnableSecureBoot On -SecureBootTemplate MicrosoftWindows
    $tpm = $false
    try { Set-VMKeyProtector -VMName $name -NewLocalKeyProtector; Enable-VMTPM -VMName $name; $tpm = $true }
    catch { Write-HarnessLog "vTPM not added ($($_.Exception.Message)); the answer file skips Setup's TPM check" }
    try { Set-VMVideo -VMName $name -ResolutionType Single -HorizontalResolution 1920 -VerticalResolution 1080 }
    catch { Write-HarnessLog "Set-VMVideo: $($_.Exception.Message)" }
    Enable-VMIntegrationService -VMName $name -Name 'Guest Service Interface'
    $dvd = Add-VMDvdDrive -VMName $name -Path $IsoPath -Passthru
    Add-VMDvdDrive -VMName $name -Path $unattendIso
    Set-VMFirmware -VMName $name -FirstBootDevice $dvd
    Write-HarnessLog "VM $name made (Gen 2, Secure Boot, vTPM $tpm, $ProcessorCount CPUs, $MemoryGB GB, no network)"

    $started = Get-Date
    Start-VM -Name $name
    # "Press any key to boot from CD or DVD" shows within a second or two and lasts about five: a space
    # every 300 ms for 6 s. No longer: Setup's first screen has its Cancel button focused (seen on the
    # first build), so a late space could cancel the install. Later restarts get no key, so the firmware
    # falls through to the disk.
    $until = (Get-Date).AddSeconds(6)
    while ((Get-Date) -lt $until) {
        try { Send-VmKey 'space' -HoldMs 30 } catch { }
        Start-Sleep -Milliseconds 300
    }
    Save-VmThumbnail -Path (Join-Path $vmDir 'boot.bmp')

    # Setup, its restarts and the first sign-in. PowerShell Direct answers once the account exists; the
    # first sign-in's last command writes C:\harness\oobe-done.txt.
    $deadline = $started.AddMinutes($InstallTimeoutMinutes)
    $done = $false
    $n = 0
    while ((Get-Date) -lt $deadline) {
        Start-Sleep -Seconds 20
        if (Test-TimingLockBudget) {
            Suspend-VM -Name $name; Exit-TimingLock
            Enter-TimingLock -Who 'reader-vm:create'; Resume-VM -Name $name
        }
        if ((++$n % 6) -eq 0) { Save-VmThumbnail -Path (Join-Path $vmDir 'install.bmp') }
        try {
            $s = New-PSSession -VMName $name -Credential $cred -ErrorAction Stop
            $done = Invoke-Command -Session $s { Test-Path 'C:\harness\oobe-done.txt' }
            Remove-PSSession $s
            if ($done) { break }
        }
        catch { }
    }
    if (-not $done) { throw "install not done after $InstallTimeoutMinutes min; see $vmDir\install.bmp" }
    Write-HarnessLog ("Windows installed and signed in after {0:n1} min" -f ((Get-Date) - $started).TotalMinutes)

    Get-VMDvdDrive -VMName $name | Remove-VMDvdDrive
    Remove-Item $unattendIso -Force
    Set-VMFirmware -VMName $name -FirstBootDevice (Get-VMHardDiskDrive -VMName $name)
    Save-VmThumbnail -Path (Join-Path $vmDir 'signed-in.bmp')
    Suspend-VM -Name $name
}
finally { Exit-TimingLock }
Write-HarnessLog "next: Install-GuestTools.ps1"
