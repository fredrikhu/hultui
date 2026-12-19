# LayoutCompare: graph layout engines against MSAGL (plan 23, step 0)

**2026-12-18.** The user found the MSAGL layouts from `spikes/ArchGraph` poorly laid out and asked for
alternatives to be evaluated before the diagrams design (`docs/design/DIAGRAMS.md`) is approved.

**Decision (the user, 2026-12-19): keep MSAGL,** with the skeleton of edges and per-container
placement this README recommends (item 5 below).
This spike lays the same graphs out with 12 engine setups, draws every result in one style, and
measures each. Not in `HultUI.slnx`; nothing here ships.

## Short answer

1. **No engine makes the full views readable.** With every reference drawn (154–422 edges between
   37–159 nodes), ELK and Graphviz draw hairballs too. The pictures the user saw (view C: 159
   types, 422 edges) look bad mainly because of the input, not the engine.
2. **The number of edges shown decides readability.** Keep each node's one or two strongest
   edges, or apply a transitive reduction (drop A→C when A→B→C exists), and the layered engines
   all draw readable pictures. So whatever engine Lattice uses, it lays out a reduced skeleton and
   draws the other edges on hover or selection.
3. **On the reduced views, no engine is best at everything:**
   - **ELK** (Eclipse Layout Kernel) has the fewest crossings (32 against MSAGL's 166 on `c-tr`)
     and never routes an edge over a node. But it sprawls (aspect 3.5–16 on the type views), its
     wrapping and packing options do nothing once containers nest two deep, and it moves nodes
     the most on a collapse. It has no .NET implementation.
   - **Graphviz `dot`** is the fastest (7–59 ms, even as WASM) with competitive crossings, but the
     widest (aspect 4.9–36). It is a native C library.
   - **MSAGL layered** gives the most screen-shaped pictures (aspect 1.3–1.8). It is the only
     engine that packs a container's unconnected types into a block: 2,045×1,542 px against ELK's
     10,652×670 on `c-k1`. Its crossings are 1.5–5× ELK's. It is pure .NET and NativeAOT-clean.
   - **dagre** is the weakest layered engine: it routes edges over nodes (12–302 per view) and is
     wide.
   - **Force-directed** layouts (Graphviz `fdp`, MSAGL incremental) are compact (`fdp`) or come out
     as thin columns (MSAGL incremental, aspect 0.1–0.2), with many crossings.
   - **Graphviz `osage`** packs containers well but does not route edges.
4. **No engine is stable.** A full re-layout after collapsing one container moved 39–107 of the
   111 other nodes more than 100 px with every engine. The only placement that kept anything still
   was the bottom-up sketch (`own-sketch`): each container is laid out on its own, so collapsing
   one changes only its parent's contents. Its other containers did not move at all (median 0 px).
5. **Recommendation: keep MSAGL; do not switch to ELK, Graphviz or dagre.** Change DIAGRAMS.md
   instead:
   - lay out a **skeleton** of edges (transitive reduction, then each node's strongest *k*,
     adjustable), and draw the rest on hover or selection;
   - **lay out each container on its own, bottom-up** (stability), with MSAGL's layered layout for
     the order inside it;
   - **collapse and expand as local changes** (shrink or grow in place, siblings close up), as
     DIAGRAMS.md §4 already proposes. A full re-layout happens only for a new view or an explicit
     "tidy up", animated.

   ELK is the option if crossings matter more than shape and dependencies. It would mean porting
   ELK layered to C# (large) or running `elkjs` in an embedded JavaScript engine (untested).

## What was compared

**Views** (from `spikes/ArchGraph --export`; node size `label × 7 + 16` × 26 px, 16 px between nodes,
40 px between layers, a 30 px title band per container, for every engine):

| Key | View | Nodes | Containers | Edges |
|---|---|---|---|---|
| `a` | HultUI + Junction namespaces in assembly containers | 37 | 13 | 186 |
| `a5` | `a`, edges of 5+ references | 37 | 13 | 154 |
| `a-tr` | `a`, transitive reduction (3 cycles kept whole) | 37 | 13 | 113 |
| `a-k2` | `a`, each node's 2 heaviest outgoing edges | 37 | 13 | 61 |
| `b` | drilled into HultUI.Core.Layout | 60 | 2 | 278 |
| `c` | Junction's types in namespace containers, HultUI assemblies collapsed (what the user saw) | 159 | 5 | 422 |
| `cs` | `c`, structural edges only (inherits, implements, fields, creates) | 159 | 5 | 303 |
| `c-tr` | `c`, transitive reduction (no cycles at type level) | 159 | 5 | 208 |
| `c-k1` | `c`, each node's heaviest outgoing edge | 159 | 5 | 86 |
| `cg` | `c` with Junction.GitLab collapsed (the stability test) | 112 | 4 | 282 |
| `d` | every HultUI.Core type (timing only) | 532 | 19 | 2,507 |

**Engines:**

| Key | Engine and settings | Licence | Runs in |
|---|---|---|---|
| `msagl-sugiyama` | MSAGL 1.2.1 layered, spline edges (ArchGraph's settings) | MIT | .NET |
| `msagl-sugiyama-tuned` | + aspect ratio 1.6, compact packing | | |
| `msagl-incremental` | MSAGL force-directed with clusters (`FastIncrementalLayoutSettings`) | | |
| `own-sketch` | DIAGRAMS.md §4's placement, first draft: containers bottom-up, ranked rows inside, unconnected items packed below; MSAGL's spline router | ours | |
| `hybrid-msagl` | `own-sketch`'s container packing, MSAGL layered inside each container | | |
| `elk-layered` | ELK 0.10.2 (`elkjs`) layered, containers in one layout (`INCLUDE_CHILDREN`), orthogonal edges | EPL-2.0 | Node.js |
| `elk-layered-spline` | the same, spline edges | | |
| `elk-layered-aspect` | + aspect ratio 1.6, model order | | |
| `elk-layered-wrap` | + graph wrapping and component compaction | | |
| `dagre` | `@dagrejs/dagre` 1.1.8, compound graph | MIT | Node.js |
| `graphviz-dot` | Graphviz `dot` via `@hpcc-js/wasm-graphviz` 1.32.1, clusters, `newrank` | EPL-1.0 (Graphviz) | Node.js (WASM) |
| `graphviz-fdp` | Graphviz `fdp` (force-directed) with clusters | | |
| `graphviz-osage` | Graphviz `osage`: clusters packed, edges not routed (drawn straight here) | | |

**Measures** (`report.mjs`): size and aspect ratio of the picture; fill (node area ÷ picture
area); crossings between edges that share no end node (curves flattened); "through" (an edge
passes over an unrelated node's box); mean edge length; broken containers (nodes outside their
container, overlaps); and for `c` → `cg`, how far the 111 remaining nodes move with a full
re-layout, after removing the median shift of the whole picture.

**Not tested:**
- **yFiles for .NET**: commercial. By its documentation, its hierarchic layout has an incremental
  mode that works with groups and keeps existing positions, which no engine here does.
- **MindFusion Diagramming** and **Syncfusion Diagram**: commercial.
- **OGDF**: C++, GPL.
- **GraphShape** (MIT, a Graph# fork): by its algorithm list, its only layout for nested
  containers is force-directed (compound FDP), the family that did worst here.

## Results

Full tables for all ten views are in `results/metrics.txt`; the pictures in `results/svg/`. Times
are warm (second run in the process). Node.js times are not .NET times, and Graphviz as WASM is
slower than native. Picture size is in px at node height 26.

**`a-k2`: namespaces, each node's 2 strongest edges (37 nodes, 61 edges)**

| Engine | ms | Size | Aspect | Fill | Crossings | Over nodes |
|---|---|---|---|---|---|---|
| msagl-sugiyama | 30 | 1456×822 | 1.77 | 6 % | 270 | 0 |
| own-sketch | 20 | 624×1120 | 0.56 | 10 % | 441 | 0 |
| hybrid-msagl | 17 | 1839×1080 | 1.70 | 3 % | 282 | 0 |
| elk-layered | 49 | 1360×1156 | 1.18 | 4 % | 114 | 0 |
| dagre | 43 | 2219×796 | 2.79 | 4 % | 147 | 7 |
| graphviz-dot | 7 | 2183×446 | 4.90 | 7 % | 81 | 1 |
| graphviz-fdp | 23 | 1075×957 | 1.12 | 7 % | 220 | 0 |

**`c-tr`: Junction's types, transitive reduction (159 nodes, 208 edges)**

| Engine | ms | Size | Aspect | Fill | Crossings | Over nodes |
|---|---|---|---|---|---|---|
| msagl-sugiyama | 73 | 4414×2518 | 1.75 | 4 % | 166 | 0 |
| own-sketch | 75 | 1348×2696 | 0.50 | 11 % | 1,093 | 0 |
| hybrid-msagl | 69 | 5553×3844 | 1.44 | 2 % | 153 | 0 |
| elk-layered | 74 | 7820×2239 | 3.49 | 2 % | 32 | 0 |
| dagre | 224 | 10073×2140 | 4.71 | 2 % | 225 | 68 |
| graphviz-dot | 20 | 7305×820 | 8.91 | 7 % | 203 | 0 |
| graphviz-fdp | 336 | 2514×2522 | 1.00 | 7 % | 1,580 | 0 |

**`c-k1`: Junction's types, each node's strongest edge (159 nodes, 86 edges)**

| Engine | ms | Size | Aspect | Fill | Crossings | Over nodes |
|---|---|---|---|---|---|---|
| msagl-sugiyama | 28 | 2045×1542 | 1.33 | 13 % | 20 | 0 |
| own-sketch | 52 | 1834×1964 | 0.93 | 12 % | 171 | 0 |
| elk-layered | 47 | 10652×670 | 15.90 | 6 % | 0 | 0 |
| dagre | 54 | 11951×970 | 12.32 | 4 % | 0 | 12 |
| graphviz-dot | 10 | 12003×331 | 36.24 | 10 % | 0 | 0 |

**`c`: what the user saw (159 nodes, 422 edges):** every engine has 1,467 crossings (ELK) or more,
up to 10,493 (`own-sketch`). None is readable.

**Collapsing Junction.GitLab (`c` → `cg`), full re-layout:**

| Engine | Median move | 90th percentile | Moved > 100 px |
|---|---|---|---|
| msagl-sugiyama | 398 px | 1,316 px | 64 of 111 |
| own-sketch | 0 px | 853 px | 42 of 111 |
| hybrid-msagl | 472 px | 1,058 px | 64 of 111 |
| elk-layered | 1,133 px | 2,792 px | 105 of 111 |
| dagre | 21 px | 3,589 px | 39 of 111 |
| graphviz-dot | 271 px | 1,261 px | 79 of 111 |
| graphviz-fdp | 495 px | 1,399 px | 64 of 111 |
| graphviz-osage | 60 px | 750 px | 52 of 111 |

**Scale (`d`: every HultUI.Core type, 532 nodes, 19 containers, 2,507 edges), warm**
(`results/stress.txt`; MSAGL from `spikes/ArchGraph/results/run-jit.txt`):

| Engine | Time |
|---|---|
| graphviz-osage (no edge routing) | 0.36 s |
| msagl-sugiyama, spline edges (.NET JIT; 2.1 s NativeAOT) | 1.8 s |
| graphviz-dot | 4.2 s |
| elk-layered (any of the four setups) | 4.2 s |
| dagre | 27 s |
| graphviz-fdp | 33 s |

Nothing is interactive at that size, which is one more reason to lay out a skeleton, one view at a time.

## Findings that change the design

- **A skeleton, not all edges.** View C's references reduce to 208 edges by transitive reduction
  (no type-level cycles in Junction) and 86 by keeping each type's strongest edge. Namespace views
  have cycles (view A: 3, the largest 13 namespaces), which a reduction keeps whole.
- **Stability comes from structure, not the engine.** Laying each container out on its own is what
  kept `own-sketch`'s other containers still. The hybrid was not more stable than MSAGL as built,
  because MSAGL re-lays out the container that changed. Only DIAGRAMS.md §4's local collapse
  (shrink in place, close the gap) avoids that.
- **`own-sketch`'s own ordering is not good enough.** It had 2–10× MSAGL's crossings. Inside a
  container, use MSAGL's layered layout (as the hybrid does) rather than our ranked rows.
- **ELK's sprawl is structural.** With `INCLUDE_CHILDREN`, ELK places all of a container's
  unconnected nodes in one layer. Graph wrapping and component compaction (`elk-layered-wrap`)
  made the namespace views squarer (aspect 0.42 → 1.08 on `a-tr`, same crossings), but changed
  nothing on the views with two levels of containers (`b`, `c` and its variants), which are the
  ones that sprawl.

## Running it

```powershell
dotnet build spikes/ArchGraph -c Release
dotnet run -c Release --no-build --project spikes/ArchGraph -- apps/Junction/bin/Release/net11.0 --export spikes/LayoutCompare
cd spikes/LayoutCompare
npm install --ignore-scripts
node reduce.mjs                       # a-tr, a-k2, c-tr, c-k1
cd ../..; dotnet run -c Release --no-build --project spikes/ArchGraph -- --layout-graphs spikes/LayoutCompare a-tr a-k2 c-tr c-k1; cd spikes/LayoutCompare
node run.mjs                          # ELK, dagre, Graphviz on every graph but d
node report.mjs                       # compare.html, compare-<graph>.html, svg/, metrics.txt
node run.mjs --stress                 # each engine on d, 120 s cap
```

`compare.html` holds every table; `compare-<graph>.html` holds one view's pictures inline (the
browser pane opens a local page without the files it links, and one page with all of them is
over its 5 MB limit). The generated folders are not committed; `results/` keeps the tables and
the pictures of the two reduced views.
