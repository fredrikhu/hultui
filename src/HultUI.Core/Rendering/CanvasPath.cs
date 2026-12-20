using HultUI.Core.Primitives;

namespace HultUI.Core.Rendering;

/// <summary>Which points a filled <see cref="CanvasPath"/> covers where its outline crosses
/// itself or one shape sits inside another.</summary>
public enum PathFillRule : byte
{
    /// <summary>Inside where the outline winds round the point a non-zero number of times: a
    /// shape inside another drawn the same way round stays filled. SVG's and Skia's default.</summary>
    NonZero,
    /// <summary>Inside where a ray from the point crosses the outline an odd number of times: a
    /// shape inside another is a hole, whichever way round it was drawn.</summary>
    EvenOdd,
}

/// <summary>The commands a <see cref="CanvasPath"/> holds. A segment's points are its control
/// points then its end; a move's is where it goes; a close has none.</summary>
internal enum PathVerb : byte { Move, Line, Quad, Cubic, Arc, Close }

/// <summary>An <see cref="CanvasPath.ArcTo"/>'s parameters, in SVG's form. Its end point is in the
/// path's point list.</summary>
internal readonly record struct PathArc(float RadiusX, float RadiusY, float RotationDegrees, bool LargeArc, bool Clockwise);

/// <summary>
/// A shape made of lines and curves, for <see cref="ICanvasDrawingContext.FillPath(CanvasPath, Color)"/>
/// and <see cref="ICanvasDrawingContext.StrokePath"/>: a diagram's routed edge, a chart's line or
/// area, an arrowhead with a notch. Plain managed data: the renderer turns it into its own path.
/// </summary>
/// <remarks>
/// <para><b>Build once, draw many times.</b> The renderer keeps what it made of a path until the
/// path is next changed, so a path rebuilt only when its data changes (an edge, a series) is
/// converted once. A path rebuilt every frame should be one object, <see cref="Clear"/>ed and
/// refilled: it allocates nothing once its lists have grown.</para>
/// <para><b>Subpaths.</b> <see cref="MoveTo"/> starts one. A segment added with none open starts
/// one where the last ended (where the last <see cref="Close"/> returned to), or at (0, 0) in an
/// empty path, as SVG and Skia do. The <c>Add…</c> shapes are each a closed subpath of their own,
/// drawn clockwise on screen.</para>
/// <para><b>Geometry.</b> <see cref="Contains"/>, <see cref="DistanceTo"/>, <see cref="PointAt"/>
/// and <see cref="Length"/> work on a copy of the path with its curves cut into lines no more than
/// 0.25 units off the curve, made on first use and kept until the next change. A fill counts every
/// subpath as closed; a length or a distance to the outline counts only the closed ones'
/// closing lines. Coordinates are the canvas's own, as a canvas's pointer events already are.</para>
/// <para>Not thread-safe: build and draw a path on the thread that renders the window.</para>
/// </remarks>
public sealed class CanvasPath
{
    // A cubic's control points sit this far along the tangents for a quarter of a circle.
    private const float Kappa = 0.5522847498f;
    // How far a flattened line may stray from its curve, in canvas units.
    private const float Tolerance = 0.25f;
    private const int MaxSegmentsPerCurve = 256;

    private PathVerb[] _verbs = [];
    private int _verbCount;
    private Point[] _points = [];
    private int _pointCount;
    private PathArc[] _arcs = [];
    private int _arcCount;

    private PathFillRule _fillRule;
    private bool _open;           // a subpath is open: a move since the last close
    private Point _start;         // where the open subpath began, where a close returns to
    private Point _current;       // where the last command ended

    /// <summary>Counts every change, so a renderer's kept copy can tell it is stale.</summary>
    internal int Version { get; private set; }

    // What the renderer made of this path and the version it made it from; and the version it
    // last drew without keeping anything, and in which of its frames. A renderer-owned slot: Core
    // never reads it.
    internal object? RendererCopy;
    internal int RendererCopyVersion = -1;
    internal int RendererSeenVersion = -1;
    internal uint RendererSeenFrame;

    public CanvasPath() { }

    /// <summary>NonZero (the default) or EvenOdd: what a fill counts as inside.</summary>
    public PathFillRule FillRule
    {
        get => _fillRule;
        set
        {
            if (_fillRule == value) return;
            _fillRule = value;
            Version++;
        }
    }

    /// <summary>True when the path holds no commands at all.</summary>
    public bool IsEmpty => _verbCount == 0;

