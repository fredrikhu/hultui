using HultUI.Charts;
using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Styling;
using HultUI.Icons;
using Tempo.Core;
using Tempo.Core.Comparing;
using Tempo.Core.Reading;
using Text = HultUI.Core.Builders.Text;

namespace Tempo;

// The overview: one bar per benchmark of the shown run, with its error bar and allocations,
// grouped, sorted and filtered (plan 23 §1.2).
public sealed partial class TempoApp
{
    private static readonly string[] GroupNames = ["Type", "Parameters", "Job", "None"];
    private static readonly string[] SortNames = ["File order", "Name", "Slowest first", "Most allocated"];

    private Element Overview(Theme theme)
    {
        var run = _shown;
        var column = Flex.Column(gap: 0).FlexGrow(1).MinHeight(0).AutomationId("tempo-overview");
        if (run is null)
        {
            column.AddChild(Note(_runs.Count == 0 ? "No runs are open: the profiles and frame times have views of their own." : "Pick a run in the list.", theme));
            return column;
        }

        column.AddChild(RunHeader(run, theme));

        var controls = Flex.Row(gap: 8).AlignItems(AlignItems.Center).FlexWrap(FlexWrap.Wrap)
            .Padding(new Thickness(0, 16, 8, 16)).FlexShrink(0);
        controls.AddChild(FilterBox(theme));
        controls.AddChild(Labelled("Group by", Dropdown.New(GroupNames, (int)_groupBy)
            .Changed(i => { _groupBy = (GroupBy)i; MarkDirty(); })
            .AccessibleName("Group by").AutomationId("tempo-group-by").Width(130f), theme));
        controls.AddChild(Labelled("Sort", Dropdown.New(SortNames, (int)_sortBy)
            .Changed(i => { _sortBy = (SortBy)i; MarkDirty(); })
            .AccessibleName("Sort").AutomationId("tempo-sort").Width(150f), theme));

        var rows = OverviewRows(run);
        bool log = LogScale(rows);
        var logBox = Checkbox.New(log, "Log scale")
            .OnCheckedChanged(on => { _logScale = on; MarkDirty(); })
            .AutomationId("tempo-log-scale");
        logBox.Tooltip("Times on a log scale: on by itself when they span more than a hundredfold");
        controls.AddChild(logBox);
        int failed = run.Benchmarks.Count(b => b.Failed && Matches(b));
        int shown = rows.Count + failed;
        controls.AddChild(Text.New(shown == run.Benchmarks.Count
                ? Format.Count(shown, "benchmark", "benchmarks")
                : $"{shown:N0} of {Format.Count(run.Benchmarks.Count, "benchmark", "benchmarks")}")
            .TextColor(theme.Secondary).MaxLines(1).AutomationId("tempo-count"));
        column.AddChild(controls);

        var content = Flex.Column(gap: 12).Padding(new Thickness(4, 16, 16, 16));
        if (rows.Count > 0)
        {
            content.AddChild(TimeChart(run, rows, log));
        }
        else if (failed == 0)
        {
            content.AddChild(Note(_filter.Length > 0 ? $"No benchmark matches “{_filter}”." : "This run has no benchmarks.", theme));
        }
        if (failed > 0)
            content.AddChild(FailedList(run.Benchmarks.Where(b => b.Failed && Matches(b)).ToList(), theme));

        var selected = _selectedKey is null ? null : run.Find(_selectedKey);
        column.AddChild(WithDetails(content, BenchmarkDetails(selected, null, run, theme), theme));
        return column;
    }

    /// <summary>A pane's content in a scroll view (or as it is, when it scrolls its own parts),
    /// and the details pane beside it.</summary>
    private Element WithDetails(Element content, Element details, Theme theme, bool scroll = true)
    {
        var row = Flex.Row(gap: 0).FlexGrow(1).MinHeight(0).AlignItems(AlignItems.Stretch);
        if (scroll)
        {
            var view = ScrollView.Vertical().FlexGrow(1).MinWidth(0).AutomationId("tempo-chart-scroll");
            view.AddChild(content);
            row.AddChild(view);
        }
        else
        {
            row.AddChild(content.FlexGrow(1).MinWidth(0));
        }
        var handle = _detailsSplit.Handle();
        handle.AccessibleName = "Resize the details";
        row.AddChild(handle);
        row.AddChild(Box.New().Width(_detailsSplit.Size).FlexShrink(0).MinHeight(0)
            .Background(theme.Surface)
            .Border(new Thickness(0, 0, 0, 1), theme.Border)
            .Children(details));
        return row;
    }

