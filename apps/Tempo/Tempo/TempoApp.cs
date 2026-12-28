using HultUI;
using HultUI.Core.Builders;
using HultUI.Core.Components;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Platform;
using HultUI.Core.Primitives;
using HultUI.Core.Reactivity;
using HultUI.Core.Styling;
using HultUI.Icons;
using Tempo.Core;
using Tempo.Core.Comparing;
using Tempo.Core.Profiles;
using Tempo.Core.Reading;
using Tempo.NetTrace;
using Text = HultUI.Core.Builders.Text;

namespace Tempo;

/// <summary>
/// Tempo's window (plan 23 §1.2): what is open down the side (runs, profiles, frame-times files),
/// and four views: an overview of a run, one bar per benchmark; a comparison of two runs; the hot
/// paths of a profile; and a frame-times file's frames over time. The files are read by
/// <see cref="RunReader"/> off the UI thread, traces through Tempo.NetTrace; everything here is
/// the window around the model in Tempo.Core.
/// </summary>
public sealed partial class TempoApp : Component
{
    internal const float SidebarMin = 200, SidebarMax = 520;
    internal const float DetailsMin = 240, DetailsMax = 640;

    // FileDialogFilter takes bare extensions, separated by semicolons.
    private static readonly FileDialogFilter[] Filters =
    [
        new("Results, profiles and frame times", "json;nettrace;csv"),
        new("Benchmark results", "json"),
        new("Profiles and traces", "json;nettrace"),
        new("Frame times", "csv"),
        new("All files", "*"),
    ];

    /// <summary>How Tempo reads: traces go to TraceEvent, their etlx kept in the default cache.</summary>
    internal static readonly ReadOptions ReadOptions = new() { NetTrace = NetTraceReader.ReadFile };

    internal enum View { Overview, Compare, HotPaths, FrameTimes }

    internal enum GroupBy { Type, Parameters, Job, None }

    internal enum SortBy { FileOrder, Name, Slowest, Allocations }

    private readonly Application _app;
    private readonly Window _window;
    private readonly TempoSettings _settings;
    private readonly PaneSplitter _sidebarSplit;
    private readonly PaneSplitter _detailsSplit;
    private readonly Ref<VirtualListElement<BenchmarkRun>> _runsRef = new();
    private readonly Ref<TextInputElement> _filterRef = new();

    private readonly List<BenchmarkRun> _runs = [];
    private readonly List<Profile> _profiles = [];
    private readonly List<FrameTimeLog> _logs = [];
    private readonly List<ReadProblem> _problems = [];
    private BenchmarkRun? _shown;
    private BenchmarkRun? _base;
    private BenchmarkRun? _current;
    private View _view;
    private string _filter = "";
    private GroupBy _groupBy = GroupBy.Type;
    private SortBy _sortBy = SortBy.FileOrder;
    private bool _changesOnly;
    private bool? _logScale;   // null: by the spread of the times (LogScale)
    private string? _selectedKey;
    private int _reading;
    private bool _dialogOpen;
    private RunComparison? _comparison;
    private string? _title;

    public TempoApp(Application app, Window window, TempoSettings? settings = null)
    {
        _app = app;
        _window = window;
        _settings = settings ?? new TempoSettings();
        _sidebarSplit = new PaneSplitter(MarkDirty, Persist, SidebarMin, SidebarMax, _settings.Data.SidebarWidth);
        _detailsSplit = new PaneSplitter(MarkDirty, Persist, DetailsMin, DetailsMax, _settings.Data.DetailsWidth,
            trailing: true);

        // Passive: the handler marks what it changes, so a key that does nothing here (most keys,
        // which go to the focused control) draws no frame of its own.
        Mount().OnPassive<KeyDownEvent>(OnKey);
    }

    // ── What is open ─────────────────────────────────────────────────────

    /// <summary>The runs open, oldest first.</summary>
    internal IReadOnlyList<BenchmarkRun> Runs => _runs;

