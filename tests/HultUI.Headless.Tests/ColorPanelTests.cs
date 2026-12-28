using HultUI.Core.Accessibility;
using HultUI.Core.Builders;
using HultUI.Core.Components;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Reactivity;
using Xunit;

namespace HultUI.Headless.Tests;

/// <summary>
/// The parts of a colour panel: the square, the strips and the text give the colour between them, and what a
/// colour cannot say, the hue of a grey, is not lost on the way through one.
/// </summary>
public class ColorPanelTests
{
    private static HeadlessSession Mount(ColorPanelElement panel, bool dpad = false)
    {
        var session = HeadlessSession.Create(400, 400);
        session.Window.Window.ArrowKeysMoveFocus = dpad;
        session.Window.SetRoot(Flex.Column(gap: 8).Padding(40).AlignItems(AlignItems.FlexStart).Children(
            Button.New("Before"), panel, Button.New("After")));
        session.PumpFrame();
        return session;
    }

    private static (HeadlessSession Session, ColorPanelElement Panel, List<Color> Told) Mount(string color, bool alpha = false)
    {
        var told = new List<Color>();
        var panel = ColorPanel.New(Color.FromHex(color)).AllowAlpha(alpha).Changed(told.Add);
        return (Mount(panel), panel, told);
    }

    private static Element Square(ColorPanelElement panel) => panel.Children[0];
    private static TextInputElement Text(ColorPanelElement panel) => (TextInputElement)panel.Children[^1].Children[1];

    /// <summary>The place in <paramref name="element"/> this far across and down it.</summary>
    private static Point At(Element element, float across, float down)
    {
        var box = element.WindowBorderBox;
        return new Point(box.X + box.Width * across, box.Y + box.Height * down);
    }

    private static AccessibilityNode Node(HeadlessSession session, string name) => session.Window.GetByText(name).Node;
    private static double? Read(HeadlessSession session, string name) => Node(session, name).Range?.Value;

    // ── The square ───────────────────────────────────────────────────────

    [Theory]
    [InlineData(1f, 0f, "#0080FF")]
    [InlineData(0f, 0f, "#FFFFFF")]
    [InlineData(1f, 0.5f, "#004080")]
    [InlineData(0.5f, 0f, "#80BFFF")]
    [InlineData(0.5f, 1f, "#000000")]
    public void APressInTheSquare_GivesTheShadeThere(float across, float down, string expected)
    {
        var (session, panel, told) = Mount("#0080FF");
        using var _ = session;
        panel.Value = Color.FromHex("#336699");   // the same hue, elsewhere in the square
        var at = At(Square(panel), across, down);
        // The far edges are the next element's: just inside them, and dragged onto them.
        session.Window.MouseDown(Math.Min(at.X, Square(panel).WindowBorderBox.Right - 1), Math.Min(at.Y, Square(panel).WindowBorderBox.Bottom - 1));
        session.Window.MoveMouse(at.X, at.Y);
        session.Window.MouseUp(at.X, at.Y);

        Assert.Equal(expected, panel.Value.ToHex());
        Assert.Equal(panel.Value, told[^1]);
        Assert.Equal(expected, Text(panel).Text);
    }

    [Fact]
    public void ADrag_TellsOneColourAFrame_AndTheLastAsItEnds()
    {
        var (session, panel, told) = Mount("#0080FF");
        using var _ = session;
        var square = Square(panel);
        var from = At(square, 0.5f, 0.5f);
        session.Window.MouseDown(from.X, from.Y);
        session.PumpFrame();
        Assert.Single(told);

        for (int i = 1; i <= 10; i++) session.Window.MoveMouse(from.X + i, from.Y + i);
        Assert.Single(told);
        session.PumpFrame();
        Assert.Equal(2, told.Count);

        // Past the corner, which is as far as it goes, and let go before another frame.
        var out_ = At(square, 1.5f, -0.5f);
        session.Window.MoveMouse(out_.X, out_.Y);
        session.Window.MouseUp(out_.X, out_.Y);
        Assert.Equal(["#0080FF"], told.Skip(2).Select(c => c.ToHex()));
        session.Window.MoveMouse(from.X, from.Y);
        session.PumpFrame();
        Assert.Equal(3, told.Count);
    }

