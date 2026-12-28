# HultUI.Charts — design note

**Status (2026-12-21): approved by the user, with the recommended answers (§10). Built: Charts I
(plan 23 step 4, §11) and Charts II (step 5, §12).** How to use it is
[docs/CHARTS.md](../CHARTS.md); this note keeps the design and the reasons.
A new opt-in package, `HultUI.Charts`, like `HultUI.Syntax`: nothing in the framework depends on
it. It draws with the canvas additions in `docs/design/CANVAS-PATHS.md`. Its first user is Tempo
(plan 23 §1.2), so this note is cut to what Tempo needs, in the order plan 23 §7 builds it.

## 1. What Tempo needs from it

| Tempo view | Chart | Build step |
|---|---|---|
| Overview: one bar per benchmark, mean ± error, allocations | horizontal bar chart with error bars, grouped | Charts I |
| Compare two runs | diverging bar chart of ratios around 1.0, marked changes | Charts I |
| History of one benchmark across files | line chart, points marked | Charts I |
| A benchmark in a list row | sparkline | Charts I |
| Distribution of one benchmark's measurements | histogram | Charts II |
| Hot paths | flame graph (icicle), click to zoom | Charts II |
| Frame times (`HULTUI_FRAME_TIMES`) | line or scatter of 10,000–100,000 points with percentile lines | Charts II |

Pie charts, gauges, stacked areas, candlesticks, maps and 3D are out: nothing needs them yet.

## 2. The shape: elements built in `Build()`

A chart is an element, written in a component's `Build()` like a `Text` or a `TableView` body,
and reconciled like any element. The element keeps only what is transient: the hovered point, a
tooltip, the flame graph's zoom. What the app cares about (the selection, the data) stays in the
app and comes back through callbacks, as with `Slider` and `Dropdown`.

```csharp
// Overview: horizontal bars with error bars, a duration axis.
Chart.Bars(run.Benchmarks)
    .Label(b => b.DisplayName)
    .Value(b => b.MeanNs, error: b => b.ErrorNs)
    .Axis(NumberAxis.Duration())                 // ns, µs, ms, s ticks
    .Group(b => b.Type)                          // a heading and a gap per type
    .Selected(Selected)
    .OnSelect(b => Selected = b)
    .FlexGrow(1)

// Compare: ratios around 1.0, changes marked.
Chart.Bars(comparison.Rows)
    .Label(r => r.Name)
    .Value(r => r.Ratio)
    .Baseline(1.0)
    .Axis(NumberAxis.Ratio())                    // 0.5×, 1×, 2×, log scale
    .Mark(r => r.Change)                         // Faster, Slower, None: theme colours

// History: one benchmark over many files.
Chart.Line(history)
    .X(p => p.When, TimeAxis.Auto())
    .Y(p => p.MeanNs, NumberAxis.Duration())
    .Points(true)

// In a list row.
Chart.Sparkline(b.History, p => p.MeanNs).Size(80, 18)

// Hot paths.
Chart.Flame(profile.Root)
    .Name(n => n.Frame.Name)
    .Weight(n => n.Total, self: n => n.Self)
    .ColorBy(n => n.Frame.Module)
    .OnSelect(n => SelectedFrame = n)
```

- **Generic over the app's own rows** with selectors, as `TableView<T>` columns are. No copying
  into chart-specific types; the selectors run when the chart lays out.
- **One builder per chart kind** (`Chart.Bars`, `Chart.Line`, `Chart.Scatter`,
  `Chart.Sparkline`, `Chart.Histogram`, `Chart.Flame`), each returning its element type.
- **Several series** in one chart: `.Series(...)` repeated on line and scatter charts; a bar
  chart's groups and a second value (`.Value2(...)`) cover Tempo's "mean and allocations".

## 3. Axes

- **`NumberAxis`:** linear or log, ticks at "nice" steps (1, 2, 2.5, 5 × 10ⁿ), a formatter.
  Presets: `Duration()` (ns → s, one unit per axis, chosen from the range), `Bytes()` (B → GB,
  1024-based), `Ratio()` (log, "×" suffix), `Percent()`.
- **`TimeAxis`:** ticks at calendar steps (seconds to years), local time, culture-formatted.
- **`CategoryAxis`:** the bars' labels; long labels end in an ellipsis and show whole in the
  tooltip.
- **Range:** from the data, padded to the next tick, starting at zero for bars. `.Range(min, max)`
  fixes it, so two charts side by side can share a scale.

## 4. Drawing

