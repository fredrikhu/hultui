using HultUI.Core.Accessibility;
using HultUI.Core.Animation;
using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Styling;
using HultUI.Diagrams.Edges;
using HultUI.Diagrams.Layout;

namespace HultUI.Diagrams;

/// <summary>
/// A diagram on a surface the user pans and zooms (DIAGRAMS.md): the app's elements for its nodes,
/// placed by the surface inside frames for its containers, with the edges routed around them.
/// Made by <see cref="Diagram.Surface"/>.
/// </summary>
/// <remarks>
/// <para><b>Placement.</b> The surface lays each node's element out at its own size, then places
/// the view (<see cref="IDiagramPlacement"/>, <see cref="LayeredPlacement"/> by default) and puts
/// every element in its place, in the same frame. A view of the same shape built again keeps its
/// places; a node that changes size places the view again.</para>
/// <para><b>Changes move.</b> A container collapsed into a node or a node expanded into one (the
/// same id, a container in one view and a node in the next) is placed in place
/// (<see cref="IDiagramPlacement.Update"/>): the rest keeps its place, and what is next to it moves
/// up to close the gap or apart to make room. Every box then moves from where it was to where it
/// goes (<see cref="MoveDuration"/>); what leaves fades out, what arrives fades in, the edges fade
/// out and come back on their new routes. A change while one moves starts from where things
/// are. <see cref="ReducedMotion"/> jumps.</para>
/// <para><b>Edges</b> are drawn straight at first and routed around the boxes off the UI thread
/// (<see cref="EdgesRouted"/>); the ones placement did not follow are drawn faded. The node under the
/// pointer, else the selected one, has its edges drawn over the rest, which are dimmed with the
/// nodes they do not join; so has the edge under the pointer, or the one the keys are on (Shift and an
/// arrow, from the focused node).</para>
/// <para><b>The camera</b> (<see cref="Camera"/>): Ctrl and the wheel zoom at the pointer, the
/// wheel pans, dragging the background (or anything, with the middle button) pans, + and − zoom,
/// 0 fits, Ctrl and an arrow pans, and the buttons in the bottom right corner do all of it by
/// clicks (<see cref="Controls"/>). The first placement fits the view, at most at full size. Tab or
/// a screen reader reaching a node out of view pans to it.</para>
/// <para><b>Elements.</b> The surface owns its children (<see cref="ManagesOwnChildren"/>): a
/// rebuild patches each node's element with what the template makes for it now.</para>
/// </remarks>
public sealed partial class DiagramSurfaceElement : Element, IRevealHost
{
    private static readonly IDiagramPlacement DefaultPlacement = new LayeredPlacement();

    /// <summary>What a frame or the content measures at until placement gives it a size: wide
    /// enough that nothing inside it wraps.</summary>
    private const float Unplaced = 100_000;

    // What the builder sets, copied by PatchFrom.
    private DiagramView _view = DiagramView.Empty;
    private Func<DiagramNode, Element>? _nodeTemplate;
    private Func<DiagramContainer, Element>? _titleTemplate;
    private Func<DiagramEdge, EdgeLook>? _edgeStyle;
    private string? _selected;
    private Action<DiagramNode>? _onSelect;
    private IDiagramPlacement _placement = DefaultPlacement;
    private bool? _reducedMotion;   // null: the desktop's
    private bool _fitOnReshape;
    private bool _controls = true;

    // What it shows.
    private ViewButtons? _buttons;
    private readonly Element _content;
    private readonly EdgeLayerElement _edges;
    private readonly EdgeLayerElement _labels;
    private readonly SelectionRingElement _ring;
    private readonly TickElement _tick;
    private readonly Dictionary<string, ItemHost> _hosts = new(StringComparer.Ordinal);
    private readonly Dictionary<string, FrameElement> _frames = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Size> _nodeSizes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Size> _titleSizes = new(StringComparer.Ordinal);
    private bool _assembled;

    // Placement and edges.
    private DiagramView? _placedView;
    private DiagramLayout? _layout;
    private Dictionary<string, Size>? _placedNodeSizes;
    private Dictionary<string, Size>? _placedTitleSizes;
    private bool _measuring = true;
    private bool _fitted;
    private RoutedEdge[]? _routes;
    private EdgeSet? _shownEdges;
    private EdgeIndex? _index;
    private bool _routed;
    private int _routeVersion;
    private CancellationTokenSource? _routing;

