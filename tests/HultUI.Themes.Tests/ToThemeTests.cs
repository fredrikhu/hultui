using HultUI.Core.Primitives;
using HultUI.Core.Styling;
using HultUI.Themes;
using Xunit;

namespace HultUI.Themes.Tests;

/// <summary>
/// <see cref="NamedTheme.ToTheme"/>: a scheme stays itself, and a seed moves only where it has to.
/// That the result reads is checked in Core's ThemeContrastTests, with the built-in themes, and as
/// drawn in the headless ControlContrastTests.
/// </summary>
public class ToThemeTests
{
    public static TheoryData<string> ThemeIds => ThemeCatalogTests.ThemeIds;

    [Theory, MemberData(nameof(ThemeIds))]
    public void TheSchemesOwnColours_AreWhatIsDrawn(string id)
    {
        var n = ThemeCatalog.ById(id);
        var t = n.ToTheme();
        Assert.Equal([n.Bg, n.Surface, n.Text, n.Red], new[] { t.Background, t.Surface, t.TextColor, t.Danger });
        Assert.Equal(n.Accent, t.Primary);
    }

    /// <summary>The fill of a row under the pointer: told from the page and from a menu, in light
    /// schemes too, where the neutral ramp's hover steps are not.</summary>
    [Theory, MemberData(nameof(ThemeIds))]
    public void AHoveredRow_IsSeen_OnThePageAndOnASurface(string id)
    {
        var t = ThemeCatalog.ById(id).ToTheme();
        Assert.True(ColorContrast.Ratio(t.SurfaceVariant, t.Surface) >= 1.05, $"{ColorContrast.Ratio(t.SurfaceVariant, t.Surface):0.00} on the surface");
        Assert.True(ColorContrast.Ratio(t.SurfaceVariant, t.Background) >= 1.15, $"{ColorContrast.Ratio(t.SurfaceVariant, t.Background):0.00} on the page");
    }

    /// <summary>A scheme of an app's own, too faint in every seed.</summary>
    [Fact]
    public void ASeedWithTooLittleContrast_IsMoved_AndKeepsItsHue()
    {
        var pale = ThemeCatalog.SolarizedLight with
        {
            Id = "pale", Text = new(150, 160, 160), Neutral = new(190, 195, 195), Accent = new(140, 200, 240), Green = new(170, 220, 160), Amber = new(250, 220, 130),
        };
        var t = pale.ToTheme();

        foreach (var ground in new[] { t.Background, t.Surface, t.SurfaceVariant })
        {
            AtLeast(ColorContrast.Text, t.TextColor, ground);
            AtLeast(ColorContrast.Text, t.Secondary, ground);
            AtLeast(ColorContrast.Graphic, t.FocusRing, ground);
        }
        AtLeast(ColorContrast.Graphic, t.Primary, t.Surface);
        AtLeast(ColorContrast.Graphic, t.Toast.Success!.Value, t.Surface);
        AtLeast(ColorContrast.Graphic, t.Toast.Warning!.Value, t.Surface);
        Assert.True(t.Primary.B > t.Primary.G && t.Primary.G > t.Primary.R, $"{t.Primary} is no longer blue");
    }

    /// <summary>An app lays its own control themes over a scheme as over a built-in theme.</summary>
    [Fact]
    public void AnAppsOwnControlTheme_GoesOverTheScheme()
    {
        var t = ThemeCatalog.Nord.ToTheme().With(new ButtonTheme { CornerRadius = new(12f) });
        Assert.Equal(new CornerRadius(12f), t.Button.CornerRadius);
        Assert.Equal(ThemeCatalog.Nord.Accent, t.Primary);
        Assert.Equal(ThemeCatalog.Nord.Green, t.Toast.Success);
    }

    private static void AtLeast(double needs, Color drawn, Color on)
    {
        double ratio = ColorContrast.Ratio(drawn, on);
        Assert.True(ratio >= needs, $"{drawn} on {on} is {ratio:0.00}, needs {needs}");
    }
}