    internal ReadOnlySpan<PathVerb> Verbs => _verbs.AsSpan(0, _verbCount);
    internal ReadOnlySpan<Point> Points => _points.AsSpan(0, _pointCount);
    internal ReadOnlySpan<PathArc> Arcs => _arcs.AsSpan(0, _arcCount);
    internal int Capacity => _verbs.Length;

    // ── Building ─────────────────────────────────────────────────────────────────────────

    /// <summary>Starts a new subpath at <paramref name="p"/>. Two moves in a row keep the second.</summary>
    public CanvasPath MoveTo(Point p)
    {
        if (_verbCount > 0 && _verbs[_verbCount - 1] == PathVerb.Move)
            _points[_pointCount - 1] = p;
        else
        {
            AddVerb(PathVerb.Move);
            AddPoint(p);
        }
        _open = true;
        _start = _current = p;
        Version++;
        return this;
    }

    /// <summary>A straight line from the current point to <paramref name="p"/>.</summary>
    public CanvasPath LineTo(Point p)
    {
        EnsureOpen();
        AddVerb(PathVerb.Line);
        AddPoint(p);
        _current = p;
        Version++;
        return this;
    }

    /// <summary>A quadratic Bézier curve from the current point to <paramref name="end"/>, pulled
    /// towards <paramref name="control"/>.</summary>
    public CanvasPath QuadTo(Point control, Point end)
    {
        EnsureOpen();
        AddVerb(PathVerb.Quad);
        AddPoint(control);
        AddPoint(end);
        _current = end;
        Version++;
        return this;
    }

    /// <summary>A cubic Bézier curve from the current point to <paramref name="end"/>, leaving
    /// towards <paramref name="control1"/> and arriving from <paramref name="control2"/>: the
    /// curve a graph router's splines are made of.</summary>
    public CanvasPath CubicTo(Point control1, Point control2, Point end)
    {
        EnsureOpen();
        AddVerb(PathVerb.Cubic);
        AddPoint(control1);
        AddPoint(control2);
        AddPoint(end);
        _current = end;
        Version++;
        return this;
    }

    /// <summary>
    /// SVG's elliptical arc, from the current point to <paramref name="end"/>, on an ellipse of
    /// radii <paramref name="radiusX"/> and <paramref name="radiusY"/> turned
    /// <paramref name="rotationDegrees"/> clockwise. Of the four arcs that fit,
    /// <paramref name="largeArc"/> picks the one longer than half the ellipse and
    /// <paramref name="clockwise"/> the one that runs clockwise on screen (SVG's sweep flag).
    /// As in SVG: radii too small to reach are scaled up until they just do, a zero radius makes a
    /// straight line, and an arc that ends where it starts draws nothing.
    /// </summary>
    public CanvasPath ArcTo(Point end, float radiusX, float radiusY, float rotationDegrees, bool largeArc, bool clockwise)
    {
        EnsureOpen();
        AddVerb(PathVerb.Arc);
        AddPoint(end);
        if (_arcCount == _arcs.Length) Array.Resize(ref _arcs, Math.Max(4, _arcs.Length * 2));
        _arcs[_arcCount++] = new PathArc(MathF.Abs(radiusX), MathF.Abs(radiusY), rotationDegrees, largeArc, clockwise);
        _current = end;
        Version++;
        return this;
    }

    /// <summary>Closes the open subpath with a straight line back to where it began. The next
    /// segment starts there unless a <see cref="MoveTo"/> comes first.</summary>
    public CanvasPath Close()
    {
        if (!_open) return this;
        AddVerb(PathVerb.Close);
        _open = false;
        _current = _start;
        Version++;
        return this;
    }

    /// <summary>The rectangle as a closed subpath, clockwise from its top-left corner.</summary>
    public CanvasPath AddRect(Rect rect)
    {
        MoveTo(new Point(rect.X, rect.Y));
        LineTo(new Point(rect.Right, rect.Y));
        LineTo(new Point(rect.Right, rect.Bottom));
        LineTo(new Point(rect.X, rect.Bottom));
        return Close();
    }