    private Element RunHeader(BenchmarkRun run, Theme theme)
    {
        var header = Flex.Column(gap: 4).Padding(new Thickness(14, 16, 10, 16)).FlexShrink(0)
            .AutomationId("tempo-run-header");
        header.AddChild(Text.New(run.Title).FontSize(17f).FontWeight(FontWeight.SemiBold)
            .MaxLines(1).TextOverflow(TextOverflow.Ellipsis));

        var meta = new List<string> { Format.When(run.Time), Format.Kind(run.Format) };
        if (!string.IsNullOrWhiteSpace(run.Commit)) meta.Add("commit " + run.Commit);
        string machine = Format.Machine(run.Machine);
        if (machine.Length > 0) meta.Add(machine);
        header.AddChild(Text.New(string.Join(" · ", meta)).TextColor(theme.Secondary).MaxLines(2)
            .AutomationId("tempo-run-meta"));

        if (run.Machine.IsDebug)
            header.AddChild(Warning("Built in Debug: its times say little about a Release build.", theme));
        foreach (var note in run.Notes)
            header.AddChild(Text.New(note).FontSize(12f).TextColor(theme.Secondary));
        return header;
    }

    private Element FilterBox(Theme theme)
    {
        var input = TextInput.New(_filter).Width(220f)
            .PlaceholderText("Filter benchmarks")
            .OnTextChanged(SetFilter)
            .AccessibleName("Filter benchmarks")
            .AutomationId("tempo-filter");
        input.Tooltip($"Filter by name, type, job or parameters ({Shortcuts.Keys("find")})");
        input.WithRef(_filterRef);
        return input;
    }

    private static Element Labelled(string label, Element control, Theme theme)
    {
        var row = Flex.Row(gap: 6).AlignItems(AlignItems.Center);
        row.AddChild(Text.New(label).TextColor(theme.Secondary).MaxLines(1));
        row.AddChild(control);
        return row;
    }

    private static Element Note(string text, Theme theme) =>
        Text.New(text).TextColor(theme.Secondary).Padding(new Thickness(16));

    private static Element Warning(string text, Theme theme)
    {
        var row = Flex.Row(gap: 6).AlignItems(AlignItems.Center);
        row.AddChild(Phosphor.Draw("warning", 14f, theme.Danger));
        row.AddChild(Text.New(text).FontSize(12f).FlexShrink(1));
        return row;
    }

    /// <summary>Whether the times are drawn on a log scale: as the user chose, or by themselves
    /// when the slowest is more than a hundred times the fastest, where on a linear scale every
    /// bar but the slowest few is a sliver.</summary>
    internal bool LogScale(IReadOnlyList<Benchmark> rows)
    {
        if (_logScale is bool chosen) return chosen;
        double lo = double.PositiveInfinity, hi = 0;
        foreach (var b in rows)
            if (b.Time is double t && t > 0 && double.IsFinite(t)) { lo = Math.Min(lo, t); hi = Math.Max(hi, t); }
        return hi > 0 && hi / lo > 100;
    }

