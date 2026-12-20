using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Reactivity;
using HultUI.Core.Styling;
using HultUI.Icons;
using Tempo.Core;
using Tempo.Core.Comparing;
using Tempo.Core.Profiles;
using Tempo.Core.Reading;
using Text = HultUI.Core.Builders.Text;

namespace Tempo;

// What is open, down the side: the runs, then the profiles and the frame-times files, and below
// them the files that could not be read.
public sealed partial class TempoApp
{
    private const float RunRowHeight = 52f;

    private readonly Ref<VirtualListElement<Profile>> _profilesRef = new();
    private readonly Ref<VirtualListElement<FrameTimeLog>> _logsRef = new();

    private Element Sidebar(Theme theme)
    {
        var column = Flex.Column(gap: 0).MinHeight(0)
            .Background(theme.Surface)
            .Border(new Thickness(0, 1, 0, 0), theme.Border)
            .AutomationId("tempo-sidebar");

        bool others = _profiles.Count > 0 || _logs.Count > 0;
        if (_runs.Count > 0 || !others)
            column.AddChild(Heading(_runs.Count == 0 ? "Runs" : $"Runs ({_runs.Count})", theme));

        if (_runs.Count > 0)
        {
            int selected = IndexOf(_view == View.Compare && _runs.Count >= 2 ? _current : _shown);
            var list = VirtualListElement<BenchmarkRun>.New()
                .Items(_runs)
                .ItemHeight(RunRowHeight)
                .RenderWith(RunRow)
                .AccessibleItemLabel(RunLabel)
                .SelectedIndex(selected)
                .SelectionHighlight(theme.Primary with { A = 48 }, 4f)
                .HoverHighlight(theme.TextColor with { A = 14 }, 4f)
                .OnActivateItem(Pick)
                .OnKeyDown(OnRunsKey)
                .FlexGrow(1)
                .MinHeight(0)
                .AccessibleName("Runs")
                .AutomationId("tempo-runs");
            list.IsFocusable = true;
            list.Box.Padding = new Thickness(0, 6, 6, 6);
            list.WithRef(_runsRef);
            if (others)
            {
                // Beside the other lists, as tall as its rows, and the one that gives way first.
                list.FlexGrow(0);
                list.Height(_runs.Count * RunRowHeight + 12f).FlexShrink(2).MinHeight(RunRowHeight + 12f);
            }
            column.AddChild(list);
        }

        if (_profiles.Count > 0)
        {
            column.AddChild(Heading($"Profiles ({_profiles.Count})", theme));
            column.AddChild(OpenList(_profiles, _profilesRef, _view == View.HotPaths ? _profile : null, "Profiles", "tempo-profiles",
                p => (ProfileName(p), $"{Format.When(p.Time)} · {(p.Format == ProfileFormat.NetTrace ? "trace" : "Speedscope")} · " +
                    Format.Count(p.Threads.Count, "thread", "threads")),
                p => ShowProfile(p, switchView: true), p => Close(p), others: _runs.Count > 0 || _logs.Count > 0));
        }

        if (_logs.Count > 0)
        {
            column.AddChild(Heading($"Frame times ({_logs.Count})", theme));
            column.AddChild(OpenList(_logs, _logsRef, _view == View.FrameTimes ? _log : null, "Frame times", "tempo-frame-logs",
                l => (Path.GetFileName(l.Source), $"{Format.When(l.Time)} · {Format.Count(l.Frames.Count, "frame", "frames")}"),
                l => ShowFrameTimes(l, switchView: true), l => Close(l), others: _runs.Count > 0 || _profiles.Count > 0));
        }

        if (others) column.AddChild(Box.New().FlexGrow(1).MinHeight(0));
        if (_problems.Count > 0)
            column.AddChild(ProblemList(theme));
        return column;
    }