    /// <summary>The profiles open (Speedscope files and traces), in the order they were read.</summary>
    internal IReadOnlyList<Profile> Profiles => _profiles;

    /// <summary>The frame-times files open, in the order they were read.</summary>
    internal IReadOnlyList<FrameTimeLog> FrameLogs => _logs;

    /// <summary>Files that were given but could not be read, with why.</summary>
    internal IReadOnlyList<ReadProblem> Problems => _problems;

    /// <summary>The run the overview shows.</summary>
    internal BenchmarkRun? Shown => _shown;

    internal BenchmarkRun? Base => _base;

    internal BenchmarkRun? Current => _current;

    internal View CurrentView => _view;

    internal string? SelectedKey => _selectedKey;

    /// <summary>The last read handed to the thread pool, for tests to wait on; the runs it read are
    /// added by a post to the UI thread after it ends.</summary>
    internal Task LastRead { get; private set; } = Task.CompletedTask;

    internal bool IsReading => _reading > 0;

    // ── Opening ──────────────────────────────────────────────────────────

    /// <summary>Reads files and folders off the UI thread and adds what they hold. A file that is
    /// already open is read again and replaces the run it was.</summary>
    public void Open(IEnumerable<string> paths)
    {
        var list = new List<string>();
        foreach (var path in paths)
        {
            if (string.IsNullOrWhiteSpace(path)) continue;
            try { list.Add(Path.GetFullPath(path)); }
            catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
            {
                _problems.Add(new ReadProblem(path, $"{path} is not a path Tempo can open: {e.Message}"));
            }
        }
        if (list.Count == 0) { MarkDirty(); return; }

        RememberFolder(list[0]);
        _reading++;
        MarkDirty();
        LastRead = Task.Run(() => RunReader.Read(list, ReadOptions)).ContinueWith(task =>
        {
            var result = task.IsCompletedSuccessfully
                ? task.Result
                : new ReadResult([], [.. list.Select(p => new ReadProblem(p,
                    $"{Path.GetFileName(p)} could not be read: {task.Exception?.GetBaseException().Message}"))]);
            _app.Post(() =>
            {
                _reading--;
                Add(result);
            });
        }, TaskScheduler.Default);
    }

    public void Open(string path) => Open([path]);

    public void OpenFilesDialog()
    {
        if (_dialogOpen || !_window.FileDialogs.IsAvailable) return;
        _ = OpenFilesDialogAsync();
    }

    public void OpenFolderDialog()
    {
        if (_dialogOpen || !_window.FileDialogs.IsAvailable) return;
        _ = OpenFolderDialogAsync();
    }

    private async Task OpenFilesDialogAsync()
    {
        _dialogOpen = true;
        try
        {
            var picked = await _window.FileDialogs.OpenFilesAsync(_settings.Data.LastFolder, Filters)
                .ConfigureAwait(false);
            if (picked.Count > 0) _app.Post(() => Open(picked));
        }
        finally { _dialogOpen = false; }
    }

    private async Task OpenFolderDialogAsync()
    {
        _dialogOpen = true;
        try
        {
            var picked = await _window.FileDialogs.OpenFolderAsync(_settings.Data.LastFolder).ConfigureAwait(false);
            if (picked is not null) _app.Post(() => Open(picked));
        }
        finally { _dialogOpen = false; }
    }

