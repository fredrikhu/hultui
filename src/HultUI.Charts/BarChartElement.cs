using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Rendering;
using HultUI.Core.Styling;

namespace HultUI.Charts;

/// <summary>
/// A horizontal bar chart over the app's own rows (CHARTS.md §2): one band per row, its label on
/// the left, a bar from the baseline to the value, an error bar, headings between groups, and an
/// optional second value in a plot of its own (mean and allocations). With a baseline other than
/// zero the bars diverge from it, as ratios do around 1. Up and Down move between bars.
/// Built with <see cref="Chart.Bars{T}"/>.
/// </summary>
public sealed class BarChartElement<T> : ChartElement
{
    private IReadOnlyList<T> _items = [];
    private Func<T, string>? _label;
    private Func<T, double>? _value;
    private Func<T, double>? _error;
    private Func<T, double>? _value2;
    private NumberAxis _axis = NumberAxis.Linear();
    private NumberAxis _axis2 = NumberAxis.Linear();
    private CategoryAxis _categories = CategoryAxis.Auto();
    private Func<T, string>? _group;
    private double? _baseline;
    private Func<T, Change>? _mark;
    private T? _selected;
    private bool _hasSelected;
    private Action<T>? _onSelect;
    private bool _showValues;

    // What the last layout settled on, kept until the data or the size changes.
    private int _version;
    private int _laidOutVersion = -1;
    private Size _laidOutSize;
    private float[] _rowTop = [];
    private readonly List<(float Top, string Text)> _headings = [];
    private float _labelWidth;
    private float _measuredLabels = -1;
    private bool _labelsMeasured;
    private int _measuredVersion = -1;
    private Rect _plot, _plot2;
    private AxisScale? _scale, _scale2;

    /// <summary>The value axis as last fitted, and the second plot's; null before the first layout.</summary>
    internal AxisScale? Scale => _scale;

    internal AxisScale? Scale2 => _scale2;
    private int _selectedIndex = -1;
    private int _selectedVersion = -1;
    // Strings and the grid's dashes, made once per data or theme, not every frame.
    private string[] _labelText = [];
    private string?[] _valueText = [];
    private StrokeStyle _gridStroke;
    private ChartTheme? _gridStrokeTheme;

    internal BarChartElement() { }

    // ── The builder ──

    /// <summary>The rows, one bar each, in the order drawn top to bottom.</summary>
    public BarChartElement<T> Items(IReadOnlyList<T> items) { _items = items ?? []; _version++; return this; }

    /// <summary>Each row's label, drawn left of its bar and read first by screen readers.</summary>
    public BarChartElement<T> Label(Func<T, string> label) { _label = label; _version++; return this; }

    /// <summary>Each row's value, and its error for an error bar.</summary>
    public BarChartElement<T> Value(Func<T, double> value, Func<T, double>? error = null)
    {
        _value = value;
        _error = error;
        _version++;
        return this;
    }

    /// <summary>A second value per row, in a plot of its own to the right with its own axis: a
    /// benchmark's allocations beside its time.</summary>
    public BarChartElement<T> Value2(Func<T, double> value, NumberAxis? axis = null)
    {
        _value2 = value;
        if (axis is not null) _axis2 = axis;
        _version++;
        return this;
    }

    /// <summary>The value axis; linear from zero by default.</summary>
    public BarChartElement<T> Axis(NumberAxis axis) { _axis = axis; _version++; return this; }

    /// <summary>The labels' axis: a title, and how wide labels may be.</summary>
    public BarChartElement<T> Categories(CategoryAxis axis) { _categories = axis; _version++; return this; }

    /// <summary>Each row's group: a heading and a gap wherever it changes from the row above.
    /// Sort the rows by group first.</summary>
    public BarChartElement<T> Group(Func<T, string> group) { _group = group; _version++; return this; }

