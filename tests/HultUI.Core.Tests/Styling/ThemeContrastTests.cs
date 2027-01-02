using System.Reflection;
using HultUI.Core.Platform;
using HultUI.Core.Primitives;
using HultUI.Core.Styling;
using HultUI.Testing;
using HultUI.Themes;
using Xunit;

namespace HultUI.Core.Tests.Styling;

/// <summary>
/// The colours of the built-in themes and of every scheme in <see cref="ThemeCatalog"/> against what they are drawn on, to WCAG 2.2 AA: 4.5 for text
/// (1.4.3), 3 for what tells a control from the page (1.4.11). A colour that is in neither
/// <see cref="Pairs"/> nor <see cref="Exempt"/> fails <see cref="EveryColour_IsInTheTable"/>, so a
/// new one cannot be added without saying what it has to be readable on.
/// </summary>
public class ThemeContrastTests
{
    private const double Text = 4.5, Graphic = 3;

    private sealed record Pair(string Colour, double Needs, Color Drawn, params Color[] On);

    private static List<Pair> Pairs(Theme t)
    {
        Color[] grounds = [t.Background, t.Surface, t.SurfaceVariant];
        Color[] still = [t.Background, t.Surface];
        Color Tint(Color c, float alpha, Color on) => ColorContrast.Over(t.WashFor(c) with { A = (byte)(alpha * 255) }, on);
        // A button with no fill under the pointer and pressed.
        Color[] Lit(Color c) => [.. still.SelectMany(g => new[] { g, Tint(c, t.Button.HoverTint, g), Tint(c, t.Button.PressedTint, g) })];
        Color[] selected = [.. still.Select(g => ColorContrast.Over(t.Selection, g))];
        var chosen = ColorContrast.Over(t.ChosenRow, t.Surface);   // in the command palette
        var m = t.ContextMenu;
        var c = t.Calendar;
        var d = t.Dropdown;
        var s = t.Segmented;
        return
        [
            new("TextColor", Text, t.TextColor, [.. grounds, .. Lit(t.TextColor), .. selected, chosen]),
            new("Secondary", Text, t.Secondary, [.. grounds, chosen]),
            new("PrimaryText", Text, t.PrimaryText, t.Primary),
            new("SecondaryText", Text, t.SecondaryText, t.Secondary),
            new("DangerText", Text, t.DangerText, t.Danger),
            new("LinkColor", Text, t.LinkColor, [.. grounds, .. Lit(t.LinkColor)]),
            new("ErrorColor", Text, t.ErrorColor, grounds),
            new("ControlBorder", Graphic, t.ControlBorder, grounds),
            new("FocusRing", Graphic, t.FocusRing, [.. grounds, chosen]),
            // A checked box, a slider's fill, a focused field's border, a chosen tab's line.
            new("Primary", Graphic, t.Primary, still),
            new("FocusVisual.OuterColor", Graphic, t.Get<FocusVisualTheme>().OuterColor, grounds),
            // The inner ring is what shows where the outer one meets a colour like its own.
            new("FocusVisual.InnerColor", Graphic, t.Get<FocusVisualTheme>().InnerColor, t.Get<FocusVisualTheme>().OuterColor),

            new("ContextMenu.TextColor", Text, m.TextColor, m.Background, m.HoverBackground),
            new("ContextMenu.DangerTextColor", Text, m.DangerTextColor, m.Background, m.HoverBackground),
            new("ContextMenu.ShortcutTextColor", Text, m.ShortcutTextColor, m.Background, m.HoverBackground),
            new("ContextMenu.FocusRingColor", Graphic, m.Ring(t), m.Background, m.HoverBackground),

            new("Dropdown.TextColor", Text, d.TextColor, d.Background),
            new("Dropdown.PlaceholderTextColor", Text, d.PlaceholderTextColor, d.Background),
            new("Dropdown.ChevronColor", Graphic, d.ChevronColor, d.Background),
            new("Dropdown.BorderColor", Graphic, d.BorderColor, [.. grounds, d.Background]),

            new("Calendar.TextColor", Text, c.TextColor, c.Background, c.HoverBackground),
            new("Calendar.MutedTextColor", Text, c.MutedTextColor, c.Background, c.HoverBackground),
            new("Calendar.SelectedTextColor", Text, c.SelectedTextColor, c.SelectedBackground),
            new("Calendar.SelectedBackground", Graphic, c.SelectedBackground, c.Background),
            new("Calendar.TodayColor", Graphic, c.TodayColor, c.Background),
            new("Calendar.FocusRingColor", Graphic, c.FocusRingColor, c.Background, c.HoverBackground),

            new("TimeField.ActiveSegmentTextColor", Text, t.TimeField.ActiveSegmentTextColor, t.TimeField.ActiveSegmentBackground),
            new("TimeField.ActiveSegmentBackground", Graphic, t.TimeField.ActiveSegmentBackground, d.Background),
            new("TimeField.SeparatorColor", Text, t.TimeField.SeparatorColor, d.Background),

            new("Segmented.TextColor", Text, s.TextColor, s.Background, ColorContrast.Over(s.HoverBackground, s.Background)),
            new("Segmented.SelectedTextColor", Text, s.SelectedTextColor, s.SelectedBackground),
            new("Segmented.SelectedBorderColor", Graphic, s.SelectedBorderColor, s.Background, s.SelectedBackground),

            new("Tooltip.TextColor", Text, t.Tooltip.TextColor, t.Tooltip.Background),

            // Null in the built-in themes, whose toasts work them out from the pill.
            .. t.Toast.Success is { } success ? [new Pair("Toast.Success", Graphic, success, t.Surface)] : Array.Empty<Pair>(),
            .. t.Toast.Warning is { } warning ? [new Pair("Toast.Warning", Graphic, warning, t.Surface)] : Array.Empty<Pair>(),
        ];
    }

