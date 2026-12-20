using System.Globalization;
using HultUI.Charts;
using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Styling;
using Tempo.Core;
using Tempo.Core.Comparing;
using Tempo.Core.Reading;
using Text = HultUI.Core.Builders.Text;

namespace Tempo;

// The details pane: everything the file says about the selected benchmark, and in the compare
// view why the rule called its change what it did.
public sealed partial class TempoApp
{
    private Element BenchmarkDetails(Benchmark? benchmark, BenchmarkComparison? comparison, BenchmarkRun run, Theme theme)
    {
        var scroll = ScrollView.Vertical().FlexGrow(1).MinHeight(0).AutomationId("tempo-details");
        var column = Flex.Column(gap: 10).Padding(new Thickness(14, 14, 16, 14));
        scroll.AddChild(column);
        if (benchmark is null)
        {
            column.AddChild(Text.New("Select a bar to see its numbers.").TextColor(theme.Secondary));
            return scroll;
        }

        column.AddChild(Text.New(benchmark.Label).FontSize(15f).FontWeight(FontWeight.SemiBold)
            .AutomationId("tempo-details-title"));
        string where = benchmark.Namespace is { Length: > 0 } ns ? $"{ns}.{benchmark.Group}" : benchmark.Group;
        column.AddChild(Text.New(where).TextColor(theme.Secondary).MaxLines(2));
        if (!string.IsNullOrWhiteSpace(benchmark.Description))
            column.AddChild(Text.New(benchmark.Description!));

        if (comparison is not null)
            column.AddChild(ComparisonDetails(comparison, theme));
        else if (benchmark.Failed)
            column.AddChild(Warning("This benchmark failed: the file has no measurements for it.", theme));

        if (comparison is { Base: { } b, Current: { } c })
        {
            column.AddChild(Section("Base", theme));
            column.AddChild(StatisticsTable(b, theme));
            column.AddChild(Section("Current", theme));
            column.AddChild(StatisticsTable(c, theme));
        }
        else if (!benchmark.Failed)
        {
            column.AddChild(Section("Statistics", theme));
            column.AddChild(StatisticsTable(benchmark, theme));
        }

        if (benchmark.Statistics is { Samples.Count: > 1 } stats)
        {
            column.AddChild(Section($"Measurements ({Format.Number(stats.Samples.Count)})", theme));
            var line = Chart.Sparkline(stats.Samples).Axis(Format.DurationAxis()).Height(36f);
            line.AccessibleName = $"{Format.Number(stats.Samples.Count)} measurements in the order they ran, per operation";
            column.AddChild(line);
            if (stats.Samples.Count >= 5) column.AddChild(Distribution(stats));
        }

        if (benchmark.Traces.Count > 0)
        {
            column.AddChild(Section(benchmark.Traces.Count == 1 ? "Profile" : $"Profiles ({benchmark.Traces.Count})", theme));
            column.AddChild(TraceButtons(benchmark, theme));
        }

        if (benchmark.Parameters.Count > 0 || benchmark.Job is not null)
        {
            column.AddChild(Section("Parameters", theme));
            var pairs = benchmark.Parameters.Select(p => (p.Name, p.Value)).ToList();
            if (benchmark.Job is not null) pairs.Add(("Job", benchmark.Job));
            column.AddChild(Pairs(pairs, theme));
        }

        if (benchmark.Phases.Count > 0)
        {
            column.AddChild(Section("Phases", theme));
            column.AddChild(PhaseBars(benchmark.Phases, theme));
        }

        if (benchmark.Metrics.Count > 0)
        {
            column.AddChild(Section("Metrics", theme));
            column.AddChild(Pairs(benchmark.Metrics.Select(m => (m.Name, MetricText(m))).ToList(), theme));
        }

        if (!string.IsNullOrWhiteSpace(benchmark.Detail))
        {
            column.AddChild(Section("Detail", theme));
            column.AddChild(Text.New(benchmark.Detail!).FontSize(12f));
        }

        column.AddChild(Text.New(benchmark.Key).FontSize(11f).TextColor(theme.Secondary));
        return scroll;
    }

