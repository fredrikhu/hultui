SATISFIED: no

**Setup.** Measured at 6bc153ee (detached, SDK 11.0.100). I re-applied round 20's probes (probe3-check-r20.patch, probe-ta.patch) and added a prototype switch, `TEXT_ONEPREFIX`, plus scroll and Tabs scenes in step 9's host. Headless runs used JIT; real-window runs used NativeAOT. Fixtures are whole: archive 602,593 characters, the ja+zh file 154,276. All probe code is reverse-applied, `git status` is clean, build servers are shut down and nothing is running.

REVIEW: no objection.
- **51c6accf (rows near a multiple of the advance), re-checked on today's code:**
  - **Equality corpus:** 21,740 widths and 50,923,240 rows; 0 rows differ from a pass that keeps no ranges or from the reference paths.
  - **Widths near a multiple:** about 6,300 of those widths sit on or within 0.3 px of a multiple of the advance. Round 20 used 13 offsets over 40 px; this run used 17 offsets over 120 px below each opening width.
  - **Documents:** the 10 real ones, including ja, zh, ko, the ja+zh file, emoji and Thai, which have mixed CJK and ASCII rows.
  - **Range ends:** 892 widths, 3,046,607 rows, 0 differ.
  - **Real window:** first drag 72.7 KB a step and 5,929 HarfBuzz calls, exactly step 9's numbers. Second drag 4.5 KB a step. Opens unchanged: Meridian archive 5,972 KB (real window) and 6,001 KB (headless).
- **Main's commits, checked and free on the desktop:**
  - **44962470:** one modifier test per Tab key in `Window.cs`, plus the editor's Shift+Tab return. No text work.
  - **5094e741, 4b51fab0, bdc17f67:** change only `TabsElement` (and comments in `DragDropEvents.cs`). `git grep "Tabs.New" apps` finds 0, so no app shows a Tabs strip and the desktop pays nothing.
  - **Tabs strip, measured anyway:** headless, 16 tabs with `StripOverflow(Scroll)`.
    - At 1,440 with 1 px steps: 12.2 KB and 37.6 text layouts a step. Every label is cut again on every step (about 2.3 layouts a tab), with 0 HarfBuzz calls.
    - At 960, labels at their minimum width and the strip scrolling: 2.2 KB and 15 layouts a step.
    - The work is O(tabs) a step, which a shrinking strip needs.
- **4c0fb610:** no text layout work.

CANDIDATES:
- id: text-near-multiple-one-prefix (promoted from Waiting)
  what: Near a multiple m of the advance, `BreakByCount` still sends some rows to the full prefix-table search: those whose m-th character is a space, or that have no space before it. Settle those rows with one m-character prefix instead (a one-entry `MeasureTextPrefixes(_text, start, m, style)`).
    - **Range when m fits:** [w_m, (m+1)·adv − 2·slack).
    - **Range when m does not fit:** [(m−1)·adv + 2·slack, w_m).
  evidence: Prototype of about 25 lines in `BreakByCount` (probe-r21-ta.patch).
    - **Headless JIT, Meridian archive at 960, first 40-step drag at 2/3 px:**
      - bytes 62.4 → 54.3 KB a step (−13.0 %);
      - HarfBuzz calls 4,931 → 4,074;
      - characters itemized 39.2k → 30.1k a step;
      - prefix tables 296 → 249 a step;
      - 2,129 row searches become 2,129 one-prefix measures;
      - the second drag is 4.2 KB both sides;
      - the word cache ends at 6,184 KB instead of 6,552.
    - **Other cases:**
      - archive at 1 px: 34.4 → 31.3 KB a step (−9 %);
      - TODO.md in Meridian: 19.8 → 19.1 (−3.5 %);
      - Junction Files on the ledger, 1 px at 1,440: 19.8 → 18.9 (−4.7 %); at 960 with 2/3 px steps no rows fall near a multiple;
      - ja, zh, the ja+zh file and Arabic: 0 rows near a multiple, counters identical.
    - **Correctness:** the equality corpus with the prototype on has 0 of 50,923,240 rows different, and 0 of 3,029,219 at range ends.
  real app: Meridian with a long Latin response (a log, the archive) resized on the 4K at 150 %. It matters on the first drag after the response is laid out again, which happens whenever the window crosses 960. A user does a few of these first drags a session.
    - **Real window** (NativeAOT, 2 launches a side, alternated): 72.7 → 63.3 KB a step (−12.9 %, both launches of each side identical).
    - HarfBuzz 5,929 → 4,997; itemized 1,569,215 → 1,205,310 (−23 %); lines searched 6,956 → 6,285; word cache 6,436 → 6,034 KB.
    - Second drag 4.5 KB a step on both sides. Per first drag: about 2.9 → 2.5 MB.
  expected: the churn bar, −12.9 % first-drag bytes in one real scenario, so it clears 10 % by about 3 points. Below the bar everywhere else: −9 % at 100 %, −3.5 to −4.7 % on TODO.md and Junction, 0 on CJK and Arabic. A low-ranked candidate.
  cost: small. Only `BreakByCount` changes; no public API and no pixel change (breaks are identical by the corpus). Use the one-entry table: measuring the prefix with `MeasureTextWidth` instead costs +2 % (63.8 KB), because each miss stores a string-keyed width-cache entry.

REAL WINDOW:
- **Holds and launches:** 2 holds of `Global\HultUI-r21-desktop`.
  - Hold 1: waited 119.9 s, held 53.0 s, 4 launches.
  - Hold 2: waited 296.5 s, held 99.1 s, 6 launches.
  - The idle gate failed before both holds; the blocker was my own corpus testhost.
  - 10 launches of the NativeAOT probe host on GL.
