using System.Globalization;
using HultUI.Core.Accessibility;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;

namespace HultUI.Diagrams;

// One edge at a time by key (DIAGRAMS.md §8): Shift and an arrow go through the focused node's edges in
// the order its description names them, Enter follows the one that has the focus to its other end, and
// Escape goes back to the node. The edge is a real focus target, a link in its node, so a reader tells it
// and follows it as it does any other. There is one, made for the step and gone with it: a diagram has
// thousands of edges, and an element for each would cost every frame and every reader.
public sealed partial class DiagramSurfaceElement
{
    private Func<DiagramEdge, string?>? _describeEdge;
    private EdgeStop? _edgeStop;
    private (string From, string To)? _lastEdge;   // where stepping goes on from

    /// <summary>What a screen reader says about an edge the keys are on, after its other end, its count
    /// and its place among the node's edges: what <see cref="EdgeStyle"/> shows only by the line, say.
    /// Nothing by default.</summary>
    public DiagramSurfaceElement EdgeDescription(Func<DiagramEdge, string?> describe)
    {
        _describeEdge = describe;
        return this;
    }

    /// <summary>The edge that has the keyboard's focus, by its ends, or null.</summary>
    internal (string From, string To)? FocusedEdge => _edgeStop is { IsFocused: true } s ? (s.Edge.From, s.Edge.To) : null;

    /// <summary>The edges of a node, in the order its description has them: to others, then from them,
    /// the heaviest first.</summary>
    private static List<DiagramEdge> EdgesOf(DiagramView view, string node)
    {
        var to = new List<DiagramEdge>();
        var from = new List<DiagramEdge>();
        foreach (var e in view.Edges)
        {
            if (e.From == node) to.Add(e);
            else if (e.To == node) from.Add(e);
        }
        return [.. HeaviestFirst(to), .. HeaviestFirst(from)];
    }

    /// <summary>Shift and an arrow: the next (1) or previous (-1) edge of the node that has the focus, or
    /// whose edge has it. A node just come to starts at the edge the keys were last on when it is one of its
    /// own, so the way back is the first step.</summary>
    private bool StepEdge(int way)
    {
        var focused = FocusManager?.FocusedElement;
        if (ReferenceEquals(focused, this)) return FocusTabStop();
        var stop = focused as EdgeStop;
        if ((stop?.Parent ?? focused) is not ItemHost { IsTitle: false } host) return false;

        var edges = stop?.Edges ?? EdgesOf(_view, host.ItemId);
        if (edges.Count == 0)
        {
            Announce(DiagramStrings.Current.NoEdges);
            return true;
        }
        int at = stop is not null ? (stop.Index + way + edges.Count) % edges.Count
            : _lastEdge is { } last ? edges.FindIndex(e => IsEdge(e, last)) : -1;
        if (at < 0) at = way > 0 ? 0 : edges.Count - 1;

        var next = new EdgeStop(this, host.ItemId) { Edges = edges, Index = at };
        Tell(next);
        // The old one leaves after the focus has, so the focus is never nowhere in between.
        var was = _edgeStop;
        _edgeStop = next;
        _lastEdge = (next.Edge.From, next.Edge.To);
        // The keys have it now; the pointer takes it back when it moves.
        _hoverNode = null;
        _hoverEdge = null;
        host.AddChild(next);
        PlaceEdgeStop();
        next.Focus();
        was?.Parent?.RemoveChild(was);
        if (Target(host) is { } box) ShowInView(box);
        return true;
    }

    /// <summary>Enter on an edge, or a reader's own way to follow a link: to the node at its other end.</summary>
    internal void Follow(EdgeStop stop)
    {
        string other = stop.Edge.From == stop.Node ? stop.Edge.To : stop.Edge.From;
        if (_hosts.TryGetValue(other, out var host)) FocusItem(host);
    }

    internal void EdgeStopFocus(EdgeStop stop)
    {
        if (!ReferenceEquals(stop, _edgeStop)) return;   // one step to the next
        // Gone when the focus went on in the diagram. Out of it, it waits: a dialog that closes gives the
        // focus back to what had it.
        if (!stop.IsFocused && FocusedWithin() is not null) DropEdgeStop();
        else Highlight();
    }

