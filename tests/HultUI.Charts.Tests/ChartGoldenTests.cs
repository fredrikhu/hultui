using System.Globalization;
using HultUI.Core.Builders;
using HultUI.Core.Components;
using HultUI.Core.Elements;
using HultUI.Core.Styling;
using HultUI.Headless;
using Xunit;

namespace HultUI.Charts.Tests;

/// <summary>
/// Golden images of the charts (CHARTS.md §8), at scale 1 and 1.5 in the light and the dark theme:
/// grouped bars with error bars, values and a second plot of allocations; ratios diverging around
/// 1 in the change colours; two line series over time with markers and an area; and sparklines.
/// Baselines are in <c>Golden/</c>; <c>HULTUI_UPDATE_GOLDENS=1</c> rewrites them.
/// </summary>
public sealed class ChartGoldenTests
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private sealed record Bench(string Name, string Type, double Mean, double Error, double Alloc);
    private sealed record Ratio(string Name, double Value, Change Change);
    private sealed record Run(DateTime When, double Mean);

    private static readonly Bench[] Benches =
    [
        new("Parse", "Json", 1240, 30, 2048),
        new("Write", "Json", 850, 20, 1024),
        new("Utf8Parse", "Json", 640, 45, 0),
        new("Sha256", "Crypto", 3100, 90, 512),
        new("Md5", "Crypto", 1900, 160, 512),
    ];

    private static readonly Ratio[] Ratios =
    [
        new("Parse", 0.62, Change.Faster),
        new("Write", 1.03, Change.None),
        new("Utf8Parse", 0.97, Change.None),
        new("Sha256", 1.45, Change.Slower),
        new("Md5", 2.4, Change.Slower),
    ];

    private static Run[] History(double start, double step, int n)
    {
        var t0 = new DateTime(2026, 11, 2, 9, 0, 0, DateTimeKind.Utc);
        var runs = new Run[n];
        for (int i = 0; i < n; i++)
            runs[i] = new Run(t0.AddDays(i * 3), start + step * i + (i % 3 == 1 ? step * 2 : 0));
        return runs;
    }

    private sealed class Scene(Theme theme) : Component
    {
        public override Element Build()
        {
            var history = History(1400, -18, 12);
            var other = History(900, 12, 12);
            return Flex.Row(gap: 16).Padding(16f).Background(theme.Background).Children(
                Flex.Column(gap: 12).Width(400).Children(
                    Chart.Bars(Benches)
                        .Label(b => b.Name)
                        .Value(b => b.Mean, error: b => b.Error)
                        .Value2(b => b.Alloc, NumberAxis.Bytes().Culture(Inv).Title("Allocated"))
                        .Axis(NumberAxis.Duration().Culture(Inv).Title("Mean"))
                        .Group(b => b.Type)
                        .Selected(Benches[1]),
                    Chart.Bars(Ratios)
                        .Label(r => r.Name)
                        .Value(r => r.Value)
                        .Baseline(1)
                        .Axis(NumberAxis.Ratio().Culture(Inv))
                        .Mark(r => r.Change)
                        .ShowValues()),
                Flex.Column(gap: 12).Width(360).Children(
                    Chart.Line(history)
                        .SeriesName("Parse")
                        .Series("Write", other)
                        .X(r => r.When, TimeAxis.Auto().InZone(TimeZoneInfo.Utc).Culture(Inv))
                        .Y(r => r.Mean, NumberAxis.Duration().Culture(Inv).Title("Mean"))
                        .ShowPoints()
                        .Area()
                        .Height(240),
                    Flex.Row(gap: 12).Children(
                        Chart.Sparkline(history, r => r.Mean).Size(80, 18),
                        Chart.Sparkline(other, r => r.Mean).Size(80, 18),
                        Chart.Sparkline<double>([3, 1, 4, 1, 5, 9, 2, 6, 5, 3, 5], v => v).Size(120, 24))));
        }
    }

    private static HeadlessSession Session(Theme theme, float scale)
    {
        var session = HeadlessSession.Create(808, 560, scale: scale, options: HeadlessOptions.Golden());
        session.Application.Theme = theme;
        session.Window.SetRoot(new Scene(theme).Mount());
        session.PumpFrames(2);
        return session;
    }

    [Fact]
    public void Light()
    {
        using var session = Session(Theme.Light, 1);
        GoldenImage.Match(session.Window, "charts-light");
    }

    [Fact]
    public void Light_AtOneAndAHalf()
    {
        using var session = Session(Theme.Light, 1.5f);
        GoldenImage.Match(session.Window, "charts-light-1.5x");
    }

    [Fact]
    public void Dark()
    {
        using var session = Session(Theme.Dark, 1);
        GoldenImage.Match(session.Window, "charts-dark");
    }

    [Fact]
    public void Dark_AtOneAndAHalf()
    {
        using var session = Session(Theme.Dark, 1.5f);
        GoldenImage.Match(session.Window, "charts-dark-1.5x");
    }
}
