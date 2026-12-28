using System.Globalization;
using HultUI.Charts;
using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Styling;
using Tempo.Core;
using Text = HultUI.Core.Builders.Text;

namespace Tempo;

// Frame times (plan 23 §1.2): a HULTUI_FRAME_TIMES file's frames over time, with its input as a
// second series and percentile lines, the input script's steps as a table that narrows the chart
// to one, and in the details pane where a frame's time went, pass by pass.
public sealed partial class TempoApp
{
    /// <summary>A frame's budget at 60 Hz, in milliseconds: the line every frame-time chart has.</summary>
    internal const double FrameBudget = 1000.0 / 60;

    private FrameTimeLog? _log;
    private int _windowFilter;          // 0: every window
    private ScriptStepSpan? _step;      // null: the whole file
    private FrameRow? _frameRow;
    private TableView<ScriptStepSpan>? _stepTable;

    internal FrameTimeLog? ShownFrameLog => _log;

    internal ScriptStepSpan? SelectedStep => _step;

    internal FrameRow? SelectedFrameRow => _frameRow;

    internal void ShowFrameTimes(FrameTimeLog log, bool switchView)
    {
        if (!ReferenceEquals(_log, log))
        {
            _log = log;
            _windowFilter = 0;
            _step = null;
            _frameRow = null;
        }
        if (switchView) _view = View.FrameTimes;
        MarkDirty();
    }

    internal void Close(FrameTimeLog log)
    {
        int at = _logs.FindIndex(l => ReferenceEquals(l, log));
        if (at < 0) return;
        _logs.RemoveAt(at);
        if (ReferenceEquals(_log, log))
        {
            _log = null;
            if (_logs.Count > 0) ShowFrameTimes(_logs[Math.Min(at, _logs.Count - 1)], switchView: false);
        }
        MarkDirty();
    }

    internal void SelectStep(ScriptStepSpan? step)
    {
        if (ReferenceEquals(step, _step)) return;
        _step = step;
        _frameRow = null;
        MarkDirty();
    }

    internal void SelectFrameRow(FrameRow? row)
    {
        if (ReferenceEquals(row, _frameRow)) return;
        _frameRow = row;
        MarkDirty();
    }

    internal void SetWindowFilter(int window)
    {
        if (window == _windowFilter) return;
        _windowFilter = window;
        _frameRow = null;
        MarkDirty();
    }

    /// <summary>The rows the chart shows: the window picked, during the step picked.</summary>
    internal List<FrameRow> RowsInView(FrameTimeLog log, FrameRowKind kind)
    {
        var rows = new List<FrameRow>();
        foreach (var r in log.Rows)
        {
            if (r.Kind != kind) continue;
            if (_windowFilter != 0 && r.Window != _windowFilter) continue;
            if (_step is { } s && (r.Step != s.Step || r.At < s.Start || r.At > s.End)) continue;
            rows.Add(r);
        }
        return rows;
    }

    /// <summary>The time below which <paramref name="percent"/> % of <paramref name="sorted"/> came
    /// in, by nearest rank, as <see cref="FrameTimeLog.FramePercentile"/> takes it.</summary>
    internal static double? Percentile(double[] sorted, double percent)
    {
        if (sorted.Length == 0) return null;
        int rank = (int)Math.Ceiling(Math.Clamp(percent, 0, 100) / 100 * sorted.Length);
        return sorted[Math.Clamp(rank - 1, 0, sorted.Length - 1)];
    }

    private static string Ms(double ms) => Format.Time(ms * 1e6);

