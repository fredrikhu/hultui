# ArchGraph spike (plan 23, step 0)

A throwaway that answers whether **Lattice** (plan 23 §1.1) can get its type graph from built
assemblies with `System.Reflection.Metadata`, and whether **MSAGL** can lay that graph out with
namespaces as nested containers. Not in `HultUI.slnx`. Run 2026-12-18 on the desk machine
(i7-14700K, Windows 11), .NET SDK 11.0.101, on `apps/Junction` built in Release: Junction.dll and
the 12 HultUI assemblies it ships with (4.3 MB).

```
dotnet build apps/Junction -c Release
dotnet run -c Release --project spikes/ArchGraph -- apps/Junction/bin/Release/net11.0 spikes/ArchGraph/results
dotnet run -c Release --project spikes/ArchGraph -- apps/Junction/bin/Release/net11.0 spikes/ArchGraph/results --stability
dotnet publish spikes/ArchGraph -c Release -r win-x64 -p:PublishAot=true -o spikes/ArchGraph/publish
dotnet run -c Release --project spikes/ArchGraph -- --check-il      # the IL operand table against OpCodes
```

`results/` holds the runs (`run-jit.txt`, `run-aot.txt`, `run-stability*.txt`, `publish-aot.log`)
and six of the layouts as SVG (open them in a browser): views A–C with spline edges, and the
collapse experiment before, after a full re-layout, and with places kept (`e-*`). A run writes
every mode's SVG; the rest (5 MB) were not kept.

**Package:** `Msagl` 1.2.1, the ID the MSAGL README names, published by MSAGL's author (levnach)
with github.com/Microsoft/automatic-graph-layout as its project URL. netstandard2.0, no
dependencies, one 1.8 MB DLL. Not `AutomaticGraphLayout`: that ID is owned by an unrelated
personal account and was last updated in 2021.

## Answers

### Q1. Can System.Reflection.Metadata give Lattice its graph? Yes, in about 100 ms.

- **922 top-level types, 13,538 type-to-type edges** (4,288 between the 13 assemblies, 9,250 to
  external ones: BCL, SkiaSharp, SDL3-CS, TextMateSharp, Markdig, …), from 22,579 method bodies
  (1.7 MB of IL).
- **Read time:** 118 ms the first time in a JIT process, 100 ms the second; 64–68 ms in the
  NativeAOT build, cold or warm. The AOT exe's very first run read in 969 ms, once (§Traps).
