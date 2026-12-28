using HultUI.Core.Primitives;
using HultUI.Core.Rendering;
using HultUI.Core.Styling;
using SkiaSharp;

namespace HultUI.Rendering.Skia;

/// <summary>
/// The drawing surface handed to a CanvasElement's callback. One reusable instance per
/// render context, drawing through the context's pooled Skia objects — a scrolling
/// commit graph is dozens of canvases × several draws every frame, and this path used
/// to allocate an SKPaint (and worse) per draw call while the main renderer had been
/// pooling for ages. Safe because the callback runs inside the owner's render pass:
/// the owner is not mid-draw, every pooled object is reset before each use, and the
/// context is only valid for the duration of the callback it was handed to.
/// </summary>
internal sealed class SkiaCanvasDrawingContext : ICanvasDrawingContext
{
    private readonly SkiaRenderContext _owner;

    public Rect Bounds { get; internal set; }

    internal SkiaCanvasDrawingContext(SkiaRenderContext owner) => _owner = owner;

    private SKCanvas Canvas => _owner.Canvas;
    private SKPaint Paint => _owner.PooledPaint;

    private SKPaint Fill(Color color)
    {
        var paint = Paint;
        paint.Reset();
        paint.Color = ToSkColor(color);
        paint.IsAntialias = true;
        return paint;
    }

    private SKPaint Stroke(Color color, float strokeWidth)
    {
        var paint = Fill(color);
        paint.IsStroke = true;
        paint.StrokeWidth = strokeWidth;
        return paint;
    }

    public void DrawRect(Rect rect, Color fill)
    {
        if (fill.A == 0) return;
        // The one draw that was never antialiased: axis-aligned fills need no AA and
        // keeping it off preserves the exact pixels this always produced.
        var paint = Paint;
        paint.Reset();
        paint.Color = ToSkColor(fill);
        Canvas.DrawRect(ToAbsSkRect(rect), paint);
    }

    public void DrawLine(Point from, Point to, Color color, float strokeWidth)
    {
        if (color.A == 0) return;
        Canvas.DrawLine(
            Bounds.X + from.X, Bounds.Y + from.Y,
            Bounds.X + to.X, Bounds.Y + to.Y,
            Stroke(color, strokeWidth));
    }

    public void DrawBezier(Point from, Point to, Color color, float strokeWidth)
    {
        if (color.A == 0) return;
        var path = _owner.PooledPath;
        path.Reset();
        path.MoveTo(Bounds.X + from.X, Bounds.Y + from.Y);
        path.CubicTo(
            Bounds.X + from.X, float.Lerp(Bounds.Y + from.Y, Bounds.Y + to.Y, 0.5f),
            Bounds.X + to.X, float.Lerp(Bounds.Y + from.Y, Bounds.Y + to.Y, 0.5f),
            Bounds.X + to.X, Bounds.Y + to.Y);
        NativePath.Draw(Canvas, path, Stroke(color, strokeWidth));
    }

    public void DrawCircle(Point center, float radius, Color fill)
    {
        if (fill.A == 0) return;
        Canvas.DrawCircle(Bounds.X + center.X, Bounds.Y + center.Y, radius, Fill(fill));
    }

    public void DrawCircleStroke(Point center, float radius, Color color, float strokeWidth)
    {
        if (color.A == 0) return;
        Canvas.DrawCircle(Bounds.X + center.X, Bounds.Y + center.Y, radius, Stroke(color, strokeWidth));
    }

    public void DrawRoundedRect(Rect rect, CornerRadius radius, Color fill)
    {
        if (fill.A == 0) return;
        Canvas.DrawRoundRect(_owner.ToSkRoundRect(ToAbsSkRect(rect), radius), Fill(fill));
    }

    public void DrawRoundedRectStroke(Rect rect, CornerRadius radius, Color color, float strokeWidth)
    {
        if (color.A == 0) return;
        Canvas.DrawRoundRect(_owner.ToSkRoundRect(ToAbsSkRect(rect), radius), Stroke(color, strokeWidth));
    }

