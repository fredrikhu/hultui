# Grid comparison: HultUI, FerroUI and GPUI

HultUI's `TableView` and a bare `VirtualList` table, measured in the scenarios of FerroUI's
comparison of its TreeDataGrid with GPUI's tables
([`tests/FerroUI.TreeDataGrid.GpuiComparison`](https://github.com/wieslawsoltes/FerroUI/tree/main/tests/FerroUI.TreeDataGrid.GpuiComparison)
in wieslawsoltes/FerroUI). Every scenario body, row, column, viewport and operation count is a
line-for-line port of that crate's `scenarios.rs` and `model.rs`, and the harness is a port of
its `measure`. The FerroUI and GPUI numbers come from running that crate itself, on the same
machine, just before or after this sample.

The ported scenarios, model and harness come from wieslawsoltes/FerroUI, Copyright (c) Wiesław
Šoltés, under the MIT License. This repository holds no FerroUI or GPUI code: their side ran in a
clone of that crate, and only its results are kept here.

Numbers from different machines do not compare. The crate's own README has an Apple M3 Pro
table; the table below re-runs the crate on this repo's Windows machine.

## Running

HultUI's side, from the repository root:

```bash
dotnet run -c Release --project samples/HultUI.Samples.GridComparison -- --json hultui.json
dotnet run -c Release --project samples/HultUI.Samples.GridComparison -- --filter vertical_small_scrolls
dotnet run -c Release --project samples/HultUI.Samples.GridComparison -- --list
dotnet run -c Release --project samples/HultUI.Samples.GridComparison -- --shots shots/
```

FerroUI's and GPUI's side, in a clone of wieslawsoltes/FerroUI (Rust 1.99.0, which its
`rust-toolchain.toml` names; the first build takes about four minutes):

```bash
cd tests/FerroUI.TreeDataGrid.GpuiComparison
cargo test --release --lib run_comparison -- --ignored --nocapture --test-threads=1 > ferroui.txt
```

Then one table from both:

```bash
dotnet run -c Release --project samples/HultUI.Samples.GridComparison -- --merge ferroui.txt hultui.json --out merged.md
```

Both sides read the same environment variables, so one line shapes both runs:

| Variable | Default | Meaning |
|---|---|---|
| `FERROUI_BENCH_FILTER` | none | Parts of names separated by commas; a benchmark runs when its full name contains one |
| `FERROUI_BENCH_LIST` | not set | Print the selected names and run nothing |
| `FERROUI_BENCH_ITERATIONS` | 15 | Measured iterations of a benchmark |
| `FERROUI_BENCH_WARMUP` | 3 | Iterations before them |
| `FERROUI_BENCH_MIN_ITERATION_MS` | 500 | Least time of an iteration (benchmarks without an iteration setup) |

The command line overrides them (`--filter`, `--iterations`, `--warmup`, `--min-iteration-ms`),
and adds `--min-warm-s` (the pre-warm, 5 s), `--no-pin`, `--json`, `--shots <dir>` (each target
drawn with pixels after one operation of each scenario, the proof it shows what the scenario
says) and `--merge`.

## Targets

| Column | What it is | Counterpart |
|---|---|---|
| HultUI TableView | `TableView<T>`: the column model (sortable, resizable, hideable columns, a header with sort marks and resize grips, column state), its rows a `VirtualListElement<T>` of `TableView.Row`. An edit is told the way the model tells its owner: the owner's rebuild (`MarkDirty`). For the tree scenario, the `TreeView<T>` model over a `VirtualListElement`. | gpui-component's `DataTable` and `Tree`; FerroUI's TreeDataGrid |
| HultUI VirtualList | The least table: a header row and a `VirtualListElement<T>` of rows, each a line of fixed-width text cells; no column model, sorting UI, resizing or selection. It virtualizes its columns itself, as the crate's `uniform_list` table does: a row has only the cells of the columns on screen (a binary search over the column edges). A change of the columns on screen builds the table again; an edit calls `InvalidateRows`. For the tree scenario, a list of the root and, expanded, its children. | GPUI's `uniform_list` table and tree |

The source-only scenarios (`sort_thousand_rows`, `expand_collapse_thousand_rows`) run the
`TableView` and `TreeView` models without a window, in the TableView column, as the crate runs
FerroUI's source and gpui-component's delegate.

## Methodology

- **The same scenarios.** `create_and_layout_grid`, `create_and_first_layout` (Fixed, Star),
  the vertical, stationary and horizontal scrolls, the sort with a frame, the insert/remove and
  move bursts at 10,000 and 100,000 rows, `detach_reattach`, and the trees. The `Auto` layout of
  `create_and_first_layout` is n/a on both HultUI targets, as on both GPUI ones: neither table has
  an automatic column width.
- **The same harness.** A pilot finds the invocations that fill the least time of an iteration
  (one invocation for a benchmark with an iteration setup, which builds a new grid outside the
  time), then warm-up and measured iterations; the number is the mean time of an operation over
  the iterations.
- **One frame.** One pass of the application's own frame loop (`HeadlessSession.PumpFrame`, which
  runs `Application.RunFrame`): the component rebuild if one is due, style, layout, the
  realization of the list's rows, and paint. The run counts the frames that drew nothing and
  marks a benchmark that had any (none did).
- **Paint without rasterization.** The session's windows paint every frame into a Skia picture
  recorder and drop the picture (`HeadlessOptions.RecordOnly`, added for this comparison): every
  draw call of the frame is made and recorded, and no pixel is rasterized. This is the
  counterpart of GPUI's paint into its scene and of the crate's FerroUI "layout+render" column,
  which records into a `RenderDataDrawingContext`. A headless frame otherwise rasterizes on the CPU,
  which a GPU window does not do.
- **No accessibility bridge** (`HULTUI_A11Y=0`), as the crate turns accessibility off in GPUI's
  windows and FerroUI makes no automation peers unless asked.
- **.NET.** A pre-warm of at least 5 s before anything is timed (tiered compilation with dynamic
  PGO reaches its steady state after seconds of work, not after a count of calls), and a full
  collection before each iteration, outside the time. Collections during an iteration are in its
  time, and the run reports them with the bytes allocated per operation.
- **The machine.** Both runs pinned to the performance cores (logical processors 0–15 of the
  i7-14700K; an efficiency core runs this work about 1.8× slower) at high priority, one after the
  other, on an otherwise idle machine.

## Fairness

