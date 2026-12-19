using System.Diagnostics;
using Microsoft.Msagl.Core.Geometry;
using Microsoft.Msagl.Core.Geometry.Curves;
using Microsoft.Msagl.Core.Layout;
using Microsoft.Msagl.Core.Routing;
using Microsoft.Msagl.Routing;

namespace ArchGraph;

/// <summary>
/// Question 5: what collapsing one container does to the picture. A full re-layout moves the
/// nodes that stayed (how far?); keeping their places and routing only the edges again is the
/// alternative an animation wants (how long does routing take alone?).
/// </summary>
static class Stability
{
    public static void Run(View view, string? outDir)
    {
        // Collapse the nested container (one with a parent, if any) with the most leaves in it.
        var candidates = view.Leaves.Values.Where(l => l.Cluster is not null).GroupBy(l => l.Cluster!).ToList();
        var nested = candidates.Where(g => view.Clusters[g.Key].Parent is not null).ToList();
        var target = (nested.Count > 0 ? nested : candidates).OrderByDescending(g => g.Count()).First().Key;
        var targetDef = view.Clusters[target];
        var collapsedId = "collapsed:" + target;
        var collapsed = Collapse(view, target, collapsedId);
        Console.WriteLine($"    collapse \"{targetDef.Label}\" ({view.Leaves.Values.Count(l => l.Cluster == target)} leaves) in view {view.Name[..1]}: " +
                          $"{collapsed.Leaves.Count} leaves, {collapsed.Edges.Count} edges after");

        var before = MsaglLayout.Run(view, EdgeRoutingMode.Spline);

        // (a) full re-layout
        var full = MsaglLayout.Run(collapsed, EdgeRoutingMode.Spline);
        var moved = new List<double>();
        foreach (var (id, n) in before.Nodes)
            if (full.Nodes.TryGetValue(id, out var m)) moved.Add((n.Center - m.Center).Length);
        moved.Sort();
        double diag = Math.Sqrt(before.Graph.BoundingBox.Width * before.Graph.BoundingBox.Width + before.Graph.BoundingBox.Height * before.Graph.BoundingBox.Height);
        int far = moved.Count(d => d > 100);
        Console.WriteLine($"      (a) full re-layout {full.Ms:0} ms: the {moved.Count} nodes that stayed moved median {moved[moved.Count / 2]:0} px, " +
                          $"90th {moved[moved.Count * 9 / 10]:0} px, max {moved[^1]:0} px ({far} moved > 100 px; diagram diagonal {diag:0} px)");

        // (b) keep every place, put the collapsed node where the container was, route edges only
        var sw = Stopwatch.StartNew();
        var g = new GeometryGraph();
        g.RootCluster.UserData = "(root)";
        var nodes = new Dictionary<string, Node>();
        var clusters = new Dictionary<string, Cluster>();
        foreach (var leaf in collapsed.Leaves.Values)
        {
            var box = leaf.Id == collapsedId
                ? new Rectangle(before.Clusters[target].BoundingBox.Center) { Width = leaf.Label.Length * 7.0 + 16, Height = 26 }
                : before.Nodes[leaf.Id].BoundingBox;
            var n = new Node(CurveFactory.CreateRectangle(box.Width, box.Height, box.Center), leaf.Label);
            nodes[leaf.Id] = n;
            g.Nodes.Add(n);
            (leaf.Cluster is null ? g.RootCluster : ClusterFor(leaf.Cluster)).AddChild(n);
        }
        Cluster ClusterFor(string id)
        {
            if (clusters.TryGetValue(id, out var c)) return c;
            var def = collapsed.Clusters[id];
            var old = before.Clusters[id].BoundingBox;
            c = new Cluster { UserData = def.Label, BoundaryCurve = CurveFactory.CreateRectangle(old.Width, old.Height, old.Center) };
            clusters[id] = c;
            (def.Parent is null ? g.RootCluster : ClusterFor(def.Parent)).AddChild(c);
            return c;
        }
        foreach (var ((a, b), count) in collapsed.Edges)
        {
            var e = new Edge(nodes[a], nodes[b]) { UserData = count };
            e.EdgeGeometry.TargetArrowhead = new Arrowhead { Length = 6 };
            g.Edges.Add(e);
        }
        double buildMs = sw.Elapsed.TotalMilliseconds;
        sw.Restart();
        string outcome;
        try
        {
            new SplineRouter(g, new EdgeRoutingSettings { EdgeRoutingMode = EdgeRoutingMode.Spline }).Run();
            outcome = $"{g.Edges.Count(e => e.Curve is not null)}/{g.Edges.Count} edges routed";
        }
        catch (Exception ex) { outcome = "FAILED: " + ex.GetType().Name + ": " + ex.Message.Split('\n')[0]; }
        double routeMs = sw.Elapsed.TotalMilliseconds;
        g.UpdateBoundingBox();
        Console.WriteLine($"      (b) keep places, route edges only: {routeMs:0} ms routing (+{buildMs:0} ms building); {outcome}; nothing else moves");

        if (outDir is not null)
        {
            File.WriteAllText(Path.Combine(outDir, "e-before.svg"), MsaglLayout.Svg(before, $"{view.Name}: before collapsing {targetDef.Label}"));
            File.WriteAllText(Path.Combine(outDir, "e-full-relayout.svg"), MsaglLayout.Svg(full, $"after collapsing {targetDef.Label}: full re-layout"));
            File.WriteAllText(Path.Combine(outDir, "e-route-only.svg"),
                MsaglLayout.Svg(new MsaglLayout.Result(g, routeMs, nodes, clusters), $"after collapsing {targetDef.Label}: places kept, edges routed again"));
        }
    }

    internal static View Collapse(View view, string cluster, string collapsedId)
    {
        bool Inside(string? c)
        {
            for (; c is not null; c = view.Clusters[c].Parent) if (c == cluster) return true;
            return false;
        }
        var v = new View(view.Name + " (collapsed)");
        foreach (var (id, def) in view.Clusters) if (!Inside(id)) v.Clusters[id] = def;
        var map = new Dictionary<string, string>();
        foreach (var leaf in view.Leaves.Values)
        {
            if (Inside(leaf.Cluster))
            {
                map[leaf.Id] = collapsedId;
                v.Leaves.TryAdd(collapsedId, new Leaf(collapsedId, view.Clusters[cluster].Label + " (collapsed)", view.Clusters[cluster].Parent));
            }
            else { map[leaf.Id] = leaf.Id; v.Leaves[leaf.Id] = leaf; }
        }
        foreach (var ((a, b), n) in view.Edges)
        {
            var (x, y) = (map[a], map[b]);
            if (x == y) continue;
            v.Edges.TryGetValue((x, y), out var m);
            v.Edges[(x, y)] = m + n;
            v.EdgeKinds.TryGetValue((x, y), out var k);
            v.EdgeKinds[(x, y)] = k | view.EdgeKinds.GetValueOrDefault((a, b));
        }
        return v;
    }
}
