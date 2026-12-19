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
    [double]$TailSeconds = 3,
    # Steps that are not judgment items but should be heard too, such as a failure decided only by Whisper's
    # transcript: "check|reader|step|what to listen for".
    [string[]]$Extra = @(),
    # Cut only the -Extra steps, not the runs' judgment steps (items held for a later batch).
    [switch]$OnlyExtra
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
$script:n = 0
Use-TimingLock -Who 'reader-vm:judgment-video' -Script {
    foreach ($rp in $ResultPath) {
        $result = Get-Content $rp -Raw | ConvertFrom-Json
        foreach ($run in $result.runs) {
            # The recorder's two files (desktop.ps1, Start-GuestRecorder), each from its own wall-clock start.
            $vid = Join-Path $run.dir 'video.mkv'; $aud = Join-Path $run.dir 'audio.mkv'
            if (-not (Test-Path $vid) -or -not (Test-Path $aud)) { continue }
            $vStart = [double]((& $ffprobe -v error -select_streams v:0 -show_entries stream=start_time -of json $vid | ConvertFrom-Json).streams[0].start_time)
            $aStart = [double]((& $ffprobe -v error -select_streams a:0 -show_entries stream=start_time -of json $aud | ConvertFrom-Json).streams[0].start_time)
            foreach ($st in $run.steps) {
                $listen = if ($OnlyExtra) { $null } else { $st.judgment }
                foreach ($x in $Extra) {
                    $e = $x -split '\|', 4
                    if ($e[0] -eq $run.check -and $e[1] -eq $run.reader -and $e[2] -eq $st.name) { $listen = $e[3] }
                }
                if (-not $listen -or -not $st.t0) { continue }
                $script:n++; $n = $script:n
                $inv = [cultureinfo]::InvariantCulture
                $fromV = [math]::Max(0, $st.t0 / 1000.0 - $vStart - $LeadSeconds).ToString($inv)
                $fromA = [math]::Max(0, $st.t0 / 1000.0 - $aStart - $LeadSeconds).ToString($inv)
                $dur = ($st.t1 - $st.t0) / 1000.0 + $LeadSeconds + $TailSeconds
                $base = '{0:d2}-{1}-{2}-{3}' -f $n, $run.check, $run.reader, $st.name
                $caption = "$($run.check) in $($run.reader), step '$($st.name)' (at $([math]::Round($LeadSeconds)) s). Listen for: $listen"
                # Wrapped at word breaks: about 100 characters of 22-pixel Arial fit across 1280 pixels.
                $lines = [System.Collections.Generic.List[string]]::new(); $line = ''
                foreach ($w in $caption -split ' ') {
                    if ($line.Length -and ($line.Length + 1 + $w.Length) -gt 100) { $lines.Add($line); $line = $w }
                    else { $line = if ($line.Length) { "$line $w" } else { $w } }
                }
                if ($line.Length) { $lines.Add($line) }
                [IO.File]::WriteAllText((Join-Path $out "$base.txt"), ($lines -join "`n"))
                $boxH = 20 + 28 * $lines.Count
                $vf = "scale=1280:720,pad=1280:720+$($boxH):0:$($boxH):black," +   # the caption in its own strip, above the screen: it hides nothing
                      "drawtext=fontfile=font.ttf:textfile=$base.txt:fontcolor=white:fontsize=22:line_spacing=6:x=16:y=12"
                Push-Location $out
                try {
                    & $ffmpeg -hide_banner -loglevel error -y -ss $fromV -t $dur.ToString($inv) -i $vid -ss $fromA -t $dur.ToString($inv) -i $aud `
                        -map 0:v -map 1:a -vf $vf -c:v libx264 -preset veryfast -crf 23 -pix_fmt yuv420p -c:a aac -b:a 128k -shortest "$base.mp4"
                    if ($LASTEXITCODE -ne 0) { throw "clip $base failed" }
                }
                finally { Pop-Location }
                $heard = if ($st.speech) { $st.speech } else { '(nothing)' }
                $index.Add("$n. **$base.mp4** - listen for: $listen Transcript of the step: ""$heard"".")
            }
        }
    }
}
$index | Set-Content (Join-Path $out 'index.md')
Write-HarnessLog "$script:n clips in $out"
Get-ChildItem $out -Filter '*.mp4' | ForEach-Object FullName
