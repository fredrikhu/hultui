using HultUI.Core.Accessibility;
using HultUI.Core.Builders;
using HultUI.Core.Components;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Styling;
using Xunit;

namespace HultUI.Headless.Tests;

/// <summary>
/// The split is app state and the panes are rebuilt from it, so what these check is that
/// a drag survives the rebuild it causes — a size written onto the element would be
/// correct for one frame and then gone.
/// </summary>
public class PaneSplitterTests
{
    private sealed class TwoPanes : Component
    {
        public readonly PaneSplitter Split;
        public int Commits;
        public ComponentHost? Host;
        public bool WithoutHandle;
        /// <summary>Presses, clicks and menu choices on the panes.</summary>
        public int Heard;

        public TwoPanes(SplitterAxis axis = SplitterAxis.Horizontal)
        {
            Split = new PaneSplitter(MarkDirty, () => Commits++, 100, 400, 200, axis);
        }

        public void Refresh() => MarkDirty();

        public override Element Build()
        {
            var handle = Split.Handle();
            if (Split.Axis == SplitterAxis.Horizontal)
            {
                var left = Listening(Box.New().Width(Dimension.Px(Split.Size)).FlexShrink(0));
                var right = Listening(Box.New().FlexGrow(1));
                return Flex.Row().AlignItems(AlignItems.Stretch).Height(Dimension.Px(600))
                    .Children(WithoutHandle ? [left, right] : [left, handle, right]);
            }
            var top = Box.New().Height(Dimension.Px(Split.Size)).FlexShrink(0);
            return Flex.Column().AlignItems(AlignItems.Stretch).Children(top, handle, Box.New().FlexGrow(1));
        }

        private Element Listening(Element pane)
        {
            pane.On<PointerDownEvent>(_ => Heard++);
            pane.On<ClickEvent>(_ => Heard++);
            pane.ContextMenuItems = () => [new ContextMenuItem { Label = "Not now", Action = () => Heard++ }];
            return pane;
        }

        // The live elements, not the ones the last Build returned: a rebuild patches the
        // tree in place and the returned twins are detached.
        public Element Left => Host!.Children[0].Children[0];
        public SplitterHandleElement Handle => (SplitterHandleElement)Host!.Children[0].Children[1];
    }

    private static (HeadlessSession session, TwoPanes panes) Mount(SplitterAxis axis = SplitterAxis.Horizontal)
    {
        var session = HeadlessSession.Create(width: 800, height: 600);
        var panes = new TwoPanes(axis);
        var host = panes.Mount();
        panes.Host = host;
        panes.Split.AttachDrag(host);
        session.Window.SetRoot(host);
        session.PumpFrame();
        return (session, panes);
    }

    private static Point Center(Element e)
    {
        var b = e.Layout.AbsoluteBorderBox;
        return new Point(b.X + b.Width / 2f, b.Y + b.Height / 2f);
    }

    [Fact]
    public void Dragging_ResizesThePane_AndCommitsOnce()
    {
        var (session, panes) = Mount();
        using var _ = session;
        var mid = Center(panes.Handle);

        session.Window.MouseDown(mid.X, mid.Y);
        session.Window.MoveMouse(mid.X + 30, mid.Y);
        session.PumpFrame();
        session.Window.MoveMouse(mid.X + 90, mid.Y);
        session.PumpFrame();
        Assert.True(panes.Split.IsDragging);
        Assert.Equal(0, panes.Commits);

        session.Window.MouseUp(mid.X + 90, mid.Y);
        session.PumpFrames(2);

        Assert.Equal(290, panes.Split.Size, 1);
        Assert.Equal(290, panes.Left.Layout.AbsoluteBorderBox.Width, 1);
        Assert.False(panes.Split.IsDragging);
        Assert.Equal(1, panes.Commits);
    }

    [Fact]
    public void TheDragIsClamped_SoNeitherPaneIsSqueezedAway()
    {
        var (session, panes) = Mount();
        using var _ = session;
        var mid = Center(panes.Handle);

        session.Window.MouseDown(mid.X, mid.Y);
        session.Window.MoveMouse(4, mid.Y);
        session.PumpFrames(2);
        Assert.Equal(100, panes.Split.Size, 1);
        session.Window.MoveMouse(796, mid.Y);
        session.Window.MouseUp(796, mid.Y);
        session.PumpFrames(2);
        Assert.Equal(400, panes.Split.Size, 1);
    }

