using System.Reflection;
using HultUI.Core.Accessibility;
using HultUI.Core.Builders;
using HultUI.Core.Components;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Primitives;
using HultUI.Core.Reactivity;
using HultUI.Core.Rendering;
using HultUI.Core.Styling;
using HultUI.Headless;
using HultUI.WebView.Testing;
using Xunit;
using HultUI.Testing;

namespace HultUI.WebView.Tests;

/// <summary>
/// <see cref="WebViewElement"/> under the headless host: where it tells the engine the page
/// is, what input reaches the page and in which units, how focus crosses the page's edge,
/// and how it behaves through unmounts and rebuilds.
/// </summary>
public class WebViewElementTests
{
    private static readonly Uri A = new("https://a.test/");

    private sealed class Page : IDisposable
    {
        public required HeadlessSession Session { get; init; }
        public required FakeWebEngine Engine { get; init; }
        public required WebViewController Web { get; init; }
        public required WebViewElement Element { get; init; }
        public FakeWebEngineView View => Engine.Views[0];
        public HeadlessWindow Window => Session.Window;

        public void Dispose()
        {
            Web.Dispose();
            Session.Dispose();
        }
    }

    /// <summary>A 40-unit toolbar over the page, which fills the rest of a 400×300 window.</summary>
    private static Page Show(float scale = 1f, WebEngineCapabilities capabilities = WebEngineCapabilities.None,
        Func<WebViewElement, Element>? around = null, bool recording = false)
    {
        var session = HeadlessSession.Create(400, 300, scale,
            options: recording ? new HeadlessOptions { RecordDrawCalls = true } : null);
        var engine = new FakeWebEngine { Capabilities = capabilities };
        var web = new WebViewController(engine);
        var element = WebViewElement.New(web).FlexGrow(1);
        session.Application.SetRoot(around?.Invoke(element)
            ?? Flex.Column().Children(Box.New().Height(40f).FlexShrink(0), element));
        // One frame draws and works out the placement; the next delivers it.
        session.PumpFrames(2);
        return new Page { Session = session, Engine = engine, Web = web, Element = element };
    }

    private static Element Focusable(string name)
    {
        var box = Box.New().Height(20f).FlexShrink(0);
        box.IsFocusable = true;
        box.Role = AccessibilityRole.Button;
        box.AccessibleName = name;
        return box;
    }

    // ──── Placement and frames ────

    [Fact]
    public void ThePage_IsPlacedInDevicePixels_AfterTheFrame_NotDuringIt()
    {
        using var session = HeadlessSession.Create(400, 300, 1.5f);
        var engine = new FakeWebEngine();
        using var web = new WebViewController(engine);
        var element = WebViewElement.New(web).FlexGrow(1);
        session.Application.SetRoot(Flex.Column().Children(Box.New().Height(40f).FlexShrink(0), element));

        session.PumpFrame();
        Assert.Null(engine.Views[0].Placement);   // worked out in the draw, sent after it

        session.PumpFrame();
        var placement = engine.Views[0].Placement!.Value;
        Assert.Equal(new PixelRect(0, 60, 600, 390), placement.Bounds);
        Assert.Equal(1.5f, placement.Scale);
        Assert.Equal(0, placement.Window);        // headless: no native window
        Assert.Null(placement.WindowSystem);      // and no window system (seam W10)
        Assert.True(engine.Views[0].IsVisible);
    }

    [Fact]
    public void ANavigationHeldUntilPlacement_Loads_AndItsFrameIsDrawn()
    {
        using var session = HeadlessSession.Create(400, 300, options: new HeadlessOptions { RecordDrawCalls = true });
        var engine = new FakeWebEngine();
        using var web = new WebViewController(engine);
        web.Navigate(A);                          // before any element: held
        Assert.Equal(WebViewState.Initializing, web.State);

        session.Application.SetRoot(Flex.Column().Children(WebViewElement.New(web).FlexGrow(1)));
        session.PumpFrames(3);

        Assert.Equal(WebViewState.Ready, web.State);
        Assert.Equal(A, web.Source);
        Assert.True(engine.Views[0].FramesPainted > 0);
        session.Window.RenderLog.Clear();
        engine.Views[0].Paint();
        Assert.True(session.PumpFrame());
        Assert.Contains("DrawImage", session.Window.RenderLog.ToString());
    }

