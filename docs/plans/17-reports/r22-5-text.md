# Round 22 survey, expert 5: text pipeline

Measured on 08dc19a8 (main e0a88fe8 merged in as dfba377b, plus the archive move).

SATISFIED: no

## REVIEW

Round 21's tip (3426685a) compared with today's (08dc19a8) with one probe host built against each, headless at scale
1.5. All numbers are UI-thread bytes per operation.

- **643f20dd (round 21 one-prefix break):** the equality corpus on today's code finds 0 differing rows. It covers
  21,740 widths and 51,393,104 rows, including 892 widths and 3,052,612 rows near a multiple. The row total moved only
  because TODO.md is today's. The archive drag counts match round 21's real-window "after" counts exactly: HarfBuzz
  4,997, itemized 1,205,310, lines searched 6,285.
- **a804f261 (atomic runs):** a field without runs pays one null check. With 20 runs, a cold key costs +5.4 KB (8.56
  KB) and a warm key 5.06 KB against 0.57 KB, because the map and the app function rebuild on each value change. Caret
  moves and frames cost the same with or without runs. No app calls FindAtomicRuns.
- **a76a4a06:** adds one empty virtual call per change, plus API. No app uses Select or InsertText.
- **11cd2259 (ComboBox):** each key filters the whole history, O(history). No app uses ComboBox.
- **16baa660 (dotted underline):** drawn only when the decoration is set, O(width) rects. Only atomic runs set it.
- **ef24602a, 96896425:** touch-only paths. The mouse path is unchanged.
- **383eceb3 (Android keyboard copy):** on desktop, SyncTextInput does nothing (TextInputSynced is null). The per-pass
  TellTextInput is a reference compare. A steady caret move costs 0.19 KB before and 0.24 KB after over 20,000 moves;
  the samples point at the headless host's test-only Syncs list (TextInputSync[]). Steady repaint costs 0.00 KB on
  both sides. One desktop cost remains: **RemeasureIfValueWidthChanged** (candidate 2).
- **Other text-area commits (6adc1e63, 3f673f41, 8157f2da):** the A/B runs below cover their paths and show no change.
- **0 commits under src/HultUI.Syntax.** No main commit touches Junction diff or Vesper viewer text paths. Junction's
  262,144 cap is unchanged (GitProcess.cs:370).
- **3c7fe85d (Meridian folder defaults):** a new per-key cost on the typing path (candidate 1).

A/B results, base then new:

| Path | Base | New |
|---|---|---|
| Meridian body key, 154k ja+zh | 314.1 KB | 317.0 KB (+0.9 %, all from candidate 1) |
| Same, 3 folders deep | 315.8 KB | 322.8 KB |
| URL field, steady over 4,000 edits | 0.85 KB | 3.48 KB |
| URL field, 3 folders deep | 0.85 KB | 8.89 KB |
| Archive open | 6,008 KB | 6,035 KB |
| Resize to 960 | 735.7 KB | 745.3 KB |
| First drag, per step | 63.94 KB | 64.00 KB |
| Second drag, per step | 5.05 KB | 5.10 KB |
| One resize "back" step | 5.6 KB | 7.9 KB (once per resize, not chased) |
| Vesper wrapped reader at 1440, warm notch | 8.50 / 8.58 KB | 8.56 / 8.62 KB |
| Vesper wrapped, PageDown | 217.47 KB | 217.48 KB |
| Vesper unwrapped, warm notch | 11.75 / 11.84 KB | 11.80 / 11.88 KB |
| Vesper unwrapped, PageDown | 434.82 KB | 434.83 KB |
| Lone TextInput, cold key | 3.13 KB | 3.14 KB |

The +0.5 KB a step warm-drag gap seen against round 21's report is only **+0.05 KB in the A/B**. Round 21's 4.5 KB
came from a different setup.

## CANDIDATES

- id: meridian-folder-defaults-per-key
  what: Each URL key (Requests.cs:456), header-value key (:690) and body key (:800) calls UrlCountsOf → ChainOf →
  InheritedHeaders + EffectiveAuth (FolderDefaults.cs:78-84). That walks every folder up to the root twice. Each folder
  costs a ReadFolderDoc call: a scan of the open tabs, a `new FileInfo` and a file-system stat on the UI thread. The
  parsed document is cached, but the stat is not.
  evidence: The probe counts 1 headers walk and 1 auth walk per key: 800 ReadFolderDoc calls over 400 keys flat, 3,200
  at 3 folders deep (2 × (depth+1) per key). The sampled types are String, FileInfo, LINQ iterators, HashSet and
  InheritedHeader lists. Bytes per key go from 0.85 to 3.48 KB flat (4.1×) and to 8.89 KB at 3 deep (10.5×). It also
  adds 2.9 to 6.9 KB to each body key.
  real app: In the real window (hold 1, new side only), the URL field cost 4.59 / 4.67 KB a key. Headless gave 4.62 /
  4.67, so the two agree.
  expected: Back to about 0.85 KB a key and 0 stats a key. Fix: keep the inherited headers and auth per tab, and
  invalidate them on a CollectionWatcher event (it watches every .req in subfolders, `_folder.req` included), on an
  edit to an open `_folder.req` tab, and when the doc's own header names or auth change. A URL key cannot change them.
  cost: Small, Meridian only, no public API. One behaviour change: an external edit to `_folder.req` shows up after
  the watcher fires instead of on the next key.