    private void DropEdgeStop()
    {
        if (_edgeStop is not { } stop) return;
        _edgeStop = null;
        stop.Parent?.RemoveChild(stop);
        Highlight();
    }

    /// <summary>After a sync: the edge the keys are on is told as the view has it now, or goes with its
    /// edge, and <see cref="KeepFocus"/> gives the focus to its node.</summary>
    private void KeepEdgeStop(DiagramView view)
    {
        if (_edgeStop is not { } stop) return;
        if (_hosts.TryGetValue(stop.Node, out var host) && ReferenceEquals(stop.Parent, host))
        {
            var edges = EdgesOf(view, stop.Node);
            int at = edges.FindIndex(e => IsEdge(e, (stop.Edge.From, stop.Edge.To)));
            if (at >= 0)
            {
                (stop.Edges, stop.Index) = (edges, at);
                Tell(stop);
                return;
            }
        }
        DropEdgeStop();
    }

    /// <summary>"To Element, 30", "Edge 2 of 5."</summary>
    private void Tell(EdgeStop stop)
    {
        var words = DiagramStrings.Current;
        var edge = stop.Edge;
        stop.AccessibleName = edge.From == stop.Node ? words.EdgeTo(EndOf(_view, edge, edge.To)) : words.EdgeFrom(EndOf(_view, edge, edge.From));
        string place = words.EdgePlace(stop.Index + 1, stop.Edges.Count);
        stop.AccessibleDescription = _describeEdge?.Invoke(edge) is { Length: > 0 } more ? $"{place} {more}" : place;
    }

    /// <summary>An edge's end as a reader hears it: its label, and how many references the edge stands
    /// for when there are several.</summary>
    private static string EndOf(DiagramView view, DiagramEdge edge, string end)
    {
        string label = view.Node(end)!.Label;
        return edge.Count > 1 ? string.Create(CultureInfo.InvariantCulture, $"{label}, {edge.Count}") : label;
    }

    /// <summary>Puts the edge's stop over its line, for a reader that shows where it is and a magnifier
    /// that follows the focus.</summary>
    private void PlaceEdgeStop()
    {
        if (_edgeStop is not { Parent: ItemHost host } stop || !_drawn.TryGetValue(host, out var node)) return;
        var over = node;
        if (_routes is { } routes && ShownView is { } view)
            for (int i = 0; i < routes.Length; i++)
                if (IsEdge(view.Edges[i], (stop.Edge.From, stop.Edge.To)))
                {
                    over = routes[i].Bounds;
                    break;
                }
        const float around = 4;   // a level line has no height
        Place.At(stop, over.X - node.X - around, over.Y - node.Y - around);
        Place.Size(stop, over.Width + 2 * around, over.Height + 2 * around);
    }

    private static bool IsEdge(DiagramEdge e, (string From, string To) ends) => e.From == ends.From && e.To == ends.To;
}

/// <summary>The edge the keys are on: a link to its other end, in the host of the node it was reached
/// from. Its line shows the focus (<see cref="EdgeLayerElement"/>).</summary>
internal sealed class EdgeStop : Element
{
    public EdgeStop(DiagramSurfaceElement surface, string node)
    {
        Node = node;
        Position.Type = PositionType.Absolute;
        Role = AccessibilityRole.Link;
        IsFocusable = true;
        TabIndex = -1;
        ShowsFocusVisual = false;
        IsHitTestVisible = false;
        OnOwn<FocusEvent>(_ => surface.EdgeStopFocus(this));
        OnOwn<BlurEvent>(_ => surface.EdgeStopFocus(this));
        OnOwn<ClickEvent>(e =>
        {
            surface.Follow(this);
            e.Handled = true;
        });
    }

    /// <summary>The node whose edges the keys go through.</summary>
    public string Node { get; }

    /// <summary>Its edges, and which of them this is.</summary>
    public required List<DiagramEdge> Edges { get; set; }

    public required int Index { get; set; }

    public DiagramEdge Edge => Edges[Index];
}
