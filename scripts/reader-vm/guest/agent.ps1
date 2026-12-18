# HultUI reader VM: the guest agent (Windows PowerShell 5.1, in the guest only).
#
# Runs at sign-in in the guest's desktop session, at normal (not elevated) integrity, from the scheduled
# task "HultUI reader agent". PowerShell Direct runs in a service session with no desktop, so the host drops
# job scripts in C:\harness\inbox and this agent runs them here, where windows, readers and screen
# recordings belong. Each job's output goes to C:\harness\outbox\<id>.out/.err, and <id>.done holds its
# exit code. docs/plans/24-reader-vm.md, section 2.4.

$ErrorActionPreference = 'Continue'
$root = 'C:\harness'
$inbox = Join-Path $root 'inbox'
$outbox = Join-Path $root 'outbox'
$running = Join-Path $root 'running'
foreach ($d in $inbox, $outbox, $running, (Join-Path $root 'out')) { New-Item -ItemType Directory -Force -Path $d | Out-Null }
Set-Content -Path (Join-Path $root 'agent.pid') -Value $PID
Add-Content -Path (Join-Path $root 'agent.log') -Value ("{0:o} agent {1} started in session {2}" -f [DateTime]::UtcNow, $PID, (Get-Process -Id $PID).SessionId)

$jobs = @{}
while ($true) {
    foreach ($f in @(Get-ChildItem -Path $inbox -Filter '*.ps1' -ErrorAction SilentlyContinue | Sort-Object Name)) {
        $id = $f.BaseName
        $dest = Join-Path $running $f.Name
        try { Move-Item -LiteralPath $f.FullName -Destination $dest -Force -ErrorAction Stop } catch { continue }
        $p = Start-Process -FilePath 'powershell.exe' -PassThru -WindowStyle Hidden `
            -ArgumentList @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', "`"$dest`"") `
            -RedirectStandardOutput (Join-Path $outbox "$id.out") -RedirectStandardError (Join-Path $outbox "$id.err")
        $null = $p.Handle   # keeps the handle, so ExitCode can be read after the exit
        $jobs[$id] = $p
    }
    foreach ($id in @($jobs.Keys)) {
        $p = $jobs[$id]
        if ($p.HasExited) {
            $done = @{ id = $id; exitCode = $p.ExitCode; pid = $p.Id; ended = [DateTime]::UtcNow.ToString('o') } | ConvertTo-Json -Compress
            [IO.File]::WriteAllText((Join-Path $outbox "$id.done"), $done)
            $jobs.Remove($id)
        }
    }
    Start-Sleep -Milliseconds 100
}
