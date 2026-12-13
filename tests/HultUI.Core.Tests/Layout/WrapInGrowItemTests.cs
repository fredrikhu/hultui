using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using Xunit;

namespace HultUI.Core.Tests.Layout;

/// <summary>
/// A wrapping row inside an item whose width the parent decides (flex-basis 0, grow): the row's
/// height is that of the lines it breaks into at the width it is finally given, and everything
/// after it moves down by that much — never a second line drawn over the next sibling.
/// </summary>
public class WrapInGrowItemTests
{
    private readonly LayoutEngine _engine = new(new StubMeasureContext());

    /// <summary>
    /// A list card: a 3 px bar beside a text column (basis 0, grow) holding a title line and a
    /// wrapping meta row (two fixed labels, then a growing group that holds a count).
    /// </summary>
    private static (Element Card, Element Meta, Element Count) Card()
    {
        var count = Box.New().Width(70).Height(14).FlexShrink(0);
        var counts = Flex.Row(gap: 6).FlexGrow(1).FlexShrink(0).JustifyContent(JustifyContent.FlexEnd).Children(count);
        var meta = Flex.Row(gap: 6).FlexWrap(FlexWrap.Wrap).Children(
            Box.New().Width(80).Height(14).FlexShrink(0),
            Box.New().Width(90).Height(14).FlexShrink(0),
            counts);
        var text = Flex.Column(gap: 2).FlexGrow(1).FlexShrink(1).FlexBasis(0).Children(
            Box.New().Height(20),
            meta);
        var card = Flex.Row().AlignItems(AlignItems.Stretch).FlexShrink(0).Children(
            Box.New().Width(3).FlexShrink(0),
            text);
        return (card, meta, count);
    }

    [Fact]
    public void AWrappedLine_GrowsTheCard_AndPushesTheNextSiblingDown()
    {
        var (card, meta, count) = Card();
        var next = Box.New().Height(40).FlexShrink(0);
        var list = Flex.Column().Width(200).Children(card, next);
        _engine.PerformLayout(list, 800, 600);

        // 3 + 197 for the text column: 80 + 6 + 90 = 176 fits, the count (70) wraps.
        Assert.Equal(14 + 6 + 14, meta.Layout.Height, 1f);
        Assert.True(count.Layout.AbsoluteY >= meta.Layout.AbsoluteY + 14, $"count at {count.Layout.AbsoluteY}, meta at {meta.Layout.AbsoluteY}");
        Assert.True(card.Layout.Height >= 20 + 2 + 34 - 0.5f, $"card {card.Layout.Height} tall");
        Assert.True(next.Layout.AbsoluteY >= count.Layout.AbsoluteY + count.Layout.Height - 0.5f,
            $"next sibling at {next.Layout.AbsoluteY} overlaps the wrapped line ending at {count.Layout.AbsoluteY + count.Layout.Height}");
    }

    [Fact]
    public void AWrappedLine_InsideAScrollView_GrowsTheCard_AndPushesTheNextSiblingDown()
    {
        var (card, meta, count) = Card();
        meta.Margin(new Thickness(0, 0, 0, 17));
        var next = Box.New().Height(40).FlexShrink(0);
        var list = Flex.Column().Children(card, next);
        var panel = Flex.Column().Width(220).Height(400).Children(ScrollView.New().FlexGrow(1).FlexBasis(0).Children(list));
        _engine.PerformLayout(panel, 800, 600);

        Assert.True(count.Layout.AbsoluteY >= meta.Layout.AbsoluteY + 14, $"count at {count.Layout.AbsoluteY}, meta at {meta.Layout.AbsoluteY}");
        Assert.True(next.Layout.AbsoluteY >= count.Layout.AbsoluteY + count.Layout.Height - 0.5f,
            $"next sibling at {next.Layout.AbsoluteY} overlaps the wrapped line ending at {count.Layout.AbsoluteY + count.Layout.Height}");
    }

