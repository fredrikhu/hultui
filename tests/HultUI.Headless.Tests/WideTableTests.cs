using HultUI.Core.Builders;
using HultUI.Core.Components;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Reactivity;
using Xunit;
using TextB = HultUI.Core.Builders.Text;

namespace HultUI.Headless.Tests;

/// <summary>
/// A table whose rows are wider than the list, with the list's own header: a frozen leading column
/// (<c>.Sticky(top: null, left: 0)</c> in each row and in the header) that takes the list's tint
/// under the pointer and its selection; the keys that move the rows across
/// (<see cref="VirtualListElement{T}.SidewaysKeys"/>); a finger that moves them across when asked
/// (<see cref="VirtualListElement{T}.PansSideways"/>), one way a swipe; and the header in step after
/// a column changes at the far end, a rebuild and a resize.
/// </summary>
public class WideTableTests
{
    private const float HeaderHeight = 30f, RowHeight = 40f, Frozen = 120f;
    private static readonly Color White = new(255, 255, 255), Red = new(255, 0, 0), Gray = new(128, 128, 128);
    private static readonly RowHighlight Chosen = new(new Color(0, 0, 255, 128));
    private static readonly Color HoverTint = new(0, 160, 0, 128);

    /// <summary>A row: the frozen block (white, <see cref="Frozen"/> wide), then a red cell from 300
    /// to 400 across, the rest empty.</summary>
    private static BoxElement Row(float height, Color frozen) =>
        Flex.Row().Height(height).Children(
            Box.New().Sticky(top: null, left: 0).Width(Frozen).Height(height).Background(frozen),
            Box.New().Width(300 - Frozen).Height(height),
            Box.New().Width(100f).Height(height).Background(Red));

    private static VirtualListElement<string> Table(float rowWidth = 900) =>
        VirtualListElement<string>.New()
            .ItemHeight(RowHeight)
            .Items(Enumerable.Range(0, 100).Select(i => $"item {i}").ToList())
            .RenderWith(_ => Row(RowHeight, White))
            .RowWidth(rowWidth)
            .Header(Row(HeaderHeight, Gray));

    private static HeadlessSession Mount(VirtualListElement<string> list)
    {
        var session = HeadlessSession.Create(400, 300);
        session.Window.SetRoot(Flex.Column().FlexGrow(1).Background(White).Children(list.FlexGrow(1)));
        session.PumpFrames(2);
        return session;
    }

    private static Color PixelAt(HeadlessSession session, float x, float y)
    {
        using var image = session.Window.CapturePixels();
        using var bitmap = SkiaSharp.SKBitmap.FromImage(image);
        var c = bitmap.GetPixel((int)x, (int)y);
        return new Color(c.Red, c.Green, c.Blue);
    }

    /// <summary>The middle of row <paramref name="index"/> down the window, the list at its top.</summary>
    private static float RowY(VirtualListElement<string> list, int index) =>
        list.WindowContentBox.Y + HeaderHeight + index * RowHeight + RowHeight / 2;

    /// <summary>The header stands where the list's offset says: at the viewport's top, moved left by
    /// the offset across.</summary>
    private static void AssertInStep(VirtualListElement<string> list)
    {
        var view = list.ScreenContentBox;
        var header = list.Header!.ScreenBorderBox;
        Assert.Equal(view.X - list.ScrollOffsetX, header.X, 0.01f);
        Assert.Equal(view.Y, header.Y, 0.01f);
    }

    // ──── A frozen column (finding 31) ────

    [Fact]
    public void AFrozenColumn_StaysAtTheLeftInTheRowsAndTheHeader_OverTheCellsScrolledUnderIt()
    {
        var list = Table();
        using var session = Mount(list);
        list.ScrollOffsetX = 300;   // the red cells, 300 to 400 across, are under the frozen ones
        session.PumpFrames(2);
        var view = list.WindowContentBox;

        Assert.Equal(White, PixelAt(session, view.X + 50, RowY(list, 0)));
        Assert.Equal(Gray, PixelAt(session, view.X + 50, view.Y + HeaderHeight / 2));
        AssertInStep(list);
        Assert.Equal(list.ScreenContentBox.X, list.Header!.Children[0].ScreenBorderBox.X, 0.01f);
    }

