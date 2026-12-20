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

// The compare view: two runs, one ratio bar per benchmark they share, coloured only where the
// compare rule calls the change real (plan 23 §4.2, RunComparer).
public sealed partial class TempoApp
{
    private Element CompareView(Theme theme)
    {
        var column = Flex.Column(gap: 0).FlexGrow(1).MinHeight(0).AutomationId("tempo-compare");
        if (_runs.Count < 2 || Comparison is not { } comparison)
        {
            column.AddChild(Note(_runs.Count < 2
                ? "Open a second run to compare: a BenchmarkDotNet report or perf-suite capture of the same benchmarks."
                : "Pick two runs to compare.", theme).AutomationId("tempo-compare-empty"));
            return column;
        }

        column.AddChild(Pickers(theme));
        column.AddChild(Summary(comparison, theme));

        var rows = CompareRows(comparison);
        var content = Flex.Column(gap: 12).Padding(new Thickness(4, 16, 16, 16));
        var ratios = rows.Where(r => r.Ratio is not null).ToList();
        if (ratios.Count > 0)
            content.AddChild(RatioChart(ratios, comparison));
        var others = rows.Where(r => r.Ratio is null).ToList();
        if (others.Count > 0)
            content.AddChild(NotCompared(others, theme));
        if (rows.Count == 0)
            content.AddChild(Note(_changesOnly ? "No change past the threshold."
                : _filter.Length > 0 ? $"No benchmark matches “{_filter}”." : "The runs have no benchmarks.", theme));

        var selected = _selectedKey is null ? null : comparison.Rows.FirstOrDefault(r => r.Key == _selectedKey);
        column.AddChild(WithDetails(content,
            BenchmarkDetails(selected?.Benchmark, selected, selected?.Current is null ? comparison.Base : comparison.Current, theme),
            theme));
        return column;
    }

    private Element Pickers(Theme theme)
    {
        var row = Flex.Row(gap: 8).AlignItems(AlignItems.Center).FlexWrap(FlexWrap.Wrap)
            .Padding(new Thickness(14, 16, 8, 16)).FlexShrink(0)
            .AutomationId("tempo-pickers");
        var names = RunNames();
        row.AddChild(Labelled("Base", Dropdown.New(names, IndexOf(_base))
            .Changed(i => { if (i >= 0 && i < _runs.Count) SetBase(_runs[i]); })
            .AccessibleName("Base run").AutomationId("tempo-base").Width(240f), theme));

        var swap = Button.New(ButtonVariant.Ghost).OnClick(_ => Swap()).AutomationId("tempo-swap");
        swap.AddChild(Phosphor.Draw("arrows-left-right", 16f, theme.TextColor));
        swap.Tooltip("Swap the runs");
        swap.AccessibleName = "Swap the runs";
        row.AddChild(swap);

        row.AddChild(Labelled("Current", Dropdown.New(names, IndexOf(_current))
            .Changed(i => { if (i >= 0 && i < _runs.Count) SetCurrent(_runs[i]); })
            .AccessibleName("Current run").AutomationId("tempo-current").Width(240f), theme));

        row.AddChild(Flex.Row().Width(8f));
        row.AddChild(Labelled("Threshold", NumericUpDown.New(_settings.Data.ThresholdPercent, 0, 100, 1)
            .Changed(SetThreshold)
            .AccessibleName("Threshold, percent").AutomationId("tempo-threshold").Width(90f), theme));
        row.AddChild(Text.New("%").TextColor(theme.Secondary));

        var changes = Checkbox.New(_changesOnly, "Changes only")
            .OnCheckedChanged(on => { _changesOnly = on; MarkDirty(); })
            .AutomationId("tempo-changes-only");
        row.AddChild(changes);
        row.AddChild(FilterBox(theme));
        return row;
    }