    /// <summary>Where bars start: 1 for ratios, so faster and slower bars point opposite ways.
    /// Zero by default (the low end on a log axis).</summary>
    public BarChartElement<T> Baseline(double baseline) { _baseline = baseline; _version++; return this; }

    /// <summary>Colours each bar by how it changed, in the theme's change colours.</summary>
    public BarChartElement<T> Mark(Func<T, Change> mark) { _mark = mark; _version++; return this; }

    /// <summary>The selected row, drawn ringed; null for none.</summary>
    public BarChartElement<T> Selected(T? item)
    {
        _selected = item;
        _hasSelected = item is not null;
        _selectedVersion = -1;
        return this;
    }

    /// <summary>Called with the row a click or Enter selects.</summary>
    public BarChartElement<T> OnSelect(Action<T> onSelect) { _onSelect = onSelect; return this; }

    /// <summary>Whether each bar's value is written at its end.</summary>
    public BarChartElement<T> ShowValues(bool show = true) { _showValues = show; _version++; return this; }

    /// <summary>This chart's own look over the theme's.</summary>
    public BarChartElement<T> WithStyle(ChartStyle? style) { Style = style; return this; }

    /// <summary>The rows the chart draws.</summary>
    public IReadOnlyList<T> Rows => _items;

    // ── Values ──

    private double ValueOf(int i) => _value is null ? double.NaN : _value(_items[i]);
    private double ErrorOf(int i) => _error is null ? 0 : _error(_items[i]);
    private string LabelOf(int i) => _label?.Invoke(_items[i]) ?? _items[i]?.ToString() ?? "";

    private double BaseFor(AxisScale scale, double? baseline) =>
        baseline ?? (scale.IsLog ? scale.Min : Math.Clamp(0, scale.Min, scale.Max));

    // ── Layout ──

    private float AxisRowHeight => Theme.TickFontSize * 1.9f + (_axis.TitleText is null && (_value2 is null || _axis2.TitleText is null) ? 0 : Theme.TickFontSize * 1.6f);

    private int GroupCount()
    {
        if (_group is null || _items.Count == 0) return 0;
        int groups = 0;
        string? last = null;
        for (int i = 0; i < _items.Count; i++)
        {
            string g = _group(_items[i]);
            if (i == 0 || g != last) groups++;
            last = g;
        }
        return groups;
    }

    private float RowsHeight => _items.Count * Theme.BarBand + GroupCount() * Theme.GroupHeading;

    internal override Size MeasureContent(float availableWidth, float availableHeight, IMeasureContext ctx)
    {
        float width = float.IsFinite(availableWidth) ? availableWidth : 400;
        float height = Theme.Padding * 2 + RowsHeight + AxisRowHeight;
        return new Size(Math.Max(160, width), height);
    }

    private ResolvedInheritedStyle LabelStyle => ResolvedInherited with
    {
        FontSize = Theme.LabelFontSize,
        TextColor = Theme.TextColor,
        FontWeight = FontWeight.Regular,
        TextAlign = TextAlign.End,
    };

    private ResolvedInheritedStyle HeadingStyle => ResolvedInherited with
    {
        FontSize = Theme.LabelFontSize,
        TextColor = Theme.TextColor,
        FontWeight = FontWeight.SemiBold,
        TextAlign = TextAlign.Start,
    };

    private ResolvedInheritedStyle TickStyle => ResolvedInherited with
    {
        FontSize = Theme.TickFontSize,
        TextColor = Theme.TickTextColor,
        FontWeight = FontWeight.Regular,
        TextAlign = TextAlign.Start,
    };