    /// <summary>A short list of open files of one kind: a row each, the one its view shows
    /// selected, Up and Down to walk, Delete to close. Beside other lists it is only as tall as
    /// its rows, up to a third of the side.</summary>
    private VirtualListElement<T> OpenList<T>(List<T> items, Ref<VirtualListElement<T>> listRef, T? shown, string name, string id,
        Func<T, (string Title, string Meta)> describe, Action<T> show, Action<T> close, bool others) where T : class
    {
        var theme = _app.Theme;
        int selected = shown is null ? -1 : items.FindIndex(i => ReferenceEquals(i, shown));
        var list = VirtualListElement<T>.New()
            .Items(items)
            .ItemHeight(RunRowHeight)
            .RenderWith(item =>
            {
                var (title, meta) = describe(item);
                var row = Flex.Row(gap: 6).AlignItems(AlignItems.Center).Padding(new Thickness(6, 8)).OnClick(_ => show(item));
                var text = Flex.Column(gap: 2).FlexGrow(1).MinWidth(0);
                text.AddChild(Text.New(title).FontWeight(FontWeight.SemiBold).MaxLines(1).TextOverflow(TextOverflow.Ellipsis));
                text.AddChild(Text.New(meta).FontSize(11.5f).TextColor(theme.Secondary).MaxLines(1).TextOverflow(TextOverflow.Ellipsis));
                row.AddChild(text);
                var x = Button.New(ButtonVariant.Ghost).OnClick(e => { close(item); e.Handled = true; }).AutomationId(id + "-close");
                x.AddChild(Phosphor.Draw("x", 12f, theme.Secondary));
                x.Tooltip("Close");
                x.AccessibleName = $"Close {title}";
                x.Box.Padding = new Thickness(4);
                row.AddChild(x);
                return row;
            })
            .AccessibleItemLabel(item => { var (title, meta) = describe(item); return $"{title}, {meta}"; })
            .SelectedIndex(selected)
            .SelectionHighlight(theme.Primary with { A = 48 }, 4f)
            .HoverHighlight(theme.TextColor with { A = 14 }, 4f)
            .OnActivateItem(show)
            .OnKeyDown(e =>
            {
                if (e.Modifiers != KeyModifiers.None || items.Count == 0) return;
                int at = shown is null ? -1 : items.FindIndex(i => ReferenceEquals(i, shown));
                if (e.Key == KeyCode.Delete && at >= 0) { close(items[at]); e.Handled = true; return; }
                int next = e.Key switch
                {
                    KeyCode.Up => Math.Max(0, at - 1),
                    KeyCode.Down => Math.Min(items.Count - 1, at + 1),
                    KeyCode.Home => 0,
                    KeyCode.End => items.Count - 1,
                    _ => -2,
                };
                if (next == -2) return;
                e.Handled = true;
                if (next != at && next >= 0) { show(items[next]); listRef.Current?.ScrollIndexIntoView(next); }
            })
            .MinHeight(0)
            .AccessibleName(name)
            .AutomationId(id);
        list.Height(items.Count * RunRowHeight + 12f).FlexShrink(1).MinHeight(Math.Min(items.Count, 2) * RunRowHeight + 12f);
        if (others) list.Box.MaxHeight = Dimension.Percent(33);
        list.IsFocusable = true;
        list.Box.Padding = new Thickness(0, 6, 6, 6);
        list.WithRef(listRef);
        return list;
    }

    private static Element Heading(string text, Theme theme) =>
        Text.New(text).FontSize(11f).FontWeight(FontWeight.SemiBold).TextColor(theme.Secondary)
            .MaxLines(1).TextOverflow(TextOverflow.Ellipsis)
            .Padding(new Thickness(10, 12, 4, 12));

    private Element RunRow(BenchmarkRun run)
    {
        var theme = _app.Theme;
        var row = Flex.Row(gap: 6).AlignItems(AlignItems.Center)
            .Padding(new Thickness(6, 8))
            .OnClick(_ => Pick(run));
        row.Tooltip(run.Source);

        var text = Flex.Column(gap: 2).FlexGrow(1).MinWidth(0);
        text.AddChild(Text.New(run.Title.Length == 0 ? Path.GetFileName(run.Source) : run.Title)
            .FontWeight(FontWeight.SemiBold).MaxLines(1).TextOverflow(TextOverflow.Ellipsis));
        text.AddChild(Text.New($"{Format.When(run.Time)} · {Format.Count(run.Benchmarks.Count, "benchmark", "benchmarks")}")
            .FontSize(11.5f).TextColor(theme.Secondary).MaxLines(1).TextOverflow(TextOverflow.Ellipsis));
        row.AddChild(text);

        if (_runs.Count >= 2)
        {
            if (ReferenceEquals(run, _base)) row.AddChild(Chip("base", theme.Secondary, theme));
            else if (ReferenceEquals(run, _current)) row.AddChild(Chip("current", theme.Primary, theme));
        }

        var close = Button.New(ButtonVariant.Ghost).OnClick(e => { Close(run); e.Handled = true; })
            .AutomationId("tempo-close-run");
        close.AddChild(Phosphor.Draw("x", 12f, theme.Secondary));
        close.Tooltip($"Close ({Shortcuts.Keys("close")})");
        close.AccessibleName = $"Close {run.Title}";
        close.Box.Padding = new Thickness(4);
        row.AddChild(close);

        row.ContextMenu(() => RunMenu(run));
        return row;
    }

