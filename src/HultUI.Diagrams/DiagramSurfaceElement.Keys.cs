using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Primitives;

namespace HultUI.Diagrams;

// The keyboard and screen readers (DIAGRAMS.md §8). Each node's host is a focus target, the selected
// node's (or the first one's) the one Tab stop, so Tab enters the diagram at it and leaves to the next
// control. Frames are targets too, where their titles are. The arrow keys move to the nearest target
// that way, and the selection follows to a node; Space asks the app to collapse or expand the target,
// Enter to drill into it, Backspace or Alt+Left to go up a level. A node's description lists its edges;
// Shift and an arrow go through them (DiagramSurfaceElement.EdgeStops.cs).
public sealed partial class DiagramSurfaceElement
{
    private Action<string>? _onToggle;
    private Action<string>? _onDrill;
    private Action? _onDrillOut;
    private Func<DiagramNode, string?>? _describe;
    private string? _tabStop;
    private bool _tabStopFocused;   // the stop is one the user moved to, not the first by default
    private (DiagramView View, Func<DiagramNode, string?>? Describe)? _described;

    /// <summary>Space on a node or a frame: the app collapses or expands it (or does nothing).</summary>
    public DiagramSurfaceElement OnToggle(Action<string> handler)
    {
        _onToggle = handler;
        return this;
    }

    /// <summary>Enter on a node or a frame, or a double-click on a frame: the app drills into it
    /// (<see cref="DrillPath"/>).</summary>
    public DiagramSurfaceElement OnDrill(Action<string> handler)
    {
        _onDrill = handler;
        return this;
    }

    /// <summary>Backspace or Alt+Left anywhere in the diagram: the app goes up a level.</summary>
    public DiagramSurfaceElement OnDrillOut(Action handler)
    {
        _onDrillOut = handler;
        return this;
    }

    /// <summary>What a screen reader says about a node after its name; by default its edges, to
    /// and from, by label and count.</summary>
    public DiagramSurfaceElement NodeDescription(Func<DiagramNode, string?> describe)
    {
        _describe = describe;
        return this;
    }

    /// <summary>The node Tab enters the diagram at.</summary>
    internal string? TabStop => _tabStop;

    /// <summary>Names, describes and marks each node's host after a sync, and moves the Tab stop.</summary>
    private void Announce(DiagramView view)
    {
        foreach (var n in view.Nodes)
        {
            var host = _hosts[n.Id];
            host.AccessibleName = host.Content?.AccessibleName ?? n.Label;
            host.AccessibleSelected = n.Id == _selected;
        }
        // The diagram is a Tab stop of its own only when it has no node to stop at.
        TabIndex = view.Nodes.Count > 0 ? -1 : 0;
        MoveTabStop();
        // The descriptions are the view's edges: made again when it is another view.
        if (_described is { } d && ReferenceEquals(d.View, view) && d.Describe == _describe) return;
        _described = (view, _describe);

        Dictionary<string, (List<DiagramEdge> To, List<DiagramEdge> From)>? edges = null;
        if (_describe is null)
        {
            edges = new Dictionary<string, (List<DiagramEdge>, List<DiagramEdge>)>(StringComparer.Ordinal);
            foreach (var e in view.Edges)
            {
                Edges(e.From).To.Add(e);
                Edges(e.To).From.Add(e);
            }
        }
        (List<DiagramEdge> To, List<DiagramEdge> From) Edges(string id)
        {
            if (!edges!.TryGetValue(id, out var x)) edges[id] = x = ([], []);
            return x;
        }

        foreach (var n in view.Nodes)
        {
            _hosts[n.Id].AccessibleDescription = _describe is not null ? _describe(n)
                : edges!.TryGetValue(n.Id, out var x) ? Relations(view, x.To, x.From) : null;
        }
    }

    /// <summary>The nodes' descriptions are written once per view: written again in the new language.</summary>
    internal override void OnStringsChanged()
    {
        if (_edgeStop is { } stop) Tell(stop);
        if (_described is not { } d) return;
        _described = null;
        Announce(d.View);
    }

