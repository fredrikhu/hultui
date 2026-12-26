# HultUI reader VM: speech normalization and the assertions of a check step.
# docs/plans/24-reader-vm.md, section 5. No VM needed: Assert-Speech.ps1 -SelfTest runs every rule both ways.

Set-StrictMode -Version Latest

$script:Units = @{
    zero = 0; one = 1; two = 2; three = 3; four = 4; five = 5; six = 6; seven = 7; eight = 8; nine = 9
    ten = 10; eleven = 11; twelve = 12; thirteen = 13; fourteen = 14; fifteen = 15; sixteen = 16
    seventeen = 17; eighteen = 18; nineteen = 19
}
$script:Tens = @{ twenty = 20; thirty = 30; forty = 40; fifty = 50; sixty = 60; seventy = 70; eighty = 80; ninety = 90 }

function ConvertTo-SpeechTokens {
    <#
    .SYNOPSIS
    Splits speech into the tokens assertions compare: lower case, "." inside a word said as "dot",
    other punctuation dropped, number words as digits ("twenty one" -> "21"), "23rd" as "23".
    #>
    param([AllowEmptyString()][AllowNull()][string]$Text)
    if ([string]::IsNullOrWhiteSpace($Text)) { return ,@() }
    $t = $Text.ToLowerInvariant()
    $t = $t -replace "[‘’]", "'"
    $t = $t -replace '(?<=[\p{L}\p{N}])\.(?=[\p{L}\p{N}])', ' dot '
    $t = $t -replace "(?<=\p{L})'(?=\p{L})", ''          # don't -> dont, so Whisper's and NVDA's agree
    $t = $t -replace '−', '-'                         # the minus sign Junction draws
    $t = $t -replace '[^\p{L}\p{N}]+', ' '
    $t = $t -replace '\b(\d+)(?:st|nd|rd|th)\b', '$1'    # December 23rd -> 23: Whisper writes a date either way
    $t = $t -replace '\b(\d+)([ap]m)\b', '$1 $2'         # 9.30am -> 9 dot 30 am, as "9.30 a.m." without its dots
    $raw = @($t.Split(' ', [StringSplitOptions]::RemoveEmptyEntries))
    $out = [System.Collections.Generic.List[string]]::new()
    for ($i = 0; $i -lt $raw.Count; $i++) {
        $w = $raw[$i]
        if ($script:Tens.ContainsKey($w)) {
            $n = $script:Tens[$w]
            if ($i + 1 -lt $raw.Count -and $script:Units.ContainsKey($raw[$i + 1]) -and $script:Units[$raw[$i + 1]] -lt 10 -and $script:Units[$raw[$i + 1]] -gt 0) {
                $n += $script:Units[$raw[$i + 1]]; $i++
            }
            $out.Add([string]$n)
        }
        elseif ($script:Units.ContainsKey($w)) { $out.Add([string]$script:Units[$w]) }
        else { $out.Add($w) }
    }
    return ,$out.ToArray()
}

function Get-TokenDistance {
    param([string[]]$A, [string[]]$B)
    $n = $A.Count; $m = $B.Count
    $prev = [int[]](0..$m)
    for ($i = 1; $i -le $n; $i++) {
        $cur = [int[]]::new($m + 1); $cur[0] = $i
        for ($j = 1; $j -le $m; $j++) {
            $cost = if ($A[$i - 1] -ceq $B[$j - 1]) { 0 } else { 1 }
            $cur[$j] = [Math]::Min([Math]::Min($prev[$j] + 1, $cur[$j - 1] + 1), $prev[$j - 1] + $cost)
        }
        $prev = $cur
    }
    return $prev[$m]
}

function Find-Phrase {
    <#
    .SYNOPSIS
    Finds a phrase in a token list from a start index. A phrase may list alternatives with "|".
    Returns @{ Start; End } (End exclusive) of the first match, or $null.
    With -Fuzzy (transcripts), a phrase of four or more words may differ by one word.
    #>
    param([string[]]$Tokens, [string]$Phrase, [int]$From = 0, [switch]$Fuzzy)
    $best = $null
    foreach ($alt in $Phrase.Split('|')) {
        $p = ConvertTo-SpeechTokens $alt
        if ($p.Count -eq 0) { continue }
        $hit = $null
        for ($s = $From; $s -le $Tokens.Count - $p.Count; $s++) {
            $ok = $true
            for ($k = 0; $k -lt $p.Count; $k++) { if ($Tokens[$s + $k] -cne $p[$k]) { $ok = $false; break } }
            if ($ok) { $hit = @{ Start = $s; End = $s + $p.Count }; break }
        }
        if (-not $hit -and $Fuzzy -and $p.Count -ge 4) {
            :outer for ($s = $From; $s -lt $Tokens.Count; $s++) {
                foreach ($len in @(($p.Count - 1), $p.Count, ($p.Count + 1))) {
                    if ($len -lt 1 -or $s + $len -gt $Tokens.Count) { continue }
                    $win = $Tokens[$s..($s + $len - 1)]
                    if ($win[0] -cne $p[0] -and $win[-1] -cne $p[-1]) { continue }
                    if ((Get-TokenDistance $win $p) -le 1) { $hit = @{ Start = $s; End = $s + $len }; break outer }
                }
            }
        }
        if ($hit -and (-not $best -or $hit.Start -lt $best.Start)) { $best = $hit }
    }
    return $best
}

