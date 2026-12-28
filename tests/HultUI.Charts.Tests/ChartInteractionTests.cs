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
/// The charts in a headless window (CHARTS.md §5, §6): points published to screen readers with
/// their labels and boxes, hover and its tooltip, click and Enter selecting, the arrow keys, group
/// headings in the measured height, a rebuild with fewer rows, and the sparkline's summary.
/// </summary>
public sealed class ChartInteractionTests : IDisposable
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private sealed record Bench(string Name, string Type, double Mean, double Error, double Alloc);

    private static readonly Bench[] Rows =
    [
        new("Parse", "Json", 1240, 30, 2048),
        new("Write", "Json", 850, 20, 1024),
        new("Hash", "Crypto", 3100, 90, 0),
    ];

    private sealed class Page : Component
    {
        public IReadOnlyList<Bench> Data = Rows;
        public Bench? Selected;
        public int Selections;
        public bool Groups;
        public bool Menu;

        public void Refresh() => MarkDirty();

        public override Element Build()
        {
            var bars = Chart.Bars(Data)
                .Label(b => b.Name)
                .Value(b => b.Mean, error: b => b.Error)
                .Axis(NumberAxis.Duration().Culture(Inv).Title("Mean"))
                .Selected(Selected)
                .OnSelect(b => { Selected = b; Selections++; MarkDirty(); });
            if (Groups) bars.Group(b => b.Type);
            if (Menu) bars.ContextMenu([new ContextMenuItem { Label = "Copy" }]);
            return Flex.Column().Padding(20f).Children(bars.Width(400));
        }
    }

    private readonly HeadlessSession _session = HeadlessSession.Create(600, 400);
    private readonly Page _page = new();

    public ChartInteractionTests()
    {
        AccessibilityClients.Force = true;
    }

    public void Dispose()
    {
        _session.Dispose();
        AccessibilityClients.Force = false;
    }

    private HeadlessWindow W => _session.Window;

    private void Show(Action<Page>? setup = null)
    {
        setup?.Invoke(_page);
        W.SetRoot(_page.Mount());
        _session.PumpFrames(2);
    }

    private HeadlessElement List => W.FindByRole(AccessibilityRole.List)!;
    private BarChartElement<Bench> Bars => (BarChartElement<Bench>)List.Element;

    private (float X, float Y) RowCentre(int row, float firstTop = 8)
    {
        var box = Bars.WindowContentBox;
        return (box.X + 200, box.Y + firstTop + row * 24 + 12);
    }

    [Fact]
    public void EveryBar_IsAListItem_NamedByItsLabelAndValue_WhereItsRowIs()
    {
        Show();
        var list = List;
        Assert.Equal(["Parse, 1.24 µs ± 0.03 µs", "Write, 850 ns ± 20 ns", "Hash, 3.10 µs ± 0.09 µs"],
            list.Node.Children.Select(c => c.Name ?? "").ToArray());
        Assert.Equal("3 bars, Mean", list.Node.Description);
        var box = Bars.WindowContentBox;
        var second = list.Node.Children[1].BoundingRect;
        Assert.Equal(box.X + 8, second.X, 2);
        Assert.Equal(box.Y + 8 + 24, second.Y, 2);
        Assert.Equal(400 - 16, second.Width, 2);
        Assert.Equal(24, second.Height, 2);
    }

    [Fact]
    public void AClick_SelectsItsBar_ThroughTheAppsCallback_AndReadersSeeItSelected()
    {
        Show();
        var (x, y) = RowCentre(1);
        W.Click(x, y);
        _session.PumpFrames(2);
        Assert.Equal(1, _page.Selections);
        Assert.Same(Rows[1], _page.Selected);
        Assert.True(List.Node.Children[1].IsSelected);
        Assert.NotEqual(true, List.Node.Children[0].IsSelected);
    }

    [Fact]
    public void Hover_HighlightsTheBarUnderThePointer_WithATooltip_AndLeavingTakesBoth()
    {
        Show();
        var (x, y) = RowCentre(0);
        W.MoveMouse(x, y);
        _session.PumpFrames(2);
        Assert.Equal(0, Bars.HoveredPoint);
        Assert.Equal("Parse, 1.24 µs ± 0.03 µs", Bars.TooltipLabel);
        (x, y) = RowCentre(2);
        W.MoveMouse(x, y);
        _session.PumpFrames(2);
        Assert.Equal(2, Bars.HoveredPoint);
        Assert.Equal(2, Bars.TooltipPoint);
        W.MoveMouse(5, 5);
        _session.PumpFrames(2);
        Assert.Equal(-1, Bars.HoveredPoint);
        Assert.Equal(-1, Bars.TooltipPoint);
    }

    /// <summary>The pointer opened it, so the chart has no focus and hears no key: the window closes it.</summary>
    [Fact]
    public void Escape_ClosesTheTooltip_WhereverTheFocusIs()
    {
        Show();
        var (x, y) = RowCentre(1);
        W.MoveMouse(x, y);
        _session.PumpFrames(2);
        Assert.Equal(1, Bars.TooltipPoint);
        W.PressKey(KeyCode.Escape);
        _session.PumpFrames(2);
        Assert.Equal(-1, Bars.TooltipPoint);
        Assert.Equal(1, Bars.HoveredPoint);
        Assert.Empty(W.OverlayContents);
        (x, y) = RowCentre(2);
        W.MoveMouse(x, y);
        _session.PumpFrames(2);
        Assert.Equal(2, Bars.TooltipPoint);
    }

    /// <summary>WCAG 1.4.13: a reader with a magnifier moves the pointer onto the tooltip to see all of it. It
    /// lies over the next bar, which must not take its place, also where it goes on past the chart.</summary>
    [Fact]
    public void ThePointerCanGoOntoTheTooltip_AndItStays()
    {
        Show();
        var (x, y) = RowCentre(1);
        W.MoveMouse(x, y);
        _session.PumpFrames(2);
        var tip = Assert.Single(W.OverlayContents).WindowBorderBox;
        // Along its own bar, and then down onto it.
        for (float at = x; at < tip.X + 10; at += 4) W.MoveMouse(at, y);
        for (float down = y; down < tip.Bottom - 1; down += 2)
        {
            W.MoveMouse(tip.X + 10, down);
            _session.PumpFrames(1);
            Assert.Equal(1, Bars.TooltipPoint);
        }
        W.MoveMouse(tip.Right - 2, tip.Bottom - 2);
        _session.PumpFrames(2);
        Assert.Equal((1, 1), (Bars.TooltipPoint, Bars.HoveredPoint));
        Assert.Equal(tip, Assert.Single(W.OverlayContents).WindowBorderBox);

        W.MoveMouse(tip.Right + 30, 5);
        _session.PumpFrames(2);
        Assert.Equal((-1, -1), (Bars.TooltipPoint, Bars.HoveredPoint));
        Assert.Empty(W.OverlayContents);
    }

    /// <summary>The tooltip holds the pointer that comes onto it, so it must not open in the way of one that goes
    /// down the bars: each bar shows its own.</summary>
    [Theory]
    [InlineData(20)]
    [InlineData(120)]
    [InlineData(200)]
    [InlineData(390)]
    public void APointerGoingDownTheBars_ShowsEachBarsTooltip(float across)
    {
        Show();
        float x = Bars.WindowContentBox.X + across, top = RowCentre(0).Y - 10;
        var shown = new List<int>();
        for (float y = top; y < top + 3 * 24 - 4; y += 3)
        {
            W.MoveMouse(x, y);
            _session.PumpFrames(1);
            if (shown.Count == 0 || shown[^1] != Bars.TooltipPoint) shown.Add(Bars.TooltipPoint);
        }
        Assert.Equal([0, 1, 2], shown);
    }

    /// <summary>A press goes through the tooltip to the bar under it, whose tooltip then shows.</summary>
    [Fact]
    public void AClickOnTheTooltip_IsForTheBarUnderIt()
    {
        Show();
        var (x, y) = RowCentre(0);
        W.MoveMouse(x, y);
        _session.PumpFrames(2);
        var tip = Assert.Single(W.OverlayContents).WindowBorderBox;
        W.MoveMouse(tip.X + 5, y);
        W.MoveMouse(tip.X + 5, RowCentre(1).Y);
        _session.PumpFrames(1);
        Assert.Equal(0, Bars.TooltipPoint);
        W.Click(tip.X + 5, RowCentre(1).Y);
        _session.PumpFrames(2);
        Assert.Same(Rows[1], _page.Selected);
        Assert.Equal(1, Bars.TooltipPoint);
    }

    private int Popups => W.OverlayContents.Count - (Bars.TooltipPoint >= 0 ? 1 : 0);

    /// <summary>The tooltip lay over the chart's menu, and the first Escape closed only the tooltip.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AMenuOnTheChart_ClosesTheTooltip_AndTakesTheFirstEscape(bool byKey)
    {
        Show(p => p.Menu = true);
        var (x, y) = RowCentre(1);
        if (byKey)
        {
            List.Focus();
            W.PressKey(KeyCode.Down);
        }
        else W.MoveMouse(x, y);
        _session.PumpFrames(2);
        Assert.Equal(1, Bars.TooltipPoint);

        if (byKey) W.PressKey(KeyCode.F10, KeyModifiers.Shift);
        else W.RightClick(x, y);
        _session.PumpFrames(2);
        Assert.Equal(1, Popups);
        Assert.Equal(-1, Bars.TooltipPoint);
        Assert.Single(W.OverlayContents);

        W.PressKey(KeyCode.Escape);
        _session.PumpFrames(2);
        Assert.Empty(W.OverlayContents);
    }

    /// <summary>The pointer goes on over the bars beside what is open: the bar is highlighted, with no
    /// tooltip to take the Escape. The next move over the same bar after the popup has closed shows it.</summary>
    [Theory]
    [InlineData("menu")]
    [InlineData("popover")]
    public void WhileAPopupOfTheChartIsOpen_NoTooltipOpens_AndThenItDoesAgain(string kind)
    {
        Show(p => p.Menu = true);
        var (x, y) = RowCentre(1);
        if (kind == "menu") W.RightClick(x, y);
        else new Popover(() => Flex.Column().Children(Button.New("Details"))).Toggle(Bars);
        _session.PumpFrames(2);
        Assert.Equal(1, Popups);

        (x, y) = RowCentre(0);
        W.MoveMouse(x - 100, y);
        _session.PumpFrames(2);
        Assert.Equal(0, Bars.HoveredPoint);
        Assert.Equal(-1, Bars.TooltipPoint);
        _page.Refresh();   // a rebuild with new data does not open it either
        _session.PumpFrames(2);
        Assert.Single(W.OverlayContents);

        W.PressKey(KeyCode.Escape);
        _session.PumpFrames(2);
        Assert.Empty(W.OverlayContents);
        W.MoveMouse(x - 98, y);
        _session.PumpFrames(2);
        Assert.Equal(0, Bars.TooltipPoint);
    }

    /// <summary>A popup that has nothing to do with the chart leaves the chart its tooltips.</summary>
    [Fact]
    public void APopoverOfAnotherControl_LeavesTheChartItsTooltip()
    {
        Show();
        W.SetRoot(Flex.Column().Children(_page.Mount(), Button.New("Other").AutomationId("other")));
        _session.PumpFrames(2);
        new Popover(() => Flex.Column().Children(Button.New("Details"))).Toggle(W.FindByAutomationId("other")!.Element);
        _session.PumpFrames(2);
        var (x, y) = RowCentre(0);
        W.MoveMouse(x, y);
        _session.PumpFrames(2);
        Assert.Equal(0, Bars.TooltipPoint);
    }

    [Fact]
    public void TheArrowKeys_MoveBetweenBars_HomeAndEndGoToTheEnds_AndEnterSelects()
    {
        Show();
        List.Focus();
        _session.PumpFrames(2);
        Assert.Equal(0, Bars.CurrentPoint);
        W.PressKey(KeyCode.Down);
        _session.PumpFrames(2);
        Assert.Equal(1, Bars.CurrentPoint);
        Assert.Equal(1, List.Node.CurrentItem);
        Assert.Equal("Write, 850 ns ± 20 ns", Bars.TooltipLabel);
        W.PressKey(KeyCode.End);
        _session.PumpFrames(2);
        Assert.Equal(2, Bars.CurrentPoint);
        W.PressKey(KeyCode.Down);
        _session.PumpFrames(2);
        Assert.Equal(2, Bars.CurrentPoint);
        W.PressKey(KeyCode.Home);
        W.PressKey(KeyCode.Down);
        W.PressKey(KeyCode.Enter);
        _session.PumpFrames(2);
        Assert.Equal(1, _page.Selections);
        Assert.Same(Rows[1], _page.Selected);
    }

    [Fact]
    public void GroupHeadings_TakeTheirSpace_InTheMeasuredHeightAndTheRowsBelow()
    {
        Show(p => p.Groups = true);
        // Padding 8 + 8, three bands of 24, two headings of 26, and the axis: ticks 11 × 1.9 and
        // a title 11 × 1.6.
        Assert.Equal(16 + 3 * 24 + 2 * 26 + 11 * 1.9f + 11 * 1.6f, Bars.Layout.Height, 2);
        var box = Bars.WindowContentBox;
        Assert.Equal(box.Y + 8 + 26, List.Node.Children[0].BoundingRect.Y, 2);
        Assert.Equal(box.Y + 8 + 26 + 2 * 24 + 26, List.Node.Children[2].BoundingRect.Y, 2);
        var (x, y) = RowCentre(0, firstTop: 8 + 26 + 2 * 24 + 26);
        W.Click(x, y);
        _session.PumpFrames(2);
        Assert.Same(Rows[2], _page.Selected);
    }

    [Fact]
    public void ARebuildWithFewerRows_KeepsTheKeyboardsPointInRange_AndReadersHearTheNewCount()
    {
        Show();
        List.Focus();
        W.PressKey(KeyCode.End);
        _session.PumpFrames(2);
        Assert.Equal(2, Bars.CurrentPoint);
        _page.Data = Rows[..2];
        _page.Refresh();
        _session.PumpFrames(2);
        Assert.Equal(1, Bars.CurrentPoint);
        Assert.Equal(2, List.Node.Children.Count);
        Assert.Equal("2 bars, Mean", List.Node.Description);
    }

    private sealed class LongPage : Component
    {
        public override Element Build()
        {
            var rows = Enumerable.Range(0, 40).Select(i => new Bench($"Case{i}", "All", 100 + i * 10, 0, 0)).ToArray();
            return ScrollView.Vertical().Height(200).Children(
                Chart.Bars(rows).Label(b => b.Name).Value(b => b.Mean).Axis(NumberAxis.Duration().Culture(Inv)).Width(400));
        }
    }

    [Fact]
    public void TheKeys_ScrollALongChartsCurrentBarIntoView()
    {
        W.SetRoot(new LongPage().Mount());
        _session.PumpFrames(2);
        var list = List;
        var view = (ScrollViewElement)list.Element.Parent!;
        list.Focus();
        W.PressKey(KeyCode.End);
        _session.PumpFrames(2);
        // The last band's bottom, 8 + 40 × 24, sits at the viewport's bottom.
        Assert.Equal(8 + 40 * 24 - 200, view.ScrollOffsetY, 1);
        W.PressKey(KeyCode.Home);
        _session.PumpFrames(2);
        Assert.Equal(8, view.ScrollOffsetY, 1);
    }

    // ── Diverging bars ──

    private sealed record Ratio(string Name, double Value, Change Change);

    private sealed class ComparePage : Component
    {
        public override Element Build() =>
            Flex.Column().Padding(20f).Children(
                Chart.Bars<Ratio>([new("Parse", 0.8, Change.Faster), new("Write", 1.02, Change.None), new("Hash", 1.5, Change.Slower)])
                    .Label(r => r.Name)
                    .Value(r => r.Value)
                    .Baseline(1)
                    .Axis(NumberAxis.Ratio().Culture(Inv))
                    .Mark(r => r.Change)
                    .Width(400));
    }

    [Fact]
    public void ComparedBars_SayWhichWayTheyMoved()
    {
        W.SetRoot(new ComparePage().Mount());
        _session.PumpFrames(2);
        Assert.Equal(["Parse, 0.800×, faster", "Write, 1.02×", "Hash, 1.50×, slower"],
            List.Node.Children.Select(c => c.Name ?? "").ToArray());
    }

    private sealed class LogPage : Component
    {
        public override Element Build()
        {
            Bench[] rows =
            [
                new("Idle", "All", 200, 400, 0),
                new("Frame", "All", 36e6, 0, 24e6),
                new("Empty", "All", 0, 0, 205),
            ];
            return Flex.Column().Padding(20f).Children(
                Chart.Bars(rows).Label(b => b.Name).Value(b => b.Mean, error: b => b.Error)
                    .Axis(NumberAxis.Duration().Culture(Inv).Logarithmic())
                    .Value2(b => b.Alloc, NumberAxis.Bytes().Culture(Inv).Logarithmic())
                    .Width(500));
        }
    }

    [Fact]
    public void OnALogAxis_ZeroAndAnErrorBarPastZero_DoNotPullTheAxisDown()
    {
        // 200 ns with an error of 400 ns, beside 36 ms: the axis starts at the decade under
        // 200 ns, not at a thousandth of 36 ms (36 µs), where the 200 ns bar would vanish. A zero
        // allocation is drawn empty and leaves the second axis at the smallest one there is.
        W.SetRoot(new LogPage().Mount());
        _session.PumpFrames(2);
        Assert.True(Bars.Scale!.IsLog);
        Assert.Equal(100, Bars.Scale.Min, 6);
        Assert.Equal(1e8, Bars.Scale.Max, 6);
        Assert.Equal(100, Bars.Scale2!.Min, 6);
    }

    // ── Lines ──

    private sealed record Run(DateTime When, double Mean);

    private sealed class HistoryPage : Component
    {
        public override Element Build()
        {
            var t0 = new DateTime(2026, 12, 19, 10, 0, 0, DateTimeKind.Utc);
            Run[] a = [new(t0, 1310), new(t0.AddHours(1), 1280), new(t0.AddHours(2), 1240)];
            Run[] b = [new(t0, 900), new(t0.AddHours(2), 950)];
            return Flex.Column().Padding(20f).Children(
                Chart.Line(a)
                    .SeriesName("Parse")
                    .Series("Write", b)
                    .X(r => r.When, TimeAxis.Auto().InZone(TimeZoneInfo.Utc).Culture(Inv))
                    .Y(r => r.Mean, NumberAxis.Duration().Culture(Inv).Title("Mean"))
                    .ShowPoints()
                    .Size(400, 220));
        }
    }

    [Fact]
    public void ALineChart_PublishesItsPointsBySeries_AndTheArrowsWalkAlongAndAcross()
    {
        W.SetRoot(new HistoryPage().Mount());
        _session.PumpFrames(2);
        var list = List;
        Assert.Equal(
            ["Parse, 12/19/2026 10:00, 1.31 µs", "Parse, 12/19/2026 11:00, 1.28 µs", "Parse, 12/19/2026 12:00, 1.24 µs",
             "Write, 12/19/2026 10:00, 900 ns", "Write, 12/19/2026 12:00, 950 ns"],
            list.Node.Children.Select(c => c.Name ?? "").ToArray());
        Assert.Equal("5 points in 2 series, Mean", list.Node.Description);

        var line = (LineChartElement<Run>)list.Element;
        list.Focus();
        W.PressKey(KeyCode.Right);
        W.PressKey(KeyCode.Right);
        _session.PumpFrames(2);
        Assert.Equal(2, line.CurrentPoint);
        W.PressKey(KeyCode.Down);   // to Write at the nearest time: 12:00
        _session.PumpFrames(2);
        Assert.Equal(4, line.CurrentPoint);
        W.PressKey(KeyCode.Left);
        _session.PumpFrames(2);
        Assert.Equal(3, line.CurrentPoint);

        // Later points sit further right; a smaller mean sits lower.
        var items = list.Node.Children;
        Assert.True(items[1].BoundingRect.X > items[0].BoundingRect.X);
        Assert.True(items[3].BoundingRect.Y > items[0].BoundingRect.Y);
    }

    // ── Sparkline ──

    private sealed class RowPage : Component
    {
        public override Element Build() =>
            Flex.Column().Padding(20f).Children(
                Chart.Sparkline<Run>([new(default, 1310), new(default, 1200), new(default, 1240)], r => r.Mean)
                    .Axis(NumberAxis.Duration().Culture(Inv))
                    .Noun("runs")
                    .Size(80, 18));
    }

    [Fact]
    public void ASparkline_IsOnePicture_NamedByASummary()
    {
        W.SetRoot(new RowPage().Mount());
        _session.PumpFrames(2);
        var image = W.FindByRole(AccessibilityRole.Image)!;
        Assert.Equal("3 runs, from 1.31 µs to 1.24 µs, lowest 1.20 µs, highest 1.31 µs", image.Name);
        Assert.False(image.Element.IsFocusable);
    }

    /// <summary>A game round the chart leaves alone the keys the chart acts on (docs/design/HOST-INPUT.md), the
    /// first, which opens the tooltip, and the next, which move it.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EveryKeyAChartActsOn_IsSaidToBeUsed(bool onAPoint)
    {
        _session.Dispose();   // one at a time
        Assert.Empty(KeyUse.Unmarked(() => new Page().Mount(), out int used, (session, _) =>
        {
            session.Window.Window.FocusEdge(first: true);
            if (onAPoint) session.Window.PressKey(KeyCode.Down);
        }));
        Assert.True(used >= 6, $"{used} keys");   // the arrows, Home, End, Enter, Space
    }
}