    private Element TimeChart(BenchmarkRun run, IReadOnlyList<Benchmark> rows, bool log)
    {
        string statistic = Format.Statistic(run.TimeStatistic);
        bool intervals = rows.Any(b => b.Statistics?.ConfidenceInterval is not null);
        var axis = Format.DurationAxis().Title(intervals
            ? $"{statistic} per operation, with its {Level(rows)} interval"
            : $"{statistic} per operation");
        if (log) axis = axis.Logarithmic();
        var chart = Chart.Bars(rows)
            .Label(b => _groupBy == GroupBy.Parameters && b.Parameters.Count > 0 ? b.Name : b.Label)
            .Value(b => b.Time ?? 0, intervals ? b => b.Statistics?.ConfidenceInterval?.Margin ?? 0 : null)
            .Axis(axis)
            .ShowValues()
            .Selected(_selectedKey is null ? null : rows.FirstOrDefault(b => b.Key == _selectedKey))
            .OnSelect(b => Select(b.Key));
        if (GroupOf(_groupBy) is { } group) chart.Group(group);
        if (rows.Any(b => b.AllocatedBytes is not null))
            chart.Value2(b => b.AllocatedBytes ?? 0, Format.BytesAxis().Title("Allocated per operation"));
        chart.AccessibleName = $"{statistic} time of each benchmark";
        chart.AutomationId = "tempo-time-chart";
        return chart;
    }

    private static string Level(IReadOnlyList<Benchmark> rows)
    {
        foreach (var b in rows)
            if (b.Statistics?.ConfidenceInterval is { } ci && double.IsFinite(ci.Level))
                return ci.Level.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + " %";   // a percentage already
        return "confidence";
    }

    private Element FailedList(IReadOnlyList<Benchmark> failed, Theme theme)
    {
        var column = Flex.Column(gap: 4).AutomationId("tempo-failed");
        column.AddChild(Text.New($"Failed ({failed.Count})").FontWeight(FontWeight.SemiBold));
        foreach (var b in failed)
        {
            var row = Flex.Row(gap: 6).AlignItems(AlignItems.Center).OnClick(_ => Select(b.Key));
            row.AddChild(Phosphor.Draw("x-circle", 14f, theme.Danger));
            row.AddChild(Text.New($"{b.Group} · {b.Label}").MaxLines(1).TextOverflow(TextOverflow.Ellipsis).FlexShrink(1));
            column.AddChild(row);
        }
        return column;
    }

    private static Func<Benchmark, string>? GroupOf(GroupBy by) => by switch
    {
        GroupBy.Type => b => b.Group,
        GroupBy.Parameters => b => b.Parameters.Count == 0 ? "No parameters" : b.ParameterText,
        GroupBy.Job => b => b.Job ?? "Default job",
        _ => null,
    };

    private bool Matches(Benchmark b)
    {
        if (_filter.Length == 0) return true;
        var f = _filter.Trim();
        return b.Label.Contains(f, StringComparison.OrdinalIgnoreCase)
            || b.Group.Contains(f, StringComparison.OrdinalIgnoreCase)
            || (b.Job?.Contains(f, StringComparison.OrdinalIgnoreCase) ?? false)
            || (b.Namespace?.Contains(f, StringComparison.OrdinalIgnoreCase) ?? false);
    }

    /// <summary>The overview's bars: the benchmarks that ran and match the filter, each group
    /// where its first benchmark is in the file, sorted inside it.</summary>
    internal List<Benchmark> OverviewRows(BenchmarkRun run)
    {
        var group = GroupOf(_groupBy);
        var rows = new List<(Benchmark B, int Index, int Group)>();
        var groups = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < run.Benchmarks.Count; i++)
        {
            var b = run.Benchmarks[i];
            if (b.Failed || !Matches(b)) continue;
            int g = 0;
            if (group is not null)
            {
                string key = group(b);
                if (!groups.TryGetValue(key, out g)) groups[key] = g = groups.Count;
            }
            rows.Add((b, i, g));
        }
        rows.Sort((x, y) =>
        {
            int c = x.Group.CompareTo(y.Group);
            if (c != 0) return c;
            c = _sortBy switch
            {
                SortBy.Name => string.Compare(x.B.Label, y.B.Label, StringComparison.CurrentCultureIgnoreCase),
                SortBy.Slowest => (y.B.Time ?? 0).CompareTo(x.B.Time ?? 0),
                SortBy.Allocations => (y.B.AllocatedBytes ?? -1).CompareTo(x.B.AllocatedBytes ?? -1),
                _ => 0,
            };
            return c != 0 ? c : x.Index.CompareTo(y.Index);
        });
        return rows.ConvertAll(r => r.B);
    }
}