    /// <summary>What a screen reader calls the diagram when the app gave it no name.</summary>
    internal override string? DefaultAccessibleName => DiagramStrings.Current.Diagram;

    public DiagramSurfaceElement()
    {
        IsFocusable = true;
        Role = AccessibilityRole.Group;
        Box.OverflowX = Overflow.Hidden;
        Box.OverflowY = Overflow.Hidden;

        _content = HultUI.Core.Builders.Box.New();
        _content.Position.Type = PositionType.Absolute;
        _content.Position.Left = Dimension.Px(0);
        _content.Position.Top = Dimension.Px(0);
        _edges = new EdgeLayerElement(this, labels: false);
        _labels = new EdgeLayerElement(this, labels: true);
        _ring = new SelectionRingElement();
        _tick = new TickElement(this);
        Camera.Changed += CameraMoved;

        OnOwn<LayoutChangedEvent>(e =>
        {
            var b = Layout.AbsoluteContentBox;
            Camera.SetViewport(new Size(b.Width, b.Height));
            FitOnce();
        });
        OnOwn<PointerDownEvent>(OnPointerDown);
        OnOwn<PointerMoveEvent>(e =>
        {
            if (Camera.IsDragging) Camera.DragTo(e.LocalPosition);
            else if (OnButtons(e.Target)) SetHover(null, null);
            else Hover(e);
        });
        OnOwn<PointerLeaveEvent>(_ => SetHover(null, null));
        OnOwn<PointerUpEvent>(_ => Camera.EndDrag());
        OnOwn<PointerCancelEvent>(_ => Camera.EndDrag());
        OnOwn<ScrollEvent>(e => Camera.Scroll(e, e.LocalPosition, this));
        OnOwn<DoubleClickEvent>(OnDoubleClick);
        OnOwn<KeyDownEvent>(e =>
        {
            if (e.Handled) return;
            if (ItemKey(e) || Camera.Key(e)) e.Handled = true;
        });
    }

    /// <summary>The camera over the diagram.</summary>
    public ZoomPanController Camera { get; } = new();

    public DiagramView View
    {
        get => _view;
        set => _view = value ?? DiagramView.Empty;
    }

    /// <summary>The view the layout is for: <see cref="View"/> once it has been placed.</summary>
    internal DiagramView? ShownView => _layout is null ? null : _placedView;

    /// <summary>Where everything went, once the view has been placed.</summary>
    public DiagramLayout? Placed => _layout;

    /// <summary>Whether the edges have been routed around the boxes (until then they are straight).</summary>
    public bool EdgesRouted => _routed;

    /// <summary>Empty space around the diagram, in diagram units.</summary>
    internal float Margin => 24;

    internal RoutedEdge[]? Routes => _routes;

    /// <summary>The edges the edge layers draw: the placed view's, or while a change moves, the ones
    /// before it until they have faded out.</summary>
    internal EdgeSet? ShownEdges => _shownEdges;

    /// <summary>The selected node's id, or null.</summary>
    public string? SelectedNode => _selected;

    // ── Builder ──

    /// <summary>The element for each node; by default its label in a box. Called again on every
    /// rebuild, and the element patched, as a component's children are.</summary>
    public DiagramSurfaceElement Node(Func<DiagramNode, Element> template)
    {
        _nodeTemplate = template;
        return this;
    }

    /// <summary>The element at the top of each container's frame; by default its title.</summary>
    public DiagramSurfaceElement Container(Func<DiagramContainer, Element> template)
    {
        _titleTemplate = template;
        return this;
    }

    /// <summary>How each edge's line is drawn; solid by default.</summary>
    public DiagramSurfaceElement EdgeStyle(Func<DiagramEdge, EdgeLook> style)
    {
        _edgeStyle = style;
        return this;
    }

    /// <summary>The selected node, ringed; null for none.</summary>
    public DiagramSurfaceElement Selected(string? nodeId)
    {
        _selected = nodeId;
        return this;
    }

    /// <summary>A press on a node's element. The app keeps the selection (<see cref="Selected"/>).</summary>
    public DiagramSurfaceElement OnSelect(Action<DiagramNode> handler)
    {
        _onSelect = handler;
        return this;
    }

    /// <summary>Where things go; <see cref="LayeredPlacement"/> by default.</summary>
    public DiagramSurfaceElement Placement(IDiagramPlacement placement)
    {
        _placement = placement ?? DefaultPlacement;
        return this;
    }

