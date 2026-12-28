# Diagrams, charts, and two apps that use them

**Status (2026-12-21): step 0 (spikes) done, step 1 (design notes) approved by the user, step 2
(Core paths, strokes and gradients) merged (PR #91, 445f8ee1), step 3 (the element transform)
merged (PR #92, ffe3d481). Step 4 (Charts I + Tempo shell) is built in three PRs: Charts I merged (PR #93, 354e9aba),
Tempo's readers merged (PR #94, 72096ae6, §4.3), and the Tempo app merged (PR #95, 5330ea9b,
§4.4). Step 5 is three PRs too: Charts II merged (PR #97, c9934078), Tempo's profile, trace and
frame-times readers merged (PR #98, 4bced32b, §4.5), and Tempo's hot-path, distribution and
frame-time views merged (PR #99, b452ec9f, §4.6). Step 6 is three PRs as well: Diagrams I merged
(PR #100, 6b98d853), Lattice's assembly reader merged (PR #101, 924fd91d, §4.7), and the Lattice
app merged (PR #106, landed with #107, §4.8). Step 7 is two PRs: Diagrams II in the surface merged
(PR #107, 5adc0769, DIAGRAMS.md §13), and Lattice using it is PR #108 (§4.9). Step 8's first
part, fixing what the apps found, merged (PR #109, 2d8b712f, §4.10). The user guides
(`docs/CHARTS.md`, `docs/DIAGRAMS.md`, PR #110) and the two packages' NuGet packaging (PR #111)
merged into #109's branch instead of main, and PR #113 brought both to main (3ca8f293). For the
release (8d) the apps' icons, installers and RPMs are PR #114; its tags wait on that.** The plan 17 session ended and its work is on
main (dd4d65d7), so §9's wait is over. The spikes (`spikes/ArchGraph`, `spikes/TraceRead`,
`spikes/LayoutCompare`) changed three things here: Core already has an element transform (§2,
§5.2), diagrams place their own containers and lay out a skeleton of the edges with MSAGL (§3.3),
and the trace reader route is settled (§4.2). The approved design notes:
`docs/design/CANVAS-PATHS.md`, `ELEMENT-TRANSFORM.md`, `CHARTS.md`, `DIAGRAMS.md`. Two new apps
drive two new opt-in packages:
- **Lattice** (working name): architecture diagrams of .NET projects. You pick what to include,
  mark namespaces as containers, drill down with a zoom animation, and collapse or expand
  containers with animations.
- **Tempo** (working name): a quick overview of .NET benchmark results, with drill-down into hot
  paths.

Each new public API gets a design note that the user approves before it is built (plan 20 §6,
decision 4).

**The user's answers (2026-12-17):**
- **Charts and diagrams are opt-in satellite packages** (`HultUI.Charts`, `HultUI.Diagrams`), like
  Syntax and Terminal. Core gets only general drawing and transform pieces that any app can use.
- **Lattice reads built assemblies** with `System.Reflection.Metadata`, not source through Roslyn.
- **Tempo opens four kinds of file:** BenchmarkDotNet JSON, `dotnet-trace` `.nettrace`, Speedscope
  JSON, and HultUI's own perf-suite output (PerfSuite `--json` captures and `HULTUI_FRAME_TIMES`
  CSV).
- **Tempo only opens files.** It does not start benchmark or trace runs.

## 1. What the apps need

### 1.1 Lattice
- Open a `.slnx`, `.sln` or `.csproj`, or a folder of DLLs.
- Choose what to include (projects, namespaces, types) in a tree with check boxes.
- Mark namespaces as **containers**. A namespace that is not marked folds into its nearest marked
  parent.
- Draw **edges** for type-to-type references, summed up to the level shown, with a count and a
  kind: inherits, implements, calls, creates, field or parameter type, attribute. Each kind can be
  filtered on its own.
- **Drill down** into a container: the view zooms onto its box, then shows its contents in detail.
  A breadcrumb trail leads back up, with the reverse animation.
- **Collapse or expand** a container in place. Its neighbours animate to their new positions.
- **Save a view** per solution: what is included, which namespaces are containers, and what is
  collapsed (`AppFolders` + `JsonFile<T>`).
- First real input: this repository's own `src/`, so HultUI diagrams itself.

### 1.2 Tempo
- Open files or a folder (`BenchmarkDotNet.Artifacts`, a PerfSuite `captures/` folder).
- **Overview:** one bar per benchmark (mean, with an error bar) and allocations, grouped by type,
  parameters or job, with sorting and filtering.
- **Compare two runs:** ratio bars, marking a change only when it is real. The rule is open
  (§10).
- **History:** a line chart of one benchmark across many result files.
- **Distribution:** a histogram of one benchmark's measurements.
- **Hot paths** from a trace:
  - a flame graph (icicle) where clicking a frame zooms to it, with animation;
  - a call tree (`TreeView`) with the heaviest path expanded at the start;
  - a table of the top functions by self time (`TableView<T>`).
- **Frame times:** a `HULTUI_FRAME_TIMES` CSV shown as a timeline of frames, input and steps, with
  percentile lines.

## 2. What exists and what is missing

| Need | Exists today | Missing |
|---|---|---|
| Curves, arrowheads, dashed lines | Canvas has `DrawLine`, `DrawBezier(from, to)` (two end points only, fixed shape), `FillPolygon`, `DrawPolyline`, circles, rounded rectangles, text, `PushClip`, `PushTransform` (`ICanvasDrawingContext.cs`) | A general path (cubic, arc, close; fill and stroke), dash patterns, line caps and joins, gradient fills for canvas shapes |
| Zoom and pan over an element tree | **Corrected 2026-12-18:** `Element.Transform` (`Transform2D`: rotation, scale, translation, pivot at the centre) exists. Drawing, hit testing and pointer positions follow it, and `Lerp.Transform` animates it. | Screen boxes (popovers, focus moves, headless clicks), the accessibility tree, culling (off under any transform) and reveal don't follow it (ELEMENT-TRANSFORM.md §2) |
| Pinch and Ctrl+wheel zoom | No pinch or magnify event in Core or the SDL3 layer | Ctrl+wheel and drag-to-pan first. Pinch where SDL3 reports it (check which SDL3 version has pinch events) and on Android touch |
| Tweens | `Animate.Value` with a custom lerp. Layout and visual property tweens. | Nothing for the camera or for node movement. No layout-transition (FLIP) support in Core, and none is needed if the diagram owns its node positions (§6) |
| Tree, table, popover | `TreeView`, `TableView<T>`, `Popover` | — |
| Graph layout | Junction's `GitGraphLayout` (commit lanes only) | A stable placement with nested containers of our own, and edge routing (MSAGL; §3.3) |
| Reduced motion | No OS reduced-motion setting is read anywhere in `src/` | An app option at first. A framework setting is a separate question |

## 3. Packages and where code lives

### 3.1 Core
Paths and strokes (§5.1) and the element transform (§5.2). Both are general-purpose. Nothing about
charts or diagrams goes in Core.

### 3.2 `HultUI.Charts` (new satellite)
- **Axes:** linear, log and time, with "nice" tick steps and number formats.
- **Charts:** bar (horizontal or vertical, grouped, error bars, diverging bars for ratios),
  line and area, scatter, sparkline, histogram, flame graph (icicle).
- **Legend and tooltip.** The tooltip is a `Popover`.
- **Theming** through the resolve chain the other controls use (element → variant → theme →
  palette, as `ButtonStyle` does).
- **Accessibility.** Each chart exposes its points as a list or table (name and value), and the
  arrow keys move from point to point. The flame graph exposes a tree. Without this a chart is one
  unlabelled picture to a screen reader.
- **Data** comes from Signals or plain lists with selectors. A change rebuilds the chart as any
  component does.

### 3.3 `HultUI.Diagrams` (new satellite)
- **`DiagramSurface`:** a camera (pan, zoom, animated `ZoomTo(rect)`) on top of the element
  transform.
- **Nodes are real elements**, so text, buttons, focus and accessibility come with them.
  **Containers** are nodes with children and a collapsed state.
- **Edge layer:** one Canvas under the nodes that draws routed paths, arrowheads and count
  labels. Edges are hit-tested by distance to their path.
- **Placement is the surface's own; MSAGL only routes edges** (decided by the ArchGraph spike,
  `spikes/ArchGraph/README.md`). MSAGL (NuGet `Msagl` 1.2.1 from its author, MIT, NativeAOT-clean)
  lays out nested clusters in 130–360 ms per screen, but puts a namespace's unconnected types in one
  long layer (3,000 px for 60 nodes), and a full re-layout after one collapse moved every remaining
  node a median 836–979 px. Keeping places and re-routing edges only (`SplineRouter`) took 14–176
  ms and moved nothing. So: a first placement per view of our own (containers bottom-up, MSAGL
  layered inside each, unconnected items packed in rows), collapse and expand as local changes
  that keep order, MSAGL's spline router for edges. Details in DIAGRAMS.md §4.
- **Other engines compared, 2026-12-18** (`spikes/LayoutCompare/README.md`, at the user's request):
  ELK, dagre and Graphviz against MSAGL on the same ten views. No engine makes a full view
  readable; a skeleton of the edges (transitive reduction, each node's strongest 1–2) makes all
  the layered ones readable. ELK has the fewest crossings but sprawls and has no .NET
  implementation; Graphviz `dot` is the widest; dagre routes edges over nodes. MSAGL gives the most
  screen-shaped pictures. **Decided by the user, 2026-12-19: keep MSAGL,** inside each container,
  and lay out the skeleton (DIAGRAMS.md §4 and §11, question 1).
- **Animated relayout:** tween each node's box from the old placement to the new one (§6).
- **Keyboard:** arrow keys move between nodes, Enter drills down, Backspace goes up a level.
- **Screen reader:** a tree of containers and nodes. Each node announces its edges as relations,
  for example "references 4 types in HultUI.Text".

### 3.4 The apps
`apps/Lattice/Lattice` + `apps/Lattice/Lattice.Core`, and `apps/Tempo/Tempo` + `apps/Tempo/Tempo.Core`,
laid out as Aperture and Meridian are. The `.Core` projects
hold the readers and models, so they can be tested without a window. Tests go in
`tests/Lattice.Tests` and `tests/Tempo.Tests`. Both apps import `apps/AppRuntime.props`, like the
other apps.

## 4. Readers

### 4.1 Assemblies (Lattice)
- **Project list:** parse `.slnx` (XML), `.sln` (text) and the `ProjectReference` items in each
  `.csproj`. Look for each project's DLL under the usual `bin/<Configuration>/<tfm>/` first. For
  the ones not found, ask `dotnet msbuild <proj> -getProperty:TargetPath -p:Configuration=Release`
  as separate processes, in parallel (the app stays NativeAOT-safe). The spike measured 271–275 ms
  per project for that, so it is the fallback, not the first try. If both fail, let the user pick
  DLLs.
- **Measured (ArchGraph spike):** Junction and the 12 HultUI assemblies it ships with (4.3 MB, 922
  types, 22,579 method bodies) read in 100–118 ms under JIT and 64–68 ms under NativeAOT, with
  zero trim or AOT warnings. A trap for the IL walk: `il.Offset += 4 * il.ReadInt32()` skips a
  `switch` table 4 bytes short (C# reads `Offset` before `ReadInt32` moves it).
- **Contents,** read with `System.Reflection.Metadata` (in-box and NativeAOT-safe):
  - namespaces and types;
  - base types and interfaces;
  - field and method signature types (`ISignatureTypeProvider`);
  - custom attributes;
  - in method bodies, the tokens behind `call`, `callvirt`, `newobj`, `ldfld`/`stfld`,
    `ldsfld`, `ldtoken`, `castclass`, `isinst` and `box`.

  Each reference is kept with its kind (§1.1).
- **Across assemblies:** a type reference's resolution scope names an assembly. Match it against
  the assemblies that were loaded. Everything else (BCL, NuGet) becomes "external" nodes, hidden
  by default.
- **Folding:**
  - compiler-generated types (`<>c`, display classes, async and iterator state machines) fold
    into the type that declares them;
  - generic instantiations fold into their definition.
- **Off the UI thread.** Cache by path, size and the assembly's MVID, not by modification time
  alone (`Copy-Item` keeps the old time).

### 4.2 Benchmark files (Tempo)
Decided by the TraceRead spike (`spikes/TraceRead/README.md`), with BenchmarkDotNet
0.16.0-preview.2 (0.15.8, the newest stable, crashes on .NET 11 before running anything) and
TraceEvent 4.0.2.

- **BenchmarkDotNet JSON** (`results/<Ns>.<Type>-report-full.json`, one per benchmark class): per
  benchmark `FullName`, `Namespace`, `Type`, `Method`, `Parameters`, `DisplayInfo` (the only place
  the job appears), `Statistics` (ns per operation, confidence interval, percentiles P0–P100),
  `Memory` and `Metrics` (missing, not null, without `[MemoryDiagnoser]`), and `Measurements` (ns
  per iteration: divide by `Operations`). Traps:
  - `Parameters` is `N=100&Label=b c`, unescaped; parse parameters from `FullName`;
  - there is no baseline flag or ratio (only the CSV has them), so Tempo computes ratios itself;
  - some enums are numbers. 0.15 files have the same fields, so Tempo reads both.

  Read with a source-generated `System.Text.Json` context (NativeAOT).
- **Speedscope JSON: the first hot-path reader, and enough for BenchmarkDotNet.** BenchmarkDotNet's
  `EventPipeProfiler` writes a `.speedscope.json` (90–360 KB) beside every `.nettrace` (2.3–31 MB).
  It gives the same self times as TraceEvent to the tenth of a millisecond, parses in 3 ms under
  NativeAOT, and needs no package. Each thread is an evented profile. Tempo:
  - strips the grouping frames at the top of each stack (`Process64 …`, `Threads`, `Thread (tid)`);
  - gives self time to the frame above the last pseudo-frame (`CPU_TIME`, `UNMANAGED_CODE_TIME`);
  - shows `UNMANAGED_CODE_TIME` on the benchmark thread, or allocating benchmarks look empty (one
    had 3,828 such samples and 17 managed ones);
  - offers a view of `Activity WorkloadActual` only: BenchmarkDotNet's stages are frames, so the
    measured part is marked for free.
- **`.nettrace`: TraceEvent 4.0.2 in-process, under NativeAOT,** for traces with no speedscope file
  beside them. No JIT build and no `dotnet-trace` process. Names come out whole
  (`module!Ns.Type.Method(signature)`, the type's generic arguments, no PDBs needed); the method's
  own generic arguments show as `!!0`. Reading took 27–42 ms for 2.3 MB and about 225 ms for 31 MB
  under NativeAOT. Conditions:
  - **A trim descriptor** keeping the public parameterless constructors of 9 TraceEvent classes.
    Without it the AOT exe crashes opening the `.etlx` (FastSerialization makes objects by type
    name). The failure only shows at run time, so a CI test publishes with NativeAOT and reads a
    small checked-in trace.
  - **Its own reader project,** taking TraceEvent's 18 trim and AOT warnings (all inside the
    package), so the apps keep zero.
  - **Publish with a runtime identifier,** or 10 MB of Windows-only native DLLs for three
    architectures are copied; the reader never loads them. TraceEvent adds about 10 MB to the exe.
  - **The `.etlx` is a file** 2–3× the trace (the stream constructor is internal): written to a
    temp folder and kept as a cache keyed by the trace's path, size and time.
  - **Linux:** nothing on the EventPipe path is Windows-only (read from the source); the AOT exe
    and a Linux-recorded trace are still to be run, in step 5.
- **Linking a benchmark to its trace:** the trace's name is `FullName` with `"<>|:*?\/` and control
  characters replaced by `_`, then `-yyyyMMdd-HHmmss` (local time when the profiled run started).
  Nothing in the JSON points at it. Match by the escaped name, newest first; escape with the
  Windows set on both sides, since Linux keeps `"`.
- **PerfSuite capture JSON:** rows plus metadata (commit, machine, CPU, pinning). Read the format
  from `samples/HultUI.Samples.PerfSuite`. Comparison follows whatever its `--compare` does.
- **`HULTUI_FRAME_TIMES` CSV:** the columns `docs/ENVIRONMENT.md` lists (kind `F`/`I`/`S`, `ms`,
  …).
- **One model for all of them:** a run (source, machine, commit or time) holds benchmarks (id,
  group, parameters). Each benchmark has statistics (mean, error, allocations, measurements) and,
  where there is one, a profile (stack samples).

### 4.3 As built: Tempo's readers (2026-12-20, step 4b)

`apps/Tempo/Tempo.Core` (the model, `Reading/`, `Comparing/`), with no HultUI reference, and
`tests/Tempo.Tests` (48 tests). JSON goes through two source-generated contexts; the project is
AOT-compatible and builds without warnings.

- **The model** (`Model.cs`): a `BenchmarkRun` (source, format, title, commit, time, machine,
  notes) holds `Benchmark`s (key, group, name, parameters, job, statistics, allocations, phases,
  metrics). Times are nanoseconds per operation in both formats. The headline time is the mean
  where there is one (BenchmarkDotNet), else the median (the suite); `TimeStatistic` says which.
  `Key` matches a benchmark across runs and is unique within one.
- **BenchmarkDotNet:**
  - parameters come from `FullName`, through quotes, escapes, brackets, generic types and bare
    commas, and the job from `DisplayInfo`;
  - the key is `FullName`, with the job added when one run has a case under several jobs;
  - the group is the class, with its namespace only where two namespaces have a class of the same name;
  - a case with no statistics, or only NaN, has failed;
  - NaN and infinity read as "not measured", written as strings or as bare words (quoted and read again);
  - an artifacts folder, or its `results/`, is one run: the fullest report of each class, timed by
    the newest `BenchmarkRun-*.log` beside it.
  - **Changed from §4.2:** the samples are `Statistics.OriginalValues`, the values BenchmarkDotNet
    computed its statistics from (Workload/Result; in 0.16 the same as Workload/Actual), so a
    histogram matches the mean beside it. Workload/Actual divided by operations is the fallback.
- **The perf suite:**
  - every capture in `captures/` reads, about 1,200;
  - the 10 GPU probe captures of 2026-10 are refused, because their results are named measurements;
    the message quotes their `kind`;
  - phases, allocations (KiB per step, as bytes), elements, shaped strings, figure and detail come along.
- **Opening** (`RunReader`):
  - a file is told by its top-level names, not its file name;
  - a folder is one run if it holds BenchmarkDotNet reports, else one run per file, read in parallel;
  - a file that is not a run is a `ReadProblem` beside the runs;
  - Speedscope files and traces say they are read from step 5.
  - **Speed:** the captures folder took 2.5 s in the test run. Three changes brought it to 0.37 s:
    rows parsed in one pass instead of through a `JsonElement` copy, a sniff that stops at the
    names that decide the format, and parallel files.
- **Comparing** (`RunComparer`, §10.5), with a threshold of 10 % by default, the suite's:
  - **runs with intervals:** the mean must move past the threshold, and the 99.9 % intervals must
    not overlap;
  - **suite captures:** the minimum and the median must both move past it, the same way, as the
    suite's `--compare` does. On three capture pairs Tempo marks the same rows as `--compare`, row
    for row (2 slower and 36 faster; 11 slower; 2 new);
  - **otherwise:** the headline time alone decides, and the row says so;
  - each row has its ratios, an allocation change and a reason in words;
  - a comparison warns about other machines, other runtimes, debug builds and nothing in common.
- **Not yet:** Speedscope, `.nettrace` and the frame-times CSV, and linking a benchmark to its
  trace. All four are step 5.

### 4.4 As built: the Tempo app (2026-12-20, step 4c)

`apps/Tempo/Tempo` (README there), 19 headless tests in `tests/Tempo.Tests/TempoAppTests.cs` and
the shared runtime-settings check (68 in the project).

- **Opening.** Files, folders, drops, command-line paths and a second launch's paths all go to
  `TempoApp.Open`, which reads on the thread pool (`RunReader.Read`) and posts the result back. A
  file opened again replaces its run; a file that reads fine clears its earlier problem. Runs are
  kept in time order; the newest run read is shown, and the compare pair is it and the run before.
- **Overview.** `Chart.Bars` grouped by type, parameters or job (groups in the file's order,
  sorted inside), the interval as the error bar, allocations as `Value2`, failed benchmarks listed
  under the chart. Times go on a log scale by themselves when they span more than 100×: the
  perf-suite captures run from 200 ns to 36 ms, and on a linear axis all but a few bars were
  slivers.
- **Compare.** Base and current pickers (and the list: a click in the compare view picks the
  current run, a click on the base swaps), the threshold, "changes only", the shared filter; a
  diverging ratio chart marked by the verdict; the rows not compared listed by why; the counts
  with their glyphs; the comparison's warnings. The tab's badge counts the changes.
- **Details.** Statistics, measurements as a sparkline, parameters and job, the perf suite's
  phases as bars and its metrics; in the compare view the verdict, the rule's reason and both
  runs' statistics.
- **Charts changes it needed** (in PR #95, on top of #93): `NumberAxis.Logarithmic()`, a log
  axis that keeps its units ("100 ns", "1 µs", "10 ms"), with sub-decade ticks in one unit; on a
  log axis a bar chart's fit skips values at or below zero and error bars past zero, which had
  pulled the axis down to a thousandth of the largest value; a diverging chart with values keeps
  room for them on the left too (a long left bar put its value over its label); the golden
  images changed with that. `HultUI.Charts.Tests` now runs its tests one at a time: two
  headless sessions on parallel threads failed four to six tests of a Debug run with the
  cross-thread check, on #93's own branch too.
- **Numbers** are in the invariant culture everywhere, as the compare rule's reasons are.
- **The `run-hultui-app` driver** mounts it: `--app tempo --open <path>`.
- **Not done:** a compare-view sort by size of change. (The installer and the icon came with step
  8d.)

### 4.5 As built: profiles, traces and frame times (2026-12-21, step 5b)

In `Tempo.Core` (no package added), the trace reader in `apps/Tempo/Tempo.NetTrace`, 115 tests
in `tests/Tempo.Tests`, and `tests/Tempo.NetTrace.Smoke` in CI. As 5b left it, the window listed
each profile and frame-times file as read but not shown; 5c shows them (§4.6).

- **The model** (`Profiles/`): a `Profile` (source, format, unit, time, exporter) holds a
  `ProfileThread` per thread, each a tree of `CallNode`s (name, kind, self, total, children
  heaviest first). A node's kind is code, native (`Native code`, from `UNMANAGED_CODE_TIME`),
  activity (BenchmarkDotNet's stages) or thread. `Main` is the thread with the workload in it,
  else the busiest; `Workload()` is the `WorkloadActual` activity merged, else the main thread.
  `CallTree` has the views 5c needs: `Functions` (self and total per function, a recursive call
  counted once in its total), `Callees` (every call of one function merged), `Focus` and
  `Merge`. `FrameName` reads `module!Ns.Type.Method(signature)` into parts, with a short name
  (`Hasher<Int32>.Mix`); anything else is a name alone.
- **One builder for both formats** (`ProfileBuilder`): stacks in, root first, then the cleaning
  §4.2 asks for: the grouping frames go, `Activity X(…)` becomes an activity node (two activities
  with one name, BenchmarkDotNet's two jitting stages, become one), `Thread (tid)` becomes the
  thread, `CPU_TIME` gives its time to the frame above, `UNMANAGED_CODE_TIME` becomes a native
  child. A thread's stacks that arrive before its `Thread` frame is known keep their activities
  until it is.
- **Speedscope** (`SpeedscopeReader`): evented and sampled profiles, any unit (time in ms, bytes,
  counts; mixed kinds are refused). A close out of order closes back to its frame. The spike's
  numbers come back to the tenth of a millisecond: `Hasher<Int32>.Mix` 3225.4 ms self,
  `Hasher<__Canon>.Mix` 644.8, `<Local>g__Spin|3_0` 289.4, the workload 1581.0.
- **`.nettrace`** (`NetTraceReader`): TraceEvent's `TraceLog` and its thread-time pass, as the
  Speedscope converters use, into the same builder. A trace and the Speedscope file dotnet-trace
  made from it give the same tree, within a hundredth of a millisecond (Speedscope keeps four
  decimals). The etlx is kept in `%TEMP%/Tempo/etlx`, keyed by the trace's path, size and time;
  a broken one is made again once; two weeks and 2 GB are kept. TraceEvent's build files are
  left out (`ExcludeAssets="build;buildTransitive"`), so its 10 MB of natives never copy.
- **NativeAOT.** The nine constructors are kept by `[DynamicDependency]` attributes on
  `ReadFile`, not a descriptor, so an exe that uses the reader needs nothing of its own. A nested
  type is written `Outer.Inner` there (with `+` it is "unresolved", IL2036). The smoke exe reads
  the checked-in trace three ways (temp etlx, new cached etlx, cached etlx again) and checks
  them against its Speedscope file; with the attributes commented out it fails in
  `Deserializer.ReadObjectDefinition`, which is what CI would see. TraceEvent's four publish
  warnings (IL2104 ×2, IL3053, IL3002) are suppressed in the smoke exe only.
- **Frame times** (`FrameTimesReader`): the CSV `docs/ENVIRONMENT.md` describes, columns by name,
  RFC 4180 quoting (a step with a quote or comma in it reads back whole), a BOM and CRLF. A
  `FrameTimeLog` has the rows, the frames, the windows, the script's steps as spans (frames,
  inputs, slowest frame) and nearest-rank percentiles. A folder takes `*.csv` only when it
  starts with the header. The test file is Tempo itself driven by an input script.
- **Linking** (`TraceFinder`): BenchmarkDotNet's names, `Escape(FullName)-yyyyMMdd-HHmmss`, in
  the artifacts folder (the folder opened, or the one above `results/`). Each `Benchmark` has
  its `Traces`, newest first, a Speedscope file and a trace with the same name paired, and a
  variant (`-net8.0`) when there were several jobs.
- **Opening** (`RunReader`): a profile, a trace or a frame-times file read by itself is no
  longer a problem, it comes back beside the runs (`ReadResult.Profiles`, `FrameTimes`);
  `ReadOptions.NetTrace` hands traces to a reader, and without one a trace says so.
- **Recording a test trace:** `dotnet-trace collect --profile
  dotnet-common,dotnet-sampled-thread-time` (`cpu-sampling` is only for `collect-linux`), with
  the full path of the exe after `--`; `dotnet-trace convert --format speedscope -o x.json`
  writes `x.speedscope.json`. Its converter names CoreLib `System.Private.CoreLib.il`; Tempo
  drops the `.il`.
- **Not yet:** a Linux-recorded trace and the AOT exe on Linux (§4.2).

### 4.6 As built: hot paths, distributions and frame times (2026-12-21, step 5c)

In `apps/Tempo/Tempo` (`TempoApp.HotPaths.cs`, `TempoApp.FrameTimes.cs`), on the charts of 5a and
the readers of 5b; 121 tests in `tests/Tempo.Tests` (`TempoAppTests.Views.cs` for the new views).
The app now references `Tempo.NetTrace`, so a `.nettrace` opens in the window; its NativeAOT
publish takes TraceEvent's four warnings (`NoWarn` in `Tempo.csproj`, as the smoke exe) and
nothing else.

- **Opening.** A profile, a trace or a frame-times file read alone opens its view; read beside
  runs, the overview stays and the file waits in its view. The side lists **Profiles (n)** and
  **Frame times (n)** under the runs, each row with a close button; Up, Down, Home, End walk a
  list, Delete closes. Ctrl+3 is Hot paths, Ctrl+4 Frame times, and Ctrl+W closes what the view
  shows. The 5b notices ("read but not shown") are gone.
- **Hot paths** (Ctrl+3): a header, then the thread (each with its total, and **All threads**,
  merged), **Measured part only** (on by default when the profile has BenchmarkDotNet's
  `WorkloadActual`: the tree is focused on it, so warm-up, pilot and jitting are left out),
  and **Find frames**, which the flame graph highlights. Below: the flame graph (it scrolls when
  the tree is deep) and two lists in tabs, **Functions** (self, self %, total, total %; calls
  hidden by default) and **Call tree** (the heaviest path open at first). One frame is selected
  in all three: a function picks its heaviest frame, the flame graph zooms to it and the tree
  opens its callers and scrolls to it. Left goes to the caller, Right opens a frame or goes to
  its heaviest callee.
- **Frame details**, on the right: type, module, arguments, kind; total and self with their
  share; **Called from** (the path up, each a link) and **Calls** (the top ten callees as bars,
  and the frame's own time). With nothing selected, the profile's total, its managed and native
  split, and the eight frames with the most self time.
- **Units.** Time profiles go on the duration axis (ms in, ns to the chart), byte profiles on
  the bytes axis, anything else as plain numbers. The flame graph's selectors are static
  delegates: it reads its tree again only when a selector changes, and a lambda that captured
  the unit was a new one every build.
- **Frame times** (Ctrl+4): a header, the window (when there are several), and the median, 95th,
  99th, slowest and how many frames went over 16.7 ms. A scatter of each frame's time against
  when it ran, the input events a second series, with rules at the median, the 95th (20 frames
  or more), the 99th (100 or more) and 60 Hz. Then the input script's steps as a table (start,
  length, frames, input events, slowest frame); a step narrows the chart to its frames, and
  "Show all steps" or Escape undoes it. A frame selected shows its passes as bars (style,
  layout, render, flush, present, overlay, other) and its allocations; with none, the median of
  each pass.
- **Distribution.** A benchmark with five measurements or more has a histogram of them in its
  details, with the mean and the median as rules (the sparkline stays for fewer).
- **A benchmark's profile.** The details of a benchmark with traces beside its report have a
  **Hot paths** button for each (when, and the job's variant if there were several). It opens
  the profile, or shows it when it is open already, and its header says whose profile it is.
- **Fixed on the way:** the confidence level was shown a hundred times too large ("9990 %
  interval"): the model holds a percentage (99.9), and 4c multiplied it again.
- **Not yet:** no flame graph of differences between two profiles, no frame-time compare, no
  allocation profiles beyond what a byte-unit Speedscope file gives; a Linux-recorded trace
  (§4.2).

### 4.7 As built: Lattice's assembly reader (2026-12-21, step 6b)

`apps/Lattice/Lattice.Core` (no HultUI reference, NativeAOT-safe, no trim or AOT warnings),
`tests/Lattice.Tests` (26 tests). It reads what §4.1 says and builds the views the app will draw;
the app is step 6c.

- **Opening** (`Loader`): a `.slnx`, `.sln` or project (`ProjectList`: the files parsed, not
  evaluated; a project's references followed transitively, a reference written with MSBuild
  properties skipped), a folder of DLLs, or one DLL. Each project's assembly is looked for under
  `bin/<Configuration>/<tfm>[/<rid>]/`, Release before Debug, the newest of several, never a
  `ref/` folder (`OutputLocator`). The rest are asked of `dotnet msbuild -getProperty:TargetPath
  -p:Configuration=Release`, four at a time, with `-nodeReuse:false` so nothing stays running.
  Off the calling thread.
- **Reading** (`AssemblyReader`): the spike's metadata and IL walk, several assemblies at once.
  Each assembly is scanned on its own with its references kept by name, so the result can be
  cached, and then put together: a reference into an assembly that was read becomes an edge
  inside the graph, anything else an external node (`TypeKind.External`). Each kind of
  reference is counted on its own, so a view filtered by kind has exact counts.
  - **Beyond the spike:** generic constraints (as signatures), parameter attributes, and local
    variables' types (as uses).
  - **Types:** a top-level program's `Program` is kept. The attributes the compiler embeds
    (`NullableAttribute` and the like) are dropped. A generic type is named with its own
    parameter names (`Holder<T>`); an external one is not (`List<>`). Records are told apart
    from classes.
- **The cache** (`AssemblyCache`) keeps each assembly by path, size and module version id, not
  by modification time.
- **Problems** are collected and the rest is read:
  - files that cannot be read;
  - a second assembly with a name already read;
  - a reference assembly (no method bodies);
  - projects with no assembly found.

  Files that are not .NET at all are listed apart, and a folder of DLLs says nothing about
  them: a bin folder is full of native libraries.
- **Views** (`ViewSettings`, `LatticeView`):
  - `ViewSettings` holds what is left out, which namespaces are containers (one that is not
    folds into the nearest one around it, or its assembly), which containers are collapsed,
    the kinds drawn, and whether external types show (one node per assembly).
  - `LatticeView.Build` turns a graph and settings into plain nodes, containers and edges
    summed to what is drawn, ordered by id, so the same settings give an equal view.
  - The namespace named as its assembly, and the global one, sit in the assembly's own frame.
  - `ViewSettings.Initial` makes every namespace a container and collapses the outermost in
    each assembly, so a solution opens as each assembly's namespaces.
- **Tests:**
  - fixture types in the test assembly, one per kind of reference, including a lambda's
    closure and async and iterator state machines folding into their owner, and a field typed
    from Lattice.Core;
  - the IL operand table against `System.Reflection.Emit.OpCodes`, and the core library read
    with no bad token in 43,259 method bodies (about 370 ms);
  - the cache seeing through a copy's kept time;
  - `.slnx`, `.sln` and project files, `bin` lookup, a real `dotnet msbuild` run;
  - views of a hand-made graph (collapsing, folding, leaving out, kinds, external).
- **On this repository** (`HultUI.slnx`, 20 of its 111 projects built, MSBuild not asked):

  | Measure | Result |
  |---|---|
  | Cold load | 612 ms |
  | Load again from the cache | 51 ms |
  | Types | 1,094 read, 627 external |
  | Edges, one per kind | 30,182 |
  | First view of everything | 366 nodes, 1,368 edges |
  | View of HultUI.Core and HultUI | 71 nodes, 255 edges, built in 16 ms |

  Like the diagram's 300-node test, the view of everything is too much to read, so the app
  starts from a selection.

### 4.8 As built: the Lattice app (2026-12-21, step 6c)

`apps/Lattice/Lattice` (NativeAOT: no trim or AOT warnings, 17 MB on win-x64). Its 15 headless
tests are in `tests/Lattice.Tests`, which now has 42. Static, like Diagrams I: the animations
are step 7.

- **Opening:** Ctrl+O, Ctrl+Shift+O for a folder, a drop, the command line, or a second launch,
  which hands its path to the first window. What is opened replaces what was open. F5 reads it
  again through the cache and keeps the view; assemblies new to it start as a first load would.
- **MSBuild is not asked on opening.** On this repository it would evaluate the 91 projects with
  nothing under `bin`, about half a minute of four MSBuild processes. It is asked by itself only
  when none of a solution's projects has an assembly under `bin` (an artifacts layout, say);
  otherwise the problems line offers **Ask MSBuild**.
- **The first view** is `ViewSettings.Initial`, unless that shows more than 60 nodes; then every
  assembly is collapsed too. On this repository that is 20 assembly nodes and 50 edges: how the
  assemblies depend on each other, which reads at a glance. Loading and placing it takes 250–700
  ms, warm or cold.
- **The tree:**
  - assemblies; namespaces under the nearest namespace around them, named short; then types,
    internal ones in italics, with type counts on the assembly and namespace rows;
  - the check box includes or leaves out, and a namespace takes the ones below it with it;
  - the frame button makes a namespace a container, or folds it into the one around it;
  - the filter shows what matches, with what holds it opened;
  - keys: Up, Down, Home and End move, Left and Right close and open, Space includes, Enter picks;
  - picking a row selects the node it is drawn as.
- **The diagram:**
  - a card per node: an assembly or namespace with its type count, a type with a mark
    coloured by its kind, an external assembly greyed;
  - edges that only inherit or implement are dashed;
  - a double click opens a collapsed namespace or assembly, making it a container if it was
    not one, and a frame title's button collapses that frame;
  - after each change the camera fits the picture again, with
    `DiagramSurfaceElement.FitOnReshape()`, new in HultUI.Diagrams for this (DIAGRAMS.md §12).
- **The details** of the selected node:
  - its kind and full name;
  - Expand, Collapse (the frame around it) and Leave out;
  - its references each way, by count with their kinds, each one selecting its node.
- **`ViewSettings` has value equality** (sets compared by what they hold), so an undone change is
  the view it started from.
- **On this repository:**

  | Change | Result | Time |
  |---|---|---|
  | Opening HultUI.Core | 37 nodes | 34 ms |
  | Then its Layout namespace | 67 nodes, 361 edges | 23–29 ms |

  Both times cover building the view and placing it; routing runs off the UI thread. At 67 nodes
  the picture fits at a scale too small to read without zooming, which is what step 7's
  drill-down is for.
- **Not yet (step 7):**
  - animation, drill-down and breadcrumbs;
  - a kinds filter in the window (`ViewSettings.Kinds` is there), saved views;
  - keyboard moves between nodes, relations announced to screen readers;
  - the reduced-motion option in the window (the setting is there).

  Step 7 built all of these: the surface's half in 7a (DIAGRAMS.md §13), Lattice's in 7b (§4.9).

### 4.9 As built: Lattice using Diagrams II (2026-12-21, step 7b)

- **Drilling down** (DIAGRAMS.md §11, decision 4):
  - Enter on a frame or on a collapsed namespace or assembly, a double-click on a frame, the
    magnifier on a frame's title, or **Drill in** in the details shows that container on its
    own. The camera zooms onto it and the picture fades through to the new view.
  - **The drilled view** (`LatticeView.Build(graph, settings, drill)`): the container's contents
    as the settings have them, inside the frames of the containers around it, which are drawn
    open whatever the settings say. Outside it, a namespace beside the way in is one node in its
    frame, a type directly in a frame around it is itself, and another assembly is one node.
    Only what references the inside, or is referenced by it, is drawn, with only those edges.
  - **At most 12 outside nodes** (`LatticeView.MaxOutside`), the ones with the most references.
    The rest in each frame are summed into one node ("39 more assemblies"). With this
    repository's tests and samples built (106 assemblies), about 90 of them use HultUI.Core:
    without the cap the drilled frame was a speck under a row of them.
  - What lies outside is drawn faint, as external assemblies are. A double-click or Enter on an
    outside node drills into it.
  - **The breadcrumbs** sit over the diagram, always, so the diagram does not change size as it
    drills (a smaller viewport would throw off the zoom). They show the solution, then each
    step; a step inside the one before it is named short ("HultUI.Core › Layout"). A step goes
    back to it, and so do Backspace in the diagram, Alt+Left anywhere and the back button.
  - **The path is the trail of drills,** not the chain of containers: drilling into a neighbour
    adds it, and drilling into a step already on the path goes back to it. The frame drilled
    into and the ones around it neither collapse nor drill. When the last step has nothing left
    to show (left out, or no longer a container), the view goes back up a step.
- **Collapse and expand in place move** (DIAGRAMS.md §13). Space on a frame collapses it, and on
  a collapsed node expands it; a double-click on a collapsed node still expands it. After a
  toggle the camera moves the least that shows what changed, where 6c fitted the whole picture
  again. Something included or left out is still placed afresh and fitted.
- **The kinds filter:** **Kinds** in the toolbar opens a popover with a box per kind of
  reference, and All and Inheritance presets. The button reads "3 of 8 kinds", tinted, when
  some are left out. Edges change in place, and nothing moves.
- **Saved views** (`ViewStore`: a file per solution in `views/` beside the settings, named by a
  hash of the solution's full path):
  - the view a solution was left in comes back when it is opened again: what is included, the
    containers, what is collapsed, the kinds, external assemblies and the drill path.
    Assemblies added since then start as a first view would have them (`SavedView.Assemblies`);
  - **Views** saves what is shown under a name, shows a saved view and deletes one. **Start
    over** goes back to the first view.
- **Reduced motion:** a toolbar toggle, read as "Reduce motion" and toggled, saved in the
  settings. Collapse, expand, drill and camera moves all jump.
- **A trap:** the surface can draw a view the window has already left. A drill still on its
  way in, when the window goes back up, puts in the view it was going to. Node and frame
  templates must therefore take what they show from the view's own data, not the window's state:
  `ViewNode.OutsideOf` and `ViewContainer.Around` carry the drill. A regression test drills out
  mid-drill; the first build crashed there.
- **Tests:** 53 in `Lattice.Tests` (42 before):
  - 6 for drilled and saved views: what is inside and outside, what is drawn only when it
    touches the inside, the cap, drilling into nothing, a saved view round trip, ids;
  - 5 headless:
    - the drill button, Enter, the breadcrumbs and Backspace;
    - an outside node, Alt+Left, a drill left on its way in, a drilled container left out;
    - the kinds filter;
    - views remembered and saved by name;
    - reduced motion.
- **On this repository** (Debug, 3,316 types in 106 assemblies), building a view:

  | View | Nodes | Edges | Time |
  |---|---|---|---|
  | The first view | 106 | 322 | 10–11 ms |
  | Drilled into HultUI.Core | 31 (13 outside) | 247 | 12 ms |
  | Then into HultUI.Core.Layout | 45 (14 outside) | 179 | 7 ms |
  | Drilled into Junction | 61 (9 outside) | 202 | 6–7 ms |

  NativeAOT: no trim or AOT warnings, still 17 MB.
- **Found for step 8:** with tests and samples built, the first view of this repository is 106
  assembly nodes (every assembly collapsed past 60 nodes), too small to read when fitted. The
  first view could leave tests and samples out, or group them. Step 8a leaves them out (§4.10).

### 4.10 As built: what the apps found (2026-12-21, step 8a)

- **Lattice's first view leaves out tests, benchmarks and samples** (`AssemblyRoles`):
  - an assembly is a test project when it references a test framework (xUnit v2 or v3, NUnit,
    MSTest, TUnit), a benchmark when it references BenchmarkDotNet, and otherwise by the folder
    below the solution's its file is in (`tests`, `benchmarks`, `samples`, `examples`, `demos`
    and the singulars), then by its name (`.Tests`, `.UiTests`, `.Specs`, `.Benchmarks`,
    `.Samples`, `.Demo`). The reader keeps each assembly's references for this
    (`AssemblyInfo.References`);
  - when everything is one of them (a test DLL opened on its own), nothing is left out;
  - the tree lists the code first, then the rest, each tagged "tests", "benchmarks" or "sample",
    unticked, with a tooltip saying why. A saved view leaves out a test project added since,
    as a first view would; so does reading again (F5);
  - on this repository (109 assemblies built): 37 code, 38 test and 34 sample assemblies, the
    solution's own folders exactly. The first view is 37 assembly nodes at scale 0.51, where it
    was 106 at 0.1. Drilled into HultUI.Core, the neighbours are the code that uses it ("16
    more assemblies", where it was 81).
- **A fresh placement was slow because the routing before it ran on.** The plan said to move
  MSAGL's placement off the UI thread (DIAGRAMS.md §12). Measured first, it was not the cause:
  - in the perf suite's `place afresh` row, placing 300 nodes took 290–395 ms and 65 MB a step,
    and the same placement on a quiet machine takes 24 ms. The previous step's routing, which
    MSAGL's router ran to the end however often it was cancelled (about 600 ms), was competing
    for the processor and pausing the placement with its garbage collections;
  - **routing now stops inside MSAGL** when a newer view replaces it (`EdgeRouter`, MSAGL's
    `CancelToken`);
  - **edges between containers are thinned** before MSAGL lays the containers out: at a level
    where containers sit side by side, the edges summed into them get a skeleton of their own,
    as the nodes' do. The row's twelve namespaces had 58 edges between them, all in cycles:
    40–60 ms and 31 MB of MSAGL's time, 2–4 ms and 4 MB now. Levels of nodes only are laid out
    as before, so no golden image changed;
  - placing in the background is not needed after these: a fresh placement of 300 nodes is a
    few frames, and doing it later would mean keeping the old picture on screen meanwhile.
- **The perf suite, before (7b) and after** (median; 0 rows slower, 3 faster past ±10 %):

  | Row | Before | After |
  |---|---|---|
  | `diagrams/300 nodes place` | 30.3 ms | 6.7 ms |
  | `diagrams/300 nodes place afresh` | 393 ms, 65 MB | 79 ms, 39 MB |
  | `diagrams/300 nodes collapse` | 31.5 ms | 9.7 ms |
  | `diagrams/300 nodes collapse, moving` | 136 ms | 42 ms |
  | `diagrams/300 nodes pan+zoom` | 3.6 ms | 3.8–4.0 ms |

  Pan and zoom draw another picture now: the thinned containers sit differently (the 300-node
  view is 9,969 × 9,411 units, was 10,275 × 9,274), and the minimum went from 1.9 to 3.1 ms in
  two runs. Only the picture changed; the code the row runs did not.
- **A scatter chart's hover search was not slow either.** The new row
  `charts/scatter 100,000 hover` moves the pointer over 100,000 points: finding the nearest
  point takes 0.07 ms, and drawing the chart again takes 49 ms on the CPU raster, the markers
  (about 55,000 circles, one per 1.75-pixel cell) being redrawn whenever the hovered point
  changes. So the search stays a scan. Keeping the markers drawn between frames is the lever if
  that cost shows in Tempo.
- **Tests:** 58 in `HultUI.Diagrams.Tests` (1 new: the thinning), 75 in `Lattice.Tests` (22 new:
  roles by reference, folder and name, an assembly read, the first view, a saved view). The
  app's headless tests open Lattice.Core and Lattice.Tests: the first one checks that
  Lattice.Tests starts left out and tagged, and the rest put it back in after opening, waiting
  for it to move into place. Windows and Linux (WSL).

  NativeAOT: no trim or AOT warnings, still 17 MB.

## 5. Core additions (each needs an approved design note first)

### 5.1 Paths and strokes
- **`CanvasPath`:** `MoveTo`, `LineTo`, `QuadTo`, `CubicTo`, `ArcTo`, `Close`.
- **New calls:** `FillPath`, and `StrokePath(path, StrokeStyle)`. `StrokeStyle` holds width,
  colour, cap, join, and a dash array with a phase.
- **Gradient fills** (linear and radial) for rectangles and paths.
- **Default interface members** on `ICanvasDrawingContext`, as `FillPolygon` has, so other
  contexts keep compiling.
- **Skia implementation:** `SKPath`, and `SKPathEffect.CreateDash` for dashes. Check that the
  Vulkan renderer draws through the same context.
- **Pixel snapping:** none for paths, the same rule as for polygons (ELEMENTS.md §7). Golden
  images at scale 1.0 and 1.5.
- **Allocations:** a path rebuilt every frame allocates. Allow a path to be built once per layout
  and kept. The allocation tests plan 17 relies on must stay at zero for scenes without paths.

### 5.2 Element transform (corrected 2026-12-18: finish the one that exists)
`Element.Transform` exists, and drawing, hit testing and pointer positions follow it
(`docs/design/ELEMENT-TRANSFORM.md` §1). The work is the rest of the framework:
- `ScreenBorderBox`, `ScreenContentBox` and through them `WindowBorderBox`: popovers, dropdowns,
  `FocusTraversal`'s arrow-key moves and the headless driver follow without changes of their own;
- the accessibility walk: a thread-static transform beside plan 17's `t_cut`, so `Place` stays
  four floats;
- culling kept on under scale and translation (only rotation turns it off);
- `IRevealHost`, so Tab and screen-reader moves can pan a diagram's camera.

The perf gate is the same: scenes without a transform must not change, and plan 17's
allocation tests stay at zero.

### 5.3 Zoom and pan input
- **Mouse and keyboard:** Ctrl+wheel zooms at the pointer, the wheel pans, middle-button drag or
  Space+drag pans, and keyboard +/− zoom (mind the Swedish key positions; see the shortcut
  registry).
- **Pinch:** later, where SDL3 and Android report it.

This lives in `HultUI.Diagrams` as a controller and is reused by the flame graph. Only the
transform itself must be in Core.

## 6. The animations

- **Drill-down zoom (semantic zoom):**
  1. The camera tweens from the current view to the container's box (scale + translate,
     ease-in-out, about 350 ms).
  2. At the end, the content swaps: the container's children, laid out at full size, fill the
     view. The old and new content cross-fade over about 150 ms. Opacity layers must keep bounded
     `SaveLayer`s (memory: opacity-layer-bounds).
  3. The breadcrumb grows by one level. Back or Backspace plays the reverse.

  Each level is its own layout. One huge diagram scaled down would make text unreadable and cost
  the layout of everything at once.
- **Collapse and expand in place:**
  - lay out again, then tween every node's box from old to new (about 250 ms);
  - edges fade out while the nodes move and fade back in on their new routes. Morphing routes
    would need the point counts resampled, so that comes later if the fade looks poor;
  - a container's children fade in or out;
  - a new toggle cancels the running tween (ANIMATIONS.md, "Cancellation").
- **Flame graph:** clicking a frame tweens the x axis to that frame's range. It is the same camera
  in one dimension.
- **Reduced motion:** an app option that jumps with no tween (§2).

## 7. Order of work

Each step is one or more PRs, merged when CI is green.

0. **Spikes — DONE 2026-12-18:**
   - `spikes/ArchGraph`: the assembly reader (922 types, 13,538 edges in 64–118 ms) and MSAGL on
     HultUI's own graph; decided §3.3;
   - `spikes/TraceRead`: BenchmarkDotNet output and TraceEvent on its traces; decided §4.2.
1. **Design notes — APPROVED 2026-12-19** by the user, with the recommended answers:
   `docs/design/CANVAS-PATHS.md`, `ELEMENT-TRANSFORM.md`, `CHARTS.md`, `DIAGRAMS.md`. Each ends in
   its decisions.
2. **Core paths, strokes and gradients — BUILT 2026-12-19** (CANVAS-PATHS.md §7): `CanvasPath`, `StrokeStyle`, five canvas calls, the Skia mapping, the recorder, unit and render tests, golden images at 1 and 1.5, a perf-suite scenario.
3. **Finish the Core element transform** (ELEMENT-TRANSFORM.md):
   - headless tests for screen boxes, popovers, focus moves, accessibility and culling under scale;
   - a perf-suite before/after with no transforms in the scene.
   - **MERGED 2026-12-20** (PR #92, ffe3d481; ELEMENT-TRANSFORM.md §8): screen boxes, pointer,
     accessibility walk, culling (on under rotation too) and `IRevealHost` follow the transform.
     Perf gate passed: no row moved past ±10 %.
4. **Charts I + Tempo shell:**
   - charts: axes, bar charts (error bars, grouped, diverging), sparkline, line, theming,
     accessibility;
   - Tempo: the BenchmarkDotNet and PerfSuite readers, the overview, the compare view.

   This is the first usable Tempo. Three PRs:
   - **4a Charts I — MERGED 2026-12-20,** PR #93 (CHARTS.md §11);
   - **4b Tempo's readers and compare rule — MERGED 2026-12-20,** PR #94 (§4.3);
   - **4c the Tempo app — MERGED 2026-12-20,** PR #95, 5330ea9b (§4.4): open files
     and folders, the overview, the compare view, the details pane.
5. **Charts II + hot paths:**
   - charts: flame graph, histogram, scatter;
   - readers: Speedscope, then `.nettrace`;
   - Tempo: the hot-path view and the frame-time timeline.

   Three PRs, as step 4: **5a Charts II — MERGED 2026-12-21,** PR #97, c9934078 (CHARTS.md
   §12); **5b the readers — PR #98** (Speedscope, `.nettrace`, the frame-times CSV, linking a
   benchmark to its trace; §4.5); **5c Tempo's hot-path, distribution and frame-time views —
   BUILT 2026-12-21** on `claude/plan-23-tempo-views`, on top of 5b (§4.6).
6. **Diagrams I + Lattice shell:**
   - diagrams: the surface, camera and zoom/pan input; nodes as elements; the edge layer with
     MSAGL routing; our own placement with containers (static, no animation yet);
   - Lattice: the assembly reader, the selection tree, marking containers.

   This is the first usable Lattice, run on HultUI's own `src/`. Three PRs, as steps 4 and 5:
   - **6a Diagrams I — MERGED (PR #100, 6b98d853)** (DIAGRAMS.md §12): the
     surface, camera, placement, routed edges, golden images and two perf-suite scenarios;
   - **6b Lattice's assembly reader — MERGED (PR #101, 924fd91d)** (§4.7);
   - **6c the Lattice app — MERGED** (PR #106, landed with #107's merge, 5adc0769; §4.8): the
     selection tree, marking containers, the diagram, the details.
7. **Diagrams II:** animated collapse and expand, drill-down with breadcrumbs, edge filters by
   kind, saved views, keyboard and screen reader. Two PRs:
   - **7a Diagrams II in the surface — MERGED** (PR #107, 5adc0769; DIAGRAMS.md §13): changes
     placed in place, moves and fades, hover and selection highlighting, the keyboard, relations
     read to screen readers, the drill-down zoom;
   - **7b Lattice using it — PR #108** on `claude/plan-23-lattice-2` (§4.9): drill-down with
     breadcrumbs, the kinds filter, saved views, the reduced-motion option.
8. **Polish,** a PR each:
   - **8a fix what the apps found — PR #109** on `claude/plan-23-polish-1` (§4.10);
   - **8b write `docs/CHARTS.md` and `docs/DIAGRAMS.md` — PR #110** on
     `claude/plan-23-guides`, on top of #109: the consumer's view, in `docs/MEDIA.md`'s shape,
     linked from `docs/index.md` and the site's table of contents. Both packages joined the API
     reference (`docfx.json`), which had left them out. Every code example compiles against the
     packages (checked in a scratch project, not committed), and the docs build is clean with
     warnings as errors;
   - **8c add both packages to NuGet packaging (29 → 31 packages) — BUILT 2026-12-21** on
     `claude/plan-23-nuget`, on top of #110. Both projects lost `IsPackable` false, so `nuget.yml`
     and `scripts/check_packages.py` take them as framework packages (28, with 3 natives
     packages beside them); their descriptions name every chart kind and the diagrams' moves,
     and each adds search tags to the family's. `docs/PACKAGING.md`, `docs/CI.md`, the package
     README, the repository README and the guides say so. Checked: a Release pack of the solution
     with `ContinuousIntegrationBuild` passes `check_packages.py` but for the four lines a
     Windows pack always fails (the Android builds, the CEF helpers); the two packages carry the
     dll, XML docs, README and icon, an exact `HultUI.Core` dependency and `Msagl` 1.2.1, and
     symbols with repository paths only. A scratch app restored them from the pack (Msagl from
     nuget.org), mounted a chart and a diagram headlessly and routed its edges, under JIT and
     published with NativeAOT (no warnings). Published by 8d's release, 0.1.0-preview.2;
   - **8d release — BUILT 2026-12-21.** The user kept the names Lattice and Tempo and chose 1.0.0
     for their first releases. Each app has a generated icon of the framework's family
     (`scripts/generate-lattice-tempo-icons.py`, `docs/BRAND.md`), set on its exe and its window;
     an Inno Setup installer (`apps/<App>/<App>/Installer/`); a desktop entry and AppStream
     metadata (`packaging/linux/apps/`) and a case in `build-rpm.sh`; and a release workflow,
     `lattice-installer.yml` and `tempo-installer.yml`, which tests the app, its package and the
     headless render tests on Windows and Linux (Tempo's also reads a trace under NativeAOT)
     before the installer and the RPM. Checked: both publish with NativeAOT without trim
     warnings; both installers compile, and renamed copies installed per-user, matched the
     publish byte for byte, made their Start menu and uninstall entries, and uninstalled to
     nothing; each exe carries its icon. The RPMs are first built by a dispatch of each workflow
     on main. Order: PR #113 (8b and 8c on main, merged 3ca8f293), then
     `hultui-v0.1.0-preview.2`; PR #114, a dispatch of both workflows, then `lattice-v1.0.0` and
     `tempo-v1.0.0`.

**Tempo comes first.** Charts are the smaller package, they need only §5.1 (a subset of what
diagrams need), and the perf team can use Tempo on its own captures right away. Lattice needs the
element transform finished and its own placement, so it gets more time behind it.

## 8. Size

| Step | Size | Why |
|---|---|---|
| 0 Spikes | S | DONE |
| 1 Design notes | S | DONE: approved 2026-12-19 |
| 2 Paths and strokes | M | DONE 2026-12-19 |
| 3 Element transform | M (was L) | DONE 2026-12-20: merged (PR #92) |
| 4 Charts I + Tempo shell | L | Built 2026-12-20: Charts I, the readers and the app, three PRs |
| 5 Charts II + hot paths | L | Flame graph rendering and accessibility, `.nettrace` |
| 6 Diagrams I + Lattice shell | L (was XL) | Own placement and MSAGL routing; the IL reader is written (spike) |
| 7 Diagrams II | L | Animated collapse and expand, semantic zoom, accessibility |
| 8 Polish | M | Docs, packaging, release |

## 9. Waiting for plan 17 — over

The plan 17 session ended on 2026-12-18 with its round 22 merged (dd4d65d7). What it changed in
the files step 3 touches was read before writing ELEMENT-TRANSFORM.md: the accessibility walk now
clips nodes to the boxes that hide their overflow (`t_cut`, b997a7ec, c6b479ed), which is the
pattern §3.2 of that note follows; bitmaps drawn at their own size land on whole pixels only while
the canvas moves and scales evenly (e7863bdf), so a camera scale leaves them alone.

## 10. Open questions (each has a default)

1. **Names — decided by the user (2026-12-21):** Lattice and Tempo are kept.
2. **Platforms.** Default: Windows and Linux desktop, the same CI as the other apps, no Android.
3. **External dependencies in Lattice** (BCL, NuGet) as nodes? Default: hidden, with a toggle.
4. **Lattice depth.** Drill down into members inside a type, or stop at types? Default: stop at
   types, and list members in a side panel.
5. **Tempo's compare rule.** Default: mark a change when it passes a threshold (configurable) and
   the confidence intervals do not overlap, and show both numbers.
6. **TraceEvent and NativeAOT — decided by the spike:** in-process under NativeAOT, with a trim
   descriptor and a CI test (§4.2). Neither a JIT build nor `dotnet-trace` is needed.
7. **Manual node positions in Lattice — decided with DIAGRAMS.md (2026-12-19):** no dragging in
   the first version, automatic layout only. Pinning comes later.
