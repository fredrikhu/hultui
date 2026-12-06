SATISFIED: no

REVIEW: none.
- **Main's Tabs commits are free on the desktop.** 5094e741, 4b51fab0 and bdc17f67 don't reach any app, because no app uses `TabsElement` (`grep Tabs.New` in apps finds 0). 4b51fab0's DragDropEvents change is comments only, and 44962470 adds only a modifier check. The tab strips users actually see are Vesper's pane tabs and Meridian's request tabs (candidates 1 and 2). Junction's view tabs are already parts.
- **680542a1:** view open still builds once (1 → 1). The LINQ `Any` runs only while an overlay is open.
- **34dc7caa:** the row shape covers content, CodeFont, DiffCodeSize, Theme and the blame lines. A time-zone change is not tracked, which was already known.
- **bcf61ca3, 8a9140a8, d1d72d3f, 670a7cfa, 58d2230e:** no action builds more than before. Aperture's real-window walk matches headless.

CANDIDATES:
- id: reactivity-vesper-tab-pane-parts
  what: `SwitchTab`, `InsertTab` and `CloseTab` (CommanderApp.cs, around :3103/:3126/:3139) call `PaneDirty(side)` instead of `MarkDirty()`.
  evidence: `PaneDirty` rebuilds that pane's strip, trail, columns and foot plus the view; parts per action drop 12 → 5. `MarkViewDirty` still syncs the OS title and checks the command line's key (its open prompt names the folder). The rail and title bar read no tab state. Headless JIT, 1240×820:
    - Ctrl+T 241.1 → 129.1 KB (−46 %), made 183 → 82.
    - Ctrl+Tab with 2 tabs 408.5 → 299.1 (−27 %); with 3 tabs 350.0 → 240.6 (−31 %).
    - Ctrl+W 225.1 → 113.2 (−50 %); right pane Ctrl+Tab 227.6 → 112.0 (−51 %).
    - Frames are byte-identical to a full build on both sides.
  real app: NativeAOT, 4K at 150 %:
    - Ctrl+T 234.6 → 121.7 (−48 %); Ctrl+Tab 413.7 → 300.6 a switch (−27 %); Ctrl+W 408.5 → 295.3 (−28 %).
    - Right pane: Ctrl+T 227.3 → 114.0, Ctrl+Tab 225.3 → 112.1, Ctrl+W 222.8 → 109.5 (−50…−51 %).
    - Builds and frames are equal. Tab switching is a common action.
  expected: clears the memory-churn bar, −27…−51 % a tab action.
  cost: small, app only, no API or pixel change. `CloseOtherTabs` and `ToggleTabLock` (rare) have the same shape and can ride along.
- id: reactivity-meridian-tab-open-close-tabdirty
  what: `OpenRequest`'s new-tab path and `CloseActiveTab` (MeridianApp.cs, around :573/:586) call `TabDirty()` instead of `MarkDirty()`.
  evidence: the title bar and rail drop out (parts 4 → 2 a tab). Headless, 1440×900, 12-request collection: open as a new tab 178.2 → 143.2 KB (−20 %, made 138 → 104); close 158.2 → 123.2 (−22 %). Frames same. A switch already uses `TabDirty` (132.9 KB on both sides).
  real app: AOT, 4K: new tab 173.6 → 139.1 (−20 %), close 150.9 → 116.3 (−23 %), first open 263.5 → 228.9 (−13 %).
  expected: memory churn, −20…−23 %.
  cost: small, app only.
