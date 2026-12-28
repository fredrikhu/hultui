namespace HultUI.Core.Rendering;

/// <summary>How the open ends of a stroked line, and of each dash, are drawn.</summary>
public enum LineCap : byte
{
    /// <summary>Square, flush with the end point.</summary>
    Butt,
    /// <summary>A half circle past the end point, half the width across.</summary>
    Round,
    /// <summary>Square, half the width past the end point.</summary>
    Square,
}

/// <summary>How a stroke turns the corner where two segments meet.</summary>
public enum LineJoin : byte
{
    /// <summary>A sharp point, cut back to a bevel past <see cref="StrokeStyle.MiterLimit"/>.</summary>
    Miter,
    /// <summary>A round corner.</summary>
    Round,
    /// <summary>The corner cut straight across.</summary>
    Bevel,
}

/// <summary>
/// How <see cref="ICanvasDrawingContext.StrokePath"/> and the styled
/// <see cref="ICanvasDrawingContext.DrawLine(Primitives.Point, Primitives.Point, Primitives.Color, in StrokeStyle)"/>
/// draw a line: its width, caps, joins and dashes, in the canvas's units.
/// </summary>
/// <remarks>
/// <see cref="Dashes"/> is not copied. Keep one array per style, as with any buffer handed to
/// the renderer, and leave its values alone once it has been drawn with: a chart keeps its grid
/// line's style in its theme, not one made in each draw.
/// </remarks>
public readonly record struct StrokeStyle(float Width)
{
    /// <summary>The ends of the line and of each dash. <see cref="LineCap.Butt"/> by default.</summary>
    public LineCap Cap { get; init; }

    /// <summary>The corners between segments. <see cref="LineJoin.Miter"/> by default.</summary>
    public LineJoin Join { get; init; }

    /// <summary>How long a mitred point may grow, in widths, before it is bevelled instead: 4 by
    /// default, as in SVG. 0 or less (as in a <c>default</c> style) counts as 4.</summary>
    public float MiterLimit { get; init; } = 4f;

    /// <summary>
    /// The dash pattern: lengths drawn and skipped in turn (on, off, on, off…), in canvas units.
    /// Null for a solid line. As in SVG, an odd count is repeated to make it even, and a pattern
    /// with a negative length or none above zero draws solid. A zero "on" length draws a dot when
    /// <see cref="Cap"/> is <see cref="LineCap.Round"/> or <see cref="LineCap.Square"/>.
    /// </summary>
    public float[]? Dashes { get; init; }

    /// <summary>How far into <see cref="Dashes"/> the line starts.</summary>
    public float DashOffset { get; init; }

    /// <summary>A dashed line: <paramref name="on"/> drawn, <paramref name="off"/> skipped, butt
    /// caps. Makes a new pattern array: keep the style rather than calling this in each draw.</summary>
    public static StrokeStyle Dashed(float width, float on, float off) =>
        new(width) { Dashes = [on, off] };

    /// <summary>A dotted line: round dots <paramref name="width"/> across, one width apart. Makes a
    /// new pattern array: keep the style rather than calling this in each draw.</summary>
    public static StrokeStyle Dotted(float width) =>
        new(width) { Cap = LineCap.Round, Dashes = [0f, 2f * width] };
}
