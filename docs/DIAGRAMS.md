# Diagrams

How to draw boxes and arrows in a HultUI app: nodes inside nested frames, with routed edges, on a
surface the user pans and zooms, with collapse, expand and drill-down that move rather than jump.
The design and the reasons behind it are in [design/DIAGRAMS.md](design/DIAGRAMS.md); this page
is the consumer's view.

```csharp
using HultUI.Diagrams;          // Diagram, DiagramView, DiagramNode, DiagramContainer, DiagramEdge, EdgeLook, DiagramTheme
using HultUI.Diagrams.Layout;   // LayeredPlacement, IDiagramPlacement, DiagramLayout: only to tune or replace placement
```

## Package

| Package | What it is |
|---|---|
| `HultUI.Diagrams` | The surface, its camera, placement and edge routing. References `HultUI.Core` and `Msagl` 1.2.1 (MIT, netstandard2.0, no dependencies of its own, about 1.8 MB). NativeAOT-clean. |

An app that draws no diagrams references nothing and pays nothing. **First published
with 0.1.0-preview.2:** until that release, reference `src/HultUI.Diagrams/HultUI.Diagrams.csproj`.

## The shape

The app builds a `DiagramView`: plain data saying what is drawn. The surface places it, routes
its edges and draws it. The nodes are the app's own elements.

```csharp
var view = new DiagramView(
    nodes:
    [
        new DiagramNode("Parser", "Parser", Container: "core"),
        new DiagramNode("Lexer", "Lexer", Container: "core"),
        new DiagramNode("Cli", "Cli", Container: "app"),
    ],
    containers:
    [
        new DiagramContainer("core", "MyApp.Core"),
        new DiagramContainer("app", "MyApp"),
    ],
    edges:
    [
        new DiagramEdge("Cli", "Parser", Count: 4),
        new DiagramEdge("Parser", "Lexer", Count: 12),
    ]);

// in Build():
var surface = Diagram.Surface(view)
    .Node(n => Text.New(n.Label).Padding(8f))   // optional: a themed card with the label by default
    .Selected(_selected)
    .OnSelect(n => { _selected = n.Id; MarkDirty(); })
    .FlexGrow(1);
surface.AccessibleName = "Architecture";
```

- **`DiagramView` checks what it is given:** ids unique across nodes and containers, every
  container named exists, no container inside itself, every edge between two of its nodes. It
  throws otherwise. An edge from a node to itself is dropped, and repeated edges between the same
  two nodes are added up.
- **`Count` is how many references an edge stands for.** Its width grows with the log of it, and
  placement follows the heaviest edges.
- **`Data` (on nodes and containers) and `Tag` (on edges)** carry the app's own objects, for the
  templates and `EdgeStyle` to read: `new DiagramNode(id, label) { Data = type }`.
- **The selection is the app's.** A press on a node calls `OnSelect`; the surface rings the node
  given to `Selected(id)`.
- **The first frame drawn is placed and fitted.** The surface measures every node's element,
  places the view, and fits the camera at most at full size, all in one layout pass.

## Nodes, frames and edges

| Method | Gives |
|---|---|
| `.Node(n => element)` | The element for each node. Called on every rebuild, and the element patched, as a component's children are. |
| `.Container(c => element)` | The element at the top of each container's frame; by default its title. |
| `.EdgeStyle(e => EdgeLook.Dashed)` | `Solid` (the default), `Dashed` or `Dotted`, per edge. |
| `.NodeDescription(n => text)` | What a screen reader says after a node's name; by default its edges, in the app's [language](LOCALIZATION.md) (`DiagramStrings`). |
| `.EdgeDescription(e => text)` | What a screen reader says of an edge the keys are on, after its other end, its count and its place. Say here what `EdgeStyle` shows only by the line. Nothing by default. |

```csharp
.EdgeStyle(e => e.Tag is RefKind.Inherits ? EdgeLook.Solid : EdgeLook.Dashed)
```

- **Nodes keep their own look, focus and accessibility.** The surface only sizes and places
  them: a node is as big as its element measures.
