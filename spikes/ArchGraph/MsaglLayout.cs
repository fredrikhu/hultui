using System.Diagnostics;
using System.Globalization;
using System.Text;
using Microsoft.Msagl.Core.Geometry;
using Microsoft.Msagl.Core.Geometry.Curves;
using Microsoft.Msagl.Core.Layout;
using Microsoft.Msagl.Core.Routing;
using Microsoft.Msagl.Layout.Layered;
using Microsoft.Msagl.Miscellaneous;

namespace ArchGraph;

/// <summary>Lays a view out with MSAGL (layered, nested clusters, spline edges) and draws it as SVG.</summary>
static class MsaglLayout
{
    const double CharWidth = 7.0, NodeHeight = 26, NodePad = 16, ClusterTop = 24, ClusterSide = 10;

    public sealed record Result(GeometryGraph Graph, double Ms, Dictionary<string, Node> Nodes, Dictionary<string, Cluster> Clusters);

    public static Result Run(View view, EdgeRoutingMode routing, bool tuned = false)
    {
        var settings = new SugiyamaLayoutSettings { NodeSeparation = 16, LayerSeparation = 40, ClusterMargin = 12 };
        settings.EdgeRoutingSettings.EdgeRoutingMode = routing;
        if (tuned)
        {
            // Aim for a screen-shaped result, and pack the many unconnected types (enums,
            // records) into a block instead of one long layer.
            settings.AspectRatio = 1.6;
            settings.PackingAspectRatio = 1.6;
            settings.PackingMethod = PackingMethod.Compact;
        }
        return RunWith(view, settings, tuned);
    }

    /// <summary>Any MSAGL layout algorithm on the same graph (the layout comparison).</summary>
    public static Result RunWith(View view, LayoutAlgorithmSettings settings, bool tuned)
    {
        var g = new GeometryGraph();
        // LayoutHelpers looks each cluster's settings up by UserData, the root cluster's too:
        // null throws (an MSAGL trap; see README).
        g.RootCluster.UserData = "(root)";
        var nodes = new Dictionary<string, Node>();
        var clusters = new Dictionary<string, Cluster>();

        Cluster ClusterFor(string id)
        {
            if (clusters.TryGetValue(id, out var c)) return c;
            var def = view.Clusters[id];
            c = new Cluster
            {
                UserData = def.Label,
                RectangularBoundary = new RectangularClusterBoundary
                {
                    LeftMargin = ClusterSide, RightMargin = ClusterSide, TopMargin = ClusterTop, BottomMargin = ClusterSide,
                    // Tuned: a container is at least as wide as its title.
                    MinWidth = tuned ? def.Label.Length * CharWidth + 2 * ClusterSide + 8 : 0,
                },
                BoundaryCurve = CurveFactory.CreateRectangle(40, 40, new Point()),
            };
            clusters[id] = c;
            (def.Parent is null ? g.RootCluster : ClusterFor(def.Parent)).AddChild(c);
            return c;
        }

        foreach (var leaf in view.Leaves.Values)
        {
            var n = new Node(CurveFactory.CreateRectangle(leaf.Label.Length * CharWidth + NodePad, NodeHeight, new Point()), leaf.Label);
            nodes[leaf.Id] = n;
            g.Nodes.Add(n);
            (leaf.Cluster is null ? g.RootCluster : ClusterFor(leaf.Cluster)).AddChild(n);
        }
        foreach (var ((a, b), count) in view.Edges)
        {
            var e = new Edge(nodes[a], nodes[b]) { UserData = count };
            e.EdgeGeometry.TargetArrowhead = new Arrowhead { Length = 6 };
            g.Edges.Add(e);
        }

        var sw = Stopwatch.StartNew();
        LayoutHelpers.CalculateLayout(g, settings, null);
        return new Result(g, sw.Elapsed.TotalMilliseconds, nodes, clusters);
    }

