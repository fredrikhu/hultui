<#
.SYNOPSIS
Cuts one captioned clip (the guest's screen and audio) for every judgment step of one or more runs, into one
batch folder. docs/plans/24-reader-vm.md, section 6.

.DESCRIPTION
A judgment step is one a transcript cannot decide: whether a phrase is natural, wordy, too slow or cut off.
Each clip starts a few seconds before the step's mark (for context) and ends after the next mark; the
caption at the top names the check, the reader and what to listen for. Writes the clips and index.md to
D:\HultUI-ReaderVM\judgment\<Batch>\. Holds the timing lock while ffmpeg encodes.
#>
param(
    [Parameter(Mandatory)][string[]]$ResultPath,
    [Parameter(Mandatory)][string]$Batch,
    [double]$LeadSeconds = 8,
    [double]$TailSeconds = 3
)
$ErrorActionPreference = 'Stop'
Import-Module (Join-Path $PSScriptRoot 'ReaderVm.psm1') -Force
$c = Get-ReaderVmConfig
$ffmpeg = Join-Path $c.Root 'tools\ffmpeg\bin\ffmpeg.exe'
$ffprobe = Join-Path $c.Root 'tools\ffmpeg\bin\ffprobe.exe'
$out = Join-Path $c.Root "judgment\$Batch"
New-Item -ItemType Directory -Force -Path $out | Out-Null
Copy-Item 'C:\Windows\Fonts\arial.ttf' (Join-Path $out 'font.ttf') -Force   # a relative font path: no drive colon in the filter

$index = [System.Collections.Generic.List[string]]::new()
$index.Add("# Reader VM judgment clips: $Batch"); $index.Add('')
$n = 0
Use-TimingLock -Who 'reader-vm:judgment-video' -Script {
    foreach ($rp in $ResultPath) {
        $result = Get-Content $rp -Raw | ConvertFrom-Json
        foreach ($run in $result.runs) {
            $rec = Join-Path $run.dir 'recording.mkv'
            if (-not (Test-Path $rec)) { continue }
            $fileStart = [double]((& $ffprobe -v error -show_entries format=start_time -of json $rec | ConvertFrom-Json).format.start_time)
            foreach ($st in $run.steps) {
                if (-not $st.judgment -or -not $st.t0) { continue }
                $n++
                $from = [math]::Max(0, $st.t0 / 1000.0 - $fileStart - $LeadSeconds)
                $dur = ($st.t1 - $st.t0) / 1000.0 + $LeadSeconds + $TailSeconds
                $base = '{0:d2}-{1}-{2}-{3}' -f $n, $run.check, $run.reader, $st.name
                $caption = "$($run.check) in $($run.reader), step '$($st.name)' (at $([math]::Round($LeadSeconds)) s). Listen for: $($st.judgment)"
                [IO.File]::WriteAllText((Join-Path $out "$base.txt"), $caption)
                $vf = "scale=1280:720,drawbox=x=0:y=0:w=iw:h=64:color=black@0.75:t=fill," +
                      "drawtext=fontfile=font.ttf:textfile=$base.txt:fontcolor=white:fontsize=22:x=16:y=20"
                Push-Location $out
                try {
                    & $ffmpeg -hide_banner -loglevel error -y -ss $from -t $dur -i $rec -vf $vf `
                        -c:v libx264 -preset veryfast -crf 23 -pix_fmt yuv420p -c:a aac -b:a 128k "$base.mp4"
                    if ($LASTEXITCODE -ne 0) { throw "clip $base failed" }
                }
                finally { Pop-Location }
                $heard = if ($st.speech) { $st.speech } else { '(nothing)' }
                $index.Add("$n. **$base.mp4** - listen for: $($st.judgment) Transcript of the step: ""$heard"".")
            }
        }
    }
}
$index | Set-Content (Join-Path $out 'index.md')
Write-HarnessLog "$n clips in $out"
Get-ChildItem $out -Filter '*.mp4' | ForEach-Object FullName
