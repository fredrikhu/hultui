using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using Xunit;

namespace HultUI.Core.Tests.Layout;

/// <summary>
/// A container whose main axis is unbounded (anything down a scroll view's scrolling axis) has no
/// free space for its items to grow into, as in CSS for an indefinite main size: a growing item
/// keeps its content's size, or its basis where that is more. It used to take all of
/// <see cref="LayoutSpace.Unbounded"/>, about 1.7E+38, and a scroll view that had to shrink to fit
/// lost its finite part to float rounding and came out 0 px tall.
/// </summary>
public class GrowUnderUnboundedMainTests
{
    private readonly LayoutEngine _layout = new(new StubMeasureContext());

    [Fact]
    public void AGrowingFieldInAScrollViewKeepsOneLineAndTheScrollViewFitsIt()
    {
        var (root, scroll, input) = Dialog(inputGrows: true);
        var (plainRoot, plainScroll, plainInput) = Dialog(inputGrows: false);
        _layout.PerformLayout(root, 400, 800);
        new LayoutEngine(new StubMeasureContext()).PerformLayout(plainRoot, 400, 800);

        Assert.True(plainInput.Layout.Height is > 0f and < 100f);
        Assert.Equal(plainInput.Layout.Height, input.Layout.Height);
        Assert.Equal(plainScroll.Layout.Height, scroll.Layout.Height);
        Assert.Equal(scroll.ContentHeight, scroll.Layout.Height);
    }

    [Fact]
    public void AGrowingItemInABoundedColumnStillTakesTheRoomLeft()
    {
        var header = Text.New("header");
        var one = Box.New().FlexGrow(1).FlexBasis(0);
        var two = Box.New().FlexGrow(2).FlexBasis(0);
        var column = Flex.Column().Height(314).Children(header, one, two);
        // Bounded inside the scroll view: its own height is set.
        var scroll = ScrollView.New().Children(column);

        _layout.PerformLayout(scroll, 400, 200);

        Assert.Equal(100f, one.Layout.Height);
        Assert.Equal(200f, two.Layout.Height);
        Assert.Equal(314f, two.Layout.AbsoluteY + two.Layout.Height);
    }

    [Fact]
    public void AGrowingItemOfBasisZeroTakesItsContentAndTheMeasureAgreesWithTheLayout()
    {
        // The row measures the column (the measure pass); the column then lays its items out (the
        // layout pass). Both must see the grow item at its content's height, not at 0 or 1.7E+38.
        var grow = Box.New().FlexGrow(1).FlexBasis(0).Children(Text.New("x"));
        var column = Flex.Column().Children(Text.New("header"), grow);
        var row = Flex.Row().Children(column);
        var scroll = ScrollView.New().Children(row);

        _layout.PerformLayout(scroll, 400, 200);

        Assert.Equal(14f, grow.Layout.Height);
        Assert.Equal(28f, column.Layout.Height);
        Assert.Equal(28f, row.Layout.Height);
        Assert.Equal(column.Layout.AbsoluteY + column.Layout.Height, grow.Layout.AbsoluteY + grow.Layout.Height);
        Assert.Equal(28f, scroll.ContentHeight);
    }

    [Fact]
    public void AGrowingItemKeepsABasisLargerThanItsContent()
    {
        var grow = Box.New().FlexGrow(1).FlexBasis(40).Children(Text.New("x"));
        var scroll = ScrollView.New().Children(Flex.Column().Children(grow, Text.New("y")));

        _layout.PerformLayout(scroll, 400, 200);

        Assert.Equal(40f, grow.Layout.Height);
        Assert.Equal(40f + 14f, scroll.ContentHeight);
    }

    [Fact]
    public void AGrowingItemOfBasisZeroKeepsItsHeight()
    {
        var sized = Box.New().FlexGrow(1).FlexBasis(0).Height(30);
        var scroll = ScrollView.New().Children(Flex.Column().Children(sized));

        _layout.PerformLayout(scroll, 400, 200);

        Assert.Equal(30f, sized.Layout.Height);
        Assert.Equal(30f, scroll.ContentHeight);
    }

    /// <summary>A dialog's form: a column held to 500 px around a scroll view that may shrink,
    /// holding a row whose cell holds a text field.</summary>
    private static (Element Root, ScrollViewElement Scroll, Element Input) Dialog(bool inputGrows)
    {
        var input = TextInput.New("name");
        if (inputGrows) input.FlexGrow(1).FlexBasis(0);
        var cell = Box.New().FlexGrow(1).FlexBasis(0).Children(input);
        var scroll = ScrollView.New().FlexShrink(1).MinHeight(0)
            .Children(Flex.Column().Children(Flex.Row().Children(cell)));
        var root = Flex.Column().MaxHeight(500).Children(scroll);
        return (root, scroll, input);
    }
}
