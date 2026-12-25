using System.Globalization;
using HultUI.Core.Accessibility;
using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Components;
using HultUI.Core.Styling;
using Xunit;

namespace HultUI.Headless.Tests;

using Text = HultUI.Core.Builders.Text;

/// <summary>
/// The small built-in controls take the pointer on 24 × 24 (WCAG 2.5.8, <see cref="Element.ExtendsHitArea"/>),
/// drawn as small as before. Which of two wins is <c>PointerTargetTests</c>'s.
/// </summary>
public class PointerAreaTests
{
    private static HeadlessSession Show(Element content, bool pinned = false)
    {
        var session = HeadlessSession.Create(400, 300, options: pinned ? HeadlessOptions.Golden() : null);
        session.Window.SetRoot(Box.New().Padding(40).Width(400).Height(300).AlignItems(AlignItems.FlexStart).Children(content));
        session.PumpFrames(3);
        return session;
    }

    private static Point Centre(Element e)
    {
        var b = e.WindowBorderBox;
        return new Point(b.X + b.Width / 2, b.Y + b.Height / 2);
    }

    /// <summary>How wide and high the press area through the element's centre is, by asking the window.</summary>
    private static (float Width, float Height) PressArea(HeadlessSession session, Element element) =>
        PressArea(session, Centre(element), hit =>
        {
            while (hit is not null && !ReferenceEquals(hit, element)) hit = hit.Parent;
            return hit is not null;
        });

    private static (float Width, float Height) PressArea(HeadlessSession session, Point at, Func<Element?, bool> isIt)
    {
        return (Reach(1, 0) + Reach(-1, 0), Reach(0, 1) + Reach(0, -1));

        float Reach(int dx, int dy)
        {
            float n = 0;
            while (n < 300 && isIt(session.Window.Window.ElementAt(new Point(at.X + dx * (n + 0.25f), at.Y + dy * (n + 0.25f))))) n += 0.5f;
            return n;
        }
    }

    public static TheoryData<string> Small => ["checkbox", "radio button", "switch", "slider", "scroll bar", "upright slider bar", "handle"];

    [Theory]
    [MemberData(nameof(Small))]
    public void ASmallControl_TakesThePointerOn24_AndIsDrawnAsBefore(string name)
    {
        Element control = name switch
        {
            "checkbox" => Checkbox.New(false),
            "radio button" => RadioButton.New(),
            "switch" => ToggleSwitch.New(false),
            "slider" => Slider.New(5, 0, 10),
            "scroll bar" => new ScrollbarElement { Axis = ScrollbarAxis.Vertical, ContentLength = 100, ViewportLength = 10 }.Height(100),
            "upright slider bar" => new ScrollbarElement { Axis = ScrollbarAxis.Horizontal, ContentLength = 100, ViewportLength = 10 }.Width(100),
            _ => new SplitterHandleElement().Height(100),
        };
        using var session = Show(control);
        var box = control.WindowBorderBox;
        Assert.True(Math.Min(box.Width, box.Height) < 24, $"{name} is {box.Width} × {box.Height}: nothing to test");

        var (width, height) = PressArea(session, control);
        Assert.Equal((Math.Max(24, box.Width), Math.Max(24, box.Height)), (width, height));
        Assert.DoesNotContain(session.Window.AuditAccessibility(), f => f.Rule == AccessibilityRule.TargetSize);
    }

    [Fact]
    public void APressBesideACheckbox_TicksIt_WithTheMouseAndAFinger()
    {
        var box = Checkbox.New(false, "Wrap lines");
        using var session = Show(box);
        var at = box.WindowBorderBox;
        float above = at.Y - (24 - at.Height) / 2 + 0.5f;

        session.Window.Click(at.X + 5, above);
        Assert.True(box.IsChecked);
        session.PumpFrame(TimeSpan.FromSeconds(1));
        session.Window.Tap(at.X + 5, above);
        Assert.False(box.IsChecked);
        session.Window.Click(at.X + 5, above - 2);
        Assert.False(box.IsChecked);
    }

