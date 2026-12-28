using HultUI.Core.Primitives;
using Xunit;

namespace HultUI.Core.Tests.Styling;

/// <summary>A colour as text, both ways, and as the hue, saturation and brightness a colour picker holds.</summary>
public class ColorTests
{
    [Theory]
    [InlineData("#1E90FF", 0x1E, 0x90, 0xFF, 0xFF)]
    [InlineData("1e90ff", 0x1E, 0x90, 0xFF, 0xFF)]
    [InlineData("#1E90FF80", 0x1E, 0x90, 0xFF, 0x80)]
    [InlineData("#19F", 0x11, 0x99, 0xFF, 0xFF)]
    [InlineData("19f8", 0x11, 0x99, 0xFF, 0x88)]
    public void AHexColour_IsRead(string text, byte r, byte g, byte b, byte a)
    {
        var color = new Color(r, g, b, a);
        Assert.Equal(color, Color.FromHex(text));
        Assert.True(Color.TryFromHex(text, out var read));
        Assert.Equal(color, read);
    }

    [Theory]
    [InlineData("")]
    [InlineData("#")]
    [InlineData("#12")]
    [InlineData("#12345")]
    [InlineData("#1234567")]
    [InlineData("#123456789")]
    [InlineData("##12345")]
    [InlineData("#12345G")]
    [InlineData("# 1 2 3")]
    [InlineData("+1+2+3")]
    [InlineData("0x1234")]
    [InlineData("red")]
    [InlineData("#１２３")]
    public void WhatIsNoHexColour_IsRefused(string text)
    {
        Assert.False(Color.TryFromHex(text, out var read));
        Assert.Equal(default, read);
        Assert.Throws<ArgumentException>(() => Color.FromHex(text));
    }

    [Fact]
    public void AColourWrittenAsHex_SaysItsAlphaOnlyWhenItIsNotOpaque()
    {
        Assert.Equal("#1E90FF", new Color(0x1E, 0x90, 0xFF).ToHex());
        Assert.Equal("#1E90FF08", new Color(0x1E, 0x90, 0xFF, 8).ToHex());
        Assert.Equal("#00000000", Color.Transparent.ToHex());
    }

    // ── Hue, saturation and brightness ──

    [Theory]
    [InlineData("#FF0000", 0, 1, 1)]
    [InlineData("#FFFF00", 60, 1, 1)]
    [InlineData("#00FF00", 120, 1, 1)]
    [InlineData("#00FFFF", 180, 1, 1)]
    [InlineData("#0000FF", 240, 1, 1)]
    [InlineData("#FF00FF", 300, 1, 1)]
    [InlineData("#FF0080", 329.9, 1, 1)]
    [InlineData("#FFFFFF", 0, 0, 1)]
    [InlineData("#000000", 0, 0, 0)]
    [InlineData("#804040", 0, 0.5, 0.502)]
    public void AColour_HasTheHueSaturationAndBrightness(string text, double hue, double saturation, double brightness)
    {
        var hsv = Hsv.Of(Color.FromHex(text));
        Assert.Equal(hue, hsv.Hue, 0.05);
        Assert.Equal(saturation, hsv.Saturation, 0.005);
        Assert.Equal(brightness, hsv.Brightness, 0.005);
    }

    /// <summary>Or a picker given a colour would hand back its neighbour.</summary>
    [Fact]
    public void EveryColour_ComesBackFromIt()
    {
        // Every seventh of each channel, and both ends.
        byte[] levels = [.. Enumerable.Range(0, 37).Select(i => (byte)(i * 7)), 254, 255];
        foreach (byte r in levels)
            foreach (byte g in levels)
                foreach (byte b in levels)
                {
                    var color = new Color(r, g, b);
                    Assert.Equal(color, Hsv.Of(color).ToColor());
                }
    }

    [Fact]
    public void TheHuesEnd_IsItsStart()
    {
        Assert.Equal(Color.Red, new Hsv(360, 1, 1).ToColor());
        Assert.Equal(new Color(255, 0, 0, 40), new Hsv(0, 1, 1).ToColor(40));
    }

    [Fact]
    public void WhatAColourDoesNotSay_IsKept()
    {
        var blue = new Hsv(210, 0.8, 0.9);
        Assert.Equal(new Hsv(210, 0.8, 0), blue.MovedTo(Color.Black));
        Assert.Equal(new Hsv(210, 0, 1), blue.MovedTo(Color.White));
        Assert.Equal(new Hsv(120, 1, 1), blue.MovedTo(new Color(0, 255, 0)));
    }
}
