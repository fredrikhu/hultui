using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Rendering;
using HultUI.Core.Styling;

namespace HultUI.Charts;

/// <summary>One bar of a histogram: the values from <see cref="Start"/> up to
/// <see cref="End"/> (the last bin includes its end), and how many there were.</summary>
public readonly record struct HistogramBin(double Start, double End, int Count);

/// <summary>
/// A histogram of values (CHARTS.md §1: the distribution of one benchmark's measurements): the
/// values counted into bins with round edges, drawn as vertical bars over the value axis, with
/// reference lines (the mean, the median) at their values. Left and Right move between bins.
/// Without <see cref="Bins(int)"/> the bin width follows Freedman and Diaconis (twice the
/// interquartile range over the cube root of the count), rounded to 1, 2, 2.5 or 5 × 10ⁿ, between
/// 5 and 50 bins. On a log axis the bins are even in log space. Built with
/// <c>Chart.Histogram</c>.
/// </summary>
public sealed class HistogramElement : ChartElement
{
    private IReadOnlyList<double> _values = [];
    private NumberAxis _axis = NumberAxis.Linear();
    private int? _binCount;
    private readonly List<ChartRule> _rules = [];
    private string? _one, _many;   // the app's words; null for the table's
    private string? _countTitle;
    private HistogramBin? _selected;
    private Action<HistogramBin>? _onSelect;

    private int _version;
    private int _binnedVersion = -1;
    private HistogramBin[] _bins = [];
    private int _total;
    private int _laidOutVersion = -1;
    private Size _laidOutSize;
    private bool _measured;
    private Rect _plot;
    private AxisScale? _xScale, _yScale;
    private ChartTheme? _strokeTheme;
    private StrokeStyle _gridStroke, _ruleStroke;

    internal HistogramElement() { }

    // ── The builder ──

    /// <summary>The values to count.</summary>
    public HistogramElement Values(IReadOnlyList<double> values) { _values = values ?? []; _version++; return this; }

    /// <summary>The value axis (<see cref="NumberAxis.Duration"/> for times); its title names it.</summary>
    public HistogramElement Axis(NumberAxis axis) { _axis = axis ?? NumberAxis.Linear(); _version++; return this; }

    /// <summary>About how many bins: the width is rounded, so the count can differ by one or two.</summary>
    public HistogramElement Bins(int count) { _binCount = Math.Clamp(count, 1, 500); _version++; return this; }

    /// <summary>A reference line at <paramref name="value"/>, labelled at the plot's top.</summary>
    public HistogramElement Rule(double value, string? label = null) { _rules.Add(new ChartRule(value, label)); _version++; return this; }

    /// <summary>What one value is called, for tooltips and screen readers: "12 measurements".</summary>
    public HistogramElement Noun(string one, string many) { _one = one; _many = many; return this; }

    /// <summary>The count axis's title.</summary>
    public HistogramElement CountTitle(string? title) { _countTitle = title; _version++; return this; }

    /// <summary>The selected bin, drawn ringed; null for none.</summary>
    public HistogramElement Selected(HistogramBin? bin) { _selected = bin; return this; }

    /// <summary>Called with the bin a click or Enter selects.</summary>
    public HistogramElement OnSelect(Action<HistogramBin> onSelect) { _onSelect = onSelect; return this; }

    /// <summary>This chart's own look over the theme's.</summary>
    public HistogramElement WithStyle(ChartStyle? style) { Style = style; return this; }

    /// <summary>The bins, low to high.</summary>
    public IReadOnlyList<HistogramBin> BinList
    {
        get { EnsureBins(); return _bins; }
    }

    /// <summary>The reference lines, in the order given.</summary>
    public IReadOnlyList<ChartRule> Rules => _rules;

    // ── Binning ──

    private void EnsureBins()
    {
        if (_binnedVersion == _version) return;
        _binnedVersion = _version;
        _bins = Count(_values, _axis.IsLog, _binCount, out _total);
    }

