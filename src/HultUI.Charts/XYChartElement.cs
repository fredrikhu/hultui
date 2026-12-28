using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Rendering;
using HultUI.Core.Styling;

namespace HultUI.Charts;

/// <summary>A reference line across a chart's plot (a percentile, a mean, a budget), with its
/// label at the plot's right end.</summary>
public readonly record struct ChartRule(double Value, string? Label);

/// <summary>
/// What the line and scatter charts share (CHARTS.md §2, §4): series of the app's own points
/// over an x axis (numbers or times) and a y axis, reference lines, markers, and the keys. Left
/// and Right move along a series in the order its points were given, Up and Down to the next
/// series at the nearest x. Layout runs once per data and size; series over more points than the
/// plot has pixels draw a reduced picture (<see cref="LineChartElement{T}"/>'s M4 rule, and one
/// marker per few pixels on a scatter chart), while hover, keys and screen readers keep every
/// point.
/// </summary>
public abstract class XYChartElement<TChart, T> : ChartElement where TChart : XYChartElement<TChart, T>
{
    private protected sealed class SeriesData(string? name, IReadOnlyList<T> points)
    {
        public string? Name = name;
        public IReadOnlyList<T> Points = points;
        public float[] Xs = [];
        public float[] Ys = [];
        public double[] XValues = [];
        public double[] YValues = [];
        public readonly CanvasPath Line = new();
        public readonly CanvasPath Area = new();
        /// <summary>A reduced line's pixel columns: each one's centre and its span, highest point
        /// (least y) to lowest, with a break as a NaN centre.</summary>
        public readonly List<(float X, float Top, float Bottom)> Columns = [];
        /// <summary>The points the line goes through, after reduction, in order.</summary>
        public readonly List<int> PathIndices = [];
        /// <summary>Whether the line was reduced (M4) and is drawn as its <see cref="Columns"/>.</summary>
        public bool Reduced;
        /// <summary>The points that get a marker, one per marker cell, when every point does.</summary>
        public int[] Marked = [];
        public int MarkedCount;
    }

    private protected readonly List<SeriesData> _series = [];
    private Func<T, double>? _x;
    private Axis _xAxis = NumberAxis.Linear();
    private Func<T, double>? _y;
    private NumberAxis _yAxis = NumberAxis.Linear();
    private readonly List<ChartRule> _rules = [];
    private protected bool _points;
    private protected bool _area;
    private bool _fromZero;
    private T? _selected;
    private bool _hasSelected;
    private Action<T>? _onSelect;

    private protected int _version;
    private int _readVersion = -1;
    private double _xlo, _xhi, _ylo, _yhi;
    private int _laidOutVersion = -1;
    private Size _laidOutSize;
    private float _laidOutScale;
    private float _scale = 1;
    private Rect _plot;
    private AxisScale? _xScale, _yScale;
    private int[] _offsets = [0];
    private StrokeStyle _gridStroke;
    private StrokeStyle _ruleStroke;
    private ChartTheme? _strokeTheme;
    private StrokeStyle _lineStroke;
    private bool _measured;

    private protected XYChartElement() { }

    private TChart Self => (TChart)this;

    // ── What a kind answers ──

    /// <summary>Whether the series are joined by lines (a line chart) or only marked (scatter).</summary>
    private protected abstract bool DrawsLines { get; }

    /// <summary>Whether every point gets its series' marker.</summary>
    private protected abstract bool MarksEveryPoint { get; }

    /// <summary>The size of one marker.</summary>
    private protected virtual float MarkerSize => Theme.MarkerSize;

    // ── The builder ──

    /// <summary>The first series' points.</summary>
    public TChart Points(IReadOnlyList<T> points)
    {
        if (_series.Count == 0) _series.Add(new SeriesData(null, points ?? []));
        else _series[0].Points = points ?? [];
        _version++;
        return Self;
    }

    /// <summary>The first series' name, for the legend and screen readers.</summary>
    public TChart SeriesName(string? name)
    {
        if (_series.Count == 0) _series.Add(new SeriesData(name, []));
        else _series[0].Name = name;
        _version++;
        return Self;
    }

    /// <summary>Another series, drawn in the palette's next colour and marker.</summary>
    public TChart Series(string name, IReadOnlyList<T> points)
    {
        if (_series.Count == 0) _series.Add(new SeriesData(null, []));
        _series.Add(new SeriesData(name, points ?? []));
        _version++;
        return Self;
    }

    /// <summary>Each point's x, on a number axis.</summary>
    public TChart X(Func<T, double> x, NumberAxis? axis = null)
    {
        _x = x;
        _xAxis = axis ?? NumberAxis.Linear();
        _version++;
        return Self;
    }