- **Edges are routed in two steps.** Straight lines from border to border are drawn at once.
  MSAGL's spline router then routes them around the boxes on the thread pool, and the curves
  replace the lines when it is done (`EdgesRouted`). A newer view cancels a routing still running.
- **Placement follows a skeleton of the edges:** the transitive reduction, then each node's two
  heaviest. The edges it did not follow are still drawn, faded, until one of their ends is
  hovered or selected.
- **Hovering a node,** or selecting one, draws its edges and their counts over the rest and dims
  everything else. Hovering an edge, or reaching it by key, lights it and its two ends. `HighlightedNode` and
  `HighlightedEdge` say what is lit.
- **Nodes cannot be dragged.** Where things go is the placement's.

## Collapse and expand

The app collapses a container by building a view where a **node with the container's id**
stands in for it, and expands it by building the view the other way round. The surface sees the
same id change kind and moves the picture in place: the frame shrinks into the node, its
siblings close the gap, and nothing else moves. Expanding is the reverse.

```csharp
readonly HashSet<string> _collapsed = [];

// The app's model: Namespaces (Id, Title), Types (Id, Name, Namespace),
// References (From, To) by type id, and NamespaceOf[typeId].
DiagramView View()
{
    // A collapsed namespace is one node with the namespace's id, holding nothing.
    var containers = Namespaces.Where(ns => !_collapsed.Contains(ns.Id))
        .Select(ns => new DiagramContainer(ns.Id, ns.Title));
    var nodes = Types.Where(t => !_collapsed.Contains(t.Namespace))
        .Select(t => new DiagramNode(t.Id, t.Name, t.Namespace))
        .Concat(Namespaces.Where(ns => _collapsed.Contains(ns.Id))
            .Select(ns => new DiagramNode(ns.Id, ns.Title)));
    // Edges into a collapsed namespace go to its node; the view adds them up.
    string Shown(string type) => _collapsed.Contains(NamespaceOf[type]) ? NamespaceOf[type] : type;
    var edges = References.Select(r => new DiagramEdge(Shown(r.From), Shown(r.To)));
    return new DiagramView(nodes, containers, edges);
}

// in Build():
Diagram.Surface(View())
    .OnToggle(id => { if (!_collapsed.Remove(id)) _collapsed.Add(id); MarkDirty(); })
```

- **Space** on a focused node or frame calls `OnToggle(id)`. The app decides what it means, and
  may do nothing.
- **The move takes `MoveDuration`** (0.25 s). What leaves fades out as a ghost, hidden from
  readers and hit testing; the edges fade out and come back on their new routes. A new view
  during a move starts from where things are.
- **The camera moves the least that shows the result:** a pan, or a zoom out when it does not
  fit. It never zooms in, and leaves alone what is already in view.
- **What cannot be done in place is placed afresh:** a node moving to another container, a
  container whose title changes height, or siblings that would overlap. So is any other change
  of shape. `.FitOnReshape()` fits the camera again after such a change, not only the first
  time.
- **A rebuild with an equal view** (same nodes, containers and edges, in the same order) keeps
  every place and patches the node elements. A node whose element changes size is placed in
  place: only what comes after it in its row moves.

## Drilling down

```csharp
IReadOnlyList<string> _drill = [];   // the containers drilled into, outermost first

// in Build(): the view shows what is inside _drill[^1], or everything at the top.
Diagram.Surface(View(_drill))
    .DrillPath(_drill)
    .OnDrill(id => { _drill = [.. _drill, id]; MarkDirty(); })
    .OnDrillOut(() => { if (_drill.Count > 0) { _drill = [.. _drill.SkipLast(1)]; MarkDirty(); } })
```

- **Enter** on a node or frame, or a double-click on a frame, calls `OnDrill(id)`. **Backspace**
  or **Alt+Left** anywhere in the diagram calls `OnDrillOut()`.
- **A path one longer zooms in:** the camera zooms onto that container, the picture fades out,
  the new view comes in placed and fitted, and fades in.
- **A shorter path goes back** to the level the user left, with its placement and camera, when
  the view there has the same shape and sizes. It starts zoomed onto the container the user came
  out of and moves out.
