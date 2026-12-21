using System.Globalization;
using HultUI.Charts;
using Tempo.Core;

namespace Tempo;

/// <summary>How Tempo writes times, sizes, dates and changes: the chart axes' own units, so a
/// number in the details pane reads as the bar it belongs to does. Numbers are in the invariant
/// culture everywhere ("1.92 ms"), as BenchmarkDotNet and the perf suite print them and as the
/// compare rule's reasons are written, so a window never mixes "1,92" with "1.92".</summary>
internal static class Format
{
    public static readonly CultureInfo Culture = CultureInfo.InvariantCulture;

    private static readonly NumberAxis Durations = DurationAxis();
    private static readonly NumberAxis Sizes = BytesAxis();

    public static NumberAxis DurationAxis() => NumberAxis.Duration().Culture(Culture);

    public static NumberAxis BytesAxis() => NumberAxis.Bytes().Culture(Culture);

    public static NumberAxis RatioAxis() => NumberAxis.Ratio().Culture(Culture);

    public const string None = "—";

    public static string Time(double? nanoseconds) =>
        nanoseconds is double v && double.IsFinite(v) ? Durations.FormatValue(v) : None;

    public static string TimeWithError(double? nanoseconds, double? error) =>
        nanoseconds is double v && double.IsFinite(v)
            ? error is double e && double.IsFinite(e) && e > 0 ? Durations.FormatValue(v, e) : Durations.FormatValue(v)
            : None;

    public static string Bytes(double? bytes) =>
        bytes is double v && double.IsFinite(v) ? Sizes.FormatValue(v) : None;

    public static string When(DateTimeOffset? time) =>
        time is { } t ? t.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) : "no date";

    /// <summary>A ratio as a change: 1.3 is "+30 %", 0.92 "−8.0 %" (one decimal under 10 %, a real
    /// minus sign), as the compare rule's reasons write it.</summary>
    public static string Change(double ratio)
    {
        if (!double.IsFinite(ratio)) return None;
        double delta = (ratio - 1) * 100;
        double size = Math.Abs(delta);
        string digits = size < 10
            ? size.ToString("0.0", CultureInfo.InvariantCulture)
            : size.ToString("0", CultureInfo.InvariantCulture);
        if (digits is "0.0") return "0 %";
        return (delta < 0 ? "−" : "+") + digits + " %";
    }

    public static string Ratio(double ratio) =>
        double.IsFinite(ratio) ? ratio.ToString("0.00", CultureInfo.InvariantCulture) + "×" : None;

    public static string Kind(RunFormat format) => format switch
    {
        RunFormat.BenchmarkDotNet => "BenchmarkDotNet",
        RunFormat.PerfSuite => "Perf suite",
        _ => format.ToString(),
    };

    public static string Count(int n, string one, string many) =>
        n.ToString("N0", CultureInfo.InvariantCulture) + " " + (n == 1 ? one : many);

    public static string Number(int n) => n.ToString("N0", CultureInfo.InvariantCulture);

    public static string Statistic(TimeStatistic statistic) =>
        statistic == TimeStatistic.Median ? "Median" : "Mean";

    /// <summary>The machine as one line: what of name, CPU, OS, runtime, configuration and tool the
    /// file says, in that order.</summary>
    public static string Machine(MachineInfo m)
    {
        var parts = new List<string>(6);
        if (!string.IsNullOrWhiteSpace(m.Name)) parts.Add(m.Name!);
        if (!string.IsNullOrWhiteSpace(m.Cpu))
            parts.Add(m.Cores is int cores ? $"{m.Cpu} ({cores} cores)" : m.Cpu!);
        if (!string.IsNullOrWhiteSpace(m.Os)) parts.Add(m.Os!);
        if (!string.IsNullOrWhiteSpace(m.Runtime)) parts.Add(m.Runtime!);
        if (!string.IsNullOrWhiteSpace(m.Configuration)) parts.Add(m.Configuration!);
        if (!string.IsNullOrWhiteSpace(m.Tool)) parts.Add(m.Tool!);
        return string.Join(" · ", parts);
    }
}
