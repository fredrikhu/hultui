# Charts

How to draw a chart in a HultUI app: bars, lines, scatter plots, histograms, sparklines and
flame graphs. The design and the reasons behind it are in [design/CHARTS.md](design/CHARTS.md);
this page is the consumer's view.

```csharp
using HultUI.Charts;   // Chart, the chart elements, NumberAxis, TimeAxis, CategoryAxis, ChartTheme, ChartStyle
```

## Package

| Package | What it is |
|---|---|
| `HultUI.Charts` | Six chart kinds, three axis kinds, a theme extension. References `HultUI.Core` and nothing else. NativeAOT-clean. |

An app that draws no charts references nothing and pays nothing. **First published
with 0.1.0-preview.2:** until that release, reference `src/HultUI.Charts/HultUI.Charts.csproj`.

## The shape

A chart is an element. Write it in a component's `Build()` like a `Text`, and it is rebuilt and
patched like one. It reads the app's own rows through selectors; nothing is copied into chart
types.

```csharp
public override Element Build() =>
    Chart.Bars(Benchmarks)                          // the app's IReadOnlyList<Benchmark>
        .Label(b => b.Name)
        .Value(b => b.MeanNs, error: b => b.ErrorNs)
        .Axis(NumberAxis.Duration().Title("Mean time"))
        .Selected(Selected.Value)                    // the app keeps the selection
        .OnSelect(b => Selected.Value = b)           // and the chart hands it back
        .FlexGrow(1);
```

- **The data and the selection are the app's.** `Selected(...)` says what is selected, and
  `OnSelect(...)` is called with what a click or Enter picks. A chart that is never given
  `Selected` never shows a selection.
- **The chart keeps only what is transient:** the hovered point, the keyboard's point, the open
  tooltip, and a flame graph's zoom. They survive a rebuild.
- **Selectors run when the chart lays out,** once per data. A resize reads none.

Every chart kind starts from `Chart`:

| Builder | Element | Draws |
|---|---|---|
| `Chart.Bars(rows)` | `BarChartElement<T>` | Horizontal bars, one per row, with error bars, groups, a second value, diverging bars |
| `Chart.Line(points)` | `LineChartElement<T>` | One or more lines over a number or time axis |
| `Chart.Scatter(points)` | `ScatterChartElement<T>` | One or more series of marked points |
| `Chart.Histogram(values)` | `HistogramElement` | Values counted into bins, as vertical bars |
| `Chart.Flame(root, children)` | `FlameGraphElement<T>` | A call tree as an icicle, zoomable |
| `Chart.Sparkline(values)` | `SparklineElement` | A small line with no axes, for a list row |

## Axes

Axes are immutable values: each method returns a new axis.

| Axis | Presets and options |
|---|---|
| `NumberAxis` | `Linear()`, `Log()`, `Duration()` (ns to s), `Bytes()` (B to GB, 1,024-based), `Ratio()` (log, "×"), `Percent()`. Then `.Title(...)`, `.Range(min, max)`, `.Logarithmic()`, `.Culture(...)` |
| `TimeAxis` | `Auto()` (local time). Then `.InZone(zone)`, `.Title(...)`, `.Range(from, to)`, `.Culture(...)` |
| `CategoryAxis` | A bar chart's labels: `Auto()`, `.Title(...)`, `.Width(px)` for the label column |

- **Values are in the axis's base unit.** `Duration()` takes nanoseconds and `Bytes()` takes
  bytes. Ticks share one unit ("0.25 µs", "0.50 µs"); a single value picks its own, to three
  significant digits ("1.24 µs ± 0.03 µs").
- **A number axis is padded to the next tick,** and a bar chart's starts at zero. A time axis is
  not padded: its ticks are the calendar steps inside the data.
- **`.Range(min, max)` fixes the range,** so two charts side by side share a scale.
- **`.Logarithmic()`** puts a unit preset on a log scale: `NumberAxis.Duration().Logarithmic()`.
  On a log axis, values at or below zero are left out.
- **Numbers are written in the current culture,** or in the axis's `.Culture(...)`. Units are the
  international symbols in every language.
- **Formatting a value yourself:** `axis.FormatValue(value)` and `FormatValue(value, error)` give
  the same text the chart shows.

## Bars

```csharp
// Ratios around 1: faster bars point left, slower right, coloured by the change.
Chart.Bars(rows)
    .Label(r => r.Name)
    .Value(r => r.Ratio)
    .Axis(NumberAxis.Ratio().Title("Current ÷ base"))
    .Baseline(1)
    .Mark(r => r.Ratio < 0.95 ? Change.Faster : r.Ratio > 1.05 ? Change.Slower : Change.None)
    .Group(r => r.Type)          // a heading wherever the group changes: sort by group first
    .ShowValues();               // each bar's value at its end
```

