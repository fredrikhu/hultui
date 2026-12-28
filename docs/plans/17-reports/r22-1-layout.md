# Round 22 survey, expert 1: layout

Measured on 08dc19a8 (main e0a88fe8 merged in as dfba377b, plus the archive move). Worktree left clean at 08dc19a8:
every probe edit was reverse-edited, the probe files deleted, `git diff` empty, the build server shut down. 1 of 4
holds used, 0 foreground takes. Bytes and counts only, no timings.

S = `C:\Users\fredr\AppData\Local\Temp\claude\s\844325398871\scratchpad\r22-layout`

SATISFIED: no. One candidate is above the bars: the pan step goes from 4–5 KB to 0.11 KB. Approving it needs the user
to accept a pixel change. One regression and behaviour finding comes from 8869e7a7: Tab in Junction's diff.

## REVIEW (main's commits)

- **8869e7a7 (Tab reveals the focus), headless JIT, 40 Tabs:**
  - Aperture home, library and detail: 0.28 KB a Tab with or without the reveal. 0 layouts, 1 reveal and 6.4–8
    ancestor steps a Tab. Home scrolls 0.15 times a Tab at the same bytes.
  - Junction History: 0.33 KB both ways, 7.4 steps, 0 scrolls.
  - Vesper: Tab never reaches MoveFocus, because the app's own SwitchPane takes it (CommanderApp.cs:3566), so 0
    reveals. Tab costs 19.6 KB both ways (lead below).
  - Meridian: no valid number. The focused editor or field takes Tab, so MoveFocus never ran.
  - **Junction Commit view: regression.** See Candidates.
- **Free:**
  - **fa00a83a:** `PointerToLayout` is two O(depth) walks that allocate 0 B. Only presses and drags of the scrollbar,
    slider, calendar, NumericUpDown and pickers read it.
  - **0a49e4df:** 0 wrap floors on Aperture home, on the library with 60 extra films, on detail, and on 8 px resizes.
    Junction's wrapping toolbars are overflow-hidden (Ui.cs:136), so the floor never runs.
  - **cc3c27eb:** runs on a reader request only.
  - **46616978:** SetRoot runs once, with one ConditionalWeakTable.
  - **bc5a4ed0:** 5 null checks a move with no drag; one O(depth) IsShownInWindow a drag move.
  - **1f4c3ea7:** autoscroll only.
  - **11cd2259:** no app uses ComboBoxElement. Aperture's hits are `AccessibleRole.ComboBox`.
  - **91046887, f7165081, 1f8c4855:** SetRoot or overlay close, a null check, and a refactor on the mouse path.
- **Window.cs (+524 lines):** the growth is these commits. The reveal walk runs only after a MoveFocus, and the pointer
  paths are as above. No new layout work per frame.

## CANDIDATES

1. **layout-pan-fixed-content-width** (framework, small: about 20 lines in HorizontalPan.cs `Shift` and `FollowWidth`).
   - **Change:** a panned cell's content keeps its width at cell + MaxOffset, with margin Left = −offset and Right =
     offset − MaxOffset. When MaxOffset changes, the cells move again.
   - **Effect:** a pan step only repaints. It no longer re-lays out the text at a new width.
   - **KB a step, live → fixed (render bytes 4–5 KB → 0):**
     - Real window, Junction commit diff: 4.17–4.85 → 0.11.
     - Real window, Vesper reader: 2.17–4.56 → 0.11–0.12.
     - Headless, keys: Vesper reader 5.52 → 0.19, Vesper compare 8.89 → 0.30, Junction commit 5.00 → 0.19, Junction
       split 10.33 → 0.19.
     - Headless, wheel notch: 5.44, 9.59, 4.92 and 24.00 → 0.11.
   - **Unchanged:** layout and measure counts. Junction commit computes 99 layouts and skips 93 a step, with 218
     measures (112 cache hits) and 135 leaf misses. Vesper reader computes 114 and skips 31.5, with 85.5 measures. Made
     stays 0.
   - **Correctness:** no Transform is used, so readers' rectangles, ScreenBorderBox and hit tests stay right. That
     avoids round 21's paint-shift problem.
   - **Pixels:** the same at every checkpoint in the Vesper reader (5) and the Junction unified diff (6). They differ
     only at offset 124 in the Junction split view (989 and 1,540 px) and in Vesper compare (72 px).
   - **Why they differ:** today the code label's 10 px right padding lands at the cell's right edge, so long lines stop
     10 px short and leave a blank strip. At fixed width the text runs to the cell's edge. This also explains round
     21's paint-shift difference.
   - Needs the user (below).
