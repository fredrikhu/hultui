using System.Globalization;
using HultUI.Core.Builders;
using HultUI.Core.Components;
using HultUI.Core.Elements;
using HultUI.Core.Styling;
using HultUI.Headless;
using Xunit;

namespace HultUI.Charts.Tests;

/// <summary>
/// Golden images of Charts II, at scale 1 and 1.5 in the light and the dark theme: a histogram of
/// measurements with its mean and median, frame times as a scatter with percentile lines, a
/// 20,000-point line drawn through the M4 reduction, and a flame graph coloured by module with a
/// search fading the frames that do not match. Baselines are in <c>Golden/</c>;
/// <c>HULTUI_UPDATE_GOLDENS=1</c> rewrites them.
/// </summary>
public sealed class ChartsTwoGoldenTests
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private sealed record Sample(double X, double Y);

    private sealed class Frame(string name, string module, double self, params Frame[] children)
    {
        public string Name { get; } = name;
        public string Module { get; } = module;
        public double Self { get; } = self;
        public IReadOnlyList<Frame> Children { get; } = children;
        public double Total => Self + Children.Sum(c => c.Total);
    }

    private static readonly Frame Profile = new("Benchmark.Run", "app", 2,
        new Frame("JsonSerializer.Serialize", "System.Text.Json", 6,
            new Frame("Utf8JsonWriter.WriteString", "System.Text.Json", 14,
                new Frame("Encoder.Escape", "System.Text.Encodings.Web", 9)),
            new Frame("ObjectConverter.Write", "System.Text.Json", 8,
                new Frame("PropertyInfo.GetValue", "System.Private.CoreLib", 5),
                new Frame("Utf8JsonWriter.WriteNumber", "System.Text.Json", 3))),
        new Frame("ArrayPool.Rent", "System.Private.CoreLib", 4),
        new Frame("GC.Allocate", "System.Private.CoreLib", 7,
            new Frame("gc_heap::allocate_more_space", "coreclr", 5)));

    private static double[] Measurements()
    {
        // Deterministic, roughly normal around 1.24 µs with a slow tail.
        var values = new double[160];
        for (int i = 0; i < values.Length; i++)
        {
            double u = (i * 0.618034) % 1, v = (i * 0.414214) % 1;
            values[i] = 1240 + (u + v - 1) * 90 + (i % 23 == 0 ? 160 : 0);
        }
        return values;
    }

    private static Sample[] FrameTimes(int n)
    {
        var points = new Sample[n];
        var rng = new Random(5); // seeded: the same numbers every run
        for (int i = 0; i < n; i++)
        {
            double jitter = rng.NextDouble() * 2.2;
            points[i] = new Sample(i, 6.4 + jitter + (i % 61 == 0 ? 9 : 0) + (i > 300 && i < 330 ? 4 : 0));
        }
        return points;
    }

    private static Sample[] LongLine(int n)
    {
        var points = new Sample[n];
        for (int i = 0; i < n; i++)
            points[i] = new Sample(i, 50 + Math.Sin(i / 700.0) * 20 + ((i * 0.5698) % 1) * 6 + (i == 12_345 ? 25 : 0));
        return points;
    }

    private sealed class Scene(Theme theme) : Component
    {
        public override Element Build()
        {
            var values = Measurements();
            var sorted = values.Order().ToArray();
            double mean = values.Average(), median = sorted[sorted.Length / 2];
            var frames = FrameTimes(480);
            return Flex.Row(gap: 16).Padding(16f).Background(theme.Background).Children(
                Flex.Column(gap: 12).Width(400).Children(
                    Chart.Histogram(values)
                        .Axis(NumberAxis.Duration().Culture(Inv).Title("Time per operation"))
                        .CountTitle("Measurements")
                        .Rule(mean, "mean")
                        .Rule(median, "median")
                        .Height(200),
                    Chart.Scatter(frames)
                        .X(p => p.X, NumberAxis.Linear().Culture(Inv).Title("Frame"))
                        .Y(p => p.Y, NumberAxis.Linear(v => v.ToString("0", Inv) + " ms").Title("Frame time"))
                        .Rule(7.6, "p50")
                        .Rule(15.2, "p99")
                        .PointSize(4)
                        .FromZero()
                        .Height(200)),
                Flex.Column(gap: 12).Width(360).Children(
                    Chart.Line(LongLine(20_000))
                        .X(p => p.X, NumberAxis.Linear().Culture(Inv))
                        .Y(p => p.Y, NumberAxis.Linear().Culture(Inv).Title("20,000 points"))
                        .Height(180),
                    Chart.Flame(Profile, f => f.Children)
                        .Label(f => f.Name)
                        .Weight(f => f.Total, self: f => f.Self)
                        .Units(NumberAxis.Duration().Culture(Inv))
                        .ColorBy(f => f.Module)
                        .Highlight("json")
                        .ReducedMotion()));
        }
    }

    private static HeadlessSession Session(Theme theme, float scale)
    {
        var session = HeadlessSession.Create(808, 460, scale: scale, options: HeadlessOptions.Golden());
        session.Application.Theme = theme;
        session.Window.SetRoot(new Scene(theme).Mount());
        session.PumpFrames(2);
        return session;
    }

    [Fact]
    public void Light()
    {
        using var session = Session(Theme.Light, 1);
        GoldenImage.Match(session.Window, "charts2-light");
    }

    [Fact]
    public void Light_AtOneAndAHalf()
    {
        using var session = Session(Theme.Light, 1.5f);
        GoldenImage.Match(session.Window, "charts2-light-1.5x");
    }

    [Fact]
    public void Dark()
    {
        using var session = Session(Theme.Dark, 1);
        GoldenImage.Match(session.Window, "charts2-dark");
    }

    [Fact]
    public void Dark_AtOneAndAHalf()
    {
        using var session = Session(Theme.Dark, 1.5f);
        GoldenImage.Match(session.Window, "charts2-dark-1.5x");
    }
}
