using HultUI.Core.Animation;
using HultUI.Core.Elements;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Diagrams.Edges;
using HultUI.Diagrams.Layout;

namespace HultUI.Diagrams;

/// <summary>The edges one placement of a view draws: its view, their routes and which placement followed.</summary>
internal sealed record EdgeSet(DiagramView View, RoutedEdge[] Routes, IReadOnlyList<bool> Skeleton);

// A change of the picture moving (DIAGRAMS.md §7): every box from where it is drawn to where the new
// placement puts it, what leaves fading out, what arrives fading in, the edges out and back. Whether it
// moves at all is asked first (Animates), so its tweens are essential: they follow that answer.
public sealed partial class DiagramSurfaceElement
{
    /// <summary>How long the edges take to fade out when a change starts moving, and back in after.</summary>
    private const float EdgesOut = 0.08f, EdgesIn = 0.15f;

    /// <summary>How long the edges wait for their routes after a move before they come back straight.</summary>
    private const float EdgesWait = 0.3f;

    private TweenHandle _move;
    private TweenHandle _edgeFade;
    private bool _edgesWaiting;
    private Moving[] _moving = [];
    private readonly List<Element> _leaving = [];
    private readonly Dictionary<string, Element> _leavingById = new(StringComparer.Ordinal);

    /// <summary>Where each frame and node host is drawn now, in the diagram's own space (the
    /// layout's, before the margin): what the next move starts from.</summary>
    private readonly Dictionary<Element, Rect> _drawn = new(ReferenceEqualityComparer.Instance);

    /// <summary>One box moving: from where to where, how strongly drawn at each end, whether it is
    /// sized (a frame) or only placed (a node's host, as big as its element), and a frame's title's
    /// place in it.</summary>
    private readonly record struct Moving(Element Element, Rect From, Rect To, float FromOpacity, float ToOpacity, bool Sized, Point? Title);

    /// <summary>How long a change of the picture moves, in seconds (DIAGRAMS.md §7: about 250 ms).
    /// 0 jumps, as <see cref="ReducedMotion"/> does.</summary>
    public float MoveDuration { get; set; } = 0.25f;

    /// <summary>Whether a change of the picture is moving.</summary>
    public bool IsMoving => !_move.IsComplete;

    // For tests: where a node or a frame is drawn now, how many leaving boxes are fading, the edges' fade.
    internal Rect? DrawnNode(string id) => _hosts.TryGetValue(id, out var h) && _drawn.TryGetValue(h, out var r) ? r : null;
    internal Rect? DrawnFrame(string id) => _frames.TryGetValue(id, out var f) && _drawn.TryGetValue(f, out var r) ? r : null;
    internal int LeavingCount => _leaving.Count;
    internal float EdgeOpacity => _edges.Opacity;
    internal float NodeOpacity(string id) => _hosts[id].Opacity;
    internal Element ContentElement => _content;

    /// <summary>Whether a change now would move rather than jump.</summary>
    private bool Animates => !Jumps && MoveDuration > 0 && _layout is not null && IsMounted;

    /// <summary>Takes an item the view no longer has away: at once, or (<paramref name="fade"/>) left
    /// where it is to fade out with the next move, out of reach of the pointer and readers.</summary>
    private void Remove(Element e, string id, bool fade)
    {
        if (!fade)
        {
            e.Parent?.RemoveChild(e);
            _drawn.Remove(e);
            return;
        }
        e.AccessibilityHidden = true;
        e.IsHitTestVisible = false;
        e.IsFocusable = false;
        _leaving.Add(e);
        _leavingById[id] = e;
    }

