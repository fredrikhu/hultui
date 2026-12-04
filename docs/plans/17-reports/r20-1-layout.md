# Round 20 survey, expert 1: Layout and measure

SATISFIED: no

REVIEW: none. These commits are free on the desktop (headless counts plus real windows):

- **ee20ace5:** Junction History Down/Up costs 19.1 KB a step, with 1.1 measures, 4.1 layouts and 0 ancestor cache
  resets. The row-state change stays a paint change.
- **119028a0:** off the layout path. It does not run in any scene.
- **11a8f412:** the new grow-basis path fired 0 times in all six desktop scenes and in three app suites: Meridian
  (311,028 measures), Aperture (239,835) and Vesper (253,159). The Junction suite passed (1,232 tests), but its testhost
  exited before writing a total; its scenes show 0.
- **f2db76aa / e6ef4a12 / 36e69505:** TableView.List probe, frozen column vs none:
  - Vertical notch: 43.17 → 43.43 KB at 12 columns, 169.5 → 170.2 at 50, 623 → 628 at 200 (under 1 %).
  - Sideways notch: 0.11–0.17 KB either way, 0 elements made.
  - Hit test: +1 visit per move.
  - No app uses frozen columns.
- **66a039f6 / 22932136:** a desktop pointer move runs 1 hit test plus 1 screen-position walk:

  | Scene | KB a move | Hit-test visits | Screen-walk hops |
  |---|---|---|---|
  | History | 0.04 | 21.5 | 11 |
  | Commit diff | 0.10 | 26.6 | 17 |
  | Commit diff, real window | 0.14 | 30.4 | 17 |
  | Vesper reader, real window | 0.14 | 28.7 | 9 |

  A wheel notch runs 1 hit test.
- **D-pad commits f9422cd0, 463bac09, 5d696d9c, 8900bc3e, b50d847b:** FindInDirection ran 0 times on every desktop
  arrow key in the Junction and Vesper scenes, and in the Meridian, Vesper and Junction suites. The Aperture suite ran it
  11 times, all from its D-pad tests. ArrowKeysMoveFocus is set only on Android.
- **3e645459 (SafeArea):** it adds an origin argument to the one PerformLayout pass. The desktop origin is 0, and no
  scene shows an extra pass or walk.
- **1a709404:** hit-test visits match the table above.

