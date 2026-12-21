using HultUI.Core.Primitives;
using HultUI.Core.Styling;

namespace HultUI.Diagrams;

/// <summary>How an edge's line is drawn.</summary>
public enum EdgeLook
{
    Solid,
    Dashed,
    Dotted,
}

/// <summary>
/// What diagrams look like, derived from the theme's palette: read with
/// <c>theme.Get&lt;DiagramTheme&gt;()</c>, replaced with <c>theme.With(...)</c>. Nodes are the app's
/// elements and look however they are styled; this is the frames, the edges and their labels.
/// </summary>
public sealed class DiagramTheme : IThemeExtension<DiagramTheme>
{
    /// <summary>Behind the diagram; transparent shows what is behind the surface.</summary>
    public Color Background { get; init; } = Color.Transparent;

    /// <summary>A container frame's fill: a tint, so the edges under it still show.</summary>
    public Color FrameFill { get; init; } = new(79, 70, 229, 14);

    public Color FrameBorder { get; init; } = new(79, 70, 229, 110);

    public float FrameRadius { get; init; } = 8;

    /// <summary>An edge's colour; the edges placement did not follow are drawn at
    /// <see cref="FadedOpacity"/> of it.</summary>
    public Color EdgeColor { get; init; } = new(71, 85, 105, 170);

    /// <summary>How strongly an edge outside the skeleton is drawn (DIAGRAMS.md §5: about 15 %).</summary>
    public float FadedOpacity { get; init; } = 0.25f;

    /// <summary>The thinnest and the widest an edge is: its width grows with the log of its count.</summary>
    public float EdgeWidth { get; init; } = 1.25f;

    public float MaxEdgeWidth { get; init; } = 4f;

    /// <summary>An edge's count, at its middle.</summary>
    public Color LabelText { get; init; } = new(51, 65, 85);

    public Color LabelBackground { get; init; } = new(255, 255, 255, 230);

    public float LabelFontSize { get; init; } = 10.5f;

    /// <summary>The ring around the selected node.</summary>
    public Color SelectedColor { get; init; } = new(79, 70, 229);

    /// <summary>The edges of the node under the pointer or selected, or the edge under the pointer,
    /// drawn over the rest (DIAGRAMS.md §5).</summary>
    public Color HighlightColor { get; init; } = new(79, 70, 229, 230);

    /// <summary>How strongly the other edges are drawn while some are highlighted (§5: 25 %).</summary>
    public float DimmedOpacity { get; init; } = 0.25f;

    /// <summary>How strongly the nodes they do not join are drawn meanwhile.</summary>
    public float DimmedNodeOpacity { get; init; } = 0.45f;

    public static DiagramTheme CreateDefault(Theme theme)
    {
        var bg = theme.Background;
        bool dark = Luminance(bg) < 0.4;
        return new DiagramTheme
        {
            FrameFill = theme.Primary with { A = (byte)(dark ? 26 : 14) },
            FrameBorder = theme.Primary with { A = (byte)(dark ? 140 : 110) },
            EdgeColor = Mix(theme.Secondary, theme.TextColor, dark ? 0.25 : 0.35) with { A = 180 },
            LabelText = Mix(theme.Secondary, theme.TextColor, 0.5),
            LabelBackground = bg with { A = 230 },
            SelectedColor = theme.Primary,
            HighlightColor = theme.Primary with { A = 230 },
        };
    }

    private static double Luminance(Color c) => (0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B) / 255.0;

    private static Color Mix(Color a, Color b, double t) => new(
        (byte)Math.Round(a.R + (b.R - a.R) * t),
        (byte)Math.Round(a.G + (b.G - a.G) * t),
        (byte)Math.Round(a.B + (b.B - a.B) * t),
        (byte)Math.Round(a.A + (b.A - a.A) * t));
}
