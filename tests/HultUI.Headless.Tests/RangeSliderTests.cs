using HultUI.Core.Accessibility;
using HultUI.Core.Builders;
using HultUI.Core.Components;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using Xunit;

namespace HultUI.Headless.Tests;

/// <summary>The slider with two handles: each is moved by the mouse, a finger, the keys, a D-pad and a screen
/// reader, they stop at each other, and two on top of each other can be parted.</summary>
public class RangeSliderTests
{
    // 216 wide with thumbs of 8 at the ends: the track is 200, so a value of 0 to 100 is two pixels.
    private const float Width = 216, Radius = 8;

    private static HeadlessSession Show(Element element, bool dpad = false)
    {
        var session = HeadlessSession.Create(400, 300);
        session.Window.Window.ArrowKeysMoveFocus = dpad;
        session.Window.SetRoot(Flex.Column(gap: 12).Padding(new Thickness(20)).AlignItems(AlignItems.FlexStart).Children(
            Button.New("Before"), element, Button.New("After")));
        session.PumpFrame();
        return session;
    }

    private static Point At(RangeSliderElement slider, double value)
    {
        var box = slider.WindowBorderBox;
        return new Point(box.X + Radius + (float)value * 2, box.Y + box.Height / 2);
    }

    private static Element Low(RangeSliderElement slider) => slider.Children[0].Children[0];
    private static Element High(RangeSliderElement slider) => slider.Children[0].Children[1];
    private static Element? Focused(HeadlessSession session) => session.Window.Window.FocusedElement;

    private static void Drag(HeadlessSession session, RangeSliderElement slider, double from, double to) =>
        session.Window.Drag(At(slider, from), At(slider, to));

    // ──── Mouse ────

    [Fact]
    public void AHandle_IsDragged_AndStopsAtTheOther()
    {
        var told = new List<(double, double)>();
        var price = RangeSlider.New(20, 60).Width(Width).OnValueChanged((low, high) => told.Add((low, high)));
        using var session = Show(price);

        Drag(session, price, 20, 35);
        session.PumpFrame();
        Assert.Equal((35, 60), (price.Low, price.High));
        Assert.Same(Low(price), Focused(session));
        Drag(session, price, 60, 90);
        session.PumpFrame();
        Assert.Equal((35, 90), (price.Low, price.High));
        Assert.Same(High(price), Focused(session));
        Drag(session, price, 35, 99);
        session.PumpFrame();
        Assert.Equal((90, 90), (price.Low, price.High));
        Assert.Equal((90, 90), told[^1]);
        Assert.Equal(told.Distinct(), told);   // nothing is told twice
    }

    [Fact]
    public void APressOnTheTrack_BringsTheNearer()
    {
        var price = RangeSlider.New(20, 60).Width(Width);
        using var session = Show(price);
        session.Window.Click(At(price, 30).X, At(price, 30).Y);
        Assert.Equal((30, 60), (price.Low, price.High));
        session.Window.Click(At(price, 50).X, At(price, 50).Y);
        Assert.Equal((30, 50), (price.Low, price.High));
        session.Window.Click(At(price, 100).X, At(price, 100).Y);
        Assert.Equal((30, 100), (price.Low, price.High));
        session.Window.Click(At(price, 0).X, At(price, 0).Y, MouseButton.Right);
        Assert.Equal((30, 100), (price.Low, price.High));
    }

    /// <summary>One on the other, the way the pointer goes says which one it takes; also at the ends, where
    /// only one of them can go.</summary>
    [Theory]
    [InlineData(50, 70, 50, 70)]
    [InlineData(50, 30, 30, 50)]
    [InlineData(0, 40, 0, 40)]
    [InlineData(100, 40, 40, 100)]
    public void TwoOnTopOfEachOther_CanBeParted(double both, double to, double low, double high)
    {
        foreach (bool touch in new[] { false, true })
        {
            int told = 0;
            var price = RangeSlider.New(both, both).Width(Width).OnValueChanged((_, _) => told++);
            using var session = Show(price);
            var (from, end) = (At(price, both), At(price, to));
            if (!touch)
            {
                session.Window.Click(from.X, from.Y);   // a press alone moves neither
                Assert.Equal(0, told);
                session.Window.Drag(from, end);
            }
            else session.Window.Swipe(from, end, TimeSpan.FromMilliseconds(300));
            session.PumpFrame();
            Assert.Equal((low, high), (price.Low, price.High));
            Assert.True(told > 0);
        }
    }

    // ──── Touch ────

