using System.Globalization;
using HultUI.Core.Accessibility;
using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Localization;
using HultUI.Testing;
using Xunit;
using static HultUI.Testing.MarkedScene;

namespace HultUI.Charts.Tests;

/// <summary>
/// What charts say of themselves comes from <see cref="ChartStrings"/> (plan 25, step 1.3b): shown in a
/// made-up language (<see cref="MarkedStrings"/>), all they draw, name and describe must carry its marks.
/// </summary>
public sealed class ChartStringsTests
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private sealed record Row(string Name, double Value, double Other);

    private sealed record Frame(string Name, double Self, params Frame[] Children)
    {
        public double Total => Self + Children.Sum(c => c.Total);
    }

    private static readonly Row[] Rows = [new(App("Parse"), 3, 30), new(App("Write"), 5, 10)];
    private static readonly (double X, double Y)[] Points = [(0, 1), (1, 4), (2, 2)];
    private static readonly Frame Tree = new(App("Main"), 5, new Frame(App("Parse"), 60), new Frame(App("Write"), 35));

    private static NumberAxis Axis(string title) => NumberAxis.Linear().Culture(Inv).Title(App(title));

    private static BarChartElement<Row> Bars(params Row[] rows) => Chart.Bars(rows).Label(r => r.Name).Value(r => r.Value).Width(400);

    private static LineChartElement<(double X, double Y)> Line(params (double X, double Y)[] points) =>
        Chart.Line(points).X(p => p.X, NumberAxis.Linear().Culture(Inv)).Y(p => p.Y, NumberAxis.Linear().Culture(Inv)).Width(400).Height(200);

    private static FlameGraphElement<Frame> Flame(Frame root) => Chart.Flame(root, f => f.Children)
        .Label(f => f.Name).Weight(f => f.Total, self: f => f.Self).ReducedMotion().Width(400);

    private static SparklineElement Spark(params double[] values) =>
        Chart.Sparkline(values).Axis(NumberAxis.Linear().Culture(Inv)).Size(80, 18);

    private static HistogramElement Histogram(params double[] values) =>
        Chart.Histogram(values).Axis(NumberAxis.Linear().Culture(Inv)).Width(400).Height(200);

    private static void Show(MarkedScene scene, params Element[] charts) => scene.Show(Flex.Column(gap: 8).Children(charts));

    /// <summary>What stays on screen as it is: these also change language while they are shown.</summary>
    private static readonly Dictionary<string, Action<MarkedScene>> Standing = new()
    {
        ["bars"] = scene => Show(scene, Bars(Rows), Bars(Rows[0]),
            Bars(Rows).Axis(Axis("time")).Categories(CategoryAxis.Auto().Title(App("benchmark"))).Value2(r => r.Other, Axis("memory"))),
        ["lines"] = scene => Show(scene, Line(Points), Line((0, 1)),
            Line(Points).X(p => p.X, Axis("day")).Y(p => p.Y, Axis("time")).Rule(2, App("budget")).Rule(3)),
        ["series without a name"] = scene => Show(scene, Line(Points).Series(null!, Points)),
        ["histograms"] = scene => Show(scene, Histogram(1, 2, 2, 3, 5), Histogram(4), Histogram(),
            Histogram(1, 2, 2, 3, 5).Axis(Axis("time")).Rule(2, App("mean")).Noun(App("run"), App("runs"))),
        ["flame graphs"] = scene => Show(scene, Flame(Tree), Flame(Tree).Units(NumberAxis.Linear().Culture(Inv)), Flame(new Frame(App("Main"), 0))),
        ["sparklines"] = scene => Show(scene, Spark(3, 1, 2), Spark(7), Spark(), Spark(3, 1, 2).Noun(App("builds"))),
    };

    /// <summary>What passes: the tooltip of a point.</summary>
    private static readonly Dictionary<string, Action<MarkedScene>> Passing = new()
    {
        ["a bin's tooltip"] = scene => Hover(scene, Histogram(1, 2, 2, 3, 5)),
        ["a frame's tooltip"] = scene => Hover(scene, Flame(Tree)),
        ["a frame's tooltip, with units"] = scene => Hover(scene, Flame(Tree).Units(NumberAxis.Linear().Culture(Inv))),
        ["frames read with the keys"] = scene =>
        {
            Show(scene, Flame(Tree).OnSelect(_ => { }));
            scene.Window.FindByRole(AccessibilityRole.List)!.Element.Focus();
            foreach (var key in new[] { KeyCode.Down, KeyCode.Right }) scene.Key(key);
        },
    };

    private static void Hover(MarkedScene scene, ChartElement chart)
    {
        Show(scene, chart);
        var item = scene.Window.FindByRole(AccessibilityRole.List)!.Node.Children[0].BoundingRect;
        scene.Window.MoveMouse(item.X + item.Width / 2, item.Bottom - 4);
        scene.Look();
        Assert.NotNull(chart.TooltipLabel);
        scene.Seen.Add("tooltip: " + chart.TooltipLabel);
    }

    public static TheoryData<string> Scenes => [.. Standing.Keys, .. Passing.Keys];
    public static TheoryData<string> StandingScenes => [.. Standing.Keys];

    private static HashSet<string> Play(string name) => MarkedScene.Play(Standing.GetValueOrDefault(name) ?? Passing[name]);

    [Theory, MemberData(nameof(Scenes))]
    public void EverythingAChartShowsOrSays_IsInTheAppsLanguage(string name)
    {
        using var _ = MarkedStrings.Use<ChartStrings>();
        Assert.Empty(Foreign(Play(name)));
    }

    [Fact]
    public void EveryString_IsShownSomewhere()
    {
        using var _ = MarkedStrings.Use<ChartStrings>();
        foreach (var name in Standing.Keys.Concat(Passing.Keys)) Play(name);
        Assert.Equal("", string.Join(", ", MarkedStrings.NotAsked<ChartStrings>()));
    }

    [Theory, MemberData(nameof(StandingScenes))]
    public void AChartOnScreen_ChangesLanguage(string name) => ChangesLanguage(Standing[name], MarkedStrings.Use<ChartStrings>);

    /// <summary>The app's own name and description stay, before and after a change of language.</summary>
    [Fact]
    public void TheAppsOwnWords_Win()
    {
        using var scene = new MarkedScene();
        Show(scene, Spark(3, 1, 2).AccessibleName("Build times"), Bars(Rows).AccessibleDescription("Two benchmarks"));
        using (MarkedStrings.Use<ChartStrings>())
        {
            scene.Look();
            Assert.Superset(new HashSet<string> { "Name: Build times", "Description: Two benchmarks" }, scene.OnScreen().ToHashSet());
        }
    }

    /// <summary>A flame graph's shares and counts are written as its weights are: in the culture of its units,
    /// or the user's.</summary>
    [Fact, UseCulture("sv-SE")]
    public void AFlameGraphsNumbers_AreWrittenAsInTheUsersCulture_OrItsUnits()
    {
        var small = new Frame(App("Main"), 95, new Frame(App("Parse"), 5));
        Assert.Contains(Seen(Flame(small)), text => text.Contains("5,0 %"));
        Assert.Contains(Seen(Flame(small).Units(NumberAxis.Linear().Culture(Inv))), text => text.Contains("5.0 %"));
        Assert.StartsWith("Flame graph of 1\u00a0234 frames", ChartStrings.Current.FlameGraph(1234, 3, null));

        static HashSet<string> Seen(Element chart) => MarkedScene.Play(scene =>
        {
            Show(scene, chart);
            chart.Focus();
            scene.Key(KeyCode.Down);
        });
    }

    /// <summary>Charts on screen write their numbers again when the app sets another culture and tells of it.</summary>
    [Fact, UseCulture("en-US")]
    public void ChartsOnScreen_FollowTheCulture()
    {
        using var scene = new MarkedScene();
        Show(scene, Flame(new Frame(App("Main"), 95, new Frame(App("Parse"), 5))),
            Chart.Bars([new Row(App("Parse"), 0.4, 0), new Row(App("Write"), 1.5, 0)]).Label(r => r.Name).Value(r => r.Value).Width(400),
            Chart.Line(new (double X, double Y)[] { (0, 0.4), (1, 1.5) }).X(p => p.X).Y(p => p.Y).Width(400).Height(200),
            Chart.Histogram([0.5, 1.5, 2.5]).Width(400).Height(200), Chart.Sparkline([0.5, 1.5]).Size(80, 18));
        Assert.Contains(scene.OnScreen(), text => HasNumber(text, '.'));

        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("sv-SE");
        Strings.Use(new HultUIStrings());
        scene.Look();
        Assert.Empty(scene.OnScreen().Where(text => HasNumber(text, '.')));
        Assert.Contains(scene.OnScreen(), text => HasNumber(text, ','));

        static bool HasNumber(string text, char separator) => System.Text.RegularExpressions.Regex.IsMatch(text, $@"\d\{separator}\d");
    }
}