- **`Value2(value, axis)`** adds a second plot to the right with its own axis: a benchmark's
  allocations beside its time.
- **Bars are horizontal only.** The chart's height comes from its rows (`ChartTheme.BarBand`, 24
  px each, plus group headings), so a long chart belongs in a `ScrollView`; the arrow keys
  scroll the current bar into view.
- **Long labels end in an ellipsis** and show whole in the tooltip. `Categories(CategoryAxis.Auto().Width(240))`
  gives them more room.

## Lines and scatter plots

Both share one base: series, axes, reference lines, keys and hover.

```csharp
Chart.Line(history)
    .SeriesName("Mean")
    .X(p => p.When, TimeAxis.Auto())                         // double, DateTime or DateTimeOffset
    .Y(p => p.MeanNs, NumberAxis.Duration().Title("Mean"))
    .Series("Median", medians)                                // more series: next colour and marker
    .Rule(16_700_000, "60 Hz")                                // a dashed line across, labelled
    .ShowPoints()                                             // a marker on every point
    .FromZero();                                              // y from zero: size, not change

Chart.Scatter(frames)
    .X(f => f.AtNs, NumberAxis.Duration().Title("Since start"))
    .Y(f => f.TotalNs, NumberAxis.Duration().Title("Frame time"))
    .PointSize(4f);
```

- **Every series uses the same selectors**, so its points must be the same type as the first.
- **Many points are fine.** A line over more than four points per device-pixel column is drawn
  through each column's first, lowest, highest and last point, which is the same picture. A
  100,000-point line resizes in about 2 ms. A scatter chart draws one marker per few pixels.
  Hover, the keys and screen readers still have every point.
- **A rule's label** is the value when you give none: `.Rule(p95)` reads "16.2 ms".
- **Non-finite values** (`NaN`, infinity) break a line and are never hovered or read out.
- **`.Area()`** fills lightly under each line.

## Histograms

```csharp
Chart.Histogram(samples)                     // IReadOnlyList<double>, or (rows, r => r.Value)
    .Axis(NumberAxis.Duration().Title("Time per operation"))
    .Rule(mean, "mean")
    .Rule(median, "median")
    .Noun("measurement", "measurements")     // "1.20 µs to 1.30 µs: 5 measurements (50 %)"
    .CountTitle("Measurements");
```

- **Bins have round edges** (1, 2, 2.5 or 5 × 10ⁿ wide). Their count follows the
  Freedman–Diaconis rule, between 5 and 50. `Bins(n)` asks for about `n`: the width is rounded,
  so the count can be one or two off. `BinList` gives the bins as drawn.
- **`Selected` and `OnSelect` take a `HistogramBin`** (`Start`, `End`, `Count`), not a value.

## Flame graphs

```csharp
Chart.Flame(profile.Root, n => n.Children)
    .Label(n => n.Name)
    .Weight(n => n.TotalNs, self: n => n.SelfNs)   // without self: total less the callees'
    .Units(NumberAxis.Duration())                  // without units, tooltips give shares only
    .ColorBy(n => n.Module)                        // one hue per key, in the order keys appear
    .Highlight(search)                             // frames whose name contains it stay in colour
    .Selected(frame)                               // the view zooms to the selected frame
    .OnSelect(n => frame = n);
```

- **Selecting a frame zooms to it** in about 250 ms. Its callers stay across the top, faded,
  as a breadcrumb: a click on one zooms out to it, and Backspace goes out one level.
  It jumps instead for a user who asked the desktop for less motion; `ReducedMotion()` makes it jump
  for everyone, and `ReducedMotion(false)` for no one.
- **Keys:** Up the caller, Down the heaviest callee, Left and Right the next frame at the same
  level, Home the root, End down the heaviest path to its end.
- **The tree is read once per tree.** A rebuild with the same root keeps the zoom; a new root
  starts zoomed out, or at its selection. Without `Weight`, each leaf weighs one (a count of
  stacks).
- **`HighlightMatches`** gives how many frames match and the share of the root they cover, for
  a "12 frames, 34 %" line beside the search box.
- **Height:** one `FlameRowHeight` (20 px) per level. A deep tree belongs in a `ScrollView`; the
  flame graph draws only the rows inside the clip.
- **Pointer:** where no frame is drawn under it, the nearest one is taken, up to 24 × 24 px round a frame's centre,
  so a frame a few pixels wide can be hit. Rows lie on each other, so a frame between two others has its 20 px.
  The arrow keys reach every frame, and `FlameRowHeight` makes the rows higher.

## Sparklines

```csharp
Chart.Sparkline(b.History, p => p.MeanNs)
    .Axis(NumberAxis.Duration())   // how the summary formats values
    .Noun("runs")                  // "12 runs, from 1.31 µs to 1.24 µs, lowest 1.20 µs, highest 1.35 µs"
    .Size(80, 18);
```

