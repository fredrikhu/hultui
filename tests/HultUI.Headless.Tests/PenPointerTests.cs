using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Primitives;
using Xunit;

namespace HultUI.Headless.Tests;

/// <summary>
/// A pen as the pointer (docs/design/PEN.md): it goes through the mouse's paths with its own ID and type
/// and how it is held on every event, a tap may wobble, its hover ends when it is taken away, it has one
/// press at a time, and the hand that holds it is ignored. With <see cref="Window.PenScrolls"/> its tip is
/// a finger. Each difference from the mouse has the mouse beside it.
/// </summary>
public sealed class PenPointerTests
{
    private sealed class Log
    {
        public readonly List<string> Events = [];
        public readonly List<PointerEvent> Pointer = [];

        public T Watch<T>(T element, string name) where T : Element
        {
            element.OnPointerDown(e => Add($"{name} down {e.Button}", e));
            element.OnPointerUp(e => Add($"{name} up {e.Button}", e));
            element.OnPointerCancel(e => Add($"{name} cancel", e));
            element.OnClick(e => Add($"{name} click {e.ClickCount}", e));
            element.OnPointerEnter(e => Add($"{name} enter", e));
            element.OnPointerLeave(e => Add($"{name} leave", e));
            return element;
        }

        public void Add(string what, PointerEvent e)
        {
            Events.Add(what);
            Pointer.Add(e);
        }
    }

    private static HeadlessSession Mount(Element root)
    {
        var session = HeadlessSession.Create(400, 300);
        session.Window.SetRoot(root);
        session.PumpFrame();
        return session;
    }

    private static (HeadlessSession Session, ButtonElement Button, Log Log) OneButton()
    {
        var log = new Log();
        var button = log.Watch(Button.New("A"), "A");
        return (Mount(Flex.Column().Children(button.Height(40))), button, log);
    }

    /// <summary>A drawing surface: it takes the pointer on its press and keeps every point of the stroke.</summary>
    private static (HeadlessSession Session, Log Log, List<PenState?> Stroke) Paper(Func<Element, Element>? around = null)
    {
        var log = new Log();
        var stroke = new List<PenState?>();
        var paper = log.Watch(Box.New().Height(200).FlexShrink(0), "paper");
        paper.OnPointerDown(e => { e.CapturePointer(); stroke.Add(e.Pen); });
        paper.On<PointerMoveEvent>(e => { log.Add($"paper move {e.Position.X:0}", e); stroke.Add(e.Pen); });
        return (Mount(around is null ? Flex.Column().Children(paper) : around(paper)), log, stroke);
    }

    private static (float X, float Y) Center(Element e)
    {
        var box = e.Layout.AbsoluteBorderBox;
        return (box.X + box.Width / 2, box.Y + box.Height / 2);
    }

    // ──── What an event says ────

    [Fact]
    public void ATap_Clicks_StampedAsThePen_WithItsPressure()
    {
        var (session, a, log) = OneButton();
        using var _ = session;

        session.Window.PenTap(a);

        Assert.Equal(["A enter", "A down 0", "A up 0", "A click 1", "A leave"], log.Events);
        Assert.All(log.Pointer, e =>
        {
            Assert.Equal(PointerType.Pen, e.PointerType);
            Assert.Equal(1 << 20, e.PointerId);
            Assert.True(e.IsPrimary);
            Assert.NotNull(e.Pen);
        });
        Assert.Equal([0f, 0.5f, 0f, 0f, 0f], log.Pointer.Select(e => e.Pen!.Pressure));
        Assert.Equal([false, true, false, false, false], log.Pointer.Select(e => e.Pen!.IsInContact));
    }

    [Fact]
    public void TheMouseAndAFinger_HaveNoPen()
    {
        var (session, a, log) = OneButton();
        using var _ = session;
        session.Window.PenTap(a);
        log.Pointer.Clear();

        session.Window.Click(a);
        session.Window.Tap(a);

        Assert.NotEmpty(log.Pointer);
        Assert.All(log.Pointer, e => Assert.Null(e.Pen));
        Assert.DoesNotContain(log.Pointer, e => e.PointerType == PointerType.Pen);
    }