    /// <summary>The rectangle with rounded corners as a closed subpath, clockwise. Radii that do
    /// not fit are scaled down together until they do, as CSS does.</summary>
    public CanvasPath AddRoundedRect(Rect rect, CornerRadius radius)
    {
        float tl = MathF.Max(0f, radius.TopLeft), tr = MathF.Max(0f, radius.TopRight);
        float br = MathF.Max(0f, radius.BottomRight), bl = MathF.Max(0f, radius.BottomLeft);
        if (tl == 0f && tr == 0f && br == 0f && bl == 0f) return AddRect(rect);

        float w = MathF.Abs(rect.Width), h = MathF.Abs(rect.Height);
        float f = 1f;
        f = Fit(f, w, tl + tr);
        f = Fit(f, w, bl + br);
        f = Fit(f, h, tl + bl);
        f = Fit(f, h, tr + br);
        tl *= f; tr *= f; br *= f; bl *= f;

        float l = rect.X, t = rect.Y, r = rect.Right, b = rect.Bottom;
        float k = 1f - Kappa;
        MoveTo(new Point(l + tl, t));
        LineTo(new Point(r - tr, t));
        if (tr > 0) CubicTo(new Point(r - tr * k, t), new Point(r, t + tr * k), new Point(r, t + tr));
        LineTo(new Point(r, b - br));
        if (br > 0) CubicTo(new Point(r, b - br * k), new Point(r - br * k, b), new Point(r - br, b));
        LineTo(new Point(l + bl, b));
        if (bl > 0) CubicTo(new Point(l + bl * k, b), new Point(l, b - bl * k), new Point(l, b - bl));
        LineTo(new Point(l, t + tl));
        if (tl > 0) CubicTo(new Point(l, t + tl * k), new Point(l + tl * k, t), new Point(l + tl, t));
        return Close();

        static float Fit(float f, float side, float sum) => sum > side && sum > 0 ? MathF.Min(f, side / sum) : f;
    }

    /// <summary>The ellipse that fills <paramref name="bounds"/>, as a closed subpath clockwise
    /// from its rightmost point.</summary>
    public CanvasPath AddEllipse(Rect bounds)
    {
        float rx = bounds.Width / 2f, ry = bounds.Height / 2f;
        float cx = bounds.X + rx, cy = bounds.Y + ry;
        float kx = rx * Kappa, ky = ry * Kappa;
        MoveTo(new Point(cx + rx, cy));
        CubicTo(new Point(cx + rx, cy + ky), new Point(cx + kx, cy + ry), new Point(cx, cy + ry));
        CubicTo(new Point(cx - kx, cy + ry), new Point(cx - rx, cy + ky), new Point(cx - rx, cy));
        CubicTo(new Point(cx - rx, cy - ky), new Point(cx - kx, cy - ry), new Point(cx, cy - ry));
        CubicTo(new Point(cx + kx, cy - ry), new Point(cx + rx, cy - ky), new Point(cx + rx, cy));
        return Close();
    }

    /// <summary>A subpath through <paramref name="points"/>, closed when <paramref name="close"/>
    /// says so. Nothing is added for no points.</summary>
    public CanvasPath AddPolyline(ReadOnlySpan<Point> points, bool close = false)
    {
        if (points.Length == 0) return this;
        MoveTo(points[0]);
        for (int i = 1; i < points.Length; i++) LineTo(points[i]);
        return close ? Close() : this;
    }

    /// <summary>Removes every command, keeping the lists' storage and the fill rule: what a path
    /// rebuilt every frame calls first.</summary>
    public void Clear()
    {
        _verbCount = _pointCount = _arcCount = 0;
        _open = false;
        _start = _current = default;
        Version++;
    }

    private void EnsureOpen()
    {
        if (_open) return;
        // After a close, or in an empty path: start where the last subpath began (0, 0 at first).
        AddVerb(PathVerb.Move);
        AddPoint(_start);
        _open = true;
        _current = _start;
    }

    private void AddVerb(PathVerb verb)
    {
        if (_verbCount == _verbs.Length) Array.Resize(ref _verbs, Math.Max(8, _verbs.Length * 2));
        _verbs[_verbCount++] = verb;
    }

    private void AddPoint(Point p)
    {
        if (_pointCount == _points.Length) Array.Resize(ref _points, Math.Max(8, _points.Length * 2));
        _points[_pointCount++] = p;
    }

    // ── Bounds ───────────────────────────────────────────────────────────────────────────

    private Rect _bounds;
    private int _boundsVersion = -1;

    /// <summary>The smallest rectangle round the path: the curves' own extremes, not their control
    /// points. Includes every moved-to point. Empty for an empty path.</summary>
    public Rect Bounds
    {
        get
        {
            if (_boundsVersion != Version)
            {
                _bounds = ComputeBounds();
                _boundsVersion = Version;
            }
            return _bounds;
        }
    }

