using HultUI.Core.Builders;
using HultUI.Core.Primitives;
using HultUI.Core.Rendering;
using Xunit;

namespace HultUI.Headless.Tests;

/// <summary>
/// Canvas paths, strokes and gradient fills (docs/design/CANVAS-PATHS.md §4), pinned as golden
/// images at scale 1 and 1.5: a cubic, the four arcs between two points, both fill rules on a
/// self-crossing star, each cap and join at width 8, dashes with and without an offset, dots, and
/// a linear and a radial path fill. Baselines are in <c>Golden/</c>;
/// <c>HULTUI_UPDATE_GOLDENS=1</c> rewrites them. Also: what the headless recorder logs for them.
/// </summary>
public sealed class CanvasPathGoldenTests
{
    private const float W = 440, H = 330;

    private static readonly Color Ink = new(32, 36, 48);
    private static readonly Color Accent = new(36, 99, 235);
    private static readonly Color Warm = new(220, 80, 40);
    private static readonly Color Guide = new(200, 204, 212);

    // Kept, as an app keeps its styles: Dashes is not copied.
    private static readonly StrokeStyle Dashed = StrokeStyle.Dashed(3, 12, 6);
    private static readonly StrokeStyle DashedOffset = StrokeStyle.Dashed(3, 12, 6) with { DashOffset = 9 };
    private static readonly StrokeStyle Dotted = StrokeStyle.Dotted(4);

    private static void Scene(ICanvasDrawingContext c)
    {
        c.DrawRect(new Rect(0, 0, W, H), Color.White);

        // A cubic, with its control polygon.
        var cubic = new CanvasPath().MoveTo(new(16, 70)).CubicTo(new(40, 10), new(90, 110), new(120, 30));
        c.DrawPolyline([new(16, 70), new(40, 10), new(90, 110), new(120, 30)], Guide, 1);
        c.StrokePath(cubic, Ink, new StrokeStyle(3) { Cap = LineCap.Round });

        // The four arcs from one point to another, radius 26.
        for (int i = 0; i < 4; i++)
        {
            bool large = i >= 2, clockwise = i % 2 == 1;
            float x = 160 + i * 70;
            var arc = new CanvasPath().MoveTo(new(x, 40)).ArcTo(new(x + 26, 66), 26, 26, 0, large, clockwise);
            c.StrokePath(arc, large ? Warm : Accent, new StrokeStyle(3));
            c.DrawCircle(new Point(x, 40), 2.5f, Ink);
            c.DrawCircle(new Point(x + 26, 66), 2.5f, Ink);
        }

        // Both fill rules on a self-crossing star.
        for (int r = 0; r < 2; r++)
        {
            var star = new CanvasPath { FillRule = r == 0 ? PathFillRule.NonZero : PathFillRule.EvenOdd };
            float cx = 60 + r * 110, cy = 150;
            for (int i = 0; i < 5; i++)
            {
                double a = -Math.PI / 2 + i * 4 * Math.PI / 5;
                var p = new Point(cx + 42 * (float)Math.Cos(a), cy + 42 * (float)Math.Sin(a));
                if (i == 0) star.MoveTo(p); else star.LineTo(p);
            }
            star.Close();
            c.FillPath(star, Accent);
            c.StrokePath(star, Ink, new StrokeStyle(1.5f) { Join = LineJoin.Round });
        }

        // Caps at width 8, over a guide at their end points.
        c.DrawLine(new Point(290, 112), new Point(290, 180), Guide, 1);
        c.DrawLine(new Point(410, 112), new Point(410, 180), Guide, 1);
        LineCap[] caps = [LineCap.Butt, LineCap.Round, LineCap.Square];
        for (int i = 0; i < caps.Length; i++)
        {
            var line = new CanvasPath().MoveTo(new(290, 122 + i * 24)).LineTo(new(410, 122 + i * 24));
            c.StrokePath(line, Ink, new StrokeStyle(8) { Cap = caps[i] });
        }

        // Joins at width 8, a sharp bend each.
        LineJoin[] joins = [LineJoin.Miter, LineJoin.Round, LineJoin.Bevel];
        for (int i = 0; i < joins.Length; i++)
        {
            float x = 24 + i * 70;
            var bend = new CanvasPath().AddPolyline([new(x, 260), new(x + 22, 210), new(x + 44, 260)]);
            c.StrokePath(bend, Warm, new StrokeStyle(8) { Join = joins[i] });
        }

        // Dashes, with and without an offset, and dots; the styled line snaps, the path does not.
        c.DrawLine(new Point(230, 206), new Point(420, 206), Ink, Dashed);
        c.DrawLine(new Point(230, 222), new Point(420, 222), Ink, DashedOffset);
        c.StrokePath(new CanvasPath().MoveTo(new(230, 238)).LineTo(new(420, 238)), Accent, Dotted);
        var wave = new CanvasPath().MoveTo(new(230, 262)).CubicTo(new(280, 236), new(340, 288), new(420, 258));
        c.StrokePath(wave, Warm, StrokeStyle.Dashed(2, 6, 4) with { Cap = LineCap.Round });

        // A linear fill on a rounded shape, a radial one on a circle, a gradient bar.
        var rounded = new CanvasPath().AddRoundedRect(new Rect(16, 280, 120, 40), new CornerRadius(12, 4, 12, 4));
        c.FillPath(rounded, Gradient.Horizontal(Accent, Warm));
        var circle = new CanvasPath().AddEllipse(new Rect(160, 278, 44, 44));
        c.FillPath(circle, Gradient.Radial(Color.White, Accent));
        c.FillRect(new Rect(230, 280, 190, 40), Gradient.Vertical(new Color(36, 99, 235, 200), new Color(36, 99, 235, 0)));
    }