    public void DrawText(string text, Point position, Color color, float fontSize)
    {
        if (string.IsNullOrEmpty(text) || color.A == 0) return;
        var font = _owner.PooledCanvasFont;
        font.Size = fontSize;
        if (_owner.CanvasTypeface is { } pinned) font.Typeface = pinned;
        float x = Bounds.X + position.X, y = Bounds.Y + position.Y + fontSize;
        if (_owner.PdfText is { } pdf)
        {
            pdf.DrawString(Canvas, text, x, y, font, Fill(color));
            return;
        }
        if (_owner.TextAsOutlines)
        {
            // As the text renderer does under TextAsOutlines: the same pixels on every OS.
            using var path = _owner.TextOutlinePath(font, text, x, y);
            Canvas.DrawPath(path, Fill(color));
            return;
        }
        Canvas.DrawText(text, x, y, SKTextAlign.Left, font, Fill(color));
    }

    public void DrawText(string text, Point position, Color color, float fontSize, Color halo, float haloWidth)
    {
        if (string.IsNullOrEmpty(text)) return;
        if (halo.A > 0 && haloWidth > 0)
        {
            var font = _owner.PooledCanvasFont;
            font.Size = fontSize;
            if (_owner.CanvasTypeface is { } pinned) font.Typeface = pinned;
            float x = Bounds.X + position.X, y = Bounds.Y + position.Y + fontSize;
            // The glyph outlines, stroked with round joins: an even rim however the text is placed.
            using var path = _owner.TextAsOutlines
                ? _owner.TextOutlinePath(font, text, x, y)
                : font.GetTextPath(text, new SKPoint(x, y));
            var paint = Stroke(halo, haloWidth);
            paint.StrokeJoin = SKStrokeJoin.Round;
            paint.StrokeCap = SKStrokeCap.Round;
            Canvas.DrawPath(path, paint);
        }
        DrawText(text, position, color, fontSize);
    }

    public float DrawTextLine(string text, Point origin, ResolvedInheritedStyle style, IReadOnlyList<TextSpan>? spans = null)
    {
        bool shows = style.TextColor.A > 0 || AnySpanPaints(spans);
        return _owner.DrawTextLine(text, Bounds.X + origin.X, Bounds.Y + origin.Y, style, spans, draw: shows);
    }

    // Whether a span gives its range a colour or a background of its own: a line in a transparent
    // style then still draws something.
    private static bool AnySpanPaints(IReadOnlyList<TextSpan>? spans)
    {
        if (spans is null) return false;
        for (int i = 0; i < spans.Count; i++)
            if (spans[i].Color.A > 0 || spans[i].Background.A > 0) return true;
        return false;
    }

    public float MeasureText(string text, float fontSize)
    {
        if (string.IsNullOrEmpty(text)) return 0;
        var font = _owner.PooledCanvasFont;
        font.Size = fontSize;
        if (_owner.CanvasTypeface is { } pinned) font.Typeface = pinned;
        return font.MeasureText(text);
    }

    public void DrawImage(IImageSource source, Rect destRect, Rect sourceRect, ImageSampling sampling = ImageSampling.Default)
    {
        var abs = new Rect(Bounds.X + destRect.X, Bounds.Y + destRect.Y, destRect.Width, destRect.Height);
        _owner.DrawImage(source, abs, sourceRect, sampling);
    }

    public void FillPolygon(ReadOnlySpan<Point> points, Color fill)
    {
        if (points.Length < 3 || fill.A == 0) return;
        _owner.FillPolygon(Offset(points, out var rented), fill);
        Return(rented);
    }

    public void DrawPolyline(ReadOnlySpan<Point> points, Color color, float strokeWidth)
    {
        if (points.Length < 2 || color.A == 0) return;
        _owner.DrawPolyline(Offset(points, out var rented), color, strokeWidth);
        Return(rented);
    }

    public void FillPath(CanvasPath path, Color fill)
    {
        if (path.IsEmpty || fill.A == 0) return;
        DrawPath(path, Fill(fill));
    }

    public void FillPath(CanvasPath path, Gradient fill, Rect? box = null)
    {
        if (path.IsEmpty || fill.Stops.Count == 0) return;
        var shader = _owner.PlacedGradientShader(fill, box ?? path.Bounds);
        if (shader is null) return;
        var paint = Paint;
        paint.Reset();
        paint.IsAntialias = true;
        paint.Shader = shader;
        DrawPath(path, paint);
        // Detach so the pooled paint never holds a shader the cache may dispose.
        paint.Shader = null;
    }