    private void RememberFolder(string path)
    {
        string? folder = Directory.Exists(path) ? Path.GetDirectoryName(path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))
            : Path.GetDirectoryName(path);
        if (string.IsNullOrEmpty(folder) || folder == _settings.Data.LastFolder) return;
        _settings.Data.LastFolder = folder;
        _settings.Save();
    }

    /// <summary>Adds what one read found: the runs in time order, the profiles and frame-times
    /// files in the order read, the problems after the ones already listed. The newest run read is
    /// shown; with two or more runs open, the compare view pairs the newest run read with the one
    /// before it. A read with no runs in it shows its last profile, or else its last frame-times
    /// file, in its view.</summary>
    internal void Add(ReadResult result)
    {
        foreach (var run in result.Runs)
        {
            _problems.RemoveAll(p => SamePath(p.Path, run.Source));
            int existing = _runs.FindIndex(r => SamePath(r.Source, run.Source));
            if (existing < 0)
            {
                _runs.Add(run);
                continue;
            }
            var old = _runs[existing];
            _runs[existing] = run;
            if (ReferenceEquals(_shown, old)) _shown = run;
            if (ReferenceEquals(_base, old)) _base = run;
            if (ReferenceEquals(_current, old)) _current = run;
        }
        foreach (var problem in result.Problems)
        {
            _problems.RemoveAll(p => SamePath(p.Path, problem.Path));
            _problems.Add(problem);
        }
        foreach (var profile in result.Profiles)
        {
            _problems.RemoveAll(p => SamePath(p.Path, profile.Source));
            int existing = _profiles.FindIndex(p => SamePath(p.Source, profile.Source));
            if (existing < 0) _profiles.Add(profile);
            else _profiles[existing] = profile;
            ShowProfile(profile, switchView: result.Runs.Count == 0);
        }
        foreach (var log in result.FrameTimes)
        {
            _problems.RemoveAll(p => SamePath(p.Path, log.Source));
            int existing = _logs.FindIndex(l => SamePath(l.Source, log.Source));
            if (existing < 0) _logs.Add(log);
            else _logs[existing] = log;
            ShowFrameTimes(log, switchView: result.Runs.Count == 0 && result.Profiles.Count == 0);
        }

        // Stable: runs with the same time (or none) keep the order they were opened in.
        var ordered = _runs.OrderBy(r => r.Time ?? DateTimeOffset.MinValue).ToList();
        _runs.Clear();
        _runs.AddRange(ordered);

        // The newest run read is the last of them in the list: among runs with the same time
        // (a fresh checkout gives every file one), the last opened.
        var newest = _runs.LastOrDefault(r => result.Runs.Any(read => SamePath(read.Source, r.Source)));
        if (newest is not null)
        {
            _shown = newest;
            PairForCompare(newest);
        }
        _comparison = null;
        MarkDirty();
    }

    /// <summary>The compare view's pair after <paramref name="run"/> arrives: it is the current
    /// run, and the base is the run before it in time (after it when it is the oldest).</summary>
    private void PairForCompare(BenchmarkRun run)
    {
        if (_runs.Count < 2) { _base = null; _current = _runs.Count == 1 ? _runs[0] : null; return; }
        int at = IndexOf(run);
        _current = run;
        _base = at > 0 ? _runs[at - 1] : _runs[1];
    }

    /// <summary>Closes a run; the shown run and the compare pair move to their neighbours.</summary>
    internal void Close(BenchmarkRun run)
    {
        int at = IndexOf(run);
        if (at < 0) return;
        _runs.RemoveAt(at);
        BenchmarkRun? neighbour = _runs.Count == 0 ? null : _runs[Math.Min(at, _runs.Count - 1)];
        if (ReferenceEquals(_shown, run)) _shown = neighbour;
        if (ReferenceEquals(_current, run) || ReferenceEquals(_base, run))
        {
            if (_runs.Count < 2) { _base = null; _current = _runs.Count == 1 ? _runs[0] : null; }
            else if (ReferenceEquals(_current, run)) _current = Other(_base!, neighbour!);
            else _base = Other(_current!, neighbour!);
        }
        _comparison = null;
        MarkDirty();

        // The neighbour, or the other run of the pair, when the closed one was the neighbour's twin.
        BenchmarkRun Other(BenchmarkRun keep, BenchmarkRun next) =>
            !ReferenceEquals(keep, next) ? next : _runs.First(r => !ReferenceEquals(r, keep));
    }

    internal void CloseProblems()
    {
        _problems.Clear();
        MarkDirty();
    }

    private int IndexOf(BenchmarkRun? run)
    {
        if (run is null) return -1;
        for (int i = 0; i < _runs.Count; i++)
            if (ReferenceEquals(_runs[i], run)) return i;
        return -1;
    }

    private static bool SamePath(string a, string b) =>
        string.Equals(a, b, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    // ── Choosing ─────────────────────────────────────────────────────────

    internal void Show(View view)
    {
        if (_view == view) return;
        _view = view;
        MarkDirty();
    }

    /// <summary>A run picked in the list: the overview's run, or in the compare view the current
    /// run (a pick of the base swaps the two, so the pair stays two runs).</summary>
    internal void Pick(BenchmarkRun run)
    {
        if (_view == View.Compare && _runs.Count >= 2)
        {
            if (ReferenceEquals(run, _current)) return;
            if (ReferenceEquals(run, _base)) _base = _current;
            _current = run;
            _comparison = null;
        }
        else
        {
            if (ReferenceEquals(run, _shown)) return;
            _shown = run;
        }
        MarkDirty();
    }

    internal void SetBase(BenchmarkRun run)
    {
        if (ReferenceEquals(run, _base)) return;
        if (ReferenceEquals(run, _current)) _current = _base;
        _base = run;
        _comparison = null;
        MarkDirty();
    }

    internal void SetCurrent(BenchmarkRun run)
    {
        if (ReferenceEquals(run, _current)) return;
        if (ReferenceEquals(run, _base)) _base = _current;
        _current = run;
        _comparison = null;
        MarkDirty();
    }

    internal void Swap()
    {
        if (_base is null || _current is null) return;
        (_base, _current) = (_current, _base);
        _comparison = null;
        MarkDirty();
    }

    internal void Select(string? key)
    {
        if (_selectedKey == key) return;
        _selectedKey = key;
        MarkDirty();
    }

    internal void SetFilter(string text)
    {
        if (_filter == text) return;
        _filter = text;
        MarkDirty();
    }

    internal double ThresholdPercent => _settings.Data.ThresholdPercent;

    internal void SetThreshold(double percent)
    {
        percent = Math.Clamp(Math.Round(percent, 1), 0, 100);
        if (percent == _settings.Data.ThresholdPercent) return;
        _settings.Data.ThresholdPercent = percent;
        _settings.Save();
        _comparison = null;
        MarkDirty();
    }

    /// <summary>The compare view's comparison, made again when its runs or threshold change.</summary>
    internal RunComparison? Comparison
    {
        get
        {
            if (_base is null || _current is null) return null;
            double threshold = _settings.Data.ThresholdPercent / 100;
            if (_comparison is { } c && ReferenceEquals(c.Base, _base) && ReferenceEquals(c.Current, _current)
                && c.Threshold == threshold)
                return c;
            return _comparison = RunComparer.Compare(_base, _current, threshold);
        }
    }

    internal void ToggleTheme()
    {
        _settings.Data.Light = !_settings.Data.Light;
        _settings.Save();
        _app.Theme = ThemeFor(_settings.Data);
        MarkDirty();
    }

    public static Theme ThemeFor(TempoSettingsData data) => data.Light ? Theme.Light : Theme.Dark;

    private void Persist()
    {
        _settings.Data.SidebarWidth = _sidebarSplit.Size;
        _settings.Data.DetailsWidth = _detailsSplit.Size;
        _settings.Save();
    }

    // ── Keys ─────────────────────────────────────────────────────────────

    private void OnKey(KeyDownEvent e)
    {
        switch (Shortcuts.Find(e)?.Id)
        {
            case "open":
                OpenFilesDialog();
                break;
            case "openFolder":
                OpenFolderDialog();
                break;
            case "overview":
                Show(View.Overview);
                break;
            case "compare":
                Show(View.Compare);
                break;
            case "hotPaths":
                Show(View.HotPaths);
                break;
            case "frameTimes":
                Show(View.FrameTimes);
                break;
            case "find":
                if (_filterRef.Current is not { IsHosted: true } filter) return;
                filter.Focus();
                break;
            case "close":
                if (_view == View.HotPaths)
                {
                    if (_profile is null) return;
                    Close(_profile);
                    break;
                }
                if (_view == View.FrameTimes)
                {
                    if (_log is null) return;
                    Close(_log);
                    break;
                }
                var run = _view == View.Compare ? _current : _shown;
                if (run is null) return;
                Close(run);
                break;
            default:
                return;
        }
        e.Handled = true;
    }

    // ── The window ───────────────────────────────────────────────────────

    public override Element Build()
    {
        var theme = _app.Theme;
        UpdateTitle();

        var root = Flex.Column(gap: 0).FlexGrow(1)
            .Background(theme.Background)
            .TextColor(theme.TextColor)
            .FontSize(13f)
            .AutomationId("tempo")
            .OnDragOver(e => e.Accepted = e.DragData.HasFiles)
            .OnDrop(e =>
            {
                if (e.DragData.HasFiles) Open(e.DragData.Files);
            });

        root.AddChild(Toolbar(theme));

        bool nothingOpen = _runs.Count == 0 && _profiles.Count == 0 && _logs.Count == 0;
        if (nothingOpen && _problems.Count == 0)
        {
            root.AddChild(EmptyState(theme));
            return root;
        }

        var body = Flex.Row(gap: 0).FlexGrow(1).AlignItems(AlignItems.Stretch).MinWidth(0).MinHeight(0);
        body.AddChild(Sidebar(theme).Width(_sidebarSplit.Size).FlexShrink(0));
        var handle = _sidebarSplit.Handle();
        handle.AccessibleName = "Resize the runs list";
        body.AddChild(handle);
        body.AddChild((nothingOpen ? EmptyState(theme) : Main(theme)).FlexGrow(1).MinWidth(0));
        root.AddChild(body);

        _sidebarSplit.AttachDrag(root);
        _detailsSplit.AttachDrag(root);
        return root;
    }

    private void UpdateTitle()
    {
        var run = _view == View.Compare && _base is not null && _current is not null ? null : _shown;
        string title = _view == View.HotPaths && _profile is not null ? $"{ProfileName(_profile)} — Tempo"
            : _view == View.FrameTimes && _log is not null ? $"{Path.GetFileName(_log.Source)} — Tempo"
            : run is not null ? $"{run.Title} — Tempo"
            : _view == View.Compare && _base is not null && _current is not null ? $"{_base.Title} vs {_current.Title} — Tempo"
            : "Tempo";
        if (title == _title) return;
        _title = title;
        _window.Title = title;
    }

    private Element Toolbar(Theme theme)
    {
        var bar = Flex.Row(gap: 6).AlignItems(AlignItems.Center)
            .Padding(new Thickness(6, 10))
            .Background(theme.Surface)
            .Border(new Thickness(0, 0, 1, 0), theme.Border)
            .FlexShrink(0)
            .AutomationId("tempo-toolbar");

        bar.AddChild(ToolButton("folder-open", "Open…", $"Open results files ({Shortcuts.Keys("open")})",
            OpenFilesDialog, "tempo-open", theme));
        bar.AddChild(ToolButton("folders", "Open folder…", $"Open a folder of results ({Shortcuts.Keys("openFolder")})",
            OpenFolderDialog, "tempo-open-folder", theme));

        if (_reading > 0)
            bar.AddChild(Text.New("Reading…").TextColor(theme.Secondary).AutomationId("tempo-reading"));

        bar.AddChild(Flex.Row().FlexGrow(1));
        var light = _settings.Data.Light;
        var themeButton = ToolButton(light ? "circle-half" : "sun-dim", null,
            light ? "Use the dark theme" : "Use the light theme", ToggleTheme, "tempo-theme", theme);
        bar.AddChild(themeButton);
        return bar;
    }

    private static ButtonElement ToolButton(string icon, string? label, string tooltip, Action onClick, string id, Theme theme)
    {
        var b = Button.New(ButtonVariant.Ghost).OnClick(_ => onClick()).AutomationId(id);
        var row = Flex.Row(gap: 6).AlignItems(AlignItems.Center);
        row.AddChild(Phosphor.Draw(icon, 16f, theme.TextColor));
        if (label is not null) row.AddChild(Text.New(label).MaxLines(1));
        b.AddChild(row);
        b.Tooltip(tooltip);
        // A tooltip is no name: the button is named by its label, or by the tooltip less its keys.
        b.AccessibleName = label?.TrimEnd('…') ?? StripKeys(tooltip);
        return b;
    }

    private static string StripKeys(string tooltip)
    {
        int at = tooltip.LastIndexOf(" (", StringComparison.Ordinal);
        return at > 0 && tooltip.EndsWith(')') ? tooltip[..at] : tooltip;
    }

    private Element EmptyState(Theme theme)
    {
        var column = Flex.Column(gap: 12).FlexGrow(1)
            .AlignItems(AlignItems.Center).JustifyContent(JustifyContent.Center)
            .Padding(24)
            .AutomationId("tempo-empty");
        column.AddChild(Phosphor.Draw("gauge", 40f, theme.Secondary));
        bool nothingOpen = _runs.Count == 0 && _profiles.Count == 0 && _logs.Count == 0;
        column.AddChild(Text.New(nothingOpen && _problems.Count > 0 ? "Nothing could be read" : "No results open")
            .FontSize(18f).FontWeight(FontWeight.SemiBold));
        column.AddChild(Text.New(
                "Tempo shows BenchmarkDotNet reports (*-report-full.json, or a BenchmarkDotNet.Artifacts folder), " +
                "HultUI perf-suite captures, profiles (Speedscope files and .nettrace traces) and HULTUI_FRAME_TIMES files.")
            .TextColor(theme.Secondary).MaxLines(4));
        column.AddChild(Text.New(
                $"Open files with {Shortcuts.Keys("open")}, a folder with {Shortcuts.Keys("openFolder")}, or drop them on the window.")
            .TextColor(theme.Secondary).MaxLines(3));

        if (_window.FileDialogs.IsAvailable)
        {
            var buttons = Flex.Row(gap: 8);
            var open = Button.New("Open files…").OnClick(_ => OpenFilesDialog()).AutomationId("tempo-empty-open");
            open.AccessibleName = "Open files";
            var folder = Button.New("Open folder…", ButtonVariant.Secondary).OnClick(_ => OpenFolderDialog())
                .AutomationId("tempo-empty-open-folder");
            folder.AccessibleName = "Open folder";
            buttons.AddChild(open);
            buttons.AddChild(folder);
            column.AddChild(buttons);
        }
        return column;
    }

    private Element Main(Theme theme)
    {
        int changes = 0;
        if (_runs.Count >= 2 && Comparison is { } comparison)
            changes = comparison.Count(Verdict.Slower) + comparison.Count(Verdict.Faster);

        return Tabs.New().Style(TabStyle.Underline)
            .Selected((int)_view)
            .OnTabChanged(i => Show((View)i))
            .Tab(new TabItem
            {
                Label = "Overview",
                Key = "overview",
                Content = () => Overview(_app.Theme),
            })
            .Tab(new TabItem
            {
                Label = "Compare",
                Key = "compare",
                Badge = changes > 0 ? changes.ToString(System.Globalization.CultureInfo.InvariantCulture) : null,
                Content = () => CompareView(_app.Theme),
            })
            .Tab(new TabItem
            {
                Label = "Hot paths",
                Key = "hot-paths",
                Content = () => HotPathsView(_app.Theme),
            })
            .Tab(new TabItem
            {
                Label = "Frame times",
                Key = "frame-times",
                Content = () => FrameTimesView(_app.Theme),
            })
            .AutomationId("tempo-views");
    }
}