    /// <summary>Counts <paramref name="values"/> into bins with round edges; values that are not
    /// numbers (and, on a log axis, those at or below zero) are left out.</summary>
    internal static HistogramBin[] Count(IReadOnlyList<double> values, bool log, int? binCount, out int total)
    {
        var xs = new List<double>(values.Count);
        foreach (double v in values)
            if (double.IsFinite(v) && (!log || v > 0)) xs.Add(log ? Math.Log10(v) : v);
        total = xs.Count;
        if (xs.Count == 0) return [];
        xs.Sort();
        double lo = xs[0], hi = xs[^1];

        double width;
        if (hi == lo)
        {
            // One value, or many the same: one bin around it.
            width = log ? 0.05 : NiceStep(lo == 0 ? 1 : Math.Abs(lo) * 0.02);
        }
        else
        {
            double raw;
            if (binCount is { } k) raw = (hi - lo) / k;
            else
            {
                double iqr = Quantile(xs, 0.75) - Quantile(xs, 0.25);
                raw = iqr > 0 ? 2 * iqr / Math.Cbrt(xs.Count) : (hi - lo) / (Math.Ceiling(Math.Log2(xs.Count)) + 1);
                raw = Math.Clamp(raw, (hi - lo) / 50, (hi - lo) / 5);
            }
            width = NiceStep(raw);
        }

        double start = Math.Floor(lo / width) * width;
        // Enough bins to reach the highest value; one that falls on the last edge stays in the
        // last bin, which includes its end.
        int n = Math.Clamp((int)Math.Ceiling((hi - start) / width - 1e-9), 1, 1000);
        var counts = new int[n];
        foreach (double x in xs)
            counts[Math.Clamp((int)Math.Floor((x - start) / width + 1e-9), 0, n - 1)]++;

        var bins = new HistogramBin[n];
        for (int i = 0; i < n; i++)
        {
            double a = start + i * width, b = start + (i + 1) * width;
            bins[i] = log ? new HistogramBin(Math.Pow(10, a), Math.Pow(10, b), counts[i]) : new HistogramBin(Round(a, width), Round(b, width), counts[i]);
        }
        return bins;
    }

    private static double Round(double v, double step) => Math.Round(v, Math.Clamp(NumberAxisDecimals(step) + 2, 0, 15));

    private static int NumberAxisDecimals(double step) => Charts.Axis.DecimalsFor(step);

    private static double NiceStep(double raw) => Charts.Axis.NiceStep(raw);

    private static double Quantile(List<double> sorted, double q)
    {
        double at = q * (sorted.Count - 1);
        int i = (int)Math.Floor(at);
        return i + 1 < sorted.Count ? sorted[i] + (sorted[i + 1] - sorted[i]) * (at - i) : sorted[i];
    }

    // ── Layout ──

    internal override Size MeasureContent(float availableWidth, float availableHeight, IMeasureContext ctx) =>
        new(float.IsFinite(availableWidth) ? Math.Max(160, availableWidth) : 320,
            float.IsFinite(availableHeight) && availableHeight > 0 ? Math.Max(100, availableHeight) : 180);

    private ResolvedInheritedStyle TickStyle => ResolvedInherited with
    {
        FontSize = Theme.TickFontSize,
        TextColor = Theme.TickTextColor,
        FontWeight = FontWeight.Regular,
        TextAlign = TextAlign.Start,
    };

    private Size ContentSize => new(Layout.AbsoluteContentBox.Width, Layout.AbsoluteContentBox.Height);

    internal Rect Plot { get { EnsureLayout(ContentSize); return _plot; } }

    private void EnsureLayout(Size size, IRenderContext? ctx = null)
    {
        EnsureBins();
        bool measuring = ctx is not null && !_measured;
        if (_laidOutVersion == _version && _laidOutSize == size && !measuring) return;
        _measured = ctx is not null;
        _laidOutVersion = _version;
        _laidOutSize = size;

        float pad = Theme.Padding;
        float bottom = Theme.TickFontSize * 1.9f + (_axis.TitleText is null ? 0 : Theme.TickFontSize * 1.6f);
        float ruleRoom = RuleRows * RuleLine;
        float top = pad + ruleRoom + (_countTitle is null ? Theme.TickFontSize * 0.6f : Theme.TickFontSize * 1.8f);
        float plotHeight = Math.Max(20, size.Height - top - pad - bottom);
        int max = 0;
        foreach (var b in _bins) max = Math.Max(max, b.Count);
        _yScale = NumberAxis.Linear(v => v.ToString("0", System.Globalization.CultureInfo.InvariantCulture))
            .Fit(0, Math.Max(max, 4), Math.Max(2, (int)(plotHeight / 36)), includeZero: true);

        var tick = TickStyle;
        float yLabels = 0;
        foreach (var t in _yScale.Ticks)
            yLabels = Math.Max(yLabels, ctx is null ? t.Label.Length * Theme.TickFontSize * 0.55f : ctx.MeasureText(t.Label, tick).Width);
        float left = pad + yLabels + 8;
        float plotWidth = Math.Max(20, size.Width - left - pad - 8);
        _plot = new Rect(left, top, plotWidth, plotHeight);
        _xScale = _bins.Length == 0
            ? _axis.Fit(double.NaN, double.NaN)
            : _axis.Range(_bins[0].Start, _bins[^1].End).Fit(_bins[0].Start, _bins[^1].End, Math.Max(2, (int)(plotWidth / 80)));
    }