    [Fact]
    public void AFinger_DragsTheThumb_AndTheScrolledPageRoundItStays()
    {
        var panel = ColorPanel.New(Color.FromHex("#0080FF"));
        var scroll = ScrollView.Vertical().Height(260).Children(Flex.Column().Children(panel, Box.New().Height(900).FlexShrink(0)));
        using var session = HeadlessSession.Create(400, 300);
        session.Window.SetRoot(Box.New().Children(scroll));
        session.PumpFrame();

        var (from, to) = (At(Square(panel), 0.25f, 0.9f), At(Square(panel), 0.5f, 0.5f));
        session.Window.TouchDown(1, from.X, from.Y);
        session.PumpFrame();
        Assert.Equal("#0080FF", panel.Value.ToHex());   // a press alone may be the start of nothing
        for (int i = 1; i <= 8; i++)
        {
            session.Window.TouchMove(1, from.X + (to.X - from.X) * i / 8, from.Y + (to.Y - from.Y) * i / 8);
            session.PumpFrame();
        }
        session.Window.TouchUp(1);
        session.PumpFrames(3);
        Assert.Equal("#406080", panel.Value.ToHex());
        Assert.Equal(0, scroll.ScrollOffsetY);
    }

    /// <summary>In a window so low that the square is all there is to see, up and down scroll to the rest: there is
    /// nowhere else to put the finger.</summary>
    [Fact]
    public void AFinger_ScrollsFromTheSquare_WhereItFillsWhatCanBeSeen()
    {
        var panel = ColorPanel.New(Color.FromHex("#0080FF"));
        var scroll = ScrollView.Vertical().Height(180).Children(Flex.Column().Children(panel, Box.New().Height(900).FlexShrink(0)));
        using var session = HeadlessSession.Create(400, 180);
        session.Window.SetRoot(Box.New().Children(scroll));
        session.PumpFrame();
        session.Window.Swipe(At(Square(panel), 0.5f, 0.9f), At(Square(panel), 0.5f, 0.2f), TimeSpan.FromMilliseconds(300));
        session.PumpFrame();
        Assert.True(scroll.ScrollOffsetY > 50);
        Assert.Equal("#0080FF", panel.Value.ToHex());

        for (int i = 0; i < 3; i++) session.PumpFrame(TimeSpan.FromSeconds(1));   // the glide's end
        scroll.ScrollOffsetY = 0;
        session.PumpFrames(2);
        session.Window.Swipe(At(Square(panel), 0.2f, 0.5f), At(Square(panel), 0.75f, 0.5f), TimeSpan.FromMilliseconds(300));
        session.PumpFrame();
        Assert.Equal((0f, 75d, 50d), (scroll.ScrollOffsetY, Read(session, "Saturation"), Read(session, "Brightness")));
    }

    [Fact]
    public void ATap_GivesTheShadeUnderTheFinger()
    {
        var (session, panel, told) = Mount("#0080FF");
        using var _ = session;
        var at = At(Square(panel), 0.5f, 0.5f);
        session.Window.Tap(at.X, at.Y);
        Assert.Equal("#406080", panel.Value.ToHex());
        Assert.Single(told);
    }

    /// <summary>What is drawn at a place is what a press there gives: the strips' tracks reach past the ends of
    /// the thumb's way, and their colours do not.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void TheColourUnderThePointer_IsTheOneItGives(int part)
    {
        var (session, panel, _) = Mount("#0080FF80", alpha: true);
        using var _s = session;
        foreach (float across in (float[])[0.05f, 0.2f, 0.37f, 0.5f, 0.81f, 0.95f])
        {
            // The thumbs at the other end.
            panel.Value = Color.FromHex(across < 0.5f ? "#FF0004" : "#FF040000");
            session.PumpFrames(2);
            var at = At(panel.Children[part], across, part == 0 ? across : 0.5f);
            using var bitmap = session.Window.CapturePixels();
            var drawn = bitmap.PeekPixels().GetPixelColor((int)at.X, (int)at.Y);
            session.Window.Click((int)at.X + 0.5f, (int)at.Y + 0.5f);

            var given = part == 2 ? panel.Value : panel.Value with { A = 255 };
            if (part == 1) given = new Hsv(Read(session, "Hue")!.Value, 1, 1).ToColor();
            // Over the lighter or the darker square of the board.
            double Off(byte under) => new[] { (drawn.Red, given.R), (drawn.Green, given.G), (drawn.Blue, given.B) }
                .Max(c => Math.Abs(c.Item1 - (c.Item2 * given.A + under * (255 - given.A)) / 255.0));
            double off = part == 2 ? Math.Min(Off(255), Off(204)) : Off(255);
            Assert.True(off <= 6, $"{across}: {drawn} is drawn, {given.ToHex()} is given");
        }
    }

