using HultUI.Core.Accessibility;
using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.RichText;
using HultUI.Core.Styling;
using HultUI.Testing;
using HultUI.Themes;
using SkiaSharp;
using Xunit;

namespace HultUI.Headless.Tests;

using Scrollbar = HultUI.Core.Builders.Scrollbar;
using Text = HultUI.Core.Builders.Text;

/// <summary>
/// The built-in controls as they are drawn, in the light and the dark theme and in every named
/// scheme, on the page and on a raised surface: what tells each from what it stands on reaches 3 to 1 (WCAG 1.4.11). The theme's
/// own colours are checked in ThemeContrastTests; these check that the controls use them.
/// </summary>
public class ControlContrastTests
{
    /// <summary>Where on the control to look: across its left edge, or down through a point of its track.</summary>
    private enum Look { LeftEdge, TrackEnd }

    private static readonly Dictionary<string, (Func<Element> Make, Look At)> Controls = new()
    {
        ["text field"] = (() => TextInput.New("abc").Width(160f), Look.LeftEdge),
        ["text area"] = (() => TextArea.New("abc").Width(160f).Height(60f), Look.LeftEdge),
        ["combo box"] = (() => ComboBoxElement.New("abc").Width(160f), Look.LeftEdge),
        ["dropdown"] = (() => DropdownElement.New(["One", "Two"], 0), Look.LeftEdge),
        ["multi-select"] = (() => MultiSelectElement.New(["One", "Two"], [0]), Look.LeftEdge),
        ["number field"] = (() => NumericUpDownElement.New(5), Look.LeftEdge),
        ["date picker"] = (() => DatePickerElement.New(new DateOnly(2026, 12, 22)), Look.LeftEdge),
        ["time picker"] = (() => TimePickerElement.New(new TimeOnly(9, 30)), Look.LeftEdge),
        ["colour picker"] = (() => ColorPickerElement.New(Color.FromHex("#1E90FF")), Look.LeftEdge),
        ["check box"] = (() => CheckboxElement.New(), Look.LeftEdge),
        ["checked box"] = (() => CheckboxElement.New(true), Look.LeftEdge),
        ["radio button"] = (() => RadioButtonElement.New("g"), Look.LeftEdge),
        ["chosen radio button"] = (() => RadioButtonElement.New("g", true), Look.LeftEdge),
        ["switch, off"] = (() => ToggleSwitchElement.New(), Look.LeftEdge),
        ["switch, on"] = (() => ToggleSwitchElement.New(true), Look.LeftEdge),
        ["secondary button"] = (() => Button.New("Cancel", ButtonVariant.Secondary), Look.LeftEdge),
        ["toggle button, off"] = (() => ToggleButton.New("Bold"), Look.LeftEdge),
        ["toggle button, on"] = (() => ToggleButton.New("Bold", true), Look.LeftEdge),
        ["ghost toggle button, on"] = (() => ToggleButton.New("Bold", true, ButtonVariant.Ghost), Look.LeftEdge),
        ["slider with two handles' track"] = (() => RangeSliderElement.New(20, 60).Width(160f), Look.TrackEnd),
        ["slider's track"] = (() => SliderElement.New(20).Width(160f), Look.TrackEnd),
        ["progress bar's track"] = (() => ProgressBarElement.New(0.2).Width(160f), Look.TrackEnd),
    };

    /// <summary>The built-in themes and the named schemes.</summary>
    public static TheoryData<string> Themes => ["Light", "Dark", .. ContrastThemes.Names, .. ThemeCatalog.All.Select(t => t.Id)];

    private static Theme Named(string name) => name switch
    {
        "Light" => Theme.Light,
        "Dark" => Theme.Dark,
        _ => ContrastThemes.Named(name) ?? ThemeCatalog.ById(name).ToTheme(),
    };

    public static TheoryData<string, string, bool> Cases()
    {
        var data = new TheoryData<string, string, bool>();
        foreach (var name in Controls.Keys)
            foreach (string theme in Themes)
                foreach (bool raised in new[] { false, true })
                    data.Add(name, theme, raised);
        return data;
    }

