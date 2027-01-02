<#
.SYNOPSIS
Publishes the apps the checks use, from one commit, in a detached worktree of the harness's own, and packs
them for the guest. docs/plans/24-reader-vm.md, 3.2.

.DESCRIPTION
Never builds in another session's worktree. The worktree and the output live under
D:\HultUI-ReaderVM\build\ (outside the repo). Holds the timing lock while it builds. Invoke-ReaderCheck.ps1
copies the pack into the guest at the start of each run (each run starts from the "ready" checkpoint).

.EXAMPLE
pwsh -File scripts/reader-vm/host/Publish-GuestApps.ps1 -Commit e0a88fe8

.EXAMPLE
pwsh -File scripts/reader-vm/host/Publish-GuestApps.ps1 -Commit e0a88fe8 -Apps coinfield,walk-godot -Godot C:\Godot\Godot_v4.8-stable_mono_win64_console.exe
The two Godot games, for checks/godot.json. Godot needs its export templates installed.
#>
param(
    [Parameter(Mandatory)][string]$Commit,
    [string[]]$Apps = @('junction', 'meridian', 'fluent'),
    [string]$Godot = $env:GODOT       # 4.8, the .NET edition: for the games alone
)
$ErrorActionPreference = 'Stop'
$Apps = @($Apps | ForEach-Object { $_ -split ',' } | ForEach-Object Trim | Where-Object { $_ })   # pwsh -File passes "a,b" as one string
Import-Module (Join-Path $PSScriptRoot 'ReaderVm.psm1') -Force
$c = Get-ReaderVmConfig
$sha = (& git -C $c.Repo rev-parse --verify "$Commit^{commit}").Trim()
if ($LASTEXITCODE -ne 0) { throw "no commit $Commit" }
$short = $sha.Substring(0, 10)
$src = Join-Path $c.Build "src-$short"
$out = Join-Path $c.Build "out-$short"
$pack = Join-Path $c.Build "apps-$short.tar"

$projects = @{
    junction = @{ Path = 'apps/Junction/Junction.csproj'; Exe = 'Junction.exe' }
    meridian = @{ Path = 'apps/Meridian/Meridian/Meridian.csproj'; Exe = 'Meridian.exe' }
    fluent   = @{ Path = 'samples/HultUI.Samples.Fluent/HultUI.Samples.Fluent.csproj'; Exe = 'HultUI.Samples.Fluent.exe' }
    # Built only when asked for: -Apps terminal.
    terminal = @{ Path = 'samples/HultUI.Samples.Terminal/HultUI.Samples.Terminal.csproj'; Exe = 'HultUI.Samples.Terminal.exe' }
    # One of each control (plan 25, step 3.6). Built only when asked for: -Apps walk.
    walk = @{ Path = 'scripts/orca/Walk/OrcaWalk.csproj'; Exe = 'OrcaWalk.exe' }
    # Built only when asked for: -Apps lattice.
    lattice  = @{ Path = 'apps/Lattice/Lattice/Lattice.csproj'; Exe = 'Lattice.exe' }
    # The tray app (plan 24, 7.10). Built only when asked for: -Apps tray.
    tray     = @{ Path = 'scripts/reader-vm/guest/tray-app/TrayApp.csproj'; Exe = 'TrayApp.exe' }
    # The app that signs out and shuts down (docs/design/SESSION-END.md). Only when asked for: -Apps sessionend.
    sessionend = @{ Path = 'scripts/reader-vm/guest/session-end-app/SessionEndApp.csproj'; Exe = 'SessionEndApp.exe' }
    # The WinUI reference (plan 24, 7.3): Windows' own XAML, no HultUI. Built only when asked for: -Apps winui.
    winui    = @{ Path = 'scripts/reader-vm/guest/winui-reference/WinUiReference.csproj'; Exe = 'WinUiReference.exe' }
    # HultUI in a Godot game (plan 26, 4.6): the sample game, and the page of "walk". Exported by Godot, when asked for.
    coinfield    = @{ Game = 'samples/HultUI.Samples.Godot'; Exe = 'CoinField.exe' }
    'walk-godot' = @{ Game = 'scripts/orca/GodotWalk'; Exe = 'GodotWalk.exe' }
}
if (($Apps | Where-Object { $projects[$_].Game }) -and -not ($Godot -and (Test-Path $Godot))) { throw 'the games need -Godot, or GODOT: the path of Godot 4.8 for .NET' }

if (-not (Test-Path $src)) {
    New-Item -ItemType Directory -Force -Path $c.Build | Out-Null
    & git -C $c.Repo worktree add --detach $src $sha
    if ($LASTEXITCODE -ne 0) { throw 'git worktree add failed' }
}

Use-TimingLock -Who "reader-vm:publish-$short" -Script {
    foreach ($app in $Apps) {
        $p = $projects[$app]
        $dest = Join-Path $out $app
        if (Test-Path (Join-Path $dest $p.Exe)) { Write-HarnessLog "$app already published for $short"; continue }
        Write-HarnessLog "publish $app at $short"
        if ($p.Game) {
            New-Item -ItemType Directory -Force -Path $dest | Out-Null
            # Piped, or PowerShell does not wait for it. It ends with 0 after some errors too: so the file is looked for.
            & $Godot --headless --path (Join-Path $src $p.Game) --export-release Windows (Join-Path $dest $p.Exe) 2>&1 | Tee-Object -Variable said | Out-Null
            if ($LASTEXITCODE -ne 0 -or -not (Test-Path (Join-Path $dest $p.Exe))) { throw "export $app failed: $LASTEXITCODE`n$($said -join "`n")" }
            continue
        }
        # --disable-build-servers: no MSBuild nodes or compiler server left behind. Never "build-server
        # shutdown", which would stop other sessions' build servers too.
        & dotnet publish (Join-Path $src $p.Path) -c Release -r win-x64 --self-contained -o $dest -nologo -v quiet --disable-build-servers
        if ($LASTEXITCODE -ne 0) { throw "publish $app failed: $LASTEXITCODE" }
    }
}
if (Test-Path $pack) { Remove-Item $pack }
& tar.exe -cf $pack -C $out @Apps
if ($LASTEXITCODE -ne 0) { throw "tar failed: $LASTEXITCODE" }
$manifest = [ordered]@{ commit = $sha; apps = $Apps; exe = @{}; packed = (Get-Date).ToString('o') }
foreach ($app in $Apps) { $manifest.exe[$app] = "$app\$($projects[$app].Exe)" }
$manifest | ConvertTo-Json | Set-Content (Join-Path $c.Build "apps-$short.json")
Write-HarnessLog ("packed {0} ({1:n0} MB)" -f $pack, ((Get-Item $pack).Length / 1MB))