    private static string? Relations(DiagramView view, List<DiagramEdge> to, List<DiagramEdge> from)
    {
        var words = DiagramStrings.Current;
        string? there = to.Count == 0 ? null : words.EdgesTo(Heaviest(view, to, e => e.To), Math.Max(0, to.Count - MostRelations));
        string? here = from.Count == 0 ? null : words.EdgesFrom(Heaviest(view, from, e => e.From), Math.Max(0, from.Count - MostRelations));
        return there is null ? here : here is null ? there : $"{there} {here}";
    }

    /// <summary>How many nodes a description names each way.</summary>
    private const int MostRelations = 8;

    private static string[] Heaviest(DiagramView view, List<DiagramEdge> edges, Func<DiagramEdge, string> end)
    {
        var heavy = HeaviestFirst(edges);
        var nodes = new string[Math.Min(MostRelations, heavy.Count)];
        for (int i = 0; i < nodes.Length; i++) nodes[i] = EndOf(view, heavy[i], end(heavy[i]));
        return nodes;
    }

    /// <summary>Equal counts keep the view's order (OrderBy is stable).</summary>
    private static List<DiagramEdge> HeaviestFirst(List<DiagramEdge> edges) =>
        edges.Count > 1 ? edges.OrderByDescending(e => e.Count).ToList() : edges;

    /// <summary>The selected node is the Tab stop, else the last one focused, else the first.</summary>
    internal void MoveTabStop()
    {
        string? stop = _selected is { } s && _hosts.ContainsKey(s) ? s
            : _tabStopFocused && _tabStop is { } t && _hosts.ContainsKey(t) ? t
            : First();
        _tabStop = stop;
        foreach (var (id, host) in _hosts) host.TabIndex = id == stop ? 0 : -1;
    }

    /// <summary>The node at the top left, reading as a page does.</summary>
    private string? First()
    {
        if (_layout is null) return _view.Nodes.Count > 0 ? _view.Nodes[0].Id : null;
        string? best = null;
        Rect bestBox = default;
        foreach (var (id, r) in _layout.Nodes)
        {
            if (!_hosts.ContainsKey(id)) continue;
            if (best is null || r.Y < bestBox.Y - 0.5f || (MathF.Abs(r.Y - bestBox.Y) <= 0.5f && r.X < bestBox.X))
                (best, bestBox) = (id, r);
        }
        return best;
    }

    internal void HostFocused(ItemHost host)
    {
        if (host.IsTitle || !_hosts.TryGetValue(host.ItemId, out var h) || !ReferenceEquals(h, host)) return;
        _tabStop = host.ItemId;
        _tabStopFocused = true;
        MoveTabStop();
    }

    /// <summary>The id of the node or frame that has the focus, or of the node whose edge has it, or null.</summary>
    private string? FocusedItem() => FocusedWithin() switch
    {
        ItemHost { IsTitle: false } h => h.ItemId,
        FrameElement f => f.ContainerId,
        EdgeStop s => s.Node,
        _ => null,
    };

    /// <summary>A sync took the focused node or frame away: the focus goes to what took its id (a
    /// collapsed container's node, an expanded node's frame), else to the diagram.</summary>
    private void KeepFocus(string? id, Element? had)
    {
        if (id is null || had is null || (!IsLeaving(had) && had.Parent is not null)) return;
        Element? now = _hosts.TryGetValue(id, out var host) ? host : _frames.TryGetValue(id, out var frame) ? frame : null;
        (now ?? this).Focus();
    }

    // ── Keys ──