    /// <summary>
    /// Lays the chart out for <paramref name="size"/>, once per data and size. Labels are measured
    /// with the frame's own render context (<paramref name="ctx"/>), never the shared
    /// <c>TextMeasure</c>, which belongs to whichever window is active. Asked before the first
    /// frame (a reader, a pointer), it estimates their width, and the frame lays out again.
    /// </summary>
    private void EnsureLayout(Size size, IRenderContext? ctx = null)
    {
        bool measuring = ctx is not null && !_labelsMeasured;
        if (_laidOutVersion == _version && _laidOutSize == size && !measuring) return;
        _laidOutVersion = _version;
        _laidOutSize = size;

        float pad = Theme.Padding;
        if (_measuredVersion != _version || measuring)
        {
            _measuredVersion = _version;
            float widest = 0;
            var style = LabelStyle;
            _labelText = new string[_items.Count];
            _valueText = new string?[_items.Count];
            for (int i = 0; i < _items.Count; i++)
            {
                _labelText[i] = LabelOf(i);
                float w = ctx is null ? _labelText[i].Length * Theme.LabelFontSize * 0.55f : ctx.MeasureText(_labelText[i], style).Width;
                widest = Math.Max(widest, w);
            }
            _labelsMeasured = ctx is not null;
            _measuredLabels = widest;
        }
        _labelWidth = _categories.LabelWidth ?? Math.Min(_measuredLabels + 8, size.Width * 0.4f);

        if (_rowTop.Length != _items.Count) _rowTop = new float[_items.Count];
        _headings.Clear();
        float y = pad;
        string? last = null;
        for (int i = 0; i < _items.Count; i++)
        {
            if (_group is not null)
            {
                string g = _group(_items[i]);
                if (i == 0 || g != last)
                {
                    _headings.Add((y, g));
                    y += Theme.GroupHeading;
                }
                last = g;
            }
            _rowTop[i] = y;
            y += Theme.BarBand;
        }

        // Room for the value at a bar's end: on the right, and with a baseline on the left too,
        // where a bar running down to the plot's edge put its value over its label.
        const float valueRoom = 56;
        float plotLeft = pad + _labelWidth + 8 + (_showValues && _baseline is not null ? valueRoom : 0);
        float plotRight = size.Width - pad - (_showValues ? valueRoom : 0);
        float plotWidth = Math.Max(20, plotRight - plotLeft);
        float top = pad, bottom = y;
        if (_value2 is null)
        {
            _plot = new Rect(plotLeft, top, plotWidth, bottom - top);
            _plot2 = default;
        }
        else
        {
            const float gap = 32;
            float first = (plotWidth - gap) * 0.62f;
            _plot = new Rect(plotLeft, top, first, bottom - top);
            _plot2 = new Rect(plotLeft + first + gap, top, plotWidth - first - gap, bottom - top);
        }

        _scale = FitScale(_axis, _value, _error, _baseline, _plot.Width);
        _scale2 = _value2 is null ? null : FitScale(_axis2, _value2, null, null, _plot2.Width);
    }

    private AxisScale FitScale(NumberAxis axis, Func<T, double>? value, Func<T, double>? error, double? baseline, float width)
    {
        double lo = double.PositiveInfinity, hi = double.NegativeInfinity;
        if (value is not null)
        {
            foreach (var item in _items)
            {
                double v = value(item);
                if (!double.IsFinite(v)) continue;
                // A log axis cannot show zero or less: such a bar is drawn empty, and it must not
                // pull the axis down to a thousandth of the largest, where the small bars vanish.
                if (axis.IsLog && !(v > 0)) continue;
                double e = error is null ? 0 : Math.Abs(error(item));
                if (!double.IsFinite(e)) e = 0;
                double low = v - e;
                if (axis.IsLog && !(low > 0)) low = v;
                lo = Math.Min(lo, low);
                hi = Math.Max(hi, v + e);
            }
        }
        if (baseline is { } b) { lo = Math.Min(lo, b); hi = Math.Max(hi, b); }
        if (lo > hi) { lo = double.NaN; hi = double.NaN; }
        int ticks = Math.Max(2, (int)(width / 70));
        return axis.Fit(lo, hi, ticks, includeZero: !axis.IsLog && baseline is null);
    }