- **Guards:** 0 foreground takes, 0 refused activations, `WS_EX_NOACTIVATE` set 6–8 times a launch. All 10 exited 0 on WM_CLOSE. 0 nvlddmkm events. The display was kept awake during the holds and the screen was never read.
- **Desk:** measured on DISPLAY2, the 4K at 3840×2160, 150 % (DPI 144), 120 Hz, primary, HDR on with SDR white at 240 nits. The 1440p at 100 %, 120 Hz was to its left. Client 2160×1350 px; Meridian resized to 960 logical. Timer resolution 1.000 ms (Steam running).
- **One-prefix A/B:** the real drag's 1 device px steps are 2/3 of a logical px, and they hit the same 2,129 near-multiple rows as the headless 2/3 px drag. Numbers are in the candidate above.
- **Typing and scrolling: the real window equals headless within 1 %.** No text cost shows only in a real window.
  - **Meridian body typing:** 314.5 KB a key on the ja+zh file (154,274 characters; headless 314.3) and 211.1 KB a key on TODO.md (100,289; headless 210.9). 1 line searched a key. The TextArea's new string is 95–98 % of the bytes.
  - **Meridian response scroll (archive, 60 notches, 60 frames):**
    - warm wheel: 0.73 KB a notch, 0 HarfBuzz;
    - first pass over new rows: 3.25 KB a notch, 2.6 HarfBuzz calls a notch;
    - PageDown: 23 KB a page, about 19.5 rows laid out.
  - **Meridian body scroll (ja+zh file):** warm 0.48 KB a notch; PageDown 2.25 KB a page.
  - **Vesper reader:**
    - warm wheel 8.5 KB a notch (ja+zh file) and 6.6 KB (archive), 0 HarfBuzz;
    - PageDown 217 and 263 KB a page.

WAITING, RE-RANKED:
- **text-near-multiple-one-prefix:** now the candidate above; it clears the churn bar in one real-window scenario only.
- **textarea-chunked-document: still parked.** Typing costs 314.5 and 211.1 KB a key, as above, almost all of it the document string. The user's 256k-character condition is still unmet, and Junction's 262,144-character cap is unchanged.
- **text-open-measures-every-line (full): keep Waiting; the user said "not now".** Numbers are identical to round 20:
  - Vesper zh open: 211,209 characters itemized, 3,059 tables;
  - Vesper ja open: 190,129 / 1,292;
  - Vesper zh's second 960 drag still itemizes 13.4k characters a step (every line's height, O(document));
  - Meridian archive open 6.0 MB.
- **syntax-shared-registry-rest: parked.** 0 commits under `src/HultUI.Syntax` since e3b7302b.
- **text-cjk-row-start-suffix: low, unchanged.** HarfBuzz calls a 40-step drag at 1,440 / 960: Vesper zh 1,577 / 2,999, ja 1,441 / 2,986 (identical to round 20). A second drag makes 0.

EXAMINED, NOT WORTH IT:
- **Meridian TextArea warm wheel, 0.73 KB a notch** (0.66 KB averaged over 3,000 notches headless).
  - Sampled allocations: 15 of 18 AllocationTick samples are `System.String`. They are `ShowLines`' new string for each of the ~3 rows a notch brings into view, which the code does by design.
  - Removing them needs a span-keyed draw and layout cache: medium cost for about 0.55 KB a notch (~66 KB/s of scrolling at 120 Hz).
- **Vesper reader scroll** (8.5 KB a notch, 217–263 KB a page): the bytes are rows made, with no text shaping. Already known from round 19 (r19-1); only row recycling would change it, and pools were declined (P4/P5).
- **One-prefix through `MeasureTextWidth`:** +2 % bytes, from its string-keyed width-cache entry.
- **Tabs strip shrink:** O(tabs) label cuts a step (12.2 KB, 37.6 layouts at 1,440). No app uses Tabs.

NEEDS THE USER: none.

FILES (all in `C:\Users\fredr\AppData\Local\Temp\claude\s\321629501168\scratchpad\r21-text\`):
- **Probes, reverse-applied:** `probe-r21-all.patch` (all probe edits, with the prototype), `probe-r21-ta.patch` (the prototype and the near-multiple counters), `TaProbe.cs.r21`, `TextProbe.cs.r21`.
- **Host and scripts:** `host\Program.cs` (adds `TEXT_SCROLL` in real and headless runs, the `tabs` scene and the `AllocTypes` sampler), `host\TextHost.csproj`, `run.ps1`, `hl.ps1`, `hl5.ps1`, `batch21.ps1` (r21 lock, desk, 1 min gate), `sum.py`, `sumreal.py`, `aotpub.ps1`.
- **Corpus:** `ScratchWrapRangeCorpus.r21.cs`, `corpus-base.log`, `corpus-tab.log`, `corpus-base.out`, `corpus-tab.out`.
- **Runs:** headless logs in `runs\`, prefixes `m-*`, `j-*`, `t-*`, `v-*`, `s-*` and `tabs-*`; real-window logs in the same `runs\` folder, named `a1–a4*-real.txt` and `b1–b6*-real.txt`.
- **Other logs:** `holds.log`, `batch-h1.log`, `batch-h2.log`, `gate.log`, `d-51c6.txt` (the reviewed diff).
- **Fixtures:** `fx\docs`, `fx\jrepo`.
