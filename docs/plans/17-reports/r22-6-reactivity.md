# Round 22 survey, expert 6: reactivity and reconcile

Measured on 08dc19a8 (main e0a88fe8 merged in as dfba377b, plus the archive move).

SATISFIED: yes (as the expert returned it; the orchestrator counts it as no: the report has a review objection and
candidates above the bars)

## REVIEW

- **Objection, 3c7fe85d (Meridian folder defaults).** Each character typed in a request's URL or body runs
  `UrlCountsOf` → `ChainOf`, which now walks the folder inheritance twice (`InheritedHeaders` and `EffectiveAuth`) up
  to the collection root. For a request 3 folders deep that is 8 `ReadFolderDoc` calls a character, each one a `new
  FileInfo` stat, even when no `_folder.req` exists anywhere. Headless, with 6 requests in shop/orders/eu, a 40-field
  body, 31 characters and 0 builds a character:
  - URL: 4.90 KB a character before the commit, 11.92 after (+143 %).
  - Body: 9.67 KB before, 16.70 after (+73 %).
  - With no folder files: 10.65 and 15.42 KB, still 8 stats a character.
  - Real window: 17.6 KB (URL) and 19.7 KB (body) a character. See candidate 1.
- **Checked and free on the desktop:**
  - **46616978:** `SetRoot` is called once per app at start (all five apps' Program.cs, Aperture Android, the DevTools
    Inspector). It adds one ConditionalWeakTable per window and three marks on a new tree. Nothing per frame.
  - **11cd2259:** no app uses ComboBoxElement. TextInput gains a virtual `TrailingReserve` (returns 0) and a struct
    `TextBox`, with no allocation.
  - **Touch commits 1f8c4855, 96896425, 2ed515d4, ef24602a:** a mouse-click probe on base c66b655b and on 08dc19a8
    gave the same bytes and frames a click on every control. TextInput 0.439 KB, TextArea 0.494, Button 0.365,
    NumericUpDown 0.365, Slider 0.372, a plain box 0.302. 1 frame a click on the focusable ones, 0 on the slider and the
    box.
  - **eea0d076 and 9f0d2d1e:** `_app.Post` uses the same queue as InvokeOnMainThread.
  - **41ccc3fa:** a keyring read waits up to 200 ms inline. A late answer posts once and calls `MarkDirty` once.
  - **Round 21's commits:** no objection. Junction's Changes Down has the same shape as in round 21.

## CANDIDATES

- id: reactivity-meridian-inherit-walk-per-char
  what: cache a tab's inherited headers and auth (the `ChainOf` result). Clear the cache when a `_folder.req` is
  written, on a workspace rescan, or on an edit in an open folder tab. Typing then never walks the folders.
  evidence: headless numbers as in REVIEW. Folder reads go from 8 a character to 0 (the probe used a switch that
  restored the old `Chain.Analyze` path).
  real app: Meridian. Real window: URL 17.6 KB a character (30 characters, 1 frame each); body 19.7 KB a character (0
  builds).
  expected: URL −59 %, body −42 % headless; about −40 % and −36 % in the real window if the walk costs the same there.
  Scaling: removes O(folder depth) file stats a keystroke.
  cost: small. App only. No pixel change.
- id: reactivity-aperture-downloads-page-keeps-cards
  what: the Downloads page makes every finished item's `StillCard` again on each progress tick (`BuildDownloadsView`,
  no KeptElements). Keep the finished cards by id and state.
  evidence: fake library, 60 films already downloaded plus a season of 10 downloading (70 records). The page costs
  851–852 KB and 618 elements made a build, 6 builds in a 3-tick phase of 3 s. Each finished card is about 9.5
  elements and 5–13 KB. With no finished items the page costs 82 KB a build.
  real app: Aperture, headless only (no server and no real download, as the brief requires).
  expected: about 95 KB a build (−89 % at 60 finished). Scaling: O(finished) → O(1) a tick.
  cost: small–medium. App only.