    [Theory, MemberData(nameof(Cases))]
    public void AControl_StandsOutFromWhatItIsOn(string name, string themeName, bool raised)
    {
        var theme = Named(themeName);
        var ground = raised ? theme.Surface : theme.Background;
        var (make, at) = Controls[name];
        var control = make();
        using var session = Show(theme, ground, control);

        var box = control.Layout.AbsoluteBorderBox;
        double best = 1;
        using var bitmap = Capture(session);
        if (at == Look.LeftEdge)
        {
            int y = (int)(box.Y + box.Height / 2);
            for (int x = (int)box.X; x <= (int)box.X + 4; x++) best = Math.Max(best, Contrast(bitmap, x, y, ground));
        }
        else
        {
            int x = (int)(box.X + box.Width * 0.85f);
            for (int y = (int)box.Y; y < (int)box.Bottom; y++) best = Math.Max(best, Contrast(bitmap, x, y, ground));
        }

        Assert.True(best >= 3, $"{name}: {best:0.00} on {ground}");
    }

    /// <summary>The bar's fill is told from its track by how thick it is, with no colour seen.</summary>
    [Theory, MemberData(nameof(Themes))]
    public void AProgressBarsFill_IsThickerThanItsTrack(string themeName)
    {
        var theme = Named(themeName);
        var bar = ProgressBarElement.New(0.5).Width(160f);
        bar.Height = 8f;
        using var session = Show(theme, theme.Background, bar);
        using var bitmap = Capture(session);

        Assert.Equal(8, Thickness(0.25f));
        Assert.Equal(4, Thickness(0.75f));

        int Thickness(float along)
        {
            var box = bar.Layout.AbsoluteBorderBox;
            int x = (int)(box.X + box.Width * along), count = 0;
            for (int y = (int)box.Y - 2; y < (int)box.Bottom + 2; y++)
                if (Contrast(bitmap, x, y, theme.Background) >= 3) count++;
            return count;
        }
    }

    /// <summary>An app that gives the track a colour of its own keeps the bar it had: the track as
    /// thick as the fill.</summary>
    [Fact]
    public void ATrackTheAppColoured_KeepsItsThickness()
    {
        var bar = ProgressBarElement.New(0).Width(160f);
        bar.Height = 8f;
        using var session = Show(Theme.Light.With(new ProgressBarTheme { Track = Color.Black }), Color.White, bar);
        using var bitmap = Capture(session);
        var box = bar.Layout.AbsoluteBorderBox;
        int x = (int)(box.X + 80);

        Assert.Equal(8, Enumerable.Range((int)box.Y - 2, 12).Count(y => Contrast(bitmap, x, y, Color.White) >= 3));
    }

    // ── Scrollbars ──

    private static readonly string Lines = string.Join('\n', Enumerable.Range(0, 40));

    private static readonly Dictionary<string, Func<Element>> Scrolling = new()
    {
        ["scrollbar"] = () => Scrollbar.Vertical(0, 1000, 100).Height(100f),
        ["scroll view"] = () => ScrollView.Vertical().Width(160f).Height(100f).Children(Text.New(Lines)),
        ["list"] = () => VirtualListElement<int>.New().ItemHeight(24).Items([.. Enumerable.Range(0, 40)]).RenderWith(i => Text.New($"{i}")).Width(160f).Height(100f),
        ["text area"] = () => TextArea.New(Lines).Width(160f).Height(100f),
        ["rich text editor"] = () => RichTextEditor.New(RichDocument.FromPlainText(Lines)).Width(160f).Height(100f),
    };

    public static TheoryData<string, string> ScrollingCases()
    {
        var data = new TheoryData<string, string>();
        foreach (string name in Scrolling.Keys)
            foreach (string theme in Themes) data.Add(name, theme);
        return data;
    }

    /// <summary>A scroll view's own bars are not in the accessibility tree, so the audit does not see
    /// them. Under the pointer the track is all round the thumb.</summary>
    [Theory, MemberData(nameof(ScrollingCases))]
    public void AScrollbarsThumb_StandsOut_FromThePageAndFromItsTrack(string name, string themeName)
    {
        var theme = Named(themeName);
        foreach (var ground in new[] { theme.Background, theme.Surface })
        {
            var control = Scrolling[name]();
            using var session = Show(theme, ground, control);
            ThumbStandsOut(session, control.Layout.AbsoluteContentBox);
        }
    }

    [Theory, MemberData(nameof(Themes))]
    public void AMenusScrollbar_StandsOutToo(string themeName)
    {
        using var session = Show(Named(themeName), Named(themeName).Background, Text.New("page"));
        session.Window.Window.OpenContextMenu([.. Enumerable.Range(0, 40).Select(i => new ContextMenuItem { Label = $"{i}" })], new Point(20, 20));
        session.PumpFrames(3);
        var menu = session.Window.OverlayContents.Single().WindowBorderBox;
        ThumbStandsOut(session, new Rect(menu.X + 3, menu.Y + 6, menu.Width - 6, menu.Height - 12));
    }