    /// <summary>Starts moving to <paramref name="layout"/>, from where everything is drawn.</summary>
    private void StartMove(DiagramView view, DiagramLayout layout, DiagramLayout was)
    {
        _move.Cancel();
        var moving = new List<Moving>();
        var fresh = new HashSet<string>(StringComparer.Ordinal);   // frames that arrive with this move

        // The offset a new item inside a new frame rides with, so it arrives with the frame.
        bool Rides(string? container, out Point d)
        {
            d = default;
            if (container is null || !fresh.Contains(container)) return false;
            var f = moving.First(x => ReferenceEquals(x.Element, _frames[container]));
            d = new Point(f.From.X - f.To.X, f.From.Y - f.To.Y);
            return true;
        }

        foreach (var c in ByDepth(view))
        {
            var frame = _frames[c.Id];
            var to = layout.Containers[c.Id];
            var title = layout.Titles[c.Id];
            Rect from;
            float opacity;
            if (_drawn.TryGetValue(frame, out var at)) (from, opacity) = (at, frame.Opacity);
            else
            {
                fresh.Add(c.Id);
                // A node expanded: the frame grows out of it.
                if (_leavingById.TryGetValue(c.Id, out var node) && _drawn.TryGetValue(node, out var nodeAt)) (from, opacity) = (nodeAt, 0);
                else if (Rides(c.Parent, out var d)) (from, opacity) = (Shift(to, d), 1);
                else (from, opacity) = (to, 0);
            }
            moving.Add(new Moving(frame, from, to, opacity, 1, true, new Point(title.X - to.X, title.Y - to.Y)));
            frame.Box.OverflowX = Overflow.Hidden;
            frame.Box.OverflowY = Overflow.Hidden;
        }
        foreach (var n in view.Nodes)
        {
            var host = _hosts[n.Id];
            var to = layout.Nodes[n.Id];
            Rect from;
            float opacity;
            if (_drawn.TryGetValue(host, out var at)) (from, opacity) = (at, host.Opacity);
            // A container collapsed: its node arrives at the frame's top left.
            else if (_leavingById.TryGetValue(n.Id, out var frame) && _drawn.TryGetValue(frame, out var frameAt))
                (from, opacity) = (new Rect(frameAt.X, frameAt.Y, to.Width, to.Height), 0);
            else if (Rides(n.Container, out var d)) (from, opacity) = (Shift(to, d), 1);
            else (from, opacity) = (to, 0);
            moving.Add(new Moving(host, from, to, opacity, TargetOpacity(n.Id), false, null));
        }
        foreach (var ghost in _leaving)
        {
            if (ghost.Parent is null || IsLeaving(ghost.Parent)) continue;   // rides in the ghost it is in
            var at = _drawn.TryGetValue(ghost, out var r) ? r : default;
            var to = at;
            // A frame collapsing shrinks into its node.
            if (ghost is FrameElement f && layout.Nodes.TryGetValue(f.ContainerId, out var node)) to = node;
            moving.Add(new Moving(ghost, at, to, ghost.Opacity, 0, ghost is FrameElement, null));
        }
        // Parents before what is in them, so each is placed in where its parent is drawn.
        _moving = moving.OrderBy(x => Depth(x.Element)).ToArray();

        // The content and the layers keep room for both pictures while it moves.
        SizeLayers(new Size(MathF.Max(was.Size.Width, layout.Size.Width), MathF.Max(was.Size.Height, layout.Size.Height)));
        Place.Size(_content, layout.Size.Width + 2 * Margin, layout.Size.Height + 2 * Margin);

        HoldSizes();
        FadeEdgesOut();
        Step(0);
        _move = Animate.Value(0f, 1f, Step).Duration(MoveDuration).Ease(Easing.EaseInOutCubic).OnComplete(EndMove).Essential().Start();
    }

    private static Rect Shift(Rect r, Point d) => new(r.X + d.X, r.Y + d.Y, r.Width, r.Height);

    private bool IsLeaving(Element e)
    {
        foreach (var g in _leaving)
            if (ReferenceEquals(g, e)) return true;
        return false;
    }

    private int Depth(Element e)
    {
        int d = 0;
        for (var x = e.Parent; x is not null && !ReferenceEquals(x, _content); x = x.Parent) d++;
        return d;
    }

