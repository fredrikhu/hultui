# HultUI.Charts — design note

**Status (2026-12-18): draft for the user's approval.** Plan 23 §3.2, step 1. Nothing is built.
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
- **Reduced motion:** a chart option that skips tweens (plan 23 §2).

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

## 10. Questions for the user

1. **Elements built in `Build()`** (recommended, §2), or stateful chart objects the app keeps, as
   `TableView<T>` is? A table's sort and column widths are the app's to save; nothing in a chart
   is, except the selection, which `OnSelect` already hands back.
2. **The flame graph in `HultUI.Charts`** (recommended), or its own package? It shares axes,
   theming, tooltips and the item source with the rest.
3. **Fixed palette of 8** (recommended), or one generated from the scheme's accent?
4. **Names:** `Chart.Bars`, `Chart.Line`, `Chart.Scatter`, `Chart.Sparkline`, `Chart.Histogram`,
   `Chart.Flame`; `NumberAxis`, `TimeAxis`, `CategoryAxis`; `ChartTheme`, `ChartStyle`?