    private Size ContentSize => new(Layout.AbsoluteContentBox.Width, Layout.AbsoluteContentBox.Height);

    // ── Drawing ──

    private protected override void Draw(IRenderContext ctx, ICanvasDrawingContext c, Point origin, Size size)
    {
        EnsureLayout(size, ctx);
        if (_scale is null) return;
        var band = Theme.BarBand;
        float barHeight = band * Theme.BarFill;

        // Group headings.
        var heading = HeadingStyle;
        foreach (var (top, text) in _headings)
            ctx.DrawText(text, new Rect(origin.X + Theme.Padding, origin.Y + top + Theme.GroupHeading - Theme.LabelFontSize * 1.5f,
                size.Width - Theme.Padding * 2, Theme.LabelFontSize * 1.4f), heading, TextOverflow.Ellipsis, 1);

        DrawGrid(c, _plot, _scale);
        if (_scale2 is not null) DrawGrid(c, _plot2, _scale2);

        double base1 = BaseFor(_scale, _baseline);
        var labelStyle = LabelStyle;
        var tick = TickStyle;
        for (int i = 0; i < _items.Count; i++)
        {
            float top = _rowTop[i];
            var row = new Rect(Theme.Padding, top, size.Width - Theme.Padding * 2, band);
            DrawStates(c, i, row, 3);

            ctx.DrawText(_labelText[i], new Rect(origin.X + Theme.Padding, origin.Y + top + (band - Theme.LabelFontSize * 1.4f) / 2,
                _labelWidth - 8, Theme.LabelFontSize * 1.4f), labelStyle, TextOverflow.Ellipsis, 1);

            var color = _mark is null ? Theme.SeriesColor(0) : Theme.ChangeColor(_mark(_items[i]));
            double v = ValueOf(i);
            float barTop = top + (band - barHeight) / 2;
            if (double.IsFinite(v))
            {
                float x0 = _scale.Position(base1, _plot.X, _plot.Right);
                float x1 = _scale.Position(v, _plot.X, _plot.Right);
                var bar = new Rect(Math.Min(x0, x1), barTop, Math.Max(1, Math.Abs(x1 - x0)), barHeight);
                c.DrawRoundedRect(bar, new CornerRadius(Theme.BarCornerRadius), color);

                double e = Math.Abs(ErrorOf(i));
                if (e > 0 && double.IsFinite(e))
                {
                    float ea = _scale.Position(v - e, _plot.X, _plot.Right);
                    float eb = _scale.Position(v + e, _plot.X, _plot.Right);
                    float cy = barTop + barHeight / 2, cap = barHeight * 0.3f;
                    c.DrawLine(new Point(ea, cy), new Point(eb, cy), Theme.ErrorBarColor, 1.5f);
                    c.DrawLine(new Point(ea, cy - cap), new Point(ea, cy + cap), Theme.ErrorBarColor, 1.5f);
                    c.DrawLine(new Point(eb, cy - cap), new Point(eb, cy + cap), Theme.ErrorBarColor, 1.5f);
                }

                if (_showValues)
                {
                    string text = _valueText[i] ??= _axis.FormatValue(v);
                    float w = ctx.MeasureText(text, tick).Width;
                    float tx = x1 >= x0 ? Math.Max(x1, _scale.Position(v + e, _plot.X, _plot.Right)) + 4 : Math.Min(x1, _scale.Position(v - e, _plot.X, _plot.Right)) - 4 - w;
                    c.DrawTextLine(text, new Point(tx, top + (band - Theme.TickFontSize * 1.3f) / 2), tick);
                }
            }

            if (_scale2 is not null && _value2 is not null)
            {
                double v2 = _value2(_items[i]);
                if (double.IsFinite(v2))
                {
                    double b2 = BaseFor(_scale2, null);
                    float x0 = _scale2.Position(b2, _plot2.X, _plot2.Right);
                    float x1 = _scale2.Position(v2, _plot2.X, _plot2.Right);
                    c.DrawRoundedRect(new Rect(Math.Min(x0, x1), barTop, Math.Max(1, Math.Abs(x1 - x0)), barHeight),
                        new CornerRadius(Theme.BarCornerRadius), Theme.SeriesColor(1));
                }
            }
        }

        DrawBaseline(c, _plot, _scale, base1, _baseline is not null);
        DrawAxis(ctx, c, origin, _plot, _scale, _axis.TitleText);
        if (_scale2 is not null) DrawAxis(ctx, c, origin, _plot2, _scale2, _axis2.TitleText);
    }