- **Any other path** fades from one view to the other.
- `ShownPath` and `IsDrilling` say where the picture is. The breadcrumb and what lies outside the
  drilled container (Lattice shows it as collapsed neighbour nodes) are the app's.

## The camera

The mounted surface's `Camera` is a `ZoomPanController`. Reach it through a `Ref`, since the
element a `Build()` makes is a twin that is patched into the mounted one and dropped:

```csharp
readonly Ref<DiagramSurfaceElement> _surface = new();

// in Build():  Diagram.Surface(view)....WithRef(_surface)
void FitAll() => _surface.Current?.Camera.Fit(animate: true);
```

| Input | Does |
|---|---|
| Ctrl + wheel | Zooms at the pointer |
| Wheel, Shift + wheel | Pans down and up, right and left |
| Dragging the background | Pans |
| `+`, `−` | Zoom at the middle, by the characters, on any keyboard layout |
| `0` | Fits the whole view |
| Ctrl + arrows | Pan |
| The buttons in the bottom right corner | Zoom in and out, fit, and pan a quarter of the view |

- **The buttons are there by default**, for who can neither drag nor turn a wheel (WCAG 2.5.7).
  `.Controls(false)` takes them away: do so only in an app whose own buttons zoom, fit and pan, with
  `Camera`'s `ZoomBy(1.25f, animate: true)`, `Fit(animate: true)` and `PanBy(dx, dy)`. They are one Tab stop, after the
  nodes, with the arrow keys between them. A diagram with no nodes has none.
- **Scale stays between `MinScale` and `MaxScale`** (0.1 and 4), and panning always leaves part
  of the content in view (`KeepInView`).
- **From code:** `Fit(...)`, `ZoomTo(rect)` (animated by default, over `Duration`, 0.35 s),
  `ZoomAt`, `ZoomBy`, `PanBy`, `Set(scale, offset)`. `Visible`, `ToContent` and `ToViewport`
  convert between the viewport and the content. `Changed` is raised whenever the camera moves.
- **Tab and screen readers moving to a node out of view pan the camera to it.**
- **Less motion:** for a user who asked the desktop for less motion the camera, the moves and the
  drill-down jump instead of animating. **`.ReducedMotion()`** makes them jump for everyone, and
  `.ReducedMotion(false)` for no one; null, the default, follows the desktop. Lattice offers it as a
  setting.

## Keyboard and screen readers

- **One Tab stop for the diagram:** the selected node, else the last one focused, else the node
  at the top left. Tab leaves to the next control.
- **The arrow keys** go to the nearest node or frame in that direction, and the selection follows
  to a node.
- **Shift and an arrow** go through the focused node's edges, one at a time: Right or Down to the
  next, Left or Up to the previous, round and round. They come in the order of the node's
  description: to other nodes, then from them, the heaviest first. **Enter** follows the edge to its
  other end, which takes the focus and the selection. **Escape** goes back to the node.
  - **A reader hears a link** in the node: "To Element, 30, link, Edge 1 of 3." and then what
    `.EdgeDescription` says. Its own command to follow a link does what Enter does. A node without
    edges says "No edges".
  - **The edge has the focus:** its line has the focus ring, and it is lit with its two ends. The pointer lights
    what it is on when it moves again.
  - **A node just come to starts at the edge the keys were on last** when that is one of its own. After Enter
    the first step is therefore the way back, and after Escape stepping goes on where it was.
  - The camera stays while the keys go through the edges, and pans to the other end on Enter.
- **A node is named** by its element's accessible name, else its label, and described by its
  edges, heaviest first, up to 8 each way: "To: Element, 30. From: Flex, 5; Window, 2."
- **A frame is a group** named by its container's title.
- **Name the surface** with `AccessibleName`; it is a group too.

## Placement

`LayeredPlacement` is the default: bottom-up through the containers, MSAGL's layered layout for
the items that skeleton edges join (callers above callees), and the unconnected items packed in
rows below, by name.

```csharp
.Placement(new LayeredPlacement { Strongest = 1, Gap = 24, Aspect = 1.2f })
```