    /// <summary>A disabled control is no target, so the ground round it is what it stands on: the row there is
    /// clicked, and a small neighbour has it all.</summary>
    [Fact]
    public void ADisabledCheckbox_TakesNoMoreThanItsBox()
    {
        int rows = 0;
        var box = Checkbox.New(false);
        using var session = Show(Box.New().Width(200).Height(60).Padding(20).AlignItems(AlignItems.FlexStart)
            .OnClick(_ => rows++).Children(box));
        var at = box.WindowBorderBox;
        float above = at.Y - (24 - at.Height) / 2 + 0.5f;
        Assert.Equal((24f, 24f), PressArea(session, box));

        box.Enabled(false);
        Assert.Equal((at.Width, at.Height), PressArea(session, box));
        session.Window.Click(at.X + 5, above);
        Assert.Equal((false, 1), (box.IsChecked, rows));
        session.Window.Click(at.X + 5, at.Y + 5);
        Assert.Equal((false, 1), (box.IsChecked, rows));
    }

    [Fact]
    public void TheHover_TheCursor_AndTheTooltip_AreWhereThePressIs()
    {
        var box = Checkbox.New(false).Tooltip("Wrap long lines");
        using var session = Show(box);
        var at = box.WindowBorderBox;

        session.Window.MoveMouse(at.X - 2, at.Y + 9);
        session.PumpFrame(TimeSpan.FromSeconds(1));
        session.PumpFrame();
        Assert.Same(box, session.Window.Window.ElementAt(new Point(at.X - 2, at.Y + 9)));
        Assert.Equal(CursorType.Pointer, session.Window.LastCursor);
        Assert.NotEmpty(session.Window.OverlayContents);

        session.Window.MoveMouse(at.X - 5, at.Y + 9);
        session.PumpFrame(TimeSpan.FromSeconds(1));
        Assert.Equal(CursorType.Default, session.Window.LastCursor);
        Assert.Empty(session.Window.OverlayContents);
    }

    [Fact]
    public void StackedCheckboxes_ShareTheGap_AndTheAuditTellsOfThem()
    {
        Element Stack(float gap) => Flex.Column(gap: gap).Children(
            Checkbox.New(false).AccessibleName("One"), Checkbox.New(false).AccessibleName("Two"));

        using (var apart = Show(Stack(6)))
            Assert.DoesNotContain(apart.Window.AuditAccessibility(), f => f.Rule == AccessibilityRule.TargetSize);

        var stack = Stack(2);
        using var close = Show(stack);
        Element one = stack.Children[0], two = stack.Children[1];
        float middle = (one.WindowBorderBox.Bottom + two.WindowBorderBox.Y) / 2, x = one.WindowBorderBox.X + 9;
        Assert.Same(one, close.Window.Window.ElementAt(new Point(x, middle - 0.5f)));
        Assert.Same(two, close.Window.Window.ElementAt(new Point(x, middle + 0.5f)));
        Assert.Contains(close.Window.AuditAccessibility(), f => f.Rule == AccessibilityRule.TargetSize);
    }

    [Fact]
    public void ATabsCloseButton_TakesThePressFromItsTab()
    {
        var closed = new List<string>();
        var tabs = Tabs.New().ShowCloseButtons()
            .Tab(new TabItem { Label = "First", Content = () => Text.New("1"), OnClose = () => closed.Add("First") })
            .Tab(new TabItem { Label = "Second", Content = () => Text.New("2"), OnClose = () => closed.Add("Second") });
        using var session = Show(tabs);
        var close = LayoutProbe.Descendants<BoxElement>(tabs).First(b => b.AccessibleName?.StartsWith("Close", StringComparison.Ordinal) == true);
        Assert.Equal(16, close.WindowBorderBox.Width);
        Assert.Equal((24f, 24f), PressArea(session, close));

        session.Window.Click(close.WindowBorderBox.X - 3, Centre(close).Y);
        Assert.Equal(["First"], closed);
    }