    /// <summary>Colours nothing has to be told from, and why.</summary>
    private static readonly Dictionary<string, string> Exempt = new()
    {
        ["Background"] = "a ground",
        ["Surface"] = "a ground",
        ["SurfaceVariant"] = "a ground, and the fill of what is under the pointer, which the pointer shows",
        ["Border"] = "decorates: dividers and the edges of cards",
        ["Danger"] = "the fill of a button its label names",
        ["ContextMenu.Background"] = "a ground",
        ["ContextMenu.HoverBackground"] = "the pointer shows it, and the keyboard has the ring",
        ["ContextMenu.BorderColor"] = "decorates",
        ["ContextMenu.SeparatorColor"] = "decorates",
        ["ContextMenu.DisabledTextColor"] = "1.4.3 leaves out what is disabled",
        ["Dropdown.Background"] = "a ground",
        ["Calendar.Background"] = "a ground",
        ["Calendar.HoverBackground"] = "the pointer shows it",
        ["Calendar.BorderColor"] = "decorates",
        ["Calendar.DisabledTextColor"] = "1.4.3 leaves out what is disabled",
        ["Segmented.Background"] = "a ground",
        ["Segmented.BorderColor"] = "decorates: the labels say where the switch is",
        ["Segmented.HoverBackground"] = "the pointer shows it",
        ["Segmented.SelectedBackground"] = "a ground, and the outline says which one is chosen",
        ["Tooltip.Background"] = "a ground",
    };

    public static TheoryData<string> BuiltIn => ["Light", "Dark", .. ContrastThemes.Names, .. ThemeCatalog.All.Select(t => t.Id)];

    private static Theme Named(string name) => name switch
    {
        "Light" => Theme.Light,
        "Dark" => Theme.Dark,
        _ => ContrastThemes.Named(name) ?? ThemeCatalog.ById(name).ToTheme(),
    };

