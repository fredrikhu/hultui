namespace HultUI.Core.Primitives;

/// <summary>
/// A colour as a <see cref="Elements.ColorPanelElement"/> shows it: <paramref name="Hue"/> in degrees
/// (0 to 360, both red), and <paramref name="Saturation"/> and <paramref name="Brightness"/> from 0 to 1. A
/// grey has no hue and black no saturation either, so a picker keeps one of these and works the
/// <see cref="Color"/> out from it, never the other way round while it is used.
/// </summary>
internal readonly record struct Hsv(double Hue, double Saturation, double Brightness)
{
    public static Hsv Of(Color color)
    {
        double r = color.R / 255.0, g = color.G / 255.0, b = color.B / 255.0;
        double max = Math.Max(r, Math.Max(g, b)), range = max - Math.Min(r, Math.Min(g, b));
        if (range == 0) return new Hsv(0, 0, max);
        double hue = max == r ? (g - b) / range + (g < b ? 6 : 0)
            : max == g ? (b - r) / range + 2
            : (r - g) / range + 4;
        return new Hsv(hue * 60, range / max, max);
    }

    /// <summary><paramref name="color"/>, with this one's hue where it has none, and this one's saturation
    /// where it is black: a thumb stays where it was rather than jump to red.</summary>
    public Hsv MovedTo(Color color)
    {
        var to = Of(color);
        if (to.Brightness == 0) return this with { Brightness = 0 };
        return to.Saturation == 0 ? to with { Hue = Hue } : to;
    }

    public Color ToColor(byte alpha = 255) => new(Channel(5), Channel(3), Channel(1), alpha);

    /// <summary>A channel falls short of the brightest one by as much as its hue is away from this one:
    /// <paramref name="offset"/> is where on the circle of six its own is.</summary>
    private byte Channel(int offset)
    {
        double place = (offset + Hue / 60) % 6;
        double away = Math.Clamp(Math.Min(place, 4 - place), 0, 1);
        return (byte)Math.Round(255 * Brightness * (1 - Saturation * away));
    }
}
