using System.Diagnostics;
using ArchGraph;
using Microsoft.Msagl.Core.Routing;

// ArchGraph <folder of built assemblies> [svg output folder]
// Reads HultUI*.dll and Junction.dll from the folder (the solution's own assemblies; everything
// else is "external"), prints the type graph's numbers, then lays out four Lattice-like views.
if (args.Length < 1) { Console.Error.WriteLine("usage: ArchGraph <bin folder> [svg folder] | --check-il"); return 2; }
if (args[0] == "--check-il") return IlTableCheck.Run();
// --layout-graphs <LayoutCompare dir> <key>...: the C# layouts of graph files made elsewhere.
if (args[0] == "--layout-graphs") { Export.RunFromGraphs(args[1], args.Skip(2)); return 0; }
bool onlyStability = args.Contains("--stability");
// --export <dir>: the layout comparison's graphs and MSAGL/own layouts (spikes/LayoutCompare).
int exportAt = Array.IndexOf(args, "--export");
string? exportDir = exportAt >= 0 && exportAt + 1 < args.Length ? args[exportAt + 1] : null;
if (exportAt >= 0) args = args.Where((_, k) => k != exportAt && k != exportAt + 1).ToArray();
args = args.Where(a => a != "--stability").ToArray();
var dir = args[0];
var outDir = args.Length > 1 ? args[1] : null;
var dlls = Directory.GetFiles(dir, "*.dll")
    .Where(p => Path.GetFileName(p) is var f && (f.StartsWith("HultUI", StringComparison.Ordinal) || f == "Junction.dll"))
    .Order().ToArray();

// ---- Q1: the type graph ----
var sw = Stopwatch.StartNew();
var cold = TypeGraph.Read(dlls);
double coldMs = sw.Elapsed.TotalMilliseconds;
sw.Restart();
var graph = TypeGraph.Read(dlls);
double warmMs = sw.Elapsed.TotalMilliseconds;

Console.WriteLine($"Q1. {dlls.Length} assemblies, {new FileInfoSum(dlls)} on disk");
Console.WriteLine($"    read: cold {coldMs:0} ms, warm {warmMs:0} ms; {graph.MethodBodies:N0} method bodies, {graph.IlBytes:N0} IL bytes; " +
                  $"{graph.SkippedCompilerGenerated} compiler-generated top-level types skipped");
foreach (var asm in graph.Assemblies.Order())
{
    var types = graph.Types.Values.Where(t => t.Assembly == asm).ToList();
    Console.WriteLine($"    {asm,-40} {types.Count,5} types ({types.Count(t => t.IsPublic),4} public), " +
                      $"{types.Select(t => t.Namespace).Distinct().Count(),3} namespaces, read {graph.ReadMs[asm],6:0.0} ms");
}
int inside = graph.Edges.Count(e => !graph.IsExternal(e.Key.To));
Console.WriteLine($"    unreadable body tokens: {graph.BadTokens}");
Console.WriteLine($"    {graph.Types.Count:N0} types, {graph.Edges.Count:N0} type-to-type edges: {inside:N0} inside the set, {graph.Edges.Count - inside:N0} to external types");
foreach (var kind in Enum.GetValues<RefKind>().Where(k => k != RefKind.None))
    Console.WriteLine($"      {kind,-10} on {graph.Edges.Count(e => (e.Value.Kinds & kind) != 0 && !graph.IsExternal(e.Key.To)),6:N0} inside edges");
Console.WriteLine("    external assemblies referenced: " + string.Join(", ",
    graph.Edges.Keys.Where(k => graph.IsExternal(k.To)).Select(k => TypeGraph.AssemblyOf(k.To)).Distinct().Order()));

Console.WriteLine("    spot checks (inside edges, kinds, references):");
foreach (var (from, to) in new[]
{
    ("Junction|Junction.JunctionApp", "HultUI|HultUI.Application"),
    ("HultUI|HultUI.Application", "HultUI.Platform.SDL3|HultUI.Platform.SDL3.SdlWindowingPlatform"),
    ("HultUI.Core|HultUI.Core.Elements.TextInputElement", "HultUI.Core|HultUI.Core.Elements.Element"),
    ("HultUI.Core|HultUI.Core.Builders.TableView`1", "HultUI.Core|HultUI.Core.Elements.VirtualListElement`1"),
})
{
    Console.WriteLine(graph.Edges.TryGetValue((from, to), out var e)
        ? $"      {from} → {to}: {e.Kinds} ×{e.Count}"
        : $"      {from} → {to}: not found (from known: {graph.Types.ContainsKey(from)}, to known: {graph.Types.ContainsKey(to)})");
}
Console.WriteLine("    heaviest inside edges between assemblies:");
foreach (var g in graph.Edges.Where(e => !graph.IsExternal(e.Key.To) && TypeGraph.AssemblyOf(e.Key.From) != TypeGraph.AssemblyOf(e.Key.To))
             .GroupBy(e => (TypeGraph.AssemblyOf(e.Key.From), TypeGraph.AssemblyOf(e.Key.To)))
             .OrderByDescending(g => g.Sum(e => e.Value.Count)).Take(8))
    Console.WriteLine($"      {g.Key.Item1} → {g.Key.Item2}: {g.Count()} type pairs, {g.Sum(e => e.Value.Count)} references");

