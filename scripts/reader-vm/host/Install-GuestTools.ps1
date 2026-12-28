<#
.SYNOPSIS
Copies NVDA, the audio cable, ffmpeg, Git and the harness's guest scripts into the reader VM, installs them,
restarts the guest, and makes the checkpoint "ready". docs/plans/24-reader-vm.md, 3.2.
#>
param([switch]$NoCheckpoint)
$ErrorActionPreference = 'Stop'
Import-Module (Join-Path $PSScriptRoot 'ReaderVm.psm1') -Force
$c = Get-ReaderVmConfig
$guestDir = Join-Path $PSScriptRoot '..\guest'
$stage = Join-Path $c.Root 'payload'
New-Item -ItemType Directory -Force -Path $stage | Out-Null

function Find-Download([string]$folder, [string]$filter) {
    $f = Get-ChildItem (Join-Path $c.Downloads $folder) -Filter $filter -ErrorAction SilentlyContinue | Select-Object -First 1
    if (-not $f) { throw "download missing: $folder\$filter" }
    $f.FullName
}
Copy-Item (Find-Download 'nvda' 'nvda_*.exe') (Join-Path $stage 'nvda.exe') -Force
Copy-Item (Find-Download 'vbcable' 'VBCABLE_Driver_Pack*.zip') (Join-Path $stage 'vbcable.zip') -Force
Copy-Item (Find-Download 'ffmpeg' 'ffmpeg-*-essentials_build.zip') (Join-Path $stage 'ffmpeg.zip') -Force
$gitTar = Join-Path $stage 'git.tar'
if (-not (Test-Path $gitTar)) {
    # The host's own Git for Windows, copied (no download): Junction runs git.
    & tar.exe -cf $gitTar -C 'C:\Program Files\Git' .
    if ($LASTEXITCODE -ne 0) { throw "tar of Git failed: $LASTEXITCODE" }
}
foreach ($f in 'agent.ps1', 'desktop.ps1', 'fixtures.ps1') { Copy-Item (Join-Path $guestDir $f) $stage -Force }
Copy-Item (Join-Path $PSScriptRoot '..\nvda\speechSpy.py') $stage -Force

Start-ReaderVmBurst -Who 'reader-vm:install'
try {
    $s = Get-ReaderSession
    Invoke-Command -Session $s { New-Item -ItemType Directory -Force -Path 'C:\harness\payload' | Out-Null }
    foreach ($f in Get-ChildItem $stage -File) {
        Write-HarnessLog "copy $($f.Name) ($([math]::Round($f.Length / 1MB)) MB)"
        Copy-Item -ToSession $s -Path $f.FullName -Destination "C:\harness\payload\$($f.Name)" -Force
    }
    Write-HarnessLog 'setup-guest.ps1'
    Invoke-Command -Session $s -FilePath (Join-Path $guestDir 'setup-guest.ps1') | ForEach-Object { Write-HarnessLog "  $_" }

    Write-HarnessLog 'restart the guest (policies, PATH, the agent task)'
    Invoke-Command -Session $s { Restart-Computer -Force }
    Remove-PSSession $s -ErrorAction SilentlyContinue
    Start-Sleep -Seconds 20
    Wait-ReaderVmHeartbeat
    $s = Get-ReaderSession -TimeoutSec 600
    $deadline = (Get-Date).AddMinutes(5)
    do {
        Start-Sleep -Seconds 3
        $agent = Invoke-Command -Session $s {
            $f = 'C:\harness\agent.pid'
            if (Test-Path $f) { $p = Get-Process -Id ([int](Get-Content $f)) -ErrorAction SilentlyContinue; if ($p) { $p.SessionId } }
        }
    } while (-not $agent -and (Get-Date) -lt $deadline)
    if (-not $agent) { throw 'the guest agent did not start at sign-in' }
    Write-HarnessLog "agent running in desktop session $agent"

    $r = Invoke-GuestDesktop -ScriptText @'
. C:\harness\desktop.ps1
"resolution: $(Set-GuestResolution 1920 1080)"
"foreground: $(Get-ForegroundInfo)"
& C:\tools\ffmpeg\bin\ffmpeg.exe -hide_banner -list_devices true -f dshow -i dummy 2>&1 | Select-String 'audio|video' | ForEach-Object { "dshow: $_" }
'@
    $r.Out -split "`n" | Where-Object { $_ } | ForEach-Object { Write-HarnessLog "  $_" }
    Save-VmThumbnail -Path (Join-Path $c.VmDir 'tools-installed.bmp')

    if (-not $NoCheckpoint) {
        Get-VMSnapshot -VMName $c.VmName -Name 'ready' -ErrorAction SilentlyContinue | Remove-VMSnapshot
        Checkpoint-VM -Name $c.VmName -SnapshotName 'ready'
        Write-HarnessLog 'checkpoint "ready" made'
    }
}
finally { Stop-ReaderVmBurst }