    [Fact]
    public void AStroke_HasEachPointsOwnPressureAndTilt()
    {
        var (session, _, stroke) = Paper();
        using var _ = session;
        var w = session.Window;

        PenState[] held =
        [
            new() { Pressure = 0.1f, TiltX = 10 },
            new() { Pressure = 0.5f, TiltX = 20, Twist = 90 },
            new() { Pressure = 0.9f, TiltY = -30, TangentialPressure = 0.5f },
        ];
        w.PenDown(50, 50, held[0]);
        w.PenMove(60, 50, held[1]);
        w.PenMove(60, 50, held[2]);   // held still and pressed harder
        w.PenUp();

        // The first is the hover the press brings with it.
        Assert.Equal(held.Select(h => h with { IsInContact = true }), stroke.TakeLast(3));
    }

    [Fact]
    public void TheEraser_IsSaid_AndStillClicks()
    {
        var (session, a, log) = OneButton();
        using var _ = session;
        var (x, y) = Center(a);

        session.Window.PenDown(x, y, new PenState { Pressure = 0.4f, IsEraser = true });
        session.Window.PenUp(new PenState { IsEraser = true });

        Assert.Contains("A click 1", log.Events);
        Assert.All(log.Pointer.Where(e => e is PointerDownEvent or PointerUpEvent), e => Assert.True(e.Pen!.IsEraser));
    }

    // ──── Where it differs from the mouse ────

    [Fact]
    public void ATapThatWobblesOffTheLabel_StillClicksTheButton_WhereTheMouseDoesNot()
    {
        var (session, a, log) = OneButton();
        using var _ = session;
        var box = a.Children.OfType<TextElement>().Single().Layout.AbsoluteBorderBox;
        float x = box.X + box.Width - 1, y = box.Y + box.Height / 2;

        session.Window.PenDown(x, y);
        session.Window.PenMove(x + 6, y);
        session.Window.PenUp();
        Assert.Contains("A click 1", log.Events);

        log.Events.Clear();
        session.PumpFrame(TimeSpan.FromSeconds(1));
        session.Window.MouseDown(x, y);
        session.Window.MoveMouse(x + 6, y);
        session.Window.MouseUp(x + 6, y);
        Assert.DoesNotContain("A click 1", log.Events);
    }

    [Fact]
    public void TwoTapsAPensWobbleApart_AreADoubleTap_WhereTwoClicksAreNot()
    {
        var (session, a, log) = OneButton();
        using var _ = session;
        var (x, y) = Center(a);

        session.Window.PenTap(x, y);
        session.Window.PenTap(x + 12, y);
        Assert.Contains("A click 2", log.Events);

        log.Events.Clear();
        session.PumpFrame(TimeSpan.FromSeconds(1));
        session.Window.Click(x, y);
        session.Window.Click(x + 12, y);
        Assert.DoesNotContain("A click 2", log.Events);
    }

    [Fact]
    public void Hover_FollowsThePenInTheAir_AndEndsWhenItIsTakenAway()
    {
        var (session, a, log) = OneButton();
        using var _ = session;
        var (x, y) = Center(a);

        session.Window.PenMove(x, y);
        session.Window.PenMove(x + 1, y);
        Assert.Equal(["A enter"], log.Events);
        Assert.Equal(0, log.Pointer[0].Pen!.Pressure);

        session.Window.PenLeave();
        Assert.Equal(["A enter", "A leave"], log.Events);
    }

    [Fact]
    public void AButtonSqueezedInTheMiddleOfAStroke_DoesNotEndIt()
    {
        var (session, log, stroke) = Paper();
        using var _ = session;
        var w = session.Window;
        var squeezed = new PenState { Pressure = 0.5f, Buttons = PenButtons.Barrel };

        w.PenDown(50, 50);
        w.PenDown(60, 50, squeezed, MouseButton.Right);
        w.PenMove(70, 50, squeezed);
        w.PenUp(new PenState { Pressure = 0.5f }, MouseButton.Right);
        w.PenMove(80, 50);
        w.PenUp();

        Assert.Equal(["paper down 0", "paper up 0"], log.Events.Where(e => e.Contains(" down ") || e.Contains(" up ")));
        // The handler sees it all the same.
        Assert.Equal([PenButtons.None, PenButtons.Barrel, PenButtons.Barrel, PenButtons.None, PenButtons.None],
            stroke.TakeLast(5).Select(p => p!.Buttons));
    }