    private Element FrameTimesView(Theme theme)
    {
        var column = Flex.Column(gap: 0).FlexGrow(1).MinHeight(0).AutomationId("tempo-frame-times");
        if (_log is not { } log)
        {
            column.AddChild(Note(_logs.Count == 0
                ? "Open a HULTUI_FRAME_TIMES file (docs/ENVIRONMENT.md): a CSV of every frame, input event and script step an app ran."
                : "Pick a frame-times file in the list.", theme));
            return column;
        }

        var frames = RowsInView(log, FrameRowKind.Frame);
        var inputs = RowsInView(log, FrameRowKind.Input);
        var sorted = frames.Select(f => f.Total).Order().ToArray();

        column.AddChild(FrameTimesHeader(log, theme));
        column.AddChild(FrameTimesControls(log, frames, sorted, theme));

        var content = Flex.Column(gap: 12).Padding(new Thickness(4, 16, 16, 16));
        if (frames.Count == 0)
            content.AddChild(Text.New(_step is null ? "This file has no frames." : "No frames ran during this step.")
                .TextColor(theme.Secondary));
        if (frames.Count > 0 || inputs.Count > 0)
            content.AddChild(FrameChart(frames, inputs, sorted));

        if (log.Steps.Count > 0)
        {
            content.AddChild(Text.New($"Steps ({Format.Number(log.Steps.Count)})").FontWeight(FontWeight.SemiBold));
            content.AddChild(StepsTable(log, theme));
        }

        column.AddChild(WithDetails(content, FrameRowDetails(log, frames, theme), theme));
        return column;
    }

    private static Element FrameTimesHeader(FrameTimeLog log, Theme theme)
    {
        var header = Flex.Column(gap: 4).Padding(new Thickness(14, 16, 10, 16)).FlexShrink(0)
            .AutomationId("tempo-frames-header");
        header.AddChild(Text.New(Path.GetFileName(log.Source)).FontSize(17f).FontWeight(FontWeight.SemiBold)
            .MaxLines(1).TextOverflow(TextOverflow.Ellipsis));
        var meta = new List<string>
        {
            Format.When(log.Time),
            Format.Count(log.Frames.Count, "frame", "frames"),
            Format.Count(log.Rows.Count(r => r.Kind == FrameRowKind.Input), "input event", "input events"),
            Ms(log.Duration),
        };
        if (log.Windows.Count > 1) meta.Add(Format.Count(log.Windows.Count, "window", "windows"));
        header.AddChild(Text.New(string.Join(" · ", meta)).TextColor(theme.Secondary).MaxLines(2)
            .AutomationId("tempo-frames-meta"));
        return header;
    }

    private Element FrameTimesControls(FrameTimeLog log, List<FrameRow> frames, double[] sorted, Theme theme)
    {
        var controls = Flex.Row(gap: 12).AlignItems(AlignItems.Center).FlexWrap(FlexWrap.Wrap)
            .Padding(new Thickness(0, 16, 8, 16)).FlexShrink(0);

        if (log.Windows.Count > 1)
        {
            var names = new List<string> { "Every window" };
            names.AddRange(log.Windows.Select(w => $"Window {w}"));
            int at = _windowFilter == 0 ? 0 : 1 + log.Windows.ToList().IndexOf(_windowFilter);
            controls.AddChild(Labelled("Window", Dropdown.New(names, at)
                .Changed(i => SetWindowFilter(i == 0 ? 0 : log.Windows[i - 1]))
                .AccessibleName("Window").AutomationId("tempo-window").Width(150f), theme));
        }
        if (_step is { } step)
        {
            var all = Button.New(ButtonVariant.Secondary).OnClick(_ => SelectStep(null)).AutomationId("tempo-all-steps");
            all.AddChild(Text.New("Show all steps").MaxLines(1));
            all.Tooltip($"The chart shows only {step.Step}");
            controls.AddChild(all);
        }

        var summary = Flex.Row(gap: 16).AlignItems(AlignItems.Center).FlexWrap(FlexWrap.Wrap).AutomationId("tempo-frame-summary");
        if (sorted.Length > 0)
        {
            summary.AddChild(Figure("Median", Ms(Percentile(sorted, 50)!.Value), theme));
            summary.AddChild(Figure("95th", Ms(Percentile(sorted, 95)!.Value), theme));
            summary.AddChild(Figure("99th", Ms(Percentile(sorted, 99)!.Value), theme));
            summary.AddChild(Figure("Slowest", Ms(sorted[^1]), theme));
            int over = frames.Count(f => f.Total > FrameBudget);
            summary.AddChild(Figure(string.Create(CultureInfo.InvariantCulture, $"Over {FrameBudget:0.0} ms"), over == 0 ? "none"
                : string.Create(CultureInfo.InvariantCulture, $"{over:N0} ({(double)over / frames.Count * 100:0.#} %)"), theme));
        }
        controls.AddChild(summary);
        return controls;
    }