    // ── The keyboard ─────────────────────────────────────────────────────

    [Theory]
    [InlineData(KeyCode.Left, KeyModifiers.None, 49, 50)]
    [InlineData(KeyCode.Right, KeyModifiers.None, 51, 50)]
    [InlineData(KeyCode.Down, KeyModifiers.None, 50, 49)]
    [InlineData(KeyCode.Up, KeyModifiers.None, 50, 51)]
    [InlineData(KeyCode.Left, KeyModifiers.Shift, 40, 50)]
    [InlineData(KeyCode.Up, KeyModifiers.Shift, 50, 60)]
    [InlineData(KeyCode.PageUp, KeyModifiers.None, 50, 60)]
    [InlineData(KeyCode.PageDown, KeyModifiers.None, 50, 40)]
    [InlineData(KeyCode.Home, KeyModifiers.None, 0, 50)]
    [InlineData(KeyCode.End, KeyModifiers.None, 100, 50)]
    public void AKeyInTheSquare_MovesOneWay_AndAReaderIsOnTheOneItMoved(KeyCode key, KeyModifiers modifiers, int saturation, int brightness)
    {
        var (session, panel, told) = Mount("#0080FF");
        using var _ = session;
        var at = At(Square(panel), 0.5f, 0.5f);
        session.Window.Click(at.X, at.Y);
        told.Clear();

        session.Window.PressKey(key, modifiers);
        session.PumpFrame();
        Assert.Equal((saturation, brightness), (Read(session, "Saturation"), Read(session, "Brightness")));
        Assert.Single(told);
        bool across = saturation != 50;
        // What a reader draws its box round.
        foreach (string name in (string[])["Saturation", "Brightness"])
            Assert.Equal(Square(panel).WindowBorderBox, session.Window.GetByText(name).Element.WindowBorderBox);
        Assert.Equal((across, !across), (Node(session, "Saturation").IsFocused, Node(session, "Brightness").IsFocused));
    }

    [Fact]
    public void Tab_StopsOnceAtTheSquare_AndOnceAtEachOtherPart()
    {
        var (session, panel, _) = Mount("#0080FF", alpha: true);
        using var _s = session;
        List<string?> Stops(KeyModifiers modifiers)
        {
            var stops = new List<string?>();
            for (int i = 0; i < 7; i++)
            {
                session.Window.PressKey(KeyCode.Tab, modifiers);
                session.PumpFrame();
                stops.Add(session.Window.Find(n => n.IsFocused)?.Node.Name);
            }
            return stops;
        }
        Assert.Equal(["Before", "Saturation", "Hue", "Opacity", "Hex colour", "After", "Before"], Stops(KeyModifiers.None));

        // From the other of the square's two as well, where Up had left the focus.
        session.Window.PressKey(KeyCode.Tab);
        session.Window.PressKey(KeyCode.Down);
        session.Window.PressKey(KeyCode.Tab);
        session.PumpFrame();
        Assert.Equal("Hue", session.Window.Find(n => n.IsFocused)?.Node.Name);
        session.Window.PressKey(KeyCode.Tab, KeyModifiers.Shift);
        session.PumpFrame();
        Assert.Contains(session.Window.Window.FocusedElement, Square(panel).Children);
    }

    /// <summary>On a D-pad the arrows are the way out too: walking the brightness down to black to get to the
    /// strip below would lose the colour.</summary>
    [Fact]
    public void OnADPad_TheSquareIsTwoSliders_OneAboveTheOther()
    {
        var panel = ColorPanel.New(Color.FromHex("#0080FF"));
        using var session = Mount(panel, dpad: true);
        string? On(KeyCode key)
        {
            session.Window.PressKey(key);
            session.PumpFrame();
            return session.Window.Find(n => n.IsFocused)?.Node.Name;
        }
        Assert.Equal("Saturation", On(KeyCode.Down));
        Assert.Equal("Saturation", On(KeyCode.Left));
        Assert.Equal("Brightness", On(KeyCode.Down));
        Assert.Equal("Brightness", On(KeyCode.Left));
        Assert.Equal((99, 99), (Read(session, "Saturation"), Read(session, "Brightness")));
        Assert.Equal("Hue", On(KeyCode.Down));
        Assert.Equal("Brightness", On(KeyCode.Up));
        Assert.Equal("Brightness", On(KeyCode.Right));
        Assert.Equal("Saturation", On(KeyCode.Up));
        Assert.Equal("Before", On(KeyCode.Up));
        Assert.Equal((99, 100), (Read(session, "Saturation"), Read(session, "Brightness")));
    }