    [Fact]
    public void AResize_IsSentAsANewPlacement()
    {
        using var page = Show();
        var before = page.View.Placement!.Value.Bounds;

        page.Element.Height(100f).FlexGrow(0);
        page.Element.MarkLayoutDirty();
        page.Session.PumpFrames(2);

        var after = page.View.Placement!.Value.Bounds;
        Assert.Equal(before.Width, after.Width);
        Assert.Equal(100, after.Height);
    }

    [Fact]
    public void InAnOverlay_ThePlacementIncludesTheOverlaysPosition()
    {
        using var session = HeadlessSession.Create(400, 300, 2f);
        var engine = new FakeWebEngine();
        using var web = new WebViewController(engine);
        session.Application.SetRoot(Box.New());
        session.PumpFrame();

        var popup = Box.New().Padding(10f).Children(WebViewElement.New(web).Width(100f).Height(80f));
        session.Window.Window.ShowOverlay(popup, 50, 30);
        session.PumpFrames(2);

        Assert.Equal(new PixelRect(120, 80, 200, 160), engine.Views[0].Placement!.Value.Bounds);
    }

    [Fact]
    public void TheWindowHasNoNativeHandle_Headless()
    {
        using var session = HeadlessSession.Create();
        Assert.Equal(0, session.Window.Window.NativeHandle);
    }

    // ──── Pointer ────

    [Fact]
    public void PointerInput_ReachesThePage_InDevicePixelsFromItsTopLeft()
    {
        using var page = Show(scale: 1.5f);

        page.Window.MoveMouse(100, 100);
        page.Window.MouseDown(100, 100);
        page.Window.MouseUp(102, 101);

        var p = page.View.Pointers;
        var move = p.First(i => i.Action == WebPointerAction.Move);
        Assert.Equal((150, 90), (move.X, move.Y));   // (100, 100 - 40) × 1.5

        var down = p.Single(i => i.Action == WebPointerAction.Down);
        Assert.Equal(WebPointerButtons.Left, down.Button);
        Assert.Equal(WebPointerButtons.Left, down.Held);
        Assert.Equal(1, down.ClickCount);

        var up = p.Single(i => i.Action == WebPointerAction.Up);
        Assert.Equal((153, 91), (up.X, up.Y));
        Assert.Equal(WebPointerButtons.None, up.Held);
    }

    [Fact]
    public void ADragThatLeavesThePage_KeepsReachingIt_UntilRelease()
    {
        using var page = Show();

        page.Window.MouseDown(100, 100);
        page.Window.MoveMouse(100, 10);          // over the toolbar, outside the page
        page.Window.MouseUp(100, 10);

        var outside = page.View.Pointers.Where(i => i.Y < 0).ToList();
        Assert.Contains(outside, i => i.Action == WebPointerAction.Move && i.Held == WebPointerButtons.Left);
        Assert.Contains(outside, i => i.Action == WebPointerAction.Up);
    }

    [Fact]
    public void AReleaseWhosePressThePageNeverSaw_IsNotForwarded()
    {
        using var page = Show();

        page.Window.MouseUp(100, 100);

        Assert.DoesNotContain(page.View.Pointers, i => i.Action == WebPointerAction.Up);
    }

    [Fact]
    public void TheWheel_ScrollsThePage_NotTheScrollViewAroundIt()
    {
        ScrollViewElement? scroll = null;
        using var page = Show(around: element =>
        {
            scroll = ScrollView.New();
            scroll.Children(Flex.Column().Children(
                element.FlexGrow(0).Height(200f),
                Box.New().Height(800f).FlexShrink(0)));
            return Flex.Column().Children(scroll.FlexGrow(1));
        });

        page.Window.Wheel(100, 100, 0, -2);

        var wheel = page.View.Pointers.Single(i => i.Action == WebPointerAction.Wheel);
        Assert.Equal(-2f, wheel.WheelY);
        Assert.Equal(0f, scroll!.ScrollOffsetY);
    }

    // ──── Middle-click autoscroll ────