    private static Element Figure(string name, string value, Theme theme)
    {
        var column = Flex.Column(gap: 0);
        column.AddChild(Text.New(name).FontSize(11f).TextColor(theme.Secondary).MaxLines(1));
        column.AddChild(Text.New(value).FontWeight(FontWeight.SemiBold).MaxLines(1));
        column.AccessibleName = $"{name}: {value}";
        return column;
    }

    private Element FrameChart(List<FrameRow> frames, List<FrameRow> inputs, double[] sorted)
    {
        var chart = Chart.Scatter(frames).SeriesName("Frames")
            .X(r => r.At * 1e6, Format.DurationAxis().Title("Time since the application started"))
            .Y(r => r.Total * 1e6, Format.DurationAxis().Title("Time taken"))
            .FromZero()
            .PointSize(4f)
            .Selected(_frameRow)
            .OnSelect(SelectFrameRow)
            .Height(300f);
        if (inputs.Count > 0) chart.Series("Input handled", inputs);
        if (Percentile(sorted, 50) is double p50) chart.Rule(p50 * 1e6, "median");
        if (sorted.Length >= 20 && Percentile(sorted, 95) is double p95) chart.Rule(p95 * 1e6, "95th");
        if (sorted.Length >= 100 && Percentile(sorted, 99) is double p99) chart.Rule(p99 * 1e6, "99th");
        chart.Rule(FrameBudget * 1e6, "60 Hz");   // the chart adds the value: "60 Hz 16.7 ms"
        chart.AccessibleName = _step is { } s ? $"Frame times during {s.Step}" : "Frame times";
        chart.AutomationId = "tempo-frame-chart";
        return chart;
    }

    private Element StepsTable(FrameTimeLog log, Theme theme)
    {
        var table = _stepTable ??= new TableView<ScriptStepSpan>(
        [
            new() { Id = "step", Header = "Step", Text = s => s.Step, Fill = 1, MinWidth = 160, CanHide = false },
            new() { Id = "start", Header = "Start", Text = s => Ms(s.Start), Width = 90, Align = ColumnAlign.End,
                Compare = (a, b) => a.Start.CompareTo(b.Start) },
            new() { Id = "length", Header = "Length", Text = s => Ms(s.End - s.Start), Width = 90, Align = ColumnAlign.End,
                Compare = (a, b) => (a.End - a.Start).CompareTo(b.End - b.Start), FirstSort = SortDirection.Descending },
            new() { Id = "frames", Header = "Frames", Text = s => s.Frames.ToString("N0", CultureInfo.InvariantCulture), Width = 70,
                Align = ColumnAlign.End, Compare = (a, b) => a.Frames.CompareTo(b.Frames), FirstSort = SortDirection.Descending },
            new() { Id = "inputs", Header = "Input", Text = s => s.Inputs.ToString("N0", CultureInfo.InvariantCulture), Width = 64,
                Align = ColumnAlign.End, Compare = (a, b) => a.Inputs.CompareTo(b.Inputs), FirstSort = SortDirection.Descending },
            new() { Id = "slowest", Header = "Slowest frame", Text = s => s.Frames == 0 ? Format.None : Ms(s.SlowestFrame), Width = 110,
                Align = ColumnAlign.End, Compare = (a, b) => a.SlowestFrame.CompareTo(b.SlowestFrame), FirstSort = SortDirection.Descending },
        ], MarkDirty);

        var sorted = table.Sort(log.Steps);
        int selected = -1;
        for (int i = 0; i < sorted.Count; i++)
            if (ReferenceEquals(sorted[i], _step)) { selected = i; break; }

        // The table is part of a page that scrolls, so it is as tall as its rows (up to a point,
        // then it scrolls itself).
        float height = 30f + Math.Min(sorted.Count, 12) * 28f + 4f;
        var list = table.List(log.Steps)
            .SelectedIndex(selected)
            .SelectionHighlight(theme.Primary with { A = 48 }, 0f)
            .HoverHighlight(theme.TextColor with { A = 14 }, 0f)
            .OnActivateItem(s => SelectStep(ReferenceEquals(s, _step) ? null : s))
            .OnKeyDown(e => OnStepsKey(e, sorted, selected))
            .AccessibleItemLabel(s => $"{s.Step}, from {Ms(s.Start)} for {Ms(s.End - s.Start)}, {Format.Count(s.Frames, "frame", "frames")}, " +
                $"{Format.Count(s.Inputs, "input event", "input events")}" + (s.Frames > 0 ? $", slowest frame {Ms(s.SlowestFrame)}" : ""))
            .Height(height)
            .AccessibleName("Script steps")
            .AutomationId("tempo-steps");
        list.IsFocusable = true;
        return list;
    }