    // ── What a colour does not say ───────────────────────────────────────

    [Fact]
    public void ThroughBlack_AndGrey_TheHueAndTheSaturationStay()
    {
        var (session, panel, _) = Mount("#0080FF");
        using var _s = session;
        var square = Square(panel);
        void Drag(float across, float down)
        {
            var to = At(square, across, down);
            session.Window.MoveMouse(to.X, to.Y);
            session.PumpFrame();
        }
        var corner = At(square, 0.99f, 0.01f);
        session.Window.MouseDown(corner.X, corner.Y);
        Drag(1f, 1f);
        Assert.Equal("#000000", panel.Value.ToHex());
        Drag(1f, 0f);
        Assert.Equal("#0080FF", panel.Value.ToHex());
        Drag(0f, 0f);
        Assert.Equal("#FFFFFF", panel.Value.ToHex());
        Drag(1f, 0f);
        Assert.Equal("#0080FF", panel.Value.ToHex());
        session.Window.MouseUp(corner.X, corner.Y);
    }

    /// <summary>An app that keeps the colour and builds again with it hands back a black with no hue.</summary>
    [Fact]
    public void AnAppThatBuildsAgainWithEachColour_DoesNotLoseThemEither()
    {
        var page = new Page();
        using var session = HeadlessSession.Create(400, 400);
        session.Window.SetRoot(page.Mount());
        session.PumpFrame();
        var panel = page.Panel.Current!;

        var hue = panel.Children[1];
        hue.Focus();
        page.Color = Color.Black;
        page.Refresh();
        session.PumpFrame();
        Assert.Equal(Color.Black, panel.Value);
        session.Window.PressKey(KeyCode.Home);
        for (int i = 0; i < 12; i++) session.Window.PressKey(KeyCode.Right);
        session.PumpFrame();
        Assert.Equal(12, Read(session, "Hue"));

        // Up from black: the hue chosen while it was, and full colour as before.
        Square(panel).Children[1].Focus();
        for (int i = 0; i < 10; i++) { session.Window.PressKey(KeyCode.PageUp); session.PumpFrame(); }
        Assert.Same(panel, page.Panel.Current);
        Assert.Equal(12, Read(session, "Hue"));
        Assert.Equal("#FF3300", page.Color.ToHex());
    }

    private sealed class Page : Component
    {
        public readonly Ref<ColorPanelElement> Panel = new();
        public Color Color = Color.FromHex("#0080FF");
        public void Refresh() => MarkDirty();
        public override Element Build() => Flex.Column().AlignItems(AlignItems.FlexStart).Children(
            ColorPanel.New(Color).Changed(c => { Color = c; MarkDirty(); }).WithRef(Panel));
    }

    [Fact]
    public void AColourSetFromCode_IsShown_AndNotTold()
    {
        var (session, panel, told) = Mount("#0080FF");
        using var _ = session;
        panel.Value = Color.FromHex("#FF8000");
        session.PumpFrame();
        Assert.Equal("#FF8000", Text(panel).Text);
        Assert.InRange(Read(session, "Hue")!.Value, 30, 30.2);
        Assert.Empty(told);
    }

    // ── Text ─────────────────────────────────────────────────────────────

    private static void Type(HeadlessSession session, ColorPanelElement panel, string text)
    {
        Text(panel).Focus();
        session.Window.PressKey(KeyCode.A, KeyModifiers.Ctrl);
        session.Window.TypeText(text);
    }

    [Fact]
    public void SixDigits_AreTakenAsTheyAreTyped()
    {
        var (session, panel, told) = Mount("#0080FF");
        using var _ = session;
        Type(session, panel, "ff800");
        Assert.Empty(told);
        session.Window.TypeText("0");
        Assert.Equal(["#FF8000"], told.Select(c => c.ToHex()));
        Assert.Equal("ff8000", Text(panel).Text);   // left as it is typed

        session.Window.PressKey(KeyCode.Enter);
        Assert.Equal("#FF8000", Text(panel).Text);
        Assert.Single(told);
    }