    /// <param name="box">What scrolls, with the bar along its right edge and the thumb at the top.</param>
    private static void ThumbStandsOut(HeadlessSession session, Rect box)
    {
        Check("at rest");
        session.Window.MoveMouse(box.Right - 3, box.Bottom - 20);
        session.PumpFrame(TimeSpan.FromSeconds(1));
        session.PumpFrame();
        Check("under the pointer");

        void Check(string when)
        {
            using var bitmap = Capture(session);
            int top = (int)box.Y + 10, bottom = (int)box.Bottom - 8;
            var page = At((int)box.Right - 16, bottom);
            int x = Enumerable.Range((int)box.Right - 12, 12).MaxBy(x => ColorContrast.Ratio(At(x, top), page));
            Assert.NotEqual(page, At(x, bottom));   // the track is there
            Assert.True(ColorContrast.Ratio(At(x, top), page) >= 3, $"{when}: {At(x, top)} on the page {page}");
            Assert.True(ColorContrast.Ratio(At(x, top), At(x, bottom)) >= 3, $"{when}: {At(x, top)} on the track {At(x, bottom)}");

            Color At(int px, int py) => bitmap.GetPixel(px, py) is var c ? new(c.Red, c.Green, c.Blue) : default;
        }
    }

    [Fact]
    public void AScrollbarsThumb_FollowsTheTheme_UnlessTheAppGaveItAColour()
    {
        var view = ScrollView.Vertical();
        var own = ScrollView.Vertical();
        own.ScrollbarThumbColor = Color.Black;
        using var session = Show(Theme.Light, Color.White, Flex.Column().Children(view, own));
        var light = view.ScrollbarThumbColor;

        session.Application.Theme = Theme.Dark;
        session.PumpFrames(2);
        Assert.NotEqual(light, view.ScrollbarThumbColor);
        Assert.Equal(Color.Black, own.ScrollbarThumbColor);

        // A build that says nothing about the colour goes back to the theme's.
        own.PatchFrom(ScrollView.Vertical());
        session.PumpFrames(2);
        Assert.Equal(view.ScrollbarThumbColor, own.ScrollbarThumbColor);

        // An app without outlines on its controls still has a thumb.
        session.Application.Theme = new Theme { ControlBorder = Color.Transparent };
        session.PumpFrames(2);
        Assert.True(ColorContrast.Ratio(view.ScrollbarThumbColor, Color.White) >= 3, $"{view.ScrollbarThumbColor}");
    }

    // ── The keyboard's day in a calendar ──

    /// <summary>The chosen day has a fill much like the ring's blue, so the ring there is the text's
    /// colour.</summary>
    [Theory, MemberData(nameof(Themes))]
    public void ACalendarsRing_Shows_OnTheChosenDayAndOnAnother(string themeName)
    {
        var theme = Named(themeName);
        var calendar = MonthCalendar.New(new DateOnly(2026, 12, 22));
        using var session = Show(theme, theme.Background, calendar);
        using var rest = Capture(session);
        calendar.Focus();
        session.PumpFrames(2);
        var ring = Changed();
        Assert.True(ring.Count >= 60, $"the chosen day: {ring.Count} pixels");
        // The fill is on both sides of it: at the fill's rim it would only make the day look smaller.
        int left = ring.Min(p => p.X), middle = (ring.Min(p => p.Y) + ring.Max(p => p.Y)) / 2;
        using (var now = Capture(session))
        {
            Assert.Equal(now.GetPixel(left + 4, middle), now.GetPixel(left - 1, middle));
            Assert.NotEqual(now.GetPixel(left - 6, middle), now.GetPixel(left - 1, middle));
        }

        session.Window.PressKey(KeyCode.Left);
        session.PumpFrames(2);
        Assert.True(Changed().Count >= 60, $"the day before: {Changed().Count} pixels");

        List<(int X, int Y)> Changed()
        {
            using var now = Capture(session);
            return [.. Enumerable.Range(0, now.Width * now.Height).Select(i => (X: i % now.Width, Y: i / now.Width))
                .Where(p => now.GetPixel(p.X, p.Y) is var c && Contrast(rest, p.X, p.Y, new Color(c.Red, c.Green, c.Blue)) >= 3)];
        }
    }

