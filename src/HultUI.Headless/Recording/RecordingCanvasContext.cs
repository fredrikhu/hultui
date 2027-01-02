using HultUI.Core.Primitives;
using HultUI.Core.Rendering;
using HultUI.Core.Styling;
using static HultUI.Headless.Recording.OpFormat;

namespace HultUI.Headless.Recording;

/// <summary>
/// Records the immediate-mode drawing an element does inside a canvas element,
/// into the same log as the retained-mode ops so custom-drawn content is
/// covered by snapshots too. Canvas ops are prefixed <c>Canvas.</c>.
/// </summary>
internal class RecordingCanvasContext : ICanvasDrawingContext
{
    private readonly ICanvasDrawingContext _inner;
    private readonly RenderLog _log;
    private readonly int _depth;

    public RecordingCanvasContext(ICanvasDrawingContext inner, RenderLog log, int depth)
    {
        _inner = inner;
        _log = log;
        _depth = depth;
    }

    public Rect Bounds => _inner.Bounds;

    private void Record(string name, string args) => _log.Add(new RenderOp("Canvas." + name, args, _depth));

    public void DrawRect(Rect rect, Color fill)
    {
        Record("DrawRect", $"{Fmt(rect)} {Fmt(fill)}");
        _inner.DrawRect(rect, fill);
    }

    public void DrawLine(Point from, Point to, Color color, float strokeWidth)
    {
        Record("DrawLine", $"{Fmt(from)}->{Fmt(to)} {Fmt(color)} width={F(strokeWidth)}");
        _inner.DrawLine(from, to, color, strokeWidth);
    }

    public void DrawBezier(Point from, Point to, Color color, float strokeWidth)
    {
        Record("DrawBezier", $"{Fmt(from)}->{Fmt(to)} {Fmt(color)} width={F(strokeWidth)}");
        _inner.DrawBezier(from, to, color, strokeWidth);
    }

    public void DrawCircle(Point center, float radius, Color fill)
    {
        Record("DrawCircle", $"{Fmt(center)} r={F(radius)} {Fmt(fill)}");
        _inner.DrawCircle(center, radius, fill);
    }

    public void DrawCircleStroke(Point center, float radius, Color color, float strokeWidth)
    {
        Record("DrawCircleStroke", $"{Fmt(center)} r={F(radius)} {Fmt(color)} width={F(strokeWidth)}");
        _inner.DrawCircleStroke(center, radius, color, strokeWidth);
    }

    public void DrawRoundedRect(Rect rect, CornerRadius radius, Color fill)
    {
        Record("DrawRoundedRect", $"{Fmt(rect)}{Radius(radius)} {Fmt(fill)}");
        _inner.DrawRoundedRect(rect, radius, fill);
    }

    public void DrawRoundedRectStroke(Rect rect, CornerRadius radius, Color color, float strokeWidth)
    {
        Record("DrawRoundedRectStroke", $"{Fmt(rect)}{Radius(radius)} {Fmt(color)} width={F(strokeWidth)}");
        _inner.DrawRoundedRectStroke(rect, radius, color, strokeWidth);
    }

    public void DrawText(string text, Point position, Color color, float fontSize)
    {
        Record("DrawText", $"{Quoted(text)} {Fmt(position)} size={F(fontSize)} {Fmt(color)}");
        _inner.DrawText(text, position, color, fontSize);
    }

    public void DrawText(string text, Point position, Color color, float fontSize, Color halo, float haloWidth)
    {
        Record("DrawText", $"{Quoted(text)} {Fmt(position)} size={F(fontSize)} {Fmt(color)} halo={Fmt(halo)} width={F(haloWidth)}");
        _inner.DrawText(text, position, color, fontSize, halo, haloWidth);
    }

    // Not recorded: measuring draws nothing.
    public float MeasureText(string text, float fontSize) => _inner.MeasureText(text, fontSize);

    public void DrawImage(IImageSource source, Rect destRect, Rect sourceRect, ImageSampling sampling = ImageSampling.Default)
    {
        Record("DrawImage",
            $"{Fmt(destRect)} source={Fmt(sourceRect)} sampling={sampling} intrinsic={F(source.IntrinsicSize.Width)}x{F(source.IntrinsicSize.Height)}"
            + (source is IPixelImageSource frames ? $" version={frames.Version}" : "")
            + Frame(source)
            + (source.IsLoaded ? "" : " (not loaded)"));
        _inner.DrawImage(source, destRect, sourceRect, sampling);
    }

    public void FillPolygon(ReadOnlySpan<Point> points, Color fill)
    {
        Record("FillPolygon", $"{Points(points)} {Fmt(fill)}");
        _inner.FillPolygon(points, fill);
    }

    public void DrawPolyline(ReadOnlySpan<Point> points, Color color, float strokeWidth)
    {
        Record("DrawPolyline", $"{Points(points)} {Fmt(color)} width={F(strokeWidth)}");
        _inner.DrawPolyline(points, color, strokeWidth);
    }

    public void PushClip(Rect rect)
    {
        Record("PushClip", Fmt(rect));
        _inner.PushClip(rect);
    }

