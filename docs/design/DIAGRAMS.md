# HultUI.Diagrams — design note

**Status (2026-12-19): approved by the user, with the recommended answers (§11).** Plan 23 §3.3,
step 1. Nothing is built yet; this is steps 6 and 7.
A new opt-in package, `HultUI.Diagrams`. Its first user is Lattice (plan 23 §1.1). It rests on
three things: the canvas additions (`docs/design/CANVAS-PATHS.md`), the finished element transform
(`docs/design/ELEMENT-TRANSFORM.md`), and the ArchGraph spike (`spikes/ArchGraph/README.md`),
whose findings change plan 23's layout approach (§4).

## 1. What Lattice needs from it

- A surface showing **nodes** (types, or collapsed namespaces and assemblies) inside nested
  **containers** (namespaces, assemblies), with **edges** between nodes carrying a count and kinds.
- **Pan and zoom** with mouse, keyboard and touchpad.
- **Drill-down:** zoom onto a container, then show its contents as a view of its own, with a way
  back.
- **Collapse and expand** a container in place, animated, without the rest of the picture
  rearranging.
- **Reading a hairball:** the spike's namespace view had 186 edges between 37 nodes. Hovering or
  selecting a node must highlight its edges and dim the rest; edges must be filterable.
- **Keyboard and screen reader** use of all of it.

## 2. The shape

```csharp
// In Lattice's Build(): the app owns the model and the node templates.
Diagram.Surface(_view)                           // DiagramView: nodes, containers, edges
    .Node(n => NodeCard(n))                      // the app's element for a node
    .Container(c => ContainerTitle(c))           // the app's title row for a container
    .EdgeStyle(e => e.Kinds.HasFlag(RefKind.Inherits) ? EdgeLook.Solid : EdgeLook.Dashed)
    .Selected(_selected)
    .OnSelect(n => _selected = n)
    .OnDrill(c => Drill(c))                      // Enter or double-click on a container
    .OnToggle(c => Toggle(c))                    // its collapse button
    .FlexGrow(1)
```

- **`DiagramView`** is plain data the app builds: nodes (id, parent container, collapsed or
  not), containers (id, parent, title) and edges (from, to, count, a tag for styling). Lattice
  builds it from its type graph: what is included, which namespaces are containers, what is
  collapsed, edges summed to what is shown (the spike's `View.Build` does exactly this).
- **Nodes are the app's elements.** Text, icons, buttons, hover styles, focus rings and
  accessibility come with them. The surface only sizes and places them.
- **Edges are drawn by the surface** on one canvas under the nodes.

## 3. Layers

From back to front, all inside one content element that carries the camera's transform:

1. container frames and titles (elements);
2. the edge canvas (retained `CanvasPath`s, arrowheads, count labels);
3. nodes (elements);
4. a highlight layer for the hovered or selected node's edges, drawn over the dimmed rest.

## 4. Placement: our own, stable; MSAGL routes the edges

**What the spike found** (`spikes/ArchGraph/README.md`, Q2 and Q5):

- MSAGL's layered layout with nested clusters works and is fast enough for a screen (130–360 ms
  for 37–160 nodes), but puts the many unconnected types of a namespace side by side in one long
  layer: 3,000 px wide for 60 nodes. Its aspect-ratio and packing settings barely change that.
- **A full re-layout after collapsing one container moved every remaining node,** a median of
  836–979 px. No animation can keep that readable.
- **Keeping every place and routing only the edges again** (`SplineRouter`) took 14–176 ms and
  moved nothing, but left a hole where the container was.

**Other engines were compared too** (`spikes/LayoutCompare/README.md`, 2026-12-18): ELK, dagre and
Graphviz (`dot`, `fdp`, `osage`) against MSAGL on the same graphs, plus a first draft of the
placement below.
- **No engine makes a full view readable.** With every reference drawn (154–422 edges), ELK and
  Graphviz draw hairballs too. With a skeleton of the edges, all the layered engines are readable.
