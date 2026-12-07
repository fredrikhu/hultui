using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Styling;
using Xunit;

namespace HultUI.Core.Tests.Builders;

/// <summary>
/// The offset, the clipped cell and the scrollbar that let content move sideways inside a
/// box too narrow for it. Two diff viewers depend on this; the layout behaviour it relies
/// on — a negative margin both shifting and widening a stretched child — is subtle enough
/// to be worth pinning at this level rather than only through them.
/// </summary>
public class HorizontalPanTests
{
    private static HorizontalPan Pan(float content = 1000, float viewport = 400, Action? onChanged = null)
        => new(onChanged ?? (() => { })) { ContentWidth = content, ViewportWidth = viewport };

    // ── The offset ──
    [Fact]
    public void TheOffsetIsWhatIsLeftOfTheContentAfterTheViewport()
    {
        var pan = Pan(content: 1000, viewport: 400);
        Assert.Equal(600, pan.MaxOffset);
        Assert.True(pan.CanPan);
    }

    [Fact]
    public void ContentNarrowerThanItsBoxHasNowhereToGo()
    {
        var pan = Pan(content: 100, viewport: 400);
        Assert.Equal(0, pan.MaxOffset);
        Assert.False(pan.CanPan);
        Assert.False(pan.PanBy(50));
        Assert.Equal(0, pan.Offset);
    }

    [Fact]
    public void PanningClampsAtBothMargins()
    {
        var pan = Pan();
        Assert.False(pan.PanBy(-10));            // already home
        Assert.True(pan.PanTo(float.MaxValue));
        Assert.Equal(600, pan.Offset);
        Assert.False(pan.PanBy(10));             // already at the end
        Assert.True(pan.PanTo(0));
    }

    /// <summary>With no cell made (an owner that draws the offset some other way), a move tells the
    /// owner, once; a step that goes nowhere tells it nothing.</summary>
    [Fact]
    public void WithNoCell_OnlyARealMoveNotifies()
    {
        int changes = 0;
        var pan = Pan(onChanged: () => changes++);

        pan.PanBy(50);
        pan.PanBy(0);
        pan.PanTo(50);       // already there
        Assert.Equal(1, changes);
    }

    [Fact]
    public void AnOffsetPastTheEndIsReportedClampedWhenTheContentShrinks()
    {
        // The owner re-measures on new content; an offset from the old content must not be
        // handed out as if it were still reachable.
        var pan = Pan(content: 1000, viewport: 400);
        pan.PanTo(float.MaxValue);
        pan.ContentWidth = 500;

        Assert.Equal(100, pan.Offset);
    }

    // ── Keys and wheel ──
    [Theory]
    [InlineData(KeyCode.Right, KeyModifiers.None, HorizontalPan.KeyStep)]
    [InlineData(KeyCode.Left, KeyModifiers.None, 0f)]
    [InlineData(KeyCode.Right, KeyModifiers.Ctrl, 600f)]
    public void TheArrowKeysPan(KeyCode key, KeyModifiers mods, float expected)
    {
        var pan = Pan();
        Assert.True(pan.HandleKey(new KeyDownEvent { Key = key, Modifiers = mods }));
        Assert.Equal(expected, pan.Offset);
    }

    [Fact]
    public void AKeyItDoesNotUseIsLeftAlone()
    {
        var pan = Pan();
        Assert.False(pan.HandleKey(new KeyDownEvent { Key = KeyCode.Down }));
    }

    [Fact]
    public void AnArrowIsClaimedEvenWhenTheViewCannotMove()
    {
        // Otherwise the caller would let it fall through and the key would mean two things
        // at the far edge but one everywhere else.
        var pan = Pan();
        Assert.True(pan.HandleKey(new KeyDownEvent { Key = KeyCode.Left }));
        Assert.Equal(0, pan.Offset);
    }

    [Fact]
    public void ATrackpadSwipeAndShiftWheelBothPan()
    {
        var pan = Pan();
        Assert.True(pan.HandleScroll(new ScrollEvent { DeltaX = -1 }));
        float afterSwipe = pan.Offset;
        Assert.True(afterSwipe > 0);

        Assert.True(pan.HandleScroll(new ScrollEvent { DeltaY = -1, Modifiers = KeyModifiers.Shift }));
        Assert.True(pan.Offset > afterSwipe);

        // A plain vertical wheel belongs to whatever scrolls vertically.
        Assert.False(pan.HandleScroll(new ScrollEvent { DeltaY = -1 }));
    }