    private Element ComparisonDetails(BenchmarkComparison comparison, Theme theme)
    {
        var charts = theme.Get<ChartTheme>();
        var (glyph, word, color) = comparison.Verdict switch
        {
            Verdict.Slower => ("▲", "Slower", charts.Slower),
            Verdict.Faster => ("▼", "Faster", charts.Faster),
            Verdict.Unchanged => ("•", "No real change", charts.Unchanged),
            Verdict.Added => ("+", "New in the current run", theme.Secondary),
            Verdict.Removed => ("−", "Gone from the current run", theme.Secondary),
            _ => ("✗", "Failed", theme.Danger),
        };
        var column = Flex.Column(gap: 4).AutomationId("tempo-verdict");
        var head = Flex.Row(gap: 6).AlignItems(AlignItems.Center);
        head.AddChild(Text.New(glyph).TextColor(color).FontWeight(FontWeight.Bold));
        string headline = comparison.Ratio is double r ? $"{word}: {Format.Change(r)} ({Format.Ratio(r)})" : word;
        head.AddChild(Text.New(headline).FontWeight(FontWeight.SemiBold));
        column.AddChild(head);
        if (comparison.Reason.Length > 0)
            column.AddChild(Text.New(comparison.Reason).FontSize(12f).AutomationId("tempo-reason"));
        if (comparison.AllocationRatio is double a && comparison.Allocation is AllocationChange.More or AllocationChange.Less)
            column.AddChild(Text.New($"Allocations {(comparison.Allocation == AllocationChange.More ? "grew" : "fell")} {Format.Change(a)}.")
                .FontSize(12f));
        return column;
    }

    /// <summary>The measurements as a histogram, the mean and the median marked: whether the time
    /// is one hump or two, and how far its tail reaches.</summary>
    private static Element Distribution(Statistics stats)
    {
        var histogram = Chart.Histogram(stats.Samples).Axis(Format.DurationAxis())
            .Noun("measurement", "measurements")
            .Height(150f)
            .AutomationId("tempo-distribution");
        if (stats.Mean is double mean && double.IsFinite(mean)) histogram.Rule(mean, "mean");
        if (stats.Median is double median && double.IsFinite(median)) histogram.Rule(median, "median");
        histogram.AccessibleName = $"Distribution of {Format.Number(stats.Samples.Count)} measurements, per operation";
        return histogram;
    }

    /// <summary>A button per profile BenchmarkDotNet wrote for the benchmark, newest first: each
    /// opens it in the hot-paths view.</summary>
    private Element TraceButtons(Benchmark benchmark, Theme theme)
    {
        var column = Flex.Column(gap: 4).AutomationId("tempo-traces");
        foreach (var trace in benchmark.Traces)
        {
            string kind = trace.Speedscope is not null ? "Speedscope" : "trace";
            string label = $"Hot paths · {Format.When(trace.Time)}{(trace.Variant is { } v ? " · " + v : "")}";
            var button = Button.New(ButtonVariant.Secondary).OnClick(_ => OpenProfile(trace, benchmark)).AutomationId("tempo-open-trace");
            button.AddChild(Text.New(label).MaxLines(1).TextOverflow(TextOverflow.Ellipsis));
            button.Tooltip($"{Path.GetFileName(trace.Path)} ({kind})");
            button.AccessibleName = $"Show the hot paths of {benchmark.Label}, profiled {Format.When(trace.Time)}{(trace.Variant is { } w ? ", " + w : "")}";
            column.AddChild(button);
        }
        return column;
    }

    private static Element Section(string text, Theme theme) =>
        Text.New(text).FontSize(11f).FontWeight(FontWeight.SemiBold).TextColor(theme.Secondary)
            .Padding(new Thickness(4, 0, 0, 0));

