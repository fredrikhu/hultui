using HultUI.Core.Events;

namespace HultUI.Diagrams;

// Reading a hairball (DIAGRAMS.md §5): the node under the pointer, else the selected one, has its
// edges drawn over the rest and the rest dimmed, with the nodes they do not join; the edge under the
// pointer, or the one the keys are on, the same, with its two ends.
public sealed partial class DiagramSurfaceElement
{
    private string? _hoverNode;
    private (string From, string To)? _hoverEdge;
    private DiagramTheme _theme = new();

    /// <summary>The node whose edges are drawn over the rest: the one under the pointer, else the
    /// selected one; null when an edge is (<see cref="HighlightedEdge"/>) or nothing is.</summary>
    public string? HighlightedNode => HighlightedEdge is null ? _hoverNode ?? (_selected is { } s && _view.HasNode(s) ? s : null) : null;

    /// <summary>The edge under the pointer, else the one the keys are on when the pointer is on no node,
    /// by its ends, or null.</summary>
    public (string From, string To)? HighlightedEdge => _hoverEdge ?? (_hoverNode is null ? FocusedEdge : null);

    protected internal override void ApplyTheme(HultUI.Core.Styling.Theme theme)
    {
        base.ApplyTheme(theme);
        _theme = theme.Get<DiagramTheme>();
        Highlight();
    }

    private void Hover(PointerMoveEvent e)
    {
        if (HostOf(e.Target) is { IsTitle: false } host)
        {
            SetHover(host.ItemId, null);
            return;
        }
        var edge = EdgeAt(e.Position);
        SetHover(null, edge is null ? null : (edge.From, edge.To));
    }

    private void SetHover(string? node, (string, string)? edge)
    {
        if (node == _hoverNode && edge == _hoverEdge) return;
        _hoverNode = node;
        _hoverEdge = edge;
        Highlight();
    }

    /// <summary>Whether <paramref name="edge"/> is drawn over the rest: null when nothing is
    /// highlighted, so every edge is drawn as it is.</summary>
    internal bool? IsHighlighted(DiagramEdge edge)
    {
        if (HighlightedEdge is { } h) return IsEdge(edge, h);
        if (HighlightedNode is { } n) return edge.From == n || edge.To == n;
        return null;
    }

    /// <summary>How strongly node <paramref name="id"/> is drawn: dimmed while something is
    /// highlighted that its edges do not reach.</summary>
    private float TargetOpacity(string id)
    {
        if (HighlightedEdge is { } h) return id == h.From || id == h.To ? 1 : _theme.DimmedNodeOpacity;
        if (HighlightedNode is not { } n || id == n) return 1;
        foreach (var e in _view.Edges)
            if ((e.From == n && e.To == id) || (e.To == n && e.From == id)) return 1;
        return _theme.DimmedNodeOpacity;
    }

    /// <summary>Dims what is not highlighted and redraws the edges; a move in flight dims as it ends.</summary>
    private void Highlight()
    {
        _edges.MarkPaintDirty();
        _labels.MarkPaintDirty();
        if (IsMoving) return;
        var lit = HighlightedEdge;
        var bright = HighlightedNode is { } n ? Neighbours(n) : null;
        foreach (var (id, host) in _hosts)
        {
            float o = lit is { } h ? (id == h.From || id == h.To ? 1 : _theme.DimmedNodeOpacity)
                : bright is null || bright.Contains(id) ? 1 : _theme.DimmedNodeOpacity;
            host.Opacity = o;
        }
    }

    private HashSet<string> Neighbours(string id)
    {
        var set = new HashSet<string>(StringComparer.Ordinal) { id };
        foreach (var e in _view.Edges)
        {
            if (e.From == id) set.Add(e.To);
            else if (e.To == id) set.Add(e.From);
        }
        return set;
    }
}