    /// <summary>Jump instead of animating: the camera, a change of the picture, and drilling. Null, as
    /// when it is not called, does what the user asked the desktop for
    /// (<see cref="Animate.ReducedMotion"/>); false animates for everyone.</summary>
    public DiagramSurfaceElement ReducedMotion(bool? reduced = true)
    {
        _reducedMotion = reduced;
        Camera.ReducedMotion = reduced;
        return this;
    }

    /// <summary>Fit the camera again each time a view of another shape is placed afresh, not only
    /// the first time (<see cref="DiagramView.SameShape"/>): for an app whose changes can redraw
    /// the picture. What is placed in place (a collapse or an expand, a node that grows, edges
    /// that change) keeps the camera, as a rebuild with an equal view does; a collapse or an
    /// expand moves it the least that shows what changed, as it does without this.</summary>
    public DiagramSurfaceElement FitOnReshape(bool fit = true)
    {
        _fitOnReshape = fit;
        return this;
    }

    private bool Jumps => _reducedMotion ?? Animate.ReducedMotion;

    /// <summary>The buttons over the bottom right corner that zoom in and out, show the whole diagram
    /// and pan: what the wheel and a drag do, for who can use neither. There by default; turn them off
    /// in an app with its own, which call <see cref="Camera"/>.</summary>
    public DiagramSurfaceElement Controls(bool show = true)
    {
        _controls = show;
        return this;
    }

    internal EdgeLook EdgeLookOf(DiagramEdge edge) => _edgeStyle?.Invoke(edge) ?? EdgeLook.Solid;

    // ── Queries ──

    /// <summary>The app's element for node <paramref name="id"/>, or null.</summary>
    public Element? NodeElement(string id) => _hosts.TryGetValue(id, out var h) ? h.Content : null;

    /// <summary>The edge under <paramref name="window"/> (a point in the window), within 4 pixels
    /// on screen, or null.</summary>
    public DiagramEdge? EdgeAt(Point window)
    {
        if (_routes is null || _layout is null || ShownView is not { } view) return null;
        var box = Layout.AbsoluteContentBox;
        var p = Camera.ToContent(new Point(window.X - box.X, window.Y - box.Y));
        var index = _index ??= new EdgeIndex(_routes, 12);
        int i = index.At(new Point(p.X - Margin, p.Y - Margin), 4 / Camera.Scale);
        return i < 0 ? null : view.Edges[i];
    }

    // ── Building and patching ──

    internal override bool ManagesOwnChildren => true;

    private protected override bool PatchMarksOwnLayout => true;

    protected override void OnMounted()
    {
        base.OnMounted();
        if (!_assembled) Sync();
    }

    protected override void OnUnmounted()
    {
        base.OnUnmounted();
        _routing?.Cancel();
        Camera.EndDrag();
        FinishMove();
        EndDrill();
    }

    internal override void PatchFrom(Element source)
    {
        base.PatchFrom(source);
        if (source is not DiagramSurfaceElement s) return;
        _nodeTemplate = s._nodeTemplate;
        _titleTemplate = s._titleTemplate;
        _edgeStyle = s._edgeStyle;
        _onSelect = s._onSelect;
        _placement = s._placement;
        _reducedMotion = s._reducedMotion;
        Camera.ReducedMotion = s._reducedMotion;
        _fitOnReshape = s._fitOnReshape;
        _controls = s._controls;
        _onToggle = s._onToggle;
        _onDrill = s._onDrill;
        _onDrillOut = s._onDrillOut;
        _describe = s._describe;
        _describeEdge = s._describeEdge;
        if (_selected != s._selected)
        {
            _selected = s._selected;
            PlaceRing();
            Highlight();
        }
        _edges.MarkPaintDirty();
        _labels.MarkPaintDirty();
        _drillPath = s._drillPath;
        // A new drill path shows its view when the move between levels gets there.
        if (_assembled && TakeDrill(_drillPath, s._view)) return;
        _view = s._view;
        if (_assembled) Sync();
    }

