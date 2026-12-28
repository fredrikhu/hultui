using HultUI.Core.Primitives;
using HultUI.Core.Rendering;
using HultUI.Diagrams.Layout;
using Microsoft.Msagl.Core.Geometry.Curves;
using Microsoft.Msagl.Core.Layout;
using Microsoft.Msagl.Core.Routing;
using Microsoft.Msagl.Routing;
using MsaglPoint = Microsoft.Msagl.Core.Geometry.Point;

namespace HultUI.Diagrams.Edges;

/// <summary>One edge's line, in the diagram's space: the path to draw, the points it is flattened to
/// for hit testing, and its arrowhead.</summary>
internal sealed class RoutedEdge
{
    public RoutedEdge(CanvasPath path, Point[] points, Point tip, Point tail)
    {
        Path = path;
        Points = points;
        Tip = tip;
        Tail = tail;
        Bounds = BoundsOf(points);
    }

    /// <summary>From the source's border to where the arrowhead starts.</summary>
    public CanvasPath Path { get; }

    /// <summary>The path flattened, then on to the tip.</summary>
    public Point[] Points { get; }

    /// <summary>Where the arrowhead touches the target.</summary>
    public Point Tip { get; }

    /// <summary>Where the arrowhead starts: the path's end.</summary>
    public Point Tail { get; }

    public Rect Bounds { get; }

    private static Rect BoundsOf(Point[] points)
    {
        if (points.Length == 0) return Rect.Zero;
        float l = points[0].X, t = points[0].Y, r = l, b = t;
        foreach (var p in points)
        {
            l = MathF.Min(l, p.X);
            t = MathF.Min(t, p.Y);
            r = MathF.Max(r, p.X);
            b = MathF.Max(b, p.Y);
        }
        return new Rect(l, t, r - l, b - t);
    }
}

/// <summary>
/// Lines for a placed view's edges: MSAGL's spline router around the nodes and container frames
/// (DIAGRAMS.md §4, step 4), or, until it has run, straight lines between the boxes' borders.
/// </summary>
/// <remarks>Spline routing only: on the spike's large view bundling routed nothing, and rectilinear
/// routing took over ten minutes.</remarks>
internal static class EdgeRouter
{
    /// <summary>How long an arrowhead is, in diagram units.</summary>
    public const float ArrowLength = 8;

    /// <summary>Straight lines, centre to centre, cut at each box's border. Instant: what is drawn
    /// while <see cref="Route"/> runs.</summary>
    public static RoutedEdge[] Straight(DiagramView view, DiagramLayout layout)
    {
        var edges = new RoutedEdge[view.Edges.Count];
        for (int i = 0; i < edges.Length; i++)
        {
            var e = view.Edges[i];
            var a = layout.Nodes[e.From];
            var b = layout.Nodes[e.To];
            var from = Border(a, Centre(b));
            var tip = Border(b, Centre(a));
            float dx = tip.X - from.X, dy = tip.Y - from.Y, len = MathF.Sqrt(dx * dx + dy * dy);
            var tail = len > ArrowLength ? new Point(tip.X - dx / len * ArrowLength, tip.Y - dy / len * ArrowLength) : from;
            var path = new CanvasPath().MoveTo(from).LineTo(tail);
            edges[i] = new RoutedEdge(path, [from, tail, tip], tip, tail);
        }
        return edges;
    }