    // The window's dead zone and gain (Window.AutoScrollDeadZone, AutoScrollGain), duplicated as
    // MiddleClickAutoScrollTests duplicates them: a feel decision a test should notice changing.
    private const float DeadZone = 14f, Gain = 9f;

    /// <summary>Presses the middle button at (100, 100), parks the pointer off by (dx, dy), and
    /// runs <paramref name="seconds"/> of frames without moving it again.</summary>
    private static void HoldMiddle(Page page, float dx, float dy, double seconds, bool release = true)
    {
        page.Window.MoveMouse(100, 100);
        page.Window.MouseDown(100, 100, MouseButton.Middle);
        page.Window.MoveMouse(100 + dx, 100 + dy);
        for (int i = 0; i < (int)Math.Round(seconds * 60); i++) page.Session.PumpFrame();
        if (release) page.Window.MouseUp(100 + dx, 100 + dy, MouseButton.Middle);
    }

    private static List<WebPointerInput> Wheels(Page page) =>
        page.View.Pointers.Where(i => i.Action == WebPointerAction.Wheel).ToList();

    /// <summary>The window's speed for a displacement, in layout units a second.</summary>
    private static float Speed(float displacement) =>
        (Math.Abs(displacement) - DeadZone) * Gain * Math.Sign(displacement);

    [Fact]
    public void AHeldMiddleButton_ScrollsThePage_AsWheelInputAtThePress_UnderTheWindowsRingAndCursor()
    {
        using var page = Show(scale: 1.5f, recording: true);
        page.Window.MoveMouse(100, 100);
        page.Window.MouseDown(100, 100, MouseButton.Middle);
        page.Window.MoveMouse(100, 140);
        page.Window.RenderLog.Clear();
        page.Session.PumpFrame();

        // What every list in the app shows: the ring at the anchor, the dead zone's size, and the cursor.
        Assert.Contains("(86,86 28x28) r=14", page.Window.RenderLog.ToString());
        Assert.Equal(CursorType.Move, page.Window.LastCursor);

        for (int i = 1; i < 30; i++) page.Session.PumpFrame();   // half a second, the pointer still
        page.Window.MouseUp(100, 140, MouseButton.Middle);

        var wheels = Wheels(page);
        Assert.NotEmpty(wheels);
        Assert.All(wheels, w => Assert.Equal((150, 90), (w.X, w.Y)));   // the press, (100, 100 - 40) × 1.5
        Assert.All(wheels, w => Assert.Equal(0f, w.WheelX));
        // Down the content is the wheel toward the user: negative notches, 100 units each.
        Assert.Equal(Speed(40) * 0.5f, -wheels.Sum(w => w.WheelY) * 100f, 1f);

        // An autoscroll that ran is the gesture's from press to release: the page hears the
        // scrolling and nothing else — no press, no release (so no middle click), no moves.
        var p = page.View.Pointers;
        Assert.DoesNotContain(p, i => i.Action is WebPointerAction.Down or WebPointerAction.Up);
        Assert.DoesNotContain(p, i => i.Action == WebPointerAction.Move && i.Y == 150);
        Assert.All(wheels, w => Assert.Equal(WebPointerButtons.None, w.Held));

        // The release ends it: the cursor is the page's again, and nothing more is sent.
        Assert.NotEqual(CursorType.Move, page.Window.LastCursor);
        int sent = Wheels(page).Count;
        page.Session.PumpFrames(10);
        Assert.Equal(sent, Wheels(page).Count);
    }

    /// <summary>A middle click that never left the dead zone scrolled nothing, and is the page's:
    /// its press, held back while it could still have become an autoscroll, reaches the page with
    /// the release — each where it happened — and a link under it opens.</summary>
    [Fact]
    public void AMiddleClickThatNeverLeftTheDeadZone_ReachesThePage_PressAndRelease()
    {
        using var page = Show();
        page.Window.MoveMouse(100, 100);
        page.Window.MouseDown(100, 100, MouseButton.Middle);
        page.Session.PumpFrames(5);
        Assert.DoesNotContain(page.View.Pointers, i => i.Action == WebPointerAction.Down);

        page.Window.MoveMouse(102, 101);
        page.Session.PumpFrames(5);
        page.Window.MouseUp(102, 101, MouseButton.Middle);

        Assert.Empty(Wheels(page));
        var down = page.View.Pointers.Single(i => i.Action == WebPointerAction.Down);
        var up = page.View.Pointers.Single(i => i.Action == WebPointerAction.Up);
        Assert.Equal((WebPointerButtons.Middle, WebPointerButtons.Middle, 100, 60), (down.Button, down.Held, down.X, down.Y));
        Assert.Equal((WebPointerButtons.Middle, WebPointerButtons.None, 102, 61), (up.Button, up.Held, up.X, up.Y));
    }