    [Theory, MemberData(nameof(BuiltIn))]
    public void EveryPair_Passes(string name)
    {
        var failures = new List<string>();
        foreach (var p in Pairs(Named(name)))
            foreach (var on in p.On)
                if (ColorContrast.Ratio(p.Drawn, on) is var ratio && ratio < p.Needs)
                    failures.Add($"{p.Colour} {Hex(p.Drawn)} on {Hex(on)} is {ratio:0.00}, needs {p.Needs}");
        Assert.True(failures.Count == 0, string.Join('\n', failures));
    }

    /// <summary>What a user gets who asked for more contrast: 7 to 1 for text, WCAG's AAA (1.4.6), and
    /// outlines and dividers that can be seen, not only the ones that say what a control is.</summary>
    [Theory, InlineData("High contrast light"), InlineData("High contrast dark")]
    public void AHighContrastTheme_HasSevenToOne(string name)
    {
        var theme = Named(name);
        var failures = new List<string>();
        foreach (var p in Pairs(theme).Append(new("Border", Graphic, theme.Border, theme.Background, theme.Surface, theme.SurfaceVariant)))
            foreach (var on in p.On)
                if (ColorContrast.Ratio(p.Drawn, on) is var ratio && ratio < (p.Needs == Text ? 7 : p.Needs))
                    failures.Add($"{p.Colour} {Hex(p.Drawn)} on {Hex(on)} is {ratio:0.00}");
        Assert.True(failures.Count == 0, string.Join('\n', failures));
    }

    [Fact]
    public void For_GivesTheThemeTheDesktopAsksFor()
    {
        var aquatic = ContrastThemes.Windows["Windows Aquatic"];

        Assert.Same(Theme.Light, Theme.For(ColorScheme.Light));
        Assert.Same(Theme.Light, Theme.For(ColorScheme.NoPreference));
        Assert.Same(Theme.Dark, Theme.For(ColorScheme.Dark));
        Assert.Same(Theme.HighContrastLight, Theme.For(ColorScheme.NoPreference, new(true)));
        Assert.Same(Theme.HighContrastDark, Theme.For(ColorScheme.Dark, new(true)));
        // The user's own colours, light or dark, whatever the scheme says beside them.
        var own = Theme.For(ColorScheme.Light, new(true, aquatic));
        Assert.Equal((aquatic.Background, aquatic.Text, aquatic.Hyperlink), (own.Background, own.TextColor, own.LinkColor));
        Assert.Equal((aquatic.SelectedBackground, aquatic.SelectedText), (own.Primary, own.PrimaryText));
        Assert.Equal((aquatic.ButtonBackground, aquatic.ButtonText), (own.Button.Secondary.Background, own.Button.Secondary.Text));
        // Not high: the colours that come with it, if any, are not asked for.
        Assert.Same(Theme.Dark, Theme.For(ColorScheme.Dark, new(false, aquatic)));
    }

    [Theory, MemberData(nameof(BuiltIn))]
    public void EveryColour_IsInTheTable(string name)
    {
        var theme = Named(name);
        var known = Pairs(theme).Select(p => p.Colour).Concat(Exempt.Keys).ToHashSet();
        var colours = Colours(theme).ToHashSet();

        Assert.Empty(colours.Except(known).Order());
        Assert.Empty(known.Except(colours).Order());   // and none that is gone
    }

    /// <summary>Every colour the theme and its control themes hold, by name. One a control theme leaves
    /// null is another colour of the theme's by the time it is drawn, which is in the table itself.</summary>
    private static IEnumerable<string> Colours(Theme theme)
    {
        foreach (var p in typeof(Theme).GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (p.PropertyType == typeof(Color)) { yield return p.Name; continue; }
            if (!p.PropertyType.GetInterfaces().Any(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IThemeExtension<>))) continue;
            foreach (var name in Of(p.GetValue(theme)!, p.Name)) yield return name;
        }
        foreach (var name in Of(theme.Get<FocusVisualTheme>(), "FocusVisual")) yield return name;

