using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Primitives;
using Xunit;

namespace HultUI.Headless.Tests;

/// <summary>
/// A reader's scroll-into-view (UIA ScrollItem, TalkBack's show-on-screen) of an element inside a
/// scroll view that is itself inside one shows it in both. Layout boxes are unscrolled at every
/// level, so in the outer view the element stands at its layout place less the inner view's
/// offset. Read from the layout box alone, the outer view revealed a band the inner offset away:
/// the inner pane, and the element in it, ended off screen.
/// </summary>
public class A11yScrollIntoViewNestedTests
{
    private static bool Inside(Rect box, Rect view) =>
        box.X >= view.X - 0.5f && box.Right <= view.Right + 0.5f
        && box.Y >= view.Y - 0.5f && box.Bottom <= view.Bottom + 0.5f;

    private static void AssertShown(Element field, ScrollViewElement inner, ScrollViewElement outer)
    {
        var box = field.WindowBorderBox;
        Assert.True(Inside(box, inner.WindowContentBox),
            $"the field at {box} is outside the inner view's {inner.WindowContentBox}");
        Assert.True(Inside(box, outer.WindowContentBox),
            $"the field at {box} is outside the outer view's {outer.WindowContentBox}");
    }

    [Fact]
    public void AFieldInAScrolledPanelOnAScrollingPage_ShowsInBoth()
    {
        using var session = HeadlessSession.Create(400, 300);
        var actions = session.Window.InstallActionRouter();

        // The page: 600 above the panel, the 200-tall panel, 600 below. The panel: 1000 above the
        // field, the field, 400 below.
        var field = Box.New().Height(40f).FlexShrink(0);
        var inner = ScrollView.New().Height(200f).FlexShrink(0).Children(
            Box.New().Height(1000f).FlexShrink(0), field, Box.New().Height(400f).FlexShrink(0));
        var outer = ScrollView.New().Height(300f).Children(
            Box.New().Height(600f).FlexShrink(0), inner, Box.New().Height(600f).FlexShrink(0));
        session.Application.SetRoot(outer);
        session.PumpFrames(2);

        inner.ScrollOffsetY = 300f;   // scrolled, the field still below its viewport
        session.PumpFrames(2);

        actions.ScrollElementIntoView(field.Id);
        session.PumpFrames(2);

        AssertShown(field, inner, outer);
    }

    [Fact]
    public void AFieldInAScrolledStripOnASidewaysPage_ShowsInBoth()
    {
        using var session = HeadlessSession.Create(400, 300);
        var actions = session.Window.InstallActionRouter();

        // As above, across: 600 left of the strip, the 200-wide strip, 600 right. The strip: 1000
        // left of the field, the field, 400 right.
        var field = Box.New().Width(40f).Height(40f).FlexShrink(0);
        var inner = ScrollView.Horizontal().Width(200f).Height(80f).FlexShrink(0).Children(
            Box.New().Width(1000f).Height(40f).FlexShrink(0), field, Box.New().Width(400f).Height(40f).FlexShrink(0));
        var outer = ScrollView.Horizontal().Width(400f).Height(300f).Children(
            Box.New().Width(600f).Height(40f).FlexShrink(0), inner, Box.New().Width(600f).Height(40f).FlexShrink(0));
        session.Application.SetRoot(outer);
        session.PumpFrames(2);

        inner.ScrollOffsetX = 300f;
        session.PumpFrames(2);

        actions.ScrollElementIntoView(field.Id);
        session.PumpFrames(2);

        AssertShown(field, inner, outer);
    }
}