    /// <summary>Makes the children match the view: a frame for each container, a host for each
    /// node, each node's element made again and patched in.</summary>
    private void Sync()
    {
        if (!_assembled)
        {
            _assembled = true;
            _shownPath = _drillPath;
            AddChild(_content);
            _content.AddChild(_edges);
            Place.Size(_content, Unplaced, Unplaced);
        }
        var view = _view;
        var focusedId = FocusedItem();
        var focused = focusedId is null ? null : FocusedWithin();

        // Containers, outermost first, so a frame's parent exists when it is put in it.
        foreach (var c in ByDepth(view))
        {
            if (!_frames.TryGetValue(c.Id, out var frame))
            {
                frame = new FrameElement(this, c.Id);
                _frames[c.Id] = frame;
                Place.Size(frame, Unplaced, Unplaced);
            }
            frame.AccessibleName = c.Title;
            frame.Title.Show(_titleTemplate?.Invoke(c) ?? DefaultTitle(c));
            Reparent(frame, c.Parent is null ? _content : _frames[c.Parent]);
        }
        foreach (var n in view.Nodes)
        {
            if (!_hosts.TryGetValue(n.Id, out var host))
            {
                host = new ItemHost(this, n.Id, title: false);
                _hosts[n.Id] = host;
            }
            host.Show(_nodeTemplate?.Invoke(n) ?? new DefaultNodeElement(n.Label));
            Reparent(host, n.Container is null ? _content : _frames[n.Container]);
        }

        // What the view no longer has fades out where it is, when changes move.
        bool fade = Animates;
        foreach (var id in _hosts.Keys.Where(id => !view.HasNode(id)).ToList())
        {
            Remove(_hosts[id], id, fade);
            _hosts.Remove(id);
            _nodeSizes.Remove(id);
        }
        foreach (var id in _frames.Keys.Where(id => view.Container(id) is null).ToList())
        {
            Remove(_frames[id], id, fade);
            _frames.Remove(id);
            _titleSizes.Remove(id);
        }
        if (_hoverNode is { } hovered && !view.HasNode(hovered)) _hoverNode = null;
        if (_hoverEdge is { } over && !view.Edges.Any(e => IsEdge(e, over))) _hoverEdge = null;
        Announce(view);
        KeepEdgeStop(view);
        KeepFocus(focusedId, focused);

        // The counts, the ring and the tick last, the tick after everything: its layout event
        // comes after every host's.
        KeepLast(_labels, _ring, _tick);
        ShowButtons(_controls && view.Nodes.Count > 0);

        if (!view.SameShape(_placedView))
        {
            // A move under way stops where it is: its end would put back the view this one
            // replaces, and the placement of this one moves on from where everything is drawn.
            // The same view (a rebuild for something else) lets it finish.
            _move.Cancel();
            BeginMeasure();
        }
        PlaceRing();
    }

    /// <summary>The buttons, over the content, which the camera moves and they stay out of.</summary>
    private void ShowButtons(bool show)
    {
        if (show == _buttons is not null) return;
        if (show)
        {
            AddChild(_buttons = new ViewButtons(Camera));
            return;
        }
        bool focused = OnButtons(FocusedWithin());
        RemoveChild(_buttons!);
        _buttons = null;
        if (focused) Focus();
    }

    private bool OnButtons(Element? e)
    {
        for (; e is not null && !ReferenceEquals(e, this); e = e.Parent)
            if (e is ViewButtons) return true;
        return false;
    }

    /// <summary>Makes <paramref name="tail"/> the content's last children, in order, moving them only
    /// when something was added after them.</summary>
    private void KeepLast(params Element[] tail)
    {
        var children = _content.Children;
        bool inPlace = children.Count >= tail.Length;
        for (int i = 0; inPlace && i < tail.Length; i++)
            inPlace = ReferenceEquals(children[children.Count - tail.Length + i], tail[i]);
        if (inPlace) return;
        foreach (var e in tail)
        {
            if (e.Parent is not null) _content.RemoveChild(e);
            _content.AddChild(e);
        }
    }

    private static Element DefaultTitle(DiagramContainer c) =>
        Text.New(c.Title).FontSize(12).FontWeight(FontWeight.SemiBold).MaxLines(1);

    private static IEnumerable<DiagramContainer> ByDepth(DiagramView view)
    {
        int Depth(DiagramContainer c)
        {
            int d = 0;
            for (var p = c.Parent; p is not null; p = view.Container(p)!.Parent) d++;
            return d;
        }
        return view.Containers.Select((c, i) => (c, i, d: Depth(c))).OrderBy(x => x.d).ThenBy(x => x.i).Select(x => x.c);
    }

