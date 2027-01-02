using HultUI.Core.Builders;
using HultUI.Core.Components;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Primitives;
using HultUI.Core.Reactivity;
using HultUI.Core.Styling;
using Xunit;

namespace HultUI.Headless.Tests;

/// <summary>
/// The two-ring focus visual: a thick outer ring with a thin one of the opposite colour inside
/// it, drawn around whatever holds keyboard focus.
///
/// <para>Two rings rather than one because a single ring can only contrast with one background —
/// white vanishes on a light card, dark vanishes on a dark button, and an indicator that
/// disappears on some controls is worse than none. The keyboard-only gate matters just as much:
/// a click focuses a control too, and a ring that appears on every click reads as something
/// being stuck.</para>
/// </summary>
public class FocusVisualTests
{
    private static readonly Color Outer = Color.FromHex("#AA1122");
    private static readonly Color Inner = Color.FromHex("#22AA11");

    private static Theme Loud => Theme.Light.With(new FocusVisualTheme
    {
        OuterColor = Outer,
        InnerColor = Inner,
        OuterThickness = 2f,
        InnerThickness = 1f,
        Margin = 1f,
    });

    private static (HeadlessSession Session, BoxElement Target) Start(bool showVisual = true, Theme? theme = null)
    {
        var session = HeadlessSession.Create(200, 120,
            options: new HeadlessOptions { RecordDrawCalls = true });
        session.Application.Theme = theme ?? Loud;

        var target = Box.New().Width(80f).Height(30f).CornerRadius(4f);
        target.IsFocusable = true;
        target.ShowsFocusVisual = showVisual;

        session.Application.SetRoot(Box.New().Padding(20f).Children(target));
        session.PumpFrames(2);
        return (session, target);
    }

    private static string Frame(HeadlessSession session)
    {
        session.Window.RenderLog.Clear();
        session.PumpFrame(session.DefaultFrameDelta, forceRender: true);
        return session.Window.RenderLog.ToString();
    }

    [Fact]
    public void TabbingToAControlDrawsBothRings()
    {
        var (session, _target) = Start();
        using var _ = session;

        session.Window.PressKey(KeyCode.Tab);
        session.PumpFrames(2);

        var frame = Frame(session);
        Assert.Contains(Hex(Outer), frame);
        Assert.Contains(Hex(Inner), frame);
    }

    /// <summary>
    /// A click focuses the control too, and must not light the ring. This is the assertion that
    /// keeps the feature from being an irritation.
    /// </summary>
    [Fact]
    public void ClickingItFocusesItWithoutTheRing()
    {
        var (session, target) = Start();
        using var _ = session;

        session.Window.Click(target);
        session.PumpFrames(2);

        Assert.Same(target, session.Application.PrimaryWindow.FocusedElement);

        var frame = Frame(session);
        Assert.DoesNotContain(Hex(Outer), frame);
        Assert.DoesNotContain(Hex(Inner), frame);
    }

    /// <summary>And the ring comes back the moment the keyboard is used again — the flag tracks
    /// how the current focus arrived, not how the session started.</summary>
    [Fact]
    public void TheRingReturnsOnTheNextTab()
    {
        var (session, target) = Start();
        using var _ = session;

        session.Window.Click(target);
        session.PumpFrames(2);
        Assert.DoesNotContain(Hex(Outer), Frame(session));

        session.Window.PressKey(KeyCode.Tab);
        session.PumpFrames(2);

        Assert.Contains(Hex(Outer), Frame(session));
    }

    /// <summary>
    /// Any key brings the ring back, not only Tab, in the frame the key itself brings about: the
    /// frame is not forced here. Only Tab did, so a control whose arrow keys move the focus moved
    /// it unseen after a click.
    /// </summary>
    [Fact]
    public void AnyKeyShowsTheRing_OnWhatHasFocus()
    {
        var (session, target) = Start();
        using var _ = session;

        session.Window.Click(target);
        session.PumpFrames(2);
        Assert.DoesNotContain(Hex(Outer), Frame(session));

        session.Window.PressKey(KeyCode.Down);
        session.Window.RenderLog.Clear();
        session.PumpFrame();

        Assert.Contains(Hex(Outer), session.Window.RenderLog.ToString());
    }

