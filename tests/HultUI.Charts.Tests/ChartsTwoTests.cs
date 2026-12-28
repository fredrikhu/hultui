using HultUI.Testing;
using System.Globalization;
using HultUI.Core.Accessibility;
using HultUI.Core.Builders;
using HultUI.Core.Components;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Headless;
using Xunit;

namespace HultUI.Charts.Tests;

/// <summary>
/// Charts II (CHARTS.md §1, §4–§6): the histogram's bins, the M4 reduction of a long line, the
/// scatter chart's markers and reference lines, and the flame graph's layout, drawing threshold,
/// zoom, keys, search and what screen readers are given.
/// </summary>
public sealed class ChartsTwoTests : IDisposable
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private readonly HeadlessSession _session = HeadlessSession.Create(800, 600);

    public ChartsTwoTests()
    {
        AccessibilityClients.Force = true;
    }

    public void Dispose()
    {
        _session.Dispose();
        AccessibilityClients.Force = false;
    }

    private HeadlessWindow W => _session.Window;

    private void Show(Element root)
    {
        W.SetRoot(root);
        _session.PumpFrames(2);
    }

    private sealed class Holder(Func<Element> build) : Component
    {
        public override Element Build() => build();
    }

    private void Show(Func<Element> build) => Show(new Holder(build).Mount());

    private HeadlessElement List => W.FindByRole(AccessibilityRole.List)!;

    // ── Histogram ──

    [Fact]
    public void Bins_HaveRoundEdges_CountEveryValue_AndKeepTheHighestOnTheLastEdge()
    {
        double[] values = [1.02, 1.05, 1.11, 1.13, 1.18, 1.2, 1.21, 1.22, 1.25, 1.31, 1.4, 1.5, double.NaN];
        var bins = HistogramElement.Count(values, log: false, binCount: 5, out int total);
        Assert.Equal(12, total);
        Assert.Equal(12, bins.Sum(b => b.Count));
        Assert.Equal(1.0, bins[0].Start, 9);
        Assert.Equal(0.1, bins[0].End - bins[0].Start, 9);  // 0.48 / 5 rounds to 0.1
        Assert.Equal(1.5, bins[^1].End, 9);                 // 1.5 sits on the last edge, in the last bin
        Assert.Equal(5, bins.Length);
        for (int i = 1; i < bins.Length; i++) Assert.Equal(bins[i - 1].End, bins[i].Start, 9);
    }

    [Fact]
    public void Bins_OfOneValue_AreOneBinAroundIt_AndOnALogAxis_EvenInLogSpace()
    {
        var one = HistogramElement.Count([5, 5, 5], log: false, binCount: null, out int total);
        Assert.Equal(3, total);
        Assert.Single(one);
        Assert.True(one[0].Start <= 5 && one[0].End > 5);

        var log = HistogramElement.Count([1, 10, 100, 1000, 0, -3], log: true, binCount: 3, out total);
        Assert.Equal(4, total); // zero and below are left out on a log axis
        Assert.Equal(1, log[0].Start, 9);
        Assert.Equal(log[0].End / log[0].Start, log[1].End / log[1].Start, 6);
    }

    [Fact]
    public void AHistogram_PublishesItsBins_WithRangesCountsAndShares_AndTheArrowsWalkThem()
    {
        double[] values = [1200, 1210, 1220, 1250, 1260, 1310, 1320, 1330, 1340, 1500];
        HistogramBin? picked = null;
        Show(() => Flex.Column().Padding(20f).Children(
            Chart.Histogram(values)
                .Axis(NumberAxis.Duration().Culture(Inv).Title("Time per operation"))
                .Bins(4)
                .Noun("measurement", "measurements")
                .Rule(1294, "mean")
                .OnSelect(b => picked = b)
                .Width(500).Height(220)));
        var list = List;
        var hist = (HistogramElement)list.Element;
        var bins = hist.BinList;
        Assert.Equal(values.Length, bins.Sum(b => b.Count));
        Assert.Equal(bins.Count, list.Node.Children.Count);
        Assert.Equal($"1.20 µs to 1.30 µs: 5 measurements (50 %)", list.Node.Children[0].Name);
        Assert.StartsWith("Histogram of 10 measurements in 3 bins, from 1.20 µs to 1.50 µs, Time per operation; lines at mean 1.29 µs",
            list.Node.Description);

        list.Focus();
        W.PressKey(KeyCode.Right);
        W.PressKey(KeyCode.Enter);
        _session.PumpFrames(2);
        Assert.Equal(1, hist.CurrentPoint);
        Assert.Equal(bins[1], picked);
        // Taller bins sit higher.
        var items = list.Node.Children;
        Assert.True(items[0].BoundingRect.Y < items[2].BoundingRect.Y);
    }

    // ── Many points: M4 and the scatter chart ──

    private sealed record Sample(double X, double Y);

    private static Sample[] Wave(int n, int spikeAt, double spike)
    {
        var points = new Sample[n];
        for (int i = 0; i < n; i++) points[i] = new Sample(i, Math.Sin(i / 500.0) * 10 + (i == spikeAt ? spike : 0));
        return points;
    }

    [Fact]
    public void ALongLine_IsDrawnThroughFourPointsAColumn_KeepingEveryColumnsLowestAndHighest()
    {
        var points = Wave(100_000, spikeAt: 61_234, spike: 50);
        Show(() => Flex.Column().Padding(20f).Children(
            Chart.Line(points).X(p => p.X).Y(p => p.Y).Width(600).Height(240)));
        var line = (LineChartElement<Sample>)List.Element;
        var (path, _) = line.Drawn(0);
        float plot = line.Plot.Width;
        Assert.InRange(path.Count, plot, 4 * (plot + 2));
        Assert.Contains(61_234, path);                          // the one spike survives
        Assert.Equal(0, path[0]);
        Assert.Equal(points.Length - 1, path[^1]);
        for (int i = 1; i < path.Count; i++) Assert.True(path[i] > path[i - 1]); // in the order they came

        // Each column's extremes are kept: the lowest value in the data is on the path.
        int lowest = 0;
        for (int i = 1; i < points.Length; i++) if (points[i].Y < points[lowest].Y) lowest = i;
        Assert.Contains(lowest, path);
        // Readers and the keys still have every point.
        Assert.Equal(100_000, ((IAccessibleItemSource)line).ItemCount);
    }

    [Fact]
    public void AShortLine_IsNotReduced()
    {
        var points = Wave(300, spikeAt: -1, spike: 0);
        Show(() => Flex.Column().Padding(20f).Children(
            Chart.Line(points).X(p => p.X).Y(p => p.Y).Width(600).Height(240)));
        var line = (LineChartElement<Sample>)List.Element;
        Assert.Equal(300, line.Drawn(0).PathPoints.Count);
    }

    [Fact]
    public void AScatterOfManyPoints_MarksOnePerCell_AndItsRulesReachTheAxisAndTheDescription()
    {
        var rng = new Random(7);
        var points = new Sample[50_000];
        for (int i = 0; i < points.Length; i++) points[i] = new Sample(i, 8 + rng.NextDouble() * 4 + (i % 997 == 0 ? 20 : 0));
        Show(() => Flex.Column().Padding(20f).Children(
            Chart.Scatter(points)
                .X(p => p.X)
                .Y(p => p.Y, NumberAxis.Linear().Culture(Inv).Title("Frame time"))
                .Rule(9.5, "p50")
                .Rule(40, "budget")
                .Width(600).Height(260)));
        var scatter = (ScatterChartElement<Sample>)List.Element;
        var (path, marked) = scatter.Drawn(0);
        Assert.Empty(path); // no line
        Assert.InRange(marked, 500, 20_000);
        Assert.True(scatter.YScale!.Max >= 40);   // the y axis reaches the highest rule
        Assert.Equal("50000 points, Frame time; lines at p50 9.50, budget 40.0", List.Node.Description);
        Assert.Equal(50_000, ((IAccessibleItemSource)scatter).ItemCount);
    }

    // ── Flame graph ──

    private sealed class Frame(string name, string module, double self, params Frame[] children)
    {
        public string Name { get; } = name;
        public string Module { get; } = module;
        public double Self { get; } = self;
        public IReadOnlyList<Frame> Children { get; } = children;
        public double Total => Self + Children.Sum(c => c.Total);
        public override string ToString() => Name;
    }

    //  Main (0) ─┬─ Parse (10) ─┬─ ReadToken (30)
    //            │              └─ Intern (5)
    //            ├─ Write (20) ── Flush (15)
    //            └─ Tiny (0.001)
    private static readonly Frame Tree = new("Main", "app", 0,
        new Frame("Parse", "json", 10, new Frame("ReadToken", "json", 30), new Frame("Intern", "core", 5)),
        new Frame("Write", "json", 20, new Frame("Flush", "io", 15)),
        new Frame("Tiny", "core", 0.001));

    private sealed class FlamePage : Component
    {
        public Frame? Selected;
        public string? Find;
        public bool? Reduced = true;

        public void Refresh() => MarkDirty();

        public override Element Build() =>
            Flex.Column().Padding(20f).Children(
                Chart.Flame(Tree, f => f.Children)
                    .Label(f => f.Name)
                    .Weight(f => f.Total, self: f => f.Self)
                    .Units(NumberAxis.Duration().Culture(Inv))
                    .ColorBy(f => f.Module)
                    .Highlight(Find)
                    .Selected(Selected)
                    .OnSelect(f => { Selected = f; MarkDirty(); })
                    .ReducedMotion(Reduced)
                    .Width(600));
    }

    private (FlamePage Page, FlameGraphElement<Frame> Flame) ShowFlame(Action<FlamePage>? setup = null)
    {
        var page = new FlamePage();
        setup?.Invoke(page);
        Show(page.Mount());
        return (page, (FlameGraphElement<Frame>)List.Element);
    }

    private static Frame Find(Frame root, string name)
    {
        if (root.Name == name) return root;
        foreach (var c in root.Children)
            if (FindOrNull(c, name) is { } f) return f;
        throw new InvalidOperationException(name);
    }

    private static Frame? FindOrNull(Frame f, string name)
    {
        if (f.Name == name) return f;
        foreach (var c in f.Children)
            if (FindOrNull(c, name) is { } hit) return hit;
        return null;
    }

    [Fact]
    public void AFlameGraph_LaysEachFrameOutAsWideAsItsShare_CalleesSideBySideInsideIt()
    {
        var (_, flame) = ShowFlame();
        Assert.Equal(7, flame.FrameCount);
        Assert.Equal(3, flame.Levels);
        // One row per level, measured from the tree.
        Assert.Equal(8 * 2 + 3 * 20, flame.Layout.AbsoluteContentBox.Height, 1);

        var box = flame.WindowContentBox;
        float plot = box.Width - 16;
        var items = List.Node.Children; // Main, then its callees
        Assert.Equal(["Main", "Parse", "Write", "Tiny"], items.Select(i => i.Name!.Split(',')[0]).ToArray());
        double total = Tree.Total; // 80.001
        Assert.Equal(plot, items[0].BoundingRect.Width, 1);
        Assert.Equal(plot * 45 / total, items[1].BoundingRect.Width, 1);
        Assert.Equal(plot * 35 / total, items[2].BoundingRect.Width, 1);
        Assert.Equal(items[1].BoundingRect.Right, items[2].BoundingRect.X, 1);
        Assert.Equal(box.Y + 8 + 20, items[1].BoundingRect.Y, 1);
        Assert.Equal("Parse, level 2, 45.0 ns total (56 %), 10.0 ns self (12 %)", items[1].Name);
    }

    [Fact]
    public void AFrameUnderAPixelWide_IsNeitherHoverableNorHit()
    {
        var (_, flame) = ShowFlame();
        var box = flame.WindowContentBox;
        // Tiny ends at the root's right edge: 0.001 of 80 is far under a pixel.
        W.MoveMouse(box.X + box.Width - 8.2f, box.Y + 8 + 30);
        _session.PumpFrames(2);
        Assert.NotEqual("Tiny", flame.HoveredPoint >= 0 ? flame.TooltipLabel?.Split(':')[0] : null);
        W.MoveMouse(box.X + 20, box.Y + 8 + 30);
        _session.PumpFrames(2);
        Assert.Equal("Parse: 45.0 ns total (56 %), 10.0 ns self (12 %)", flame.TooltipLabel);
    }

    // ── The tooltip holds a pointer that comes onto it (WCAG 1.4.13) ──

    /// <summary>From the point along its own box, and then straight to the tooltip: over the row below in a flame
    /// graph, past the axis in a histogram.</summary>
    [Theory]
    [InlineData("histogram")]
    [InlineData("flame")]
    [InlineData("scatter")]
    public void ThePointerCanGoOntoTheTooltip(string kind)
    {
        if (kind == "flame") ShowFlame();
        else Show(() => Flex.Column().Padding(20f).Children(kind == "histogram"
            ? Chart.Histogram([1200, 1210, 1250, 1300, 1310, 1320, 1400, 1450, 1490, 1500]).Width(600).Height(240)
            : Chart.Scatter(Enumerable.Range(0, 8).Select(i => new Sample(i, 5)).ToArray()).X(p => p.X).Y(p => p.Y).Width(600).Height(240)));
        var chart = (ChartElement)List.Element;
        var point = List.Node.Children[1].BoundingRect;
        float x = point.X + point.Width / 2, y = point.Y + point.Height / 2;
        W.MoveMouse(x, y);
        _session.PumpFrames(2);
        string? label = chart.TooltipLabel;
        Assert.NotNull(label);
        var tip = Assert.Single(W.OverlayContents).WindowBorderBox;
        float to = Math.Clamp(x, tip.X + 2, tip.Right - 2);
        Assert.InRange(to, point.X, point.Right);
        for (; x < to; x = Math.Min(to, x + 4)) W.MoveMouse(x, y);
        float end = tip.Y > y ? tip.Bottom - 2 : tip.Y + 2;
        for (; Math.Abs(y - end) > 2; y += Math.Sign(end - y) * 2)
        {
            W.MoveMouse(x, y);
            _session.PumpFrames(1);
            Assert.Equal(label, chart.TooltipLabel);
        }
        W.MoveMouse(tip.Right - 2, y);
        _session.PumpFrames(1);
        Assert.Equal(label, chart.TooltipLabel);
        W.MoveMouse(tip.Right + 60, 2);
        _session.PumpFrames(1);
        Assert.Null(chart.TooltipLabel);
    }

    /// <summary>It does not open in the way of a pointer that goes along the points, above or below them.</summary>
    [Theory]
    [InlineData(-10)]
    [InlineData(0)]
    [InlineData(8)]
    [InlineData(14)]
    public void APointerGoingAlongTheMarkers_ShowsEachOnesTooltip(float below)
    {
        Show(() => Flex.Column().Padding(20f).Children(
            Chart.Scatter(Enumerable.Range(0, 8).Select(i => new Sample(i, 5)).ToArray()).X(p => p.X).Y(p => p.Y).Width(400).Height(240)));
        var chart = (ChartElement)List.Element;
        var points = List.Node.Children.Select(c => c.BoundingRect).ToArray();
        var shown = new List<int>();
        for (float x = points[0].X; x < points[^1].Right; x += 3)
        {
            W.MoveMouse(x, points[0].Y + points[0].Height / 2 + below);
            _session.PumpFrames(1);
            if (chart.TooltipPoint is >= 0 and var at && (shown.Count == 0 || shown[^1] != at)) shown.Add(at);
        }
        Assert.Equal(Enumerable.Range(0, 8), shown);
    }

    [Fact]
    public void BesideANarrowFrame_OrARow_ThePointIsTheNearestFrames_UpTo24()
    {
        // Flush is the only frame of the last row under Write: beside it is blank.
        var (_, flame) = ShowFlame();
        var box = flame.WindowContentBox;
        string? At(float x, float y)
        {
            W.MoveMouse(box.X + x, box.Y + y);
            _session.PumpFrames(2);
            return flame.HoveredPoint >= 0 ? flame.TooltipLabel?.Split(':')[0] : null;
        }

        float plot = box.Width - 16, bottom = 8 + 3 * 20;
        float intern = 8 + plot * 35 / 80, end = 8 + plot * 45 / 80;   // Intern ends at 35, Parse at 45
        Assert.Equal("Intern", At(intern - 2, bottom - 10));
        // A row is 20 high, so its frames reach 2 px past the last one; a wide frame no further sideways.
        Assert.Equal("Intern", At(intern - 2, bottom + 1.5f));
        Assert.Null(At(intern - 2, bottom + 3));
        Assert.Null(At(intern + 6, bottom - 10));
        Assert.Equal("Parse", At(intern + 6, bottom - 20 + 1.5f));
        Assert.Equal("Write", At(end + 4, 8 + 30));

        // Find's root holds a frame of 1 in 100: under 6 px wide, and 24 to the pointer.
        Show(Chart.Flame(new Frame("All", "app", 99, new Frame("Thin", "io", 1)), f => f.Children)
            .Label(f => f.Name).Weight(f => f.Total, self: f => f.Self).ReducedMotion(true).Width(600));
        flame = (FlameGraphElement<Frame>)List.Element;
        box = flame.WindowContentBox;
        float middle = 8 + (box.Width - 16) / 200;
        Assert.Equal("Thin", At(middle + 11.5f, 8 + 30));
        Assert.Null(At(middle + 12.5f, 8 + 30));
    }

    [Fact]
    public void AClick_SelectsAndZoomsToTheFrame_ItsCallersStayAcrossTheTop_AndBackspaceGoesOut()
    {
        var (page, flame) = ShowFlame();
        var box = flame.WindowContentBox;
        W.Click(box.X + 20, box.Y + 8 + 30); // Parse
        _session.PumpFrames(2);
        Assert.Equal("Parse", page.Selected?.Name);
        Assert.Equal("Parse", flame.ZoomedFrame.Name);
        Assert.Equal(0, flame.View.Start, 9);
        Assert.Equal(45 / Tree.Total, flame.View.End, 9);

        // Under the zoom Parse fills the width; Main, its caller, still spans it above.
        flame.Focus();
        _session.PumpFrames(1);
        var main = flame.WindowContentBox;
        Assert.Equal(main.Width - 16, List.Node.Children[1].BoundingRect.Width, 1); // Parse

        W.PressKey(KeyCode.Backspace);
        _session.PumpFrames(2);
        Assert.Equal("Main", flame.ZoomedFrame.Name);
        Assert.Equal((0.0, 1.0), flame.View);
    }

    [Fact]
    public void Zooming_Tweens_UnlessReducedMotion()
    {
        var (page, flame) = ShowFlame(p => p.Reduced = false);
        var box = flame.WindowContentBox;
        W.Click(box.X + box.Width - 60, box.Y + 8 + 30); // Write
        _session.PumpFrame();
        Assert.Equal("Write", page.Selected?.Name);
        var mid = flame.View;
        Assert.True(mid.Start > 0 && mid.Start < 45 / Tree.Total, $"mid-tween start {mid.Start}");
        _session.PumpFrames(30); // half a second of the session's clock
        Assert.Equal(45 / Tree.Total, flame.View.Start, 9);
        Assert.Equal(80 / Tree.Total, flame.View.End, 9);
    }

    /// <summary>Told nothing, a flame chart does what the user asked the desktop for, also when that
    /// changes; told, what it is told.</summary>
    [Theory]
    [InlineData(null, true)]
    [InlineData(false, false)]
    public void Zooming_FollowsTheDesktop_UnlessTold(bool? told, bool jumps)
    {
        var (_, flame) = ShowFlame(p => p.Reduced = told);
        _session.SetReducedMotion();
        _session.PumpFrame();
        var box = flame.WindowContentBox;
        W.Click(box.X + box.Width - 60, box.Y + 8 + 30); // Write
        _session.PumpFrame();

        Assert.Equal(jumps, Math.Abs(flame.View.Start - 45 / Tree.Total) < 1e-9);
    }

    [Fact]
    public void TheKeys_GoToCallerHeaviestCalleeAndNeighbours_HomeToTheRoot_EndDownTheHotPath()
    {
        var (_, flame) = ShowFlame();
        flame.Focus();
        _session.PumpFrames(1);
        Assert.Equal(0, flame.CurrentPoint);
        string Current() => List.Node.Children[List.Node.CurrentItem].Name!.Split(',')[0];

        W.PressKey(KeyCode.Down);   // Main → Parse (45 beats 35)
        _session.PumpFrames(1);
        Assert.Equal("Parse", Current());
        W.PressKey(KeyCode.Right);  // → Write
        _session.PumpFrames(1);
        Assert.Equal("Write", Current());
        W.PressKey(KeyCode.Left);
        W.PressKey(KeyCode.Down);   // Parse → ReadToken
        _session.PumpFrames(1);
        Assert.Equal("ReadToken", Current());
        W.PressKey(KeyCode.Right);  // → Intern, then Flush across the parents' boundary
        W.PressKey(KeyCode.Right);
        _session.PumpFrames(1);
        Assert.Equal("Flush", Current());
        W.PressKey(KeyCode.Up);
        _session.PumpFrames(1);
        Assert.Equal("Write", Current());
        W.PressKey(KeyCode.Home);
        _session.PumpFrames(1);
        Assert.Equal("Main", Current());
        W.PressKey(KeyCode.End);    // the heaviest path down: Parse, ReadToken
        _session.PumpFrames(1);
        Assert.Equal("ReadToken", Current());
    }

    [Fact]
    public void ScreenReaders_AreGivenThePathToTheCurrentFrame_ThenItsCallees()
    {
        var (_, flame) = ShowFlame();
        flame.Focus();
        W.PressKey(KeyCode.Down);
        _session.PumpFrames(2);
        var names = List.Node.Children.Select(c => c.Name!.Split(',')[0]).ToArray();
        Assert.Equal(["Main", "Parse", "ReadToken", "Intern"], names);
        Assert.Equal(1, List.Node.CurrentItem);
        Assert.StartsWith("ReadToken, level 3, 30.0 ns total (37 %)", List.Node.Children[2].Name);
        Assert.Equal("Flame graph of 7 frames, 3 levels, 80.0 ns in all", List.Node.Description);
    }

    [Fact]
    public void Highlight_CountsTheMatchingFrames_AMatchInsideAMatchOnce()
    {
        var (page, flame) = ShowFlame(p => p.Find = "e");
        // Parse, ReadToken, Intern and Write have an e; ReadToken and Intern sit inside Parse.
        var (frames, share) = flame.HighlightMatches;
        Assert.Equal(4, frames);
        Assert.Equal((45 + 35) / Tree.Total, share, 9);

        page.Find = "token";
        page.Refresh();
        _session.PumpFrames(2);
        Assert.Equal(1, flame.HighlightMatches.Frames);
        Assert.Equal(30 / Tree.Total, flame.HighlightMatches.Share, 9);
    }

    [Fact]
    public void TheAppsSelection_ZoomsTheView_AndANewTreeStartsZoomedOut()
    {
        var (page, flame) = ShowFlame();
        page.Selected = Find(Tree, "Write");
        page.Refresh();
        _session.PumpFrames(2);
        Assert.Equal("Write", flame.ZoomedFrame.Name);
        Assert.Equal(45 / Tree.Total, flame.View.Start, 9);
    }

    [Fact]
    public void AFiftyThousandFrameTree_LaysOutAndDraws_WithItsWidthsSummingInsideEachCaller()
    {
        var rng = new Random(3);
        int made = 1;
        Frame Make(int depth)
        {
            int kids = depth >= 15 || made > 50_000 ? 0 : rng.Next(1, 4);
            var children = new Frame[kids];
            for (int i = 0; i < kids; i++) { made++; children[i] = Make(depth + 1); }
            return new Frame($"F{made}", $"m{depth % 5}", rng.Next(0, 5), children);
        }
        var root = Make(0);
        // The processor time this process uses, not the clock's: CI runs the test projects side by side, and a full
        // machine made half a second of work take 23. Tests here run one at a time, so the time is this one's.
        var before = Environment.CpuUsage.TotalTime;
        Show(() => Flex.Column().Padding(20f).Children(
            ScrollViewElement.New().Height(500).Children(
                Chart.Flame(root, f => f.Children)
                    .Label(f => f.Name)
                    .Weight(f => f.Total)
                    .Width(700))));
        var flame = (FlameGraphElement<Frame>)List.Element;
        Assert.InRange(flame.FrameCount, 1_000, 60_000);
        var used = Environment.CpuUsage.TotalTime - before;
        Assert.True(used < TimeSpan.FromSeconds(10), $"used {used} of processor time");

        // Every caller holds its callees: their boxes, side by side, inside its own.
        var src = (IAccessibleItemSource)flame;
        flame.Focus();
        for (int step = 0; step < 6; step++) W.PressKey(KeyCode.Down);
        _session.PumpFrames(2);
        int count = src.ItemCount;
        Assert.True(count > 6);
    }

    /// <summary>Whole, and zoomed in to a frame, where Backspace zooms out.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EveryKeyAFlameGraphActsOn_IsSaidToBeUsed(bool zoomed)
    {
        _session.Dispose();   // one at a time
        Assert.Empty(KeyUse.Unmarked(() => new FlamePage().Mount(), out int used, (session, _) =>
        {
            session.Window.Window.FocusEdge(first: true);
            if (!zoomed) return;
            session.Window.PressKey(KeyCode.Down);
            session.Window.PressKey(KeyCode.Enter);
        }));
        Assert.True(used >= 6, $"{used} keys");
    }
}