    /// <summary>
    /// A notch is 120 whole units and nothing finer reaches the page, so a frame's share of a slow
    /// crawl rounds to nothing. Carried to the next frame, it adds up: CEF's 120 pixels a notch
    /// make a unit a pixel, and one past the dead zone is 9 of them a second.
    /// </summary>
    [Fact]
    public void ACrawlJustPastTheDeadZone_StillMovesThePage_ItsFractionsCarried()
    {
        using var page = Show();
        page.View.PixelsPerWheelNotch = 120f;

        HoldMiddle(page, 0, DeadZone + 1, seconds: 1.0);

        var wheels = Wheels(page);
        Assert.All(wheels, w => Assert.Equal(-1f / 120f, w.WheelY));
        Assert.Equal(Speed(DeadZone + 1), wheels.Count, 1f);
    }

    [Fact]
    public void ADiagonalHold_ScrollsBothWays_OneAxisToAnEvent()
    {
        using var page = Show();

        HoldMiddle(page, 40, -40, seconds: 0.5);

        var wheels = Wheels(page);
        // WebView2's wheel messages carry one axis each.
        Assert.All(wheels, w => Assert.True((w.WheelX == 0) != (w.WheelY == 0)));
        // Right through the content is negative on HultUI's horizontal wheel; up is positive.
        Assert.Equal(Speed(40) * 0.5f, -wheels.Sum(w => w.WheelX) * 100f, 1f);
        Assert.Equal(Speed(40) * 0.5f, wheels.Sum(w => w.WheelY) * 100f, 1f);
    }

    [Fact]
    public void WithAutoscrollOff_TheMiddleButtonIsThePagesAlone()
    {
        using var page = Show();
        page.Element.MiddleClickAutoScroll = false;

        HoldMiddle(page, 0, 40, seconds: 0.5, release: false);

        Assert.Empty(Wheels(page));
        Assert.NotEqual(CursorType.Move, page.Window.LastCursor);
        Assert.Contains(page.View.Pointers, i => i.Action == WebPointerAction.Move && i.Held == WebPointerButtons.Middle);
    }

    /// <summary>The innermost surface takes the gesture, as nested lists do: the page, not the
    /// list around it — which used to scroll while the page under the pointer sat still.</summary>
    [Fact]
    public void InsideAScrollView_TheGestureScrollsThePage_NotTheListAroundIt()
    {
        ScrollViewElement? scroll = null;
        using var page = Show(around: element =>
        {
            scroll = ScrollView.New();
            scroll.Children(Flex.Column().Children(
                element.FlexGrow(0).Height(200f),
                Box.New().Height(800f).FlexShrink(0)));
            return Flex.Column().Children(scroll.FlexGrow(1));
        });

        HoldMiddle(page, 0, 40, seconds: 0.5);

        Assert.NotEmpty(Wheels(page));
        Assert.Equal(0f, scroll!.ScrollOffsetY);
    }

    // ──── Focus ────

    [Fact]
    public void TabIntoThePage_StartsAtItsFirstStop_ShiftTab_AtItsLast_AndAClickWhereClicked()
    {
        var first = Focusable("first");
        var last = Focusable("last");
        using var page = Show(capabilities: WebEngineCapabilities.NativeKeyboard,
            around: element => Flex.Column().Children(first, element, last));

        first.Focus();
        page.Window.PressKey(KeyCode.Tab);
        Assert.True(page.Element.IsFocused);
        Assert.Equal(FocusReason.Next, page.View.LastFocusReason);

        last.Focus();
        page.Window.PressKey(KeyCode.Tab, KeyModifiers.Shift);
        Assert.True(page.Element.IsFocused);
        Assert.Equal(FocusReason.Previous, page.View.LastFocusReason);

        last.Focus();
        Assert.Equal("Blur", page.View.Calls[^1]);
        page.Window.Click(page.Element);
        Assert.Equal(FocusReason.Pointer, page.View.LastFocusReason);
    }