    /// <summary>One label row above the plot per reference line, up to three; more share the last.</summary>
    private int RuleRows => Math.Min(_rules.Count, 3);

    private float RuleLine => Theme.TickFontSize * 1.35f;

    private Rect BinRect(int i)
    {
        var b = _bins[i];
        float x0 = _xScale!.Position(b.Start, _plot.X, _plot.Right), x1 = _xScale.Position(b.End, _plot.X, _plot.Right);
        float y = _yScale!.Position(b.Count, _plot.Bottom, _plot.Y);
        float gap = x1 - x0 > 6 ? 1 : 0;
        return new Rect(x0 + gap, y, Math.Max(1, x1 - x0 - 2 * gap), _plot.Bottom - y);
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
        }
        var tick = TickStyle;

        foreach (var t in _yScale.Ticks)
        {
            float y = MathF.Floor(_yScale.Position(t.Value, _plot.Bottom, _plot.Y)) + 0.5f;
            c.DrawLine(new Point(_plot.X, y), new Point(_plot.Right, y), Theme.GridColor, _gridStroke);
            float w = ctx.MeasureText(t.Label, tick).Width;
            c.DrawTextLine(t.Label, new Point(_plot.X - 8 - w, y - Theme.TickFontSize * 0.7f), tick);
        }
        if (_countTitle is { } countTitle)
            c.DrawTextLine(countTitle, new Point(Theme.Padding, _plot.Y - Theme.TickFontSize * 1.8f - RuleRows * RuleLine), tick);

        var fill = Theme.SeriesColor(0);
        var radius = new CornerRadius(Math.Min(Theme.BarCornerRadius, 2), Math.Min(Theme.BarCornerRadius, 2), 0, 0);
        for (int i = 0; i < _bins.Length; i++)
        {
            if (_bins[i].Count == 0 && i != HoveredPoint && i != SelectedPoint && !(HasFocus && i == CurrentPoint)) continue;
            var r = BinRect(i);
            if (_bins[i].Count > 0) c.DrawRoundedRect(r, radius, fill);
            DrawStates(c, i, PointRect(i), 2);
        }

        // Reference lines, each labelled on a row of its own above the plot, centred on its line.
        for (int k = 0; k < _rules.Count; k++)
        {
            var rule = _rules[k];
            if (!double.IsFinite(rule.Value)) continue;
            float x = MathF.Floor(_xScale.Position(rule.Value, _plot.X, _plot.Right)) + 0.5f;
            if (x < _plot.X - 1 || x > _plot.Right + 1) continue;
            int row = Math.Min(k, RuleRows - 1);
            float labelTop = _plot.Y - RuleRows * RuleLine + row * RuleLine;
            c.DrawLine(new Point(x, _plot.Y), new Point(x, _plot.Bottom), Theme.RuleColor, _ruleStroke);
            string label = RuleLabel(rule);
            var style = tick with { TextColor = Theme.RuleColor };
            float w = ctx.MeasureText(label, style).Width;
            float left = Math.Clamp(x - w / 2, 0, Math.Max(0, size.Width - w));
            c.DrawTextLine(label, new Point(left, labelTop), style);
        }

