using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Styling;
using Xunit;

namespace HultUI.Headless.Tests.RightToLeft;

using Text = HultUI.Core.Builders.Text;

/// <summary>Lists and tables from right to left, the mirror image of themselves from left to right.</summary>
public class ListMirrorTests
{
    private static readonly List<string> Names = Enumerable.Range(0, 500).Select(i => $"Item number {i * 37 % 1000}").ToList();

    private static VirtualListElement<string> Rows() => VirtualListElement<string>.New().ItemHeight(22).Width(300).Height(200)
        .RenderWith(t => Flex.Row(gap: 5).Padding(new Thickness(3, 1, 9, 1)).Margin(new Thickness(2, 0, 6, 0)).Background(new Color(40, 44, 52)).Children(
            Box.New().Size(8, 8).Background(Color.White), Text.New(t).FlexGrow(1), Text.New("end")))
        .Items(Names)
        .SelectionHighlight((RowHighlight?)new RowHighlight(new Color(20, 90, 160), new CornerRadius(8, 0, 0, 4), Color.White) { BorderThickness = new Thickness(3, 1, 0, 1) })
        .HoverHighlight(new Color(60, 60, 60), 6f);

    [Fact]
    public void RowsInAList()
    {
        VirtualListElement<string> list = null!;
        MirrorCheck.Same(() => list = Rows(), hand =>
        {
            list.SelectedIndex = 2;
            hand.Look("the third selected");
            hand.Click(100, 130);
            hand.Look("one pressed", list.SelectedIndex);
            hand.Wheel(100, 100, 0, -5);
            hand.Drag(296, 40, 296, 90);
            hand.Look("scrolled", list.ScrollOffsetY);
        }, width: 300, height: 200);
    }

    [Theory]
    [InlineData(0f)] [InlineData(140f)] [InlineData(5000f)]
    public void RowsWiderThanTheList_UnderAHeader(float offset)
    {
        VirtualListElement<string> list = null!;
        MirrorCheck.Same(() =>
        {
            list = Rows().RowWidth(640);
            list.ShowScrollbarX = true;
            list.PansSideways = true;
            list.Header = Flex.Row(gap: 0).Height(24).Background(new Color(90, 30, 30)).Children(Text.New("First").Width(200), Text.New("Second"));
            list.ScrollOffsetX = offset;
            return list;
        }, hand =>
        {
            list.SelectedIndex = 3;
            hand.Look("scrolled", list.ScrollOffsetX);
            hand.Swipe(200, 100, 120, 101);
            hand.Look("a swipe", list.ScrollOffsetX);
            list.ScrollIndexIntoView(300);
            hand.Look("another row");
        }, width: 300, height: 200);
    }

    [Theory]
    [InlineData(0f)] [InlineData(333f)] [InlineData(50000f)]
    public void AListInColumns(float offset)
    {
        VirtualListElement<string> list = null!;
        MirrorCheck.Same(() =>
        {
            list = Rows().Flow(ListFlow.Columns, 110);
            list.KeyboardScrollEnabled = true;
            list.IsFocusable = true;
            list.ShowScrollbarX = true;
            list.ScrollOffsetX = offset;
            return list;
        }, hand =>
        {
            hand.Look("its columns", list.ScrollOffsetX);
            hand.Click(150, 60);
            hand.Look("one pressed", list.SelectedIndex);
            list.Focus();
            hand.Press(KeyCode.Right);
            hand.Look("the arrow on", list.ScrollOffsetX);
            hand.Press(KeyCode.Left);
            hand.Press(KeyCode.Left);
            hand.Look("and back", list.ScrollOffsetX);
            list.ScrollIndexIntoView(222);
            hand.Look("an item further on", list.ScrollOffsetX);
        }, width: 300, height: 200);
    }

    [Fact]
    public void IndexAfter_GoesToTheColumnOnThatSide()
    {
        using var session = HeadlessSession.Create(300, 200);
        session.Application.LayoutDirection = LayoutDirection.Rtl;
        var list = Rows().Flow(ListFlow.Columns, 110);
        session.Window.SetRoot(list);
        session.PumpFrames(2);
        int rows = list.RowsPerColumn;
        Assert.Equal(20 + rows, list.IndexAfter(20, ListMove.Left));
        Assert.Equal(20 - rows, list.IndexAfter(20, ListMove.Right));
    }
}