    /// <summary>Each point's x, a time.</summary>
    public TChart X(Func<T, DateTime> x, TimeAxis? axis = null)
    {
        _x = p => TimeAxis.ToValue(x(p));
        _xAxis = axis ?? TimeAxis.Auto();
        _version++;
        return Self;
    }

    /// <summary>Each point's x, a time with its offset.</summary>
    public TChart X(Func<T, DateTimeOffset> x, TimeAxis? axis = null)
    {
        _x = p => TimeAxis.ToValue(x(p));
        _xAxis = axis ?? TimeAxis.Auto();
        _version++;
        return Self;
    }

    /// <summary>Each point's y.</summary>
    public TChart Y(Func<T, double> y, NumberAxis? axis = null)
    {
        _y = y;
        _yAxis = axis ?? NumberAxis.Linear();
        _version++;
        return Self;
    }

    /// <summary>A reference line across the plot at <paramref name="y"/> (a percentile, a
    /// budget), labelled at its right end; without a label, the value is. The y axis reaches it.</summary>
    public TChart Rule(double y, string? label = null)
    {
        _rules.Add(new ChartRule(y, label));
        _version++;
        return Self;
    }

    /// <summary>Whether the y axis starts at zero, to show size rather than change.</summary>
    public TChart FromZero(bool fromZero = true) { _fromZero = fromZero; _version++; return Self; }

    /// <summary>The selected point, drawn ringed; null for none.</summary>
    public TChart Selected(T? point) { _selected = point; _hasSelected = point is not null; return Self; }

    /// <summary>Called with the point a click or Enter selects.</summary>
    public TChart OnSelect(Action<T> onSelect) { _onSelect = onSelect; return Self; }

    /// <summary>This chart's own look over the theme's.</summary>
    public TChart WithStyle(ChartStyle? style) { Style = style; return Self; }

    /// <summary>The reference lines, in the order given.</summary>
    public IReadOnlyList<ChartRule> Rules => _rules;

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

    /// <summary>The plot's box in content coordinates, once laid out.</summary>
    internal Rect Plot => _plot;

    /// <summary>The scales, once laid out.</summary>
    internal AxisScale? XScale => _xScale;
    internal AxisScale? YScale => _yScale;

    /// <summary>How many points series <paramref name="series"/>'s line goes through after the
    /// reduction, and how many of its points are marked.</summary>
    internal (IReadOnlyList<int> PathPoints, int Marked) Drawn(int series)
    {
        EnsureLayout(ContentSize);
        return (_series[series].PathIndices, _series[series].MarkedCount);
    }

    /// <summary>Lays the chart out for <paramref name="size"/>, once per data and size, measuring the
    /// y labels with the frame's render context (<paramref name="ctx"/>); before the first frame it
    /// estimates them, and the frame lays out again.</summary>
    private protected void EnsureLayout(Size size, IRenderContext? ctx = null)
    {
        bool measuring = ctx is not null && !_measured;
        float scale = OverlayHost is IDisplayScaleHost { DisplayScale: > 0f and var s } ? s : 1f;
        if (_laidOutVersion == _version && _laidOutSize == size && _laidOutScale == scale && !measuring) return;
        _measured = ctx is not null;
        _laidOutVersion = _version;
        _laidOutSize = size;
        _laidOutScale = _scale = scale;

        // Values first (once per data: a resize reads none), then the scales, then pixels.
        ReadValues();
        double xlo = _xlo, xhi = _xhi, ylo = _ylo, yhi = _yhi;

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
        float cell = Math.Max(1f, MarkerSize / 3f);
        foreach (var series in _series)
        {
            int n = series.Points.Count;
            for (int i = 0; i < n; i++)
            {
                series.Xs[i] = _xScale.Position(series.XValues[i], _plot.X, _plot.Right);
                series.Ys[i] = _yScale.Position(series.YValues[i], _plot.Bottom, _plot.Y);
            }
            series.Line.Clear();
            series.Area.Clear();
            series.Columns.Clear();
            series.PathIndices.Clear();
            // Columns are device pixels: at 150 % a layout pixel is one and a half of them.
            series.Reduced = DrawsLines && n > 4 * plotWidth * _scale;
            if (DrawsLines) TracePath(series, baseY, reduce: series.Reduced);
            series.MarkedCount = 0;
            if (MarksEveryPoint) MarkCells(series, cell);
        }
    }

    /// <summary>Reads every point's x and y through the app's selectors, and their ranges, once
    /// per data.</summary>
    private void ReadValues()
    {
        if (_readVersion == _version) return;
        _readVersion = _version;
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
        foreach (var rule in _rules)
            if (double.IsFinite(rule.Value)) { ylo = Math.Min(ylo, rule.Value); yhi = Math.Max(yhi, rule.Value); }
        if (xlo > xhi) xlo = xhi = double.NaN;
        if (ylo > yhi) ylo = yhi = double.NaN;
        (_xlo, _xhi, _ylo, _yhi) = (xlo, xhi, ylo, yhi);
    }

