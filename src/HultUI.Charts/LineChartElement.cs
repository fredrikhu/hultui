using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Rendering;
using HultUI.Core.Styling;

namespace HultUI.Charts;

/// <summary>
/// A line chart over the app's own points (CHARTS.md §2): one or more series sharing an x axis
/// (numbers or times) and a y axis, drawn as retained paths rebuilt only when the data or the size
/// changes, with optional markers and a filled area. Left and Right move along a series, Up and
/// Down to the next series at the nearest x. Built with <see cref="Chart.Line{T}"/>.
/// </summary>
public sealed class LineChartElement<T> : ChartElement
{
    private sealed class SeriesData(string? name, IReadOnlyList<T> points)
    {
        public string? Name = name;
        public IReadOnlyList<T> Points = points;
        public float[] Xs = [];
        public float[] Ys = [];
        public double[] XValues = [];
        public double[] YValues = [];
        public readonly CanvasPath Line = new();
        public readonly CanvasPath Area = new();
    }

    private readonly List<SeriesData> _series = [];
    private Func<T, double>? _x;
    private Axis _xAxis = NumberAxis.Linear();
    private Func<T, double>? _y;
    private NumberAxis _yAxis = NumberAxis.Linear();
    private bool _points;
    private bool _area;
    private bool _fromZero;
    private T? _selected;
    private bool _hasSelected;
    private Action<T>? _onSelect;

    private int _version;
    private int _laidOutVersion = -1;
    private Size _laidOutSize;
    private Rect _plot;
    private AxisScale? _xScale, _yScale;
    private int[] _offsets = [0];
    private StrokeStyle _gridStroke;
    private ChartTheme? _strokeTheme;
    private StrokeStyle _lineStroke;
    private bool _measured;

    internal LineChartElement() { }

    // ── The builder ──

    /// <summary>The first series' points.</summary>
    public LineChartElement<T> Points(IReadOnlyList<T> points)
    {
        if (_series.Count == 0) _series.Add(new SeriesData(null, points ?? []));
        else _series[0].Points = points ?? [];
        _version++;
        return this;
    }

    /// <summary>The first series' name, for the legend and screen readers.</summary>
    public LineChartElement<T> SeriesName(string? name)
    {
        if (_series.Count == 0) _series.Add(new SeriesData(name, []));
        else _series[0].Name = name;
        _version++;
        return this;
    }

    /// <summary>Another series, drawn in the palette's next colour and marker.</summary>
    public LineChartElement<T> Series(string name, IReadOnlyList<T> points)
    {
        if (_series.Count == 0) _series.Add(new SeriesData(null, []));
        _series.Add(new SeriesData(name, points ?? []));
        _version++;
        return this;
    }

    /// <summary>Each point's x, on a number axis.</summary>
    public LineChartElement<T> X(Func<T, double> x, NumberAxis? axis = null)
    {
        _x = x;
        _xAxis = axis ?? NumberAxis.Linear();
        _version++;
        return this;
    }

    /// <summary>Each point's x, a time.</summary>
    public LineChartElement<T> X(Func<T, DateTime> x, TimeAxis? axis = null)
    {
        _x = p => TimeAxis.ToValue(x(p));
        _xAxis = axis ?? TimeAxis.Auto();
        _version++;
        return this;
    }

    /// <summary>Each point's x, a time with its offset.</summary>
    public LineChartElement<T> X(Func<T, DateTimeOffset> x, TimeAxis? axis = null)
    {
        _x = p => TimeAxis.ToValue(x(p));
        _xAxis = axis ?? TimeAxis.Auto();
        _version++;
        return this;
    }

    /// <summary>Each point's y.</summary>
    public LineChartElement<T> Y(Func<T, double> y, NumberAxis? axis = null)
    {
        _y = y;
        _yAxis = axis ?? NumberAxis.Linear();
        _version++;
        return this;
    }