- id: reactivity-vesper-tab-live (expert 1's lead)
  what: Tab (CommanderApp.cs:3566–3569, `MarkViewDirty`) builds the whole view to change which pane is active.
  Instead, change it on the live elements, beside MoveCursorLive:
  - set both panes' `BorderColor` with MarkStyleDirty;
  - set both lists' `SelectedIndex`;
  - recolour the trails with LightTrail (already live);
  - run the foot and command-line key compares with no window build;
  - refuse when an overlay, the preview, Glow, a drop target or an F3 partner is involved.
  evidence: headless, 300 files a pane, 10 Tabs, prototype then reverted:
  - cursors on "..": 16.09 → 1.41 KB a Tab (−91 %), builds 1 → 0, made 9 → 0, 1 frame. After the Tab, and after a Down
    that follows it, the window matched a forced full build (CursorNoBuildTests.Sig, focus included).
  - cursors on files: an F3 partner ring moves, so 2 rows are made again. 27.65 KB, 19 made (10 of them stay: the two
    partner rows). The prototype refuses this case.
  Expert 1's real window (20.4 KB, 11 made) looks like the no-partner case.
  real app: Vesper. A click into the other pane takes the same path (`On<FocusEvent>` → Post(MarkViewDirty)) and could
  use it too.
  expected: −91 % a Tab with no partner. With a partner, a second step: the row template reads the partner from
  PaneRowState instead of a captured value, and the two rows are invalidated live (unmeasured; about 10 made stay).
  cost: small (one method and CursorNoBuildTests-style tests).
- id: reactivity-junction-changes-view-only
  what: `ToggleFocusedChangeSelection` (Ctrl+Space) and `RunStaging` call `MarkDirty`, which rebuilds the 10 chrome
  parts. The post-stage `RefreshAll` does the same. Make all three view-only.
  evidence: headless, 11 changes, 1400×900, prototype then reverted:
  - Ctrl+Space: 149.7 → 35.2 KB a key (−76 %), chrome builds 10 → 0, made 123 → 26.
  - stage then unstage: 573.3 → 453.7 KB on the UI thread (−21 %), 3,066.7 → 2,911.4 KB on all threads, chrome builds
    20 → 0, made 401 → 215, frames 3.0 → 2.3.
  - The window matched a forced full build after each.
  real app: Junction. Real window: Ctrl+Space 176.4 KB, 1 build and 1 frame a key. One stage click: 546.8 KB on the UI
  thread, 3,091.6 KB on all threads, 4 builds, 6 frames.
  expected: as above.
  cost: small. Check one thing: the chrome parts (the Changes badge) read the summary loader themselves, so a stage
  that changes a value the chrome shows must rebuild that part through the loader.
- id: reactivity-aperture-download-tick-snapshot
  what: each tick runs `DownloadsChangedOnUi`, which calls `Catalog.Snapshot()` (clones every record) and builds
  `ShownStates` (a string.Join over all records), on every page. Compare a catalog change counter first.
  evidence: 70 records, 21.44 KB a tick (Snapshot 13.80 KB, ShownStates 7.78 KB). Ticks are capped at 4 a second by
  `DownloadQueue.Tell`, and they also run on Home and the grids.
  real app: Aperture, headless.
  expected: about 0 KB a tick when nothing moved. Scaling: O(records) → O(1).
  cost: small (Aperture.Core DownloadCatalog plus ApertureApp.Downloads).
- id: reactivity-aperture-detail-download-tick-build
  what: a season page rebuilds on each tick (`RerenderView`, at most once a second) although the label stays
  "Downloading · 0 of 4". Rebuild only when the season's done and going counts change, or for a film when its state or
  percent changes. A film's button could be a part.
  evidence: 4 episodes × 6 MB: 6 and 4 builds in two 4 s phases, 80.5–83.7 KB and 73 made a build. Film: 5 builds, 54
  KB and 50 made each, and its label moves every build.
  expected: a season builds once per finished episode instead of about once a second; a film costs a few KB a tick
  (unmeasured).
  cost: small. Only the label was compared, not the episode rows: confirm the rows show nothing that changes per tick.

## REAL WINDOW

- **Setup:** shared AOT exes at 08dc19a8, HULTUI_A11Y=0. Windows on DISPLAY2, 3840×2160 at 150 %, 120 Hz (DISPLAY1 is
  2560×1440 at 100 %, 120 Hz). Timer 1 ms. 2 holds, 4 launches, 0 foreground takes, no-activate set on every launch,
  each closed by the script's `close`.
- **Junction Changes, my clone fixture:**
  - Down ×4: 168.6 KB, 1.25 builds and 1.25 frames a key (headless 160.7 KB).
  - Ctrl+Space ×4: 176.4 KB, 1 build, 1 frame a key.
  - One stage click: 546.8 KB on the UI thread, 3,091.6 KB on all threads, 4 builds, 6 frames.
- **Meridian typing:** URL 17.6 KB and body 19.7 KB a character, 1 frame a character.
- **Meridian breakpoint:** narrowing the window by 10 timer steps of −300 px (crossing ForceBottomWindowWidth) cost
  223.5 KB with 1 build and 5 part builds; widening back cost 199.2 KB with 1 build and 5 part builds. The focus went
  from body-editor to none. Three characters typed afterwards drew 0 frames and allocated 1.1 KB: the keys were lost.
- **Not run in a real window:** Aperture (no server allowed) and Vesper (expert 1 has the real-window number).

## WAITING, RE-RANKED

- **reactivity-meridian-breakpoint-focus:** still happens at 08dc19a8 in a real window, and typed keys are lost
  (numbers above). Build it next as an app bug fix, with Suite scenario (j) as its test.
- **aperture-root-marks-unhandled-keys:** still so, headless, with a Films card focused. Q, J and F2, 10 presses each:
  10 frames, 0 builds, 0.19–0.55 KB a key. Low.
- **junction-colours-before-rows-route-a:** on a fixture with 2-line diffs, Changes Down needs the second build on 1
  key in 4 (1.25 builds; 168.6 KB in the real window). Round 21's 2 builds a key came from larger diffs. Unchanged;
  measure on large diffs first.
- **junction-summary-overtaken-at-start:** AsyncLoader.cs has no commits in 54474d40..08dc19a8. Unchanged lead.
- **reconcile-keyed-match-alloc:** TreeDiffer.cs untouched. Ride with the next TreeDiffer change.
- **part-place-stale-double-build:** Part.cs untouched. Low; fix when Part is next touched.
- **grid-tableview-keeps-rows:** TableView.Render.cs:79 still uses the one-argument `.RenderWith(Row)`. No app uses
  TableView (Junction's MdTableView is its own markdown table). Record only.
- **junction-files-first-open:** JunctionApp.Files.cs changed only in a Linux "Show in file manager" commit (7f9e31b4).
  Once a session; low.
- **vesper-local-waiting-text:** unchanged, now at CommanderApp.Pane.cs:1210. Still the user's call; not perf.
- **junction-changes-leads:** unchanged. Outside plan 17, not re-ranked.
- **junction-row-menu-panels-keyboard:** cheapest first is **Reflog**: 141 lines, one ScrollView of ReflogRow, only a
  row click (create branch) and a menu, read-only. Then Remotes (193 lines, a trash button per row), Submodules (255),
  Worktrees (386). Blame is already a VirtualList (JunctionApp.Blame.cs:111), so its cursor could use the list's
  selection, which is also cheap. Merge requests last (1,121 lines).

## EXAMINED, NOT WORTH IT

- **Junction's other `MarkDirty` handlers:** search Escape, ClearBranchCompare, SetRefTreeView, ToggleInclude, diff
  split/wrap/fullscreen, ToggleCommitMessage, ToggleSidebar, the content-search toggles, ClearFilesQuery. Each is one
  user toggle that rebuilds the chrome once (about 115 KB, the Ctrl+Space difference). Not frequent.
- **Aperture "Downloaded" toast:** a full `MarkDirty` (about 9 part builds) once per finished episode.
- **Aperture cards marked downloaded:** Home card state and the grid rows' `_downloadedChanges` remake rows once per
  finished episode, and keep the cards. Home and Films do 0 builds a tick (0.60–1.63 KB a tick).
- **Meridian `SetAuth`:** `MarkDirty` on each keystroke in the auth fields. Editing inherited auth also writes
  `_folder.req` and rescans on each keystroke. These fields are rarely edited.

## NEEDS THE USER

None new. vesper-local-waiting-text stays theirs.

## FILES

All under `C:\Users\fredr\AppData\Local\Temp\claude\s\844325398871\scratchpad\r22-reactivity\`:

- **Probe code:** `tests\Aperture-ProbeR22Downloads.cs`, `tests\Junction-ProbeR22.cs`, `tests\Vesper-ProbeR22Tab.cs`,
  `tests\MousePathProbeR22.cs`, `Meridian-ProbeR22.cs`.
- **Outputs:** `ap-dl-1.txt`, `ap-dl-big.txt`, `ap-dl-film.txt`, `ap-dl-pre60.txt`, `ap-dl-pre60b.txt`, `ap-keys.txt`,
  `j-base-1.txt`, `j-after-1.txt`, `m-folders.txt`, `m-folders-noinherit.txt`, `m-nofolders.txt`, `mouse-base.txt`,
  `mouse-base2.txt`, `mouse-head.txt`, `v-tab-p1-l0.txt`, `v-tab-p1-l1.txt`, `v-tab-p0-l0.txt`, `v-tab-p0-l1.txt`.
- **Real-window logs:** `rw\holds.log`, `rw\launches.log`, and `rw\reactivity-h1-*` / `rw\reactivity-h2-*` (`.out`,
  `.frames.csv`, `.samples.txt`, `.dump.txt`).
- **Fixtures:** `fx\jrepo` (index reset) and `fx\shop`.
- **Base tree:** `base\` (c66b655b, for the mouse probe).
- **Worktree:** clean (no diff, no untracked files). Build servers shut down.