    [Fact]
    public void TheBarrelButton_OpensTheContextMenu()
    {
        var (session, a, log) = OneButton();
        using var _ = session;
        a.ContextMenu([new ContextMenuItem { Label = "Delete" }]);

        session.Window.PenTap(a, MouseButton.Right);
        session.PumpFrame();

        Assert.Contains(session.Window.OverlayContents, o => o is ContextMenuElement);
        Assert.DoesNotContain("A click 1", log.Events);
    }

    [Fact]
    public void ACancel_EndsTheStroke_AndClicksNothing()
    {
        var (session, log, _) = Paper();
        using var _ = session;

        session.Window.PenDown(50, 50);
        session.Window.PenMove(60, 50);
        session.Window.PenCancel();
        Assert.Equal(["paper cancel", "paper leave"], log.Events.TakeLast(2));
        Assert.DoesNotContain("paper up 0", log.Events);

        // And so does a pen that is gone with its tip still down.
        log.Events.Clear();
        session.Window.PenDown(50, 50);
        session.Window.PenLeave();
        Assert.Equal(["paper cancel", "paper leave"], log.Events.TakeLast(2));
    }

    [Fact]
    public void ALostRelease_DoesNotSwallowTheNextPress()
    {
        var (session, a, log) = OneButton();
        using var _ = session;
        var (x, y) = Center(a);

        session.Window.PenDown(x, y);
        session.PumpFrame(TimeSpan.FromSeconds(1));
        session.Window.PenDown(x, y);
        session.Window.PenUp();

        Assert.Equal(["A down 0", "A cancel", "A down 0", "A up 0", "A click 1"],
            log.Events.Where(e => !e.EndsWith("enter", StringComparison.Ordinal) && !e.EndsWith("leave", StringComparison.Ordinal)));
    }

    [Fact]
    public void ASecondPen_WaitsForTheFirst_AndHasItsOwnId()
    {
        var (session, log, _) = Paper();
        using var _ = session;
        var window = session.Window.Window;
        static InputEvent Pen(long id, PenPhase phase, float x) =>
            new InputEvent.PenInput(id, phase, x, 50, new PenState { IsInContact = phase != PenPhase.Up, Pressure = 0.5f }, KeyModifiers.None);

        window.SendInput(Pen(7, PenPhase.Down, 50));
        window.SendInput(Pen(8, PenPhase.Down, 90));
        window.SendInput(Pen(8, PenPhase.Up, 90));
        window.SendInput(Pen(7, PenPhase.Up, 50));
        window.SendInput(Pen(8, PenPhase.Down, 90));
        window.SendInput(Pen(8, PenPhase.Up, 90));

        Assert.Equal([1 << 20, 1 << 20, (1 << 20) + 1, (1 << 20) + 1],
            log.Pointer.Where(e => e is PointerDownEvent or PointerUpEvent).Select(e => e.PointerId));
    }

    // ──── The hand that holds it ────

    [Fact]
    public void ThePalmBeforeTheTip_IsTakenBack()
    {
        var (session, log, _) = Paper();
        using var _ = session;
        var w = session.Window;

        w.TouchDown(0, 200, 150);
        w.TouchMove(0, 204, 150);
        w.PenDown(50, 50);
        w.TouchMove(0, 230, 150);
        w.PenMove(60, 50);
        w.TouchUp(0);
        w.PenUp();

        Assert.Equal(["paper down 0", "paper cancel", "paper down 0", "paper up 0"],
            log.Events.Where(e => e.Contains(" down ") || e.Contains(" up ") || e.EndsWith("cancel", StringComparison.Ordinal)));
        int down = log.Pointer.FindLastIndex(e => e is PointerDownEvent);
        Assert.All(log.Pointer.Skip(down), e => Assert.Equal(PointerType.Pen, e.PointerType));
    }