| Setting | Default | Is |
|---|---|---|
| `Strongest` | 2 | How many of each node's heaviest edges placement follows; 0 follows the whole reduction |
| `Aspect` | 1.6 | The width over height a block aims for |
| `Gap`, `LayerGap`, `RowGap` | 16, 40, 12 | Space between items, layers and rows |
| `Padding`, `TitleGap`, `MinContainerWidth` | 12, 8, 80 | Inside a frame, under its title, and its narrowest |

Another engine can be tried behind `IDiagramPlacement`. `Place(view, sizes)` runs on the UI
thread and should take tens of milliseconds. `Update(before, placed, after, sizes)` makes a
change in place, or returns null to have the surface call `Place`.

## Theming

`DiagramTheme` is a theme extension, made from each colour scheme: the frames' fill and border,
the edges' colour and widths, their count labels, the selection ring, the highlight, and how
strongly faded and dimmed things are drawn. The nodes are the app's elements and are styled
however the app styles them.

`DiagramTheme`'s values are not nullable, and the defaults of `new DiagramTheme()` are fixed
light-theme colours, not the scheme's. Setting one means setting the others it should match:

```csharp
app.Theme = Theme.Dark.With(new DiagramTheme
{
    FrameFill = brand with { A = 26 },
    FrameBorder = brand with { A = 140 },
    SelectedColor = brand,
    HighlightColor = brand with { A = 230 },
    EdgeColor = new Color(170, 180, 195, 180),
    LabelText = new Color(200, 205, 215),
    LabelBackground = new Color(20, 22, 28, 230),
});
```

## Traps

**A whole solution is not a readable diagram.** No layout engine makes hundreds of nodes and
edges readable: a 300-node view fits only at the 0.1× floor. Start from a smaller view. Lattice
collapses every assembly past 60 nodes, leaves out tests and samples, and lets the user drill in.

**Templates are asked for views the app has left.** When the user goes back up while a drill is
on its way in, the surface still places the view it was going to. A node or title template must
take what it shows from the node's `Data`, not from the app's current state.

**Give `DrillPath` a new list each time.** The surface keeps the list it was given, so a list
changed in place looks like no change. Build a new one, as the examples above do.

**Keep the view in a field when it is big.** A view built afresh in every `Build()` works: an
equal view keeps every place. But each new view object rebuilds every node's screen-reader
description. Lattice keeps its view and builds a new one only when the model changes.

**A change during a move stops the move where it is.** A rebuild with an equal view (a new
selection, the app's own state) lets it finish; a different view starts the next move from
where things are drawn.

**Placement runs during layout.** A test reads `Placed` after a frame, not after the build.

**`MoveDuration` and the camera's settings belong to the mounted surface.** A rebuild carries the
builder methods (`.ReducedMotion()`, `.Placement(...)`, the templates and callbacks) into the
mounted surface, but not these properties. Set them through a `Ref`, as for the camera above.

## Testing

The surface works in a [headless session](HEADLESS.md). Routing runs on the thread pool and
posts back through the UI thread, so wait for it:

```csharp
session.PumpUntil(() => surface.EdgesRouted, TimeSpan.FromSeconds(20));
```

| Read | For |
|---|---|
| `Placed` | Every node's, frame's and title's box, the whole size, and which edges are in the skeleton |
| `EdgesRouted`, `EdgeAt(point)` | Routing, and the edge under a point in the window |
| `IsMoving`, `IsDrilling`, `ShownPath` | Whether a move or a drill is still running, and where it ended |
| `NodeElement(id)` | The app's element for a node |
| `HighlightedNode`, `HighlightedEdge`, `SelectedNode` | What is lit and selected |
| `Camera.Scale`, `Camera.Offset`, `Camera.Visible` | Where the camera is |

- **Wait for moves to end** (`PumpUntil(() => !surface.IsMoving, ...)`) before asserting on
  places, or build the surface with `.ReducedMotion()` in tests that are not about motion.
- **Disable test parallelization** in a test assembly that mounts diagrams, as for any headless
  test ([HEADLESS.md](HEADLESS.md)).

**Not built:** dragging nodes, touchpad pinch zoom (Core has no pinch event yet), rectilinear
or bundled edges, and placing off the UI thread (not needed: a fresh placement of 300 nodes takes
about 24 ms).