- **Text.** HultUI has no fake text system: it always shapes the system's fonts with HarfBuzz, so
  its rows are the crate's `Text=Platform` rows, in Arial 12 px. The crate names Helvetica, which
  macOS has and Windows does not; for this run its `PLATFORM_FONT_FAMILY` was changed to Arial,
  Helvetica's metric twin, so FerroUI and HultUI draw the same face. On Windows the crate has no
  `Text=Platform` rows for GPUI: its test platform's real text system (`DirectWriteTextSystem`) is
  private to `gpui-pre-windows`. The GPUI columns below are therefore its `Text=Synthetic` rows,
  GPUI's no-op text system (one glyph per character, no shaping). That favours GPUI: in the
  crate's macOS table a GPUI row with platform text takes 0.9× to 3.4× the time of the same row
  with synthetic text, 1.24× at the median of its 39 pairs.
- **FerroUI's cells, as the crate has them, draw no text.** In this FerroUI a
  `TreeDataGridTextCell` has no drawing of its own: its text is a `TextBlock` in the template the
  TreeDataGrid theme gives it (`Themes/Generic.xaml`). The crate's grid has templates for the grid,
  its rows and its scroll viewer, and its test services no TreeDataGrid theme, so its text cells
  have none: built as the benchmark builds it, the grid realizes 189 text cells (21 rows × 9
  columns on screen) with no visual children and no `TextBlock`, under synthetic and platform
  text alike. Its FerroUI numbers time a grid that measures, shapes and draws no text, where the
  GPUI and HultUI tables draw every cell's. That is why its FerroUI rows barely move between
  synthetic and platform text while GPUI's take up to 3.4× longer. The run below gives the
  cells the theme's template, a border with the cell's padding around a `TextBlock` of its value,
  in code beside the crate's other templates, switched on by `FERROUI_TEXT_CELL_TEMPLATE=1`
  (a local change to the FerroUI clone, not kept here, which also made the font change and added
  the probe that counted the cells' children: 0 without the template, 189 `TextBlock`s with it). The
  table keeps the run as published beside it.
- **Header rows.** Both HultUI tables and both GPUI tables have a header row; the TreeDataGrid has
  none. HultUI's virtual list realizes a few rows past the viewport (24 rows on screen and
  around it, against the TreeDataGrid's 21 and GPUI's 20).
- **Column virtualization.** `TableView` has none: a row realizes every column. In the horizontal
  scenarios (200 and 1,000 columns) its rows and header hold every cell, and a frame walks them
  all. The VirtualList table, gpui-component's `DataTable`, the `uniform_list` table and the
  TreeDataGrid all realize only the columns on screen.
- **Retained, not immediate.** HultUI keeps its element tree between frames: a vertical scroll
  moves the list and realizes the rows that came into view, recycling the ones that left; GPUI
  builds, lays out and paints the whole window every frame. That is the design difference the
  numbers show, as in the crate's own README.
- **Separate processes.** The crate runs FerroUI and GPUI in one Rust process; HultUI runs in
  its own .NET process on the same machine, minutes apart, under the same conditions.

## Results

