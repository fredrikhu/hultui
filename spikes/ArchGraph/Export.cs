using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.Msagl.Core.Geometry;
using Microsoft.Msagl.Core.Layout;
using Microsoft.Msagl.Core.Routing;
using Microsoft.Msagl.Layout.Incremental;

namespace ArchGraph;

/// <summary>
/// The layout comparison (spikes/LayoutCompare): writes each view as an engine-neutral graph, and
/// the layouts this process can make itself (MSAGL's, and a sketch of our own placement) in the
/// shared layout format the comparison page draws. Sizes match MsaglLayout's.
/// </summary>
static class Export
{
    public const double CharWidth = 7.0, NodeHeight = 26, NodePad = 16;
    public static double NodeWidth(string label) => label.Length * CharWidth + NodePad;
    static readonly CultureInfo Ci = CultureInfo.InvariantCulture;

    public static List<(string Key, View View)> ComparisonViews(List<View> views)
    {
        var (a, b, c, d) = (views[0], views[1], views[2], views[3]);
        // The collapse Stability.Run makes: the nested container with the most leaves.
        var target = c.Leaves.Values.Where(l => l.Cluster is not null && c.Clusters[l.Cluster].Parent is not null)
            .GroupBy(l => l.Cluster!).OrderByDescending(g => g.Count()).First().Key;
        const RefKind structural = RefKind.Inherits | RefKind.Implements | RefKind.Field | RefKind.Creates;
        return
        [
            ("a", a),
            ("a5", a.Filter(a.Name + ", edges of 5+ references", (_, n) => n >= 5)),
            ("b", b),
            ("c", c),
            ("cs", c.Filter(c.Name + ", structural edges only (inherits, implements, fields, creates)", (k, _) => (k & structural) != 0)),
            ("cg", Stability.Collapse(c, target, "collapsed:" + target)),
            ("d", d),
        ];
    }

    public static void Run(List<View> views, string root)
    {
        var graphs = Path.Combine(root, "graphs");
        var layouts = Path.Combine(root, "layouts");
        Directory.CreateDirectory(graphs);
        Directory.CreateDirectory(layouts);
        foreach (var (key, view) in ComparisonViews(views))
        {
            File.WriteAllText(Path.Combine(graphs, key + ".json"), GraphJson(key, view));
            Console.WriteLine($"  {key}: {view}");
            if (key == "d") continue; // timing only: the JS engines time it; MSAGL's times are in run-jit.txt
            LayoutAll(layouts, key, view);
        }
    }