    // ── The rich text toolbar ──

    /// <summary>An emoji is drawn in its font's own colours: the link button's had 2.28 to 1 in Light.
    /// Which font that is differs by system, so this looks at the characters.</summary>
    [Fact]
    public void ARichTextToolbarsLabels_AreInTheThemesColour()
    {
        foreach (var command in Enum.GetValues<RichTextCommand>())
            Assert.DoesNotContain(RichTextToolbar.LabelOf(command).EnumerateRunes(), rune => rune.Value >= 0x1F000);
    }

    // ── Text on a fill of the control's own ──

    [Theory, MemberData(nameof(Themes))]
    public void AButtonsLabel_Reads_UnderThePointerAndPressed(string themeName)
    {
        var theme = Named(themeName);
        foreach (var variant in new[] { ButtonVariant.Primary, ButtonVariant.Secondary, ButtonVariant.Ghost, ButtonVariant.Danger })
            foreach (var ground in new[] { theme.Background, theme.Surface })
            {
                var button = Button.New("Save", variant);
                using var session = Show(theme, ground, button);
                var box = button.Layout.AbsoluteBorderBox;
                Reads("at rest");
                session.Window.MoveMouse(box.X + 5, box.Y + 5);
                session.PumpFrames(2);
                Reads("under the pointer");
                session.Window.MouseDown(box.X + 5, box.Y + 5);
                session.PumpFrames(2);
                Reads("pressed");
                session.Window.MouseUp(box.X + 5, box.Y + 5);

                void Reads(string when)
                {
                    var on = ColorContrast.Over(button.BackgroundColor, ground);
                    double ratio = ColorContrast.Ratio(button.ResolvedText, on);
                    Assert.True(ratio >= 4.5, $"{variant} {when}: {ratio:0.00}, {button.ResolvedText} on {on}");
                }
            }
    }

    [Theory, MemberData(nameof(Themes))]
    public void SelectedText_Reads(string themeName)
    {
        var theme = Named(themeName);
        var label = Text.New("abc").Selectable();
        var field = TextInput.New("abc");
        var area = TextArea.New("abc");
        using var session = Show(theme, theme.Background, Flex.Column(gap: 4).Children(label, field, area));

        foreach (var fill in new[] { label.SelectionColor, field.SelectionColor, area.SelectionColor })
            foreach (var ground in new[] { theme.Background, theme.Surface })
            {
                var on = ColorContrast.Over(fill, ground);
                Assert.True(ColorContrast.Ratio(theme.TextColor, on) >= 4.5, $"{theme.TextColor} on {on}");
                int differs = Math.Max(Math.Abs(on.R - ground.R), Math.Max(Math.Abs(on.G - ground.G), Math.Abs(on.B - ground.B)));
                Assert.True(differs >= 16, $"the selection {on} is not seen on {ground}");
            }
    }

    /// <summary>The detail under a command's title is the quietest text there is, and the chosen row
    /// lays a fill under it.</summary>
    [Theory, MemberData(nameof(Themes))]
    public void ACommandPalettesChosenRow_ReadsItsDetail_AndShowsItsRing(string themeName)
    {
        var theme = Named(themeName);
        using var session = Show(theme, theme.Background, Text.New("page"));
        var palette = new CommandPalette(() => [new PaletteCommand("Open file", () => { }) { Detail = "From disk" }, new PaletteCommand("Close", () => { })]);
        palette.Open(session.Window.Window);
        session.PumpFrame();
        session.PumpFrame(TimeSpan.FromSeconds(1));   // the card has faded in
        session.PumpFrame();

        var row = session.Window.FindByAutomationId("palette-row-0")!.Element.WindowBorderBox;
        using var bitmap = Capture(session);
        var c = bitmap.GetPixel((int)(row.X + row.Width * 0.75f), (int)(row.Y + row.Height / 2));
        var fill = new Color(c.Red, c.Green, c.Blue);
        Assert.NotEqual(theme.Surface, fill);
        Assert.True(ColorContrast.Ratio(theme.Secondary, fill) >= 4.5, $"{theme.Secondary} on {fill}: {ColorContrast.Ratio(theme.Secondary, fill):0.00}");
        Assert.True(ColorContrast.Ratio(theme.FocusRing, fill) >= 3, $"{theme.FocusRing} on {fill}");
    }

    // ── A toast's severity ──

    private static ToastElement Toast(ToastSeverity severity) => ToastElement.New("Saved the report", severity);