    [Fact]
    public void AWrappedLineOfText_GrowsTheCard_AndPushesTheNextSiblingDown()
    {
        var count = Text.New("1 se · 1 im").MaxLines(1).FlexShrink(0);
        var counts = Flex.Row(gap: 6).FlexGrow(1).FlexShrink(0).JustifyContent(JustifyContent.FlexEnd).Children(count);
        var meta = Flex.Row(gap: 6).FlexWrap(FlexWrap.Wrap).Margin(new Thickness(0, 0, 0, 17)).Children(
            Text.New("Older 2").MaxLines(1).FlexShrink(0),
            Text.New("1 h 49 min earlier").MaxLines(1).FlexShrink(0),
            counts);
        var text = Flex.Column(gap: 2).FlexGrow(1).FlexShrink(1).FlexBasis(0).Children(Text.New("XR CHEST AP PORTABLE").MaxLines(1), meta);
        var card = Flex.Row().AlignItems(AlignItems.Stretch).FlexShrink(0).Children(Box.New().Width(3).FlexShrink(0), text);
        var next = Box.New().Height(40).FlexShrink(0);
        var list = Flex.Column().Children(card, next);
        var panel = Flex.Column().Width(200).Height(400).Children(ScrollView.New().FlexGrow(1).FlexBasis(0).Children(list));
        _engine.PerformLayout(panel, 800, 600);

        float lineH = meta.Children[0].Layout.Height;
        bool wrapped = count.Layout.AbsoluteY >= meta.Layout.AbsoluteY + lineH - 0.5f;
        Assert.True(wrapped, $"meta {meta.Layout.Width} wide: '{meta.Children[0].Layout.Width}' + '{meta.Children[1].Layout.Width}' + count {count.Layout.Width} should wrap");
        Assert.True(next.Layout.AbsoluteY >= count.Layout.AbsoluteY + count.Layout.Height - 0.5f,
            $"next sibling at {next.Layout.AbsoluteY} overlaps the wrapped line ending at {count.Layout.AbsoluteY + count.Layout.Height}; "
            + $"meta {meta.Layout.Width}x{meta.Layout.Height} at {meta.Layout.AbsoluteY}, card {card.Layout.Width}x{card.Layout.Height}");
    }

    [Fact]
    public void AWrappingRowWithAMargin_IsMeasuredAtTheWidthItIsLaidOutAt()
    {
        // 95 + 95 fits the column's 200 but not the 180 inside the row's margin: two lines.
        var a = Box.New().Width(95).Height(10).FlexShrink(0);
        var b = Box.New().Width(95).Height(10).FlexShrink(0);
        var row = Flex.Row().FlexWrap(FlexWrap.Wrap).Margin(new Thickness(0, 0, 0, 20)).Children(a, b);
        var next = Box.New().Height(10).FlexShrink(0);
        var column = Flex.Column().Width(200).Children(row, next);
        _engine.PerformLayout(column, 800, 600);

        Assert.Equal(180, row.Layout.Width, 1f);
        Assert.Equal(20, row.Layout.Height, 1f);
        Assert.Equal(10, b.Layout.AbsoluteY, 1f);
        Assert.Equal(20, next.Layout.AbsoluteY, 1f);
    }

    [Fact]
    public void AMarginIsOutsideTheRoom_ButAPercentageStillReadsTheWholeOfIt()
    {
        var half = Box.New().Width(Dimension.Percent(50)).Height(10).Margin(new Thickness(0, 0, 0, 20));
        var column = Flex.Column().Width(200).AlignItems(AlignItems.FlexStart).Children(half);
        _engine.PerformLayout(column, 800, 600);
        Assert.Equal(100, half.Layout.Width, 1f);
    }

    // ── A wrapping row in a column short of room ──
    //
    // A column with less room than its items need shrinks them, but never below their floor
    // (the automatic minimum, MinContentHeight). A wrapping row's floor was its tallest item, one
    // line: a card holding one was shrunk to that, the row was forced to one line's height, and
    // its other lines were drawn over the next sibling in the card (Organizer's meal composer,
    // whose tag chips wrap to two lines on a desktop and four on a phone).

    /// <summary>A card holding a row of five 40-wide chips (padded labels) that wraps at 120 to
    /// three lines of two, 3 × 26 + 2 × 8 = 94 tall, and a one-line label below it.</summary>
    private static (Element Card, Element Row, Element Next) ChipCard(float? width = null, float? maxWidth = null, float padding = 0)
    {
        var row = Flex.Row(gap: 8).FlexWrap(FlexWrap.Wrap).Padding(new Thickness(padding));
        if (width is { } w) row = row.Width(w);
        if (maxWidth is { } m) row = row.MaxWidth(m);
        for (int i = 0; i < 5; i++)
            row.AddChild(Flex.Row().Padding(new Thickness(6)).FlexShrink(0).Children(Text.New("Chip")));
        var next = Text.New("Next");
        var card = Flex.Column().Children(row, next);
        return (card, row, next);
    }

