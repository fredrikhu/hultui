using HultUI.Core.Events;
using HultUI.Core.Primitives;
using HultUI.Core.Rendering;

namespace PenSample;

/// <summary>A point of a stroke: where, and how wide the line is there.</summary>
public readonly record struct InkPoint(Point At, float Width);

/// <summary>A line drawn in one go.</summary>
public sealed class Stroke(Color color)
{
    public Color Color { get; } = color;
    public List<InkPoint> Points { get; } = [];

    /// <summary>Whether the line runs under a round eraser.</summary>
    public bool Touches(Point at, float radius)
    {
        for (int i = 0; i < Points.Count; i++)
        {
            var a = Points[Math.Max(0, i - 1)];
            var b = Points[i];
            if (Distance(at, a.At, b.At) <= radius + b.Width / 2) return true;
        }
        return false;
    }

    private static float Distance(Point p, Point a, Point b)
    {
        float dx = b.X - a.X, dy = b.Y - a.Y, length = dx * dx + dy * dy;
        float t = length == 0 ? 0 : Math.Clamp(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / length, 0, 1);
        float x = p.X - a.X - t * dx, y = p.Y - a.Y - t * dy;
        return MathF.Sqrt(x * x + y * y);
    }

    public void Draw(ICanvasDrawingContext ctx)
    {
        for (int i = 0; i < Points.Count; i++)
        {
            var (at, width) = Points[i];
            ctx.DrawCircle(at, width / 2, Color);
            if (i == 0) continue;
            // From the last point's width to this one's.
            var from = Points[i - 1];
            float dx = at.X - from.At.X, dy = at.Y - from.At.Y, length = MathF.Sqrt(dx * dx + dy * dy);
            if (length < 0.01f) continue;
            (dx, dy) = (dx / length / 2, dy / length / 2);
            ctx.FillPolygon([
                new(from.At.X - dy * from.Width, from.At.Y + dx * from.Width), new(at.X - dy * width, at.Y + dx * width),
                new(at.X + dy * width, at.Y - dx * width), new(from.At.X + dy * from.Width, from.At.Y - dx * from.Width)], Color);
        }
    }
}

/// <summary>What is drawn, and the stroke under the pointer.</summary>
public sealed class Drawing
{
    public const float EraserRadius = 10;

    private readonly List<Stroke> _strokes = [];
    private Stroke? _current;

    public IReadOnlyList<Stroke> Strokes => _strokes;

    /// <summary>The widest the line gets.</summary>
    public float Width { get; set; } = 12;
    public Color Color { get; set; } = Color.FromHex("#1D4ED8");

    /// <summary>How wide the line is for how hard the pen presses. A mouse and a finger press half.</summary>
    public float WidthOf(PenState? pen) => Math.Max(0.5f, Width * (pen?.Pressure ?? 0.5f));

    public void Begin(Point at, PenState? pen)
    {
        if (pen is { IsEraser: true })
        {
            Erase(at);
            return;
        }
        _strokes.Add(_current = new Stroke(Color));
        _current.Points.Add(new InkPoint(at, WidthOf(pen)));
    }

    public void Move(Point at, PenState? pen)
    {
        if (pen is { IsEraser: true }) Erase(at);
        else _current?.Points.Add(new InkPoint(at, WidthOf(pen)));
    }

    public void End() => _current = null;

    /// <summary>The system took the pointer: what it was drawing was not meant.</summary>
    public void Cancel()
    {
        if (_current is not null) _strokes.Remove(_current);
        _current = null;
    }

    public void Undo()
    {
        if (_strokes.Count > 0) _strokes.RemoveAt(_strokes.Count - 1);
    }

    public void Clear() => _strokes.Clear();

    private void Erase(Point at) => _strokes.RemoveAll(s => s.Touches(at, EraserRadius));
}