    [Fact]
    public void AMoveWithNoGrab_DoesNotResize()
    {
        var (session, panes) = Mount();
        using var _ = session;
        var mid = Center(panes.Handle);
        session.Window.MoveMouse(mid.X, mid.Y);
        session.Window.MoveMouse(mid.X + 120, mid.Y);
        session.PumpFrames(2);
        Assert.Equal(200, panes.Split.Size, 1);
    }

    [Fact]
    public void ArrowKeys_MoveTheSplit_AndCommitEachStep()
    {
        var (session, panes) = Mount();
        using var _ = session;
        var mid = Center(panes.Handle);
        session.Window.Click(mid.X, mid.Y);        // focus the handle
        session.PumpFrames(2);

        session.Window.PressKey(KeyCode.Right);
        session.PumpFrame();
        Assert.Equal(210, panes.Split.Size, 1);
        session.Window.PressKey(KeyCode.Right, KeyModifiers.Shift);
        session.PumpFrame();
        Assert.Equal(260, panes.Split.Size, 1);
        session.Window.PressKey(KeyCode.Home);
        session.PumpFrame();
        Assert.Equal(100, panes.Split.Size, 1);
        Assert.Equal(3, panes.Commits);
    }

    [Fact]
    public void Vertical_DragsUpAndDown()
    {
        var (session, panes) = Mount(SplitterAxis.Vertical);
        using var _ = session;
        var mid = Center(panes.Handle);
        Assert.Equal(6, panes.Handle.Layout.AbsoluteBorderBox.Height, 1);
        Assert.Equal(800, panes.Handle.Layout.AbsoluteBorderBox.Width, 1);

        session.Window.MouseDown(mid.X, mid.Y);
        session.Window.MoveMouse(mid.X, mid.Y + 50);
        session.Window.MouseUp(mid.X, mid.Y + 50);
        session.PumpFrames(2);
        Assert.Equal(250, panes.Split.Size, 1);
        Assert.Equal(250, panes.Left.Layout.AbsoluteBorderBox.Height, 1);
    }

    [Fact]
    public void ReadsAsASeparator()
    {
        var (session, _) = Mount();
        using var s = session;
        Assert.NotNull(session.Window.FindByRole(AccessibilityRole.Separator, "Resize"));
    }

    // ── To a screen reader (plan 25, step 0.5) ──

    private static AccessibleRange Range(TwoPanes panes) => AccessibleRange.Of(panes.Handle);

    [Fact]
    public void TheHandlesValue_IsThePanesSize_AndAReaderCanSetIt()
    {
        var (session, panes) = Mount();
        using var _ = session;
        Assert.Equal(new AccessibleRange(200, 100, 400, 10, 50, false), Range(panes));

        ((IRangeValueElement)panes.Handle).SetAccessibleValue(300);
        session.PumpFrame();
        Assert.Equal(300, panes.Left.Layout.AbsoluteBorderBox.Width);
        Assert.Equal(300, Range(panes).Value);
        Assert.Equal(1, panes.Commits);

        ((IRangeValueElement)panes.Handle).SetAccessibleValue(9000);
        session.PumpFrame();
        Assert.Equal(400, Range(panes).Value);
    }

    [Fact]
    public void AnArrowKey_IsToldAsAChangeOfTheValue()
    {
        var (session, panes) = Mount();
        using var _ = session;
        var bridge = session.Window.InstallAccessibilityBridge();
        session.PumpFrame();
        panes.Handle.Focus();
        session.PumpFrame(TimeSpan.FromSeconds(1));
        bridge.ClearDiffs();

        session.Window.PressKey(KeyCode.Right);
        for (int i = 0; i < 6; i++) session.PumpFrame(TimeSpan.FromMilliseconds(100));

        var change = Assert.Single(bridge.Diffs.SelectMany(d => d.PropertyChanged),
            p => p.PropertyName == AccessibilityProperties.RangeValue);
        Assert.Equal((AccessibilityRole.Separator, 210d), (change.Node.Role, change.Node.Range!.Value.Value));
    }

