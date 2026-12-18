<#
.SYNOPSIS
Cuts a run's guest recording into steps by the guest's marks and transcribes each with Whisper (whisper.cpp,
on the host's CPU, holding the timing lock). docs/plans/24-reader-vm.md, 2.6 and 5.1.

.DESCRIPTION
The recording was made with wall-clock timestamps (-use_wallclock_as_timestamps, -copyts), so the file's
start time is the guest's clock; the marks are the guest's clock too. A step whose loudest sample is below
-SilenceDb is silence: Whisper is not run on it, because Whisper writes words ("Thank you.") on silence.
Writes transcript.json next to the recording and returns its steps.
#>
param(
    [Parameter(Mandatory)][string]$RunDir,
    [string]$Recording = 'audio.mkv',
    [double]$SilenceDb = -45,
    [string]$Prompt = 'Junction, Meridian, Fluent, menu bar, x.txt, modified, untracked, added, removed, tree view, list, level, of, selected, active, workspace, alpha, beta, gamma.'
)
$ErrorActionPreference = 'Stop'
Import-Module (Join-Path $PSScriptRoot 'ReaderVm.psm1') -Force
$c = Get-ReaderVmConfig
$ffmpeg = Join-Path $c.Root 'tools\ffmpeg\bin\ffmpeg.exe'
$ffprobe = Join-Path $c.Root 'tools\ffmpeg\bin\ffprobe.exe'
$whisper = Get-ChildItem (Join-Path $c.Root 'tools\whisper') -Recurse -Filter 'whisper-cli.exe' | Select-Object -First 1 -ExpandProperty FullName
$model = Get-ChildItem (Join-Path $c.Downloads 'whisper-model') -Filter 'ggml-*.bin' | Select-Object -First 1 -ExpandProperty FullName
foreach ($t in $ffmpeg, $ffprobe, $whisper, $model) { if (-not $t -or -not (Test-Path $t)) { throw "missing tool: $t" } }

$rec = Join-Path $RunDir $Recording
$marks = @(Get-Content (Join-Path $RunDir 'marks.jsonl') | Where-Object { $_ } | ForEach-Object { $_ | ConvertFrom-Json })
if (-not (Test-Path $rec)) { throw "no recording at $rec" }
# The audio stream's own start (seconds since 1970, the guest's clock). The audio is decoded once, whole,
# to a 16 kHz WAV whose first sample is that start; steps are cut from the WAV, where a seek is exact to
# the sample (a seek in the Matroska file lands on a keyframe's cluster, seconds off).
$probe = & $ffprobe -v error -select_streams a:0 -show_entries stream=start_time -of json $rec | ConvertFrom-Json
$audioStart = [double]$probe.streams[0].start_time
$clips = Join-Path $RunDir 'clips'
New-Item -ItemType Directory -Force -Path $clips | Out-Null
$full = Join-Path $clips 'audio.wav'
& $ffmpeg -hide_banner -loglevel error -y -i $rec -map 0:a:0 -ac 1 -ar 16000 -c:a pcm_s16le $full
if ($LASTEXITCODE -ne 0) { throw "audio decode of $rec failed" }

$steps = [System.Collections.Generic.List[object]]::new()
Use-TimingLock -Who 'reader-vm:transcribe' -Script {
    for ($i = 0; $i -lt $marks.Count - 1; $i++) {
        $m = $marks[$i]; $next = $marks[$i + 1]
        $from = $m.t / 1000.0 - $audioStart
        $dur = ($next.t - $m.t) / 1000.0
        $wav = Join-Path $clips ('{0:d2}.wav' -f $i)
        & $ffmpeg -hide_banner -loglevel error -y -ss ([math]::Max(0, $from).ToString([cultureinfo]::InvariantCulture)) -t ($dur.ToString([cultureinfo]::InvariantCulture)) -i $full -c:a pcm_s16le $wav
        if ($LASTEXITCODE -ne 0) { throw "cut of step $i failed" }
        $vol = & $ffmpeg -hide_banner -i $wav -af volumedetect -f null - 2>&1 | Select-String 'max_volume: (-?[\d.]+|-inf) dB'
        $max = if ($vol -and $vol.Matches[0].Groups[1].Value -ne '-inf') { [double]$vol.Matches[0].Groups[1].Value } else { -200.0 }
        $text = ''
        if ($max -gt $SilenceDb) {
            $base = Join-Path $clips ('{0:d2}' -f $i)
            & $whisper -m $model -f $wav -l en -nt -oj -of $base --prompt $Prompt -t 8 2>$null | Out-Null
            if ($LASTEXITCODE -ne 0) { throw "whisper failed on step $i" }
            $j = Get-Content "$base.json" -Raw | ConvertFrom-Json
            $text = (@($j.transcription | ForEach-Object { $_.text.Trim() }) -join ' ').Trim()
        }
        $steps.Add([pscustomobject]@{ step = $m.step; t0 = $m.t; t1 = $next.t; maxVolumeDb = $max; text = $text })
    }
}
$steps | ConvertTo-Json -Depth 4 | Set-Content (Join-Path $RunDir 'transcript.json')
$steps