- **ELK has the fewest crossings** (32 against MSAGL's 166 on one view) but sprawls (aspect up to
  16), moves nodes the most on a collapse, and has no .NET implementation.
- **Graphviz `dot`** is the fastest but the widest (aspect up to 36). **dagre** routes edges over
  nodes.
- **MSAGL layered gives the most screen-shaped pictures** (aspect 1.3–1.8). It is the only engine
  that packs a container's unconnected types into a block.
- **No engine is stable under a full re-layout.** Only laying each container out on its own kept
  the other containers still.

**So (decided with the user, 2026-12-19):** a skeleton of edges for placement, placement per
container bottom-up, MSAGL layered for the order inside a container, and MSAGL's router for the
edges:

0. **The skeleton.** Placement sees the transitive reduction of the view's edges (cycles kept
   whole), then each node's strongest *k* (default 2). All edges are still drawn: the ones left
   out of the skeleton are faded until their node is hovered or selected (§5). In the comparison
   the reduction cut Junction's type view from 422 edges to 208, and strongest-one to 86.
1. **First placement of a view,** bottom-up through the containers: inside a container, the items
   (leaves and child containers as fixed boxes) with skeleton edges between them are laid out by
   MSAGL's layered layout, and those with none are packed in rows after them, sorted by name. A
   container's size is its content's plus its title. Containers are then placed in their parent
   the same way. The comparison's own ranked rows had 2–10× MSAGL's crossings, so MSAGL orders
   them.
2. **Collapse:** the container's box shrinks to a node's size where it is, and its parent closes
   the gap along the axis it was laid out in, keeping every sibling's order. Ancestors shrink in
   turn. Nothing else moves.
3. **Expand:** the reverse. The node grows into its container's box and its siblings move apart
   to make room, in the same order.
4. **Edges:** routed by MSAGL's `SplineRouter` off the UI thread once the nodes have settled,
   with nodes and container frames as obstacles. Spline routing only: bundling routed nothing on
   the spike's large view, and rectilinear took over 10 minutes there.
5. **A drill-down is a new view,** so it gets a fresh first placement. The zoom animation hides
   the change.

A view's placement is kept for the session (and saved with Lattice's view settings), so going
back up a level restores the picture the user left.

`IDiagramPlacement` keeps placement replaceable: ELK (ported, or `elkjs` in an embedded
JavaScript engine) or a commercial engine can be tried later behind it without changing the
surface.

## 5. Edges

