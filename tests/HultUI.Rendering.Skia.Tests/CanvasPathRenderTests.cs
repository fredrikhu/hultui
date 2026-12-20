using HultUI.Core.Primitives;
using HultUI.Core.Rendering;
using HultUI.Testing;
using SkiaSharp;
using Xunit;

namespace HultUI.Rendering.Skia.Tests;

/// <summary>
/// A canvas's paths, styled lines and gradient fills as the Skia renderer draws them: where they
/// land, what they cover, the native copy a path keeps between frames, and what that costs.
/// Coverage of red on white is read off the green channel: 255 fully red, 0 untouched.
/// </summary>
public class CanvasPathRenderTests
{
    private sealed class Frame : IDisposable
    {
        private readonly SkiaRasterRenderSurface _surface = new();
        private readonly float _scale;
        private byte[]? _pixels;
        private int _rowBytes;

        public Frame(int size = 100, float scale = 1f)
        {
            _scale = scale;
            int px = (int)(size * scale);
            _surface.Resize(px, px, scale);
            Size = size;
        }

        public int Size { get; }

        public void Draw(Action<ICanvasDrawingContext> draw, Rect? canvas = null)
        {
            var ctx = _surface.RenderContext;
            ctx.BeginFrame(Size, Size, _scale, Color.White);
            var c = ctx.CreateCanvasContext(canvas ?? new Rect(0, 0, Size, Size));
            draw(c);
            c.PopAll();
            ctx.EndFrame();
            _surface.Present();
            _pixels = _surface.ReadPixels(out _, out _, out _rowBytes);
        }

        public SkiaRenderContext Context => (SkiaRenderContext)_surface.RenderContext;

        /// <summary>Coverage at a point in layout units (RGBA: green is byte 1).</summary>
        public int At(float x, float y) => 255 - Byte(x, y, 1);

        /// <summary>Coverage at a device pixel.</summary>
        public int AtPixel(int x, int y) => 255 - _pixels![y * _rowBytes + x * 4 + 1];

        public (int R, int G, int B) Rgb(float x, float y) => (Byte(x, y, 0), Byte(x, y, 1), Byte(x, y, 2));

        private int Byte(float x, float y, int channel) =>
            _pixels![(int)(y * _scale) * _rowBytes + (int)(x * _scale) * 4 + channel];

        public void Dispose() => _surface.Dispose();
    }

    private static CanvasPath Triangle(float dx = 0) =>
        new CanvasPath().AddPolyline([new(10 + dx, 10), new(50 + dx, 30), new(10 + dx, 50)], close: true);

    // ── Fills ───────────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(1f)]
    [InlineData(1.5f)]
    public void AFilledPath_CoversItsInside_AtTheCanvassPlace(float scale)
    {
        using var frame = new Frame(100, scale);
        frame.Draw(c => c.FillPath(Triangle(), Color.Red), new Rect(30, 20, 60, 60));

        Assert.Equal(255, frame.At(30 + 15, 20 + 30));   // inside, by the flat side, moved by the canvas
        Assert.Equal(0, frame.At(15, 30));               // where it would be with no offset
        Assert.Equal(0, frame.At(30 + 45, 20 + 15));     // beside the slope
    }

    [Theory]
    [InlineData(PathFillRule.NonZero, 255)]
    [InlineData(PathFillRule.EvenOdd, 0)]
    public void ASquareInASquare_IsFilledOrAHole_ByTheFillRule(PathFillRule rule, int middle)
    {
        using var frame = new Frame();
        var path = new CanvasPath { FillRule = rule }.AddRect(new Rect(10, 10, 80, 80)).AddRect(new Rect(30, 30, 40, 40));
        frame.Draw(c => c.FillPath(path, Color.Red));

        Assert.Equal(255, frame.At(20, 20));
        Assert.Equal(middle, frame.At(50, 50));
    }

    [Fact]
    public void AnEvenOddPath_LeavesThePooledBuilderFillingByTheDefaultRule()
    {
        // A pentagram's middle is wound twice: filled by the default rule, a hole by even-odd. The
        // polygon is built in the same pooled builder the path was, straight after it.
        Point[] star = new Point[5];
        for (int i = 0; i < 5; i++)
        {
            double a = -Math.PI / 2 + i * 4 * Math.PI / 5;
            star[i] = new Point(50 + 40 * (float)Math.Cos(a), 50 + 40 * (float)Math.Sin(a));
        }
        using var frame = new Frame();
        var evenOdd = new CanvasPath { FillRule = PathFillRule.EvenOdd }.AddRect(new Rect(0, 0, 4, 4));
        frame.Draw(c =>
        {
            c.FillPath(evenOdd, Color.Red);
            c.FillPolygon(star, Color.Red);
        });

        Assert.Equal(255, frame.At(50, 50));
    }

