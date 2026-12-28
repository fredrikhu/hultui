using HultUI.Core.Primitives;

namespace HultUI.Diagrams.Edges;

/// <summary>
/// Finds the edge under a point (DIAGRAMS.md §5): a grid of square cells over the diagram, each
/// listing the edges whose flattened lines pass through it, so a lookup measures only the few edges
/// near the point rather than all of them.
/// </summary>
internal sealed class EdgeIndex
{
    private const float Cell = 64;
    private readonly RoutedEdge[] _edges;
    private readonly Dictionary<(int, int), List<int>> _cells = new();
    private readonly float _reach;

    /// <param name="edges">The lines, in diagram units.</param>
    /// <param name="reach">The farthest a point is from a line and still on it, in diagram units:
    /// segments are filed in every cell this close to them.</param>
    public EdgeIndex(RoutedEdge[] edges, float reach)
    {
        _edges = edges;
        _reach = reach;
        for (int e = 0; e < edges.Length; e++)
        {
            var pts = edges[e].Points;
            for (int k = 1; k < pts.Length; k++)
            {
                var a = pts[k - 1];
                var b = pts[k];
                int x0 = CellOf(MathF.Min(a.X, b.X) - reach), x1 = CellOf(MathF.Max(a.X, b.X) + reach);
                int y0 = CellOf(MathF.Min(a.Y, b.Y) - reach), y1 = CellOf(MathF.Max(a.Y, b.Y) + reach);
                for (int cx = x0; cx <= x1; cx++)
                    for (int cy = y0; cy <= y1; cy++)
                    {
                        if (!_cells.TryGetValue((cx, cy), out var list)) _cells[(cx, cy)] = list = [];
                        if (list.Count == 0 || list[^1] != e) list.Add(e);
                    }
            }
        }
    }

    public float Reach => _reach;

    private static int CellOf(float v) => (int)MathF.Floor(v / Cell);

    /// <summary>The edge nearest <paramref name="p"/> within <paramref name="within"/> (at most the
    /// index's reach), or -1. A tie goes to the edge drawn last, the one on top.</summary>
    public int At(Point p, float within)
    {
        within = MathF.Min(within, _reach);
        if (!_cells.TryGetValue((CellOf(p.X), CellOf(p.Y)), out var list)) return -1;
        int best = -1;
        float bestD = within;
        foreach (int e in list)
        {
            float d = Distance(_edges[e].Points, p);
            if (d <= bestD) { best = e; bestD = d; }
        }
        return best;
    }

    internal static float Distance(Point[] pts, Point p)
    {
        float best = float.PositiveInfinity;
        for (int k = 1; k < pts.Length; k++) best = MathF.Min(best, SegmentDistance(pts[k - 1], pts[k], p));
        return best;
    }

    private static float SegmentDistance(Point a, Point b, Point p)
    {
        float dx = b.X - a.X, dy = b.Y - a.Y, len2 = dx * dx + dy * dy;
        float t = len2 == 0 ? 0 : Math.Clamp(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / len2, 0, 1);
        float x = a.X + t * dx - p.X, y = a.Y + t * dy - p.Y;
        return MathF.Sqrt(x * x + y * y);
    }
}