    private Rect ComputeBounds()
    {
        if (_verbCount == 0) return default;
        float minX = float.PositiveInfinity, minY = float.PositiveInfinity;
        float maxX = float.NegativeInfinity, maxY = float.NegativeInfinity;
        void Add(Point p)
        {
            if (p.X < minX) minX = p.X;
            if (p.X > maxX) maxX = p.X;
            if (p.Y < minY) minY = p.Y;
            if (p.Y > maxY) maxY = p.Y;
        }

        Span<Point> cubics = stackalloc Point[12];
        int pi = 0, ai = 0;
        Point current = default;
        for (int v = 0; v < _verbCount; v++)
        {
            switch (_verbs[v])
            {
                case PathVerb.Move:
                    current = _points[pi++];
                    Add(current);
                    break;
                case PathVerb.Line:
                    current = _points[pi++];
                    Add(current);
                    break;
                case PathVerb.Quad:
                {
                    Point c = _points[pi], e = _points[pi + 1];
                    pi += 2;
                    Add(e);
                    QuadExtreme(current.X, c.X, e.X, current, c, e, ref minX, ref maxX, ref minY, ref maxY);
                    QuadExtreme(current.Y, c.Y, e.Y, current, c, e, ref minX, ref maxX, ref minY, ref maxY);
                    current = e;
                    break;
                }
                case PathVerb.Cubic:
                {
                    Point c1 = _points[pi], c2 = _points[pi + 1], e = _points[pi + 2];
                    pi += 3;
                    Add(e);
                    CubicExtremes(current, c1, c2, e, ref minX, ref maxX, ref minY, ref maxY);
                    current = e;
                    break;
                }
                case PathVerb.Arc:
                {
                    Point e = _points[pi++];
                    Add(e);
                    int n = ArcToCubics(current, e, _arcs[ai++], cubics);
                    Point from = current;
                    for (int s = 0; s < n; s++)
                    {
                        // The pieces meet at quarter turns, where a circle's extremes are.
                        Add(cubics[s * 3 + 2]);
                        CubicExtremes(from, cubics[s * 3], cubics[s * 3 + 1], cubics[s * 3 + 2], ref minX, ref maxX, ref minY, ref maxY);
                        from = cubics[s * 3 + 2];
                    }
                    current = e;
                    break;
                }
                case PathVerb.Close:
                    break;
            }
        }
        return new Rect(minX, minY, maxX - minX, maxY - minY);
    }

    // The quadratic's extreme on one axis (p0..p2 are that axis's coordinates of a, c, e), where
    // its derivative is zero inside (0, 1).
    private static void QuadExtreme(float p0, float p1, float p2, Point a, Point c, Point e,
        ref float minX, ref float maxX, ref float minY, ref float maxY)
    {
        float denom = p0 - 2f * p1 + p2;
        if (denom == 0f) return;
        float t = (p0 - p1) / denom;
        if (!(t > 0f && t < 1f)) return;
        var p = QuadAt(a, c, e, t);
        Include(p, ref minX, ref maxX, ref minY, ref maxY);
    }

    private static void CubicExtremes(Point p0, Point p1, Point p2, Point p3,
        ref float minX, ref float maxX, ref float minY, ref float maxY)
    {
        Span<float> roots = stackalloc float[2];
        for (int axis = 0; axis < 2; axis++)
        {
            float a0 = axis == 0 ? p0.X : p0.Y, a1 = axis == 0 ? p1.X : p1.Y;
            float a2 = axis == 0 ? p2.X : p2.Y, a3 = axis == 0 ? p3.X : p3.Y;
            // B'(t)/3 = a t² + b t + c
            float a = a3 - 3f * a2 + 3f * a1 - a0;
            float b = 2f * (a2 - 2f * a1 + a0);
            float c = a1 - a0;
            int count = QuadraticRoots(a, b, c, roots);
            for (int i = 0; i < count; i++)
                if (roots[i] > 0f && roots[i] < 1f)
                    Include(CubicAt(p0, p1, p2, p3, roots[i]), ref minX, ref maxX, ref minY, ref maxY);
        }
    }

