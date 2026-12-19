using System.Diagnostics;
using Microsoft.Msagl.Core.Geometry;
using Microsoft.Msagl.Core.Geometry.Curves;
using Microsoft.Msagl.Core.Layout;
using Microsoft.Msagl.Core.Routing;
using Microsoft.Msagl.Routing;
using Microsoft.Msagl.Layout.Layered;
using Microsoft.Msagl.Miscellaneous;

namespace ArchGraph;

/// <summary>
/// A first sketch of the placement DIAGRAMS.md §4 proposes, to compare with the engines: inside
/// each container (bottom-up), items with edges between them go in ranked rows (callers above
/// callees, longest path, a few barycentre sweeps, rows wrapped to a screen-ish width); items with
/// none are packed in rows below, by name. MSAGL's spline router draws the edges. Y grows down.
/// </summary>
static class OwnPlacement
{
    const double Gap = 16, LayerGap = 44, ShelfGap = 12, Top = 28, Side = 12, Bottom = 12;

    sealed class Item(string id, bool isCluster, string label, double w, double h)
    {
        public readonly string Id = id, Label = label;
        public readonly bool IsCluster = isCluster;
        public readonly double W = w, H = h;
        public double X, Y; // relative to the parent's content origin
    }

    public static MsaglLayout.Result Run(View view, bool layeredByMsagl = false)
    {
        var sw = Stopwatch.StartNew();
        var leavesIn = view.Leaves.Values.ToLookup(l => l.Cluster ?? "");
        var clustersIn = view.Clusters.Values.ToLookup(c => c.Parent ?? "");
        var placed = new Dictionary<string, Item>();

        // The item at `container`'s level that a leaf is drawn in: the leaf itself, or the child
        // container of `container` it sits in; null when it is not inside `container`.
        string? ItemAt(string leafId, string container)
        {
            string cur = leafId;
            string parent = view.Leaves[leafId].Cluster ?? "";
            while (parent != container)
            {
                if (parent == "") return null;
                cur = parent;
                parent = view.Clusters[parent].Parent ?? "";
            }
            return cur;
        }

        (double W, double H) Place(string container)
        {
            var items = new List<Item>();
            foreach (var c in clustersIn[container].OrderBy(c => c.Label, StringComparer.Ordinal))
            {
                var (cw, ch) = Place(c.Id);
                items.Add(new Item(c.Id, true, c.Label, Math.Max(cw + 2 * Side, Export.NodeWidth(c.Label) + 2 * Side), ch + Top + Bottom));
            }
            foreach (var l in leavesIn[container]) items.Add(new Item(l.Id, false, l.Label, Export.NodeWidth(l.Label), Export.NodeHeight));
            foreach (var i in items) placed[i.Id] = i;
            if (items.Count == 0) return (0, 0);

            var succ = items.ToDictionary(i => i.Id, _ => new HashSet<string>());
            var pred = items.ToDictionary(i => i.Id, _ => new HashSet<string>());
            foreach (var ((a, b), _) in view.Edges)
            {
                if (ItemAt(a, container) is not { } ia || ItemAt(b, container) is not { } ib || ia == ib) continue;
                succ[ia].Add(ib);
                pred[ib].Add(ia);
            }
            var byLabel = items.OrderBy(i => i.Label, StringComparer.Ordinal).ToList();
            var connected = byLabel.Where(i => succ[i.Id].Count + pred[i.Id].Count > 0).ToList();
            var isolated = byLabel.Where(i => succ[i.Id].Count + pred[i.Id].Count == 0).ToList();

            if (layeredByMsagl && connected.Count > 1) return MsaglBlock(connected, isolated, succ);

            // Break cycles: depth-first in name order, ignoring edges back to the stack.
            var state = new Dictionary<string, int>();
            var finish = new List<string>();
            var dag = connected.ToDictionary(i => i.Id, _ => new List<string>());
            void Visit(string v)
            {
                state[v] = 1;
                foreach (var w in succ[v].OrderBy(w => placed[w].Label, StringComparer.Ordinal))
                {
                    if (state.GetValueOrDefault(w) == 1) continue; // back edge
                    dag[v].Add(w);
                    if (state.GetValueOrDefault(w) == 0) Visit(w);
                }
                state[v] = 2;
                finish.Add(v);
            }
            foreach (var i in connected.Where(i => pred[i.Id].Count == 0)) if (state.GetValueOrDefault(i.Id) == 0) Visit(i.Id);
            foreach (var i in connected) if (state.GetValueOrDefault(i.Id) == 0) Visit(i.Id);

            // Longest path from the sources: callers above what they call.
            var rank = connected.ToDictionary(i => i.Id, _ => 0);
            for (int k = finish.Count - 1; k >= 0; k--)
                foreach (var w in dag[finish[k]]) rank[w] = Math.Max(rank[w], rank[finish[k]] + 1);
            var layers = connected.GroupBy(i => rank[i.Id]).OrderBy(g => g.Key).Select(g => g.ToList()).ToList();

            // Barycentre sweeps, down then up.
            var order = new Dictionary<string, double>();
            void Number(List<Item> layer) { for (int k = 0; k < layer.Count; k++) order[layer[k].Id] = k; }
            foreach (var l in layers) Number(l);
            for (int it = 0; it < 6; it++)
            {
                bool down = it % 2 == 0;
                for (int li = down ? 1 : layers.Count - 2; down ? li < layers.Count : li >= 0; li += down ? 1 : -1)
                {
                    var adj = down ? pred : succ;
                    var near = layers[down ? li - 1 : li + 1].Select(i => i.Id).ToHashSet();
                    layers[li] = layers[li].OrderBy(i =>
                    {
                        var ns = adj[i.Id].Where(near.Contains).ToList();
                        return ns.Count > 0 ? ns.Average(n => order[n]) : order[i.Id];
                    }).ToList();
                    Number(layers[li]);
                }
            }

            double area = items.Sum(i => (i.W + Gap) * (i.H + ShelfGap));
            double maxW = Math.Max(items.Max(i => i.W), Math.Sqrt(area * 1.6));
            var rows = new List<(List<Item> Row, double GapAfter)>();
            foreach (var layer in layers)
                foreach (var (row, last) in Wrap(layer, maxW)) rows.Add((row, last ? LayerGap : ShelfGap));
            if (rows.Count > 0 && isolated.Count > 0) rows[^1] = (rows[^1].Row, LayerGap);
            foreach (var (row, last) in Wrap(isolated, maxW)) rows.Add((row, ShelfGap));

            double width = rows.Max(r => r.Row.Sum(i => i.W) + Gap * (r.Row.Count - 1));
            double y = 0;
            foreach (var (row, gapAfter) in rows)
            {
                double rowW = row.Sum(i => i.W) + Gap * (row.Count - 1);
                double x = (width - rowW) / 2, h = row.Max(i => i.H);
                foreach (var i in row) { i.X = x; i.Y = y; x += i.W + Gap; }
                y += h + gapAfter;
            }
            return (width, y - rows[^1].GapAfter);
        }

        // The hybrid: MSAGL's layered layout for the items of one container that have edges between
        // them (child containers as fixed boxes), the rest packed in rows below, centred together.
        (double W, double H) MsaglBlock(List<Item> connected, List<Item> isolated, Dictionary<string, HashSet<string>> succ)
        {
            var g = new GeometryGraph();
            g.RootCluster.UserData = "(root)";
            var nodeOf = new Dictionary<string, Node>();
            foreach (var i in connected)
            {
                var n = new Node(CurveFactory.CreateRectangle(i.W, i.H, new Point()), i.Id);
                nodeOf[i.Id] = n;
                g.Nodes.Add(n);
                g.RootCluster.AddChild(n);
            }
            foreach (var i in connected)
                foreach (var t in succ[i.Id])
                    if (nodeOf.TryGetValue(t, out var tn)) g.Edges.Add(new Edge(nodeOf[i.Id], tn));
            var s = new SugiyamaLayoutSettings { NodeSeparation = Gap, LayerSeparation = LayerGap, AspectRatio = 1.6 };
            s.EdgeRoutingSettings.EdgeRoutingMode = EdgeRoutingMode.StraightLine; // routed once, at the end
            LayoutHelpers.CalculateLayout(g, s, null);
            var bb = g.BoundingBox;
            double blockW = bb.Width, blockH = bb.Height;

            double area = isolated.Sum(i => (i.W + Gap) * (i.H + ShelfGap));
            double maxW = Math.Max(blockW, Math.Max(isolated.Count > 0 ? isolated.Max(i => i.W) : 0, Math.Sqrt(area * 1.6)));
            var rows = Wrap(isolated, maxW).Select(r => r.Row).ToList();
            double width = Math.Max(blockW, rows.Count > 0 ? rows.Max(r => r.Sum(i => i.W) + Gap * (r.Count - 1)) : 0);
            foreach (var i in connected)
            {
                var b = nodeOf[i.Id].BoundingBox;
                i.X = (width - blockW) / 2 + b.Left - bb.Left;
                i.Y = bb.Top - b.Top;
            }
            double y = blockH + (rows.Count > 0 ? LayerGap : 0);
            foreach (var row in rows)
            {
                double rowW = row.Sum(i => i.W) + Gap * (row.Count - 1);
                double x = (width - rowW) / 2, h = row.Max(i => i.H);
                foreach (var i in row) { i.X = x; i.Y = y; x += i.W + Gap; }
                y += h + ShelfGap;
            }
            return (width, rows.Count > 0 ? y - ShelfGap : blockH);
        }

        static IEnumerable<(List<Item> Row, bool Last)> Wrap(List<Item> items, double maxW)
        {
            var row = new List<Item>();
            double w = 0;
            for (int k = 0; k < items.Count; k++)
            {
                if (row.Count > 0 && w + Gap + items[k].W > maxW) { yield return (row, false); row = []; w = 0; }
                w += (row.Count > 0 ? Gap : 0) + items[k].W;
                row.Add(items[k]);
            }
            if (row.Count > 0) yield return (row, true);
        }

        Place("");

        // Absolute boxes, then MSAGL's router for the edges.
        var g = new GeometryGraph();
        g.RootCluster.UserData = "(root)";
        var nodes = new Dictionary<string, Node>();
        var clusters = new Dictionary<string, Cluster>();
        void Build(string container, double ox, double oy, Cluster parent)
        {
            foreach (var c in clustersIn[container])
            {
                var it = placed[c.Id];
                double x = ox + it.X, y = oy + it.Y;
                var cl = new Cluster { UserData = c.Label, BoundaryCurve = CurveFactory.CreateRectangle(it.W, it.H, new Point(x + it.W / 2, y + it.H / 2)) };
                clusters[c.Id] = cl;
                parent.AddChild(cl);
                Build(c.Id, x + Side, y + Top, cl);
            }
            foreach (var l in leavesIn[container])
            {
                var it = placed[l.Id];
                var n = new Node(CurveFactory.CreateRectangle(it.W, it.H, new Point(ox + it.X + it.W / 2, oy + it.Y + it.H / 2)), l.Label);
                nodes[l.Id] = n;
                g.Nodes.Add(n);
                parent.AddChild(n);
            }
        }
        Build("", 0, 0, g.RootCluster);
        foreach (var ((a, b), count) in view.Edges)
        {
            var e = new Edge(nodes[a], nodes[b]) { UserData = count };
            e.EdgeGeometry.TargetArrowhead = new Arrowhead { Length = 6 };
            g.Edges.Add(e);
        }
        new SplineRouter(g, new EdgeRoutingSettings { EdgeRoutingMode = EdgeRoutingMode.Spline }).Run();
        g.UpdateBoundingBox();
        return new MsaglLayout.Result(g, sw.Elapsed.TotalMilliseconds, nodes, clusters);
    }
}
