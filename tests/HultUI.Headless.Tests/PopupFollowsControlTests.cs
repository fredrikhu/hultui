using System.Globalization;
using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using Xunit;

namespace HultUI.Headless.Tests;

/// <summary>
/// A dropdown's open list and a date picker's open calendar follow their control: when the window
/// changes size and when the page under them scrolls, they stay under it, as they opened. They were
/// placed once, at the point under the control where they opened, and stayed there: a window made
/// 200 px smaller left the list 100 px right of its control, and a page scrolled by 120 px left it
/// 122 px under it. Where they open is unchanged.
/// </summary>
public class PopupFollowsControlTests
{
    private static readonly string[] Options = ["Alpha", "Beta", "Gamma", "Delta", "Epsilon"];

    private static DatePickerElement Picker(bool typing = false)
    {
        var picker = DatePicker.New(new DateOnly(2026, 9, 15));
        picker.Today = new DateOnly(2026, 9, 15);
        picker.Culture = CultureInfo.InvariantCulture;
        picker.FirstDayOfWeek = DayOfWeek.Monday;
        if (typing)
        {
            picker.Format = "yyyy-MM-dd";
            picker.AllowTyping = true;
        }
        return picker;
    }

    private static Rect Popup(HeadlessSession session) => Assert.Single(session.Window.OverlayContents).WindowBorderBox;

    /// <summary>Under the control, 2 px down (the theme's gap), at its left edge.</summary>
    private static void AssertUnder(Element control, Rect popup)
    {
        var box = control.WindowBorderBox;
        Assert.Equal(box.X, popup.X, 0.01f);
        Assert.Equal(box.Bottom + 2f, popup.Y, 0.01f);
    }

    private static void FollowsThroughAResize(Func<Element> make)
    {
        using var session = HeadlessSession.Create(800, 600);
        var control = make();
        session.Window.SetRoot(Flex.Column().AlignItems(AlignItems.Center).JustifyContent(JustifyContent.Center)
            .Children(control));
        session.PumpFrame();
        session.Window.Click(control);
        session.PumpFrames(2);
        var opened = Popup(session);
        AssertUnder(control, opened);

        // The control is centred, so a smaller window moves it up and left by half the change.
        session.Window.SetClientSize(600, 560);
        session.PumpFrames(2);
        Assert.Equal(-100f, control.WindowBorderBox.X - (opened.X), 0.01f);
        AssertUnder(control, Popup(session));

        // Too small for it under the control: moved up into the window, as when it opens there.
        session.Window.SetClientSize(400, 260);
        session.PumpFrames(2);
        var squeezed = Popup(session);
        Assert.Equal(control.WindowBorderBox.X, squeezed.X, 0.01f);
        Assert.Equal(260f, squeezed.Bottom, 0.01f);
        Assert.True(squeezed.Y >= 0f);

        session.Window.SetClientSize(800, 600);
        session.PumpFrames(2);
        Assert.Equal(opened, Popup(session));
    }

    private static void FollowsThroughAScroll(Func<Element> make)
    {
        using var session = HeadlessSession.Create(800, 600);
        var control = make();
        var scroll = ScrollView.New().Height(600f).Children(
            Box.New().Height(200f).FlexShrink(0),
            Box.New().Padding(new Thickness(20)).FlexShrink(0).Children(control),
            Box.New().Height(1200f).FlexShrink(0));
        session.Window.SetRoot(scroll);
        session.PumpFrames(2);
        session.Window.Click(control);
        session.PumpFrames(2);
        float opened = Popup(session).Y;
        AssertUnder(control, Popup(session));

        scroll.ScrollOffsetY = 120f;
        session.PumpFrames(2);
        AssertUnder(control, Popup(session));
        Assert.Equal(opened - 120f, Popup(session).Y, 0.01f);

        // The wheel over the page, beside the open list.
        session.Window.Wheel(700, 500, 0, -2);
        session.PumpFrames(2);
        Assert.Equal(200f, scroll.ScrollOffsetY);
        AssertUnder(control, Popup(session));

        // Scrolled up past the window's top edge, the control leaves its popup on screen.
        scroll.ScrollOffsetY = 260f;
        session.PumpFrames(2);
        Assert.True(control.WindowBorderBox.Bottom < 0f);
        Assert.Equal(0f, Popup(session).Y);
    }

    [Fact]
    public void ADropdownsList_FollowsItsControl_WhenTheWindowChangesSize() =>
        FollowsThroughAResize(() => Dropdown.New(Options, 0));

    [Fact]
    public void ADropdownsList_FollowsItsControl_WhenThePageScrolls() =>
        FollowsThroughAScroll(() => Dropdown.New(Options, 0));

    [Fact]
    public void ADatePickersCalendar_FollowsItsField_WhenTheWindowChangesSize() =>
        FollowsThroughAResize(() => Picker());

    [Fact]
    public void ADatePickersCalendar_FollowsItsField_WhenThePageScrolls() =>
        FollowsThroughAScroll(() => Picker());

    /// <summary>A list whose control a rebuild took away closes after the frame, rather than staying
    /// open against nothing.</summary>
    [Fact]
    public void AListWhoseControlLeavesTheTree_Closes()
    {
        using var session = HeadlessSession.Create(800, 600);
        var dropdown = Dropdown.New(Options, 0);
        var holder = Box.New().Padding(new Thickness(40)).Children(dropdown);
        session.Window.SetRoot(holder);
        session.PumpFrame();
        session.Window.Click(dropdown);
        session.PumpFrame();
        Assert.True(dropdown.IsOpen);

        session.Window.SetRoot(Box.New().Padding(new Thickness(40)).Children(HultUI.Core.Builders.Text.New("Gone")));
        session.PumpFrames(2);
        Assert.False(dropdown.IsOpen);
        Assert.Empty(session.Window.OverlayContents);
    }

    /// <summary>
    /// The calendar is anchored, and a press on its anchor only closes it, so the field does not
    /// open it again: but a press on a typed date's part closes the calendar and puts the keyboard
    /// on that part, as before the calendar followed its field. A press on the chevron only closes it.
    /// </summary>
    [Fact]
    public void APressOnATypedDate_ClosesTheCalendar_AndPicksThePart()
    {
        using var session = HeadlessSession.Create(800, 600);
        var picker = Picker(typing: true);
        session.Window.SetRoot(Box.New().Padding(new Thickness(40)).Children(picker));
        session.PumpFrame();
        picker.Focus();
        picker.FocusSegment(DatePickerElement.Segment.Day);
        var box = picker.WindowBorderBox;

        session.Window.PressKey(KeyCode.F4);
        session.PumpFrame();
        Assert.True(picker.IsOpen);
        session.Window.Click(box.X + 6, box.Y + box.Height / 2);   // the year
        session.PumpFrame();
        Assert.False(picker.IsOpen);
        Assert.Equal(DatePickerElement.Segment.Year, picker.ActiveSegment);

        session.Window.PressKey(KeyCode.F4);
        session.PumpFrame();
        Assert.True(picker.IsOpen);
        session.Window.Click(box.Right - 4, box.Y + box.Height / 2);   // the chevron
        session.PumpFrames(2);
        Assert.False(picker.IsOpen);
        Assert.Equal(DatePickerElement.Segment.Year, picker.ActiveSegment);
    }
}