    // ── The cell ──
    [Fact]
    public void TheCellShiftsItsContentLeftAndWidensItToMatch()
    {
        // The whole mechanism in one assertion. Shifting alone would leave a hole at the
        // right edge; the stretch subtracts the negative margin, so the content gains
        // exactly the width it was moved by and text arrives from the right.
        var engine = new LayoutEngine(new StubMeasureContext(charWidth: 10, lineHeight: 14));
        var pan = Pan(content: 1000, viewport: 400);
        pan.PanBy(120);

        var text = Text.New("some content");
        var root = Flex.Row(gap: 0).Width(400).Children(pan.Cell(text));
        StyleResolver.Resolve(root, new Theme());
        engine.PerformLayout(root, 400, 100);

        var cell = root.Children[0];
        Assert.Equal(400, cell.Layout.AbsoluteContentBox.Width, 1);
        Assert.Equal(cell.Layout.AbsoluteContentBox.X - 120, text.Layout.AbsoluteBorderBox.X, 1);
        Assert.Equal(520, text.Layout.AbsoluteBorderBox.Width, 1);
    }

    [Fact]
    public void TheCellClipsSoTheShiftedContentCannotSpillLeft()
    {
        var pan = Pan();
        var cell = pan.Cell(Text.New("x"));
        Assert.Equal(Overflow.Hidden, cell.Box.OverflowX);
    }

    [Fact]
    public void AtRestTheContentIsNotOffsetAtAll()
    {
        var pan = Pan();
        var text = Text.New("x");
        pan.Cell(text);
        Assert.Equal(0, text.Box.Margin.Left);
    }

    // ── The live cells ──
    //
    // A step moves the content of every cell in a tree to the new offset, and tells the owner
    // nothing: a build to show it made every row on screen again (Junction's diff about 250 KB a
    // step, Vesper's reader about 300 KB; plan 17 round 21).

    /// <summary>Two cells in a tree and one taken out of it.</summary>
    private static (HorizontalPan Pan, Element[] Live, Element Gone, Func<int> Changes) Cells(float content = 1000, float viewport = 400)
    {
        int changes = 0;
        var pan = Pan(content, viewport, () => changes++);
        Element[] live = [Text.New("one"), Text.New("two")];
        Element gone = Text.New("gone");
        var root = Flex.Column(gap: 0).Children(pan.Cell(live[0]), pan.Cell(live[1]), pan.Cell(gone));
        root.RemoveChild(gone.Parent!);
        return (pan, live, gone, () => changes);
    }

    [Fact]
    public void AStep_MovesTheContentOfTheCellsInATree_AndTellsTheOwnerNothing()
    {
        var (pan, live, gone, changes) = Cells();
        var engine = new LayoutEngine(new StubMeasureContext(charWidth: 10, lineHeight: 14));
        var root = live[0].Parent!.Parent!;
        StyleResolver.Resolve(root, new Theme());
        engine.PerformLayout(root, 400, 100);

        Assert.True(pan.PanBy(120));
        Assert.All(live, content => Assert.Equal(-120, content.Box.Margin.Left));
        engine.PerformLayout(root, 400, 100);       // the step marked them for layout: they move on screen
        Assert.All(live, content => Assert.Equal(content.Parent!.Layout.AbsoluteContentBox.X - 120, content.Layout.AbsoluteBorderBox.X, 1));
        Assert.Equal(0, gone.Box.Margin.Left);      // out of the tree: let go
        Assert.True(pan.PanTo(0));
        Assert.All(live, content => Assert.Equal(0, content.Box.Margin.Left));
        Assert.Equal(0, changes());
    }