- id: reactivity-junction-selection-view-only
  what: list-selection handlers call `RerenderView()` (tracked, the same call the keyboard's Down uses) instead of `MarkDirty()`, which also rebuilds the 10 chrome parts. The handlers:
    - History: `OnCommitRowClick` (plain, Ctrl, Shift) and `ToggleFocusedCommitSelection` (JunctionApp.History.cs around :546–:601).
    - Branches: `OnBranchRowClick` and `StepBranchTree` (Branches.cs :679/:755).
    - Tags: `StepTagTree` and `SelectTagRow` (Tags.cs :373/:439).
  evidence: the chrome (title bar, toolbar, sidebar) reads no selection. Headless JIT, jrepo with 1,000 commits, chrome builds 10 → 0 a key:
    - History row click 151.9 → 54.7 KB (−64 %, made 92 → 6).
    - Ctrl+click 339.3 → 241.3 (−29 %); Shift+click 333.2 → 237.7 (−29 %); Ctrl+Space 283.0 → 185.5 (−34 %).
    - Branches row click 191.2 → 94.0 (−51 %); Branches Right/Left 136.0 → 38.5 (−72 %); Tags Right/Left 131.2 → 33.8 (−74 %).
    - Frame SHA is equal on both sides, and the same as a full build at every check.
    - A collapse click (n=2) read 245 → 260 KB while made fell 199 → 113. That is noise from the detail pane reload.
  real app: AOT, 4K: Ctrl+Space 337.5 → 208.7 a key (−38 %); Branches Right/Left 168.5 → 39.8 (−76 %). Builds and frames are equal. History clicks are frequent; they were measured headless only, since the real-window host has no row-click step.
  expected: memory churn, −29…−76 % a key.
  cost: small, app only. The RefTree folder toggles and `OnActivateItem` have the same shape and are unmeasured.
- id: reactivity-vesper-find-grip-view
  what: `UpdateFindResize` (CommanderApp.Find.cs:235) calls `MarkViewDirty()` instead of `MarkDirty()`. The Find card is built in the view (CommanderApp.cs:926).
  evidence: headless, 12 moves: 266.3 → 83.8 KB a pointer move (−69 %), parts 11 → 0, made 218 → 60, frames same. Same shape as round 20's detail-view drag fix.
  real app: Vesper, dragging the Find card's corner grip. The action is rare, but each pointer move of the drag pays a full build.
  expected: memory churn −69 % a move during the drag.
  cost: small, app only.

REAL WINDOW:
- **Holds and launches:**
  - 3 holds:
    - h1: 0 s held. A script bug (a typed `[string]` param took the array) meant nothing launched.
    - h2: 144.9 s held, after 160.9 s waiting.
    - h3: 43.0 s held, after 0 s waiting.
  - 8 launches and 0 foreground takes.
  - 0 nvlddmkm events; timer 1/0.5/15.625.
  - The idle gate passed for h2 and h3.
- **Desk:** the 4K OLED (3840×2160 at 150 %, 120 Hz, primary) plus the 1440p (2560×1440 at 100 %, 120 Hz). Steam was running. Every window was on the 4K.
- **Aperture "third Back +16 KB" lead: not repeated.**
  - Walk A's third Back to Home: 184.3 KB in the real window, against 183.6 headless.
  - The q85 walk: 185.3 and 184.2 KB.
  - Phase split: app build 176.1–177.0, style 0.1; layout, render, overlay, flush and present 0.
  - Close the lead as noise: 3 instances in one hold, all within 1.7 KB of headless.
- **Real window matches headless.** Vesper, Meridian and Junction reproduce the headless numbers (Junction's Changes keys match to within 0.1 KB on the UI side).

WAITING, RE-RANKED:
- **apps-aperture-kept-pages-two** (question 85): still worth it.
  - Every film → grid → Back → Back pays a full Home build: real window 185.3 / 184.2 KB, 176 made, 4 shelf builds (headless 184.2).
  - A kept Home costs 17.4–40.0 KB, so a second kept page saves about 145–168 KB on that Back (−78…−91 %). On r20-8's real server this was 220–257 → 30–52 KB.
  - It happens once each time a film opened from a library is left by Back twice.
  - What it would hold: one more page (Home's 176 elements; the KeptPage doc estimates about 0.27 MB a page). My retained measure was inconclusive: dropping a kept page freed under 1 KB (−0.4 / +0.6), because the shelf and grid card caches keep the cards until their next build.
  - Small, app only, waiting on the user's answer to question 85.
- **junction-changes-leads:** not re-ranked (outside plan 17 since round 16).
- **junction-summary-overtaken-at-start:** unchanged; AsyncLoader untouched since 488c0b5e.
- **vesper-local-waiting-text:** unchanged (Pane.cs:1194).
- **junction-colours-before-rows-route-a:** new number. A Changes Down onto a file has the same shape: 2 builds and 2 frames a key, 271–324 KB on the UI thread, with colours landing second. Route A would make it one build. Still waiting on question 70; low.
- **junction-files-first-open:** unchanged, once a session; low.
- **reconcile-keyed-match-alloc:** TreeDiffer unchanged; ride with the next TreeDiffer change.
- **part-place-stale-double-build:** Part.cs unchanged; low.
- **aperture-poster-card-cost:** unchanged. With the kept-page swap, cards are made only on full Home builds (176 made); low.
- **grid-tableview-keeps-rows:** no app uses TableView (grep 0); keep waiting.

EXAMINED, NOT WORTH IT:
- **reactivity-junction-changes-down-walk** (expert 7's lead, per the coordinator). The Changes view's Down onto a file, real window, AOT, 4K, jrepo with 10 changed and 3 new files:
  - UI thread 271–324 KB: 2 builds (the move, then the colours landing via `MarkViewDirty`), 196 made, render 172–231, layout 9, app builds 83–90.
  - All threads 0.75–21.5 MB a key.
  - Headless split of the all-thread bytes:
    - The worker's tokenize walk is 0.40–21.4 MB of it: 127–3,238 lines walked to the last shown line, 3.2–6.6 KB a line (`HighlightBytesWalked`).
    - git's reads of the two texts are the rest, about 0.35–0.9 MB.
  - Down onto a folder row (tree mode): 40 KB, 1 build, 32 made, no walk.
  - So expert 7's 2.09 MB a key is the colour walk of the newly shown file on the worker, not the list and not reactivity. It is by design: the ledger already records that a new file is tokenized once.
  - Lever, if any, for the text/syntax expert: bytes per line walked in HultUI.Syntax (TextMateSharp), or route A above for the UI side.
- **Whole-app `MarkDirty` on frequent actions:** none left beyond the candidates.
  - Vesper's typing paths (command line, find pattern) go through the view or parts. Cursor Down is 0 builds (7.9 KB a 4-key burst in the real window).
  - Meridian, Junction and Aperture resize handlers are view-only, or full only at a breakpoint or scale change.
  - Aperture's Connect fields call `MarkDirty` per key, but only during sign-in (rare). `SetSearchTerm` already calls `Rerender`.

NEEDS THE USER:
- **Question 85:** keep one Aperture page (now) or two (Home kept beside the last grid). Two pages make film → grid → Back → Back's Home about 17–40 KB instead of 184 KB, at the cost of one more page held.
- No candidate touches pixels or public API.

FILES (all under `C:\Users\fredr\AppData\Local\Temp\claude\s\321629501168\scratchpad\r21-reactivity\`):
- Probe patch and copies of the deleted probe tests: `probe21.patch`; `tests\Junction-ProbeR21.cs`, `tests\Meridian-ProbeR21.cs`, `tests\Vesper-ProbeR21.cs`.
- Headless outputs:
  - `vs-tab0/1(b).txt`, `md-tab0/1(b).txt`
  - `junction-0/1.txt`, `junction-b-0/1.txt`, `junction-changes.txt`
  - `vesper-find-0/1.txt`
  - `ap-A1.txt`, `ap-B2.txt`
- Hosts:
  - `ap\` (headless Aperture probe).
  - `rw\aot-r21\` (real-window Aperture host).
  - `start\` (start host; the Junction PROBE line now carries comp/st/la/re/fl/pr).
  - `aotp\{Vesper,Meridian,Junction}\`.
- Real-window batch: `rest\hold21.ps1`, `rest\common21.ps1`, `rest\sum21.py`, `rest\runs\h2-*`, `rest\runs\h3-*`, `hold-h1/h2/h3.log`, `locks.log`.
- Fixtures: `fx\` (left, right, shop, and jrepo, which now has 6 extra branches and 13 working-tree changes).

Worktree is clean: `git status` shows nothing, all PROBE edits were reverse-edited, and the patch was reversed with `git apply -R`. `dotnet build-server shutdown` has run, and no host or testhost processes are left.