- **Look:** width by count on a log scale (the spike's SVGs), solid or dashed by the app's
  `EdgeStyle` (for example "inherits" solid, "uses" dashed), an arrowhead at the target, the count
  at the midpoint (`CanvasPath.PointAt(0.5)`) when the edge is long enough.
- **Hover and selection:** a spatial grid of the flattened edges finds the edge under the pointer
  (within 4 px). Hovering a node or an edge, or selecting a node, draws its edges and their ends at
  full strength and dims everything else to 25 %. With the skeleton (§4, step 0), this is what
  makes a 186-edge view readable.
- **Edges outside the skeleton** are routed like the rest but drawn faded (about 15 %) until one
  of their ends is hovered or selected, so placement follows the strong dependencies and the
  weak ones stay findable.
- **Filtering** is the app's: Lattice drops edge kinds or counts below a threshold from the
  `DiagramView`, and the surface fades the removed edges out.

## 6. The camera

- **The transform:** one `Transform2D` on the content element (ELEMENT-TRANSFORM.md), so hit
  testing, popovers, focus moves and the accessibility tree follow it, and culling stays on under
  scale.
- **Input** (a `ZoomPanController` the flame graph can reuse):
  - Ctrl+wheel and touchpad pinch zoom at the pointer; the wheel and Shift+wheel pan; dragging
    the background pans;
  - keyboard: + and − zoom (with the shortcut registry's Swedish key positions), 0 fits the view,
    arrow keys with Ctrl pan;
  - zoom limited to 0.1×–4×.
- **`ZoomTo(rect, animated)`** tweens scale and translation together (ease-in-out, about 350 ms).
- **`IRevealHost`:** Tab or a screen reader moving to a node out of view pans the camera to it.

## 7. The animations

- **Drill-down:**
  1. the camera zooms onto the container's box (about 350 ms);
  2. the new view (the container's contents at full size) replaces the old under the same camera,
     cross-fading over about 150 ms (opacity groups bounded by their paint bounds);
  3. the breadcrumb grows a level. Backspace, Alt+Left or the breadcrumb plays it in reverse,
     back to the placement the user left.
- **Collapse and expand:** nodes and frames tween from the old placement to the new (about 250
  ms); edges fade out at the start and back in on their new routes once routing finishes. A toggle
  while a tween runs cancels it and starts from where things are.
- **Reduced motion:** a surface option that jumps with no tweens.

## 8. Keyboard and screen reader

- **Tab** enters the surface at the selected node (or the first), and leaves it to the next
  control. Inside it, arrow keys move to the nearest node in that direction (`FocusTraversal`,
  correct under the camera once ELEMENT-TRANSFORM.md lands).
- **Enter** on a container drills down. **Space** collapses or expands it. **Backspace** goes up a
  level.
- **Screen reader:** containers are groups named by their title; nodes are the app's elements.
  A node's description lists its edges ("references 4 types in HultUI.Text, referenced by 2 in
  Junction.Git"), since screen readers have no common way to read relations between items.

## 9. Package and tests

- **`src/HultUI.Diagrams`**, referencing `HultUI.Core` and `Msagl` 1.2.1 (MIT, netstandard2.0, no
  dependencies, 1.8 MB, zero trim or AOT warnings in the spike). 30 → 31 packages.
- **Unit tests:** placement (ranks, grid packing, container sizes), collapse and expand (siblings
  keep order, nothing outside the parent chain moves), edge hit testing.
- **Headless tests:** pan and zoom input, `ZoomTo`, drill-down and back, keyboard moves, focus
  reveal through the camera, accessibility names and descriptions; golden images of a small
  diagram at 1.0 and 1.5 scale.
- **Perf suite:** a 300-node, 1,000-edge view panned and zoomed; a collapse in it.

## 10. Size

- **Diagrams I** (surface, camera, input, placement, edges, static): **L**.
- **Diagrams II** (animated collapse and expand, drill-down, highlight and dimming, keyboard and
  screen reader): **L**.

Plan 23 had Diagrams I at XL with an MSAGL layout. Owning placement is more code than calling
MSAGL, but MSAGL's layout needed working around (wide layers, instability) at least as much.

## 11. Decisions (the user, 2026-12-19)

1. **Keep MSAGL,** with a skeleton of the edges for placement (§4): MSAGL layered inside each
   container, our own bottom-up container placement, its router for the edges, and the edges
   outside the skeleton faded until hovered. ELK, dagre and Graphviz were compared and not taken
   (`spikes/LayoutCompare/README.md`).
2. **Nodes are the app's elements** (§2), not a fixed look the surface draws itself.
3. **No dragging nodes by hand** in the first build.
4. **In a drill-down view,** what lies outside the container is shown as collapsed neighbour nodes
   around it, as the spike's view B did.
5. **Names:** `Diagram.Surface`, `DiagramView`, `IDiagramPlacement`, `ZoomPanController`,
   `EdgeLook`.

## 12. As built: Diagrams I (2026-12-21, plan 23 step 6a)

`src/HultUI.Diagrams` (not packed until step 8), `tests/HultUI.Diagrams.Tests`. Static: no
animation, drill-down, hover or keyboard moves between nodes yet (step 7).

- **API:** `Diagram.Surface(view)` returns a `DiagramSurfaceElement` with `.Node(...)`,
  `.Container(...)` (the title's element), `.EdgeStyle(...)`, `.Selected(id)`, `.OnSelect(...)`,
  `.Placement(...)`, `.ReducedMotion()` and `.FitOnReshape()` (added in step 6c for Lattice: fit
  again whenever a view of another shape is placed); it exposes `Camera`, `Placed`, `EdgesRouted`,
  `NodeElement(id)` and `EdgeAt(point)`. `DiagramView` checks its input (unique ids, containers
  that exist and do not hold themselves, edges between its nodes), drops self edges and adds up
  repeated ones. `DiagramTheme` is a theme extension. Without a `.Node(...)` template a node is
  its label in a themed card.
- **Measuring before placing.** Each node's and title's element sits in a host that reports its
  size from `LayoutChangedEvent`. While measuring, the content and every frame are 100,000 units
  wide, so nothing wraps. The content's last child, a 0-or-1-pixel "tick", is nudged, and its
  layout event comes after every host's in the same pass. That is where placement runs and puts
  everything in its place. Layout's own rounds settle it, so the first frame drawn is placed and
  fitted. A rebuild with an equal view keeps the places and patches each node's element
  (`TreeDiffer.TryPatch`). A view of another shape, or a node whose size changes, places again.
- **`DiagramLayout` gained `Titles`,** where each container's title goes, so the surface does
  not work it out again.
- **Edges:**
  - **Routing.** Straight lines from border to border are drawn at once. MSAGL's spline router
    runs on the thread pool, and its result is posted back through the UI thread's
    `SynchronizationContext` (inline when there is none). If MSAGL throws, the straight lines stay
    and a line goes to stderr.
  - **Obstacles.** Container titles are routing obstacles too, so lines into a frame go around
    its name.
  - **Layers.** Lines and arrowheads are drawn under the frames. Counts are drawn on a second
    layer above them, so a frame's fill or title cannot hide one.
  - **Faded edges.** Edges outside the skeleton are drawn at 25 %, not §5's 15 %: at 15 % on a
    tinted frame they were nearly invisible.
- **Camera:** the content's `Transform2D` is `scale` about its centre plus `offset − (1 − scale) ×
  centre`, so a content point `p` lands at `offset + scale × p`. The first placement fits the
  view at most at full size, and 0 fits it the same way (24 units of padding). The 24-unit
  margin around the diagram is background, so a drag there pans. Touchpad pinch is not built:
  Core has no pinch event yet.
- **Selection** is the app's: a press on a node's element calls `OnSelect`, and the surface rings
  the node given to `.Selected(...)`.
- **Tests (30):**
  - 15 unit tests: the view's checks, the skeleton (shortcuts dropped, cycles kept, the strongest
    *k*, a 20,000-node chain without recursion), placement (containment, no overlaps, callers
    above callees, rows by name, the same result every time, title width), routes clear of other
    boxes, straight edges cut at the borders, and edge hit testing;
  - 11 headless tests: placed and fitted in the first frame, groups named by title, routing and
    `EdgeAt`, Ctrl+wheel zoom at the pointer, the wheel and drag pan, + − 0, selection, a rebuild
    keeping places and elements, a growing node placing again, nodes added and removed, and Tab
    panning to a node out of view;
  - golden images at 1 and 1.5, light and dark, with routed edges.
- **Perf suite** (`diagrams/`): 300 nodes in 12 namespaces with 1,000 edges.

  | What | Median | Notes |
  |---|---|---|
  | One step of zoom and pan | 3.6 ms | All of it render; no layout runs |
  | Placing again after one label grows | 291 ms | 63 MB allocated. MSAGL's placement takes 120–170 ms of it, on the UI thread. Routing takes about 600 ms, off the UI thread |

  Fine for a view the user just changed, but a hitch. The levers for step 7 are placing off the
  UI thread (keeping the old places on screen meanwhile) and re-placing only the container whose
  node changed. The full view came out 7,339 × 8,814 units, which fits at the 0.1× floor: the
  spike's finding that no engine makes a full view readable stands, and Lattice will start from a
  selection.
