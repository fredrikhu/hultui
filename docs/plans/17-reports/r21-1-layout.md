SATISFIED: no
REVIEW: none. I checked round 20's build (`00194020..965a2240^2`) and main's four commits. All are free on the desktop in my area.
- **Round 20:** only 51c6accf touched Core layout or elements (TextArea, the text area's commit).
- **680542a1 (Junction lists hold the focus):** focused and unfocused lists cost the same in History, Files, Changes, Branches, Tags and Blame (headless), so no focus or hover visual is laid out again.
  - Wheel notch, pointer resting: History 6.8–7.2 KB (7.4 made, 2 hit tests), Changes 10.7–10.9, Tags 13.8–15.1, Blame 13.9–15.2 (14 made).
  - Resize 4 px: History, Branches and Tags 2.30 KB (235–240 layouts), Files 3.92, Changes 3.24, Blame 2.30 (229 layouts, 344 measures; the first pass was 6.24, a one-time cost).
  - In Blame view the Files tree holds the focus, not the blame list.
- **34dc7caa (Blame keeps its rows):** no objection. The real-window numbers are under REAL WINDOW.
- **Tabs (5094e741, 4b51fab0, bdc17f67):** no app uses TabsElement (`grep apps` finds 0; Vesper has its own pane tabs), so the desktop pays nothing. Per-tab costs are under EXAMINED. 4b51fab0's DragDropEvents.cs change is comments only.
- **44962470:** adds only a modifier check. Ctrl, Alt or Super+Tab no longer runs MoveFocus, which is less work.
- **Waiting-item code:** no commit since 488c0b5e touched DropdownElement, DatePickerElement, ContextMenuElement, TableView, HorizontalPan, VirtualListElement, Layout or HitTester.

CANDIDATES:
- id: layout-vesper-pan-follows-resize
  what: When the unwrapped Vesper reader or compare view is resized, give its HorizontalPan the new viewport width, as Junction's LeadDiffWidth/FollowDiffWidth do. Today only a build calls UpdateViewerPan.
  evidence:
  - `OnWindowResized` (apps/VesperCommander/CommanderApp.cs:3526) builds nothing while the unwrapped viewer is open. The wrapped branch returns at :3547–3552; the rest only bumps trails or fits grids.
  - `UpdateViewerPan` (CommanderApp.Viewer.cs:445) runs only from the build (:556). This is the same before and after 8a9140a8.
  - **Reader at the far right, widened 1440 → 1700:** the pan keeps viewport 1204, max 316, offset 316, so the line stays shifted with empty space on the right. A build gives 1664, 0, 0.
  - **Compare:** a build moves the viewport 577 → 807 and the offset 943 → 713. Narrowing back leaves the pan short of the line end (max 713 against 943) until the next build.
  real app: Vesper F3/Shift+F3 reader or compare with wrap off (the default) and a long line, then a window resize. Today any pan step builds and hides the error. Under layout-pan-moves-live-cells a pan step no longer builds, so the stale width would last until some other build.
  expected: no performance bar on its own. It is a correctness fix and a prerequisite for layout-pan-moves-live-cells.
  cost: small (one call, or a lead like Junction's, in OnWindowResized). It changes visible behaviour (the pan clamps on resize), see NEEDS THE USER. No public API.

REAL WINDOW:
- **Desk:** windows on \\.\DISPLAY2, 3840×2160 at 150 %, 120 Hz, primary, HDR on. DISPLAY1 (2560×1440 at 100 %, 120 Hz) at the left. GL on the RTX 4080, swap interval 0. Timer 1/0.5/15.625 ms. Steam was running.
- **Holds:** 1 hold (r21L1): waited 303.9 s, held 101.1 s, 2 launches (Junction and Vesper NativeAOT, both exit 0), 0 foreground takes, 0 nvlddmkm events. No screen capture, no fullscreen or HDR switch. The idle gate failed (testhost from another expert's suite), so I report counts and bytes only. Every mode ran twice in alternating order inside the launch; one hold was enough.
- **Pan, KB a step (base → live cells → paint-time shift):**
  - Junction commit diff, sideways wheel: 251.9–253.0 (240 made, 358 layouts, 396 measures) → 8.07–8.19 (0 made, 202 layouts, 334 measures) → 3.25 (20 layouts, 238 measures).
  - Vesper reader, Right/Left keys: 289.8–311.7 (293 made) → 6.11 (199 layouts) → 0.11 (13 layouts).
  - Vesper reader, sideways wheel: 295.7–296.8 → 8.42 (the first live pass was 22.7, a one-time cost) → 3.29 (4.99 on the first pass).
  - Round 20's real-window numbers hold exactly (252–253 → 8.0–8.1; 290–312 → 6.1; 296 → 8.4).
- **Wheel route, outside my area:** a sideways wheel notch keeps about 3.2 KB that a key step with the same paint work does not (paint: wheel 3.25–3.29 against keys 0.11). Each notch runs 1 hit test of about 31 visits; headless wheel steps skip that route (0.11). This is a lead for the input area.
- **Vertical wheel notches, pointer resting on the list:** History 15.8 KB (7.3 made, 2 hit tests), Blame 29.8 (14.2 made), Junction commit diff 17.7 (9.4 made). Headless gave 6.8–7.2 and 13.9–15.2. Round 20 measured the commit diff at 23.0 with the pointer arriving rather than resting.
- **Framed drag resize** (WM_ENTERSIZEMOVE/EXITSIZEMOVE, 30 timer steps of 4 physical px):
  - History: narrowing 12.2 KB a step, widening 13.2 (about 232 layouts, 130 measures, 32 text measures a step).
  - Blame: the first narrowing costs 40.9 KB a step (222 layouts, 340 measures, 83 text measures a step, with one gen-2 collection). Widening back over the same widths costs 7.5.
  - So Blame pays once per new width. Headless showed this only as 6.24 → 2.30. I cannot tie it to 34dc7caa without a before/after. It is a lead for the text area (text measured at new widths).
  - Focus and hover visuals add nothing (see REVIEW).

WAITING, RE-RANKED:
- **layout-pan-moves-live-cells (question 84, user-gated): still worth it, and the numbers hold on today's code.**
  - Headless JIT, KB a step, base → live:
    - Reader: keys 283 → 5.5, wheel 292 → 5.4.
    - Compare: keys 476 → 9.7, wheel 488 → 8.9.
    - Junction commit: keys 242 → 4.9, wheel 218 → 4.3.
    - Junction split: keys 342 → 23.5, wheel 356 → 24.5 (round 20 measured 9.4; probably text measured for the first time at new widths in a fresh session).
  - Made per step falls from 210–506 to 0, and layouts drop about 40 %. Real window: see above (31–51× fewer bytes). It clears the churn bar many times over.
  - **Find bar:** its reveal never calls PanTo; it is vertical only (CommanderApp.ViewerFind.cs:30, CommanderApp.Diff.cs:549, JunctionApp.Diff.cs:1530/1537 use ScrollRangeIntoView). With the find bar open, a sideways step costs: reader 182 → 3.5, compare 532 → 9.4, commit 239 → 4.1, split 258 → 6.6. Find steps under live and paint were pixel-equal to a rebuild.
  - **Pixels:** I compared each mode's frame hash against a rebuild in the same session at 9 checkpoints: 3 steps, scroll, far right, widened, narrowed, and four find-bar steps. Live equals base everywhere once the clamp follows.
    - Without the clamp follow, widening at the far right differs in Junction (commit 50,013 px, split 8,930 px).
    - A build therefore needs the ViewportWidth and ContentWidth setters to re-apply a clamped offset to the live cells, and needs layout-vesper-pan-follows-resize.
  - **A Sticky-like paint-time shift: yes, it drops the remaining layouts.** Prototype: lay the content out once, then set `Transform = Translate(-offset, 0)`; the setter only marks paint dirty.
    - Headless: Vesper 193–330 layouts a step → 12.6–14, at 0.11–0.30 KB. Junction 196 → 19.4 layouts.
    - Junction's remaining 19–20 layouts and 208–253 measures a step all come from the scrollbar thumb's `FollowOnScrollbar` MarkLayoutDirty. With it skipped: 0 layouts, 0 measures, 0.11 KB.
    - Real window: keys 6.11 → 0.11 KB, which meets the 0.1 KB a frame target.
    - It is not ready. Pixels differ from a rebuild in the split view's right half (784 px, box 962,224–1439,866, max delta 176) at the first two checkpoints, and in compare at the first. A11y bounds and ScreenBorderBox ignore Transform, so screen-reader rectangles and popover anchors would be off by the offset; hit testing honours it. Cost medium to large.
    - Recommendation: build live cells first, and treat the paint shift as a follow-up once the split gap is explained.
- **controls-menu-max-height-scroll: rank it higher** (behaviour). Main's new TabsElement "All tabs" ▾ list (`ShowTabList`, TabsElement.cs:220) opens a menu with no maximum height. In a 1000×300 window it measures 160×359 for 12 tabs, 160×1,765 for 60 and 160×7,038 for 240, far taller than the window. It is now the second caller.
- **grid-tableview-keeps-rows (with expert 6): still worth it once an app uses TableView.** The code is unchanged, so round 20's numbers stand: an owner rebuild costs 775 KB / 3.1 MB / 12.4 MB at 12/50/200 columns. Build it before column virtualization.
- **grid-tableview-column-virtualization:** unchanged. Not worth it until an app ships a table over about 25 columns (round 20: a 50-column notch is 169 KB, a 200-column one 623 KB).
- **layout-list-realize-resets-ancestor-caches:** still below the bars, code unchanged (at most 1.2 KB, once per scroll followed by a resize).
- **dropdown-follow-control-on-resize:** unchanged. A behaviour item; keep its rank.
- **vesper-brief-filter-clear-reveal:** unchanged. 8a9140a8 touched CommanderApp.Views.cs only for fit changes. A behaviour item.

EXAMINED, NOT WORTH IT:
- **TabsElement per-tab cost** (headless, scrolling strip, headers at 91.9 px, 12 / 60 / 240 tabs):
  - Pointer move: 0.28–0.33 KB, 0 layouts, 18.5 / 66.5 / 246.5 hit-test visits (about 1 per tab).
  - Resize 8 px: 2.30 / 2.30 / 4.62 KB, 10 layouts, 57 / 240 / 926 measures (all cache hits, about 3.9 per tab).
  - Wheel: 0 layouts, 2 hit tests (129–484 visits). Drag move: 0.20 KB, 0 layouts (I did not confirm the drag had started). Elements rendered a frame: 54 / 101 / 279.
  - The hit test is linear in tabs, but it is the generic child scan, small, and no app uses tabs.
- **Leaf misses in the paint prototype:** 84–96 a step of the diff VirtualList, at 96 distinct constraints a layout pass (via MeasureFlexItems and RemeasureFlexedCrossSizes). They allocate 0 B, and the relayout boundary that would remove them was declined in round 5.
- **44962470's focus walk:** it removes walks rather than adding them.

NEEDS THE USER:
- **layout-pan-moves-live-cells (question 84):** may HorizontalPan (public) stop calling onChanged on each pan step and move its live cells in place (with the clamp follow), or should this take a public opt-in? Numbers are above; pixels match a rebuild. The paint-time shift is a later, separate decision (pixel gap in split/compare, a11y bounds).
- **layout-vesper-pan-follows-resize:** may Vesper's unwrapped reader and compare clamp the pan to the new width on resize? A user would see the line snap back into view where it now stays shifted, and could reach the line end after narrowing. A before/after pair can be made headlessly: open the reader at the far right of a wide fixture, widen 1440 → 1700, and save `CapturePixels` before and after the fix.

FILES (under `C:\Users\fredr\AppData\Local\Temp\claude\s\321629501168\scratchpad\r21-layout\`):
- **Prototype:**
  - `probe-r21-final.patch` is the full diff on 6bc153ee: round 20's patch plus round 21's live/paint/clamp-follow modes, the miss logging and the app row shapes. Apply it with `git apply` and its full path.
  - `probe21\` holds the untracked files the patch does not include: `src\HultUI.Core\ProbeR20.cs` and the probe tests (ProbeR21JunctionPanTests, ProbeR21JunctionMissTests, ProbeR21JunctionViewsTests, ProbeR21VesperPanTests, ProbeR21TabsTests, plus round 20's ProbeR20*).
- **Headless results:** vesper-pan-1..4.txt, junction-pan-1..5.txt, junction-miss-1..2.txt, junction-views-1..2.txt, tabs-1..2.txt, plus build-*.log and test-*.log.
- **Real window:** the harness is in `rw\` (start\src\Program.cs, Script.cs with pw:0/1/2 and jblame, batch21.ps1, sum21.ps1). Results are in `rw\rest\runs\r21L1-*` (out, frames.csv, startup, desk, windows.log, jsonl). The lock log is `rw\locks.log`.
- **Fixtures:** `fx\jrepo` (reset to HEAD), `fx\vwide`, `fx\vright`.
- **Clean-up:** the worktree is clean at 6bc153ee (probe edits reverse-applied, probe files deleted), the build server is shut down, and no app, testhost or background task is left running.