    /// <summary>
    /// Fills the series' line (and area) path. Reduced, a run of points inside one pixel column
    /// keeps its first, lowest, highest and last (the M4 rule), in the order they came: the same
    /// picture from at most four points a column. Drawn, that picture is each column's span from
    /// its lowest point to its highest (and to where the column before it ended), so a reduced line
    /// is drawn as those spans (<see cref="SeriesData.Columns"/>), a rectangle each: stroking the
    /// zig-zag of 100,000 frame times cost 13 ms a frame on the CPU, filling its outline with
    /// antialiasing 8 ms, the rectangles under 1. A point that is not a number breaks the line.
    /// </summary>
    private void TracePath(SeriesData series, float baseY, bool reduce)
    {
        bool drawing = false;
        float lastX = 0;
        int n = series.Points.Count;
        bool areaFromPoints = _area && !reduce;

        void Emit(int i)
        {
            var at = new Point(series.Xs[i], series.Ys[i]);
            if (!drawing)
            {
                series.Line.MoveTo(at);
                if (areaFromPoints) series.Area.MoveTo(new Point(at.X, baseY)).LineTo(at);
                drawing = true;
            }
            else
            {
                series.Line.LineTo(at);
                if (areaFromPoints) series.Area.LineTo(at);
            }
            lastX = at.X;
            series.PathIndices.Add(i);
        }

        // Where the column before ended, so a column's span reaches it: the line between them.
        float previousLast = float.NaN;

        void Break()
        {
            if (drawing && areaFromPoints) series.Area.LineTo(new Point(lastX, baseY)).Close();
            drawing = false;
            if (reduce && series.Columns.Count > 0 && !float.IsNaN(series.Columns[^1].X)) series.Columns.Add((float.NaN, 0, 0));
            previousLast = float.NaN;
        }

        if (!reduce)
        {
            for (int i = 0; i < n; i++)
            {
                if (!double.IsFinite(series.XValues[i]) || !double.IsFinite(series.YValues[i])) { Break(); continue; }
                Emit(i);
            }
            Break();
            return;
        }

        int column = int.MinValue, first = -1, last = -1, low = -1, high = -1;
        void Flush()
        {
            if (first < 0) return;
            // The four in the order they came, each once.
            Span<int> keep = [first, low, high, last];
            keep.Sort();
            int prev = -1;
            foreach (int i in keep)
            {
                if (i == prev) continue;
                Emit(i);
                prev = i;
            }
            float top = series.Ys[high], bottom = series.Ys[low];
            if (!float.IsNaN(previousLast)) { top = Math.Min(top, previousLast); bottom = Math.Max(bottom, previousLast); }
            series.Columns.Add(((column + 0.5f) / _scale, top, bottom));
            previousLast = series.Ys[last];
            first = last = low = high = -1;
        }

        for (int i = 0; i < n; i++)
        {
            if (!double.IsFinite(series.XValues[i]) || !double.IsFinite(series.YValues[i]))
            {
                Flush();
                Break();
                column = int.MinValue;
                continue;
            }
            int col = (int)MathF.Floor(series.Xs[i] * _scale);
            if (col != column)
            {
                Flush();
                column = col;
                first = low = high = i;
            }
            last = i;
            // Screen y grows down: the lowest value is the largest y.
            if (series.Ys[i] > series.Ys[low]) low = i;
            if (series.Ys[i] < series.Ys[high]) high = i;
        }
        Flush();
        Break();
    }

