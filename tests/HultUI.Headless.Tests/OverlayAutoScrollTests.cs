using HultUI.Core.Builders;
using HultUI.Core.Dialogs;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Primitives;
using Xunit;

namespace HultUI.Headless.Tests;

/// <summary>
/// Middle-button autoscroll in an overlay. Each frame the window checks that the view the press
/// took is still the one on screen, and finds it again if a rebuild replaced it. The check asked
/// whether the view was in the main tree, which an overlay's never is, so every frame it found
/// the view again from wherever the pointer had gone. Moving the pointer away from the anchor
/// is the gesture, so the pointer was soon off the view. In a dialog that found the scrim and
/// stopped; over a second view it took that one, jumping it to the first one's offset; from a
/// popover it scrolled the page underneath.
/// </summary>
public class OverlayAutoScrollTests
{
    // Matches Window.AutoScrollDeadZone / AutoScrollGain, as MiddleClickAutoScrollTests has them.
    private const float DeadZone = 14f;
    private const float Gain = 9f;

    private static float ExpectedScroll(float dy, double seconds) =>
        (Math.Abs(dy) - DeadZone) * Gain * (float)seconds * Math.Sign(dy);

    private static void Pump(HeadlessSession session, double seconds)
    {
        int frames = (int)Math.Round(seconds * 60);
        for (int i = 0; i < frames; i++) session.PumpFrame();
    }

    // 400 of content in a 100-tall view (maxScroll 300).
    private static ScrollViewElement TallView(float width = 240f) =>
        ScrollView.New().Width(width).Height(100f).Children(Box.New().Height(400f).FlexShrink(0));

    private sealed class Page : System.IDisposable
    {
        public readonly HeadlessSession Session = HeadlessSession.Create(500, 400);
        public readonly ScrollViewElement Root = TallView(500f).Height(400f);

        public Page()
        {
            Root.ReplaceChildren(Box.New().Height(1600f).FlexShrink(0));
            Session.Window.SetRoot(Root);
            Session.PumpFrame();
        }

        public void Dispose() => Session.Dispose();

        public IOverlayHost Host => Root.OverlayHost!;
        public HeadlessWindow Window => Session.Window;

        public (BoxElement Panel, IDialogController<string> Controller) ShowDialog(params Element[] children)
        {
            BoxElement? panel = null;
            IDialogController<string>? controller = null;
            _ = Dialog.Show<string>(Host, c =>
            {
                controller = c;
                panel = Box.New().Width(240).Children(children);
                return panel;
            });
            Session.PumpFrame();
            return (panel!, controller!);
        }
    }

    private static Point Middle(Element e) =>
        new(e.WindowBorderBox.X + e.WindowBorderBox.Width / 2f, e.WindowBorderBox.Y + e.WindowBorderBox.Height / 2f);

    [Fact]
    public void InADialog_ThePointerLeavingTheView_KeepsScrollingIt()
    {
        using var page = new Page();
        var view = TallView();
        page.ShowDialog(view);
        var anchor = Middle(view);

        page.Window.MouseDown(anchor.X, anchor.Y, MouseButton.Middle);
        page.Window.MoveMouse(anchor.X, anchor.Y + 60f);   // below the view, over the scrim
        Pump(page.Session, 0.5);

        Assert.Equal(ExpectedScroll(60f, 0.5), view.ScrollOffsetY, 0);
        Assert.Equal(0f, page.Root.ScrollOffsetY);
        page.Window.MouseUp(anchor.X, anchor.Y + 60f, MouseButton.Middle);
    }

    [Fact]
    public void InADialog_ThePointerOverASecondView_LeavesThatViewAlone()
    {
        using var page = new Page();
        var first = TallView();
        var second = TallView();
        page.ShowDialog(first, second);
        var anchor = Middle(first);
        var over = Middle(second);

        page.Window.MouseDown(anchor.X, anchor.Y, MouseButton.Middle);
        page.Window.MoveMouse(over.X, over.Y);
        Pump(page.Session, 0.25);

        Assert.Equal(0f, second.ScrollOffsetY);
        Assert.Equal(ExpectedScroll(over.Y - anchor.Y, 0.25), first.ScrollOffsetY, 0);
        page.Window.MouseUp(over.X, over.Y, MouseButton.Middle);
    }

    [Fact]
    public void InAPopover_ThePointerLeavingIt_ScrollsThePopoverNotThePage()
    {
        using var page = new Page();
        var view = TallView(120f);
        page.Host.ShowOverlay(view, 250, 10);
        page.Session.PumpFrame();
        var anchor = Middle(view);

        page.Window.MouseDown(anchor.X, anchor.Y, MouseButton.Middle);
        page.Window.MoveMouse(100f, anchor.Y + 60f);   // left of the popover, over the page
        Pump(page.Session, 0.25);

        Assert.Equal(0f, page.Root.ScrollOffsetY);
        Assert.True(view.ScrollOffsetY > 0f, "the popover's view should have scrolled");
        page.Window.MouseUp(100f, anchor.Y + 60f, MouseButton.Middle);
    }

    /// <summary>A rebuild that replaces the view mid-gesture: it is found again where the press
    /// anchored, not under the pointer, which by then is off the view.</summary>
    [Fact]
    public void AViewReplacedInADialog_IsFoundAgainAtTheAnchor()
    {
        using var page = new Page();
        var captured = TallView();
        var (panel, _) = page.ShowDialog(captured);
        var anchor = Middle(captured);

        page.Window.MouseDown(anchor.X, anchor.Y, MouseButton.Middle);
        page.Window.MoveMouse(anchor.X, anchor.Y + 60f);
        Pump(page.Session, 0.25);
        float before = captured.ScrollOffsetY;
        Assert.True(before > 0f, "it never started scrolling");

        var live = TallView();
        panel.ReplaceChildren(live);
        Pump(page.Session, 0.25);

        Assert.True(live.ScrollOffsetY > before,
            $"the gesture did not carry on in the view that replaced it (live {live.ScrollOffsetY:0}, was {before:0})");
        Assert.Equal(0f, page.Root.ScrollOffsetY);
        page.Window.MouseUp(anchor.X, anchor.Y + 60f, MouseButton.Middle);
    }

    /// <summary>A dialog closed mid-gesture ends it: the page under the anchor is not the view
    /// the press took, and scrolling it, carrying the dialog view's offset across, was wrong.</summary>
    [Fact]
    public void ADialogClosedMidGesture_EndsIt()
    {
        using var page = new Page();
        var view = TallView();
        var (_, controller) = page.ShowDialog(view);
        var anchor = Middle(view);

        page.Window.MouseDown(anchor.X, anchor.Y, MouseButton.Middle);
        page.Window.MoveMouse(anchor.X, anchor.Y + 60f);
        Pump(page.Session, 0.25);
        Assert.True(view.ScrollOffsetY > 0f, "it never started scrolling");

        controller.Close("closed");
        Pump(page.Session, 0.25);

        Assert.Equal(0f, page.Root.ScrollOffsetY);
        page.Window.MouseUp(anchor.X, anchor.Y + 60f, MouseButton.Middle);
    }
}