    [Fact]
    public void TheSelection_ReachesTheFrozenColumn_AsItIsOnTheRestOfTheRow()
    {
        var list = Table().SelectionHighlight(Chosen).SelectedIndex(1);
        using var session = Mount(list);
        list.ScrollOffsetX = 300;
        session.PumpFrames(2);
        var view = list.WindowContentBox;

        var frozen = PixelAt(session, view.X + 50, RowY(list, 1));
        Assert.NotEqual(White, frozen);
        Assert.Equal(PixelAt(session, view.X + 250, RowY(list, 1)), frozen);
        // Another row's frozen cell takes none.
        Assert.Equal(White, PixelAt(session, view.X + 50, RowY(list, 2)));
    }

    [Fact]
    public void TheTintUnderThePointer_ReachesTheFrozenColumn_FromTheScrolledPartOfTheRow()
    {
        var list = Table().SelectionHighlight(Chosen).SelectedIndex(1).HoverHighlight(HoverTint);
        using var session = Mount(list);
        list.ScrollOffsetX = 300;
        session.PumpFrames(2);
        var view = list.WindowContentBox;

        session.Window.MoveMouse(view.X + 250, RowY(list, 2));
        session.PumpFrame();

        var frozen = PixelAt(session, view.X + 50, RowY(list, 2));
        Assert.NotEqual(White, frozen);
        Assert.Equal(PixelAt(session, view.X + 250, RowY(list, 2)), frozen);
        Assert.NotEqual(PixelAt(session, view.X + 50, RowY(list, 1)), frozen);   // the selection's
        Assert.Equal(White, PixelAt(session, view.X + 50, RowY(list, 3)));
    }

    // ──── Keys ────

    [Theory]
    [InlineData(SidewaysKeys.ShiftArrows, KeyModifiers.Shift, KeyModifiers.None)]
    [InlineData(SidewaysKeys.Arrows, KeyModifiers.None, KeyModifiers.Shift)]
    public void TheChosenKeys_MoveTheRowsAndTheHeaderAcross_AndAKeyThatMovesNothingGoesOn(
        SidewaysKeys keys, KeyModifiers chosen, KeyModifiers other)
    {
        var list = Table().SidewaysKeys(keys);
        var passed = new List<(KeyCode, KeyModifiers)>();
        using var session = HeadlessSession.Create(400, 300);
        session.Window.SetRoot(Flex.Column().FlexGrow(1).Children(list.FlexGrow(1))
            .OnKeyDown(e => passed.Add((e.Key, e.Modifiers & KeyModifiers.Shift))));
        session.PumpFrames(2);
        // The focus in the header: the key comes up through the list.
        var cell = list.Header!.Children[0];
        cell.IsFocusable = true;
        cell.Focus();
        session.PumpFrame();

        session.Window.PressKey(KeyCode.Right, other);
        session.PumpFrame();
        Assert.Equal(0, list.ScrollOffsetX);
        Assert.Equal([(KeyCode.Right, other)], passed);

        session.Window.PressKey(KeyCode.Right, chosen);
        session.PumpFrame();
        Assert.Equal(list.ScrollSpeed, list.ScrollOffsetX);
        Assert.Equal(0, list.ScrollOffsetY);
        AssertInStep(list);

        session.Window.PressKey(KeyCode.Left, chosen);
        session.PumpFrame();
        Assert.Equal(0, list.ScrollOffsetX);
        // At the left end already: it goes on.
        session.Window.PressKey(KeyCode.Left, chosen);
        session.PumpFrame();
        Assert.Equal(0, list.ScrollOffsetX);
        Assert.Equal([(KeyCode.Right, other), (KeyCode.Left, chosen)], passed);
    }