    [Fact]
    public void ADisabledView_TakesTheKeyboardFromItsPage_AndGivesItBack()
    {
        using var page = Show(capabilities: WebEngineCapabilities.NativeKeyboard);
        page.Element.Focus();
        page.Session.PumpFrame();

        page.Element.Enabled(false);
        page.Session.PumpFrame();
        Assert.Equal("Blur", page.View.Calls[^1]);

        page.Element.Enabled();
        page.Session.PumpFrame();
        Assert.Equal("Focus Programmatic", page.View.Calls[^1]);

        page.Element.Enabled(false);
        page.Window.Click(page.Element);
        Assert.DoesNotContain(page.View.Pointers, p => p.Action != WebPointerAction.Leave);
        page.Element.Enabled();
        page.Window.Click(page.Element);
        Assert.Contains(page.View.Pointers, p => p.Action != WebPointerAction.Leave);
    }

    [Fact]
    public void TabbingOutOfThePage_MovesFocusOnToTheWindowsNextElement()
    {
        var first = Focusable("first");
        var last = Focusable("last");
        using var page = Show(around: element => Flex.Column().Children(first, element, last));
        page.Element.Focus();

        page.View.RaiseFocusLeaving(forward: true);
        Assert.True(last.IsFocused);
        Assert.False(page.View.HasFocus);

        page.Element.Focus();
        page.View.RaiseFocusLeaving(forward: false);
        Assert.True(first.IsFocused);
    }

    [Fact]
    public void TabbingOutOfAPageWithNothingElseFocusable_WrapsInsideThePage()
    {
        using var page = Show(around: element => Flex.Column().Children(element));
        page.Element.Focus();

        page.View.RaiseFocusLeaving(forward: true);

        Assert.True(page.Element.IsFocused);
        Assert.Equal(FocusReason.Next, page.View.LastFocusReason);
        Assert.Equal("Focus Next", page.View.Calls[^1]);
    }

    // ──── Keys ────

    [Fact]
    public void Keys_AreForwarded_ToAnEngineThatTakesThem_TabIncluded()
    {
        var after = Focusable("after");
        using var page = Show(around: element => Flex.Column().Children(element, after));
        page.Window.Click(page.Element);

        page.Window.PressKey(KeyCode.A, KeyModifiers.Ctrl);
        page.Window.PressKey(KeyCode.Tab);
        page.Window.TypeText("hé");

        Assert.Equal(
            [new WebKeyInput(true, KeyCode.A, KeyModifiers.Ctrl), new WebKeyInput(false, KeyCode.A, KeyModifiers.Ctrl),
             new WebKeyInput(true, KeyCode.Tab, KeyModifiers.None), new WebKeyInput(false, KeyCode.Tab, KeyModifiers.None)],
            page.View.Keys);
        Assert.Equal(["h", "é"], page.View.Texts.Select(t => t.Text));
        Assert.True(page.Element.IsFocused);    // the page decides when Tab leaves it
    }

