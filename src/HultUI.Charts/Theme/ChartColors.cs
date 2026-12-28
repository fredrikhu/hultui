using HultUI.Core.Primitives;
using HultUI.Core.Styling;

namespace HultUI.Charts;

/// <summary>Mixing for the chart palette. The contrast arithmetic is <see cref="ColorContrast"/>.</summary>
internal static class ChartColors
{
    public static Color Mix(Color a, Color b, double t) => new(
        (byte)Math.Round(a.R + (b.R - a.R) * t),
        (byte)Math.Round(a.G + (b.G - a.G) * t),
        (byte)Math.Round(a.B + (b.B - a.B) * t),
        a.A);

    public static Color WithAlpha(Color c, double opacity) =>
        new(c.R, c.G, c.B, (byte)Math.Round(Math.Clamp(opacity, 0, 1) * 255));
}