    private static HeadlessSession Session(float scale)
    {
        var session = HeadlessSession.Create((int)W, (int)H, scale: scale, options: HeadlessOptions.Golden());
        session.Window.SetRoot(Canvas.New(Scene).Width(W).Height(H));
        session.PumpFrames(3);
        return session;
    }

    [Fact]
    public void Paths_AtScale1()
    {
        using var session = Session(1f);
        GoldenImage.Match(session.Window, "canvas-paths");
    }

    [Fact]
    public void Paths_AtScale1_5()
    {
        using var session = Session(1.5f);
        GoldenImage.Match(session.Window, "canvas-paths-1.5x");
    }

    [Fact]
    public void TheRecorder_LogsAPathsCommands_AndAStrokesStyle()
    {
        using var session = HeadlessSession.Create(200, 100, options: HeadlessOptions.DeterministicRecording());
        var path = new CanvasPath { FillRule = PathFillRule.EvenOdd }
            .MoveTo(new(0, 0)).LineTo(new(10, 0)).QuadTo(new(15, 5), new(10, 10))
            .CubicTo(new(5, 15), new(0, 15), new(0, 10)).ArcTo(new(0, 0), 5, 5, 0, false, true).Close();
        var dashes = new[] { 4f, 2f };
        session.Window.SetRoot(Canvas.New(c =>
        {
            c.FillPath(path, Color.Red);
            c.StrokePath(path, Color.Blue, new StrokeStyle(2) { Cap = LineCap.Round, Join = LineJoin.Bevel, Dashes = dashes, DashOffset = 1 });
            c.DrawLine(new Point(0, 50), new Point(100, 50), Color.Blue, new StrokeStyle(1));
            c.FillRect(new Rect(0, 60, 10, 10), Gradient.Horizontal(Color.Red, Color.Blue));
        }).Width(200f).Height(100f));
        session.PumpFrame();

        var log = session.Window.RenderLog;
        const string commands = "[evenodd] M (0,0) L (10,0) Q (15,5) (10,10) C (5,15) (0,15) (0,10) A rx=5 ry=5 rot=0 small cw (0,0) Z";
        Assert.Equal($"{commands} #FF0000", Assert.Single(log.Named("Canvas.FillPath")).Args);
        Assert.Equal($"{commands} #0000FF width=2 cap=Round join=Bevel dashes=[4,2] offset=1",
            Assert.Single(log.Named("Canvas.StrokePath")).Args);
        Assert.Equal("(0,50)->(100,50) #0000FF width=1", Assert.Single(log.Named("Canvas.DrawLine")).Args);
        Assert.StartsWith("(0,60 10x10) Linear angle=0 [0:", Assert.Single(log.Named("Canvas.FillRect")).Args);
    }
}