    private static int QuadraticRoots(float a, float b, float c, Span<float> roots)
    {
        const float Epsilon = 1e-12f;
        if (MathF.Abs(a) < Epsilon)
        {
            if (MathF.Abs(b) < Epsilon) return 0;
            roots[0] = -c / b;
            return 1;
        }
        float disc = b * b - 4f * a * c;
        if (disc < 0f) return 0;
        float sq = MathF.Sqrt(disc);
        roots[0] = (-b + sq) / (2f * a);
        roots[1] = (-b - sq) / (2f * a);
        return 2;
    }

    private static void Include(Point p, ref float minX, ref float maxX, ref float minY, ref float maxY)
    {
        if (p.X < minX) minX = p.X;
        if (p.X > maxX) maxX = p.X;
        if (p.Y < minY) minY = p.Y;
        if (p.Y > maxY) maxY = p.Y;
    }

    private static Point QuadAt(Point p0, Point p1, Point p2, float t)
    {
        float u = 1f - t;
        return new Point(u * u * p0.X + 2f * u * t * p1.X + t * t * p2.X,
                         u * u * p0.Y + 2f * u * t * p1.Y + t * t * p2.Y);
    }

    private static Point CubicAt(Point p0, Point p1, Point p2, Point p3, float t)
    {
        float u = 1f - t;
        float a = u * u * u, b = 3f * u * u * t, c = 3f * u * t * t, d = t * t * t;
        return new Point(a * p0.X + b * p1.X + c * p2.X + d * p3.X,
                         a * p0.Y + b * p1.Y + c * p2.Y + d * p3.Y);
    }

    // ── Arcs ─────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// The arc from <paramref name="from"/> to <paramref name="end"/> as cubic Béziers, three points
    /// each (two controls and an end) into <paramref name="cubics"/>, which holds four: SVG's
    /// endpoint-to-centre conversion (SVG 1.1, appendix F.6), cut into pieces of at most a quarter
    /// turn. Returns the number of pieces: 0 when the arc ends where it starts (SVG draws nothing),
    /// 1 straight piece when a radius is zero (a line, its controls on it).
    /// </summary>
    internal static int ArcToCubics(Point from, Point end, PathArc arc, Span<Point> cubics)
    {
        if (from == end) return 0;
        float rx = arc.RadiusX, ry = arc.RadiusY;
        if (rx == 0f || ry == 0f || !float.IsFinite(rx) || !float.IsFinite(ry))
        {
            cubics[0] = from;
            cubics[1] = end;
            cubics[2] = end;
            return 1;
        }

        double phi = arc.RotationDegrees * (Math.PI / 180.0);
        double cos = Math.Cos(phi), sin = Math.Sin(phi);
        double dx2 = (from.X - end.X) / 2.0, dy2 = (from.Y - end.Y) / 2.0;
        double x1p = cos * dx2 + sin * dy2;
        double y1p = -sin * dx2 + cos * dy2;

        double rxd = rx, ryd = ry;
        double lambda = x1p * x1p / (rxd * rxd) + y1p * y1p / (ryd * ryd);
        if (lambda > 1.0)
        {
            double s = Math.Sqrt(lambda);
            rxd *= s;
            ryd *= s;
        }

        double rx2 = rxd * rxd, ry2 = ryd * ryd;
        double num = rx2 * ry2 - rx2 * y1p * y1p - ry2 * x1p * x1p;
        double den = rx2 * y1p * y1p + ry2 * x1p * x1p;
        double coef = den == 0 ? 0 : Math.Sqrt(Math.Max(0.0, num / den));
        if (arc.LargeArc == arc.Clockwise) coef = -coef;
        double cxp = coef * rxd * y1p / ryd;
        double cyp = -coef * ryd * x1p / rxd;
        double cx = cos * cxp - sin * cyp + (from.X + end.X) / 2.0;
        double cy = sin * cxp + cos * cyp + (from.Y + end.Y) / 2.0;

        double ux = (x1p - cxp) / rxd, uy = (y1p - cyp) / ryd;
        double vx = (-x1p - cxp) / rxd, vy = (-y1p - cyp) / ryd;
        double theta1 = Math.Atan2(uy, ux);
        double delta = Math.Atan2(ux * vy - uy * vx, ux * vx + uy * vy);
        if (!arc.Clockwise && delta > 0) delta -= 2 * Math.PI;
        else if (arc.Clockwise && delta < 0) delta += 2 * Math.PI;

        int pieces = (int)Math.Ceiling(Math.Abs(delta) / (Math.PI / 2) - 1e-9);
        pieces = Math.Clamp(pieces, 1, 4);
        double step = delta / pieces;
        double alpha = 4.0 / 3.0 * Math.Tan(step / 4);

        double a = theta1;
        for (int i = 0; i < pieces; i++)
        {
            double b = a + step;
            double ca = Math.Cos(a), sa = Math.Sin(a), cb = Math.Cos(b), sb = Math.Sin(b);
            cubics[i * 3] = Map(ca - alpha * sa, sa + alpha * ca);
            cubics[i * 3 + 1] = Map(cb + alpha * sb, sb - alpha * cb);
            cubics[i * 3 + 2] = i == pieces - 1 ? end : Map(cb, sb);
            a = b;
        }
        return pieces;

        Point Map(double x, double y) => new(
            (float)(cx + rxd * cos * x - ryd * sin * y),
            (float)(cy + rxd * sin * x + ryd * cos * y));
    }

