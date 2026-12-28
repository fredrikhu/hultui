# HultUI.Diagrams — design note

**Status (2026-12-21): approved by the user, with the recommended answers (§11). Built: Diagrams I
(plan 23 step 6, §12), Diagrams II (step 7, §13) and the fixes the apps found (step 8a, §14).**
How to use it is [docs/DIAGRAMS.md](../DIAGRAMS.md); this note keeps the design and the reasons.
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
- **Reduced motion:** a surface option that jumps with no tweens. Not set, it follows the desktop (plan
  25, step 2.8).

## 8. Keyboard and screen reader

- **Tab** enters the surface at the selected node (or the first), and leaves it to the next
  control. Inside it, arrow keys move to the nearest node in that direction (`FocusTraversal`,
  correct under the camera once ELEMENT-TRANSFORM.md lands).
- **Enter** on a container drills down. **Space** collapses or expands it. **Backspace** goes up a
  level.
- **Screen reader:** containers are groups named by their title; nodes are the app's elements.
  A node's description lists its edges ("references 4 types in HultUI.Text, referenced by 2 in
  Junction.Git"), since screen readers have no common way to read relations between items.
- **One edge at a time** (plan 25, step 3.5b): Shift and an arrow go through the focused node's edges, Enter
  follows one, Escape goes back. The edge is a focused link in its node, made for the step: one element at
  most, however many edges there are. Why these keys: "Shift and an arrow go through a node's edges" in
  `docs/DECISIONS.md`.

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
  node changed. Step 7 took the second (§13). Step 8a found most of the rest was the previous
  routing running on, and fixed that instead (§14). The full view came out 7,339 × 8,814 units, which fits at the 0.1× floor: the
  spike's finding that no engine makes a full view readable stands, and Lattice will start from a
  selection.

## 13. As built: Diagrams II (2026-12-21, plan 23 step 7a)

The surface half of step 7, on top of 6c. Lattice using it (drill-down with breadcrumbs, the
kinds filter, saved views, the reduced-motion option) is step 7b.

- **Changes in place.** `IDiagramPlacement` gained `Update(before, placed, after, sizes)`, which
  returns null by default (place afresh). `LayeredPlacement.Update` keeps every box where it was
  when everything outside the toggled containers has the same parent in both views. A container
  collapses to a node with its id, or a node expands to a container with its id; nodes may change
  size, and edges and labels may change.
  - A collapsed container's node sits at the frame's top left. An expanded node's frame grows
    from the node's top left, its contents placed as a first placement would place them.
  - Siblings close the gap or make room, keeping their order. A container's children are grouped
    into bands by their vertical extents. Within a band, the ones after a changed box move by its
    change in width; bands below move by the growth of the ones above. Each ancestor keeps its top
    left and fits its new contents.
  - Anything else returns null and places afresh: a node moving to another container, a
    container whose title changes height, or siblings that would overlap.
- **Moves** (§7). Every box tweens from where it is drawn to its new place over `MoveDuration`
  (250 ms, ease in and out).
  - What leaves stays as a ghost for the move, hidden from readers and from hit testing, and fades
    out. A collapsing frame shrinks into its node, and an expanding frame grows out of its node.
    The fades are staggered: what leaves is gone by 40 % of the way, and what arrives comes in from
    30 %, so a node and the frame that replaces it barely overlap.
  - Frames clip their contents while they move. Each node and title is held at the width it was
    placed at (`MinWidth`) until the move ends: a frame growing out of its node is narrower than
    its own title for a while, and Lattice's title squeezed by it was a new size to place again on
    every frame (155 frames for one expand, against 16). A ghost's size is never placed.
  - The edges fade out in 80 ms and back in over 150 ms on the new routes. If routing is not done
    300 ms after the move, they come back on straight lines first.
  - A new view while a move runs stops it where it is, and the next move starts from there. The
    perf suite found the case: a move ending on the frame a new view synced put the replaced view
    back, over hosts the new one had removed. A rebuild with the same view (the selection, the
    app's own state) lets the move finish.
  - `ReducedMotion()` jumps.
  - **The camera after a toggle** (added in step 7b). A collapse or an expand moves the camera
    the least that shows what it became, 16 units in from the edges. That is a pan, or a zoom
    out when it does not fit; it never zooms in, and it leaves alone what is already in view.
    `FitOnReshape()` now fits only views placed afresh: a change placed in place keeps the
    camera. Lattice in 6c refitted after every toggle, which shrank the picture each time.
  - **Templates are asked for views the app has left** (found in step 7b): a drill on its way
    in, when the app goes back up, puts in the view it was going to. A node or title template
    should take what it shows from the node's `Data`, not the app's state.
- **Highlighting.** The node under the pointer, else the selected node, has its edges drawn over
  the rest in `DiagramTheme.HighlightColor`, with their counts. Other edges are dimmed to
  `DimmedOpacity` (0.25), and nodes it does not join to `DimmedNodeOpacity` (0.45). An edge
  under the pointer lights itself and its two ends. `HighlightedNode` and `HighlightedEdge` say
  what is lit. The golden images are now taken unselected, plus one selected in each theme.
- **Keyboard** (§8).
  - **Tab stop.** Each node's host is a focus target (`ListItem`), and one of them is the Tab
    stop: the selected node, else the last one focused, else the node at the top left. The
    surface itself is a Tab stop only when it has no nodes.
  - **Arrows.** Frames are targets too, at their titles. The arrow keys go to the nearest target
    by `FocusTraversal`'s rule (Android's FocusFinder), worked in diagram coordinates. The camera
    pans the least that shows the new target, and the selection follows to a node.
  - **Other keys.** Space calls `.OnToggle(id)`, Enter `.OnDrill(id)`, and Backspace or Alt+Left
    `.OnDrillOut()`. A double-click on a frame or its title drills too. Ctrl+arrows still pan.
  - **Focus through a toggle.** When a toggle takes the focused node or frame away, the focus goes
    to what took its id.