    /// <summary>Whether every point gets its series' marker; the hovered, current and selected
    /// points always do.</summary>
    public LineChartElement<T> ShowPoints(bool show = true) { _points = show; _version++; return this; }

    /// <summary>Whether the area under each line is filled, lightly.</summary>
    public LineChartElement<T> Area(bool fill = true) { _area = fill; _version++; return this; }

    /// <summary>Whether the y axis starts at zero, to show size rather than change.</summary>
    public LineChartElement<T> FromZero(bool fromZero = true) { _fromZero = fromZero; _version++; return this; }

    /// <summary>The selected point, drawn ringed; null for none.</summary>
    public LineChartElement<T> Selected(T? point) { _selected = point; _hasSelected = point is not null; return this; }

    /// <summary>Called with the point a click or Enter selects.</summary>
    public LineChartElement<T> OnSelect(Action<T> onSelect) { _onSelect = onSelect; return this; }

    /// <summary>This chart's own look over the theme's.</summary>
    public LineChartElement<T> WithStyle(ChartStyle? style) { Style = style; return this; }

    // ── Layout ──

    internal override Size MeasureContent(float availableWidth, float availableHeight, IMeasureContext ctx) =>
        new(float.IsFinite(availableWidth) ? Math.Max(160, availableWidth) : 320,
            float.IsFinite(availableHeight) && availableHeight > 0 ? Math.Max(100, availableHeight) : 200);

    private bool HasLegend => _series.Count > 1;

    private ResolvedInheritedStyle TickStyle => ResolvedInherited with
    {
        FontSize = Theme.TickFontSize,
        TextColor = Theme.TickTextColor,
        FontWeight = FontWeight.Regular,
        TextAlign = TextAlign.Start,
    };

    private Size ContentSize => new(Layout.AbsoluteContentBox.Width, Layout.AbsoluteContentBox.Height);