    [Fact]
    public void AForwardedShortcut_IsTheAppsFirst_AndOneItTakesNeverReachesThePage()
    {
        // An engine without its own keyboard (CEF): the element sees every key, and offers a
        // shortcut to the app before sending it on, as WebView2's keys are offered (W5).
        var seen = new List<(KeyCode, KeyModifiers)>();
        using var page = Show(around: element =>
            Flex.Column().Children(element).OnKeyDown(e =>
            {
                seen.Add((e.Key, e.Modifiers));
                if (e.Key == KeyCode.L) e.StopPropagation = true;    // the app's "go to address"
            }));
        page.Window.Click(page.Element);

        page.Window.PressKey(KeyCode.L, KeyModifiers.Ctrl);   // taken
        page.Window.PressKey(KeyCode.A, KeyModifiers.Ctrl);   // left to the page
        page.Window.PressKey(KeyCode.Left);                   // never the app's
        page.Window.PressKey(KeyCode.F5);                     // a function key is offered

        Assert.Equal([(KeyCode.L, KeyModifiers.Ctrl), (KeyCode.A, KeyModifiers.Ctrl), (KeyCode.F5, KeyModifiers.None)], seen);
        Assert.Equal(
            [new WebKeyInput(true, KeyCode.A, KeyModifiers.Ctrl), new WebKeyInput(false, KeyCode.A, KeyModifiers.Ctrl),
             new WebKeyInput(true, KeyCode.Left, KeyModifiers.None), new WebKeyInput(false, KeyCode.Left, KeyModifiers.None),
             new WebKeyInput(true, KeyCode.F5, KeyModifiers.None), new WebKeyInput(false, KeyCode.F5, KeyModifiers.None)],
            page.View.Keys);
    }

    [Fact]
    public void AKeysScanCode_TravelsToTheEngine()
    {
        // Seam W6: the physical key, which CEF needs for a page's KeyboardEvent.code.
        using var page = Show();
        page.Window.Click(page.Element);

        page.Window.KeyDown(KeyCode.Unknown, scanCode: 0x64);   // the ISO key beside the left Shift, which KeyCode has no name for
        page.Window.KeyUp(KeyCode.Unknown, scanCode: 0x64);

        Assert.Equal([new WebKeyInput(true, KeyCode.Unknown, KeyModifiers.None, ScanCode: 0x64),
                      new WebKeyInput(false, KeyCode.Unknown, KeyModifiers.None, ScanCode: 0x64)], page.View.Keys);
    }

    [Fact]
    public void ThePagesInputArea_PlacesTheWindowsInputMethod()
    {
        using var page = Show(scale: 1.5f);
        page.Window.Click(page.Element);

        // The caret 30 device pixels in and 90 down the page, 3×27 pixels: under a 40-unit toolbar.
        page.View.RaiseInputArea(new PixelRect(30, 90, 3, 27));
        page.Session.PumpFrames(2);

        Assert.Equal(new Rect(20, 40 + 60, 2, 18), page.Window.TextInputHost.LastInputArea);
    }

    [Fact]
    public void Keys_AreNotForwarded_ToAnEngineWithItsOwnKeyboard()
    {
        var after = Focusable("after");
        using var page = Show(capabilities: WebEngineCapabilities.NativeKeyboard,
            around: element => Flex.Column().Children(element, after));
        page.Window.Click(page.Element);

        page.Window.PressKey(KeyCode.Tab);

        Assert.Empty(page.View.Keys);
        Assert.True(after.IsFocused);
    }

    [Fact]
    public void AShortcutPressedInThePage_ReachesTheAppsHandlers_AndOneTheyTakeNeverReachesThePage()
    {
        var pressed = new List<(KeyCode, KeyModifiers)>();
        using var page = Show(capabilities: WebEngineCapabilities.NativeKeyboard, around: element =>
            Flex.Column().Children(element).OnKeyDown(e =>
            {
                pressed.Add((e.Key, e.Modifiers));
                if (e.Key == KeyCode.L) e.StopPropagation = true;    // the app's "go to address"
            }));

        var taken = page.View.RaiseShortcut(KeyCode.L, KeyModifiers.Ctrl);
        var passed = page.View.RaiseShortcut(KeyCode.F, KeyModifiers.Ctrl);   // the page's find

        Assert.Equal([(KeyCode.L, KeyModifiers.Ctrl), (KeyCode.F, KeyModifiers.Ctrl)], pressed);
        Assert.True(taken.Handled);
        Assert.False(passed.Handled);
    }

    // ──── A GPU renderer ────

    private sealed class RecordingRenderer : IGpuFrameRenderer
    {
        public GpuSinkMode Decided { get; private set; }
        public void OnModeDecided(GpuSinkMode mode) => Decided = mode;
        public void PrepareGL(Func<string, nint> getProcAddress) { }
        public bool TryGetFrameSize(out int width, out int height) { width = height = 0; return false; }
        public bool RendersBottomUp => false;
        public bool Render(Func<string, nint> getProcAddress, in GpuFrameTarget target, int width, int height) => false;
        public void ReleaseGL() { }
    }