    /// <summary>Shift alone, Ctrl alone, or a shortcut with Ctrl, Alt or Super is the mouse
    /// user's hand on the keyboard, not keyboard navigation.</summary>
    [Fact]
    public void AModifierOrAShortcutDoesNot()
    {
        var (session, target) = Start();
        using var _ = session;

        session.Window.Click(target);
        session.Window.PressKey(KeyCode.ShiftLeft, KeyModifiers.Shift);
        session.Window.PressKey(KeyCode.CtrlLeft, KeyModifiers.Ctrl);
        session.Window.PressKey(KeyCode.C, KeyModifiers.Ctrl);
        session.Window.PressKey(KeyCode.F, KeyModifiers.Alt);
        session.Window.PressKey(KeyCode.Down, KeyModifiers.Super);
        session.PumpFrames(2);

        Assert.DoesNotContain(Hex(Outer), Frame(session));
    }

    /// <summary>The case that started it: a tab clicked, then the arrow moves to the next tab,
    /// which shows the ring.</summary>
    [Fact]
    public void ArrowingThroughTabsAfterAClickShowsTheRing()
    {
        using var session = HeadlessSession.Create(400, 160,
            options: new HeadlessOptions { RecordDrawCalls = true });
        session.Application.Theme = Loud;
        var tabs = Tabs.New()
            .Tab("General", () => TextElement.New("general page"))
            .Tab("Inbox", () => TextElement.New("inbox page"));
        session.Application.SetRoot(Box.New().Padding(20f).Children(tabs));
        session.PumpFrames(2);
        var strip = tabs.Children[0];

        session.Window.Click(strip.Children[0]);
        session.PumpFrames(2);
        Assert.DoesNotContain(Hex(Outer), Frame(session));

        session.Window.PressKey(KeyCode.Right);
        session.PumpFrames(2);

        Assert.Same(strip.Children[1], session.Application.PrimaryWindow.FocusedElement);
        Assert.Contains(Band(strip.Children[1].ScreenBorderBox, 3f), Frame(session));
    }

    [Fact]
    public void AnElementThatDidNotAskForOneGetsNothing()
    {
        var (session, _target) = Start(showVisual: false);
        using var _ = session;

        session.Window.PressKey(KeyCode.Tab);
        session.PumpFrames(2);

        var frame = Frame(session);
        Assert.DoesNotContain(Hex(Outer), frame);
        Assert.DoesNotContain(Hex(Inner), frame);
    }

    /// <summary>Opting out of the gate draws it however focus arrived, for an app that would
    /// rather always show where focus is.</summary>
    [Fact]
    public void TheKeyboardGateCanBeTurnedOff()
    {
        var (session, target) = Start(theme: Theme.Light.With(new FocusVisualTheme
        {
            OuterColor = Outer,
            InnerColor = Inner,
            KeyboardOnly = false,
        }));
        using var _ = session;

        session.Window.Click(target);
        session.PumpFrames(2);

        Assert.Contains(Hex(Outer), Frame(session));
    }

    /// <summary>
    /// The rings sit outside the control and outside each other, with the thin one against it.
    /// Asserted as geometry because "both colours appear somewhere" would pass with the two
    /// rings drawn on top of one another.
    /// </summary>
    [Fact]
    public void TheRingsAreConcentricAndOutsideTheControl()
    {
        var (session, target) = Start();
        using var _ = session;

        session.Window.PressKey(KeyCode.Tab);
        session.PumpFrames(2);
        var frame = Frame(session);

        var box = target.ScreenBorderBox;

        // Inner ring: 1px band starting 1px out, so its path is centred 1.5px out.
        Assert.Contains(Band(box, 1.5f), frame);
        // Outer ring: 2px band starting where the inner one ends, centred 1 + 1 + 1 = 3px out.
        Assert.Contains(Band(box, 3f), frame);
    }

    /// <summary>The corner radius grows with each ring, so they stay concentric with a rounded
    /// control instead of squaring off around it.</summary>
    [Fact]
    public void TheCornersFollowTheControl()
    {
        var (session, _target) = Start();
        using var _ = session;

        session.Window.PressKey(KeyCode.Tab);
        session.PumpFrames(2);
        var frame = Frame(session);

        Assert.Contains("r=5.5", frame);   // 4 + 1.5, the inner ring
        Assert.Contains("r=7", frame);     // 4 + 3, the outer
    }