    /// <summary>A field that writes the colour out again after each key puts the alpha back as it is erased. The
    /// app here builds again with every colour, and once more after every key, as a clock on the page would.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheAlpha_CanBeErased_AndTypedAgain(bool popup)
    {
        var page = new AlphaPage(popup);
        using var session = HeadlessSession.Create(400, 400);
        session.Window.SetRoot(page.Mount());
        session.PumpFrame();
        if (popup)
        {
            page.Picker.Current!.OpenPopup();
            session.PumpFrames(2);
        }
        var panel = popup ? page.Picker.Current!.Panel! : page.Panel.Current!;
        Text(panel).Focus();
        session.Window.PressKey(KeyCode.End);

        (string, string) After(Action act)
        {
            act();
            session.PumpFrame();
            page.Refresh();
            session.PumpFrame();
            return (Text(panel).Text, page.Color.ToHex());
        }
        void Erase() => session.Window.PressKey(KeyCode.Backspace);
        Assert.Equal(("#0080FF8", "#0080FF80"), After(Erase));
        Assert.Equal(("#0080FF", "#0080FF"), After(Erase));      // no alpha is opaque
        Assert.Equal(("#0080F", "#0080FF"), After(Erase));
        Assert.Equal(("#0080FF", "#0080FF"), After(() => session.Window.TypeText("F")));
        Assert.Equal(("#0080FF4", "#0080FF"), After(() => session.Window.TypeText("4")));
        Assert.Equal(("#0080FF40", "#0080FF40"), After(() => session.Window.TypeText("0")));

        // Half an alpha is no colour: the one there is comes back, but only as the field is left.
        Assert.Equal(("#0080FF4", "#0080FF40"), After(Erase));
        Assert.Equal(("#0080FF40", "#0080FF40"), After(() => session.Window.PressKey(KeyCode.Tab)));
    }

    private sealed class AlphaPage(bool popup) : Component
    {
        public readonly Ref<ColorPanelElement> Panel = new();
        public readonly Ref<ColorPickerElement> Picker = new();
        public Color Color = Color.FromHex("#0080FF80");
        public void Refresh() => MarkDirty();
        private void Keep(Color color) { Color = color; MarkDirty(); }
        public override Element Build() => Flex.Column().AlignItems(AlignItems.FlexStart).Children(popup
            ? ColorPicker.New(Color).AllowAlpha().Changed(Keep).WithRef(Picker)
            : ColorPanel.New(Color).AllowAlpha().Changed(Keep).WithRef(Panel));
    }

