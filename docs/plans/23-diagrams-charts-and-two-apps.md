# Diagrams, charts, and two apps that use them

**Status (2026-12-17): planned, nothing built.** Work waits for the plan 17 performance session to
end (§9). Two new apps drive two new opt-in packages:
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
| Zoom and pan over an element tree | Nothing. `Sticky` already shifts an element at paint, hit-test and accessibility time, with layout left alone. This is the precedent to follow. | A paint-time transform (scale + translate) on an element, honoured by the renderer, hit tester, accessibility tree and screen boxes |
| Pinch and Ctrl+wheel zoom | No pinch or magnify event in Core or the SDL3 layer | Ctrl+wheel and drag-to-pan first. Pinch where SDL3 reports it (check which SDL3 version has pinch events) and on Android touch |
| Tweens | `Animate.Value` with a custom lerp. Layout and visual property tweens. | Nothing for the camera or for node movement. No layout-transition (FLIP) support in Core, and none is needed if the diagram owns its node positions (§6) |
| Tree, table, popover | `TreeView`, `TableView<T>`, `Popover` | — |
| Graph layout | Junction's `GitGraphLayout` (commit lanes only) | A layered layout with nested containers and edge routing (§3.3) |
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
- **Layout** behind an `IDiagramLayout` interface, with one implementation: layered, with nested
  containers. Spike first (§7, step 0): **MSAGL** (Microsoft Automatic Graph Layout, MIT, NuGet
  `AutomaticGraphLayout`) does layered layout with clusters and spline edge routing. Check it for
  NativeAOT warnings, layout time on HultUI's own graph, and how well it handles nested
  containers. Fallback: write a layered layout ourselves (longest-path ranks, barycentre crossing
  reduction, Brandes–Köpf coordinates). That is weeks of work, not days.
- **Animated relayout:** tween each node's box from the old layout to the new one (§6).
- **Keyboard:** arrow keys move between nodes, Enter drills down, Backspace goes up a level.
- **Screen reader:** a tree of containers and nodes. Each node announces its edges as relations,
  for example "references 4 types in HultUI.Text".

### 3.4 The apps
`apps/Lattice` + `apps/Lattice.Core`, and `apps/Tempo` + `apps/Tempo.Core`. The `.Core` projects
hold the readers and models, so they can be tested without a window. Tests go in
`tests/Lattice.Tests` and `tests/Tempo.Tests`. Both apps import `apps/AppRuntime.props`, like the
other apps.

## 4. Readers

### 4.1 Assemblies (Lattice)
- **Project list:** parse `.slnx` (XML), `.sln` (text) and the `ProjectReference` items in each
  `.csproj`. Get each project's built path with `dotnet msbuild <proj> -getProperty:TargetPath`,
  run as a separate process (the app stays NativeAOT-safe). If that fails, scan `bin/`, or let the
  user pick DLLs.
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
- **BenchmarkDotNet JSON** (`--exporters json`, the full report): per benchmark, its full name,
  type, method and parameters; its statistics (mean, standard error, confidence interval,
  percentiles); memory (bytes allocated per operation, GC counts); and its measurements and host
  environment. Read with a source-generated `System.Text.Json` context (NativeAOT).
- **Speedscope JSON:** `shared.frames`, plus profiles that are either sampled (samples and
  weights) or evented (open and close events). It is simple and documented, so the first flame
  graph is built on it.
- **`.nettrace`:** `Microsoft.Diagnostics.Tracing.TraceEvent` (MIT). It builds call stacks from an
  EventPipe file, with managed method names taken from rundown events. Spike first:
  - Does a NativeAOT publish work? TraceEvent uses reflection for its parsers.
  - How large is the package? It ships Windows native helpers.
  - Does it behave the same on Linux?

  If it is not NativeAOT-safe, either Tempo ships as a JIT build, or it converts traces with
  `dotnet-trace convert --format speedscope` as a separate process (which needs that tool
  installed). The spike decides.
- **Linking a benchmark to its trace:** BenchmarkDotNet's `EventPipeProfiler` writes a trace per
  benchmark into the artifacts folder. Match the two by name, after the spike confirms the file
  names.
- **PerfSuite capture JSON:** rows plus metadata (commit, machine, CPU, pinning). Read the format
  from `samples/HultUI.Samples.PerfSuite`. Comparison follows whatever its `--compare` does.
- **`HULTUI_FRAME_TIMES` CSV:** the columns `docs/ENVIRONMENT.md` lists (kind `F`/`I`/`S`, `ms`,
  …).
- **One model for all of them:** a run (source, machine, commit or time) holds benchmarks (id,
  group, parameters). Each benchmark has statistics (mean, error, allocations, measurements) and,
  where there is one, a profile (stack samples).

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

### 5.2 Element transform
- **API:** `.Transform(Matrix3x2)`, or a narrower `.Scale(s)` / `.Translate(x, y)` with an origin.
  The design note decides. Paint-time only: layout ignores it, as it ignores `Sticky`.