CANDIDATES:
- id: layout-pan-moves-live-cells
  what: When a sideways pan moves, HorizontalPan shifts the left margin of its live cells and marks them for layout,
  instead of calling onChanged. The apps drop the offset from their row "shape", so a pan step no longer remakes every
  visible row.
  evidence:
  - Today, `HorizontalPan.PanTo` (src/HultUI.Core/Builders/HorizontalPan.cs:107) calls `_onChanged()`, which makes the
    app rebuild.
  - The row shapes include the offset, so every visible row is remade on every step:
    - CommanderApp.cs:3691/3706/3725/3735
    - CommanderApp.Viewer.cs:566
    - CommanderApp.Diff.cs:744
    - JunctionApp.Diff.cs:692 (and the guard at :926)
  - Prototype: `Cell()` records each content element. `PanTo` prunes unhosted cells, sets `Margin.Left = -Offset` on the
    rest, calls `MarkLayoutDirty()` and `FollowOnScrollbar()`, and skips onChanged.
  - Headless JIT, KB a step, base → prototype, alternated twice:

    | Scene | Base | Prototype | Made a step |
    |---|---|---|---|
    | Vesper reader, Right/Left | 290.4 | 5.5 | 293 → 0 |
    | Vesper reader, sideways wheel | 290.3 | 5.4 | 293 → 0 |
    | Vesper compare, Right/Left | 487.4 | 8.4–9.1 | 506 → 0 |
    | Vesper compare, sideways wheel | 486.5 | 8.2 | 506 → 0 |
    | Junction commit diff | 248.5 | 4.9–5.0 | 240 → 0 |
    | Junction split diff | 339.5 | 9.4 | 334 → 0 |

    In the Junction commit diff, builds went from 1 to 0 a step and diff rows from 34 to 0 a step.
  - Pixels: SHA-256 identical after the pan, and after a scroll at the panned offset, in all four scenes.
  real app: any sideways look at long lines. This is the Vesper reader or compare (wrap is off by default,
  `Settings.DiffWrap`) and the Junction commit or split diff, by trackpad swipe, sideways wheel or a held Right key.
  - Real window, NativeAOT:
    - Junction commit diff: 252–253 KB a step (240 made, 358 layouts, 396 measures, 2 hit tests) → 8.0–8.1 KB (0 made,
      202 layouts, 334 measures, 1 hit test).
    - Vesper reader, Right/Left: 290–312 KB → 6.1 KB, with 293 made → 0.
    - Vesper reader, sideways wheel: 296 KB → 8.4 KB (the first prototype pass was 23.1 KB).
  - A trackpad swipe sends about 60–120 events a second, so today's churn is about 15–36 MB/s in the reader, about
    30 MB/s in Junction and up to 58 MB/s in Vesper compare. A held Right key at about 30 a second costs about 9 MB/s.
  expected: bytes a step fall 30–58× and elements made fall from 240–506 to 0. Layouts drop about 44 % (reader 347 → 199
  a step) and one hover hit test goes away each step. A paint-time shift (like Sticky's) would also remove the remaining
  199–295 layouts and 235–572 measures a step; not prototyped.
  cost: small to medium. No pixel change. The behaviour of a public type changes: onChanged would no longer fire on each
  pan step, or it needs a public opt-in (see NEEDS THE USER). The apps' row shapes drop the offset in seven places.
  Untested: an active find bar's reveal, which also goes through PanTo. The code path is shared with Linux.

REAL WINDOW:
- **Desk:**
  - Windows on \\.\DISPLAY2: 3840x2160 at 150 %, 120 Hz, primary, HDR on.
  - Also present: DISPLAY1, 2560x1440 at 100 %, 120 Hz.
  - Renderer: GL on an RTX 4080, swap interval 0. Timer 1/0.5/15.625 ms. Steam was running.
- **Lock holds** (`Global\HultUI-r20-desktop`):

  | Hold | Waited | Held | What ran |
  |---|---|---|---|
  | r20L1, try 1 | 299.7 s | under 1 s | Aborted before any launch: a SetThreadExecutionState argument error sat outside try. Process exit released the lock, so the next waiter may have seen an abandoned mutex. |
  | r20L1, try 2 | 100.4 s | 77.2 s | Junction and Vesper |
  | r20L2 | 0 s | 30.5 s | Vesper on a wider fixture |

  3 launches in all, 0 foreground takes, 0 nvlddmkm events. No screen capture, no focus taken, no fullscreen or HDR
  switches.
- **What only the real window showed:**
  - **Narrow file, no pan:** a file whose widest line (182 characters) fits Vesper's 1240 px code column pans nothing.
    32 sideways notches drew 0 frames at 2.58 KB a notch, and Right/Left cost 0.11 KB. So the cost appears only with
    lines wider than the column; r20L2's 307-character fixture showed it.
  - **Extra hit test:** the base pan runs 2 hit tests a step (the rebuild re-hit-tests the hover); the prototype runs 1.
  - **Wheel notches:** Junction commit 23.0 KB a notch (9.4 made; headless 18.9 KB). Vesper reader 26.1–29.1 KB (12
    made).
  - **Screen-position walks:** about 25 calls of about 18 hops a frame in the commit view during a pan, and 18.6 of 13
    in the reader. They allocate nothing.

WAITING, RE-RANKED:
- **layout-list-realize-resets-ancestor-caches:** close, below the bars. A wheel notch alone resets 0 ancestor caches
  (they are already empty).
  - Only a scroll followed by a relayout pays, and only once. Junction History, 2 notches plus a 1 px resize: measures
    127 → 102 and 19.05 → 17.83 KB.
  - Commit diff and the grow drag are equal; notch plus Down is equal. Vesper pane: measures 178 → 108.5 at equal KB.
  - List depth is 4–8.
- **grid-tableview-column-virtualization:** not worth it until an app ships a wide table; no app uses TableView. Main's
  numbers (TableView.List, 1240x820, 10,000 rows, 90 px columns):

  | Columns | Vertical notch | Made a notch | Elements rendered a frame | Hit-test visits a move |
  |---|---|---|---|---|
  | 12 | 43 KB | 35 | 810 | 28 |
  | 50 | 169 KB | 141 | 2,060 | 60 |
  | 200 | 623 KB | 561 | 6,732 | 210 |

  The renderer visits every realized cell, though about 14 columns show. A sideways notch is already free (0.11–0.17 KB,
  0 made) since RowWidth. Virtualizing columns would cut a 50-column notch about 3.5× and a 200-column one about 14×.
  Rank it when the first app ships a table over about 25 columns.
- **grid-tableview-keeps-rows (owner 6), where it touches realization:** an owner rebuild remakes every visible row,
  frozen column or not:

  | Columns | KB a rebuild | Made | Layouts | Measures |
  |---|---|---|---|---|
  | 12 | 775 | 852 | 1,221 | 33 |
  | 50 | 3,123 (3.1 MB) | 3,436 | 4,869 | 33 |
  | 200 | 12,388 (12.4 MB) | 13,636 | 19,269 | 33 |

  About two-thirds of leaf measures hit the cache. TableView.Body is the one-argument `.RenderWith(Row)`, and `Row`
  builds every column's cell. VirtualList then replaces each realized row, so a rebuild cannot tell that a row is
  unchanged. Keeping rows needs a row key plus a row "shape", as Junction's DiffRowShape has; a rebuild would then make
  about 0. Build this before column virtualization, since the two multiply.
- **dropdown-follow-control-on-resize:** unchanged since 5dffc6c5. Only the D-pad commit f9422cd0 and TalkBack
  focus-on-open (b1a9d153) touched the pickers; there is no anchoring change. A behaviour fix, not a performance item;
  keep its rank.
- **vesper-brief-filter-clear-reveal:** CommanderApp.Views.cs is untouched since 5dffc6c5. A behaviour item; unchanged.
- **controls-menu-max-height-scroll:** ContextMenuElement only gained MoveToChoice (1ff0d3b6); there is still no maximum
  height. A behaviour item; unchanged.

EXAMINED, NOT WORTH IT:
- **Keeping ancestor caches on realization:** see the first Waiting item; at most 1.2 KB, once per scroll-then-resize.
- **Pointer moves:** 0.04–0.14 KB with 1 hit test and 1 screen walk (9–17 hops); nothing to take.
- **Screen-position walks in real windows:** 13–25 calls a frame, zero bytes.
- **11a8f412's grow path:** 0 fires anywhere.
- **TableView frozen columns:** under 1 % a notch. The sideways notch is already 0 made.

NEEDS THE USER:
- **layout-pan-moves-live-cells:** may HorizontalPan (public, HultUI.Core.Builders) stop calling onChanged on each pan
  step and move its cells in place by default? Or should it take a public opt-in, such as a constructor flag, which is
  new public API? The apps would drop the offset from their row shapes. Pixels were identical in every probed scene.

FILES (all under `C:\Users\fredr\AppData\Local\Temp\claude\s\031310194617\scratchpad\r20-layout\`):
- **Prototype and counters:** `probe-r20-final.patch`, the full diff on 488c0b5e (counters, HorizontalPan prototype, app
  row shapes; apply with `git apply` from a worktree), plus `probe\ProbeR20.cs`, which the patch does not include.
- **Probe tests** in `probe\`: ProbeR20Alloc.cs, ProbeR20JunctionTests.cs, ProbeR20JunctionPanTests.cs,
  ProbeR20VesperTests.cs, ProbeR20VesperPanTests.cs, ProbeR20TableTests.cs.
- **Results:** junction-1.txt, vesper-1.txt, vesper-pan-2.txt, junction-pan-1.txt, table-1.txt, totals-suites.txt.
- **Real-window harness** in `rw\`: batch20.ps1, batch21.ps1, mkwide.ps1, sum20.ps1, pub.ps1, locks.log; run output in
  `rw\rest\runs\r20L1-*` and `r20L2-*`.
- **Fixtures:** `fx\jrepo`, `fx\vleft`, `fx\vright`, `fx\vwide`.

The expert's worktree is clean at 488c0b5e: probe edits reversed with `git apply -R`, probe files deleted, build server
shut down, nothing left running. Its test bins still hold probe builds.