    /// <summary>Draws the move at <paramref name="t"/>, 0 to 1, eased.</summary>
    private void Step(float t)
    {
        float m = Margin;
        foreach (var e in _moving)
        {
            var r = new Rect(
                e.From.X + (e.To.X - e.From.X) * t, e.From.Y + (e.To.Y - e.From.Y) * t,
                e.From.Width + (e.To.Width - e.From.Width) * t, e.From.Height + (e.To.Height - e.From.Height) * t);
            _drawn[e.Element] = r;
            var parent = e.Element.Parent;
            var origin = parent is not null && !ReferenceEquals(parent, _content) && _drawn.TryGetValue(parent, out var pr)
                ? pr.TopLeft() : new Point(-m, -m);
            Place.At(e.Element, r.X - origin.X, r.Y - origin.Y);
            if (e.Sized) Place.Size(e.Element, MathF.Max(0, r.Width), MathF.Max(0, r.Height));
            if (e.Title is { } title && e.Element is FrameElement f) Place.At(f.Title, title.X, title.Y);
            // What leaves is gone by 40 % of the way and what arrives comes in from 30 %, so a node
            // fading out and the frame growing out of it (or the other way) barely overlap.
            float fade = e.ToOpacity < e.FromOpacity && e.ToOpacity == 0 ? MathF.Min(1, t / 0.4f)
                : e.FromOpacity == 0 && e.ToOpacity > 0 ? Math.Clamp((t - 0.3f) / 0.7f, 0, 1)
                : t;
            e.Element.Opacity = e.FromOpacity + (e.ToOpacity - e.FromOpacity) * fade;
        }
        PlaceRing();
    }

    /// <summary>The move ended: what left goes, everything is where the placement has it, and the
    /// edges come back on their routes, or straight if routing is not done soon.</summary>
    private void EndMove()
    {
        DropGhosts();
        _moving = [];
        if (_placedView is not { } view || _layout is not { } layout) return;
        Apply(view, layout);
        _shownEdges = _routes is null ? null : new EdgeSet(view, _routes, layout.Skeleton);
        PlaceEdgeStop();
        _edges.MarkPaintDirty();
        _labels.MarkPaintDirty();
        if (_routed) FadeEdgesIn();
        else
        {
            _edgesWaiting = true;
            FadeEdgesIn(EdgesWait);
        }
    }

    /// <summary>Stops a move where it is and puts everything in its place, the edges shown.</summary>
    private void FinishMove()
    {
        if (_move.IsComplete && _leaving.Count == 0) return;
        _move.Cancel();
        DropGhosts();
        _moving = [];
        _edgeFade.Cancel();
        _edgesWaiting = false;
        _edges.Opacity = 1;
        _labels.Opacity = 1;
    }

    private void DropGhosts()
    {
        foreach (var ghost in _leaving)
        {
            ghost.Parent?.RemoveChild(ghost);
            _drawn.Remove(ghost);
        }
        _leaving.Clear();
        _leavingById.Clear();
        foreach (var f in _frames.Values)
        {
            f.Box.OverflowX = Overflow.Visible;
            f.Box.OverflowY = Overflow.Visible;
            f.MarkLayoutDirty();
            Hold(f.Title, null);
        }
        foreach (var host in _hosts.Values) Hold(host, null);
    }

    /// <summary>Holds every node and title at the width it was placed at while the frames around
    /// them move: a frame growing out of a node is narrower than its own title for a while, and
    /// a title squeezed by it would be a size change to place again, and again.</summary>
    private void HoldSizes()
    {
        foreach (var (id, host) in _hosts)
            Hold(host, _placedNodeSizes is { } n && n.TryGetValue(id, out var s) ? s.Width : null);
        foreach (var (id, frame) in _frames)
            Hold(frame.Title, _placedTitleSizes is { } t && t.TryGetValue(id, out var s) ? s.Width : null);
    }

    private static void Hold(ItemHost host, float? width)
    {
        var min = width is { } w ? Dimension.Px(w) : Dimension.None;
        if (host.Box.MinWidth == min) return;
        host.Box.MinWidth = min;
        host.MarkLayoutDirty();
    }

    private void FadeEdgesOut()
    {
        _edgeFade.Cancel();
        _edgesWaiting = false;
        float from = _edges.Opacity;
        _edgeFade = Animate.Value(from, 0f, SetEdgeOpacity).Duration(EdgesOut * from).Essential().Start();
    }

    /// <summary>Fades the edges in, after <paramref name="delay"/> seconds: what routing has when the
    /// fade starts is what comes in.</summary>
    private void FadeEdgesIn(float delay = 0)
    {
        _edgeFade.Cancel();
        if (delay <= 0) _edgesWaiting = false;
        float from = _edges.Opacity;
        _edgeFade = Animate.Value(from, 1f, v =>
        {
            _edgesWaiting = false;
            SetEdgeOpacity(v);
        }).Delay(delay).Duration(EdgesIn * (1 - from)).Essential().Start();
    }

    private void SetEdgeOpacity(float v)
    {
        _edges.Opacity = v;
        _labels.Opacity = v;
    }
}