    // ── The kept native copy ────────────────────────────────────────────────────────────

    [Fact]
    public void APathDrawnTwiceUnchanged_KeepsANativeCopy_AndAChangedOneIsDrawnAfresh()
    {
        using var frame = new Frame();
        var path = Triangle();

        frame.Draw(c => c.FillPath(path, Color.Red));
        Assert.Null(path.RendererCopy);                  // once: nothing kept, it may change again

        frame.Draw(c => c.FillPath(path, Color.Red));
        var kept = Assert.IsType<SKPath>(path.RendererCopy);
        Assert.Equal(path.Version, path.RendererCopyVersion);

        frame.Draw(c => c.FillPath(path, Color.Red));
        Assert.Same(kept, path.RendererCopy);            // reused, not remade
        Assert.Equal(255, frame.At(20, 30));

        path.Clear();
        path.AddRect(new Rect(60, 60, 30, 30));
        frame.Draw(c => c.FillPath(path, Color.Red));
        Assert.Equal(0, frame.At(20, 30));               // the stale copy was not drawn
        Assert.Equal(255, frame.At(75, 75));
    }

    /// <summary>A diagram's edges are retained paths drawn every frame: once each has its native
    /// copy, drawing them allocates nothing.</summary>
    [Fact]
    public void ARetainedPathDrawnAThousandTimes_AllocatesNothing()
    {
        using var surface = new SkiaRasterRenderSurface();
        surface.Resize(100, 100, 1f);
        var ctx = surface.RenderContext;
        var path = new CanvasPath().MoveTo(new(0, 0)).CubicTo(new(30, 80), new(70, -20), new(100, 60));
        var stroke = new StrokeStyle(2) { Cap = LineCap.Round };

        void Draw()
        {
            ctx.BeginFrame(100, 100, 1f, Color.White);
            var c = ctx.CreateCanvasContext(new Rect(0, 0, 100, 100));
            for (int i = 0; i < 1000; i++) c.StrokePath(path, Color.Blue, stroke);
            ctx.EndFrame();
        }

        Draw();
        Draw();
        long bytes = Allocations.Least(Draw);
        Assert.True(bytes < 1000, $"drawing a retained path 1,000 times allocated {bytes} B");
    }

    /// <summary>A path that changes before every draw is built in the pooled builder each time and
    /// keeps nothing, so a chart rebuilding a series each frame allocates nothing once warm.</summary>
    [Fact]
    public void APathRebuiltEveryFrame_AllocatesNothingOnceWarm()
    {
        using var surface = new SkiaRasterRenderSurface();
        surface.Resize(100, 100, 1f);
        var ctx = surface.RenderContext;
        var path = new CanvasPath();
        var dashed = StrokeStyle.Dashed(1, 4, 2);
        float phase = 0;

        void Draw()
        {
            phase += 1;
            path.Clear();
            path.MoveTo(new(0, 50));
            for (int x = 5; x <= 100; x += 5) path.LineTo(new(x, 50 + 20 * MathF.Sin((x + phase) / 10f)));
            path.LineTo(new(100, 100)).LineTo(new(0, 100)).Close();
            ctx.BeginFrame(100, 100, 1f, Color.White);
            var c = ctx.CreateCanvasContext(new Rect(0, 0, 100, 100));
            c.FillPath(path, Color.Red);
            c.StrokePath(path, Color.Blue, dashed);
            ctx.EndFrame();
        }

        Draw();
        Draw();
        double perFrame = Allocations.PerCall(50, Draw);
        Assert.True(perFrame < 1, $"a path rebuilt every frame allocated {perFrame:0.#} B per frame");
        Assert.Null(path.RendererCopy);
    }

    // ── Strokes ─────────────────────────────────────────────────────────────────────────

    [Fact]
    public void ADashedLine_DrawsItsOnLengths_AndSkipsItsOffOnes()
    {
        using var frame = new Frame();
        var path = new CanvasPath().MoveTo(new(0, 20)).LineTo(new(100, 20));
        frame.Draw(c => c.StrokePath(path, Color.Red, StrokeStyle.Dashed(4, 10, 10)));

        Assert.Equal(255, frame.At(5, 20));
        Assert.Equal(0, frame.At(15, 20));
        Assert.Equal(255, frame.At(25, 20));
    }