    public static string Svg(Result r, string title)
    {
        var box = r.Graph.BoundingBox;
        double left = box.Left - 20, top = box.Top + 20, width = box.Width + 40, height = box.Height + 60;
        var ci = CultureInfo.InvariantCulture;
        string X(double x) => (x - left).ToString("0.#", ci);
        string Y(double y) => (top - y + 30).ToString("0.#", ci);

        var sb = new StringBuilder();
        sb.Append(ci, $"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"{width:0}\" height=\"{height:0}\" font-family=\"Segoe UI, sans-serif\" font-size=\"12\">\n");
        sb.Append(ci, $"<rect width=\"100%\" height=\"100%\" fill=\"#ffffff\"/><text x=\"10\" y=\"20\" font-size=\"14\" font-weight=\"bold\">{Esc(title)}</text>\n");

        // Clusters outermost first, so inner ones paint over them.
        foreach (var c in r.Graph.RootCluster.AllClustersDepthFirst().Reverse())
        {
            if (c == r.Graph.RootCluster) continue;
            var b = c.BoundingBox;
            sb.Append(ci, $"<rect x=\"{X(b.Left)}\" y=\"{Y(b.Top)}\" width=\"{b.Width:0.#}\" height=\"{b.Height:0.#}\" rx=\"6\" fill=\"#4f46e5\" fill-opacity=\"0.06\" stroke=\"#4f46e5\" stroke-opacity=\"0.5\"/>");
            sb.Append(ci, $"<text x=\"{X(b.Left + 8)}\" y=\"{Y(b.Top - 16)}\" fill=\"#3730a3\" font-weight=\"600\">{Esc(c.UserData as string ?? "")}</text>\n");
        }
        foreach (var e in r.Graph.Edges)
        {
            if (e.Curve is null) continue;
            int count = e.UserData is int n ? n : 1;
            double w = Math.Min(4, 0.6 + Math.Log10(count + 1));
            sb.Append("<path d=\"");
            AppendCurve(sb, e.Curve, X, Y);
            if (e.EdgeGeometry.TargetArrowhead is { } ah)
                sb.Append(ci, $" L{X(ah.TipPosition.X)},{Y(ah.TipPosition.Y)}");
            sb.Append(ci, $"\" fill=\"none\" stroke=\"#64748b\" stroke-opacity=\"0.55\" stroke-width=\"{w:0.##}\"/>\n");
        }
        foreach (var node in r.Graph.Nodes)
        {
            var b = node.BoundingBox;
            sb.Append(ci, $"<rect x=\"{X(b.Left)}\" y=\"{Y(b.Top)}\" width=\"{b.Width:0.#}\" height=\"{b.Height:0.#}\" rx=\"4\" fill=\"#ffffff\" stroke=\"#334155\"/>");
            sb.Append(ci, $"<text x=\"{X(b.Left + 8)}\" y=\"{Y(b.Bottom + 9)}\">{Esc(node.UserData as string ?? "")}</text>\n");
        }
        sb.Append("</svg>\n");
        return sb.ToString();
    }

    internal static void AppendCurve(StringBuilder sb, ICurve curve, Func<double, string> x, Func<double, string> y)
    {
        IEnumerable<ICurve> segments = curve is Curve c ? c.Segments : [curve];
        bool first = true;
        foreach (var s in segments)
        {
            if (first) { sb.Append($"M{x(s.Start.X)},{y(s.Start.Y)}"); first = false; }
            switch (s)
            {
                case LineSegment ls: sb.Append($" L{x(ls.End.X)},{y(ls.End.Y)}"); break;
                case CubicBezierSegment bz:
                    sb.Append($" C{x(bz.B(1).X)},{y(bz.B(1).Y)} {x(bz.B(2).X)},{y(bz.B(2).Y)} {x(bz.B(3).X)},{y(bz.B(3).Y)}");
                    break;
                default:
                    for (int i = 1; i <= 12; i++)
                    {
                        var p = s[s.ParStart + (s.ParEnd - s.ParStart) * i / 12];
                        sb.Append($" L{x(p.X)},{y(p.Y)}");
                    }
                    break;
            }
        }
    }

    static string Esc(string s) => s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");
}
