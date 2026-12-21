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
                for (int i = 0; i < 2_000 && surface?.EdgesRouted != true; i++)
                {
                    ctx.Pump();
                    Thread.Sleep(1);
                }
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
            "One of 300 nodes' labels grows and shrinks: measure the nodes, place them in 12 namespaces (MSAGL, on the UI thread), start the routing",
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