    [Fact]
    public void AFinger_DragsSideways_Taps_AndScrollsTheListItIsIn()
    {
        var price = RangeSlider.New(20, 60).Width(Width).FlexShrink(0);
        var list = ScrollView.Vertical().Height(200).Width(300).Children([Box.New().Height(60).FlexShrink(0), price,
            .. Enumerable.Range(0, 20).Select(_ => (Element)Box.New().Height(30).FlexShrink(0))]);
        using var session = Show(list);

        session.Window.Swipe(At(price, 60), At(price, 80), TimeSpan.FromMilliseconds(300));
        session.PumpFrames(2);
        Assert.Equal((20, 80), (price.Low, price.High));
        Assert.Equal(0, list.ScrollOffsetY);
        session.Window.Tap(At(price, 30).X, At(price, 30).Y);
        Assert.Equal((30, 80), (price.Low, price.High));

        var from = At(price, 30);
        session.Window.Swipe(from, new Point(from.X, from.Y - 50), TimeSpan.FromMilliseconds(300));
        session.PumpFrame();
        Assert.Equal((30, 80), (price.Low, price.High));
        Assert.True(list.ScrollOffsetY > 0);
    }

    // ──── Keys ────

    [Fact]
    public void Keys_MoveTheHandleTheyAreOn()
    {
        var told = new List<(double, double)>();
        var price = RangeSlider.New(20, 60).Step(5).Width(Width).OnValueChanged((low, high) => told.Add((low, high)));
        using var session = Show(price);
        session.Window.PressKey(KeyCode.Tab);
        session.Window.PressKey(KeyCode.Tab);
        Assert.Same(Low(price), Focused(session));
        session.Window.PressKey(KeyCode.Right);
        session.Window.PressKey(KeyCode.Up);
        session.Window.PressKey(KeyCode.Left);
        session.Window.PressKey(KeyCode.End);      // as far as the other
        session.Window.PressKey(KeyCode.Right);    // and no further: nothing is told
        session.Window.PressKey(KeyCode.Home);
        Assert.Equal([(25, 60), (30, 60), (25, 60), (60, 60), (0, 60)], told);

        session.Window.PressKey(KeyCode.Tab);
        Assert.Same(High(price), Focused(session));
        session.Window.PressKey(KeyCode.Down);
        session.Window.PressKey(KeyCode.End);
        session.Window.PressKey(KeyCode.Left, KeyModifiers.Ctrl);
        Assert.Equal((0, 100), (price.Low, price.High));
        session.Window.PressKey(KeyCode.Tab);
        Assert.IsType<ButtonElement>(Focused(session));
    }

    [Fact]
    public void OnADPad_LeftAndRightMoveIt_AndDownAndUpGoThroughBothHandles()
    {
        var price = RangeSlider.New(20, 60).Width(Width);
        using var session = Show(price, dpad: true);
        session.Window.PressKey(KeyCode.Down);
        Assert.Same(Low(price), Focused(session));
        session.Window.PressKey(KeyCode.Right);
        Assert.Equal((21, 60), (price.Low, price.High));
        session.Window.PressKey(KeyCode.Down);
        Assert.Same(High(price), Focused(session));
        session.Window.PressKey(KeyCode.Left);
        Assert.Equal((21, 59), (price.Low, price.High));
        session.Window.PressKey(KeyCode.Down);
        Assert.IsType<ButtonElement>(Focused(session));
        session.Window.PressKey(KeyCode.Up);
        session.Window.PressKey(KeyCode.Up);
        session.Window.PressKey(KeyCode.Up);
        Assert.IsType<ButtonElement>(Focused(session));
        Assert.Equal((21, 59), (price.Low, price.High));
    }

    // ──── Values ────

    [Fact]
    public void Values_AreKeptInTheRange_InOrder_AndOnTheStep()
    {
        int told = 0;
        var price = RangeSlider.New(80, 12, 10, 70).Step(20).OnValueChanged((_, _) => told++);
        Assert.Equal((10, 70), (price.Low, price.High));
        price.SetValue(33, 48);
        Assert.Equal((30, 50), (price.Low, price.High));
        price.Maximum = 40;
        Assert.Equal((30, 40), (price.Low, price.High));
        price.Step = 0;
        price.SetValue(12.5, 13.25);
        Assert.Equal((12.5, 13.25), (price.Low, price.High));
        Assert.Equal(0, told);
    }

    [Fact]
    public void AGap_IsKept_AndOnlyTheUsersMovesAreHeldToIt()
    {
        var days = RangeSlider.New(20, 60).MinimumGap(7).Step(5).Width(Width);
        using var session = Show(days);
        Low(days).Focus();
        session.Window.PressKey(KeyCode.End);
        Assert.Equal((50, 60), (days.Low, days.High));   // 53 is not on the step
        Drag(session, days, 60, 10);
        session.PumpFrame();
        Assert.Equal((50, 60), (days.Low, days.High));
        days.SetValue(50, 50);
        Assert.Equal((50, 50), (days.Low, days.High));
        High(days).Focus();
        session.Window.PressKey(KeyCode.Right);
        session.Window.PressKey(KeyCode.Left);           // not nearer again
        Assert.Equal((50, 55), (days.Low, days.High));
    }

