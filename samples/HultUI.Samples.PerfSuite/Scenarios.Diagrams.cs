using System.Diagnostics;
using HultUI.Core.Builders;
using HultUI.Core.Primitives;
using HultUI.Diagrams;

namespace PerfSuite;

static partial class Scenarios
{
    // HultUI.Diagrams at the size Lattice meets on a large assembly (DIAGRAMS.md §10): 300 types
    // in 12 namespaces with 1,000 references between them, placed and routed before timing.
    private static IEnumerable<Scenario> DiagramScenarios()
    {
        yield return new Scenario("diagrams/300 nodes pan+zoom",
            "Zoom in at the middle, pan, zoom out and pan back over 300 nodes and 1,000 routed edges (no tween)",
            ctx =>
            {
                var view = Graph(ctx.Rng, nodes: 300, containers: 12, edges: 1_000);
                DiagramSurfaceElement? surface = null;
                var page = new ChartPage(() =>
                {
                    var built = Diagram.Surface(view).ReducedMotion().FlexGrow(1);
                    surface ??= built;
                    return built;
                });
                ctx.Mount(Flex.Column().Children(page.Mount()));
                PumpUntilRouted(ctx, () => surface);
                return new Op
                {
                    Run = step =>
                    {
                        var camera = surface!.Camera;
                        var middle = new Point(camera.Viewport.Width / 2, camera.Viewport.Height / 2);
                        switch (step % 4)
                        {
                            case 0: camera.ZoomAt(middle, 1.6f, animate: false); break;
                            case 1: camera.PanBy(60, 35); break;
                            case 2: camera.ZoomAt(middle, 1 / 1.6f, animate: false); break;
                            default: camera.PanBy(-60, -35); break;
                        }
                    },
                    Check = _ => surface is { Placed: not null, EdgesRouted: true } && surface.Placed.Nodes.Count == 300
                        ? null : $"placed {surface?.Placed?.Nodes.Count} nodes, routed: {surface?.EdgesRouted}",
                };
            });

        yield return new Scenario("diagrams/300 nodes place",
            "One of 300 nodes' labels grows and shrinks: measure the nodes, move what is after it in its row (in place since plan 23 step 7; a whole placement before), start the routing",
            ctx =>
            {
                var view = Graph(ctx.Rng, nodes: 300, containers: 12, edges: 1_000);
                DiagramSurfaceElement? surface = null;
                bool longer = false;
                var page = new ChartPage(() =>
                {
                    var built = Diagram.Surface(view)
                        .Node(n => Text.New(n.Id == "t7" && longer ? n.Label + " with a much longer name" : n.Label).Padding(6f))
                        .ReducedMotion()
                        .FlexGrow(1);
                    surface ??= built;
                    return built;
                });
                ctx.Mount(Flex.Column().Children(page.Mount()));
                float shortWidth = surface!.Placed!.Nodes["t7"].Width;
                return new Op
                {
                    Run = step => { longer = step % 2 == 0; page.Refresh(); },
                    Check = step => surface.Placed!.Nodes["t7"].Width > shortWidth + 50 == (step % 2 == 0)
                        ? null : $"t7 is {surface.Placed.Nodes["t7"].Width} wide after step {step}",
                };
            });

        yield return new Scenario("diagrams/300 nodes place afresh",
            "One of 300 nodes moves to another namespace and back: measure the nodes, place them all in 12 namespaces (MSAGL, on the UI thread), start the routing",
            ctx =>
            {
                var home = Graph(ctx.Rng, nodes: 300, containers: 12, edges: 1_000);
                var moved = new DiagramView(home.Nodes.Select(n => n.Id == "t7" ? n with { Container = "ns8" } : n), home.Containers, home.Edges);
                var view = home;
                DiagramSurfaceElement? surface = null;
                var page = new ChartPage(() =>
                {
                    var built = Diagram.Surface(view).ReducedMotion().FlexGrow(1);
                    surface ??= built;
                    return built;
                });
                ctx.Mount(Flex.Column().Children(page.Mount()));
                return new Op
                {
                    Run = step => { view = step % 2 == 0 ? moved : home; page.Refresh(); },
                    Check = step =>
                    {
                        var t7 = surface!.Placed!.Nodes["t7"];
                        var ns8 = surface.Placed.Containers["ns8"];
                        return ns8.Contains(new Point(t7.X + t7.Width / 2, t7.Y + t7.Height / 2)) == (step % 2 == 0) ? null : $"t7 at {t7}, ns8 at {ns8} after step {step}";
                    },
                };
            });

        yield return new Scenario("diagrams/300 nodes collapse",
            "One of 12 namespaces collapses to a node and expands back, the rest kept where it was (no tween): the in-place placement, the elements, the routing started",
            ctx => Collapsing(ctx, motion: false));

        yield return new Scenario("diagrams/300 nodes collapse, moving",
            "The same collapse and expand with the 250 ms move and the edges' fades, 18 frames a step",
            ctx => Collapsing(ctx, motion: true));
    }

