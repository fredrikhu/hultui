<#
.SYNOPSIS
Downloads what the reader VM needs, each file into a folder of its own under D:\HultUI-ReaderVM\downloads,
checks each size, and unpacks the host's tools (ffmpeg, whisper.cpp) into D:\HultUI-ReaderVM\tools.
docs/plans/24-reader-vm.md, 3.1. Only the files the user approved; the list below is that list.

.DESCRIPTION
Holds the timing lock while it downloads (plan 17 times runs on this machine). A hold stops after 50
minutes; curl resumes after the 2-minute gap.
#>
param([string[]]$Only)
$ErrorActionPreference = 'Stop'
Import-Module (Join-Path $PSScriptRoot 'ReaderVm.psm1') -Force
$c = Get-ReaderVmConfig

$files = @(
    @{ Folder = 'win11'; Name = '26300.9457.260913-1737.26h2_ge_release_svc_refresh_CLIENTENTERPRISEEVAL_OEMRET_x64FRE_en-us.iso'
       Url = 'https://software-static.download.prss.microsoft.com/dbazure/26300.9457.260913-1737.26h2_ge_release_svc_refresh_CLIENTENTERPRISEEVAL_OEMRET_x64FRE_en-us.iso'
       Size = 8225329152 }
    @{ Folder = 'nvda'; Name = 'nvda_2026.3.2.exe'; Url = 'https://download.nvaccess.org/releases/2026.3.2/nvda_2026.3.2.exe'; Size = 70215952 }
    @{ Folder = 'whisper-model'; Name = 'ggml-small.en.bin'; Url = 'https://huggingface.co/ggerganov/whisper.cpp/resolve/main/ggml-small.en.bin'; Size = 487614201 }
    @{ Folder = 'whisper'; Name = 'whisper-bin-x64.zip'; Url = 'https://github.com/ggml-org/whisper.cpp/releases/download/b5907/whisper-bin-x64.zip'; Size = 9168428 }
    @{ Folder = 'vbcable'; Name = 'VBCABLE_Driver_Pack46.zip'; Url = 'https://download.vb-audio.com/Download_CABLE/VBCABLE_Driver_Pack46.zip'; Size = 1324680 }
    @{ Folder = 'ffmpeg'; Name = 'ffmpeg-9.1-essentials_build.zip'; Url = 'https://www.gyan.dev/ffmpeg/builds/packages/ffmpeg-9.1-essentials_build.zip'; Size = 119467219 }
)
# pwsh -File passes "-Only a,b" as one string: split it.
if ($Only) {
    $Only = @($Only | ForEach-Object { $_ -split ',' } | ForEach-Object Trim)
    $files = @($files | Where-Object { $Only -contains $_.Folder })
    if (-not $files) { throw "nothing matches -Only $($Only -join ',')" }
}

foreach ($f in $files) {
    $dir = Join-Path $c.Downloads $f.Folder
    New-Item -ItemType Directory -Force -Path $dir | Out-Null
    $path = Join-Path $dir $f.Name
    while (-not ((Test-Path $path) -and (Get-Item $path).Length -eq $f.Size)) {
        Enter-TimingLock -Who "reader-vm:download-$($f.Folder)"
        try {
            Write-HarnessLog "download $($f.Name)"
            # A generic client name; resume (-C -); one hold at most 50 minutes.
            & curl.exe -L --fail --retry 3 -C - --max-time 3000 -A 'reader-vm-harness' -o $path $f.Url
        }
        finally { Exit-TimingLock }
        if ((Test-Path $path) -and (Get-Item $path).Length -gt $f.Size) { throw "$($f.Name) is larger than expected" }
    }
    Write-HarnessLog ("{0}: {1:n0} bytes, SHA-256 {2}" -f $f.Name, (Get-Item $path).Length, (Get-FileHash $path -Algorithm SHA256).Hash)
}

# Host tools, each unpacked into a new folder of its own (downloads are untrusted data until checked).
$tools = Join-Path $c.Root 'tools'
$ff = Join-Path $c.Downloads 'ffmpeg\ffmpeg-9.1-essentials_build.zip'
if ((Test-Path $ff) -and -not (Test-Path (Join-Path $tools 'ffmpeg\bin\ffmpeg.exe'))) {
    $tmp = Join-Path $tools 'x-ffmpeg'
    Expand-Archive $ff -DestinationPath $tmp -Force
    Move-Item (Get-ChildItem $tmp -Directory | Select-Object -First 1).FullName (Join-Path $tools 'ffmpeg')
    Remove-Item $tmp -Recurse -Force
}
$wz = Join-Path $c.Downloads 'whisper\whisper-bin-x64.zip'
if ((Test-Path $wz) -and -not (Test-Path (Join-Path $tools 'whisper'))) {
    Expand-Archive $wz -DestinationPath (Join-Path $tools 'whisper') -Force
}
foreach ($s in Get-ChildItem $tools -Recurse -Include 'ffmpeg.exe', 'whisper-cli.exe' -ErrorAction SilentlyContinue) {
    $sig = Get-AuthenticodeSignature $s.FullName
    Write-HarnessLog "$($s.FullName): signature $($sig.Status)"
}