2. **junction-diff-labels-tab-trap** (behaviour; regression from 8869e7a7).
   - **Cause:** the diff's code labels are `.Selectable()`, so each one is a Tab stop: JunctionApp.Diff.cs:1688
     (unified), :1753 (split) and :58 (path label).
   - **Today:** Tab scrolls one row a Tab through the whole diff and never leaves it until the file ends. The trace has
     one stop type, rows 22 px apart.
   - **Before the reveal:** Tab left the list after the realized rows.
   - **Cost, without → with the reveal:** headless 0.33 → 11.6 KB a Tab (6 elements made, 1 scroll). Real window 0.25 →
     5.76 KB a Tab (2.7 elements made and 2.7 layouts, 1 reveal, 12 ancestor steps and 0.5 scrolls a Tab).
   - **Fix options:** (a) app: TabIndex = −1 on those labels (a click still focuses them, so selection keeps working);
     (b) framework: a selection group counts as one Tab stop.
   - Vesper's Viewer.cs:705 and Diff.cs:977 have the same labels, but Vesper takes Tab itself. Needs the user.

## REAL WINDOW (hold layout-h1)

- **Setup:** AOT probe hosts, default frame, HULTUI_A11Y=0. Window 1440×900 on the 3840×2160 display at 150 %, 120 Hz
  (primary). The second display 2560×1440 at 100 %, 120 Hz.
- **Hold:** the gate passed after 10 s, 233 s waited for the lock, held 67.5 s.
- **Launches:** 4, each ok with exit 0: Junction today, Junction probe (fixed width and no reveal), Vesper probe,
  Vesper today.
- **Health:** 0 foreground takes, no frame over 1 s, no device-lost, no TDR.
- **Fixtures:** for Junction, a git fixture with two commits of Window.cs, every 12th line changed. For Vesper, a copy
  of Window.cs opened in the reader.
- **Junction:** pan numbers in Candidate 1, Tab numbers in Candidate 2. Opening the Commit view costs 839–845 KB and
  makes 308 elements, the same in both runs.
- **Vesper:**
  - Pan numbers in Candidate 1. Half of the Right*32 steps hit the clamp, so they show 57 layouts.
  - Tab (pane switch): 20.38 KB a Tab, 11 elements made, 16.7 layouts and 10.7 measures, the same in both runs.
  - Esc out of the reader: 202–224 KB, 180 elements made.

## WAITING, RE-RANKED

1. **junction-wrap-off-line-numbers** (with expert 8; approved, build in round 22).
   - **Where the change goes (JunctionApp.Diff.cs):**
     - `NumLabel` (:1780–1786) drops its unwrapped branch and always uses `Padding(WrappedNumberTop(), 8, 0,
       0).AlignSelf(FlexStart).TextAlign(Right)`.
     - The callers at :1674–1675 and :1750 pass `WrappedNumberTop()` whatever `_diffWrap` is.
     - The unified sign (:1679–1681) becomes FlexStart with a top margin of CodePadY in both modes. Keep the unwrapped
       sign's shrink with the panned cell.
     - The staging checkbox (:1660, `JustifyContent.Center`) moves to FlexStart, with a top offset that centres its 12
       px icon on the first line. Measure that offset once per code face, as `WrappedNumberTop` does, and reset it in
       `InvalidateCodeMetrics`.
   - **Cost:** 0 extra elements and 0 extra measures a row. The labels have a fixed width, and the alignment only moves
     where the text sits inside them. Wrapped rows already do this: 69d4606e measured 223.7 → 223.7 KB and 70 → 70
     elements unified, and 234.5 → 234.5 KB split.
   - **Pixels:** expected as a one-line wrapped row's moved in 69d4606e: right within their column and up about 6.2
     px, with the sign up about 2 px. Before/after frames go to the user.
   - **Tests:** tests/Junction.Tests/DiffRowCellTests.cs. Add unwrapped cases.