    /// <summary>Routes every edge around the boxes. Off the UI thread: it reads only what it is
    /// given. Tens to a couple of hundred milliseconds on a screen's worth (14–176 ms in the spike).</summary>
    public static RoutedEdge[] Route(DiagramView view, DiagramLayout layout, CancellationToken cancel = default)
    {
        var g = new GeometryGraph();
        g.RootCluster.UserData = "(root)";
        var clusters = new Dictionary<string, Cluster>(StringComparer.Ordinal);
        Cluster ClusterOf(string? id)
        {
            if (id is null) return g.RootCluster;
            if (clusters.TryGetValue(id, out var c)) return c;
            var def = view.Container(id)!;
            var r = layout.Containers[id];
            c = new Cluster { UserData = id, BoundaryCurve = Rectangle(r) };
            clusters[id] = c;
            ClusterOf(def.Parent).AddChild(c);
            return c;
        }
        foreach (var c in view.Containers) ClusterOf(c.Id);

        var nodes = new Dictionary<string, Node>(StringComparer.Ordinal);
        foreach (var n in view.Nodes)
        {
            var node = new Node(Rectangle(layout.Nodes[n.Id]), n.Id);
            nodes[n.Id] = node;
            g.Nodes.Add(node);
            ClusterOf(n.Container).AddChild(node);
        }
        // Each title is an obstacle too, so a line into a frame goes around its name, not through it.
        foreach (var c in view.Containers)
        {
            if (!layout.Titles.TryGetValue(c.Id, out var t) || t.Width <= 0 || t.Height <= 0) continue;
            var title = new Node(Rectangle(t), "(title) " + c.Id);
            g.Nodes.Add(title);
            clusters[c.Id].AddChild(title);
        }
        var msaglEdges = new Edge[view.Edges.Count];
        for (int i = 0; i < msaglEdges.Length; i++)
        {
            var e = new Edge(nodes[view.Edges[i].From], nodes[view.Edges[i].To]);
            e.EdgeGeometry.TargetArrowhead = new Arrowhead { Length = ArrowLength };
            msaglEdges[i] = e;
            g.Edges.Add(e);
        }
        cancel.ThrowIfCancellationRequested();
        var settings = new EdgeRoutingSettings { EdgeRoutingMode = EdgeRoutingMode.Spline };
        var router = new SplineRouter(g, settings);
        // A routing a newer view replaced stops inside MSAGL: run on, it competes with the next
        // placement for the processor and pauses it with its garbage collections.
        var stop = new Microsoft.Msagl.Core.CancelToken();
        using (cancel.Register(() => stop.Canceled = true)) router.Run(stop);
        cancel.ThrowIfCancellationRequested();

        var straight = Straight(view, layout);
        var edges = new RoutedEdge[msaglEdges.Length];
        for (int i = 0; i < edges.Length; i++)
            edges[i] = msaglEdges[i].Curve is { } curve ? FromCurve(curve, msaglEdges[i].EdgeGeometry) : straight[i];
        return edges;
    }

    private static RoutedEdge FromCurve(ICurve curve, EdgeGeometry geometry)
    {
        var path = new CanvasPath();
        var points = new List<Point>();
        IEnumerable<ICurve> segments = curve is Curve c ? c.Segments : [curve];
        bool first = true;
        foreach (var s in segments)
        {
            if (first)
            {
                path.MoveTo(P(s.Start));
                points.Add(P(s.Start));
                first = false;
            }
            switch (s)
            {
                case LineSegment line:
                    path.LineTo(P(line.End));
                    points.Add(P(line.End));
                    break;
                case CubicBezierSegment bz:
                    path.CubicTo(P(bz.B(1)), P(bz.B(2)), P(bz.B(3)));
                    for (int k = 1; k <= 8; k++) points.Add(P(bz[bz.ParStart + (bz.ParEnd - bz.ParStart) * k / 8]));
                    break;
                default:
                    // Arcs where a route turns a corner: a few points do.
                    for (int k = 1; k <= 8; k++)
                    {
                        var p = P(s[s.ParStart + (s.ParEnd - s.ParStart) * k / 8]);
                        path.LineTo(p);
                        points.Add(p);
                    }
                    break;
            }
        }
        var tail = P(curve.End);
        var tip = geometry.TargetArrowhead is { } head ? P(head.TipPosition) : tail;
        if (tip != tail) points.Add(tip);
        return new RoutedEdge(path, [.. points], tip, tail);
    }

    private static Point P(MsaglPoint p) => new((float)p.X, (float)p.Y);

    private static ICurve Rectangle(Rect r) =>
        CurveFactory.CreateRectangle(r.Width, r.Height, new MsaglPoint(r.X + r.Width / 2, r.Y + r.Height / 2));

    private static Point Centre(Rect r) => new(r.X + r.Width / 2, r.Y + r.Height / 2);

    /// <summary>Where the line from <paramref name="r"/>'s centre towards <paramref name="toward"/>
    /// leaves the box.</summary>
    internal static Point Border(Rect r, Point toward)
    {
        var c = Centre(r);
        float dx = toward.X - c.X, dy = toward.Y - c.Y;
        if (dx == 0 && dy == 0) return c;
        float hw = r.Width / 2, hh = r.Height / 2;
        float t = MathF.Min(dx != 0 ? hw / MathF.Abs(dx) : float.PositiveInfinity, dy != 0 ? hh / MathF.Abs(dy) : float.PositiveInfinity);
        return new Point(c.X + dx * t, c.Y + dy * t);
    }
}
