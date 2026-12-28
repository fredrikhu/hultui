using HultUI.Core.Primitives;
using HultUI.Core.Rendering;

namespace HultUI.Charts;

/// <summary>Draws a series' marker, centred on a point.</summary>
internal static class Markers
{
    public static void Draw(ICanvasDrawingContext c, MarkerShape shape, Point at, float size, Color color)
    {
        float r = size / 2;
        switch (shape)
        {
            case MarkerShape.Circle:
                c.DrawCircle(at, r, color);
                break;
            case MarkerShape.Square:
                c.DrawRect(new Rect(at.X - r * 0.9f, at.Y - r * 0.9f, r * 1.8f, r * 1.8f), color);
                break;
            case MarkerShape.Diamond:
                c.FillPolygon([new(at.X, at.Y - r * 1.15f), new(at.X + r * 1.15f, at.Y), new(at.X, at.Y + r * 1.15f), new(at.X - r * 1.15f, at.Y)], color);
                break;
            case MarkerShape.Triangle:
                c.FillPolygon([new(at.X, at.Y - r * 1.1f), new(at.X + r * 1.1f, at.Y + r * 0.85f), new(at.X - r * 1.1f, at.Y + r * 0.85f)], color);
                break;
            case MarkerShape.TriangleDown:
                c.FillPolygon([new(at.X, at.Y + r * 1.1f), new(at.X + r * 1.1f, at.Y - r * 0.85f), new(at.X - r * 1.1f, at.Y - r * 0.85f)], color);
                break;
            case MarkerShape.Cross:
                c.DrawLine(new(at.X - r, at.Y - r), new(at.X + r, at.Y + r), color, Math.Max(1.5f, size / 4));
                c.DrawLine(new(at.X - r, at.Y + r), new(at.X + r, at.Y - r), color, Math.Max(1.5f, size / 4));
                break;
            case MarkerShape.Plus:
                c.DrawLine(new(at.X - r * 1.1f, at.Y), new(at.X + r * 1.1f, at.Y), color, Math.Max(1.5f, size / 4));
                c.DrawLine(new(at.X, at.Y - r * 1.1f), new(at.X, at.Y + r * 1.1f), color, Math.Max(1.5f, size / 4));
                break;
            default:
                c.DrawCircleStroke(at, r * 0.85f, color, Math.Max(1.5f, size / 4));
                break;
        }
    }
}