    public void StrokePath(CanvasPath path, Color color, in StrokeStyle stroke)
    {
        if (path.IsEmpty || color.A == 0 || !(stroke.Width > 0) || !float.IsFinite(stroke.Width)) return;
        var paint = StrokePaint(color, stroke);
        DrawPath(path, paint);
        paint.PathEffect = null;
    }

    public void DrawLine(Point from, Point to, Color color, in StrokeStyle stroke)
    {
        if (color.A == 0 || !(stroke.Width > 0) || !float.IsFinite(stroke.Width)) return;
        var paint = StrokePaint(color, stroke);
        _owner.DrawStyledLine(
            new Point(Bounds.X + from.X, Bounds.Y + from.Y),
            new Point(Bounds.X + to.X, Bounds.Y + to.Y),
            stroke.Width, paint);
        paint.PathEffect = null;
    }

    public void FillRect(Rect rect, Gradient fill)
    {
        if (fill.Stops.Count == 0 || !(rect.Width > 0) || !(rect.Height > 0)) return;
        // As DrawGradientRect: the kept shader for a box of this size, drawn where it was made with
        // the canvas moved into place. Not antialiased, as DrawRect is not.
        var (shader, kx, ky) = _owner.MovableGradientShader(fill, rect);
        if (shader is null) return;
        var paint = Paint;
        paint.Reset();
        paint.Shader = shader;
        float dx = Bounds.X + rect.X - kx, dy = Bounds.Y + rect.Y - ky;
        Canvas.Save();
        Canvas.Translate(dx, dy);
        Canvas.DrawRect(new SKRect(kx, ky, kx + rect.Width, ky + rect.Height), paint);
        Canvas.Restore();
        paint.Shader = null;
    }

    private SKPaint StrokePaint(Color color, in StrokeStyle stroke)
    {
        var paint = Stroke(color, stroke.Width);
        paint.StrokeCap = stroke.Cap switch
        {
            LineCap.Round => SKStrokeCap.Round,
            LineCap.Square => SKStrokeCap.Square,
            _ => SKStrokeCap.Butt,
        };
        paint.StrokeJoin = stroke.Join switch
        {
            LineJoin.Round => SKStrokeJoin.Round,
            LineJoin.Bevel => SKStrokeJoin.Bevel,
            _ => SKStrokeJoin.Miter,
        };
        paint.StrokeMiter = stroke.MiterLimit > 0 ? stroke.MiterLimit : 4f;
        if (stroke.Dashes is { } dashes)
            paint.PathEffect = _owner.DashEffect(dashes, stroke.DashOffset);
        return paint;
    }

    /// <summary>
    /// Draws <paramref name="path"/>, in this canvas's coordinates, with <paramref name="paint"/>.
    /// A path drawn unchanged in a later frame than the one it was last changed for gets a native
    /// copy, kept in the path until it next changes: a diagram's edges and a chart's series are
    /// converted once. A path that changes between frames (one rebuilt each frame, filled and
    /// stroked) is built in the context's pooled builder for each draw instead and keeps nothing,
    /// so it allocates nothing.
    /// </summary>
    private void DrawPath(CanvasPath path, SKPaint paint)
    {
        Canvas.Save();
        Canvas.Translate(Bounds.X, Bounds.Y);
        if (path.RendererCopy is SKPath kept && path.RendererCopyVersion == path.Version)
            Canvas.DrawPath(kept, paint);
        else
        {
            var builder = _owner.PooledPath;
            builder.Reset();
            Build(path, builder);
            uint frame = _owner.FrameNumber;
            if (path.RendererSeenVersion == path.Version && path.RendererSeenFrame != frame)
            {
                var copy = builder.Detach();
                (path.RendererCopy as SKPath)?.Dispose();
                path.RendererCopy = copy;
                path.RendererCopyVersion = path.Version;
                Canvas.DrawPath(copy, paint);
            }
            else
            {
                NativePath.Draw(Canvas, builder, paint);
                if (path.RendererSeenVersion != path.Version)
                {
                    path.RendererSeenVersion = path.Version;
                    path.RendererSeenFrame = frame;
                }
            }
            // The pooled builder fills by the default rule for every other shape drawn through it.
            builder.FillType = SKPathFillType.Winding;
        }
        Canvas.Restore();
    }

