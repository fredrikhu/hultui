using HultUI.Core.Primitives;
using HultUI.Core.Rendering;
using HultUI.Testing;
using Xunit;

namespace HultUI.Core.Tests.Rendering;

/// <summary>
/// A canvas path's own geometry: its tight bounds, what a fill covers by each rule, how far a
/// point is from the outline, its length and the point a fraction along it, and the subpath
/// rules it shares with SVG and Skia. The flattened copy these work on is cut within 0.25 units,
/// so curved answers are checked to that.
/// </summary>
public class CanvasPathTests
{
    private const float Flat = 0.3f;   // the flattening tolerance, with a little room

    private static void Near(float expected, float actual, float within, string what) =>
        Assert.True(MathF.Abs(expected - actual) <= within, $"{what}: expected {expected} ± {within}, got {actual}");

    private static void Near(Rect expected, Rect actual, float within)
    {
        Near(expected.X, actual.X, within, "left");
        Near(expected.Y, actual.Y, within, "top");
        Near(expected.Width, actual.Width, within, "width");
        Near(expected.Height, actual.Height, within, "height");
    }

    // ── Bounds ──────────────────────────────────────────────────────────────────────────

    [Fact]
    public void ACubicsBounds_AreItsExtremes_NotItsControlPoints()
    {
        // The controls sit at y = -10; the curve itself only reaches -7.5, at t = 0.5.
        var path = new CanvasPath().MoveTo(new(0, 0)).CubicTo(new(0, -10), new(10, -10), new(10, 0));
        Near(new Rect(0, -7.5f, 10, 7.5f), path.Bounds, 1e-4f);
    }

    [Fact]
    public void AQuadsBounds_AreItsExtreme()
    {
        // Control at y = 20: the curve's peak is half of it.
        var path = new CanvasPath().MoveTo(new(0, 0)).QuadTo(new(10, 20), new(20, 0));
        Near(new Rect(0, 0, 20, 10), path.Bounds, 1e-4f);
    }

    [Theory]
    [InlineData(true, -10f)]    // clockwise on screen from the left: over the top
    [InlineData(false, 0f)]     // anticlockwise: under the bottom
    public void AHalfCirclesBounds_FollowItsSweep(bool clockwise, float top)
    {
        var path = new CanvasPath().MoveTo(new(0, 0)).ArcTo(new(20, 0), 10, 10, 0, largeArc: false, clockwise);
        Near(new Rect(0, top, 20, 10), path.Bounds, 0.01f);
    }