    [Fact]
    public void ThePalmDuringAStroke_IsNotPrimary_AndPressesNothing()
    {
        var (session, log, _) = Paper();
        using var _ = session;
        var w = session.Window;

        w.PenDown(50, 50);
        w.TouchDown(0, 200, 150);
        w.TouchMove(0, 210, 150);
        w.PenMove(60, 50);
        w.TouchUp(0);
        w.PenUp();

        // As a second finger's: the surface that holds the pointer can tell it by IsPrimary.
        Assert.All(log.Pointer, e => Assert.Equal(e.PointerType == PointerType.Pen, e.IsPrimary));
        Assert.Equal(["paper down 0", "paper move 60", "paper up 0"],
            log.Events.Where((e, i) => log.Pointer[i].IsPrimary && !e.EndsWith("enter", StringComparison.Ordinal)).SkipWhile(e => e != "paper down 0").Take(3));

        // And without a surface that holds it, a palm is nobody's.
        var (buttons, a, heard) = OneButton();
        using var __ = buttons;
        var (x, y) = Center(a);
        buttons.Window.PenDown(200, 200);
        buttons.Window.Tap(x, y);
        buttons.Window.PenUp();
        Assert.Empty(heard.Events);
    }

    [Fact]
    public void AMouseThatMovesDuringAStroke_IsNotHeard()
    {
        var (session, log, stroke) = Paper();
        using var _ = session;
        var w = session.Window;

        w.PenDown(50, 50);
        w.MoveMouse(200, 150);
        w.PenMove(60, 50);
        w.PenUp();

        Assert.All(log.Pointer, e => Assert.Equal(PointerType.Pen, e.PointerType));
        Assert.DoesNotContain(null, stroke);

        w.MoveMouse(210, 150);
        w.Click(210, 150);
        Assert.Equal(PointerType.Mouse, log.Pointer[^1].PointerType);
    }

    [Fact]
    public void AMouseThatPressesDuringAStroke_TakesThePointer()
    {
        var (session, a, log) = OneButton();
        using var _ = session;
        var (x, y) = Center(a);

        session.Window.PenDown(x, y);
        log.Events.Clear();
        session.Window.Click(a);

        Assert.Equal("A cancel", log.Events[0]);
        Assert.StartsWith("A click", log.Events[^1]);
    }

    [Fact]
    public void AFingerAtWork_IsNotDisturbedByAPenInTheAir()
    {
        var (session, a, log) = OneButton();
        using var _ = session;
        var (x, y) = Center(a);

        session.Window.TouchDown(0, x, y);
        session.Window.PenMove(x + 30, y + 100);
        session.Window.PenLeave();
        session.Window.TouchUp(0);

        Assert.Contains("A click 1", log.Events);
        Assert.All(log.Pointer, e => Assert.Equal(PointerType.Touch, e.PointerType));
    }

    // ──── Controls ────

    [Fact]
    public void DraggedOverText_ItSelects_AsTheMouse()
    {
        var input = TextInput.New("hello pen world").Width(300).Height(30);
        using var session = Mount(Flex.Column().Children(input));
        var box = input.Layout.AbsoluteBorderBox;
        float y = box.Y + box.Height / 2;

        session.Window.PenDown(box.X + 10, y);
        for (int i = 1; i <= 10; i++) session.Window.PenMove(box.X + 10 + i * 10, y);
        session.Window.PenUp();

        Assert.True(input.IsFocused);
        Assert.True(input.HasSelection);
    }

    [Fact]
    public void ASlider_FollowsThePen()
    {
        var slider = Slider.New(value: 0, min: 0, max: 100).Width(400);
        using var session = Mount(Flex.Column().Children(slider));
        var box = slider.Layout.AbsoluteBorderBox;
        float y = box.Y + box.Height / 2;

        session.Window.PenDown(box.X + box.Width * 0.25f, y);
        session.Window.PenMove(box.X + box.Width * 0.5f, y);
        session.Window.PenUp();

        Assert.Equal(50, slider.Value, 2.0);
    }

