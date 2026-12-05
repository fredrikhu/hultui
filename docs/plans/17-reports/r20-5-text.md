# Round 20 survey, expert 5: Text pipeline

SATISFIED: no

**Setup.** I measured at 488c0b5e (detached, SDK 11.0.100). The probes were round 18/19's: `probe3-check` (its
LineBreaker hunk re-based on main's ICU change) and step 8's TaProbe. I added a TrimCaches counter, fractional headless
drag widths (`TEXT_FSTEP`) and a shaping stack/text sampler. I used the round 19 step 8 text host, run headless on JIT
and in real windows on NativeAOT. The fixtures are whole: archive 602,589 characters and 3,590 lines; big 154,276.
Everything is reverse-applied: `git status` is clean, the build servers are shut down and nothing is running.

REVIEW: no objection to round 19's build or to main's commits. Each was checked with numbers.

- **c994a2e3 and its row, re-checked in a fresh session:**
  - **Equality corpus (step 8's, 10 documents × 4 styles):** 0 of 33,981,475 rows differ, and 0 of 2,990,076 at range
    ends. Same totals as step 8: 1,333,194 lines searched with ranges against 6,574,221 without.
  - **Headless, first 40-step drag at 960:** equals the row.
    - Meridian archive 140.9 → 57.9 KB a step, lines searched 2,928 → 183, characters itemized 297.8k → 41.4k.
    - TODO.md 38.4 → 18.5. README.big 30.3 → 30.2.
    - Second drag: bytes equal on both sides (4.5 KB), searches −90…−96 %.
    - The text counters (HarfBuzz calls, layouts, line-break calls, itemized, prefix tables) equal step 8's own logs on
      all 7 documents. Bytes are within ±0.4 %.
  - **New, at 150 %:** the byte win holds only at whole-pixel widths. See the candidate below and REAL WINDOW.
- **Warmed wrap suite rows:** at the baselines (bidi 11.7, rtl Hebrew 8.6, plain 13.7 KB). All 61 text, input,
  richtext and text-a11y rows at 488c0b5e (JIT) are within ±1 % of r19b13-after's allocKB. The largest moves are
  "create 2,000 unique labels" +0.5 % and "richtext open" −0.8 %.
- **Main's commits that cost the desktop nothing:**
  - **62f1341a (`RegisterFont`):** no app calls it (`git grep apps`: 0). The SDL platform still shares one
    `SkiaTextServices` (`_text ??=`), so there are no per-window font caches. `OnFontsChanged` clears `_widthsText`, so
    `CarryLineWidths` keeps nothing and clears every wrap range: no stale rows after a registration.
  - **c74e0563:** `TrimCaches` runs only on `SDL_EVENT_LOW_MEMORY`. It was called 0 times in all 6 real-window launches
    and every headless run.
  - **d9bb9eca / e69e73c5 (ICU):** on Windows `LineBreaker` adds one volatile bool read and a try region per call; the
    Android branch is constant-false. Line-break calls, itemized characters and tables equal step 8's. Example, archive
    open: 24 calls / 162 characters / 291,298 itemized, against 24 / 161 / 291,296.
  - **d9c03cc4 (toasts wrap):** headless probe with Junction's overlay mount, 4 lines against 1 line: equal frames (19),
    builds (2) and text layout calls (38) per toast. 8.8 against 8.7 KB warm; cold equal within 0.1 KB. The fades are
    opacity and translate only.
  - **6138728f:** the per-frame `CheckTouchText` and `RenderTouchHandles` return at a null check. One bool more on
    TextArea and TextInput (now 2,912 and 1,976 B new).
  - **927ce762, 4cbb3556:** no text-pipeline work.
  - **f9907e4e:** `Element._textInput` adds 8 B to every element: TextElement 672 → 680 B (+1.2 %). That is the +0.5 %
    on the create-labels rows. Below every bar, and the commit names the trade.
  - **ac61ace7:** with no UIA client, `CaretMoved` stops at `AccessibilityClients.Active`. With a client, a value read
    builds one `InputTextVersion` per change, and the `AccessibleText` only when a reader asks. That text does one
    newline scan (`int[1]` for one line) and no shaping, layout or geometry.
  - **Also checked free:** 57e43680, 4a73919d, b99d3ec1, 66a039f6 and 22932136 add no per-frame text work.

CANDIDATES:
- id: text-textarea-fractional-drag-shapes (a lead; diagnose first)
  what: At fractional layout widths (every resize on a 150 % monitor, where 1 device px is 2/3 of a layout px), a
  TextArea's first drag with ranges shapes nearly as many words with their cut points as searching every line does.
  c994a2e3's byte win disappears there, while its cycle win stays.
  evidence: Meridian, archive, first 40-step drag at 960, headless JIT:

  | Steps | KB a step | Lines searched a step | HarfBuzz calls (with cuts) | Itemized a step |
  |---|---|---|---|---|
  | 1 px, ranges | 57.9 | 183 | 4,307 (3,008) | 41k |
  | 2/3 px, ranges | 144.2 | 217 | 7,953 (5,505) | 66k |
  | 2/3 px, no ranges | 143.1 | 2,913 | 8,221 | 333k |

  - **Same lines reached:** the drag searches 2,964 against 2,938 distinct lines, so the ranged path reaches nearly
    every wrapping line at both step sizes.
  - **Where the shaping is:** 6,496 of the 7,953 calls are prefix-table segments under `MeasurePrefixes` (whole-pixel
    run: 3,202). The samples are ordinary words shaped with their cut points for the first time.
  - **Second drag:** equal (4.2–4.5 KB, 0 HarfBuzz calls).
  - **Not explained:** why fractional widths double the first-time shaping per search.
  real app: Meridian's response viewer and Junction's Files body resized on the 4K at 150 %, the user's primary
  monitor. Every first drag over new widths, a few a session. In the real window, Meridian archive is 157.8 KB a step
  with ranges against 155.5 without (6.3 MB a drag); UI-thread cycles are 18.8 against 45.7 M a step.
  expected: ceiling: churn bar, −58 % first-drag bytes at 150 % (157.8 → ~66 KB a step, the 100 % figure). Only known
  once the cause is found; it may be a trade like round 14's "cuts at first shape" (larger opens).
  cost: unknown, likely medium. Next step: log, for each search at fractional widths, which windows shape which words.
  No API, no pixel change.

REAL WINDOW:
- **Hold and launches:** 1 hold of `Global\HultUI-r20-desktop`. I waited 301.5 s for the lock and held it 79.0 s. The
  idle gate failed beforehand on testhost, which included my own test runs. 6 NativeAOT launches of the probe host on
  GL:
  - Meridian archive at 960, with and without ranges;
  - Junction's Files view on the ledger at 1,440, without and with ranges;
  - Meridian README.big at 960, with ranges;
  - Meridian README.ar at 960, with ranges.
- **Guards:** 0 foreground takes, 0 refused activations, `WS_EX_NOACTIVATE` set 5–8 times a launch, all 6 exited 0 on
  WM_CLOSE, 0 nvlddmkm events, no screen reads. The display was kept awake during the hold.
- **Desk:** measured on DISPLAY2, the 4K at 3840×2160 and 150 % (DPI 144), 120 Hz, primary, HDR on with SDR white at
  240 nits. The 1440p at 100 %, 120 Hz was beside it. Client 2,160×1,350 px. Timer resolution 1.000 ms (Steam running);
  no wake claims.
- **What it showed:** the drag steps are 1 device px, so widths are fractional. That turns the 100 % real-window result
  (66.5 against 153 KB a step) into equal bytes; the headless 2/3 px run reproduces it (217 searched a step, 144 KB).

  | Scene | First sweep, KB a step (with / without ranges) | Second sweep, KB a step | M cycles a step, first / second sweep (with / without ranges) |
  |---|---|---|---|
  | Meridian archive | 157.8 / 155.5 | 4.5 / 4.5 | 18.8 / 45.7 and 18.4 / 54.1 (−59 %, −66 %) |
  | Junction ledger | 37.3 / 37.4 | 10.7 / 10.7 | 12.1 / 12.8 and 12.9 / 15.1 |
  | README.big | 26.9 (with ranges) | 3.8 | — |
  | Arabic | 470 (with ranges) | 11.1 | — |

  - **Arabic second sweep:** 11.1 KB a step in the real window against 469 headless. The width-keyed layout cache
    answers the same fractional widths again.
  - **Open and resize phases:** identical to 100 %; text is laid out in layout units (headless at scale 1.5 equals
    scale 1 exactly).

WAITING, RE-RANKED:
- **textarea-chunked-document: still parked.** No TextArea storage change. Typing rows are equal (900-line 253.2,
  2,000-line 205.4 KB a key). Since 7578917c, Junction's Changes never loads a side over 262,144 characters, so the
  user's ~256k condition is still unmet in the apps.
- **text-open-measures-every-line (full): keep Waiting; the user said "not now".** Vesper zh open is 211,209 characters
  itemized / 3,059 tables (r19: 211,271 / 3,059); ja 190,129 / 1,292. Meridian TextArea opens:
  - Arabic 10.3 MB, of which 9.2 MB is in WrapLine (393 lines, 3,250 BiDi layouts);
  - big 8.2 MB;
  - archive 6.0 MB.

  Same O(document) as before; no new evidence.
- **syntax-shared-registry-rest: parked.** 0 commits under `src/HultUI.Syntax` since e3b7302b.
- **text-cjk-row-start-suffix: low, unchanged.** HarfBuzz calls a 40-step drag at 1,440 / 960: Vesper zh 1,577 / 2,999
  (r19: 1,577 / 3,006), ja 1,441 / 2,986. A second drag makes 0.

EXAMINED, NOT WORTH IT:
- **Meridian on Arabic, 470–630 KB a drag step** (headless first drag 629.8, second 469; 376 lines searched a step,
  1.65 KB each). BiDi rows keep no range by design; step 8 measured a window-prefix variant at 628 → 646 KB. A range
  from each probe's fits / doesn't-fit result would also have to hold every guessed probe count, which shifts with the
  width, so I expect ranges under ~1–2 px (not prototyped). Arabic responses are rare in the user's apps.
- **Junction ledger at 960, headless first drag 26.4 → 29.6 KB with ranges:** one-time cache growth. The second drag is
  6.5 KB on both sides.
- **Element +8 B (f9907e4e):** +1.2 % on TextElement, +0.5 % on the label rows; below every bar.

NEEDS THE USER: none.

FILES (all in `C:\Users\fredr\AppData\Local\Temp\claude\s\031310194617\scratchpad\r20-text\`):
- **Probes, reverse-applied:** probe3-check-r20.patch (LineBreaker hunk re-based), probe-ta.patch,
  TextProbe.cs.r18b13, TaProbe.cs.r19b8. The r20 additions (TrimCaches counter, TEXT_STACKS / TEXT_SHAPETEXTS sampler,
  distinct-lines set) were edits on top of these and are removed.
- **Host:** host\Program.cs and host\TextHost.csproj (adds `TEXT_FSTEP` fractional headless drags and the STACKS log),
  host\jit, host\aot.
- **Scripts:** batch20.ps1 (r20 lock, desk, display kept awake, timer resolution), mkbatch.py, run.ps1, hb8.ps1,
  sum8.ps1, sumv.ps1, aotpub.ps1.
- **Corpus:** ScratchWrapRangeCorpus.cs, corpus.log, corpus.out.
- **Runs:** runs\m-*, j-*, v-*.log (headless); runs\*-real.txt (real window); runs\m-archive-tx-*-shapes.txt
  (shaped-word samples).
- **Other logs:** suite-text.json and suite-text.txt, toast.log, sizes.log, wrapstep.log, holds.log, batch-h1.log,
  gate.log; the reviewed diffs are d-*.txt.
- **Fixtures:** fx\docs, fx\jrepo.