    private static Element StatisticsTable(Benchmark b, Theme theme)
    {
        var s = b.Statistics;
        var rows = new List<(string, string)>();
        if (s is null)
        {
            rows.Add(("Result", "failed"));
        }
        else
        {
            if (s.Mean is not null) rows.Add(("Mean", Format.Time(s.Mean)));
            if (s.Median is not null) rows.Add(("Median", Format.Time(s.Median)));
            if (s.Min is not null) rows.Add(("Minimum", Format.Time(s.Min)));
            if (s.Max is not null) rows.Add(("Maximum", Format.Time(s.Max)));
            if (s.StandardDeviation is not null) rows.Add(("Std. deviation", Format.Time(s.StandardDeviation)));
            if (s.StandardError is not null) rows.Add(("Std. error", Format.Time(s.StandardError)));
            if (s.ConfidenceInterval is { } ci)
                // Level is a percentage already (Interval: 99.9).
                rows.Add(($"{ci.Level.ToString("0.#", CultureInfo.InvariantCulture)} % interval",
                    $"{Format.Time(ci.Lower)} – {Format.Time(ci.Upper)}"));
            if (s.N > 0) rows.Add(("Measurements", s.N.ToString("N0", CultureInfo.InvariantCulture)));
        }
        if (b.AllocatedBytes is not null) rows.Add(("Allocated", Format.Bytes(b.AllocatedBytes)));
        return Pairs(rows, theme);
    }

    /// <summary>Name and value rows on a two-column grid, so the values line up.</summary>
    private static Element Pairs(IReadOnlyList<(string Name, string Value)> rows, Theme theme)
    {
        var column = Flex.Column(gap: 3);
        foreach (var (name, value) in rows)
        {
            var row = Flex.Row(gap: 8).AlignItems(AlignItems.FlexStart);
            row.AddChild(Text.New(name).TextColor(theme.Secondary).Width(110f).FlexShrink(0).MaxLines(2));
            row.AddChild(Text.New(value).FlexGrow(1).FlexShrink(1).MinWidth(0));
            row.AccessibleName = $"{name}: {value}";
            column.AddChild(row);
        }
        return column;
    }

    /// <summary>A step's phases as bars of one scale: where the time of one perf-suite step went.</summary>
    private static Element PhaseBars(IReadOnlyList<Phase> phases, Theme theme)
    {
        var charts = theme.Get<ChartTheme>();
        double total = phases.Sum(p => Math.Max(0, p.Nanoseconds));
        var column = Flex.Column(gap: 3);
        for (int i = 0; i < phases.Count; i++)
        {
            var p = phases[i];
            float share = total > 0 ? (float)(Math.Max(0, p.Nanoseconds) / total) : 0;
            var row = Flex.Row(gap: 8).AlignItems(AlignItems.Center);
            row.AddChild(Text.New(p.Name).TextColor(theme.Secondary).Width(60f).FlexShrink(0).MaxLines(1));
            var track = Box.New().FlexGrow(1).Height(8f).CornerRadius(2f).Background(theme.TextColor with { A = 18 });
            track.AddChild(Box.New().Width(Dimension.Percent(share * 100)).Height(8f).CornerRadius(2f)
                .Background(charts.SeriesColor(i)));
            row.AddChild(track);
            row.AddChild(Text.New(Format.Time(p.Nanoseconds)).Width(70f).FlexShrink(0).MaxLines(1));
            row.AccessibleName = $"{p.Name}: {Format.Time(p.Nanoseconds)}, {share * 100:0} %";
            column.AddChild(row);
        }
        return column;
    }

    private static string MetricText(Metric m)
    {
        string value = Math.Abs(m.Value) >= 1000 || m.Value == Math.Floor(m.Value)
            ? m.Value.ToString("N0", CultureInfo.InvariantCulture)
            : m.Value.ToString("0.###", CultureInfo.InvariantCulture);
        return string.IsNullOrEmpty(m.Unit) ? value : $"{value} {m.Unit}";
    }
}