    [Fact]
    public void AStepperButton_Is24Wide()
    {
        var number = NumericUpDown.New(5, 0, 10).Width(120);
        using var session = Show(number);
        var box = number.WindowContentBox;

        session.Window.Click(box.Right - 23.5f, box.Y + 3);
        Assert.Equal(6, number.Value);
        session.PumpFrame(TimeSpan.FromSeconds(1));
        session.Window.Click(box.Right - 24.5f, box.Y + 3);
        Assert.Equal(6, number.Value);
    }

    /// <summary>In a small pinned font, and in the platform's own at the theme's size: Windows' has colons so
    /// narrow that the part in the middle was 23.6 with both to itself.</summary>
    [Theory]
    [InlineData(false, true, true)]
    [InlineData(true, false, true)]
    [InlineData(true, true, true)]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    [InlineData(true, true, false)]
    public void EachPartOfATime_Is24Wide(bool twelve, bool seconds, bool pinned)
    {
        var picker = TimePicker.New(new TimeOnly(11, 11, 11));
        picker.Culture = CultureInfo.InvariantCulture;
        picker.Use12Hour = twelve;
        picker.ShowSeconds = seconds;
        if (pinned) picker.Style = new DropdownStyle { FontSize = 11 };
        using var session = Show(picker, pinned: pinned);
        var box = picker.WindowBorderBox;
        var wide = new Dictionary<TimePickerElement.Segment, float>();
        for (float x = box.X + 0.25f; x < box.Right; x += 0.5f)
        {
            session.Window.Click(x, box.Y + box.Height / 2);
            wide[picker.ActiveSegment] = wide.GetValueOrDefault(picker.ActiveSegment) + 0.5f;
        }
        Assert.Equal(twelve && seconds ? 4 : 3, wide.Count);
        Assert.All(wide, w => Assert.True(w.Value >= 24, $"{w.Key} is {w.Value} wide"));
    }

    [Fact]
    public void AComboBoxsArrow_Is24Wide()
    {
        var combo = ComboBox.New("Oslo").History(["Bergen", "Oslo"]).Width(160);
        using var session = Show(combo);
        var box = combo.WindowBorderBox;

        session.Window.Click(box.Right - 25, Centre(combo).Y);
        session.PumpFrame(TimeSpan.FromSeconds(1));
        Assert.Empty(session.Window.OverlayContents);
        session.Window.Click(box.Right - 23.5f, Centre(combo).Y);
        session.PumpFrames(2);
        Assert.NotEmpty(session.Window.OverlayContents);
    }

    [Fact]
    public void ASplitter_TakesTheGroundBesideIt_NotAButtonThere_AndTheWheelStaysThePanes()
    {
        int clicks = 0;
        var view = ScrollView.New().Width(100).Children(Box.New().Width(100).Height(900).FlexShrink(0));
        var button = Button.New("Go").OnClick(_ => clicks++);
        var handle = new SplitterHandleElement();
        using var session = Show(Flex.Row().Height(120).AlignItems(AlignItems.Stretch).Children(
            Flex.Column().Width(100).AlignItems(AlignItems.FlexEnd).Children(button), handle, view));
        var box = handle.WindowBorderBox;
        Assert.Equal(6, box.Width);

        session.Window.MoveMouse(box.X - 8, box.Bottom - 10);
        Assert.Equal(CursorType.ResizeEW, session.Window.LastCursor);
        session.Window.MoveMouse(box.Right + 8, box.Bottom - 10);
        Assert.Equal(CursorType.ResizeEW, session.Window.LastCursor);

        // The button keeps all of itself.
        Assert.Equal(box.X, button.WindowBorderBox.Right);
        session.Window.Click(box.X - 1, Centre(button).Y);
        Assert.Equal(1, clicks);

        session.Window.Wheel(box.Right + 8, box.Bottom - 10, 0, -3);
        session.PumpFrames(30);
        Assert.True(view.ScrollOffsetY > 0);
    }