    /// <summary>The C# layouts for graphs/&lt;key&gt;.json files made elsewhere (reduce.mjs's fewer-edge graphs).</summary>
    public static void RunFromGraphs(string root, IEnumerable<string> keys)
    {
        foreach (var key in keys)
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "graphs", key + ".json")));
            var r = doc.RootElement;
            var view = new View(r.GetProperty("title").GetString()!);
            foreach (var c in r.GetProperty("clusters").EnumerateArray())
                view.Clusters[c.GetProperty("id").GetString()!] = new ClusterDef(c.GetProperty("id").GetString()!, c.GetProperty("label").GetString()!, c.GetProperty("parent").GetString());
            foreach (var n in r.GetProperty("nodes").EnumerateArray())
                view.Leaves[n.GetProperty("id").GetString()!] = new Leaf(n.GetProperty("id").GetString()!, n.GetProperty("label").GetString()!, n.GetProperty("parent").GetString());
            foreach (var e in r.GetProperty("edges").EnumerateArray())
            {
                var k = (e.GetProperty("from").GetString()!, e.GetProperty("to").GetString()!);
                view.Edges[k] = e.GetProperty("count").GetInt32();
                view.EdgeKinds[k] = Enum.Parse<RefKind>(e.GetProperty("kinds").GetString()!);
            }
            Console.WriteLine($"  {key}: {view}");
            LayoutAll(Path.Combine(root, "layouts"), key, view);
        }
    }

    static void LayoutAll(string layouts, string key, View view)
    {
        Layout(layouts, key, view, "msagl-sugiyama", "MSAGL layered, spline edges (the spike's settings)",
            () => MsaglLayout.Run(view, EdgeRoutingMode.Spline));
        Layout(layouts, key, view, "msagl-sugiyama-tuned", "MSAGL layered, aspect ratio 1.6, compact packing",
            () => MsaglLayout.Run(view, EdgeRoutingMode.Spline, tuned: true));
        Layout(layouts, key, view, "msagl-incremental", "MSAGL force-directed with clusters (FastIncremental), spline edges",
            () =>
            {
                var s = new FastIncrementalLayoutSettings { AvoidOverlaps = true, NodeSeparation = 16, ClusterMargin = 12, PackingAspectRatio = 1.6 };
                s.EdgeRoutingSettings.EdgeRoutingMode = EdgeRoutingMode.Spline;
                return MsaglLayout.RunWith(view, s, tuned: true);
            });
        Layout(layouts, key, view, "own-sketch", "Our planned placement (ranked rows, unconnected packed in a grid, containers bottom-up), MSAGL spline router",
            () => OwnPlacement.Run(view), flipY: false);
        Layout(layouts, key, view, "hybrid-msagl", "Containers packed bottom-up as own-sketch; inside each, MSAGL layered for the connected items; MSAGL spline router",
            () => OwnPlacement.Run(view, layeredByMsagl: true), flipY: false);
    }

    static void Layout(string dir, string key, View view, string engine, string note, Func<MsaglLayout.Result> run, bool flipY = true)
    {
        try
        {
            var cold = Stopwatch.StartNew();
            run();
            double coldMs = cold.Elapsed.TotalMilliseconds;
            var sw = Stopwatch.StartNew();
            var r = run();
            double ms = sw.Elapsed.TotalMilliseconds;
            File.WriteAllText(Path.Combine(dir, $"{engine}-{key}.json"), LayoutJson(engine, key, note, view, r, ms, coldMs, flipY));
            Console.WriteLine($"    {engine,-22} {ms,7:0} ms (cold {coldMs:0})");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"    {engine,-22} FAILED: {ex.GetType().Name}: {ex.Message.Split('\n')[0]}");
        }
    }

    static string GraphJson(string key, View view)
    {
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = false }))
        {
            w.WriteStartObject();
            w.WriteString("key", key);
            w.WriteString("title", view.Name);
            w.WriteStartArray("clusters");
            foreach (var c in view.Clusters.Values)
            {
                w.WriteStartObject();
                w.WriteString("id", c.Id); w.WriteString("label", c.Label);
                if (c.Parent is null) w.WriteNull("parent"); else w.WriteString("parent", c.Parent);
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteStartArray("nodes");
            foreach (var l in view.Leaves.Values)
            {
                w.WriteStartObject();
                w.WriteString("id", l.Id); w.WriteString("label", l.Label);
                w.WriteNumber("w", NodeWidth(l.Label)); w.WriteNumber("h", NodeHeight);
                if (l.Cluster is null) w.WriteNull("parent"); else w.WriteString("parent", l.Cluster);
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteStartArray("edges");
            foreach (var ((a, b), n) in view.Edges)
            {
                w.WriteStartObject();
                w.WriteString("from", a); w.WriteString("to", b); w.WriteNumber("count", n);
                w.WriteString("kinds", view.EdgeKinds.GetValueOrDefault((a, b)).ToString());
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(ms.ToArray());
    }

    /// <summary>The shared layout format: y down, boxes as [left, top, width, height], edges as SVG path data.</summary>
    static string LayoutJson(string engine, string key, string note, View view, MsaglLayout.Result r, double ms, double coldMs, bool flipY)
    {
        var box = r.Graph.BoundingBox;
        Func<double, string> X = x => (x - box.Left).ToString("0.#", Ci);
        Func<double, string> Y = flipY ? y => (box.Top - y).ToString("0.#", Ci) : y => (y - box.Bottom).ToString("0.#", Ci);
        double[] Box(Rectangle b) => flipY
            ? [b.Left - box.Left, box.Top - b.Top, b.Width, b.Height]
            : [b.Left - box.Left, b.Bottom - box.Bottom, b.Width, b.Height];

        var idOf = r.Nodes.ToDictionary(kv => kv.Value, kv => kv.Key);
        using var mem = new MemoryStream();
        using (var w = new Utf8JsonWriter(mem))
        {
            w.WriteStartObject();
            w.WriteString("engine", engine); w.WriteString("graph", key); w.WriteString("note", note);
            w.WriteNumber("ms", Math.Round(ms, 1)); w.WriteNumber("coldMs", Math.Round(coldMs, 1));
            w.WriteStartObject("nodes");
            foreach (var (id, n) in r.Nodes) { w.WriteStartArray(id); foreach (var v in Box(n.BoundingBox)) w.WriteNumberValue(Math.Round(v, 1)); w.WriteEndArray(); }
            w.WriteEndObject();
            w.WriteStartObject("clusters");
            foreach (var (id, c) in r.Clusters) { w.WriteStartArray(id); foreach (var v in Box(c.BoundingBox)) w.WriteNumberValue(Math.Round(v, 1)); w.WriteEndArray(); }
            w.WriteEndObject();
            w.WriteStartArray("edges");
            foreach (var e in r.Graph.Edges)
            {
                w.WriteStartObject();
                w.WriteString("from", idOf[e.Source]); w.WriteString("to", idOf[e.Target]);
                w.WriteNumber("count", e.UserData is int n ? n : 1);
                if (e.Curve is null) w.WriteNull("d");
                else
                {
                    var sb = new StringBuilder();
                    MsaglLayout.AppendCurve(sb, e.Curve, X, Y);
                    if (e.EdgeGeometry.TargetArrowhead is { } ah) sb.Append(Ci, $" L{X(ah.TipPosition.X)},{Y(ah.TipPosition.Y)}");
                    w.WriteString("d", sb.ToString());
                }
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(mem.ToArray());
    }
}