    private static void Reparent(Element child, Element parent)
    {
        if (ReferenceEquals(child.Parent, parent)) return;
        child.Parent?.RemoveChild(child);
        parent.AddChild(child);
    }

    // ── Measuring and placing ──

    /// <summary>Lays every element out at its own size, with nothing around it narrow enough to
    /// wrap it, then places (<see cref="Ticked"/>).</summary>
    private void BeginMeasure()
    {
        _measuring = true;
        Place.Size(_content, Unplaced, Unplaced);
        foreach (var f in _frames.Values) Place.Size(f, Unplaced, Unplaced);
        _tick.Nudge();
    }

    /// <summary>A host was laid out at a new size.</summary>
    internal void Measured(ItemHost host, Size size)
    {
        // A ghost leaving with a move is no longer the view's: its size is nothing to place.
        if (host.IsTitle ? !(_frames.TryGetValue(host.ItemId, out var f) && ReferenceEquals(f.Title, host))
            : !(_hosts.TryGetValue(host.ItemId, out var h) && ReferenceEquals(h, host))) return;
        var sizes = host.IsTitle ? _titleSizes : _nodeSizes;
        sizes[host.ItemId] = size;
        if (_measuring) return;
        var placed = host.IsTitle ? _placedTitleSizes : _placedNodeSizes;
        if (placed is not null && placed.TryGetValue(host.ItemId, out var was)
            && MathF.Abs(was.Width - size.Width) < 0.01f && MathF.Abs(was.Height - size.Height) < 0.01f) return;
        BeginMeasure();
    }

    /// <summary>The tick was laid out: every host before it has been measured.</summary>
    internal void Ticked()
    {
        if (!_measuring) return;
        _measuring = false;
        var view = _view;
        var before = _placedView;
        var was = _layout;
        bool move = Animates;
        _placedNodeSizes = new Dictionary<string, Size>(_nodeSizes, StringComparer.Ordinal);
        _placedTitleSizes = new Dictionary<string, Size>(_titleSizes, StringComparer.Ordinal);
        var sizes = new DiagramSizes(_placedNodeSizes, _placedTitleSizes);
        // Coming back to a level, as it was left; else in place when the placement can (a collapse,
        // an expand), so the rest stays where it was.
        var restored = Restored(view);
        var updated = restored is null && before is not null && was is not null ? _placement.Update(before, was, view, sizes) : null;
        var layout = restored ?? updated ?? _placement.Place(view, sizes);
        if (_fitOnReshape && restored is null && updated is null && before is not null && !view.SameShape(before)) _fitted = false;
        _placedView = view;
        _layout = layout;
        Camera.SetContent(new Size(layout.Size.Width + 2 * Margin, layout.Size.Height + 2 * Margin));
        if (move) StartMove(view, layout, was!);
        else
        {
            FinishMove();
            Apply(view, layout);
        }
        UpdateTransform();
        DrillPlaced(layout);
        FitOnce(animate: move);
        if (updated is not null) Reveal(before!, view, layout, move);
        StartRouting(view, layout);
    }

    /// <summary>Puts everything where <paramref name="layout"/> has it.</summary>
    private void Apply(DiagramView view, DiagramLayout layout)
    {
        float m = Margin;
        Place.Size(_content, layout.Size.Width + 2 * m, layout.Size.Height + 2 * m);
        SizeLayers(layout.Size);
        foreach (var c in view.Containers)
        {
            var frame = _frames[c.Id];
            var r = layout.Containers[c.Id];
            var origin = c.Parent is null ? new Point(-m, -m) : layout.Containers[c.Parent].TopLeft();
            Place.At(frame, r.X - origin.X, r.Y - origin.Y);
            Place.Size(frame, r.Width, r.Height);
            var t = layout.Titles[c.Id];
            Place.At(frame.Title, t.X - r.X, t.Y - r.Y);
            frame.Opacity = 1;
            _drawn[frame] = r;
        }
        foreach (var n in view.Nodes)
        {
            var r = layout.Nodes[n.Id];
            var origin = n.Container is null ? new Point(-m, -m) : layout.Containers[n.Container].TopLeft();
            var host = _hosts[n.Id];
            Place.At(host, r.X - origin.X, r.Y - origin.Y);
            _drawn[host] = r;
        }
        Highlight();
        PlaceRing();
        MoveTabStop();
    }

