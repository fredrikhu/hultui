<#
.SYNOPSIS
Puts the UIA dumps of native controls and HultUI's next to each other, one table per move, from runs of
checks/native-reference.json and checks/round22.json (steps with "dump"). docs/plans/24-reader-vm.md 7.2.

.EXAMPLE
pwsh -File scripts/reader-vm/host/Compare-UiaDumps.ps1 -Out D:\HultUI-ReaderVM\runs\uia-compare.md
#>
param(
    [string]$WinForms = 'D:\HultUI-ReaderVM\runs\native-ref-dumps-d5a1',
    [string]$Win32 = 'D:\HultUI-ReaderVM\runs\win32-ref-d5a1',
    [string]$Wpf = 'D:\HultUI-ReaderVM\runs\wpf-ref-d5a1',
    [string]$HultUI = 'D:\HultUI-ReaderVM\runs\native-ref-dumps-d5a1',
    [string]$Out
)
function Read-Dump([string]$path) {
    # The "[core]" levels of a dump: each an ordered table of property -> value.
    $levels = [System.Collections.Generic.List[object]]::new(); $cur = $null
    if (-not (Test-Path $path)) { return , $levels }
    foreach ($l in Get-Content $path) {
        if ($l -match '^\[core\] (.*)$') { $cur = [ordered]@{ '#' = $Matches[1] }; $levels.Add($cur); continue }
        if ($l -match '^\[managed\]') { $cur = $null; continue }
        if ($cur -and $l -match '^\s+([^:]+): (.*)$') { $cur[$Matches[1]] = $Matches[2] }
    }
    , $levels
}
$cols = @(
    @{ Name = 'Windows Forms'; Run = $WinForms; Prefix = 'native' },
    @{ Name = 'Win32'; Run = $Win32; Prefix = 'win32' },
    @{ Name = 'WPF'; Run = $Wpf; Prefix = 'wpf' }
)
# Move, the native step file (under <prefix>-<check>-nvda), HultUI's step file, levels to show.
$cases = @(
    @('Menu bar after F10 (focused item, then the bar)', 'menubar-nvda\step01-f10-to-the-bar-uia.txt', 'menubar-name-fluent-nvda\step01-f10-to-the-bar-uia.txt', 2),
    @('Empty name field, focused', 'first-character-nvda\step01-the-empty-name-field-uia.txt', 'first-character-meridian-nvda\step04-enter-picks-it-uia.txt', 1),
    @('Name field after typing h', 'first-character-nvda\step02-type-first-h-uia.txt', 'first-character-meridian-nvda\step05-type-first-h-uia.txt', 1),
    @('Password field on focus', 'password-nvda\step01-tab-to-token-uia.txt', 'password-field-junction-nvda\step06-tab-to-token-uia.txt', 1),
    @('Password field after abc and Backspace', 'password-nvda\step03-backspace-uia.txt', 'password-field-junction-nvda\step08-backspace-uia.txt', 1)
)
$skip = 'ProviderDescription'   # long; in the dump files
$md = [System.Text.StringBuilder]::new()
[void]$md.AppendLine('# UIA properties: native controls next to HultUI').AppendLine()
[void]$md.AppendLine("UIA core's COM client (what Narrator uses), GetCurrentPropertyValueEx ignoring defaults. A bold HultUI value differs from every native one. The dump files (with ProviderDescription) are in each run's check folders.").AppendLine()
foreach ($c in $cases) {
    $dumps = @(foreach ($col in $cols) { , (Read-Dump (Join-Path $col.Run "$($col.Prefix)-$($c[1])")) }) + @(, (Read-Dump (Join-Path $HultUI $c[2])))
    [void]$md.AppendLine("## $($c[0])").AppendLine()
    for ($lv = 0; $lv -lt $c[3]; $lv++) {
        $lvl = @($dumps | ForEach-Object { if ($lv -lt $_.Count) { $_[$lv] } else { [ordered]@{} } })
        $title = ($lvl | Where-Object { $_['#'] } | Select-Object -First 1)['#']
        [void]$md.AppendLine("| $title | $(($cols | ForEach-Object Name) -join ' | ') | HultUI |")
        [void]$md.AppendLine('|---|---|---|---|---|')
        $keys = $lvl | ForEach-Object { $_.Keys } | Where-Object { $_ -ne '#' -and $_ -ne $skip } | Select-Object -Unique
        foreach ($k in $keys) {
            $vals = @($lvl | ForEach-Object { if ($_.Contains($k)) { $_[$k] } else { '-' } })
            $h = $vals[3]
            if ($h -ne '-' -and @($vals[0..2] | Where-Object { $_ -ne '-' }) -notcontains $h) { $vals[3] = "**$h**" }
            [void]$md.AppendLine("| $k | $($vals -join ' | ') |")
        }
        [void]$md.AppendLine()
    }
}
if ($Out) { $md.ToString() | Set-Content $Out; Write-Host "wrote $Out" } else { $md.ToString() }