Measured on 2026-11-23 on an Intel Core i7-14700K (Windows 11 26200), every run pinned to the
performance cores at high priority, one after the other on an otherwise idle machine (a music
player used about one core throughout). FerroUI and GPUI: the crate at wieslawsoltes/FerroUI
336498e6 with Arial for Helvetica, Rust 1.99.0, the release profile,
`FERROUI_BENCH_ITERATIONS=5 FERROUI_BENCH_WARMUP=1 FERROUI_BENCH_MIN_ITERATION_MS=200` (the
settings of the crate's own published table): all 127 benchmarks as published in 45.5 min, then
FerroUI's again with the cells' template (`FERROUI_BENCH_FILTER=FerroUi`
`FERROUI_TEXT_CELL_TEMPLATE=1`) in 7 min. HultUI: this sample at 6366d201 plus this branch,
.NET 11, Release, the same three variables (42 benchmarks in 3.4 min after a 5.5 s pre-warm).
Raw output: `results/2026-11-23-*`.

Times are the mean of an operation. A ratio is the other target's time over HultUI's: above 1,
HultUI took less time. FerroUI's ratios are to the run with cell text; FerroUI is its
layout+render column (its layout column for the source-only rows, which have no cells). GPUI is
`Text=Synthetic`, see "Text" above.

| Scenario                                  | Parameters                         | FerroUI as published (cells draw no text) | FerroUI with cell text | gpui-component (Synthetic) | gpui uniform_list (Synthetic) | HultUI TableView (Platform) | HultUI VirtualList (Platform) | FerroUI / TableView | FerroUI / VirtualList | gpui-component / TableView | uniform_list / VirtualList |
| ----------------------------------------- | ---------------------------------- | ----------------------------------------: | ---------------------: | -------------------------: | ----------------------------: | --------------------------: | ----------------------------: | ------------------: | --------------------: | -------------------------: | -------------------------: |
| create_and_layout_grid                    | Rows=1000, Columns=12              |                                  1.136 ms |               4.784 ms |                   1.701 ms |                    713.393 us |                  267.751 us |                    134.655 us |               17.87 |                 35.53 |                       6.35 |                       5.30 |
| create_and_first_layout                   | Rows=1000, Columns=6, Layout=Fixed |                                929.354 us |               2.793 ms |                   1.340 ms |                    600.269 us |                  182.914 us |                    114.726 us |               15.27 |                 24.34 |                       7.33 |                       5.23 |
| create_and_first_layout                   | Rows=1000, Columns=6, Layout=Auto  |                                  1.014 ms |               2.720 ms |                        n/a |                           n/a |                         n/a |                           n/a |                 n/a |                   n/a |                        n/a |                        n/a |
| create_and_first_layout                   | Rows=1000, Columns=6, Layout=Star  |                                994.205 us |               2.998 ms |                        n/a |                    582.115 us |                  176.734 us |                    141.154 us |               16.96 |                 21.24 |                        n/a |                       4.12 |
| vertical_small_scrolls                    | Rows=10000, Columns=12             |                                 29.954 us |             105.501 us |                   2.783 ms |                      1.094 ms |                   53.380 us |                     28.531 us |                1.98 |                  3.70 |                      52.14 |                      38.34 |
| vertical_small_scrolls                    | Rows=100000, Columns=12            |                                 30.233 us |             102.917 us |                   2.768 ms |                      1.085 ms |                   53.113 us |                     28.208 us |                1.94 |                  3.65 |                      52.12 |                      38.46 |
| vertical_row_scrolls                      | Rows=10000, Columns=12             |                                 40.432 us |             196.208 us |                   2.758 ms |                      1.057 ms |                  272.116 us |                    129.190 us |                0.72 |                  1.52 |                      10.14 |                       8.18 |
| vertical_row_scrolls                      | Rows=100000, Columns=12            |                                 41.401 us |             199.265 us |                   2.709 ms |                      1.063 ms |                  261.481 us |                    121.664 us |                0.76 |                  1.64 |                      10.36 |                       8.74 |
| vertical_jitter_scrolls                   | Rows=10000, Columns=12             |                                104.117 us |             407.101 us |                   2.690 ms |                      1.050 ms |                   72.002 us |                     35.662 us |                5.65 |                 11.42 |                      37.36 |                      29.44 |
| vertical_jitter_scrolls                   | Rows=100000, Columns=12            |                                103.915 us |             401.111 us |                   2.748 ms |                      1.060 ms |                   71.556 us |                     34.923 us |                5.61 |                 11.49 |                      38.40 |                      30.35 |
| forced_stationary_vertical_layouts        | Rows=10000, Columns=12             |                                 17.101 us |              84.592 us |                   1.331 ms |                    514.409 us |                  207.615 us |                     85.747 us |                0.41 |                  0.99 |                       6.41 |                       6.00 |
| horizontal_small_scrolls                  | Rows=1000, Columns=200             |                                 30.274 us |             101.971 us |                   2.700 ms |                      1.043 ms |                   99.992 us |                     29.698 us |                1.02 |                  3.43 |                      27.00 |                      35.12 |
| horizontal_column_scrolls                 | Rows=1000, Columns=200             |                                173.055 us |             464.302 us |                   2.703 ms |                      1.066 ms |                  100.530 us |                     92.934 us |                4.62 |                  5.00 |                      26.89 |                      11.47 |
| horizontal_far_column_scrolls             | Rows=1000, Columns=1000            |                                162.952 us |             402.424 us |                   2.857 ms |                      1.065 ms |                  268.815 us |                     92.120 us |                1.50 |                  4.37 |                      10.63 |                      11.56 |
| sort_thousand_rows_with_frame             | Rows=1000, Columns=2               |                                249.373 us |             528.471 us |                 954.812 us |                    325.143 us |                   81.510 us |                     49.374 us |                6.48 |                 10.70 |                      11.71 |                       6.59 |
| sort_thousand_rows                        | Rows=1000, Columns=2               |                                 41.064 us |              41.518 us |                 490.454 us |                           n/a |                   29.038 us |                           n/a |                1.43 |                   n/a |                      16.89 |                        n/a |
| collection_insert_remove_burst            | Rows=10000, Columns=12             |                                 75.277 us |             314.915 us |                   5.327 ms |                      2.105 ms |                  518.217 us |                    207.586 us |                0.61 |                  1.52 |                      10.28 |                      10.14 |
| collection_insert_remove_burst            | Rows=100000, Columns=12            |                                 90.909 us |             362.994 us |                   5.662 ms |                      2.366 ms |                  572.503 us |                    233.366 us |                0.63 |                  1.56 |                       9.89 |                      10.14 |
| collection_move_burst                     | Rows=10000, Columns=12             |                                 47.591 us |             189.627 us |                   5.333 ms |                      2.102 ms |                  460.951 us |                    176.803 us |                0.41 |                  1.07 |                      11.57 |                      11.89 |
| collection_move_burst                     | Rows=100000, Columns=12            |                                 79.112 us |             257.142 us |                   5.944 ms |                      2.651 ms |                  517.147 us |                    215.703 us |                0.50 |                  1.19 |                      11.49 |                      12.29 |
| detach_reattach                           | Rows=10000, Columns=50             |                                521.208 us |               1.638 ms |                   2.803 ms |                      1.096 ms |                  736.996 us |                     83.861 us |                2.22 |                 19.53 |                       3.80 |                      13.07 |
| expand_collapse_thousand_rows             | Rows=1000, Columns=2               |                                  4.902 us |               5.206 us |                 439.586 us |                           n/a |                    3.239 us |                           n/a |                1.61 |                   n/a |                     135.70 |                        n/a |
| expand_collapse_thousand_rows_with_frames | Rows=1000, Columns=2               |                                203.066 us |             333.088 us |                 835.249 us |                    242.386 us |                   36.683 us |                     32.128 us |                9.08 |                 10.37 |                      22.77 |                       7.54 |

**A correction (2026-11-25).** Two scenarios, `vertical_row_scrolls` and
`forced_stationary_vertical_layouts`, call the crate's `invalidate_rows` before each frame, which
asks the rows' presenter to measure again. The port as published called HultUI's
`InvalidateRows`, which throws the realized rows away and makes them again: a port error. The
like-for-like is a layout of the list (`MarkLayoutDirty`, run with `GRID_INVALIDATE=measure`).
All 42 HultUI benchmarks were run again that way on 2026-11-25 (`results/2026-11-25-hultui.*`):

| Scenario                           | Parameters              | FerroUI with cell text | HultUI TableView | HultUI VirtualList | FerroUI / TableView | FerroUI / VirtualList |
| ---------------------------------- | ----------------------- | ---------------------: | ---------------: | -----------------: | ------------------: | --------------------: |
| vertical_row_scrolls               | Rows=10000, Columns=12  |             196.208 us |       101.359 us |          55.497 us |                1.94 |                  3.54 |
| vertical_row_scrolls               | Rows=100000, Columns=12 |             199.265 us |        98.658 us |          55.994 us |                2.02 |                  3.56 |
| forced_stationary_vertical_layouts | Rows=10000, Columns=12  |              84.592 us |        58.590 us |          30.707 us |                1.44 |                  2.75 |

The other 40 benchmarks of that run took 2–10 % longer than in the table above (the source-only
tree 14 %), for both targets alike. The bullets below use the corrected rows.

What the table says:

- **Against GPUI, HultUI is faster in every scenario**: the TableView 3.8 to 136 times faster
  than gpui-component's `DataTable` (52 times on a 1-px scroll), the bare list 4.1 to 38 times
  faster than the `uniform_list` table. A GPUI frame builds, lays out and paints the whole window
  again; a HultUI frame does the work the change made.
- **Against FerroUI with its cells' text, the bare list is faster in every scenario** (1.07 to
  35 times), **and the TableView in all but two**: creation 15–18 times, sorts with a frame 6.5
  times, the tree with frames 9 times, jitter scrolls 5.6 times, column jumps 4.6 times, 1-px
  scrolls and row scrolls 2 times, detach/reattach 2.2 times, far-column scrolls 1.5 times,
  forced stationary layouts 1.4 times; level on 1-px sideways scrolls. The TableView is slower
  in the insert/remove and move bursts (FerroUI 1.6–2.4 times faster).
- **Against FerroUI as published** (cells without text) the TableView also loses the row scrolls
  (2.4–2.5 times), the forced stationary layouts (3.4 times) and the 1-px scrolls (1.8 times down,
  3.3 sideways), and the bursts by up to 10 times; that column is not a like-for-like comparison.
