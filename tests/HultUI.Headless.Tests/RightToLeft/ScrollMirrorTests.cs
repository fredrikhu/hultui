using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Styling;
using Xunit;

namespace HultUI.Headless.Tests.RightToLeft;

using Text = HultUI.Core.Builders.Text;

/// <summary>Everything that scrolls, from right to left: the mirror image of itself from left to right, to the
/// eye, the hand and a reader, wherever it is scrolled to.</summary>
public class ScrollMirrorTests
{
    private static Color Shade(int i) => new((byte)(40 + i * 53 % 200), (byte)(40 + i * 97 % 200), (byte)(40 + i * 31 % 200));

    private static ScrollViewElement Wide(float offset)
    {
        var view = ScrollView.Horizontal().Width(300).Height(120).Background(new Color(20, 20, 20));
        for (int c = 0; c < 20; c++)
            view.AddChild(Box.New().Width(60 + c * 7).Height(90).Margin(new Thickness(3, 2, 8, 1)).FlexShrink(0).Background(Shade(c))
                .OnClick(_ => { }).Children(Text.New($"Column {c}")));
        view.ShowScrollbarX = true;
        view.ScrollOffsetX = offset;
        return view;
    }

    [Theory]
    [InlineData(0f)] [InlineData(5f)] [InlineData(650f)] [InlineData(9000f)]
    public void AViewScrolledSideways(float offset)
    {
        ScrollViewElement view = null!;
        MirrorCheck.Same(() => view = Wide(offset), hand =>
        {
            hand.Look("scrolled", view.ScrollOffsetX);
            hand.Move(40, 50);
            hand.Look("the column under the pointer", view.Children.Select(c => c.IsHovered ? 1 : 0).ToList().IndexOf(1));
        }, width: 300, height: 120);
    }

    [Fact]
    public void AViewScrolledSideways_ByEveryHand()
    {
        ScrollViewElement view = null!;
        MirrorCheck.Same(() => view = Wide(200), hand =>
        {
            hand.Wheel(150, 50, -2, 0);
            hand.Look("the wheel tilted to the end", view.ScrollOffsetX);
            hand.Wheel(150, 50, 1, 0);
            hand.Look("and back", view.ScrollOffsetX);
            hand.Window.Wheel(150, 50, 0, -3, KeyModifiers.Shift);
            hand.Look("turned on with Shift held", view.ScrollOffsetX);
            hand.Window.Wheel(150, 50, 0, -1);
            hand.Look("turned on", view.ScrollOffsetX);
            hand.Swipe(250, 50, 120, 52);
            hand.Look("a finger's swipe to the start", view.ScrollOffsetX);
            hand.Drag(100, 116, 160, 116);
            hand.Look("the thumb dragged", view.ScrollOffsetX);
            hand.Click(290, 117);
            hand.Look("the track pressed", view.ScrollOffsetX);
            hand.Press(KeyCode.Tab);
            hand.Press(KeyCode.Left);
            hand.Look("the arrow back", view.ScrollOffsetX);
            hand.Press(KeyCode.Home);
            hand.Press(KeyCode.Right);
            hand.Look("the arrow on, from the start", view.ScrollOffsetX);
            hand.Press(KeyCode.PageDown);
            hand.Look("a page", view.ScrollOffsetX);
        }, width: 300, height: 120);
    }

    [Fact]
    public void TheMiddleButtonHeld_ScrollsToWhereThePointerIs()
    {
        ScrollViewElement view = null!;
        MirrorCheck.Same(() => view = Wide(300), hand =>
        {
            hand.Down(150, 50, MouseButton.Middle);
            hand.Move(220, 50);
            hand.Session.AdvanceTime(TimeSpan.FromMilliseconds(100));
            hand.Session.PumpFrames(3);
            float went = view.ScrollOffsetX;
            hand.Up(220, 50, MouseButton.Middle);
            Assert.True(went > 300);
            hand.Look("to the end", went);
        }, width: 300, height: 120);
    }

    [Fact]
    public void AColumnOfRows_HasItsBarOnTheLeft()
    {
        ScrollViewElement view = null!;
        MirrorCheck.Same(() =>
        {
            view = ScrollView.New().Width(300).Height(200).Padding(new Thickness(4, 2, 9, 6)).BorderWidth(new Thickness(1, 2, 5, 3))
                .BorderColor(Color.White).Background(new Color(20, 20, 20));
            for (int i = 0; i < 30; i++) view.AddChild(Box.New().Height(20).FlexShrink(0).Background(Shade(i)).Children(Text.New($"Row {i}")));
            return view;
        }, hand =>
        {
            hand.Look("at the top");
            hand.Move(285, 100);
            hand.Look("the bar under the pointer, wider");
            hand.Drag(285, 20, 285, 70);
            hand.Look("its thumb dragged", view.ScrollOffsetY);
            hand.Click(285, 170);
            hand.Look("its track pressed", view.ScrollOffsetY);
            hand.Move(60, 100);
        }, width: 300, height: 200);
    }