    public static TheoryData<string, bool> ToastCases()
    {
        var data = new TheoryData<string, bool> { { "Light", true }, { "Dark", true } };
        foreach (string theme in Themes) data.Add(theme, false);
        return data;
    }

    /// <summary>On the theme's own pill, and on one of the app's own colour, as Aperture and Meridian
    /// have it.</summary>
    [Theory, MemberData(nameof(ToastCases))]
    public void AToastsBarMarkAndVerb_StandOutFromThePill(string themeName, bool own)
    {
        var theme = Named(themeName);
        var pill = own ? (themeName == "Dark" ? new Color(70, 80, 100) : new Color(214, 220, 230)) : theme.Surface;
        if (own) theme = theme.With(new ToastTheme { Background = pill });
        foreach (var severity in new[] { ToastSeverity.Success, ToastSeverity.Warning, ToastSeverity.Error })
        {
            var toast = Toast(severity);
            toast.ActionLabel = "Undo";
            using var session = Show(theme, theme.Background, toast);
            using var bitmap = Capture(session);

            foreach (var part in toast.Children.Take(2))
            {
                var box = part.Layout.AbsoluteBorderBox;
                double best = Contrast(bitmap, (int)(box.X + box.Width / 2), (int)(box.Y + box.Height * 0.15f), pill);
                Assert.True(best >= 3, $"{severity} {part.GetType().Name}: {best:0.00}");
            }
            var verb = toast.Children.OfType<ButtonElement>().First();
            Assert.True(ColorContrast.Ratio(verb.ResolvedText, pill) >= 4.5, $"the verb: {verb.ResolvedText} on {pill}");
        }
    }

    /// <summary>The three marks as black shapes: a colour-blind reader tells them apart.</summary>
    [Fact]
    public void AToastsSeverity_IsToldByTheMarksShape()
    {
        var shapes = new[] { ToastSeverity.Success, ToastSeverity.Warning, ToastSeverity.Error }.Select(severity =>
        {
            var toast = Toast(severity);
            using var session = Show(Theme.Light.With(new ToastTheme
            {
                Background = Color.White, Success = Color.Black, Warning = Color.Black, Error = Color.Black, MarkSize = 24f,
            }), Color.White, toast);
            using var bitmap = Capture(session);
            var box = toast.Children[1].Layout.AbsoluteBorderBox;
            return Enumerable.Range(0, 24 * 24).Select(i => bitmap.GetPixel((int)box.X + i % 24, (int)box.Y + i / 24).Red < 128).ToArray();
        }).ToArray();

        foreach (var (a, b) in new[] { (0, 1), (0, 2), (1, 2) })
        {
            int differ = shapes[a].Zip(shapes[b]).Count(p => p.First != p.Second);
            Assert.True(differ >= 40, $"marks {a} and {b} differ in {differ} of 576 pixels");
        }
    }

    [Fact]
    public void AToastWithNoSeverity_OrNoMarkSize_HasNoMark()
    {
        using (var plain = Show(Theme.Light, Color.White, Toast(ToastSeverity.None)))
            Assert.Null(plain.Window.FindByRole(AccessibilityRole.Image, "None"));

        var warning = Toast(ToastSeverity.Warning);
        using var session = Show(Theme.Light, Color.White, warning);
        Assert.NotNull(session.Window.FindByRole(AccessibilityRole.Image, "Warning"));

        session.Application.Theme = Theme.Light.With(new ToastTheme { MarkSize = 0 });
        session.PumpFrames(2);
        Assert.Null(session.Window.FindByRole(AccessibilityRole.Image, "Warning"));
        Assert.Equal(2, warning.Children.Count);   // the bar and the message
    }

    // ── Where the keyboard is in a menu ──

    private static List<ContextMenuItem> Items() =>
        [new() { Label = "Cut" }, new() { Label = "Copy" }, new() { Label = "Paste" }];

    [Theory, MemberData(nameof(Themes))]
    public void AMenusRow_HasARing_WhereTheKeyboardIs_AndNoneUnderThePointer(string themeName)
    {
        var theme = Named(themeName);
        var target = Button.New("Edit");
        target.ContextMenu(Items());
        using var session = Show(theme, theme.Background, target);

        target.Focus();
        session.Window.PressKey(KeyCode.Menu);
        session.PumpFrames(2);
        session.Window.PressKey(KeyCode.Down);
        session.PumpFrames(2);
        Assert.True(RingSeen(session, theme), "no ring at the keyboard's row");

        // The pointer comes to another row: the pointer itself shows which.
        var menu = session.Window.OverlayContents.Single();
        var box = menu.WindowBorderBox;
        session.Window.MoveMouse(box.X + 20, box.Bottom - 12);
        session.PumpFrames(2);
        Assert.False(RingSeen(session, theme), "a ring at the pointer's row");

        session.Window.PressKey(KeyCode.Up);
        session.PumpFrames(2);
        Assert.True(RingSeen(session, theme), "no ring when the keyboard took over again");
    }