    // ── Flattened geometry ───────────────────────────────────────────────────────────────

    private Point[] _flat = [];
    private int _flatCount;
    // Per contour: where its points end (exclusive) in _flat, and whether it was closed.
    private int[] _contourEnds = [];
    private bool[] _contourClosed = [];
    private int _contourCount;
    private float _length;        // along the curves themselves
    private float _flatLength;    // along the flattened copy, which PointAt walks
    private int _flatVersion = -1;

    /// <summary>The length of the outline: every segment, and the closing line of each closed
    /// subpath. Curves are measured along themselves (Gauss–Legendre quadrature), not along the
    /// flattened copy, whose chords run up to half a percent short on a circle.</summary>
    public float Length
    {
        get
        {
            Flatten();
            return _length;
        }
    }

    /// <summary>Whether a fill of this path would cover <paramref name="p"/>, by
    /// <see cref="FillRule"/>. Every subpath counts as closed, as it does for a fill.</summary>
    public bool Contains(Point p)
    {
        Flatten();
        int winding = 0, crossings = 0, start = 0;
        for (int c = 0; c < _contourCount; c++)
        {
            int end = _contourEnds[c];
            int n = end - start;
            if (n >= 2)
            {
                // Sunday's winding number: an edge that crosses the ray to the right of p, going
                // up or down, adds or takes one; even-odd counts the same crossings unsigned.
                for (int i = 0; i < n; i++)
                {
                    Point a = _flat[start + i], b = _flat[start + (i + 1) % n];
                    if (a.Y <= p.Y)
                    {
                        if (b.Y > p.Y && Cross(a, b, p) > 0) { winding++; crossings++; }
                    }
                    else if (b.Y <= p.Y && Cross(a, b, p) < 0) { winding--; crossings++; }
                }
            }
            start = end;
        }
        return _fillRule == PathFillRule.EvenOdd ? (crossings & 1) == 1 : winding != 0;

        // Which side of a→b the point is on.
        static float Cross(Point a, Point b, Point p) => (b.X - a.X) * (p.Y - a.Y) - (p.X - a.X) * (b.Y - a.Y);
    }

    /// <summary>
    /// How far <paramref name="p"/> is from the outline: the nearest segment, or the closing line of
    /// a closed subpath. What "the pointer is within 4 units of this edge" is asked with.
    /// <see cref="float.PositiveInfinity"/> for a path with no segments.
    /// </summary>
    public float DistanceTo(Point p)
    {
        Flatten();
        float best = float.PositiveInfinity;
        int start = 0;
        for (int c = 0; c < _contourCount; c++)
        {
            int end = _contourEnds[c];
            for (int i = start; i + 1 < end; i++)
                best = MathF.Min(best, SegmentDistanceSquared(p, _flat[i], _flat[i + 1]));
            if (_contourClosed[c] && end - start >= 2)
                best = MathF.Min(best, SegmentDistanceSquared(p, _flat[end - 1], _flat[start]));
            start = end;
        }
        return MathF.Sqrt(best);
    }