    /// <summary>A handle an app made without a splitter has no value to give, and none to set.</summary>
    [Fact]
    public void AHandleOfNoSplitter_IsReadOnly()
    {
        IRangeValueElement handle = new SplitterHandleElement();
        Assert.True(handle.IsReadOnly);
        handle.SetAccessibleValue(5);
    }

    // ── Without dragging (plan 25, step 2.7; WCAG 2.5.7) ──

    [Fact]
    public void AClickPicksTheBorderUp_ItFollowsThePointer_AndTheNextClickPlacesIt()
    {
        var (session, panes) = Mount();
        using var _ = session;
        var window = session.Window;
        var mid = Center(panes.Handle);

        window.Click(mid.X, mid.Y);
        session.PumpFrame();
        Assert.True(panes.Split.IsPickedUp);
        Assert.True(panes.Handle.IsPickedUp);

        window.MoveMouse(mid.X + 40, mid.Y);
        session.PumpFrame();
        window.MoveMouse(mid.X + 90, mid.Y + 200);
        session.PumpFrame();
        Assert.Equal(290, panes.Left.Layout.AbsoluteBorderBox.Width, 1);
        Assert.Equal(0, panes.Commits);

        window.Click(mid.X + 90, mid.Y + 200);
        session.PumpFrame();
        Assert.False(panes.Split.IsPickedUp);
        Assert.False(panes.Split.IsDragging);
        Assert.False(panes.Handle.IsPickedUp);
        Assert.Equal(290, panes.Split.Size, 1);
        Assert.Equal(1, panes.Commits);

        window.MoveMouse(mid.X, mid.Y);
        session.PumpFrame();
        Assert.Equal(290, panes.Split.Size, 1);
    }

    /// <summary>A finger sends no moves between two taps: the second one says where.</summary>
    [Fact]
    public void ATapPicksTheBorderUp_AndTheNextTapPlacesItWhereItLands()
    {
        var (session, panes) = Mount();
        using var _ = session;
        var mid = Center(panes.Handle);

        session.Window.Tap(mid.X, mid.Y);
        session.PumpFrame();
        Assert.True(panes.Split.IsPickedUp);

        session.Window.Tap(mid.X + 120, 400);
        session.PumpFrame();
        Assert.False(panes.Split.IsPickedUp);
        Assert.Equal(320, panes.Left.Layout.AbsoluteBorderBox.Width, 1);
        Assert.Equal(1, panes.Commits);
    }

    /// <summary>The press that places it belongs to the border alone, whatever it lands on.</summary>
    [Theory]
    [InlineData(MouseButton.Left)]
    [InlineData(MouseButton.Right)]
    public void TheClickThatPlacesIt_PressesNothingElse(MouseButton button)
    {
        var (session, panes) = Mount();
        using var _ = session;
        var window = session.Window;
        var mid = Center(panes.Handle);

        window.Click(mid.X, mid.Y);
        window.Click(mid.X + 60, mid.Y, button);
        session.PumpFrame();
        Assert.Equal((0, 260f), (panes.Heard, MathF.Round(panes.Split.Size)));
        Assert.Empty(window.OverlayContents);
        Assert.True(panes.Handle.IsFocused);

        window.Click(mid.X + 200, mid.Y);
        session.PumpFrame();
        Assert.Equal(2, panes.Heard);
    }

    public enum Ends { Escape, Back, WindowLosesFocus, HandleGoes, Disabled }