    private static void AssertLinesAboveNext(Element row, Element next)
    {
        float lowest = row.Children.Max(c => c.Layout.AbsoluteY + c.Layout.Height);
        Assert.True(row.Layout.AbsoluteY + row.Layout.Height >= lowest - 0.5f,
            $"row {row.Layout.Height} tall at {row.Layout.AbsoluteY}, its last line ends at {lowest}");
        Assert.True(next.Layout.AbsoluteY >= lowest - 0.5f,
            $"next sibling at {next.Layout.AbsoluteY} overlaps the wrapped lines ending at {lowest}");
    }

    [Fact]
    public void AWrappingRow_InAColumnShortOfRoom_KeepsAllItsLines()
    {
        var (card, row, next) = ChipCard();
        var column = Flex.Column().Width(120).Height(60).Children(card);
        _engine.PerformLayout(column, 800, 600);

        Assert.Equal(94, row.Layout.Height, 1f);
        Assert.Equal(108, card.Layout.Height, 1f);
        AssertLinesAboveNext(row, next);
    }

    [Fact]
    public void AWrappingRow_InAColumnShortOfRoom_LeavesTheShrinkingToASiblingThatCanTakeIt()
    {
        // 108 + 100 in 150: the scroll view, whose floor is 0, gives up all 58.
        var (card, row, next) = ChipCard();
        var scroll = ScrollView.New().Children(Box.New().Height(100));
        var column = Flex.Column().Width(120).Height(150).Children(card, scroll);
        _engine.PerformLayout(column, 800, 600);

        Assert.Equal(108, card.Layout.Height, 1f);
        Assert.Equal(42, scroll.Layout.Height, 1f);
        AssertLinesAboveNext(row, next);
    }

    [Fact]
    public void AWrappingRow_InsideAShrinkingCard_ItsFloorIsTheLinesAtTheCardsWidth()
    {
        // The same chips at 200 wide: four to a line, two lines, 26 + 8 + 26 = 60.
        var (card, row, next) = ChipCard();
        var column = Flex.Column().Width(200).Height(40).Children(card);
        _engine.PerformLayout(column, 800, 600);

        Assert.Equal(60, row.Layout.Height, 1f);
        Assert.Equal(74, card.Layout.Height, 1f);
        AssertLinesAboveNext(row, next);
    }

    [Theory]
    [InlineData(120f, null, 0f)]
    [InlineData(null, 120f, 0f)]
    [InlineData(132f, null, 6f)]   // a border box: 6 of padding each side leaves 120 for the chips
    public void AWrappingRow_NarrowerThanItsColumn_ItsFloorIsTheLinesAtItsOwnWidth(float? width, float? maxWidth, float padding)
    {
        // Its chips get 120 in a 200-wide column: two to a line, three lines, 94, where the
        // column's width would make two lines, 60, and the third would overlap the label.
        var (card, row, next) = ChipCard(width, maxWidth, padding);
        var column = Flex.Column().Width(200).Height(60).Children(card);
        _engine.PerformLayout(column, 800, 600);

        Assert.Equal(120 + 2 * padding, row.Layout.Width, 1f);
        Assert.Equal(94 + 2 * padding, row.Layout.Height, 1f);
        Assert.Equal(108 + 2 * padding, card.Layout.Height, 1f);
        AssertLinesAboveNext(row, next);
    }

    [Fact]
    public void WhenEverythingFits_OneLine()
    {
        var (card, meta, count) = Card();
        var list = Flex.Column().Width(300).Children(card);
        _engine.PerformLayout(list, 800, 600);
        Assert.Equal(14, meta.Layout.Height, 1f);
        Assert.Equal(meta.Layout.AbsoluteY, count.Layout.AbsoluteY, 1f);
        // Right-aligned on the line.
        Assert.Equal(300, count.Layout.AbsoluteX + count.Layout.Width, 1f);
    }
}
