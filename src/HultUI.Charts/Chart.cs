using HultUI.Core.Elements;

namespace HultUI.Charts;

/// <summary>
/// The charts, written in a component's <c>Build()</c> like any element (CHARTS.md §2). Each is
/// generic over the app's own rows, read through selectors when the chart lays out; nothing is
/// copied into chart types. The data and the selection stay in the app: a rebuild patches them
/// in, and <c>OnSelect</c> hands a selection back.
/// <code>
/// Chart.Bars(run.Benchmarks)
///     .Label(b => b.Name)
///     .Value(b => b.MeanNs, error: b => b.ErrorNs)
///     .Axis(NumberAxis.Duration())
///     .Group(b => b.Type)
///     .Selected(Selected)
///     .OnSelect(b => Selected = b)
/// </code>
/// </summary>
public static class Chart
{
    /// <summary>A horizontal bar chart, one bar per row.</summary>
    public static BarChartElement<T> Bars<T>(IReadOnlyList<T> rows, [OriginFile] string? file = null, [OriginLine] int line = 0) =>
        new BarChartElement<T>().Items(rows).WithOrigin(file, line);

    /// <summary>A line chart of <paramref name="points"/>, its first series.</summary>
    public static LineChartElement<T> Line<T>(IReadOnlyList<T> points, [OriginFile] string? file = null, [OriginLine] int line = 0) =>
        new LineChartElement<T>().Points(points).WithOrigin(file, line);

    /// <summary>A scatter chart of <paramref name="points"/>, its first series.</summary>
    public static ScatterChartElement<T> Scatter<T>(IReadOnlyList<T> points, [OriginFile] string? file = null, [OriginLine] int line = 0) =>
        new ScatterChartElement<T>().Points(points).WithOrigin(file, line);

    /// <summary>A histogram of <paramref name="values"/>.</summary>
    public static HistogramElement Histogram(IReadOnlyList<double> values, [OriginFile] string? file = null, [OriginLine] int line = 0) =>
        new HistogramElement().Values(values).WithOrigin(file, line);

    /// <summary>A histogram of each row's value.</summary>
    public static HistogramElement Histogram<T>(IReadOnlyList<T> rows, Func<T, double> value, [OriginFile] string? file = null, [OriginLine] int line = 0)
    {
        var values = new double[rows.Count];
        for (int i = 0; i < values.Length; i++) values[i] = value(rows[i]);
        return new HistogramElement().Values(values).WithOrigin(file, line);
    }

    /// <summary>A flame graph (an icicle) of the tree under <paramref name="root"/>, each frame's
    /// callees read with <paramref name="children"/>.</summary>
    public static FlameGraphElement<T> Flame<T>(T root, Func<T, IReadOnlyList<T>> children, [OriginFile] string? file = null, [OriginLine] int line = 0) =>
        new FlameGraphElement<T>(root, children).WithOrigin(file, line);

    /// <summary>A sparkline of each point's value, oldest first.</summary>
    public static SparklineElement Sparkline<T>(IReadOnlyList<T> points, Func<T, double> value, [OriginFile] string? file = null, [OriginLine] int line = 0)
    {
        var values = new double[points.Count];
        for (int i = 0; i < values.Length; i++) values[i] = value(points[i]);
        return new SparklineElement().Values(values).WithOrigin(file, line);
    }

    /// <summary>A sparkline of <paramref name="values"/>, oldest first.</summary>
    public static SparklineElement Sparkline(IReadOnlyList<double> values, [OriginFile] string? file = null, [OriginLine] int line = 0) =>
        new SparklineElement().Values(values).WithOrigin(file, line);
}