    /// <summary>
    /// A focus moved between frames, from a post-frame callback rather than by input, moves the
    /// ring in the next frame. Nothing in the tree changed, so nothing asked for that frame, and
    /// the ring stayed where it was drawn until something else drew one: an app that focuses the
    /// tab its arrow keys opened once the strip is built again had it lag behind.
    /// </summary>
    [Fact]
    public void AFocusMovedBetweenFramesMovesTheRingInTheNextFrame()
    {
        var (session, first, second) = StartTwo();
        using var _ = session;
        session.Window.PressKey(KeyCode.Tab);
        session.PumpFrames(2);
        Assert.Same(first, session.Application.PrimaryWindow.FocusedElement);

        session.Application.PrimaryWindow.RequestPostFrameCallback(() => second.Focus());
        session.PumpFrame();
        session.Window.RenderLog.Clear();

        Assert.True(session.PumpFrame(), "No frame came after the focus moved.");
        var frame = session.Window.RenderLog.ToString();
        Assert.Contains(Band(second.ScreenBorderBox, 3f), frame);
        Assert.DoesNotContain(Band(first.ScreenBorderBox, 3f), frame);
    }

    /// <summary>And the ring goes when the focus moves between frames to something without one.</summary>
    [Fact]
    public void AFocusMovedBetweenFramesToNoRingTakesTheRingAway()
    {
        var (session, first, second) = StartTwo(secondShowsVisual: false);
        using var _ = session;
        session.Window.PressKey(KeyCode.Tab);
        session.PumpFrames(2);

        session.Application.PrimaryWindow.RequestPostFrameCallback(() => second.Focus());
        session.PumpFrame();
        session.Window.RenderLog.Clear();

        Assert.True(session.PumpFrame(), "No frame came after the focus moved.");
        Assert.DoesNotContain(Hex(Outer), session.Window.RenderLog.ToString());
    }

    // ── Every focusable element ──────────────────────────────────────────

    private static HeadlessSession Show(Element root, int width = 300, int height = 300)
    {
        var session = HeadlessSession.Create(width, height, options: new HeadlessOptions { RecordDrawCalls = true });
        session.Application.Theme = Loud;
        session.Application.SetRoot(root);
        session.PumpFrames(2);
        return session;
    }

    /// <summary>It was asked for by each control, so a box an app made focusable took the focus unseen.</summary>
    [Fact]
    public void ABoxMadeFocusableHasOneUnasked()
    {
        var box = Box.New().Width(80f).Height(30f);
        box.IsFocusable = true;
        using var session = Show(Box.New().Padding(20f).Children(box));
        session.Window.PressKey(KeyCode.Tab);
        session.PumpFrames(2);
        Assert.Contains(Band(box.ScreenBorderBox, 3f), Frame(session));
    }

    /// <summary>These change their own border or thumb: the window's ring as well would be two.</summary>
    [Fact]
    public void AControlThatShowsItsFocusItself_HasNoneOfTheWindows()
    {
        Element[] controls =
        [
            Checkbox.New(false, "A"), RadioButton.New("g", false, "B"), ToggleSwitch.New(), Slider.New(), TextInput.New("c"), TextArea.New("d"), Dropdown.New(["e", "f"]),
            MultiSelect.New(["e", "f"]), RangeSlider.New(20, 60),
            ComboBox.New(), NumericUpDown.New(), DatePicker.New(), TimePicker.New(), MonthCalendar.New(), ColorPicker.New(Color.Red), ColorPanel.New(Color.Red),
            new RichTextEditorElement(),
        ];
        foreach (var control in controls)
        {
            using var session = Show(Box.New().Padding(20f).Children(control), 500, 500);
            session.Window.PressKey(KeyCode.Tab);
            session.PumpFrames(2);
            Assert.NotNull(session.Window.Window.FocusedElement);
            Assert.DoesNotContain(Band(session.Window.Window.FocusedElement.ScreenBorderBox, 3f), Frame(session));
        }
    }

    /// <summary>A viewer draws no caret, and its border changes too little to see. One the app says shows its
    /// focus another way has no ring, also when that was said before it was made read-only.</summary>
    [Fact]
    public void AReadOnlyTextAreaAndEditorHaveIt_UnlessTheAppSaysOtherwise()
    {
        foreach (bool off in new[] { false, true })
        {
            var area = TextArea.New("Notes");
            var editor = new RichTextEditorElement();
            foreach (var viewer in new Element[] { area, editor })
                if (off) viewer.ShowsFocusVisual = false;
            area.ReadOnly = true;
            editor.ReadOnly = true;
            foreach (var viewer in new Element[] { area, editor })
            {
                using var session = Show(Box.New().Padding(20f).Children(viewer), 500, 500);
                session.Window.PressKey(KeyCode.Tab);
                session.PumpFrames(2);
                Assert.Same(viewer, session.Window.Window.FocusedElement);
                Assert.Equal(!off, Frame(session).Contains(Band(viewer.ScreenBorderBox, 3f)));
            }
        }
    }