    private void DrawGrid(ICanvasDrawingContext c, Rect plot, AxisScale scale)
    {
        if (!ReferenceEquals(_gridStrokeTheme, Theme))
        {
            _gridStrokeTheme = Theme;
            _gridStroke = Theme.GridDashes.Count >= 2
                ? StrokeStyle.Dashed(1, Theme.GridDashes[0], Theme.GridDashes[1])
                : new StrokeStyle(1);
        }
        var stroke = _gridStroke;
        foreach (var t in scale.Ticks)
        {
            float x = Snap(scale.Position(t.Value, plot.X, plot.Right));
            c.DrawLine(new Point(x, plot.Y), new Point(x, plot.Bottom), Theme.GridColor, stroke);
        }
    }

    private void DrawBaseline(ICanvasDrawingContext c, Rect plot, AxisScale scale, double baseline, bool always)
    {
        if (!always && !(scale.Min < 0 && scale.Max > 0)) return;
        float x = Snap(scale.Position(baseline, plot.X, plot.Right));
        c.DrawLine(new Point(x, plot.Y), new Point(x, plot.Bottom), Theme.AxisColor, 1);
    }

    private void DrawAxis(IRenderContext ctx, ICanvasDrawingContext c, Point origin, Rect plot, AxisScale scale, string? title)
    {
        float y = Snap(plot.Bottom);
        c.DrawLine(new Point(plot.X, y), new Point(plot.Right, y), Theme.AxisColor, 1);
        var style = TickStyle;
        float labelTop = plot.Bottom + Theme.TickFontSize * 0.45f;
        float lastRight = float.NegativeInfinity;
        foreach (var t in scale.Ticks)
        {
            float x = scale.Position(t.Value, plot.X, plot.Right);
            c.DrawLine(new Point(x, y), new Point(x, y + 4), Theme.AxisColor, 1);
            float w = ctx.MeasureText(t.Label, style).Width;
            float left = Math.Clamp(x - w / 2, plot.X - w / 2, plot.Right - w / 2);
            if (left < lastRight + 6) continue; // labels that would touch: drop this one
            c.DrawTextLine(t.Label, new Point(left, labelTop + 4), style);
            lastRight = left + w;
        }
        if (title is not null)
        {
            var titleStyle = style with { TextAlign = TextAlign.End };
            ctx.DrawText(title, new Rect(origin.X + plot.X, origin.Y + labelTop + Theme.TickFontSize * 1.6f, plot.Width, Theme.TickFontSize * 1.4f),
                titleStyle, TextOverflow.Ellipsis, 1);
        }
    }

    /// <summary>A 1-pixel line's centre on a half pixel, so it draws crisp at scale 1.</summary>
    private static float Snap(float x) => MathF.Floor(x) + 0.5f;

    // ── Points ──

    private protected override int PointCount => _items.Count;

    private protected override string PointLabel(int index)
    {
        var parts = new List<string>(4) { LabelOf(index) };
        double v = ValueOf(index);
        parts.Add(_error is null ? _axis.FormatValue(v) : _axis.FormatValue(v, Math.Abs(ErrorOf(index))));
        if (_value2 is not null) parts.Add(_axis2.FormatValue(_value2(_items[index])));
        if (_mark is not null)
        {
            var change = _mark(_items[index]);
            if (change == Change.Faster) parts.Add("faster");
            else if (change == Change.Slower) parts.Add("slower");
        }
        return string.Join(", ", parts);
    }