    [Fact]
    public void ADashOffset_StartsTheLineIntoItsPattern()
    {
        using var frame = new Frame();
        var path = new CanvasPath().MoveTo(new(0, 20)).LineTo(new(100, 20));
        frame.Draw(c => c.StrokePath(path, Color.Red, StrokeStyle.Dashed(4, 10, 10) with { DashOffset = 10 }));

        Assert.Equal(0, frame.At(5, 20));                // starts in the gap
        Assert.Equal(255, frame.At(15, 20));
    }

    [Fact]
    public void ADottedLine_IsRoundDotsAWidthApart()
    {
        using var frame = new Frame();
        var path = new CanvasPath().MoveTo(new(10, 20)).LineTo(new(90, 20));
        frame.Draw(c => c.StrokePath(path, Color.Red, StrokeStyle.Dotted(6)));

        Assert.Equal(255, frame.At(22, 20));             // a dot's middle: one every 12
        Assert.Equal(0, frame.At(16, 20));               // between two
        Assert.Equal(0, frame.At(22, 24));               // a dot is 6 across, not a band
    }

    [Theory]
    [InlineData(LineCap.Butt, false)]
    [InlineData(LineCap.Square, true)]
    [InlineData(LineCap.Round, true)]
    public void ACap_ReachesPastTheEnd_OrNot(LineCap cap, bool past)
    {
        using var frame = new Frame();
        var path = new CanvasPath().MoveTo(new(20, 20)).LineTo(new(60, 20));
        frame.Draw(c => c.StrokePath(path, Color.Red, new StrokeStyle(8) { Cap = cap }));

        Assert.Equal(past ? 255 : 0, frame.At(62, 20));
        // Only a square cap fills the end's corners.
        Assert.Equal(cap == LineCap.Square ? 255 : 0, frame.At(63, 23));
    }

    [Fact]
    public void AZeroWidthOrTransparentStroke_DrawsNothing()
    {
        using var frame = new Frame();
        var path = new CanvasPath().MoveTo(new(0, 20)).LineTo(new(100, 20));
        frame.Draw(c =>
        {
            c.StrokePath(path, Color.Red, new StrokeStyle(0));
            c.StrokePath(path, Color.Transparent, new StrokeStyle(4));
            c.DrawLine(new Point(0, 20), new Point(100, 20), Color.Red, new StrokeStyle(0));
        });

        Assert.Equal(0, frame.At(50, 20));
    }

    [Fact]
    public void EqualDashPatterns_InDifferentArrays_ShareOneEffect()
    {
        using var frame = new Frame();
        var path = new CanvasPath().MoveTo(new(0, 20)).LineTo(new(100, 20));
        frame.Draw(c =>
        {
            c.StrokePath(path, Color.Red, StrokeStyle.Dashed(1, 3, 2));
            c.StrokePath(path, Color.Red, StrokeStyle.Dashed(2, 3, 2));
            c.DrawLine(new Point(0, 40), new Point(100, 40), Color.Red, StrokeStyle.Dashed(1, 3, 2));
        });
        Assert.Equal(1, frame.Context.CachedDashPatternCount);
    }

    [Theory]
    [InlineData(new[] { 10f, -1f })]    // a negative length
    [InlineData(new[] { 0f, 0f })]      // nothing to draw or skip
    public void APatternSvgDrawsSolid_DrawsSolid(float[] dashes)
    {
        using var frame = new Frame();
        var path = new CanvasPath().MoveTo(new(0, 20)).LineTo(new(100, 20));
        frame.Draw(c => c.StrokePath(path, Color.Red, new StrokeStyle(4) { Dashes = dashes }));
        for (int x = 5; x < 100; x += 10) Assert.Equal(255, frame.At(x, 20));
    }

    [Fact]
    public void AnOddPattern_IsRepeatedToMakeItEven()
    {
        // [10] is SVG's 10 on, 10 off.
        using var frame = new Frame();
        var path = new CanvasPath().MoveTo(new(0, 20)).LineTo(new(100, 20));
        frame.Draw(c => c.StrokePath(path, Color.Red, new StrokeStyle(4) { Dashes = [10f] }));
        Assert.Equal(255, frame.At(5, 20));
        Assert.Equal(0, frame.At(15, 20));
    }

    // ── Styled lines and snapping ───────────────────────────────────────────────────────