    // ──── Screen readers ────

    [Fact]
    public void AReader_MeetsTwoSlidersInAGroup_AndMovesThem()
    {
        var told = new List<(double, double)>();
        var price = RangeSlider.New(20, 60).Width(Width).OnValueChanged((low, high) => told.Add((low, high)));
        using var session = Show(Field.New("Price", price));
        var router = session.Window.InstallActionRouter();

        var group = session.Window.FindByRole(AccessibilityRole.Group, "Price")!.Node;
        Assert.Equal(["Minimum", "Maximum"], group.Children.Select(c => c.Name));
        Assert.All(group.Children, c => Assert.Equal(AccessibilityRole.Slider, c.Role));
        Assert.Equal([(20d, 0d, 60d), (60d, 20d, 100d)], group.Children.Select(c => (c.Range!.Value.Value, c.Range.Value.Minimum, c.Range.Value.Maximum)));
        // Each where its thumb is.
        Assert.Equal(At(price, 20).X, group.Children[0].BoundingRect.X + group.Children[0].BoundingRect.Width / 2, 1);
        Assert.Equal(At(price, 60).X, group.Children[1].BoundingRect.X + group.Children[1].BoundingRect.Width / 2, 1);

        router.SetRangeValue(Low(price).Id, 45);
        router.SetRangeValue(High(price).Id, 10);   // past the other: it stops there
        session.PumpFrames(2);
        Assert.Equal((45, 45), (price.Low, price.High));
        Assert.Equal([(45, 60), (45, 45)], told);

        price.HandleNames("From", "To");
        session.PumpFrames(2);
        group = session.Window.FindByRole(AccessibilityRole.Group, "Price")!.Node;
        Assert.Equal(["From", "To"], group.Children.Select(c => c.Name));
    }

    [Fact]
    public void AClickOnItsLabel_FocusesTheLowHandle()
    {
        var price = RangeSlider.New(20, 60).Width(Width);
        using var session = Show(Field.New("Price", price));
        session.Window.Click(LayoutProbe.Descendants<TextElement>(session.Window.Window.Root!).Single(t => t.Content == "Price"));
        Assert.Same(Low(price), Focused(session));
        Assert.Equal((20, 60), (price.Low, price.High));
    }

    [Fact]
    public void ADisabledOne_StaysWhereItIs()
    {
        var price = RangeSlider.New(20, 60).Width(Width).Enabled(false);
        using var session = Show(price);
        Drag(session, price, 20, 40);
        session.PumpFrame();
        session.Window.PressKey(KeyCode.Tab);
        session.Window.PressKey(KeyCode.Tab);
        session.Window.PressKey(KeyCode.Right);
        Assert.Equal((20, 60), (price.Low, price.High));
    }

    // ──── Builds ────

    private sealed class Page : Component
    {
        public (double Low, double High) Price = (20, 60);
        public double Max = 100;
        public void Refresh() => MarkDirty();
        public override Element Build() => RangeSlider.New(Price.Low, Price.High, 0, Max).Width(Width)
            .OnValueChanged((low, high) => { Price = (low, high); MarkDirty(); });
    }

    [Fact]
    public void Rebuilt_WhileItIsDragged_ItFollowsThePointer()
    {
        var page = new Page();
        using var session = Show(page.Mount());
        var price = LayoutProbe.Descendants<RangeSliderElement>(session.Window.Window.Root!).Single();
        var (at, _) = (At(price, 20), 0);
        session.Window.MouseDown(at.X, at.Y);
        for (int value = 22; value <= 40; value += 2)
        {
            session.Window.MoveMouse(At(price, value).X, at.Y);
            session.PumpFrame();
            Assert.Equal(value, price.Low);
        }
        session.Window.MouseUp(At(price, 40).X, at.Y);
        session.PumpFrame();
        Assert.Equal((40, 60), page.Price);
        Assert.Same(price, LayoutProbe.Descendants<RangeSliderElement>(session.Window.Window.Root!).Single());
        Assert.Same(Low(price), Focused(session));

        page.Max = 50;
        page.Refresh();
        session.PumpFrames(2);
        Assert.Equal((40, 50), (price.Low, price.High));
        Assert.Equal(price.WindowBorderBox.X + Radius + 200 * 0.8f, LowMiddle(price), 1f);

        static float LowMiddle(RangeSliderElement slider) => Low(slider).WindowBorderBox.X + Radius;
    }
}