// ---- Q2/Q3: views and layout ----
var core = "HultUI.Core";
var views = new List<View>
{
    // A: the whole solution at namespace level, assemblies as containers.
    View.Build("A. namespaces in assembly containers", graph, t =>
        ("ns:" + t.Assembly + "/" + t.Namespace, ShortNs(t.Assembly, t.Namespace), [("asm:" + t.Assembly, t.Assembly)])),
    // B: one drill-down level: inside HultUI.Core.Layout, its types; HultUI.Core's other
    // namespaces and every other assembly collapsed to one node each.
    View.Build("B. drilled into HultUI.Core.Layout", graph, t =>
        t.Assembly == core && t.Namespace == "HultUI.Core.Layout" ? (t.Key, t.Name, [("asm:" + core, core), ("ns:Layout", "Layout")])
        : t.Assembly == core ? ("ns:" + t.Namespace, ShortNs(core, t.Namespace), [("asm:" + core, core)])
        : ("asm:" + t.Assembly, t.Assembly, Array.Empty<(string, string)>())),
    // C: Junction's types in nested namespace containers, every HultUI assembly collapsed.
    View.Build("C. Junction expanded to types, HultUI collapsed", graph, t =>
        t.Assembly == "Junction" ? (t.Key, t.Name, View.NamespacePath("Junction", t.Namespace))
        : ("asm:" + t.Assembly, t.Assembly, Array.Empty<(string, string)>())),
    // D: stress: all of HultUI.Core's types in nested namespace containers.
    View.Build("D. stress: every HultUI.Core type", graph, t =>
        t.Assembly == core ? (t.Key, t.Name, View.NamespacePath(core, t.Namespace)) : null),
};

Console.WriteLine();
if (exportDir is not null)
{
    Console.WriteLine($"Layout comparison: graphs and the layouts made here, into {exportDir}");
    Export.Run(views, exportDir);
    return 0;
}
if (outDir is not null) Directory.CreateDirectory(outDir);
if (onlyStability)
{
    Console.WriteLine("Q5. Collapsing a container: full re-layout vs. places kept and edges routed again");
    Stability.Run(views[2], outDir);
    Stability.Run(views[0], null);
    return 0;
}
Console.WriteLine("Q2/Q3. MSAGL layered layout, nested clusters, spline routing (cold = first layout in the process):");
int i = 0;
foreach (var view in views)
{
    Console.WriteLine("    " + view);
    foreach (var (routing, tuned) in new[]
             {
                 (EdgeRoutingMode.Spline, false), (EdgeRoutingMode.Spline, true),
                 (EdgeRoutingMode.SplineBundling, false), (EdgeRoutingMode.Rectilinear, false),
             })
    {
        // Rectilinear on view D (532 leaves, 2,507 edges) ran over 10 minutes and was stopped.
        if (view.Edges.Count > 1000 && routing == EdgeRoutingMode.Rectilinear) { Console.WriteLine("      Rectilinear     skipped (ran > 10 min on this view)"); continue; }
        var label = routing + (tuned ? "+tuned" : "");
        try
        {
            var first = MsaglLayout.Run(view, routing, tuned);
            var second = MsaglLayout.Run(view, routing, tuned);
            var box = second.Graph.BoundingBox;
            int routed = second.Graph.Edges.Count(e => e.Curve is not null);
            Console.WriteLine($"      {label,-15} {first.Ms,8:0} ms, again {second.Ms,8:0} ms; {box.Width:0}×{box.Height:0} px; {routed}/{second.Graph.Edges.Count} edges routed");
            if (outDir is not null)
                File.WriteAllText(Path.Combine(outDir, $"{(char)('a' + i)}-{label}.svg".ToLowerInvariant()), MsaglLayout.Svg(second, $"{view.Name} ({label})"));
        }
        catch (Exception ex)
        {
            Console.WriteLine($"      {routing,-15} FAILED: {ex.GetType().Name}: {ex.Message.Split('\n')[0]}");
            if (Environment.GetEnvironmentVariable("ARCHGRAPH_TRACE") == "1") Console.WriteLine(ex.StackTrace);
        }
    }
    i++;
}
return 0;

static string ShortNs(string asm, string ns) =>
    ns == asm ? "(" + asm.Split('.')[^1] + ")" : ns.StartsWith(asm + ".", StringComparison.Ordinal) ? ns[(asm.Length + 1)..] : ns.Length == 0 ? "(global)" : ns;

readonly record struct FileInfoSum(string[] Paths)
{
    public override string ToString() => $"{Paths.Sum(p => new FileInfo(p).Length) / 1024.0 / 1024.0:0.0} MB";
}