    /// <summary>Picks the points that get a marker: the first in each <paramref name="cell"/>-pixel
    /// square, so 100,000 points draw as at most one marker per few pixels.</summary>
    private static void MarkCells(SeriesData series, float cell)
    {
        int n = series.Points.Count;
        if (series.Marked.Length < n) series.Marked = new int[n];
        var seen = new HashSet<long>();
        for (int i = 0; i < n; i++)
        {
            if (!double.IsFinite(series.XValues[i]) || !double.IsFinite(series.YValues[i])) continue;
            long cx = (long)MathF.Floor(series.Xs[i] / cell), cy = (long)MathF.Floor(series.Ys[i] / cell);
            if (!seen.Add((cx << 32) ^ (cy & 0xffffffffL))) continue;
            series.Marked[series.MarkedCount++] = i;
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
            _ruleStroke = StrokeStyle.Dashed(1.5f, 6, 4);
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
        float markerSize = MarkerSize;
        for (int s = 0; s < _series.Count; s++)
        {
            var series = _series[s];
            var color = Theme.SeriesColor(s);
            if (DrawsLines && series.Reduced) DrawColumns(c, series, color);
            else if (DrawsLines)
            {
                if (_area) c.FillPath(series.Area, ChartColors.WithAlpha(color, 0.15));
                c.StrokePath(series.Line, color, _lineStroke);
            }
            var shape = Theme.SeriesMarker(s);
            for (int k = 0; k < series.MarkedCount; k++)
            {
                int i = series.Marked[k];
                Markers.Draw(c, shape, new Point(series.Xs[i], series.Ys[i]), markerSize, color);
            }
            // The hovered, current and selected points, ringed, whatever was marked; each once.
            Span<int> stated = [HoveredPoint, SelectedPoint, HasFocus ? CurrentPoint : -1];
            for (int k = 0; k < stated.Length; k++)
            {
                int flat = stated[k];
                if (flat < _offsets[s] || flat >= _offsets[s + 1]) continue;
                if ((k > 0 && stated[0] == flat) || (k > 1 && stated[1] == flat)) continue;
                int i = flat - _offsets[s];
                if (!double.IsFinite(series.YValues[i]) || !double.IsFinite(series.XValues[i])) continue;
                var at = new Point(series.Xs[i], series.Ys[i]);
                float size2 = flat == HoveredPoint ? Theme.MarkerSize * 1.4f : Theme.MarkerSize;
                Markers.Draw(c, shape, at, size2, color);
                float ring = Theme.MarkerSize + 4;
                DrawStates(c, flat, new Rect(at.X - ring / 2, at.Y - ring / 2, ring, ring), ring / 2);
            }
        }

        // Reference lines, over the series, labelled at the right end above the line.
        foreach (var rule in _rules)
        {
            if (!double.IsFinite(rule.Value)) continue;
            float y = MathF.Floor(_yScale.Position(rule.Value, _plot.Bottom, _plot.Y)) + 0.5f;
            c.DrawLine(new Point(_plot.X, y), new Point(_plot.Right, y), Theme.RuleColor, _ruleStroke);
            string label = RuleLabel(rule);
            var style = tick with { TextColor = Theme.RuleColor };
            float w = ctx.MeasureText(label, style).Width;
            c.DrawTextLine(label, new Point(_plot.Right - w - 2, y - Theme.TickFontSize * 1.45f), style);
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
                x += c.DrawTextLine(_series[s].Name ?? ChartStrings.Current.Series(s + 1), new Point(x, y), text) + 16;
            }
        }
    }

    /// <summary>Draws a reduced line as its columns' spans, half the line's width past each end and
    /// each side; with an area, a pixel-wide fill under each column, the columns not overlapping.</summary>
    private void DrawColumns(ICanvasDrawingContext c, SeriesData series, Color color)
    {
        float half = Theme.LineWidth / 2, pixel = 1 / _scale;
        if (_area)
        {
            var fill = ChartColors.WithAlpha(color, 0.15);
            double yBase = _yScale!.IsLog ? _yScale.Min : Math.Clamp(0, _yScale.Min, _yScale.Max);
            float baseY = _yScale.Position(yBase, _plot.Bottom, _plot.Y);
            foreach (var (x, top, _) in series.Columns)
                if (!float.IsNaN(x) && baseY > top) c.DrawRect(new Rect(x - pixel / 2, top, pixel, baseY - top), fill);
        }
        foreach (var (x, top, bottom) in series.Columns)
            if (!float.IsNaN(x)) c.DrawRect(new Rect(x - pixel / 2 - half, top - half, pixel + 2 * half, bottom - top + 2 * half), color);
    }

    private string RuleLabel(ChartRule rule) => rule.Label is null
        ? _yAxis.FormatValue(rule.Value)
        : $"{rule.Label} {_yAxis.FormatValue(rule.Value)}";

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
            var xs = series.Xs;
            var ys = series.Ys;
            for (int i = 0; i < xs.Length; i++)
            {
                float dx = xs[i] - local.X;
                if (dx * dx >= bestDistance || !double.IsFinite(series.YValues[i])) continue;
                float dy = ys[i] - local.Y;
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
        string what = ChartStrings.Current.XYChart(PointCount, _series.Count, _yAxis.TitleText, _xAxis.TitleText);
        return _rules.Count == 0 ? what : ChartStrings.Current.WithLines(what, [.. _rules.Select(RuleLabel)]);
    }

    // ── Rebuilds ──

    /// <summary>A reduced line's columns are device pixels: another scale lays it out again.</summary>
    internal override void OnDisplayScaleChanged()
    {
        _laidOutVersion = -1;
        MarkPaintDirty();
    }

    internal override void OnStringsChanged()
    {
        _version++;   // the axes' and labels' text is made once per data: in the new language and culture now
        base.OnStringsChanged();
    }

    internal override void PatchFrom(Element source)
    {
        base.PatchFrom(source);
        if (source is not XYChartElement<TChart, T> s) return;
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
        _rules.Clear();
        _rules.AddRange(s._rules);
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