    /// <summary>The arrows, alone and with Shift, Space, Enter, Escape on an edge, Backspace and Alt+Left.
    /// True when the key was one of them and did something.</summary>
    private bool ItemKey(KeyDownEvent e)
    {
        if ((e.Key == KeyCode.Backspace && e.Modifiers == KeyModifiers.None)
            || (e.Key == KeyCode.Left && e.Modifiers == KeyModifiers.Alt))
        {
            if (_onDrillOut is null) return false;
            _onDrillOut();
            return true;
        }
        if (e.Modifiers == KeyModifiers.Shift && e.Key is KeyCode.Up or KeyCode.Down or KeyCode.Left or KeyCode.Right)
            return StepEdge(e.Key is KeyCode.Right or KeyCode.Down ? 1 : -1);
        if (e.Modifiers != KeyModifiers.None) return false;
        var focused = FocusManager?.FocusedElement;
        if (focused is EdgeStop edge)
        {
            switch (e.Key)
            {
                case KeyCode.Enter or KeyCode.NumpadEnter:
                    Follow(edge);
                    return true;
                case KeyCode.Escape:
                    edge.Parent!.Focus();
                    return true;
                case KeyCode.Space:
                    return false;
                default:
                    focused = edge.Parent;   // the arrows go on from its node
                    break;
            }
        }
        Element? item = focused is ItemHost { IsTitle: false } or FrameElement ? focused : null;
        if (item is null && !ReferenceEquals(focused, this)) return false;
        string? id = item switch { ItemHost h => h.ItemId, FrameElement f => f.ContainerId, _ => null };

        switch (e.Key)
        {
            case KeyCode.Up or KeyCode.Down or KeyCode.Left or KeyCode.Right:
                if (item is null) return FocusTabStop();
                var dir = e.Key switch
                {
                    KeyCode.Up => FocusDirection.Up,
                    KeyCode.Down => FocusDirection.Down,
                    KeyCode.Left => FocusDirection.Left,
                    _ => FocusDirection.Right,
                };
                if (Nearest(item, dir) is { } next) FocusItem(next);
                return true;
            case KeyCode.Space when id is not null && _onToggle is not null:
                _onToggle(id);
                return true;
            case KeyCode.Enter or KeyCode.NumpadEnter when id is not null && _onDrill is not null:
                _onDrill(id);
                return true;
            default:
                return false;
        }
    }

    /// <summary>An arrow with the focus on the diagram itself: to the node Tab enters at.</summary>
    private bool FocusTabStop()
    {
        if (_tabStop is { } stop && _hosts.TryGetValue(stop, out var host)) FocusItem(host);
        return true;
    }

    /// <summary>Focuses a node or a frame, pans it into view, and selects a node.</summary>
    private void FocusItem(Element item)
    {
        item.Focus();
        if (Target(item) is { } box) ShowInView(box);
        if (item is ItemHost h && _view.Node(h.ItemId) is { } node) _onSelect?.Invoke(node);
    }

    /// <summary>Where a target is for the arrow keys, in the diagram: a node's box, a frame's title.</summary>
    private Rect? Target(Element e)
    {
        if (!_drawn.TryGetValue(e, out var r)) return null;
        if (e is FrameElement f && _layout is { } l && l.Titles.TryGetValue(f.ContainerId, out var t) && l.Containers.TryGetValue(f.ContainerId, out var c))
            return new Rect(r.X + t.X - c.X, r.Y + t.Y - c.Y, t.Width, t.Height);
        return r;
    }

    /// <summary>The nearest node or frame from <paramref name="from"/> in a direction, by the rule the
    /// D-pad moves by (FocusTraversal, Android's FocusFinder), over where they are in the diagram.</summary>
    private Element? Nearest(Element from, FocusDirection direction)
    {
        if (Target(from) is not { } at) return null;
        Element? best = null;
        Rect bestBox = default;
        foreach (var candidate in _hosts.Values.Cast<Element>().Concat(_frames.Values))
        {
            if (ReferenceEquals(candidate, from) || Target(candidate) is not { } box) continue;
            if (!Spatial.IsToward(direction, at, box)) continue;
            if (best is null || Spatial.IsBetter(direction, at, box, bestBox)) (best, bestBox) = (candidate, box);
        }
        return best;
    }