- **Screen reader.** Each node is named by its element's accessible name, else its label, and is
  marked selected. Its description lists its edges, heaviest first, up to 8 each way: "To:
  Element, 30. From: Flex, 5; Window, 2." `.NodeDescription(...)` replaces that text. The
  descriptions are rebuilt only for a new view object.
- **Drill-down** (`.DrillPath(path)`): the containers the app has drilled into, outermost first.
  - **In.** A path one longer zooms the camera onto that container (`ZoomPanController.Duration`)
    and fades the picture out (75 ms). The new view goes in, placed afresh and fitted, and fades
    in (75 ms). This is a fade through one picture at a time, not the cross-fade §7 described: two
    scenes over each other read as noise.
  - **Out.** A shorter path brings back the level the user left: its placement (when the view has
    the same shape and its sizes are the same) and its camera. The level starts zoomed onto the
    container the user came out of, then moves out to where the camera was.
  - **Other paths** fade from one view to the other.
  - `ShownPath` and `IsDrilling` report where the picture is. Reduced motion swaps at once.
- **Tests:** 55 in `HultUI.Diagrams.Tests` (31 before), 42 in `Lattice.Tests`. Step 7b added 2
  for the camera after a toggle (57), and Lattice's 11 (53).
  - 6 for in-place updates: a collapse closes the gap, an expand moves the rest apart, collapsing
    and expanding again puts everything back, a growing node pushes only what is after it in its
    row, edges alone keep every place, anything else places afresh.
  - 9 for moves: what moves and what stays, the frame growing out of its node, under a title
    wider than the node, a change while moving, a change as a move ends, a rebuild with the same
    view, the edge fades, reduced motion, the hovered node's edges on top.
  - 7 for keys and drilling: Tab's entry point and the Tab stop, arrows between nodes and frames
    with Space, Enter, Backspace and Alt+Left, the description, focus handed through a collapse,
    drilling in (the zoom, then the new view), drilling out (the placement and camera the user
    left), and reduced motion.
  - The two new golden images, selected.
- **Perf suite** (`diagrams/`, Release, accessibility tree on, against the 6c tip in alternated
  runs):

  | What | Step 7 median | 6c median | Notes |
  |---|---|---|---|
  | A label grows and shrinks (`place`) | 34–53 ms | 349–361 ms | 1.2 MB a step, from 63 MB: placed in place |
  | A node moves to another namespace (`place afresh`) | 408–512 ms | 343–380 ms | A whole placement. With `HULTUI_A11Y=0` the minimums match (252–270 vs 283–285 ms); the rest is the accessibility tree's 300 named, described nodes, and noise |
  | A namespace collapses and expands (`collapse`) | 33 ms | | New |
  | The same, moving, 18 frames (`collapse, moving`) | 107–139 ms | | New; 6–8 ms a frame |

## 14. As built: what the apps found (2026-12-21, plan 23 step 8a)

- **Routing stops when it is replaced.** `EdgeRouter.Route` hands MSAGL's `SplineRouter` a
  `CancelToken` set when the surface's token is cancelled. Before, the router ran to the end
  (about 600 ms on 300 nodes) after every change that replaced it, competing with the next
  placement for the processor and pausing it with its garbage collections: most of the
  `place afresh` row's 290–395 ms.
- **Edges between containers are thinned.** At a level of the placement where containers sit
  side by side, the skeleton edges summed into them (weighed by the references they sum) get a
  skeleton of their own, `Skeleton.Of` with the same `Strongest` (`LayeredPlacement.Thinned`).
  The perf suite's twelve namespaces had 58 such edges, all in cycles; MSAGL took 40–60 ms and
  31 MB to lay them out, and takes 2–4 ms and 4 MB for the 24 left. A level of nodes only keeps
  the skeleton's edges as they were, so the golden images did not change; a view of many
  containers is arranged differently (the 300-node one is 9,969 × 9,411 units, was 10,275 ×
  9,274).
- **Placing in the background was not built.** §12 named it as a lever. Once the routing stopped
  competing, placing 300 nodes afresh takes 24 ms on a quiet machine, and placing later would
  mean keeping the old picture on screen with the new elements already in it.
- **The perf suite, 7b against 8a** (median): `place` 30.3 → 6.7 ms, `place afresh` 393 → 79 ms
  (65 → 39 MB), `collapse` 31.5 → 9.7 ms, `collapse, moving` 136 → 42 ms; `pan+zoom` 3.6 →
  3.8–4.0 ms over the other picture.
- **Tests:** 58 in `HultUI.Diagrams.Tests` (1 new, the thinning).

