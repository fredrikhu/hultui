# Plan 17 ledger

State of [the performance team](17-performance-team.md). The orchestrator updates this
file after every step and commits it with the step's work. Full survey reports are in
[`17-reports/`](17-reports/).

- **Round:** 21
- **Phase:** survey — round 21 next, in a fresh context (nothing started). Round 20 RELEASED 2026-12-05: main 965a2240
  (the merge of origin/main bdc17f67 and the branch 26eb7741), CI run 47517904543 and CodeQL 47517901735 green on the
  first attempt; the whole suite passed on the merge a6989d10, which differs from 965a2240 only in this ledger. Steps
  1–4 and 6–11 landed (c89f81c5, 680542a1, d1d72d3f and 670a7cfa, 50b6d405, 34dc7caa, 58d2230e, bcf61ca3 and 8a9140a8,
  51c6accf, 4c0fb610, b79a2b2e); step 5 (question 84), 7 (b) (85), 10 (b) (86) and 12 (87) wait for the user: the round
  21 survey re-ranks them, building any whose question is answered by then. Questions 84–90 wait in Needs the user. The
  branch now sits on 965a2240 (main), so round 21's branch base is that merge. Round 20's files (the survey brief
  `brief-r20-survey.md`, `archive_r20.py`, `phase_r20.py`, `merge_r20.py`,
  `remap.py`, `desk.ps1`, agent ids `r20-agents.txt`, probes `r20-<area>\`) are in this session's scratchpad
  `C:\Users\fredr\AppData\Local\Temp\claude\s\031310194617\scratchpad\`. Round 19's (the survey brief
  `brief-r19-survey.md`, build briefs `brief-r19b<N>.md`, `brief-r19-presuite.md`, `brief-r19-fullsuite.md`,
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
- **Probe code:** round 18 surveys in session 00f54f03's scratchpad `C:\Users\fredr\AppData\Local\Temp\claude\eb4e2037ca05cb48\00f54f03-b511-4949-9273-30fe719e1bbb\scratchpad\r18-<area>\`; round 17 surveys in session 35903ed7's scratchpad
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
| 1. Layout | 20 | no | none (ee20ace5 keeps the row-state change a paint change, 19.1 KB a History step; 11a8f412's grow path fired 0 times in six scenes and three app suites; frozen columns under 1 % a notch; the D-pad commits run 0 FindInDirection on the desktop). Real window (2 holds, 3 launches): a sideways pan remakes every visible row (Junction commit diff 252 KB and 240 made a step, Vesper reader 290–312 KB, compare 487 KB) → step 5, question 84 |
| 2. SkiaSharp: painting | 20 | no | d2fa02ee: the rest purge's cutoff, at Present's start rounded up, loses a sub-millisecond race, so the first rest keeps the page a keyboard Back left (Aperture grid walk DXGI local 85.36 vs 73.36–74.36 MB) → step 4 (owner 3); 1cc5725f is exact (a bare Alt drew 0 frames); main's commits free on the desktop. Real window (2 holds, 9 launches): 29f7c2ce's disabled ToggleSwitch draws a window-sized layer every frame it shows (no app shows one) → Waiting painting-controls-paint-bounds |
| 3. GL and Vulkan | 20 | no | agrees with expert 2 on d2fa02ee and owns the step → step 4; otherwise no regression on Windows from round 19 or main's 120 commits (d2fa02ee at 150 %: DXGI local −60 %, private −30 % at rest, app threads 0.33–0.70 wakes a second after the purge). af2f8aff now lets the display sleep unless a film plays. Reel's exe +2.53 MB is disk only → question 87 |
| 4. .NET runtime | 20 | no | d3a18814: the poster cache's count cap disposes a kept page's pictures and Back shows them blank (headless, 600 fake films: 42 of 53 after 400 item pages), nothing asks again → step 3 (owner 6); f9907e4e: +8 B an element, below every bar; d17e5dc9 and 06f45a54 pull HttpClient into Reel's AOT exe (+2.53 MiB, +34 %) → question 87; saveframe-request-png-race closed as product (the writer writes `.partial` and moves it) → step 11 (the test) |
| 5. Text pipeline | 20 | no | none (the equality corpus: 0 of 33,981,475 rows differ; main's TextArea edits touch input and fonts, not storage). Real window: at 150 % a TextArea's first drag gets no byte win from round 19's wrap ranges (Meridian archive 157.8 vs 155.5 KB a step; UI-thread cycles still 18.8 vs 45.7 M) → step 9 (diagnose first) |
| 6. Reactivity and reconcile | 20 | no | d3a18814: agrees with expert 4 and owns the fix (find the pictures by their unloaded source: `Key` is null once a picture shows) → step 3 (a); a resize while away brings the kept grid back with no focus → step 3 (b). Real window (1 hold, 4 launches): Junction's Blame remakes every row on a tree toggle (435–448 KB) and a drag (1.1–1.4 MB) → step 6; Vesper's Rename and Options fields and the detail-view resize rebuild every part → step 8 |
| 7. Accessibility bridges | 20 | no | none; round 19's a11y steps hold in real windows (Vesper Name raises 153 → 9–10 a navigation, UI-thread provider calls 12,300 → ~2,000; Shift+F10 in History reads the first item). ac61ace7: 3 raises a typed character with a client, no caret geometry → question 86; a placeholder change rebuilds the a11y tree → step 10. Real window (2 holds, 5 launches): 12 BoundingRect raises remain in a Vesper navigation → Waiting; no desktop reader has checked ac61ace7 → question 88 |
| 8. App workloads | 20 | no | round 19 helped the real apps: Aperture Back −77…−86 %, GPU memory at rest −19 % DXGI on the real server, Junction's start at the big change −34 % working set, Vesper Tab −83 %. Real windows on the real Jellyfin: the kept page is dropped whenever another is kept, so Home ↔ a library never reuses it (220 KB a Back against 30–50 kept) → step 7, question 85; the eviction trigger is about 30 film pages on the real server; fedora-local-dotnet's condition is met → question 89 |

## Queued candidates

Rounds 1–19's build orders all landed but round 6's step 8, round 10's step 14, round 11's step 1 (c), round 14's
step 8, round 15's step 8 (a) and round 19's step 10b (the HDR run), measured and declined, round 11's steps 13
and 14, round 13's step 5 (b), round 15's step 1 and round 16's step 10, measured with nothing to change, round 13's
step 6 (c), not attempted (back to Waiting), and round 19's step 11 (a), measured and not kept for pixels until
question 82 (b) made it round 20's step 1; round 17's steps 9, 10 and 11 landed as round 18's steps 5, 12 and 1
(rounds 5–19 are in [the archive](17-performance-team-ledger-archive.md#round-19-build-order), with each survey's closed-from-Waiting
note). Round 20's build order is below: its two decided steps (questions 82 and 83), then the survey's ranking.
A build step may bundle one expert's related small candidates as separate commits. Items marked **(user)** wait for a
decision in Needs the user; the rest of their step goes ahead.

### Round 20 build order

Ranked by expected effect in the real apps over cost (the brief's "Real apps first"), after the two decided steps; the
two review objections next. Each step names the report lines its brief quotes (`r20-k` = `17-reports/r20-k-<area>.md`)
and measures its real-app case in a guarded real window (the lock `Global\HultUI-r20-desktop`, the harnesses in this
session's scratchpad `r20-<area>\`; call `SetThreadExecutionState` inside the try that releases the lock: experts 1 and
7 each abandoned the mutex on its argument error) as well as by step-ab. Every Junction fixture is a copy reset with
`git reset --hard HEAD` first (Waiting scratch-fixtures-thinned). Items marked (user) wait for their question; the rest
of their step goes ahead.

1. **painting-aperture-hero-band** (question 82: (b), decided; 2; round 19 step 11 (a)) — from branch
   `claude/q82-hero-band` (ad75ec20, the saved patch on d9eed705, unverified): bring it onto this round's base, re-prove
   it with step-ab, the real Jellyfin numbers (Home after 6 pages, 1440×900 and filling the 4K at 150 %) and the tests,
   and reverse DECISIONS.md's "Aperture keeps a hero's whole picture" entry. Round 19 measured hero pixels 19.3 → 11.4
   MB, DXGI local −6…−9 %, private −8…−10 %; frames differ by 1 level in at most 0.21 % of a hero's pixels (approved).
   Small; app. Landed: c89f81c5 (captures 0eef78e7).
2. **junction-row-menu-lists-focus** (question 83: (a), decided; 1, with 7 for readers; round 19 step 13) — the Files,
   Commit and Changes views and the 14 other lists with row menus (Branches, Tags, the sidebar…) take the focus when
   nothing else holds it, as History does, so Shift+F10 and the Menu key reach their row menus. r20-7: a menu open costs
   5.18 KB a11y, 1 focus and 1 structure event, Down 1.28 KB; the open's 234 KB on all threads is mostly the overlay
   make (r20-6: 156–163 KB, 0 builds). One more Tab stop and a reader focus event when a view opens. Small; app; its own
   commit with tests. Landed: 680542a1 (captures beb5d408): Files, Commit, Changes, Branches and Tags; the rest →
   question 90.
3. **reactivity-aperture-kept-page-evicted-pictures** + **reactivity-aperture-kept-grid-focus** (6, with 4; r20-4 REVIEW
   and Candidate, r20-6 C1 and C3; the review objection to d3a18814) — separate commits. (a) `PosterCache.Trim` disposes
   a kept page's pictures (`DisposeEvicted`, PosterCache.cs:464) and `ShowKeptPage` shows the page with no build, so
   those tiles draw nothing (`DrawImage` returns at a missing bitmap, SkiaRenderContext.cs:1690). Headless, 600 fake
   films, 400 item pages: 42 of 53 kept pictures disposed, 0 asked for again; an un-kept Home asked again for all 11 it
   lost. Real server: the trigger is about 30 film pages (r20-8). Fix per r20-6 C1: find them by `Source is { IsLoaded:
   false }` (not by `Key`, which `ShowPicture` sets to null), the URL from an app-side
   `ConditionalWeakTable<IImageSource,string>` filled where PosterCache makes the picture (no element field: 4cbb3556),
   then for each: `Key = url`, `PictureLook(element, null)`, `_posters.Get(url, null, inPlace: true, out own)`, an
   `ArtWait` registered as `Waiting` does (`WithRef`, `_artWaits`, `AskToPruneArtWaits`), and `ShowPicture` at once if
   `own`. Back stays 13–15 KB plus one landing a lost picture. Guard: a `KeptPageTests` case with a small cache capacity
   (0 disposed sources after landing, requests equal the pictures lost, no build). Not an eviction counter in `IsStale`
   (every Back would build once the cache is full). (b) After a resize while away the kept grid comes back with nothing
   focused (a full build focuses the cursor card): focus the live cursor card after `ShowKeptPage`, or count the columns
   a row in `IsStale`. Small; app; no API; (a) brings back pictures that should have shown. Landed: d1d72d3f (a),
   670a7cfa (b), captures cd8ac3a4.
4. **gl-vulkan-rest-cut-after-submit** (3, with expert 2's probe and credit; r20-2 and r20-3 Candidates; the review
   objection to d2fa02ee) — take the Vulkan rest purge's cutoff at the end of the last frame's own flush and submit,
   rounded down, instead of at Present's start rounded up (`RestPurge.TakeDue`; `_rest.Presenting`,
   SkiaVulkanRenderSurface.cs:565), so the first rest frees the page a keyboard Back left. Aperture grid walk then
   Escape, 4K at 150 %: shipped 102 resources / 21.37 MB, DXGI local 85.36 MB; the cut 58 / 14.46 MB, local 73.36–74.36
   MB, private −11…−13 MB (DXGI local −13…−14 %); no over-purge (6–7 resources made again after the rest on both sides).
   Start from `r20-painting\probe-r20.patch` (`PAINT_RESTCUT=submit`). `RestPurgeTests` pins rounding up and needs its
   intent changed; add a VulkanProbeTests case where Back is the last frame before the rest; measure `SizeRestPurge`
   (the same rule) separately before changing it (`VulkanProbeTests.AfterSizeChangesRest_TheWindowKeepsOneStencil`).
   vk-instance-extensions-once rides along only if Init is touched. Small; framework; no API, no pixels. Landed as 4b:
   50b6d405 (captures 51722432), the cut after the submit on the direct swapchain path only; the first attempt (every
   path) failed the f16-offscreen guard and was reverted.
5. **layout-pan-moves-live-cells** (question 84, user; 1; r20-1 Candidate) — `HorizontalPan.PanTo`
   (HorizontalPan.cs:107) calls `_onChanged()` and the apps' row shapes hold the offset (CommanderApp.cs:3691, 3706,
   3725, 3735; CommanderApp.Viewer.cs:566; CommanderApp.Diff.cs:744; JunctionApp.Diff.cs:692 and :926), so every pan
   step remakes every visible row: real window, Junction commit diff 252–253 KB and 240 made a step, Vesper reader
   290–312 KB and 293 made; headless Vesper compare 487 KB and 506 made; a trackpad swipe at 60–120 events a second is
   15–58 MB/s. Prototype (`r20-layout\probe-r20-final.patch`): `PanTo` sets `Margin.Left = -Offset` on its live cells,
   calls `MarkLayoutDirty()` and `FollowOnScrollbar()`, and skips onChanged: 4.9–9.4 KB and 0 made a step, layouts −44
   %, one hover hit test fewer; SHA-256-identical pixels in four scenes. Untested: an active find bar's reveal, which
   also goes through PanTo. Not prototyped: a paint-time shift like Sticky's, which would also drop the remaining
   layouts and measures. Small–medium; framework and apps; no pixels.
6. **reactivity-junction-blame-keeps-rows** (6; r20-6 C2; the real-app half of grid-tableview-keeps-rows) —
   JunctionApp.Blame.cs:117: the two-argument `RenderWith((l, _) => BlameRow(...))`, `runStart` once a blame result
   (cached by the `lines` reference), and rows made again when the content, `DiffCodeSize` or `CodeFont` changes.
   Headless, blame on Window.cs, 39 rows: folder Right/Left 441.0 → 56.9 KB (−87 %), a filter key 460.5 → 75.5 (−84 %),
   a resize step 205.5 → 77.9 (−62 %); 0 pixels differ. Real window: a tree toggle 435–448 KB and 328–340 made, a 360 px
   drag 1.1–1.4 MB and 820–852 made. About 15 lines; app; the risk is a missed input (stale rows). Landed: 34dc7caa
   (captures 9f21f4e9).
7. **apps-aperture-kept-page-swap** (6, with 8 and 4; r20-8 Candidate (a); after step 3) — `KeepPage` drops the kept
   page before `ShowKeptPage` (`DropKeptPage`, ApertureApp.KeptPage.cs:115), so Back, Forward or the rail between Home
   and a library never reuses it: real server, 4K at 150 %, Back to Home from a library 223.7 KB, Forward 185.7, against
   29.7–51.9 KB for a kept Back. (a) When the page arrived at is the kept one, take it out before keeping the page left
   (still one page): about −80…−88 % on those navigations. (b) (question 85, user) Home kept beside the last grid (two
   pages, about +0.27 MB). Add Suite scenario (l) as its guard (8). Small; app; no API, no pixels. Landed (a): 58d2230e,
   Suite scenario (l) as an Aperture.Tests walk 62536488, captures 5292a6cb; (b) waits for question 85.
8. **reactivity-vesper-markdirty-all-parts** (6; r20-6 C4) — separate commits. (a) The Rename and Options fields call
   `MarkDirty`, which builds every part on every key (CommanderApp.Rename.cs; CommanderApp.Options.cs:112):
   `MarkViewDirty` drops a key 310 → 132 KB (−57 %) with an identical frame; Vesper's Rename preview list
   (`RenderWith(RenameRow)`, Rename.cs:286) rides along if it pays. (b) `OnWindowResized` (CommanderApp.cs:3526) calls
   `MarkDirty` when `WindowFitChanged`: a 360 px detail-view drag costs 778–786 KB, 3 builds, 33 part builds and 477–486
   made (parts about 92 % of a resize build); bump `TrailRevision` and build the view only. Small; app. Landed: bcf61ca3
   (a), 8a9140a8 (b), captures 366d43e0.
9. **text-textarea-fractional-drag-shapes** (5; r20-5 Candidate; diagnose first) — at fractional layout widths (every
   resize at 150 %), a TextArea's first drag with wrap ranges shapes nearly as many words with their cut points as
   searching every line does: Meridian archive at 960, headless, 144.2 KB a step with 2/3 px steps and ranges, against
   57.9 with 1 px steps and 143.1 without ranges; 6,496 of 7,953 HarfBuzz calls are prefix-table segments under
   `MeasurePrefixes`; real window 157.8 against 155.5 KB a step (6.3 MB a drag), UI-thread cycles 18.8 against 45.7 M.
   First log, for each search at fractional widths, which windows shape which words; build only a fix that is not a
   trade (ceiling: −58 % first-drag bytes at 150 %). Medium; no API, no pixels. Landed: 51c6accf (captures c6e740ce);
   the cause was a width near a multiple of the advance, not fractional widths.
10. **a11y-placeholder-name-patch** (7, low; r20-7 Candidate) — the Placeholder setter (4a73919d) notifies Name, but the
    leaf patch requires `AccessibleTextSource is null` (Window.cs OnElementPropertyChanged), which TextInput no longer
    meets since ac61ace7, so with a client a placeholder change rebuilds the whole a11y tree (O(window)): let a Name
    change on an element with a text source take the leaf patch. Not measured; no app changes a placeholder often. (b)
    (question 86, user) caret geometry for single-line fields. Small; framework; no API. Landed (a): 4c0fb610 (captures
    bfca25a9); (b) still waits for question 86.
11. **saveframe-test-read-retry** (4, tests; r20-4 Waiting; was saveframe-request-png-race) — the writer already writes
    `<path>.partial` and moves it into place (`WriteWhole`, Window.SaveFrame.cs:131–138, since da072679), so CI's
    failure (run 45559316130 attempt 1) was the test reading too early: read the bytes with a short retry on
    `IOException`, decode from memory, and assert non-null with a message. Tiny; tests only. Landed: b79a2b2e (tests
    only; made by the orchestrator, no agent).
12. **reel-desktop-no-http-stack** (question 87, user; 4; r20-4 NEEDS THE USER) — only if (a) or (b): keep `HttpClient`
    out of the Windows apps' NativeAOT exes (Reel 10,399,744 → 7,960,064 B, −2.33 MiB; Aperture −79 KiB). Small;
    framework (HultUI.Media.Mpv).

Closed from Waiting by the round 20 survey (→ Examined unless named): saveframe-request-png-race (as product; its test
half → step 11). grid-tableview-keeps-rows stays: its real-app half is step 6.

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
- **junction-changes-leads** (6/7/8, reader behaviour, no perf number) — only the caret is told to a reader, not a
  multi-selection's other members; a reader's "select" on a folder row clicks it, which opens or closes the folder. (The
  perf parts were examined by round 8: below the bars.) Round 13: still so (round 12 touched no selection pattern).
  Round 16 (r16-6, r16-7): unchanged; reader behaviour with no perf number, outside plan 17 (surveys stop re-ranking it).
  Round 20 (r20-6, r20-7): unchanged; Junction got only icons (5cc043c3).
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
- **fedora-local-dotnet** (environment) — once Fedora ships the final `dotnet-sdk-11.0`, remove
  `/usr/local/share/dotnet` and both links, `/usr/local/bin/dotnet` and `/usr/local/sbin/dotnet` (`which` picks the sbin
  one). Round 13 (r13-4): Fedora 44's updates have only 11.0.100~rc.3; `wsl-test.sh` follows the dotnet on PATH.
  Round 14 (r14-4): `updates` and `updates-testing` still have only 11.0.100~rc.3; both links still in place.
  Round 17 (r17-4): on 2026-11-19 `updates-testing` has the final 11.0.100-1.fc44, `updates` still rc.3; the installed rpm is dotnet-sdk-10.0; both links still in place. The user could take it from updates-testing now.
  Round 18 (r18-4): the same on 2026-11-22 (`updates` rc.3, `updates-testing` the final 11.0.100-1.fc44; the installed
  rpm dotnet-sdk-10.0; both links in place).
  Round 19 (r19-4): the same on 2026-11-24 (`updates` rc.3, `updates-testing` the final 11.0.100-1.fc44; the installed
  rpm dotnet-sdk-10.0-10.0.112; both links in place).
  Round 20 (r20-8): the condition is met: Fedora's `updates` has dotnet-sdk-11.0 11.0.100-1.fc44; WSL has
  dotnet-sdk-10.0-10.0.112 installed and both links in place (`which dotnet` gives /usr/local/sbin/dotnet). Needs sudo →
  question 89.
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
- **findbar-count-not-announced** (7, reader behaviour, not perf) — a find bar's new "n of m" reaches the bridge as a
  Name change on the count label; a reader speaks it only if it moves there (no `Announce`, no live regions).
  Round 18 (r18-7): unchanged.
  Round 19 (r19-7): unchanged.
  Round 20 (r20-7): unchanged.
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
- **aperture-poster-card-cost** (6 or 8, lead; r18b9) — after step 9 a Home shelf turn is mostly the 7 poster cards it
  makes, about 5.6 KB each (headless ~50.6 KB a turn). A lighter card or cards kept across pages could take most of it.
  For the next survey.
  Round 19 (r19-6, r19-8): low: a card is 7.1–7.8 KB to make; a real page turn 80.2 KB for 11 cards, once every 11 keys.
  Levers: reactivity-aperture-card-caption-in-card (the two caption labels in the card, not in a column of their own: 6
  → 5 elements, an estimated −0.66 KB a card, Back −10 %, a shelf turn −6 %; measure first, pixels byte-identical) or
  question 79.
  Round 20 (r20-6, r20-8): low; grid Down 40.4 KB a key; the real Home's first shelf turned no page in 14 Rights (0.2 KB
  a key).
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
- **a11y-atspi-renames-unfetched** (7, lead; r20-7) — 6af9bd17's rule (no Name raise for an item no client was given) is
  UIA only: on Linux `EmitPropertyChange` (LinuxAccessibilityBridge.cs:788–947) still sends accessible-name for every
  renamed row with an object, about 153 signals a Vesper 151 ↔ 191 navigation. A caching client holds every row's name,
  so carrying the rule over needs proof of what Orca caches (no desktop Orca here).
- **a11y-composite-row-cursor** (7, framework lead; r20b2) — a list with `RowsAreComposite` gives a reader only its
  name: no item nodes, so a Down key in Junction's Files, Commit and Changes lists raises no focus event and a reader
  cannot follow the cursor as it can in History, Branches and Tags. Decide whether composite rows should expose the
  cursor's row as an item (and at what cost) before Junction's lists are called reader-ready.
- **text-near-multiple-one-prefix** (5, lead; r20b9) — after step 9 a row near a multiple of the advance still builds a
  prefix table where one prefix measure would settle m−1 against m: about −13 % more on Meridian's first drag at 150 %
  (62.4 → 54.1 KB a step, headless). Small; for the next survey to rank.
- **a11y-atspi-textinput-value-walk** (7, lead; r20b10) — each AT-SPI keystroke in a TextInput still walks the whole
  bridge (115 / 185 / 442 µs a key at 103 / 503 / 2,003 nodes, headless): `ApplyPatchedProperties` hands a text-source
  Value to `ApplyChanges`. Setting the Value in place when `AtSpiAccessible.KeepsValue` holds would make it O(1). Small;
  Linux bridge; for the next survey to rank.

## Landed

Round 19 (the round round 20's survey reviews; it moves to the archive at round 21's survey). Rounds 1–18 are in
[the archive](17-performance-team-ledger-archive.md#landed-rounds-14) ([round 5](17-performance-team-ledger-archive.md#landed-round-5),
[round 6](17-performance-team-ledger-archive.md#landed-round-6), [round 7](17-performance-team-ledger-archive.md#landed-round-7),
[round 8](17-performance-team-ledger-archive.md#landed-round-8), [round 9](17-performance-team-ledger-archive.md#landed-round-9),
[round 10](17-performance-team-ledger-archive.md#landed-round-10), [round 11](17-performance-team-ledger-archive.md#landed-round-11),
[round 12](17-performance-team-ledger-archive.md#landed-round-12), [round 13](17-performance-team-ledger-archive.md#landed-round-13),
[round 14](17-performance-team-ledger-archive.md#landed-round-14), [round 15](17-performance-team-ledger-archive.md#landed-round-15),
[round 16](17-performance-team-ledger-archive.md#landed-round-16), [round 17](17-performance-team-ledger-archive.md#landed-round-17),
[round 18](17-performance-team-ledger-archive.md#landed-round-18)).

| Round | Commit | Candidate | Before → after |
|---|---|---|---|
| 19 | 15ce0b4b, 6618b3d7 | a11y-served-item-tell-first (the review objection to ea71cc0a) | A raise on an item served on demand waits while the eager item node's provider with its runtime id is not yet told gone: it goes to the disconnect thread behind the tells and every later raise queues behind it until the queue drains (the order before ea71cc0a); raises with nothing to wait for still go out at once; a served item handed to a client is told first on the client's thread; `Dispose` runs what is left, held raises included (`WindowsAccessibilityBridge.cs` only; `UiaDetachedElementTests`, 4 tests that fail under a reverse edit). Real window (the 1440p, 100 %, 200 Hz, NativeAOT, FlaUI client asking), Vesper 3 → 1,001 entries, 12 crossings a side: unreadable focus events 4/12 → 0/12 (`--mode reader`), 7/12 → 0/12 (`--mode ask`); UI-thread tells 0 → 0 (the survey's prototype told 1 in 3 at 4.5 ms); the reader-like client hears all 24 HasKeyboardFocus changes a launch (18–20 before); held crossings' UI-thread a11y 1.55 → 1.13 M cycles median (reader), 0.84 → 0.54 (ask), the held raises 0.24–0.57 M on the disconnect thread. Junction's palette close after 10 Downs: 13–14 disconnects on the worker, 0 on the UI thread, frame cycles unchanged within noise, client logs equal. 12 `HeadlessUiaReader` streams equal; step-ab 0 slower JIT and AOT (A/A moved the same rows). |
| 19 | 3132bead, 02aa5ede, 26a06925 | dotnet-aperture-picture-body-deadline (the review objection to e8b37be9) | One deadline per picture download, 30 s from taking its slot, covering the send and the body (a `CancellationTokenSource` a download; the slowest real download was 563 ms, a 370 KB hero beside seven posters on a 200 kbit/s link ~26 s; a failed picture stays Failed for the session, so a short deadline would cost slow links their pictures); waits whose element left the window, and the older of two waits on one element, are dropped by a post-frame callback asked for from `Waiting()` and `OnAfterBuild`, never inside a build. Junction's markdown pictures get 1 minute (uploads up to 16 MB). Stall probe (8 stalled bodies, then 4 healthy): 12 in flight and 0/4 loaded at 60 s → 0 in flight, 8/8 Failed, 4/4 loaded by 40 s. Headless leak probe heap 1.72 → 41.06 MB (4,887 waits, 4,876 off the tree) → 2.38 → 2.83 MB, 0 waits after the deadline (prune alone 1.36 → 1.86 MB; the ~1 MB more is the probe's 8 stalled reads rooted until the deadline). Healthy runs unchanged (heap 1.35–1.81 vs 1.36–1.79 MB, +0.15 KB a download); real window (the 1440p, NativeAOT, fake library) a library first open 559.8 → 562.5 KB, 10 item pages 3,519 → 3,530 KB, same builds and pictures. step-ab: AOT 0/0; JIT rows that moved flip between pairs with src/ and samples/ unchanged and no app in the suite (noise). 4 tests fail under their reverse edits; Aperture and Junction pass on Windows and Fedora. |
| 19 | acf21785, b55db653 | reactivity-vesper-tab-builds-both-trails | On Tab or a click into the other pane, `LightTrail` recolours each trail's one active-pane element in place (the drive label by a `Ref`, `TextColor` and `MarkStyleDirty`; the result pill by `Restyle`, for its hover tint); when that element is not on screen the trail builds as before (REACTIVITY.md's Vesper paragraph updated). Headless JIT (base/change alternated, repeats identical): Tab 88.8–96.5 → 16.0–16.3 KB (−82…−83 %), trail builds 2 → 0, made 73 → 9; a click into the other pane 124.5–126.1 → 45.9–51.7 KB (−59…−64 %), made 87–92 → 23–28; Tab beside a result set 86.4–86.8 → 28.0 KB (−68 %). Real window (the 1440p, 100 %, 200 Hz, NativeAOT, GL 1240×820) Tab ×20 82.5 → 16.4 KB a Tab (−80 %), made 61 → 9, 1 frame a Tab both sides. Frames byte-identical (SHA-256 after every action; the new test checks each against a full build after Tab, a click, Tab with the pointer on the pill, a pane swap, another folder, a theme change and a narrow window; it fails under three reverse edits). step-ab: AOT 0/0, A/A 0; JIT rows flipped between pairs with no framework file changed (noise). VesperCommander.Tests 965 passed. |
| 19 | d2fa02ee, bb3a632a | gl-vulkan-rest-purge (closes Waiting skia-rest-purge-vulkan) | Once a Vulkan window has drawn no frame for 30 s, one loop deadline purges what the last frame did not draw with (`PurgeUnusedResources` cut off at the start of the last presented frame) and then Skia's scratch (upload staging); GL excluded. Rest 30 s: a purged picture comes back in the frame that shows it (+0.9 ms render for a grid's posters, 6.8 MB; +1.4 ms for an item page, 23.6 MB; no blank frame), and a user reads a page for 60–90 s. Real window (the 1440p, 100 %, 200 Hz, NativeAOT, Aperture fake library), base → change at rest: after a walk Skia 59.91 → 11.78 MB, DXGI local 91.3 → 51.3–55.3 (−39…−44 %), private −16 %; after 6 item pages Skia 45.37 → 19.16, local 66.7 → 55.0 (−17.5 %), non-local 25.4 → 13.4 (−47 %), private −13 %; after a second rest local −53 % / −35 %, private −23 % / −21 %. Back and Forward after the rest: 1 frame each, UI KB as base, the re-upload in that frame (render 0.54 → 1.44 ms grid, 0.15 → 1.53 item). App-thread idle wakes unchanged (0.27–0.85 a second; the purge is one wake a rest). Reel: no purge while playing; paused past the rest frees 0.56 MB of Skia, DXGI unchanged. Frames byte-identical (in-process `Window.SaveFrame`, SHA-256). step-ab: AOT 0/0; JIT pair 2's nine rows not in pair 1 (the suite builds no Vulkan surface: noise). `VulkanProbeTests.AfterARest_TheWindowPurgesOnce_AndDrawsTheSameFrame` (8-bit and F16) and 4 `RestPurgeTests` fail under reverse edits; Fedora slnf 0 failed. |
| 19 | ee20ace5, 119028a0, 964e6dcf | layout-list-row-drop-keeps-ancestors (kept on the scaling bar) + label-focus-no-clipboard (correctness) | (a) A VirtualList's row-state drop marks paint, not the boxes around the list (plus a BoundingRect notification, which keeps a reader's refresh on its coalesced schedule; without it 13 a11y tests failed). Headless per key: Junction Files tree onto a folder layouts 64.8 → 8.0, measures 227 → 0, leaf 176 → 14, content 112 → 6; Commit tree onto a folder layouts 64.5 → 11.9, measures 162 → 1.3; onto a file 105 → 68; the Commit diff Down/Up measures 163 → 108; 0 of 480 frames differ; bytes 0 to −1 KB. Real window (the 1440p, 100 %, 200 Hz, NativeAOT, 2 holds, alternated 4–6×): Files layouts 59 → 8, measures 227 → 0, layout phase 0.09 → 0 ms, UI-thread cycles min −4 % / −6 % (two holds), median −11 %; Commit layouts 32 → 9, measures 242 → 1, cycles min −4 % / −6 %, median −6 %; KB and frames equal. The time minimums sit under the 5 % bar in one hold: kept on the scaling bar (O(the view around the list) of relayout per row change removed; step 6 builds on it). Heights that move still mark layout (`InvalidateHeights`, the patch's height check); a shrink's scroll clamp now happens at draw. step-ab: AOT 0 slower; JIT one AT-SPI rename row +10 % in pair 1 only, pair 2's known RowHeights flake; the rows that drop rows −2.6…−3.6 % min in all four pairs. `VirtualListRowDropLayoutTests` (8, all 4 change paths fail at the base). (b) `Window.OnFocusChanged` hands a selectable label the clipboard on any focus change (from code or a reader's focus request); `MoveFocus`'s own hand-over removed as redundant; `LabelFocusClipboardTests` fail at the base. Windows and Fedora (slnf; Junction, Vesper, Meridian, Aperture each alone) 0 failed. |
| 19 | ebdeae54, 8c623f48 | apps-junction-tree-cursor-rows-only | Junction's Files tree and Commit file tree keep the cursor as the live list's `CurrentIndex`, drawn through `RenderWithState`, set by every build from the cursor path (Blame.cs:55 and Review.cs:1600 still show it); a cursor step moves it on the live list with no build, and a key that moves nothing does nothing; the `Open` flag stays in the items; the least scroll is applied at once. Headless JIT per key: Files onto a folder 53.4 → 8.2 KB, builds 1 → 0, made 44 → 8; back onto the open file 53.5 → 8.3; Down at the end 45.4 → 0.3, made 36 → 0; Commit onto a folder 73.2 → 12.7 KB, made 63.7 → 11.9; folder ↔ open file 72.9–73.2 → 8.9–9.2, made 65 → 9; Down at the end 60.1 → 0.3. Real window (the 1440p, 100 %, 200 Hz, NativeAOT): Files 22 folder keys 52.2 → 7.9 KB a key (−85 %), Commit 12 keys 72.9 → 8.8 (−88 %), builds 1 → 0, 1 frame a key both sides. Frames byte-identical (340); the UIA bridge raises the same events key for key (rows are composite; the cursor drives no accessible state); the keyboard stays where it was. step-ab: AOT 0/0; JIT pair 1's two RowHeights rows (the known flake). `TreeCursorLiveTests` (10; 8 fail under a reverse edit); `ChromePartTests` now check that a key moving nothing builds nothing. Junction.Tests 1,214 on Windows and Fedora. |
| 19 | 7578917c, 3b324619, cf499fa8, 22a71b8e | dotnet-junction-changes-diff-kept-whole (with expert 6) | Junction's Changes data takes d9a59972's cap: each side under 262,144 characters (`WholeChangesChars`) is read whole as before; past it git is stopped, only the files that ended inside are kept, the file shown (or opened on) is read with the load, the rest on first show, and the 2 neighbouring rows are read ahead ("No textual changes" and untracked diffs are made on show past the cap). Raw patch text was rejected (still O(changed characters), 2 B a character as a string); per-file reads only would cost a git run on every first show in small repositories. cf499fa8: `--no-optional-locks` does not stop `git diff` refreshing the index under index.lock (git 2.53), so both reads pass `-c diff.autoRefreshIndex=false`. Headless JIT, start allocation and heap after a full GC: clean equal; docs\ deleted 47.9 → 14.1 MB, heap 14.5 → 3.9, ws 106.0 → 81.4; the big deletion 256.1 → 20.0 MB, heap 86.7 → 4.7, ws 243.5 → 89.7; parsed lines kept 458,215 → 5,120. Real window (the 1440p, 100 %, 200 Hz, NativeAOT, GL, 12 launches alternated): clean equal; docs\ heap 12.7 → 7.1 MB, ws 115.6 → 109.9; src+tests deleted heap 53.0 → 7.6 MB, ws 172.8 → 110.5 (−36 %), all-thread MB by 1.2 s 148.4 → 21.9; AOT start UI +8–16 KB. The Changes view: UI KB and frames equal at open and over a 10-key walk, each diff on its key's first frame; all threads +1.6–2.4 MB over the walk (the read-ahead). step-ab 0/0 JIT and AOT. 9 new `ChangesPatchTests` (three reverse edits fail); Junction.Tests 1,223 green three times on Windows and on Fedora. |
| 19 | c994a2e3, 766493c8, b50b212e, d6205749, 5951ea61, 534eeb98 | text-textarea-wrap-ranges + suite-bidi-rows-fresh-session + the cref nits | (a) A TextArea line keeps the widths its rows hold for, and a resize inside them takes its rows. The design widened the brief's lo/lo+1 range (5× fewer searches but not fewer bytes) to the widths where each row's walk-back lands on the same space; rows with no prefix table (BiDi: ar, he, th, emoji) keep no range. d6205749 fixed the first commit's own regression (a minified open +9…13 %: range work now only in passes that keep ranges); 5951ea61 stops the search helpers capturing loop locals (a JIT slowdown). Equality: 10 documents × 4 styles, 1, 1/3, 1/4 and 0.1 px steps, jumps, returns, range ends, edits: 0 rows differ of 33.98 M (Windows) and 35.65 M (Fedora) plus ~3 M at range ends; lines searched −80 %. Headless JIT, Meridian at 960, the first 40 × 1 px drag: archive 140.8 → 57.9 KB a step (−59 %), 2,928 → 183 lines searched, 298k → 41k characters itemized; TODO 38.4 → 18.6; big 30.3 → 30.2 KB (searches 792 → 70, itemized 285k → 34k); ar unchanged; a second drag over the same widths bytes equal, searches −90 %. Real window (the 1440p, NativeAOT, timer steps framed by WM_ENTERSIZEMOVE): Meridian archive at 960 153.0–156.8 → 66.5 KB (−57 %), UI-thread 29.0 → 8.8 Mcycles a step (−70 %); big 33.3 → 35.2 KB (+6 %) but 45.6 → 11.6 Mcycles (−75 %); Junction ledger 41.8 → 40.3 KB, 9.0 → 5.8 Mcycles (−36 %); typing unchanged or better (3.05 → 2.89 Mcycles a key). (b) The three wrap resize rows drag once, untimed, before timing (their history changes; new baselines in 534eeb98): bidi wrap 159.6 → 11.7 KB, rtl Hebrew 189.3 → 8.6, plain 17.0 → 13.7. (c) The two crefs (docfx 0 warnings). step-ab: JIT and AOT faster on resize a wrapped TextArea (−30…−38 %), rtl −70 %, bidi −20 %; JIT's RowHeights row +36…41 % in both pairs (no changed code reaches it; bimodal, −28 % in an earlier run and its A/A); AOT 0 slower; A/A 0/0. Windows and Fedora suites pass. |
| 19 | 43e92a52, 8fcc00f5 | dotnet-vesper-viewer-walk-cancel-collect | Vesper's viewer and diff colour walks take a token their view cancels on close or a move to another file; after a big walk (≥ 2,000 lines finished, or ≥ 32 MB, finished or cancelled) one `GC.Collect(2, Aggressive)` once 2 s pass with no walk and no input (Junction's 58a4fc26 rule, inside Vesper; NATIVE-AOT.md says so). The walk after a close at 150 ms (headless JIT): 35.7 / 31.5 MB over 628 / 502 ms → 0.0; three flips on all threads 81.1 → 37.7 MB (real window 81.4 → 37.3–37.8). At rest, headless (working set / private / committed): after the open 117.9–118.2 / 72.2 / 30.6 → 92.2–92.5 / 46.1–46.3 / 6.4 (−22 %); after the flips 124.5 / 78.2–78.5 / 35.8 → 92.7–92.9 / 45.7–46.2 / 4.7 (−25 %). Real window (the 4K, 3840×2160 at 150 %, 120 Hz, primary; NativeAOT; 2 holds): after the close 142.3–142.8 / 147.1–147.5 / 30.7 with GC counts frozen → 121.3–121.4 / 125.7–126.8 / 9.5 (−15 %); after the flips 151.5–152.0 / 156.2–157.1 / 37.2 → 122.6–122.7 / 127.2–127.5 / 8.0 (−19 %); colours on a file kept open land as on the base (5,869 of 8,001 lines by 2.4 s); the collection pauses 4.7–5.2 ms, 2.03 s after the last key, no late frame. step-ab: rows that moved are matched in the A/A (the suite runs no Vesper code), allocKB 0 rows. 3 `HighlightWalkTests` fail under 5 reverse edits; VesperCommander.Tests 968 on Windows, 950 on Fedora. |
| 19 | 6af9bd17, 2ee684a1 | a11y-item-renames-unfetched (question 80: (b)) | On UIA a list's item node with no native object yet (no client was given it) gets no Name raise, no wrapper and no native object; the reader's focus target is exempt (it may hold a served item with the same runtime id from before the list crossed to ≤200 items) (`WindowsAccessibilityBridge.cs`, ACCESSIBILITY-PLAN.md). Real window (the 4K, 3840×2160 at 150 %, 120 Hz, NativeAOT Vesper, 151 ↔ 191 entries, 20 moves, alternated ×2 per client, min/median): reader-like client frame 5.91–5.95 / 6.32–6.48 → 1.61–1.63 / 1.77–1.82 ms (−73 %), cycles ~20 → 5.2 M, a11y block 5.4 → 0.7 ms, Name raises 153–154 → 3–4, UI-thread provider calls 12,384 → 834, QIs 13,824 → 924; focus-only frame 2.81–2.91 / 3.10–3.27 → 1.31–1.35 / 1.62–1.71 ms, calls 3,713 → 263; kept wrappers / native objects 262 / 160 → 112 / 10. The client heard the same 21 focus events in order with the same names, equal HasKeyboardFocus, IsSelected, bounds and structure events; only Name events dropped (3,071 → 71). Headless 14 reader streams: 11 equal, 1 equal but 4 dropped renames of rows no client had; Vesper's timing-dependent tests give the same variants. Step 1's case still 0 of 12 lost. step-ab: AOT 0 slower (a UIA checkbox click −16 %); JIT pair 1 the RowHeights rows (bimodal, no bridge); allocKB 0 rows. 4 new tests fail under reverse edits; `AListsItemRenamedUnderTheReadersFocus` now expects only the focused item's rename. |
| 19 | 1cc5725f, 919886b8, 70d4edd6 | painting-mnemonic-cue-frames (kept) + painting-aperture-hero-band (measured, not kept: question 82) | (b) Alt down and up draw a frame only in a window that shows a mnemonic (559aeffb marked every app's root paint-dirty): frames per Alt press 2.0 → 0 when Alt is let go separately, 1.0 → 0 pressed and released before the next frame, in Junction, Vesper, Meridian, Aperture and Reel (headless JIT); a mnemonic on screen still draws its cue; `MnemonicCueTests` fails under both reverse edits; each app's bare-modifier test now presses Alt. (a) Heroes cut to the band their box can show (at 150 % 718 of 1,224 rows; filling the 4K 680 of 2,160; `HeroBytesKept` 24 → 12 MB, the same heroes kept): real Jellyfin, Home after 6 pages, the 4K at 150 %: 1440×900 private −8.2 %, DXGI local −8.6 %; filling the 4K private −9.6 %, DXGI local −6.4 %; but each hero frame differs by one level in ≤0.064 % of its pixels, so it was reverted (DECISIONS.md 919886b8; the patch saved) and asked as question 82. step-ab 0/0 JIT and AOT (A/A noise only). Windows: Core, Headless (goldens unchanged), Aperture, Vesper, Meridian, Reel, Junction pass; Fedora 0 failed. |
| 19 | d3a18814, b7177e38 | reactivity-aperture-keep-back-page (question 79: (b)) | The last Home or library grid left is moved under a holder no window shows (still mounted, so its shelf parts keep their hosts) and goes back into the window before its own build, so what did not change is handed back and what changed while away is patched; dropped on sign-out or sign-in, a scale or theme change, a refresh or a played film (the data generation moves), another library, sort or filter, and another page kept in its place (REACTIVITY.md: the exception to the let-go rule). Headless JIT: Back to Home 294–298 → 15.8 KB, 297 → 7 elements made, shelf builds 6 → 0, frames 2 → 1 (−95 %); Back to a grid 287 → 35 KB, 292 → 32 made (−88 %); the first Back after cursor keys −84…−85 %; Enter +0.5 KB and one element (the holder). Real window (the 4K at 150 %, 120 Hz, NativeAOT, fake library): Back to Home 293.6 → 15.0 KB, 297 → 7 made, 2 → 1 frame; Back to a grid 285.7 → 34.4 KB; working set after the walk 161.5 → 156.0 MB. Retention: 100 open/back cycles over 100 pages, heap on the page equal to the base (5.89 MB), on an item page +0.27–0.28 MB (the one kept page), flat. Frames byte-identical to a full build's Back (kept Home, kept grid, a Home patched by a setting changed while away); Home now also keeps its scroll offset. step-ab 0/0 JIT and AOT. 8 `KeptPageTests` fail under their reverse edits; Aperture 473 on Windows and on Fedora's second run (the first hit a step 2 test race, Waiting postercache-stall-test-race). |
| 19 | fa6f96e2, e0510a76 | junction-keyboard-row-menus (question 81: (a)) | `Window.OpenContextMenu(element)`, which Shift+F10 and the Menu key call, asks a focused list for its keyboard row first (`CurrentIndex`, else `SelectedIndex`; internal `Element.KeyboardContextMenuRow`), then walks up from that row as a right-click does (a composite row opens its own menu); an off-screen row is scrolled in by the least amount and realized, and scrolled back if no menu opens; the menu opens under the row (`ContextMenuAnchor` also uses the selected row); a list with neither index behaves as before. In Junction only History's list holds the focus, so History's commit menu now opens from the keyboard (the same items as a right-click); the Files, Commit and Changes views focus nothing, so the keys still open nothing there (question 83). A reader hears the same events as 783be68f's `OpenContextMenu(row)` (a focus event on the first item; Escape back to the commit). Vesper and Aperture handle the keys first; Meridian's rows have no framework menu. step-ab 0 slower JIT and AOT, A/A 0/0. 9 Headless and 7 Junction tests (`RowMenuKeyTests`), 12 failing under the reverse edit; Windows and Fedora green. FOCUS.md, ELEMENTS.md and ACCESSIBILITY-PLAN.md's live-reader step 5 updated. |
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

## Examined, not worth it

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

Round 20's survey asks 84–89 and step 2 asks 90 (below). No question is open from rounds 1–17, nor from round 18 but question 78; round 19's 82 and 83 are answered and are
round 20's decided steps 1 and 2. The answered questions are in the archive
([round 19's 79–81](17-performance-team-ledger-archive.md#needs-the-user-round-19),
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
19's steps 12, 10 and 13).

Round 18's open question (asked at step 14, 2026-11-23; not perf). Recommendation in brackets.

78. **Junction: where a wrapped diff row's line numbers sit** (step 14, r18b14; not perf): today a wrapped row's line
    numbers are left-aligned and sit on the row's last visual line (step 14 kept that and its tests pin it). Most diff
    viewers put them on the first line, right-aligned. (a) Move them to the first visual line, right-aligned (pixels
    change in wrapped rows only). (b) Leave them. [(a) reads like other diff viewers; a small app change, its own commit
    before the release.]

Round 19's questions 82 (asked at step 11) and 83 (asked at step 13), answered 2026-11-25: round 20's decided steps 1
and 2. Recommendations in brackets.

82. **Aperture's hero pictures cut to the band they show** (round 19 step 11 (a); not kept for pixels): cutting each
    film's backdrop to the rows its box (at most 420 logical px tall) can show saves, on the real Jellyfin at Home after
    6 pages on the 4K at 150 %: in a 1440×900 window hero pixels 19.3 → 11.4 MB, picture textures 33.3 → 25.3, DXGI
    local −8.6 %, private −8.2 %; filling the 4K private −9.6 %, DXGI local −6.4 % (the server never sends a backdrop
    larger than its 1920×1080 original, so the −90 MB estimate did not happen). But frames are not byte-identical: each
    hero frame differs by one level (1 of 255) in 112–4,830 pixels (≤0.064 %), all inside the hero (Skia's sampling
    coordinates round differently on a cut picture; aligning the band to 64 rows or drawing without mipmaps did not
    remove it), and a window narrowed by more than one width step before the new picture lands draws the old band zoomed
    until it does. (a) Keep the whole picture. (b) Cut to the band, with those pixel changes. [(b) if the images look
    the same to you, as with questions 68, 69 and 73: the frames are saved (`r19b11\hero-base\`, `hero-change\`) and can
    be shown with the differing pixels marked; the patch is `r19b11\hero-band.patch` in session e91920b9's scratchpad.]
    → **(b)** (2026-11-25, the user, after seeing the 2 most-changed of 12 frame pairs, differing pixels marked: "The images
    look the same to me so go ahead."): every differing pixel is 1 level in one channel, 0.009–0.206 % of a hero's
    pixels, in rows. Round 20's decided step 1; the patch is on branch `claude/q82-hero-band` (ad75ec20; the Alt hunks
    of the saved tests patch dropped, as 1cc5725f landed them).
83. **Junction's row-menu lists and the keyboard focus** (round 19 step 13; not perf): since fa6f96e2, Shift+F10 and the
    Menu key open a focused list's current row menu, and in Junction that now works in History, the only view whose list
    holds the focus. The Files, Commit and Changes views and the 14 other lists with row menus (Branches, Tags, the
    sidebar…) focus nothing, so their menus are still out of reach from the keyboard and for a reader. (a) Each such
    list takes the focus when nothing else holds it, as History does (one more Tab stop and a reader focus event when a
    view opens). (b) Leave them. [(a): the row menus become reachable without a mouse; an app change in Junction, its
    own commit with tests.]
    → **(a)** (2026-11-25, the user: "Sure go ahead."): round 20's decided step 2.

Round 20's questions (asked at the survey merge, 2026-12-05). Recommendations in brackets.

84. **HorizontalPan moves its cells in place** (step 5; r20-1): today each sideways pan step calls the pan's
    `onChanged`, the app builds again and every visible row is remade (Junction's commit diff 252 KB a step, Vesper's
    compare 487 KB; a trackpad swipe 15–58 MB/s). Moving the live cells by their left margin instead costs 5–9 KB a step
    with identical pixels. HorizontalPan is public (HultUI.Core.Builders). (a) Change its behaviour: a pan step moves
    the cells and no longer calls `onChanged`; the apps drop the offset from their row shapes. (b) Keep today's
    behaviour by default and add a public opt-in (for example a constructor flag): new public API. (c) Leave it. [(a):
    every user of HorizontalPan is in this repo and the step changes them all; no new API. (b) if outside users should
    keep the old contract.]
85. **Aperture keeps two pages for Back** (step 7 (b); r20-8): step 7 (a) lets Home ↔ a library by Back, Forward or the
    rail reuse the one kept page (about 220 → 30–50 KB). Keeping Home beside the last grid would also make Home cheap
    after film → grid → Back → Back, holding about +0.27 MB more and widening question 79's one-page answer. (a) One
    page (step 7 (a) only). (b) Two pages. [(a) for now: (b) adds one navigation a visit; the team asks again with step
    7's numbers if it shows.]
86. **Caret geometry for single-line fields** (step 10 (b); r20-7): since ac61ace7 a TextInput tells readers its text
    and caret, but not where the caret is, so a magnifier or caret tracker following the caret gets nothing in
    single-line fields (a TextArea gives it). (a) Add it: a small x array a caret key, only while a client listens; no
    API. (b) Leave it. [(a): a magnifier loses the caret in every URL and search field today, and the cost runs only
    with a client.]
87. **Reel's installer size** (r20-4, r20-3): Reel's NativeAOT exe grew 34 % (7.39 → 9.92 MiB) because d17e5dc9 and
    06f45a54 bring in `HttpClient` (`MpvHttpStream`, `MpvLoopbackProxy`), an https fallback for a libmpv without TLS.
    The project's own Windows libmpv has TLS, so on Windows the path runs only with a self-supplied libmpv. Run time is
    unchanged (working set +0.4–0.6 MB, start equal). (a) Skip it on Windows (`!OperatingSystem.IsWindows() &&` at the
    three call sites, MpvBackend.cs:162 and 258–260): Reel 10,399,744 → 7,960,064 B (−2.33 MiB), Aperture −79 KiB; a
    self-supplied Windows libmpv without TLS loses the fallback. (b) A trim feature switch the Windows apps set: no
    public type, but the switch name becomes a contract. (c) Leave it: disk only. [(c), unless installer size matters to
    you; then (a).]
88. **A live screen-reader check** (r20-7; a request, not a decision): no desktop reader has checked these yet. With
    NVDA and Narrator (Orca on Linux if convenient): (a) a menu opened with the mouse reads its checked or first item
    and highlights it (1ff0d3b6); (b) typing echo, caret, character and word moves in Meridian's URL field and
    Aperture's search (ac61ace7); (c) Aperture by keyboard after 1ff0d3b6; (d) Junction History, Shift+F10 or the Menu
    key reads the row menu's first item (fa6f96e2). The older unchecked menu steps are in Waiting (live-reader check of
    menus). [When convenient; tell the team what a reader said or skipped.]
89. **The .NET 11 SDK in WSL Fedora** (Waiting fedora-local-dotnet; r20-8; a request): Fedora's `updates` now ship
    dotnet-sdk-11.0 (11.0.100-1.fc44); WSL still runs the hand-installed SDK through `/usr/local/sbin/dotnet` and
    `/usr/local/bin/dotnet`. It needs sudo: install dotnet-sdk-11.0 with dnf, then remove `/usr/local/share/dotnet` and
    the two links. (a) You run it. (b) The team runs it with sudo in WSL. (c) Leave it. [(a) or (b):
    `scripts/wsl-test.sh` then uses the distribution's SDK.]

90. **Junction's other row menus from the keyboard** (step 2, r20b2; not perf): step 2 gave Files, Commit, Changes,
    Branches and Tags a focused list, so Shift+F10 and the Menu key reach their row menus. The sidebar, the Remotes,
    Reflog, Submodules, Worktrees and merge-request panels and the blame lines also have row menus, but they are plain
    scroll views or a list with no cursor, so the keys have no row to open. (a) Give them a keyboard model (a focusable
    list with a cursor, as the five views now have), one panel at a time, each its own commit with tests. (b) Leave them
    mouse-only. [(a), the sidebar first: it is always on screen; the panels when they are next touched.]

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

From 2026-11-24 (round 19's survey); earlier entries are in the archive ([to 2026-10-25](17-performance-team-ledger-archive.md#log-2026-10-07-to-2026-10-25),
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
[2026-11-22 to 2026-11-23, round 18](17-performance-team-ledger-archive.md#log-2026-11-22-to-2026-11-23-round-18)).

- 2026-11-24: round 19 survey started in a fresh context (session e91920b9; usage 33 % weekly, the week resets
  2026-11-29 03:00 UTC; the 5-hour window 1 %). Main unmoved since the release (a92f1c4f). Moved to the archive by a
  checked script (`archive_r19.py`; every moved line found there, nothing lost): round 17's 9 Landed rows, round 18's
  build order with its closed-from-Waiting note, two Waiting items the release closed (the Meridian RunnerView flake,
  gated in cee9143c and green in CI; the release merge's shelf arrows, done in 5ea78f1e), questions 73–77 (78 stays),
  and round 17's 116 log lines (2026-11-19, its survey, to question 72b's answer on 2026-11-20). Attached: only the
  1440p (2560×1440 at 100 %, 200 Hz, primary); the 4K is not. Steam is running. The eight experts survey round 18's
  build and main's 8 commits outside plan 17 that the round merged, in their own worktrees on the archive commit, in
  real windows too (desktop lock `Global\HultUI-r19-desktop`).
- 2026-11-24: round 19 survey done (reports 4ad4eba6..2464e2ee, `17-reports/r19-*`, with expert 4's addendum; all eight
  spawned at ~07:55 UTC, all in by ~08:40 UTC; 33 → 40 % weekly, the 5-hour window 1 → 53 %). No expert satisfied. Review
  objections: ea71cc0a (a served list item raised before the worker tells its eager twin gone: a reader loses the focus
  event in 4 of 12 Vesper crossings past 200 entries; expert 7) → step 1; e8b37be9 (a picture body that stalls keeps its
  slot and every page after it; experts 4 and 6; the real server never stalled one, expert 8) → step 2; 783be68f
  (Shift+F10 and Menu open nothing in Junction's lists, not perf) → question 81; 559aeffb (Alt repaints every app's
  root) → step 11 (b). Round 18 helped the real apps (expert 8: Aperture item page from Home −85…−96 %, library first
  open −35…−48 %, a shelf page turn −67 %; Junction first visits −18 %, diff wheel −27 %; Vesper rename GPU −26 %);
  main's 8 commits cost no app anything. Expert 3 found the shared Junction fixture `r14-gl-vulkan\jrepo` with 3,049
  tracked files deleted (checked: `git status` 3,049 D) and Junction keeping that whole diff parsed (640 MB heap):
  forwarded to every running expert; experts 4 and 8 measured it on purpose (+63 % working set at 267k changed lines) →
  step 7. Expert 4's stalled-body finding was forwarded to experts 8 (real server) and 6 (review); expert 1's tree-key
  candidate to expert 6, who took it as owner. Merged into a 13-step build order; questions 79 (keep Back's page,
  question 75 again), 80 (Name raises of unfetched items, question 64's (b)) and 81 (Junction's keyboard row menus)
  asked; 8 Waiting items closed, 3 added. Real windows: 94 guarded launches in 17 holds of `Global\HultUI-r19-desktop`,
  0 foreground takes, 0 driver events, 0 screen reads; only the 1440p attached (100 %, 200 Hz, HDR on). Expert 8 signed
  in to Jellyfin as the named user. For PERFORMANCE.md: on NVIDIA Vulkan a purge's private bytes fall 2–4 s later, and
  GL purges give no DXGI memory back; a time-based Skia purge never frees upload staging (a scratch purge does); a
  download's body read needs its own deadline (`HttpClient.Timeout` covers the send); a disconnect moved off the UI
  thread must still precede a raise on an element with the same runtime id; a list's row drop should not re-lay out the
  view around it; check a shared fixture's `git status` before measuring. Phase → build.
- 2026-11-24: round 19 step 1 landed (15ce0b4b; captures 6618b3d7): the objection to ea71cc0a is answered — a raise on a
  list item served on demand waits on the disconnect thread until the old eager provider with its runtime id is told
  gone, and later raises queue behind it, so a reader never loses the focus event entering a big Vesper folder (4/12 and
  7/12 lost → 0/12 with both client modes, 0 tells on the UI thread, the palette close's disconnects still all on the
  worker); step-ab clean on both runtimes. The agent used a 4th desktop hold (20 s) for the UIA UiTests. For
  PERFORMANCE.md / ACCESSIBILITY-PLAN.md: UI Automation knows an element by its runtime id, so a late
  `UiaDisconnectProvider` also kills a new provider with that id already handed out or raised on — order any deferred
  tell before raises and hand-outs that share its id; raising from the MTA disconnect thread reaches out-of-process
  clients. Testing: PowerShell variable names ignore case; compare timing-dependent reader streams as sets of variants.
  Next: step 2.
- 2026-11-24: the user answered questions 79–81 with the recommendations ("I go with your recommendations for 79-81"):
  79 → (b), keep one Aperture page for Back (step 12); 80 → (b), no Name change for a UIA item no client was given (step
  10); 81 → (a), the framework asks a focused list's current or selected row for its menu (step 13). Round 19 step 2
  landed (3132bead, 02aa5ede; captures 26a06925): the objection to e8b37be9 is answered — a picture download's 30 s
  deadline covers its body, so a stalled transfer frees its slot (8 stalls: 0/4 healthy pictures at 60 s → 4/4 by 40 s),
  and waits whose element left the window go after a frame (the stalled-body leak 41.06 → 2.83 MB heap); healthy runs
  and the real window unchanged; Junction's markdown pictures get a 1-minute deadline. For REACTIVITY.md (written): a
  list of refs kept for a later event drops off-window refs only after a frame, never inside a build, and keeps the
  newest ref per element. For probes: an in-memory stuck stream with no token is collectable, so it under-reports what a
  stalled socket keeps. Next: step 3.
- 2026-11-24: round 19 step 3 landed (acf21785; captures b55db653): a Vesper Tab or a click into the other pane
  recolours the two path trails' active-pane element in place instead of building both trails: Tab −82…−83 % headless
  and −80 % in the real window (82.5 → 16.4 KB a Tab, 61 → 9 elements made), a click −59…−64 %; frames byte-identical;
  step-ab clean. For REACTIVITY.md (written) and the guidelines: when a view-only change moves one colour in a part,
  recolour the live element through a `Ref` rather than build the part, and use `Restyle` where the element has a hover
  style; a test of the hover case hovers before the full-build oracle runs, because the forced rebuild repairs the
  resting look and hides the bug. Next: step 4.
- 2026-11-24: round 19 step 4 landed (d2fa02ee; captures bb3a632a): a Vulkan window that has drawn no frame for 30 s
  purges the GPU textures and upload staging its last frame did not use: Aperture at rest after a walk DXGI local
  −39…−44 % and private −16 %, after 6 item pages local −17.5 %, non-local −47 %, private −13 % (after a second rest
  −35…−53 % and −21…−23 %); Back and Forward re-upload in their one frame (+1–1.4 ms render, no blank frame), frames
  byte-identical, idle wakes unchanged, GL excluded. The agent used 3 app holds plus 7 short holds for the Vulkan
  UiTests and probe tests, past the brief's 3 (0 foreground takes, 0 driver events). Lead for expert 2: the first purge
  keeps what only the frame before the last drew (the page a Back left: 3.1 MB of grid posters, 11.5 MB for an item
  page); it goes at the next rest. For PERFORMANCE.md: a rest measured from Aperture's start crosses its 30 s
  `FirstSeasonLook` frame; after a purge private bytes keep falling in steps for up to ~9 s. Also added to Waiting (from
  the grid comparison session, at the user's request there): grid-tableview-keeps-rows and
  grid-tableview-column-virtualization, for round 20's survey. Next: step 5.
- 2026-11-24: round 19 step 5 landed (ee20ace5, 119028a0; captures 964e6dcf): a VirtualList's row-state change no longer
  re-lays out the view around the list (Junction Files and Commit tree keys: measures 227–242 → 0–1 a key, layouts 59 →
  8 and 32 → 9 in the real window; frames identical), and a selectable label focused from code or by a reader gets the
  clipboard. The orchestrator kept (a) on the scaling bar: its UI-thread minimums were −4 % in one hold and −6 % in the
  other (medians −6…−11 %), under the 5 % time bar in one hold. Lead → Waiting
  layout-list-realize-resets-ancestor-caches (rows made at draw time still reset every ancestor's MeasureCache). The two
  grid leads now cite commit 60b5c233. For PERFORMANCE.md / ACCESSIBILITY-PLAN.md: a reader's refresh schedule rode on
  layout marks — a change that drops a layout mark keeps a BoundingRect notification. Next: step 6.
- 2026-11-24: round 19 step 6 landed (ebdeae54; captures 8c623f48): Junction's Files and Commit trees move the cursor on
  the live list (`CurrentIndex` with `RenderWithState`) instead of building the view: real window a folder key 52.2 →
  7.9 KB (Files, −85 %) and 72.9 → 8.8 (Commit, −88 %), builds 1 → 0; a Down at the list's end 45–60 → 0.3 KB headless;
  frames byte-identical; a reader hears the same events. With step 5, a tree key now makes two rows and lays out 8
  boxes. For PERFORMANCE.md / REACTIVITY.md: a cursor or other state stored in every list item forces a whole-view build
  to move it — keep it in `CurrentIndex` with `RenderWithState`, set it on the live list (check `IsInTree`), and build
  nothing on a key that moves nothing; tests that pin "a key rebuilds the view" can hide keys that moved nothing. Next:
  step 7.
- 2026-11-24: round 19 step 7 landed (7578917c, 3b324619, cf499fa8; captures 22a71b8e): Junction no longer parses and
  keeps every uncommitted change at start: past d9a59972's 262,144-character cap a side keeps the files that fit and
  reads the rest on first show (two rows read ahead). A big deletion's start 256.1 → 20.0 MB allocated and heap 86.7 →
  4.7 MB headless; real window src+tests deleted heap 53.0 → 7.6 MB, working set 172.8 → 110.5 (−36 %); clean
  repositories and the Changes view's open and walk unchanged; step-ab clean. On the way: `git diff` refreshes the index
  under index.lock even with `--no-optional-locks` (git 2.53), so read-only diffs pass `-c diff.autoRefreshIndex=false`
  (cf499fa8); two ChangesPatchTests races fixed before three green runs. The step took ~2 h (three Windows runs of
  Junction.Tests). For PERFORMANCE.md: a preload keeps lists and the first item, not every item's detail; a background
  read-only `git diff` needs `-c diff.autoRefreshIndex=false`. Next: step 8.
- 2026-11-24: round 19 step 8 landed (c994a2e3, 766493c8, b50b212e, d6205749, 5951ea61; captures 534eeb98): a TextArea
  line keeps the widths its rows hold for, so a resize step re-searches only lines whose breaks move: Meridian's archive
  response at 960 −57 % UI KB and −70 % UI-thread cycles a step in the real window, big ja+zh −75 % cycles (bytes +6 %),
  Junction's Files body −36 % cycles; 0 of ~70 M rows differ on Windows and Fedora; the BiDi and plain wrap resize suite
  rows warm before timing (new baselines). The agent fixed its own first-commit regression (a minified open +9…13 %)
  before keeping it. c994a2e3's body names `LruCache.Add` "PutMissing" (534eeb98 corrects it). For PERFORMANCE.md: a
  drag's bytes are first-time cuts and prefix tables at widths new to them — time a second drag and UI-thread cycles
  before crediting bytes; a survey's per-line "same rows" bytes overstate what a skipped search saves; one-time cache
  growth can land in either side's drag, so sum the whole run; a local function that captures a hot loop's locals can
  slow the JIT loop. Next: step 9.
- 2026-11-24: round 19 step 9 landed (43e92a52; captures 8fcc00f5): Vesper's viewer and diff stop their colour walk when
  the view closes or moves on (the walk after a close 31–36 MB → 0), and a big walk gives its memory back once Vesper
  rests 2 s: real window working set at rest after an 8,000-line file −15 %, after three quick flips −19 %, committed
  30.7 → 9.5 MB; one 5 ms pause, no late frame. The desk changed: the 4K (3840×2160 at 150 %, 120 Hz) is attached again
  and primary, with the 1440p beside it. For the guidelines (NATIVE-AOT.md written): a walk whose result nobody will
  take gets a token its view cancels; a 2,198-line file finishes its walk inside 150 ms and so triggers the collection.
  Tooling: CommanderApp.DiffHighlight.cs holds two NUL characters (key separators), so the edit tools refuse it: edit it
  with a script. Next: step 10.
- 2026-11-25: round 19 step 10 landed (6af9bd17; captures 2ee684a1; question 80 (b)): with UIA, a list item no client
  was given raises no rename, so a Vesper navigation between folders of ≤200 entries with a reader-like client is 6.3 →
  1.8 ms a frame (median, −73 %; focus-only −45…−50 %), 12,384 → 834 provider calls on the UI thread; the client hears
  the same focus, selection, bounds and structure events, only the renames of rows it never had are gone (the reader's
  focus target is exempt). For ACCESSIBILITY-PLAN.md (written): on UIA a native object is the "a client has this
  element" signal; tell a client nothing about an element it never got, except the reader's focus. The user (2026-11-25,
  in chat): "Run the HDR test after step 10 but you have to keep the monitor from going to sleep. It's an OLED screen
  with a wash cycle. I don't know when it will wash the pixels but if it does, don't be too surprised." → Waiting
  f16-two-images-hdr-run runs now as step 10b (expert 3, the 4K attached): the display held awake
  (`SetThreadExecutionState` in the driver, the session's keep-awake), no display setting changed (HDR off → stop and
  report), an OLED pixel-refresh mid-run → wait for the 4K, discard and re-run once. Next: step 10b, then step 11.
- 2026-11-25: round 19 step 10b, the user's approved HDR run on the 4K (HDR on, 00:14–00:28 UTC, 2 holds, the display
  held awake, no OLED wash, 0 driver events, 0 foreground takes): two images on the F16 swapchain save 180 MB of DXGI
  local at a maximized size (−21 %) with playback, fades and Reel's drags as good as three (1 of 239 drag frames waited
  over 1 ms), but the probe's f16-mailbox drag test hung at 2 images (killed after 60 s; ~940 ms at 3), so **F16 keeps
  3** and nothing was committed (Examined; Waiting f16-two-images-drag-hang; the old f16-two-images-hdr-run closed). For
  the guidelines: run `ADrag_OverAllocates(f16-mailbox)` before any real-window image-count run on F16 (the probe's
  back-to-back drag found a deadlock the app's timer drags missed); never put a 4K half-float capture inside a stall
  watchdog's window; the probe's `--frame-counter` needs a capture path. Next: step 11.
- 2026-11-25: round 19 step 11 landed in part (1cc5725f; DECISIONS.md 919886b8; captures 70d4edd6): Alt no longer draws
  a frame in a window that shows no mnemonic (2 frames an Alt press → 0 in all five apps). The hero band (a) saves 8–10
  % private and 6–9 % DXGI local on the real Jellyfin at 150 %, but its frames differ by one level in up to 0.064 % of a
  hero's pixels: reverted and asked as question 82 (images on request). The 4K was attached at 150 % throughout; no OLED
  wash; expert 2 signed in to Jellyfin as the named user. For PERFORMANCE.md: cutting a picture that Skia draws from a
  source rectangle changes pixels (sampling coordinates round differently); measure picture sizes on the real server,
  whose originals cap them. Next: step 12.
- 2026-11-25: round 19 step 12 landed (d3a18814; captures b7177e38; question 79 (b)): Aperture keeps the one page Back
  returns to, so Back to Home is 293.6 → 15.0 KB (−95 %) and to a grid 285.7 → 34.4 KB (−88 %) in the real window,
  frames byte-identical, the kept page dropped on sign-out, scale, theme, data changes and another page; +0.27 MB held
  while away, flat over 100 cycles. Found: a step 2 test race on Fedora (a PosterCache test sees a stalled body still
  Pending, not Failed: 1 failure in the first full run, 1 in 3 runs alone) → Waiting postercache-stall-test-race, to fix
  before the full suite. Leads: `_arrivalFocus` holds the last item's page (at the base too); updating a live element's
  kept state after an in-place ring move would remove the first Back's card remakes, but needs framework API. For
  REACTIVITY.md (written): keep a page by moving it under an unattached holder, not by removing it, and put it back
  before its build. Next: step 13.
- 2026-11-25: round 19 step 13 landed (fa6f96e2; captures e0510a76; question 81 (a)): in a focused list, Shift+F10 and
  the Menu key open the current or selected row's menu, anchored under the row, with the reader events of other menus;
  Junction's History commit menu now opens from the keyboard. The brief's premise was wrong for the other views:
  Junction's Files, Commit and Changes views (and the 14 other row-menu lists) hold no focus, so their keys still open
  nothing → question 83. For the guidelines (FOCUS.md written): a list must hold the focus for its row menus to be
  reached from the keyboard, or the app handles the keys itself. The round 19 build order is done (13 steps and step
  10b; step 11 (a) waits for question 82). Next: the pre-suite work (postercache-stall-test-race; main merged if it
  moved; question 82 if answered), then the full suite.
- 2026-11-25: round 19 pre-suite work (one agent): main merged into the branch (c0f88703, no conflicts: a typed date
  field 42c83a20, a time field's seconds e5c16a3c, `IsHitTestVisible` across a patch 1a709404, owned windows / show
  without activation / frame border colour a31a13d1, files on the Windows clipboard 00eb2bbf; each checked against this
  round's steps 4, 5, 11, 12 and 13: no shared state); Core, Headless, SDL3, Skia, Media and Aperture pass on the merged
  tree. postercache-stall-test-race fixed (0e5f71a4: the test waits for all 12 downloads to land through the cache's own
  callback, no clock; Fedora alone 3/20 failed before, 0/20 after; Windows at 2-core affinity 0/20; still fails without
  the body deadline) — closed. Main's CI was red once at a31a13d1 on Junction's
  `CommitPatchTests.AnotherCommitsDetail_LetsTheShownOneGo` (its commit message says it fails the same at 00eb2bbf) and
  green at 1a709404 and 42c83a20: the full suite tells flake from failure. Next: the full suite.
- 2026-11-25: round 19 full suite (one agent) at 5497f65d, main unmoved since 42c83a20: Windows `HultUI.slnx -c Release`
  30 projects, 14,955 passed, 254 skipped, 0 failed (Core 5,312, Headless 1,960, Skia 488, Junction 1,230, Vesper 968,
  Aperture 473, Meridian 680, Reel 53; UiTests 25 passed, 131 skipped without `HULTUI_UITESTS`); Fedora the slnf's 22
  projects and Junction 1,230, Meridian 680, Aperture 473, Reel 53 each in a private D-Bus session, 0 failed (every new
  test of the round ran there but the 10 `[WindowsFact]` `UiaDetachedElementTests`); docfx 0 warnings, 0 errors.
  Junction's `CommitPatchTests.AnotherCommitsDetail_LetsTheShownOneGo` passes in Release (alone 3/3, 2-core 3/3; it
  fails only in Debug, known); main's red CI at a31a13d1 was Aperture's
  `ApertureAppHostTests.AHeroIsAskedForAtTheDevicePixelsItCoversAndAgainWhenTheyOutgrowIt` (a 5 s wait after the held
  backdrop is released, 22 s on the runner; passes here 5/5 at 2-core affinity; likely the picture encoded and decoded
  after the hold on the thread pool, as the sheet flake 535a63e0 fixed): main's test, left for CI to watch. Phase →
  release.
- 2026-11-25: round 19 merged into main 8130a03b and pushed (gated: origin/main 42c83a20 was in the branch and unchanged
  before the push; the tree identical to the tested 5497f65d outside docs/plans; the primary checkout fast-forwarded
  behind the guard). Waiting for CI: runs 45548652936 (CI) and 45548651174 (Push on main).
- 2026-11-25: CI run 45548652936 on 8130a03b: test-linux, docs, meridian-keyring and Push on main green; Windows `test`
  red on round 19's own `KeptPageTests.APageWhoseDataChangedWhileAway_IsBuiltAgain_OrPatched` ("the patched Home draws
  another frame than a full build: 4622 pixels differ in x 657–782, y 841–877"), identical on the re-run: deterministic
  on the windows-2025 runner, not a flake (it passed in the full suite here and on Fedora). A fix agent (expert 6) finds
  what differs there and why on the runner, then fixes it on the branch; the release waits. The fix (one agent, expert
  6): the differing box is the "Marked watched" toast left from the test's first half (2.6 s on the session's virtual
  clock, then a 0.18 s fade); `Rest()` pumps 250 ms of real time, so one more frame a Rest on the runner fades it
  between the two compared frames (reproduced locally with Rest at 265–360 ms: the exact CI message). Step 12 has no
  defect and fonts are not involved. d74c3c78 (test only): the kept page's frame checks wait the toast out, and
  `Pixels()` fails if a toast is in a captured frame; the reverse edit fails; KeptPageTests 8/8 at every Rest from 150
  to 600 ms, at 2-core affinity and a 1 ms timer; Aperture.Tests 473 on Windows, 2-core and Fedora. For the guidelines:
  a frame comparison in a test waits out toasts and other timed overlays, which run on the session's clock while a rest
  pumps by real time.
- 2026-11-25: the fix merged into main 5dffc6c5 and pushed (gated: origin/main 8130a03b unchanged; the tree identical to
  the branch; the primary checkout fast-forwarded behind the guard). Waiting for CI: runs 45559316130 (CI) and
  45559315389 (Push on main).
- 2026-11-25: round 19 RELEASED. Merged into main 8130a03b and pushed (gated); CI run 45548652936 red twice on round
  19's own `KeptPageTests` frame check (a "Marked watched" toast fading between the two compared frames on the slower
  runner), fixed in the test (d74c3c78), merged 5dffc6c5 and pushed; CI run 45559316130 red on attempt 1 on a pre-round
  SaveFrame test race (Waiting saveframe-request-png-race) and green on attempt 2 (test, test-linux, docs,
  meridian-keyring on Ubuntu and macOS); "Push on main" 45559315389 green. Round 19 in sum: 13 build steps and the
  approved HDR run (13 kept, one part measured and asked as question 82, F16 two images declined after a probe hang).
  Real-app results: Aperture Back −88…−95 % (the kept page), GPU memory at rest −17…−44 % on Vulkan, stalled picture
  downloads no longer leak; Vesper a Tab −80 %, a closed viewer's colour walk stopped and its memory given back;
  Junction tree keys −85…−88 %, a big uncommitted change −36 % working set, keyboard row menus in History; Meridian's
  and Junction's TextArea resize −36…−75 % UI-thread time; with a screen reader, Vesper navigation 6.3 → 1.8 ms and no
  lost focus event entering a big folder; Alt draws no frame without a mnemonic. Usage 33 → about 64 % of the week.
  Round → 20, Phase survey; the loop stops here and round 20 starts in a fresh context.
- 2026-11-25: questions 82 and 83 answered. 82 → (b): the user saw the two most-changed frames (round 19 step 11's
  real-window saves, base and change, 1440×900 and filling the 4K, before / after / differing pixels marked, and a 12×
  zoom) and found them the same. The saved patch outlives the scratchpad as branch `claude/q82-hero-band` (ad75ec20,
  local, unverified). 83 → (a). Both head round 20's build order as decided steps 1 and 2.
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
