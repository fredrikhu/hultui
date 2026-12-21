using HultUI.Charts;
using HultUI.Core.Builders;
using HultUI.Core.Components;
using HultUI.Core.Elements;

namespace PerfSuite;

static partial class Scenarios
{
    // HultUI.Charts at the sizes Tempo meets (CHARTS.md §8): a frame-times file's 100,000 points
    // as one line, and a trace's flame graph of about 50,000 frames.
    private static IEnumerable<Scenario> ChartScenarios()
    {
        yield return new Scenario("charts/line 100,000 resize",
            "Resize a window holding a 100,000-point line chart: refit, the M4 reduction, the path, paint",
            ctx =>
            {
                var points = new double[100_000];
                double y = 8;
                for (int i = 0; i < points.Length; i++)
                {
                    y += (ctx.Rng.NextDouble() - 0.5) * 0.4;
                    y = Math.Clamp(y, 2, 30);
                    points[i] = y + (ctx.Rng.Next(400) == 0 ? 20 : 0);
                }
                // The first build is the mounted chart; a rebuild's is a twin, patched in and dropped.
                LineChartElement<double>? chart = null;
                var page = new ChartPage(() =>
                {
                    var built = Chart.Line(points)
                        .Y(v => v, NumberAxis.Linear().Title("Frame time"))
                        .Rule(16.7, "60 Hz")
                        .FlexGrow(1);
                    chart ??= built;
                    return built;
                });
                ctx.Mount(Flex.Column().Padding(12f).Children(page.Mount()));
                return new Op
                {
                    Run = step => ctx.Window.SetClientSize(step % 2 == 0 ? 980 : 1040, 760),
                    Check = _ => chart is not null && chart.Drawn(0).PathPoints.Count is > 0 and < 5_000
                        ? null : $"the line went through {chart?.Drawn(0).PathPoints.Count} points, not reduced",
                };
            });

        yield return new Scenario("charts/scatter 100,000 hover",
            "Move the pointer across a 100,000-point scatter chart, a point under it at each step: find the nearest point, draw it hovered",
            ctx =>
            {
                var points = new (double X, double Y)[100_000];
                for (int i = 0; i < points.Length; i++)
                    points[i] = (ctx.Rng.NextDouble() * 1_000, 4 + ctx.Rng.NextDouble() * 20 + (ctx.Rng.Next(50) == 0 ? 30 : 0));
                ScatterChartElement<(double X, double Y)>? chart = null;
                var page = new ChartPage(() =>
                {
                    var built = Chart.Scatter(points).X(p => p.X).Y(p => p.Y).FlexGrow(1);
                    chart ??= built;
                    return built;
                });
                ctx.Mount(Flex.Column().Padding(12f).Children(page.Mount()));
                return new Op
                {
                    // Across the plot and back, 40 px a step, a little up and down.
                    Run = step => ctx.Window.MoveMouse(120 + step % 20 * 40, 470 + step % 7 * 20),
                    Check = _ => chart is { HoveredPoint: >= 0 } ? null : "nothing hovered",
                };
            });

        yield return new Scenario("charts/flame 50,000 zoom",
            "Zoom a flame graph of about 50,000 frames into a frame four levels down and back out (no tween)",
            ctx =>
            {
                int made = 1;
                Node Make(int depth)
                {
                    int kids = depth >= 14 || made >= 50_000 ? 0 : ctx.Rng.Next(1, 4);
                    var children = new Node[kids];
                    for (int i = 0; i < kids; i++) { made++; children[i] = Make(depth + 1); }
                    double self = ctx.Rng.Next(0, 6);
                    double total = self;
                    foreach (var c in children) total += c.Total;
                    return new Node($"{Ui.Label(ctx.Rng)}.{Ui.Label(ctx.Rng)}", $"m{depth % 6}", total, children);
                }
                var root = Make(0);
                var deep = root;
                for (int d = 0; d < 4 && deep.Children.Length > 0; d++) deep = deep.Children.MaxBy(c => c.Total)!;
                FlameGraphElement<Node>? flame = null;
                Node? selected = null;
                var page = new ChartPage(() =>
                {
                    var built = Chart.Flame(root, n => n.Children)
                        .Label(n => n.Name)
                        .Weight(n => n.Total)
                        .ColorBy(n => n.Module)
                        .Selected(selected)
                        .ReducedMotion()
                        .Width(1000);
                    flame ??= built;
                    return built;
                });
                ctx.Mount(Flex.Column().Padding(12f).Children(ScrollViewElement.New().FlexGrow(1).Children(page.Mount())));
                return new Op
                {
                    Run = step => { selected = step % 2 == 0 ? deep : root; page.Refresh(); },
                    Check = step => flame is not null && ReferenceEquals(flame.ZoomedFrame, step % 2 == 0 ? deep : root) && flame.FrameCount > 20_000
                        ? null : $"zoomed to {flame?.ZoomedFrame.Name}, {flame?.FrameCount} frames",
                };
            });
    }

    private sealed record Node(string Name, string Module, double Total, Node[] Children);

    private sealed class ChartPage(Func<Element> build) : Component
    {
        public void Refresh() => MarkDirty();
        public override Element Build() => build();
    }
}