    [Theory, MemberData(nameof(Themes))]
    public void ADropdownsList_ShowsTheRowTheKeyboardIsOn(string themeName)
    {
        var theme = Named(themeName);
        var dropdown = DropdownElement.New(["One", "Two", "Three"], 1);
        using var session = Show(theme, theme.Background, dropdown);

        dropdown.Focus();
        session.Window.PressKey(KeyCode.Enter);
        session.PumpFrames(2);
        Assert.Single(session.Window.OverlayContents);
        Assert.True(RingSeen(session, theme));
    }

    [Theory, MemberData(nameof(Themes))]
    public void AMenuBarsTitle_HasARing_WhereTheKeyboardIs(string themeName)
    {
        var theme = Named(themeName);
        var bar = new MenuBar([new("&File", Items()), new("&Edit", Items())]);
        var root = Flex.Column(gap: 0).Children(bar.Mount());
        root.On<KeyDownEvent>(e => { if (bar.HandleKey(e)) e.StopPropagation = true; });
        using var session = HeadlessSession.Create(320, 240);
        session.Application.Theme = theme;
        session.Window.SetRoot(root);
        session.PumpFrames(2);

        Assert.False(Ringed("File"));
        session.Window.PressKey(KeyCode.F10);
        session.PumpFrames(2);
        Assert.True(Ringed("File"));
        Assert.False(Ringed("Edit"));

        session.Window.PressKey(KeyCode.Right);
        session.PumpFrames(2);
        Assert.False(Ringed("File"));
        Assert.True(Ringed("Edit"));

        // Its menu is open and shows where the keyboard is: the title has its own fill.
        session.Window.PressKey(KeyCode.Down);
        session.PumpFrames(2);
        Assert.False(Ringed("Edit"));

        bool Ringed(string title)
        {
            var box = session.Window.FindByRole(AccessibilityRole.MenuItem, title)!.Element.WindowBorderBox;
            using var bitmap = Capture(session);
            return Row(bitmap, theme, box, (int)box.Y) >= 12;
        }
    }

    /// <summary>Whether a line of the ring's colour, 40 pixels at least, runs across the open menu.</summary>
    private static bool RingSeen(HeadlessSession session, Theme theme)
    {
        using var bitmap = Capture(session);
        var box = session.Window.OverlayContents.Single().WindowBorderBox;
        for (int y = (int)box.Y; y < (int)box.Bottom; y++)
            if (Row(bitmap, theme, box, y) >= 40) return true;
        return false;
    }

    /// <summary>The longest run of the ring's colour across <paramref name="box"/> at <paramref name="y"/>.</summary>
    private static int Row(SKBitmap bitmap, Theme theme, Rect box, int y)
    {
        int run = 0, longest = 0;
        for (int x = (int)box.X; x < (int)box.Right; x++)
        {
            var c = bitmap.GetPixel(x, y);
            run = new Color(c.Red, c.Green, c.Blue) == theme.FocusRing ? run + 1 : 0;
            longest = Math.Max(longest, run);
        }
        return longest;
    }

    private static HeadlessSession Show(Theme theme, Color ground, Element control)
    {
        var session = HeadlessSession.Create(320, 240);
        session.Application.Theme = theme;
        // Text beside it, so nothing takes the whole width; the control is the only thing measured.
        session.Window.SetRoot(Box.New().Background(ground).Padding(24f).Width(320f).Height(240f)
            .AlignItems(AlignItems.FlexStart).Children(control, Text.New("beside")));
        session.PumpFrames(3);
        return session;
    }

    private static SKBitmap Capture(HeadlessSession session)
    {
        using var image = session.Window.CapturePixels();
        return SKBitmap.FromImage(image);
    }

    private static double Contrast(SKBitmap bitmap, int x, int y, Color ground)
    {
        var c = bitmap.GetPixel(x, y);
        return ColorContrast.Ratio(new Color(c.Red, c.Green, c.Blue), ground);
    }
}
