using HultUI.Core.Primitives;

namespace HultUI.Charts;

/// <summary>Contrast arithmetic for the chart palette: WCAG relative luminance and contrast, and
/// moving a colour toward black or white until it stands out from its backgrounds.</summary>
internal static class ChartColors
{
    /// <summary>WCAG relative luminance, 0 to 1.</summary>
    public static double Luminance(Color c)
    {
        static double Channel(byte v)
        {
            double s = v / 255.0;
            return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Channel(c.R) + 0.7152 * Channel(c.G) + 0.0722 * Channel(c.B);
    }

    /// <summary>WCAG contrast ratio, 1 to 21, of two opaque colours.</summary>
    public static double Contrast(Color a, Color b)
    {
        double la = Luminance(a), lb = Luminance(b);
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }

    public static Color Mix(Color a, Color b, double t) => new(
        (byte)Math.Round(a.R + (b.R - a.R) * t),
        (byte)Math.Round(a.G + (b.G - a.G) * t),
        (byte)Math.Round(a.B + (b.B - a.B) * t),
        a.A);

    public static Color WithAlpha(Color c, double opacity) =>
        new(c.R, c.G, c.B, (byte)Math.Round(Math.Clamp(opacity, 0, 1) * 255));

    /// <summary>
    /// <paramref name="color"/>, moved toward black on light backgrounds and toward white on dark
    /// ones in small steps until it reaches <paramref name="ratio"/> against every background:
    /// the hue stays, so the palette is still the palette. Unchanged when it already passes.
    /// </summary>
    public static Color Readable(Color color, double ratio, params ReadOnlySpan<Color> backgrounds)
    {
        if (Passes(color, ratio, backgrounds)) return color;
        double light = 0;
        foreach (var bg in backgrounds) light = Math.Max(light, Luminance(bg));
        var toward = light > 0.4 ? Color.Black : Color.White;
        for (int step = 1; step <= 20; step++)
        {
            var c = Mix(color, toward, step * 0.05);
            if (Passes(c, ratio, backgrounds)) return c;
        }
        return Mix(color, toward, 1);
    }

    private static bool Passes(Color c, double ratio, ReadOnlySpan<Color> backgrounds)
    {
        foreach (var bg in backgrounds)
            if (Contrast(c, bg) < ratio) return false;
        return true;
    }
}
