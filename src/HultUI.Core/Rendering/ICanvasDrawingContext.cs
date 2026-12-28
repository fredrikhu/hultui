using System.Numerics;
using HultUI.Core.Primitives;
using HultUI.Core.Styling;

namespace HultUI.Core.Rendering;

/// <summary>
/// The drawing surface a <see cref="Elements.CanvasElement"/>'s callback is handed.
/// Coordinates are relative to the element's content box (<see cref="Bounds"/>).
/// </summary>
/// <remarks>
/// The members after <see cref="DrawText"/> have default implementations — no-ops, or the
/// nearest simpler call — so a context that only records or measures need not implement
/// them. The renderer implements all of them.
/// </remarks>
public interface ICanvasDrawingContext
{
    Rect Bounds { get; }
    void DrawRect(Rect rect, Color fill);
    void DrawLine(Point from, Point to, Color color, float strokeWidth);
    void DrawBezier(Point from, Point to, Color color, float strokeWidth);
    void DrawCircle(Point center, float radius, Color fill);
    void DrawCircleStroke(Point center, float radius, Color color, float strokeWidth);
    void DrawRoundedRect(Rect rect, CornerRadius radius, Color fill);
    void DrawRoundedRectStroke(Rect rect, CornerRadius radius, Color color, float strokeWidth);
    void DrawText(string text, Point position, Color color, float fontSize);

    /// <summary>
    /// Draws <paramref name="sourceRect"/> of <paramref name="source"/> (in the image's own
    /// pixels) over <paramref name="destRect"/>, resampled as <paramref name="sampling"/> says —
    /// see <see cref="IRenderContext.DrawImage(IImageSource, Rect, Rect, ImageSampling)"/>. What
    /// a custom view of a picture is made of: an image viewer's zoom and pan are a source and a
    /// destination rectangle, its rotation a <see cref="PushTransform"/> around the call.
    /// </summary>
    void DrawImage(IImageSource source, Rect destRect, Rect sourceRect, ImageSampling sampling = ImageSampling.Default) { }

    /// <summary>
    /// Draws <paramref name="text"/> as <see cref="DrawText"/> does, over a halo: the glyphs'
    /// outline stroked <paramref name="haloWidth"/> wide in <paramref name="halo"/> first, so the
    /// text stays legible on any background — what labels drawn over a photograph or a dark
    /// image need. The default draws the text in the halo colour at eight offsets around it,
    /// then the text; the renderer strokes the real glyph outlines.
    /// </summary>
    void DrawText(string text, Point position, Color color, float fontSize, Color halo, float haloWidth)
    {
        if (halo.A > 0 && haloWidth > 0)
        {
            float d = haloWidth / 2f;
            for (int i = 0; i < 8; i++)
            {
                double a = i * Math.PI / 4;
                DrawText(text, new Point(position.X + (float)(Math.Cos(a) * d), position.Y + (float)(Math.Sin(a) * d)), halo, fontSize);
            }
        }
        DrawText(text, position, color, fontSize);
    }

    /// <summary>
    /// The advance width of <paramref name="text"/> as <see cref="DrawText"/> would draw it at
    /// <paramref name="fontSize"/>, in the canvas's units: for placing labels beside things
    /// drawn on the canvas (and keeping them apart). The default asks the window's measure
    /// context (<see cref="TextMeasure"/>) for the default sans-serif face; the renderer measures
    /// with the very font it draws with. 0 when nothing can measure.
    /// </summary>
    float MeasureText(string text, float fontSize) => TextMeasure.MeasureWidth(text, fontSize);

    /// <summary>Fills the closed polygon through <paramref name="points"/>, antialiased.</summary>
    void FillPolygon(ReadOnlySpan<Point> points, Color fill) { }

    /// <summary>Strokes the open line through <paramref name="points"/>, antialiased, round joins.</summary>
    void DrawPolyline(ReadOnlySpan<Point> points, Color color, float strokeWidth) { }

    /// <summary>
    /// Clips everything drawn until the matching <see cref="Pop"/> to <paramref name="rect"/>.
    /// A canvas is not clipped to its own bounds unless it asks.
    /// </summary>
    void PushClip(Rect rect) { }

    /// <summary>
    /// Concatenates <paramref name="matrix"/> onto the drawing transform until the matching
    /// <see cref="Pop"/>. The matrix works in this context's own coordinates (origin at the
    /// top-left of <see cref="Bounds"/>), so a rotation about the middle of the canvas is
    /// <c>Matrix3x2.CreateRotation(angle, new Vector2(Bounds.Width / 2, Bounds.Height / 2))</c>.
    /// </summary>
    void PushTransform(Matrix3x2 matrix) { }