    /// <summary>The edges are routed on the thread pool. Waited for by the clock: it was 2,000 turns of a
    /// millisecond, and beside CI's other suites the routing did not get its share of the processors in them.</summary>
    private static void PumpUntilRouted(Ctx ctx, Func<DiagramSurfaceElement?> surface)
    {
        var waited = Stopwatch.StartNew();
        while (surface()?.EdgesRouted != true && waited.Elapsed < TimeSpan.FromMinutes(1))
        {
            ctx.Pump();
            Thread.Sleep(1);
        }
    }

    private static Op Collapsing(Ctx ctx, bool motion)
    {
        var full = Graph(ctx.Rng, nodes: 300, containers: 12, edges: 1_000);
        var collapsed = Collapse(full, "ns5");
        var view = full;
        DiagramSurfaceElement? surface = null;
        var page = new ChartPage(() =>
        {
            var built = Diagram.Surface(view).ReducedMotion(!motion).FlexGrow(1);
            surface ??= built;
            return built;
        });
        ctx.Mount(Flex.Column().Children(page.Mount()));
        PumpUntilRouted(ctx, () => surface);
        return new Op
        {
            Run = step => { view = step % 2 == 0 ? collapsed : full; page.Refresh(); },
            Frames = motion ? 18 : 1,
            Check = step =>
            {
                bool shut = step % 2 == 0;
                if (surface!.Placed is not { } placed) return "not placed";
                if (placed.Nodes.ContainsKey("ns5") != shut) return $"ns5 is {(shut ? "open" : "shut")} after step {step}";
                return motion && surface.IsMoving ? $"still moving after step {step}" : null;
            },
        };
    }

    /// <summary>The view with a namespace drawn as one node, its references to and from it summed.</summary>
    private static DiagramView Collapse(DiagramView view, string id)
    {
        string Of(string node) => view.Node(node)!.Container == id ? id : node;
        var c = view.Container(id)!;
        var nodes = view.Nodes.Where(n => n.Container != id).Append(new DiagramNode(id, c.Title, c.Parent));
        var edges = view.Edges
            .Select(e => (From: Of(e.From), To: Of(e.To), e.Count))
            .Where(e => e.From != e.To)
            .GroupBy(e => (e.From, e.To))
            .Select(g => new DiagramEdge(g.Key.From, g.Key.To, g.Sum(e => e.Count)));
        return new DiagramView(nodes, view.Containers.Where(x => x.Id != id), edges);
    }

    /// <summary>A view shaped like an assembly's: types in namespaces, most references inside a
    /// namespace or to the ones below it, a few back up.</summary>
    private static DiagramView Graph(Random rng, int nodes, int containers, int edges)
    {
        var ns = Enumerable.Range(0, containers).Select(c => new DiagramContainer($"ns{c}", $"Company.Product.{Ui.Label(rng)}{c}")).ToList();
        var types = Enumerable.Range(0, nodes).Select(n => new DiagramNode($"t{n}", $"{Ui.Label(rng)}{n}", $"ns{n % containers}")).ToList();
        var made = new HashSet<(int, int)>();
        var list = new List<DiagramEdge>(edges);
        while (list.Count < edges)
        {
            int a = rng.Next(nodes);
            int ca = a % containers;
            int roll = rng.Next(10);
            int cb = roll < 6 ? ca : roll < 9 ? Math.Min(containers - 1, ca + 1 + rng.Next(3)) : rng.Next(containers);
            int b = cb + containers * rng.Next(nodes / containers);
            if (a == b || !made.Add((a, b))) continue;
            list.Add(new DiagramEdge($"t{a}", $"t{b}", 1 + (rng.Next(5) == 0 ? rng.Next(40) : rng.Next(3))));
        }
        return new DiagramView(types, ns, list);
    }
}