    [Fact]
    public void AnEngineWithAGpuRenderer_IsToldByTheFirstDraw_AndPixelsCarryOnHeadless()
    {
        // The element draws before any frame exists, because that visit is what decides how a
        // GPU sink delivers. Headless is a raster surface, so the answer is pixels.
        var renderer = new RecordingRenderer();
        using var session = HeadlessSession.Create(400, 300, options: new HeadlessOptions { RecordDrawCalls = true });
        var engine = new FakeWebEngine { GpuRenderer = renderer };
        using var web = new WebViewController(engine);
        session.Application.SetRoot(Flex.Column().Children(WebViewElement.New(web).FlexGrow(1)));
        session.PumpFrames(3);

        Assert.Equal(GpuSinkMode.Pixels, renderer.Decided);
        Assert.Equal(GpuSinkMode.Pixels, web.SinkMode);
        session.Window.RenderLog.Clear();
        engine.Views[0].Paint();
        Assert.True(session.PumpFrame());
        Assert.Contains("DrawImage", session.Window.RenderLog.ToString());
    }

    [Fact]
    public void ARepaintAskedForFromAnotherThread_ReachesTheElementOnTheUIThread()
    {
        using var session = HeadlessSession.Create(400, 300);
        var engine = new FakeWebEngine { GpuRenderer = new RecordingRenderer() };
        using var web = new WebViewController(engine);
        session.Application.SetRoot(Flex.Column().Children(WebViewElement.New(web).FlexGrow(1)));
        session.PumpFrames(3);
        int arrived = 0;
        int uiThread = Environment.CurrentManagedThreadId, seenOn = 0;
        web.FrameArrived += () => { arrived++; seenOn = Environment.CurrentManagedThreadId; };

        OtherThread.Run(() => engine.Views[0].RequestRepaint());
        session.PumpUntil(() => arrived > 0, TimeSpan.FromSeconds(5));

        Assert.Equal(uiThread, seenOn);
    }

    // ──── Title, cursor, accessibility ────

    [Fact]
    public void ThePagesOwnAccessibilityTree_ReachesTheBridge_WhenTheEngineFindsIt()
    {
        using var page = Show();
        var bridge = page.Window.InstallAccessibilityBridge();
        page.Session.PumpFrame();
        Assert.True(Hosting(bridge.CurrentTree!).NativeContent.IsEmpty); // an engine finds its windows in its own time
        bridge.ClearDiffs();

        // Nothing in the element tree changes when it does, and the accessibility tree is
        // only rebuilt for a reason: the engine saying so has to be one.
        page.View.AccessibleContent = new NativeAccessibleContent(0x1234, 0x5678);
        page.Session.PumpFrame();

        Assert.Equal(new NativeAccessibleContent(0x1234, 0x5678), Hosting(bridge.CurrentTree!).NativeContent);
        var change = Assert.Single(Assert.Single(bridge.Diffs).PropertyChanged);
        Assert.Equal(AccessibilityProperties.NativeContent, change.PropertyName);

        static AccessibilityNode Hosting(AccessibilityNode root)
        {
            var pending = new Stack<AccessibilityNode>([root]);
            while (pending.TryPop(out var node))
            {
                if (node.Role == AccessibilityRole.Group) return node;
                foreach (var child in node.Children) pending.Push(child);
            }
            throw new InvalidOperationException("no web view node in the tree");
        }
    }

    [Fact]
    public void ThePagesTitle_NamesIt_UnlessTheAppDid()
    {
        using var page = Show();
        page.Engine.Pages[A] = new FakePage("Docs home", Color.White);
        page.Web.Navigate(A);
        page.Session.PumpFrame();

        Assert.NotNull(page.Window.FindByRole(AccessibilityRole.Group, "Docs home"));

        page.Element.AccessibleName = "Help";
        page.View.RaiseTitle("Another title");
        page.Session.PumpFrame();
        Assert.NotNull(page.Window.FindByRole(AccessibilityRole.Group, "Help"));
    }