    /// <summary>
    /// The point <paramref name="fraction"/> of the way along the outline (0 its start, 1 its end):
    /// where a label sits on an edge, where an animated dot is. Clamped to 0..1. The jump from one
    /// subpath to the next is not part of the way. Found on the flattened copy, so within 0.25
    /// units of the curve. The first point for a path of no length; (0, 0) for an empty one.
    /// </summary>
    public Point PointAt(float fraction)
    {
        Flatten();
        if (_flatCount == 0) return default;
        if (!(fraction > 0f)) fraction = 0f;
        else if (fraction > 1f) fraction = 1f;
        float target = fraction * _flatLength;
        float walked = 0f;
        int start = 0;
        Point last = _flat[0];
        for (int c = 0; c < _contourCount; c++)
        {
            int end = _contourEnds[c];
            int n = end - start;
            int segments = _contourClosed[c] && n >= 2 ? n : n - 1;
            for (int i = 0; i < segments; i++)
            {
                Point a = _flat[start + i], b = _flat[start + (i + 1) % n];
                float len = Distance(a, b);
                if (walked + len >= target && len > 0f)
                {
                    float t = (target - walked) / len;
                    return new Point(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t);
                }
                walked += len;
                last = b;
            }
            start = end;
        }
        return last;
    }

    /// <summary>How many subpaths the flattened copy has.</summary>
    internal int FlatContourCount
    {
        get
        {
            Flatten();
            return _contourCount;
        }
    }

    /// <summary>One flattened subpath's points, and whether it was closed: what a context that
    /// cannot draw curves draws instead.</summary>
    internal ReadOnlySpan<Point> FlatContour(int index, out bool closed)
    {
        Flatten();
        int start = index == 0 ? 0 : _contourEnds[index - 1];
        closed = _contourClosed[index];
        return _flat.AsSpan(start, _contourEnds[index] - start);
    }

    private static float Distance(Point a, Point b)
    {
        float dx = b.X - a.X, dy = b.Y - a.Y;
        return MathF.Sqrt(dx * dx + dy * dy);
    }

    private static float SegmentDistanceSquared(Point p, Point a, Point b)
    {
        float dx = b.X - a.X, dy = b.Y - a.Y;
        float lenSq = dx * dx + dy * dy;
        float t = lenSq > 0f ? ((p.X - a.X) * dx + (p.Y - a.Y) * dy) / lenSq : 0f;
        t = Math.Clamp(t, 0f, 1f);
        float qx = a.X + dx * t - p.X, qy = a.Y + dy * t - p.Y;
        return qx * qx + qy * qy;
    }

    private void Flatten()
    {
        if (_flatVersion == Version) return;
        _flatVersion = Version;
        _flatCount = 0;
        _contourCount = 0;
        _length = _flatLength = 0f;

        Span<Point> cubics = stackalloc Point[12];
        int pi = 0, ai = 0;
        Point current = default, contourStart = default;
        bool inContour = false;
        for (int v = 0; v < _verbCount; v++)
        {
            switch (_verbs[v])
            {
                case PathVerb.Move:
                    if (inContour) EndContour(closed: false);
                    current = contourStart = _points[pi++];
                    AddFlat(current);
                    inContour = true;
                    break;
                case PathVerb.Line:
                {
                    Point e = _points[pi++];
                    _length += Distance(current, e);
                    current = e;
                    AddFlat(current);
                    break;
                }
                case PathVerb.Quad:
                {
                    Point c = _points[pi], e = _points[pi + 1];
                    pi += 2;
                    FlattenQuad(current, c, e);
                    // The same curve as a cubic, for its length.
                    _length += CubicLength(current,
                        new Point(current.X + 2f / 3f * (c.X - current.X), current.Y + 2f / 3f * (c.Y - current.Y)),
                        new Point(e.X + 2f / 3f * (c.X - e.X), e.Y + 2f / 3f * (c.Y - e.Y)), e);
                    current = e;
                    break;
                }
                case PathVerb.Cubic:
                {
                    Point c1 = _points[pi], c2 = _points[pi + 1], e = _points[pi + 2];
                    pi += 3;
                    FlattenCubic(current, c1, c2, e);
                    _length += CubicLength(current, c1, c2, e);
                    current = e;
                    break;
                }
                case PathVerb.Arc:
                {
                    Point e = _points[pi++];
                    int n = ArcToCubics(current, e, _arcs[ai++], cubics);
                    Point from = current;
                    for (int s = 0; s < n; s++)
                    {
                        FlattenCubic(from, cubics[s * 3], cubics[s * 3 + 1], cubics[s * 3 + 2]);
                        _length += CubicLength(from, cubics[s * 3], cubics[s * 3 + 1], cubics[s * 3 + 2]);
                        from = cubics[s * 3 + 2];
                    }
                    current = e;
                    break;
                }
                case PathVerb.Close:
                    if (inContour)
                    {
                        _length += Distance(current, contourStart);
                        EndContour(closed: true);
                    }
                    inContour = false;
                    current = contourStart;
                    break;
            }
        }
        if (inContour) EndContour(closed: false);

        // The flattened copy's own length, with each closed contour's closing line.
        int start = 0;
        for (int c = 0; c < _contourCount; c++)
        {
            int end = _contourEnds[c];
            for (int i = start; i + 1 < end; i++) _flatLength += Distance(_flat[i], _flat[i + 1]);
            if (_contourClosed[c] && end - start >= 2) _flatLength += Distance(_flat[end - 1], _flat[start]);
            start = end;
        }
    }