- **Kinds seen on inside edges:** calls 3,085, signatures 2,423, fields 1,326, creates 1,261, uses
  870, implements 217, inherits 105, attributes 0 (every attribute HultUI uses is the BCL's).
- **Spot checks pass:** `JunctionApp → Application` (field, signature, calls ×15),
  `Application → SdlWindowingPlatform` (creates, uses ×4), `TextInputElement → Element`
  (signature, calls ×78), `TableView<T> → VirtualListElement<T>` (signature, calls ×3).
- **Folding works as planned:** nested types into their top-level type, 108 compiler-generated
  top-level types (`<PrivateImplementationDetails>`, anonymous types) left out, generic
  instantiations into their definition, `System.Runtime`/`netstandard`/`mscorlib` into one BCL.
- **The IL walk is ~60 lines** (`TypeGraph.cs`, `Il`): the operand table checks clean against
  `System.Reflection.Emit.OpCodes` (`--check-il`), and no body token failed to resolve.

### Q2. Can MSAGL lay it out with nested containers? Yes. Quality is the problem, not speed.

Layered layout (`SugiyamaLayoutSettings`, which runs `InitialLayoutByCluster` when there are
clusters), spline edges, warm times in the JIT build (AOT in brackets):

| View | Leaves | Containers | Edges | Spline | Bundled | Rectilinear |
|---|---|---|---|---|---|---|
| A. namespaces, assemblies as containers | 37 | 13 | 186 | 355 ms (144) | 1,105 ms (432) | 946 ms (911) |
| B. drilled into HultUI.Core.Layout | 60 | 2 | 278 | 129 ms (192) | 584 ms (741) | 1,217 ms (1,597) |
| C. Junction's types, HultUI collapsed | 159 | 5 | 422 | 241 ms (211) | 1,210 ms (1,576) | 2,596 ms (3,600) |
| D. stress: all 532 HultUI.Core types | 532 | 19 | 2,507 | 1,755 ms (2,063) | 3,541 ms (4,886), **0 of 2,507 edges routed** | **over 10 minutes; stopped** |

- **Every edge was routed** in A–C in every mode. Bundling silently routes nothing on D.
  Rectilinear on D never finished.
- **The layouts are wide.** B is 3,004 × 1,393 px for 60 leaves, D 37,847 × 8,074 px. A
  namespace is mostly types with no edges between them (enums, records, small structs), and a
  layered layout puts unconnected nodes side by side in one layer. `AspectRatio`,
  `PackingAspectRatio` and `PackingMethod.Compact` ("+tuned" rows in the runs) change little:
  B goes to 3,182 × 2,432, D gets worse (38,256 × 24,173).
- **Container titles overlap** when a container is narrower than its title (A: the two
  Accessibility assemblies). `RectangularClusterBoundary.MinWidth` fixes it ("+tuned").
- **The pictures are hairballs at namespace level** (A: 186 edges between 37 nodes). Lattice
  needs edge filters by kind, a minimum count, and highlighting on hover or selection whatever
  the layout engine; plan 23 §1.1 already has the filters.

### Q3. Is it fast enough? For one screen, yes; not on every keystroke.

130–360 ms for a screen of 37–160 nodes, off the UI thread, is fine before a drill-down's zoom
animation (which takes about 350 ms anyway). 1.5–1.8 s for 532 nodes says a whole large assembly
must not be one view: semantic zoom (plan 23 §6) keeps each view small.

### Q4. NativeAOT? Clean.

`dotnet publish -p:PublishAot=true`: **zero** IL2xxx/IL3xxx warnings (`publish-aot.log`), and
the exe (6.1 MB, MSAGL included) gives the same graph and layouts as the JIT build.

### Q5. What does collapsing a container do? A full re-layout moves everything.

`--stability` collapses one container and compares a full re-layout with keeping every place and
routing only the edges again (`SplineRouter` on fixed positions):

| Collapse | Full re-layout | Nodes that stayed moved (median / 90th / max) | Edges only |
|---|---|---|---|
| "GitLab" (48 leaves) in view C | 417 ms (AOT 137) | 836 / 1,545 / 2,463 px, all 111 moved > 100 px (diagonal 4,422 px) | 176 ms (AOT 84), 282/282 routed |
| "HultUI.Core" (18 leaves) in view A | 68 ms (AOT 16) | 979 / 1,507 / 1,893 px, all 19 moved > 100 px (diagonal 2,439 px) | 49 ms (AOT 14), 49/49 routed |

A re-layout after one collapse puts every remaining node somewhere else, which no animation can
make readable: the user's mental map is gone. Keeping places and re-routing works and is quick,
but leaves a hole where the container was (`e-route-only.svg`): the container's parent and
neighbours must close up around the smaller node.

### Q6. Finding a project's built DLL: `dotnet msbuild -getProperty:TargetPath` works, 270 ms a project.

`dotnet msbuild apps/Junction/Junction.csproj -getProperty:TargetPath -p:Configuration=Release`
prints the DLL's path in 271–275 ms (295 ms for two properties, which it prints as JSON). A
solution of 30 projects is 8 s one at a time, so Lattice should look in the conventional
`bin/<Configuration>/<TargetFramework>/<AssemblyName>.dll` first, ask MSBuild only where that
misses, and run those asks in parallel.

## What this means for plan 23

- **Lattice's reader: System.Reflection.Metadata as planned.** Nothing to change.
- **MSAGL for edge routing, and for a view's first placement at most.** HultUI.Diagrams should
  own node placement:
  1. a view's first placement (MSAGL layered, or a simpler layered pass of our own);
  2. unconnected or weakly connected leaves packed in a grid inside their container instead of
     one long layer;
  3. collapse and expand as local changes: the container shrinks to a node in its place (or the
     node grows into the container), and its parent and siblings close up or make room while
     keeping their order;
  4. edges routed again with `SplineRouter` (14–176 ms) after the nodes settle: they fade out
     while nodes move and fade back in, as plan 23 §6 already says.
- **Spline routing only.** Bundling fails on large views and rectilinear is far too slow.
- **A drill-down is a new view,** so a fresh placement is fine there: the zoom hides the change.

## Traps

- **MSAGL looks up each cluster's settings by `UserData`, the root cluster's too.**
  `LayoutHelpers.CalculateLayout` throws `ArgumentNullException ('key')` unless
  `graph.RootCluster.UserData` is set to something.
- **`reader.Offset += 4 * reader.ReadInt32()` is wrong** for `BlobReader` (a struct with a
  position): C# reads `Offset` before `ReadInt32` moves it, so a `switch` operand landed 4 bytes
  short and the walk read garbage tokens. Read the count into a local first.
- **Bundled routing fails silently** on large graphs (no exception; `edge.Curve` stays null).
  Count routed edges.
- **The very first run of a freshly published exe read 14× slower** (969 ms vs 66 ms cold in
  the next run). Probably the virus scanner meeting a new exe. Time a second run.