        float axisY = MathF.Floor(_plot.Bottom) + 0.5f;
        c.DrawLine(new Point(_plot.X, axisY), new Point(_plot.Right, axisY), Theme.AxisColor, 1);
        float lastTick = float.NegativeInfinity;
        foreach (var t in _xScale.Ticks)
        {
            float x = _xScale.Position(t.Value, _plot.X, _plot.Right);
            c.DrawLine(new Point(x, axisY), new Point(x, axisY + 4), Theme.AxisColor, 1);
            float w = ctx.MeasureText(t.Label, tick).Width;
            float left = x - w / 2;
            if (left < lastTick + 8) continue;
            c.DrawTextLine(t.Label, new Point(left, _plot.Bottom + Theme.TickFontSize * 0.45f + 4), tick);
            lastTick = left + w;
        }
        if (_axis.TitleText is { } title)
            ctx.DrawText(title, new Rect(origin.X + _plot.X, origin.Y + _plot.Bottom + Theme.TickFontSize * 2.1f, _plot.Width, Theme.TickFontSize * 1.4f),
                tick with { TextAlign = TextAlign.End }, TextOverflow.Ellipsis, 1);
    }

    private string RuleLabel(ChartRule rule) => rule.Label is null
        ? _axis.FormatValue(rule.Value)
        : $"{rule.Label} {_axis.FormatValue(rule.Value)}";

    // ── Points ──

    private protected override int PointCount
    {
        get { EnsureBins(); return _bins.Length; }
    }

    private string Many => _many ?? ChartStrings.Current.Values;

    private string CountText(int n) => ChartStrings.Current.Count(n, _one ?? ChartStrings.Current.Value, Many);

    private protected override string PointLabel(int index)
    {
        EnsureBins();
        if (index < 0 || index >= _bins.Length) return "";
        var b = _bins[index];
        return ChartStrings.Current.HistogramBin(_axis.FormatValue(b.Start), _axis.FormatValue(b.End), CountText(b.Count),
            _total == 0 ? null : 100.0 * b.Count / _total);
    }

    private protected override Rect PointRect(int index)
    {
        EnsureLayout(ContentSize);
        if (index < 0 || index >= _bins.Length || _xScale is null) return default;
        var r = BinRect(index);
        // An empty bin still has a box to outline: a sliver along the axis.
        return r.Height >= 3 ? r : new Rect(r.X, _plot.Bottom - 3, r.Width, 3);
    }

    private protected override Point TooltipAnchor(int index)
    {
        var r = PointRect(index);
        return new Point(r.X, Math.Min(r.Bottom, _plot.Bottom) + 4);
    }

    private protected override int PointAt(Point local)
    {
        EnsureLayout(ContentSize);
        if (_xScale is null || local.Y < _plot.Y - 4 || local.Y > _plot.Bottom + 4) return -1;
        for (int i = 0; i < _bins.Length; i++)
        {
            float x0 = _xScale.Position(_bins[i].Start, _plot.X, _plot.Right), x1 = _xScale.Position(_bins[i].End, _plot.X, _plot.Right);
            if (local.X >= x0 && local.X < x1) return i;
        }
        return -1;
    }

    private protected override int Step(int current, KeyCode key) => key switch
    {
        KeyCode.Left => current - 1,
        KeyCode.Right => current + 1,
        _ => current,
    };

    private protected override int SelectedPoint
    {
        get
        {
            if (_selected is not { } sel) return -1;
            EnsureBins();
            for (int i = 0; i < _bins.Length; i++)
                if (_bins[i].Start == sel.Start && _bins[i].End == sel.End) return i;
            return -1;
        }
    }

    private protected override void SelectPoint(int index)
    {
        EnsureBins();
        if (index >= 0 && index < _bins.Length) _onSelect?.Invoke(_bins[index]);
    }

    private protected override string Describe()
    {
        EnsureBins();
        if (_bins.Length == 0) return ChartStrings.Current.EmptyHistogram(Many);
        string what = ChartStrings.Current.Histogram(CountText(_total), _bins.Length, _axis.FormatValue(_bins[0].Start),
            _axis.FormatValue(_bins[^1].End), _axis.TitleText);
        return _rules.Count == 0 ? what : ChartStrings.Current.WithLines(what, [.. _rules.Select(RuleLabel)]);
    }

    // ── Rebuilds ──

    private protected override bool PatchMarksOwnLayout => GetType() == typeof(HistogramElement);

    internal override void OnStringsChanged()
    {
        _version++;   // the axes' and labels' text is made once per data: in the new language and culture now
        base.OnStringsChanged();
    }

    internal override void PatchFrom(Element source)
    {
        base.PatchFrom(source);
        if (source is not HistogramElement s) return;
        int oldCount = PointCount;
        _values = s._values;
        _axis = s._axis;
        _binCount = s._binCount;
        _rules.Clear();
        _rules.AddRange(s._rules);
        _one = s._one;
        _many = s._many;
        _countTitle = s._countTitle;
        _selected = s._selected;
        _onSelect = s._onSelect;
        _version++;
        DataChanged(oldCount);
    }
}