    [Fact]
    public void BesideAScrollViewsThumb_ItIsGrabbed_BesideTheTrackNothingMoves()
    {
        var pressed = 0;
        var content = Box.New().Height(1000).FlexShrink(0);
        var view = ScrollView.New().Width(200).Height(200).Children(content);
        using var session = Show(view);
        var box = view.WindowBorderBox;

        // Beside the track, where a press on the bar jumps.
        session.Window.Click(box.Right - 18, box.Bottom - 10);
        session.PumpFrame(TimeSpan.FromSeconds(1));
        Assert.Equal(0, view.ScrollOffsetY);

        session.Window.Drag(new Point(box.Right - 23, box.Y + 10), new Point(box.Right - 23, box.Y + 60));
        session.PumpFrames(2);
        Assert.InRange(view.ScrollOffsetY, 200, 300);   // 50 of 200, of 1000

        // Content that takes presses keeps them.
        view.ScrollOffsetY = 0;
        content.OnClick(_ => pressed++);
        session.PumpFrame(TimeSpan.FromSeconds(1));
        session.Window.Click(box.Right - 18, box.Y + 10);
        Assert.Equal(1, pressed);
        Assert.False(view.IsDraggingScrollbar);
    }

    private sealed class Columns : Component
    {
        public readonly TableView<string> Table;
        public Columns() => Table = new TableView<string>(
        [
            new TableColumn<string> { Id = "name", Header = "Name", Width = 120, Text = e => e },
            new TableColumn<string> { Id = "size", Header = "Size", Width = 90, Text = e => e },
        ], MarkDirty);
        public override Element Build() => Flex.Column().Width(320).Height(150).Children(Table.Header(), Table.Body(["a", "b"]).FlexGrow(1));
    }

    [Fact]
    public void AColumnsEdge_ReachesOverItsOwnHeader_NotTheNext()
    {
        using var session = Show(new Columns().Mount());
        var name = session.Window.FindByAutomationId("column-name")!.Element.WindowBorderBox;
        var size = session.Window.FindByAutomationId("column-size")!.Element.WindowBorderBox;

        CursorType At(float x) { session.Window.MoveMouse(x, name.Y + name.Height / 2); return session.Window.LastCursor; }
        float left = name.Right;
        while (At(left - 0.25f) == CursorType.ColResize) left -= 0.5f;
        Assert.InRange(name.Right - left, 14, 24);
        Assert.NotEqual(CursorType.ColResize, At(size.X + 5));
    }

    [Fact]
    public void APressBesideTheAnchorOfAPopup_ClosesItAndDoesNotOpenItAgain()
    {
        var popover = new Popover(() => Text.New("Inside").Width(100).Height(60));
        var anchor = Box.New().Width(12).Height(12).ExtendsHitArea();
        anchor.OnClick(_ => popover.Open(anchor));
        using var session = Show(anchor);
        var at = Centre(anchor);

        session.Window.Click(at.X, at.Y - 10);
        session.PumpFrames(2);
        Assert.NotEmpty(session.Window.OverlayContents);
        session.PumpFrame(TimeSpan.FromSeconds(1));
        session.Window.Click(at.X, at.Y - 10);
        session.PumpFrames(2);
        session.PumpFrame(TimeSpan.FromSeconds(1));
        Assert.Empty(session.Window.OverlayContents);
    }

    /// <summary>What a reader finds at a point is the element whose rectangle, which it is told, has the point.</summary>
    [Fact]
    public void AReader_IsToldOfTheDrawnBox()
    {
        var box = Checkbox.New(false).AccessibleName("Wrap");
        using var session = Show(box);
        var node = Assert.Single(Nodes(session.Window.AccessibilityTree), n => n.Role == AccessibilityRole.Checkbox);
        Assert.Equal((18f, 18f), (node.BoundingRect.Width, node.BoundingRect.Height));
    }

    private static IEnumerable<AccessibilityNode> Nodes(AccessibilityNode node) => node.Children.SelectMany(Nodes).Prepend(node);
}