    // Eight-point Gauss–Legendre nodes and weights on [-1, 1], positive half.
    private static readonly float[] GaussNodes = [0.1834346425f, 0.5255324099f, 0.7966664774f, 0.9602898565f];
    private static readonly float[] GaussWeights = [0.3626837834f, 0.3137066459f, 0.2223810345f, 0.1012285363f];

    /// <summary>A cubic's length: its speed integrated over 0..1 by eight-point Gauss–Legendre,
    /// within a few parts in a million for the curves a path is made of.</summary>
    private static float CubicLength(Point p0, Point p1, Point p2, Point p3)
    {
        // B'(t) = 3[a t² + b t + c]
        float ax = p3.X - 3f * p2.X + 3f * p1.X - p0.X, ay = p3.Y - 3f * p2.Y + 3f * p1.Y - p0.Y;
        float bx = 2f * (p2.X - 2f * p1.X + p0.X), by = 2f * (p2.Y - 2f * p1.Y + p0.Y);
        float cx = p1.X - p0.X, cy = p1.Y - p0.Y;
        float sum = 0f;
        var nodes = GaussNodes;
        var weights = GaussWeights;
        for (int i = 0; i < nodes.Length; i++)
        {
            for (int sign = -1; sign <= 1; sign += 2)
            {
                float t = 0.5f + 0.5f * sign * nodes[i];
                float dx = (ax * t + bx) * t + cx, dy = (ay * t + by) * t + cy;
                sum += weights[i] * MathF.Sqrt(dx * dx + dy * dy);
            }
        }
        return 3f * 0.5f * sum;
    }

    private void FlattenQuad(Point p0, Point p1, Point p2)
    {
        // Wang's formula for degree 2: n = sqrt(|p0 - 2p1 + p2| / (4 · tolerance)).
        float ddx = p0.X - 2f * p1.X + p2.X, ddy = p0.Y - 2f * p1.Y + p2.Y;
        int n = Segments(MathF.Sqrt(ddx * ddx + ddy * ddy) / (4f * Tolerance));
        for (int i = 1; i < n; i++) AddFlat(QuadAt(p0, p1, p2, i / (float)n));
        AddFlat(p2);
    }

    private void FlattenCubic(Point p0, Point p1, Point p2, Point p3)
    {
        // Wang's formula for degree 3: n = sqrt(3 · max|second difference| / (4 · tolerance)).
        float ax = p0.X - 2f * p1.X + p2.X, ay = p0.Y - 2f * p1.Y + p2.Y;
        float bx = p1.X - 2f * p2.X + p3.X, by = p1.Y - 2f * p2.Y + p3.Y;
        float dd = MathF.Max(MathF.Sqrt(ax * ax + ay * ay), MathF.Sqrt(bx * bx + by * by));
        int n = Segments(3f * dd / (4f * Tolerance));
        for (int i = 1; i < n; i++) AddFlat(CubicAt(p0, p1, p2, p3, i / (float)n));
        AddFlat(p3);
    }

    // How many lines a curve is cut into, from the square of Wang's count.
    private static int Segments(float countSquared)
    {
        if (!float.IsFinite(countSquared)) return 1;
        return Math.Clamp((int)MathF.Ceiling(MathF.Sqrt(countSquared)), 1, MaxSegmentsPerCurve);
    }

    private void AddFlat(Point p)
    {
        if (_flatCount == _flat.Length) Array.Resize(ref _flat, Math.Max(16, _flat.Length * 2));
        _flat[_flatCount++] = p;
    }

    private void EndContour(bool closed)
    {
        if (_contourCount == _contourEnds.Length)
        {
            int size = Math.Max(4, _contourEnds.Length * 2);
            Array.Resize(ref _contourEnds, size);
            Array.Resize(ref _contourClosed, size);
        }
        _contourEnds[_contourCount] = _flatCount;
        _contourClosed[_contourCount] = closed;
        _contourCount++;
    }
}