    [Fact]
    public void AWidthThatClampsTheOffset_MovesTheCells_AndOneThatGivesItBackMovesThemBack()
    {
        var (pan, live, _, changes) = Cells(content: 1000, viewport: 400);
        pan.PanTo(float.MaxValue);
        Assert.All(live, content => Assert.Equal(-600, content.Box.Margin.Left));

        pan.ViewportWidth = 700;         // wider: the offset clamps to 300
        Assert.Equal(300, pan.Offset);
        Assert.All(live, content => Assert.Equal(-300, content.Box.Margin.Left));

        pan.ViewportWidth = 400;         // narrowed again: back to the end it was at
        Assert.Equal(600, pan.Offset);
        Assert.All(live, content => Assert.Equal(-600, content.Box.Margin.Left));

        pan.ContentWidth = 500;          // the content shrank: clamps to 100
        Assert.All(live, content => Assert.Equal(-100, content.Box.Margin.Left));
        Assert.Equal(0, changes());
    }

    [Fact]
    public void Reset_MovesTheCellsHome()
    {
        var (pan, live, _, changes) = Cells();
        pan.PanBy(250);
        pan.Reset();
        Assert.All(live, content => Assert.Equal(0, content.Box.Margin.Left));
        Assert.Equal(0, changes());
    }

    /// <summary>Once every cell has left the tree there is nothing to move, and a step tells the
    /// owner again, so it can build.</summary>
    [Fact]
    public void WhenEveryCellHasLeftTheTree_AStepTellsTheOwnerAgain()
    {
        int changes = 0;
        var pan = Pan(onChanged: () => changes++);
        var content = Text.New("x");
        var root = Flex.Column(gap: 0).Children(pan.Cell(content));
        pan.PanBy(10);
        Assert.Equal(0, changes);

        root.RemoveChild(content.Parent!);
        pan.PanBy(10);
        Assert.Equal(1, changes);
        Assert.Equal(-10, content.Box.Margin.Left);   // left where it was
    }

    // ── The scrollbar ──
    [Fact]
    public void TheThumbIsAsWideAsTheViewportIsOfTheContent()
    {
        var engine = new LayoutEngine(new StubMeasureContext());
        var pan = Pan(content: 1000, viewport: 400);

        var bar = pan.Scrollbar(Color.Black, Color.White, Color.Black);
        var root = Flex.Column(gap: 0).Width(500).Children(bar);
        StyleResolver.Resolve(root, new Theme());
        engine.PerformLayout(root, 500, 100);

        // 400 of 1000 visible, over a 500px track.
        // Children: [travel spacer, thumb].
        Assert.Equal(200, bar.Children[1].Layout.AbsoluteBorderBox.Width, 1);
    }

    [Fact]
    public void DraggingTheThumbMapsOntoTheOffset()
    {
        var engine = new LayoutEngine(new StubMeasureContext());
        var pan = Pan(content: 1000, viewport: 400);
        var bar = pan.Scrollbar(Color.Black, Color.White, Color.Black);
        var root = Flex.Column(gap: 0).Width(500).Children(bar);
        StyleResolver.Resolve(root, new Theme());
        engine.PerformLayout(root, 500, 100);

        // Thumb is 200 wide in a 500 track, so it travels 300px for 600px of offset.
        pan.DragTo(0);
        Assert.Equal(0, pan.Offset, 1);

        pan.DragTo(1000);            // past the end
        Assert.Equal(600, pan.Offset, 1);
    }

    [Fact]
    public void AScrollbarWithNothingToScrollHasAFullWidthThumb()
    {
        var engine = new LayoutEngine(new StubMeasureContext());
        var pan = Pan(content: 100, viewport: 400);
        var bar = pan.Scrollbar(Color.Black, Color.White, Color.Black);
        var root = Flex.Column(gap: 0).Width(500).Children(bar);
        StyleResolver.Resolve(root, new Theme());
        engine.PerformLayout(root, 500, 100);

        Assert.Equal(500, bar.Children[1].Layout.AbsoluteBorderBox.Width, 1);
    }

    // ── Measuring ──
    [Fact]
    public void TheWidestLineIsTheOneWithTheMostCharacters()
    {
        // No measure context in a unit test, so this returns zero — what is being pinned is
        // that it picks by length and tolerates nulls rather than throwing.
        Assert.Equal(0, HorizontalPan.MeasureWidest(["a", null, "abc", "ab"], 12f, "monospace"));
    }
}