    private void OnStepsKey(KeyDownEvent e, IReadOnlyList<ScriptStepSpan> sorted, int at)
    {
        if (e.Modifiers != KeyModifiers.None || sorted.Count == 0) return;
        int next = e.Key switch
        {
            KeyCode.Up => Math.Max(0, at - 1),
            KeyCode.Down => Math.Min(sorted.Count - 1, at + 1),
            KeyCode.Home => 0,
            KeyCode.End => sorted.Count - 1,
            _ => -2,
        };
        if (e.Key == KeyCode.Escape && _step is not null)
        {
            SelectStep(null);
            e.Handled = true;
            return;
        }
        if (next == -2) return;
        e.Handled = true;
        if (next == at || next < 0) return;
        SelectStep(sorted[next]);
    }

    private Element FrameRowDetails(FrameTimeLog log, List<FrameRow> frames, Theme theme)
    {
        var scroll = ScrollView.Vertical().FlexGrow(1).MinHeight(0).AutomationId("tempo-details");
        var column = Flex.Column(gap: 10).Padding(new Thickness(14, 14, 16, 14));
        scroll.AddChild(column);

        if (_frameRow is { } row)
        {
            string what = row.Kind switch
            {
                FrameRowKind.Frame => "Frame",
                FrameRowKind.Input => $"Input: {row.Event}",
                _ => "Step",
            };
            column.AddChild(Text.New($"{what} at {Ms(row.At)}").FontSize(15f).FontWeight(FontWeight.SemiBold)
                .AutomationId("tempo-details-title"));
            var pairs = new List<(string, string)> { ("Time taken", Ms(row.Total)) };
            if (row.Step.Length > 0) pairs.Add(("Step", row.Step));
            if (log.Windows.Count > 1) pairs.Add(("Window", row.Window.ToString(CultureInfo.InvariantCulture)));
            pairs.Add(("Allocated", Format.Bytes(row.Bytes)));
            column.AddChild(Pairs(pairs, theme));
            if (row.Passes is { } passes)
            {
                column.AddChild(Section("Passes", theme));
                column.AddChild(PhaseBars(passes.Named().Select(p => new Phase(p.Name, p.Ms * 1e6)).ToList(), theme));
            }
            return scroll;
        }

        column.AddChild(Text.New(_step is { } step ? step.Step : "Every frame").FontSize(15f).FontWeight(FontWeight.SemiBold)
            .AutomationId("tempo-details-title"));
        var withPasses = frames.Where(f => f.Passes is not null).ToList();
        if (withPasses.Count > 0)
        {
            column.AddChild(Section($"Median of each pass ({Format.Count(withPasses.Count, "frame", "frames")})", theme));
            var names = withPasses[0].Passes!.Value.Named().Select(p => p.Name).ToList();
            var medians = new List<Phase>();
            for (int i = 0; i < names.Count; i++)
            {
                var values = withPasses.Select(f => f.Passes!.Value.Named().ElementAt(i).Ms).Order().ToArray();
                medians.Add(new Phase(names[i], (Percentile(values, 50) ?? 0) * 1e6));
            }
            column.AddChild(PhaseBars(medians, theme));
            long bytes = withPasses.Sum(f => f.Bytes);
            column.AddChild(Pairs([("Allocated", $"{Format.Bytes(bytes)} in all, {Format.Bytes((double)bytes / withPasses.Count)} a frame")], theme));
        }
        column.AddChild(Text.New("Select a point to see one frame's passes, or a step to see only its frames.")
            .TextColor(theme.Secondary).FontSize(12f));
        return scroll;
    }
}
