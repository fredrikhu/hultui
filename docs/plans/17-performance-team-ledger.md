# Plan 17 ledger

State of [the performance team](17-performance-team.md). The orchestrator updates this
file after every step and commits it with the step's work. Full survey reports are in
[`17-reports/`](17-reports/).

- **Round:** 22
- **Phase:** survey — round 22 next, in a fresh context (nothing started). Round 21 RELEASED 2026-12-07: main c66b655b
  (the merge of origin/main 965a2240 and the branch 3426685a, tree identical to the branch), CI run 47752846682 and
  Push on main 47752842460 green on the first attempt; the whole suite passed on 7b2c5b8c (Windows 31 assemblies,
  15,701 passed; Fedora cross-platform 23 assemblies, 12,633 passed; Junction on Fedora 1,290 at 5afb6092), which
  differs from the merge only in this ledger. All 12 steps landed: 1 b1ee48fa, 2 cb759457 and 08ef9e2f, 3 c45c7e95,
  44dbbebb and 55e8029e, 4 2fb3d10d, 5 b130ca9a and 6fb489a0, 6 643f20dd, 7 8931be28, 8 82899736 (with CHANGELOG.md),
  9 a74f4408, 10 7fd2735f and af44f027, 11 69d4606e, 12 5afb6092. Question 88 (the user's live reader check) done
  2026-12-07 (findings in Waiting a11y-reader-check-r21-findings); 92 and 93 answered (a) on 2026-12-07 (93 (a)
  waits in Waiting junction-wrap-off-line-numbers). The branch now sits on c66b655b
  (main), so round 22's branch base is that merge. Round 21's files (the survey brief `brief-r21-survey.md`, build
  briefs `brief-r21b<N>.md`, `merge_r21.py`, `land_r21.py`, `land-s<N>.json`, `release_r21.py`, agent ids
  `r21-agents.txt`, probes `r21-<area>\` and `r21b<N>\`, suite logs `r21-suite\`) are in session 176d5129's
  scratchpad `C:\Users\fredr\AppData\Local\Temp\claude\s\321629501168\scratchpad\`. Round 20's (the survey brief
  `brief-r20-survey.md`, `archive_r20.py`, `merge_r20.py`, `remap.py`, `desk.ps1`, probes `r20-<area>\`) are in
  `C:\Users\fredr\AppData\Local\Temp\claude\s\031310194617\scratchpad\`. Round 19's (the survey
  brief `brief-r19-survey.md`, build briefs `brief-r19b<N>.md`, `brief-r19-presuite.md`, `brief-r19-fullsuite.md`,
  `brief-r19-cifix.md`, `merge_r19.py`, `land_r19.py`, probes `r19-<area>\` and `r19b<N>\`) are in session e91920b9's
  scratchpad
  `C:\Users\fredr\AppData\Local\Temp\claude\eb4e2037ca05cb48\e91920b9-3793-496a-9a73-f017250d8772\scratchpad\`. Old
  scratchpads are thinned by a cleanup (publishes lose their DLLs, fixture repositories lose files): re-publish, and
  `git reset --hard HEAD` a fixture copy before use. Files in round 19's and older scratchpads quote commit IDs from
  before the 2026-11-29 rewrite: map one with `remap.py` and the rewrite's commit map (session 8a9af6b9's scratchpad
  `rw\final.git\filter-repo\commit-map`, temporary); committed files were remapped by 44bb21d9. The Jellyfin account to
  browse as is in memory `aperture-jellyfin` (never in committed docs). Read the desk at the start and before every hold
  (the 4K is an OLED with a pixel-refresh cycle; keep the display awake during holds). To resume in a fresh context, run
  in this worktree: `/loop Run the next step of the performance team: follow docs/plans/17-performance-team.md, with
  state in docs/plans/17-performance-team-ledger.md. Read both once per session (afterwards only the ledger's Phase and
  the part the step needs), do the step the ledger's Phase calls for, record it in the ledger, and commit.` Before
  resuming, `git fetch` and merge main if it moved; build steps use `scripts/perf/step-ab.ps1`. Older rounds are in [the
  archive](17-performance-team-ledger-archive.md) (search it, don't read it whole). History notes: rewritten 2026-10-25
  (every commit after 3353ce47 has a new ID) and 2026-11-29 (every commit from Aperture's first, 396b6398, on); a
  pre-push hook refuses pushes built on either old history.
- **Branch:** `claude/happy-wiles-1e3e0e` (worktree `distracted-mendel-5071ba`)
- **Review commits since:** round 21's survey reviews round 20's build, `git log --no-merges 00194020..965a2240^2` (the survey merge to the round 20 release; 34 commits not merges, 12 of them touch `src` or `apps`), with main's 4 commits outside plan 17 that 965a2240 merged (44962470 Focus: only a plain Tab or Shift+Tab moves the focus; 5094e741, 4b51fab0, bdc17f67 Tabs). Earlier: round 20's survey reviews round 19's build, `git log --no-merges e3b7302b..5dffc6c5^2 ^c0f88703^2` (the survey merge to the round 19 release's fix; 55 commits not merges, 24 of them code), with main's 5 commits outside plan 17 that c0f88703 merged (42c83a20, e5c16a3c, 1a709404, a31a13d1, 00eb2bbf), and main's 120 commits since the round 19 release, `git log --no-merges 5dffc6c5..11a8f412` (71 of them touch `src`: Android (plan 20), touch and the soft keyboard, TalkBack, D-pad focus, the TV's HDR10 output, wide tables and frozen columns, an app's own fonts, activation tokens, the title scrub 78d7447c and its ID remap 44bb21d9). Earlier: round 19's survey reviews round 18's build, `git log --no-merges 0467ec2b..a92f1c4f^2 ^5ea78f1e^2 ^3135bacc^2` (the survey merge to the round 18 release; 60 commits not merges), with main's 8 commits outside plan 17 that 5ea78f1e and 3135bacc merged (fc063ffb, 80212f73, 783be68f, 559aeffb, f8d069de, 05cbcb5e, 449de589, 74e7ba9c; ded8c471's merge). Earlier: round 18's survey reviewed round 17's build, `git log --no-merges fdf8d50c..1bd1b956^2 ^bfeea6cf^2` (the archive commit to the round 17 release; 41 commits not merges), with main's 13 commits outside plan 17 that bfeea6cf merged (82c5dd2d, 1ad9655a, 78beb90a, fe9e81d5 with their plan 19 notes and rows; 1fbacc51; 3c63f0dc) and main's 5 that 3360c7b3 merged (397d4d73, aa8b0c6c, 32821b24, e0f1fda7, 07390651). Earlier: round 17's survey reviewed round 16's build, 4d031cef..535da171 (the last survey report to the round 16 release; 50 commits not merges), with main's 8 commits outside plan 17 that its merges 96d20465 and 813fa305 brought in (0d5b3d02, 8edfe9d8, c626a0d2, b954a027, 0f72885a, 60024f7d, 8fa5e8bc, 4c371073); main gained nothing after 535da171. Earlier: round 16's survey reviewed round 15's build, f0c12681..e73f9d93 (the last survey report to the round 15 release; the one merge is round 15's own into main), and main's 41 commits outside plan 17 since that release, `git log --no-merges e73f9d93..47185618 ^306d408c` (42 with the ledger's c529db19) (SkiaSharp 4 45a1bb3a, SDL 3.5.0 9fb2a4ba, the app team's fixes; the screen-reader fix counts as reviewed). Earlier: round 15's survey reviewed round 14's build, 64e95dad..4a2d3d84 (the last survey report to the round 14 release; the one merge is round 14's own into main). Earlier: round 14's survey reviewed round 13's build, 20fe770f..de1206f5 (the last survey report to the round 13 release; its two merges are round 13's own into main). Round 13's survey reviewed round 12's build, bbb2f8be..a355122d (the last survey report to the round 12 release; the one merge is round 12's own into main). Round 12's survey reviewed round 11's build, 96dafcc5..21855d20 (the last survey report to the
  round 11 release; it includes the .NET 11 upgrade's step 0 only as already reviewed). Earlier: round 11's survey reviewed round 10's build and the .NET 11 upgrade, 9ac82c54..26589122
  (the last survey report to the upgrade's captures; round 10's merge into main e58a3e8b is in the range). Earlier: round 10's survey reviewed round 9's build, ad065c97..1cca8178 (the last survey report
  to the round 9 release; 82 commits, 81 not merges; no merge from main this round). Round 9's survey reviewed
  4dc1e4a0..ba6ebe51 (round 8's build, with main's merge 2a3b30e7); round 8's survey reviewed da23f29a..a0761c38.
- **Probe code:** round 20 surveys and builds in scratchpad `C:\Users\fredr\AppData\Local\Temp\claude\s\031310194617\scratchpad\` (`r20-<area>\`, `r20b<N>\`, the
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

## Verdicts

| Expert | Round | Satisfied | Review objections |
|---|---|---|---|
| 1. Layout | 21 | no | none (680542a1: focused and unfocused lists cost the same; main's 4 commits free: no app uses TabsElement, 44962470 removes walks). Real window (1 hold, 2 launches): question 84's numbers hold (Junction commit diff 252 → 8.1 KB a pan step, Vesper reader 290–312 → 6.1); Vesper's pan does not follow a resize → step 7; Tabs' "All tabs" list has no maximum height → Waiting controls-menu-max-height-scroll |
| 2. SkiaSharp: painting | 21 | no | none (c89f81c5 holds: frames identical to round 20's change, one re-cut per 128 px step; 50b6d405 frees after a Back in a real window; Tabs draw 0 opacity layers). Aperture keeps every trickplay sheet decoded after the player closes (219.7 MiB a full sweep, headless) → step 1 |
| 3. GL and Vulkan | 21 | yes | none (50b6d405 holds: DXGI local 186.36 → 74.36 MB at the first rest; the half-float offscreen's old cut is −2.9 % in a forced mode only; TabsElement is trimmed out of all five exes). Real window (3 holds, 15 launches): app threads 0.0–0.25 wakes a second at rest, no surplus frames |
| 4. .NET runtime | 21 | yes | none (d1d72d3f's URL table bounded at about 40 KB; 400 kept-page swaps and a 200-cycle keyboard browse keep the heap flat; Reel about 43 B a playing frame; Tabs leaves no handler). Question 87's numbers hold |
| 5. Text pipeline | 21 | no | none (the equality corpus on 51c6accf: 0 of 50,923,240 rows differ; real-window typing and scrolling equal headless within 1 %). text-near-multiple-one-prefix: −12.9 % a first drag in Meridian at 150 % → step 6 |
| 6. Reactivity and reconcile | 21 | no | none (round 20's builds build no more; round 20 step 7's third-Back +16 KB lead was noise). Whole-app builds on frequent actions: Junction selection −29…−76 % a key → step 2; Vesper and Meridian tab actions and Vesper's Find grip → step 3; Junction's 2 MB Changes Down is the worker's colour walk, by design |
| 7. Accessibility bridges | 21 | no | none (680542a1: 1 focus and 1 bulk add/remove a view switch, checks clean). With a client a Vesper drag raises 1,258 BoundingRect and every announcement builds the whole tree → step 5; a Tab switch builds the tree → Waiting (no app shows Tabs); the composite-row cursor → question 91 |
| 8. App workloads | 21 | no | round 20 helped the real apps on the real server: Aperture Back −91 %, Forward −78 %, Junction Blame toggles −85…−88 %, Vesper detail drags −64 %, rename −48 %; Meridian unchanged at the tested widths. Trickplay sheets on the real server (9 × 17.6 MB a film) → step 1; no-op keys on Aperture cards draw frames → step 4; Meridian's breakpoint loses the editor's focus (bug) → Waiting |

## Queued candidates

Rounds 1–20's build orders all landed but round 6's step 8, round 10's step 14, round 11's step 1 (c), round 14's
step 8, round 15's step 8 (a) and round 19's step 10b (the HDR run), measured and declined, round 11's steps 13
and 14, round 13's step 5 (b), round 15's step 1 and round 16's step 10, measured with nothing to change, round 13's
step 6 (c), not attempted (back to Waiting), and round 20's steps 5, 7 (b), 10 (b) and 12, which wait for questions
84–87 (in Waiting, marked (user)); round 17's steps 9, 10 and 11 landed as round 18's steps 5, 12 and 1, and round
19's step 11 (a) as round 20's step 1 (rounds 5–20 are in [the archive](17-performance-team-ledger-archive.md#round-20-build-order),
with each survey's closed-from-Waiting note). Round 21's build order comes from its survey.
A build step may bundle one expert's related small candidates as separate commits. Items marked **(user)** wait for a
decision in Needs the user; the rest of their step goes ahead.

### Round 21 build order

Ranked by expected effect in the real apps over cost (the brief's "Real apps first"); no review objection this round.
Each step names the report lines its brief quotes (`r21-k` = `17-reports/r21-k-<area>.md`) and measures its real-app
case in a guarded real window (the lock `Global\HultUI-r21-desktop`, the harnesses in this session's scratchpad
`r21-<area>\`; keep-awake inside the try that releases the lock) as well as by step-ab. Junction fixtures: `git clone
--no-hardlinks` a fixture, or reset a copy first. Round 20's user-gated steps and question 91 wait in Waiting (marked
(user)); build any whose question is answered before the round's last step.

1. **painting-aperture-trickplay-sheets** (2, with 8; r21-2 Candidate, r21-8 Candidate 1) — the player's trickplay
   sheets go into the count-bounded PosterCache (capacity 400, PosterCache.cs:104) decoded whole and stay after the
   player closes: `TrickplayFrame` (ApertureApp.Preview.cs:71–78) asks whole sheets through `_posters.Get`, nothing
   drops them, `StopPlayback` (ApertureApp.Player.cs:222) leaves them, and the only `Drop` calls are heroes'
   (ApertureApp.Cards.cs:888–889). Real server: one 320 px set (320×144 stills, 10×10 tiles, one every 10 s); a
   149-minute film is 9 sheets of 3200×1440, 17.6 MB each decoded; a sweep took private 57.0 → 213.4 MB and left 206.4
   MB after leaving the player and a full GC. Keep the playhead's sheet and its neighbours while playing (about 158 →
   53 MB; expert 2's prototype `r21-painting\proto-trickplay.patch` keeps the latest 2) and drop them all on
   `StopPlayback`, as `LetGoOfHeroes` does for heroes (about −150 MB private after leaving). Guard: Suite scenario (h)
   as an Aperture.Tests case. Also read a GPU window's sheet textures while the player shows. Small; app; no API, no
   pixels; a re-scrub downloads a dropped sheet again.
   **Landed** b1ee48fa (captures 4aaa75ee): the preview keeps the 2 sheets asked for last and `StopPlayback` drops
   them; real server after a sweep private 206–208 → 85–90 MB, after leaving 202–204 → 48–49 MB (row in Landed).
2. **reactivity-junction-selection-view-only** (6; r21-6 Candidate 3) — History's `OnCommitRowClick` (plain, Ctrl,
   Shift) and `ToggleFocusedCommitSelection` (JunctionApp.History.cs about :546–601), Branches' `OnBranchRowClick` and
   `StepBranchTree` (Branches.cs :679, :755) and Tags' `StepTagTree` and `SelectTagRow` (Tags.cs :373, :439) call
   `RerenderView()` instead of `MarkDirty()`: the chrome reads no selection (10 chrome part builds → 0). Headless:
   History row click 151.9 → 54.7 KB (−64 %), Ctrl/Shift+click −29 %, Ctrl+Space −34 %, Branches click −51 %, Branches
   Right/Left −72 %, Tags Right/Left −74 %; real window Ctrl+Space 337.5 → 208.7 (−38 %), Branches Right/Left 168.5 →
   39.8 (−76 %); frames identical. The RefTree folder toggles and `OnActivateItem` ride along if they pay. (b)
   **reactivity-junction-list-down-builds** (r21-8 Candidate 4; measure first): a Down in Branches, Tags or History
   builds the whole view (Branches 40.6 KB a key, Tags 35.5, History 25 on the UI thread); with the cursor in the list,
   as in Files, about −80 % a key; medium; its own commit only if it clears a bar. Small (a); app.
   **Landed** cb759457 (a) and 08ef9e2f (b) (captures 812d4308): selection handlers call `RerenderView()`; a plain
   Down in History, Branches or Tags sets the live list's index and builds nothing (row in Landed).
3. **reactivity-tab-actions-build-the-pane** (6; r21-6 Candidates 1, 2 and 4) — separate commits. (a) Vesper's
   `SwitchTab`, `InsertTab` and `CloseTab` (CommanderApp.cs about :3103, :3126, :3139) call `PaneDirty(side)` (parts 12
   → 5): real window Ctrl+T 234.6 → 121.7 KB (−48 %), Ctrl+Tab 413.7 → 300.6 (−27 %), Ctrl+W 408.5 → 295.3 (−28 %),
   right pane −50…−51 %; `CloseOtherTabs` and `ToggleTabLock` ride along. (b) Meridian's `OpenRequest` new-tab path and
   `CloseActiveTab` (MeridianApp.cs about :573, :586) call `TabDirty()`: a new tab 173.6 → 139.1 (−20 %), a close
   150.9 → 116.3 (−23 %). (c) Vesper's `UpdateFindResize` (CommanderApp.Find.cs:235) calls `MarkViewDirty()`: 266.3 →
   83.8 KB a pointer move of the Find card's grip (−69 %). Frames identical. Small; app.
   **Landed** c45c7e95 (a), 44dbbebb (b), 55e8029e (c) (captures 0400a60c): Vesper tab actions build that pane,
   Meridian's open and close build the tab, Vesper's Find grip builds the view (row in Landed).
4. **reactivity-aperture-pressable-passive** (6, from 8; r21-8 Candidate 2) — Ui.cs:144–154 registers `PressOnKey`
   as an ordinary `el.On(...)` KeyDown handler, so the input safety net (Window.cs:4194) draws a frame for every key on
   a focused card: 50 Downs at a grid's end drew 51 frames, 60 drew 60. Use `OnPassive` and ask for the frame when the
   key is handled: no-op keys draw 0 frames (−47 of 50 in that walk); each frame is a 4K present. Guard: Suite scenario
   (g). Small; app; no API, no pixels.
   **Landed** 2fb3d10d (captures 4ec1d25b): a cursor key that leaves the cursor where it was asks for no frame;
   `PressOnKey` and the rail's `OnRailKey` are passive (row in Landed).
5. **a11y-resize-defer-and-announce** (7; r21-7 Candidates 1 and 2) — separate commits. (a)
   **a11y-resize-walk-defers-bounds**: while the window's size is moving (within `A11yCoalesceMs` of the last size
   event) a structure walk drops kept nodes' moves and BoundingRect changes; the trailing `A11yLayoutRested` refresh
   tells them once. Prototype `ZZ_R21_DEFER` in `TryRefreshA11yInPlace` (`r21-a11y\prototypes-r21.diff`): headless
   Vesper drag BoundingRect raises 532 → 110 and 536 → 115 (−79 %); a real window raises 1,258 in a there-and-back drag
   today. Scaling bar. (b) **a11y-announce-no-tree**: `Announce()` stops setting `_a11yPropertyDirty`;
   `NeedsAccessibilityFrame` asks for the frame through `_announcements.Count > 0`, keeping a fallback for a source with
   no node yet (a walk due, not a full build): a toast beside 500 labels 434.5 → 395.5 KB (−9 %), trees 1 → 0; O(window)
   → O(1) an announcement (Junction, Aperture and Meridian toasts, the editor's format toggles, TableView sort, the
   player's sync steps). Measure both with a UIA client asking in a real window. Small; framework; no API, no pixels.
   **Landed** b130ca9a (a) and 6fb489a0 (b) (captures 3ac3b29b): a resize drag tells kept nodes' bounds at rest;
   an announcement builds no tree (row in Landed).
6. **text-near-multiple-one-prefix** (5; r21-5 Candidate; was Waiting) — near a multiple m of the advance,
   `BreakByCount` settles the rows it still sends to the prefix-table search with one m-character prefix (a one-entry
   `MeasureTextPrefixes`; `MeasureTextWidth` costs +2 %): real window, Meridian archive first drag at 150 % 72.7 → 63.3
   KB a step (−12.9 %), HarfBuzz 5,929 → 4,997; −9 % at 100 %, −3.5…−4.7 % elsewhere, 0 on CJK and Arabic; the equality
   corpus 0 of 50,923,240 rows differ. Prototype `r21-text\probe-r21-ta.patch`. Low (one real scenario, about 3 points
   over the bar). Small; no API, no pixels.
   **Landed** 643f20dd (captures 8e332aa7): rows near a multiple are settled with a one-entry prefix measure; real
   window 72.7 → 63.3 KB a step (row in Landed).
7. **layout-vesper-pan-follows-resize** (1; r21-1 Candidate; a fix, not perf) — `OnWindowResized` (CommanderApp.cs:3526)
   builds nothing while the unwrapped reader or compare is open, and only a build calls `UpdateViewerPan`
   (CommanderApp.Viewer.cs:445, :556), so after a resize the pan keeps the old viewport: the reader at the far right
   widened 1440 → 1700 stays shifted with empty space on the right (viewport 1204, max 316, offset 316; a build gives
   1664, 0, 0), and after narrowing the line end is out of reach until the next build. Give the pan the new width on
   resize, as Junction's `LeadDiffWidth`/`FollowDiffWidth` do. Expert 1 listed it under Needs the user as a visible
   change; it is ranked here as a fix of a wrong frame seen today: save before/after frames (`CapturePixels`) for the
   user in the step. A prerequisite for question 84's (a). Small; app.

   **Landed** 8931be28 (captures a2810320): the reader's and compare's pan get the new width on a resize (a lead +
   the layout hook); frames equal a fresh build (row in Landed). Step 8 must keep its far-right resize cheap.
8. **layout-pan-moves-live-cells** (1; question 84: (a), user 2026-12-06; after step 7, which it needs) — the
   Waiting text:
   - **layout-pan-moves-live-cells** (question 84, user; 1; round 20's step 5, r20-1 Candidate) — `HorizontalPan.PanTo`
   (HorizontalPan.cs:107) calls `_onChanged()` and the apps' row shapes hold the offset (CommanderApp.cs:3691, 3706,
   3725, 3735; CommanderApp.Viewer.cs:566; CommanderApp.Diff.cs:744; JunctionApp.Diff.cs:692 and :926), so every pan
   step remakes every visible row: real window, Junction commit diff 252–253 KB and 240 made a step, Vesper reader
   290–312 KB and 293 made; headless Vesper compare 487 KB and 506 made; a trackpad swipe at 60–120 events a second is
   15–58 MB/s. Prototype (`r20-layout\probe-r20-final.patch`): `PanTo` sets `Margin.Left = -Offset` on its live cells,
   calls `MarkLayoutDirty()` and `FollowOnScrollbar()`, and skips onChanged: 4.9–9.4 KB and 0 made a step, layouts −44
   %, one hover hit test fewer; SHA-256-identical pixels in four scenes. Untested: an active find bar's reveal, which
   also goes through PanTo. Not prototyped: a paint-time shift like Sticky's, which would also drop the remaining
   layouts and measures. Small–medium; framework and apps; no pixels. Prototype in round 20's scratchpad `C:\Users\fredr\AppData\Local\Temp\claude\s\031310194617\scratchpad\r20-layout\`.
   Round 21 (r21-1): the numbers hold (real window: Junction commit diff 252 → 8.1 KB a step, Vesper reader keys
   290–312 → 6.1, wheel 296 → 8.4). A find bar's reveal never pans (vertical only). Pixels equal a rebuild once the
   pan's width setters re-apply a clamped offset to the live cells and Vesper's pan follows a resize (step 7; without
   the clamp widening at the far right differs in Junction). A paint-time shift (`Transform`) drops the rest (keys 6.11
   → 0.11 KB) but differs in the split view's right half and reader rectangles ignore Transform: a later, separate
   question. A sideways wheel notch keeps about 3.2 KB a key step does not (one hit test): only matters after that.
   The user's addition: the user has an app of their own, outside this repo, that scrolls a table sideways, and wants
   a change-log note for it to pick up. Create `CHANGELOG.md` at the repo root (there is none) with an "Unreleased"
   entry: HorizontalPan's contract change (a pan step moves the live cells and no longer calls `onChanged`; row
   shapes must not hold the offset), why (the numbers above), and how to migrate (before and after code). Update
   ELEMENTS.md, LAYOUT.md and REACTIVITY.md where they describe HorizontalPan. Framework and apps; a public type's
   behaviour changes (approved), no new API.
   **Landed** 82899736 (captures 6c0c9ac8): whatever moves the offset moves the live cells with no build;
   `onChanged` runs only when no cell is in a tree; `CHANGELOG.md` (new) has the migration note (row in Landed).
9. **a11y-textinput-caret-geometry** (7; question 86: (a), user 2026-12-06) — the Waiting text:
   - **a11y-textinput-caret-geometry** (question 86, user; 7; round 20's step 10 (b), r20-7) — since ac61ace7 a
   TextInput tells readers its text and caret, but not where the caret is, so a magnifier or caret tracker gets nothing
   in single-line fields (a TextArea gives it): a small x array a caret key, only while a client listens. Small;
   framework; no API.
   Round 21 (r21-7): unchanged since ac61ace7; the x array is 4(n+1)+24 B a text version (about 0.3 KB at 68
   characters), made only when a client reads.
   **Landed** a74f4408 (captures 3273cff5): a TextInput gives readers caret, character and range boxes on UIA and
   AT-SPI, built lazily on the first ask; masked fields now offer their bullets as text (question 92) (row in Landed).
10. **a11y-composite-row-cursor** (7; question 91: (a), user 2026-12-06) — the Waiting text:
    - **a11y-composite-row-cursor** (7, framework lead; r20b2) — a list with `RowsAreComposite` gives a reader only its
    name: no item nodes, so a Down key in Junction's Files, Commit and Changes lists raises no focus event and a reader
    cannot follow the cursor as it can in History, Branches and Tags. Decide whether composite rows should expose the
    cursor's row as an item (and at what cost) before Junction's lists are called reader-ready.
    Round 21 (r21-7): about 5 raises and 0.4 KB a key with a client to expose the cursor: asked as question 91 (user).
   **Landed** 7fd2735f, af44f027 (captures 4928524a): a reader's focus follows the cursor's row in a list of
   composite rows; Junction's folder rows say their folder and files (row in Landed).
11. **junction-wrapped-line-numbers-first-line** (8, with 1; question 78: (a), user 2026-12-06; not perf) — today a
    wrapped diff row's line numbers are left-aligned on the row's last visual line (round 18's step 14, r18b14, kept
    that and its tests pin it); move them to the first visual line, right-aligned, as most diff viewers do. Pixels
    change in wrapped rows only: save before/after frames (`CapturePixels`) for the user. Small; app.
   **Landed** 69d4606e (captures 94d660b8): wrapped, a diff row's numbers are right-aligned on its first line and
   the unified sign sits there too; wrap off unchanged (question 93) (row in Landed).
12. **junction-sidebar-row-menu-keyboard** (7, with 8; question 90: (a), user 2026-12-06; not perf) — give Junction's
    sidebar a keyboard model (a focusable list with a cursor, as round 20's step 2 (680542a1) gave Files, Commit,
    Changes, Branches and Tags), so Shift+F10 and the Menu key open its row menu; the other panels wait in Waiting
    junction-row-menu-panels-keyboard. Small–medium; app.
   **Landed** 5afb6092 (captures 9dc3273b): the sidebar's rows have a cursor (one Tab stop), Enter/Space click,
   Shift+F10 and the Menu key open the row's menu; readers hear each move (row in Landed).

Question 89 (b) done by the orchestrator between steps 1 and 2 (2026-12-06, the user's yes): `dnf install
dotnet-sdk-11.0` (11.0.100-1.fc44 from Fedora's `updates`), then `/usr/local/share/dotnet` and both links removed;
`which dotnet` → /usr/sbin/dotnet (/usr/lib64/dotnet), SDKs 10.0.112 and 11.0.100; `scripts/wsl-test.sh 4aaa75ee`
HultUI.Core.Tests: 5,369 passed, 1 skipped (fedora-local-dotnet closed).

Closed from Waiting by the round 21 survey (→ Examined unless named): aperture-poster-card-cost;
text-near-multiple-one-prefix → step 6.

### Waiting

Re-ranked by the next survey.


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
- **dropdown-follow-control-on-resize** (1, correctness, low) — a Dropdown list or DatePicker calendar stays at its
  opening point when a resize moves its control; anchoring changes how a press on the control behaves. Not perf.
  Round 16 (r16-1): partly settled by abaf66d1 (a press on the custom frame's edge closes light-dismiss popups), but `FramePressedPending` is read only after the size loop, so the list still floats during an edge drag; keyboard snaps and app-made resizes keep it open.
  Round 18 (r18-1): unchanged (no commit touches DropdownElement, DatePickerElement or `FramePressedPending`).
  Round 19 (r19-1): unchanged (80212f73 only clears the swallow flag after the next frame; anchoring and the read of
  `FramePressedPending` unchanged).
  Round 20 (r20-1): unchanged; f9422cd0 (D-pad) and b1a9d153 (focus on open) touched the pickers, not anchoring.
- **junction-leads (remaining)** (tests) — `SelectConflict` (JunctionApp.Changes.cs:1477) and a conflict row's
  right-click have no test of their own (not perf; still so in round 13).
  Round 16 (r16-6): unchanged; tests, outside plan 17 (surveys stop re-ranking it).
  Round 20 (r20-8): unchanged.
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
- **controls-menu-max-height-scroll** (1; not perf: no maximum height or scrolling). Round 17 (r17-1): unchanged.
  (layout-virtuallist-spacer-stale closed by 5986d087: no parent's measure reads the spacer any more.)
  Round 18 (r18-1): unchanged.
  Round 19 (r19-1): 783be68f adds keyboard open, mnemonics and type-ahead, no maximum height: a long menu is walkable by
  keyboard yet still runs off screen.
  Round 20 (r20-1): ContextMenuElement gained only MoveToChoice (1ff0d3b6); still no maximum height.
  Round 21 (r21-1): rank higher: main's Tabs "All tabs" list (`ShowTabList`, TabsElement.cs:220) is a second caller
  with no maximum height: 160×359 for 12 tabs, 160×1,765 for 60, 160×7,038 for 240 in a 1000×300 window. No app shows a
  Tabs strip yet.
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
- **layout-list-realize-resets-ancestor-caches** (1, lead; r19b5) — rows made at draw time (`SyncVisibleItems`'
  `ReplaceChildren`, `RealizeRow`'s kept-row mark) still reset every ancestor's MeasureCache: the dirty flags are
  cleared at frame end but the caches are not, so the next unrelated layout re-measures the whole chain above the list.
  Step 5 (ee20ace5) took the row-state drop's part. Count it on a wheel notch and a resize after scrolling. For the next
  survey.
  Round 20 (r20-1): close, below the bars: a wheel notch alone resets 0 caches (already empty); only a scroll then a
  relayout pays, once (Junction History, 2 notches and a 1 px resize: measures 127 → 102, 19.05 → 17.83 KB; Vesper pane
  178 → 108.5 measures at equal KB).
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
- **reactivity-meridian-breakpoint-focus** (6; app bug, not perf; r21-8) — crossing ForceBottomWindowWidth (about
  1,330 logical px; MeridianApp.cs:127, the rebuild at :248–263) loses the body editor's keyboard focus; reproduces in
  a real window on both sides. Small; Suite scenario (j) as its test.
- **meridian-rest-wake-burst** (4, lead, not reproduced; r21-4) — once, Meridian's UI thread woke 63.7 times a second
  for 4 s at rest after a 40-notch wheel up, drawing nothing; two repeats with the frame log on showed none. Watch.

- **junction-row-menu-panels-keyboard** (question 90: (a), the rest; not perf) — after the sidebar (round 21's step
  12), give the Remotes, Reflog, Submodules, Worktrees and merge-request panels and the blame lines a keyboard model
  (a focusable list with a cursor) when each is next touched, each its own commit with tests (user, 2026-12-06).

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

- **junction-wrap-off-line-numbers** (8 with 1; question 93: (a), user 2026-12-07; not perf) — with wrapping off,
  a diff row's numbers sit at their column's left edge and the row's foot; put them right-aligned on the code's
  baseline as wrapped rows have them since 69d4606e, so toggling wrap moves nothing, and Changes' staging checkbox on
  the first line of a tall wrapped row. Before/after frames for the user. Small; app. Build it in round 22.

- **aperture-root-marks-unhandled-keys** (6, lead; r21b4) — after 2fb3d10d a key nothing acts on (a letter on a card)
  still draws a frame through the root's `MarkPaintDirty()` in `OnRootKeyDown` (10 presses, 10 frames). Marking only
  the keys `HandleKeyDown` acts on needs an audit of the player's and browse's key paths first. Small–medium; app.

- **a11y-composite-row-posinset** (7, lead; r21b10) — a composite row's position in set counts only realized rows of
  the same role: right for a fully realized list, an undercount in a long one (Junction Files in a big repo). Fix:
  each row's item index on its node. Small; framework.

- **junction-sidebar-keyboard-followups** (7 with 8; r21b12) — after 5afb6092: Junction has no F6 binding between
  panes; the collapsed rail has no keyboard model; the section "+" buttons are not Tab stops (the palette covers
  them); Enter on a row is silent to readers (no focus change, the selection flip not announced); repo row names say
  no dirty/ahead/behind state; Tab into the sidebar does not scroll the cursor row into view; the shortcuts pane
  lists no sidebar keys; a focus-only client's cost is unmeasured. A click on a repo row leaves the focus on it, so
  arrows walk the sidebar: the user confirmed it "feels correct" (2026-12-07). Small each; app.

## Landed

Round 20 (the round round 21's survey reviews; it moves to the archive at round 22's survey). Rounds 1–19 are in
[the archive](17-performance-team-ledger-archive.md#landed-rounds-14) ([round 5](17-performance-team-ledger-archive.md#landed-round-5),
[round 6](17-performance-team-ledger-archive.md#landed-round-6), [round 7](17-performance-team-ledger-archive.md#landed-round-7),
[round 8](17-performance-team-ledger-archive.md#landed-round-8), [round 9](17-performance-team-ledger-archive.md#landed-round-9),
[round 10](17-performance-team-ledger-archive.md#landed-round-10), [round 11](17-performance-team-ledger-archive.md#landed-round-11),
[round 12](17-performance-team-ledger-archive.md#landed-round-12), [round 13](17-performance-team-ledger-archive.md#landed-round-13),
[round 14](17-performance-team-ledger-archive.md#landed-round-14), [round 15](17-performance-team-ledger-archive.md#landed-round-15),
[round 16](17-performance-team-ledger-archive.md#landed-round-16), [round 17](17-performance-team-ledger-archive.md#landed-round-17),
[round 18](17-performance-team-ledger-archive.md#landed-round-18), [round 19](17-performance-team-ledger-archive.md#landed-round-19)).

| Round | Commit | Candidate | Before → after |
|---|---|---|---|
| 20 | c89f81c5, 0eef78e7 | painting-aperture-hero-band (question 82: (b)) | The saved patch (ad75ec20) landed with its numbers: PosterCache cuts each item-page hero to the middle rows the tallest box at the width step below can show (one step more for a stand-in), plus 2 rows at each end, and `HeroBytesKept` goes 24 → 12 MB; DECISIONS.md's round 19 entry rewritten (built in round 20). Real Jellyfin as the named user, NativeAOT, Vulkan, the 4K OLED at 150 %, 120 Hz, at Home 3 s after 6 pages (before any rest purge), 2 alternated pairs over 2 holds: 1440×900 hero pixels 19.3 → 11.4 MB (3 heroes both ways), picture textures 35.1 → 27.2 MB, DXGI local 102.0 → 93.2 (−8.6 %), private 239.2 → 220.1 (−8.0 %); filling the work area (3840×2088) hero 19.3 → 8.6 MB (3 → 4 heroes), textures 43.2 → 32.5, DXGI local 190.5 → 182.3 (−4.3 %), private 286.6 → 263.9 (−7.9 %). Pixels (12 SaveFrame pairs): at most 1 level, nothing outside the hero, 112–4,830 pixels (0.009–0.206 % of a hero), as round 19's approved frames pair for pair; up to 14 % of those pixels differ by 1 level in 2–3 channels (question 82's "one channel" was loose); the zoomed old band shows only while a picture is loading after a two-step narrowing. step-ab JIT pair 1 two rows slower that round 19's A/A moved alike (noise), pair 2 0/0; AOT 0/0; no allocKB moved. `AHeroKeepsOnlyTheRowsItsBoxCanShow` and `HeroesAreKeptByTheirBytesAndOneLetGoIsFreedAtOnce` fail under a reverse edit; Aperture.Tests 528 passed, HultUI.Headless.Tests 2,221 (goldens unchanged). |
| 20 | 680542a1, beb5d408 | junction-row-menu-lists-focus (question 83: (a)) | The shown view's list takes the focus from OnAfterBuild when nothing holds it and it is in the tree, as History's does: the Files tree ("Files"), the Commit tree ("Files changed"; its rows have no menu, so the keys open nothing, as a right-click), the Changes list ("Changes"), and the Branches and Tags tables; a field, the find bar or the diff keeps the focus, and a warm-up builds no list. A Tab stop with no ring: no pixels. New for all six, History included: nothing takes the focus while one of Junction's own panels or dialogs is open, and the key handler stops Shift+F10 and the Menu key on a list there (else a row's menu opened over the panel for a row behind it). A reader hears one focus event when a view opens (Branches and Tags name the caret's item; Files, Commit and Changes name the list: composite rows have no item nodes). Headless JIT view open, UI-thread KB: Files 89.5 → 89.6, Commit 74.4 → 74.4, Changes 125.7 → 125.8, Branches 315.7 → 315.8, Tags 179.9 → 180.0 (with a reader +0.1–0.3); builds and frames 1 → 1. step-ab: JIT pair 1 10 rows slower that pair 2 did not repeat (0/0; A/A 2 slower), AOT 0/0 both pairs; no allocKB moved. `ViewListFocusTests` (13) and 8 new `RowMenuKeyTests`; reverse edits fail 28 of 31, 6 of 13, 2 and 2; Junction.Tests 1,253 on Windows and on WSL Fedora, HultUI.Headless.Tests 2,221. FOCUS.md and ACCESSIBILITY-PLAN.md (checklist item 5) updated. Not done: the sidebar, the Remotes, Reflog, Submodules, Worktrees and merge-request panels and the blame lines (plain scroll views or a list with no cursor) → question 90. |
| 20 | d1d72d3f, 670a7cfa, cd8ac3a4 | reactivity-aperture-kept-page-evicted-pictures + reactivity-aperture-kept-grid-focus (the review objection to d3a18814) | (a) When the kept page goes back into the window, each picture whose source the poster cache disposed (`Source is { IsLoaded: false }`; `DisposeEvictedNow` runs first, so pictures pushed out but not yet disposed are found too) is asked for again through `ArtInPlace` and `Waiting`, its URL from a `ConditionalWeakTable` in PosterCache (no element field); `ShowPicture` at once if the cache has it; no eviction count in `IsStale`. Headless JIT, 600 films, 400 film pages: disposed tiles shown 42 → 0, requests 0 → 42, every tile drawn never → after 4 frames; the Back 46.0 → 75.1 KB (about 0.7 KB a picture asked for), landing +5.1 KB; builds 1, rows made 0; a Back with nothing lost 59.5 KB both sides; the un-kept Home control unchanged. Real window (NativeAOT, Vulkan, 1440×900 on the 4K at 150 %, fake library, 2 holds alike): disposed 42 → 0, requests 0 → 42, every tile drawn never (5 s) → after 8 frames (119–126 ms); the Back 41.4 → 66.3 KB, landing +4.8 KB. (b) A resize while away no longer leaves the kept grid with nothing focused: the column-change post-frame path (`FocusCursorCardMadeInTheFrame`) also runs while `_pendingCursorFocus` is set, so the cursor's card gets the keyboard and its ring as after a full build (7→6 and 6→5 columns); the page is not dropped (a focus check right after `ShowKeptPage` would find the card the frame then drops). step-ab JIT and AOT 0/0 both pairs, A/A 0, no allocKB moved. New `KeptPageTests` fail under each reverse edit; Aperture.Tests 531 on Windows and on WSL Fedora, HultUI.Headless.Tests 2,221. REACTIVITY.md's kept-page exception says what happens to evicted pictures. |
| 20 | 50b6d405, 51722432 | gl-vulkan-rest-cut-after-submit (expert 2's find; the review objection to d2fa02ee) | On frames drawn straight onto the swapchain the rest purge's cut is taken at the end of the last frame's own submit, rounded down (was Present's start, rounded up), so the first rest also frees the page a keyboard Back left; the f16 offscreen keeps Present's start, rounded up; `SizeRestPurge` unchanged (16 size rests measured: every one kept 1 stencil, no gain). Real window (the 4K OLED primary at 150 %, 8-bit MAILBOX 2160×1350, Aperture NativeAOT on Vulkan with the fake library, Back the last frame, 3 launches a side alternated, holds h4 245 s and h5 86 s), first rest after the grid walk: Skia 102 / 21.37 MB → 58 / 14.46 MB, DXGI local 85.36–86.36 → 71.36–74.36 MB (−14…−17 %), private 299.9–301.1 → 286.9–291.0 MB; the frame after the rest re-made +10 resources / 0.22 MB on both sides (no over-purge) and was byte-identical to the frame before, change equal to base; no extra frame. The first attempt (every path) failed `VulkanProbeTests.AfterARest_TheWindowPurgesOnce_AndDrawsTheSameFrame(f16-offscreen)` (0 of 2 on-screen pictures kept: through the offscreen, Present's blit submit sees the frame's own work done before a stamp after the submit) and was reverted. New probe test `AfterABackAndARest_TheFirstPurgeFreesThePageLeft` (8-bit; Home drawn over several frames, a page of 6 redrawn for 500 ms, Back to Home last): passes 4 of 4 with the change, fails 2 of 4 under the old cut (the probe wins the old race about half the time; Aperture's base never did, 7 of 7 walks kept the page). VulkanProbeTests 39 passed (both f16-offscreen guards; 4 video cases skipped without libmpv), HultUI.Rendering.Skia.Tests 490, HultUI.Core.Tests 5,362, HultUI.Headless.Tests 2,221. step-ab: JIT pair 1 four rows slower that pair 2 and the A/A did not repeat (the suite never runs the Vulkan surface), AOT 0/0. HDR.md updated. |
| 20 | 34dc7caa, 9f21f4e9 | reactivity-junction-blame-keeps-rows (the real-app half of grid-tableview-keeps-rows) | The Blame list uses the two-argument `RenderWith`, computes `runStart` once a blame result, and keys its rows by a `BlameRowShape`: the blame list and the source content (by reference: a new blame can move an unchanged line's heading), `CodeFont`, `DiffCodeSize` (a half-point step keeps the row height, so the framework would not catch it) and `Nocturne.Theme`; display scale, UI scale and theme switches go through the framework; hover is the row's own state, the gutters are constants, the handlers capture only the line; not tracked: a time-zone change while blame is open. Headless JIT (jrepo, Window.cs, 38 rows): folder Right/Left 451.8 → 65.3 KB (−86 %, 340 → 52 made), a filter key 771.4 → 385.0 (−50 %; the tree filter alone is 415 KB), a resize step 109.5 → 45.2 (−59 %). Real window (NativeAOT, the 4K OLED at 150 %, one hold, base/change/change/base): a tree toggle 435–448 → 51–64 KB (−86…−88 %, 328–340 → 40–52 made), a 360 px drag narrower 1,374 → 607 KB (−56 %, 820 → 244 made), wider 1,116–1,121 → 347 KB (−69 %). 14 frames SHA-256-equal to the base, including after a size step, a font change, a theme switch and back, and a new blame. step-ab: JIT pair 1 two rows slower that pair 2 did not repeat (A/A 1), AOT 0/0. `BlameRowKeepTests` (6) fail under each reverse edit; Junction.Tests 1,259 on Windows and on WSL Fedora, HultUI.Headless.Tests 2,221. |
| 20 | 58d2230e, 62536488, 5292a6cb | apps-aperture-kept-page-swap (a) + Suite scenario (l) | Navigate, Back and Forward take the kept page out before keeping the page they leave, so Home and a library swap the one kept page instead of dropping it; showing it again still checks `IsStale`, asks again for lost pictures and rings the cursor card (step 3). Headless JIT: Back to Home 183–186 → 17–33 KB (176 → 0 made, shelf builds 4 → 0–1), Forward to the library 295 → 41 KB (287 → 0 made, row builds 6 → 0), the rail Home 215 → 48, Films 315 → 62; library → film → Back → Back unchanged (only the grid is kept by then; question 85 (b)). Real window (NativeAOT, Vulkan, the fake library, one hold, ABBA): Back to Home 182–191 → 17–38 KB, Forward 293 → 40, the rail Home 182 → 17, Films 293 → 40; the third Back to Home rose 182 → 198 KB on the after side in both launches (not seen headless, with or without the bridge; unexplained). Frames SHA-256-equal 12 of 12; every new test compares with a full build. Scenario (l) is an Aperture.Tests walk (`KeptPageTests.TheWalk_HomeLibraryFilmBackBack_ThenBackAndForwardTwice_…`), as the perf suite hosts no app; reverse edits fail the swap tests, (l), the theme case, the evicted-pictures grid test and the resize tests. step-ab (the suite runs the same code both sides): JIT pair 1 2 slower, pair 2 0, A/A 0; AOT pair 2 11 slower (+11…+19 %) that a recheck did not repeat (pair 1 5, pair 2 0, A/A 0): order or noise. Aperture.Tests 541 on Windows and on WSL Fedora, HultUI.Headless.Tests 2,221. REACTIVITY.md updated. |
| 20 | bcf61ca3, 8a9140a8, 366d43e0 | reactivity-vesper-markdirty-all-parts | (a) The Multi-rename and Options fields mark the view dirty, not every part, and the rename preview uses the two-argument `RenderWith` (12–23 % more on find keys alone). Headless a key: Rename (12 files) mask 392.6 → 206.2 KB (part builds 11 → 0, made 310 → 147), find 366.4 → 139.5, 201 files mask 649.6 → 464.7; Options search 375.2 → 191.5 KB (made 289.7 → 126.7). Real window (NativeAOT): Rename typing 385.4 → 198.7 KB a key over 12 files (−48 %), 657.3 → 468.7 over 201 (−29 %). (b) A window-fit change bumps `TrailRevision` (only a trail whose crumbs change rebuilds: the path trail, or a result set's trail through `BreadcrumbBudget`) and builds the view only when Brief or Thumbnails changes rows, columns or tiles a row; title bar, rail, command line, tab strips, headers and footers read no window size. A 360 px drag, headless: Detail 1,174 → 393 KB (builds 5 → 0, part builds 55 → 5, made 810 → 133), Brief 1,346 → 433 KB; real window Detail 973.5 → 341.7 KB narrower (−65 %), 984.1 → 352.2 wider (builds 4 → 0, part builds 44 → 4, made 654 → 110). Frames SHA-256-equal to the base in 19 actions and 3 dialog closings, and to a forced full rebuild after each. New `PartTests` cases and the updated `ViewModesTests` Detail-resize test fail under the reverse edits. step-ab: JIT pair 1 2 slower (RowHeights), pair 2 1 (+11/+14 %), A/A 0, no allocKB moved; AOT 0/0, A/A 0. VesperCommander.Tests 970 on Windows (952 on WSL Fedora), HultUI.Headless.Tests 2,221. |
| 20 | 51c6accf, c6e740ce | text-textarea-fractional-drag-shapes (diagnosed, then built) | Cause: Meridian rebuilds its response TextArea when the window crosses 960, so the drag's first step searches every line (2,871 with no range yet); at 150 % that step is 621.33 px, 0.05 px from 94 advances of Consolas 12, inside BreakByCount's rounding zone, which sent all 3,426 full ASCII rows to the prefix-table search (7,145 of the drag's 7,953 HarfBuzz calls) and left about 2,000 lines with empty ranges, searched again next step; 2/3 px steps land near a multiple 4 times in 40, 1 px steps once. Fractional widths themselves are not the cause. Fix: near a multiple the search stops at m−1 or m characters, and both walk back to the same space unless the m-th character is a space or no space comes before it, so the row breaks by its count except in those cases; away from a multiple unchanged. Not a trade: opens unchanged, the word cache ends smaller (7,949 → 6,551 KB). Headless JIT, Meridian archive at 960, first 40-step drag: 2/3 px 144.2 → 62.4 KB a step (−57 %; HarfBuzz 7,953 → 4,931, itemized 66.0k → 39.2k), 1 px 58.2 → 34.4 KB (−41 %); second drag 0 HarfBuzz both sides. Real window (NativeAOT, the 4K at 150 %, client 2160×1350, one hold, 4 launches alternated): first drag 157.8 → 72.7 KB a step (−54 %), HarfBuzz 9,250 → 5,929, UI-thread cycles 14.8–15.7 → 12.5–12.8 M a step; second drag 4.5 KB both. Breaks identical (equality corpus 17,270 widths, 43.2M rows, 0 differ; 892 widths in the zone); 164 frames byte-identical but the response-time rows. step-ab: AOT 0 slower both pairs (A/A 1); JIT pair 1 six a11y rows +11…+23 %, pair 2 0, a11y re-run 1 and 2 different rows, a same-code A/B 0 (those scenes use labels, not a TextArea: noise or code layout; "rename a pane, UIA" slower in 3 of 4 pairs, watch it at the release suite). Both new tests fail under the reverse edit; Core 5,365, Headless 2,222 (goldens unchanged), Meridian 680, Junction 1,259; WSL Fedora slnf 23 projects pass. |
| 20 | 4c0fb610, bfca25a9 | a11y-placeholder-name-patch (a) | A Name, Description, IsExpanded or IsToggled change on a leaf that offers text now takes the leaf patch: `RemakeLeaf` makes its node again with its text as a build does, falling back to a rebuild when the text source or the kind of text version changed; a text change in the same frame is left to that leaf; a version-only move goes on the applied node; the AT-SPI bridge sets name and description in place. Value keeps its own path (text version, or a rebuild for unversioned sources); IsPassword, Role, IsEnabled, AccessibilityHidden, AutomationId, a non-item IsSelected, a canvas's Text, a terminal's Value and text sources with children still rebuild. Headless JIT, 40 placeholder changes on a focused TextInput beside 103 / 503 / 2,003 nodes, 2 rounds alternated: UIA (HeadlessUiaReader) trees 1 → 0, 9.74 / 44.12 / 173.02 → 0.64 KB a change, median 49 / 167 / 620 → 16–17 µs; AT-SPI trees and walks 1 → 0, 9.76 / 44.14 / 173.04 → 0.37 KB, median 43 / 200 / 785 → 1.6 µs; events the same both sides (one Name 30005 / one accessible-name); a keystroke and caret move after it unchanged. Junction (History with content search, 171 nodes): a placeholder set by code 18.50 → 0.61 KB; the Text/Regex mode click (the only placeholder change found in any app, not hot) walks in place instead of a rebuild, 175.9 → 158.2 KB. step-ab: JIT pair 1 3 slower (+10–13 %, a11y wheel and rename AT-SPI), pair 2 0, A/A 0, a11y re-check over 3 pairs 0 with equal best mins; AOT pair 1 1 (+13 %), pair 2 0, A/A 1; no allocKB row moved. Seven reverse edits each fail a test; Core 5,365, Headless 2,234, Linux bridge 105, Junction 1,259, Vesper 970, Meridian 680, Aperture 541, Reel 53; WSL Fedora slnf 24 projects pass. |
| 20 | b79a2b2e | saveframe-test-read-retry | The SaveFrame tests read a saved file with a retry on `IOException` for up to 5 s, decode from memory, and assert with the file name and byte count when a decode fails; the byte comparison of two saves reads through the same retry. CI run 45559316130 (attempt 1) had `SKBitmap.Decode(path)` return null right after the file appeared, though `WriteWhole` moves a whole `.partial` into place (since da072679): most likely another process held the fresh file. No product change; a reverse edit cannot make the race fail on demand. SaveFrameTests 10 pass on Windows. |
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

## Examined, not worth it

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

No question is open: 88 (the user's live reader check) was done and 92 and 93 were answered (a) on 2026-12-07 (below until the round 22 survey archives them).
The answered questions are in the archive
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
with a CHANGELOG.md note, 85 → (a), 86 → (a), 87 → (c), 89 → (b) (done), 90 → (a) and 91 → (a) (round 21's steps 8–12; the texts are in
[the archive](17-performance-team-ledger-archive.md#needs-the-user-rounds-1821)).

Round 20's open question (asked at the survey merge, 2026-12-05). Recommendation in brackets.

88. **A live screen-reader check** (r20-7; a request, not a decision): no desktop reader has checked these yet. With
    NVDA and Narrator (Orca on Linux if convenient): (a) a menu opened with the mouse reads its checked or first item
    and highlights it (1ff0d3b6); (b) typing echo, caret, character and word moves in Meridian's URL field and
    Aperture's search (ac61ace7); (c) Aperture by keyboard after 1ff0d3b6; (d) Junction History, Shift+F10 or the Menu
    key reads the row menu's first item (fa6f96e2). The older unchecked menu steps are in Waiting (live-reader check of
    menus). [When convenient; tell the team what a reader said or skipped.]
    User, 2026-12-06: after round 21; ask again after its release.
    User, 2026-12-07, parts A (menus: Fluent sample, Junction) and B (text fields: Meridian, Aperture) with Narrator
    and NVDA on main c66b655b. Right in both: a pointer-opened menu reads its first or first checked
    item ("Dark mode, checked, 1 of 5") and highlights it; F10 then Down, Down/Up with places, separators skipped;
    Right and Escape; the dropdown ("When plugged in, combo box, collapsed", opened: "2 of 3"); character and word
    moves; Magnifier follows the caret; a password field reads "hidden"/"star", never a character (92 (a) holds).
    Found (Waiting a11y-reader-check-r21-findings): a dismissed menu leaves Narrator's highlight on its item; the
    first character typed in an empty single-line field is followed by "new line", and End reads "new line"
    (Narrator; NVDA "blank"); F10 says "Menu bar, menu bar" in Narrator. NVDA draws no outline: its Visual
    Highlight is off by default, not ours.
    Part C (Aperture by keyboard), both readers right: each card is read by its title, "button", and "watched"
    when watched; Enter opens it on its play button ("Play <title>, button"), Back returns to the card.
    Part D (Junction): History (Shift+F10, Escape), Branches and Tags right in both (NVDA says "History list" first,
    as it names a list focus enters). Files, Commit and Changes: Up/Down and Shift+F10 right; Narrator says "Files
    pane" then the row, NVDA only the row; NVDA says "level 1" on every Files row; Changes rows read "U, <name>";
    a click outside a menu leaves Narrator's highlight (Escape moves it). Sidebar: "Workspaces and repositories,
    list, <workspace>, 1 of 155"; Narrator adds "selected" on the active repository, NVDA "unselected" on every
    other row; Enter switches and keeps the focus; Shift+F10 right; arrows walking the sidebar after a click "feels
    correct" (the user). A fetch's notification is read at once in both. Findings added to the Waiting item.

Round 21's open questions (92 asked after step 9, 93 after step 11, 2026-12-07). Recommendations in brackets.

92. **Masked fields offer their bullets as text to readers** (step 9, a74f4408, r21b9): to let a magnifier or caret
    tracker find the caret in a password field, step 9 made a masked TextInput offer its bullets as its text, with
    the same caret and character boxes; its text version stores the length, caret and anchor, never the value, and
    turning the mask on or off reports no text change. So UIA password fields now have the text pattern (bullets),
    AT-SPI sends text-changed events with bullets, and on Android the node carries the caret offset and caret moves
    are reported as selection changes. Before, a masked field offered no text (its Value was already bullets since
    2026-10-05). (a) Keep it. (b) Take the masked part back out: masked fields offer no text and no geometry, as
    before; other fields keep step 9. [(a): no real text is reachable (tested from a reader's thread), it matches
    the bullets the Value already reads, and a magnifier can follow the caret while a password is typed.]
    User, 2026-12-07: (a), keep it.

93. **Wrap off: should the line numbers move too?** (step 11, 69d4606e, r21b11): with wrapping on, a row's numbers
    are now right-aligned on its first line (question 78 (a)). With wrapping off they stay as before: at their
    column's left edge and the row's foot. So toggling wrap moves the numbers sideways (and, in a one-line row,
    6.2 px up or down). (a) Right-align them and put them on the code's baseline with wrap off too, so toggling
    wrap moves nothing; a small follow-up in round 22, frames before and after. (b) Leave wrap off as it is.
    [(a): one place for the numbers in both modes, as most diff viewers draw them, and no jump on a toggle. Also
    noted: Changes' staging checkbox stays centred in a tall wrapped row; (a) would move it to the first line too.]
    User, 2026-12-07: (a). Waiting junction-wrap-off-line-numbers.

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

From 2026-12-05 (round 20's survey merge); earlier entries are in the archive ([to 2026-10-25](17-performance-team-ledger-archive.md#log-2026-10-07-to-2026-10-25),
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
[2026-11-24 to 2026-11-25, round 19](17-performance-team-ledger-archive.md#log-2026-11-24-to-2026-11-25-round-19)).

- 2026-12-05: round 20's survey merged (it started 2026-12-04 at ~23:10 UTC, after the branch moved onto the history
  rewritten on 2026-11-29; see Phase). Eight reports in `17-reports/r20-*` (13314bc0 … e76d1fe1, measured on 488c0b5e),
  all SATISFIED: no. Two review objections, both to round 19's build: d3a18814 (a kept page's pictures evicted by the
  poster cache draw blank; experts 4 and 6) → step 3; d2fa02ee (the rest purge's cutoff races the last frame's submit;
  experts 2 and 3) → step 4. Leads were passed between experts during the survey (4's eviction to 6 and 8, 2's cutoff to
  3). Round 19 helped the real apps (r20-8: Aperture Back −77…−86 %, GPU memory at rest −19 % on the real server, Vesper
  Tab −83 %). Main's 120 commits since round 19's release cost the desktop nothing measurable but 8 B an element
  (f9907e4e) and Reel's exe +2.53 MiB (question 87). Build order: 12 steps, decided steps 1–2 first; questions 84–89
  asked; saveframe-request-png-race closed as product (its test → step 11). Harness notes for the build: experts 1 and 7
  each hit a SetThreadExecutionState argument error right after taking the desk lock and abandoned the mutex (0
  launches); several holds ran with the idle gate failed while other experts' testhosts ran (counts only, as the brief
  allows); af2f8aff lets the display sleep unless a film plays, so a hold keeps it awake itself. Usage 21 % of the week.
  Phase → build, step 1 next.
- 2026-12-05: step 1 landed (c89f81c5, captures 0eef78e7; agent spawned ~02:02 UTC after the 5-hour window reset, ~35
  min): Aperture's hero band (question 82 (b)), at Home after 6 pages private −8.0 % in 1440×900 and −7.9 % filling the
  4K, DXGI local −8.6 % / −4.3 %; pixels as approved. The agent found that apps/Aperture/README.md's probe sample (since
  95084545, 2026-09-24) named the Jellyfin account: replaced by a placeholder (72dc86c5); the name is still in history
  (the user decides). Briefs: a pixel approval counts channels a pixel, not only pixels; the 4K reported HDR on during
  the holds. Usage: weekly 21 % before the step.
- 2026-12-05: step 2 landed (680542a1, captures beb5d408; agent ~65 min): five more Junction views' lists take the focus
  when nothing holds it, and no list opens a row menu under one of Junction's own panels. The remaining row-menu panels
  have no keyboard cursor → question 90 (asked); composite-row lists give a reader no cursor moves → Waiting
  a11y-composite-row-cursor. Guideline: a panel an app draws in its own tree leaves the focus where it was, so a focused
  list underneath opens its row menus over the panel unless the app stops the menu keys.
- 2026-12-05: step 3 landed (d1d72d3f, 670a7cfa, captures cd8ac3a4; agent ~62 min): round 19's kept page no longer shows
  blank tiles after the poster cache's cap (42 → 0 disposed, every tile drawn after 8 frames in a real window, the Back
  +25 KB only when pictures were lost), and a resize while away no longer leaves the grid unfocused. Guideline from the
  agent: a page kept out of the window and handed back without a build re-checks every resource a shared cache may
  dispose while it is away, found by state, not key; a focus hand-over set during a build must survive the frame that
  makes the rows again.
- 2026-12-05: step 4 landed as 4b (50b6d405, captures 51722432; agent ~35 min, then ~80 min resumed): the first attempt
  (the cut after the submit on every path; grid walk DXGI local −14…−17 %, item pages smaller) failed the f16-offscreen
  guard and was reverted; the agent's per-path variant keeps the old cut through the offscreen and the new one on the
  direct path, with the same walk numbers. Its first probe could not tell the cuts apart: on a texture's first draw Skia
  keeps the Vulkan image alive, not the texture, so a picture first drawn in the last frame is freed under any cut.
  Guidelines: a rest-purge probe must go Back to a page drawn before; a time cut after a frame's submit cannot tell a
  fast GPU's finished frame from the frame before it (microseconds against Skia's whole milliseconds). Step 5 waits for
  question 84; step 6 next.
- 2026-12-05: step 6 landed (34dc7caa, captures 9f21f4e9; agent ~54 min): Junction's Blame keeps its rows, a tree toggle
  −86…−88 % and a drag −56…−69 % in a real window, frames identical. Guidelines from the agent: a two-argument
  `RenderWith` row that reads anything beyond its item needs a shape (half-point size steps escape the framework's
  item-height check); the real-window driver reports window and monitor in DPI-unaware units (the 4K shows as
  2560×1440), so read the app's own SIZE and gfx lines; the first headless run of a session hashed differently after a
  font change, so compare frames from later runs.
- 2026-12-05: step 7 (a) landed (58d2230e, scenario (l) 62536488, captures 5292a6cb; agent ~65 min): Home ↔ a library by
  Back, Forward or the rail reuses the kept page, −80…−91 % a navigation in a real window, frames identical. Open lead:
  a third Back to Home cost +16 KB on the after side in a real window only. AOT step-ab rows moved between pairs
  although no suite code changed (the after side runs second): noise. Guidelines: a swap works only if the kept page is
  taken out before the page left is kept; under `pwsh -File` an array argument arrives as one string.
- 2026-12-05: step 8 landed (bcf61ca3, 8a9140a8, captures 366d43e0; agent ~51 min): Vesper's rename typing −29…−48 % a
  key and a detail-view drag −65 % in a real window, frames identical. Guideline: a resize bumps the revision of each
  part sized from the window and builds the view only for a grid fit change (CommanderApp.cs's OnWindowResized comment
  and the Parts note say so); Aperture's own `WindowFitChanged` was left as it is.
- 2026-12-05: step 9 landed (51c6accf, captures c6e740ce; agent ~90 min): the first TextArea drag at 150 % was not about
  fractional widths but a width 0.05 px from a multiple of the advance, which sent every ASCII row to the prefix search;
  first drag −54 % in a real window, breaks identical. Follow-up lead (≈ −13 % more): measure only the one prefix that
  settles m−1 against m (62.4 → 54.1 KB a step) → Waiting text-near-multiple-one-prefix. Guidelines: Meridian frame
  hashes skip the response-time rows; Pillow's `getbbox()` on RGBA looks only at alpha, so compare in RGB; an app that
  rebuilds a TextArea at a width makes the next drag an open. Watch "rename a pane, UIA" (JIT) at the release suite.
- 2026-12-05: step 10 (a) landed (4c0fb610, captures bfca25a9; agent ~61 min): a placeholder change with a reader
  patches one node instead of building the window's tree (O(window) → O(1), same events). Lead: each AT-SPI keystroke in
  a TextInput still walks the whole bridge (115 / 185 / 442 µs a key at 103 / 503 / 2,003 nodes) because
  ApplyPatchedProperties hands a text-source Value to ApplyChanges → Waiting a11y-atspi-textinput-value-walk.
  Guidelines: when an element gains a text source, re-check every observer fast path gated on `AccessibleTextSource is
  null` (that gate meant Value but blocked Name too); app test projects count nodes from `HeadlessUiaReader.Tree`, since
  `Window.BuildAccessibilityTree` is internal.
- 2026-12-05: step 11 landed (b79a2b2e): the SaveFrame tests' read is retried and decoded from memory. Made here, not by
  an agent: one test file, a handful of edits, nothing to measure. The build order's other steps wait for questions
  84–87; the whole test suite runs next.
- 2026-12-05: round 20 whole suite (one agent, ~33 min) on a detached merge a6989d10 of origin/main bdc17f67 (main's
  44962470 Focus and 5094e741 / 4b51fab0 / bdc17f67 Tabs, no conflict) and the branch f886346d: Windows `HultUI.slnx -c
  Release` 31 projects, 15,625 passed, 256 skipped, 0 failed (Core 5,370, Headless 2,265, Skia 490, Junction 1,259,
  Vesper 970, Aperture 541, Meridian 680, Reel 53; UiTests 25 passed, 132 skipped without `HULTUI_UITESTS`); WSL Fedora
  the slnf's 23 projects 12,601 passed, 263 skipped, 0 failed, then Junction 1,259, Meridian 680, Aperture 541, Reel 53
  each in a private D-Bus session, 0 failed; docfx `--warningsAsErrors` 0 warnings, 0 errors. Perf watch from step 9:
  step-ab base 00194020 against a6989d10, 3 pairs JIT, filter `rename a pane over 1,000 rows` (UIA and AT-SPI): 0 slower,
  0 faster each pair, A/A 0/0, UIA best min 0.453 → 0.458 ms, allocKB 0.2 both: not slower. Phase → release.
- 2026-12-05: round 20 merged into main 965a2240 and pushed (gated: origin/main bdc17f67 unchanged since the tested
  merge a6989d10 and checked again just before the push; 965a2240 differs from it only in this ledger); the primary
  checkout fast-forwarded behind the guard; the branch moved to 965a2240. CI run 47517904543 and CodeQL 47517901735
  green on the first attempt. Round 20 kept 10 steps in 34 commits: Aperture's hero band −8 % private memory and its
  kept page swap (Back to Home 182–191 → 17–38 KB, Forward 293 → 40), evicted kept pictures asked for again (blank 42 →
  0) and the cursor card refocused after a resize; the rest cut after a submit on the direct swapchain path (grid walk
  DXGI local −14…−17 %); Junction's row-menu lists take the focus, Blame toggles −86…−88 % and drags −56…−69 %; Vesper's
  rename typing −29…−48 % a key and a detail-view drag −65 %; Meridian's first TextArea drag at 150 % −54 % (a width
  near a multiple of the advance); a placeholder change with a reader O(window) → O(1); the SaveFrame test's read
  retried. Usage 21 → 31 % of the week. Round → 21, Phase survey; the loop stops here and round 21 starts in a fresh
  context.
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