    /// <summary>Pans the camera the least that shows <paramref name="content"/> (in the diagram), 16
    /// pixels in from the edges.</summary>
    private void ShowInView(Rect content)
    {
        const float edge = 16;
        var tl = Camera.ToViewport(new Point(content.X + Margin, content.Y + Margin));
        var br = Camera.ToViewport(new Point(content.Right + Margin, content.Bottom + Margin));
        var view = Camera.Viewport;
        float dx = 0, dy = 0;
        if (br.X - tl.X > view.Width - 2 * edge || tl.X < edge) dx = edge - tl.X;
        else if (br.X > view.Width - edge) dx = view.Width - edge - br.X;
        if (br.Y - tl.Y > view.Height - 2 * edge || tl.Y < edge) dy = edge - tl.Y;
        else if (br.Y > view.Height - edge) dy = view.Height - edge - br.Y;
        if (dx != 0 || dy != 0) Camera.PanBy(dx, dy);
    }

    private void OnDoubleClick(DoubleClickEvent e)
    {
        if (e.Handled || _onDrill is null) return;
        // A node's own element, and the controls in a title, have their double-clicks to themselves.
        for (var x = e.Target; x is not null && !ReferenceEquals(x, this); x = x.Parent)
        {
            if (x is ItemHost { IsTitle: false }) return;
            if (x is FrameElement f)
            {
                _onDrill(f.ContainerId);
                e.Handled = true;
                return;
            }
            if (x.IsFocusable && x is not ItemHost) return;
        }
    }
}

/// <summary>The D-pad's rule for the nearest box in a direction (FocusTraversal, after Android's
/// FocusFinder), over boxes in one space.</summary>
internal static class Spatial
{
    public static bool IsToward(FocusDirection direction, Rect from, Rect to) => direction switch
    {
        FocusDirection.Left => (from.Right > to.Right || from.X >= to.Right) && from.X > to.X && to.X + to.Width / 2f < from.X,
        FocusDirection.Right => (from.X < to.X || from.Right <= to.X) && from.Right < to.Right && to.X + to.Width / 2f > from.Right,
        FocusDirection.Up => (from.Bottom > to.Bottom || from.Y >= to.Bottom) && from.Y > to.Y && to.Y + to.Height / 2f < from.Y,
        _ => (from.Y < to.Y || from.Bottom <= to.Y) && from.Bottom < to.Bottom && to.Y + to.Height / 2f > from.Bottom,
    };

    public static bool IsBetter(FocusDirection direction, Rect from, Rect a, Rect b)
    {
        if (BeamBeats(direction, from, a, b)) return true;
        if (BeamBeats(direction, from, b, a)) return false;
        return Weighted(direction, from, a) < Weighted(direction, from, b);
    }

    private static bool InBeam(FocusDirection direction, Rect from, Rect to) =>
        direction is FocusDirection.Left or FocusDirection.Right
            ? to.Bottom > from.Y && to.Y < from.Bottom
            : to.Right > from.X && to.X < from.Right;

    private static float Major(FocusDirection direction, Rect from, Rect to) => MathF.Max(0f, direction switch
    {
        FocusDirection.Left => from.X - to.Right,
        FocusDirection.Right => to.X - from.Right,
        FocusDirection.Up => from.Y - to.Bottom,
        _ => to.Y - from.Bottom,
    });

    private static float MajorToFarEdge(FocusDirection direction, Rect from, Rect to) => MathF.Max(1f, direction switch
    {
        FocusDirection.Left => from.X - to.X,
        FocusDirection.Right => to.Right - from.Right,
        FocusDirection.Up => from.Y - to.Y,
        _ => to.Bottom - from.Bottom,
    });

    private static float Minor(FocusDirection direction, Rect from, Rect to) =>
        direction is FocusDirection.Left or FocusDirection.Right
            ? MathF.Abs(from.Y + from.Height / 2f - (to.Y + to.Height / 2f))
            : MathF.Abs(from.X + from.Width / 2f - (to.X + to.Width / 2f));

    private static bool BeamBeats(FocusDirection direction, Rect from, Rect a, Rect b)
    {
        if (!InBeam(direction, from, a) || InBeam(direction, from, b)) return false;
        if (direction is FocusDirection.Left or FocusDirection.Right) return true;
        return Major(direction, from, a) < MajorToFarEdge(direction, from, b);
    }

    private static float Weighted(FocusDirection direction, Rect from, Rect to)
    {
        float major = Major(direction, from, to), minor = Minor(direction, from, to);
        return 13f * major * major + minor * minor;
    }
}