    // ──── PenScrolls ────

    private static (ScrollViewElement List, List<string> Clicks) List()
    {
        var clicks = new List<string>();
        var rows = Enumerable.Range(0, 30)
            .Select(i => (Element)Button.New($"row {i}").Height(40).FlexShrink(0).OnClick(_ => clicks.Add($"row {i}")));
        return (ScrollView.Vertical().Height(300).Children([.. rows]), clicks);
    }

    private static void Drag(HeadlessSession session, float from, float to)
    {
        session.Window.PenDown(200, from);
        for (int i = 1; i <= 10; i++)
        {
            session.PumpFrame();
            session.Window.PenMove(200, from + (to - from) * i / 10);
        }
        session.PumpFrame(TimeSpan.FromMilliseconds(100));
        session.Window.PenUp();
        session.PumpFrame();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DraggedOverAList_ItScrolls_OnlyWithPenScrolls(bool scrolls)
    {
        var (list, clicks) = List();
        using var session = Mount(list);
        session.Window.Window.PenScrolls = scrolls;

        Drag(session, 250, 150);

        // The slop is not scrolled, as for a finger.
        if (scrolls) Assert.InRange(list.ScrollOffsetY, 85, 100);
        else Assert.Equal(0, list.ScrollOffsetY);
        Assert.Empty(clicks);

        session.Window.PenTap(200, 20);
        Assert.Single(clicks);
    }

    [Fact]
    public void WithPenScrolls_ASurfaceThatTakesThePress_GetsTheStroke_WithItsPressure()
    {
        ScrollViewElement? view = null;
        var (session, log, stroke) = Paper(paper => view = ScrollView.Vertical().Height(150).Children(paper));
        using var _ = session;
        session.Window.Window.PenScrolls = true;

        session.Window.PenDown(50, 140, new PenState { Pressure = 0.1f });
        for (int i = 1; i <= 5; i++)
        {
            session.PumpFrame();
            session.Window.PenMove(50, 140 - i * 20, new PenState { Pressure = 0.1f + i * 0.1f });
        }
        session.Window.PenMove(50, 40, new PenState { Pressure = 0.9f }); // held still, harder
        session.Window.PenUp();

        Assert.Equal(0, view!.ScrollOffsetY);
        Assert.Equal([0.1f, 0.2f, 0.3f, 0.4f, 0.5f, 0.6f, 0.9f], stroke.TakeLast(7).Select(p => MathF.Round(p!.Pressure, 1)));
        Assert.All(log.Pointer, e => Assert.Equal((PointerType.Pen, 1 << 20), (e.PointerType, e.PointerId)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void HeldStill_ItOpensTheContextMenu_OnlyWithPenScrolls(bool scrolls)
    {
        var (session, a, _) = OneButton();
        using var _ = session;
        a.ContextMenu([new ContextMenuItem { Label = "Delete" }]);
        session.Window.Window.PenScrolls = scrolls;
        var (x, y) = Center(a);

        session.Window.PenDown(x, y);
        session.PumpFrame(TimeSpan.FromSeconds(Window.LongPressSeconds + 0.1));
        session.Window.PenUp();
        session.PumpFrame();

        Assert.Equal(scrolls, session.Window.OverlayContents.Any(o => o is ContextMenuElement));
    }

    [Fact]
    public void WithPenScrolls_ItStillHovers()
    {
        var (session, a, log) = OneButton();
        using var _ = session;
        session.Window.Window.PenScrolls = true;
        var (x, y) = Center(a);

        session.Window.PenMove(x, y);
        Assert.Equal(["A enter"], log.Events);
        session.Window.PenDown(x, y);
        session.Window.PenUp();
        session.Window.PenLeave();

        Assert.Single(log.Events, e => e == "A click 1");
        Assert.Equal("A leave", log.Events[^1]);
    }
}