    [Fact]
    public void AStyledHorizontalLine_LandsOnWholeDevicePixels_AndThePlainLineDoesNot()
    {
        // At 1.5 a 1-wide line at y = 10.3 straddles device rows. The styled line snaps as a
        // border does: two rows fully covered, nothing either side.
        using var frame = new Frame(60, 1.5f);
        frame.Draw(c => c.DrawLine(new Point(0, 10.3f), new Point(60, 10.3f), Color.Red, new StrokeStyle(1)));
        AssertWholeRows(frame, column: 45, expectRows: 2);

        frame.Draw(c => c.DrawLine(new Point(0, 10.3f), new Point(60, 10.3f), Color.Red, 1f));
        Assert.True(PartialRows(frame, column: 45) > 0, "the plain canvas line is not snapped");
    }

    [Fact]
    public void AStyledLineUnderAZoom_KeepsItsCoordinates()
    {
        // Snapped before a 2× zoom, the band would land on whole pixels of a grid it is not on.
        using var frame = new Frame(60, 1.5f);
        frame.Draw(c =>
        {
            c.PushTransform(System.Numerics.Matrix3x2.CreateScale(2f));
            c.DrawLine(new Point(0, 10.3f), new Point(30, 10.3f), Color.Red, new StrokeStyle(1));
            c.Pop();
        });
        Assert.True(PartialRows(frame, column: 45) > 0, "a zoomed line keeps its coordinates");
    }

    private static void AssertWholeRows(Frame frame, int column, int expectRows)
    {
        int full = 0;
        for (int y = 0; y < frame.Size * 1.5f; y++)
        {
            int v = frame.AtPixel(column, y);
            Assert.True(v is 0 or 255, $"row {y} is partly covered ({v})");
            if (v == 255) full++;
        }
        Assert.Equal(expectRows, full);
    }

    private static int PartialRows(Frame frame, int column)
    {
        int partial = 0;
        for (int y = 0; y < frame.Size * 1.5f; y++)
        {
            int v = frame.AtPixel(column, y);
            if (v is > 8 and < 247) partial++;
        }
        return partial;
    }

    // ── Gradients ───────────────────────────────────────────────────────────────────────

    [Fact]
    public void AGradientFilledPath_SpansItsOwnBounds_WhereverItIs()
    {
        // Two squares of one size: a horizontal gradient runs red to blue across each.
        using var frame = new Frame();
        var gradient = Gradient.Horizontal(Color.Red, Color.Blue);
        var left = new CanvasPath().AddRect(new Rect(10, 10, 30, 30));
        var right = new CanvasPath().AddRect(new Rect(60, 10, 30, 30));
        frame.Draw(c =>
        {
            c.FillPath(left, gradient);
            c.FillPath(right, gradient);
        });

        foreach (float x0 in new[] { 10f, 60f })
        {
            var start = frame.Rgb(x0 + 1, 25);
            var end = frame.Rgb(x0 + 29, 25);
            Assert.True(start.R > 230 && start.B < 25, $"red at the left of the square at {x0}: {start}");
            Assert.True(end.B > 230 && end.R < 25, $"blue at the right of the square at {x0}: {end}");
        }
    }

    [Fact]
    public void AGradientFilledPath_CanSpanABoxOfItsOwn()
    {
        // A box twice the path's width: the path is the box's left half, red to purple.
        using var frame = new Frame();
        var path = new CanvasPath().AddRect(new Rect(10, 10, 40, 30));
        frame.Draw(c => c.FillPath(path, Gradient.Horizontal(Color.Red, Color.Blue), new Rect(10, 10, 80, 30)));

        var end = frame.Rgb(49, 25);
        Assert.True(end.R is > 100 and < 160 && end.B is > 100 and < 160, $"halfway at the path's right edge: {end}");
        Assert.Equal((255, 255, 255), frame.Rgb(70, 25));     // the box is not filled, only the path
    }

    [Fact]
    public void AGradientFilledRect_SpansItself_WhereverItIs()
    {
        using var frame = new Frame();
        var gradient = Gradient.Vertical(Color.Red, Color.Blue);
        frame.Draw(c =>
        {
            c.FillRect(new Rect(10, 10, 30, 80), gradient);
            c.FillRect(new Rect(60, 20, 30, 80), gradient);
        }, new Rect(0, 0, 100, 100));

        foreach (var (x, y0) in new[] { (25f, 10f), (75f, 20f) })
        {
            var top = frame.Rgb(x, y0 + 1);
            var bottom = frame.Rgb(x, Math.Min(99, y0 + 79));
            Assert.True(top.R > 230 && top.B < 25, $"red at the top of the bar at {x}: {top}");
            Assert.True(bottom.B > 200 && bottom.R < 55, $"blue at the bottom of the bar at {x}: {bottom}");
        }
    }
}