    // ──── A finger ────

    /// <summary>A finger drags from <paramref name="from"/> to <paramref name="to"/> in 10 DIP steps a
    /// frame apart, rests 100 ms (so no fling), and lifts.</summary>
    private static void Drag(HeadlessSession session, Point from, Point to)
    {
        var w = session.Window;
        w.TouchDown(0, from.X, from.Y);
        float length = MathF.Sqrt((to.X - from.X) * (to.X - from.X) + (to.Y - from.Y) * (to.Y - from.Y));
        int steps = Math.Max(1, (int)MathF.Round(length / 10));
        for (int i = 1; i <= steps; i++)
        {
            session.PumpFrame();
            float t = i / (float)steps;
            w.TouchMove(0, from.X + (to.X - from.X) * t, from.Y + (to.Y - from.Y) * t);
        }
        session.PumpFrame(TimeSpan.FromMilliseconds(100));
        w.TouchUp(0);
        session.PumpFrame();
    }

    [Fact]
    public void AFinger_LeavesWideRowsWhereTheyAreAcross_UntilTheListPansSideways()
    {
        var list = Table();
        using var session = Mount(list);

        Drag(session, new Point(300, 150), new Point(100, 150));
        Assert.Equal(0, list.ScrollOffsetX);

        list.PansSideways = true;
        Drag(session, new Point(300, 150), new Point(100, 150));
        Assert.Equal(200 - PointerState.TouchSlop, list.ScrollOffsetX, 0.5f);
        Assert.Equal(0, list.ScrollOffsetY);
        AssertInStep(list);
    }

    [Fact]
    public void ASwipeDownATable_DoesNotDriftAcross_WhereAViewThatScrollsBothWaysFollowsTheFinger()
    {
        var table = Table().PansSideways();
        using (var session = Mount(table))
        {
            Drag(session, new Point(240, 250), new Point(200, 100));
            Assert.Equal(150 - PointerState.TouchSlop, table.ScrollOffsetY, 0.5f);
            Assert.Equal(0, table.ScrollOffsetX);
            AssertInStep(table);
        }

        // Overflow across that is Scroll: a two-way view, as it was.
        var twoWay = Table();
        twoWay.Box.OverflowX = Overflow.Scroll;
        using (var session = Mount(twoWay))
        {
            Drag(session, new Point(240, 250), new Point(200, 100));
            Assert.Equal(150 - PointerState.TouchSlop, twoWay.ScrollOffsetY, 0.5f);
            // Across too, less what the slop took of the claiming move: 2.5 of a 9.4 step down.
            Assert.InRange(twoWay.ScrollOffsetX, 35f, 40f);
        }
    }

    [Fact]
    public void AListInColumns_PansSideways()
    {
        var list = VirtualListElement<string>.New()
            .ItemHeight(30)
            .Items(Enumerable.Range(0, 200).Select(i => $"item {i}").ToList())
            .RenderWith(t => Flex.Row().Children(TextB.New(t)))
            .Flow(ListFlow.Columns, 150f);
        using var session = Mount(list);

        Drag(session, new Point(300, 150), new Point(100, 150));

        Assert.Equal(200 - PointerState.TouchSlop, list.ScrollOffsetX, 0.5f);
    }

    // ──── The header in step (the note's checks) ────

    /// <summary>A table built from <see cref="Width"/>, the columns' sum, and <see cref="Label"/>.</summary>
    private sealed class Rebuilt : Component
    {
        public readonly Signal<float> Width = new(900f);
        public readonly Signal<string> Label = new("item");

        public override Element Build() =>
            VirtualListElement<string>.New()
                .ItemHeight(RowHeight)
                .Items(Enumerable.Range(0, 100).Select(i => $"{Label.Value} {i}").ToList())
                .RenderWith(_ => Row(RowHeight, White))
                .RowWidth(Width.Value)
                .Header(Row(HeaderHeight, Gray))
                .FlexGrow(1);
    }