    /// <summary>The edge layers cover the diagram, and while a change moves, the one before it too.</summary>
    private void SizeLayers(Size size)
    {
        float m = Margin;
        foreach (var layer in (ReadOnlySpan<Element>)[_edges, _labels])
        {
            Place.At(layer, 0, 0);
            Place.Size(layer, size.Width + 2 * m, size.Height + 2 * m);
        }
    }

    private void PlaceRing()
    {
        if (_layout is not null && _selected is not null && (_hosts.TryGetValue(_selected, out var host) && _drawn.TryGetValue(host, out var r)
            || _layout.Nodes.TryGetValue(_selected, out r)))
        {
            Place.At(_ring, r.X + Margin - 4, r.Y + Margin - 4);
            Place.Size(_ring, r.Width + 8, r.Height + 8);
        }
        else
        {
            Place.At(_ring, 0, 0);
            Place.Size(_ring, 0, 0);
        }
        _ring.MarkPaintDirty();
    }

    private void FitOnce(bool animate = false)
    {
        if (_fitted || _layout is null || Camera.Viewport.Width <= 0) return;
        _fitted = true;
        Camera.Fit(animate: animate);
    }

    /// <summary>After a container collapsed or expanded in place, the camera moves the least that
    /// shows what it became, 16 units in from the edges: a pan, or when it is bigger than the
    /// window, a zoom out that fits it. It never zooms in, and leaves alone what is in view.</summary>
    private void Reveal(DiagramView before, DiagramView view, DiagramLayout layout, bool animate)
    {
        const float edge = 16;
        var port = Camera.Viewport;
        if (!_fitted || port.Width <= 2 * edge || port.Height <= 2 * edge) return;
        float x0 = float.MaxValue, y0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue;
        void Add(Rect r)
        {
            x0 = MathF.Min(x0, r.X);
            y0 = MathF.Min(y0, r.Y);
            x1 = MathF.Max(x1, r.Right);
            y1 = MathF.Max(y1, r.Bottom);
        }
        foreach (var c in view.Containers)
            if (before.HasNode(c.Id) && layout.Containers.TryGetValue(c.Id, out var r)) Add(r);
        foreach (var n in view.Nodes)
            if (before.Container(n.Id) is not null && layout.Nodes.TryGetValue(n.Id, out var r)) Add(r);
        if (x0 > x1) return;

        var box = new Rect(x0 + Margin, y0 + Margin, x1 - x0, y1 - y0);
        float scale = Camera.Scale;
        if (box.Width * scale > port.Width - 2 * edge || box.Height * scale > port.Height - 2 * edge)
        {
            Camera.ZoomTo(box, padding: edge, maxScale: scale, animate: animate);
            return;
        }
        var tl = Camera.ToViewport(new Point(box.X, box.Y));
        var br = Camera.ToViewport(new Point(box.Right, box.Bottom));
        float dx = tl.X < edge ? edge - tl.X : br.X > port.Width - edge ? port.Width - edge - br.X : 0;
        float dy = tl.Y < edge ? edge - tl.Y : br.Y > port.Height - edge ? port.Height - edge - br.Y : 0;
        if (dx != 0 || dy != 0) Camera.Set(scale, new Point(Camera.Offset.X + dx, Camera.Offset.Y + dy), animate);
    }

    // ── Edges ──

    private void StartRouting(DiagramView view, DiagramLayout layout)
    {
        _routing?.Cancel();
        _routes = EdgeRouter.Straight(view, layout);
        _index = null;
        _routed = view.Edges.Count == 0;
        if (!IsMoving) ShowEdges(view, layout);
        if (_routed) return;

        int version = ++_routeVersion;
        var cancel = new CancellationTokenSource();
        _routing = cancel;
        var ui = SynchronizationContext.Current;
        if (ui is null)
        {
            Routed(version, Safe(view, layout, cancel.Token));
            return;
        }
        Task.Run(() => Safe(view, layout, cancel.Token), cancel.Token).ContinueWith(t =>
        {
            if (t.IsCompletedSuccessfully && t.Result is { } routes)
                ui.Post(static s =>
                {
                    var (self, v, r) = ((DiagramSurfaceElement, int, RoutedEdge[]))s!;
                    self.Routed(v, r);
                }, (this, version, routes));
        }, TaskScheduler.Default);
    }