    /// <summary>Lays the chart out for <paramref name="size"/>, once per data and size, measuring the
    /// y labels with the frame's render context (<paramref name="ctx"/>); before the first frame it
    /// estimates them, and the frame lays out again.</summary>
    private void EnsureLayout(Size size, IRenderContext? ctx = null)
    {
        bool measuring = ctx is not null && !_measured;
        if (_laidOutVersion == _version && _laidOutSize == size && !measuring) return;
        _measured = ctx is not null;
        _laidOutVersion = _version;
        _laidOutSize = size;

        // Values first, then the scales, then pixels.
        double xlo = double.PositiveInfinity, xhi = double.NegativeInfinity;
        double ylo = double.PositiveInfinity, yhi = double.NegativeInfinity;
        if (_offsets.Length != _series.Count + 1) _offsets = new int[_series.Count + 1];
        for (int s = 0; s < _series.Count; s++)
        {
            var series = _series[s];
            int n = series.Points.Count;
            _offsets[s + 1] = _offsets[s] + n;
            if (series.XValues.Length != n)
            {
                series.XValues = new double[n];
                series.YValues = new double[n];
                series.Xs = new float[n];
                series.Ys = new float[n];
            }
            for (int i = 0; i < n; i++)
            {
                var p = series.Points[i];
                double x = _x is null ? i : _x(p), y = _y is null ? double.NaN : _y(p);
                series.XValues[i] = x;
                series.YValues[i] = y;
                if (double.IsFinite(x)) { xlo = Math.Min(xlo, x); xhi = Math.Max(xhi, x); }
                if (double.IsFinite(y)) { ylo = Math.Min(ylo, y); yhi = Math.Max(yhi, y); }
            }
        }
        if (xlo > xhi) xlo = xhi = double.NaN;
        if (ylo > yhi) ylo = yhi = double.NaN;

        float pad = Theme.Padding;
        float legend = HasLegend ? Theme.TickFontSize * 2f : 0;
        float bottom = Theme.TickFontSize * 1.9f + (_xAxis.TitleText is null ? 0 : Theme.TickFontSize * 1.6f);
        float top = pad + legend + (_yAxis.TitleText is null ? Theme.TickFontSize * 0.6f : Theme.TickFontSize * 1.8f);
        float plotHeight = Math.Max(20, size.Height - top - pad - bottom);
        _yScale = _yAxis.Fit(ylo, yhi, Math.Max(2, (int)(plotHeight / 40)), includeZero: _fromZero);

        var tick = TickStyle;
        float yLabels = 0;
        foreach (var t in _yScale.Ticks)
            yLabels = Math.Max(yLabels, ctx is null ? t.Label.Length * Theme.TickFontSize * 0.55f : ctx.MeasureText(t.Label, tick).Width);
        float left = pad + yLabels + 8;
        float plotWidth = Math.Max(20, size.Width - left - pad - 8);
        _plot = new Rect(left, top, plotWidth, plotHeight);
        _xScale = _xAxis.Fit(xlo, xhi, Math.Max(2, (int)(plotWidth / 75)));

        double yBase = _yScale.IsLog ? _yScale.Min : Math.Clamp(0, _yScale.Min, _yScale.Max);
        float baseY = _yScale.Position(yBase, _plot.Bottom, _plot.Y);
        foreach (var series in _series)
        {
            series.Line.Clear();
            series.Area.Clear();
            bool drawing = false;
            float lastX = 0;
            for (int i = 0; i < series.Points.Count; i++)
            {
                double x = series.XValues[i], y = series.YValues[i];
                float px = _xScale.Position(x, _plot.X, _plot.Right), py = _yScale.Position(y, _plot.Bottom, _plot.Y);
                series.Xs[i] = px;
                series.Ys[i] = py;
                if (!double.IsFinite(x) || !double.IsFinite(y))
                {
                    if (drawing && _area) series.Area.LineTo(new Point(lastX, baseY)).Close();
                    drawing = false; // a gap in the data is a gap in the line
                    continue;
                }
                if (!drawing)
                {
                    series.Line.MoveTo(new Point(px, py));
                    if (_area) series.Area.MoveTo(new Point(px, baseY)).LineTo(new Point(px, py));
                    drawing = true;
                }
                else
                {
                    series.Line.LineTo(new Point(px, py));
                    if (_area) series.Area.LineTo(new Point(px, py));
                }
                lastX = px;
            }
            if (drawing && _area) series.Area.LineTo(new Point(lastX, baseY)).Close();
        }
    }

    // ── Drawing ──

