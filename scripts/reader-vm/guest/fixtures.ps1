# HultUI reader VM: fixtures (Windows PowerShell 5.1, in the guest only). docs/plans/24-reader-vm.md, 4.2.
#
# Makes C:\fixtures fresh each time:
#   repos\alpha, repos\beta, repos\gamma - small git repositories by "Fixture Author":
#     nested folders (src\core\deep\leaf.txt, three levels), a modified x.txt (1 line added, 1 removed),
#     an untracked notes.txt, and three commits;
#   config\HultGit\settings.json - Junction's settings with two workspaces, "Work" (alpha, beta) and
#     "Play" (gamma), alpha active. Junction reads it when XDG_CONFIG_HOME=C:\fixtures\config.
#   repos\delta - 64 files (f01.txt to f64.txt) at its root, every one modified, so its Files list and its
#     Changes list each hold 64 rows; config-many\HultGit\settings.json opens it (workspace "Many").
#   repos\epsilon - as delta, with f01-f03 staged; config-staged opens it.
#   repos\zeta - as delta, with an untracked new.txt; config-untracked opens it.
# No name here is a real person, film, series, actor or library.

$ErrorActionPreference = 'Stop'
$git = 'C:\tools\git\cmd\git.exe'
$root = 'C:\fixtures'
if (Test-Path $root) { Remove-Item $root -Recurse -Force }
New-Item -ItemType Directory -Force -Path "$root\repos", "$root\config\HultGit", "$root\config-many\HultGit" | Out-Null

function Write-Lf($path, [string[]]$lines) {
    $dir = Split-Path $path
    if (-not (Test-Path $dir)) { New-Item -ItemType Directory -Force -Path $dir | Out-Null }
    [IO.File]::WriteAllText($path, (($lines -join "`n") + "`n"))   # LF, so a one-line edit is a one-line diff
}
function Invoke-Git([string]$repo) {
    & $git -C $repo @args
    if ($LASTEXITCODE -ne 0) { throw "git $args failed in $repo" }
}

foreach ($name in 'alpha', 'beta', 'gamma') {
    $r = Join-Path "$root\repos" $name
    New-Item -ItemType Directory -Force -Path $r | Out-Null
    Invoke-Git $r init -q
    Write-Lf "$r\README.md" @("# $name", '', 'A fixture repository for the reader VM.')
    Write-Lf "$r\x.txt" @('first line', 'second line', 'third line')
    Write-Lf "$r\src\core\deep\leaf.txt" @('three folders down')
    Write-Lf "$r\src\core\middle.txt" @('two folders down')
    Write-Lf "$r\src\top.txt" @('one folder down')
    Invoke-Git $r add -A
    Invoke-Git $r commit -q -m 'Add the fixture files'
    Write-Lf "$r\docs\guide.md" @('# Guide', '', 'Fixture text.')
    Invoke-Git $r add -A
    Invoke-Git $r commit -q -m 'Add a guide'
    Write-Lf "$r\src\top.txt" @('one folder down', 'and a second line')
    Invoke-Git $r add -A
    # A message with a body: Junction shows its lines as texts with one selection over them.
    Invoke-Git $r commit -q -m 'Extend the top file' -m 'It has two lines from now on.'
    # Working-tree changes: x.txt modified (one line removed, one added), notes.txt untracked.
    Write-Lf "$r\x.txt" @('first line', 'changed second line', 'third line')
    Write-Lf "$r\notes.txt" @('untracked notes')
}

$repo = { param($n) "$root\repos\$n" }
$settings = [ordered]@{
    RepositoryPaths       = @((& $repo 'alpha'), (& $repo 'beta'), (& $repo 'gamma'))
    ActiveRepositoryIndex = 0
    Workspaces            = @(
        [ordered]@{ Id = 'work'; Name = 'Work'; Icon = 'stack'; Color = 'blurple'; RepoPaths = @((& $repo 'alpha'), (& $repo 'beta')) }
        [ordered]@{ Id = 'play'; Name = 'Play'; Icon = 'stack'; Color = 'blurple'; RepoPaths = @((& $repo 'gamma')) }
    )
    ActiveWorkspaceId     = 'work'
    ActiveRepoPath        = (& $repo 'alpha')
}
[IO.File]::WriteAllText("$root\config\HultGit\settings.json", ($settings | ConvertTo-Json -Depth 5))

# delta: more rows than a list realizes at once, so a row's "n of 64" must come from the list, not the
# rows on screen. epsilon: the same, with f01-f03 staged (Changes: "Staged · 3", then "Changes · 61").
# zeta: the same, with an untracked new.txt too (Changes · 65, new.txt last).
function New-ManyRepo([string]$name, [string]$config, [int]$staged = 0, [switch]$untracked) {
    $d = & $repo $name
    New-Item -ItemType Directory -Force -Path $d, "$root\$config\HultGit" | Out-Null
    Invoke-Git $d init -q
    foreach ($i in 1..64) { Write-Lf ("$d\f{0:d2}.txt" -f $i) @("file $i", 'unchanged line') }
    Invoke-Git $d add -A
    Invoke-Git $d commit -q -m 'Add sixty-four files'
    foreach ($i in 1..64) { Write-Lf ("$d\f{0:d2}.txt" -f $i) @("file $i", 'changed line') }
    if ($staged -gt 0) { Invoke-Git $d add -- @(1..$staged | ForEach-Object { 'f{0:d2}.txt' -f $_ }) }
    if ($untracked) { Write-Lf "$d\new.txt" @('a new file') }
    $s = [ordered]@{
        RepositoryPaths       = @($d)
        ActiveRepositoryIndex = 0
        Workspaces            = @([ordered]@{ Id = 'many'; Name = 'Many'; Icon = 'stack'; Color = 'blurple'; RepoPaths = @($d) })
        ActiveWorkspaceId     = 'many'
        ActiveRepoPath        = $d
    }
    [IO.File]::WriteAllText("$root\$config\HultGit\settings.json", ($s | ConvertTo-Json -Depth 5))
}
New-ManyRepo 'delta' 'config-many'
New-ManyRepo 'epsilon' 'config-staged' -staged 3
New-ManyRepo 'zeta' 'config-untracked' -untracked
Write-Output 'fixtures ready'
