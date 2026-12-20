using HultUI.Core.Elements;

namespace HultUI.Charts;

/// <summary>
/// A line chart over the app's own points (CHARTS.md §2): one or more series sharing an x axis
/// (numbers or times) and a y axis, drawn as retained paths rebuilt only when the data or the size
/// changes, with optional markers, a filled area and reference lines. A series over more than four
/// points per pixel column is drawn through each column's first, lowest, highest and last point
/// (M4), the same picture: 100,000 frame times draw as about four times the plot's width. Built
/// with <see cref="Chart.Line{T}"/>.
/// </summary>
public sealed class LineChartElement<T> : XYChartElement<LineChartElement<T>, T>
{
    internal LineChartElement() { }

    private protected override bool DrawsLines => true;

    private protected override bool MarksEveryPoint => _points;

    /// <summary>Whether every point gets its series' marker; the hovered, current and selected
    /// points always do.</summary>
    public LineChartElement<T> ShowPoints(bool show = true) { _points = show; _version++; return this; }

    /// <summary>Whether the area under each line is filled, lightly.</summary>
    public LineChartElement<T> Area(bool fill = true) { _area = fill; _version++; return this; }

    private protected override bool PatchMarksOwnLayout => GetType() == typeof(LineChartElement<T>);
}

/// <summary>
/// A scatter chart over the app's own points: every point marked in its series' colour and
/// marker shape, no lines, with reference lines (a frame-time chart's percentiles). The arrow keys
/// go through a series in the order its points were given. Many points draw as one marker per few
/// pixels; hover, keys and screen readers still have every point. Built with
/// <see cref="Chart.Scatter{T}"/>.
/// </summary>
public sealed class ScatterChartElement<T> : XYChartElement<ScatterChartElement<T>, T>
{
    private float? _markerSize;

    internal ScatterChartElement() { }

    private protected override bool DrawsLines => false;

    private protected override bool MarksEveryPoint => true;

    private protected override float MarkerSize => _markerSize ?? Theme.MarkerSize * 0.75f;

    /// <summary>The size of each point's marker; three quarters of the theme's by default.</summary>
    public ScatterChartElement<T> PointSize(float size) { _markerSize = size; _version++; return this; }

    private protected override bool PatchMarksOwnLayout => GetType() == typeof(ScatterChartElement<T>);

    internal override void PatchFrom(Element source)
    {
        if (source is ScatterChartElement<T> s) _markerSize = s._markerSize;
        base.PatchFrom(source);
    }
}