    private static VirtualListElement<string> ListIn(Element root) => Find(root)!;

    private static VirtualListElement<string>? Find(Element e)
    {
        if (e is VirtualListElement<string> list) return list;
        foreach (var child in e.Children)
            if (Find(child) is { } found) return found;
        return null;
    }

    private static (HeadlessSession, Rebuilt, Element) MountRebuilt()
    {
        var session = HeadlessSession.Create(400, 300);
        var table = new Rebuilt();
        var root = Flex.Column().FlexGrow(1).Children(table.Mount());
        session.Window.SetRoot(root);
        session.PumpFrames(2);
        return (session, table, root);
    }

    /// <summary>Scrolled to the far end across, and down a little.</summary>
    private static void ToTheFarEnd(HeadlessSession session, VirtualListElement<string> list)
    {
        list.ScrollOffsetX = 10_000;
        list.ScrollOffsetY = 200;
        session.PumpFrames(2);
    }

    /// <summary>Where the offset across stops now: the far end.</summary>
    private static float FarEnd(HeadlessSession session, VirtualListElement<string> list)
    {
        float was = list.ScrollOffsetX;
        list.ScrollOffsetX = 10_000;
        session.PumpFrame();
        float end = list.ScrollOffsetX;
        list.ScrollOffsetX = was;
        session.PumpFrame();
        return end;
    }

    [Fact]
    public void AColumnHiddenAtTheFarEnd_PullsTheRowsAndTheHeaderBackTogether()
    {
        var (session, table, root) = MountRebuilt();
        using var _s = session;
        var list = ListIn(root);
        ToTheFarEnd(session, list);
        float before = list.ScrollOffsetX;

        table.Width.Value = 600f;
        session.PumpFrames(2);

        list = ListIn(root);
        Assert.True(list.ScrollOffsetX < before);
        Assert.Equal(FarEnd(session, list), list.ScrollOffsetX, 0.01f);
        Assert.Equal(200, list.ScrollOffsetY);
        AssertInStep(list);
    }

    [Fact]
    public void AColumnWidenedAtTheFarEnd_LeavesTheOffset_AndTheHeaderInStep()
    {
        var (session, table, root) = MountRebuilt();
        using var _s = session;
        var list = ListIn(root);
        ToTheFarEnd(session, list);
        float before = list.ScrollOffsetX;

        table.Width.Value = 1100f;
        session.PumpFrames(2);

        list = ListIn(root);
        Assert.Equal(before, list.ScrollOffsetX, 0.01f);
        AssertInStep(list);
    }

    [Fact]
    public void ARebuildMidScroll_KeepsBothOffsets_AndTheHeaderInStep()
    {
        var (session, table, root) = MountRebuilt();
        using var _s = session;
        var list = ListIn(root);
        list.ScrollOffsetX = 150;
        list.ScrollOffsetY = 200;
        session.PumpFrames(2);

        table.Label.Value = "row";
        session.PumpFrames(2);

        list = ListIn(root);
        Assert.Equal(150, list.ScrollOffsetX);
        Assert.Equal(200, list.ScrollOffsetY);
        AssertInStep(list);
    }

    [Fact]
    public void AWiderWindowThanTheOffsetLeavesRoomFor_PullsTheRowsAndTheHeaderBackTogether()
    {
        var list = Table();
        using var session = Mount(list);
        ToTheFarEnd(session, list);
        float before = list.ScrollOffsetX;

        session.Window.SetClientSize(700, 300);
        session.PumpFrames(2);

        Assert.True(list.ScrollOffsetX < before);
        Assert.Equal(FarEnd(session, list), list.ScrollOffsetX, 0.01f);
        AssertInStep(list);

        session.Window.SetClientSize(300, 300);
        session.PumpFrames(2);
        AssertInStep(list);
    }
}