    [Fact]
    public void ArcRadiiTooSmallToReach_AreScaledUpUntilTheyDo()
    {
        // From (0,0) to (100,0) a radius of 10 cannot reach: SVG scales it to 50, a half circle.
        var path = new CanvasPath().MoveTo(new(0, 0)).ArcTo(new(100, 0), 10, 10, 0, false, true);
        Near(new Rect(0, -50, 100, 50), path.Bounds, 0.05f);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void TheFourArcsBetweenTwoPoints_AreTheFourSvgPicks(bool largeArc, bool clockwise)
    {
        // Radius 10 from (0,0) to (10,10): the centres are (10,0) and (0,10). A small arc is a
        // quarter turn; a large one three quarters, and reaches 10 past the far side.
        var path = new CanvasPath().MoveTo(new(0, 0)).ArcTo(new(10, 10), 10, 10, 0, largeArc, clockwise);
        var expected = (largeArc, clockwise) switch
        {
            (false, false) => new Rect(0, 0, 10, 10),     // centre (10,0), round by the bottom left
            (false, true) => new Rect(0, 0, 10, 10),      // centre (0,10), round by the top right
            (true, false) => new Rect(-10, 0, 20, 20),    // centre (0,10), the long way: left and down
            (true, true) => new Rect(0, -10, 20, 20),     // centre (10,0), the long way: up and right
        };
        Near(expected, path.Bounds, 0.01f);
        Near(largeArc ? 3f * MathF.PI * 10f / 2f : MathF.PI * 10f / 2f, path.Length, 0.05f, "length");
    }

    [Fact]
    public void ARoundedRectsBounds_AreTheRect()
    {
        var path = new CanvasPath().AddRoundedRect(new Rect(5, 6, 40, 30), new CornerRadius(8));
        Near(new Rect(5, 6, 40, 30), path.Bounds, 1e-3f);
    }

    [Fact]
    public void AnEmptyPath_HasEmptyBounds_AndIsEmpty()
    {
        var path = new CanvasPath();
        Assert.True(path.IsEmpty);
        Assert.Equal(default, path.Bounds);
        Assert.Equal(0f, path.Length);
        Assert.Equal(default, path.PointAt(0.5f));
        Assert.Equal(float.PositiveInfinity, path.DistanceTo(new Point(1, 1)));
        Assert.False(path.Contains(new Point(0, 0)));
    }

    // ── Subpaths ────────────────────────────────────────────────────────────────────────

    [Fact]
    public void ASegmentInAnEmptyPath_StartsAtTheOrigin()
    {
        var path = new CanvasPath().LineTo(new(10, 10));
        Near(new Rect(0, 0, 10, 10), path.Bounds, 0f);
        Near(MathF.Sqrt(200), path.Length, 1e-4f, "length");
    }

    [Fact]
    public void ASegmentAfterAClose_StartsWhereTheSubpathBegan()
    {
        var path = new CanvasPath().MoveTo(new(10, 10)).LineTo(new(20, 10)).Close().LineTo(new(10, 30));
        // The closed subpath (10,10)→(20,10) and back is 20 long; the new line from (10,10) down to (10,30) 20 more.
        Near(40f, path.Length, 1e-4f, "length");
        Near(new Rect(10, 10, 10, 20), path.Bounds, 0f);
    }

    [Fact]
    public void TwoMovesInARow_KeepTheSecond()
    {
        var path = new CanvasPath().MoveTo(new(0, 0)).MoveTo(new(50, 50)).LineTo(new(60, 50));
        Near(new Rect(50, 50, 10, 0), path.Bounds, 0f);
    }

    // ── Contains ────────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(PathFillRule.NonZero, true)]
    [InlineData(PathFillRule.EvenOdd, false)]
    public void ASquareInsideASquareDrawnTheSameWay_IsFilledByNonZero_AndAHoleByEvenOdd(PathFillRule rule, bool middleFilled)
    {
        var path = new CanvasPath { FillRule = rule }
            .AddRect(new Rect(0, 0, 100, 100))
            .AddRect(new Rect(25, 25, 50, 50));
        Assert.True(path.Contains(new Point(10, 10)));
        Assert.Equal(middleFilled, path.Contains(new Point(50, 50)));
        Assert.False(path.Contains(new Point(150, 50)));
    }

    [Theory]
    [InlineData(PathFillRule.NonZero, true)]
    [InlineData(PathFillRule.EvenOdd, false)]
    public void AStarsMiddle_IsInsideByNonZeroOnly(PathFillRule rule, bool middleFilled)
    {
        // A pentagram through its points in the order that crosses: the middle is wound twice.
        Span<Point> star = stackalloc Point[5];
        for (int i = 0; i < 5; i++)
        {
            double a = -Math.PI / 2 + i * 4 * Math.PI / 5;
            star[i] = new Point(50 + 40 * (float)Math.Cos(a), 50 + 40 * (float)Math.Sin(a));
        }
        var path = new CanvasPath { FillRule = rule }.AddPolyline(star, close: true);
        Assert.Equal(middleFilled, path.Contains(new Point(50, 50)));
        Assert.True(path.Contains(new Point(50, 14)), "a point of the star is inside by both rules");
    }

    [Fact]
    public void AnOpenSubpath_IsFilledAsIfClosed()
    {
        var path = new CanvasPath().AddPolyline([new(0, 0), new(100, 0), new(0, 100)]);
        Assert.True(path.Contains(new Point(20, 20)));
        Assert.False(path.Contains(new Point(80, 80)));
    }

    [Fact]
    public void AnEllipse_ContainsItsMiddle_AndNotTheCornersOfItsBox()
    {
        var path = new CanvasPath().AddEllipse(new Rect(0, 0, 100, 50));
        Assert.True(path.Contains(new Point(50, 25)));
        Assert.True(path.Contains(new Point(98, 25)));
        Assert.False(path.Contains(new Point(3, 3)));
        Assert.False(path.Contains(new Point(97, 47)));
    }

    // ── DistanceTo, Length, PointAt ─────────────────────────────────────────────────────

    [Fact]
    public void DistanceToALine_IsToItsNearestPoint()
    {
        var path = new CanvasPath().MoveTo(new(0, 0)).LineTo(new(100, 0));
        Near(5f, path.DistanceTo(new Point(50, 5)), 1e-4f, "beside it");
        Near(10f, path.DistanceTo(new Point(110, 0)), 1e-4f, "past its end");
    }

    [Fact]
    public void DistanceToACircle_IsToItsOutline_InsideAndOut()
    {
        var path = new CanvasPath().AddEllipse(new Rect(0, 0, 100, 100));
        Near(50f, path.DistanceTo(new Point(50, 50)), Flat, "from the middle");
        Near(10f, path.DistanceTo(new Point(110, 50)), Flat, "from outside");
    }

    [Fact]
    public void DistanceToAClosedPath_CountsItsClosingLine_AndToAnOpenOneDoesNot()
    {
        var open = new CanvasPath().AddPolyline([new(0, 0), new(100, 0), new(100, 100)]);
        var closed = new CanvasPath().AddPolyline([new(0, 0), new(100, 0), new(100, 100)], close: true);
        var nearTheDiagonal = new Point(40, 60);
        Assert.True(open.DistanceTo(nearTheDiagonal) > 30);
        Near(MathF.Sqrt(200), closed.DistanceTo(nearTheDiagonal), 1e-3f, "to the closing line");
    }

    [Fact]
    public void Lengths_OfLinesRectanglesAndCircles()
    {
        Near(5f, new CanvasPath().MoveTo(new(0, 0)).LineTo(new(3, 4)).Length, 1e-5f, "a line");
        Near(60f, new CanvasPath().AddRect(new Rect(0, 0, 10, 20)).Length, 1e-4f, "a rectangle, closed");
        Near(40f, new CanvasPath().AddPolyline([new(0, 0), new(10, 0), new(10, 20), new(0, 20)]).Length, 1e-4f, "the same, open");
        Near(2f * MathF.PI * 10f, new CanvasPath().AddEllipse(new Rect(0, 0, 20, 20)).Length, 0.05f, "a circle");
    }

    [Fact]
    public void PointAt_WalksTheOutline_AndClampsItsFraction()
    {
        var line = new CanvasPath().MoveTo(new(0, 0)).LineTo(new(100, 0));
        Assert.Equal(new Point(25, 0), line.PointAt(0.25f));
        Assert.Equal(new Point(0, 0), line.PointAt(-1f));
        Assert.Equal(new Point(100, 0), line.PointAt(2f));
        Assert.Equal(new Point(0, 0), line.PointAt(float.NaN));

        // Halfway round a closed square is its opposite corner.
        var square = new CanvasPath().AddRect(new Rect(0, 0, 10, 10));
        var half = square.PointAt(0.5f);
        Near(10f, half.X, 1e-4f, "x");
        Near(10f, half.Y, 1e-4f, "y");
    }

    [Fact]
    public void PointAt_SkipsTheJumpBetweenSubpaths()
    {
        var path = new CanvasPath()
            .MoveTo(new(0, 0)).LineTo(new(10, 0))
            .MoveTo(new(100, 0)).LineTo(new(110, 0));
        Near(20f, path.Length, 1e-5f, "length");
        Assert.Equal(new Point(105, 0), path.PointAt(0.75f));
    }

    [Fact]
    public void ArcsThatDrawNothingOrAStraightLine_AreMeasuredSo()
    {
        Near(0f, new CanvasPath().MoveTo(new(5, 5)).ArcTo(new(5, 5), 10, 10, 0, false, true).Length, 0f,
            "an arc ending where it starts");
        Near(50f, new CanvasPath().MoveTo(new(0, 0)).ArcTo(new(30, 40), 0, 10, 0, false, true).Length, 1e-4f,
            "an arc with a zero radius");
    }

    // ── Changes ─────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Geometry_FollowsTheNextChange()
    {
        var path = new CanvasPath().MoveTo(new(0, 0)).LineTo(new(10, 0));
        Near(10f, path.Length, 0f, "before");
        Assert.False(path.Contains(new Point(5, 0)));

        path.Clear();
        path.AddRect(new Rect(0, 0, 50, 50));
        Near(200f, path.Length, 1e-4f, "after");
        Assert.True(path.Contains(new Point(25, 25)));
        Near(new Rect(0, 0, 50, 50), path.Bounds, 0f);

        path.FillRule = PathFillRule.EvenOdd;
        path.AddRect(new Rect(10, 10, 30, 30));
        Assert.False(path.Contains(new Point(25, 25)), "the fill rule and the new square both count");
    }

    [Fact]
    public void EveryChange_MovesTheVersion_AndClearKeepsTheStorage()
    {
        var path = new CanvasPath();
        int v0 = path.Version;
        for (int i = 0; i < 100; i++) path.LineTo(new Point(i, i));
        int grown = path.Capacity;
        Assert.True(path.Version > v0);

        int beforeClear = path.Version;
        path.Clear();
        Assert.True(path.IsEmpty);
        Assert.NotEqual(beforeClear, path.Version);
        Assert.Equal(grown, path.Capacity);

        int beforeRule = path.Version;
        path.FillRule = PathFillRule.EvenOdd;
        Assert.NotEqual(beforeRule, path.Version);
        int same = path.Version;
        path.FillRule = PathFillRule.EvenOdd;
        Assert.Equal(same, path.Version);
    }

    /// <summary>A path rebuilt each frame is one object, cleared and refilled: once its lists
    /// and its flattened copy have grown, building and hit testing it allocate nothing.</summary>
    [Fact]
    public void APathClearedAndRefilled_AllocatesNothingOnceWarm()
    {
        var path = new CanvasPath();
        float x = 0;
        void Frame()
        {
            path.Clear();
            path.MoveTo(new(0, 0));
            for (int i = 0; i < 20; i++)
                path.CubicTo(new(i * 10 + 3, -20), new(i * 10 + 7, 20), new(i * 10 + 10, 0));
            path.ArcTo(new(0, 0), 100, 100, 0, false, true).Close();
            x += path.Length + path.DistanceTo(new Point(50, 5)) + path.Bounds.Width + path.PointAt(0.3f).X;
            _ = path.Contains(new Point(50, 5));
        }

        Frame();
        Frame();
        double perFrame = Allocations.PerCall(50, Frame);
        Assert.True(perFrame < 1, $"a cleared and refilled path allocated {perFrame:0.#} B per frame");
        Assert.True(x > 0);
    }

    // ── The interface's defaults ────────────────────────────────────────────────────────

    [Fact]
    public void AContextThatCannotDrawPaths_FillsAndStrokesTheirFlattenedOutlines()
    {
        var log = new List<string>();
        ICanvasDrawingContext ctx = new PolygonsOnly(log);
        var path = new CanvasPath()
            .AddRect(new Rect(0, 0, 10, 10))
            .MoveTo(new(20, 0)).QuadTo(new(25, 10), new(30, 0));

        ctx.FillPath(path, Color.Red);
        ctx.StrokePath(path, Color.Blue, new StrokeStyle(2));
        ctx.DrawLine(new Point(0, 0), new Point(5, 0), Color.Blue, StrokeStyle.Dashed(1, 2, 2));
        ctx.FillPath(path, Gradient.Horizontal(Color.Red, Color.Blue));
        ctx.FillRect(new Rect(0, 0, 5, 5), Gradient.Horizontal(Color.Red, Color.Blue));

        Assert.Equal("FillPolygon 4", log[0]);           // the square: its four corners
        Assert.StartsWith("FillPolygon ", log[1]);       // the curve, flattened
        Assert.Equal("DrawPolyline 4 width=2", log[2]);
        Assert.Equal("DrawLine width=2", log[3]);        // the square's closing line
        Assert.StartsWith("DrawPolyline ", log[4]);
        Assert.Equal("DrawLine width=1", log[5]);        // the styled line, plain
        Assert.Equal(6, log.Count);                      // gradients draw nothing by default
    }

    private sealed class PolygonsOnly(List<string> log) : ICanvasDrawingContext
    {
        public Rect Bounds => new(0, 0, 100, 100);
        public void DrawRect(Rect rect, Color fill) => log.Add("DrawRect");
        public void DrawLine(Point from, Point to, Color color, float strokeWidth) => log.Add($"DrawLine width={strokeWidth}");
        public void DrawBezier(Point from, Point to, Color color, float strokeWidth) => log.Add("DrawBezier");
        public void DrawCircle(Point center, float radius, Color fill) => log.Add("DrawCircle");
        public void DrawCircleStroke(Point center, float radius, Color color, float strokeWidth) => log.Add("DrawCircleStroke");
        public void DrawRoundedRect(Rect rect, CornerRadius radius, Color fill) => log.Add("DrawRoundedRect");
        public void DrawRoundedRectStroke(Rect rect, CornerRadius radius, Color color, float strokeWidth) => log.Add("DrawRoundedRectStroke");
        public void DrawText(string text, Point position, Color color, float fontSize) => log.Add("DrawText");
        public void FillPolygon(ReadOnlySpan<Point> points, Color fill) => log.Add($"FillPolygon {points.Length}");
        public void DrawPolyline(ReadOnlySpan<Point> points, Color color, float strokeWidth) => log.Add($"DrawPolyline {points.Length} width={strokeWidth}");
    }
}