    /// <summary>The path's commands into <paramref name="builder"/>, which is empty.</summary>
    internal static void Build(CanvasPath path, SKPathBuilder builder)
    {
        builder.FillType = path.FillRule == PathFillRule.EvenOdd ? SKPathFillType.EvenOdd : SKPathFillType.Winding;
        var verbs = path.Verbs;
        var points = path.Points;
        var arcs = path.Arcs;
        int pi = 0, ai = 0;
        for (int v = 0; v < verbs.Length; v++)
        {
            switch (verbs[v])
            {
                case PathVerb.Move:
                    builder.MoveTo(points[pi].X, points[pi].Y);
                    pi++;
                    break;
                case PathVerb.Line:
                    builder.LineTo(points[pi].X, points[pi].Y);
                    pi++;
                    break;
                case PathVerb.Quad:
                    builder.QuadTo(points[pi].X, points[pi].Y, points[pi + 1].X, points[pi + 1].Y);
                    pi += 2;
                    break;
                case PathVerb.Cubic:
                    builder.CubicTo(points[pi].X, points[pi].Y, points[pi + 1].X, points[pi + 1].Y,
                        points[pi + 2].X, points[pi + 2].Y);
                    pi += 3;
                    break;
                case PathVerb.Arc:
                {
                    var arc = arcs[ai++];
                    builder.ArcTo(arc.RadiusX, arc.RadiusY, arc.RotationDegrees,
                        arc.LargeArc ? SKPathArcSize.Large : SKPathArcSize.Small,
                        arc.Clockwise ? SKPathDirection.Clockwise : SKPathDirection.CounterClockwise,
                        points[pi].X, points[pi].Y);
                    pi++;
                    break;
                }
                case PathVerb.Close:
                    builder.Close();
                    break;
            }
        }
    }

    // The save counts of this callback's open pushes, innermost last.
    private readonly List<int> _saves = new();

    public void PushClip(Rect rect)
    {
        _saves.Add(Canvas.Save());
        Canvas.ClipRect(ToAbsSkRect(rect));
    }

    public void PushTransform(System.Numerics.Matrix3x2 m)
    {
        _saves.Add(Canvas.Save());
        // The matrix is in canvas-local coordinates and every draw here adds Bounds' origin,
        // so conjugate by that origin: T(origin) · M · T(-origin).
        Canvas.Translate(Bounds.X, Bounds.Y);
        var sk = new SKMatrix(m.M11, m.M21, m.M31, m.M12, m.M22, m.M32, 0f, 0f, 1f);
        Canvas.Concat(in sk);
        Canvas.Translate(-Bounds.X, -Bounds.Y);
    }

    public void Pop()
    {
        if (_saves.Count == 0) return;
        Canvas.RestoreToCount(_saves[^1]);
        _saves.RemoveAt(_saves.Count - 1);
    }

    public void PopAll()
    {
        if (_saves.Count == 0) return;
        Canvas.RestoreToCount(_saves[0]);
        _saves.Clear();
    }

    private ReadOnlySpan<Point> Offset(ReadOnlySpan<Point> points, out Point[] rented)
    {
        rented = System.Buffers.ArrayPool<Point>.Shared.Rent(points.Length);
        for (int i = 0; i < points.Length; i++)
            rented[i] = new Point(Bounds.X + points[i].X, Bounds.Y + points[i].Y);
        return rented.AsSpan(0, points.Length);
    }

    private static void Return(Point[] rented) => System.Buffers.ArrayPool<Point>.Shared.Return(rented);

    // Coordinates in ICanvasDrawingContext are relative to Bounds
    private SKRect ToAbsSkRect(Rect r) =>
        new(Bounds.X + r.X, Bounds.Y + r.Y, Bounds.X + r.X + r.Width, Bounds.Y + r.Y + r.Height);

    private static SKColor ToSkColor(Color c) => new(c.R, c.G, c.B, c.A);
}
