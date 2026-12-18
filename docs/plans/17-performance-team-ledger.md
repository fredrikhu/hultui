# Plan 17 ledger

State of [the performance team](17-performance-team.md). The orchestrator updates this
file after every step and commits it with the step's work. Full survey reports are in
[`17-reports/`](17-reports/).

- **Round:** 22
- **Phase:** release — round 22's survey (started 2026-12-17 in a fresh context) merged 2026-12-17; questions 94–99 answered the same day (all (a)); steps 1–23 landed; plan 24's reader VM ran the Re-hear list 2026-12-18 (Results there: 13 of 19 pass): step 24 landed (question 107 answered (a)); plan 24's VM heard the round's list again at ff01dc57: 22 of 23 pass (the Files level fails as expected: round 23); the whole suite passed 2026-12-18 on 2cfdf75f (Windows 16,571 in 32 assemblies, Fedora 13,339 in 23; 0 failed): merge into main, push, CI next. The desk changed during step 1:
  one display on 2026-12-18 at 05:26 UTC (2560x1440 at 100 %, 200 Hz), two again by 17:51 UTC (3840x2160 at 150 % primary, 2560x1440 at 100 %, both 120 Hz); read it before every hold. Its
  files are in this session's scratchpad `C:\Users\fredr\AppData\Local\Temp\claude\s\844325398871\scratchpad\` (`S22` below: the common brief
  `brief-r22-survey.md`, agent ids `r22-agents.txt`, probes `r22-<area>\`, `archive_r22.py`, `merge_r22.py`,
  `desk.ps1`; build briefs `brief-r22b<N>.md` and probes `r22b<N>\` to come); desk lock `Global\HultUI-r22-desktop`.
  The eight reports are `17-reports/r22-*` (f98cb049 … ee475ff1, all measured on 08dc19a8). Expert 8's shared
  NativeAOT hosts are in `S22\r22-apps\aot\<App>\` (extended Aperture and Meridian hosts in `aotx\`), the launcher
  `S22\r22-apps\harness\launch.ps1`. If the session dies in a step, read the step's brief and `git status` before
  spawning it again. Before the survey the branch
  merged main's 142 commits since round 21's release (dfba377b, no conflict; 97 not merges, 47 touch `src`, 32
  `apps`). Round 21 RELEASED 2026-12-07: main c66b655b (the merge of origin/main 965a2240 and the branch 3426685a,
  tree identical to the branch), CI run 47752846682 and Push on main 47752842460 green on the first attempt; all 12
  steps landed (in [the archive](17-performance-team-ledger-archive.md#round-21-build-order) now). Round 21's files (the
  survey brief `brief-r21-survey.md`, build briefs `brief-r21b<N>.md`, `merge_r21.py`, `land_r21.py`,
  `land-s<N>.json`, `release_r21.py`, agent ids `r21-agents.txt`, probes `r21-<area>\` and `r21b<N>\`, suite logs
  `r21-suite\`) are in session 176d5129's scratchpad `C:\Users\fredr\AppData\Local\Temp\claude\s\321629501168\scratchpad\`; round 20's
  probes in `C:\Users\fredr\AppData\Local\Temp\claude\s\031310194617\scratchpad\`. Old scratchpads are thinned by a cleanup: by
  2026-12-17 every `.ps1` and every `.py` below the top folder was gone from round 21's (the harnesses'
  `common20.ps1`, `batch20.ps1`, `desk.ps1`, `sum20.py` …; the `.cs` drivers and project folders stay), round 20's top
  folder was empty, and `remap.py` and the 2026-11-29 rewrite's commit map are gone; publishes lose their DLLs and
  fixture repositories lose files: re-publish, and `git reset --hard HEAD` a fixture copy before use. Files in round
  19's and older scratchpads quote commit IDs from before the 2026-11-29 rewrite (an ID that resolves to nothing is
  old: find the commit by its subject); committed files were remapped by 44bb21d9. The Jellyfin account to browse as
  is in memory `aperture-jellyfin` (never in committed docs). Read the desk at the start and before every hold (the 4K
  is an OLED with a pixel-refresh cycle; keep the display awake during holds). To resume in a fresh context, run in
  this worktree: `/loop Run the next step of the performance team: follow docs/plans/17-performance-team.md, with
  state in docs/plans/17-performance-team-ledger.md. Read both once per session (afterwards only the ledger's Phase
  and the part the step needs), do the step the ledger's Phase calls for, record it in the ledger, and commit.`
  Before resuming, `git fetch` and merge main if it moved; build steps use `scripts/perf/step-ab.ps1`. Older rounds
  are in [the archive](17-performance-team-ledger-archive.md) (search it, don't read it whole). History notes: rewritten
  2026-10-25 (every commit after 3353ce47 has a new ID) and 2026-11-29 (every commit from Aperture's first, 396b6398,
  on); a pre-push hook refuses pushes built on either old history.
- **Branch:** `claude/happy-wiles-1e3e0e` (worktree `distracted-mendel-5071ba`)
- **Review commits since:** round 22's survey reviews round 21's build, `git log --no-merges 54474d40..3426685a` (the survey merge to the branch tip that the release c66b655b took; 42 commits not merges, 17 of them touch `src` or `apps`), and main's 97 commits not merges since that release, `git log --no-merges c66b655b..e0a88fe8` (47 touch `src`, 32 `apps`; merged into the branch as dfba377b): touch acting at the tap, the Android keyboard's copy of a field, Android home-screen widgets and notification buttons (plan 21), system notifications, runtime permissions, Linux desktop work for the apps, Aperture's offline downloads, ComboBox, TextInput's atomic runs and Select/InsertText, overlay drags and autoscroll, SetRoot redraws, `HULTUI_INPUT_SCRIPT`, `HULTUI_FRAME_TIMES`, `HULTUI_WINDOW_DISPLAY`, headless record-only frames, SkiaSharp 4.158.1, Tab reveals the focus, a reader's scroll-into-view, the brand icon. Earlier: round 21's survey reviews round 20's build, `git log --no-merges 00194020..965a2240^2` (the survey merge to the round 20 release; 34 commits not merges, 12 of them touch `src` or `apps`), with main's 4 commits outside plan 17 that 965a2240 merged (44962470 Focus: only a plain Tab or Shift+Tab moves the focus; 5094e741, 4b51fab0, bdc17f67 Tabs). Earlier: round 20's survey reviews round 19's build, `git log --no-merges e3b7302b..5dffc6c5^2 ^c0f88703^2` (the survey merge to the round 19 release's fix; 55 commits not merges, 24 of them code), with main's 5 commits outside plan 17 that c0f88703 merged (42c83a20, e5c16a3c, 1a709404, a31a13d1, 00eb2bbf), and main's 120 commits since the round 19 release, `git log --no-merges 5dffc6c5..11a8f412` (71 of them touch `src`: Android (plan 20), touch and the soft keyboard, TalkBack, D-pad focus, the TV's HDR10 output, wide tables and frozen columns, an app's own fonts, activation tokens, the title scrub 78d7447c and its ID remap 44bb21d9). Earlier: round 19's survey reviews round 18's build, `git log --no-merges 0467ec2b..a92f1c4f^2 ^5ea78f1e^2 ^3135bacc^2` (the survey merge to the round 18 release; 60 commits not merges), with main's 8 commits outside plan 17 that 5ea78f1e and 3135bacc merged (fc063ffb, 80212f73, 783be68f, 559aeffb, f8d069de, 05cbcb5e, 449de589, 74e7ba9c; ded8c471's merge). Earlier: round 18's survey reviewed round 17's build, `git log --no-merges fdf8d50c..1bd1b956^2 ^bfeea6cf^2` (the archive commit to the round 17 release; 41 commits not merges), with main's 13 commits outside plan 17 that bfeea6cf merged (82c5dd2d, 1ad9655a, 78beb90a, fe9e81d5 with their plan 19 notes and rows; 1fbacc51; 3c63f0dc) and main's 5 that 3360c7b3 merged (397d4d73, aa8b0c6c, 32821b24, e0f1fda7, 07390651). Earlier: round 17's survey reviewed round 16's build, 4d031cef..535da171 (the last survey report to the round 16 release; 50 commits not merges), with main's 8 commits outside plan 17 that its merges 96d20465 and 813fa305 brought in (0d5b3d02, 8edfe9d8, c626a0d2, b954a027, 0f72885a, 60024f7d, 8fa5e8bc, 4c371073); main gained nothing after 535da171. Earlier: round 16's survey reviewed round 15's build, f0c12681..e73f9d93 (the last survey report to the round 15 release; the one merge is round 15's own into main), and main's 41 commits outside plan 17 since that release, `git log --no-merges e73f9d93..47185618 ^306d408c` (42 with the ledger's c529db19) (SkiaSharp 4 45a1bb3a, SDL 3.5.0 9fb2a4ba, the app team's fixes; the screen-reader fix counts as reviewed). Earlier: round 15's survey reviewed round 14's build, 64e95dad..4a2d3d84 (the last survey report to the round 14 release; the one merge is round 14's own into main). Earlier: round 14's survey reviewed round 13's build, 20fe770f..de1206f5 (the last survey report to the round 13 release; its two merges are round 13's own into main). Round 13's survey reviewed round 12's build, bbb2f8be..a355122d (the last survey report to the round 12 release; the one merge is round 12's own into main). Round 12's survey reviewed round 11's build, 96dafcc5..21855d20 (the last survey report to the
  round 11 release; it includes the .NET 11 upgrade's step 0 only as already reviewed). Earlier: round 11's survey reviewed round 10's build and the .NET 11 upgrade, 9ac82c54..26589122
  (the last survey report to the upgrade's captures; round 10's merge into main e58a3e8b is in the range). Earlier: round 10's survey reviewed round 9's build, ad065c97..1cca8178 (the last survey report
  to the round 9 release; 82 commits, 81 not merges; no merge from main this round). Round 9's survey reviewed
  4dc1e4a0..ba6ebe51 (round 8's build, with main's merge 2a3b30e7); round 8's survey reviewed da23f29a..a0761c38.
- **Probe code:** round 22 surveys and builds in this session's scratchpad `C:\Users\fredr\AppData\Local\Temp\claude\s\844325398871\scratchpad\` (`r22-<area>\`,
  `r22b<N>\`); round 21 surveys and builds in session 176d5129's scratchpad `C:\Users\fredr\AppData\Local\Temp\claude\s\321629501168\scratchpad\` (`r21-<area>\`, `r21b<N>\`; thinned, see Phase); round 20 surveys and builds in scratchpad `C:\Users\fredr\AppData\Local\Temp\claude\s\031310194617\scratchpad\` (`r20-<area>\`, `r20b<N>\`, the
  common brief `brief-r20-survey.md`); round 19 surveys and builds in session e91920b9's scratchpad `C:\Users\fredr\AppData\Local\Temp\claude\eb4e2037ca05cb48\e91920b9-3793-496a-9a73-f017250d8772\scratchpad\`
  (`r19-<area>\`, `r19b<N>\`; old commit IDs, see Phase); round 18 surveys in session 00f54f03's scratchpad `C:\Users\fredr\AppData\Local\Temp\claude\eb4e2037ca05cb48\00f54f03-b511-4949-9273-30fe719e1bbb\scratchpad\r18-<area>\`; round 17 surveys in session 35903ed7's scratchpad
  `C:\Users\fredr\AppData\Local\Temp\claude\eb4e2037ca05cb48\35903ed7-ff10-416d-84e9-b6c09675ab6b\scratchpad\r17-<area>\`
  (the common brief `brief-r17-survey.md` and `archive_r17.py` beside them); round 16 surveys and build probes in session
  b6ef64d9's scratchpad `C:\Users\fredr\AppData\Local\Temp\claude\eb4e2037ca05cb48\b6ef64d9-4ed1-4793-9955-6a986d74de79\scratchpad\`
  (`r16-<area>\`, `r16b<N>\`); round 15 surveys in session 8e8ba33b's scratchpad
  `C:\Users\fredr\AppData\Local\Temp\claude\eb4e2037ca05cb48\8e8ba33b-db33-43fa-885a-cb6b82b7253f\scratchpad\r15-<area>\`
  (the common brief `brief-r15-survey.md` and `archive_r15.py` beside them); round 14 surveys in session 41943a9b's scratchpad
  `C:\Users\fredr\AppData\Local\Temp\claude\eb4e2037ca05cb48\41943a9b-f657-4483-971a-a2b346b967f7\scratchpad\r14-<area>\`
  (the common brief `brief-r14-survey.md` and `archive_r14.py` beside them); round 13 surveys in session 17c11f5e's scratchpad
  `C:\Users\fredr\AppData\Local\Temp\claude\eb4e2037ca05cb48\17c11f5e-9de0-4477-8f58-0d0a5e006605\scratchpad\r13-<area>\`
  (the common brief `brief-r13-survey.md` and `archive_r13.py` beside them); round 12 surveys in session 0bab04ae's scratchpad
  `C:\Users\fredr\AppData\Local\Temp\claude\eb4e2037ca05cb48\0bab04ae-e7a9-44cb-b4da-96d849a107f6\scratchpad\r12-<area>\`
  (the common brief `brief-r12-survey.md` and the archive script `archive_r12.py` beside them); round 11 surveys (and
  the upgrade's harness `r11u\`) in session ec6d577c's scratchpad
  `C:\Users\fredr\AppData\Local\Temp\claude\eb4e2037ca05cb48\ec6d577c-f9ba-4479-acbd-908e67c0ea0a\scratchpad\r11-<area>\`
  (the common brief `brief-r11-survey.md` beside them); round 10 surveys in session 3484c586's scratchpad
  `C:\Users\fredr\AppData\Local\Temp\claude\eb4e2037ca05cb48\3484c586-c631-4af0-957d-95e7a03cac41\scratchpad\r10-<area>\`
  (the common brief `brief-r10-survey.md` beside them); round 9's build-step probes `r9b<N>\` in session c484f5ac's
  scratchpad `C:\Users\fredr\AppData\Local\Temp\claude\eb4e2037ca05cb48\c484f5ac-8f22-48dd-b669-13c24b1e7889\scratchpad\`;
  round 9 surveys in session c484f5ac's scratchpad
  `C:\Users\fredr\AppData\Local\Temp\claude\eb4e2037ca05cb48\c484f5ac-8f22-48dd-b669-13c24b1e7889\scratchpad\r9-<area>\`
  (the common brief `brief-r9-survey.md` beside them); round 8's build-step probes in
  `C:\Users\fredr\AppData\Local\Temp\claude\eb4e2037ca05cb48\64e7e0e2-bc1c-4069-9d42-9311fee04c9e\scratchpad\`; round 8 surveys in session 64e7e0e2's old scratchpad
  `C:\Users\fredr\AppData\Local\Temp\claude\C--Users-fredr-source-repos-fredrikhu-hului-revamped--claude-worktrees-distracted-mendel-5071ba\64e7e0e2-bc1c-4069-9d42-9311fee04c9e\scratchpad\r8-<area>\`;
  round 7 surveys (and builds) in session 855f4ddd's scratchpad `r7-<area>\`; round 6 surveys in session 855f4ddd's scratchpad
  `C:\Users\fredr\AppData\Local\Temp\claude\C--Users-fredr-source-repos-fredrikhu-hului-revamped--claude-worktrees-distracted-mendel-5071ba\855f4ddd-feda-4f0a-a595-a83e07af08f8\scratchpad\r6-<area>\`
  (each report names its files). Rounds 4–5 in the scratchpad of session dc3c745c (a fresh context may have another
  scratchpad): `C:\Users\fredr\AppData\Local\Temp\claude\C--Users-fredr-source-repos-fredrikhu-hului-revamped--claude-worktrees-distracted-mendel-5071ba\dc3c745c-a83d-4dc0-96ba-442a47e69937\scratchpad\`.
  Round 5 surveys `r5*/` (r5rt: R5Host walk/gc host; r5a11y: staleness audit; r5apps: app probe), round 5 builds
  `r5b11/`…`r5b14/`, the total comparison `total/` (part B: default-frame app hosts for both trees,
  walks.jsonl), round 4 `r4*/`.

**Repository move (user, 2026-10-24): HultUI moved to `github.com/fredrikhu/hultui`; the old
`hultui-revamped` will be deleted. Never push to the old URL again.** The new main had the same
history (65ff6ae6). The shared `origin` was switched at round 4's release (2026-10-25: `git remote
set-url origin git@github.com:fredrikhu/hultui.git`, `git fetch --prune origin`). Open PRs/issues on
the old repo don't carry over. The repository is being prepared for open-sourcing: plan 17 adds only
HultUI and its apps, nothing outside them. **The new repo will be public and will
NOT get self-hosted runners (user, 2026-10-24: anyone could push code that runs on them); it uses
GitHub-hosted runners** (`ci/github-hosted-runners`, docs/CI.md; merged into main with round 4 at the
user's choice, 2026-10-25). Plan 17 never registers a runner. Hosted runners are slower (2-core while
the repo is private; Windows CI ~26 min) and differ in fonts and tooling: expect new CI precondition
failures like 3c2395e's, fixed in tests, not by adding runners.

**App releases:** cut only when the user asks (they asked after rounds 2 and 3; round 3's on
3c2395e: junction-v1.21.0, vesper-v1.21.0, meridian-v1.4.0, aperture-v1.20.0, reel-v1.5.0). Follow
memory `release-tagging` (≤3 tags per push).

**Timing lock (2026-12-18, for plan 24's reader VM):** every timed run (step-ab, idle-gated probes, real-window
holds) runs inside the machine-wide mutex `Global\HultUI-timing` (in this session: `S22\with-timing-lock.ps1 -Who
<step> -Command "..."`); plan 24's harness holds the same mutex whenever its VM runs (not suspended) or it does heavy
work, so neither loads the machine while the other measures. Hyper-V (for the VM) adds little: the hypervisor
already runs for WSL (VirtualMachinePlatform on before 2026-12-18).

**When every expert is satisfied (user, 2026-12-17):** a survey in which every expert answers `SATISFIED: yes`
and none raises a review objection no longer ends the plan. The next survey is a **re-evaluation round**: each
expert re-measures, on that day's code and against that day's totals, the items in its area that this ledger lists
as declined or as examined and too small ("Examined, not worth it", and steps marked declined in the build orders
here and in the archive). Items declined for complexity, a public API or a pixel change stay declined unless the
user says otherwise; one the user declined for another reason goes back to the user as a question before it is
built. Items that now clear a bar go into the build order as usual. If none does, plan 17 is done: Phase
`guidelines`, then `done`. This replaces the plan's "sets Phase `guidelines` instead" (Phase `survey`) and its
"When it ends".

## Verdicts

| Expert | Round | Satisfied | Review objections |
|---|---|---|---|
| 1. Layout | 22 | no | 8869e7a7 (main: Tab reveals the focus): Junction's diff code labels are `.Selectable()` Tab stops, so Tab now walks the whole diff one row a Tab and leaves it only at the file's end (real window 0.25 → 5.76 KB a Tab) → question 94. Elsewhere Tab costs 0.28–0.33 KB; round 21's pan holds; main's other commits free. A fixed-width pan: a step 4–5 → 0.11 KB, pixels change far right → question 95 |
| 2. SkiaSharp: painting | 22 | no | none (SkiaSharp 4.158.1: 0 of 261 rows' allocKB moved; b1ee48fa holds in a GPU window: −131 MB local while the player shows, −175 after Back). Aperture keeps its 2 sheets for the rest of a scrubbed film → step 3 |
| 3. GL and Vulkan | 22 | no | none (notifications never make a notifier on the desktop; libSkiaSharp +92 KB, libHarfBuzzSharp +460 KB; rest numbers equal round 21's). Reel leaks one paused mpv core a file change since 9104f055 → step 1 |
| 4. .NET runtime | 22 | no | none (exes +0.43–1.2 %, Aperture +6.47 %; Meridian's keyring thread 0 wakes at rest). Aperture's download ticks snapshot every record and a send has no deadline → step 5; the Downloads page's cards → step 6; ComboBox's SetRoot leak → step 13 |
| 5. Text pipeline | 22 | no | 3c7fe85d (Meridian folder defaults): each URL, header or body key walks every folder to the root twice with a stat a level (URL key 0.85 → 3.48 KB flat, 8.89 at 3 deep) → step 2. 643f20dd's corpus: 0 of 51,393,104 rows differ |
| 6. Reactivity and reconcile | 22 | no (said yes; its candidates clear bars) | 3c7fe85d, as expert 5 (step 2). Whole-view builds on frequent keys: Junction Ctrl+Space −76 % and staging −21 % → step 4; Vesper's Tab −91 % → step 7; Aperture's season page a tick → step 5; Meridian's breakpoint still loses the focus and the next key → step 9 |
| 7. Accessibility bridges | 22 | no | 8869e7a7, as expert 1; with a client 38.3 KB a Tab (a tree each Tab) → question 94. Round 21's caret numbers were taken with the client inactive (Left: 1 raise, 0.88 KB). The user's reader findings → steps 10 and 11, questions 98 and 99 |
| 8. App workloads | 22 | no | none; round 21 helped the real apps (Aperture GPU after leaving the player 710.6 → 94.7 MB at rest; Junction History and Tags Down 0 builds; Vesper tab actions 12 → 5 parts; Meridian 4 → 2). Reel's leak grows with a compressed clip (+20 threads, +20.7 MB a file) → step 1; Branches folder rows → step 8; a wrapped reader resize → question 96 |

## Queued candidates

Rounds 1–21's build orders all landed but round 6's step 8, round 10's step 14, round 11's step 1 (c), round 14's
step 8, round 15's step 8 (a) and round 19's step 10b (the HDR run), measured and declined, round 11's steps 13
and 14, round 13's step 5 (b), round 15's step 1 and round 16's step 10, measured with nothing to change, and round
13's step 6 (c), not attempted (back to Waiting); round 17's steps 9, 10 and 11 landed as round 18's steps 5, 12 and
1, round 19's step 11 (a) as round 20's step 1, and round 20's steps 5 and 10 (b) as round 21's steps 8 and 9, while
its steps 7 (b) and 12 were closed by the answers 85 (a) and 87 (c) (rounds 5–21 are in
[the archive](17-performance-team-ledger-archive.md#round-21-build-order), with each survey's closed-from-Waiting note).
Round 22's build order is below.
A build step may bundle one expert's related small candidates as separate commits. Items marked **(user)** wait for a
decision in Needs the user; the rest of their step goes ahead.

### Round 22 build order

Ranked by expected effect in the real apps over cost (the brief's "Real apps first"). Two review objections: 3c7fe85d
(Meridian's folder defaults read on every key, experts 5 and 6) → step 2; 8869e7a7 (main's "Tab reveals the focus":
Junction's diff code labels are Tab stops, experts 1 and 7) → question 94 (a), step 11 (e). Each step names the report lines its brief
quotes (`r22-k` = `17-reports/r22-k-<area>.md`) and measures its real-app case in a guarded real window (the lock
`Global\HultUI-r22-desktop`, expert 8's hosts and `launch.ps1` in `S22\r22-apps\`; keep-awake inside the try that
releases the lock) as well as by step-ab. Never show a system notification, never let a probe delete, trash or move a
real file, never start a real download from the server. Questions 94–99 were answered 2026-12-17, all (a) (the
recommendations): their candidates are steps 10 (e), 11 (e) and (f), 13, 14 and 15. Question 100 (step 1's find)
was answered (a) the same day: step 18, built right after step 4. Question 101 (step 18's find) was answered (a)
the same day: step 19, built right after step 5. Question 102 (step 19's find) was answered (a) the same day:
step 20, built right after step 6. Questions 103 and 104 (step 20's finds) were answered (a) 2026-12-18: steps 21
and 22, built right after step 7.

1. **media-scrub-source-leaks-mpv** (3, with 8; r22-3 Candidate, r22-8 Candidate 3 and its Reel lead) — Reel's
   scrubber-still source `MpvFrameSource.OpenAsync` (MpvFrameSource.cs:42) makes a new mpv core for every file and
   never destroys the old one (since 9104f055): `ScrubPreviewCache.Start` (ScrubPreviewCache.cs:99–119) opens the same
   source again for each file, `Stop()` only cancels, `Close()` runs only in `Dispose`. Real Vulkan window, 14 file
   changes (y4m clips), at rest after a GC: threads 87 → 31, handles 632 → 562, working set 413.9 → 277.5 MB (−33 %),
   private 643.0 → 511.2 MB (−20 %), wakes equal. With the repo's 8-bit HEVC clip each file adds 20 threads (16
   `av_hevc_df*`), 24 handles and 20.7 MB working set (8 files: threads 56 → 196, working set 265.7 → 410.4 MB). Each
   leaked core keeps its file open, so a watched episode cannot be deleted or moved while Reel runs. Fix: `Close()`
   before `mpv_create`, under one lock shared with `GrabAsync`'s body (a cancelled grab may still be on the old
   handle; it notices within 50 ms); prototype `S22\r22-gl-vulkan\proto-mpvframesource-close.patch`. (b)
   **reel-stills-decoder-threads**, its own commit: the stills core sets `hwdec=no` and no `vd-lavc-threads`, so it
   starts 16 FFmpeg frame threads; one option line (1–2 threads; each still is decoded alone). Guard: Suite scenario
   (p), threads and handles flat over N × 8 files (a test needs libmpv; MpvFrameSource has no tests today). Small;
   media and app; no API, no pixels.
   **Landed** fc94c732 (a) and 01499da3 (b) (captures 04b2e2ae; a comment fix f28bb60b): one stills core at a time
   and one decoder thread; 8 HEVC files threads 194 → 38, working set 414.7 → 252.4 MB, files held at rest 8 → the
   playing one (row in Landed). Found: our libmpv has no encoders, so Reel's stills never show (question 100).
2. **meridian-folder-defaults-per-key** (5, with 6; the review objection to 3c7fe85d; r22-5 Candidate 1, r22-6
   Candidate 1) — every URL key (Requests.cs:456), header-value key (:690) and body key (:800) runs `UrlCountsOf` →
   `ChainOf` → `InheritedHeaders` + `EffectiveAuth` (FolderDefaults.cs:78–84): two walks to the root, each folder a
   `ReadFolderDoc` (a scan of the open tabs, a `new FileInfo` and a stat on the UI thread; the parsed document is
   cached, the stat is not). URL key 0.85 → 3.48 KB flat (4.1×), 8.89 KB at 3 folders deep; +2.9–6.9 KB a body key;
   real window 4.59–4.67 KB a URL key, as headless; expert 6 with the walk removed: URL −59 %, body −42 % headless.
   On a network share each level is a round trip (r22-8, not measured). Fix: keep each tab's inherited headers and
   auth; clear them on a CollectionWatcher event (it watches `_folder.req` in subfolders), an edit to an open
   `_folder.req` tab, and a change of the doc's own header names or auth. An outside edit to `_folder.req` then shows
   when the watcher fires instead of on the next key. Small; app; no API, no pixels.
   **Landed** 28dcb7ef (captures 51163f7d): an open tab keeps what it inherits and works it out again only
   when its path, its own header names or auth, an open defaults tab or a workspace scan changes; URL key at 3 deep
   11.97 → 5.13 KB headless, 12.27 → 5.22 KB in a real window, folder stats a key 8 → 0 (row in Landed).
3. **painting-aperture-sheets-drop-when-bar-hides** (8, with 2; r22-2 Candidate) — after a scrub the 2 kept trickplay
   sheets stay decoded and as GPU textures for the rest of the film. Drop them (`DropSheets()`) from an effect on the
   public `VideoPlayer.ControlsVisible` going false. Real window, NativeAOT Vulkan, 2 launches a side: DXGI local
   112.42 → 74.92 MB (−33 %), non-local 52.06 → 28.06 MB, Skia cache 75.72 → 16.47 MB, private after 5 s 252 → 176 MB.
   Trade-off: hovering the bar again fetches and decodes one sheet (34 ms on the LAN). Build note: with the drop about
   6.5 MB local stayed after Back to the end of the run (without it, it went in Back's first frame): check what Back's
   after-submit cut keeps. Small; app; no API, no pixels.
   **Landed** bfcea4f6 (captures d67fe23b): an effect on `ControlsVisible` drops the kept sheets when the bar hides;
   DXGI local with the bar hidden 102.23 → 51.86 MB (−49 %), private +5 s 222.5–242.5 → 158.5–158.9 MB (row in
   Landed). The 6.5 MB after Back is a spare picture texture the rest purge frees (Waiting
   vk-disposed-texture-purge).
4. **reactivity-junction-changes-view-only** (6; r22-6 Candidate 4) — `ToggleFocusedChangeSelection` (Ctrl+Space),
   `RunStaging` and the post-stage `RefreshAll` call `MarkDirty()`, which builds the 10 chrome parts again; make them
   view-only (`RerenderView()`). Headless, 11 changes: Ctrl+Space 149.7 → 35.2 KB a key (−76 %), made 123 → 26; stage
   then unstage 573.3 → 453.7 KB on the UI thread (−21 %), frames 3.0 → 2.3; the window equals a forced full build
   after each. Real window today: Ctrl+Space 176.4 KB, a stage click 546.8 KB, 4 builds, 6 frames. Check: the chrome's
   Changes badge reads the summary loader itself, so a stage that changes what it shows must build that part through
   the loader. Small; app.
   **Landed** d1a39556 (captures 0df0a9a0): Ctrl+Space and a stage's move build the view; the reload after a stage
   (`RefreshAfterStaging`) starts the summary and worktrees loads itself; real window Ctrl+Space 180.1 → 40.1 KB
   (−78 %), a stage click 549.8–565.9 → 284.2 KB on the UI thread (−49 %), chrome parts 20 → 0 (row in Landed).
5. **aperture-downloads-ticks** (4, with 6; r22-4 Candidates 2–4, r22-6 Candidates 5 and 6) — separate commits. (a)
   **aperture-downloads-tick-snapshot**: every progress tick (4.2–4.5 a second, on every page) runs
   `DownloadsChangedOnUi` (ApertureApp.Downloads.cs:157–210), which clones every record (`Catalog.Snapshot()`) and
   joins `ShownStates`: 4.2 KB a tick at 12 records, 21.4 at 70, 71.0 at 212 (Home 423 KB → 4.34 MB a 12 s phase);
   keep a state version in the queue, changed by state moves only, and compare it (O(1) a tick). (b)
   **aperture-desktop-status-for-noop-progress**: `DownloadQueue.Tell` builds `ShowProgress(Status())` twice a second
   (a full snapshot, 2.6–42.6 KB) that `DesktopDownloads.ShowProgress` throws away; pass it lazily or skip it (an
   app-internal interface). (c) **aperture-detail-download-tick-build**: a season page builds on each tick (at most
   once a second; 80.5–83.7 KB and 73 made a build; r22-8: about 88 KB a second) while its label stays "Downloading ·
   0 of 4"; build when the season's done and going counts change, or a film's state or percent (confirm the episode
   rows show nothing that moves a tick). (d) **aperture-download-send-no-deadline**, a bug: `FetchFileAsync`
   (DownloadQueue.cs:639) sends with no deadline and `HttpClient.Timeout` is infinite (:55), so a server that never
   sends headers holds a queue slot at 0 % until a restart; a linked CTS with `CancelAfter`, mapped to
   `DownloadFailure.Network` so it retries like a stall. Guard: Suite scenario (o). Fake library only. Small each; app
   (Aperture.Core and ApertureApp).
   **Landed** 5ec3e712 (a), ddccb6be (b), f44925a0 (d), 4971c56a (c) (captures 6db1bd5f): a tick with no state move
   copies no record (Home 72,560 → 0 B a tick at 217 records); the desktop queue skips `Status()`; a server that never
   answers fails at the deadline and is retried; a film's Download button builds alone (row in Landed).
6. **aperture-downloads-page-keeps-cards** (6, with 4; r22-6 Candidate 2, r22-4 Candidate 1) — `BuildDownloadsView`
   (ApertureApp.Downloads.cs:398–464) makes a `StillCard` again for every finished download on each build (once a
   second while one runs, and on each state move) in a wrap row with no virtualization, and runs `DownloadedItems()`
   each time: 124.9 KB a build at 12 records, 576 at 62, 1,933.6 at 212 (about 9.1 KB a card); 60 finished and 10
   going: 851 KB and 618 made a build. Keep the finished cards by id and state (a kept part or kept elements): about 95
   KB a build at 60 finished (−89 %), O(1) in finished cards. Small–medium; app.
   **Landed** 6cbb7cb1 (captures 57742dc0): finished cards kept by id and state (`KeptElements`), finished items
   read again only when a version moved; 60 finished + 10 going 839.8 → 147.5 KB a build, 212 records 2,038 → 118 KB in
   the 12 s phase; pixels identical; focus now kept on the same element (row in Landed).
7. **reactivity-vesper-tab-live** (6, from 1; r22-6 Candidate 3, r22-1 lead) — Tab (CommanderApp.cs:3566–3569,
   `MarkViewDirty`) builds the whole view to move the active pane. Change it on the live elements beside
   `MoveCursorLive`: both panes' `BorderColor` (MarkStyleDirty), both lists' `SelectedIndex`, the trails by
   `LightTrail`, the foot and command-line compares with no build; build as today with an overlay, the preview, Glow,
   a drop target or an F3 partner. Headless, 300 files a pane: 16.09 → 1.41 KB a Tab (−91 %), builds 1 → 0, made 9 →
   0, equal to a forced full build (`CursorNoBuildTests.Sig`, focus included); real window today 20.4 KB, 11 made. A
   click into the other pane takes the same path and may use it. Small; app.
   **Landed** 109f450a (captures 4b6720b9): Tab and a click into the other pane move the active pane on the live
   elements (`ShowActivePaneLive`); 16.09 → 1.84 KB a Tab headless, 16.02 → 1.95 KB in a real window, builds 1 → 0, equal
   to a full build in every probed state (row in Landed).
8. **junction-branches-folder-steps-build** (6, from 8; r22-8 Candidate 2) — a Down onto a folder row, or onto the
   leaf after one, still builds the view: `MoveBranchSel` takes the live path only when the cursor is a leaf already on
   the picked branch. 244 branches (243 in `origin/` folders): 20 of 20 Downs built, 40.4 KB a key (History 0.5, Tags
   0.1). Expected under 1 KB a step; the old pick's mark must still clear. Guard: Suite scenario (m). Small–medium; app.
   **Landed** dda91272 (captures 5bc6ab9e): a plain step over branch folders builds nothing; the old pick's mark
   clears by remaking the one row whose tint changes; 20 Downs from the top 42.2 → 2.0 KB a key in a real window, builds
   20 → 0, equal to a full build after each of 43 keys (row in Landed). Lead in Waiting: junction-branch-row-cost.
9. **reactivity-meridian-breakpoint-focus** (6; an app bug, was Waiting; r22-8 Waiting 1) — crossing
   ForceBottomWindowWidth (about 1,300–1,330 logical px; MeridianApp.cs:127, the build at :248–263) with the body
   focused costs 1 build and 5 parts and moves the focus from `body-editor` to nothing; the next typed key gives 1
   input, 0 frames, 0 KB: it is lost. Keep the focus across the switch. Guard: Suite scenario (j). Small; app; no
   pixels.
   **Landed** 9b3f64fe (captures 8933e067): the box holding the editor and the response pane is keyed "main" (its
   direction follows the pane's place), so the editor is patched, not made again; the response pane's controls get the
   keyboard back by automation id in `OnAfterBuild`; the next key lands after a switch (row in Landed). Lead in Waiting:
   meridian-response-scroll-after-switch.
10. **a11y-reader-fixes** (7; the user's question 88 findings and question 99; r22-7 Candidates 1–3 and Waiting 1) —
    separate commits;
    plan 24's reader VM hears them (Re-hear list). (a) **a11y-text-end-character** (finding 2, the most often met: every
    first character typed into an empty field in four apps, r22-8): `UiaTextProvider.cs:349` expands Character at the
    text's end to an empty range, where a native EDIT returns the last character (Word has the end case at :350); one
    line. (b) **a11y-focus-to-nowhere** (finding 1): a press on empty space while a menu is open clears the focus
    (Window.cs:3934–3944) and `UpdateFocusTarget` raises nothing for target 0 (WindowsAccessibilityBridge.cs:1446–1451);
    tell the window root as focused (1 focus event, about 13 provider calls, with a client only). (c) **menubar-name**
    (finding 3a): `MenuBar.cs:296` names a MenuBar "Menu bar", so it is read twice; drop the name (no app uses MenuBar;
    the Fluent sample does). (d) **a11y-composite-row-posinset** (was Waiting; raised): a 64-row Files folder is told
    "32 of 32" (realized rows only) and Changes file rows 0 of 0; take each row's item index and the count from the
    VirtualList. Check the AT-SPI bridge for the same cases in (a)–(d). (e) **a11y-password-native** (finding 3b;
    question 99: (a), which reopens 92 (a) on Windows): a masked TextInput offers a Text pattern and bullets as its
    Value, changed each key (TextInputElement.Accessibility.cs:292, 326–343); on Windows match a native ES_PASSWORD
    edit (measured: IsPassword true, no Text pattern, Value ''); the value never reaches a reader (question 92's rule);
    say what Android's and AT-SPI's native password fields expose and leave those bridges unless they differ. Small
    each; framework; no API.
    **Landed** e403b660 (a), 75de609a (b), 0fec2ad2 (c), c3cef45a (d), f6fce114 (e) (captures d0a1aa01): all five
    match the native control; the words each reader should now say are in the row, for plan 24's reader VM (row in
    Landed). Leads in Waiting: a11y-atspi-row-place-cost, a11y-tree-row-level-api, a11y-text-units-format-move.
11. **junction-reader-roles-names** (7, with 8; findings 4, 6, 7 and 8, questions 94 and 98; r22-7 Candidate 4) —
    separate commits; app.
    (a) Finding 4: each composite list's node is a ScrollView (read as a Pane, UiaFragment.cs:452) at
    JunctionApp.Files.cs:258–276, Changes.cs:889–895 and Commit.cs:779–780: give it the Tree or List role. (b) Finding
    6: `ChangeRow` (Changes.cs:1255–1316) has no name or role (read as a Button "M x.txt +1 −1" at 0 of 0): name it
    "x.txt, modified, 1 added, 1 removed" with a row role. (c) Finding 7: `SidebarKeys.cs:100–107` sets
    `AccessibleSelected = active` on every row: drop it and say "active" in the name or description. (d) Finding 8:
    the sidebar is one flat list (Sidebar.cs:51–74, "1 of 155"): a Group per workspace, its repositories counted within
    it; keys unchanged. (e) **junction-diff-labels-tab-trap** (question 94: (a); a regression from 8869e7a7; r22-1
    Candidate 2): TabIndex −1 on the diff's code labels (JunctionApp.Diff.cs:1688 unified, :1753 split, :58 the path
    label), so Tab leaves the diff after its controls; a click still focuses them, so selection and copy work. Today
    Tab walks the whole diff one row a Tab: 0.33 → 11.6 KB a Tab headless, 0.25 → 5.76 KB in a real window, 38.3 KB
    with a client. Vesper's Viewer.cs:705 and Diff.cs:977 take Tab themselves (check). (f)
    **junction-reader-names-unasked** (question 98: (a)): `Ui.IconButton` (Ui.cs:224–231) names a button from its
    tooltip without the key hint (the rule at Diff.cs:266 changes), and the diff list is named "Diff". 0 bytes a key
    expected; measure a client's cost. Finding 5 ("level 1") waits for the user to hear (a) (Waiting
    a11y-row-level). Small each.
    **Landed** 7074854e (a), 2a6161cc (b), c2bff6e9 (c), da521873 (d), 9ac07a3c (e), 520f1404 (f), the test fix 2e4e6a45
    (captures 4a426f03): Junction's lists read as trees, its rows say what they are, the sidebar is grouped and its active
    row is not "selected", Tab leaves the diff after its controls (and Vesper's viewer and diff), icon buttons have names;
    the words each reader should now say are in the row, for plan 24's reader VM (row in Landed). Leads in Waiting:
    junction-commit-file-row, a11y-accelerator-key-api; a11y-row-level updated.
12. **junction-wrap-off-line-numbers** (8, with 1; question 93: (a); r22-1 Waiting 1, r22-8 Waiting 3) — with wrapping
    off, right-align a diff row's numbers on the code's baseline (NumLabel JunctionApp.Diff.cs:1780–1786, its callers
    :1674–1675 and :1750, the sign :1679–1681), and put Changes' staging checkbox (:1660) on the first line of a tall
    wrapped row. No extra elements or measures (the labels have a fixed width). Check: 1 frame a key and a wheel notch
    on a wrap-off diff; KB a scroll step and a Commit open (1,238 KB, 3 builds today) within ±5 %; W draws 1 frame,
    builds nothing extra, moves no row; the reader order unchanged. Tests in DiffRowCellTests (unwrapped cases).
    Frames before and after for the user. Small; app.
    **Landed** 352ab266 (captures 91957750): with wrapping off a diff row's numbers are right-aligned on the code's
    baseline, the sign too, and a tall wrapped Changes row's staging box sits on its first line; no extra element or
    measure (row in Landed; before and after crops sent to the user).
13. **layout-pan-fixed-content-width** (1; question 95: (a); r22-1 Candidate 1) — a panned cell's content keeps the
    width cell + MaxOffset (margin Left −offset, Right offset − MaxOffset; moved again when MaxOffset changes), so a pan
    step only repaints (HorizontalPan.cs `Shift` and `FollowWidth`, about 20 lines). KB a step: real window Junction
    commit diff 4.17–4.85 → 0.11, Vesper reader 2.17–4.56 → 0.11–0.12; headless keys 5.0–10.3 → 0.19–0.30, a wheel
    notch 4.9–24.0 → 0.11; layouts and measures unchanged; no Transform, so readers' rectangles and hit tests stay
    right. Pixels equal at every checkpoint but far right in Junction's split diff (offset 124) and Vesper's compare,
    where long lines now reach the cell's edge instead of stopping 10 px short (approved; images in
    `S22\r22-layout\`). Expert 2: at a fixed width every row draws its whole line: check the draw cost a frame. Then
    look at what still allocates in Vesper's 65 KB real-window pan step (Waiting vesper-reader-pan-frame-bytes). Note
    the changed contract in CHANGELOG.md (round 21's HorizontalPan note) and LAYOUT.md. Small; framework.
    **Question 105: (a)** (user, 2026-12-18; step 13 resumed after step 14 landed). The agent stopped at the pixel check, nothing committed; the
    change is saved as `S22\r22b13\horizontalpan-fixed-width.patch` (+58 −44). Headless KB a step (keys / wheel)
    Junction split 10.33/24.00 → 0.19/0.11, long split 12.60/51.41 → 0.19/0.11, Vesper long compare 12.01/32.47 →
    0.32/0.14; render and layout bytes 0; but glyphs drawn a frame long split 5,059 → 22,017, long compare 6,761 →
    34,212 (expert 2's draw-cost check, not yet timed). On resume: apply the patch, then the rest of the brief.
    **Landed** 0dfd28c0 (captures 1cdf6f5c), after question 105: (a): a panned cell's content keeps the width cell +
    MaxOffset, so a pan step only repaints (a real-window step 3.4–65.5 KB → 0.07–1.12 KB); only the approved pixels moved;
    drawing whole lines costs no more a frame in a real window (row in Landed). A panned label's reader rectangle now runs
    past the cell's right edge too: question 106.
14. **vesper-wrapped-reader-resize-all-lines** (1, with 5; question 96: (a); r22-8 Candidate 1) —
    `RebuildViewerHeights` measures every line's wrapped height on every width step: a 1 MB markdown of 6,021 lines
    with wrap on costs 2.55–2.65 MB a step on the UI thread (51–53 MB a 20-step drag), unwrapped 29 KB; W 13.2–13.5 MB
    once. Measure the rows on or near the screen and estimate the rest, the scroll anchored on the top line (about
    −90 % a step on big files; the thumb may shift a little as estimates are replaced: approved). Junction's
    `RebuildDiffHeights` has the same pattern: its own commit if it pays. Guard: Suite scenario (n). Medium; app.
    **Landed** a28de5fd (captures 884ffda1): a wrapped reader measures the lines on or near the screen and estimates
    the rest, the top line anchored; a width step on a 1 MB file 3,052 → 5.4 KB and 25.0 → 2.0 ms headless, a real 20-step
    drag 56–58 MB → 108–118 KB steady (row in Landed). Junction not built (1/35 of Vesper's cost). Leads in Waiting:
    junction-wrapped-diff-resize-heights, vesper-compare-wrapped-resize-heights.
15. **controls-anchored-popups** (1; question 97: (a); r22-1 Waiting 2 and 3) — separate commits. (a)
    **dropdown-follow-control-on-resize**: switch DropdownElement.cs:264 and DatePickerElement.cs:241 from
    `ShowOverlay(x, y)` to `ShowAnchoredOverlay` (385ec461, 7e7c67cc) with a Place like ComboBox's
    (ComboBoxElement.cs:613–628; one Place a frame while open). (b) **controls-menu-max-height-scroll**: a Dropdown's
    list is a `ContextMenuElement` (DropdownElement.cs:252) with no maximum height; a list or menu taller than the
    window gets one and scrolls, a keyboard move scrolling its item into view (ComboBox's `MaxVisibleRows` over a
    VirtualList is a model); Junction's Create merge request "target" lists every branch. Small each; framework; a
    behaviour change in every app (approved); ask before adding public API.
    **Landed** abc4a4e5 (a), 0842c9af (b) (captures b8e6ed45): an open Dropdown or DatePicker list follows its control
    through a resize or a scroll; a list or menu taller than the window fits it and scrolls, keys and typing keep the
    highlight on screen; lists that fit draw as before (row in Landed).
16. **combobox-setroot-pending-completion** (4; r22-4 Candidate 6) — `SetRoot` does not cancel a ComboBox's pending
    completion: with a source that ignores the token, +4,454 B a cycle, 400 of 400 trees kept, and the busy ring's Loop
    tween runs forever (the loop wakes at frame rate, Application.cs:1265); with a slow source the tween runs until it
    answers. Cancel when the element leaves the window, check `IsInTree` in `OnBusyDelayElapsed`, and `WaitAsync(ct)`
    on the source's task. No app uses ComboBox; it ships in the NuGet packages. Small; framework; no API.
    **Landed** feaa3741, its twin 844dc240 (captures 4b31b837): a ComboBox's pending completion ends when the box leaves
    the window (SetRoot, an overlay's close, the window's close), and a Spinner or indeterminate ProgressBar stops its loop
    when its overlay or window closes; a hung source kept 400 of 400 trees and woke the loop 58.9 times a second → 1 and
    0.1 (row in Landed). Lead in Waiting: media-terminal-webview-window-close.
17. **a11y-open-row-patch** (7; r22-7 Candidate 5; measure first) — every focus move into or out of a composite row
    refreshes the whole tree (Window.cs:1843–1845); patch only the rows left and entered, as `PatchA11yCurrentRows`
    does. Junction's diff Tab with a client 38.3 KB against 0.36 KB without (2 trees in the Tab walk); also diff clicks
    and Vesper viewer clicks. Measure after step 11 (e); its own commit only if it clears a bar. Medium;
    framework.
    **Landed** 3ba2405f (captures d64a1908): a focus move into, out of or between open rows patches the row left and the
    row entered instead of building the whole a11y tree when a client listens (1 tree a move → 0; what a reader hears
    unchanged) (row in Landed). Lead in Waiting: junction-commit-diff-click-bytes.
18. **reel-scrubber-stills-via-screenshot-raw** (3; question 100: (a); found in step 1) — our libmpv builds configure
    FFmpeg with `--disable-encoders` (native/mpv/build-libmpv.sh:130, the mpv-natives package), so
    `MpvFrameSource.GrabAsync` (MpvFrameSource.cs:88–120) fails every `screenshot-to-file` PNG after it has seeked and
    decoded: every grab returns null and Reel's seek-bar preview never shows a still. Take the still with
    `screenshot-raw` through `mpv_command_node` (w, h, stride, "bgr0" data: no encoder, no PNG, no temp file), shrunk
    to about the card's size (176 points × the display scale) before or while taking it (a raw 4K frame is about 33
    MB). No new public API: HultUI.Media has `InternalsVisibleTo HultUI.Media.Mpv`, so an internal raw seam to
    `ScrubPreviewCache` is allowed and `IScrubFrameSource` stays. Prove content (not a black frame); before/after
    card frames for the user. Small–medium; media and Reel.
    **Landed** 5ff1bc6a (captures 29b86ce3): stills taken by `screenshot-raw` into an internal `IScrubStillSource`,
    scaled by a one-thread lavfi graph to at most 352 px; hover asks answered with a still 0/63 → 61/63 in a real window;
    a latent bug fixed (each still was the previous grab's frame). Card frames shown to the user (row in Landed).
    Question 101 asks for a public still width.
19. **reel-stills-width** (3; question 101: (a); found in step 18) — stills are made at most 352 px wide (the card's
    176 points at 200 %; the lavfi scale on the stills handle in MpvFrameSource.cs): 279 KB a 16:9 still, 33.5 MB for
    a film's 120. Add one public setting, the still width in pixels (on `MpvFrameSource` or `ScrubPreviewCache`;
    pick the one a non-mpv source would also use), and have Reel ask `PreviewWidth` (176) × the window's display
    scale, again when the window moves to a display with another scale (the stills made so far may stay). At 100 %
    about 70 KB a still and 8.4 MB a film. Note it in CHANGELOG.md and MEDIA.md. Small; media and Reel.
    **Landed** eaf04353 (captures 9144d8c4): `ScrubPreviewCache.StillWidth` (the one approved public member, 352
    when unset); Reel asks ceil(176 × display scale), again on `Window.Resized`; a film's 120 stills 31.9 → 7.9 MiB at
    100 % (row in Landed). At 100 % the card is slightly softer on a fine pattern: question 102.
20. **pixel-frame-whole-pixels** (2, with 3; question 102: (a); found in step 19) — `SkiaRenderContext.DrawPixelFrame`
    (src/HultUI.Rendering.Skia/SkiaRenderContext.cs:1869) draws a pixel frame at its layout rect, which can land at
    fractional device pixels (Reel's card at 100 %: x 221.555, y 418.709), so a frame drawn at its own size is
    resampled and looks soft. When the drawn size in device pixels equals the frame's size (within a small
    tolerance) and the canvas matrix is a translate and a uniform scale, put the origin on whole device pixels. Every
    app; such pictures move by under half a pixel and turn sharp. Update the goldens that change and name them; say
    whether video or Vulkan paths draw through it, and whether `DrawImage` of a still bitmap has the same softening
    (note it, don't change it). Show Reel's card at 100 % before and after (frames in step 19's
    `r22b19\frames\crops\`). Small; framework (painting).
    **Landed** 06879dc4 (captures 3c0e78e0): `SkiaRenderContext.FrameOnWholePixels` puts a pixel frame drawn at its
    own size (within 1/64 px, translate plus uniform scale) on whole device pixels; Reel's card matches its still 100 %
    at every scale, and a 1:1 draw is 2.4× faster; no golden moved (row in Landed). Questions 103 and 104 asked.
21. **layout-image-ratio-floor** (1, with 8; question 103: (a); found in steps 19 and 20) — an `Image` with `Width`
    and `AspectRatio` in a `Flex.Column` gets a height floor of the larger of `width / ratio` and its picture's pixel
    height (src/HultUI.Core/Layout/LayoutEngine.cs:1425–1430), so Reel's card at 150 % and 200 % is 176×148 and
    176×198 units for a 176×99 picture. Follow CSS (flexbox §4.5): for a replaced box (an image) with a definite
    cross size the content-based minimum is the smaller of the transferred size and the content size; a
    non-replaced ratio box keeps today's rule. Every app: list each app's ratio images and what moves (Reel's card
    shrinks to its picture, its time label moves up), frames before and after; update the goldens that move and name
    them. Small; framework (layout).
    **Landed** d28bb872 (captures 87fbdfa3): an image's floor in a short column is width ÷ ratio (CSS §4.5); Reel's
    card is its still and its time at every scale, and Aperture's seek-bar preview is 16:9 again (was nearly square);
    no golden moved (row in Landed). Leads in Waiting: layout-image-ratio-row-and-wrapper.
22. **whole-pixels-gpu-frames-and-bitmaps** (2, with 3; question 104: (a); found in step 20) — step 20's rule
    (06879dc4, `FrameOnWholePixels`) for `DrawGpuFrame` (a 1:1 video frame through GL or Vulkan interop at a
    fractional origin) and for `DrawImage` of a still bitmap drawn 1:1 (linear sampling with mipmaps at a fractional
    origin). Every app; such pictures move by under half a pixel and turn sharp; name the goldens that move. Show a
    1:1 video frame (Vulkan and GL) and a 1:1 bitmap before and after. Small; framework (painting).
    **Landed** 3145ad27 (GPU frames), e7863bdf (still bitmaps) (captures 06a3366c): step 20's whole-pixel rule for
    `DrawGpuFrame` and for a still bitmap drawn 1:1; a 1:1 video on Vulkan and GL and 1:1 stills come out exact; icons
    and posters draw 10–39× faster on a raster surface; two rich-text goldens moved (row in Landed).
23. **a11y-clip-bounds-to-cells** (7, with 1; question 106: (a); found in step 13) — since step 13 (0dfd28c0) a
    panned label's box, and so its UIA BoundingRectangle, runs past its cell's right edge by MaxOffset − offset (and,
    from before the round, past the left edge by the offset); the a11y tree clips rectangles to scroll views only.
    Clip each node's rectangle to its ancestors that hide overflow (a cell with ClipContent / overflow hidden), on
    every bridge that reports rectangles (UIA; AT-SPI and Android: check), so Narrator's highlight stays in the cell
    and a client clicking the centre lands on the line; an element fully clipped reports an empty rectangle and
    IsOffscreen, as a native list does. Junction's diff and Vesper's reader and compare (the HorizontalPan users);
    say what else hides overflow and changes. Restore Junction's
    `TabFromTheDiffsList_…AClickStillFocusesACodeLabel` to click the rectangle's centre. Cost: KB a key and a pan
    step with a client within the bars. Runs after step 17, before the whole suite. Small; framework; no API.
    **Landed** b997a7ec, its cost fix c6b479ed (captures c18138be): each a11y node's rectangle is cut to every ancestor that
    hides overflow (up to the nearest scroll view), in the full build, the refresh and step 17's open-row patch; a panned
    line's rectangle no longer runs past its cell (Junction's Commit split 12,848 px → 0), a click at its centre finds the
    line (6/27 → 27/27); no other rectangle, role or order changed in 16 screens (row in Landed).
24. **a11y-rehear-fixes** (7; the Re-hear list's results, 2026-12-18) — separate commits; plan 24's VM hears each
    again. (a) **junction-changes-row-place** (fails in both readers): Changes' file rows are told their place among
    all the list's rows, so the section headers (Staged · 0, Changes · 64) count: "3 of 66" … "66 of 66" for 64 files
    (step 10 (d) takes the place and count from the VirtualList). Tell each file row its place within its section
    ("1 of 64" … "64 of 64"), as step 11 (d) did for the sidebar's groups; check the other apps' lists with section
    headers for the same. (b) **narrator-first-character** (finding 2, Narrator only): after the first letter typed
    into an empty field, Narrator says "h, new line" (NVDA passes). (c) **narrator-menubar** (3a, Narrator only):
    with no name since step 10 (c), Narrator says no "menu bar" at all ("File, menu item, collapsed, one of three";
    before, twice). (d) **narrator-password** (3b, Narrator only): focus says the field's name and "edit", no
    "password"; typing says "hidden" (NVDA passes: "protected"). For (b)–(d) the VM first hears native controls in
    Narrator (Windows PowerShell 5.1 WinForms: a MainMenu, which is a Win32 menu bar; a single-line TextBox; a
    UseSystemPasswordChar TextBox, an ES_PASSWORD edit), and HultUI matches what Narrator says there; an item where
    native says the same as HultUI passes as it is. Small each; app (a), framework (b)–(d); no API.
    **(a) landed** cac74d40 (captures 74bbb582): a VirtualList's sticky rows (its section headers) start a section, so a
    Changes row is counted within its section (64 files "3 of 66" → "1 of 64"; 3 staged "1 of 3", then "1 of 61"); the
    headers get no place (row in Landed). Lead in Waiting: a11y-list-header-rows-counted. (b)–(d): after plan 24's
    native references (`D:\HultUI-ReaderVM\runs\uia-compare-d5a1.md`, Win32, Windows Forms and WPF in both readers):
    (b) Narrator's "h, new line" is WPF's too (a native edit with a Text pattern): it passes; but every native edit says
    "blank" in NVDA for the character at the text's end, so step 10 (a) is undone (e403b660 reversed). (c) Win32's bar
    is named "Application" ("Application menu bar" once) and its items carry their mnemonic as AccessKey: name HultUI's
    bar so, AccessKey only if no public API. (d) No native says "password" in Narrator (the expectation was wrong; it
    passes); NVDA's Backspace says the mask character on natives ("star", WPF "circle") and nothing in HultUI: give it
    the mask character, never the value; Junction's host fields are named by their labels, not their placeholders.
    **Landed** (b) 5bcd917a, (c) d1293250 and its cost fix 876b78dc, (d) fd4f56a7 and a5a5e59e (captures ff01dc57): (b) a
    Character range at the text's end is empty again (NVDA "blank", as every native edit); (c) the MenuBar is named
    "Application", the bar's AccessKey is "Alt" and each title's its mnemonic ("Alt+f"), as Win32's; (d) a masked field
    offers a Text pattern of mask characters only (NVDA's Backspace says "circle", as WPF's PasswordBox), and Junction's
    host fields are named by their labels ("Personal access token", "Host URL") (row in Landed). Lead in Waiting:
    a11y-atspi-menubar-keybinding.

Closed from Waiting by the round 22 survey (→ Examined unless named): layout-list-realize-resets-ancestor-caches;
meridian-rest-wake-burst; reactivity-meridian-breakpoint-focus → step 9; a11y-composite-row-posinset → step 10 (d);
junction-wrap-off-line-numbers → step 12. Closed from Waiting by the answers to questions 94–99 (2026-12-17):
a11y-password-native → step 10 (e); junction-diff-labels-tab-trap → step 11 (e); junction-reader-names-unasked → step
11 (f); layout-pan-fixed-content-width → step 13; vesper-wrapped-reader-resize-all-lines → step 14;
controls-anchored-popups with dropdown-follow-control-on-resize and controls-menu-max-height-scroll → step 15;
by question 100's: reel-scrubber-stills-never-show → step 18; by question 101's: reel-stills-width → step 19; by questions 103 and 104: layout-image-ratio-flex-basis → step 21,
whole-pixels-gpu-frames-and-bitmaps → step 22.

### Waiting

Re-ranked by the next survey.

- **a11y-row-level** (7; finding 5; after the reader VM hears step 11 (a)) — NVDA says "level 1" on every Files row.
  HultUI has no level property: the fix needs a public `AccessibleLevel` mapped to UIA's Level and AT-SPI's level
  attribute (folder rows already have ExpandCollapse). NVDA may skip the level only because the list is a Pane, so
  hear it again after step 11 (a); ask only if it still says "level 1". Step 11 (a) (7074854e): the lists are Trees
  now, but their rows are flat siblings, so NVDA keeps "level 1" and Changes rows say it too (r22b11); a depth needs
  a UIA Level (public API) or nested nodes. Ask once the reader VM confirms it.

- **live-reader check of menus** (user) — the six-step script in ACCESSIBILITY-PLAN.md (round 7 step 13) for Narrator,
  NVDA and Orca; a silent move would mean moving focus to the selected item (needs the user's approval).
  Round 16 (r16-7): settled for Narrator and NVDA by the screen-reader fix (`fixed4`: menu bar, context menu, a one-level submenu right in both); still unchecked: the dropdown step (A7), submenus deeper than one level (e6a95a78), light-dismiss (abaf66d1), Orca.
  Round 18 (r18-7): nothing changed (no menu or Windows-bridge commit since round 17).
  Round 19 (r19-7): 783be68f adds steps to check: Shift+F10 or Menu opens on the first item; type-ahead and mnemonic
  moves are told as focus moves; in Junction's lists the keys open nothing (question 81).
  Round 20 (r20-7): more to check, asked as question 88: a pointer-opened menu reads its checked or first item
  (1ff0d3b6); TextInput echo, caret, character and word moves in Meridian's URL field and Aperture's search (ac61ace7);
  Aperture by keyboard; Junction History Shift+F10 or Menu (fa6f96e2).
  Question 88: the user will do it after round 21 (2026-12-06); ask again after the release.
  Round 22 (r22-7): fix findings 1 and 3a first (step 10), then hear the menus again.
- **junction-changes-leads** (6/7/8, reader behaviour, no perf number) — only the caret is told to a reader, not a
  multi-selection's other members; a reader's "select" on a folder row clicks it, which opens or closes the folder. (The
  perf parts were examined by round 8: below the bars.) Round 13: still so (round 12 touched no selection pattern).
  Round 16 (r16-6, r16-7): unchanged; reader behaviour with no perf number, outside plan 17 (surveys stop re-ranking it).
  Round 20 (r20-6, r20-7): unchanged; Junction got only icons (5cc043c3).
  Round 21 (r21-6, r21-7, r21-8): the reader side of a Changes Down is 1.2 KB (2 IsSelected); the 2.09–3.5 MB on all
  threads is the worker's colour walk of the newly shown file (Waiting text-junction-changes-walk-allocs), by design.
- **junction-review-old-path** (app bug, not perf; round 7 step 8a) — the review composer sends GitLab `old_path` = the
  new path for a renamed file, because `GitFileDiff.OldPath` is never set (JunctionApp.Changes.cs:122, 124;
  GitRepository.cs:496, 511; `RenamedFrom` holds git's old path). Decide whether review positions on renamed files
  should carry the old path. Reproduces in round 13.
  Round 16 (r16-6): unchanged (nothing in e73f9d93..47185618 touches `OldPath`); an app bug outside plan 17 (surveys stop re-ranking it).
  Round 20 (r20-8): still reproduces (JunctionApp.Review.cs:1187 uses `d.OldPath ?? c.File`; `OldPath` is never set,
  `RenamedFrom` at GitRepository.cs:2477).
- **junction-leads (remaining)** (tests) — `SelectConflict` (JunctionApp.Changes.cs:1477) and a conflict row's
  right-click have no test of their own (not perf; still so in round 13).
  Round 16 (r16-6): unchanged; tests, outside plan 17 (surveys stop re-ranking it).
  Round 20 (r20-8): unchanged.
  Round 22 (r22-8): `SelectConflict` is at JunctionApp.Changes.cs:1764, still untested.
- **vesper-brief-filter-clear-reveal** (1, not perf; round 9 step 10) — clearing a filter with Backspace leaves Brief's
  cursor column out of view (the scroll is clamped to the narrower filtered layout; the sideways reveal has no
  apply-after-layout form like the vertical one). The scrollbar half was fixed by round 10 step 15 (`BriefScrolled`,
  CommanderApp.Views.cs:616–625; r13-6).
  Round 16 (r16-1): `OnLayoutChanged` (5961eaf5) on Brief's grid now gives the sideways reveal the after-layout form it lacked; small, not perf.
  Round 18 (r18-1): unchanged (CommanderApp.Views.cs untouched).
  Round 19 (r19-1): unchanged.
  Round 20 (r20-1): unchanged (CommanderApp.Views.cs untouched).
- **findbar-countonscreen-foreach** (4, nit) — `CountOnScreen` loops `foreach` over `bar.Children` (FindBar.cs:212; 32 B
  on AOT, 0.4 % of an 8 KB Enter), and `RewriteCount` (:317–319) calls it once a switch with the bar open; fix when
  FindBar is next touched.
  Round 18 (r18-4): still a nit; FindBar untouched.
  Round 19 (r19-4): still a nit (FindBar.cs:212 untouched).
  Round 20 (r20-4): still a nit; FindBar.cs untouched.
- **textarea-chunked-document** (5/4; the user chose option B on 2026-10-25) — parked: Meridian's 89k body typing is
  ~238–241 KB/key, most of it the TextArea's new string; the user's 256k-character condition is unmet (round 13: still).
  Round 18 (r18-4, r18-5): parked; no TextArea change.
  Round 19 (r19-4, r19-5): parked; step 8 (a) is independent of storage.
  Round 20 (r20-4, r20-5): parked; typing rows equal (TextArea 2,596 B a character; 900 lines 253.2, 2,000 lines 205.4
  KB a key); since 7578917c Junction's Changes never loads a side over 262,144 characters.
- **a11y-served-items-followups** — a live Orca check only (no desktop Orca here; optional).
  Round 17 (r17-7): add step 7's late-attach check.
  Round 18 (r18-7): unchanged.
  Round 19 (r19-7): unchanged; the Windows runtime-id ordering is step 1.
  Round 20 (r20-7): 15ce0b4b took one part (a served item's raise waits until its provider is told gone; one volatile
  read when nothing is untold); the rest unchanged.
- **gl-threaded-optimization-profile** (3; the user's driver setting, information only) — the walk lands while the
  window rests; the setting would remove only the per-frame spin (round 9: mean 357 JIT / 344 AOT, max 456/578
  `SwitchToThread` a paced frame; round 10: mean 378/376, max 723/644).
  Round 18 (r18-3): unchanged, not measured again.
  Round 19 (r19-3): information only; GL moved one line (74e7ba9c's `SetGpuContext`). While playing, GL's driver thread
  woke 2,982 times in 5 s against Vulkan's ~1,160 (Reel ships Vulkan).
  Round 20 (r20-3): information only; the desktop GL path is unchanged (the GL ES branch is Android only).
- **text-open-measures-every-line (full)** (5; user: not now, 2026-10-13). Round 13 (r13-5), stronger on real CJK text:
  a 1 px drag step re-breaks every wrapped row of the document (Japanese at 1440: 1,040 prefix tables, 119,899
  characters itemized and 84,495 fallback questions a frame; real window at 960 logical: 2,618 tables, 166,806
  characters) with ~40 rows on screen; step 3 removes the shaping and bytes, not this O(document) itemizing.
  Round 14 (r14-5): asked again as question 57 (zh at 1440 1,140 tables and 131k characters itemized a drag frame;
  the 154k-character file 2,178–5,288 tables and 9,900–13,550 HarfBuzz calls a frame; Arabic 1,846 BiDi probes a frame).
  Round 18 (r18-5): unchanged (Vesper zh open 211,248 characters itemized, 3,059 tables); the right-to-left part is step
  13.
  Round 19 (r19-5): unchanged (Vesper zh open 211,271 characters itemized, 3,059 tables; the archive 1,000,493 and 362);
  a TextArea's open is the same O(document) (Meridian archive 3,025 lines searched, ~5.0 MB in WrapLine); step 8 (a)
  does not change it.
  Round 20 (r20-5): no new evidence (Vesper zh open 211,209 characters itemized, 3,059 tables; Meridian Arabic open 10.3
  MB, 9.2 of it in WrapLine).
- **aperture-poster-as-hero**, **aperture-tmdb-size-fallback**, **junction-narrow-gitlab-glyphs**,
  **meridian-pane-choice-not-persisted**, **meridian-min-width-wraps** (apps; not perf). Round 13 (r13-8):
  meridian-pane-choice-not-persisted reproduces (MeridianApp.cs:148, flipped at :340, never saved); the min-width wrap
  at 760×540 stands on Windows (ee0d144b keeps 448 / 1320); the others' code is unchanged.
  Round 18 (r18-8): aperture-poster-as-hero now has a cost (a 2000×3000 poster as a hero is 22.9 MB decoded plus 22.9 MB
  GPU) → step 6; aperture-tmdb-size-fallback's code unchanged, not exercised; junction-narrow-gitlab-glyphs unchanged;
  both Meridian items still reproduce.
  Round 19 (r19-8): none of 6 real heroes was a poster (all 1408×793 backdrops); tmdb fallback unchanged
  (RequestModels.cs:424); no GitLab file changed; both Meridian items still reproduce (MeridianApp.cs:148, flipped at
  :351; MinWindowWidth 760 at :146).
  Round 20 (r20-8): no hero decoded on the real server was a poster (1920×1080 and 2176×1224 backdrops); the tmdb
  fallback and the GitLab glyphs unchanged; both Meridian items still reproduce (MinWindowWidth 760,
  MeridianApp.cs:146).
- **syntax-shared-registry-rest** (5; parked) — Typst, Julia, PHP, Razor and HTML still use the shared registry (round
  11: `.typ` +42,419 KB kept); the user (question 42): no Typst files; parked.
  Round 18 (r18-5): parked, unchanged.
  Round 19 (r19-5): parked; no change under src/HultUI.Syntax.
  Round 20 (r20-5): parked; 0 commits under `src/HultUI.Syntax`.
- **f16-held-drag-post-stall** (3; one survey stall, round 11 step 13's approved re-run clean) — cause unknown. Round 13
  (r13-3): the only F16 drag left is during HDR playback, where mpv posts every frame (the stall's precondition); a run
  needs an HDR clip playing on the 1440p at 200 Hz and a new approval from the user.
  Round 18 (r18-3): not run; it is now the gate for two images on F16 (question 74 (c)).
  Round 19 (r19-3): not run; the 4K absent.
  Round 20 (r20-3): not run; no new evidence.
- **Suite scenarios** (8) — (a) an idle Vulkan window counting every thread's wakes: keep, low, only as a gated UiTests
  guard of round 12 step 5 (116 against 212 a second). (b) frames per key under a real loop and (c) an app-shaped shell
  resize: closed in round 13 (DiffFrameCountTests covers (b); (c) went with a11y-structural-walk-during-resize).
  Round 14 (r14-8) proposes: (d) a 75,000-character Chinese wrap resize, 1 px a frame, on real gettext prose at 960
  logical px past the word cache (guards f72732d6); (e) a11y insert above 1,000 item rows with a UIA client listening
  (UiaRig); (f) a gated UiTests guard for 4059ceef (a Vulkan window's DXGI local memory back within 2 s of 18 size
  changes).
  Round 15 (r15-8): make (d) fractional (1 physical px at 150 %, where step 1's objection shows) and add the
  154k-character realbig file for the past-the-cache case; (e) stands (a commit over History −52 % UI bytes with
  a11y off); (f) low.
  Round 16 (r16-8, r16-3, r16-4): (d) low; (e) medium, as step 3's guard; (f) low; new (g) a gated UiTests guard that a wrapped-row list resized from posted work draws 1 frame a step (with step 2), (h) an AsyncLoader per selection that allocates ~30 MB and is cancelled at 400 ms, all threads and gen counts on a real clock (with step 9), (i) a gated guard of DXGI local after the first `Dialog.Show` on a 2160×1350 GL window (with step 5).
  Round 17 (r17-8): (e), (g) and (i) closed (the closed note); (h) medium, as step 2's guard; (a), (d) and (f) low.
  Round 18 (r18-8): (h) closed (`HighlightResumeTests`' idle-collection test is 4434e4fa's guard); (a), (d) and (f) low
  ((f): the sign-in page's DXGI local unchanged at 68.98 MB); new (j) an Aperture Home with 3 shelves of 30 cards,
  walked Right past the first page, then Down (step 9's guard); (k) an Aperture item page with N pictures landing one a
  frame, counting view builds a landing (step 8's guard).
  Round 19 (r19-3, r19-8): (f) closed (`VulkanProbeTests.AfterSizeChangesRest_TheWindowKeepsOneStencil` guards
  4059ceef's mechanism; the sign-in page now reads 33.23 MB with two images); (a) low (~111 NVIDIA wakes a second
  against the app's ~0.6); (d) low.
  Round 20 (r20-8, r20-3): (a) low (app threads ~0.5 wakes a second against NVIDIA's ~111–127); (d) low (Meridian's real
  body showed no wrap-range gain at 60k characters); (j) and (k) closed in round 18. New (l): an Aperture fake library
  walked Home → library → film → Back → Back, and Home ↔ library by Back and Forward ×2, counting elements made a Back:
  the guard for step 7, built with it.
  Round 21 (r21-8) proposes: (g) N no-op arrow keys at an Aperture grid's end draw 0 frames (with step 4); (h) leaving
  the player drops its trickplay sheets (with step 1); (i) a Changes Down on a dirty tree counting worker bytes; (j)
  Meridian keeps the editor's focus across its breakpoint (with reactivity-meridian-breakpoint-focus).
  Round 21's step 1 built (h) (b1ee48fa, ApertureAppHostTests: a scrub holds at most 2 sheets, leaving lets go).
  Round 21's step 4 built (g) (2fb3d10d, CardKeyFrameTests: no-op keys at a grid's end draw 0 frames).
  Round 22 (r22-8): (j) stays open (step 9 builds it); (a) and (d) low. New: (m) Branches Downs over folder rows
  build 0 times (step 8); (n) a wrapped reader resize on a file of 1 MB or more stays bounded by the rows on
  screen (step 14); (o) a fake season download builds its page at most once a second, Home not between
  episodes, and shows no system notification (step 5); (p) Reel's threads and handles stay flat over N × 8 files
  (step 1).
- **findbar-count-not-announced** (7, reader behaviour, not perf) — a find bar's new "n of m" reaches the bridge as a
  Name change on the count label; a reader speaks it only if it moves there (no `Announce`, no live regions).
  Round 18 (r18-7): unchanged.
  Round 19 (r19-7): unchanged.
  Round 20 (r20-7): unchanged.
  Round 21 (r21-7): rank after step 5's announce change: with it, announcing the count costs O(1) a keystroke.
  Round 21's step 5 (6fb489a0): an announcement now costs O(1) plus at most one walk, so a count per keystroke is affordable.
- **text-cjk-row-start-suffix** (5, lead; r13-5) — after step 3 the largest HarfBuzz source: a row-start word read off
  the line's word (Japanese 300 of 1,051 calls at 1000 px, 216 of 453 a drag; Chinese 201 of 1,165, 77 of 403). Needs
  the slice's own script guess and safe cuts at both ends. Medium–large; up to ~20–30 % of a new width's calls.
  Round 14 (r14-5): after step 1 (a) row-start segments are 88 of 951 calls (zh) and 118 of 681 (ja) at 1200;
  short words (under 8 characters) cut at need are the largest share (461 of 951); giving 2–7 character words their cuts
  in the tables halves a new width's calls but costs opening +248 KB (zh) / +121 KB (ja): a trade.
  Round 16 (r16-5): lower; the wrap ranges answer 88–94 % of rows (Vesper zh drag 39 calls a step at 1,440, 75 at 960; a new width 825).
  Round 18 (r18-5): low, unchanged (Vesper zh drag 39 / 75 HarfBuzz calls a step at 1,440 / 960).
  Round 19 (r19-5): low, unchanged (zh 39 / 75 HarfBuzz calls a step at 1,440 / 960).
  Round 20 (r20-5): low, unchanged (HarfBuzz calls a 40-step drag at 1,440 / 960: Vesper zh 1,577 / 2,999, ja 1,441 /
  2,986; a second drag 0).
- **junction-summary-overtaken-at-start** (6, lead; r14-6 REVIEW) — AsyncLoader drops a superseded result, so a
  working-tree callback during the first full summary restarts it: with a log appended every 0.4–1 s the first summary
  lands at 0.8–1.3 s (1.3–2.1 s on 2 cores) after 2–4 dropped loads, its remote/for-each-ref/rev-parse/describe run 3–4
  times; on a slower machine it can be overtaken as long as callbacks keep coming (round 13's CI failure). Coalescing
  measured worse (Examined).
  Round 18 (r18-6): unchanged (1fbacc51 adds an index print to the shared status only).
  Round 19 (r19-6): unchanged.
  Round 20 (r20-6): unchanged (AsyncLoader untouched).
- **vesper-local-waiting-text** (6, wording, optional; round 14 step 6, 4c6b3658) — a slow local folder's waiting block
  reads "Connecting to C:" (the share/server text); it could read "Loading <folder>" for a local folder, which also
  changes what the Ctrl+Shift+N review state shows and the test that checks it. The user's call; not perf.
  Round 18 (r18-6): unchanged.
  Round 19 (r19-6): unchanged.
  Round 20 (r20-6): unchanged (Pane.cs:1194).
- **vk-instance-extensions-once** (3; fix when Vulkan Init is next touched) — `HasInstanceExtension`
  (SdlVulkanHost.cs:532) enumerates on every call (8 `vkEnumerateInstanceExtensionProperties` calls at Init): one shared
  list saves 7.1–7.4 ms of start-up, below the 10 ms bar.
  Round 18 (r18-3): unchanged; may ride with step 12 as its own commit.
  Round 19 (r19-3): unchanged; step 4 need not touch Init.
  Round 20 (r20-3): unchanged (SdlVulkanHost.cs:532; 7.1–7.4 ms); rides with step 4 only if Init is touched.
  Round 22 (r22-3): unchanged, 7.1–7.4 ms, below the bar.
- **junction-colours-before-rows-route-a** (6; question 70's (a), not built) — after step 4 (d97b361e) a first file visit
  in Junction's Commit view still costs 2 builds and 2 frames, 492–570 KB against a revisit's 362–393 KB; holding the
  first frame until short colours land would make it a revisit (−25…−32 %, 1 frame) with the diff shown later by the
  tokenize's time. Re-ask only if a survey shows the difference matters to a user.
  Round 18 (r18-6): no new number; not re-asked.
  Round 19 (r19-6): no new number.
  Round 20 (r20-6): unchanged.
  Round 21 (r21-6, r21-8): a Changes Down onto a file has the same shape: 2 builds and 2 frames a key, 271–324 KB on
  the UI thread; updating the rows' spans in place when the colours land would save about 200 KB a Down (measure first).
- **junction-files-first-open** (6, lead; r17-8, r17-6) — Junction's Files view first open: 3,806 KB, 3 frames, 3 builds
  (its loading states), once a session.
  Round 18 (r18-8): unchanged, once a session (3,841 KB, 5 frames).
  Round 19 (r19-6, r19-8): unchanged, once a session (clean jrepo 4,022 KB, 5 frames).
  Round 20 (r20-6): real window 4,082 KB on the UI thread, 3 builds, 211 made, once a session; headless 479–511 KB. Low.
  Round 22 (r22-8): 4,680 KB, 3 frames, 3 builds, once a session (round 20: 4,082). Low.
- **aperture-signin-user-message** (app bug, not perf; r17-8) — with an API key on a server with several users,
  `ApertureFailure.UserMessage` drops the "name the user to browse as" detail the sign-in returns (question 71).
  Round 18 (r18-8): still reproduces (ApertureResult.cs:46: NotFound reads "That is no longer on <host>").
  Round 19 (r19-8): still reproduces (ApertureResult.cs:46).
  Round 20 (r20-8): still reproduces (ApertureResult.cs:46).
- **painting-controls-paint-bounds** (2; r18-2, round 17 step 6's optional part) — Dropdown, Checkbox, RadioButton,
  ToggleSwitch, ProgressBar, Spinner, the pickers, Calendar and Expander's part still report no paint bounds, so a faded
  ancestor of one is window-sized; no app fades one (r18-2 checked every `Opacity` in `apps/*`; the NumericUpDown case
  is step 11 (a)). A candidate only when an app does.
  Round 19 (r19-2): unchanged; all 9 `Opacity` calls in apps re-checked, none new; 0 unbounded layers in every walk.
  Round 20 (r20-2): still not worth building for apps (9 `.Opacity(` calls, none new; no app fades a dialog). New:
  29f7c2ce makes a disabled `ToggleSwitch` fade itself through `RenderOpacity` at 0.45 with `PaintBounds => null`, a
  window-sized layer every frame it shows (headless 1440×900 at 150 %: 1 switch 2.92 Mpx a frame, 6 switches 17.5 Mpx;
  on GL Skia keeps the texture for the window's life). Only Vesper uses ToggleSwitch, never disabled. If a piece is
  built first, ToggleSwitch's own bounds (track, 3 px ring, label ink) is the small one.
- **reconcile-keyed-match-alloc** (6, framework lead; r18b8) — matching children by key allocates a Dictionary and a
  List (~0.3 KB) per patched container (seen in step 8 when a data rebuild matches waiting picture boxes by key). A
  pooled or small-count path could take it off every keyed patch. For the next survey.
  Round 19 (r19-6, r19-4): low (a History Down's keyed matches 1.13 KB, 7.6 %; expert 1's 1.7 KB `Dictionary` is this).
  A no-pool shape for 8 children or fewer: a linear key scan, matches written into the incoming snapshot, no List and no
  final `ToArray` (a `[ThreadStatic]` pool breaks under `Patch`'s recursion). Ride with the next TreeDiffer change.
  Round 20 (r20-6): still under 10 % of an action (History Down 1.13 of 14.9 KB; Vesper Tab 1.20 of 16.0; Aperture
  0.84–1.75 of 13–48); ride with the next TreeDiffer change.
- **part-place-stale-double-build** (6, framework lead; r18b9) — `Part.Place(stale: true)` on a part with no host builds
  it twice (once in `Mount()`, again for the stale flag); Aperture's title bar and rail likely do this at start-up. For
  the next survey.
  Round 19 (r19-6): confirmed, below every bar (start builds: title bar 2 → 1, rail 3 → 2, doors 17 → 13; −32.5 KB once
  a session). Fix when `Part` is next touched.
  Round 20 (r20-6): Part.cs unchanged; low.
- **f16-two-images-drag-hang** (3, lead; round 19 step 10b) — with 2 images on the F16 swapchain,
  `VulkanProbeTests.ADrag_OverAllocatesTheSwapchain_AndItsEndRebuildsItExact(f16-mailbox)` hung (the test killed the
  probe after 60 s; it passes in ~940 ms at 3 images, four earlier runs), with no driver event; not repeated. Reel's own
  timer drags at 2 images did not hang. F16 keeps 3 images; a later 2-image attempt on F16 starts by understanding this
  hang (the probe's back-to-back drag, drag back and move). Change saved as `r19b10b\change-f16-two-images.patch` in
  session e91920b9's scratchpad.
  Round 20 (r20-3): unchanged lead, not run; no main commit touched the F16 image count.
- **a11y-canvas-text-notify-patch** (7, low; r19-7 Candidate 3) — `CanvasElement.NotifyTextSourceChanged` with an app's
  (non-versioned) source marks the whole a11y tree property-dirty: with a reader +52.3 KB a scroll step beside 600
  labels (O(window elements)). Route it through the per-element text patch (`_a11yTextChanged`). No app uses canvas text
  lines yet (449de589): a candidate when one does.
  Round 20 (r20-7): unchanged; no app calls NotifyTextSourceChanged.
- **mnemonics-to-readers** (7, not perf; r19-7) — 559aeffb's `&` mnemonics are not exposed as a UIA AccessKey or an
  AT-SPI key binding, for menu items or buttons. No app uses `UseMnemonic`: ask the user when one does.
  Round 20 (r20-7): unchanged; no app uses UseMnemonic.
- **scratch-fixtures-thinned** (environment; r19-3, r19-8) — files in older sessions' scratchpads under `%TEMP%`
  disappear: round 14's `r14-gl-vulkan\jrepo` has 3,049 of 3,355 tracked files deleted and round 18's
  `r18-apps\fx\jrepo` 694 (older publishes lost their DLLs, r18-8); likely a Windows temporary-files cleanup. Agents
  reset a fixture copy with `git reset --hard HEAD` and re-publish rather than reuse.
  Round 20 (r20-4): still true (`r19-apps\fx\jrepo` has 1,881 of 3,355 files; `r19-dotnet\fx\jrepo` is whole); a `git
  archive` base in your own folder builds with `EnableSourceLink=false`.
  Round 21 (r21-3, r21-8): round 19's `r19-apps\fx\jrepo` lost 845 of 2,726 tracked files; round 20's is whole. `git
  clone --no-hardlinks <fixture> <folder>` gives a whole working copy from the object store.
- **grid-tableview-keeps-rows** (6, with 1; outside lead, the grid comparison 2026-11-24: commit 60b5c233 on
  claude/grid-comparison, local, parent cd151899 on a92f1c4f; `samples/HultUI.Samples.GridComparison/results/2026-11-24-plan17-leads.md`,
  `results/2026-11-23-merged.md`, `Targets.cs`, the README) — `TableView.Body` builds its
  rows with the one-argument `.RenderWith(Row)` (TableView.Render.cs:77), the plain `ItemTemplate`, so every rebuild of
  its owner makes every visible row again (VirtualListElement.cs:2133–2144); the two-argument row template keeps
  unchanged rows and moves rows with their items (`KeepsRows`, `_moving`). Record-only, 10,000 / 100,000 rows × 12
  columns: insert/remove burst `TableView` 518 / 573 µs against FerroUI with cell text 315 / 363 (1.6×); move burst 461
  / 517 against 190 / 257 (2.0–2.4×); the bare `VirtualList` 208 / 233 and 177 / 216. Likely fix: `TableView` uses the
  row template and tells its list itself (`InvalidateRows`) when its columns change (width, order, hidden). Settle
  first: the harness's edits call `_grid.Changed()` (`TableView`) and `List.InvalidateRows()` (bare list), so the bare
  list's figure may be the port's own "drop every row"; measure an `Items` patch too. Real app: no app uses `TableView`,
  but Junction's Blame (`l => BlameRow(l, content, runStart…)`, JunctionApp.Blame.cs) and Vesper's Rename preview
  (`RenderWith(RenameRow)`, CommanderApp.Rename.cs:290) use the plain template the same way — unmeasured (Rename's rows
  may change every keystroke anyway). Optional second half: the recycle pool discards the row it takes
  (VirtualListElement.cs:1885); patching onto it with `TreeDiffer.TryPatch`, as keyed rows are (:1917), could save
  mount, style and text layout — unmeasured. Not a candidate: the first row-scroll and forced-layout "losses" were a
  port error; with `MarkLayoutDirty` (`GRID_INVALIDATE=measure`) `TableView` takes 96 µs against FerroUI's 196 on row
  scrolls and 57 against 85 on forced layouts.
  Round 20 (r20-6, r20-1): the real-app half is step 6 (Junction's Blame). Framework half: TableView with nothing
  changed 840.4 → 60.2 KB an owner build (927 → 52 made), one item replaced 920.6 → 162.9 KB; an owner rebuild at 12 /
  50 / 200 columns costs 775 KB / 3.1 MB / 12.4 MB (852 / 3,436 / 13,636 made). It needs `InvalidateRows` when columns
  change (Frozen too); build it before column virtualization (the two multiply). Keep waiting until an app adopts
  TableView.
- **grid-tableview-column-virtualization** (1, with 7 for readers and 8 for apps; outside lead, the grid comparison
  2026-11-24, the same commit 60b5c233) — `TableView.Row` and `Header()` build a cell for every column (TableView.Render.cs:86, :35).
  Record-only: 1-px sideways scroll, 200 columns, `TableView` 100 µs against 30 for the comparison's bare list with
  hand-made column virtualization (FerroUI with text 102); far-column jump, 1,000 columns, 269 against 92 (FerroUI 402);
  detach/reattach, 50 columns, 737 against 84 (FerroUI 1,638). The gap is to HultUI's own list, not to FerroUI. Method
  in the comparison's `VirtualListTarget` (Targets.cs): column edges kept, binary-search the first and last column in
  view, build only those cells at their offset, rebuild rows only when that range changes. Hard parts: Auto-width
  columns (leave out or measure once), the header in step, focus in a cell that scrolls out, a reader's table navigation
  still reaching every cell (7). Real app: none (no app uses `TableView`): a scaling argument only. No public API
  without asking.
  Round 20 (r20-1): rank it when the first app ships a table over about 25 columns. TableView.List, 10,000 rows, 90 px
  columns: a vertical notch 43 / 169 / 623 KB at 12 / 50 / 200 columns (35 / 141 / 561 made), 810 / 2,060 / 6,732
  elements rendered a frame though about 14 columns show; a sideways notch already free (0.11–0.17 KB, 0 made).
- **vesper-nav-bounds-raises** (7, lead; r20-7) — with a reader-like client a Vesper 151 ↔ 191 navigation still raises
  12 BoundingRect events, 46 % of the 26 raises left after round 19's step 10; 1,784 of its ~2,000 UI-thread calls
  happen inside raises (about 69 a raise). Which nodes raise was not traced. It costs only while a client listens for
  BoundingRect. Trace first.
  Round 21 (r21-7): traced: the 12 BoundingRect a leg come from the left pane's path trail (crumbs and two '/' labels)
  and the footer label; the 9–10 Name from crumbs renamed by index. Keying crumbs by path segment (app) would roughly
  halve the 22 raises. Low: a discrete action.
- **a11y-atspi-renames-unfetched** (7, lead; r20-7) — 6af9bd17's rule (no Name raise for an item no client was given) is
  UIA only: on Linux `EmitPropertyChange` (LinuxAccessibilityBridge.cs:788–947) still sends accessible-name for every
  renamed row with an object, about 153 signals a Vesper 151 ↔ 191 navigation. A caching client holds every row's name,
  so carrying the rule over needs proof of what Orca caches (no desktop Orca here).
- **a11y-atspi-textinput-value-walk** (7, lead; r20b10) — each AT-SPI keystroke in a TextInput still walks the whole
  bridge (115 / 185 / 442 µs a key at 103 / 503 / 2,003 nodes, headless): `ApplyPatchedProperties` hands a text-source
  Value to `ApplyChanges`. Setting the Value in place when `AtSpiAccessible.KeepsValue` holds would make it O(1). Small;
  Linux bridge; for the next survey to rank.
- **a11y-tab-selection-patch** (7; r21-7 Candidate 3) — a Tab's IsSelected takes the own-selection patch as ListItem
  and Button do: with step 5's announce change, a Right switch 23.5 → 10.6 KB, a click 30.5 → 17.5, a close 42.1 →
  30.8, trees 1 → 0, same raises. No app shows a Tabs strip: build when one does. The comment near Window.cs:6685
  excludes Tab on purpose and A11yLeafPatchTests uses a Tab as its non-item role. Small; framework.
- **a11y-text-view-node-bytes** (7, lead; r21-7) — Junction's Files and Changes view switches cost about 0.7–1 KB of
  a11y phase a node in a real window (Files 140 KB for 207 nodes) against about 0.1 KB headless: trace which nodes
  carry the bytes (likely long Name strings from the real repository's preview and diff text) before ranking.
- **text-junction-changes-walk-allocs** (5, large; r21-8, r21-6) — a Changes Down onto a file costs 3.5 MB on all
  threads in a real window (a dirty tree, 21 files over 300 lines): the worker's TextMateSharp colour walk about 2.6
  MB (StateStack, Onigwrap results, Int32[] tokens), 3.2–6.6 KB a line walked; a deleted file 4.1 MB, one big file
  23.5 MB. The walk already shares the prefix and takes converged lines (round 9). Only a patched or vendored
  TextMateSharp could pool it; worker gen-0 only. Low.

- **junction-row-menu-panels-keyboard** (question 90: (a), the rest; not perf) — after the sidebar (round 21's step
  12), give the Remotes, Reflog, Submodules, Worktrees and merge-request panels and the blame lines a keyboard model
  (a focusable list with a cursor) when each is next touched, each its own commit with tests (user, 2026-12-06).
  Round 22 (r22-6): cheapest first: Reflog, then Remotes, Submodules and Worktrees; Blame by a VirtualList
  selection; merge requests last.

- **a11y-reader-check-r21-findings** (7, lead, with 8; the user's question 88 check, 2026-12-07) — what Narrator
  and NVDA showed on main c66b655b: (1) a menu closed by a click outside it (light-dismiss, abaf66d1; Fluent's menu
  bar, Junction's file menu) leaves Narrator's highlight rectangle where the item was: the reader's focus is not
  moved back (Escape does move it) — move it to what holds the keyboard focus, and check the menu-closed event; (2) in an
  empty single-line TextInput (Meridian's URL, Aperture's search) the first typed character is followed by "new
  line" in both readers (not after clearing and typing again), and End reads "new line" in Narrator ("blank" in
  NVDA): the text pattern seems to expose a line end in a one-line field; compare with a native single-line edit;
  (3) Narrator says "Menu bar, menu bar" (the bar's name equals its type: give
  it no name or the app's). Password fields: Narrator "hidden" a key typed, nothing on Backspace; NVDA "star"
  typed, "hidden" erased; compare Backspace with a native password box. Part D (Junction): (4) the lists of
  composite rows are named by a Pane (Narrator "Files pane", "Files changed pane", "Changes pane"), so NVDA,
  which skips panes, says no list name on entry (it says "History list" for History): give the node the list's
  or tree's type; (5) NVDA says "level 1" on every Files row, however deep: give a row its depth (UIA Level,
  AT-SPI level) and a folder row its expanded state; (6) Changes rows read the status letter first ("U, <name>"):
  name first and the status as a word ("untracked", "modified"); (7) the sidebar's selection marks the active
  repository, not the cursor, so NVDA says "unselected" on every other row as the cursor moves (Narrator "selected"
  on the active one): say the active repository another way (its name or a current state) and drop the selection
  noise; (8) the sidebar is one flat set ("1 of 155" across workspaces and repositories): a tree (workspace, then
  its repositories with their own count) would say where a repository is — weigh it. Rank in round 22's survey.
  Round 22 (r22-7, r22-8): findings 1, 2 and 3 → step 10; 4, 6, 7 and 8 → step 11; 5 → a11y-row-level;
  passwords → step 10 (e). By how often a user meets them (r22-8): (2) highest; (4), (6), (5) high; (7), (8)
  medium; (1) low; passwords low; (3) lowest (no app uses MenuBar).

- **aperture-root-marks-unhandled-keys** (6, lead; r21b4) — after 2fb3d10d a key nothing acts on (a letter on a card)
  still draws a frame through the root's `MarkPaintDirty()` in `OnRootKeyDown` (10 presses, 10 frames). Marking only
  the keys `HandleKeyDown` acts on needs an audit of the player's and browse's key paths first. Small–medium; app.

- **junction-sidebar-keyboard-followups** (7 with 8; r21b12) — after 5afb6092: Junction has no F6 binding between
  panes; the collapsed rail has no keyboard model; the section "+" buttons are not Tab stops (the palette covers
  them); Enter on a row is silent to readers (no focus change, the selection flip not announced); repo row names say
  no dirty/ahead/behind state; Tab into the sidebar does not scroll the cursor row into view; the shortcuts pane
  lists no sidebar keys; a focus-only client's cost is unmeasured. A click on a repo row leaves the focus on it, so
  arrows walk the sidebar: the user confirmed it "feels correct" (2026-12-07). Small each; app.
  Round 22 (r22-7, r22-8): unchanged since 5afb6092; rank with step 11 (c) and (d).

- **junction-files-down-preview-builds** (6, measure first; r22-8 Candidate 5) — 30 Files Downs gave 28 view builds,
  about 101 KB a Down (17.9 KB input + 83 KB frame), as each preview landed (23.3 MB on all threads). Expected: a
  landing builds only the preview.

- **aperture-sheet-loh-gen2** (4, low; r22-8 Candidate 6) — `PosterCache.cs:437` reads each sheet with
  `ReadAsByteArrayAsync`, then copies it into an `SKData`: about 16 MB of large-object arrays and 3 gen2 collections a
  scrub pass (0 in the rest of the walk). Read into the `SKData` once; the managed heap is 3–4 MB, so each collection
  is small.

- **aperture-player-memory** (3 with 8, measure first; a cache size needs the user; r22-8 Candidate 7) — 1080p SDR
  over the LAN with nvdec: +576 MB GPU local, +931 MB private; the demux thread woke 26,523 times in 8 s filling mpv's
  default cache (no `demuxer-max-bytes`: 150 MiB forward, 50 MiB back); 40 s after leaving, +78 MB native private over
  the item page. Measure what each part is before asking about a size.

- **aperture-downloads-lazy-start** (4, medium; r22-4 Candidate 5) — Program.cs:79 builds the downloads stack at
  launch (queue, HttpClient, NetworkChange subscriptions) for everyone: AOT +0.37 MB at the first frame, +26 handles,
  +1–1.9 MB private; JIT +118–126 KB retained. Below the bars; it must fit resuming interrupted downloads at start, and
  the catalog must still be read for the "downloaded" marks.

- **text-input-remeasure-fixed-basis** (5, low, CPU only; r22-5 Candidate 2) — 383eceb3's
  `RemeasureIfValueWidthChanged` costs a field with no Width one layout pass a key (Meridian's URL: 19 ComputeLayout,
  148 leaf measures, 0 bytes; about 27 app fields have no Width). Skip it only where the main size cannot depend on
  the content (Width set, or a definite basis and an explicit MinWidth): a flex item's automatic minimum width is
  content-based. Time it first.

- **vk-disposed-texture-purge** (2 with 3, lead; r22b3) — on Vulkan the after-submit cut (`DisposedImagePurge`) runs
  only when a drawn `SkiaImageSource` is disposed. A picture texture that `SkiaRenderContext.EndFrame` disposes when
  its source leaves the screen (Aperture's player picture after Back, 6.5 MB at 1920×804) stays as a Skia spare until
  the 30 s rest purge, and an app frame about every 30 s pushes that purge back, so a short run never sees it. Count
  those disposals for the cut too. The mpv GPU path probably does not use it. Small; framework.

- **junction-stage-refs-generation** (6, lead; r22b4) — a stage still moves the refs generation, so the summary
  reads branches, version and remotes again, which a stage cannot change. Bumping only the data generation, as the
  working-tree watcher event does, could save more of a stage's 284 KB (real window) and its all-thread 2.8 MB.
  Unmeasured. Small; app.



- **layout-image-ratio-row-and-wrapper** (1; r22b21) — step 21 fixed an image's ratio floor in a column only. In a
  row an image given a height has no ratio floor and falls back to its pixel width (a 176×99 image is 352×99 at 200 %,
  88×99 at 50 %, in a row with no room); a wrapper's floor in a short column takes an image's pixel height (a card
  around a 176×99 image is 184×198). No app hits either today (probe `r22b21\row-probe.txt`). A correctness bug, a
  pixel change where it hits: ask the user before building. Small; framework.

- **junction-branch-row-cost** (6, with 8; r22b8) — remaking one Branches row costs about 31 KB (the row template's
  own cost), so after step 8 a key that remakes the old pick's row, or scrolls new rows in (20–29 KB each), is the
  rest of a step's cost; most steps are 0.3–0.9 KB. Unmeasured below the row; small–medium; app.

- **meridian-response-scroll-after-switch** (6, with 8; r22b9) — after step 9 the response body gets its selection
  back across the layout switch, but not its scroll offset (it goes to the top, as before step 9), so the restored
  selection can sit below the visible part. An app bug; small; app.

- **a11y-atspi-row-place-cost** (7; r22b10) — step 10 (d) works out each composite row's place for every bridge, but
  AT-SPI gives no posinset or setsize on any node, so Linux pays about 0.3 KB a key for nothing (command palette Down
  12.5 → 12.8 KB); limit it to the UIA bridge, as the builder already does for Android's long press. Or give AT-SPI
  the place too (Orca counts only the rows on screen today). Small; framework.
- **a11y-tree-row-level-api** (7; r22b10) — tree rows get their place in the whole list, not among their siblings;
  a level (and a place among siblings) needs a new public property. Question 107: (a), the user approved the public
  API (2026-12-18): round 23 builds it (UIA Level, PositionInSet, SizeOfSet; what AT-SPI and Android offer) and
  Junction's Files tree uses it; plan 24's VM hears "level 2" and the place among siblings.
- **a11y-text-units-format-move** (7; r22b10) — UiaTextProvider treats Format as Word, where EDIT gives the whole
  text, and a backward Move reports +1 where EDIT reports −1. Small; framework.

- **junction-commit-file-row** (7, with 8; r22b11) — after step 11 the Commit view's file row is still a Button
  "M x.txt" (Changes' rows now say "x.txt, modified, 1 added, 1 removed" as tree items); give it the same name and
  role. Small; app.
- **a11y-accelerator-key-api** (7; r22b11) — step 11 (f) took the key hint out of icon buttons' names, so it now has
  nowhere to go: UIA's AcceleratorKey (and AT-SPI's key binding) would carry it, which needs a public property. Ask the
  user before building (public API).

- **junction-wrapped-diff-resize-heights** (1, with 8; r22b14) — Junction's `RebuildDiffHeights` measures every
  wrapped diff row on each width step: a 4,143-line wrapped diff costs 87 KB and 4.6–6.7 ms a step, the heights 80 KB
  and 1.1 ms of it (about 1,000 measures); 8,286 lines 104–112 KB, heights 96 KB and 1.5 ms. Past the churn bar, but
  about 1/35 of Vesper's before step 14; review cards, split sides and change navigation each need the top-line
  anchor (step 14's `WrappedRowIndex` is the pattern). Medium; app.
- **vesper-compare-wrapped-resize-heights** (1; r22b14) — Vesper's compare view (`CommanderApp.Diff.cs`
  `RebuildDiffHeights`) has the same every-row pattern as the reader before step 14; untouched. Measure first.

- **media-terminal-webview-window-close** (4; r22b16) — VideoElement, TerminalElement and WebViewElement stop their
  work on `IsHosted` checks, so they miss a window's close (a closed window keeps its host); VideoElement is told on an
  overlay's close and SetRoot only while it holds a frame-rate or display-awake claim. Step 16's
  `IWindowClaimHost.TellWhenGone` is the pattern. Measure first (a second window with a video, a terminal or a web view,
  closed: trees alive, wakes a second, threads). Small; framework.

- **junction-commit-diff-click-bytes** (8, with 6; r22b17) — a click on a code label in Junction's Commit diff (a
  40-line diff) allocates about 407–442 KB with no reader, and a click on a Changes code line (it stages the line)
  about 309 KB; a focus move should cost a few KB. Find which pass allocates (a view build, a diff re-render, the
  staging write). Measure first; app.

- **a11y-list-header-rows-counted** (7, with 8; r22b24a) — after step 24 (a) only a VirtualList's sticky rows start
  a section, so lists whose headers are plain rows still count them in a row's place: Junction's Commit file list
  (its "N FILES CHANGED" row: rows read "of N+1"), Meridian's Discovery map group headings, diff hunk headers. Each
  needs its header made a sticky row (a pixel change) or a public way to mark a header row; and a group node per
  section (a reader hears the section's name as the focus enters it) changes the tree's shape. Ask before building.
  Heard 2026-12-18 (step 24's re-hear): from the last staged row to the first unstaged one neither reader says the
  section changed; only the count starts again (both rows say "modified").

- **a11y-atspi-menubar-keybinding** (7; r22b24bcd) — on AT-SPI a MenuBar title's key binding is "" where GTK's
  gives "<Alt>f"; the Windows bridge has the mnemonic as AccessKey since step 24 (c) (`MenuBarItem.Mnemonic`, an
  internal node field). Give the AT-SPI Action interface's key binding the same mnemonic. Small; framework; no API.

## Landed

Rounds 21 and 22 (round 21's rows, which round 22's survey reviewed, move to the archive at round 23's survey). Rounds 1–20 are in
[the archive](17-performance-team-ledger-archive.md#landed-rounds-14) ([round 5](17-performance-team-ledger-archive.md#landed-round-5),
[round 6](17-performance-team-ledger-archive.md#landed-round-6), [round 7](17-performance-team-ledger-archive.md#landed-round-7),
[round 8](17-performance-team-ledger-archive.md#landed-round-8), [round 9](17-performance-team-ledger-archive.md#landed-round-9),
[round 10](17-performance-team-ledger-archive.md#landed-round-10), [round 11](17-performance-team-ledger-archive.md#landed-round-11),
[round 12](17-performance-team-ledger-archive.md#landed-round-12), [round 13](17-performance-team-ledger-archive.md#landed-round-13),
[round 14](17-performance-team-ledger-archive.md#landed-round-14), [round 15](17-performance-team-ledger-archive.md#landed-round-15),
[round 16](17-performance-team-ledger-archive.md#landed-round-16), [round 17](17-performance-team-ledger-archive.md#landed-round-17),
[round 18](17-performance-team-ledger-archive.md#landed-round-18), [round 19](17-performance-team-ledger-archive.md#landed-round-19),
[round 20](17-performance-team-ledger-archive.md#landed-round-20)).

| Round | Commit | Candidate | Before → after |
|---|---|---|---|
| 21 | b1ee48fa, 4aaa75ee | painting-aperture-trickplay-sheets (2, with 8) | The scrubber preview keeps the 2 sheets it asked for last (`KeepSheet`, dropping the oldest with `PosterCache.Drop`) and `StopPlayback` drops them all (`DropSheets`), also when the next item starts. Real server, headless JIT, a 149-minute film (9 sheets of 3,200×1,440, 17.6 MB each), 2 runs each: after a sweep 29 → 22 entries, sheets 158.2 → 35.2 MB, private 206–208 → 85–90 MB; after leaving (3 s + GC) sheets 158.2 → 0 MB, private 202–204 → 48–49 MB; a sweep back downloads 0 → 7–9 sheets, 34 ms median a sheet. Fake library: held 219.7 → 43.9 MiB, private after leaving 255.9 → 36.6 MiB. step-ab (JIT, 2 pairs): no row slower in both pairs, no allocKB moved, A/A 0 slower; the suite does not reach Aperture. Two Aperture.Tests cases (Suite scenario (h)) fail with either half reversed. Real-window GPU textures not measured. Two, not three: the fewest that never drops a sheet on screen. docs/MEDIA.md says to keep the last two sheets. |
| 21 | cb759457, 812d4308, 08ef9e2f | reactivity-junction-selection-view-only (a) + reactivity-junction-list-down-builds (b) (6) | (a) History's row clicks and Ctrl+Space, Branches' row click, Right/Left, folder toggles and a11y activate, and Tags' steps and folder clicks call `RerenderView()`: chrome part builds 10 → 0 a key, frames equal to a full build. Headless JIT (jrepo, 1,000 commits) KB a key: History click 165.4 → 54.8 (made 105 → 6), Ctrl/Shift+click 351.9 → 242.5 / 351.8 → 240.3, Ctrl+Space 296.6 → 185.6, Branches click 251.3 → 140.7, Right/Left 149.4 → 38.5, folder click 397.9 → 248.7 (builds 2 → 1), a11y activate 392.2 → 170.0, Tags Right/Left 144.7 → 33.9; real window (AOT, 4K, 4 alternated launches) Ctrl+Space 337.3 → 208.5, Branches Right/Left 168.4 → 39.7, folder 402.4 → 234.0, Tags Right/Left 163.8 → 35.1. (b) A plain step sets the live list's `SelectedIndex` and scroll, as Files does, when the list is on screen and something holds the focus: History Down 13.9 → 0.5 (real 14.8 → 2.2), Tags Down 34.0 → 0.2 (real 35.3 → 0.2), Branches Down 45.9 → 36.3 (3 of 4 Downs cross a folder and still build); reader events, focus, scroll, selection and frames identical over 22 keys (builds 22 → 4). step-ab (JIT, 2 pairs): no allocKB moved, the same 2 RowHeights rows slower in the A/A pair; the suite does not reach Junction. Tests in ChromePartTests (each fails with its change reversed); Junction.Tests 1,265/1,265 on Windows and Fedora. Still on `MarkDirty()` (rare, out of scope): search Escape, ClearBranchCompare, SetRefTreeView, ToggleInclude. docs/REACTIVITY.md: prefer `RerenderView()` from a handler. |
| 21 | c45c7e95, 44dbbebb, 55e8029e, 0400a60c | reactivity-tab-actions-build-the-pane (6; three commits) | (a) Vesper's `SwitchTab`, `InsertTab`, `CloseTab`, `CloseOtherTabs` and `ToggleTabLock` call `PaneDirty(side)` (parts 12 → 5); (b) Meridian's `OpenRequest` new-tab path and `CloseActiveTab` call `TabDirty()` (parts 4 → 2); (c) Vesper's `UpdateFindResize` calls `MarkViewDirty()` (parts 11 → 0). The rail and title bars read no tab state (checked). KB a key or move, headless JIT / real window AOT 4K (one 119 s hold, idle gate passed, base-after-after-base, sides within 0.1 KB): Vesper Ctrl+T 246.7 → 131.8 / 240.2 → 124.4 (−48 %), Ctrl+Tab 414.5 → 299.6 / 419.7 → 303.7 (−28 %), Ctrl+W 234.0 → 119.1 / 412.9 → 296.9 (−28…−49 %), right pane −50…−52 %; Meridian new tab 178.0 → 143.1 / 173.5 → 139.0 (−20 %), close 158.0 → 123.1 / 150.8 → 116.2 (−23 %), first open −13…−14 %; Vesper Find grip 275.3 → 83.7 a move (−70 %, headless). Frames equal a forced full build at every check. step-ab (JIT, 2 pairs): 0 slower, 0 faster; the suite reaches neither app. One PartTests case each (fail with the changes reversed); Windows Vesper 972 / Meridian 681 pass, Fedora 954 / 681. Left alone: Vesper `OpenPathAsTab` (rare), `SwapPanes` (both panes change). Test notes: Vesper's footer shows free disk space, so compare frames within one run only; `ListingsReady` is set on the first load only (wait on the side's loader `IsLoading`). |
| 21 | 2fb3d10d, 4ec1d25b | reactivity-aperture-pressable-passive (6, from 8) | Cause (not quite the survey's): the arrow keys' cards are not `Pressable`; the passive root `OnRootKeyDown` marked paint for every non-modifier key. Now a cursor key that leaves the cursor where it was (a row's end, the top or bottom shelf, the last card, D-pad Right at a shelf's end) calls `StayedPut()` and the root asks for no frame; `PressOnKey` (Ui.cs) is passive and marks its box when it presses; the rail's `OnRailKey` (D-pad, moves focus only) is passive. Headless JIT 1440×900: a 19-film grid, 50 Downs at the last card 50 → 0 frames, 20 Rights 20 → 0; the Films door 20 Downs 20 → 0; Home bottom shelf 50 Downs 50 → 0, last card 20 Rights 20 → 0, top shelf 20 Ups 20 → 0; moving keys 1 frame a key on both sides, each equal to a full build; menu key, Enter, Space, Tab and Shift+F10 draw and open as before. Bytes equal (9.4 KB); the bar is idle/wake (a frame and a 4K present a no-op key). Real window not measured (survey: 51 frames for 50 Downs). step-ab (JIT, 2 pairs): no row slower, no allocKB moved; the suite references no app. Suite scenario (g) built: `CardKeyFrameTests` (fails with the change or the passive registrations reversed); Aperture.Tests 544 pass on Windows and Fedora. docs/ELEMENTS.md, "A root key handler": leave out the frame for keys the root takes and does nothing with. |
| 21 | b130ca9a, 6fb489a0, 3ac3b29b | a11y-resize-walk-defers-bounds (a) + a11y-announce-no-tree (b) (7) | (a) Within `A11yCoalesceMs` of the last size change a structure walk holds kept nodes' moves (`LayoutRefresh.HoldMoves`, checked in `PlaceInPlace`) and sets `MovesHeld`, which re-arms the trailing refresh at rest; added or remade nodes get their box at once. Real window, NativeAOT Vesper, 540 px narrower and back with a FlaUI client, 2 launches a side (equal counts): BoundingRect events 1,272 → 354, all events 1,316 → 398, UI-thread provider calls 93,320 → 26,028 (−72 %), QIs 103,798 → 28,932, a11y phase 111.5 → 103.6 KB; headless BoundingRect 532 → 110 and 536 → 115. (b) `Announce()` no longer sets `_a11yPropertyDirty`; `NeedsAccessibilityFrame` asks while announcements wait; a source with no node marks a walk. Real window, Junction's own toasts (5, 2 launches a side): trees 1 → 0 a toast, a11y phase 14.1 → 1.2 KB, all threads 159–168 → 143–152 KB, Notifications heard 5/5 both sides; headless toast beside 500 labels 434.4 → 395.5 KB (−9 %), a Tabs move −33 %. One 117.8 s hold, idle gate passed, 0 foreground takes. step-ab (JIT, 2 pairs): noise (the RowHeights rebuild rows, buildMs only; A/A 0), no allocKB moved. Tests: A11yLiveResizeTests and two AnnouncementTests cases, each fails reversed; Windows Headless 2,268, Core 5,370, Vesper 972, Junction 1,265, Meridian 681, Aperture 544 pass; Fedora 23 projects 0 failures. docs/ACCESSIBILITY-PLAN.md updated. Notes: announce from a named or semantic element (a plain Box source costs a walk each time); the real window counts about 70 provider calls an event with a subtree-handler client. |
| 21 | 643f20dd, 8e332aa7 | text-near-multiple-one-prefix (5; was Waiting) | `TextAreaElement.BreakByCount` (now given the style) settles a row near a multiple m whose m-th character is a space, or that has no space before it, with a one-entry `MeasureTextPrefixes(_text, start, m, style)` (null → the search as before); ranges [w_m, (m+1)·adv − 2·slack) when m fits, [(m−1)·adv + 2·slack, w_m) when not. Real window, NativeAOT, Meridian archive first drag at 150 % (one build switched by a probe variable, 2 launches a side alternated, identical within a side, one 51.9 s hold): 72.7 → 63.3 KB a step (−12.9 %), HarfBuzz 5,929 → 4,997, itemized 1,569,215 → 1,205,310, lines searched 6,956 → 6,285, word cache 6,436 → 6,034 KB, UI cycles 11.3–11.7 → 10.9–11.0 M a step; second drag 4.5 KB both. Headless JIT: archive 2/3 px −13.0 %, 1 px −9.0 %, TODO.md −3.7 %, Junction Files −4.7 %, ja/zh/Arabic unchanged. Equality corpus 0 of 50,923,240 rows differ (0 of 3,028,495 at 892 near-multiple widths). step-ab (JIT): no allocKB or shaper calls moved (no suite row hits the path); pair 2's a11y rows read slower against a fast before run, an a11y-filtered rerun 0/0 and A/A 0: noise. `TextAreaBreakByCountTests` pins one 40-character prefix per zone row, both range ends against the full search, and 29 widths measured + 55 taken in the sweep (5 of 8 fail reversed). Core 5,372, Headless 2,268 pass; Fedora CrossPlatform passes. Note: rows the one prefix settles keep wrap ranges, so near-multiple widths in a row reuse rows. |
| 21 | 8931be28, a2810320 | layout-vesper-pan-follows-resize (1; a fix) | `OnWindowResized` leads the unwrapped reader's or compare's pan with the body width it is about to get (`LeadPanWidth`, `LeadBodyWidth` = last width + the window's change); `FollowPan` builds (the pan's own onChanged) only when the clamped offset differs from the one the cells were built at or the scrollbar comes or goes; the body's `OnLayoutChanged` hook now runs unwrapped too and corrects a wrong lead (renames `WrappedBodyLaidOut` → `BodyLaidOut`, `_wrap*` → `_body*`; LAYOUT.md). Headless, 1440×820 at the far right, viewport/max/offset base → fix (each equals a fresh build): reader widened to 1700 1404/541/541 → 1664/281/281, narrowed back 1664/281/281 → 1404/541/541; compare widened 677/1268/1268 → 807/1138/1138, narrowed back 807/1138/1138 → 677/1268/1268 (line end reachable). Fixed frames byte-identical to a fresh build (base differed by 56,920 and 14,249 px); before/after/build PNGs in scratchpad `r21b7\frames\`, shown to the user. Cost: a 4 px step at offset 0 +0.1 KB (lead only, 0 builds); at the far right widening now builds every step as a pan step does, reader 8.77 → 306.7 KB, compare 17.19 → 557.3 KB (step 8 removes it). step-ab (JIT, 2 pairs): no row moved (one a11y allocKB row: the before build was the outlier). `PanResizeTests` (4; each fails reversed); Vesper 976 pass on Windows, 958 on Fedora. |
| 21 | 82899736, 6c0c9ac8 | layout-pan-moves-live-cells (1; question 84: (a)) | HorizontalPan's contract: whatever moves `Offset` (keys, wheel, scrollbar drag, autoscroll, `PanBy`/`PanTo`, `Reset`, a width that clamps or gives back the offset) sets the left margin of every `Cell` content still in a tree and marks it for layout, with no build; `onChanged` runs only when no cell is in a tree; row shapes drop the offset (Junction `DiffRowShape`, Vesper's reader tuple and compare). Public surface unchanged; internal `Element.IsMounted`. Headless per step, KB / made: Junction keys unified 248.6/240 → 5.0/0, split 343.9/334 → 13.9/0; Vesper reader 314.6/317 → 6.0/0, compare 537.5/558 → 9.5/0 (layouts up: the cells are laid out again); far-right 4 px resize Junction 251.5 KB, 1 build, 2 frames → 2.7 KB, 0, 1 (split widening 384 → 35.6), Vesper reader 344 → 2.4, compare 559 → 3.4, builds 1 → 0. Real window (NativeAOT 150 %, ABBA, 2 holds, identical): Junction commit diff wheel 251.9 KB/240 → 8.0/0; Vesper reader wheel 296–311/293 → 8.4, keys 290–312 → 5.8; frames a step equal. Frames equal a full rebuild at 10 checkpoints in each of 4 scenes. Found and fixed a step 7 bug on the way: Vesper's `FollowPan` read `ScrollbarElement.IsHosted`, which a keyless reconcile keeps hosted (a narrowed view lost its scrollbar); it now records what the build chose (`_viewerBarBuilt`/`_diffBarBuilt`), as Junction did. step-ab (JIT, 2 pairs): noise (the RowHeights rows, as A/A). Tests added in HorizontalPanTests (4), HorizontalPanStepTests (2), DiffFrameCountTests, PanStepTests (2), PanResizeTests; PointerFollowTests, DiffRowKeepTests and PanResizeTests' counts updated to the new contract. Windows Core 5,376, Headless 2,270, Vesper 979, Junction 1,266; Fedora CrossPlatform (23 projects) and Junction pass. Docs: `CHANGELOG.md` (new, for apps outside this repo that pan: the user asked), LAYOUT.md, REACTIVITY.md, ELEMENTS.md, HorizontalPan's XML docs. |
| 21 | a74f4408, 3273cff5 | a11y-textinput-caret-geometry (7; question 86: (a)) | A TextInput's text now has geometry: ranges return rectangles on UIA (`GetBoundingRectangles`, TextPattern2 `GetCaretRange`) and AT-SPI (`GetCharacterExtents`, `GetRangeExtents`), and `OffsetAt` works. One x array a value from one `TextCaretXs` call on the shown text, placed at the line's window position minus the field's scroll (predicted with `ScrollToShow`, now shared with Render, since the a11y pass runs first); built on the UI thread only after a reader asks for geometry (the first ask returns no boxes and posts the build). A caret is a zero-width box. Masked fields offer their bullets as text, never the value (question 92). Headless, 68-character URL, bytes a caret key / typed character / Home: no client 192 / 1,952 / 192 unchanged; focus only +8 B; a client reading geometry 852 / 3,032 / 760 (one 4(n+1) B array a typed character, none for caret moves); box = drawn caret at 100 % and 150 %. Real window, Meridian AOT URL field (230 characters, scrolled), FlaUI client: 15 reads over typing, Home, Right, End and Shift+Left, each within 1 px of the drawn caret (100 % only; one monitor attached). step-ab (JIT, 2 pairs): 0 slower, 0 faster, A/A 0. `TextInputCaretGeometryTests` (five reverse-edit checks fail); three masked-field tests updated for bullets as text. Windows Core 5,376, Headless 2,283, Android a11y 94, Linux a11y 105, Meridian 681, Aperture 544, Vesper 979, Junction 1,266; Fedora 23 assemblies 12,631 pass. Docs: ACCESSIBILITY-PLAN.md, design/TALKBACK.md §10, ELEMENTS.md (Masked). |
| 21 | 7fd2735f, af44f027, 4928524a | a11y-composite-row-cursor (7; question 91: (a)) | When a `RowsAreComposite` list holds keyboard focus (or its pane with `TakesAncestorFocus`), the reader's focus is the realized row at `CurrentIndex` (else `SelectedIndex`), kept as the list node's internal `CurrentRow`; a key move patches it in place at the end of the a11y phase (`Window.PatchA11yCurrentRows`), no tree; a row scrolled in gets the event after the layout refresh adds it; a row with no node of its own (Aperture's and Vesper's tile rows) leaves focus on the list; a row with no name is read by its texts in order. Junction's Commit and Changes folder rows are named "src/a, 2 files" (cached per node). Headless, 23 working-tree changes: focus events 0 → 1 a moving key in Files, Commit and Changes; raises Files Down 2 → 4, Changes Down 4.3 → 7.3; trees 0; KB with no client equal on 17 of 18 rows (Changes PageDown +0.05: folder names made once); with UIA Files Down 10.88 → 11.20, Changes Down 119.1 → 120.1. Real window (AOT, guarded): one focus event a key, 1–8 ms after it, the row's name heard (file rows, folder rows with counts). step-ab: no allocKB moved, A/A 0; reruns clean except paint/400 faded icons slower in 2 of 5 pairs (Skia render time, untouched code: watch). `A11yCompositeRowCursorTests` (8, UIA and AT-SPI), `ReaderCursorRowTests`; ViewListFocusTests, RowMenuKeyTests, TreeCursorLiveTests now expect focus on the row; revert and fault checks fail as expected. Windows Core 5,376, Headless 2,291, Android a11y 94, Linux a11y 105, Junction 1,269, Vesper 979, Meridian 681, Aperture 544 (grids unchanged); Fedora cross-platform and Junction pass. Docs: ELEMENTS.md, ACCESSIBILITY-PLAN.md. |
| 21 | 69d4606e, 94d660b8 | junction-wrapped-line-numbers-first-line (8 with 1; question 78: (a)) | Wrapped, a diff row's numbers are right-aligned in their column (`TextAlign.Right`; 38 px unified, 36 px split, less 8 px padding) with their baseline on the code's first line (`WrappedNumberTop`, measured once per code face and size: 13.04 px from the row's top, was 19.24); the unified sign sits on the first line (2 px top margin, was centred). Still labels of the row, no boxes. A one-line wrapped row moves too (right within its column and 6.2 px up), else it would be ragged against taller rows. Wrap off untouched (question 93). Headless, Commit view 1,400x700, generated 112-line file, wrapped: unified build 223.7 → 223.7 KB, 70 → 70 elements, 66 px scroll step 8.5 → 8.5 KB, 76 → 76; split 234.5 → 234.5 KB, 82 → 82, step 14.5 → 14.5 KB, 96 → 96; frame after a scroll equals a fresh build. Unwrapped frames (unified and split, 1.0 and 1.5, dark and light) byte-identical to the base; wrapped, only the number and sign columns change. Readers unchanged (`DiffRowLabel`). step-ab: noise, A/A 0; paint/400 faded icons flat this time. `DiffRowCellTests`: `TheNumbersAndSign_SitWhereTheirColumnsAre` updated, `AWrappedRowsNumbers_AreRightAlignedOnItsFirstLine` new (ink within 2.5 px of the column's right edge, across 9/10 and 99/100, on the first line); revert checks fail as expected. Junction 1,273 on Windows and Fedora. No goldens, no docs. Frames for the user in scratchpad `r21b11\frames\`. |
| 21 | 5afb6092, 9dc3273b | junction-sidebar-row-menu-keyboard (7 with 8; question 90: (a)) | Junction's sidebar (workspace, repo and worktree rows, plus "New worktree" and suggestion rows) is a list named "Workspaces and repositories" with a roving Tab stop on its cursor row (starts on the active repo), after the collapse button and before fetch/pull/push. Up/Down/Home/End/PageUp/PageDown move focus and scroll it into view with 0 builds; Enter or Space clicks (focus kept on the row through the build that follows); Shift+F10 and the Menu key open the row's right-click menu under it (no menu, nothing); under a panel or dialog the keys do nothing. The view's list still takes the focus on start and on a repo switch; the sidebar takes it only from Tab or a click; view digits, Ctrl+K and Alt+Down still work from it. Rows are ListItems (active one selected), action rows Buttons; a cursor move is one focus event; a click is heard on the row (raises 14 → 18). Pixels identical to a72f3d76 but the keyboard-only ring. App only (`JunctionApp.SidebarKeys.cs`), no framework, no public API. Headless Release: sidebar build 97.58 KB / 82 elements before and after; repo switch by click 1 build, 1 frame, 402–404 KB, 423 elements before and after; by Enter 399.3–399.6 KB; a cursor key 0 builds, 1 frame, 0.27 KB with no client, 0.27–0.41 KB with a client (1 focus event, 3 raises); focus-only not measured. step-ab: no change (pair 1's 2 faster and 2 alloc moves also in A/A; pair 2 0/0); paint/400 faded icons min flat (2.28 → 2.28, 2.30 → 2.36), median 3.67 in one pair (render time, untouched code). `SidebarKeyboardTests` (17; full revert fails 16, the kept view-focus rule passes; refocus, Tab-sync and panel-guard reverts fail 2/1/2); JunctionAppHostTests and ChangesListTests now count within their own list. Junction 1,290 on Windows and Fedora. Docs: FOCUS.md, apps/Junction/DESIGN-HANDOVER.md. |
| 22 | fc94c732, 01499da3, 04b2e2ae, f28bb60b | media-scrub-source-leaks-mpv (a) + reel-stills-decoder-threads (b) (3, with 8) | (a) `MpvFrameSource.OpenAsync` closes the previous core before `mpv_create`, under one lock each grab's body holds (a grab re-checks cancellation and the handle inside it); `Dispose` closes on its own foreground thread, so `mpv_terminate_destroy` never runs on the UI thread; `IScrubFrameSource.OpenAsync`'s docs say a second open replaces the first. (b) `vd-lavc-threads=1`. Real window (NativeAOT ReelHost, Vulkan, the 1440p display at 100 %, at rest after a GC; 6 launches, 0 foreground takes), base → (a) → (a)+(b): 8 HEVC files threads 194 → 55 → 38, handles 771 → 622 → 602, working set 414.7 → 265.8 (−36 %) → 252.4 MB, private 663.9 → 529.8 (−20 %) → 513.0 MB, DXGI local 284.3 MB throughout, files held at rest 8 of 8 → only the playing one; y4m, 14 changes: threads 87 → 31, working set 399.9 → 264.5 MB (−34 %), private 622.9 → 492.4 MB (−21 %). Headless, the source alone: base +20 threads, +21 handles, +17 MB a file; (a) flat at one core; after `Dispose` base held 7 files, (a) none. (b) grab time (JIT, 3 alternated pairs): 8-bit HEVC median 3.96 → 3.45 ms, CPU a grab 8.6–9.5 → 5.7–6.4 ms; 10-bit 2.53 → 2.25 ms; threads a stills core 20 → 4 (2 threads: 6, no faster). step-ab (JIT, 2 pairs): noise (the RowHeights rebuild rows, as in A/A); the suite does not reach HultUI.Media.Mpv. `MpvFrameSourceTests` (Backends.Tests, libmpv-gated, so skipped on CI): three opens leave only the last file open, `Dispose` releases it once; fails with the close reversed. Backends 80, Reel 53 (5 skipped) pass in Release. Found on the way: Reel's stills never show (question 100). |
| 22 | 28dcb7ef, 51163f7d | meridian-folder-defaults-per-key (5, with 6; the review objection to 3c7fe85d) | An open tab keeps what it inherits (`RequestTab.Inherited`: headers, auth, chain templates) and works it out again only when its path, its own header names or auth args, the open defaults tabs (one opened, closed, its document replaced or edited: new internal `ReqDocument.Revision`) or a workspace scan (`_workspaceScans`, run by every in-app write and watcher event) changes; the check allocates nothing, and `IsFolderFile` uses the span overload. A send and a run still read the folders fresh, so what goes on the wire is unchanged. Accepted: a `_folder.req` edited outside Meridian shows in the editor when the watcher fires. Headless (expert 6's fixture, UI-thread KB a key, depth 0 / 3): URL 8.08 → 5.04 / 11.97 → 5.13 (−57 %), 400 steady keys 7.06 → 4.02 / 10.95 → 4.11, body 12.85 → 9.81 / 16.74 → 9.90 (−41 %), folder-file stats a key 2 → 0 / 8 → 0; no folder files at depth 3 URL 10.70 → 4.90, body 15.47 → 9.67 (equal to before 3c7fe85d); cost no longer grows with depth; 0 builds, 1 frame a key both sides. Real window (expert 8's NativeAOT host, 1440p at 100 %, a11y off, gate passed, base and change alternated twice, depth 3, 0 foreground takes): URL 12.27 → 5.22 KB a key, key-event time median 0.30 → 0.047 ms; body 18.55 → 11.50 KB, median 0.28 → 0.022 ms; runs of a side identical. step-ab (JIT, 2 pairs): 0 slower, 0 faster, 0 allocKB moved (A/A: the RowHeights rows and two a11y alloc flips, as in step 1); the suite does not reach Meridian. `FolderDefaultsViewTests` (5): typing 3 folders down looks up no folder file (fails reversed: 54 → 252 lookups); one test per invalidation path (watcher write, new `_folder.req`, a defaults tab edited, closed unsaved and saved, own header names and auth, a renamed folder). Meridian.Tests 711 pass, 5 skipped, Release. |
| 22 | bfcea4f6, d67fe23b | painting-aperture-sheets-drop-when-bar-hides (8, with 2) | `WatchPlayback` makes an effect (`_sheetsWatch`) that reads `VideoPlayer.ControlsVisible` and calls `DropSheets()` when the bar hides; disposed in `StopWatchingPlayback`. Real window (expert 2's NativeAOT host, Vulkan, a11y off, the 1440p display; a 149-minute film scrubbed over 9 sheets while paused, then played until the bar hid at 2.84 s; 2 launches a side in 2 alternated holds, gate passed, 0 foreground takes), base → change with the bar hidden: DXGI local 102.23 → 51.86 MB (−49 %), non-local 16.86–40.86 → 16.86 MB, Skia cache 63.42–87.45 → 16.10 MB, private +1 s 242.8–246.5 → 209.0–209.4 MB (−15 %), +5 s 222.5–242.5 → 158.5–158.9 MB (−32 %), working set +5 s 179.4–189.3 → 154.6–154.7 MB (−16 %); after Back at rest local 45.30 → 51.86 MB, private 126–130 → 134 MB: the fake picture's 1920×804 texture (6.5 MB) stays as a spare until the rest purge (a third launch: freed 30 s after the last frame, local back to 45.30), because the Vulkan after-submit cut runs only when a drawn `SkiaImageSource` is disposed, as for any film never scrubbed. Trade-off measured: a re-hover after the hide shows the card after 59 ms and 1 request (base 1 ms, 0). The bar hides with the pointer resting on the track (only a move restarts the timer, as `VideoPreviewTests` pins), so the sheets go then too; a key shows the bar and fetches nothing; paused, nothing drops (a D-pad Back dismissing the bar drops them). step-ab (JIT, 2 pairs): one a11y AT-SPI selection-walk row slower in one pair only (noise; app-only change), no allocKB moved; A/A the RowHeights rows; the suite does not reach Aperture. `TheBarHidingLetsGoOfTheSheets_AndHoveringAgainFetchesOne` (ApertureAppHostTests; fails reversed: 2 sheets held, 0 expected). Aperture.Tests 637 pass, 23 skipped, Release. docs/MEDIA.md: let go of the sheets when `ControlsVisible` goes false. |
| 22 | d1a39556, 0df0a9a0 | reactivity-junction-changes-view-only (6) | `ToggleFocusedChangeSelection` and `RunStaging`'s move call `RerenderView()`; the reload after git answers a stage is a new `RefreshAfterStaging()`: it invalidates the repository as `RefreshAll` does, starts the summary and worktrees loads itself (as the watcher's `Reload` does) and builds only the view; other `RefreshAll` callers and line staging unchanged. The 10 chrome parts (title bar, toolbar, 7 view tabs, sidebar) read only the summary and worktrees loaders among what a stage changes. Headless (expert 6's probe, a clone of `fx\jrepo`, 11 changes, 1400×900, 2 identical runs a side): Ctrl+Space 150.3 → 35.0 KB a key (−77 %), made 123 → 26; a stage or unstage 670.8 → 454.7 KB on the UI thread (−32 %), all threads 3,172.6–3,204.3 → 2,950.3–2,973.6 (−7 %), made 401 → 215, chrome parts 20 → 0, 3 builds / 3 frames both sides; frames equal a forced full build at every checkpoint. Real window (NativeAOT hosts with a chrome-build count, a11y off, 1440×900 on the 1440p desk, one hold, base and change alternated twice, a fresh fixture each launch, gate passed, 0 foreground takes): Ctrl+Space 180.1–180.2 → 40.1 KB (−78 %); a stage click 549.8–565.9 → 284.2 KB on the UI thread (−49 %), all threads 3,146.2–3,243.0 → 2,827.3–2,867.5 (−10 %), 4 builds / 6 frames both sides. step-ab (JIT, 2 pairs): 0 slower, 0 faster; one a11y rich-text row's allocKB flip, undone in A/A (noise); the suite does not reach Junction. ChromePartTests: `ACtrlSpaceOrAStageInChanges_BuildsTheViewAndNoChrome` and `AfterAStageUnstageDiscardOrCommit_TheChromeIsAFullBuild` (a rename splits and joins so the badge goes 2 → 1 → 2; only the Changes tab builds); both fail with the calls or the reload reversed, and time out with the reload's loads removed. Junction.Tests 1,301 pass, 1 skipped, Release. docs/REACTIVITY.md: a view-only reload must start the loads the parts would have started. |
| 22 | 5ff1bc6a, 29b86ce3 | reel-scrubber-stills-via-screenshot-raw (3; question 100: (a)) | `MpvFrameSource` takes the still with `screenshot-raw video` through `mpv_command_ret` (bgr0) and hands it over as a `PixelFrameSink` (Bgrx8888) through a new internal `IScrubStillSource.GrabStillAsync` → `IImageSource` in ScrubPreviewCache.cs; when a source offers it the cache never calls the app's decode; `IScrubFrameSource` unchanged; the public `GrabAsync` now returns a top-down 32-bit BMP of the same pixels instead of a PNG (it returned null with our libmpv). The temp folder, PNG writes and cleanup are gone. Scaled on the stills handle by `vf=lavfi=[scale=w='min(352,iw*sar)':h='trunc(ow/dar/2)*2',setsar=1]:o=[threads=1]` (anamorphic 704×480 → 352×202; without `threads=1` libavfilter added about 22 threads and doubled the grab). Latent bug fixed: the load's own PLAYBACK_RESTART satisfied the first grab's wait, so every still was the previous grab's frame; Open now absorbs the load's restart and each seek is `mpv_command_async` with a reply tag, a grab waiting for its own reply, then the next restart. Step 1's lock, close on a worker and one decoder thread kept; no mpv call on the UI thread. Probe on public API (gated, alternated, 2 pairs), base → change: stills 0/11 → 11/11 on 8-bit HEVC, 10-bit HEVC and a 1280×720 y4m; grab median 3.47 (null) → 4.72 ms, 2.25 (null) → 3.04, 5.92 (null) → 2.60; a still 123,904 B (352×88) / 278,784 B (352×198); threads +8 both sides; y4m with 11 stills held private 21.2 → 31.6–32.3 MB (a full set of 120 is 33.5 MB); 0 decodes. Real window (NativeAOT, guarded, the 1440p desk, one hold, gate passed, 0 foreground takes): stills ready before the sweep 0/11 → 11/11, card asks answered with a still in a 60-step hover sweep 0/63 → 61/63 (11 distinct times); at rest after a GC HEVC threads 39 → 39, private 514.6 → 516.0 MB, working set 257.6 → 274.1 MB; y4m working set 255.9 → 260.8 MB. Card frames from `Window.SaveFrame` in scratchpad `r22b18\frames\` (base: no card; change: the still), sent to the user. step-ab (JIT, 2 pairs): 0 slower, 3 and 2 faster (noise), no allocKB moved; the suite does not reach this code. Tests on a generated y4m whose colour changes each second (`tests/Shared/ColourClip.cs`): two MpvFrameSourceTests (the cache's stills 352×198, each the clip's colour at its time, no decode; the BMP grab), Reel.Tests `TheCardDrawsAStillMpvMadeFromTheFile`; all three fail with the base files and with the restart pairing undone. Backends 82, Reel 54 (5 Linux-only skipped), Media 125 pass, Release; Linux not checked against a libmpv (WSL Fedora has none; Backends there 64 pass, 18 libmpv-gated skipped). docs/MEDIA.md updated. |
| 22 | 5ec3e712, ddccb6be, f44925a0, 4971c56a, 6db1bd5f | aperture-downloads-ticks (4, with 6's measures; four parts) | (a) the catalogue keeps a `StateVersion` that moves on add, remove or a state change, never on bytes; the UI compares it and the queue's wait before copying any record. (b) `IDownloadPlatform.ShowsProgress` (app-internal default member, true); the desktop returns false, so the queue skips `Status()` while bytes move (3.6 / 13.6 / 43.6 KB a call at 17 / 67 / 217 records, 150 calls a 12 s phase → 0); AndroidDownloads does not override it (code read, not run); every platform still hears Idle. (d) a linked token with `CancelAfter(StallTimeout)` covers `SendAsync` up to the headers only, mapped to `DownloadFailure.Network`: a server that never sends headers (StallTimeout 2 s) stayed Running at 0 bytes after 20 s; now fails at 2.0 s, retries at 3.1 s, done at 3.6 s. (c) the film or episode Download button is a `Part` with its own signal, rebuilt only when its state, percent or metered setting changes (at most once a second); a season page builds only for state moves; episode rows show nothing that changes a tick; the film button keeps its place and width (X 349.375, Y 376.709, height 35.29; 172.99 wide at 27 %). Headless JIT probe, fake library, paced fake server at 20 MB/s, records 17 / 67 / 217, base → (a)+(b) → (c): tick handler with no state move Home/grid 5,784 / 22,152 / 72,560 B → 24 → 0, Downloads 5,788 / 22,166 / 72,564 → 28 → 4, season 5,844 / 22,212 / 72,630 → 3,612 / 13,612 / 43,612 → 0, film → 216 (one record copied); UI KB a 12 s phase Home 561 / 1,420 / 4,293 → 535 / 632 / 1,227, grid 884 / 1,652 / 4,407 → 746 / 905 / 1,393, season 2,615 / 3,580 / 6,168 → 1,434 / 1,497 / 1,972, film 1,108 / 1,920 / 4,371 → 330 / 383 / 563; the Downloads page about 4.5 / 17 / 60 MB both sides (its own builds: step 6); worker and other threads at 217 records 311–318 → 208–224 KB/s; builds a second season 2.1–2.2 → 1.06–1.13, film 1.65 → 0.33 plus 17–18 button-only builds in 12 s, Home about 1.0 both sides. Real window not measured. step-ab (JIT, 2 pairs): no allocKB moved; pair 1 flagged text/open a long document +13 %, pair 2 virtual/rebuild beside a 20,000-row list +38 % (different rows: noise; A/A 2 slower, 2 allocKB); the suite does not reach Aperture. Six Aperture.Tests cases (suite scenario (o): Home tick copies nothing, season builds per state move with no notification, film button alone at most once a second and in place, a no-progress platform asked for no status and hears Idle, a never-answering server fails as Network within the deadline and is retried, the desktop shows no progress); each part's revert by reverse edit fails its test(s); Aperture.Tests 643 pass, 23 skipped, Release. |
| 22 | eaf04353, 9144d8c4 | reel-stills-width (3; question 101: (a)) | `ScrubPreviewCache.StillWidth` (the only new public member; 352 when unset) on the cache, since every source, mpv or an app's own, is used through it and it owns the still policy; MpvFrameSource gets the width with each grab through the internal `IScrubStillSource.GrabStillAsync(pos, width, ct)` and changes its `vf` scale only when the width changes; an app's own source reads `StillWidth` in its decode (Reel's `DecodeStill` does). Reel asks ceil(176 × `Window.DisplayScale`) (176 / 264 / 352 at 100 / 150 / 200 %) and again from `Window.Resized` (how a DPI hop arrives); wider: the narrower stills are made again, each old one shown until its replacement lands; narrower: the ones made stay. CHANGELOG.md, MEDIA.md, XML docs. Headless (gated, 2 pairs, JIT Release, Aperture's libmpv), base (352) → 100 % (176) / 150 % (264), 720p y4m: a still 278,784 → 68,992 / 156,288 B; grab median 2.61–2.67 → 2.08–2.18 / 2.22–2.23 ms; a set of 120 31.9 → 7.9 / 17.9 MiB; managed with the set held 32.2 → 8.2 / 18.2 MB; private 54.7–54.9 → 28.9 / 42.5–43.0 MB; an HEVC still (1024×256 clip) 123,904 → 30,976 B, 4.8 → 4.45 ms. Real window (NativeAOT, guarded, one hold, 13 runs, 0 foreground takes, WM_CLOSE, exit 0): managed 32.6 → 8.6 MB at 100 %, → 18.6 at 150 %, unchanged at 200 %; hover sweep 120/120 ready and 60 distinct stills both sides (58 at 200 %); a 1→2 hop took the width 176 → 352, remade the set, the card then drew 352×198. Card frames (`Window.SaveFrame`) in scratchpad `r22b19\frames\` (crops and metrics in `crops\`, `crops.txt`): 150 % and 200 % match base or better; at 100 % slightly softer on a fine checkerboard (mean step 37.0 → 31.3), because the picture lands at fractional device pixels (x 221.555, y 418.709) and `SkiaRenderContext.DrawPixelFrame` does not snap, so a 1:1 still is resampled: question 102. step-ab (2 pairs): pair 1 1 slower, 1 faster; pair 2 3 slower, 2 allocKB rows; no row in both; A/A 1 faster; the suite does not reach this code: noise. Tests: one each in MpvFrameSourceTests (libmpv-gated), ScrubPreviewCacheTests, ReelTests (scale 1.0 asks 176, 2.0 asks 352); reverse-edit checks: width ignored fails the mpv and Reel tests, no remake on a wider width fails all three. Windows Release: Media 125, Backends 83, Reel 56 + 5 Linux-only skipped. **Linux (WSL Fedora, the system libmpv installed for this at the user's request, private D-Bus):** libmpv found, gated tests ran: Backends 83/83 (steps 1, 18 and 19's mpv tests); Reel 61/61 after one first-run failure of `DefaultPlayerTests.AnInstalledReelThatIsNotTheDefault…` (offer null, line 66) that passed 2 of 2 reruns on base and on the change: an existing Linux flake. |
| 22 | 6cbb7cb1, 57742dc0 | aperture-downloads-page-keeps-cards (6, with 4) | `KeptElements<DownloadCardState>` keyed by item id (state: the item, its index, the cursor mark, CardArt, downloaded, display scale), since REACTIVITY.md says new code uses KeptElements and the page rebuilds whole. `DownloadedItems()` re-reads only when `DownloadCatalog.DoneVersion` or `ProgressStore.Version` moved, reusing an unchanged item's instance (`MediaItem`'s lists compare by reference, so a fresh item always made its card again); `Catalog.Unfinished()` copied once a build (each waiting row copied every record to find its place); page sections keyed (otherwise the cards' wrap was patched from the rows list when In progress went away). Headless (idle-gated, alternated, 2 pairs): 60 finished + 10 going a build 839.8 KB, 655 elements → 147.5 KB, 133 (−82 %; the brief's 95 KB: the 60 cards are about 13 KB, the rest the 10 rows, 157.7 → 134.4 KB with no finished ones); 200 + 10 2,410.9 KB, 1,871 → 159.0, 133; a state move (pause one queued) 872.1 KB, 655 made → 193.7, 133, 0 cards; 12 s phase KB a build at 12 / 62 / 212 records 155 / 621 / 2,038 → 67 / 75 / 118 (−56 / −88 / −94 %), elements 132 / 532 / 1,731 → 56 each; UI KB a phase 3.9–4.3k / 16.8–18.0k / 56.9–59.2k → 1.7k / 1.8–2.2k / 3.3–3.5k; builds a second 2.0–2.4 both sides; residual about 0.1–0.25 KB a finished card a build plus one read of all records per finished download. Pixels: 9 `Window.SaveFrame` frames (open, builds, pause, rename, watched, failed, cursor, deletion, rebuild) identical (1440×900); reader tree, tab index, focusable and card boxes identical. Focus: on base a deletion before the focused card patched the focused element into the next card and the cursor moved focus to another element for the same id (a reader heard a focus change); now the same element (also when the last download finishes). Real window not measured. step-ab (2 pairs): pair 1 0/0, pair 2 3 faster (image grid columns, RowHeights rebuilds: noise), no allocKB moved, A/A 6 slower +11–27 %; the suite does not reach Aperture. Tests `ApertureAppHostTests.DownloadCards.cs` (4: no card made and no re-read on progress builds and pause/resume at 60 + 10; rename, fail and delete show; an offline watch shows; focus stays on the same element); reverse-edit checks (TryKeep off, unkeyed card, cache ignoring versions, version bumps reversed) each fail tests; Aperture.Tests 647 pass, 23 skipped, Release. |
| 22 | 06879dc4, 3c0e78e0 | pixel-frame-whole-pixels (2, with 3; question 102: (a)) | `SkiaRenderContext.FrameOnWholePixels`, called from `DrawPixelFrame`: after `ImageFit`, when the drawn size in device pixels is the frame's own within 1/64 px and the canvas matrix only moves and scales uniformly (scale above 0, no skew or perspective), the drawn rect's origin goes to round(s·x + t) (half away from zero, as fills) and its size becomes exactly the frame's; a Cover crop starting between pixels starts on the nearest whole one; every other draw byte-identical; reuses the matrix read text baselines already make. ELEMENTS.md's snapping table gained a row. Draws through it: Reel's stills (every renderer), video frames drawn from pixels (headless, software, Vulkan without GL interop), a WebView's CPU frames (already 1:1, so they snap; its unsnapped `PushClip(box)` may move its outermost column by under a pixel), Aperture's headless video only (trickplay previews are still bitmaps with a crop). Reel in a real Vulkan window (NativeAOT, `Window.SaveFrame`, guarded, 0 foreground takes), the card's picture against the still the app drew (from its `PixelFrameSink`): pixels identical / mean difference a channel / step 19's mean step, base → change: 100 % 0.1 % / 12.59 / 31.3 → 100 % / 0.00 / 34.1; 150 % 3.3 % / 5.69 / 23.5 → 100 % / 0.00 / 24.4; 200 % 2.6 % / 5.98 / 18.9 → 100 % / 0.00 / 20.2 (a second run matched exactly; crops in scratchpad `r22b20\frames\crops\`, `crops.txt`, `compare.txt`). The card's scrim snaps with the same rounding: its 4 px padding stays 4 px on every side (pinned at 100, 125, 150, 200 %). Goldens: none moved (none draws a pixel frame; 16 pass). Cost (raster micro-bench, 50 draws a frame, P-cores, gated, alternated twice, best min a draw): 1:1 176×99 at 100 % 147.2 → 59.6 µs, 264×148 at 150 % 314.5 → 130.0 µs (Skia copies instead of filtering); unsnapped draws unchanged (16×16 → 24×24 8.69 → 8.75 µs, runs 8.69–8.82; 1280×720 → 640×360 1806 → 1803). step-ab (2 pairs): pair 1 3 slower (TableView 10k sort +10/+14 %, RowHeights rebuild and rows-told +37 %) and one a11y allocKB 2 → 2.9, pair 2 nothing, A/A 5 slower 10–15 %: none of those rows draws a pixel frame; the media rows held. `PixelFrameOnWholePixelsTests` (21: a 1-pixel checkerboard drawn 1:1 at fractional offsets comes out pure at four scales, under a fractional scroll, at Reel's probed place, Contain centring and a Cover crop at x 0.5; larger, a pixel wider, smaller, rotated, skewed or uneven scale byte-identical to before); with the snap reverse-edited out the 15 snap cases fail (240 of 240 picture pixels blended), then restored. Release: Rendering.Skia 517 (also 517 on Fedora), Headless 2,559, Media 125, Backends 64, Reel 55, WebView 83, VideoPlayer 3, Aperture 647. Leads: question 104 (GPU frames, still bitmaps); question 103 (the card's box too tall at 150 % and 200 %). |
| 22 | 109f450a, 4b6720b9 | reactivity-vesper-tab-live (6, from 1) | `ShowActivePaneLive` sets each pane's ring, each list's SelectedIndex, the window title and the parts compare (`CompareParts`, split out of MarkViewDirty) on the live elements; the build and the live path share `PaneRing`, `ListSelection` and `PartnerShown`. Still builds: an overlay or full-shell view, the preview, Glow, a drop target, a filter, a navigation still waiting, Brief/Thumbnails, Zebra, a state block, an F3 partner ring that moves. The focus handler posts the same path: a click on the other pane's footer or empty area builds nothing; a row click builds once for its cursor move instead of twice. Per press, 300 files a pane, base → change: headless Tab 16.09 KB, 1 build, 9 made → 1.84, 0, 0; with the reader bridge 16.41, 9 → 2.15, 0; click on the footer 16.55, 9 → 2.56, 0; click on a row 42.03, 2 builds, 25.5 made → 28.22, 1, 16.5; real window (NativeAOT, guarded hold, gate passed, desk read, 0 foreground takes, 20 Tabs, 2 runs each, same to 0.02 KB) 16.02 KB, 9 made → 1.95, 0; from a file with no pair 16.30 → 2.23; reader listening 16.85 → 2.78 (88 focus and 132 name events both sides); partner ring moves (still builds) 29.20, 19 both. A Down costs 1.34 KB (2.47 with the reader); the ~0.6 KB a Tab costs above it is mostly the window title set again. (The survey's 20.4 KB / 11 made came from another setup.) Equality: in every probed state, base and change, the window after the live change, one more, and a Down matched a forced full build (elements: texts, ink, colours, rings, places, selection, scroll, focus; the fresh reader tree; the bridge tree and its focused node; the title; pixels). step-ab (2 pairs): pair 1 0/0, pair 2 2 faster (RowHeights rebuild: noise); the a11y rich-text row's allocKB moved and back, as A/A; A/A 1 slower; no suite row uses Vesper. `tests/VesperCommander.Tests/TabNoBuildTests.cs` (11: Tabs build nothing and equal a full build; footer click builds nothing, a row click once; the prompt follows with only its part building; preview, glow, zebra, Brief, Thumbnails, a filter, the F3 partner and an overlay still build); PartTests updated (a Tab builds no window now); reverse-edit checks (the Tab case, the focus handler) each fail 2 tests; Vesper 1,067 pass, 57 skipped, Release. |
| 22 | d28bb872, 87fbdfa3 | layout-image-ratio-floor (1, with 8; question 103: (a)) | `AutomaticMinMain`: an image's floor in a column that runs short is width ÷ ratio, clamped by min/max, when its height is auto and its width definite (given, or stretched across a bounded column); its pixel height plays no part (CSS §4.5: the smaller of the transferred and content sizes, and an image laid out at that width is that height). Replaced boxes by `Element.HasNaturalShape` (`ImageElement` sets it, so `VideoElement` and pixel-frame stills too; nothing else); other ratio boxes keep max(content, width ÷ ratio). The container's `AlignItems` passed into the private `ResolveFlexGrowShrink` (3 call sites) for the stretched case. LAYOUT.md §8 note. What moved (grep of `apps/`, `samples/`, `src/`): Reel's card (704×396 still, pointer at 45 %): 100 % unchanged (126.29 high); 150 % picture 176×148 → 176×98.67, card 175.29 → 125.96; 200 % 176×198 → 176×99, card 225.29 → 126.29 (anchored at its bottom: the time label stays, the card's top and the still move down onto it); Aperture's seek-bar card (320×180 trickplay crop) at every scale picture 176×180 → 176×99, card 207.29 → 126.29 (the 16:9 tile was drawn into a nearly square box). Unchanged: icons and Cover pictures (both sides set), Junction's Markdown images (ScaleDownToFit), HelloWorld's Width(100 %) image (a column with room), the suite's ratio tiles (plain boxes) and its 96×54 stills. Frames (`Window.SaveFrame`, headless) in scratchpad `r22b21\frames\` (`reel-at{100,150,200}-{before,after}.png`, `aperture-at100-{before,after}.png`); probes `reel-probe.txt`, `aperture-probe.txt`, `row-probe.txt`. Goldens: none moved (Headless 2,559 pass without updating). step-ab (2 pairs): pair 1 the RowHeights rebuild rows +30–37 % and the a11y rich-text allocKB, pair 2 nothing, the same moves A/A: noise; no layout row slower. Tests: `AspectRatioTests` (an image of (176×99)×0.5/1/1.5/2 pixels is 176×99 with width + ratio, width only, or stretched; a 320×180 crop is 176×99; a ratio box with taller content still grows to 150), `ReelTests.TheCardIsItsStillAndItsTime_AtAScaleAbove100` (1.5, 2); reverse-edit check: the picture cases at 1.5 and 2 and the Reel test fail (148.5 / 198, crop 180), 0.5, 1 and the taller box pass both ways. Release: Core 5,501 (2 skipped), Headless 2,559, Media 125, Reel 57 (6 skipped), Aperture 647 (23). Reported, not fixed: a row has no ratio floor (an image given a height falls back to its pixel width: 352×99 at 200 % in a row with no room); a wrapper's floor takes an image's pixel height (a card around a 176×99 image in a short column is 184×198); no app hits either today. |
| 22 | 3145ad27, e7863bdf, 06a3366c | whole-pixels-gpu-frames-and-bitmaps (2, with 3; question 104: (a)) | Step 20's `FrameOnWholePixels` called from `DrawGpuFrame` (3145ad27) and, for a `SkiaImageSource`, from `DrawImage(fit)`, the faded `TryDrawImage` (a fade does not jump at its start or end) and the crop overload (e7863bdf); the crop overload with an explicit `ImageSampling` (canvas drawing) left alone; no public API. What draws 1:1 and moves: a video only when its box binds at the coded size (full screen 1920×1080 at any scale; rare in a window; Contain centring an odd difference lands on a half pixel); a WebView's GPU frames (always 1:1; its clip rect lines up); Phosphor and FileIcons icons (raster = ceil(box × scale)) in every app at 100 % and 200 % and even boxes at 150 %, Vesper's 16 and 24 file icons at every scale; Aperture's posters (168×252 and others) at every scale inside a rounded, not antialiased Overflow.Hidden clip that rounds its edges the same way, so the poster fills it to the edge (tested); rich-text editor and Junction Markdown pictures at 100 %. Not 1:1, unchanged: Aperture's trickplay (320 drawn at 176), TMDB and hero images, Vesper's thumbnails and preview, Junction's image diff; terminal pictures already on whole pixels. Reel in a guarded real window (a 1280×720 1-px checkerboard clip at y 70.5 in an 861-px window; two 1-px checkerboard stills at (200.5, 10.25) and (300.3, 12.7)), exact pixels / step, base → change: video on Vulkan interop 0.0 % / 0 (flat grey 127) → 99.5 % / 255; GL 0.0 % / 0 → 98.8 % / 255 (the rest 254 for 255, mpv's own white); stills on both renderers 2.1 % / 1.0 and 37.4 → 100 % / 255; 8-px squares 87 → 99 % exact; the scaled control still, the letterbox and the control bar (hidden and shown) 0 pixels changed. Frames in scratchpad `r22b22\frames\` (h1 bar hidden, h2 shown). Goldens: `richtext-table.png` and `richtext-picture-selected.png` changed (800 and 640 pixels, at most 42 a channel: the picture's blended edge rows gone, the selection ring in place; both looked at); the other 14 unchanged; all pass on WSL Fedora. Cost (raster micro-bench, best min a draw): 16×16 icon 1:1 5,499 → 536 ns, 168×252 poster 407,474 → 10,487 ns, unsnapped 9,298 → 9,311 (noise); real window CPU a frame with video GL 0.553 → 0.544 ms, Vulkan 0.656 → 0.689 (one run each, noise). step-ab (2 pairs): the same 36 rows faster in both pairs (shelf walk 7.09 → 0.60 ms, icons/mount 600 1.70 → 0.95 ms, selection walks −11 to −31 %; raster-surface gains, on GL and Vulkan the gain is pixels), none slower in both, no allocKB moved; pair 1 the idle-loop row 0.0001 → 0.0002 ms, pair 2 the RowHeights rebuild (no images; A/A moved it −27 %). Tests `GpuFrameOnWholePixelsTests` (18; a fake external surface hands over a raster frame, so the GPU path runs headless) and `StillImageOnWholePixelsTests` (27); reverse-edit checks fail 12 of 18 and 20 of 27, the as-before cases pass both ways. Release: Rendering.Skia, Headless, Media, Backends, WebView, Terminal, Icons, RichText.Markdown, Fluent, VideoPlayer, Aperture, Junction, Meridian, Reel, Vesper pass; WSL Fedora Rendering.Skia 562 and goldens 62. |
| 22 | dda91272, 5bc6ab9e | junction-branches-folder-steps-build (6, from 8) | A plain step skips the build when there is no compare, at most one branch is picked, the list is on screen and an element is focused; it sets the list's selected index and its caret tint (`BranchCaretTint`, shared with the build). The old pick's mark: a row draws the pick's tint only while the caret is off it, so the step `InvalidateRow`s the one row whose own tint changes (leaving the pick for a folder remakes the pick's row; a step from a folder onto a branch remakes the old pick's row; found by a row scan only when a step from off the pick lands on a branch). Still builds: Ctrl steps, a step in a compare, more than one branch picked, Left/Right on a folder. Per key, base → change (UI-thread KB): headless JIT 20 Downs from the top 40.8 → 1.9, builds 20 → 0, made 36.5 → 1.5; origin open 20 Downs 16.7 → 8.9, builds 4 → 0; 20 Ups 13.9 → 6.2, 4 → 0; with the reader bridge 18.2 → 10.2 and 14.7 → 6.9; real window (NativeAOT, 2 runs each, inside the timing lock, on the primary 3840×2160 at 150 %) 42.2 → 2.0, builds 20 → 0, made 38.5 → 1.5; origin open 17.1 → 9.1 (4 → 0); Ups 14.4 → 6.4 (4 → 0). Most steps 0.3–0.9 KB; a key that remakes one branch row about 31 KB (the row template's own cost; 1 of 20 Downs from the top, 3 of 20 with origin open), and keys scrolling new rows in 20–29 KB each. Equality after each of 43 keys (onto, off and past folders, Up across them, origin closed and open) against a forced full build: elements, the window's accessibility tree, the reader's tree and focus, the focused element, app state (caret, pick, compare, commit), the list's selection, tint and scroll, pixels; the reader told the same events in the same frame. step-ab (JIT, gated, inside the timing lock; waited 518 s for the VM side's downloads): pair 1 text/open a long document +10/+13 %, pair 2 the 20,000-row rebuild −28/−20 %, nothing in both, A/A the rich-text a11y allocKB moved as in both pairs: noise. Tests: `ChromePartTests.ABranchesStepOverFolders_BuildsNothing_…` (Down and Up over every row of a table with local and remote folders and past each end: no build, pick/tint/commit follow, the reader told what a build told it, window, focus and reader tree equal a full build), `RefRowKeepTests.AStepOntoAFolderAndOffIt_…` (exactly one row made, the old pick's tint clears); ViewOnlyMoves and the between-branches test updated (the first pick builds nothing); reverse-edit checks: the old live-path condition fails 4 tests, dropping only the row remake fails the 2 new ones; Junction.Tests 1,303 pass, 1 skipped, Release. Desk at the hold: two displays (2560×1440 at 100 % and a primary 3840×2160 at 150 %, both 120 Hz). |
| 22 | 9b3f64fe, 8933e067 | reactivity-meridian-breakpoint-focus (6; an app bug) | Cause in the app: `BuildCollectionShell` keyed the box holding the editor and the response pane by the pane's place (`main-right` / `main-bottom`); keys match only among one parent's children, so each crossing of the breakpoint (and each Ctrl+\\ flip) made that box again with the editor inside, the focused field left the window and the next key was lost (for the URL field the blur also closed the URL box: a second build). Fix: one box keyed `"main"` whose direction follows the pane's place (the editor patched in place; a patch copies every style, so no pixel change); the response pane stays one part per place (`SplitterHandleElement.Axis` is fixed when the handle is made), its controls (body, find field, tabs, resize handle, flip button) get the keyboard back by automation id, with their selection, from `OnAfterBuild`. TreeDiffer is right (a new key is a new element): no framework change, no public API. docs/REACTIVITY.md (Tree Diffing): "Key a container by what it holds, not by its shape". Headless (JIT Release, 1400 ↔ 1200 px by 900, 3 crossings each way, text typed, 3–8 selected), base → change: body-editor focus none → the same element, caret 8, selection 3–8, next key lost (0 frames) → lands (1 frame, 16–19 KB), 1 build / 5 parts a switch both, 124.5–134.6 → 125.8–135.8 KB; url-input none → same, lost → lands, builds 2 → 1, 206.5–214.0 → 137.7–145.3 KB; header-value-0 none → same, lost → lands; response-body none → the same control in the new pane, selection kept; find-input none → same, query and selection kept, lost → lands; response-resize none → the handle in its new place. step-ab (2 pairs, inside the timing lock after a 1,221 s wait): no row slower; pair 1 3 faster (RowHeights rebuilds −31/−25 %, keyed-row edit −11 %) and the rich-text a11y allocKB flip-flop, pair 2 nothing; A/A keyed-row edit −18/−13 %; no suite row exercises Meridian. Real window not measured (optional). `tests/Meridian.Tests/BreakpointFocusTests.cs` (suite scenario (j): body, URL and header value keep element, caret and selection across both crossings and both flips, the next key replaces the selection; the response body and find field get the keyboard back with their selection, the flip button pressed with Enter keeps it); reverse-edit checks: the per-place key back fails the 3 editor cases, the hand-over removed fails the response case; Meridian.Tests 715 pass, 5 skipped, Release. Open: the restored response-body selection can sit below the visible part (its scroll offset is not restored; it went to the top before too). |
| 22 | e403b660, 75de609a, 0fec2ad2, c3cef45a, f6fce114, d0a1aa01 | a11y-reader-fixes (7; question 88's findings, question 99: (a)) | Against native, before → after, and what readers should now say (for plan 24's VM): (a) Character at the text's end '' → the last character ("a"→'a', "ab cd"→'d'@4), as a Win32 EDIT; on an empty last line every unit stays '' as EDIT; Word there 'ab\\n' → ''; Line, Paragraph, Document already matched; reading the current character after the first letter typed says it, not "blank". (b) a press on empty space with a menu open: no focus event → one on the window's root, only while the window is in front (a Win32 window taking the focus back); menu bar Escape or a second F10 with nothing focused tells the root too; NVDA and Narrator say the window's title (Narrator "<title>, window"). (c) MenuBar Name 'Menu bar' → none (as WPF and WinUI); readers say "menu bar" once; in Core, so AT-SPI and Android too. (d) composite rows, 64 items in a 300 px window: ListItem and TreeItem rows 1–15 "of 17" → n "of 64", Button rows "0 of 0" → n "of 64" (a held section header and a listing grown to 80 right); "41 of 64". (e) masked TextInput: Text pattern offered → none; ValueValue the bullets → UIA's "not supported" (the survey's "Value ''" was FlaUI turning not-supported into ''); each key Value with bullets + TextChanged + TextSelectionChanged → Value with no value + TextChanged, the native edit's two (native does raise a value change per key: matched instead of the brief's "none"); masked caret boxes on UIA gone (question 99 (a)), two round-21 tests changed to the new design, docs/ACCESSIBILITY-PLAN.md says so; Narrator "password edit", NVDA "protected". An existing menu-bar test now expects the root focus event on Escape. Cost (headless, allocation): (b) with a client 0.89 → 0.89 KB a press plus one raise (about 13 provider calls from a real client, the survey's figure), without 0.37 → 0.37 and 0 raises; (d) with a client a move on screen 0.05 → 0.05 KB, a move that scrolls 5.87 → 6.20 (one array of the rows on screen), without a client 0 and no trees. AT-SPI and Android, bridges unchanged: (a) AT-SPI's end character stays empty, as GTK's; (b) no event for focus to nowhere (its root is an Application with no Frame); (d) AT-SPI gives no posinset/setsize on any node (Orca counts rows on screen); (e) AT-SPI PASSWORD_TEXT with the bullets as text, as GTK; Android isPassword and bullets as text, as EditText's dots, but no text-changed event per key where native probably sends one (a device check). step-ab (JIT, 2 pairs, inside the timing lock, 0 s wait): 0 slower, 0 faster, A/A nothing; three rows allocate more in both pairs, all with a bridge on: composite selection walk UIA 15.5 → 15.9 KB, command palette Down UIA 11.7 → 12.0, AT-SPI 12.5 → 12.8 (under the bars). Tests a part each; reverse edits fail (a) 5, (b) 2 (the no-client guard passes both ways), (c) 1, (d) 3, (e) 4. Release: Headless 2,582, Core 5,501, Android a11y 94, Linux a11y 105, Fluent 38, Vesper 1,067, Aperture 647, Meridian 715, Junction 1,303. Note: `HultUI.UiTests` ReaderFocusTests' name filter still lists "Menu bar" (stale, harmless: no assertion uses it; the opt-in real-window tests were not run). |
| 22 | 7074854e, 2a6161cc, c2bff6e9, da521873, 9ac07a3c, 520f1404, 2e4e6a45, 4a426f03 | junction-reader-roles-names (7, with 8; findings 4, 6, 7, 8, questions 94 and 98: (a)) | UIA on a fixture copy, before → after, and what readers should now say (for plan 24's VM): (a) Files, Changes and Commit lists Pane → Tree (rows keep ScrollItem; a framework rule in UiaFragment: a tree that scrolls offers Scroll); NVDA "Files tree view", Narrator "Files, tree". (b) a change row `Button 'M SECURITY.md +1 −1'` 5 of 5 → `TreeItem 'SECURITY.md, modified, 1 added, 1 removed'` 5 of 5, an untracked file "probe-new.txt, untracked", no Invoke; NVDA "SECURITY.md, modified, 1 added, 1 removed 5 of 5 level 1". (c) sidebar `ListItem 'Main' selected=true [SelectionItem]` → `'Main, active'` with no selection state (a framework rule: a ListItem with no selected state offers no SelectionItem); NVDA "Main, active 1 of 2", no "not selected" on the other rows. (d) groups "Workspaces" (1 of 2), "Repositories in Main" (1 of 2), nested "Worktrees of repo2" (1 of 1, plus New worktree); before every row "n of 5"; only the active workspace's repositories are shown, so one group a workspace; keys unchanged; NVDA "Repositories in Main grouping repo2 2 of 2". (e) TabIndex −1 on the code labels, the path label and its fullscreen twin `diff-full-path`; Vesper's Viewer.cs:705 and Diff.cs:977 had the same walk, same fix (Tab focuses nothing in Vesper's viewer or diff); after the diff list Tab goes Collapse → "repo, active" → Fetch, not "line 1 … line N"; a click still focuses a code label, drag + Ctrl+C copies (tested); ReviewTests reached a code label by Tab, now focuses it directly (2e4e6a45). KB a Tab without / with a client, base → change: headless Tabs 5–34 0.29 / 24.24 (30 trees) → 0.34 / 0.35 (0 trees), Tabs 39–68 8.65 / 32.88 → 0.32 / 0.32; real window (AOT hosts from d437decc and the branch, UI-thread allocation) Tabs 12–41 in view 0.46 / 26.43 → 0.40 / 0.51, Tabs 42–81 past the view 7.93 / 33.80 → 0.38 / 0.38; Vesper viewer headless 2.86 → 0.19. (f) `Button ''` → 'Open in VS Code', 'Fullscreen diff', 'Collapse'; `List ''` → 'Diff'; the disabled binary-file button "Open in …" with its reason as the description; NVDA "Fullscreen diff button", "Diff list". A client's cost a key for (b), (c), (d), (f) unchanged (sidebar and Changes Down/Up 0.27 → 0.27 KB, icon-button Tab 0.29 → 0.29, 3 events a key with a client, as before). Finding 5 after (a): rows are tree items in a real tree but flat siblings, so NVDA keeps "level 1" and Changes rows say it too; a depth needs a UIA Level (public API) or nested nodes. Pixels unchanged headless in History, Changes, Files and Commit for every part. step-ab (2 pairs, inside the timing lock, 0 s wait): neutral; the 20,000-row RowHeights rebuild −28 % pair 1, +33 % pair 2, A/A −29 %; the rich-text a11y allocation rows moved in pair 1 and A/A alike (noise). Real-window holds b11-h1 and b11-h2 inside the timing and desktop locks (0 s waits, 48.6 s and 68.4 s, no foreground takes); the desk was one 2560x1440 display at 100 %, 200 Hz. Tests a part each fail with that part reverted by a reverse edit; Release: Junction 1312 of 1313 (1 skipped), Vesper 1069 (57 skipped), Headless 2584. Left: the Commit view's file row is still a Button "M x.txt"; the key hint has nowhere to go (UIA's AcceleratorKey would need public API). |
| 22 | 352ab266, 91957750 | junction-wrap-off-line-numbers (8, with 1; question 93: (a)) | JunctionApp.Diff.cs: `NumLabel` one branch, right-aligned and padded down by `NumberTop()` (was `WrappedNumberTop`) in both modes; the sign `FlexStart` with a 2 px top padding in both modes (padding, not the planned margin: the layout engine measures a leaf with a margin a second time, +1 text measure a row); the staging box `Height(DiffRowHeight)` at the row's top (not centred on the line by a measured offset, which would move every one-line row's box up 2 px). Layout px, the same at 100 % and 150 %, unified and split: numbers with wrap off, baseline 6.20 below the code's → on it (0.00); ink right edge against the column's, unified −32…−33 (one digit) and −26 (two) → −1…0 (−0.67…0 at 150 %), split −30…−31 and −24 → −1…+0.33; the sign 1.97 below the code's baseline → 0.00 (x and width unchanged); an 8-line wrapped row (116.41 px) staging icon 52.95–63.45 px from the row's top (its middle 49.2 px below the first line's) → 5.75–16.25 (where a one-line row has it; the first line 2.00–16.05). Full-frame pixel diff: only the wrap-off numbers and signs and the tall row's box changed; wrapped rows otherwise byte-identical; wrap-off staging boxes unmoved. Cost (headless, 1440x900, a 451-row diff, deterministic): a Commit open 300.3 KB, 1 build, 1 frame, 272 elements, 398 text measures, the same after (a session's first open 848.4 → 849.3 KB; the real-window 1,238 KB / 3 builds not re-measured); PageDown, Down and a wheel notch both ways 1 frame each with identical KB, rows, elements and measures; W 1 frame and 1 build each way as before, wrap on 200 → 188 text measures (the padding), every row's top and height as base, unwrapped rows 22 px; the a11y tree dumps identical (unified 587 lines, split 437). step-ab (2 pairs, inside the timing lock, 0 s wait, about 9 min): pair 1 the 20,000-row RowHeights rebuild +33/+38 % and +37/+33 % and the rich-text a11y allocKB rows, pair 2 nothing, A/A the same rows (+34/+38 %, +38/+28 %, allocKB) and a UIA pane rename over 1,000 rows +10/+18 %: noise, the suite does not reach Junction's diff rows. No real window; desk.ps1 at 05:31 UTC one display, 2560x1440 at 100 %, 200 Hz. DiffRowCellTests 27 pass (`TheNumbersAndSign_SitWhereTheirColumnsAre`, `ARowsNumbers_AreRightAlignedOnItsFirstLine` now wrap off too at 1.0 and 1.5, new `AChangesRowsStagingBox_IsOnItsFirstLine`); reverse edits fail 6 wrap-off cases (numbers at the foot), the ink test (no right alignment: "ink ends at 516, its column at 546"), 1 (the sign centred), both wrapped cases (the box stretched). No golden covers Junction. Junction.Tests Release 1319 pass, 1 skipped. Crops in `S22\r22b12\out-base\` and `out-after\`. |
| 22 | a28de5fd, 884ffda1 | vesper-wrapped-reader-resize-all-lines (1, with 5; question 96: (a)) | New `apps/VesperCommander/WrappedRowIndex.cs`; CommanderApp.Viewer.cs, ViewerFind.cs, CommanderApp.cs: measure the rows on or near the screen, estimate the rest, anchor the top line, settle estimates as rows are met. 1 MB file of 6,021 lines (and an 80-line file), base → change: the anchor, base's top line drifts 2015 → 1596 narrowing (719 → 539 in the headless drag, all 20 steps), the change keeps 2015 (and 719) on top every step both ways (the small file kept 55 both sides); Find of a far match (line 5413) on screen both sides, 1,090 → 2,011 KB and 45 measures; End and Ctrl+End reach 6021 with its bottom at the view's bottom, Home back to row 0; the thumb at the top: the estimated extent 0.33 % short (146,207.5 vs 146,686.1 px), size 0.00469 vs 0.00467, exact once walked (approved shift), small file identical; selection survives; late rows (drawn before measured) 0; W at the top the same rows as base, in the middle the change keeps line 1311 on top where base's W on jumped to 479. Headless, idle gated, 20 steps of 12 px, steady: KB a step 3,052 → 5.4 at the top, 3,098 → 8.4 at line 719; lines measured a step 2,372 → 19 (26 at 719); time a step 25.0 → 2.0 ms; W on 13,520 → 365 KB, 181 → 18 ms; open 14,952 → 1,842 KB; a scroll step after a resize Down 5.7 → 7.2 KB, PgDn 204 → 227; small file 16.4 → 6–7 KB a step, 1.5 → 1.6–2.0 ms (slightly slower); a first PgDn through the long lines of the first 720 198 → 378 KB a key (the open no longer measures them). Real window (NativeAOT hosts, HULTUI_A11Y=0, 1256x859 at 100 %), UI-thread KB a 20-step drag: at the top 56,094–58,436 → 108–118 steady (first pass at new widths 851 and 457); after PgDn ×20 58,786 / 57,486 → 2,388 / 1,038 (first pass); UI thread 2,119–2,218 → 100–109 Mcyc a drag; W on 13,546 → 394 KB; the whole run 395 → 55 MB. Junction not built: a 4,143-line wrapped diff's step 87 KB and 4.6–6.7 ms, `RebuildDiffHeights` 80 KB and 1.1 ms of it (about 1,000 measures), 8,286 lines 104–112 KB with 96 KB and 1.5 ms of heights: past the churn bar on paper, but about 1/35 of Vesper's, and its review cards, split sides and change navigation each need the anchor (Waiting). step-ab (2 pairs, JIT): pair 1 two virtual/rebuild rows −28/−27 % and two a11y allocKB rows, pair 2 nothing, A/A nothing; the suite runs no Vesper code. Timing-lock waits all 0 s (headless probes about 5 min, the hold 68.4 s with 0 foreground takes, step-ab about 4 min); the desk one display, 2560x1440 at 100 %, 200 Hz, both times. WrappedReaderRowsTests (6), suite scenario (n) `AWidthStepOnABigWrappedFile_MeasuresTheRowsNearTheScreen_AndItsBytesDoNotGrowWithTheFile`, with the top line, selection, Find, End/Ctrl+End and W rows; WrapResizeFrameTests copies `_viewerTops` (written in place now). Reverse edits: measure every row 1 fails (857 measured, 27 on screen), no anchor 3, old Find reveal 1, old scroll keys 3, no settle all 6. Release: VesperCommander.Tests 1,075 pass, 57 skipped; Junction.Tests 1,319, 1 skipped. |
| 22 | 0dfd28c0, 1cdf6f5c | layout-pan-fixed-content-width (1, with 2; questions 95 and 105: (a)) | HorizontalPan.cs `Shift`, `FollowWidth`, `MoveCells` (+ doc comments): the content keeps cell + MaxOffset, margin Left −offset, Right offset − MaxOffset, moved again when MaxOffset changes; CHANGELOG.md and docs/LAYOUT.md state the contract. First pass stopped at the pixel check (question 105); resumed on 55c685d0. Pixel diff on 55c685d0, 44 frames equal: offset 0 in Junction's long-line unified diff 94,595 px (long-line rows no longer squeeze the sign column 16 → 14.23 px: question 105) and the approved right-edge columns at offsets 0 and 124 (Junction split x 959–973 and 1424–1439, unified 1426–1439, Vesper compare 607–610 and 1236–1239, reader 1236–1239); no golden moved; crops `S22\r22b13\crops\`. Headless KB a step, keys / wheel: Junction diff 5.0–12.6 / 3.7–51.4 → 0.19 / 0.11; Vesper reader and compare 5.5–12.0 / 5.4–32.5 → 0.19–0.32 / 0.11–0.14; render and layout bytes 0, shaper calls 0; layouts and measures a step unchanged (split 222 layouts, about 461 measures: the leaf measure cache keys on margins, so a margin change asks the measure again at the same widths and the text cache answers with the same paragraph). Real window (NativeAOT, 100 %, keys R / wheel / keys L): Junction Commit diff 4.75 / 3.78 / 3.36 → 0.11 / 0.07 / 0.11 (layouts 99, measures 218 unchanged); long-line split diff 23.6 / 50.0 / 45.9 → 0.11 / 0.07 / 0.11; Vesper reader (the 65 KB case) 65.5 / 35.6 / 17.3 → 1.12 / 0.11 / 0.15, its 1.12 KB = input 0.11 + layout 0.97 (one 19.8 KB layout allocation in the 2nd of 20 frames) + other 0.04 (closes Waiting vesper-reader-pan-frame-bytes). Draw cost a frame (expert 2): glyphs up to 5× on long lines (long split 5,059 → 22,017, Vesper long compare 6,761 → 34,212), draw calls unchanged (333 / 419 / 272 / 474); real window median total a frame long split 1.26–1.79 → 1.21–1.33 ms, Vesper reader 0.96–1.38 → 0.85–0.93, render equal or lower; headless CPU raster +0.1–0.9 ms a frame (worst Vesper long compare 0.96 → 1.5–1.9); record-only cheaper on a step, +0.01–0.03 ms a still frame. step-ab (2 pairs, JIT): no row moved in both (pair 1 one a11y list-filter row +11/+13 %), A/A nothing; no suite scenario pans. Timing and desktop locks 0 s waits; the hold 120.8 s, 6 launches, exit 0, no foreground takes; desk one display, 2560x1440 at 100 %, 200 Hz. Tests: HorizontalPanTests and new HorizontalPanStepTests (a step does no text layout, the kept width and margins, a MaxOffset change moves the content again, a mid-pan hit test, the far-right line end); Vesper's `TheScrolledLineKeepsItsWidthSoTextArrivesFromTheRight` and `ALongLineFillsItsCell…` now pin the kept width; Junction's `TabFromTheDiffsList_…AClickStillFocusesACodeLabel` clicks where the label is drawn (its box centre is now past the cell). Reverse edits: the old right margin fails every new test but the Theory case at offset 600 (equal widths); FollowWidth ignoring MaxOffset fails `AMaxOffsetChange_MovesTheContentAgain`. Release: Core 5,505, Headless 2,589, Vesper and Junction full runs pass. Open: a panned label's box and its UIA rectangle now run past the cell's right edge by MaxOffset − offset (before only past the left by offset); the a11y tree clips to scroll views, not to cells that hide overflow (question 106). |
| 22 | abc4a4e5, 0842c9af, b8e6ed45 | controls-anchored-popups (1; question 97: (a)) | (a) the Dropdown and DatePicker use `ShowAnchoredOverlay`, placed by `PopupPlace.Under` (the opening rule the window already used); a new internal `IOverlayAnchor` keeps a press on a typed date's part working. Headless 800x600, a centred control, base → change: a resize to 600x400 left the Dropdown's list 100 px right of its control and 30.9 px below its bottom → under it with a 2 px gap (the calendar 100 px off → at the field's left edge); the page scrolled 120 / 200 px left the list 122 / 202 px below the control → 2 px, both controls; the list stays in the window (y 0 when the control scrolls past the top). (b) `ContextMenuElement` cuts to the room (`PopupPlace.Room` / `Beside`), scrolls (wheel, pan, scrollbar), scrolls the key's item into view, `MovePage`; the Dropdown gains PageUp/PageDown, type-ahead and Backspace; a menu's PageUp/PageDown go a page only when it scrolls; docs/ELEMENTS.md updated. A 300-item list in 800x600: at y 0, 8,795 px tall, covering its control → 529 px under the control, its bottom at the window's; PageDown/PageUp nothing → a page (16 rows); End left item 299 at y 8,762 → on screen; Up from the first wrapped off screen → on screen; typing nothing → jumps (`w` to willow-00, on screen); the wheel nothing → 40 px a notch; Escape closes, the control keeps focus (as before); a UIA client still hears one focus event and 1–2 IsSelected a move. Junction's Create merge request target list with 301 branches at 1440x900: 8,825 px of rows → a 713 px list ending at the window's bottom, End/PageUp/Home/typing keep the highlight on screen. Pixels: a 5-item Dropdown list, one near the window's bottom, the calendar and a 5-item menu 0 px different. Cost (headless allocation): a Dropdown open and still 0 → 0 KB a frame (2 Places a frame, no unforced frames), DatePicker 0.18 → 0.18; a resize step with either open 2.336 / 2.639 KB, same; opening the 300-item list 57.2 → 57.4 KB; a Down step 0.188 → 0.314 KB (a row coming into sight is drawn; at base none was drawn below the window); a still long list draws no frames. No public API (internal types only). Goldens: none moved; new `dropdown-open-list.png`. step-ab (2 pairs, JIT, inside the timing lock, 0 s wait): no row moved in both (pair 1 two virtual/rebuild rows −28/−26 %), A/A nothing; no real-window hold; desk one display, 2560x1440 at 100 %, 200 Hz. Tests: PopupFollowsControlTests (6; the anchored calls reversed fail 5, the `IOverlayAnchor` check reversed fails the typed-date test), DropdownLongListTests (15, Headless) and ContextMenuScrollTests (8, Core) (the cut off with the Dropdown and Window hunks reversed fail 13 of 15 and 5 of 8; the rest guard what must not change). Release: Headless 2,610, Core 5,513, Junction 1,319, Meridian 715, Vesper 1,075, Fluent 38, WebView 4, ProceduralVideo 8; Aperture 646 + 1 failure of `AStreamingServiceRowIsDrawnByTheNameItWasGiven` (a known order flake, memory ci-red-findings 2026-11-16; passed 3 of 3 alone and with its class). The orchestrator re-ran DropdownLongListTests, PopupFollowsControlTests and ControlGoldenTests in Release (the scrollbar drag test came after the agent's full run): 28 of 28 pass. |
| 22 | feaa3741, 844dc240, 4b31b837 | combobox-setroot-pending-completion (4) | Window has an internal `IWindowClaimHost.TellWhenGone`: on SetRoot, an overlay's close and its own close (in Dispose) it tells the waiting field, which cancels at once (the internal `IWindowClaimant` moved to Core); the busy delay and every ring tick check `IsHosted` (for a host that tells nothing); the source's task awaited with `WaitAsync(ct)` (a later fault still observed). No public API. 400 cycles after 10 warm-up, headless JIT, B a cycle / fields alive after a full GC / tween active / idle wakes a second, base → change: SetRoot fast 784/1/no/0.1 same, slow 712/1/yes/58.9 → 711/1/no/0.1, hung 5,010/400/yes/58.9 → 921/1/no/0.1; unmount fast and slow same, hung 4,346/400/no/0.1 → 962/1/no/0.1; overlay fast and slow same, hung 3,759/400 → 375/1; window close fast same, slow 35,900/400/yes/58.9 → 354/1/no/0.1, hung 35,582/400/yes/58.9 → 564/1/no/0.1 (a hung source leaked trees on every way out, so `WaitAsync` serves all four; the one field alive is the last, held by the window's focus; a hung source still costs +137 to +210 B a cycle over a fast one: the fault observer on its never-ending task, holding none of the tree). Idle wakes over 10 s on the virtual clock after a SetRoot with a pending completion 572 → 1 (slow and hung), 1 with none pending. Twin (844dc240): a Spinner or an indeterminate ProgressBar in an overlay or window that closes kept its Loop tween (a closed overlay or window keeps its host); 50 cycles, overlay close 3,004 B, 50+50 alive, 58.9 wakes a second → 666 B, 1+1, 0.1; window close 34,281 → 1,331 B, same alive and wakes; no app shows either in an overlay or second window today. docs/ANIMATIONS.md names the two exits a tick cannot see. Not built: VideoElement, TerminalElement and WebViewElement rely on `IsHosted` the same way and would miss a window's close (VideoElement is told on an overlay's close and SetRoot only while it holds a frame-rate or display-awake claim) (Waiting); `CancellationTokenSource` appears only in the ComboBox in Core's elements. step-ab (2 pairs, JIT, inside the timing lock, 0 s wait, about 419 s): pair 1 two virtual/rebuild rows −27/−25 % and two a11y rich-text allocKB moves, pair 2 nothing, A/A nothing: noise. Tests: `tests/HultUI.Headless.Tests/ComboBoxLeavesWindowTests.cs` (7: SetRoot cancels at once and the loop idles; a hung source's field and tree collected after SetRoot; the busy delay after leaving starts no ring; the ring stops at its first tick after leaving; an overlay's close cancels with the focus elsewhere; the window's close cancels; an answer in the window still lists) and two each in SpinnerTests.cs and ProgressBarTests.cs, each failing with its part reversed. Release: Core 5,513 (2 skipped), Headless 2,622, Media 125. A first commit holding only a file rename (10992dc5) was undone by the agent with `git reset --soft` before anything else and redone as feaa3741; never pushed. |
| 22 | 3ba2405f, d64a1908 | a11y-open-row-patch (7; measured first) | On aaa35add a focus move into, out of or between open rows (item-node lists) built one full tree a move with a client (a per-frame allocation removed: the bar). `MoveA11yFocus` records the list instead of marking the whole tree dirty; new `TryPatchA11yOpenRows` (src/HultUI/Window.cs) patches only the row left and the row entered in the applied tree; `BuildOpenRow` / `RowsPlace` (AccessibilityTreeBuilder.cs) build the entered row as a full build places and clips it. Still a full tree: when the frame walks or builds anyway, an overlay opened or closed, the list is in an overlay, or the list is served on demand (over UIA's 200 items, like a first Commit fixture at 452 KB / 1 tree). Headless KB a move (trees), with a client base → change, without a client the same both sides: Vesper a click on a reader line from another 22.5 (1) → 9.8 (0), without 8.65; from its list 22.4 (1) → 9.6 (0); focusing the list from a line 14.5 (1) → 1.8 (0), without 0.08; Junction Commit (40-line diff) a click on a code label 459.7 (1) → 443.8 (0), without 442.4; a label from the diff list 459.5 (1) → 443.6 (0); the diff list from a label 22.9 (1) → 7.1 (0), without 6.6; Changes a click on a code line (it stages the line) 332.9 (1) → 310.8 (0, one walk in place), without 308.8; Changes Tab in and out, Down/Up, Files Down/Up, a sidebar row, Vesper Tab and Down/Up unchanged (0 trees: step 11 already). A reader hears the same in all 19 client moves (focus events, names, PositionInSet, HasKeyboardFocus and UIA event kinds compared line by line); a fresh full build after every move matches the applied tree, base and change; nothing changes without a client. docs/ACCESSIBILITY-PLAN.md one paragraph. step-ab (2 pairs, JIT, inside the timing lock, 0 s wait): pair 1 `component/reverse 1,000 keyed rows` +11 % (no a11y path, not in pair 2), pair 2 and A/A nothing; no suite row moves into an open row with a client. No real window. Tests `tests/HultUI.Headless.Tests/A11yFocusedRowTests.cs` (3: into a row, row to row, out of a row; no tree and no walk, row nodes under the right item, the focus event, name, keyboard focus, GetFocus and PositionInSet, left nodes disconnected, the next full build agrees); with both framework files at base all 3 fail (+1 tree), the other 19 pass. Release: Headless 2,625, Core 5,513 (2 skipped), Vesper 1,075 (57 skipped), Junction 1,319 (1 skipped). |
| 22 | b997a7ec, c6b479ed, c18138be | a11y-clip-bounds-to-cells (7, with 1; question 106: (a); found in step 13) | Each node's rectangle is cut to the content box of every ancestor that hides overflow on either axis, up to the nearest scroll view (drawing and the hit test cut the same way), in the full build, the refresh and step 17's open-row patch; a node such a box hides entirely gets a zero-size rectangle at the box's edge and IsOffscreen true (a row scrolled out of a scroll view keeps its full rectangle and is offscreen, as before). No public API, pixel or bridge code changed. A line's rectangle past its cell, left/right px at offsets 0 / mid / far, base → change (headless, the real UIA bridge): Junction Changes unified 0/2060, 1030/1030, 2060/0 → 0/0 at every offset; Changes split 0/2392 … 2391/1 → 0/0; Commit unified 0/12450 … 12450/0 → 0/0; Commit split 0/12848 … 12847/1 → 0/0; Vesper reader 0/1442 … 1441/1 → 0/0; compare 0/2121 … 2121/0 → 0/0; the applied tree equals a fresh build everywhere, after the patch too. ElementFromPoint at a line rectangle's centre finds the line 6/27 → 27/27; a point 3 px past the cell finds what is drawn there 10/36 → 36/36; IsOffscreen false on every line. Tree dumps of 16 screens (Junction views 1–7, Options, the palette; Vesper's main screens, reader, compare, deep path, preview): 0 changes in rectangle, role, order or offscreen state (only names holding a file's time or free space differ). Overflow.Hidden users listed (Core: HorizontalPan.Cell, a TableView cell, an Expander body while it animates; apps: Aperture cards, many Junction and Vesper boxes, Meridian Requests, two in Fluent); only open rows of panned lists change, plus one edge: Junction Ui.cs:136's wrapped tags, not drawn, become empty and offscreen. AT-SPI and Android read node.BoundingRect, so they follow with no code change (an AT-SPI extents test added; Android's VisibleBox and visible-to-user follow). Cost, KB an act, with a client: a key pan step 0.27–0.29 → 0.19, a sideways notch 0.18–0.28 → 0.11, BoundingRectangle events a pan step 0.25–0.56 → 0; a vertical notch and the full build unchanged; without a client identical. step-ab: the first run (on b997a7ec) had the 1,000-row walk rows +4 to +14 % in both pairs against an A/A within ±3 % (`MatchChild` lost its tail call to `MatchElementChildren`; Place grew to five fields); c6b479ed moves the cut out of Place into a thread-static that changes only at boxes that hide overflow or scroll, so a plain box keeps its tail call (filtered, 3 pairs: +3 to +6 % → −3.2 to +4.4 %); the final run (on c6b479ed): pair 1 0 slower, 0 faster, the rich-text allocKB rows (as A/A), pair 2 0 slower, 6 faster, A/A 5 slower (+11 to +22 %, a slow second base run: noise); the rows that had slowed −8.2 to +2.9 % in pair 1; the median over 261 rows −0.1 % against the A/A's −0.8 %. Timing-lock holds all started after 0 s; no real window. Tests: 6 in tests/HultUI.Headless.Tests/A11yClipBoundsTests.cs, a new theory and the restored centre-click test in tests/Junction.Tests/DiffRowCellTests.cs; all source changes reversed fail 6/6 and 4/4, the refresh's cut alone 5/6 (`RowsPlace`'s ancestor cut changes no test: VirtualList is a scroll view, which resets the cut; kept so a patch always equals a build). Release: Headless 2,631, Core 5,513 (2 skipped), Android a11y 94, Linux a11y 105, Vesper 1,075 (57), Meridian 715 (5), Aperture 647 (23), Fluent 38, Junction 1,321 (1); 0 failed. CHANGELOG.md, docs/ACCESSIBILITY-PLAN.md and docs/LAYOUT.md updated. |
| 22 | cac74d40, 74bbb582 | junction-changes-row-place (7, with 8; step 24 (a), the Re-hear list) | A VirtualList's sticky rows (documented as section headers) start a section: `VirtualListElement` answers through a new internal `IAccessibleItemSections` (nothing added to the public IAccessibleItemSource); the UIA bridge gives a header no place, whatever its role; AT-SPI gives no position in set, so it is untouched. Places, base → change (headless UIA reader, a fixture copy, 64 files with one line changed each): 0 staged f01 "3 of 66" → "1 of 64", End "66 of 66" → "64 of 64", no "0 of 0" from the empty Staged section (finding 6); 3 staged f01–f03 "2–4 of 66" → "1–3 of 3", f04 "6 of 66" → "1 of 61", End "61 of 61"; an untracked file added "3 of 67" → "1 of 65", End "new.txt, untracked" "67 of 67" → "65 of 65"; Files (no headers) "1 of 95" … "95 of 95" both sides; a fresh build equals the key patches and the refresh. Headers keep no node of their own (their Label "STAGED · 0" and Button "Stage all" have no place; keys never land on them). Only Junction's Changes has sticky rows; the Commit file list, Meridian's Discovery map and diff hunk headers still count their header rows (Waiting a11y-list-header-rows-counted). Cost (allocation probe): a key in Changes 64.80 KB both sides without a client (no tree), 67.05 KB both sides with one (0 trees, 1 walk a key); full build 24.22 → 24.21 KB. step-ab (2 pairs, JIT, no filter; the first try stopped at its own gate while a game ran, the second ran after it closed): A/A 0 slower, 0 faster; median row min +0.9 % (pair 1), +1.7 % (pair 2), +0.2 % (A/A); "virtual/rebuild beside a 20,000-row RowHeights list" and its "rows told" twin +35–38 % in both pairs (builds no tree, does not reach the change; swings about 30 % build to build: −29 % step 11, +36 % step 12); seven a11y rows +10 to +24 % in pair 2 only; the rich-text-in-a-VirtualList allocKB row 2 → 2.9 KB (UIA), 2.4 → 3.3 KB (bridge on) in the full run only (alone 2.0 and 2.4 both sides; step 23's run and its A/A saw the same). Locks: every hold started after 0 s; no real window; desk at 17:51 UTC two displays (4K at 150 % primary, 1440p at 100 %, both 120 Hz). Tests: 5 in Junction `ChangesRowPlaceTests`, a Headless sections test (3 roles); `ARowsPlaceInTheSet_IsItsItemAmongAllTheLists` rewritten without sticky rows, `ReaderRolesNamesTests` updated; sections off fails the 3 Headless cases, 4 ChangesRowPlace and ReaderRolesNames; headers counted as siblings fails ListItem and TreeItem. Release: Core 5,513, Headless 2,634, AT-SPI 105, Android 94, Junction 1,326, Vesper 1,075, Meridian 715, Aperture 647, Reel 57, Fluent 38; 0 failed. docs/ELEMENTS.md and docs/ACCESSIBILITY-PLAN.md updated. |
| 22 | 5bcd917a, d1293250, 876b78dc, fd4f56a7, a5a5e59e, ff01dc57 | a11y-native-match (7, with 8; step 24 (b)–(d), the Re-hear list and plan 24's native references) | Each item made to match the native column of `D:\HultUI-ReaderVM\runs\uia-compare-d5a1.md`. UIA rows base → change (Headless reader probe): (b) Meridian's name field after "h", caret 1: Character 'h'@0 → ''@1 (step 10 (a) e403b660 reversed; WPF, and NVDA's "blank" on every native; Move(−1) then Character still 'h'). (c) the Fluent bar: Name none → "Application" (Windows Forms, Win32); bar AccessKey none → "Alt" (all natives); File none → "Alt+f" (Windows Forms, Win32; WPF "Alt+F"), View "Alt+v"; the mnemonic comes from `MenuBarItem.Mnemonic` through an internal element property and node field (no public API; a changed key raises no event); left as they were: the bar's IsKeyboardFocusable False (natives True) and LegacyIAccessible.State 0x0, and focus stays on the title (Win32's two-focus quirk not copied). (d) Junction's token field: patterns Value, ScrollItem → Value, Text, ScrollItem, Text2 (WPF's PasswordBox column): the text is '●●●' after "abc", '●●' after Backspace, one mask character per typed character; names "glpat-… (paste)" → "Personal access token", "https://gitlab.example.com" → "Host URL"; unchanged IsPassword True, Value not supported, GetValue "", the events. No-leak test `NothingAPasswordFieldAnswers_HoldsItsValue`: types "secret", reads properties 30000–30200, every pattern, all text ranges and units, attributes 40000–40050, a search for the value and the node: no string holds "secret" or any three letters of it (fails with the real string injected). AT-SPI unchanged: (b) already empty at the end, as GTK; (c) the bar has no name, as GTK's, but a title's key binding is "" where GTK gives "<Alt>f" (Waiting a11y-atspi-menubar-keybinding); (d) already a password-text role with bullets; the Junction names reach it too. Cost, KB a key: with a client a plain field 1.01 → 1.02, a masked field 1.11 → 1.12; without one 0.31 and 0.37 both sides, events (213, 143) unchanged, no trees. step-ab: the first run had "overlay/menu bar open" 17.7 → 19.1 KB in both pairs, not in A/A (each title's mnemonic parsed on every open and close); 876b78dc makes the keys once a menu set; the final run pair 1 0 slower, 2 faster (the 20,000-row rebuild rows, noise in run 1's A/A too) and rich-text allocKB noise, pair 2 and A/A 0 slower, 0 faster, no allocation moves; both runs held the lock after 0 s for about 5 min, the idle gate passed first try (CPU 4–5 %); desk at 19:59 and 20:11 UTC two displays (4K at 150 % primary, 1440p at 100 %, 120 Hz); no real window. Tests: (b) the end-of-text theory 24/24 (4 rows fail reverted); (c) the menu bar UIA test fails without the name, the access key or the menu-set reset, the differ model tests (2) and the allocation test fail without their parts; (d) two new and three updated password tests fail (5) without the text pattern; Junction `TheHostCardsFields_AreNamedByTheirLabels` fails without the names. Release: Core 5,513, Headless 2,635, Linux a11y 105, Android a11y 94, Fluent 38, Meridian 715 (5), Junction 1,327 (1); after 876b78dc Core, Fluent and the Headless menu bar tests again. docs/ACCESSIBILITY-PLAN.md updated. |

## Examined, not worth it

From the round 22 surveys (details in `17-reports/r22-*`):

- **layout-list-realize-resets-ancestor-caches** (closed from Waiting; r22-1, r20-1): below the bars; a wheel notch
  resets no cache and only a scroll then a relayout pays, once; VirtualListElement gained only 7fd2735f (a11y).
- **meridian-rest-wake-burst** (closed from Waiting; r22-4): 0 of 4 repeats; Meridian's keyring thread wakes 0 times
  at rest (1 context switch in a whole run).
- **Main's commits on the desktop** (all eight): notifications never make a notifier on the desktop (848be0b2);
  `_app.Post` free; the brand icon touches only the package; `HULTUI_WINDOW_DISPLAY` one read; record-only frames
  opt-in; Tab reveals the focus 0.28–0.33 KB a Tab outside Junction's diff (+0.7 KB with a client); exes +0.43–1.2 %,
  Aperture +6.47 % (mostly Linux code and downloads); rest wakes unchanged (GL apps 10.3–10.7 a second, Vulkan
  112–113).
- **SkiaSharp 4.158.1** (3f673f41, 6adc1e63; r22-2, r22-3): 0 of 261 suite rows' allocKB moved; libSkiaSharp +92 KB,
  libHarfBuzzSharp +460 KB. Junction's render share 50 % against round 21's 33 % comes from a different walk (r22-8).
- **paint/400 faded icons** (r22-2): round 21's "slower in 2 of 5 pairs" is noise; today's code does not explain it.
- **The text corpus on 643f20dd** (r22-5): 0 of 51,393,104 rows differ.
- **Small paint costs no app pays** (r22-2): the dotted underline (16baa660) about 220 DrawRect a frame on its suite
  row; ComboBox's list 3 KB and 11 DrawText a Down; atomic runs +4.4 KB an edit, by design.
- **Cutting each preview still out of its sheet on the CPU** (r22-2): uploads 0.18 MB a still instead of a 17.6 MB
  sheet: step 3's drop frees the GPU and decoded bytes with no pixel risk; a cut keeps the CPU sheets, uploads each
  new still during a scrub, and may change edge texels.
- **nvcuda64's 2 threads after a film** (r22-3): NVIDIA's CUDA runtime, about 10 wakes a second, loaded while a player
  exists (hwdec probing or the zero-copy path); app code cannot unload it.
- **Meridian typing in a 602k-character body** (r22-8): 1,178.7 KB a character, one copy of the text, linear from
  round 20's 89k; textarea-chunked-document's case (parked; this fixture is synthetic).
- **Aperture's second scrub pass fetching the sheets again** (r22-8): by design, 2 are kept.
- **Round 21's caret numbers** (r22-7, a correction): taken with the client inactive; with it active Left costs 1
  raise and 0.88 KB, still small.

From the round 21 surveys (details in `17-reports/r21-*`):

- **apps-aperture-kept-pages-two** (declined by the user, question 85: (a), 2026-12-06): one kept page; film → grid →
  Back → Back keeps its full Home build (184–185 KB in a real window, r21-6); a second page would make it 17–40 KB
  for about +0.27 MB held.
- **reel-desktop-no-http-stack** (declined by the user, question 87: (c), 2026-12-06): Reel keeps the https fallback
  on Windows; disk only (NativeAOT exe 10,400,768 B, 7,961,088 with the skip; run time unchanged).
- **A rest cut after the submit on the half-float offscreen** (r21-2, r21-3): forced F16 only −44 resources / −6.91 MB,
  DXGI local −2.9 %; a paused HDR clip 2 resources (<0.01 MB); a Back out of HDR already ends on a direct frame. If ever
  wanted: `GRContext.CheckAsyncWorkCompletion()` at a frame's begin.
- **Pre-warming the F16/DXGI present path** (r21-3): it would remove a 107–308 ms first F16 present, but every launch
  would pay NVIDIA wakes 116 → 210 a second and +143 MB local.
- **Asking heroes only when a resize drag ends** (r21-2): 10 fetches for a there-and-back 5-step drag; rare.
- **Decoding trickplay sheets at the drawn width** (r21-8): −31 % bytes but resampled pixels; dropping sheets gains more.
- **Meridian TextArea warm wheel** (r21-5, r21-4): 0.58–0.73 KB a notch, mostly the ~3 row strings coming into view; a
  span-keyed cache (medium) for about 0.5 KB a notch.
- **Vesper reader scroll and its per-row grid template** (r21-5, r21-4): 8.5–20.8 KB a notch are rows made (pools
  declined); the `Grid.Of($"...")` parse per row (CommanderApp.Viewer.cs:662) is 8–9 % of a notch, under the bar.
- **The poster cache's URL table** (d1d72d3f; r21-4): at most 2,048 slots, about 40 KB, after 3,253 pictures.
- **TabsElement's costs** (r21-1, r21-2, r21-4, r21-5, r21-7): no app shows a Tabs strip and NativeAOT trims the control
  out of all five exes (0 bytes, frames or events on the desktop). Probe numbers are in the reports: a hit test visits
  about 1 node a tab, a resize step cuts every label (O(tabs)), and with a client a switch builds the a11y tree
  (Waiting a11y-tab-selection-patch).
- **Leaf misses in the paint-shift prototype** (r21-1): 84–96 a step, 0 B; the relayout boundary was declined in round 5.
- **Blame's first narrowing** (r21-1): 40.9 KB a step the first time each width is seen, 7.5 back over the same widths:
  first-time text cuts.
- **Junction Changes Down's 2.09 MB a key** (expert 7's lead; r21-6, r21-8): the worker's colour walk of the newly
  shown file, by design → Waiting text-junction-changes-walk-allocs.
- **aperture-poster-card-cost** (closed from Waiting; r21-6, r21-8): shelf Rights 1.2 KB a key, Back 19.7 KB with
  pages kept; cards are made only on full Home builds.
- **Round 20 step 7's third Back +16 KB** (r21-6): within 1.7 KB of headless in 3 real instances: noise.
- **Long browses evicting kept pictures** (r21-8): the real libraries reach 60 of the cache's 400 entries.
- **painting-controls-paint-bounds stays low** (r21-2): no app shows a faded control without bounds; Tabs draw 0
  opacity layers.

From the round 20 surveys (details in `17-reports/r20-*`):

- **An element side object for rare fields** (r20-4; f9907e4e and 4cbb3556 add 8 B an element, about 1.3 %: Vesper click
  +0.9 %, Aperture Back +4.5 %): folding the rarely set references (`_textInput`, `_transform`, `_contextMenuItems`,
  `_accessibleDescription`, `_position`, `_gridItem`) into one side object would save up to about 40 B (about 6 %) an
  element; under the bars per field, not measured. Every new field costs on every element.
- **Reel's +2.53 MB exe at run time** (r20-3, r20-4, r20-8): working set +0.4–0.6 MB, private within 2 MB, SDR
  window-to-picture 133 against 131–137 ms; disk only (question 87).
- **Keeping ancestor caches on realization** (r20-1): at most 1.2 KB, once a scroll-then-resize (Waiting
  layout-list-realize-resets-ancestor-caches).
- **Pointer moves and screen-position walks** (r20-1): 0.04–0.14 KB a move with 1 hit test and 1 walk of 9–17 hops;
  13–25 walks a frame in real windows allocate nothing. TableView frozen columns: under 1 % a notch.
- **Later rest cutoffs on item pages** (r20-2): the shipped purge already freed page 6; the rest is 14 buffers (0.30
  MB), DXGI 0. Junction's GL Skia cache across 10 theme switches, 10 commit moves and PageDown: +0.05 MB.
- **The rest purge's 92-switch burst** (r20-3): once, inside a 6.3–6.6 ms purge. Reel's early-pause wakes (3.4–7.4 a
  second for 25 s): NVIDIA Vulkan's ~120 dominate, as on base. 88eb8e9d's later HDR read (184 against 161 ms, inside
  mpv): a correctness fix, no extra swapchain.
- **Meridian on Arabic, 470–630 KB a drag step** (r20-5): BiDi rows keep no range by design; a range from each probe's
  result would hold only under ~1–2 px. Junction's ledger at 960, first drag 26.4 → 29.6 KB with ranges: one-time cache
  growth (the second drag 6.5 KB on both sides).
- **Meridian URL typing with Params open** (r20-6): 80–83 KB a key and 1 build (Headers, the default tab, 3.9–4.0 KB and
  0 builds); rare. Kept Home after a resize keeps its scroll offset: benign.
- **TextArea's a11y text made again each key with a reader** (r20-7): by design (Meridian's body 11.82 KB UI-thread
  patch a key, focus-only 0.31); skipping `Merge` when the line starts already hold every paragraph start saves about 8
  B a wrapped line a key. Aperture Back with a reader +51 KB (keeping a kept page's nodes is complex); Meridian URL
  rebuild walk with a reader about 1.5 KB a key; Aperture Home Down's layout-refresh walk with the bridge +3.9 KB a key.
- **Meridian NativeAOT +58 MB on its first launch** (r20-8): the per-exe GL shader cache; equal on the second launch.
  Vesper's Tab with deep trails: 16.0 KB, as Landed.
- **The c74e0563 event watch and the mpv network path on Windows** (r20-4): 0 B, one transition an SDL event; the
  network path is not engaged.

From the round 19 surveys (details in `17-reports/r19-*`):

- **Two images on the F16 (HDR) swapchain** (round 19 step 10b, the user's approved HDR run on the 4K, HDR on, SDR white
  240 nits; Reel playing a BT.2020 PQ clip maximized-sized, 2 and 3 images alternated, 4 launches in 2 holds, no OLED
  wash, 0 driver events): DXGI local 845.6 → 665.7 MB (−21 %; default size 407.4 → 373.6); playback and fades equal (0
  acquires over 1 ms); drags at 2 images 1 of 239 frames waited over 1 ms (3 images 2 of 229; 2 at rest and 3 in the
  drag 5 of 208); validation loaded (a deliberate fault caught) and silent over 364 frames. Declined: with 2 images the
  probe's f16-mailbox drag test hung (Waiting f16-two-images-drag-hang). F16 keeps 3 (e3831bd3 unchanged).
- **aperture-postercache-slot-stall as perf** (r19-8, 186 downloads on the real server): queue wait max 362 ms, 0
  waiters behind 8 slow downloads; bodies p50 0.0–0.5 ms, heroes 3–5 ms, the slowest a cold hero at 563 ms; 0 in flight
  at 22 dumps. A hero lane or a 1.5–3 s timeout changes nothing (step 2 keeps the body deadline for the leak).
- **aperture-item-page-first-build** (r19-6): a film page with 14 cast 141.5 KB warm, a plain one 44–46 KB; aa8b0c6c's
  +34–50 KB is below the 150–165 KB round 18's steps 7–8 took off.
- **vk-fifo-probe-tests-200hz** (r19-3): 6 FIFO minimize/restore runs on the 1440p at 200 Hz with HDR on pass (32 frames
  in the second after the restore), uncovered, raised without activation and fully covered: the occlusion and activation
  guesses are refuted. Round 18's failing log shows a slow desk (2.2 s from the first swapchain to the first SKIPPED,
  against 47–112 ms today); the test could print that time.
- **A rest purge on GL** (r19-2, r19-3): Skia's cache drops 36–45 MB but DXGI local does not move (82.5 → 80.0; 73.6 →
  73.5) and private −2.2 MB: NVIDIA's GL driver keeps the memory. **A smaller Skia budget instead of a rest purge**
  (r19-2): Skia evicts by recency at every flush, so a budget under one frame's working set re-uploads that frame's
  pictures every frame.
- **74e7ba9c's texture per source** (r19-2, r19-3, r19-4): one upload a version (Vulkan 91 / 91), 30 paused frames reuse
  it with 0 uploads, Skia and DXGI flat; the same memory as the old per-frame upload; Reel and Aperture on NVIDIA never
  take that path (interop and `GpuFrameSink`). `EndFrame`'s sweep allocates nothing.
- **449de589 in the apps** (r19-1, r19-2, r19-4, r19-5, r19-8): no app uses `ScrollbarElement` or `DrawTextLine`. On a
  probe canvas: scrolling 3 lines a step 8.6–43.5 KB on real documents, 2.1–2.6 KB over lines drawn before, ~3 new blobs
  a frame; a jump 59–257 KB. The existing scrollbars draw through the same `Scrollbar.PaintAt` arithmetic.
- **Main's other commits** (r19-1, r19-4, r19-7, r19-8): `ButtonElement` 640 → 664 B, `CheckboxElement` 592 → 624 B,
  `ContextMenuItem` 80 B, `CanvasElement` +8 B, `Window` and `FocusManager` +8 B (about 0.1 KB a Junction view build);
  `TextElement` stays 672 B; fc063ffb reads SDL's value only when asked and no app subscribes; f8d069de: no app uses
  `TableView`'s app sort, and `SetSortKeys` returns early on equal keys.
- **ea71cc0a's worker otherwise** (r19-4, r19-7): one MTA thread, 0 wakes at rest; no retention over 30 palette cycles
  with a reader (heap 6.6 → 6.4 MB); 0 untold at 13 closes, `TellNow` 0.001 ms; the worker's take is O(n²) on n = 13–14,
  off the UI thread; Junction's palette close 25.7 M → 3.0–3.4 M frame cycles.
- **Pointer moves and wheel notches over lists** (r19-1): 1 hit test a move (21–46 elements, 0.04–0.10 KB, no frames); a
  notch's work follows the rows made (Junction History 11.5 KB, Commit 18.5, split 29.6; Vesper pane 11.4, reader 17.1,
  compare 30.3; `TextElement` and `BoxElement` 50–65 % of bytes). **PageDown** makes a whole window of rows (Vesper
  reader 216 KB, compare 380, pane 124; Junction History 145): only row recycling would change it (pools declined,
  P4/P5). **Leaf measure keys alone**: ~90 cheap size-zero measures a relayout, under the noise.
- **Text blob reuse while scrolling** (r19-2): Junction's Commit wheel 5.6 new blobs a frame going down, 0 going back;
  Vesper's reader 2 and 0. **Hero mipmaps**: none (drawn near 1:1). **Render-phase bytes on rebuild frames** (Junction
  commit open 213 KB, theme switch 200 KB a frame): mostly the VirtualList realizing rows inside `UpdateContentSize`.
  **Phosphor icons**: 39–54 rasters, bounded across theme switches.
- **Reel's per-frame UI bytes in playback** (r19-3): 0.17 KB a frame, no single source; paused, 0 frames.
- **PosterCache's LRU** (r19-4): `Touch` scans up to 400 entries plus a 48 B node a cached `Get`; about 60 a library
  open, 2.9 KB of ~600 KB (0.5 %). **Vesper viewer open and close UI bytes** (631–716 / 267 KB): expert 5's items.
- **Returning to a width laid out before on a document bigger than the 4 MB layout cache** (r19-5): Vesper's archive
  1,063 KB headless, 1,106 in a real window (188–196 re-breaks), ar 127 KB, big 20–22 KB: one step a return, no dearer
  than a new width (text-wrap-ranges-per-width closed in round 18). **Widths only sized, never laid out**: one step (zh
  20.6 KB). **Vesper's reader drag on the archive**: 44.5–54 KB a step, breaks that really move.
- **TreeDiffer's two child snapshots** (r19-6): 0.2–5 KB a step, 2 % of a History Down. **Aperture grid and Home cursor
  keys**: 0.4–1.3 KB, 0 builds (05cbcb5e's Up and Down too). **ArtWait with healthy downloads**: 0 waits left after a
  settle.
- **UIA otherwise** (r19-7): Aperture's rail click sends 2 focus events by design; Junction's palette Down 8.4 KB with a
  client (virtual rows by design); Vesper Downs with a reader 0.3 ms, 4 raises; `ScrollbarElement`'s range raises
  already coalesced; `TellFirst`'s scans O(handed), at most 14.
- **First launch of a new exe on GL** (r19-8): +41–58 MB private and a longer first frame: NVIDIA's shader cache; a
  second run is equal.

From the round 18 surveys (details in `17-reports/r18-*`):

- **Aperture keyboard browsing** (aa8b0c6c; r18-1, r18-2, r18-4, r18-8): no layout pass on ring or Tab-stop moves; 1
  frame a key, 0.21–0.56 KB render a frame, only bounded layers (disabled page buttons 0.003 Mpx); Tab 0.5 KB; Back and
  Forward fetch nothing and cost the destination page's build, as Escape did; the history is 100 `Visit`s of three
  fields; the season watch builds once in 30 minutes.
- **Aperture's history retention** (r18-4): open/back ×300 1.32 → 1.35 MB after a full GC; 150 different films 1.32 →
  1.62 MB (text caches); `_arrivalFocus` frees 0.0 KB when cleared.
- **Deferring each digit or mark proof** (82c5dd2d; r18-5, `TEXT_PROOFAFTER=8`): Junction's first frame 1,585 → 787
  HarfBuzz calls but 1,462 → 1,345 KB on AOT (−8.0 %, under the churn bar); the start-up bar unlikely (~800 calls of 1–3
  characters). r18-8 bisected Junction start +7.7 % (once a session) and History Down +5 % to bfeea6cf; r18-5 measured
  20 History Downs −8.8 KB with the digit table: low.
- **The 1,172 width hits a split-view sweep** (r18-5): answered by `_cache` at 0 B.
- **4434e4fa against frame pacing** (r18-3): at most one late frame a browse (gaps 23.5–23.7 ms against a 12–20 ms
  cadence; a 6–8 ms pause); the next browse commits ~22 MB again (+5,400–5,800 page faults); working set after two
  browses 150 against 187 MB.
- **The over-allocated swapchain's present in a drag** (r18-3): over 1 ms in most drag frames; the known trade of
  drag-only over-allocation (memory `swapchain-maintenance1`).
- **GL Reel's window-sized cache** (r18-3): Skia 12.49 → 35.74 MB from the default to a maximized size (~4.2 B a pixel),
  cause not proven; GL is not Reel's or Aperture's renderer.
- **Opacity-0 layers after 893de300** (r18-2): Skia draws nothing for an alpha-0 layer (a save plus an empty clip), so
  they hold no GPU memory; Junction's dragged row at 0.4 is bounded (0.026 Mpx).
- **UIA raises a key** (r18-7): HasKeyboardFocus off/on ~5 % of a key's frame cycles with a reader-like client (dropping
  them changes what readers hear); the scroll-percent raise ~4 % of a History walk's frame cycles; Commit → History
  0.6–0.96 M cycles with 0 disconnects; `IRawElementProviderAdviseEvents` never asked for (round 12).
- **Reactivity in Aperture** (r18-6): a Down that brings a new grid row builds once, for its posters landing (→ step 8);
  a Home page turn is 2 builds by design; a film page builds 3 times as it opens (navigation and two loads, network
  timing).
- **`MediaItem` +72 B** (32821b24, 07390651; r18-4): 0.7 MB for 10,000 items. `WebViewElement` 632 → 688 B (3c63f0dc),
  one a web view.
- **BoxElement's share of a reader notch** (r18-1): 24.6 % (4.9 KB, ~4 boxes a row); element size was closed before. A
  relayout boundary at a now-leaf VirtualList: not measured again (round 5: 1–2 %), a large engine change.
- **Expert 2's Junction host at 747–790 MB private** (r18-2): its host builds the settings in-process and skips
  `Program.cs`; the real app's scene ends at 171 MB working set (r18-8). A host artefact.

From the round 17 surveys (details in `17-reports/r17-*`):

- **text-heights-pass-same-height-range** (r17-5): a "same height" width range for Junction's heights pass needs a public
  out-range on `TextMeasure.MeasureWrapped`, for at most −4.9 KB of 27 KB a step (−18 %) on one scene; reusing
  `_diffHeights`' array −1.5 KB (5.7 %). Step 8 measures the height-only ask without API.
- **Swap interval 1 during tweens** (1ff728c0's untried lever; r17-3): NVIDIA's write-combined pool fills the same either
  way (Vesper GL nonlocal 16.03 → 28.52 MB at visit 5, then flat), 90–94 frames per 5 visits on both sides.
- **The 100 ms display-colour poll on Vulkan without events** (r17-3): 13–15 UI wakes a second only when a GL-default app
  is forced onto Vulkan; Aperture and Reel, which ship on Vulkan, use display-colour events.
- **The palette's kept panel layer** (r17-3): +8 MB on GL, +4–5 MB on Vulkan, once a window: below the bar.
- **Keyed diff rows alone** (r17-6): −46 % measures a colour landing, +2 % bytes; only worth it with step 4's recolour.
- **A11y after the gate** (r17-7): a crossing into ≤ 200 items rebuilds the tree (an in-place refresh saves ~35 of 380
  KB, −9 %, readers only); a reader's attach costs 46–58 KB inside the ask plus 68–89 KB of the client's walk, once a
  window; the gate never closes after a reader quits (closing it would make an idle reader's next key silent). The
  kept-label array sized by UI-thread Name asks is a headless-probe trap: a real client asks off the UI thread (+3 KB
  entering 20,000 files, against 469 KB headless).
- **The TokenizeDiff skip on paced keys** (r17-4): at a 400 ms pace the worker walks until the next key either way (28–31
  MB a key on both sides); step 3's win is per finished pass. Vesper's viewer re-colours on every open (12 MB on workers
  a 166 KB markdown open): a cache would help only reopening the same file.
- **Column lists** (r17-1, r17-4, r17-7): ~6–8 KB a cell scrolled in, as rows; hit-testing a reverse walk over ~186
  cells; no app uses columns or the cursor yet.
- **Reel's pixel-path video frame** (r17-2): 0.242 KB a frame (`SKImage.FromPixels`), on the pixel path only; mpv's GPU
  path keeps one wrapper an image.
- **Meridian typing in an 89 KB body** (r17-2): 9.4 KB a frame, the edited line's shaping and the TextArea's incremental
  bookkeeping.
- **Junction's sideways pan, the splitter's press and release, Meridian's send, the player chrome** (r17-6): 0.08 builds a
  pan step; 2 view builds a drag; Meridian's chrome does not build on a send; no player build reads the position.
- **Vesper thumbs and Tab** (r17-8): +0.7 KB a key; 204 KB a Tab on both sides.

From the round 16 surveys (details in `17-reports/r16-*`):

- **apps-gl-native-commit-jump** (r16-8 lead; r16-2, r16-3): NVIDIA's GL shader compiler on a disk-cache miss, not a
  commit. The cache (`%LOCALAPPDATA%\NVIDIA\GLCache`) is keyed by exe name; m156's programs were new on this machine, so
  each new exe's first launch compiled them: +53–59 MB working set kept for that process plus one long flush (23.5–28.8
  ms), once per program per machine after a Skia or driver update. Repeats (ABBA) and five bisect builds equal with a warm
  cache; `__GL_SHADER_DISK_CACHE_PATH=<empty folder>` reproduces it (`__GL_SHADER_DISK_CACHE=0` is ignored on Windows).
  For PERFORMANCE.md: look for a `GLCache` file written in that second before blaming a commit; run a scene twice per exe.
- **layout-wide-step-two-frames** (r16-1, r16-6): a harness artifact. A `SetWindowPos` from another thread draws 2 frames
  on every grow step (shrinks 1); one posted with `InvokeOnMainThread` runs inside the drain's batch since 5b9d12dc
  (step 2). On the window's own thread, outside a batch, every step draws 1 in Junction and Vesper (±120 px, ±4 px, a
  16 ms drag). For PERFORMANCE.md: make resize steps from a Win32 timer callback on the UI thread.
- **after-layout-callback** (question 51; r16-1): `Element.OnLayoutChanged` (5961eaf5, the app team) is that hook; off it
  costs one static read a box written, on a thread-static read and a handler scan a box write plus a
  `ConditionalWeakTable.Remove` an unmount, 0 B a frame.
- **a11y-commit-tab-trailing-frame** (r16-7): an a11y-only pass that draws nothing since 8488c132; gone under the gate
  when no client asks; with a reader it is the designed trailing bounds refresh.
- **junction-chromeparttests-load** (r16-6): no recurrence in rounds 13–16; Junction.Tests 1,161/1,161 twice under load.
- **junction-gitwatcher-burst-test** (r16-6): closed by ba27c80e (the debounce on a ManualClock; `Forget()` drops the
  warm-up callback).
- **HarfBuzz 14.4's cold words** (r16-5, r16-8; plan 18's +193 ns a cold Segoe UI word): every second visit makes 0
  calls; first visits ≤ 1.0 ms once (the rich text editor's open), ≤ 0.10 ms at Junction's start, below the start-up
  bar; Consolas and the CJK UI faces carry 85–100 % of an open's cold calls (not timed). Corpus hashes and app counts
  equal to 8.3.1 (13 of 724,228 widths shaped instead of read). A kept shape plan a (face, script, direction): 0.03–0.95
  ms once a process. Whole-run shaping: Latin calls −77…−84 % but 2.4–2.9× the characters; in place of the word cache a
  Junction drag step would shape ~72k characters against 1,139 (64×); Common-script words would take their run's script.
- **Element size, +16–24 B an element** (r16-4): ff26ad53 (`_accessibleEnabled` over an 8-byte boundary, +8),
  982ce188 (`InheritedStyle.CursorImage`, 72 → 80 B), 9dcd1d92 (`MeasureCache._maxContentWidth`, +8): Junction History
  +3.1 % tree bytes, Vesper +3.2 %, +0.3 % of the heap; the walks' +1.3 % and the suite's +2 %. Packing the bools into a
  flags byte, the float into padding and the cursor image into a side table: −20 B an element, below every bar, medium.
  For PERFORMANCE.md: every Element field is paid on every element of every build; a bool is free only while the byte
  fields have room, and a 4-byte field in an embedded struct can cost 8 (check `GetUninitializedObject` sizes).
- **Kiota's model parse** (r16-4): ~40 KB an item, 25× the JSON, half of it `BaseItemDto.GetFieldDeserializers()` (155
  setter delegates and a dictionary, generated); once a page under one gen-0 GC. Kiota 2.1.6 is −5.6 % a request.
- **A Skia scratch purge after a tween on GL** (r16-3; r16-2's option (d)): NVIDIA keeps the memory in its own pool and
  reservations; sound only on Vulkan (`PurgeScratch`).
- **The posted-work drain's budget in the real Junction** (r16-6): 0 budget stops in 109 passes, at most 2 actions a
  pass; nothing to tune.
- **cc3fb22f in the apps** (r16-6): 0 host-against-host reconciles in all five app suites.
- **The rich text editor's resize, 248 B a block a step** (r16-5): TODO.md's 1,015 blocks 251 KB a step; the apps'
  editors hold short texts.
- **One provider per served item per tell** (r16-7): −0.36 KB a key, key moves only; optional inside step 3.
- **Keys in an empty Junction Commit tab** (r16-2): 16 of 20 identical frames (round 15's declined "keys the apps
  ignore"); Vesper's PageDown at the list end, Meridian's map keys: known.
- **Vesper with the same folder in both panes** (r16-4): 30 KB a key at 100, 1,000 and 5,000 files, flat.

From the round 15 surveys (details in `17-reports/r15-*`):

- **gl-ui-thread-rest-wakes** (r15-3): a sampling artifact. Round 14's driver read each rest's closing mark after the
  next phase's UI work had begun (every nonzero rest was followed at once by UI work; every rest followed by a sleep
  read 0). Exactly bounded rests read 0 UI-thread runs in all 7 passive rests; 900 WinEvents a launch from another
  process woke the thread 0 times. For PERFORMANCE.md: bound a rest window from inside, or sleep after its closing mark.
- **text-bidi-real-window-private** (r15-3, r15-4, r15-5): NVIDIA's write-combined GL surfaces made by a resize's frames
  (`PAGE_READWRITE|PAGE_WRITECOMBINE`, ~11.9 MB each, never resident; walk 1 +19.1 MB on jrepo, +37.4 on the Arabic
  file, walk 2 +1.3 / +11.6), bounded, there without Arabic text too, never on Vulkan: not a leak, not cb6132b4's.
- **mpv-cuda-context-at-rest** (r15-3): the CUDA thread (10.4 wakes a second, beside NVIDIA Vulkan's 115) exists only
  while a player exists and is gone after the dispose; libmpv loads every interop with its render context, so a
  software-decoded clip pays it too (~313 MB commit, ~104 MB resident while open); real films decode through NVDEC and
  need it. Skipping it for software streams needs the codec known before the render context is made.
- **gl-reel-paused-driver-threads** (r15-8): a paused Reel's 98 wakes a second are the NVIDIA Vulkan device's own
  polling threads (Reel's empty player rests at 115 a second, r15-3) and the CUDA thread above: nothing of ours to
  change.
- **vk-format-switch-chained** (r15-3, env-gated A/B of the destroy-first test): chaining the F16 → 8-bit switch saves
  ~30–230 ms once a process (create 339.6 / 136.0 → 13.4 / 12.3 ms, then a ~96 ms first present) and costs ~90 ms on
  each later switch off (~110 against ~20 ms) and ~95 ms on each later switch on (first present 93–102 against 0).
- **text-junction-first-visit-tokenize** (r15-5): a warm ~340-line C# file allocates 1.6–2.5 MB (4.7–7.3 KB a line);
  ≥83 % of the allocation-tick samples are TextMateSharp/Onigwrap types (Onigwrap.Region 12 %, OnigResult 9.5 %,
  OnigCaptureIndex 9.4 %, StateStack 7.1 %) plus Int32[] 27 %; HultUI's TextSpan[] 2.9 %. HultUI already uses
  TokenizeLine2 and stops at the last shown line: what is left lives in the dependency.
- **junction-files-head-key** (r15-6): not reachable. The Files view browses `_selectedCommitHash ?? "HEAD"`
  (Files.cs:92) and History selects a hash as soon as the log lands (History.cs:428–436).
- **A 16 MB width cache for BiDi probes** (r15-5; r15-4's Arabic cache lead): Junction's Arabic drag at 960 80.8 →
  59.1 MB (−27 %), at 1440 −7 %, keeping +8.8 MB; Meridian's drag −9 %; the drags still miss 209–458 new prefixes a
  frame (no cliff); the remaining ~1.1 MB a frame is RTL shaping without the word cache, declined in round 1.
- **The scrollbar tween's mid-curve identical frames** (r15-2): 4 of 28 at 200 Hz × 1.0, 1 of 18 at 120 × 1.0, 0 at
  120 × 1.5; telling them apart without drawing would also drop frames that change pixels.
- **Keys the apps ignore** (r15-2): Meridian's Down on the map, Reel's empty player, Vesper's PageDown at the end draw
  same-pixel frames (the root-handler cause of step 2 (c)) but are rare.
- **UIA `Rebase` over the whole tree per apply** (r15-7): ~1,100 dictionary lookups and 0 B an apply. **Meridian's
  palette typing** 3.9 KB a11y a key (its part). **Vesper's breadcrumbs renamed by position**: a handful a pane.
- **The watcher's per-window limits** (r15-6; `_ask` 256, `_waiting` 4,096): 1 reload per cold build of the
  103-project solution, nothing on incremental builds. **Per-file reads coalesced** (`R15_FILECOALESCE`): only 0–2
  reads dropped in a real window, and the naive version showed the kept diff on 12 of 20 first frames.
- **Folding GetCommit, GetCommitFiles and GetCommitDiff into one git run** (r15-4): −2 of ~10 runs and ~2 % of a key's
  bytes. **Palette open/close retention**: +20 KB over 40 toggles.

From the round 14 surveys (details in `17-reports/r14-*`):

- **media-interop-gl-preload, built and measured (round 14 step 8; DECISIONS.md add547de):** with the opt-in, a Vulkan
  interop window loaded the GL driver on a worker after the device. NativeAOT probe host built as each app's Main, the
  4K at 150 %, before (b4c2e069) and after alternated, idle-gated: Reel opening a film at rest Open → interop ready
  96.5 → 44.0 ms but → first video frame only 196.5 → 177.3 ms; Aperture's first playback 96.6 → 46.1 and 236 → 230 ms;
  Reel started with a film 177 → 162 ms. Only 11–21 ms reaches the frame because mpv's GL context creation takes 76–88
  ms instead of 49–62 when the driver was loaded seconds earlier (a UI-thread load at device creation was as slow).
  Cost in every session that never plays: one more NVIDIA GL thread waking 10 a second for the process's life (113 →
  123), Reel's empty player 108 → 127 MB working set and 106 → 132 MB private, Aperture before any playback 143 → 161 and
  153 → 181 MB. Reverted; the patch (with Aperture's opt-in, no tests) is `r14b8\gl-interop-preload.patch` in session
  41943a9b's scratchpad. For PERFORMANCE.md: judge a driver preload by the frame that uses it; count its at-rest threads
  and memory in sessions that never use it; `SDL_GL_LoadLibrary` on a worker pumps nothing there.

- **Closed from Waiting:** junction-git-optional-locks (6: a content save makes `git status` write the index 0 times in 8;
  with `GIT_OPTIONAL_LOCKS=0` files rewritten with the same bytes stay stale, 192 entries and 2.6 MB re-hashed by every
  summary status; Changes' `git diff --name-status` writes the index anyway; the staging miss is question 58 instead),
  junction-commit-first-visit-frames (1, 8: 1.00 frames a key at 33 ms; at a reader's pace the second frame is the
  colours landing, by design), a11y-label-under-named-button (7: none of the apps' 11 buttons whose label changes does
  so without its card's structure).
- **Layout (1):** keying Junction's diff rows so the colours landing patches them (text measures 137 → 4, but 299
  patches and 312 → 320 KB, +2.5 %); wheel scrolling (1 frame and 8–14 KB a notch; a touchpad's 1/8 notches are
  coalesced to the display rate, 4.6–4.7 frames a notch at 120 Hz); a DPI change (3–4 frames, 0.6–1.2 MB, once a move
  between monitors).
- **Painting (2):** a press on selectable read-only text draws an identical frame (TextElement.cs:354 marks
  unconditionally, and the focus clause would need to know the text draws no focus); Junction's render-phase bytes on
  keys are row realization (97–99 %; paint calls 0.1–0.2 KB a frame); GPU memory at rest (Aperture 11.1 MB after the
  purge, the glyph atlas one 4 MB page: nothing left to purge); hover-style frames with identical pixels (Meridian's rail
  4 in a 1,668-move sweep).
- **GL and Vulkan (3):** extending the Vulkan start-up preload to `vkCreateInstance` (ceiling ~20 ms under the loader
  lock; round 7 measured the driver-load half at −5.2 ms; not without a timed prototype); holding 1 ms through playback
  (~1.4 hint changes a second, ~30–60 µs); the `SurfacePurge` wake (1 a run of size changes).
- **.NET runtime (4):** a git process start costs 27.7 KB (`Run`) / 31.4 KB (`RunAsync`) on all threads, `Process`'s
  stream buffers (only own pipes would avoid them); `_lastCuts` holding one closed document's text (at most one
  string); `SelectRepo`'s 180–240 KB on the UI thread (rare); culture-sensitive string calls elsewhere in `src` (none in
  hot paths).
- **Text (5):** making natural words at a start's second sight (new widths −25…−30 %, drags +14…+33 %); ending natural
  words at the ASCII change scanned from the table's end (several words a start; replaced by step 1 (a)'s rule); capping
  natural-word length (they average 22.7 characters); Korean (the plain path; drags 738–744 KB).
- **Reactivity (6):** AsyncLoader coalescing (let the in-flight result land, then start the newest key): Changes under a
  0.4 s churn 266 → 235 git runs but 30 → 78 builds, 26 → 68 frames, 1.8 → 8.1 MB UI; dropping superseded results is the
  cheaper rule.
- **Accessibility (7):** the wheel (1 ScrollPercent raise, ~0.3 KB a notch); the review editor's formatting bar enabling
  at once (one whole tree an editor focus change, rare; tellable only by changing the tree builder); History search
  renames (~46 Name raises a key; a11y-items-on-demand-sooner would cover them); Reel playback (≤ 4 range raises a second by
  design); 6ac6a675's handler checks (0 B).
- **App workloads (8):** the long "other" frames after a ref move are the bridge, not a timer tick (18.8–23.6 ms at 1 ms
  resolution, gone with `HULTUI_A11Y=0`); Vulkan rest wakes and timer resolution (NVIDIA's).

From the round 13 surveys (details in `17-reports/r13-*`):

- **Closed from Waiting:** size-change-restore-second-frame (1, 3: `SetWindowPos` from another thread draws 2 frames a
  grow, round 5's trap; from the window's own thread, where drags, maximize and snap come from, 1; 9 KB, 0.3 ms render);
  F16 kept drag targets (3: F16 is on only while an HDR video is on screen, ~2 KB a drag frame then);
  meridian-hover-frames-real (2: the probe's pointer column sat in the map list's scrollbar band, whose 0.12 s expand
  tween draws 16 frames at 120 Hz, 25 at 200 Hz, 3 headless); a11y-structural-walk-during-resize (7: the walks come at a
  drag's first step, whose bounds are final, or at one breakpoint rebuild: 0 saved); aperture-cursor-guard-textarea (6:
  the only TextArea is caught at ApertureApp.cs:500, which tests both types).
- **The Vulkan apps' ~112 rest wakes** (3, 4, 8): four NVIDIA driver threads in nvoglv64 (~97, 10, 4 and 1 a second),
  the busiest a 10 ms poll at the 1 ms resolution the device itself holds; a windowless console process with only a
  Vulkan device shows the same. Not ours; unchanged by present mode, OBS's layer, a11y or SDL's hint. Aperture and Reel
  on GL until a video plays would rest at ~10 a second, but that is a runtime renderer switch against the Vulkan-opt-in
  decision.
- **FIFO for 8-bit Vulkan** (3, 8): adds NVIDIA's DXGI threads (97 + 25 a second) and +37 MB local; MAILBOX stays.
- **Replacing the VkSurfaceKHR at the switch to 8-bit** (3): NVIDIA keeps its DXGI path (identical threads and memory);
  only a device rebuild is left (question 54).
- **SDL's 1 ms timer at rest** (4, 8; expert 3's step 8): no own wake saved in any app; NVIDIA Vulkan holds 1 ms anyway;
  the machine-wide effect is unmeasurable here. Kept as step 8 only under question 53.
- **8-bit against F16 paint cost** (2): identical draws, layers, atlas and image textures; F16 adds a 22.8 MB offscreen
  and larger swapchain images. GL's FBO 0 stencil (11.12 MB at 2160×1350) is accounting only, flat.
- **Capping short UI tweens below the display's rate** (2): frames scale with refresh (a 0.12 s tween is 15 frames at
  120 Hz, 24 at 200 Hz); a cap would change smoothness on high-refresh displays.
- **A bigger or 2-way fallback front table** (5): misses are 0.5 % (ja) and 1.6 % (zh) of drag questions. Rank CJK work
  on the real ja/zh fixtures, not round 12's generated one (its 11k new words a width thrash the 8,192-entry word cache
  on their own, hiding step 3's effect: −2 % there).
- **Skipping property raises for elements no client was ever given** (7): ~140 of a resize's 142 raises, ≤ 1,963 calls
  and QIs once a resize after the debounce, 0 managed B; below every bar (a finer form of question 50).
- **da84f4a9's label array growth** (1, 4, 7): 24–40 B an item once an append, only with a reader (`GetItemLabel`
  already resized so). **Wrapper lookup for items served on demand** (7): one uncontended lock and 2 map lookups, 0 B.
  **Native pattern objects** (7): 70.4 KB native a 400-item warm walk, paced by the client, unchanged.
- **Bytes per pointer move that draws nothing** (1): 0.15–0.85 KB on all threads, no frame.
- **Junction History 1.10 frames a key with a pointer** (8): the hover tint really follows the scroll. **Aperture's
  5-frame bursts** (8): posters landing, by design.
- **Empty builds** (6): 0 in 31 headless walks of common actions in all five apps. Watcher misses both versions share
  (index-only changes, a linked worktree's own switch) heal at the next event; pack-refs, gc and config reloads are
  rare.
- **apps-junction-drag-a11y-bytes** (8's lead): the bridge's third of Junction's drag-step bytes is the one structural
  walk at the drag's first step (327 KB, final bounds); closed with a11y-structural-walk-during-resize.
- **Word cache entry size** (4): 56 B × 8,192 = 458,776 B, 65 KB under the LOH line; a 64 B entry would put the array on
  the LOH (keep in mind when the entry grows).

From the round 12 surveys (details in `17-reports/r12-*`):

- **terminal-noop-scrollback-wheel, terminal-row-strings-by-content** (2; closed from Waiting): no app references
  HultUI.Terminal and nothing in it changed since round 10 but the target framework; under "real apps first" no case.
- **vesper-folder-nudge-stale** (6, 8; closed from Waiting): real window, 1 of 40 keys stale at a 33 ms repeat, 0 of 10
  at 300 ms (~0.025 view builds a key, 0.3 % of 282 KB); 0 of 71 frames in the nudge's phase at 100 ms. Headless counts
  59 of 60 stale because the pump runs the posted nudge right after the next key's load starts. Only a 70–370 ms
  listing (a slow share) could pay it.
- **junction-held-key-bigfiles** (8; closed from Waiting): in real time at 33 ms 948–1,149 KB a key on all threads and
  0.10 git runs a key; round 11's 2,367–3,110 KB came from the headless clock. A new file at a 100 ms pace is tokenized
  once (~14.5 MB on the worker), by design (HighlightRest 120 ms).
- **The first F16 replacement's retained memory** (3): +26 MB DXGI non-local, +4.9 MB local, ~+50 MB private 15–30 s
  after one maximize, snap or drag in Aperture and Reel; it plateaus (later resizes ≤ +2 MB); driver-side (8-bit
  returns everything; a rebuild made earlier only moves it into start-up, round 4). Folded into question 49.
- **A resize step made from another thread** (1, 3): a grow draws 2–3 frames (WM_PAINT after the live frame's
  `ValidateRect`), the window's own thread 1; round 5's trap, real only when another process resizes the window.
- **Skipping the second draw of a growing step** (1): built behind a probe switch, not run: no real-app case.
- **GL resource-cache purging, a persistent program cache** (2): budget flat 8–9.4 MB over every interaction and 18
  resizes; 8 lazy program compiles a Junction session, all before the first key; SkiaSharp 3.119 has no API.
- **Resize bytes a step** (1, 3, 4): 6.6–46.5 KB on all threads, re-layout at each new width (caches miss by design),
  0 GCs in 40 steps; Vesper's 15 KB median drag frame (91 KB in WinSxS) is layout at each width; between two widths
  716/685 MeasureSize; rare.
- **Junction History's compact breakpoint** (1): 17 rows remade, 300–421 KB a crossing; the rows really change there.
- **Resize breakpoint rebuilds** (6): 2–4 crossings per 48 width steps, each changing what is shown; 0 on height steps.
- **Start-up proofs** (5): ~440 of Junction's 653 first-frame HarfBuzz calls are digit and mono-ASCII proofs, once per
  process.
- **"Last fallback face if it has the glyph"** (5): not exact (the OS picks another face for 4,054 of 16,931 ideographs
  in ja, 4,249 of 16,740 in ko): pixels would change.
- **Partial-word shaping in wrapped Latin text during a drag** (5): 18 HarfBuzz calls a frame.
- **OS fallback misses in a CJK listing** (5): Vesper 71 + 383 calls, once per page visit.
- **The UIA thunks' managed bytes** (4): ≤ 21 B a raise. **NativeAOT's thread pool** (4): workers retire on their own.
- **Building the a11y tree after the first present** (7): Junction's first tree is 103 nodes, +182 KB; unlikely to reach
  10 ms.
- **A label delegate made anew each build** (7): it skips the off-screen rename check, but no app does it.
- **IRawElementProviderAdviseEvents on the root** (7): UIA never asks for it, so a provider cannot learn "nobody
  subscribed" that way.
- **Spinners at the display rate** (3): none ran in any real launch. **GL drag frame bytes** (3): 1.9–2.4 KB, the
  per-size SKSurface, drag only. **F16 kept drag targets** (3): 2,000 B a drag frame, ~64 KB a 32-step drag, drag only.
- **More start-up frames in a real window** (2, 5, 8): Junction 13–14 frames to settle against 5 headless — loads
  landing in real time, drawn from the caches with 0 extra shaping.
- **Folding the hover settle into a breakpoint's resize frame** (1): 1 frame a crossing with the pointer over the list.

From the round 11 surveys (details in `17-reports/r11-*`):

- **layout-ordered-children** (1; closed from Waiting): Meridian's map, the one app case (618 hit visits a move in round
  10), now 40.5–42.5 at every size; apps ≤ 42.5 (Junction changes wheel 33.5–36.2); only suite rows remain.
- **The map selection drop without the list's layout mark** (1): −46 ComputeLayout a click (41 of them cache-clean), 0
  MeasureSize or KB; risks a list whose width comes from its rows. **Keeping the list's measure cache across a
  render-time `ReplaceChildren`**: 0 saved. **Measure-cache capacity**: fits once forced heights collapse; not raised
  without a case.
- **Paint on .NET 11** (2): `richtext/open 5,000 blocks` +7.2 KB render (+0.3 %, first open, the paragraph layout in
  render); sub-blob misses after a relayout keyed by run object (only the synthetic 600-span row pays, 223.6 a key;
  realistic rows 3; 0 managed bytes); pixel-route frames 248 B (surfaces without GL only); f9094bf7's second frame per
  width-changing step with a pan bar (merges into the next move's frame in a paced loop).
- **GL/Vulkan on .NET 11** (3): no tier-1 or PGO allocation in frame, present or resize paths (every steady round 0.0 B);
  an app element unmounted holding its own `IGpuImageSource` would turn 04238474's gate off for the process (64–65
  frames a second on a held edge with a post), but no app or sample has one (GpuFrameSink.cs:58–59 documents it);
  other-thread bytes 0.5–0.6 B a frame.
- **.NET 11 JIT boxing patterns** (4): a nullable non-int struct boxes 24 B a value in a loop through
  `HashCode.Add/Combine`, a generic `v is null` / `v?.GetHashCode()` on `T?`, or a `Dictionary<(int, W?)>` lookup; single
  calls, `int?`, `EqualityComparer<T?>`, record structs with nullable fields, `HashSet<W?>` don't. None left on a hot
  path in src or apps (40b3c332 was the one). AOT 11 boxes only the generic `IsNull<T?>` loop (unused).
- **Text alternatives** (5): a range-key struct with the default comparer, 25 ns a lookup on both runtimes (slower than
  .NET 10's shape); a non-randomized word hash (Marvin 9 % of the walk; a crafted document could chain a bounded
  cache); the width cache's dispatch alone (595 lookups a step, ~7 µs).
- **Reactivity** (6): `WeakElementRef` derives from `WeakReference`, so each kept key is finalizable (one finalizer run
  and one extra survival when pruned; once a key, not per build); duplicate dependency reads (Junction 10 reads, 3
  distinct; lists reused, 0 B); Vesper folder in/out's 4 builds a key are chained (navigation, listing, preview part,
  nudge), one batch would not merge them; `AsyncLoader.Start` in Aperture's build (once a process).
- **Bridges on .NET 11** (7): UIA identical on .NET 10 and 11 in JIT, TC=0 and AOT (a label edit 0/80/80 B off/tree/UIA;
  a client walk 10.6 B a node; a served item 104 B); AT-SPI over a real D-Bus ±10 B a signal (PropertyChange 188 →
  179–181 B); our `CallMethodAsync` +64 B a call (start-up and status changes only).
- **Apps** (8): Vesper +1.5…+7.9 % and Junction −4.7…+0.5 % between rounds are the machine (the same binary reproduces
  them across days); Junction bigfiles +0.4 % same day; Junction Changes Down over 300 files 294 KB a key, 83 % first
  draws of 26.2 new diff rows; Meridian find typing 59.1 KB and History search 50.0 KB a character (by design); Vesper
  folder in/out 288 KB once per Enter (55 % first draws); Meridian palette with a reader "frameOther" 17.3 of 32.2 KB
  (the overlay, flat since round 8); Aperture Discover Down 0.67 builds a key.

From the round 10 surveys (details in `17-reports/r10-*`):

- **paint-text-lines-seek** (2; round 10 step 14, built and measured, 67185c81 DECISIONS.md): binary search for a long
  label's first visible line (≥ 32 lines, tallest line and sorted flag on the layout, +8 B, exact): `text/wheel over a
  2,000-line plain label` min JIT −2.9 / −4.4 %, AOT −3.7 / −3.1 % (A/A 2.4 % JIT, 0.8 % AOT), rich-text row ±0.5 % / −3.9 %;
  no allocation moved. Real but under the 5 % bar (7–10 µs a step, ~4–5 ns a line); revisit for 20k+-line texts drawn
  every frame. Patch kept in the session scratchpad `r10b14\text-lines-seek.patch`.

- **Steady-state render bytes in the suite** (2): all VirtualList realization in the render pass by design (`TableView
  10k sort` 234 KB, typing beside a 150-line diff 249 KB, `list 100k replace` 143 KB). **Effects** (2): shadow and
  gradient tiles 0 cache misses, 0 B; layers only in scenarios built for them. **Image memory** (2): Vesper decodes at
  target size; `SkiaImageSource` shares pixels. **TextArea draws visible rows only** (2, 5).
- **Bytes per video frame** (3): 14.6 B JIT / 12.2 AOT on the UI thread, all from mpv's 9 `time-pos` changes a second
  (`MediaPlayer.Apply`'s Batch closure, MediaPlayer.cs:276); render 0 B; under the 0.1 KB target. **GPU memory left after
  a web view is disposed** (3): GL +16.3 then +7.5 MB, Vulkan +21.3, flat after; NVIDIA's GL driver pool (reused, not
  Skia's cache, predates 1c69d82a); no framework lever. **F16 vs 8-bit GPU memory** (3): decided in round 3.
- **`Secrets.Resolve`'s variable name** (4): ~1.4 KB of a 47.1 KB drag frame (3 %); goes with step 13. **Hover settle
  under a wheel** (4): 0 B added. **The lent `TreeDiff`'s kept capacity** (4, 7): bounded, holds no node after `Clear`.
  **`SaveMap` writer's int-to-string** (4): off the UI thread.
- **The label cull loop's O(lines) checks** (5): a few µs of a 0.24 ms frame, 0 B; expert 2 proposes the seek (step 14,
  measure first). **HultUI.Syntax's per-line share** (5): 2.0–8.2 %, the span arrays it returns; TextMateSharp 92–98 %.
  **`TextPaintBounds`** (5): stops at scroll views. **aa1e1841's second registries** (5): +378 / +680 KB once per theme.
- **Vesper name prompt, Meridian dialogs, Junction MR title and composer** (6): already build only when something shown
  moves. **Discovery map at 2,000 endpoints** (6): ~35 B an endpoint a click, accepted in round 9 (step 11 removes the
  rest). **Junction History resize** (6): 33.6 KB a step, rows remade only at layout breakpoints. **Reel** (6): no
  typing or full build per key.
- **Bridges' whole-tree walks per structural apply** (7): 0 B, the window's walk is O(n) too. **History with a reader**
  (7): the 300 eager item nodes (on-demand items declined in round 2). **View switch at 600 endpoints with a reader**
  (7): UIA ~175 B a node, the lazy-wrapper lever declined in rounds 1–2. **Probe trap** (7):
  `HeadlessWindow.FindByAutomationId` builds a whole accessibility tree per call (+850 KB a click at 6,073 nodes inside a
  step); find elements once, outside the step — a guideline note.
- **Junction Files search Down's 96 TextArea measure misses** (1): O(1) each, 0 B. **35a973cb per frame** (1): one flag
  read, one ~7-parent walk after a change of children.
- **Junction diff find Enter +1.0 %** (8): bimodal noise over 13 runs in 6 trees. **Vesper Tab 92.2 KB**, **Meridian
  method pick 149.5 KB** (8): once per action, unchanged. **Reel playback 0.8 KB a frame** (8): the fake backend.

From the round 9 surveys (details in `17-reports/r9-*`):

- **junction-leads' old-side state convergence between hunks** (5): at best lines walked 82.2 → 68.2 % of new-side
  lines (−17 %) over 466 files, off the UI thread, an `IStateStack` compare per hunk; closed.
- **A long-line cap per grammar** (5): worker time only, DECISIONS.md declined a table; HTML's 2,000 bounds a minified
  inline script at JavaScript's cost (79 ms). **Counting non-ASCII by advance** (5): −25 % of one file's once-per-open
  cost (TODO.md), out of proportion. **Pretty HTML/XML** (5): worker, once per response, and it lowers the open bytes.
- **Lazy UIA wrappers** (7, again): 4.06 KB of 36.5 a reader-on Aperture grid Down (11 %), ~207 B a node added; declined
  rounds 1–2, no new scaling evidence. **AT-SPI cache add/remove per node** (7): push-based by design. **Meridian's new
  views with a reader** (7): 1–9 % over bridge-off, 0 trees.
- **RGBA16F interop image for an 8-bit page on Vulkan** (3): 13.5 vs 6.7 MB, 4.6 % of the process, Vulkan opt-in.
  **Closing the WGC frame pool on hide** (3): 0 MB in this process. **Web view open/close cycles** (3): GL +7.5 MB once
  then flat, Vulkan flat; browser processes exit with the last controller. GL drag frame 2,080 B and the driver's drag
  commit (3): as rounds 2 and 5.
- **Meridian find typing +8.5 %** (8, 2): the response Part 47.1 → 51.1 KB a character after main's Request tab and
  toggles; under the bar. **Response tabs** 53.1 KB a click, **Discovery** once per action (8). **Vesper transfer
  frames +21 %** (8): timing; no round 8 commit touches transfers.
- **Meridian dialogs** (4, 6): typing 0.22–0.59 KB a character, 0 builds; 200 open/type/close cycles 0 B retained.
  **Request tab `PrettyJson(sent.Body)`** (4): the sent body only.
- **Other row-level `Opacity` in apps** (2): Junction resolved review cards, clone list, dragged repo row; Meridian
  locked option rows, sending/stale response, runner row; disabled buttons — transient or a few layers.
- **Bounded, not leaks** (4): Linux/macOS `KeyringMemo` (one entry per secret), Aperture's per-shelf `KeptElements`
  (max(64, 2 × live)), the artwork memo (1,024), Vesper `_ringMoved` (two cells), `Restyle` (a `VisualState?` struct, no
  delegate). **b0ae053b's `PositionFromPoint` / `TickSelectionEdgeScroll`** (1, 4, 5): O(depth) and 0 B; no idle wake.
  **Vesper `MoveRing`'s linear search** (1): at most what is on screen, 0 B.

From the round 8 surveys (details in `17-reports/r8-*`):

- **runtime-element-layout-state phase 2** (1, 4): elements made × ~70 B are 4.0–7.6 % of a key's bytes in every walk,
  retained −1.5…−2.3 %; round 7's builds made fewer copies. Under both bars; closed.
- **layout-patch-keeps-layout-dropdown-expander** (1): a Fluent rebuild lays out 16 and 9 elements; closed.
- **Palette rows follow their item** (1): Junction palette type+erase −7.9 %, suite −1…−2 %; would change the documented
  `palette-row-N` automation ids.
- **Junction Files' 149 measure misses a key, grid/edit's auto column, TableView column resize, Vesper same-names
  misses** (1): the relayout boundary (round 5), the scenario's design, no app, small.
- **Snapping text blobs' x fraction** (2, 3): wheel steps are whole layout pixels (40 at any scale), so only touchpad pans
  add cache entries; snapping x moves glyphs.
- **VirtualList realization in the render pass, History's affordance shader per key (0.7 %), palette Down's 3.7 KB of
  overlay text, canvas and halo text, disabled buttons' groups** (2): by design, under 1 %, or no app draws them.
- **3b94edc2's pixel-frame size reads, `SaveFrame` readbacks** (3): once per video frame; only when a frame is asked for.
- **`UiaDisconnectProvider` per drop, `_nativeLock` per lookup, `LocalPosition` O(depth), the `AsyncLocal` ambient
  application, `KeptElements` retention (max(64, 2 × live)), a kept `TreeDiff`** (4, 7): ≤ 0.5 a key, 0 B, or bounded.
- **Junction big files' gen 2, the CRLF third copy** (4): 0–1 per 100 keys, background GCs; split without the `Replace`
  copy (JunctionApp.Files.cs:630) only if it ever matters.
- **A kept touched-rows array, a long-line P per grammar, 600-span typing, TextArea typing with a reader, emoji labels on
  the BiDi path, multi-font `LineSource`, richtext/open cache misses** (5): trades retained memory for churn (−6.7 % a
  Meridian send), declined in DECISIONS.md or round 1, or needed.
- **Framework batching of the main-thread drain or of `MarkDirty`** (6; the drain half SUPERSEDED 2026-11-15 by round 15
  step 5, 5b9d12dc, question 62 (b): an audit of apps/, samples/, src/ and tests/ found no such site): an await continuation that writes and then reads
  would see the old tree, in 5 apps; the two app sites (step 4) get the same win. **Junction Changes' diff pane as a
  `Part`** (6): ≤ 13 of 376 KB (−3.5 %). **Kept Brief columns** (6): gone with step 7.
- **A node-with-children's own change in place; the bridges' whole-tree pass per structural apply** (7): ≤ 4.5 % of a
  stage, +6 % on caret keys after 4+ stages in a row; a constant factor, 0 B.
- **Junction Changes' caret at 300 files** (6, 7, 8): 83 % render of the reached file's diff rows, which are needed; build
  12 %; the reader 4.5 % of a stage.
- **Commit view's all-thread rise after 1e914972** (8): the grammars' first use moved from History's prefetch to the
  Commit tab (bisected; the second stretch 285.6 → 293 KB, GCs equal). **Junction Files all-thread +7.5 %, Meridian's
  method pick, History search's chrome** (8): off the UI thread, once per action, 1.7 KB.

From the round 7 surveys (details in `17-reports/r7-*`):

- **vk-startup-preload** (3): a worker loading `vulkan-1.dll` before `SDL_Init` cuts SDL's load 73–82 → 2.5–3.4 ms but
  grows `SDL_Init` 15–17 → 44–55 ms (loader lock); AOT min −5.2 ms, under the 10 ms bar.
- **Two same-size redraws after the first frame** (3): Windows' post-show WM_PAINT runs `OnWindowResized` at an
  unchanged size, then a frame after MOUSE_ENTER; after the first present, once per window.
- **GL `BeginGraphicsPreload`, `opengl32.dll` in a Vulkan window** (3): no new evidence; a one-off DLL load.
- **atspi-kept-tab-retire alone** (7, 4): one map operation instead of two saves ~1 % of the step; the `Count` locks
  are the cause (step 1).
- **Rebuilding only the changed container's a11y subtree** (7): −10 % Changes, −2.4 % Aperture; the in-place walk is
  step 7.
- **runtime-element-layout-state phase 2 alone** (1, 4): ~70 B of cold fields per element, −2…−9 % a key (Waiting, low).
- **Sticky rows' second O(n) pass** (1): ~300 calls a key at 300 files, 0 B. StickyRows twin cost +0.3 KB (+3 %).
- **Changes wheel at 300 files** (1, 8): the approved trade; breaks even at ~220 notches per arrow key, a mixed
  session −92 %.
- **The drawn line's second pass after lazy runs** (5): at most +2.6 % time; wheel rows 3.3–4.7 KB/step.
- **BiDi rows' `GlyphPosition[]`, text/create, a richtext/open closure, tokenize vs file size** (5): declined RTL
  cache, element size, 3.5 % under the bar, flat per line from 500 to 4,000 lines.
- **`Canvas.LocalClipBounds` per paragraph, steady render bytes, layers, rounded clips** (2): flat by depth; 0 B;
  opacity only; GPU work.
- **Coalescing `MarkDirty` in a dispatch** (6): doubles happen on one-off actions only. P5a stands (reconcile 9 % of a
  Meridian URL key at most).
- **Retained +470 B a dialog cycle** (4, round 6's question): the dialog's label names the cycle, so the text caches
  keep a new string each open; a constant label is 0 B over 1,400 cycles. Bounded caches, not a leak.
- **`TokenizeDiff`'s cancelled `Task.Delay` throw, `AtSpiServedItems` key copies, kept-tab object pooling** (4): under
  0.1 % of a key; only when a served list shrinks; no app keeps tabs.
- **Vesper Tab (102.8 KB, 93 % build), Meridian find's search (24 KB a character), Junction big files at 33 ms** (8):
  once per action; needed; timing, not a leak.

From the round 6 surveys (details in `17-reports/r6-*`):

- **meridian-history-aot-p90** (4, 6, 8): two regimes, not a runtime effect — the walk's first ~22 keys have the
  selection on screen (64 made, 16 laid out, 63 KB/key), later keys don't (48 made, 0 laid out, 46 KB; the total
  comparison's "same bytes" was off by +16.6 KB/key); the slow stretch moves between reps in both trees with identical
  counts. It exposed meridian-history-selection-offscreen (step 7).
- **palette-row-keys** (6): keyed by `Group|Title|Detail`, bytes +3 % bridge off and +11 % UIA, trees 0 → 0.75 per step
  (reordering kept rows is structural), patches 122 → 253. Replaced by palette-virtual-rows (step 9).
- **live-frame-requests-public** (3, 4): no consumer; be2ade23 draws a posting source at the timer's rate.
- **apps-tokenize-on-ui-thread** (5, 8): no tokenizer share on the UI thread in History, Files or Commit.
- **a11y-box-selected-patch** (7): the only producer is a tab switch, which also swaps a 901-node panel.
- **a11y-in-place-fallbacks** (7): 4 of ~1,150 refreshes; the composite grid's are real structure changes, kept to 20
  trees per 120 notches by the backoff.
- **Button `IsEnabled` flip, tab-switch wrappers, Junction History search tree** (7): once per user action, or under 5 %
  of a key; the AT-SPI part falls to step 15.
- **RowHeights height function per rebuild** (1): 20,000 calls, 0 B, array lookups; skipping needs an API.
- **Flex-shrink heap arrays above 64 items, hit-test enter/leave allocation** (1): 0 calls; 0.1–0.24 KB a hover step.
- **Keeping pool threads alive; the GL per-frame driver spin** (3): the walk never recurs; the spin is `glGetError` under
  NVIDIA's threaded driver (DECISIONS "One submit per frame").
- **`BoundingRect` O(depth)** (4): app trees are depth 2–3 (23–83 reads per hit test).
- **Retained heap over open/close cycles** (4): growth is the text pipeline's byte-bounded caches and the blob map; no leak.
- **Reel headless 0.6–0.7 KB per frame** (4): the fake backend and virtual clock; the real AOT window reads 90–111 B.
- **Rich document `Blocks` copy, BiDi `GlyphPosition[]`, emoji itemize substrings, an exact run array** (5): public API,
  a declined RTL word cache, lazy runs (step 14), or −1…−4 %.
- **Spanned-line composes, render-time cull visits, rounded clips, image decode, video pixel path** (2): needed anyway,
  layout-ordered-children, GPU-side, already bounded by every app, or 248 B a frame.
- **Mounts without unmounts** (6): patched-away twins count as mounted; not a leak. Reconcile pooling (P5a) stands at
  2.4–8 % of a key.
- **runtime-element-layout-state** (4; build step 8, declined f556f089, docs/DECISIONS.md): layout state in its own
  object made Box 584 → 384 B and Text 656 → 456 B unlaid-out (+48 B laid out) and cut bytes a key −16 % Junction
  summary, −15 % Meridian URL, −12 % Meridian History, −4…−10 % Vesper/Aperture (retained +0.9…+1.6 %; audit identical
  in 163 scenarios), but the box read moved off the element cost `scroll/wheel 5,000-row list` +8…+14 % (flat with a
  16 B box copy kept inline) and `layout/resize 2,000-row list` +3…+5 % on AOT (A/A ±1 %; inlining the setter still
  +2…+4 %). Patch kept in scratchpad `r6b8/change3-final.patch`. Phase 2 lead: fields no per-element pass reads
  (focus, a11y-observer and overlay-host references, `OverlayOrigin`, Text selection; 50–100 B a copy) can move out
  at no time cost.

From the round 5 surveys (details in `17-reports/r5-*`):

- **paint-subblob-trusted-face-bounds** (2): Consolas −10.5 % glyphs (≈ −2 % frame by round 3's ratio), Segoe
  UI/Arial −30 % but no app draws dense colour in them; 81 → 515 `GetGlyphWidths` per rich text keystroke.
- **paint-drawspannedline-overlap** (2): no new span producer; a latent contract, closed.
- **Bitmap-strike faces** (Courier New Regular, Calibri) drawing whole runs per stretch (2): no app colours text
  in them; would need per-ppem bounds and a new pixel A/B.
- **reconcile-restyle-on-change (b)** (6): style allocates 0 B; resolves = patched + made; time only in a 1–2 %
  phase; the component splits remove the patches instead. Closed.
- **Reconcile pooling (P5a)** (6): reconcile bytes ≤ 5 % of a key (Vesper 8.8, Meridian 12.0 KB). Stands.
- **`MonospaceAsciiAdvance` on `IMeasureContext`** (5): Junction's and Vesper's own (n + 1) × advance rule already
  holds for their faces; no byte would change.
- **A VirtualList measured as a leaf** (1): resize misses −25 % but it moves geometry (Junction Commit text
  measures 15 → 60). FlexBasis(0) on Vesper's dual panes (−20 % resize misses) is an app guideline.
- **Relayout boundary** (stop at an element whose size is unchanged) (1): a large engine change; app lists are
  virtual (~30 rows).
- **RGBA8 interop image on 8-bit swapchains** (3): 8.8 MB of 600 MB GPU memory (1.5 %).
- **A video in a second window during a drag** (3): no app opens a second video window.
- **GL resize re-wrap** (3): FBO 0's size and flip must match; cannot keep.
- **TextArea document as one string** (4): see Needs the user, round 5 question 3.
- **Two loop passes per drawn frame** (4): a pass with no frame allocates 0 B; the loop's design.
- **Junction LOH at session end** (8): live data equal (68.0 vs 68.1 MB); LOH free space by GC timing.

From the round 1 surveys (details in `17-reports/`):

- **Layout:** MinContentHeight outside the cache; layout/resize 2,000 rows at the semantic
  minimum; wrap chips, baseline, aspect tiles; sticky; TableView sort; element size (P5c);
  VirtualList wheel realization.
- **Painting:** per-draw shadow/gradient/dash objects; run blob cache bound; per-label
  layout lookup; SaveLayer/clips; picture caching (damage-rect decision); canvas context.
- **GL/Vulkan:** GL cache limit/purge; FBO 0 without stencil (pixel risk); video GPU
  churn; start-up GPU work (no program cache in SkiaSharp 3.119.2); F16 MAILBOX base cost
  (decided); MSAA atlas resolve (paint-side).
- **.NET:** overlay and row-replacement leaks (none); icon raster caches; Junction
  highlight prefetch (TextMateSharp); Vesper KeyChord enumerator; LINQ in the frame path
  (none).
- **Text:** RTL word cache; plain path for emoji/ZWJ; layout cache size; ICU breaks;
  word cache bound; moving line starts out of Render; incremental rich text paragraph.
- **Reactivity:** batching of signal writes (works); effects on unchanged inputs (skip);
  generated `[Reactive]` code (no boxing); TrackRead dedupe; reconcile pooling (P5a); new
  tree ~930 B per element.
- **a11y:** `RuntimeHelpers.GetHashCode` lever (stale); lazy wrappers; PropertyChanged
  duplicates (none); idle/caret/hover (0 rebuilds); Tab focus; shrinking
  AccessibilityNode (later).
- **Apps:** style and non-realize layout shares; idle loop bytes; start-up (no new lever);
  Junction start-up allocation (app git loading).

- **Round 2:** layout-virtuallist-keep-rows (prototyped: +6 % bytes, the template is 88 % of
  realize); moving realization out of render; reconcile-persistent-child-in-place and
  reconcile-unkeyed-shrink-linear (no app hits them); gl-image-retained-after-dispose GL
  half (NVIDIA driver pool; guideline: decode at the drawn size); paint-cover-half-pixel-crop
  (quality, not perf); a11y-scrollpercent-role (no such use); lazy UIA wrappers; Vulkan
  driver-side private bytes; GL scratch purge after resize; skipping shaping of "short"
  lines (no proven bound); apps-junction-heap-growth (not a leak: bounded caches + garbage).

- **Round 2 build:** gl-vk-one-submit-per-frame (462cb42, DECISIONS.md "One submit per frame"): GL glGetError 3 → 1 and F16 submits 2 → 1 per frame, but frame time only −0.8…−4.5 % (JIT/AOT) because the driver wait moves from Flush to Present; pixels identical; reverted. So round 2 question 12 (no-op glGetError) is moot.

- **Round 3:** gpu-aperture-startup-swapchain-x3 (the second swapchain costs 0.7 ms; dropped);
  Vulkan display-colour poll (~1.1 KB per poll, only without colour events; becomes a deadline in
  step 10); F16 vs 8-bit GPU memory (decided); base ScrollView's render-time extent rescan (only
  Junction Files pays; goes with step 14); Junction Files' TextArea leaf misses (no
  MeasureContent); style-pass allocation on mount; an identity-first blob lookup (+38 % bytes;
  sub-blobs remove the hashing); Aperture's one SaveLayer (disabled pager button); gradient cache
  misses while resizing; reconcile array snapshots (4.6–7 % of rebuild bytes, P5a stands);
  fading the VideoPlayer bar alone; a11y-videoplayer-layout-refresh (folded into step 15);
  a11y-atspi-richtext-tables alone (−10 %, superseded); `GpuFrameSink` closures (<1 % of Reel's
  frame bytes); `LruCache.Counted` half-bound (needs a label over 2 MB); keyed item rows'
  `_retained` dictionary; TextArea document as one string (rope changes the public `Text`);
  richtext/open layout-cache misses (served by memos); Command palette shape misses; flush share
  under a shared GPU (462cb42); working set and start-up (no new lever).

- **Round 4:** componenthost-patch-keeps-layout (never patched: a persistent host is re-added);
  element-forced-size-nan (−1.3 % retained); a VirtualList measured as a leaf (1–2 %); MeasureCache
  evictions (TextArea Size.Zero; the diff list, covered); TableView column resize (no app);
  junction-watcher-self-reload (0 reloads in 44 real starts; the flake is the test fixtures');
  idle-wake-latency-p90 (OS resuming a long-parked thread; only waking often removes it — question 4);
  JIT vs AOT bytes (101/122 within 1 KB); native blob leaks (none over 200 cycles); TableView sort AOT
  placement; no cull above the first clip (suite artefacts); line cull in multi-line DrawText; Skia glyph
  cache limit (0.03–1.29 MB used); pixel-path video frames (needs more native functions); sub-blob map
  stale keys (bounded); blob-lookup hashing (+8 B per run); TextArea as one string; ShowLines version
  check; rich text GlyphPosition (retained trade declined); the log's unique-word shapings; SpansOf
  wrapper; persistent host moved by its parent (no extra a11y rebuild today); text caret moves in
  TextInput/TextArea; reorder signal cost; instance/device on a worker; extension enumeration; minimized
  walk with a video sink (≤12k visits/s); purge waiting while parked; F16 first swapchain replacement;
  extra F16 submits (462cb42); WebView interop on resize (no app); Vesper viewer PageDown; Meridian
  (flat, text-open and components remain).
- **Testing trap (round 4):** DirectWrite text is not byte-identical between two draws in one process
  after Skia's glyph strikes are purged (A/A differed in 4–5 of 120 frames; 0 with a 512 MB cache) —
  pixel A/Bs on system fonts need an A/A control. It explains round 3's unexplained 1–4 pixel diff.

## Needs the user

No question is open: 94–99 (round 22's survey), 100 (its step 1), 101 (its step 18), 102 (its step 19), 103 and
104 (its step 20), 105 and 106 (its step 13), 107 (the re-hear list), below, were answered 2026-12-17 and 2026-12-18, all (a). The answered questions are in the archive
([round 19's 79–83](17-performance-team-ledger-archive.md#needs-the-user-round-19),
[round 18's 73–77](17-performance-team-ledger-archive.md#needs-the-user-round-18),
[round 17's 69–72 and 72b](17-performance-team-ledger-archive.md#needs-the-user-round-17),
[round 16's 66, 67 and 68, with round 15's 64](17-performance-team-ledger-archive.md#needs-the-user-round-16),
[round 15's 62, 63 and 65](17-performance-team-ledger-archive.md#needs-the-user-round-15), [round 14](17-performance-team-ledger-archive.md#needs-the-user-round-14),
[round 13](17-performance-team-ledger-archive.md#needs-the-user-round-13), [round 12](17-performance-team-ledger-archive.md#needs-the-user-round-12),
[round 11](17-performance-team-ledger-archive.md#needs-the-user-round-11),
[round 10, with round 9's 26 and the earlier 10](17-performance-team-ledger-archive.md#needs-the-user-round-10),
[round 9](17-performance-team-ledger-archive.md#needs-the-user-round-9), [round 8](17-performance-team-ledger-archive.md#needs-the-user-round-8),
[round 7](17-performance-team-ledger-archive.md#needs-the-user-round-7), [round 6](17-performance-team-ledger-archive.md#needs-the-user-round-6)). Search it by candidate id
before asking anything an earlier round asked. Recommendations in brackets. Question 50 (a11y-gate-on-client)
was answered "not yet", then **build** (2026-11-16; built in round 16); 51 (after-layout-callback)
"only if another app needs it" (closed by 5961eaf5); 57 (text-open-measures-every-line, full) "not now" (Waiting);
72b → (2), built as round 18's step 1; 73 → (b), 74 → (c), 75 → (a), 76 → (a), 77 → (a) (round 18's steps 11, 12,
3 and 7; 74 (c)'s HDR run held as round 19's step 10b: F16 keeps 3 images); 79 → (b), 80 → (b), 81 → (a) (round
19's steps 12, 10 and 13); 82 → (b), 83 → (a) (round 20's steps 1 and 2); on 2026-12-06 78 → (a), 84 → (a)
with a CHANGELOG.md note, 85 → (a), 86 → (a), 87 → (c), 89 → (b) (done), 90 → (a) and 91 → (a) (round 21's steps 8–12);
on 2026-12-07 88 done by the user with Narrator and NVDA (Waiting a11y-reader-check-r21-findings), 92 → (a) and
93 → (a) (Waiting junction-wrap-off-line-numbers); on 2026-12-17 94–99 → (a) (round 22's steps 11 (e), 13, 14,
15, 11 (f) and 10 (e); 99 (a) reopens 92 (a) on Windows), 100 → (a) (step 18), 101 → (a) (step 19), 102 → (a) (step 20), 103 → (a) (step 21), 104 → (a) (step 22); the texts are in
[the archive](17-performance-team-ledger-archive.md#needs-the-user-rounds-1821)).

94. **Junction's diff: should Tab skip the code lines?** (1 with 7; a regression from main's 8869e7a7, "Tab reveals
    the focus"): every code line in a diff is a selectable label, so each is a Tab stop. Since Tab scrolls to what it
    focuses, Tab now walks the whole diff one line a Tab and leaves it only at the file's end (before 8869e7a7 it left
    after the lines on screen); 0.33 → 11.6 KB a Tab, 38.3 KB with a screen reader. (a) Take the code lines out of Tab
    order in Junction (a click still puts the cursor in them, so selecting and copying work); (b) make HultUI treat a
    group of selectable labels as one Tab stop (every app; a framework behaviour change). [(a): tiny, Junction only;
    Tab then moves between the diff's controls as before. (b) can follow if another app needs it.]
    User, 2026-12-17: (a).
95. **Fixed-width pan: may long lines reach the cell's edge?** (1; layout-pan-fixed-content-width): a pan step would
    only repaint (4–5 → 0.11 KB a step in a real window, Junction's diffs and Vesper's reader). Pixels change only
    when panned far right in Junction's split diff and Vesper's compare: long lines run to the cell's edge instead of
    stopping 10 px short. Images in the scratchpad `S22\r22-layout\`: `crop-live.png` (today) against
    `crop-fixed.png`, `split-live-124.png` against `split-fixed-124.png`. (a) Build it; (b) build it and keep the 10 px
    strip (more work, unmeasured); (c) leave it. [(a): today's strip is a side effect of the label's padding landing at
    the edge.]
    User, 2026-12-17: (a).
96. **Vesper's wrapped reader: estimate heights off screen?** (1 with 5; vesper-wrapped-reader-resize-all-lines):
    resizing with a 1 MB file wrapped costs 2.6 MB a step, because every line is measured each step. (a) Measure only
    the rows near the screen and estimate the rest, anchored on the top line: the text on screen does not move, but
    the scrollbar thumb's size and place may shift a little as estimates are replaced (as in browsers and editors);
    later the same for Junction's wrapped diffs; (b) leave it. [(a): about −90 % a step on big files.]
    User, 2026-12-17: (a).
97. **Dropdown, DatePicker and menu popups** (1; controls-anchored-popups): (a) an open Dropdown list or DatePicker
    calendar follows its control when a resize moves it (as ComboBox's list does), and a Dropdown list or menu taller
    than the window gets a maximum height and scrolls (Junction's merge-request target list runs off screen in a repo
    with many branches); (b) only the maximum height; (c) leave both. [(a): small each; a behaviour change in every
    app that uses them.]
    User, 2026-12-17: (a).
98. **Name Junction's icon buttons and its diff list?** (7; junction-reader-names-unasked): icon buttons have no name
    today, so a reader says only "button". (a) Name each from its tooltip without the key hint, and name the diff list
    "Diff"; (b) leave them. [(a): a reader then says what a button does; not among your findings, so asked.]
    User, 2026-12-17: (a).
99. **Password fields: match the native box?** (7; finding 3b; reopens question 92 (a)): today a masked field offers
    its bullets as text and as its value. A native Windows password box (measured) offers no text pattern, an empty
    value and IsPassword. (a) Match the native box on Windows: readers use their own password speech, and a masked
    field's caret boxes go; (b) keep question 92's bullets. [(a): readers know the native box's shape, and your
    Backspace finding may come from ours. Met about once per account.]
    User, 2026-12-17: (a).
100. **Reel's seek-bar preview shows no pictures: fix it?** (3; found in round 22's step 1): our libmpv builds have
     no image encoders, so every still Reel asks for fails after it has been decoded, and the preview card stays
     empty. (a) Take the still as raw pixels (mpv's `screenshot-raw`): no encoder, no PNG and no temp file, and the
     preview starts showing pictures as designed; (b) stop asking for stills in Reel until it is fixed (saves the
     decode work); (c) leave it. [(a): the feature then works, and each still costs less than today's failed PNG
     round trip.]
     User, 2026-12-17: (a), "fix the Reel preview with screenshot-raw".
101. **Reel's stills: follow the card's drawn width?** (3; round 22's step 18): stills are now made at most 352 px
     wide (the card's 176 points at 200 %), about 279 KB each and 33.5 MB for a film's 120. A public still width (an
     optional value on `MpvFrameSource` or `ScrubPreviewCache`) would let Reel ask 176 points × the display scale: at
     100 % about 70 KB a still and 8.4 MB a film. (a) Add it; (b) keep 352 px. [(a): 4× less memory at 100 %, sharp
     at every scale; one small public setting.]
     User, 2026-12-17: (a).
102. **A picture drawn at its own size: on whole pixels?** (2, with 3; round 22's step 19): Reel's stills are now
     made at the card's drawn width, so at 100 % a still is drawn 1:1. The card lands at fractional device pixels
     (x 221.555, y 418.709 in a probe) and `SkiaRenderContext.DrawPixelFrame` does not snap, so the still is
     resampled and looks slightly softer than the old 352 px still drawn at half size (a fine checkerboard: mean
     step 37.0 → 31.3; frames in scratchpad `r22b19\frames\crops\`). (a) In `DrawPixelFrame`, put a pixel frame
     drawn at its own size on whole device pixels (every app; such pictures move by under half a pixel and turn
     sharp; goldens may change); (b) round only Reel's card to whole pixels; (c) keep it. [(a): 1:1 pictures sharp
     everywhere, fixed where the cause is; a pixel change.]
     User, 2026-12-17: (a).
103. **Ratio images in a column: as tall as their picture?** (1, with 8; round 22's steps 19 and 20): an `Image`
     with `Width` and `AspectRatio` in a `Flex.Column` gets a height floor of the larger of `width / ratio` and its
     picture's pixel height (LayoutEngine.cs:1425–1430), so a picture made at device pixels makes its box too tall:
     Reel's card at 150 % and 200 % is 176×148 and 176×198 units for a 176×99 picture, empty scrim above and below
     the still (scratchpad `r22b20\frames\h1-y4m-at2-change-card.png`; before step 19 at 100 % too). CSS takes the
     smaller of the two for a replaced box (flexbox §4.5). (a) Follow CSS for images (every app; such boxes shrink to
     their ratio and what sits below moves up; check each app's ratio images); (b) fix only Reel's card (a set
     height); (c) keep it. [(a): the bug fixed where it is; a pixel change.]
     User, 2026-12-18: (a).
104. **Whole pixels for GPU video frames and still bitmaps too?** (2, with 3; round 22's step 20): step 20 puts a
     pixel frame drawn at its own size on whole device pixels (sharp, and 2.4× faster to draw). The same softening
     remains in `DrawGpuFrame` (a 1:1 video frame through GL or Vulkan interop at a fractional origin, e.g. centred
     by Contain on a half pixel) and in `DrawImage` of a still bitmap drawn 1:1 (linear sampling with mipmaps).
     (a) The same rule for both (every app; such pictures move by under half a pixel and turn sharp; goldens may
     change); (b) GPU video frames only; (c) keep them. [(a): one rule for every 1:1 picture; a pixel change.]
     User, 2026-12-18: (a).
105. **Long-line rows in Junction's unified diff: line up at offset 0 too?** (1, with 8; round 22's step 13):
     with step 13's fixed content width, a pan step only repaints (Junction split 10.33/24.00 → 0.19/0.11 KB a key
     and a wheel notch). The approved pixel change (line ends at the far-right offset) shows as expected, but one
     more region moves: in a unified diff at offset 0 (the default when a diff opens), rows whose line is very long
     (838 characters) today shrink their 16 px sign column to 14.23 px, so their sign, bars and code start 1.77 px left
     of short rows' (a stagger); with the change every row starts at 618, as at every other offset (94,595 pixels,
     long-line rows only; not seen with 184-character lines, in split view or in Vesper; crop
     `S22\r22b13\crops\j-jlong-unified-0-0-stagger-x4.png`, base above, change below). The cause: the old content's
     margin 0 at offset 0 fed its whole max-content width (22,260 px) to the row's flex shrink. (a) Take it (the rows
     line up); (b) keep today's pixels (right margin 0 at offset 0: the step off offset 0 lays text out again, and the
     stagger stays). [(a): it is a fix; the step stays one rule.]
     User, 2026-12-18: yes, (a).
106. **A panned line's reader rectangle: clip it to its cell?** (7, with 1; round 22's step 13, landed 0dfd28c0):
     with the content's width kept, a panned label's box, and so its UIA BoundingRectangle, now runs past the cell's
     right edge by MaxOffset − offset (up to the longest line's overflow, e.g. 367 px); before, it ran past only the
     left edge, by the offset. The a11y tree clips rectangles to scroll views, not to cells that hide overflow, so
     Narrator's highlight on a diff or reader line can reach past the cell, and a client that clicks a rectangle's
     centre can miss the line (one Junction test did). Affects Junction's diff and Vesper's reader and compare (the
     HorizontalPan users). (a) Clip a11y rectangles to cells that hide overflow, as a step in this round before the
     release (framework, no API; it also fixes the left-edge overflow, which predates the round); (b) take it to the
     next round's survey; (c) keep it. [(a): the round should not ship a reader regression of its own.]
     User, 2026-12-18: (a) → step 23.
107. **A tree row's level: add a public API?** (7; finding 5, Waiting a11y-tree-row-level-api; heard 2026-12-18):
     Junction's Files tree is a flat VirtualList, so every row says "level 1" and its place in the whole list ("core
     collapsed 3 of 6 level 1"), where a native tree says "level 2" and the row's place among its siblings. No public
     property sets either today. (a) Add one in round 23: a level and a place among siblings on any element (UIA
     Level, PositionInSet and SizeOfSet; what AT-SPI and Android offer for it), used by Junction's Files tree and
     any other app tree; this round's release does not wait for it; (b) the same, built now as step 25, before this
     round's release; (c) no API: nest each row's a11y node under its parent row's (an off-screen parent needs a
     stand-in; more nodes a move); (d) keep it ("level 1"). [(a): a small API is the native answer, and the round's
     other fixes ship without waiting.]
     User, 2026-12-18: (a) → round 23 (Waiting a11y-tree-row-level-api, public API approved).

**Re-hear list (user, 2026-12-18: run by the reader VM, never asked of the user):** after steps 10 and 11 land, the
first character typed into an empty field (finding 2), a click-away menu close (1), the Fluent menu bar (3a), and
Junction's lists, Changes rows, the sidebar and a Files row's level (4–8), plus a11y-row-level (finding 5) when it
is ready, are heard in a Windows VM by [plan 24's harness](24-reader-vm.md) (NVDA's spoken text, Narrator's audio
transcribed), built on its own branch in its own session. Plan 17 does not wait for it: the items wait here until
the harness can run them, and the orchestrator records pass or fail for each below, from the harness session's
report. Only what a transcript cannot decide (natural, wordy, too slow, cut off) goes to the user, as one batch of
short VM videos a round.
Results (plan 24's reader VM, 2026-12-18, apps at d5a1b4cc, NVDA 2026.3.2 and Narrator; evidence
`D:\HultUI-ReaderVM\runs\round22-d5a1\` (result.json, report.md), the Changes rows' re-run
`runs\r22-changes-rows-d5a1\`; the pre-fix build b950c0e0 fails every item on its finding's words, `runs\round22-b950`,
`r22-junction-b950-nvda`, `r22-junction-b950-narrator`): 13 of 19 pass.
- **Pass, both readers:** a click away closes the menu (1: "Fluent Sample window"); Junction's lists (4: "Files tree
  view", "Changes tree view"); Changes rows (6, re-run: "x.txt, modified, 1 added, 1 removed", "notes.txt,
  untracked"); the sidebar (7, 8: "Repositories in Work grouping, alpha, active 1 of 2", "Workspaces grouping, Play 2
  of 2", no "selected"); the diff's Tab order (questions 94, 98: named buttons, "Diff list", then Collapse, the
  repository, Fetch; no diff lines).
- **Pass in NVDA, fail in Narrator** (step 24 (b)–(d)): the first character (2: Narrator still "h, new line"); the
  menu bar (3a: Narrator now says no "menu bar" at all; before, twice); the password field (3b, not on the user's
  list: no "password", the field's name and "edit"; typing says "hidden").
- **Fail, both readers** (step 24 (a)): rows of 64 (step 10 (d)): Files says "1 of 64" … "64 of 64", but Changes
  "3 of 66" … "66 of 66": the section headers count as rows.
- **Fail as expected** (question 107): a Files row's level (5, NVDA only): every row "level 1".
Narrator's fails were transcribed again without the vocabulary prompt: the same words. The judgment clips (16, one
batch, with two Narrator fails to confirm by ear) went to the user from plan 24's session,
`D:\HultUI-ReaderVM\judgment\round22\`.
Second run (2026-12-18, apps at ff01dc57, after step 24; `D:\HultUI-ReaderVM\runs\round22-ff01\`, harness e81eba16):
22 of 23 pass. Step 24's items pass in both readers: rows of 64 ("f01.txt, modified, 1 added, 1 removed 1 of 64" …
"64 of 64"), two new checks, 3 staged ("1 of 3" … "3 of 3", then "f04.txt … 1 of 61" … "61 of 61") and an untracked
file ("new.txt, untracked 65 of 65"); the first character (NVDA "h", the current character "blank", End "blank";
Narrator "h, new line", as WPF); the menu bar (Narrator "Application menu bar, file, menu item, collapsed, one of
three, menu key alt plus F", the bar once; NVDA "File collapsed Alt+ f 1 of 3"); the password field (NVDA "Personal
access token edit protected blank", "star" each key, Backspace "circle"; Narrator "Personal access token, edit",
"Hidden" each key, Backspace silent, as the natives). The five items that passed before still pass in both readers.
The Files level fails as expected (every row "level 1"; question 107: round 23). Recorded, not asserted: Narrator's
current character reads "H" after typing and "h" after End (the natives disagree there). No clip needed the user's
ear; five are held for round 23's batch, `D:\HultUI-ReaderVM\judgment\round23-held\` (index.md).

Reminder (expert 8): Aperture signed in to jellyfin.home as device "aperture-survey" in earlier rounds, as "aperture-r13" in round 13 (and twice in round 15), and once in
round 12 as "aperture-r12" (again in round 15); the user should remove those devices and revoke the API key when the work is done.
**Round 16: both of expert 8's sign-ins (as aperture-r13) returned `library=none`, so Aperture's library was not
measured; the user should check that jellyfin.home and the API key still work.**

Standing notes (from earlier rounds):

- **Aperture API key file** at `C:\Users\fredr\.secrets\jellyfin-api-key.txt` (outside the repo; never
  copy or print its contents; path only, e.g. `--api-key-file <that path>` with the run-hultui-app driver,
  server `http://jellyfin.home:8096`). The user should revoke the key and remove the "aperture-survey"
  devices on jellyfin.home when the work is done.
- Rounds 1–4's questions and answers are in [the archive](17-performance-team-ledger-archive.md#needs-the-user-rounds-14).
  Search it (by candidate id) before proposing anything an earlier round already asked about.

## Open

Both items need other hardware (r17-3: this desk has no AMD or Intel GPU, and nothing in rounds 16–17 touched the
destroy-first path, SdlVulkanHost.cs:845, or the depth/stencil request); surveys stop carrying them.

- **46d60d9 on Linux/KWin and on AMD/Intel Windows:** not measured. Linux keeps the chained
  path. If AMD/Intel do not stall, destroy-first may cost them 21–24 ms per resize, as it
  cost NVIDIA's IMMEDIATE and FIFO. A real Aperture resize run is also still to do.
- **77686c5 on AMD, Intel and Linux (GLX/EGL):** Linux answered in round 10 (r10-3): WSL Fedora has Mesa 26.2.3
  (EGL/DRI with llvmpipe and d3d12) since 2026-10-09, and there depth 0 plus stencil 8 resolves to 24/8: nothing
  fails and nothing is saved (Mesa has no stencil-only config; the gfx line, SDL3Window.cs:1675–1679, reports it). AMD
  and Intel on Linux use the same Mesa lists (inferred). AMD and Intel on Windows (WGL) still not measured. Depth is a
  minimum in WGL/GLX/EGL, so 0 cannot fail where 16 succeeded.

## Log

From 2026-12-06 (round 21's survey); earlier entries are in the archive ([to 2026-10-25](17-performance-team-ledger-archive.md#log-2026-10-07-to-2026-10-25),
[2026-10-26 to 2026-10-27](17-performance-team-ledger-archive.md#log-2026-10-26-to-2026-10-27),
[2026-10-27 to 2026-11-02](17-performance-team-ledger-archive.md#log-2026-10-27-to-2026-11-02),
[2026-11-02 to 2026-11-03](17-performance-team-ledger-archive.md#log-2026-11-02-to-2026-11-03),
[2026-11-03 to 2026-11-08](17-performance-team-ledger-archive.md#log-2026-11-03-to-2026-11-08),
[2026-11-08 to 2026-11-09](17-performance-team-ledger-archive.md#log-2026-11-08-to-2026-11-09),
[2026-11-09 to 2026-11-11](17-performance-team-ledger-archive.md#log-2026-11-09-to-2026-11-11),
[2026-11-11 to 2026-11-12](17-performance-team-ledger-archive.md#log-2026-11-11-to-2026-11-12),
[2026-11-12, round 12](17-performance-team-ledger-archive.md#log-2026-11-12-round-12),
[2026-11-12 to 2026-11-13, round 13](17-performance-team-ledger-archive.md#log-2026-11-12-to-2026-11-13-round-13),
[2026-11-13 to 2026-11-14, round 14](17-performance-team-ledger-archive.md#log-2026-11-13-to-2026-11-14-round-14),
[2026-11-14 to 2026-11-16, round 15 and the screen-reader fix](17-performance-team-ledger-archive.md#log-2026-11-14-to-2026-11-16-round-15-and-the-screen-reader-fix),
[2026-11-18 to 2026-11-19, round 16](17-performance-team-ledger-archive.md#log-2026-11-18-to-2026-11-19-round-16),
[2026-11-19 to 2026-11-20, round 17](17-performance-team-ledger-archive.md#log-2026-11-19-to-2026-11-20-round-17),
[2026-11-22 to 2026-11-23, round 18](17-performance-team-ledger-archive.md#log-2026-11-22-to-2026-11-23-round-18),
[2026-11-24 to 2026-11-25, round 19](17-performance-team-ledger-archive.md#log-2026-11-24-to-2026-11-25-round-19),
[2026-12-05, round 20](17-performance-team-ledger-archive.md#log-2026-12-05-round-20)).

- 2026-12-06: round 21 survey started in a fresh context (session 176d5129; usage 0 % weekly after the 2026-12-06 reset,
  the next 2026-12-13 03:00 UTC; the 5-hour window 2 %). Main unmoved since the release (965a2240). Moved to the archive
  by a checked script (`archive_r21.py`; every moved line found there, nothing lost): round 19's 13 Landed rows, round
  20's build order with its closed-from-Waiting note, questions 82 and 83 (built as round 20's steps 1 and 2), and round
  19's 209 log lines (2026-11-24, its survey, to questions 82 and 83's answers on 2026-11-25). Round 20's steps 5, 7 (b),
  10 (b) and 12, which wait for questions 84–87, are carried into Waiting (marked (user)). Attached: the 4K OLED
  (3840×2160 at 150 %, 120 Hz, primary) and the 1440p (2560×1440 at 100 %, 120 Hz, to its left). Steam is running. The
  eight experts survey round 20's build and main's 4 commits outside plan 17 that the release merged (Focus 44962470,
  Tabs 5094e741, 4b51fab0, bdc17f67), in their own worktrees on the archive commit, in real windows too (desktop lock
  `Global\HultUI-r21-desktop`).
- 2026-12-06: round 21's survey merged. Eight reports in `17-reports/r21-*` (006610f0 … 23588fdf, measured on
  6bc153ee); all eight spawned at ~17:35 UTC, all in by ~18:50 UTC. Experts 3 and 4 SATISFIED: yes, the others no. No
  review objection: round 20 helped the real apps on the real server (Aperture Back −91 %, Forward −78 %, Junction Blame
  toggles −85…−88 %, Vesper detail drags −64 %, rename −48 %), and main's 4 commits cost the desktop nothing (no app
  shows a Tabs strip; NativeAOT trims TabsElement out of all five exes). Leads passed between experts during the survey:
  2's trickplay sheets to 8 (confirmed on the real server: 9 sheets of 17.6 MB a film), 7's 2 MB Changes Down to 6 and 8
  (the worker's colour walk, by design). Build order: 7 steps (Aperture's trickplay sheets first); round 20's gated
  steps (questions 84–87) stay in Waiting with round 21's numbers; question 91 asked (readers follow the cursor in
  Junction's composite-row lists). New Waiting: a11y-tab-selection-patch, a11y-text-view-node-bytes,
  text-junction-changes-walk-allocs, reactivity-meridian-breakpoint-focus (a bug), meridian-rest-wake-burst. Usage 0 → 8 %
  of the week, the 5-hour window 2 → 55 %. Phase → build, step 1 next.
- 2026-12-06: round 21's step 1 landed (b1ee48fa, captures 4aaa75ee): Aperture's scrubber keeps 2 trickplay sheets
  and drops them on leaving the player (private after leaving 202–204 → 48–49 MB on the real server); docs/MEDIA.md
  note in this commit. The user answered 78, 85–87, 90 and 91 as recommended, 84 (a) with a CHANGELOG.md note for the
  user's own sideways-scrolling table app, 88 after this round, 89 (b): done by the orchestrator (Fedora's SDK
  11.0.100 in WSL, hand-installed SDK removed, Core tests pass). Build order grows to 12 steps (8–12 from the answers).
  Phase → step 2.
- 2026-12-06: round 21's step 2 landed (cb759457, captures 812d4308, 08ef9e2f): Junction's selection handlers build
  only the view (−29…−77 % a key, real window Branches Right/Left 168.4 → 39.7 KB) and a plain Down in History and
  Tags builds nothing (−97…−99 %); docs/REACTIVITY.md note in this commit. Phase → step 3.
- 2026-12-06: round 21's step 3 landed (c45c7e95, 44dbbebb, 55e8029e, captures 0400a60c): Vesper's tab actions build
  that pane (−28…−52 % a key), Meridian's tab open and close build the tab (−13…−23 %), Vesper's Find grip builds
  the view (−70 % a move). Phase → step 4.
- 2026-12-06: round 21's step 4 landed (2fb3d10d, captures 4ec1d25b): no-op cursor keys on Aperture's cards, shelves
  and rail draw no frame (50 → 0 in every walk); the cause was the passive root's paint mark, not `Pressable` alone.
  New Waiting aperture-root-marks-unhandled-keys. Phase → step 5.
- 2026-12-06: round 21's step 5 landed (b130ca9a, 6fb489a0, captures 3ac3b29b): with a reader listening a Vesper
  resize drag raises 1,272 → 354 BoundingRect events and 93,320 → 26,028 provider calls; a toast builds no tree
  (a11y phase 14.1 → 1.2 KB in Junction). Phase → step 6.
- 2026-12-06: round 21's step 6 landed (643f20dd, captures 8e332aa7): Meridian's archive first drag 72.7 → 63.3 KB a
  step in a real window (−12.9 %), corpus 0 rows differ. Phase → step 7.
- 2026-12-07: round 21's step 7 landed (8931be28, captures a2810320): Vesper's reader and compare pan follow a
  resize (frames equal a fresh build; before/after PNGs shown to the user); a far-right widening builds each step
  until step 8. Phase → step 8.
- 2026-12-07: round 21's step 8 landed (82899736, captures 6c0c9ac8): HorizontalPan moves the live cells (Junction
  commit diff 251.9 → 8.0 KB a wheel step, Vesper reader 290–312 → 5.8 a key, real window); a far-right resize
  builds nothing; step 7's scrollbar bug fixed on the way; `CHANGELOG.md` created with the migration note the user
  asked for. Phase → step 9.
- 2026-12-07: round 21's step 9 landed (a74f4408, captures 3273cff5): single-line fields give readers caret and
  range boxes (within 1 px of the drawn caret in a real window; nothing made without a reader). The agent also made
  masked fields offer their bullets as text: question 92 asked. Phase → step 10.
- 2026-12-07: round 21's step 10 landed (7fd2735f, af44f027, captures 4928524a): readers follow the cursor in
  Junction's Files, Commit and Changes lists (one focus event a key, no tree, +0.3–1 KB a key with a client). New
  Waiting a11y-composite-row-posinset; paint/400 faded icons to watch in the next step-ab. Phase → step 11.
- 2026-12-07: round 21's step 11 landed (69d4606e, captures 94d660b8): wrapped diff rows' numbers right-aligned on
  their first line (no bytes, no elements, unwrapped frames byte-identical). Frames sent to the user; question 93
  asked (wrap off). Phase → step 12.
- 2026-12-07: round 21's step 12 landed (5afb6092, captures 9dc3273b): Junction's sidebar has a keyboard model and
  opens its row menus from the keyboard (no bytes or elements added; a cursor key 0.27 KB, 0 builds). New Waiting
  junction-sidebar-keyboard-followups. All 12 steps landed; Phase → the whole test suite, then release.
- 2026-12-07: round 21's whole suite passed on 7b2c5b8c (Windows 15,701 in 31 assemblies; Fedora 12,633 in 23).
  Phase → release.
- 2026-12-07: round 21 RELEASED: main c66b655b (base 965a2240, tree identical to the branch), CI run 47752846682
  and Push on main 47752842460 green on the first attempt. Round → 22, Phase → survey (fresh context).
- 2026-12-07: the user answered 92 (a) and 93 (a) (new Waiting junction-wrap-off-line-numbers) and was given
  question 88's check steps.
- 2026-12-07: the user's question 88 check, parts A and B (Narrator, NVDA): menus, dropdown, caret moves, Magnifier
  and password echo right; three findings in new Waiting a11y-reader-check-r21-findings (a fourth, NVDA's "1 of 2"
  on the File title, was the user's typo). Parts C and D to come.
- 2026-12-07: question 88 part C (Aperture by keyboard): right in Narrator and NVDA. Part D to come.
- 2026-12-07: question 88 part D (Junction) done; question 88 closed. History, Branches, Tags, row menus, the
  sidebar's keys and a fetch's notification right in both readers; five more findings (composite lists named by a
  Pane, Files rows all "level 1", status letter first, sidebar selection noise, a flat 155-row set) in Waiting
  a11y-reader-check-r21-findings. No question is open.
- 2026-12-17: round 22 survey started in a fresh context (session c8d7c604). The branch merged main's 142 commits
  since round 21's release (dfba377b, no conflict). Moved to the archive by a checked script (`archive_r22.py`, 291
  lines, every moved line found there; 08dc19a8): round 20's Landed rows, round 21's build order, questions 88, 92 and
  93, and round 20's log. Old scratchpads thinned (the harness `.ps1` files and `remap.py` gone); `desk.ps1` rebuilt.
  Eight experts spawned at once (about 13:58 UTC; usage 29 % weekly, 26 % of the 5-hour window), each in its own
  worktree on 08dc19a8. Leads forwarded: expert 1's Vesper Tab → 6, expert 1's diff Tab trap and fixed-pan rectangles
  → 7, expert 3's Reel leak → 8.
- 2026-12-17: all eight reports in (r22-1 … r22-8: f98cb049, 4fc9e92d, 27cb37f7, 42966da2, 87e3fb6f, d3f8e23d,
  6a59aa07, ee475ff1); every expert no (6 said yes with candidates that clear bars). Review objections: 3c7fe85d (step
  2) and 8869e7a7 (question 94). Merged by `merge_r22.py` into a 14-step build order; questions 94–99 asked. Phase →
  build, step 1.
- 2026-12-17: the user answered 94–99, all (a) (the recommendations), and asked to start at once. The build order
  grows to 17 steps: 10 (e), 11 (e) and (f), 13, 14 and 15 new; the ComboBox leak and the open-row patch are now 16
  and 17. Step 1 spawned (5-hour window 86 %, reset 16:20 UTC).
- 2026-12-17: round 22's step 1 landed (fc94c732, 01499da3, captures 04b2e2ae, comment f28bb60b): Reel keeps one
  stills core with one decoder thread (8 HEVC files: threads 194 → 38, working set −39 %, no file held). Found:
  Reel's stills never show (libmpv has no encoders): question 100 asked. The desk is one 1440p display now.
  Phase → step 2.
- 2026-12-17: round 22's step 2 landed (28dcb7ef, captures 51163f7d): Meridian keeps a tab's inherited folder
  defaults while typing (URL key at 3 deep 12.27 → 5.22 KB in a real window, 8 → 0 folder stats a key); the review
  objection to 3c7fe85d is met. Phase → step 3.
- 2026-12-17: round 22's step 3 landed (bfcea4f6, captures d67fe23b): Aperture drops the kept trickplay sheets when
  the player's bar hides (DXGI local −49 %, private −32 % for the rest of a scrubbed film). New Waiting
  vk-disposed-texture-purge. Phase → step 4.
- 2026-12-17: round 22's step 4 landed (d1a39556, captures 0df0a9a0): Junction's Changes selection and staging build
  the view only (real window Ctrl+Space −78 %, a stage −49 % on the UI thread). Lead in Waiting:
  junction-stage-refs-generation. Phase → step 18 (question 100), then step 5.
- 2026-12-17: the user answered question 100 (a): Reel's stills as raw pixels, step 18, built right after step 4.
- 2026-12-17: round 22's step 18 landed (5ff1bc6a, captures 29b86ce3): Reel's seek-bar preview shows stills (raw
  pixels, no encoder; 61 of 63 hover asks answered in a real window, against 0); a stale-frame bug fixed on the way.
  Card frames sent to the user; question 101 asked (a public still width). Phase → step 5.
- 2026-12-17: round 22's step 5 landed (5ec3e712, ddccb6be, f44925a0, 4971c56a; captures 6db1bd5f): Aperture's
  download ticks copy nothing without a state move (O(1) in records), the desktop worker skips its status, a server
  that never answers fails and is retried, and a film's Download button builds alone. Phase → step 19 (question 101),
  then step 6.
- 2026-12-17: the user answered question 101 (a): a public still width, step 19, built right after step 5.
- 2026-12-17: the user set a rule: a survey where every expert is satisfied is followed by a re-evaluation round
  of declined and too-small items; plan 17 ends only when that round finds nothing that clears a bar.
- 2026-12-17: round 22's step 19 landed (eaf04353, captures 9144d8c4): Reel's stills follow the card's drawn width
  (one approved public setting); a film's stills 31.9 → 7.9 MiB at 100 %. The Linux check ran against the system
  libmpv: all mpv tests pass. Question 102 asked (a 1:1 picture at fractional pixels is resampled); lead in Waiting:
  layout-image-ratio-flex-basis. Phase → step 6.
- 2026-12-17: the user answered question 102 (a): a pixel frame drawn at its own size goes on whole device
  pixels, step 20, built right after step 6.
- 2026-12-17: round 22's step 6 landed (6cbb7cb1, captures 57742dc0): Aperture's Downloads page keeps its finished
  cards (O(1) in finished cards: 2,038 → 118 KB a build at 212 records), pixels identical, focus kept on its element.
  Phase → step 20 (question 102), then step 7.
- 2026-12-17: round 22's step 20 landed (06879dc4, captures 3c0e78e0): a pixel frame drawn at its own size lands on
  whole pixels; Reel's card matches its still exactly at every scale and a 1:1 draw is 2.4× faster. Questions 103 (ratio
  images too tall in a column) and 104 (the same rule for GPU frames and still bitmaps) asked. Phase → step 7.
- 2026-12-18: the user answered questions 103 and 104 (a): ratio images follow CSS's floor (step 21), and GPU
  video frames and still bitmaps drawn 1:1 land on whole pixels (step 22); both built right after step 7.
- 2026-12-18: round 22's step 7 landed (109f450a, captures 4b6720b9): Vesper's Tab moves the active pane on the live
  elements (−88 % a Tab, no build, equal to a full build). Phase → step 21 (question 103), then step 22, then step 8.
- 2026-12-18: round 22's step 21 landed (d28bb872, captures 87fbdfa3): an image's floor in a column follows CSS;
  Reel's card fits its still at 150 % and 200 %, Aperture's seek-bar preview is 16:9 again. Phase → step 22 (question
  104), then step 8.
- 2026-12-18: round 22's step 22 landed (3145ad27, e7863bdf; captures 06a3366c): GPU video frames and still
  bitmaps drawn at their own size land on whole pixels (a 1:1 video exact on Vulkan and GL; icons and posters sharp
  and 10–39× cheaper to draw on a raster surface; two rich-text goldens moved). Phase → step 8.
- 2026-12-18: the user moved the re-hear list to a Windows VM harness (plan 24, its own branch and session); plan
  17 does not wait for it. Timed runs now hold the machine-wide timing lock `Global\HultUI-timing`.
- 2026-12-18: round 22's step 8 landed (dda91272, captures 5bc6ab9e): Junction's Down over branch folders builds
  nothing (42.2 → 2.0 KB a key in a real window). Desk back to two displays (4K at 150 % primary). Step 9 held until
  the user reboots for plan 24's Hyper-V. Phase → step 9.
- 2026-12-18: round 22's step 9 landed (9b3f64fe, captures 8933e067): Meridian keeps the focus (caret and selection)
  across its layout switch, and the next typed key lands. Phase → step 10.
- 2026-12-18: round 22's step 10 landed (e403b660, 75de609a, 0fec2ad2, c3cef45a, f6fce114; captures d0a1aa01): the
  five reader fixes match native controls; what each reader should now say goes to plan 24's VM with step 11. Phase →
  step 11.
- 2026-12-18: round 22's step 11 landed (7074854e … 520f1404, test fix 2e4e6a45, captures 4a426f03): Junction's lists,
  rows, sidebar and icon buttons read right, and Tab leaves the diff after its controls (Vesper's viewer and diff too);
  steps 10 and 11's words sent to plan 24's reader VM. Phase → step 12.
- 2026-12-18: round 22's step 12 landed (352ab266, captures 91957750): with wrapping off a diff's line numbers sit
  right-aligned on the code's line, and a tall wrapped row's staging box on its first line; crops sent to the user.
  Phase → step 13.
- 2026-12-18: round 22's step 13 stopped at its pixel check (a long-line stagger in the unified diff at offset 0
  moves too, outside the approval): question 105; nothing committed, the patch saved. Phase → step 14; step 13 waits.
- 2026-12-18: question 105 answered (a) (the long-line rows line up at offset 0 too); step 13 resumes after
  step 14.
- 2026-12-18: round 22's step 14 landed (a28de5fd, captures 884ffda1): a wrapped Vesper reader's resize measures the
  lines on screen, its top line anchored (a real 20-step drag 56–58 MB → about 0.1 MB). Phase → step 13 (question
  105: (a)).
- 2026-12-18: round 22's step 13 landed (0dfd28c0, captures 1cdf6f5c): a pan step only repaints (Junction's diff and
  Vesper's reader and compare, a real-window step about 0.1 KB); question 106 asked (a panned label's reader rectangle).
  Phase → step 15.
- 2026-12-18: question 106 answered (a): step 23 (clip a11y rectangles to cells that hide overflow) added, after
  step 17 and before the whole suite.
- 2026-12-18: round 22's step 15 landed (abc4a4e5, 0842c9af, captures b8e6ed45): dropdown and date-picker lists follow
  their control, and lists or menus taller than the window fit and scroll. Phase → step 16.
- 2026-12-18: round 22's step 16 landed (feaa3741, 844dc240, captures 4b31b837): a ComboBox's pending completion ends
  when the box leaves the window, and a Spinner or ProgressBar stops its loop when its overlay or window closes. Phase →
  step 17.
- 2026-12-18: round 22's step 17 landed (3ba2405f, captures d64a1908): a focus move into an open row patches the rows
  it touches instead of building the whole a11y tree. Phase → step 23.
- 2026-12-18: round 22's step 23 landed (b997a7ec, c6b479ed, captures c18138be): each a11y node's rectangle is cut to
  the boxes that hide its overflow, so a panned line's rectangle stays in its cell. The build order is done; the user
  reboots now (Hyper-V for plan 24), the reader VM runs the re-hear list, then the whole suite.
- 2026-12-18: plan 24's reader VM ran the re-hear list on d5a1b4cc (Results under the Re-hear list): 13 of 19 pass;
  Changes rows count the section headers in their place (both readers), three Narrator items fail (the first
  character, the menu bar, the password field), and a Files row's level fails as expected. Step 24 (the fixes) added;
  question 107 asked (a tree row's level). Phase → step 24.
- 2026-12-18: question 107 answered (a): a tree row's level and place among siblings, a public API, in round 23.
- 2026-12-18: round 22's step 24 (a) landed (cac74d40, captures 74bbb582): a Changes row is counted within its section
  ("1 of 64", not "3 of 66"). Plan 24's native references decided (b)–(d) (step 24's note); the desk is two displays
  again. Phase → step 24 (b)–(d).
- 2026-12-18: round 22's step 24 (b)–(d) landed (5bcd917a, d1293250, 876b78dc, fd4f56a7, a5a5e59e, captures ff01dc57):
  the end character, the menu bar and the password field now answer as the native controls plan 24's VM heard. Phase
  → plan 24's VM hears step 24 (and the round's list) again.
- 2026-12-18: plan 24's VM heard round 22's list again at ff01dc57 (Results under the Re-hear list): 22 of 23 pass,
  step 24's items in both readers; the Files level fails as expected (round 23). Next: the whole suite.
- 2026-12-18: round 22's whole suite passed on 2cfdf75f (Windows 16,571 in 32 assemblies, 325 skipped; Fedora 13,339 in
  23, 277 skipped; 0 failed). Phase → release.