    private protected override void Draw(IRenderContext ctx, ICanvasDrawingContext c, Point origin, Size size)
    {
        EnsureLayout(size, ctx);
        if (_xScale is null || _yScale is null) return;
        if (!ReferenceEquals(_strokeTheme, Theme))
        {
            _strokeTheme = Theme;
            _gridStroke = Theme.GridDashes.Count >= 2 ? StrokeStyle.Dashed(1, Theme.GridDashes[0], Theme.GridDashes[1]) : new StrokeStyle(1);
            _lineStroke = new StrokeStyle(Theme.LineWidth) { Cap = LineCap.Round, Join = LineJoin.Round };
        }
        var tick = TickStyle;

        // Grid and y labels.
        foreach (var t in _yScale.Ticks)
        {
            float y = MathF.Floor(_yScale.Position(t.Value, _plot.Bottom, _plot.Y)) + 0.5f;
            c.DrawLine(new Point(_plot.X, y), new Point(_plot.Right, y), Theme.GridColor, _gridStroke);
            float w = ctx.MeasureText(t.Label, tick).Width;
            c.DrawTextLine(t.Label, new Point(_plot.X - 8 - w, y - Theme.TickFontSize * 0.7f), tick);
        }
        if (_yAxis.TitleText is { } yTitle)
            c.DrawTextLine(yTitle, new Point(Theme.Padding, _plot.Y - Theme.TickFontSize * 1.8f), tick);

        // Series.
        for (int s = 0; s < _series.Count; s++)
        {
            var series = _series[s];
            var color = Theme.SeriesColor(s);
            if (_area) c.FillPath(series.Area, ChartColors.WithAlpha(color, 0.15));
            c.StrokePath(series.Line, color, _lineStroke);
            var shape = Theme.SeriesMarker(s);
            for (int i = 0; i < series.Points.Count; i++)
            {
                int flat = _offsets[s] + i;
                bool marked = _points || flat == HoveredPoint || flat == SelectedPoint || (HasFocus && flat == CurrentPoint);
                if (!marked || !double.IsFinite(series.YValues[i]) || !double.IsFinite(series.XValues[i])) continue;
                var at = new Point(series.Xs[i], series.Ys[i]);
                float size2 = flat == HoveredPoint ? Theme.MarkerSize * 1.4f : Theme.MarkerSize;
                Markers.Draw(c, shape, at, size2, color);
                float ring = Theme.MarkerSize + 4;
                DrawStates(c, flat, new Rect(at.X - ring / 2, at.Y - ring / 2, ring, ring), ring / 2);
            }
        }

        // X axis.
        float axisY = MathF.Floor(_plot.Bottom) + 0.5f;
        c.DrawLine(new Point(_plot.X, axisY), new Point(_plot.Right, axisY), Theme.AxisColor, 1);
        float lastRight = float.NegativeInfinity;
        foreach (var t in _xScale.Ticks)
        {
            float x = _xScale.Position(t.Value, _plot.X, _plot.Right);
            c.DrawLine(new Point(x, axisY), new Point(x, axisY + 4), Theme.AxisColor, 1);
            float w = ctx.MeasureText(t.Label, tick).Width;
            float left = x - w / 2;
            if (left < lastRight + 8) continue;
            c.DrawTextLine(t.Label, new Point(left, _plot.Bottom + Theme.TickFontSize * 0.45f + 4), tick);
            lastRight = left + w;
        }
        if (_xAxis.TitleText is { } xTitle)
            ctx.DrawText(xTitle, new Rect(origin.X + _plot.X, origin.Y + _plot.Bottom + Theme.TickFontSize * 2.1f, _plot.Width, Theme.TickFontSize * 1.4f),
                tick with { TextAlign = TextAlign.End }, TextOverflow.Ellipsis, 1);

        // Legend: marker and name per series, along the top.
        if (HasLegend)
        {
            float x = _plot.X;
            float y = Theme.Padding + Theme.TickFontSize * 0.2f;
            var text = tick with { TextColor = Theme.TextColor };
            for (int s = 0; s < _series.Count; s++)
            {
                Markers.Draw(c, Theme.SeriesMarker(s), new Point(x + 5, y + Theme.TickFontSize * 0.7f), Theme.MarkerSize, Theme.SeriesColor(s));
                x += 14;
                x += c.DrawTextLine(_series[s].Name ?? $"Series {s + 1}", new Point(x, y), text) + 16;
            }
        }
    }

    // ── Points ──

    private (int Series, int Index) Locate(int flat)
    {
        for (int s = 0; s < _series.Count; s++)
            if (flat < _offsets[s + 1]) return (s, flat - _offsets[s]);
        return (-1, -1);
    }

    private protected override int PointCount
    {
        get
        {
            int n = 0;
            foreach (var s in _series) n += s.Points.Count;
            return n;
        }
    }

    private protected override string PointLabel(int index)
    {
        EnsureLayout(ContentSize);
        var (s, i) = Locate(index);
        if (s < 0) return "";
        var series = _series[s];
        string point = $"{_xAxis.FormatValue(series.XValues[i])}, {_yAxis.FormatValue(series.YValues[i])}";
        return series.Name is null ? point : $"{series.Name}, {point}";
    }

    private protected override Rect PointRect(int index)
    {
        EnsureLayout(ContentSize);
        var (s, i) = Locate(index);
        if (s < 0) return default;
        float r = Theme.MarkerSize + 4;
        return new Rect(_series[s].Xs[i] - r / 2, _series[s].Ys[i] - r / 2, r, r);
    }

