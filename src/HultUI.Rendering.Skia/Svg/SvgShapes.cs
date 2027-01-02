using SkiaSharp;

namespace HultUI.Rendering.Skia.Svg;

/// <summary>A point of an outline where a marker may stand, with the directions the line comes in and goes on.</summary>
internal readonly record struct SvgVertex(SKPoint At, SKPoint In, SKPoint Out)
{
    /// <summary>The way a marker turns here, in degrees: halfway between the two directions.</summary>
    public float Angle
    {
        get
        {
            SKPoint a = Unit(In), b = Unit(Out);
            if (a == SKPoint.Empty) a = b;
            if (b == SKPoint.Empty) b = a;
            SKPoint sum = a + b;
            // Straight back on itself: across it.
            if (sum.LengthSquared < 1e-8f) sum = new SKPoint(-a.Y, a.X);
            return MathF.Atan2(sum.Y, sum.X) * 180f / MathF.PI;
        }
    }

    public static SKPoint Unit(SKPoint p)
    {
        float length = p.Length;
        return length > 0 && float.IsFinite(length) ? new SKPoint(p.X / length, p.Y / length) : SKPoint.Empty;
    }
}

/// <summary>Builds an outline from an SVG file's shapes, and where its markers go when they are asked for.</summary>
internal sealed class SvgOutline(bool vertices) : IDisposable
{
    private readonly SKPathBuilder _path = new();
    private readonly List<SvgVertex>? _vertices = vertices ? [] : null;

    private SKPoint _start, _at;
    private SKPoint _firstOut;
    private int _first = -1;    // the vertex the open part began with
    private bool _open, _moved;

    public List<SvgVertex>? Vertices => _vertices;
    public SKPath Detach() => _path.Detach();
    public void Dispose() => _path.Dispose();

    public void Move(SKPoint to)
    {
        _start = _at = to;
        _open = false;
        _moved = true;
        if (_vertices is null) return;
        // A move right after another takes its place.
        _first = _vertices.Count;
        _vertices.Add(new SvgVertex(to, SKPoint.Empty, SKPoint.Empty));
        _firstOut = SKPoint.Empty;
    }

    /// <summary>A part begins where the last one began, when a file goes on after closing it.</summary>
    private void Open()
    {
        if (_open) return;
        _path.MoveTo(_at);
        _open = true;
        if (_vertices is not null && (_first < 0 || _vertices.Count > _first + 1))
        {
            _first = _vertices.Count;
            _vertices.Add(new SvgVertex(_at, SKPoint.Empty, SKPoint.Empty));
            _firstOut = SKPoint.Empty;
        }
    }

    private void Step(SKPoint leaves, SKPoint arrives, SKPoint to)
    {
        if (_vertices is not null)
        {
            var last = _vertices[^1];
            _vertices[^1] = last with { Out = leaves };
            if (_vertices.Count == _first + 1) _firstOut = leaves;
            _vertices.Add(new SvgVertex(to, arrives, SKPoint.Empty));
        }
        _at = to;
    }

    public void Line(SKPoint to)
    {
        Open();
        _path.LineTo(to);
        Step(to - _at, to - _at, to);
    }

    public void Cubic(SKPoint one, SKPoint two, SKPoint to)
    {
        Open();
        _path.CubicTo(one, two, to);
        Step(FirstAway(one - _at, two - _at, to - _at), FirstAway(to - two, to - one, to - _at), to);
    }

    public void Quad(SKPoint control, SKPoint to)
    {
        Open();
        _path.QuadTo(control, to);
        Step(FirstAway(control - _at, to - _at, default), FirstAway(to - control, to - _at, default), to);
    }

    private static SKPoint FirstAway(SKPoint a, SKPoint b, SKPoint c) =>
        a.LengthSquared > 1e-10f ? a : b.LengthSquared > 1e-10f ? b : c;

    public void Arc(float rx, float ry, float turn, bool large, bool clockwise, SKPoint to)
    {
        rx = MathF.Abs(rx);
        ry = MathF.Abs(ry);
        if (to == _at) { Open(); return; }
        if (rx == 0 || ry == 0) { Line(to); return; }
        Open();
        _path.ArcTo(rx, ry, turn, large ? SKPathArcSize.Large : SKPathArcSize.Small,
            clockwise ? SKPathDirection.Clockwise : SKPathDirection.CounterClockwise, to.X, to.Y);
        if (_vertices is null) { _at = to; return; }

        // The ellipse's middle, as the specification works it out (SVG 1.1, F.6.5), for the directions at the ends.
        float phi = turn * MathF.PI / 180f, cos = MathF.Cos(phi), sin = MathF.Sin(phi);
        float hx = (_at.X - to.X) / 2, hy = (_at.Y - to.Y) / 2;
        float x = cos * hx + sin * hy, y = -sin * hx + cos * hy;
        float needed = x * x / (rx * rx) + y * y / (ry * ry);
        if (needed > 1) { float grow = MathF.Sqrt(needed); rx *= grow; ry *= grow; }
        float below = rx * rx * y * y + ry * ry * x * x;
        float k = below <= 0 ? 0 : MathF.Sqrt(MathF.Max(0, (rx * rx * ry * ry - below) / below));
        if (large == clockwise) k = -k;
        float cx = k * rx * y / ry, cy = -k * ry * x / rx;
        SKPoint Along(float px, float py)
        {
            // At right angles to the way from the middle, in the circle the ellipse is squeezed from.
            float ux = (px - cx) / rx, uy = (py - cy) / ry;
            float tx = -uy * rx, ty = ux * ry;
            if (!clockwise) { tx = -tx; ty = -ty; }
            return new SKPoint(cos * tx - sin * ty, sin * tx + cos * ty);
        }
        Step(Along(x, y), Along(-x, -y), to);
    }