    [Theory]
    [InlineData(Ends.Escape)]
    [InlineData(Ends.Back)]
    [InlineData(Ends.WindowLosesFocus)]
    [InlineData(Ends.HandleGoes)]
    [InlineData(Ends.Disabled)]
    public void APickedUpBorder_GoesBack(Ends how)
    {
        var (session, panes) = Mount();
        using var _ = session;
        var window = session.Window;
        var mid = Center(panes.Handle);

        window.Click(mid.X, mid.Y);
        window.MoveMouse(mid.X + 90, mid.Y);
        session.PumpFrame();
        Assert.Equal(290, panes.Split.Size, 1);

        switch (how)
        {
            case Ends.Escape: window.PressKey(KeyCode.Escape); break;
            case Ends.Back: window.PressKey(KeyCode.Back); break;
            case Ends.WindowLosesFocus: window.Deactivate(); break;
            case Ends.HandleGoes: panes.WithoutHandle = true; panes.Refresh(); break;
            case Ends.Disabled: panes.Handle.Enabled(false); break;
        }
        session.PumpFrames(3);
        if (how == Ends.Disabled) Assert.Equal(CursorType.Default, window.LastCursor);   // of what the pointer is over now
        Assert.False(panes.Split.IsDragging);
        Assert.Equal(200, panes.Split.Size);
        Assert.Equal(200, panes.Left.Layout.AbsoluteBorderBox.Width, 1);
        Assert.Equal(0, panes.Commits);

        // And the pointer is free again.
        window.MoveMouse(60, 60);
        window.Click(60, 60);
        session.PumpFrame();
        Assert.Equal((2, 200f), (panes.Heard, panes.Split.Size));
    }

    /// <summary>A key goes on from where the pointer took it, and ends the picking up: the border would
    /// jump back to the pointer at its next move.</summary>
    [Fact]
    public void AnArrowKey_PlacesAPickedUpBorder_ThenMovesIt()
    {
        var (session, panes) = Mount();
        using var _ = session;
        var window = session.Window;
        var mid = Center(panes.Handle);

        window.Click(mid.X, mid.Y);
        window.MoveMouse(mid.X + 90, mid.Y);
        window.PressKey(KeyCode.Right);
        session.PumpFrame();
        Assert.Equal(300, panes.Split.Size, 1);
        Assert.False(panes.Split.IsPickedUp);

        window.MoveMouse(mid.X + 150, mid.Y);
        session.PumpFrame();
        Assert.Equal(300, panes.Split.Size, 1);
    }

    /// <summary>A hand that shakes moves a little in any click; one that means to drag goes further.</summary>
    [Theory]
    [InlineData(3, true)]
    [InlineData(6, false)]
    public void AClickIsAPressThatWentNowhere(float travel, bool picksUp)
    {
        var (session, panes) = Mount();
        using var _ = session;
        var mid = Center(panes.Handle);

        session.Window.MouseDown(mid.X, mid.Y);
        session.Window.MoveMouse(mid.X + travel, mid.Y);
        session.Window.MouseUp(mid.X, mid.Y);
        session.PumpFrame();
        Assert.Equal(picksUp, panes.Split.IsPickedUp);
    }

    [Fact]
    public void AReaderIsToldThatItWasPickedUp_Placed_AndPutBack()
    {
        var (session, panes) = Mount();
        using var _ = session;
        var bridge = session.Window.InstallAccessibilityBridge();
        session.PumpFrame();
        var mid = Center(panes.Handle);
        string Said()
        {
            session.PumpFrame();
            string said = string.Join(" | ", bridge.Announcements.Select(a => a.Text));
            bridge.ClearAnnouncements();
            return said;
        }

        session.Window.Click(mid.X, mid.Y);
        Assert.Equal("Picked up. Click to place it, Escape to put it back", Said());
        session.Window.Click(mid.X + 50, mid.Y);
        Assert.Equal("Placed", Said());
        mid = Center(panes.Handle);
        session.Window.Click(mid.X, mid.Y);
        Said();
        session.Window.PressKey(KeyCode.Escape);
        Assert.Equal("Put back", Said());
    }

    /// <summary>With no button held, nothing but this says the border hangs on the pointer.</summary>
    [Fact]
    public void APickedUpHandle_DrawsALine()
    {
        var (session, panes) = Mount();
        using var _ = session;
        var mid = Center(panes.Handle);
        session.Window.Click(mid.X, mid.Y);
        session.Window.MoveMouse(mid.X + 100, mid.Y);
        session.PumpFrame();

        var box = panes.Handle.Layout.AbsoluteBorderBox;
        using var pixels = session.Window.CapturePixels();
        using var bitmap = SkiaSharp.SKBitmap.FromImage(pixels);
        var line = bitmap.GetPixel((int)(box.X + box.Width / 2f), 300);
        var ring = Application.Current.Theme.FocusRing;
        Assert.Equal((ring.R, ring.G, ring.B), (line.Red, line.Green, line.Blue));
    }
}