    [Theory]
    [InlineData(0f, 0f)] [InlineData(90f, 60f)] [InlineData(5000f, 5000f)]
    public void AViewOfBothWays_WithSomethingStickyInIt(float x, float y)
    {
        MirrorCheck.Same(() =>
        {
            var view = ScrollView.New().Width(300).Height(200).Background(new Color(20, 20, 20));
            view.Box.OverflowX = Overflow.Scroll;
            view.ShowScrollbarX = true;
            for (int i = 0; i < 30; i++)
                view.AddChild(Flex.Row(gap: 0).Width(600).Height(20).FlexShrink(0).Children(
                    Box.New().Width(80).Background(Shade(3)).Sticky(left: 0).Children(Text.New($"Held {i}")),
                    Box.New().Width(400).Background(Shade(i)),
                    Box.New().Width(120).Background(Shade(4)).Sticky(right: 10).Children(Text.New("End"))));
            view.ScrollOffsetX = x;
            view.ScrollOffsetY = y;
            return view;
        }, width: 300, height: 200);
    }

    [Fact]
    public void Tab_ScrollsWhatTakesTheFocusIntoView()
    {
        ScrollViewElement view = null!;
        MirrorCheck.Same(() =>
        {
            view = ScrollView.Horizontal().Width(300).Height(80);
            for (int i = 0; i < 12; i++) view.AddChild(Button.New($"Button number {i}").FlexShrink(0));
            return view;
        }, hand =>
        {
            for (int i = 0; i < 7; i++) hand.Press(KeyCode.Tab);
            hand.Look("on", view.ScrollOffsetX);
            Assert.True(view.ScrollOffsetX > 0);
            for (int i = 0; i < 5; i++) hand.Press(KeyCode.Tab, KeyModifiers.Shift);
            hand.Look("back", view.ScrollOffsetX);
        }, width: 300, height: 80);
    }

    [Fact]
    public void AScrollbarOfItsOwn()
    {
        ScrollbarElement bar = null!;
        MirrorCheck.Same(() =>
        {
            bar = ScrollbarElement.New(ScrollbarAxis.Horizontal);
            bar.ContentLength = 1000;
            bar.ViewportLength = 250;
            bar.Value = 100;
            bar.IsFocusable = true;
            return Flex.Column(gap: 0).Children(bar.Width(300));
        }, hand =>
        {
            hand.Look("set", bar.Value);
            hand.Drag(50, 4, 120, 4);
            hand.Look("dragged", bar.Value);
            hand.Click(280, 4);
            hand.Look("pressed", bar.Value);
            hand.Wheel(100, 4, 1, 0);
            hand.Look("the wheel back", bar.Value);
            bar.Focus();
            hand.Press(KeyCode.Left);
            hand.Look("the arrow back", bar.Value);
        }, width: 300, height: 40);
    }

    [Fact]
    public void APanWithItsScrollbar()
    {
        HorizontalPan pan = null!;
        MirrorCheck.Same(() =>
        {
            pan = new HorizontalPan(() => { });
            pan.ContentWidth = 900;
            pan.ViewportWidth = 260;
            pan.PanTo(100);
            var page = Flex.Column(gap: 0).Width(300).Height(100).Children(
                Flex.Row(gap: 0).Children(Box.New().Width(40).Height(30).Background(Shade(1)), pan.Cell(Box.New().Height(30).Background(Shade(2))
                    .Children(Placed()))),
                pan.Scrollbar(Color.Black, Color.White, new Color(90, 90, 90)));
            page.On<KeyDownEvent>(e => pan.HandleKey(e));
            page.On<ScrollEvent>(e => pan.HandleScroll(e));
            page.IsFocusable = true;
            pan.AttachDrag(page);
            return page;

            static Element Placed()
            {
                var box = Box.New().Width(50).Height(20).Background(Shade(3));
                box.Position.Type = PositionType.Absolute;
                box.Position.Left = Dimension.Px(200);
                return box;
            }
        }, hand =>
        {
            hand.Look("panned", pan.Offset);
            hand.Drag(50, 35, 110, 35);
            hand.Look("its thumb dragged", pan.Offset);
            hand.Click(250, 35);
            hand.Look("its track pressed", pan.Offset);
            hand.Wheel(100, 10, 2, 0);
            hand.Look("the wheel back", pan.Offset);
            hand.Root.Focus();
            hand.Press(KeyCode.Left);
            hand.Look("the arrow back", pan.Offset);
            hand.Press(KeyCode.Right, KeyModifiers.Ctrl);
            hand.Look("to the end", pan.Offset);
        }, width: 300, height: 100);
    }
}