    [Theory]
    [InlineData("#f80", "#FF8800")]
    [InlineData("f80", "#FF8800")]
    public void AShortColour_IsTakenWithEnter_OrAsTheFocusLeaves(string typed, string expected)
    {
        foreach (var key in (KeyCode[])[KeyCode.Enter, KeyCode.Tab])
        {
            var (session, panel, told) = Mount("#0080FF");
            using var _ = session;
            Type(session, panel, typed);
            Assert.Empty(told);
            session.Window.PressKey(key);
            Assert.Equal([expected], told.Select(c => c.ToHex()));
            Assert.Equal(expected, Text(panel).Text);
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("blue")]
    [InlineData("#12345")]
    public void WhatIsNoColour_GoesBackToTheOneThereIs(string typed)
    {
        var (session, panel, told) = Mount("#0080FF");
        using var _ = session;
        Type(session, panel, typed);
        if (typed == "") session.Window.PressKey(KeyCode.Backspace);
        Assert.NotEqual("#0080FF", Text(panel).Text);
        session.Window.PressKey(KeyCode.Tab);
        Assert.Equal("#0080FF", Text(panel).Text);
        Assert.Empty(told);
    }

    [Fact]
    public void AColourTheAppGives_ReplacesWhatWasBeingTyped()
    {
        var (session, panel, told) = Mount("#0080FF");
        using var _ = session;
        Type(session, panel, "#12");
        panel.Value = Color.FromHex("#FF8000");
        Assert.Equal("#FF8000", Text(panel).Text);
        Assert.Empty(told);
    }

    // ── Opacity ──────────────────────────────────────────────────────────

    [Fact]
    public void WithAlpha_TheStripAndTheText_ChangeIt()
    {
        var (session, panel, told) = Mount("#0080FF80", alpha: true);
        using var _ = session;
        Assert.Equal("#0080FF80", Text(panel).Text);
        Assert.Equal(50, Read(session, "Opacity"));

        panel.Children[2].Focus();
        session.Window.PressKey(KeyCode.Home);
        Assert.Equal("#0080FF00", panel.Value.ToHex());
        session.Window.PressKey(KeyCode.End);
        Assert.Equal("#0080FF", panel.Value.ToHex());

        Type(session, panel, "#ff800040");
        Assert.Equal("#FF800040", panel.Value.ToHex());
        Type(session, panel, "#ff8000");
        Assert.Equal("#FF8000", panel.Value.ToHex());
        Assert.Equal(panel.Value, told[^1]);
    }

    [Fact]
    public void WithoutAlpha_TheColourIsOpaque_AndHasNoStripForIt()
    {
        var (session, panel, told) = Mount("#0080FF80");
        using var _ = session;
        Assert.Equal("#0080FF", panel.Value.ToHex());
        Assert.Null(session.Window.FindByText("Opacity"));
        Type(session, panel, "#ff800040");
        Assert.Equal("#ff8000", Text(panel).Text);   // no room for more
        Assert.All(told, c => Assert.Equal(255, c.A));

        // And the alpha it was given is there when it may be shown.
        panel.Value = Color.FromHex("#0080FF80");
        panel.AllowAlpha = true;
        session.PumpFrame();
        Assert.Equal("#0080FF80", panel.Value.ToHex());
        Assert.NotNull(session.Window.FindByText("Opacity"));
        panel.AllowAlpha = false;
        session.PumpFrame();
        Assert.Null(session.Window.FindByText("Opacity"));
    }

    // ── A reader ─────────────────────────────────────────────────────────

    [Fact]
    public void AReader_SetsEachPart_AndIsToldOfTheNewValue()
    {
        var (session, panel, told) = Mount("#0080FF", alpha: true);
        using var _ = session;
        var router = (AccessibilityActionRouter)session.Window.InstallActionRouter();
        var bridge = session.Window.InstallAccessibilityBridge();
        session.PumpFrame(TimeSpan.FromSeconds(1));
        bridge.ClearDiffs();

        void Set(string name, double value)
        {
            router.SetRangeValue(Node(session, name).ElementId, value);
            session.PumpFrame(TimeSpan.FromSeconds(1));
        }
        Set("Brightness", 50);
        Set("Saturation", 25);
        Assert.Equal("#607080", panel.Value.ToHex());
        Assert.Equal(["Brightness", "Saturation"], bridge.Diffs.SelectMany(d => d.PropertyChanged)
            .Where(c => c.PropertyName == AccessibilityProperties.RangeValue).Select(c => c.Node.Name).Distinct().Order());

        Set("Hue", 0);
        Set("Opacity", 0);
        Assert.Equal("#80606000", panel.Value.ToHex());
        Assert.Equal(4, told.Count);
    }

    [Fact]
    public void ADisabledPanel_TakesNothing()
    {
        var (session, panel, told) = Mount("#0080FF");
        using var _ = session;
        panel.Enabled(false);
        session.PumpFrame();
        var at = At(Square(panel), 0.5f, 0.5f);
        session.Window.Click(at.X, at.Y);
        session.Window.PressKey(KeyCode.Tab);   // on from the click, past the panel
        session.PumpFrame();
        Assert.Equal("After", session.Window.Find(n => n.IsFocused)?.Node.Name);
        session.Window.PressKey(KeyCode.Tab, KeyModifiers.Shift);
        session.PumpFrame();
        Assert.Equal("Before", session.Window.Find(n => n.IsFocused)?.Node.Name);
        Assert.Empty(told);
    }

    // ── Size ─────────────────────────────────────────────────────────────

    [Fact]
    public void TheSquare_IsTwoThirdsAsHighAsItIsWide_AndGivesWayInALowPanel()
    {
        var panel = ColorPanel.New(Color.Red);
        using var session = Mount(panel);
        Assert.Equal((240f, 160f), (Square(panel).Layout.Width, Square(panel).Layout.Height));
        float rest = panel.Layout.Height - 160;

        panel.Width(180);
        panel.MarkLayoutDirty();
        session.PumpFrame();
        Assert.Equal((180f, 120f), (Square(panel).Layout.Width, Square(panel).Layout.Height));
        Assert.Equal(rest + 120, panel.Layout.Height, 0.01f);

        panel.Height(rest + 90);
        panel.MarkLayoutDirty();
        session.PumpFrame();
        Assert.Equal((180f, 90f), (Square(panel).Layout.Width, Square(panel).Layout.Height));
    }
}
