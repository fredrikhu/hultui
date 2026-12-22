using HultUI.Core.Primitives;

namespace HultUI.Core.Styling;

/// <summary>
/// WCAG contrast arithmetic, and colours moved until they stand out from what they are drawn on.
/// <see cref="Theme"/> derives its outline, link and error colours with it, and a control or an app
/// can do the same with a palette of its own.
///
/// <para>WCAG 2.2 AA asks for 4.5 between text and its background, and 3 between the parts of a
/// control that tell what it is (an outline, a check mark, a focus ring) and what is beside them.</para>
/// </summary>
public static class ColorContrast
{
    /// <summary>What text needs against its background (WCAG 1.4.3).</summary>
    public const double Text = 4.5;
    /// <summary>What a control's outline, mark or focus ring needs against what is beside it
    /// (WCAG 1.4.11).</summary>
    public const double Graphic = 3;

    /// <summary>WCAG relative luminance, 0 (black) to 1 (white). The alpha is not looked at.</summary>
    public static double Luminance(Color c)
    {
        static double Channel(byte v)
        {
            double s = v / 255.0;
            return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Channel(c.R) + 0.7152 * Channel(c.G) + 0.0722 * Channel(c.B);
    }

    /// <summary>The WCAG contrast ratio, 1 to 21, of <paramref name="color"/> drawn on
    /// <paramref name="background"/>. A see-through colour is laid over the background first.</summary>
    public static double Ratio(Color color, Color background)
    {
        double a = Luminance(Over(color, background)), b = Luminance(background);
        return (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);
    }

    /// <summary>The opaque colour that <paramref name="color"/> makes over
    /// <paramref name="background"/>.</summary>
    public static Color Over(Color color, Color background)
    {
        if (color.A == 255) return color;
        double t = color.A / 255.0;
        byte Channel(byte over, byte under) => (byte)Math.Round(under + (over - under) * t);
        return new Color(Channel(color.R, background.R), Channel(color.G, background.G), Channel(color.B, background.B));
    }

    /// <summary>White, or black where white does not reach <see cref="Text"/> on
    /// <paramref name="background"/> and black reads better.</summary>
    public static Color TextOn(Color background)
    {
        double white = Ratio(Color.White, background);
        return white >= Text || white >= Ratio(Color.Black, background) ? Color.White : Color.Black;
    }

    /// <summary>
    /// <paramref name="color"/>, moved toward black or white in small steps until it reaches
    /// <paramref name="ratio"/> on every one of <paramref name="backgrounds"/>: the hue stays, so the
    /// palette is still the palette. Unchanged when it already does. Backgrounds too far apart for
    /// any colour give the one that does best.
    /// </summary>
    public static Color Readable(Color color, double ratio, params ReadOnlySpan<Color> backgrounds) =>
        Toward(color, Extreme(backgrounds), ratio, backgrounds);

    /// <summary>As <see cref="Readable(Color, double, ReadOnlySpan{Color})"/>, moved toward
    /// <paramref name="toward"/> first, and on toward black or white only where that is not enough.</summary>
    internal static Color Readable(Color color, Color toward, double ratio, params ReadOnlySpan<Color> backgrounds)
    {
        var c = Toward(color, toward, ratio, backgrounds);
        return Passes(c, ratio, backgrounds) ? c : Readable(c, ratio, backgrounds);
    }

    /// <summary>
    /// The see-through <paramref name="fill"/> to lay under <paramref name="text"/> on any of
    /// <paramref name="backgrounds"/>: itself where the text reads on it, else moved away from the text
    /// (darker under light text) in small steps until it does.
    ///
    /// <para><paramref name="alone"/> is for a fill that nothing else shows, a selection: moved, it is
    /// solid as well, since a darker colour laid thin is hardly a colour, and has to differ from the
    /// backgrounds. Where there is no such fill it is the one given: text that hardly reads on the bare
    /// background is not the fill's doing, and a selection nobody can see is worse than a dim one.</para>
    /// </summary>
    internal static Color Under(Color text, Color fill, bool alone, params ReadOnlySpan<Color> backgrounds)
    {
        const double needs = Text + 0.05;   // the renderer rounds each channel of what it lays over another
        var away = Luminance(Over(text, backgrounds[0])) > Luminance(backgrounds[0]) ? Color.Black : Color.White;
        for (int step = 0; step <= 20; step++)
        {
            var c = Mix(fill, away, step * 0.05);
            if (alone && step > 0) c = c with { A = 255 };
            bool fits = true;
            foreach (var bg in backgrounds)
            {
                var laid = Over(c, bg);
                fits &= Ratio(text, laid) >= needs && (step == 0 || !alone || Differ(laid, bg));
            }
            if (fits) return c;
        }
        return fill;

        static bool Differ(Color a, Color b) =>
            Math.Max(Math.Abs(a.R - b.R), Math.Max(Math.Abs(a.G - b.G), Math.Abs(a.B - b.B))) >= 16;
    }

    private static Color Toward(Color color, Color toward, double ratio, ReadOnlySpan<Color> backgrounds)
    {
        if (Passes(color, ratio, backgrounds)) return color;
        for (int step = 1; step < 20; step++)
        {
            var c = Mix(color, toward, step * 0.05);
            if (Passes(c, ratio, backgrounds)) return c;
        }
        return Mix(color, toward, 1);
    }

    /// <summary>Black or white, whichever stands out more from the background it does worst on.</summary>
    private static Color Extreme(ReadOnlySpan<Color> backgrounds)
    {
        double lightest = 0, darkest = 1;
        foreach (var bg in backgrounds)
        {
            double l = Luminance(bg);
            lightest = Math.Max(lightest, l);
            darkest = Math.Min(darkest, l);
        }
        return (darkest + 0.05) / 0.05 > 1.05 / (lightest + 0.05) ? Color.Black : Color.White;
    }

    private static bool Passes(Color c, double ratio, ReadOnlySpan<Color> backgrounds)
    {
        foreach (var bg in backgrounds)
            if (Ratio(c, bg) < ratio) return false;
        return true;
    }

    /// <summary><paramref name="t"/> (0 to 1) of <paramref name="b"/> in <paramref name="a"/>, whose
    /// alpha stays.</summary>
    internal static Color Mix(Color a, Color b, double t) => new(
        (byte)Math.Round(a.R + (b.R - a.R) * t),
        (byte)Math.Round(a.G + (b.G - a.G) * t),
        (byte)Math.Round(a.B + (b.B - a.B) * t),
        a.A);
}