- **Where the TableView loses, it makes rows again.** An owner's rebuild lets go of every
  realized row and makes the rows on screen anew, where the TreeDataGrid recycles its rows and
  only re-binds them. The TableView adds its header and its rows' grid tracks to every rebuild.
  And it has no column virtualization: at 1,000 columns its frame walks every cell (269 µs
  against the bare list's 92).

Follow-ups this points at: keep the TableView's rows across its owner's rebuilds (keyed or
recycled, as the scroll path already recycles), and column virtualization in `TableView`. Both
are in plan 17's ledger (`results/2026-11-24-plan17-leads.md`). For the crate's author: its
FerroUI grid needs the text cells' template (or the TreeDataGrid theme) before its numbers
compare with tables that draw text.

## Real windows

The comparison above stops where the frame's commands are made (see "Paint without
rasterization"). `realwindow/run.ps1` measures the whole frame: each framework's grid in a real
window on one monitor, scrolling itself every frame at the display's pace, with its CPU time
(all threads) and GPU time (Windows' per-process GPU engine counters) per frame. The GPUI and
FerroUI apps live outside this repository (they build against a FerroUI clone and GPUI's
crates); FerroUI runs on its Skia-over-OpenGL (WGL) renderer, as its default Skia-over-ANGLE
renderer needs LLVM's libclang to build.

### How it was run

- **When and where.** 2026-11-24, 02:00–02:39, and FerroUI's swap-interval-0 runs (see below)
  at 02:45–02:54, on the machine of the table above, with an NVIDIA
  GeForce RTX 4080 (driver 32.0.16.1088). The windows were on a 2560×1440 monitor at 100 % and
  120 Hz; the other monitor (4K at 150 %) held nothing measured. The same music player as above
  used about one core throughout.
- **What ran.** Five grids: HultUI's `TableView` and bare `VirtualList` table, FerroUI's
  TreeDataGrid with its cells' text template, gpui-component's `DataTable` and a GPUI
  `uniform_list` table. Each ran at two sizes, 800×500 (12 columns) and 2560×1440 (26 columns).
  Each scrolled 1 px or 24 px (one row) a frame through 10,000 rows. That makes 20
  configurations: 600 warm-up frames, then 3,000 measured. There were three rounds, each running
  every configuration once in turn, and the tables show the median of the three.
- **The same conditions for all.**
  - Each app's client area was set to the exact size and place by `SetWindowPos`.
  - No window had focus, and the cursor was parked on the other monitor. GPUI's limit of 30 fps
    for windows without focus was turned off in its app.
  - Accessibility was off in all three (`HULTUI_A11Y=0`, GPUI's `new_inaccessible`, FerroUI's
    `WM_GETOBJECT` unanswered).
  - Every process ran on the performance cores, after a wait for the machine to be idle.
- **Measured from outside.**
  - **CPU:** the process's CPU time, all threads, so the driver's threads and .NET's or Rust's
    runtime threads count.
  - **GPU:** the sum of the process's GPU engine running time. DWM's composition of the desktop
    is in no one's figure.
  - **Frame clock:** each app printed `START`/`END` after its warm-up and measured frames.
- **Checked.**
  - Every run printed `START` and `END`, exited cleanly and had the exact client area.
  - A capture of every window during its warm-up shows its grid (`results/realwindow-2026-11-24/*.png`).
  - No run showed a GPU engine appearing during its measured frames.
  - In the first run of each series the capture delayed the first sample past `START`. In the
    main series that run is HultUI's `TableView` at 800×500, 1 px; in the interval-0 series it is
    FerroUI at 800×500, 1 px. In those two runs `START` was extrapolated from the first two
    samples, and the engine check could not tell. HultUI's run read 0.15 ms a frame above its
    other two rounds, and its median leaves it out. FerroUI's lies between its other two.

### Results

CPU time per frame in ms, the median of three runs. HultUI ran at 119.4–119.8 fps: it misses
about one frame in 400. The others ran at 120 fps unless the table says otherwise.

| Size, scroll a frame | HultUI TableView | HultUI VirtualList | FerroUI, swap interval 0 | FerroUI, driver vsync | gpui-component DataTable | gpui uniform_list |
| -------------------- | ---------------: | -----------------: | -----------------------: | --------------------: | -----------------------: | ----------------: |
| 800×500, 1 px        |             0.63 |               0.55 |           1.06 at 92 fps |                  8.48 |                     2.18 |              1.03 |
| 800×500, 24 px       |             0.77 |               0.63 |           1.59 at 92 fps |                  8.43 |                     2.11 |              1.14 |
| 2560×1440, 1 px      |             1.81 |               1.41 |          3.35 at 105 fps |      8.47 (3.2 – 9.3) |          11.62 at 87 fps |              6.24 |
| 2560×1440, 24 px     |             1.97 |               1.61 |          3.63 at 105 fps |      3.85 (2.8 – 5.0) |          11.95 at 85 fps |              6.30 |

GPU time per frame in ms, the same runs:

| Size, scroll a frame | HultUI TableView | HultUI VirtualList | FerroUI, swap interval 0 | FerroUI, driver vsync | gpui-component DataTable | gpui uniform_list |
| -------------------- | ---------------: | -----------------: | -----------------------: | --------------------: | -----------------------: | ----------------: |
| 800×500, 1 px        |            0.029 |              0.031 |                    0.115 |                 0.143 |                    0.187 |             0.139 |
| 800×500, 24 px       |            0.032 |              0.032 |                    0.123 |                 0.148 |                    0.194 |             0.148 |
| 2560×1440, 1 px      |            0.126 |              0.125 |                    0.312 |   2.181 (0.51 – 2.19) |                    0.258 |             0.219 |
| 2560×1440, 24 px     |            0.139 |              0.139 |                    0.294 |                 0.549 |                    0.677 |             0.391 |

Raw runs: `results/realwindow-2026-11-24/` (all 20 configurations) and
`results/realwindow-2026-11-24-ferroui-interval0/` (FerroUI with swap interval 0), each with
`runs.csv`, `summary.md`, `run.log` and the captures.

What the tables say:

- **HultUI used the least CPU and GPU time per frame in every configuration**, and both its tables
  kept the display's pace. Against FerroUI's own work (swap interval 0), FerroUI used 1.7–2.1
  times the `TableView`'s CPU time and 1.9–2.5 times the bare list's. Against GPUI, the
  `DataTable` used 2.7–3.4 times the `TableView`'s at 800×500 and 6.1–6.4 times at 2560×1440.
  The `uniform_list` table used 1.8–1.9 times the bare list's at 800×500 and 3.9–4.4 times at
  2560×1440. HultUI's GPU time was also the lowest everywhere. At 800×500 it was about a quarter
  of the next lowest, and at 2560×1440 about half.
- **GPUI's `DataTable` cannot keep 120 fps at 2560×1440.** It rebuilds, lays out and paints the
  whole window every frame, which takes 11.6–12 ms of CPU, longer than the display's 8.3 ms
  interval. So it made 85–87 frames a second.
- **FerroUI on WGL, as it builds, spins a core in the graphics driver.** Its "driver vsync"
  column is about 8.4 ms a frame at 120 fps: one core busy all the time.
  - **Where the time goes.** Sampling FerroUI's render-timer thread put 96 % of its samples in
    `NtQueryInformationThread` and `NtDelayExecution`. Both were called from `nvoglv64.dll`,
    NVIDIA's OpenGL driver, under `SwapBuffers`: the driver polls until the vertical blank.
  - **Why only on WGL.** FerroUI sets swap interval 0 on its EGL (ANGLE) path, where DWM
    presents the window; its WGL path never sets an interval, so the driver's default vsync
    applies. HultUI's OpenGL path sets interval 0 and waits out the display interval itself.
  - **The patch.** A local change to the FerroUI clone, not kept here, makes FerroUI's WGL
    surface call `wglSwapIntervalEXT` when `FERROUI_WGL_SWAP_INTERVAL` is set. Without the
    variable FerroUI behaves exactly as before.
  - **What interval 0 changes.** The spin goes, and the "swap interval 0" column is FerroUI's own
    work. But FerroUI's sleep-loop render timer then made only 92–105 frames a second, not 120.
    It sleeps between ticks, and Windows wakes it late. Its time per frame compares with the
    others'; its smoothness does not.
  - **The vsync column swings.** At 2560×1440 that column ranged from 2.8 to 9.3 ms between
    rounds, and its GPU time from 0.5 to 2.2 ms. The driver's wait sometimes overlaps FerroUI's
    work and sometimes adds to it.
- **These ratios are smaller than the record-only ones above, and the two do not map onto each
  other.** A real frame also rasterizes, runs the driver, presents and turns the event loop,
  costs every framework pays. The record-only harness also runs each framework on its own test
  platform: GPUI's `DataTable` took 2.8 ms for a 1-px scroll there and 2.2 ms in a real window.

Caveats:

- **One machine.** One GPU and one driver; FerroUI on its fallback renderer (WGL), not its
  default (ANGLE).
- **Unequal frame rates.** FerroUI's interval-0 runs made fewer frames than the others. Costs
  paid per second rather than per frame (timers, the runtime's housekeeping) are spread over fewer
  frames there.
- **Background load.** A music player used about one core throughout.
- **Same frame, not same pixels.** The grids draw the same text in the same face and size. Their
  chrome differs: HultUI's and GPUI's tables have a header row, GPUI draws row lines, and
  FerroUI's TreeDataGrid has neither.

## The web: the same grids in a browser

The same scenarios, harness and real-window contract, with two grids written by hand in plain
JavaScript and DOM (`web/`), run in Microsoft Edge (the browser on the machine) and driven over
the DevTools protocol by this sample (`Browser.cs`). Nothing is downloaded: Edge runs with a
profile of its own, and a small server in the sample serves the page.

```bash
dotnet run -c Release --project samples/HultUI.Samples.GridComparison -- --browser --json web.json
dotnet run -c Release --project samples/HultUI.Samples.GridComparison -- --browser-shots shots/
dotnet run -c Release --project samples/HultUI.Samples.GridComparison -- --browser-trace "comparison::WebTable.collection_move_burst[Rows=10000, Columns=12, Text=Platform]"
dotnet run -c Release --project samples/HultUI.Samples.GridComparison -- --merge-web hultui.json web.json --out merged.md
```

`--browser` takes the harness's options (`--filter`, `--iterations`, `--warmup`,
`--min-iteration-ms`), `--invalidate layout|none` (below) and `--web-query` (the page's own
switches, `place=transform` and `contain=1`, for trying the alternatives below). The real-window
script runs the web grids with the others (`Web-table-…`, `Web-list-…`).

### The grids

| Column | What it is | Counterpart |
|---|---|---|
| Edge table | A header with every column's label, sort mark and resize grip, and rows that hold a cell for every column: no column virtualization. | HultUI's `TableView` |
| Edge list | A header line and rows that hold only the cells of the columns on screen (a binary search over the column edges), placed at their offset. | HultUI's bare `VirtualList` table |

Both are written the way fast web grids are:

- **Rows virtualized** in a native scroll container over a canvas as tall as every row, the rows
  on screen absolutely placed in it. Scrolling sets the container's offset, which the browser's
  compositor moves without repainting.
- **Rows kept with their items**, as React's `key` keeps them: a row stays with its item while
  the item is on screen, and only moves when the item does. A row whose item leaves is handed,
  hidden, to an item that comes in, and its text nodes are rewritten only when the text differs.
  A scroll by a row fills one row, an insert moves the rows below it and fills one, a move fills
  none.
- **The header scrolls in a scroller of its own**, kept at the rows' sideways offset.
- **A frame's changes are recorded and applied in one `requestAnimationFrame` callback.** Nothing
  reads layout in between.

Three choices were tried before any number below was taken. Each was measured, and the faster
kept:

- **Rows placed with `top`, not `transform`.** The trial set four ways to place and isolate rows
  side by side: `top` or `transform`, with or without `contain: strict`. `top` without
  containment was the fastest, by up to 5 %.
- **The header in its own scroller.** Moving the header with a `transform` every frame of a
  sideways scroll made Edge recompute the page's layers each frame: 430 µs of a 760 µs frame.
  `will-change: transform` made it 650 µs. A scroller of its own made the whole frame 180 µs.
- **Rows kept with their items, not with their places.** With rows bound to places, an insert
  near the top rewrote the text of every row below it: 216 cells shaped and laid out again each
  frame. Keyed rows took the insert/remove burst from 2.2 to 1.5 ms and the move burst from 1.5
  to 1.05 ms.

### How a browser frame is timed

HultUI's record-only frame is one synchronous call: build, style, layout and paint into a
recording, with no rasterization. A browser cannot be asked for a frame synchronously. Its
frames are its own: style, layout, paint into display lists and the hand-off to the compositor
run on the page's main thread, and rasterization and composition run on other threads and in the
GPU process.

- **One frame.** The scenario's changes are applied in a `requestAnimationFrame` callback, which
  posts a message to the page. A message is delivered only after the frame's style, layout, paint
  and commit. The time from the callback to the message is that frame's work. This is how
  Speedometer 3 times the browser's share of a step. The page's script between frames counts too.
- **Without the waits.** The main thread's wait for the next frame is not counted: it is neither
  the page's work nor the browser's. These columns are therefore the counterpart of HultUI's
  record-only numbers: the work of making the frame, without rasterization. The tables also give
  the time with the waits ("with waits").
- **Frames as fast as the page makes them.** Edge runs headless at 800×500 with
  `--disable-frame-rate-limit --disable-gpu-vsync`, so a scenario's thousands of frames take
  seconds, not minutes at 60 Hz. The exception is a frame that changes nothing on screen:
  `forced_stationary_vertical_layouts` ran at about 57 frames a second all the same (17.4 ms a
  frame with the waits), with or without `invalidate_rows`. Its 125,000 frames for each grid take
  72 minutes of the full run's 100. Its time without the waits is still the frame's work.
- **A clock to 5 µs.** The page is cross-origin isolated by the server's headers. Without that,
  its clock reads to 100 µs.
- **The same harness.** `web/bench.js` ports `measure` line for line: pilot, warm-up and measured
  iterations. It adds a short pre-warm of each benchmark, a fresh page for each benchmark, and
  `gc()` (V8's `--expose-gc`) before each iteration, outside the time.
- **The same machine conditions.** Edge's processes inherit the sample's pinning to the
  performance cores and run at high priority.

What `invalidate_rows` means in a browser: the crate asks the rows' presenter to measure again
(FerroUI) or does nothing (GPUI). HultUI's like-for-like is `MarkLayoutDirty` on the list. The
DOM has no "measure this again": the web grids dirty the layout of the rows' container instead
(its `min-height` toggled between 0 and 1 px, both below its height). That gives the frame layout
work to do, and the browser decides how much. `--invalidate none` leaves it out, as GPUI does.

In the real windows the browser's grids run as the other apps do, in an Edge app window placed
by the sample. Every process of that Edge is measured: the browser, the renderer, the GPU process
and the utilities.

### Results: making the frame

- **When.** 2026-11-25, on the machine above, one run after another after a wait for an idle
  machine. Edge (Edg/158.0.4370.33): all 42 benchmarks, 15:04–16:45. Edge with `--invalidate
  none`: the two scenarios that call `invalidate_rows`, 16:45–18:15. HultUI with
  `GRID_INVALIDATE=measure`: all 42 benchmarks, 18:15–18:18.
- **Settings.** The harness settings of the tables above (`--iterations 5 --warmup 1
  --min-iteration-ms 200`).
- **Raw output.** `results/2026-11-25-web.*`, `results/2026-11-25-web-invalidate-none.*`,
  `results/2026-11-25-hultui.*`. `results/2026-11-25-web-merged.md` has these columns plus
  Edge's time with the waits.

Times are the mean of an operation. A ratio is Edge's time over HultUI's: above 1, HultUI took
less time. Edge's columns count the main thread's work on each frame, from the
`requestAnimationFrame` callback to the message after the frame (see above).

| Scenario                                  | Parameters                         | HultUI TableView | HultUI VirtualList | Edge table | Edge list | Edge table / TableView | Edge list / VirtualList |
| ----------------------------------------- | ---------------------------------- | ---------------: | -----------------: | ---------: | --------: | ---------------------: | ----------------------: |
| create_and_layout_grid                    | Rows=1000, Columns=12              |       292.886 us |         147.277 us |   2.129 ms |  1.496 ms |                   7.27 |                   10.16 |
| create_and_first_layout                   | Rows=1000, Columns=6, Layout=Fixed |       198.806 us |         123.576 us |   1.321 ms |  1.208 ms |                   6.64 |                    9.77 |
| create_and_first_layout                   | Rows=1000, Columns=6, Layout=Star  |       192.745 us |         149.930 us |   1.177 ms |  1.091 ms |                   6.11 |                    7.28 |
| vertical_small_scrolls                    | Rows=10000, Columns=12             |        57.708 us |          29.861 us | 106.773 us | 91.864 us |                   1.85 |                    3.08 |
| vertical_small_scrolls                    | Rows=100000, Columns=12            |        57.188 us |          29.760 us | 106.798 us | 93.790 us |                   1.87 |                    3.15 |
| vertical_row_scrolls                      | Rows=10000, Columns=12             |       101.359 us |          55.497 us | 416.686 us | 326.606 us |                  4.11 |                    5.89 |
| vertical_row_scrolls                      | Rows=100000, Columns=12            |        98.658 us |          55.994 us | 417.378 us | 330.876 us |                  4.23 |                    5.91 |
| vertical_jitter_scrolls                   | Rows=10000, Columns=12             |        77.763 us |          37.396 us | 524.680 us | 394.387 us |                  6.75 |                   10.55 |
| vertical_jitter_scrolls                   | Rows=100000, Columns=12            |        77.378 us |          37.295 us | 525.456 us | 391.548 us |                  6.79 |                   10.50 |
| forced_stationary_vertical_layouts        | Rows=10000, Columns=12             |        58.590 us |          30.707 us | 102.825 us | 102.303 us |                  1.75 |                    3.33 |
| horizontal_small_scrolls                  | Rows=1000, Columns=200             |        98.192 us |          31.020 us | 131.120 us | 86.179 us |                   1.34 |                    2.78 |
| horizontal_column_scrolls                 | Rows=1000, Columns=200             |        99.973 us |          98.115 us | 104.853 us |  1.052 ms |                   1.05 |                   10.73 |
| horizontal_far_column_scrolls             | Rows=1000, Columns=1000            |       247.793 us |          96.858 us | 131.180 us |  1.079 ms |                   0.53 |                   11.14 |
| sort_thousand_rows_with_frame             | Rows=1000, Columns=2               |        83.476 us |          51.066 us | 429.095 us | 395.530 us |                  5.14 |                    7.75 |
| collection_insert_remove_burst            | Rows=10000, Columns=12             |       551.598 us |         218.190 us |   1.522 ms |  1.188 ms |                   2.76 |                    5.45 |
| collection_insert_remove_burst            | Rows=100000, Columns=12            |       603.108 us |         241.184 us |   1.527 ms |  1.160 ms |                   2.53 |                    4.81 |
| collection_move_burst                     | Rows=10000, Columns=12             |       479.560 us |         185.359 us |   1.062 ms | 819.426 us |                  2.21 |                    4.42 |
| collection_move_burst                     | Rows=100000, Columns=12            |       539.216 us |         226.747 us |   1.202 ms |  1.005 ms |                   2.23 |                    4.43 |
| detach_reattach                           | Rows=10000, Columns=50             |       759.535 us |          86.395 us |   6.096 ms |  1.232 ms |                   8.03 |                   14.26 |
| sort_thousand_rows                        | Rows=1000, Columns=2               |        30.200 us |                n/a |   6.333 us |       n/a |                   0.21 |                     n/a |
| expand_collapse_thousand_rows             | Rows=1000, Columns=2               |         3.682 us |                n/a |   2.904 us |       n/a |                   0.79 |                     n/a |
| expand_collapse_thousand_rows_with_frames | Rows=1000, Columns=2               |        38.897 us |          33.695 us | 584.783 us | 581.266 us |                 15.03 |                   17.25 |

`invalidate_rows` dirtying the layout (the table above) against leaving it out (`--invalidate
none`), Edge only:

| Scenario                           | Parameters              | Edge table, layout | Edge table, none | Edge list, layout | Edge list, none |
| ---------------------------------- | ----------------------- | -----------------: | ---------------: | ----------------: | --------------: |
| vertical_row_scrolls               | Rows=10000, Columns=12  |         416.686 us |       396.311 us |        326.606 us |      311.346 us |
| vertical_row_scrolls               | Rows=100000, Columns=12 |         417.378 us |       396.982 us |        330.876 us |      306.703 us |
| forced_stationary_vertical_layouts | Rows=10000, Columns=12  |         102.825 us |        44.682 us |        102.303 us |       50.780 us |

What the tables say:

- **HultUI made the frame in less time in every grid scenario but one.**
  - **The table pair.** Apart from that one, Edge's table took 1.05 to 15 times the
    `TableView`'s time.
  - **The list pair.** Edge's list took 2.8 to 17 times the bare list's time.
  - **The one loss.** The 1,000-column far jump: Edge's table took 131 µs against the
    `TableView`'s 248. Both keep a cell for every column. Chromium paints only the cells in view,
    while the `TableView`'s frame walks every cell. This is the column-virtualization lead above.
- **Even a frame with nothing to do costs Edge 45–51 µs.** With `invalidate_rows` left out, a
  frame that changes nothing on screen took 45–51 µs, more than the bare list's whole frame with
  a forced layout (31 µs). Dirtying the layout added 51–58 µs to that frame and 15–24 µs to a row
  scroll. Every Edge figure carries that fixed cost: style, layout, paint and the commit to the
  compositor run on every frame.
- **1-px scrolls: 1.3–1.9 times on the table, 2.8–3.2 on the list.** A 1-px scroll changes no
  rows; the compositor moves the content. Edge's frame was still 86–131 µs.
- **New rows: 4 to 10 times.** Row and jitter scrolls bring one or more new rows each frame. Each
  new row costs Edge style, layout and paint of its cells.
- **Building a grid: 6 to 10 times.** Edge creates the DOM nodes, then styles, lays out and paints
  them on the first frame: 1.1–2.1 ms against HultUI's 124–293 µs.
- **Edge's keyed rows do not beat HultUI's rebuild.** The insert/remove and move bursts were the
  `TableView`'s worst rows against FerroUI. Edge's table, which keeps its rows with their items,
  still took 2.2–2.8 times the `TableView`'s time.
- **Detach/reattach: 8 and 14 times.** Putting the grid back in the page restyles and lays out
  everything in it: 50 columns in Edge's table (6.1 ms).
- **Expand/collapse with frames: 15 and 17 times.** The web tree's rows are bound to their places,
  so each expand and each collapse rewrites the text of every row in view.
- **Edge's list jumps columns slowly.** The Edge list makes new cells on every column jump (1.05
  ms). Edge's table, which keeps every cell, scrolls the same 200 columns in 105 µs. In the DOM,
  keeping cells and letting the compositor scroll is the faster way. In HultUI the bare list's
  hand-made column virtualization is the faster way (98 µs).
- **The source-only rows compare JavaScript with .NET, not grids.**
  - **Sorting 1,000 rows.** V8 took 6.3 µs and the `TableView` model 30 µs. V8's sort finds runs
    already in order, and this scenario's rows arrive in order (descending), so it finishes in
    about one pass. `TableView.Sort` runs `Array.Sort` over an index array with a comparison
    closure (TableView.cs:326), with no check for input already in order. 30 µs for 1,000 rows is
    not a cost anyone sees.
  - **Flattening the tree.** Level: 2.9 against 3.7 µs.
- **With the waits.** Edge's frame loop adds 300–400 µs a frame between frames at this uncapped
  rate (`results/2026-11-25-web-merged.md`). That wait is neither the page's work nor the
  browser's, and it is not counted.

Caveats:

- **What each side counts.** Edge's figures are its main thread only. Rasterization and
  composition run on other threads and in the GPU process, and are not counted. HultUI's
  record-only frame stops before rasterization too, but HultUI does all its work on one thread.
  Both columns are "making the frame". The real windows below count everything.
- **Hand-written grids, not a library.** The grids are plain DOM, tuned three ways (see "The
  grids"). A grid library (AG Grid, a React table) adds its own framework's work on top.
- **One browser engine.** Edge is Chromium. Firefox and Safari were not measured.
- **A slow clock on still frames.** The still frames (`forced_stationary_vertical_layouts`) ran at
  about 57 a second, with idle gaps between them. Idle gaps may let the CPU slow down and the
  caches cool, which can make those frames read high.

### Where Edge's frame time goes

`--browser-trace` runs one benchmark under Chromium's tracing and sums each event's own time
(its time less its children's) on the renderer's main thread. Three benchmarks were traced on
2026-11-26; the output is in `results/2026-11-26-web-traces.txt`. Tracing adds its own cost: the
Edge list's row scroll read 450 µs a frame traced against 327 untraced. Read the shares, not the
times.

The Edge list's row scroll, 485 µs a frame traced, by stage:

| Stage | Trace events | µs a frame | Share |
|---|---|---:|---:|
| Working out the compositor's layers | `PaintArtifactCompositor::Update`, `LayerTreeHost::DoUpdateLayers` | 153 | 32 % |
| Layout | `LocalFrameView::performLayout`, `Layout` | 62 | 13 % |
| The grid's script | `FunctionCall`, `v8.callFunction` | 40 | 8 % |
| Paint into display lists | `Paint`, `Blink.Paint.UpdateTime` | 36 | 7.5 % |
| Frame scheduling | `ProxyMain::BeginMainFrame`, `LocalFrameView::ScheduleAnimation`, `MessagePort::Accept` | 34 | 7 % |
| Pre-paint (the compositor's transform, clip and scroll trees) | `Blink.PrePaint.UpdateTime` | 23 | 5 % |
| Style | `Document::recalcStyle`, `Document::updateStyle` | 17 | 3.5 % |
| Text shaping | `InlineNode::ShapeTextIncludingFirstLine` | 16 | 3 % |
| Events below the 15 largest | | 104 | 21 % |

What the traces say:

- **A third of Edge's frame is work HultUI does not have.** Chromium splits the page into
  compositor layers, so that another thread can scroll and animate it while the main thread is
  busy, and so that it can rasterize a layer once and reuse it. It works the layers out again on
  every frame that paints. Untraced, that is about 100 µs, nearly twice the bare list's whole
  frame (55 µs). HultUI paints the window into one recording and has no layers to work out.
- **Every frame pays a fixed cost.** The 1-px scroll brings no new rows: layout took 4 µs of its
  168 traced. Scheduling (`BeginMainFrame`, rAF dispatch, the message) took about 20 % of that
  frame and the layer work about 16 %. This is the 45–51 µs that a still frame costs Edge.
- **Script is a small share.** The grid's JavaScript was 8 % of the row scroll and 14 % of the
  1-px scroll. Faster script would hardly change Edge's figures.
- **Building the table pays for generality.** Layout 21 %, paint 17 %, script (DOM creation
  through V8's bindings) 15 %, building the layout tree 6 %, style 5 %, text shaping 4 %. Each cell
  is an element and a text node, each with a full computed style, a layout object and display
  items. Each cell's text is laid out as a general inline paragraph with line breaking. A HultUI
  cell is one element with a text leaf, laid out by a small set of flex and grid rules, and
  measured once per width.
- **The real windows add the rest of Chromium's pipeline.** Each frame is committed to the
  compositor thread, sent to the GPU process, rasterized into tiles and composited. HultUI draws
  into its window in one process. That is where most of the 4.4–6.6 times GPU time comes from.

Where Chromium's design pays off, and these benchmarks do not show it:

- **Scrolling by wheel or touch.** Chromium can scroll on the compositor thread with no
  main-thread work at all. These benchmarks scroll from script, so every frame runs the main
  thread. A virtualized grid still needs the main thread for its new rows, or blank areas show
  while it catches up.
- **Heavy pages that change little.** Rasterized tiles are cached and reused. A grid that changes
  rows every frame gets little from that.
- **Culling.** Chromium paints only what is in view, which is why Edge's table won the
  1,000-column jump.

### Real windows: HultUI and Edge

- **When and where.** 2026-11-25, 14:41–15:07, on the machine above. Only the 2560×1440 monitor
  was attached, at 100 % and 200 Hz. Edge 158.0.4370.33.
- **What ran.** HultUI's `TableView` and bare `VirtualList` table, and the Edge table and Edge
  list. Each ran at 800×500 (12 columns) and 2560×1440 (26 columns), scrolling 1 px or 24 px a
  frame through 10,000 rows. That makes 16 configurations of 1,200 warm-up frames and 3,000
  measured frames each. There were three rounds, each running every configuration once in turn,
  and the tables show the median of the three.
- **As in the run above, with these differences.**
  - **One monitor.** Every window was set topmost (without focus), so nothing covered it.
  - **The pointer** rested below the windows, at (2550, 1430).
  - **Windows kept the large windows to the screen's height.** Both frameworks' 2560×1440 windows
    got a 2560×1421 client area, alike.
  - **Edge's window.** The sample placed it so that the page's viewport (Chromium's content
    window, checked against the page's own `innerWidth` and `innerHeight`) was exactly the
    size, at the same place as HultUI's. Its title bar is above that.
  - **The lock.** The run held plan 17's desktop lock (`Global\HultUI-r19-desktop`), so no
    guarded measurement of the performance loop ran at the same time.
- **Edge's processes.**
  - **Which.** The driver named Edge's processes (8–10) before `START`, and each one Edge started
    during a run (2 in each 800×500 run).
  - **Exits.** A process that exited kept its last reading.
  - **Spawning.** Edge starts and ends processes as it likes. The status column of `runs.csv`
    records each change.
- **Checked.**
  - All 48 runs printed `START` and `END`, exited cleanly and had the exact client area.
  - The captures show every grid (`results/realwindow-2026-11-25/*.png`). Edge's captures
    include its title bar: Edge draws it inside its client area, above the page.
  - The first run of the series (HultUI's `TableView`, 800×500, 1 px) again started sampling after
    `START`, and read 1.50 ms against 0.47 and 0.51 in the other rounds; the median leaves it out.
- **A first series was discarded.** An earlier series the same afternoon printed Edge's
  processes only after `START`: the driver waited for the page's size too long. That series'
  Edge readings at `START` were extrapolated. The driver was fixed and every configuration run
  again.

CPU time per frame in ms, the median of three runs, all processes of each. Every configuration
ran at 198.5–200 fps.

| Size, scroll a frame | HultUI TableView | HultUI VirtualList | Edge table | Edge list | Edge table / TableView | Edge list / VirtualList |
| -------------------- | ---------------: | -----------------: | ---------: | --------: | ---------------------: | ----------------------: |
| 800×500, 1 px        |             0.51 |               0.39 |       1.43 |      1.38 |                    2.8 |                     3.5 |
| 800×500, 24 px       |             0.70 |               0.62 |       1.75 |      1.70 |                    2.5 |                     2.8 |
| 2560×1440, 1 px      |             1.81 |               1.39 |       4.00 |      3.96 |                    2.2 |                     2.8 |
| 2560×1440, 24 px     |             2.00 |               1.43 |       5.20 |      5.16 |                    2.6 |                     3.6 |

GPU time per frame in ms, the same runs:

| Size, scroll a frame | HultUI TableView | HultUI VirtualList | Edge table | Edge list | Edge table / TableView | Edge list / VirtualList |
| -------------------- | ---------------: | -----------------: | ---------: | --------: | ---------------------: | ----------------------: |
| 800×500, 1 px        |            0.043 |              0.041 |      0.208 |     0.208 |                    4.8 |                     5.1 |
| 800×500, 24 px       |            0.048 |              0.047 |      0.219 |     0.207 |                    4.6 |                     4.4 |
| 2560×1440, 1 px      |            0.166 |              0.168 |      1.093 |     1.085 |                    6.6 |                     6.5 |
| 2560×1440, 24 px     |            0.189 |              0.177 |      1.128 |     1.086 |                    6.0 |                     6.1 |

Raw runs: `results/realwindow-2026-11-25/` (`runs.csv`, `summary.md`, `run.log`, the captures and
each run's output).

What the tables say:

- **HultUI used less CPU and GPU time per frame in every configuration.** Both sides kept the
  display's 200 fps. Edge used 2.2–3.6 times HultUI's CPU time and 4.4–6.6 times its GPU time.
- **Edge's two grids cost the same in a real window.** Headless, the Edge list's frame took
  14–34 % less than the table's on scrolls. In a real window they differ by 1–4 %. The part both
  share outweighs the difference: the browser process, the compositor, rasterization, the GPU
  process and the messages between them.
- **The real-window ratios are as large as the headless ones, or larger.** A 1-px scroll at
  800×500: headless 1.85 (table) and 3.1 (list), real windows 2.8 and 3.5. The work after
  Edge's main thread costs Edge more than rasterizing and presenting costs HultUI.
- **Edge's GPU time grows with the window.** It went from 0.21 ms at 800×500 to 1.1 ms at
  2560×1440, HultUI's from 0.04 to 0.17 ms. Edge's GPU work includes rasterizing the page and
  compositing its layers into the window. HultUI draws its frame into the window directly.