    public void PushTransform(System.Numerics.Matrix3x2 m)
    {
        Record("PushTransform", $"[{F(m.M11)},{F(m.M12)},{F(m.M21)},{F(m.M22)},{F(m.M31)},{F(m.M32)}]");
        _inner.PushTransform(m);
    }

    public void Pop()
    {
        Record("Pop", "");
        _inner.Pop();
    }

    // Not recorded: it runs after every canvas callback, and a balanced callback (the
    // usual case) gets nothing from it — logging it would add a line to every canvas.
    public void PopAll() => _inner.PopAll();

    public float DrawTextLine(string text, Point origin, ResolvedInheritedStyle style, IReadOnlyList<TextSpan>? spans = null)
    {
        Record("DrawTextLine", $"{Quoted(text)} {Fmt(origin)} size={F(style.FontSize)} {Fmt(style.TextColor)} spans={spans?.Count ?? 0}");
        return _inner.DrawTextLine(text, origin, style, spans);
    }

    public void FillPath(CanvasPath path, Color fill)
    {
        Record("FillPath", $"{PathText(path)} {Fmt(fill)}");
        _inner.FillPath(path, fill);
    }

    public void FillPath(CanvasPath path, Gradient fill, Rect? box = null)
    {
        Record("FillPath", $"{PathText(path)} {GradientText(fill)}" + (box is { } b ? $" box={Fmt(b)}" : ""));
        _inner.FillPath(path, fill, box);
    }

    public void StrokePath(CanvasPath path, Color color, in StrokeStyle stroke)
    {
        Record("StrokePath", $"{PathText(path)} {Fmt(color)} {StrokeText(stroke)}");
        _inner.StrokePath(path, color, stroke);
    }

    public void DrawLine(Point from, Point to, Color color, in StrokeStyle stroke)
    {
        Record("DrawLine", $"{Fmt(from)}->{Fmt(to)} {Fmt(color)} {StrokeText(stroke)}");
        _inner.DrawLine(from, to, color, stroke);
    }

    public void FillRect(Rect rect, Gradient fill)
    {
        Record("FillRect", $"{Fmt(rect)} {GradientText(fill)}");
        _inner.FillRect(rect, fill);
    }

    /// <summary>A path's commands in SVG's letters, its fill rule first when it is not the
    /// default: <c>[evenodd] M (0,0) L (10,0) C (…) (…) (…) A rx=4 ry=4 rot=0 large cw (…) Z</c>.</summary>
    internal static string PathText(CanvasPath path)
    {
        var text = new System.Text.StringBuilder();
        if (path.FillRule == PathFillRule.EvenOdd) text.Append("[evenodd]");
        var points = path.Points;
        var arcs = path.Arcs;
        int pi = 0, ai = 0;
        foreach (var verb in path.Verbs)
        {
            if (text.Length > 0) text.Append(' ');
            switch (verb)
            {
                case PathVerb.Move: text.Append("M ").Append(Fmt(points[pi++])); break;
                case PathVerb.Line: text.Append("L ").Append(Fmt(points[pi++])); break;
                case PathVerb.Quad:
                    text.Append("Q ").Append(Fmt(points[pi])).Append(' ').Append(Fmt(points[pi + 1]));
                    pi += 2;
                    break;
                case PathVerb.Cubic:
                    text.Append("C ").Append(Fmt(points[pi])).Append(' ').Append(Fmt(points[pi + 1]))
                        .Append(' ').Append(Fmt(points[pi + 2]));
                    pi += 3;
                    break;
                case PathVerb.Arc:
                {
                    var arc = arcs[ai++];
                    text.Append($"A rx={F(arc.RadiusX)} ry={F(arc.RadiusY)} rot={F(arc.RotationDegrees)} ")
                        .Append(arc.LargeArc ? "large " : "small ").Append(arc.Clockwise ? "cw " : "ccw ")
                        .Append(Fmt(points[pi++]));
                    break;
                }
                case PathVerb.Close: text.Append('Z'); break;
            }
        }
        return text.Length == 0 ? "(empty)" : text.ToString();
    }

    private static string GradientText(Gradient gradient)
    {
        var stops = string.Join(", ", gradient.Stops.Select(s => $"{F(s.Offset)}:{Fmt(s.Color)}"));
        return $"{gradient.Kind} angle={F(gradient.AngleDegrees)} [{stops}]";
    }

    private static string StrokeText(in StrokeStyle stroke)
    {
        var text = $"width={F(stroke.Width)}";
        if (stroke.Cap != LineCap.Butt) text += $" cap={stroke.Cap}";
        if (stroke.Join != LineJoin.Miter) text += $" join={stroke.Join}";
        if (stroke.MiterLimit != 4f) text += $" miter={F(stroke.MiterLimit)}";
        if (stroke.Dashes is { } dashes)
            text += $" dashes=[{string.Join(",", dashes.Select(F))}]" + (stroke.DashOffset != 0 ? $" offset={F(stroke.DashOffset)}" : "");
        return text;
    }

    private static string Points(ReadOnlySpan<Point> points)
    {
        var parts = new string[points.Length];
        for (int i = 0; i < points.Length; i++) parts[i] = Fmt(points[i]);
        return string.Join(" ", parts);
    }
}