    private protected override Rect PointRect(int index)
    {
        EnsureLayout(ContentSize);
        if (index < 0 || index >= _rowTop.Length) return default;
        return new Rect(Theme.Padding, _rowTop[index], Math.Max(0, ContentSize.Width - Theme.Padding * 2), Theme.BarBand);
    }

    private protected override bool PointsRunDown => true;

    private protected override Point TooltipAnchor(int index)
    {
        EnsureLayout(ContentSize);
        var row = PointRect(index);
        if (_scale is null) return new Point(row.X, row.Bottom);
        double v = ValueOf(index);
        float x = double.IsFinite(v) ? _scale.Position(v, _plot.X, _plot.Right) : _plot.X;
        return new Point(Math.Clamp(x, row.X, row.Right), row.Bottom - (Theme.BarBand - Theme.BarBand * Theme.BarFill) / 2);
    }

    private protected override int PointAt(Point local)
    {
        EnsureLayout(ContentSize);
        if (local.X < 0 || local.X > ContentSize.Width) return -1;
        int lo = 0, hi = _rowTop.Length - 1;
        while (lo <= hi)
        {
            int mid = (lo + hi) / 2;
            float top = _rowTop[mid];
            if (local.Y < top) hi = mid - 1;
            else if (local.Y >= top + Theme.BarBand) lo = mid + 1;
            else return mid;
        }
        return -1;
    }

    private protected override int Step(int current, KeyCode key) => key switch
    {
        KeyCode.Up => current - 1,
        KeyCode.Down => current + 1,
        KeyCode.PageUp => current - 10,
        KeyCode.PageDown => current + 10,
        _ => current,
    };

    private protected override int SelectedPoint
    {
        get
        {
            if (!_hasSelected) return -1;
            if (_selectedVersion == _version) return _selectedIndex;
            _selectedVersion = _version;
            _selectedIndex = -1;
            var cmp = EqualityComparer<T>.Default;
            for (int i = 0; i < _items.Count; i++)
                if (cmp.Equals(_items[i], _selected)) { _selectedIndex = i; break; }
            return _selectedIndex;
        }
    }

    private protected override void SelectPoint(int index)
    {
        if (index < 0 || index >= _items.Count) return;
        _onSelect?.Invoke(_items[index]);
    }

    private protected override string Describe() => ChartStrings.Current.BarChart(_items.Count, _axis.TitleText,
        _value2 is null ? null : _axis2.TitleText, _categories.TitleText);

    // ── Rebuilds ──

    private protected override bool PatchMarksOwnLayout => GetType() == typeof(BarChartElement<T>);

    internal override void OnStringsChanged()
    {
        _version++;   // the axes' and labels' text is made once per data: in the new language and culture now
        base.OnStringsChanged();
    }

    internal override void PatchFrom(Element source)
    {
        base.PatchFrom(source);
        if (source is not BarChartElement<T> s) return;
        int oldCount = _items.Count;
        float oldHeight = RowsHeight + AxisRowHeight;
        _items = s._items;
        _label = s._label;
        _value = s._value;
        _error = s._error;
        _value2 = s._value2;
        _axis = s._axis;
        _axis2 = s._axis2;
        _categories = s._categories;
        _group = s._group;
        _baseline = s._baseline;
        _mark = s._mark;
        _selected = s._selected;
        _hasSelected = s._hasSelected;
        _onSelect = s._onSelect;
        _showValues = s._showValues;
        _version++;
        _selectedVersion = -1;
        _labelsMeasured = false;
        if (RowsHeight + AxisRowHeight != oldHeight) MarkLayoutDirty();
        DataChanged(oldCount);
    }
}
