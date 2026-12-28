using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Rendering;
using HultUI.Core.Styling;
using Xunit;

namespace HultUI.Core.Tests.Builders;

/// <summary>
/// The offset, the clipped cell and the scrollbar that let content move sideways inside a
/// box too narrow for it. Two diff viewers depend on this; the layout behaviour it relies
/// on — negative margins shifting a stretched child and setting its width — is subtle enough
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
    [Theory]
    [InlineData(0f)]
    [InlineData(120f)]
    [InlineData(600f)]
    public void TheCellShiftsItsContentLeft_AndKeepsItAsWideAsTheCellPlusMaxOffset(float offset)
    {
        // The whole mechanism in one place. Shifting alone would leave a hole at the right
        // edge; the stretch subtracts both margins, left −offset and right offset − MaxOffset,
        // so the content is the cell's 400 plus the 600 there is to pan at every offset: text
        // arrives from the right, and a step changes no width (plan 17 round 22; the content
        // was 400 + offset, so every step laid its text out again).
        var engine = new LayoutEngine(new StubMeasureContext(charWidth: 10, lineHeight: 14));
        var pan = Pan(content: 1000, viewport: 400);
        pan.PanTo(offset);

        var text = Text.New("some content");
        var root = Flex.Row(gap: 0).Width(400).Children(pan.Cell(text));
        StyleResolver.Resolve(root, new Theme());
        engine.PerformLayout(root, 400, 100);

        var cell = root.Children[0];
        Assert.Equal((-offset, offset - 600), (text.Box.Margin.Left, text.Box.Margin.Right));
        Assert.Equal(400, cell.Layout.AbsoluteContentBox.Width, 1);
        Assert.Equal(cell.Layout.AbsoluteContentBox.X - offset, text.Layout.AbsoluteBorderBox.X, 1);
        Assert.Equal(1000, text.Layout.AbsoluteBorderBox.Width, 1);
    }

    /// <summary>A width that moves <see cref="HorizontalPan.MaxOffset"/> moves the content again
    /// though the offset stays: its right margin follows, so it keeps the cell's width plus the
    /// new MaxOffset.</summary>
    [Fact]
    public void AMaxOffsetChange_MovesTheContentAgain()
    {
        var engine = new LayoutEngine(new StubMeasureContext(charWidth: 10, lineHeight: 14));
        var pan = Pan(content: 1000, viewport: 400);
        pan.PanTo(120);
        var text = Text.New("some content");
        var root = Flex.Row(gap: 0).Width(400).Children(pan.Cell(text));
        StyleResolver.Resolve(root, new Theme());
        engine.PerformLayout(root, 400, 100);

        pan.ContentWidth = 800;                  // MaxOffset 600 → 400; the offset stays 120
        Assert.Equal(120, pan.Offset);
        Assert.Equal((-120f, -280f), (text.Box.Margin.Left, text.Box.Margin.Right));
        engine.PerformLayout(root, 400, 100);
        Assert.Equal(800, text.Layout.AbsoluteBorderBox.Width, 1);

        pan.ViewportWidth = 500;                 // MaxOffset 300, the cell 500 wide
        root.Box.Width = Dimension.Px(500);
        root.MarkLayoutDirty();
        Assert.Equal((-120f, -180f), (text.Box.Margin.Left, text.Box.Margin.Right));
        engine.PerformLayout(root, 500, 100);
        Assert.Equal(800, text.Layout.AbsoluteBorderBox.Width, 1);
        Assert.Equal(root.Children[0].Layout.AbsoluteContentBox.X - 120, text.Layout.AbsoluteBorderBox.X, 1);
    }

    /// <summary>A step measures no text at a width it was not measured at: the content keeps its
    /// width, so the text pipeline answers a step from the layout it made already. The cells are
    /// still laid out again (the margins moved, and a measurement holds them), so the measure
    /// context is asked again, at the same widths. Before plan 17 round 22 each step widened the
    /// content by the step, and every line was measured and laid out again at its new width.</summary>
    [Fact]
    public void AStep_MeasuresNoTextAtANewWidth()
    {
        var measure = new RecordingMeasureContext(new StubMeasureContext(charWidth: 10, lineHeight: 14));
        var engine = new LayoutEngine(measure);
        var pan = Pan(content: 1000, viewport: 400);
        var root = Flex.Column(gap: 0).Width(400);
        var lines = new List<Element>();
        for (int i = 0; i < 4; i++)
        {
            var line = Text.New(new string((char)('a' + i), 90) + " end").MaxLines(1);
            lines.Add(line);
            root.AddChild(pan.Cell(line));
        }
        StyleResolver.Resolve(root, new Theme());
        engine.PerformLayout(root, 400, 100);
        var measured = measure.Widths.ToHashSet();
        Assert.NotEmpty(measured);

        foreach (float step in new[] { HorizontalPan.KeyStep, HorizontalPan.KeyStep, -HorizontalPan.KeyStep, 300f })
        {
            measure.Widths.Clear();
            Assert.True(pan.PanBy(step));
            engine.PerformLayout(root, 400, 100);
            Assert.All(measure.Widths, asked => Assert.Contains(asked, measured));
            Assert.All(lines, line =>
            {
                Assert.Equal(1000, line.Layout.AbsoluteBorderBox.Width, 1);
                Assert.Equal(line.Parent!.Layout.AbsoluteContentBox.X - pan.Offset, line.Layout.AbsoluteBorderBox.X, 1);
            });
        }
    }

    /// <summary>Records the text and the width of every measurement asked of the context it wraps.</summary>
    private sealed class RecordingMeasureContext(IMeasureContext inner) : IMeasureContext
    {
        public readonly List<(string Text, float Width)> Widths = [];

        public Size MeasureText(string text, ResolvedInheritedStyle style, float maxWidth, int? maxLines,
            TextOverflow overflow = TextOverflow.Clip)
        {
            Widths.Add((text, maxWidth));
            return inner.MeasureText(text, style, maxWidth, maxLines, overflow);
        }

        public Size MeasureText(string text, ResolvedInheritedStyle style, float maxWidth, int? maxLines,
            TextOverflow overflow, IReadOnlyList<TextSpan>? spans, out float sameFromWidth)
        {
            Widths.Add((text, maxWidth));
            return inner.MeasureText(text, style, maxWidth, maxLines, overflow, spans, out sameFromWidth);
        }

        public float MinContentTextWidth(string text, ResolvedInheritedStyle style, IReadOnlyList<TextSpan>? spans = null)
        {
            Widths.Add((text, -1));
            return inner.MinContentTextWidth(text, style, spans);
        }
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
        Assert.Equal("abc", HorizontalPan.Widest(["a", null, "abc", "ab"]));
    }

    /// <summary>A tab is drawn as four spaces: counted as one character, a line indented with tabs lost
    /// to a longer one that is narrower, and the view could not be panned to its end.</summary>
    [Fact]
    public void ATabCountsAsTheSpacesItIsDrawnAs()
    {
        Assert.Equal("\t\t\tx", HorizontalPan.Widest(["twelve chars", "\t\t\tx", "eight ch"]));
        Assert.Equal("thirteen chars", HorizontalPan.Widest(["\t\t\tx", "x\t", "thirteen chars"]));
    }
}