- id: text-input-remeasure-fixed-basis (low, CPU only)
  what: 383eceb3's RemeasureIfValueWidthChanged measures the shown text on every edit of a field with no Width. If the
  width moved, it marks layout dirty.
  evidence: Meridian's URL field (FlexGrow with basis 0) costs 1 layout pass, 19 ComputeLayout, 148 leaf measures and
  +29 pipeline Layout calls per key. Headless and real window give the same counts. The box stays 322.6×28, so the pass
  changes nothing. Bytes are identical with the remeasure switched off (4.59 vs 4.67 KB). A field with a fixed width
  costs 0 passes. About 27 app TextInputs have no Width.
  expected: One pass a key fewer in those fields, 0 bytes either way. No timings taken, so the time gain is unknown;
  measure it in the build phase.
  cost: Small, but there is a trap. A flex item's automatic minimum width is content-based, so a shrinking field short
  of room can move with its text. Skip the remeasure only where the main size cannot depend on content (Width set, or
  a definite basis plus an explicit MinWidth).

## REAL WINDOW

1 hold of the 4 allowed. The gate passed after 10 s (mean 4.1 %), and the lock `Global\HultUI-r22-desktop` was held
61.1 s.

- **Desk:** DISPLAY2 4K 150 % 120 Hz (primary), DISPLAY1 1440p 100 % 120 Hz. The window ran at dpi 144 with a
  2160×1350 client.
- **Launches:** 4 of my own NativeAOT probe host and 1 of the shared VesperHost (HULTUI_INPUT_SCRIPT).
  HULTUI_FRAME_TIMES was on. All exited 0.
- **Foreground takes: 0.** The guard refused 0 and took 0; noactivateSet=8 on each launch. Every window closed with
  WM_CLOSE.
- **Results:**
  - Meridian body typing: 316.89 / 316.97 KB a key.
  - Archive drag: first drag 63.6 KB a step, with counts identical to headless. Second drag 5.0 KB a step. Open 6,037
    KB.
  - URL field: as in candidates 1 and 2.
  - Vesper default reader (unwrapped): 12.0 / 12.1 KB a warm notch and 398 KB a PageDown. The unwrapped headless A/B
    shows these unchanged.

## WAITING, RE-RANKED

- **textarea-chunked-document:** stays parked. A 154k-character key costs 317.0 KB, and the +2.9 KB is Meridian's, not
  the text area's. The user's 256k condition is not met, and the Junction cap is unchanged.
- **text-open-measures-every-line (full):** stays Waiting, no new evidence. Archive open is 6,035 KB headless and 6,037
  KB real, against a base of 6,008.
- **syntax-shared-registry-rest:** stays parked; 0 Syntax commits.
- **text-cjk-row-start-suffix:** stays low; the code is unchanged and not re-measured.
- **text-junction-changes-walk-allocs:** stays low; no TextMate, Syntax or Junction diff change.

## EXAMINED, NOT WORTH IT

- **Atomic runs:** O(runs) per value change by design, nothing per caret move or frame, no app uses them.
- **ComboBox:** O(history) per key, no app uses it.
- **Dotted underline, touch paths, keyboard sync:** nothing paid on desktop.
- **Vesper unwrapped PageDown:** 435 KB against 217 KB wrapped. It is first-visit shaping (about 241 HarfBuzz calls a
  page), unchanged from the base, and revisits are warm.

## NEEDS THE USER

None. Candidate 1's watcher timing is the orchestrator's call.

## FILES

All under `C:\Users\fredr\AppData\Local\Temp\claude\s\844325398871\scratchpad\r22-text\`:

- `host\Program.cs` and `host\TextHost22.csproj` — the probe host. Modes: input, mtype (TEXT_DEPTH, URL_MANY), mdrag,
  vwheel. Builds in `host\jit` and `host\aot\TextHost22.exe`.
- `base\` — the 3426685a source and the base host (`base\host`).
- `ab.ps1`, `hl.ps1`, `batch.ps1` and `unprobe.ps1` — the runners.
- `probe22-final.patch` and `CoreProbe22.cs.r22` — the probe as applied.
- `runs\` — headless outputs (ab-*, cnt-url-d0/d3, v-*).
- `rw\` — real-window outputs, holds.log, launches.log, frames.csv.
- `corpus.log` and `corpus.out` — the equality corpus run.

The worktree is clean at 08dc19a8 with the probe reversed (empty git diff). The build servers are shut down and no
probe processes are left running.
