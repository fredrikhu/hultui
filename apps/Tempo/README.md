# Tempo

A quick look at benchmark results: open a run, see one bar per benchmark; open two, see what
got faster or slower, and only where the change is real. App #6, built for plan 23
([docs/plans/23-diagrams-charts-and-two-apps.md](../../docs/plans/23-diagrams-charts-and-two-apps.md))
on the new `HultUI.Charts`.

```bash
dotnet run --project apps/Tempo/Tempo -- samples/HultUI.Samples.PerfSuite/captures
```

## What it reads

- **BenchmarkDotNet** JSON reports (`*-report-full.json`, `-full-compressed`, `-default`,
  `-brief`), or a whole `BenchmarkDotNet.Artifacts` folder, which is read as one run: the
  fullest report of each class.
- **HultUI perf-suite captures** (`samples/HultUI.Samples.PerfSuite/captures/*.json`), one run
  each. The probe captures, whose results are named measurements rather than scenarios, are
  listed as not read, with the reason.
- **Speedscope profiles**, **traces** (`.nettrace`) and **`HULTUI_FRAME_TIMES` files** are read
  (plan 23 step 5b), and a benchmark knows its profiles from their names. The window does not
  show them yet: each is listed as read but not shown until the views of step 5c.

Open files with Ctrl+O, a folder with Ctrl+Shift+O, or drop either on the window. Paths on the
command line open too, and a second launch (a file opened from Explorer) hands its paths to the
window already open. A file that cannot be read is listed under the runs with why.

## The window

- **Runs**, down the side, oldest first. Up and Down walk them, Delete or Ctrl+W closes one,
  and a right-click offers the compare roles.
- **Overview**: the shown run's header (machine, runtime, configuration, commit, notes; a
  Debug build says so), then one bar per benchmark, with its confidence interval where the file
  has one and its allocations beside it. Group by type, parameters or job; sort by file order,
  name, time or allocations; filter by name. Times go on a log scale when they span more than a
  hundredfold, which a check box overrides.
- **Compare** (Ctrl+2): a base run and a current run, one bar per benchmark both have, current
  over base on a ratio scale around 1. A bar is coloured only when the rule calls the change
  real; the counts above say how many moved each way, each with its glyph (▲ slower, ▼ faster).
  "Changes only" leaves the rows that moved. The threshold (10 % unless changed) is remembered.
- **Details**, on the right: every number the file has for the selected bar (statistics,
  measurements as a sparkline, parameters, the perf suite's phases and metrics), and in the
  compare view why the rule said what it did.

### The compare rule

From `Tempo.Core/Comparing/RunComparer.cs` (plan 23 §10.5):

- **BenchmarkDotNet** runs with intervals on both sides: a change past the threshold *and*
  99.9 % intervals that do not overlap.
- **Perf-suite** captures: the minimum and the median both past the threshold, the same way, as
  the suite's own `--compare` decides; the tests check that Tempo and `--compare` agree row for
  row on real captures.
- Anything else: the headline time past the threshold, said to be unchecked.

Warnings say when the two runs differ in machine, runtime or configuration, or one is Debug.

Numbers are written in the invariant culture ("1.92 ms"), as BenchmarkDotNet and the perf suite
print them.

## Layout

- `Tempo.Core`: the readers, the one model (`BenchmarkRun`, `Benchmark`, `Statistics`; times in
  nanoseconds per operation), profiles (`Profiles/`: call trees, frame names) and frame times,
  and the compare rule. No UI and no packages; tested in `tests/Tempo.Tests`.
- `Tempo.NetTrace`: the `.nettrace` reader, on TraceEvent, kept apart so the package and its
  publish warnings stay out of the rest. `tests/Tempo.NetTrace.Smoke` publishes it with
  NativeAOT and reads a trace, in CI.
- `Tempo`: the window around it. `TempoApp` and its parts (runs, overview, compare, details).

Settings (last folder, theme, pane widths, threshold, window place) are in
`AppFolders.Config("Tempo")/settings.json`. Tempo does not remember which files were open.

## Tests

`tests/Tempo.Tests`: the readers and the compare rule on real files (where the profiles and the
frame-times file come from: `Data/Profiles/README.md`), and the window hosted headlessly (`TempoAppTests`): opening files, folders and drops, problems, the runs list's keys,
grouping, sorting, filtering, the compare view, the details pane and settings.

To look at it without a window, the `run-hultui-app` driver mounts it:

```bash
dotnet run .claude/skills/run-hultui-app/driver.cs -- --app tempo --out shots \
  --open samples/HultUI.Samples.PerfSuite/captures/2026-12-18-e7863bdf-whole-pixels-gpu-bitmaps-before.json \
  --open samples/HultUI.Samples.PerfSuite/captures/2026-12-18-e7863bdf-whole-pixels-gpu-bitmaps-after.json \
  'waitfor:Runs (2)' shot:overview 'click:@Compare 38' shot:compare
```

## Not yet

No installer or icon. Distributions, hot paths from profiles and frame-time timelines come in
plan 23 step 5c; history across many runs after that. The window does not take the trace reader
until then, so a `.nettrace` opened in it says it has none.