- **Honoured by:**
  - `ElementRenderer`: apply the transform before culling, and cull in transformed space;
  - `HitTester`: map the point back through the inverse transform;
  - `AccessibilityTreeBuilder`: report transformed bounds;
  - `ScreenBorderBox` and `ScreenContentBox`, so the focus ring, popovers, headless clicks and
    scroll-into-view all follow.

  These are the places `Sticky` reaches (memory: sticky).
- **Text under scale:** Skia scales the glyphs. Check sharpness at fractional scales on raster
  and GPU, the glyph cache, and caret rectangles for screen readers.
- **Animation:** through `Animate.Value`, plus an `Animate.Transform` helper.
- **Main risk:** this runs on every frame. Only elements that have a transform may pay for it, and
  the perf suite must show no change on scenes without one. These are exactly the files plan 17
  optimises.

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

0. **Spikes**, with no Core changes:
   - MSAGL on HultUI's own assembly graph: layout time, how well it handles nested containers,
     NativeAOT warnings;
   - TraceEvent on a BenchmarkDotNet `EventPipeProfiler` trace: stacks, NativeAOT, size, Linux.

   The results decide §3.3 and §4.2 and are written into this plan.
1. **Design notes:** Core paths and strokes, the Core element transform, the Charts API, the
   Diagrams API. The user approves each.
2. **Core paths, strokes and gradients,** with golden images.
3. **Core element transform:**
   - headless tests for hit testing, accessibility and screen boxes under scale;
   - a perf-suite before/after with no transforms in the scene.
4. **Charts I + Tempo shell:**
   - charts: axes, bar charts (error bars, grouped, diverging), sparkline, line, theming,
     accessibility;
   - Tempo: the BenchmarkDotNet and PerfSuite readers, the overview, the compare view.

   This is the first usable Tempo.
5. **Charts II + hot paths:**
   - charts: flame graph, histogram, scatter;
   - readers: Speedscope, then `.nettrace`;
   - Tempo: the hot-path view and the frame-time timeline.
6. **Diagrams I + Lattice shell:**
   - diagrams: the surface, camera and zoom/pan input; nodes as elements; the edge layer; the
     layered layout with containers (static, no animation yet);
   - Lattice: the assembly reader, the selection tree, marking containers.

   This is the first usable Lattice, run on HultUI's own `src/`.
7. **Diagrams II:** animated collapse and expand, drill-down with breadcrumbs, edge filters by
   kind, saved views, keyboard and screen reader.
8. **Polish:**
   - fix what the apps found;
   - write `docs/CHARTS.md` and `docs/DIAGRAMS.md`;
   - add both packages to NuGet packaging (29 → 31 packages);
   - release.

**Tempo comes first.** Charts are the smaller package, they need only §5.1 (a subset of what
diagrams need), and the perf team can use Tempo on its own captures right away. Lattice needs the
element transform, the riskiest Core change, so it gets more time behind it.

## 8. Size

| Step | Size | Why |
|---|---|---|
| 0 Spikes | S | Two throwaway projects |
| 1 Design notes | S | Four notes, mostly decided here |
| 2 Paths and strokes | M | Small API. Goldens at two scales, allocation tests |
| 3 Element transform | L | Renderer, hit tester, accessibility, screen boxes, scroll-into-view, perf gate |
| 4 Charts I + Tempo shell | L | Axes and ticks are fiddly. Two readers, a new app |
| 5 Charts II + hot paths | L | Flame graph rendering and accessibility, `.nettrace` |
| 6 Diagrams I + Lattice shell | XL | Layout engine wiring, edge routing, IL reader, new app |
| 7 Diagrams II | L | Animated relayout, semantic zoom, accessibility |
| 8 Polish | M | Docs, packaging, release |

## 9. Waiting for plan 17

- **Nothing from §7 starts while the plan 17 performance session runs.** Builds, test suites and
  golden runs load the machine during its timed runs (IDLE-GATE). Steps 2 and 3 also edit the
  renderer, hit tester and accessibility tree builder that it is optimising.
- **That session was not started from this one,** so this one is not told when it ends. The user
  restarts this work.
- **When it ends:** re-read what plan 17 changed in `ElementRenderer`, `HitTester` and
  `AccessibilityTreeBuilder` before writing the §5.2 design note.

## 10. Open questions (each has a default)

1. **Names.** Lattice and Tempo are working names.
2. **Platforms.** Default: Windows and Linux desktop, the same CI as the other apps, no Android.
3. **External dependencies in Lattice** (BCL, NuGet) as nodes? Default: hidden, with a toggle.
4. **Lattice depth.** Drill down into members inside a type, or stop at types? Default: stop at
   types, and list members in a side panel.
5. **Tempo's compare rule.** Default: mark a change when it passes a threshold (configurable) and
   the confidence intervals do not overlap, and show both numbers.
6. **TraceEvent if it is not NativeAOT-safe:** ship Tempo as a JIT build, or require
   `dotnet-trace` for conversion? Decided by the spike.
7. **Manual node positions in Lattice** (drag and remember)? Default: no in the first version,
   automatic layout only. Pinning comes later.
