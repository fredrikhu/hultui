using HultUI.Core.Accessibility;
using HultUI.Core.Elements;
using HultUI.Core.Primitives;
using HultUI.Core.Rendering;
using HultUI.Core.Styling;

namespace HultUI.Charts;

/// <summary>
/// A small line with no axes, for a list row (CHARTS.md §2): the values left to right, the last one
/// dotted. Not a tab stop and no items: a screen reader reads it as one picture whose name sums it
/// up ("12 runs, from 1.31 µs to 1.24 µs, lowest 1.20 µs, highest 1.35 µs"). Built with
/// <see cref="Chart.Sparkline{T}"/>; give it a size with <c>.Size(80, 18)</c>.
/// </summary>
public sealed class SparklineElement : Element
{
    private double[] _values = [];
    private NumberAxis _axis = NumberAxis.Linear();
    private string? _noun;   // the app's word; null for the table's
    private Color? _color;
    private ChartTheme _theme = new();
    private bool _autoName;
    private readonly CanvasPath _path = new();
    private int _version;
    private int _drawnVersion = -1;
    private Size _drawnSize;
    private Point _last;
    private bool _hasLast;
    private StrokeStyle _stroke;
    private ChartTheme? _strokeTheme;

    internal SparklineElement() => Role = AccessibilityRole.Image;

    /// <summary>The values, oldest first.</summary>
    public SparklineElement Values(IReadOnlyList<double> values)
    {
        _values = [.. values];
        _version++;
        return this;
    }

    /// <summary>How the summary formats the values: <c>NumberAxis.Duration()</c> for times.</summary>
    public SparklineElement Axis(NumberAxis axis) { _axis = axis; _version++; return this; }

    /// <summary>What the values are, in the plural, for the summary: "runs" gives "12 runs, from …".</summary>
    public SparklineElement Noun(string plural) { _noun = plural; _version++; return this; }

    /// <summary>The line's colour; the palette's first by default.</summary>
    public SparklineElement LineColor(Color color) { _color = color; return this; }

    /// <summary>The values drawn.</summary>
    public IReadOnlyList<double> Data => _values;

    /// <summary>What a screen reader is told of the values.</summary>
    public string Summary()
    {
        int n = 0;
        double first = double.NaN, last = double.NaN, lo = double.PositiveInfinity, hi = double.NegativeInfinity;
        foreach (double v in _values)
        {
            if (!double.IsFinite(v)) continue;
            if (n == 0) first = v;
            last = v;
            lo = Math.Min(lo, v);
            hi = Math.Max(hi, v);
            n++;
        }
        var words = ChartStrings.Current;
        string noun = _noun ?? words.Points;
        if (n == 0) return words.EmptySparkline(noun);
        if (n == 1) return words.SparklineOfOne(_axis.FormatValue(first));
        return words.Sparkline(n, noun, _axis.FormatValue(first), _axis.FormatValue(last), _axis.FormatValue(lo), _axis.FormatValue(hi));
    }

    protected internal override void ApplyTheme(Theme theme)
    {
        _theme = theme.Get<ChartTheme>();
        MarkPaintDirty();
    }

    internal override Size MeasureContent(float availableWidth, float availableHeight, IMeasureContext ctx) => new(80, 18);

    public override Rect? PaintBounds(IRenderContext ctx) => null;

    public override void Render(IRenderContext ctx)
    {
        base.Render(ctx);
        var box = Layout.AbsoluteContentBox;
        if (box.Width <= 0 || box.Height <= 0) return;
        var size = new Size(box.Width, box.Height);
        if (_drawnVersion != _version || _drawnSize != size) Rebuild(size);
        if (!ReferenceEquals(_strokeTheme, _theme))
        {
            _strokeTheme = _theme;
            _stroke = new StrokeStyle(1.5f) { Cap = LineCap.Round, Join = LineJoin.Round };
        }
        var c = ctx.CreateCanvasContext(box);
        try
        {
            var color = _color ?? _theme.SeriesColor(0);
            c.StrokePath(_path, color, _stroke);
            if (_hasLast) c.DrawCircle(_last, 2.25f, color);
        }
        finally
        {
            c.PopAll();
        }
    }

    private void Rebuild(Size size)
    {
        _drawnVersion = _version;
        _drawnSize = size;
        _path.Clear();
        _hasLast = false;
        double lo = double.PositiveInfinity, hi = double.NegativeInfinity;
        foreach (double v in _values)
            if (double.IsFinite(v)) { lo = Math.Min(lo, v); hi = Math.Max(hi, v); }
        if (lo > hi) return;
        if (lo == hi) { lo -= 1; hi += 1; }
        const float inset = 2.5f; // the end dot and the line's width stay inside the box
        float w = Math.Max(1, size.Width - inset * 2), h = Math.Max(1, size.Height - inset * 2);
        bool drawing = false;
        int n = _values.Length;
        for (int i = 0; i < n; i++)
        {
            double v = _values[i];
            if (!double.IsFinite(v)) { drawing = false; continue; }
            float x = inset + (n == 1 ? w / 2 : w * i / (n - 1));
            float y = inset + (float)(h * (1 - (v - lo) / (hi - lo)));
            var p = new Point(x, y);
            if (drawing) _path.LineTo(p); else _path.MoveTo(p);
            drawing = true;
            _last = p;
            _hasLast = true;
        }
    }

    protected override void OnMounted()
    {
        base.OnMounted();
        if (AccessibleName is null) _autoName = true;
        if (_autoName) AccessibleName = Summary();
    }

    internal override void OnStringsChanged()
    {
        if (_autoName) AccessibleName = Summary();
    }

    private protected override bool PatchMarksOwnLayout => GetType() == typeof(SparklineElement);

    internal override void PatchFrom(Element source)
    {
        _autoName = source.AccessibleName is null;
        base.PatchFrom(source);
        if (source is not SparklineElement s) return;
        _values = s._values;
        _axis = s._axis;
        _noun = s._noun;
        _color = s._color;
        _version++;
        if (_autoName) AccessibleName = Summary();
        MarkPaintDirty();
    }
}