- Each chart is a `CanvasElement` subclass drawing through `ICanvasDrawingContext`: bars and grid
  as rectangles and dashed lines, series as retained `CanvasPath`s rebuilt only when the data or
  the size changes, text through `DrawTextLine` in the theme's style.
- **Many points:** a line series over more points than pixel columns is reduced per column to
  first, min, max and last (the M4 rule), which draws the same picture. 100,000 frame times draw
  as about 4 × the chart's width in points.
- **The flame graph** draws only frames at least 1 device pixel wide, and labels only frames
  wide enough for three characters and an ellipsis. Frames are laid out once per profile and
  zoom; drawing is culled to the visible depth range.

## 5. Interaction

- **Hover:** the nearest bar or point (the series path's `DistanceTo` for lines) is highlighted,
  and a tooltip (`Popover`) shows its label, value and error.
- **Selection:** click or Enter selects and calls `OnSelect`; `.Selected(item)` draws it selected.
- **Keyboard:** the chart is one tab stop. Arrow keys move between points (bars: up and down;
  lines: left and right; flame graph: up to the caller, down to the heaviest child, left and right
  to siblings), Home and End go to the ends, Enter selects.
- **Flame graph zoom:** selecting a frame tweens the x range to that frame (about 250 ms,
  `Animate.Value`); Backspace or the breadcrumb goes back out. A search (the Core `FindBar`)
  highlights matching frames and dims the rest.
- **Reduced motion:** a chart option that skips tweens (plan 23 §2). Not set, it follows the desktop
  (plan 25, step 2.8).

## 6. Accessibility

A chart without this is one unlabelled picture to a screen reader.

- **Bar, line, scatter, histogram:** the chart element implements `IAccessibleItemSource`, so
  every point is published as a list item ("JsonSerialize, 1.24 µs, ± 0.03 µs"), the keyboard's
  current point is the focused item, and the chart's name and its axes' titles form its
  description. Points are read lazily by index, so 10,000 points cost nothing until asked for.
- **Sparkline:** no items. Its description is a summary ("12 runs, from 1.31 µs to 1.24 µs,
  latest 1.24 µs").
- **Flame graph:** the frames on the path from the root to the current frame, plus that frame's
  children, published as items with their depth ("ParseValue, level 5, 34 % total, 12 % self").
  The full tree is Tempo's call tree (`TreeView<T>`), which is accessible already.

## 7. Theming

`ChartTheme : IThemeExtension<ChartTheme>`, created from each scheme as `DropdownTheme` is, with
`Resolve(ChartStyle?)` for per-chart overrides:

- **Series palette:** 8 categorical colours, checked for 3:1 contrast against the chart background
  in all 11 schemes (light ones invert the ramp). Each series also gets a marker shape, so colour
  is never the only difference.
- **Change colours:** faster, slower, unchanged (green, red, neutral by default, overridable).
- **Axis, grid, text:** colours, font size, grid line dashes.
- **Flame graph:** a hue per module and a lightness per depth, or one colour scaled by self time.

## 8. Package and tests

- **`src/HultUI.Charts`**, referencing `HultUI.Core` only, packed like the other satellites (29 →
  30 packages); `tests/HultUI.Charts.Tests`.
- **Unit tests:** tick steps and formats for each axis preset (ns to s, B to GB, log ratios, time
  ranges from seconds to years), the M4 reduction (same minima and maxima), flame graph layout
  (widths sum to the parent's, sub-pixel frames dropped).
- **Headless tests:** hover and tooltip, keyboard movement, selection callbacks, the item source's
  labels; golden images of each chart at 1.0 and 1.5 scale in a light and a dark scheme.
- **Perf suite:** a 100,000-point line chart resized, and a 50,000-frame flame graph zoomed.

## 9. Size

- **Charts I** (axes, bar, line, sparkline, theming, accessibility): **L**.
- **Charts II** (histogram, scatter, flame graph, many points): **L**.

## 10. Decisions (the user, 2026-12-19)

1. **Charts are elements built in `Build()`** (§2), not stateful objects the app keeps as
   `TableView<T>` is. Nothing in a chart is the app's to save except the selection, which
   `OnSelect` hands back.
2. **The flame graph is in `HultUI.Charts`,** sharing axes, theming, tooltips and the item source
   with the rest.
3. **A fixed palette of 8** categorical colours per scheme, each with a marker shape.
4. **Names:** `Chart.Bars`, `Chart.Line`, `Chart.Scatter`, `Chart.Sparkline`, `Chart.Histogram`,
   `Chart.Flame`; `NumberAxis`, `TimeAxis`, `CategoryAxis`; `ChartTheme`, `ChartStyle`.

## 11. As built: Charts I (2026-12-20)

`src/HultUI.Charts`, `tests/HultUI.Charts.Tests` (75 tests, run one at a time: see below). Not packed yet: `IsPackable` is false
until step 8, because `nuget.yml` packs every `src/` project.

- **Axes.** `NumberAxis` (`Linear`, `Log`, `Duration`, `Bytes`, `Ratio`, `Percent`), `TimeAxis`
  and `CategoryAxis`, immutable, with `Title`, `Range` and `Culture`. `Fit` gives an `AxisScale`
  (range, ticks, `Fraction`, `Position`, `ValueAt`). A linear axis labels every tick in one unit
  chosen from the range ("0.25 µs", "0.50 µs"); `FormatValue` picks the value's own unit, to three
  significant digits, and an error in the value's unit ("1.24 µs ± 0.03 µs"). Ratio is made even
  around 1 in log space: ticks at powers of two past a factor of 4, linear steps below it. A log
  axis under a decade also ticks linearly.
- **Time axes are not padded** to whole steps, as number axes are: a month step left a month of
  empty plot after the last run. Ticks are the calendar steps inside the data (seconds to years,
  two weeks among them); the first month tick says the year.
- **Elements.** `ChartElement` (one tab stop, hover, tooltip, click and Enter, the item source) and
  `BarChartElement<T>`, `LineChartElement<T>`, `SparklineElement`, built with `Chart.Bars`,
  `Chart.Line`, `Chart.Sparkline`. They patch like any element: the data, selectors and selection
  come from the rebuild, and the hovered and current points stay. Core gives `HultUI.Charts` its
  internals (`OnOwn`, `PatchFrom`, `MeasureContent`), as it does `HultUI.Terminal`.
- **Bars** are horizontal only; nothing needs vertical ones yet. `Group` draws a heading where the
  group changes, `Value2` a second plot with its own axis (allocations), `Baseline(1)` diverging
  bars, `Mark` the change colours, `ShowValues` the value at the bar's end. A bar chart measures
  its height from its rows, so a long one scrolls in a `ScrollView`, and the arrow keys scroll the
  current bar into view.
- **Lines** keep a `CanvasPath` per series, refilled when the data or the size changes. `Series`
  adds one; with two or more a legend shows marker and name. `Area`, `ShowPoints`, `FromZero`.
  No M4 reduction yet: that is Charts II, with the 100,000-point perf scenario.
- **The tooltip** is an overlay the chart opens itself (`IOverlayHost.ShowOverlay`, the window
  tooltip's look), not the window's element tooltip: that one is per element and opens below it,
  and a chart's follows the point. It shows at once on hover and on each arrow key.
- **Text is measured with the frame's render context,** never `TextMeasure`: that is the active
  window's, and two windows (or two test sessions on two threads) measuring through it broke
  `TextPipeline`. Asked before its first frame, a chart estimates label widths, and lays out again
  when it draws.
- **Theme.** The 8 base hues are moved toward black or white until each has 3:1 with the theme's
  background and surface; tests check every series and change colour in all 11 schemes and the
  built-in light and dark themes, and tick text at 4.5:1.
- **Tests.** Axis ticks and labels for every preset and culture; theme contrast; headless hover,
  tooltip, click, keys, group heights, a rebuild with fewer rows, scrolling into view, diverging
  labels, line keys across series, the sparkline's summary; golden images at 1 and 1.5 in light and
  dark (`Golden/charts-*.png`).
- **Added for Tempo (step 4c).** `NumberAxis.Logarithmic()` puts a unit axis on a log scale
  (each decade in its own unit; under a decade, linear steps in one). On a log axis the bar
  fit skips values at or below zero and error bars past zero. A diverging chart that shows values
  keeps room for them left of the plot as well as right. The tests run one at a time
  (`AssemblyInfo.cs`): a headless session binds process-wide state, and two side by side failed
  a Debug run with the cross-thread check.
- **Not yet:** vertical bars, the flame graph, histogram, scatter, M4, reduced motion (nothing
  animates yet), and the perf-suite scenarios. All but vertical bars are Charts II.

## 12. As built: Charts II (2026-12-20, plan 23 step 5a)

`Chart.Histogram`, `Chart.Scatter` and `Chart.Flame`, reference lines, the M4 reduction, and two
perf-suite scenarios; 92 tests in `tests/HultUI.Charts.Tests`, four more golden images
(`Golden/charts2-*.png`).

- **Line and scatter share one base,** `XYChartElement<TChart, T>`: series, axes, keys, hover,
  readers and `Rule(y, label)`, a dashed reference line the y axis reaches, labelled at the plot's
  right end and read in the chart's description. `LineChartElement<T>` joins the points,
  `ScatterChartElement<T>` marks them (`PointSize`). Values are read through the app's selectors
  once per data; a resize reads none.
- **Many points.** A series over four points a device-pixel column keeps each column's first,
  lowest, highest and last (M4), and is drawn as each column's span from its highest to its
  lowest point, reaching where the column before ended: the M4 picture as one unantialiased
  rectangle a column. On 100,000 frame times in the CPU raster, stroking the reduced zig-zag
  took 13.5 ms a frame (round joins; 10 ms with bevels), filling its outline with antialiasing
  8 ms, the rectangles 0.2 ms; the whole resize went from 15.6 ms to 1.9 ms. The columns are
  device pixels (`IDisplayScaleHost`): in layout pixels a 150 % window showed a staircase on
  every slope. A scatter chart draws one marker per few-pixel cell. Hover, the keys and readers
  keep every point.
- **The histogram** counts values into bins with round edges (1, 2, 2.5 or 5 × 10ⁿ wide), as
  many as Freedman and Diaconis's rule gives (twice the interquartile range over the cube root of
  the count) between 5 and 50, or about `Bins(n)`; the last bin keeps the value on its end edge.
  On a log axis bins are even in log space and values at or below zero are left out. A
  `Rule(value, label)` is a vertical line, each label on a row of its own above the plot (the mean
  and median sit close together). A bin reads "1.20 µs to 1.30 µs: 5 measurements (50 %)", the
  noun from `Noun(one, many)`.
- **The flame graph** (`FlameGraphElement<T>`) is an icicle over the app's own tree, read through
  a children selector and flattened once per tree, in preorder, so each level's frames are in x
  order and a binary search finds the first on screen. Widths are shares of the root's weight
  (`Weight(total, self)`; without it, a leaf weighs one); callees that outweigh their caller are
  scaled into it. It draws frames at least a device pixel wide and labels those wide enough for
  three characters and an ellipsis, skipping rows outside the clip, so it scrolls in a
  `ScrollView`. `ColorBy` gives each key (the module) a palette hue in the order keys appear,
  shaded a little per level; text is dark or white, whichever reads better on the fill.
  - **Zoom.** Selecting a frame (click, Enter, or the app's `Selected`) tweens the view to it in
    250 ms (`Animate.Value`, ease-out), or jumps with `ReducedMotion()`. Its callers stay across
    the top, faded, as the breadcrumb: a click on one goes out to it, and Backspace goes out one
    level. A key that reaches a frame outside the view zooms out to the frame holding both.
  - **Keys:** Up the caller, Down the heaviest callee, Left and Right the next frame at the same
    level (across callers), Home the root, End down the heaviest path to its end.
  - **Search:** `Highlight(text)` keeps the frames whose name contains it in colour and fades the
    rest; `HighlightMatches` gives the count and the share of the root they cover, a match inside a
    match counted once.
  - **Readers** are given the frames from the root to the current one, then its callees ("Parse,
    level 2, 45.0 ns total (56 %), 10.0 ns self (12 %)"), not all 50,000: the chart base now maps
    between points and published items (`ItemCount`, `ItemPoint`, `PointItem`), and lets a kind
    of chart move Home and End and take keys of its own.
  - **Rebuilds** keep the zoom for the same tree, and read the tree again only when a selector
    changed; a new tree starts zoomed out, or at its selection.
  - The builder's name selector is `Label`, as on bars: `Name` is the element's own.
- **Perf suite:** `charts/line 100,000 resize` (1.9 ms median on the desk, render) and
  `charts/flame 50,000 zoom` (0.6 ms), both with checks that `--verify` runs.
- **Tests run one at a time** (`AssemblyInfo.cs`, the same file as PR #95's): a headless session
  binds process-wide state, and two side by side failed a Debug run with the cross-thread check.
- **Not yet:** vertical bars (nothing needs them) and a legend for the flame graph's hues. A
  faster hover search on a scatter chart was on this list; step 8a measured it
  (`charts/scatter 100,000 hover`): the search over 100,000 points takes 0.07 ms, and drawing
  the chart again for the hovered point 49 ms on the CPU raster, the markers being redrawn. The
  search stays a scan; keeping the markers drawn between frames is the lever if Tempo needs one.