    public void Close()
    {
        if (!_open)
        {
            if (!_moved) return;
            Open();
        }
        if (_vertices is not null && _vertices.Count > _first)
        {
            var back = _start - _at;
            // The line that closes it ends at the first point, which gets a marker of its own.
            if (back.LengthSquared > 1e-10f) Step(back, back, _start);
            _vertices[^1] = _vertices[^1] with { Out = _firstOut };
            _vertices[_first] = _vertices[_first] with { In = _vertices[^1].In };
        }
        _path.Close();
        _at = _start;
        _open = _moved = false;
    }

    public SKPoint At => _at;

    /// <summary>Path data: all of it, or up to the first mistake, as SVG wants it.</summary>
    public void Data(string? data)
    {
        var s = new SvgScanner(data);
        char command = '\0', before = '\0';
        SKPoint control = default;   // the last curve's, for S and T
        s.SkipSpaces();
        if (s.Peek is not ('M' or 'm')) return;
        while (!s.AtEnd)
        {
            if (char.IsAsciiLetter(s.Peek))
            {
                command = s.Peek;
                s.Skip();
                s.SkipSpaces();
                if (command is 'Z' or 'z')
                {
                    Close();
                    before = 'Z';
                    command = '\0';
                    s.SkipSeparator();
                    continue;
                }
            }
            else if (command == '\0') return;   // numbers after a close

            bool relative = char.IsAsciiLetterLower(command);
            var from = relative ? _at : default;
            switch (char.ToUpperInvariant(command))
            {
                case 'M':
                    if (!Point(ref s, from, out var to)) return;
                    Move(to);
                    // More points after a move are lines.
                    command = relative ? 'l' : 'L';
                    break;
                case 'L':
                    if (!Point(ref s, from, out to)) return;
                    Line(to);
                    break;
                case 'H':
                    if (!s.TryNumber(out float x)) return;
                    Line(new SKPoint(from.X + x, _at.Y));
                    break;
                case 'V':
                    if (!s.TryNumber(out float y)) return;
                    Line(new SKPoint(_at.X, from.Y + y));
                    break;
                case 'C':
                    if (!Point(ref s, from, out var one) || !Point(ref s, from, out var two) || !Point(ref s, from, out to)) return;
                    Cubic(one, two, to);
                    control = two;
                    break;
                case 'S':
                    if (!Point(ref s, from, out two) || !Point(ref s, from, out to)) return;
                    Cubic(before is 'C' or 'S' ? _at + _at - control : _at, two, to);
                    control = two;
                    break;
                case 'Q':
                    if (!Point(ref s, from, out one) || !Point(ref s, from, out to)) return;
                    Quad(one, to);
                    control = one;
                    break;
                case 'T':
                    if (!Point(ref s, from, out to)) return;
                    control = before is 'Q' or 'T' ? _at + _at - control : _at;
                    Quad(control, to);
                    break;
                case 'A':
                    if (!s.TryNumber(out float rx)) return;
                    s.SkipSeparator();
                    if (!s.TryNumber(out float ry)) return;
                    s.SkipSeparator();
                    if (!s.TryNumber(out float turn)) return;
                    s.SkipSeparator();
                    if (!s.TryFlag(out bool large)) return;
                    s.SkipSeparator();
                    if (!s.TryFlag(out bool clockwise)) return;
                    s.SkipSeparator();
                    if (!Point(ref s, from, out to)) return;
                    Arc(rx, ry, turn, large, clockwise, to);
                    break;
                default:
                    return;
            }
            before = char.ToUpperInvariant(command);
            s.SkipSeparator();
        }

        static bool Point(ref SvgScanner s, SKPoint from, out SKPoint point)
        {
            point = default;
            if (!s.TryNumber(out float x)) return false;
            s.SkipSeparator();
            if (!s.TryNumber(out float y)) return false;
            s.SkipSeparator();
            point = new SKPoint(from.X + x, from.Y + y);
            return true;
        }
    }

    public void Points(string? points, bool close)
    {
        var numbers = SvgScanner.Numbers(points);
        for (int i = 0; i + 1 < numbers.Count; i += 2)
        {
            var point = new SKPoint(numbers[i], numbers[i + 1]);
            if (i == 0) Move(point); else Line(point);
        }
        if (close && numbers.Count >= 2) Close();
    }

    public void Rect(SKRect rect, float rx, float ry)
    {
        rx = MathF.Min(rx, rect.Width / 2);
        ry = MathF.Min(ry, rect.Height / 2);
        if (rx <= 0 || ry <= 0) { _path.AddRect(rect, SKPathDirection.Clockwise, 0); return; }
        // Its first point is where the top edge begins, which is where dashes are counted from.
        using var round = new SKRoundRect(rect, rx, ry);
        _path.AddRoundRect(round, SKPathDirection.Clockwise, 0);
    }

    public void Ellipse(SKPoint middle, float rx, float ry) =>
        _path.AddOval(new SKRect(middle.X - rx, middle.Y - ry, middle.X + rx, middle.Y + ry), SKPathDirection.Clockwise);
}