2. **controls-menu-max-height-scroll** (raise its rank). Unchanged: 2ed515d4 only added tap handling, and there is
   still no MaxHeight. Dropdown's list is a `ContextMenuElement` too (DropdownElement.cs:252). Junction's Create merge
   request "target" Dropdown lists branches, so a repo with many branches runs off screen. ComboBox's `MaxVisibleRows`
   = 10 over a VirtualList (ComboListElement) is a model for the fix.
3. **dropdown-follow-control-on-resize** (raise its rank; now small). `ShowAnchoredOverlay` exists (385ec461,
   7e7c67cc), and ComboBox re-places its list every frame through it (ComboBoxElement.cs:613–628). The fix is to switch
   DropdownElement.cs:264 and DatePickerElement.cs:241 from `ShowOverlay(x, y)` to it, with a similar Place. The cost
   is one Place call a frame while the list is open. A behaviour change.
4. **vesper-brief-filter-clear-reveal**: unchanged. CommanderApp.Views.cs got only 9f0d2d1e (`_app.Post`). Small, not
   perf.
5. **grid-tableview-column-virtualization**: unchanged and still record-only. No app uses TableView; Junction's
   `MdTableView` is a markdown method.
6. **layout-list-realize-resets-ancestor-caches**: propose closing it. VirtualListElement got only 7fd2735f (a11y),
   which does not touch SyncVisibleItems or RealizeRow. Round 20 already found it below the bars.

## EXAMINED, NOT WORTH IT

- **Skipping the pan thumb's layout:** removes about 3 layouts and 4 measures a step, at 0 B, and the thumb then draws
  wrong.
- **The pan step's 99–114 layouts and 85–218 measures:** they allocate 0 B and are mostly cache hits.
- **The Tab reveal outside the diff** (Aperture, Junction History): 0.28–0.33 KB a Tab, the same as without it.
- **0a49e4df and fa00a83a,** and the other commits listed under REVIEW.

## NEEDS THE USER

1. **Fixed-width pan:** long lines in Junction's split diff and Vesper's compare would run to the cell's edge, instead
   of stopping 10 px short. Compare `S\crop-fixed.png` with `S\crop-live.png`, and `S\split-fixed-124.png` with
   `S\split-live-124.png`.
2. **Tab order in Junction's diff:** (a) the app takes the code labels out of Tab order, or (b) the framework makes a
   selection group one Tab stop.
3. **Dropdown and DatePicker lists follow their control** during a resize (behaviour change).

## LEADS FOR OTHERS

- **Expert 6:** Vesper's Tab pane switch costs 20.4 KB a Tab, with 11 elements made and 16.7 layouts
  (CommanderApp.cs:3566–3569 → MarkViewDirty).
- **Expert 2:** at fixed width every row draws its whole line, which is the far-right case today. Check the draw cost.
- **Expert 7:** the fixed-width pan keeps readers' rectangles right because it uses no Transform.

## FILES

- Headless results: `S\probe-1.txt`, `S\pix-1.txt`, `S\tab-trace-1.txt`
- Real window: `S\rw\sum-h1.txt`, `S\rw\holds.log`, `S\rw\layout-h1-*.frames.csv` and `.out`, `S\rw\hold1.ps1`,
  `S\rw\sum22.ps1`
- Saved probe for a build: `S\probe-final.diff` (all probe edits) and `S\probe-src\` (ProbeR22.cs and the 4 probe test
  files)
- Undo script: `S\undo-probe.ps1`
- Hosts: `S\host\` and `S\aot\{Junction,Vesper}\`
- Fixtures: `S\fx\`