function Get-PhraseCount {
    param([string[]]$Tokens, [string]$Phrase, [switch]$Fuzzy)
    $count = 0; $from = 0
    while ($true) {
        $h = Find-Phrase -Tokens $Tokens -Phrase $Phrase -From $from -Fuzzy:$Fuzzy
        if (-not $h) { break }
        $count++; $from = $h.End
    }
    return $count
}

function Merge-Expectation {
    <#
    .SYNOPSIS
    A step's expectation for one reader: the shared fields, with the reader's own (expect.nvda or
    expect.narrator) on top.
    #>
    param($Expect, [ValidateSet('nvda', 'narrator')][string]$Reader)
    $merged = [ordered]@{}
    if ($null -eq $Expect) { return $merged }
    foreach ($p in $Expect.PSObject.Properties) {
        if ($p.Name -in 'nvda', 'narrator') { continue }
        $merged[$p.Name] = $p.Value
    }
    $own = $Expect.PSObject.Properties[$Reader]
    if ($own -and $own.Value) {
        foreach ($p in $own.Value.PSObject.Properties) { $merged[$p.Name] = $p.Value }
    }
    return $merged
}

function Test-StepSpeech {
    <#
    .SYNOPSIS
    Asserts one step's speech against its expectation. Returns @{ Pass; Failures; Judgment; Tokens }.
    Fields (docs/plans/24-reader-vm.md 5.2): announced (bool), says (ordered phrases), saysNot,
    once, atMostOnce, judgment (a caption; never decides).
    #>
    param(
        [AllowEmptyString()][string]$Speech,
        [System.Collections.IDictionary]$Expect,
        [switch]$Fuzzy
    )
    $tokens = ConvertTo-SpeechTokens $Speech
    $fail = [System.Collections.Generic.List[string]]::new()
    if ($Expect.Contains('announced')) {
        $want = [bool]$Expect['announced']
        $got = $tokens.Count -gt 0
        if ($want -and -not $got) { $fail.Add('announced: nothing was said') }
        if (-not $want -and $got) { $fail.Add("announced: expected silence, heard '$Speech'") }
    }
    if ($Expect.Contains('says')) {
        $from = 0
        foreach ($phrase in @($Expect['says'])) {
            $h = Find-Phrase -Tokens $tokens -Phrase $phrase -From $from -Fuzzy:$Fuzzy
            if (-not $h) {
                $anywhere = Find-Phrase -Tokens $tokens -Phrase $phrase -Fuzzy:$Fuzzy
                if ($anywhere) { $fail.Add("says: '$phrase' is out of order") }
                else { $fail.Add("says: '$phrase' not heard") }
            }
            else { $from = $h.End }
        }
    }
    if ($Expect.Contains('saysNot')) {
        foreach ($phrase in @($Expect['saysNot'])) {
            if (Find-Phrase -Tokens $tokens -Phrase $phrase -Fuzzy:$Fuzzy) { $fail.Add("saysNot: '$phrase' was heard") }
        }
    }
    if ($Expect.Contains('once')) {
        foreach ($phrase in @($Expect['once'])) {
            $c = Get-PhraseCount -Tokens $tokens -Phrase $phrase -Fuzzy:$Fuzzy
            if ($c -ne 1) { $fail.Add("once: '$phrase' heard $c times") }
        }
    }
    if ($Expect.Contains('atMostOnce')) {
        foreach ($phrase in @($Expect['atMostOnce'])) {
            $c = Get-PhraseCount -Tokens $tokens -Phrase $phrase -Fuzzy:$Fuzzy
            if ($c -gt 1) { $fail.Add("atMostOnce: '$phrase' heard $c times") }
        }
    }
    return [pscustomobject]@{
        Pass     = ($fail.Count -eq 0)
        Failures = $fail.ToArray()
        Judgment = if ($Expect.Contains('judgment')) { [string]$Expect['judgment'] } else { $null }
        Tokens   = $tokens
    }
}

function Test-OnlyMissing {
    <#
    .SYNOPSIS
    True when a step fails, and only since a wanted phrase was not heard (Test-StepSpeech's result): what a
    transcript that made up its words looks like. A phrase that must not be heard, and was, is no such doubt.
    #>
    param([Parameter(Mandatory)]$Result)
    $f = @($Result.Failures)
    return $f.Count -gt 0 -and @($f | Where-Object { $_ -notlike "says: '*' not heard" }).Count -eq 0
}

function Join-NvdaSpeech {
    <#
    .SYNOPSIS
    The text of a step from speech-spy lines: the "speak" records (what NVDA asked to say), joined.
    #>
    param([object[]]$Records, [ValidateSet('speak', 'synth')][string]$Kind = 'speak')
    $parts = foreach ($r in $Records) { if ($r.kind -eq $Kind) { @($r.text) -join ' ' } }
    return (@($parts) -join ' | ')
}

Export-ModuleMember -Function ConvertTo-SpeechTokens, Find-Phrase, Get-PhraseCount, Merge-Expectation, Test-StepSpeech, Test-OnlyMissing, Join-NvdaSpeech