    private protected override int PointAt(Point local)
    {
        EnsureLayout(ContentSize);
        if (local.X < _plot.X - 8 || local.X > _plot.Right + 8 || local.Y < _plot.Y - 8 || local.Y > _plot.Bottom + 8) return -1;
        int best = -1;
        float bestDistance = 16 * 16;
        for (int s = 0; s < _series.Count; s++)
        {
            var series = _series[s];
            for (int i = 0; i < series.Points.Count; i++)
            {
                if (!double.IsFinite(series.YValues[i])) continue;
                float dx = series.Xs[i] - local.X, dy = series.Ys[i] - local.Y;
                float d = dx * dx + dy * dy;
                if (d < bestDistance) { bestDistance = d; best = _offsets[s] + i; }
            }
        }
        return best;
    }

    private protected override int Step(int current, KeyCode key)
    {
        EnsureLayout(ContentSize);
        var (s, i) = Locate(current);
        if (s < 0) return current;
        int count = _series[s].Points.Count;
        switch (key)
        {
            case KeyCode.Left: return i > 0 ? current - 1 : current;
            case KeyCode.Right: return i < count - 1 ? current + 1 : current;
            case KeyCode.Up:
            case KeyCode.Down:
            {
                int to = key == KeyCode.Up ? s - 1 : s + 1;
                if (to < 0 || to >= _series.Count || _series[to].Points.Count == 0) return current;
                double x = _series[s].XValues[i];
                var other = _series[to];
                int nearest = 0;
                double best = double.PositiveInfinity;
                for (int j = 0; j < other.Points.Count; j++)
                {
                    double d = Math.Abs(other.XValues[j] - x);
                    if (d < best) { best = d; nearest = j; }
                }
                return _offsets[to] + nearest;
            }
            default: return current;
        }
    }

    private protected override int SelectedPoint
    {
        get
        {
            if (!_hasSelected) return -1;
            var cmp = EqualityComparer<T>.Default;
            int flat = 0;
            foreach (var series in _series)
            {
                for (int i = 0; i < series.Points.Count; i++, flat++)
                    if (cmp.Equals(series.Points[i], _selected)) return flat;
            }
            return -1;
        }
    }

    private protected override void SelectPoint(int index)
    {
        var (s, i) = Locate(index);
        if (s >= 0) _onSelect?.Invoke(_series[s].Points[i]);
    }

    private protected override string Describe()
    {
        int n = PointCount;
        string what = n == 1 ? "1 point" : $"{n} points";
        if (_series.Count > 1) what += $" in {_series.Count} series";
        if (_yAxis.TitleText is { } y) what += $", {y}";
        if (_xAxis.TitleText is { } x) what += $" by {x}";
        return what;
    }

    // ── Rebuilds ──

    private protected override bool PatchMarksOwnLayout => GetType() == typeof(LineChartElement<T>);

    internal override void PatchFrom(Element source)
    {
        base.PatchFrom(source);
        if (source is not LineChartElement<T> s) return;
        int oldCount = PointCount;
        // The series' paths are kept and refilled; only their data is copied.
        while (_series.Count > s._series.Count) _series.RemoveAt(_series.Count - 1);
        for (int i = 0; i < s._series.Count; i++)
        {
            if (i < _series.Count)
            {
                _series[i].Name = s._series[i].Name;
                _series[i].Points = s._series[i].Points;
            }
            else _series.Add(new SeriesData(s._series[i].Name, s._series[i].Points));
        }
        _x = s._x;
        _xAxis = s._xAxis;
        _y = s._y;
        _yAxis = s._yAxis;
        _points = s._points;
        _area = s._area;
        _fromZero = s._fromZero;
        _selected = s._selected;
        _hasSelected = s._hasSelected;
        _onSelect = s._onSelect;
        _version++;
        DataChanged(oldCount);
    }
}