    /// <summary>Undoes the most recent <see cref="PushClip"/> or <see cref="PushTransform"/>.</summary>
    void Pop() { }

    /// <summary>
    /// Undoes every push the callback left open. The canvas element calls it after the
    /// callback returns, so a callback that forgets a <see cref="Pop"/> cannot leak its clip
    /// or transform into the elements drawn after it.
    /// </summary>
    void PopAll() { }

    /// <summary>
    /// Draws one line of <paramref name="text"/>, never wrapped, with its top-left at
    /// <paramref name="origin"/>: shaped and font-fallen-back as any label is, in
    /// <paramref name="style"/>'s face, size and colour, and coloured, highlighted and decorated by
    /// <paramref name="spans"/> as <see cref="TextSpan"/> documents. The line runs rightward from
    /// <paramref name="origin"/> whatever the style's alignment or direction. Text after a line
    /// break is not drawn. Returns the line's advance width, so pieces can be drawn one after
    /// another, trailing blanks included; 0 for empty text.
    /// <para>What a document too large to lay out is drawn with, a visible line at a time: keep
    /// each visible line's string between frames (layouts are cached by content), and keep a call
    /// under 4,096 characters. The default draws through <see cref="DrawText"/>, without spans.</para>
    /// </summary>
    float DrawTextLine(string text, Point origin, ResolvedInheritedStyle style,
        IReadOnlyList<TextSpan>? spans = null)
    {
        if (string.IsNullOrEmpty(text)) return 0;
        DrawText(text, origin, style.TextColor, style.FontSize);
        return TextMeasure.MeasureWidth(text, style);
    }

    /// <summary>
    /// Fills <paramref name="path"/> by its <see cref="CanvasPath.FillRule"/>, antialiased, every
    /// subpath closed: an area chart's band, an arrowhead, a rounded frame. Not snapped to pixels,
    /// as polygons are not. The default fills each subpath's flattened outline with
    /// <see cref="FillPolygon"/>, so holes and the fill rule are lost there; the renderer fills
    /// the path itself.
    /// </summary>
    void FillPath(CanvasPath path, Color fill)
    {
        if (fill.A == 0) return;
        for (int i = 0; i < path.FlatContourCount; i++)
            FillPolygon(path.FlatContour(i, out _), fill);
    }

    /// <summary>
    /// Fills <paramref name="path"/> with <paramref name="fill"/>, laid over
    /// <paramref name="box"/> (the path's <see cref="CanvasPath.Bounds"/> when null) as an
    /// element's gradient background is laid over its border box: a linear gradient runs edge to
    /// edge of the box at its angle, a radial one from the box's middle to its corners. The
    /// default draws nothing.
    /// </summary>
    void FillPath(CanvasPath path, Gradient fill, Rect? box = null) { }

    /// <summary>
    /// Strokes <paramref name="path"/>'s outline as <paramref name="stroke"/> says: width, caps,
    /// joins and dashes, centred on the outline, antialiased, not snapped. A zero width or a
    /// transparent colour draws nothing. The default strokes each subpath's flattened outline
    /// with <see cref="DrawPolyline"/> at the stroke's width (round joins, no dashes).
    /// </summary>
    void StrokePath(CanvasPath path, Color color, in StrokeStyle stroke)
    {
        if (color.A == 0 || !(stroke.Width > 0)) return;
        for (int i = 0; i < path.FlatContourCount; i++)
        {
            var points = path.FlatContour(i, out bool closed);
            DrawPolyline(points, color, stroke.Width);
            if (closed && points.Length > 2) DrawLine(points[^1], points[0], color, stroke.Width);
        }
    }

    /// <summary>
    /// A straight line drawn as <paramref name="stroke"/> says: dashes, caps, and the width. A
    /// horizontal or vertical one lands on whole device pixels, edges and width, as a border
    /// does, so a chart's dashed grid line stays crisp; a diagonal one, or any line under a
    /// rotation or a scale, keeps its coordinates. (The plain <see cref="DrawLine(Point, Point,
    /// Color, float)"/> is never snapped, and is left so.) The default draws the plain line.
    /// </summary>
    void DrawLine(Point from, Point to, Color color, in StrokeStyle stroke) =>
        DrawLine(from, to, color, stroke.Width);

    /// <summary>
    /// Fills <paramref name="rect"/> with <paramref name="fill"/>, laid over the rectangle as an
    /// element's gradient background is over its box: a bar in a chart that fades. Not
    /// antialiased or snapped, as <see cref="DrawRect"/> is not. The default draws nothing.
    /// </summary>
    void FillRect(Rect rect, Gradient fill) { }
}