    private static Element Chip(string text, Color color, Theme theme) =>
        Box.New().Padding(new Thickness(1, 6)).CornerRadius(8f).FlexShrink(0)
            .Background(color with { A = 40 })
            .Children(Text.New(text).FontSize(10.5f).TextColor(theme.TextColor).MaxLines(1));

    private IReadOnlyList<ContextMenuItem> RunMenu(BenchmarkRun run)
    {
        var items = new List<ContextMenuItem>
        {
            new() { Label = "Show in the overview", Action = () => { _shown = run; Show(View.Overview); MarkDirty(); } },
        };
        if (_runs.Count >= 2)
        {
            items.Add(new() { Label = "Compare as the base", Action = () => { SetBase(run); Show(View.Compare); } });
            items.Add(new() { Label = "Compare as the current run", Action = () => { SetCurrent(run); Show(View.Compare); } });
        }
        items.Add(new() { IsSeparator = true });
        items.Add(new() { Label = "Close", Action = () => Close(run), ShortcutHint = Shortcuts.Keys("close") });
        return items;
    }

    private string RunLabel(BenchmarkRun run)
    {
        string role = _runs.Count < 2 ? ""
            : ReferenceEquals(run, _base) ? ", base"
            : ReferenceEquals(run, _current) ? ", current" : "";
        return $"{run.Title}, {Format.When(run.Time)}, {Format.Count(run.Benchmarks.Count, "benchmark", "benchmarks")}{role}";
    }

    /// <summary>Up and Down walk the runs, Home and End go to the ends, Delete closes one: the list
    /// takes the keyboard, and the app moves the pick.</summary>
    private void OnRunsKey(KeyDownEvent e)
    {
        if (e.Modifiers != KeyModifiers.None || _runs.Count == 0) return;
        int at = IndexOf(_view == View.Compare && _runs.Count >= 2 ? _current : _shown);
        int next = e.Key switch
        {
            KeyCode.Up => Math.Max(0, at - 1),
            KeyCode.Down => Math.Min(_runs.Count - 1, at + 1),
            KeyCode.Home => 0,
            KeyCode.End => _runs.Count - 1,
            _ => -2,
        };
        if (e.Key == KeyCode.Delete && at >= 0)
        {
            Close(_runs[at]);
            e.Handled = true;
            return;
        }
        if (next == -2) return;
        e.Handled = true;
        if (next == at || next < 0) return;
        Pick(_runs[next]);
        _runsRef.Current?.ScrollIndexIntoView(next);
    }

    private Element ProblemList(Theme theme)
    {
        var section = Flex.Column(gap: 0).FlexShrink(0)
            .Border(new Thickness(1, 0, 0, 0), theme.Border)
            .AutomationId("tempo-problems");
        section.Box.MaxHeight = Dimension.Percent(40);

        var head = Flex.Row(gap: 6).AlignItems(AlignItems.Center).Padding(new Thickness(0, 6, 0, 0));
        head.AddChild(Heading(_problems.Count == 1 ? "Not read (1)" : $"Not read ({_problems.Count})", theme).FlexGrow(1));
        var clear = Button.New(ButtonVariant.Ghost).OnClick(_ => CloseProblems()).AutomationId("tempo-clear-problems");
        clear.AddChild(Text.New("Clear").FontSize(11.5f));
        clear.AccessibleName = "Clear the files not read";
        head.AddChild(clear);
        section.AddChild(head);

        var scroll = ScrollView.Vertical().FlexShrink(1).MinHeight(0);
        var items = Flex.Column(gap: 8).Padding(new Thickness(2, 12, 10, 12));
        foreach (var problem in _problems)
        {
            var row = Flex.Row(gap: 6).AlignItems(AlignItems.FlexStart);
            row.AddChild(Phosphor.Draw("warning", 14f, theme.Danger));
            var text = Flex.Column(gap: 2).FlexGrow(1).MinWidth(0);
            text.AddChild(Text.New(Path.GetFileName(problem.Path.TrimEnd('/', '\\')))
                .FontWeight(FontWeight.SemiBold).MaxLines(1).TextOverflow(TextOverflow.Ellipsis));
            text.AddChild(Text.New(problem.Message).FontSize(11.5f).TextColor(theme.Secondary));
            row.AddChild(text);
            row.Tooltip(problem.Path);
            items.AddChild(row);
        }
        scroll.AddChild(items);
        section.AddChild(scroll);
        return section;
    }
}
