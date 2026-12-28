<#
.SYNOPSIS
Proves the Narrator path's transcription and matching without the VM: a Windows voice reads known phrases
into WAV files (never to a speaker), Whisper transcribes them, and the transcript assertions run on them,
both passing and failing. docs/plans/24-reader-vm.md, 5.3 and 5.4.

.DESCRIPTION
The voice is the host's SAPI desktop voice, not Narrator's OneCore voice, so this proves Whisper and the
matching rules, not Narrator itself. Holds the timing lock while Whisper runs.
#>
param([string]$OutDir = (Join-Path 'D:\HultUI-ReaderVM\runs' ('transcription-selftest-{0:yyyyMMdd-HHmmss}' -f (Get-Date))))
$ErrorActionPreference = 'Stop'
Import-Module (Join-Path $PSScriptRoot 'ReaderVm.psm1') -Force
Import-Module (Join-Path $PSScriptRoot 'ReaderSpeech.psm1') -Force
$c = Get-ReaderVmConfig
$whisper = Get-ChildItem (Join-Path $c.Root 'tools\whisper') -Recurse -Filter 'whisper-cli.exe' | Select-Object -First 1 -ExpandProperty FullName
$model = Get-ChildItem (Join-Path $c.Downloads 'whisper-model') -Filter 'ggml-*.bin' | Select-Object -First 1 -ExpandProperty FullName
New-Item -ItemType Directory -Force -Path $OutDir | Out-Null

# Spoken as Narrator would read the round 22 findings; each expectation must pass or fail as marked.
$cases = @(
    @{ say = 'Menu bar, menu bar';                        e = @{ once = @('menu bar') };                                 pass = $false }
    @{ say = 'Menu bar';                                  e = @{ once = @('menu bar') };                                 pass = $true }
    @{ say = 'x.txt, modified, 1 added, 1 removed';       e = @{ says = @('x.txt', 'modified', '1 added', '1 removed') }; pass = $true }
    @{ say = 'U, notes.txt';                              e = @{ says = @('notes.txt', 'untracked') };                   pass = $false }
    @{ say = 'h, new line';                               e = @{ says = @('h'); saysNot = @('new line') };               pass = $false }
    @{ say = 'Files, tree view, 1 of 3, level 2';         e = @{ says = @('files', 'tree view|tree', '1 of 3', 'level 2') }; pass = $true }
    @{ say = 'Files pane';                                e = @{ says = @('files', 'tree view|tree|list'); saysNot = @('pane') }; pass = $false }
    @{ say = 'beta, not selected, 2 of 2';                e = @{ saysNot = @('not selected', 'unselected') };            pass = $false }
    @{ say = 'alpha, active, 1 of 2';                     e = @{ says = @('alpha', 'active', '1 of 2') };                pass = $true }
    @{ say = '';                                          e = @{ announced = $false };                                   pass = $true }
)

# Synthesis in Windows PowerShell 5.1 (System.Speech), straight to 16 kHz mono WAV files.
$list = Join-Path $OutDir 'phrases.txt'
[IO.File]::WriteAllLines($list, [string[]]($cases | ForEach-Object { $_.say }))
$synth = @'
param($list, $dir)
Add-Type -AssemblyName System.Speech
$fmt = New-Object System.Speech.AudioFormat.SpeechAudioFormatInfo 16000, ([System.Speech.AudioFormat.AudioBitsPerSample]::Sixteen), ([System.Speech.AudioFormat.AudioChannel]::Mono)
$i = 0
foreach ($line in [IO.File]::ReadAllLines($list)) {
    $s = New-Object System.Speech.Synthesis.SpeechSynthesizer
    $s.SetOutputToWaveFile((Join-Path $dir ('{0:d2}.wav' -f $i)), $fmt)
    if ($line) { $s.Speak($line) } else { $s.Speak((New-Object System.Speech.Synthesis.PromptBuilder)) }
    $s.Dispose(); $i++
}
'@
$synthPath = Join-Path $OutDir 'synth.ps1'
Set-Content $synthPath $synth
& powershell.exe -NoProfile -ExecutionPolicy Bypass -File $synthPath $list $OutDir
if ($LASTEXITCODE -ne 0) { throw 'synthesis failed' }

function Get-PeakDb([string]$wav) {
    $b = [IO.File]::ReadAllBytes($wav); $peak = 0
    for ($k = 44; $k + 1 -lt $b.Length; $k += 2) { $v = [Math]::Abs([int][BitConverter]::ToInt16($b, $k)); if ($v -gt $peak) { $peak = $v } }
    if ($peak -eq 0) { return -200.0 } else { return 20 * [Math]::Log10($peak / 32768.0) }
}

$bad = 0
Use-TimingLock -Who 'reader-vm:transcription-selftest' -Script {
    for ($i = 0; $i -lt $cases.Count; $i++) {
        $wav = Join-Path $OutDir ('{0:d2}.wav' -f $i)
        $db = Get-PeakDb $wav
        $text = ''
        if ($db -gt -45) {
            $base = Join-Path $OutDir ('{0:d2}' -f $i)
            & $whisper -m $model -f $wav -l en -nt -oj -of $base -t 8 --prompt 'Junction, Meridian, Fluent, menu bar, x.txt, modified, untracked, added, removed, tree view, list, level, of, selected, active, workspace, alpha, beta, gamma.' 2>$null | Out-Null
            $text = (@((Get-Content "$base.json" -Raw | ConvertFrom-Json).transcription | ForEach-Object { $_.text.Trim() }) -join ' ').Trim()
        }
        $r = Test-StepSpeech -Speech $text -Expect $cases[$i].e -Fuzzy
        $ok = $r.Pass -eq $cases[$i].pass
        if (-not $ok) { $script:bad++ }
        '{0} said "{1}" -> heard "{2}" ({3:n0} dB): want {4}, got {5} {6}' -f $(if ($ok) { 'ok  ' } else { 'FAIL' }), $cases[$i].say, $text, $db, $cases[$i].pass, $r.Pass, ($r.Failures -join '; ')
    }
}
"{0} of {1} cases right; files in {2}" -f ($cases.Count - $bad), $cases.Count, $OutDir
exit ([int]($bad -gt 0))