    /// <summary>Each run's name in the pickers: its time and title, and the file when two runs
    /// share both.</summary>
    private List<string> RunNames()
    {
        var names = _runs.ConvertAll(r => $"{Format.When(r.Time)} · {r.Title}");
        var seen = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var n in names) seen[n] = seen.GetValueOrDefault(n) + 1;
        for (int i = 0; i < names.Count; i++)
            if (seen[names[i]] > 1) names[i] += $" ({Path.GetFileName(_runs[i].Source)})";
        return names;
    }

    private Element Summary(RunComparison comparison, Theme theme)
    {
        var charts = theme.Get<ChartTheme>();
        var column = Flex.Column(gap: 4).Padding(new Thickness(0, 16, 8, 16)).FlexShrink(0)
            .AutomationId("tempo-summary");
        var row = Flex.Row(gap: 14).AlignItems(AlignItems.Center).FlexWrap(FlexWrap.Wrap);
        row.AddChild(Count(comparison.Count(Verdict.Slower), "slower", "▲", charts.Slower));
        row.AddChild(Count(comparison.Count(Verdict.Faster), "faster", "▼", charts.Faster));
        row.AddChild(Count(comparison.Count(Verdict.Unchanged), "unchanged", "•", charts.Unchanged));
        if (comparison.Count(Verdict.Added) is > 0 and var added) row.AddChild(Count(added, "new", "+", theme.Secondary));
        if (comparison.Count(Verdict.Removed) is > 0 and var removed) row.AddChild(Count(removed, "gone", "−", theme.Secondary));
        if (comparison.Count(Verdict.Failed) is > 0 and var failed) row.AddChild(Count(failed, "failed", "✗", theme.Danger));
        column.AddChild(row);
        foreach (var warning in comparison.Warnings)
            column.AddChild(Warning(warning, theme));
        return column;

        // A status colour never comes without its glyph, so the counts read the same to someone
        // who cannot tell the two colours apart.
        Element Count(int n, string word, string glyph, Color color)
        {
            var item = Flex.Row(gap: 4).AlignItems(AlignItems.Center);
            item.AddChild(Text.New(glyph).TextColor(color).FontWeight(FontWeight.Bold));
            item.AddChild(Text.New($"{n:N0} {word}").MaxLines(1));
            item.AccessibleName = $"{n:N0} {word}";
            return item;
        }
    }

    /// <summary>The compare view's rows that match the filter (and, with "changes only", the ones
    /// that moved, appeared, went or failed), in the comparison's order.</summary>
    internal List<BenchmarkComparison> CompareRows(RunComparison comparison)
    {
        var rows = new List<BenchmarkComparison>(comparison.Rows.Count);
        foreach (var r in comparison.Rows)
        {
            if (_changesOnly && r.Verdict == Verdict.Unchanged) continue;
            if (!Matches(r.Benchmark)) continue;
            rows.Add(r);
        }
        return rows;
    }

    private Element RatioChart(IReadOnlyList<BenchmarkComparison> rows, RunComparison comparison)
    {
        var chart = Chart.Bars(rows)
            .Label(r => r.Benchmark.Label)
            .Value(r => r.Ratio ?? 1)
            .Axis(Format.RatioAxis().Title($"{Format.Statistic(comparison.Current.TimeStatistic)} time, current ÷ base (under 1 is faster)"))
            .Baseline(1)
            .Mark(r => r.Verdict switch
            {
                Verdict.Faster => Change.Faster,
                Verdict.Slower => Change.Slower,
                _ => Change.None,
            })
            .Group(r => r.Benchmark.Group)
            .ShowValues()
            .Selected(_selectedKey is null ? null : rows.FirstOrDefault(r => r.Key == _selectedKey))
            .OnSelect(r => Select(r.Key));
        chart.AccessibleName = "Change of each benchmark, current over base";
        chart.AutomationId = "tempo-ratio-chart";
        return chart;
    }

    private Element NotCompared(IReadOnlyList<BenchmarkComparison> rows, Theme theme)
    {
        var column = Flex.Column(gap: 4).AutomationId("tempo-not-compared");
        column.AddChild(Text.New($"Not compared ({rows.Count})").FontWeight(FontWeight.SemiBold));
        foreach (var r in rows)
        {
            var (glyph, word, color) = r.Verdict switch
            {
                Verdict.Added => ("+", "new", theme.Secondary),
                Verdict.Removed => ("−", "gone", theme.Secondary),
                _ => ("✗", "failed", theme.Danger),
            };
            var row = Flex.Row(gap: 6).AlignItems(AlignItems.Center).OnClick(_ => Select(r.Key));
            row.AddChild(Text.New(glyph).TextColor(color).FontWeight(FontWeight.Bold));
            row.AddChild(Text.New($"{r.Benchmark.Group} · {r.Benchmark.Label}").MaxLines(1)
                .TextOverflow(TextOverflow.Ellipsis).FlexShrink(1));
            row.AddChild(Text.New(word).TextColor(theme.Secondary).MaxLines(1));
            row.AccessibleName = $"{r.Benchmark.Label}, {word}";
            column.AddChild(row);
        }
        return column;
    }
}