    [Fact]
    public void TheCursor_IsThePages_AndShowsWithoutAnotherMove()
    {
        using var page = Show();
        page.Window.MoveMouse(100, 100);

        // The page answers the move with the cursor it wants, after the move was handled.
        page.View.RaiseCursor(CursorType.Pointer);
        page.Session.PumpFrame();

        Assert.Equal(CursorType.Pointer, page.Element.Inherited.Cursor);
        Assert.Equal(CursorType.Pointer, page.Window.LastCursor);
    }

    // ──── Lifetime ────

    [Fact]
    public void Unmounting_HidesThePage_AndRemounting_ShowsItWithoutReloading()
    {
        var panel = Box.New();
        using var page = Show(around: element =>
        {
            panel.FlexGrow(1).Children(element);
            return Flex.Column().Children(panel);
        });
        page.Web.Navigate(A);
        var root = panel.Parent!;

        root.RemoveChild(panel);
        Assert.False(page.View.IsVisible);
        Assert.False(page.Element.IsListening);

        root.AddChild(panel);
        page.Session.PumpFrames(2);
        Assert.True(page.View.IsVisible);
        Assert.Single(page.View.Calls, c => c.StartsWith("Navigate", StringComparison.Ordinal));
        Assert.Equal(A, page.Web.Source);
    }

    /// <summary>A component that builds a fresh web view element on every rebuild.</summary>
    private sealed class Rebuilding(WebViewController web) : Component
    {
        public Signal<int> Generation { get; } = new(0);
        public List<WebViewElement> Built { get; } = [];

        public override Element Build()
        {
            _ = Generation.Value;
            var element = WebViewElement.New(web).Width(300f).Height(200f);
            Built.Add(element);
            return Box.New().Children(element);
        }
    }

    private static object?[] Listeners(WebViewController web)
    {
        var field = typeof(WebViewController).GetField(nameof(WebViewController.FrameArrived), BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("WebViewController.FrameArrived is no longer a field-like event");
        return ((Delegate?)field.GetValue(web))?.GetInvocationList().Select(d => d.Target).ToArray() ?? [];
    }

    [Fact]
    public void ARebuild_KeepsOneListeningElement_AndThePagesCursorAndName()
    {
        using var session = HeadlessSession.Create(400, 300);
        var engine = new FakeWebEngine();
        using var web = new WebViewController(engine);
        var view = new Rebuilding(web);
        session.Application.SetRoot(view.Mount());
        session.PumpFrames(2);
        engine.Views[0].RaiseCursor(CursorType.Text);
        engine.Views[0].RaiseTitle("Kept");

        for (int i = 1; i <= 3; i++)
        {
            view.Generation.Value = i;
            session.PumpFrame();
        }

        var live = view.Built[0];
        Assert.All(view.Built.Skip(1), twin => Assert.False(twin.IsListening));
        Assert.Same(live, Assert.Single(Listeners(web)));
        Assert.Equal(CursorType.Text, live.Inherited.Cursor);
        Assert.Equal("Kept", live.AccessibleName);
        Assert.Single(engine.Views);
    }

    // ──── A window a game shows over its picture (docs/design/HOST-INPUT.md) ────

    [Theory]
    [InlineData(KeyModifiers.None)]
    [InlineData(KeyModifiers.Ctrl)]
    public void AKeyThatGoesToThePage_IsUsed(KeyModifiers modifiers)
    {
        using var page = Show();
        page.Element.Focus();
        page.Session.PumpFrame();
        Assert.True(page.Window.Window.HasUiAt(new Point(200, 150)));
        foreach (var key in Enum.GetValues<KeyCode>())
        {
            if (key is KeyCode.Unknown or KeyCode.F11 or KeyCode.F12) continue;   // the developer tools'
            page.View.Keys.Clear();
            bool used = page.Window.Window.SendInput(new InputEvent.KeyInput(key, modifiers, IsDown: true, IsRepeat: false));
            Assert.Equal(page.View.Keys.Count > 0, used);
        }
        Assert.NotEmpty(page.View.Keys);
        Assert.True(page.Window.Window.SendInput(new InputEvent.TextInputInput("w")));
    }
}
