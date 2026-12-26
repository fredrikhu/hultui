<#
.SYNOPSIS
Asserts a reader-VM result file again, or runs the assertion self-test (no VM needed).

.EXAMPLE
pwsh -File scripts/reader-vm/host/Assert-Speech.ps1 -SelfTest
pwsh -File scripts/reader-vm/host/Assert-Speech.ps1 -ResultPath D:\HultUI-ReaderVM\runs\<run>\result.json
#>
[CmdletBinding(DefaultParameterSetName = 'Result')]
param(
    [Parameter(ParameterSetName = 'Self')][switch]$SelfTest,
    [Parameter(ParameterSetName = 'Result', Mandatory)][string]$ResultPath
)
$ErrorActionPreference = 'Stop'
Import-Module (Join-Path $PSScriptRoot 'ReaderSpeech.psm1') -Force

if ($SelfTest) {
    # Each case: speech, expectation, fuzzy (transcript) or not, and whether it must pass.
    # Every rule is proven both ways; the speech is what the round 22 findings read like.
    $cases = @(
        @{ n = 'announced, heard';              s = 'Files tree view';                      e = @{ announced = $true };  f = $false; pass = $true }
        @{ n = 'announced, silent';             s = '';                                     e = @{ announced = $true };  f = $false; pass = $false }
        @{ n = 'silence wanted, silent';        s = '';                                     e = @{ announced = $false }; f = $false; pass = $true }
        @{ n = 'silence wanted, heard';         s = 'blank';                                e = @{ announced = $false }; f = $false; pass = $false }
        @{ n = 'says in order';                 s = 'x.txt | modified | 1 added, 1 removed'; e = @{ says = @('x.txt', 'modified', '1 added', '1 removed') }; f = $false; pass = $true }
        @{ n = 'says, status first (finding 6)'; s = 'U | x.txt | untracked';               e = @{ says = @('x.txt', 'untracked') ; saysNot = @('u x dot txt') }; f = $false; pass = $false }
        @{ n = 'says out of order';             s = 'modified x.txt';                       e = @{ says = @('x.txt', 'modified') }; f = $false; pass = $false }
        @{ n = 'says, missing word';            s = 'Files pane';                           e = @{ says = @('files', 'tree view|list') }; f = $false; pass = $false }
        @{ n = 'saysNot, gone';                 s = 'h';                                    e = @{ saysNot = @('new line', 'blank') }; f = $false; pass = $true }
        @{ n = 'saysNot, heard (finding 2)';    s = 'h | new line';                         e = @{ saysNot = @('new line', 'blank') }; f = $false; pass = $false }
        @{ n = 'once, once';                    s = 'Menu bar';                             e = @{ once = @('menu bar') }; f = $false; pass = $true }
        @{ n = 'once, twice (finding 3a)';      s = 'Menu bar, menu bar';                   e = @{ once = @('menu bar') }; f = $false; pass = $false }
        @{ n = 'once, never';                   s = 'File';                                 e = @{ once = @('menu bar') }; f = $false; pass = $false }
        @{ n = 'atMostOnce, never';             s = 'File collapsed Alt+ f';                e = @{ atMostOnce = @('menu bar') }; f = $false; pass = $true }
        @{ n = 'atMostOnce, once';              s = 'Application menu bar | File';          e = @{ atMostOnce = @('menu bar') }; f = $false; pass = $true }
        @{ n = 'atMostOnce, twice';             s = 'Application menu bar | menu bar';      e = @{ atMostOnce = @('menu bar') }; f = $false; pass = $false }
        @{ n = 'says the same word thrice';     s = 'star | star | star';                   e = @{ says = @('star', 'star', 'star') }; f = $false; pass = $true }
        @{ n = 'says thrice, heard twice';      s = 'star | star';                          e = @{ says = @('star', 'star', 'star') }; f = $false; pass = $false }
        @{ n = 'numbers: words = digits';       s = 'alpha, one of two';                    e = @{ says = @('1 of 2') }; f = $true; pass = $true }
        @{ n = 'numbers: wrong count';          s = 'alpha, one of one hundred fifty five'; e = @{ says = @('1 of 2') }; f = $true; pass = $false }
        @{ n = 'numbers: a day as 23rd';        s = 'Wednesday December 23rd, 2026';        e = @{ says = @('december 23') }; f = $true; pass = $true }
        @{ n = 'numbers: another day';          s = 'Wednesday December 22nd, 2026';        e = @{ says = @('december 23') }; f = $true; pass = $false }
        @{ n = 'numbers: 9.30am';               s = 'spinner, 9.30am, editable';            e = @{ says = @('30') }; f = $true; pass = $true }
        @{ n = 'dot spoken (Whisper)';          s = 'X dot TXT, modified.';                 e = @{ says = @('x.txt', 'modified') }; f = $true; pass = $true }
        @{ n = 'alternatives';                  s = 'Files list';                           e = @{ says = @('files', 'tree view|list') }; f = $false; pass = $true }
        @{ n = 'fuzzy: one word misheard';      s = 'x.txt modified one added one removes'; e = @{ says = @('modified 1 added 1 removed') }; f = $true; pass = $true }
        @{ n = 'fuzzy off for NVDA';            s = 'x.txt modified one added one removes'; e = @{ says = @('modified 1 added 1 removed') }; f = $false; pass = $false }
        @{ n = 'fuzzy: short phrases exact';    s = 'level one';                            e = @{ says = @('level 2') }; f = $true; pass = $false }
        @{ n = 'not selected (finding 7)';      s = 'beta, not selected, 2 of 3';           e = @{ saysNot = @('not selected', 'unselected') }; f = $false; pass = $false }
        @{ n = 'judgment never decides';        s = 'anything';                             e = @{ judgment = 'Is it natural?' }; f = $false; pass = $true }
    )
    $bad = 0
    foreach ($c in $cases) {
        $r = Test-StepSpeech -Speech $c.s -Expect $c.e -Fuzzy:$c.f
        $ok = ($r.Pass -eq $c.pass)
        if (-not $ok) { $bad++ }
        '{0}  {1,-34} want {2,-5} got {3,-5} {4}' -f ($(if ($ok) { 'ok  ' } else { 'FAIL' })), $c.n, $c.pass, $r.Pass, ($r.Failures -join '; ')
    }
    # Merge: a reader's own fields win over the shared ones.
    $exp = [pscustomobject]@{ says = @('a'); nvda = [pscustomobject]@{ says = @('b') } }
    $m1 = Merge-Expectation $exp 'nvda'; $m2 = Merge-Expectation $exp 'narrator'
    if ((@($m1['says'])[0] -ne 'b') -or (@($m2['says'])[0] -ne 'a')) { $bad++; 'FAIL  merge' } else { 'ok    merge: reader fields win' }
    # Which failures are worth a second transcript, without Whisper's prompt: only a wanted phrase not heard.
    $again = @(
        @{ n = 'made-up line';                s = 'Go to the top';       e = @{ says = @('leave the terminal') }; want = $true }
        @{ n = 'nothing wrong';               s = 'Leave the terminal';  e = @{ says = @('leave the terminal') }; want = $false }
        @{ n = 'an unwanted phrase too';      s = 'Files pane';          e = @{ says = @('tree view'); saysNot = @('pane') }; want = $false }
        @{ n = 'out of order';                s = 'modified x.txt';      e = @{ says = @('x.txt', 'modified') }; want = $false }
    )
    foreach ($c in $again) {
        $got = Test-OnlyMissing (Test-StepSpeech -Speech $c.s -Expect $c.e -Fuzzy)
        if ($got -ne $c.want) { $bad++ }
        '{0}  heard again: {1,-21} want {2,-5} got {3}' -f ($(if ($got -eq $c.want) { 'ok  ' } else { 'FAIL' })), $c.n, $c.want, $got
    }
    $all = $cases.Count + 1 + $again.Count
    "{0} of {1} cases right" -f ($all - $bad), $all
    exit ([int]($bad -gt 0))
}

$result = Get-Content $ResultPath -Raw | ConvertFrom-Json
$fails = 0
foreach ($run in $result.runs) {
    foreach ($st in $run.steps) {
        $e = Merge-Expectation $st.expect $run.reader
        $r = Test-StepSpeech -Speech $st.speech -Expect $e -Fuzzy:($run.reader -eq 'narrator')
        if (-not $r.Pass) { $fails++ }
        '{0} {1}/{2}/{3}: {4}' -f ($(if ($r.Pass) { 'pass' } else { 'FAIL' })), $run.check, $run.reader, $st.name, ($r.Failures -join '; ')
    }
}
exit ([int]($fails -gt 0))
