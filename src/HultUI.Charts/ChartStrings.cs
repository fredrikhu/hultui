using System.Globalization;
using HultUI.Core.Localization;

namespace HultUI.Charts;

/// <summary>
/// The text charts show and tell a screen reader. English here; a translation derives from this,
/// overrides what it translates and is handed to <see cref="Strings.Use"/> beside the one for
/// <see cref="HultUIStrings"/>. See docs/LOCALIZATION.md.
/// </summary>
/// <remarks>
/// Values, titles and names come as text: the chart's axis has formatted them, or the app gave them.
/// How numbers and units are written is the axis's (<see cref="NumberAxis"/>).
/// </remarks>
public class ChartStrings : StringTable
{
    private static ChartStrings s_current = new();

    /// <summary>The table in use. Read it each time the text is shown, not once: the app may change it
    /// while it runs.</summary>
    public static ChartStrings Current => Volatile.Read(ref s_current);

    /// <inheritdoc/>
    protected internal sealed override void Install() => Volatile.Write(ref s_current, this);

    // ── What a screen reader is told of a whole chart, when the app gives no description ──

    /// <summary>A bar chart. The titles are the app's, null where it gave none.</summary>
    /// <param name="bars">How many bars it has.</param>
    /// <param name="values">The title of the axis the bars are measured on.</param>
    /// <param name="secondValues">The title of the second such axis.</param>
    /// <param name="categories">The title of what each bar stands for.</param>
    public virtual string BarChart(int bars, string? values, string? secondValues, string? categories)
    {
        string what = bars == 1 ? "1 bar" : $"{bars} bars";
        if (values is not null) what += $", {values}";
        if (secondValues is not null) what += $" and {secondValues}";
        if (categories is not null) what += $", by {categories}";
        return what;
    }

    /// <summary>A line or scatter chart. The titles are the app's, null where it gave none.</summary>
    public virtual string XYChart(int points, int series, string? yTitle, string? xTitle)
    {
        string what = points == 1 ? "1 point" : $"{points} points";
        if (series > 1) what += $" in {series} series";
        if (yTitle is not null) what += $", {yTitle}";
        if (xTitle is not null) what += $" by {xTitle}";
        return what;
    }

    /// <summary>A histogram. <paramref name="values"/> is what <see cref="Count"/> made of all its values,
    /// <paramref name="title"/> its axis's title or null.</summary>
    public virtual string Histogram(string values, int bins, string from, string to, string? title)
    {
        string what = $"Histogram of {values} in {(bins == 1 ? "1 bin" : $"{bins} bins")}, from {from} to {to}";
        return title is null ? what : $"{what}, {title}";
    }

    /// <summary>A histogram without values; <paramref name="values"/> is what they would be, in the plural.</summary>
    public virtual string EmptyHistogram(string values) => $"Histogram of no {values}";

    /// <summary>What was said of a chart, and the values of the lines the app drew across it.</summary>
    public virtual string WithLines(string chart, IReadOnlyList<string> lines) => $"{chart}; lines at {string.Join(", ", lines)}";

    /// <summary>A flame graph; <paramref name="total"/> is the weight of all of it, null where the app gave
    /// no unit.</summary>
    public virtual string FlameGraph(int frames, int levels, string? total)
    {
        string what = string.Create(CultureInfo.InvariantCulture,
            $"Flame graph of {frames:N0} {(frames == 1 ? "frame" : "frames")}, {levels} {(levels == 1 ? "level" : "levels")}");
        return total is null ? what : $"{what}, {total} in all";
    }

    /// <summary>A sparkline; <paramref name="values"/> is what its values are, in the plural.</summary>
    public virtual string Sparkline(int count, string values, string first, string last, string lowest, string highest) =>
        $"{count} {values}, from {first} to {last}, lowest {lowest}, highest {highest}";

    /// <summary>A sparkline of one value.</summary>
    public virtual string SparklineOfOne(string value) => $"One value, {value}";

    /// <summary>A sparkline without values; <paramref name="values"/> is what they would be, in the plural.</summary>
    public virtual string EmptySparkline(string values) => $"No {values}";

    // ── One point of a chart: in its tooltip, and to a screen reader ──

    /// <summary>
    /// One bar of a histogram: where it starts and ends, what <see cref="Count"/> made of its values, and
    /// their share of them all in per cent, null when there are none.
    /// </summary>
    public virtual string HistogramBin(string from, string to, string values, double? percent) =>
        percent is { } share ? $"{from} to {to}: {values} ({share:0} %)" : $"{from} to {to}: {values}";

    /// <summary>A number of values in a histogram: the app's word for one of them, or for several
    /// (<see cref="HistogramElement.Noun"/>).</summary>
    public virtual string Count(int count, string one, string many) => count == 1 ? $"1 {one}" : $"{count} {many}";

    /// <summary>A frame's share of a flame graph, with what it calls and by itself.</summary>
    public virtual string FrameShares(string total, string self) => $"{total} total, {self} self";

    /// <summary>A frame's weight and its share of the flame graph, with what it calls and by itself.</summary>
    public virtual string FrameWeights(string total, string totalShare, string self, string selfShare) =>
        $"{total} total ({totalShare}), {self} self ({selfShare})";

    /// <summary>A frame as a screen reader's list gives it: its name, how deep it is, and what
    /// <see cref="FrameShares"/> or <see cref="FrameWeights"/> made of its weight.</summary>
    public virtual string FrameAtLevel(string frame, int level, string weight) => $"{frame}, level {level}, {weight}";

    // ── Words for what the app gave no name ──

    /// <summary>In a legend: a series without a name.</summary>
    public virtual string Series(int number) => $"Series {number}";
    /// <summary>One value of a histogram, for <see cref="Count"/>.</summary>
    public virtual string Value => "value";
    /// <summary>Several values of a histogram, for <see cref="Count"/> and <see cref="EmptyHistogram"/>.</summary>
    public virtual string Values => "values";
    /// <summary>The values of a sparkline, for <see cref="Sparkline"/> and <see cref="EmptySparkline"/>.</summary>
    public virtual string Points => "points";
}