    private static RoutedEdge[]? Safe(DiagramView view, DiagramLayout layout, CancellationToken cancel)
    {
        try
        {
            return EdgeRouter.Route(view, layout, cancel);
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch (Exception ex)
        {
            // MSAGL failing leaves the straight lines: a diagram still, if a plainer one.
            Console.Error.WriteLine($"[HultUI.Diagrams] Routing the edges failed; they stay straight. {ex.GetType().Name}: {ex.Message}");
            return null;
        }
    }

    private void Routed(int version, RoutedEdge[]? routes)
    {
        if (version != _routeVersion || routes is null || !IsMounted) return;
        _routes = routes;
        _index = null;
        _routed = true;
        // While a change moves, the edges come back on these when it ends.
        if (!IsMoving && _placedView is { } view && _layout is { } layout) ShowEdges(view, layout);
    }

    /// <summary>Has the edge layers draw the placed view's edges as they are routed now.</summary>
    private void ShowEdges(DiagramView view, DiagramLayout layout)
    {
        if (_routes is null) return;
        _shownEdges = new EdgeSet(view, _routes, layout.Skeleton);
        if (_edgesWaiting) FadeEdgesIn();
        PlaceEdgeStop();
        _edges.MarkPaintDirty();
        _labels.MarkPaintDirty();
    }

    // ── Camera ──

    private void CameraMoved()
    {
        UpdateTransform();
        MarkPaintDirty();
    }

    /// <summary>The content's transform for the camera: drawn at <c>offset + scale × p</c>. A
    /// transform scales about the element's middle, so the translation takes that back.</summary>
    private void UpdateTransform()
    {
        float s = Camera.Scale;
        var size = Camera.Content;
        float hx = size.Width / 2, hy = size.Height / 2;
        var t = new Transform2D(0f, s, s, Camera.Offset.X - (1 - s) * hx, Camera.Offset.Y - (1 - s) * hy);
        _content.Transform = t.IsIdentity ? null : t;
    }

    bool IRevealHost.Reveal(Element target, Rect box)
    {
        // They stand still in their corner.
        if (OnButtons(target)) return true;
        var view = Layout.AbsoluteContentBox;
        const float edge = 16;
        float dx = 0, dy = 0;
        if (box.Width > view.Width - 2 * edge || box.X < view.X + edge) dx = view.X + edge - box.X;
        else if (box.Right > view.Right - edge) dx = view.Right - edge - box.Right;
        if (box.Height > view.Height - 2 * edge || box.Y < view.Y + edge) dy = view.Y + edge - box.Y;
        else if (box.Bottom > view.Bottom - edge) dy = view.Bottom - edge - box.Bottom;
        if (dx != 0 || dy != 0) Camera.PanBy(dx, dy);
        return true;
    }

    // ── Input ──

    private void OnPointerDown(PointerDownEvent e)
    {
        if (OnButtons(e.Target)) return;
        if (e.Button == PointerEvent.MiddleButton || (e.Button == PointerEvent.LeftButton && HostOf(e.Target) is null))
        {
            Camera.BeginDrag(e.LocalPosition);
            e.CapturePointer();
            // A press in a frame focuses the frame (the window's own rule); on the background, the diagram.
            if (FocusedWithin() is null) Focus();
            return;
        }
        if (e.Button == PointerEvent.LeftButton && HostOf(e.Target) is { IsTitle: false } host && _view.Node(host.ItemId) is { } node)
        {
            _onSelect?.Invoke(node);
            if (FocusedWithin() is null) Focus();
        }
    }

    private ItemHost? HostOf(Element? e)
    {
        for (; e is not null && !ReferenceEquals(e, this); e = e.Parent)
            if (e is ItemHost h) return h;
        return null;
    }

    private Element? FocusedWithin()
    {
        var focused = FocusManager?.FocusedElement;
        for (var e = focused; e is not null; e = e.Parent)
            if (ReferenceEquals(e, this)) return focused;
        return null;
    }
}

/// <summary>Diagrams (DIAGRAMS.md).</summary>
public static class Diagram
{
    /// <summary>A surface showing <paramref name="view"/>: give it the elements for its nodes with
    /// <c>.Node(...)</c>.</summary>
    public static DiagramSurfaceElement Surface(DiagramView view) => new() { View = view };
}

internal static class RectExtensions
{
    public static Point TopLeft(this Rect r) => new(r.X, r.Y);
}