    /// <summary>What a build says of the ring reaches the element on screen, which keeps the focus.</summary>
    [Fact]
    public void ARebuildCanTurnItOffAndOn()
    {
        var off = new Signal<bool>(false);
        using var session = Show(new Rebuilt(() =>
        {
            var box = Box.New().Width(80f).Height(30f);
            box.IsFocusable = true;
            if (off.Value) box.ShowsFocusVisual = false;
            return Box.New().Padding(20f).Children(box);
        }).Mount());
        session.Window.PressKey(KeyCode.Tab);
        session.PumpFrames(2);
        var focused = session.Window.Window.FocusedElement!;
        foreach (bool ring in new[] { true, false, true })
        {
            off.Value = !ring;
            session.PumpFrames(2);
            Assert.Same(focused, session.Window.Window.FocusedElement);
            Assert.Equal(ring, Frame(session).Contains(Band(focused.ScreenBorderBox, 3f)));
        }
    }

    private sealed class Rebuilt(Func<Element> build) : Component
    {
        public override Element Build() => build();
    }

    /// <summary>The ring is drawn over everything, so of an element scrolled half away it goes round the
    /// half that shows, and there is none of one scrolled right out.</summary>
    [Fact]
    public void ItStaysInTheScrollViewTheElementIsIn()
    {
        var box = Box.New().Width(80f).Height(100f).FlexShrink(0);
        box.IsFocusable = true;
        var view = ScrollView.Vertical().Width(200f).Height(150f).Children(box, Box.New().Height(900f).FlexShrink(0));
        using var session = Show(Box.New().Padding(20f).Children(view));
        session.Window.PressKey(KeyCode.Tab);
        session.PumpFrames(2);
        Assert.Contains(Band(new Rect(20, 20, 80, 100), 3f), Frame(session));

        view.ScrollOffsetY = 40;
        session.PumpFrames(2);
        Assert.Contains(Band(new Rect(20, 20, 80, 60), 3f), Frame(session));

        view.ScrollOffsetY = 400;
        session.PumpFrames(2);
        Assert.DoesNotContain(Hex(Outer), Frame(session));
    }

    /// <summary>Round a view that fills the window it was drawn where there is no window.</summary>
    [Fact]
    public void AtTheWindowsEdgeItIsDrawnInside()
    {
        var view = ScrollView.Vertical().Width(300f).Height(300f).Children(Box.New().Height(900f).FlexShrink(0));
        using var session = Show(view);
        session.Window.PressKey(KeyCode.Tab);
        session.PumpFrames(2);
        Assert.Same(view, session.Window.Window.FocusedElement);
        Assert.Contains(Band(new Rect(4, 4, 292, 292), 3f), Frame(session));
    }

    /// <summary>A menu over the focused element covers its ring, as it covers the element.</summary>
    [Fact]
    public void WhatIsOpenAboveTheElementCoversIt()
    {
        var box = Box.New().Width(200f).Height(200f).ContextMenu(() => [new ContextMenuItem { Label = "Open" }]);
        box.IsFocusable = true;
        using var session = Show(Box.New().Padding(20f).Children(box));
        session.Window.PressKey(KeyCode.Tab);
        session.Window.PressKey(KeyCode.F10, KeyModifiers.Shift);
        session.PumpFrames(30);
        Assert.Single(session.Window.OverlayContents);

        var frame = Frame(session);
        int ring = frame.IndexOf(Band(box.ScreenBorderBox, 3f), StringComparison.Ordinal);
        Assert.True(ring >= 0, "The ring went when the menu opened.");
        Assert.True(ring < frame.IndexOf("Open", StringComparison.Ordinal), "The ring was drawn over the menu.");
    }

    private static (HeadlessSession Session, BoxElement First, BoxElement Second) StartTwo(
        bool secondShowsVisual = true)
    {
        var session = HeadlessSession.Create(300, 120,
            options: new HeadlessOptions { RecordDrawCalls = true });
        session.Application.Theme = Loud;

        var first = Box.New().Width(80f).Height(30f);
        first.IsFocusable = true;
        first.ShowsFocusVisual = true;
        var second = Box.New().Width(80f).Height(30f);
        second.IsFocusable = true;
        second.ShowsFocusVisual = secondShowsVisual;

        session.Application.SetRoot(Flex.Row(gap: 20f).Padding(20f).Children(first, second));
        session.PumpFrames(2);
        return (session, first, second);
    }

    private static string Band(Rect box, float inflate) =>
        $"({F(box.X - inflate)},{F(box.Y - inflate)} {F(box.Width + inflate * 2)}x{F(box.Height + inflate * 2)})";

    private static string F(float v) =>
        MathF.Round(v, 2).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);

    private static string Hex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";
}