A sparkline has no axes, no tab stop and no items. A screen reader reads it as one picture
named by its summary.

## Keyboard, hover and screen readers

- **One tab stop per chart.** The arrow keys move between points: Up and Down between bars, Left
  and Right along a line (Up and Down to the next series at the nearest x), Left and Right between
  bins. Home and End go to the ends. Enter selects.
- **Hover** highlights the bar or bin under the pointer, or the nearest point within 16 px, and
  opens a tooltip that follows it. Each arrow key opens it too, and Escape closes it, wherever the
  focus is. While a menu is open, or a popover on the chart, it shows none, so Escape closes that.
- **The pointer can go onto the tooltip**, which then stays, so it can be read with a magnifier (WCAG 1.4.13).
  It opens beside a pointer that goes down a bar chart or a flame graph, and above or below a point elsewhere,
  so going from one point to the next does not meet it. A click on it is for the point under it.
- **Screen readers** get every point as a list item ("Parse, 1.24 µs ± 0.03 µs"), read lazily,
  so 100,000 points cost nothing until asked for. A flame graph publishes only the path from the
  root to the current frame and its callees. The chart's name and its axes' titles form its
  description.
- **The sentences are in the app's [language](LOCALIZATION.md)**, from `ChartStrings`. `Noun` and the titles
  are the app's own words.
- **Name every chart.** Without `AccessibleName` a screen reader has only the description:

  ```csharp
  var chart = Chart.Bars(rows).Label(r => r.Name).Value(r => r.MeanNs);
  chart.AccessibleName = "Mean time of each benchmark";
  ```

## Theming

`ChartTheme` is a theme extension, made from each colour scheme: an 8-colour series palette
checked for 3:1 contrast against the background, a marker shape per series (so colour is never
the only difference), and the change colours `Faster`, `Slower`, `Unchanged`.

- **One chart:** `.WithStyle(new ChartStyle { ... })`. Every `ChartStyle` value is nullable, and
  null keeps the theme's.
- **Every chart:** `ChartTheme` has no nullable values, so `new ChartTheme { ... }` would replace
  the scheme's colours with fixed light-theme ones. Start from the scheme's instead:

  ```csharp
  app.Theme = Theme.Dark.With(ChartTheme.CreateDefault(Theme.Dark)
      .Resolve(new ChartStyle { Faster = brandGreen, BarBand = 28 }));
  ```

## Traps

**A chart is laid out when it is drawn.** Points, ticks and label widths come from the frame's
render context, so before the first frame they are estimates. A headless test that reads
`HoveredPoint` or a tooltip pumps a frame first.

**`Name` is the element's own.** The flame graph's frame-name selector is `Label`, as on bars.

**The selection is found with `Equals`.** A row that is a record matches an equal one. A plain
class matches only the same object, so a rebuild that makes new row objects must pick the
selection from the new ones, or nothing is ringed. Tempo keeps the selected row's key and looks
the row up in each rebuild:

```csharp
.Selected(rows.FirstOrDefault(r => r.Key == selectedKey))
.OnSelect(r => selectedKey = r.Key)
```

**Series share one point type.** `.Series(name, points)` takes points of the chart's `T`, read
through the same `X` and `Y` selectors. Points of another shape need a common type first.

**A redraw of a big scatter chart is not free.** Finding the hovered point among 100,000 takes
0.07 ms, but each change of the hovered point redraws every marker: about 49 ms on the CPU
renderer (the perf suite's `charts/scatter 100,000 hover`).

## Testing

Charts work in a [headless session](HEADLESS.md) like any element. They expose what a test needs
to check:

| Element | What to read |
|---|---|
| Every chart with points | `HoveredPoint`, `CurrentPoint`, `TooltipPoint`, `TooltipLabel` |
| `BarChartElement<T>` | `Rows` |
| Line and scatter | `Rules` |
| `HistogramElement` | `BinList`, `Rules` |
| `FlameGraphElement<T>` | `FrameCount`, `Levels`, `ZoomedFrame`, `View` (the shown part of the root, mid-tween too), `HighlightMatches` |
| `SparklineElement` | `Data`, `Summary()` |

```csharp
window.MoveMouse(x, y);
session.PumpFrames(2);
Assert.Equal("Parse, 1.24 µs ± 0.03 µs", chart.TooltipLabel);
```

Disable test parallelization in a test assembly that mounts charts, as for any headless test:
a session binds process-wide state ([HEADLESS.md](HEADLESS.md)).

**Not built:** vertical bars and a legend for the flame graph's hues. Pie charts, gauges, stacked
areas and 3D are out of scope: nothing needs them yet.
