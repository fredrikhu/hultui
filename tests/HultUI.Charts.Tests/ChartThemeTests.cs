using HultUI.Core.Primitives;
using HultUI.Core.Styling;
using HultUI.Themes;
using Xunit;

namespace HultUI.Charts.Tests;

/// <summary>
/// The series palette and the change colours (CHARTS.md §7): 3:1 against the background and the
/// surface in the built-in light and dark themes and in all 11 schemes, eight distinct colours, and
/// a chart's style laid over its theme.
/// </summary>
public sealed class ChartThemeTests
{
    public static TheoryData<string> Schemes()
    {
        var data = new TheoryData<string>();
        foreach (var t in ThemeCatalog.All) data.Add(t.Id);
        data.Add("light");
        data.Add("dark");
        return data;
    }

    private static Theme CoreTheme(string id) => id switch
    {
        "light" => Theme.Light,
        "dark" => Theme.Dark,
        _ => FromScheme(ThemeCatalog.ById(id)),
    };

    private static Theme FromScheme(NamedTheme t) => new()
    {
        Background = t.Bg,
        Surface = t.Surface,
        TextColor = t.Text,
        Primary = t.Accent,
        Secondary = t.Neutral,
        Danger = t.Red,
        Border = t.Neutrals[2],
    };

    [Theory]
    [MemberData(nameof(Schemes))]
    public void EverySeriesAndChangeColour_HasThreeToOneContrast_WithTheBackgroundAndTheSurface(string id)
    {
        var theme = CoreTheme(id);
        var chart = ChartTheme.CreateDefault(theme);
        Assert.Equal(8, chart.Series.Count);
        foreach (var c in chart.Series.Append(chart.Faster).Append(chart.Slower).Append(chart.Unchanged))
        {
            Assert.True(ColorContrast.Ratio(c, theme.Background) >= 3, $"{id}: {c} on {theme.Background}");
            Assert.True(ColorContrast.Ratio(c, theme.Surface) >= 3, $"{id}: {c} on {theme.Surface}");
        }
        Assert.True(ColorContrast.Ratio(chart.TickTextColor, theme.Background) >= 4.5, $"{id}: tick text");
    }

    [Theory]
    [MemberData(nameof(Schemes))]
    public void TheEightSeriesColours_AreDistinct_AndEachHasItsOwnMarker(string id)
    {
        var chart = ChartTheme.CreateDefault(CoreTheme(id));
        Assert.Equal(8, chart.Series.Distinct().Count());
        Assert.Equal(8, chart.Markers.Distinct().Count());
        Assert.Equal(chart.SeriesColor(0), chart.SeriesColor(8));
        Assert.Equal(chart.SeriesMarker(1), chart.SeriesMarker(9));
    }

    [Fact]
    public void AColourThatAlreadyPasses_IsKept_AndOneThatFails_KeepsItsHue()
    {
        var blue = new Color(29, 78, 216);
        Assert.Equal(blue, ColorContrast.Readable(blue, 3, Color.White));
        var amber = new Color(245, 158, 11);
        var readable = ColorContrast.Readable(amber, 3, Color.White);
        Assert.True(ColorContrast.Ratio(readable, Color.White) >= 3);
        Assert.True(readable.R > readable.G && readable.G > readable.B, $"{readable} is no longer amber");
    }

    [Fact]
    public void AStyle_ReplacesWhatItNames_AndKeepsTheRest()
    {
        var theme = ChartTheme.CreateDefault(Theme.Light);
        Assert.Same(theme, theme.Resolve(null));
        var styled = theme.Resolve(new ChartStyle { BarBand = 30, Slower = Color.Black });
        Assert.Equal(30, styled.BarBand);
        Assert.Equal(Color.Black, styled.Slower);
        Assert.Equal(theme.Faster, styled.Faster);
        Assert.Equal(theme.Series, styled.Series);
    }

    [Fact]
    public void TheThemeHandsOutTheChartTheme_DerivedFromItsPalette()
    {
        var chart = Theme.Dark.Get<ChartTheme>();
        Assert.Equal(Theme.Dark.TextColor, chart.TextColor);
        Assert.Same(chart, Theme.Dark.Get<ChartTheme>());
    }
}