        static IEnumerable<string> Of(object part, string name) => part.GetType()
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.PropertyType == typeof(Color) || p.PropertyType == typeof(Color?))
            .Where(p => p.GetValue(part) is not null)
            .Select(p => $"{name}.{p.Name}");
    }

    public static TheoryData<string> Palettes => ["cream", "night", "amber on black", "mid grey", "see-through dark"];

    private static Theme Palette(string name) => name switch
    {
        "cream" => new Theme
        {
            Background = new(253, 246, 227), Surface = new(238, 232, 213), SurfaceVariant = new(226, 219, 197), TextColor = new(60, 50, 40),
            Primary = new(217, 150, 20), Secondary = new(120, 110, 90), Border = new(220, 212, 190), Danger = new(230, 90, 70),
        },
        "night" => new Theme
        {
            Background = new(10, 12, 16), Surface = new(20, 24, 32), SurfaceVariant = new(40, 46, 60), TextColor = new(210, 215, 225),
            Primary = new(40, 60, 160), Secondary = new(210, 215, 225, 150), Border = new(35, 40, 52), Danger = new(140, 20, 30),
        },
        "amber on black" => new Theme
        {
            Background = Color.Black, Surface = new(16, 16, 16), SurfaceVariant = new(32, 32, 32), TextColor = Color.White,
            Primary = new(250, 189, 47), Secondary = new(150, 150, 150), Border = new(40, 40, 40), Danger = new(251, 73, 52),
        },
        "mid grey" => new Theme
        {
            Background = new(176, 176, 176), Surface = new(190, 190, 190), SurfaceVariant = new(164, 164, 164), TextColor = Color.Black,
            Primary = new(40, 90, 200), Secondary = new(60, 60, 60), Border = new(150, 150, 150), Danger = new(200, 40, 40),
        },
        _ => new Theme
        {
            Background = Color.Transparent, Surface = new(30, 41, 59, 200), SurfaceVariant = new(51, 65, 85, 200), TextColor = Color.White,
            Primary = new(99, 102, 241), Secondary = new(163, 177, 196), Border = new(51, 65, 85), Danger = new(239, 68, 68),
        },
    };

    /// <summary>An app that sets a palette and nothing else: what the theme works out passes on it.</summary>
    [Theory, MemberData(nameof(Palettes))]
    public void WhatIsDerived_PassesOnAnAppsOwnPalette(string name)
    {
        var t = Palette(name);
        var under = name == "see-through dark" ? Color.Black : Color.White;
        Color[] grounds = [.. new[] { t.Background, t.Surface, t.SurfaceVariant }.Select(g => ColorContrast.Over(g, under))];

        foreach (var ground in grounds)
        {
            AtLeast(Graphic, t.ControlBorder, ground);
            AtLeast(Graphic, t.FocusRing, ground);
            AtLeast(Text, t.LinkColor, ground);
            AtLeast(Text, t.ErrorColor, ground);
        }
        foreach (var ground in grounds[..2])
        {
            // Selected text, and a ghost button's label while it is pressed.
            AtLeast(Text, t.TextColor, ColorContrast.Over(t.Selection, ground));
            AtLeast(Text, t.LinkColor, ColorContrast.Over(t.WashFor(t.LinkColor) with { A = (byte)(t.Button.PressedTint * 255) }, ground));
        }
        AtLeast(Text, t.PrimaryText, t.Primary);
        AtLeast(Text, t.DangerText, t.Danger);
        var menu = t.ContextMenu;
        AtLeast(Text, menu.TextColor, ColorContrast.Over(menu.Background, under));
        AtLeast(Text, t.Tooltip.TextColor, ColorContrast.Over(t.Tooltip.Background, under));
    }

    /// <summary>A menu theme written before there was a ring gets the theme's, moved only where it
    /// would not show on the menu's own fill.</summary>
    [Fact]
    public void AMenuThemeThatSaysNothingOfTheRing_GetsTheThemes_AsOneThatShows()
    {
        var amber = new Color(250, 189, 47);
        var theme = Theme.Dark.With(new ButtonTheme());
        foreach (var fill in new[] { Color.White, new Color(30, 41, 59), new Color(59, 130, 246), Color.Black })
        {
            // The row's fill is see-through, as an app's often is: white at 7 % on the menu's.
            var menu = new ContextMenuTheme { Background = fill, HoverBackground = Color.White with { A = 18 } };
            AtLeast(Graphic, menu.Ring(theme), fill);
            AtLeast(Graphic, menu.Ring(theme), ColorContrast.Over(menu.HoverBackground, fill));
        }

        var night = new ContextMenuTheme { Background = Color.Black, HoverBackground = Color.White with { A = 18 } };
        Assert.Equal(amber, night.Ring(new Theme { FocusRing = amber }));
    }

    [Fact]
    public void AColourTheAppSets_IsLeftAlone()
    {
        var pale = new Color(250, 250, 250);
        var t = new Theme { ControlBorder = pale, LinkColor = pale, ErrorColor = pale, FocusRing = pale, PrimaryText = Color.Black, DangerText = Color.Black };

        foreach (var theme in new[] { t, t.With(new ButtonTheme()) })   // a copy keeps them too
        {
            Assert.Equal([pale, pale, pale, pale], new[] { theme.ControlBorder, theme.LinkColor, theme.ErrorColor, theme.FocusRing });
            Assert.Equal([Color.Black, Color.Black], new[] { theme.PrimaryText, theme.DangerText });
        }
    }

    [Fact]
    public void Readable_LeavesAColourThatPasses_AndMovesOneThatDoesNot()
    {
        var navy = new Color(20, 30, 120);
        Assert.Equal(navy, ColorContrast.Readable(navy, Text, Color.White));

        var amber = ColorContrast.Readable(new Color(245, 158, 11), Text, Color.White);
        AtLeast(Text, amber, Color.White);
        Assert.True(amber.R > amber.G && amber.G > amber.B, $"{amber} is no longer amber");
    }

    [Fact]
    public void AFillUnderText_MovesAwayFromIt_OnlyAsFarAsTheTextNeeds_AndIsStillSeen()
    {
        Color night = new(20, 24, 30), grey = new(150, 150, 150), gold = new(250, 189, 47, 80);
        Assert.Equal(gold, ColorContrast.Under(Color.White, gold, alone: true, night));   // reads: as it was

        foreach (bool alone in new[] { false, true })
        {
            var under = ColorContrast.Under(grey, gold, alone, night);
            AtLeast(Text, grey, ColorContrast.Over(under, night));
            Assert.True(under.R > under.G && under.G > under.B && under.R < gold.R, $"{under} is no darker gold");
            Assert.Equal(alone ? (byte)255 : gold.A, under.A);   // a selection turns solid, a wash stays one
        }
    }

    /// <summary>Text that hardly reads on the page leaves a fill no room. A selection has to be seen, so
    /// it stays as it was.</summary>
    [Fact]
    public void AFillUnderText_WithNoRoomToMove_IsLeftAsItIs()
    {
        Color grey = new(118, 118, 118), blue = new(0, 90, 255, 80);
        AtLeast(Text, grey, Color.White);
        Assert.Equal(blue, ColorContrast.Under(grey, blue, alone: true, Color.White));
    }

    [Fact]
    public void Ratio_IsWcags()
    {
        Assert.Equal(21, ColorContrast.Ratio(Color.Black, Color.White), 3);
        Assert.Equal(1, ColorContrast.Ratio(Color.White, Color.White), 3);
        Assert.Equal(4.48, ColorContrast.Ratio(new Color(119, 119, 119), Color.White), 2);
        // Half-transparent black is the grey it makes.
        Assert.Equal(ColorContrast.Ratio(new Color(127, 127, 127), Color.White), ColorContrast.Ratio(new Color(0, 0, 0, 128), Color.White), 1);
    }

    private static void AtLeast(double needs, Color drawn, Color on)
    {
        double ratio = ColorContrast.Ratio(drawn, on);
        Assert.True(ratio >= needs, $"{Hex(drawn)} on {Hex(on)} is {ratio:0.00}, needs {needs}");
    }

    private static string Hex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}{(c.A == 255 ? "" : c.A.ToString("X2"))}";
}
