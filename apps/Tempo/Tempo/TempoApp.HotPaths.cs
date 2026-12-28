using System.Globalization;
using HultUI.Charts;
using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Reactivity;
using HultUI.Core.Styling;
using HultUI.Icons;
using Tempo.Core;
using Tempo.Core.Profiles;
using Tempo.Core.Reading;
using Text = HultUI.Core.Builders.Text;

namespace Tempo;

// Hot paths (plan 23 §1.2): a profile's flame graph, where a click zooms to a frame, and below it
// the top functions by self time and the call tree with its heaviest path open. One frame is
// selected across all three; the details pane says what it is and where its time went.
public sealed partial class TempoApp
{
    internal enum HotList { Functions, CallTree }

    private const float TreeRowHeight = 24f;

    private Profile? _profile;
    private int _threadIndex;          // into _profile.Threads; Threads.Count is "all threads"
    private bool _measuredOnly = true;
    private CallNode? _frame;
    private string _frameSearch = "";
    private HotList _hotList;
    private readonly HashSet<CallNode> _expanded = [];
    private bool _revealFrame;
    private readonly Ref<VirtualListElement<CallNode>> _treeRef = new();
    private readonly Ref<VirtualListElement<FunctionWeight>> _functionsRef = new();
    // Which benchmark a profile was opened for, by its path: the header says so.
    private readonly Dictionary<string, string> _profileFor = new(StringComparer.OrdinalIgnoreCase);

    // The tree the view shows, made again only when the profile, the thread or "measured only"
    // changes: a focus or a merge walks the whole tree.
    private CallNode? _hotRoot;
    private (Profile? Profile, int Thread, bool Measured) _hotRootFor;
    private IReadOnlyList<FunctionWeight>? _functions;
    private TableView<FunctionWeight>? _functionTable;

    internal Profile? ShownProfile => _profile;

    internal CallNode? SelectedFrame => _frame;

    internal HotList CurrentHotList => _hotList;

    internal bool MeasuredOnly => _measuredOnly;

    internal int ThreadIndex => _threadIndex;

    /// <summary>Shows <paramref name="profile"/> in the hot-paths view, zoomed out, on the thread
    /// with the workload (or the busiest), and only its measured part when it has one.</summary>
    internal void ShowProfile(Profile profile, bool switchView)
    {
        if (!ReferenceEquals(_profile, profile))
        {
            _profile = profile;
            _threadIndex = profile.Main is { } main ? IndexOfThread(profile, main) : 0;
            _measuredOnly = true;
            _frame = null;
            _expanded.Clear();
        }
        if (switchView) _view = View.HotPaths;
        MarkDirty();
    }

    private static int IndexOfThread(Profile profile, ProfileThread thread)
    {
        for (int i = 0; i < profile.Threads.Count; i++)
            if (ReferenceEquals(profile.Threads[i], thread)) return i;
        return 0;
    }

    internal void Close(Profile profile)
    {
        int at = _profiles.FindIndex(p => ReferenceEquals(p, profile));
        if (at < 0) return;
        _profiles.RemoveAt(at);
        if (ReferenceEquals(_profile, profile))
        {
            _profile = null;
            if (_profiles.Count > 0) ShowProfile(_profiles[Math.Min(at, _profiles.Count - 1)], switchView: false);
        }
        MarkDirty();
    }

    internal void SetThread(int index)
    {
        if (_profile is null || index == _threadIndex) return;
        _threadIndex = Math.Clamp(index, 0, _profile.Threads.Count);
        _frame = null;
        _expanded.Clear();
        MarkDirty();
    }

    internal void SetMeasuredOnly(bool on)
    {
        if (on == _measuredOnly) return;
        _measuredOnly = on;
        _frame = null;
        _expanded.Clear();
        MarkDirty();
    }

    internal void SetFrameSearch(string text)
    {
        if (text == _frameSearch) return;
        _frameSearch = text;
        MarkDirty();
    }

    internal void ShowHotList(HotList list)
    {
        if (list == _hotList) return;
        _hotList = list;
        _revealFrame = _frame is not null;
        MarkDirty();
    }

    /// <summary>Whether "measured only" applies: the profile has BenchmarkDotNet's stages.</summary>
    private bool Measuring => _measuredOnly && _profile is { HasWorkload: true };

    /// <summary>The root of what the view shows: the thread picked, or all of them merged, cut to
    /// BenchmarkDotNet's measured stage when there is one and "measured only" is on.</summary>
    internal CallNode? HotRoot
    {
        get
        {
            if (_profile is not { Threads.Count: > 0 } profile) return null;
            var key = (profile, _threadIndex, Measuring);
            if (_hotRoot is not null && ReferenceEquals(_hotRootFor.Profile, profile)
                && _hotRootFor.Thread == key.Item2 && _hotRootFor.Measured == key.Item3)
                return _hotRoot;

            CallNode root;
            if (_threadIndex >= profile.Threads.Count)
            {
                root = profile.AllThreads();
                if (Measuring) root = CallTree.Focus(root, IsWorkload, ProfileBuilder.WorkloadActivity);
            }
            else
            {
                var thread = profile.Threads[_threadIndex];
                root = Measuring && thread.HasWorkload
                    ? CallTree.Focus(thread.Root, IsWorkload, ProfileBuilder.WorkloadActivity)
                    : thread.Root;
            }
            _hotRoot = root;
            _hotRootFor = key;
            _functions = null;
            _expanded.Clear();
            foreach (var n in root.HeaviestPath()) _expanded.Add(n);
            return root;
        }
    }

    private static bool IsWorkload(CallNode n) => n.Kind == FrameKind.Activity && n.Name == ProfileBuilder.WorkloadActivity;

    internal IReadOnlyList<FunctionWeight> Functions => _functions ??= HotRoot is { } root ? CallTree.Functions(root) : [];

    /// <summary>A frame picked in any of the three: the flame graph zooms to it, the call tree
    /// opens its callers and shows it, and the functions table marks its function.</summary>
    internal void SelectFrame(CallNode? frame)
    {
        if (ReferenceEquals(frame, _frame)) return;
        _frame = frame;
        for (var p = frame?.Parent; p is not null; p = p.Parent) _expanded.Add(p);
        _revealFrame = frame is not null;
        MarkDirty();
    }

    /// <summary>A function picked in the table: its heaviest frame in the view.</summary>
    internal void SelectFunction(FunctionWeight function)
    {
        if (HotRoot is not { } root) return;
        CallNode? heaviest = null;
        foreach (var n in root.Descendants())
            if (n.Name == function.Name && n.Kind == function.Kind && (heaviest is null || n.Total > heaviest.Total))
                heaviest = n;
        SelectFrame(heaviest);
    }

    /// <summary>Opens the profile BenchmarkDotNet wrote for <paramref name="benchmark"/>, or shows
    /// it when it is open already.</summary>
    internal void OpenProfile(TraceFile trace, Benchmark benchmark)
    {
        _profileFor[trace.Path] = benchmark.Label;
        if (_profiles.Find(p => SamePath(p.Source, trace.Path)) is { } open)
        {
            ShowProfile(open, switchView: true);
            return;
        }
        Open([trace.Path]);
    }

    protected override void OnAfterBuild()
    {
        if (!_revealFrame) return;
        _revealFrame = false;
        if (_frame is null) return;
        if (_hotList == HotList.CallTree && _treeRef.Current is { } tree)
        {
            int at = IndexOfItem(tree.Items, _frame);
            if (at >= 0) tree.ScrollIndexIntoView(at);
        }
        else if (_hotList == HotList.Functions && _functionsRef.Current is { } table)
        {
            int at = -1;
            for (int i = 0; i < table.Items.Count; i++)
                if (table.Items[i].Name == _frame.Name) { at = i; break; }
            if (at >= 0) table.ScrollIndexIntoView(at);
        }
    }

    private static int IndexOfItem(IReadOnlyList<CallNode> items, CallNode node)
    {
        for (int i = 0; i < items.Count; i++)
            if (ReferenceEquals(items[i], node)) return i;
        return -1;
    }

    internal static string ProfileName(Profile profile) => Path.GetFileName(profile.Source);

    // ── Numbers ──────────────────────────────────────────────────────────

    /// <summary>A profile's weights as the axis the flame graph reads them with: times are in
    /// milliseconds in the profile and nanoseconds on Tempo's duration axis.</summary>
    private static (NumberAxis Axis, double Scale) Units(ProfileUnit unit) => unit switch
    {
        ProfileUnit.Milliseconds => (Format.DurationAxis(), 1e6),
        ProfileUnit.Bytes => (Format.BytesAxis(), 1),
        _ => (NumberAxis.Linear().Culture(Format.Culture), 1),
    };

    internal static string Weight(Profile profile, double value)
    {
        var (axis, scale) = Units(profile.Unit);
        return axis.FormatValue(value * scale);
    }

    private static string Share(double part, double whole) =>
        whole > 0 ? (part / whole * 100).ToString(part / whole >= 0.1 ? "0" : "0.0", CultureInfo.InvariantCulture) + " %" : Format.None;

    private static string FrameLabel(CallNode n) => n.Kind is FrameKind.Code ? n.Frame.ShortName : n.Name;

    // ── The view ─────────────────────────────────────────────────────────

    private Element HotPathsView(Theme theme)
    {
        var column = Flex.Column(gap: 0).FlexGrow(1).MinHeight(0).AutomationId("tempo-hot-paths");
        if (_profile is null || HotRoot is not { } root)
        {
            column.AddChild(Note(_profiles.Count == 0
                ? "Open a Speedscope profile or a trace (.nettrace), or pick a benchmark whose profile BenchmarkDotNet wrote: its details have a button for it."
                : "Pick a profile in the list.", theme));
            return column;
        }
        var profile = _profile;

        column.AddChild(ProfileHeader(profile, theme));
        column.AddChild(HotControls(profile, theme));

        var content = Flex.Column(gap: 0).FlexGrow(1).MinHeight(0).MinWidth(0);
        var flameScroll = ScrollView.Vertical().FlexGrow(1).MinHeight(80f).AutomationId("tempo-flame-scroll");
        flameScroll.FlexBasis(Dimension.Px(0));
        flameScroll.AddChild(Flame(profile, root).Margin(new Thickness(0, 16, 8, 16)));
        content.AddChild(flameScroll);

        var lists = Tabs.New().Style(TabStyle.Underline)
            .Selected((int)_hotList)
            .OnTabChanged(i => ShowHotList((HotList)i))
            .Tab(new TabItem { Label = "Functions", Key = "functions", Content = () => FunctionsTable(profile, root, _app.Theme) })
            .Tab(new TabItem { Label = "Call tree", Key = "call-tree", Content = () => CallTreeList(profile, root, _app.Theme) })
            .FlexGrow(1).MinHeight(120f)
            .AutomationId("tempo-hot-lists");
        lists.FlexBasis(Dimension.Px(0));
        content.AddChild(Box.New().Height(1f).FlexShrink(0).Background(theme.Border));
        content.AddChild(lists);

        column.AddChild(WithDetails(content, FrameDetails(profile, root, _frame, theme), theme, scroll: false));
        return column;
    }

    private Element ProfileHeader(Profile profile, Theme theme)
    {
        var header = Flex.Column(gap: 4).Padding(new Thickness(14, 16, 10, 16)).FlexShrink(0)
            .AutomationId("tempo-profile-header");
        header.AddChild(Text.New(ProfileName(profile)).FontSize(17f).FontWeight(FontWeight.SemiBold)
            .MaxLines(1).TextOverflow(TextOverflow.Ellipsis));
        var meta = new List<string>();
        if (_profileFor.TryGetValue(profile.Source, out var benchmark)) meta.Add("profile of " + benchmark);
        meta.Add(Format.When(profile.Time));
        meta.Add(profile.Format == ProfileFormat.NetTrace ? "trace" : "Speedscope");
        meta.Add(Format.Count(profile.Threads.Count, "thread", "threads"));
        if (!string.IsNullOrWhiteSpace(profile.Exporter)) meta.Add(profile.Exporter!);
        header.AddChild(Text.New(string.Join(" · ", meta)).TextColor(theme.Secondary).MaxLines(2)
            .AutomationId("tempo-profile-meta"));
        return header;
    }

    private Element HotControls(Profile profile, Theme theme)
    {
        var controls = Flex.Row(gap: 8).AlignItems(AlignItems.Center).FlexWrap(FlexWrap.Wrap)
            .Padding(new Thickness(0, 16, 8, 16)).FlexShrink(0);

        var threads = profile.Threads.Select(t => $"{t.Name} · {Weight(profile, t.Total)}").ToList();
        if (profile.Threads.Count > 1) threads.Add("All threads");
        controls.AddChild(Labelled("Thread", Dropdown.New(threads, Math.Min(_threadIndex, threads.Count - 1))
            .Changed(SetThread)
            .AccessibleName("Thread").AutomationId("tempo-thread").Width(240f), theme));

        if (profile.HasWorkload)
        {
            var measured = Checkbox.New(_measuredOnly, "Measured part only")
                .OnCheckedChanged(SetMeasuredOnly)
                .AutomationId("tempo-measured-only");
            measured.Tooltip("Only what ran in BenchmarkDotNet's measured stage (WorkloadActual), not the warm-up, pilot and jitting runs");
            controls.AddChild(measured);
        }

        var search = TextInput.New(_frameSearch).Width(200f)
            .PlaceholderText("Find frames")
            .OnTextChanged(SetFrameSearch)
            .AccessibleName("Find frames")
            .AutomationId("tempo-frame-search");
        search.Tooltip("Keeps the frames whose name has this in colour");
        controls.AddChild(search);
        return controls;
    }

    // The flame graph reads its tree again when a selector is another delegate, so these are the
    // same ones every build: a lambda that captured the unit's scale was new each time.
    private static readonly Func<CallNode, double> TotalNs = n => n.Total * 1e6, SelfNs = n => n.Self * 1e6;
    private static readonly Func<CallNode, double> TotalRaw = n => n.Total, SelfRaw = n => n.Self;

    private FlameGraphElement<CallNode> Flame(Profile profile, CallNode root)
    {
        var (axis, scale) = Units(profile.Unit);
        var flame = Chart.Flame(root, n => n.Children)
            .Label(FrameLabel)
            .Weight(scale == 1 ? TotalRaw : TotalNs, scale == 1 ? SelfRaw : SelfNs)
            .Units(axis)
            .ColorBy(n => n.Kind switch
            {
                FrameKind.Native => "native code",
                FrameKind.Activity => "stage",
                FrameKind.Thread => null,
                _ => n.Frame.Module ?? n.Name,
            })
            .Highlight(_frameSearch)
            .Selected(_frame)
            .OnSelect(SelectFrame);
        flame.AccessibleName = $"Flame graph of {FrameLabel(root)}";
        flame.AutomationId = "tempo-flame";
        return flame;
    }

    private Element FunctionsTable(Profile profile, CallNode root, Theme theme)
    {
        var table = _functionTable ??= MakeFunctionTable();
        var functions = Functions;
        var sorted = table.Sort(functions);
        int selected = -1;
        if (_frame is not null)
            for (int i = 0; i < sorted.Count; i++)
                if (sorted[i].Name == _frame.Name && sorted[i].Kind == _frame.Kind) { selected = i; break; }

        var list = table.List(functions)
            .SelectedIndex(selected)
            .SelectionHighlight(theme.Primary with { A = 48 }, 0f)
            .HoverHighlight(theme.TextColor with { A = 14 }, 0f)
            .OnActivateItem(SelectFunction)
            .OnKeyDown(e => OnFunctionsKey(e, sorted, selected))
            .AccessibleItemLabel(f => $"{FunctionLabel(f)}, {Weight(profile, f.Self)} self ({Share(f.Self, root.Total)}), {Weight(profile, f.Total)} total ({Share(f.Total, root.Total)})")
            .FlexGrow(1).MinHeight(0)
            .AccessibleName("Functions by self time")
            .AutomationId("tempo-functions");
        list.IsFocusable = true;
        list.WithRef(_functionsRef);
        return list;

        TableView<FunctionWeight> MakeFunctionTable()
        {
            var t = new TableView<FunctionWeight>(
            [
                new() { Id = "function", Header = "Function", Text = FunctionLabel, Fill = 1, MinWidth = 160, CanHide = false,
                    Compare = (a, b) => string.Compare(FunctionLabel(a), FunctionLabel(b), StringComparison.OrdinalIgnoreCase) },
                new() { Id = "module", Header = "Module", Text = f => f.Frame.Module ?? "", Width = 150,
                    Compare = (a, b) => string.Compare(a.Frame.Module, b.Frame.Module, StringComparison.OrdinalIgnoreCase) },
                new() { Id = "self", Header = "Self", Text = f => Weight(_profile!, f.Self), Width = 90, Align = ColumnAlign.End,
                    Compare = (a, b) => a.Self.CompareTo(b.Self), FirstSort = SortDirection.Descending },
                new() { Id = "self-share", Header = "Self %", Text = f => Share(f.Self, HotRoot?.Total ?? 0), Width = 70, Align = ColumnAlign.End,
                    Compare = (a, b) => a.Self.CompareTo(b.Self), FirstSort = SortDirection.Descending },
                new() { Id = "total", Header = "Total", Text = f => Weight(_profile!, f.Total), Width = 90, Align = ColumnAlign.End,
                    Compare = (a, b) => a.Total.CompareTo(b.Total), FirstSort = SortDirection.Descending },
                new() { Id = "total-share", Header = "Total %", Text = f => Share(f.Total, HotRoot?.Total ?? 0), Width = 70, Align = ColumnAlign.End,
                    Compare = (a, b) => a.Total.CompareTo(b.Total), FirstSort = SortDirection.Descending },
                new() { Id = "calls", Header = "Places", Text = f => f.Calls.ToString("N0", CultureInfo.InvariantCulture), Width = 64,
                    Align = ColumnAlign.End, HiddenByDefault = true,
                    Compare = (a, b) => a.Calls.CompareTo(b.Calls), FirstSort = SortDirection.Descending },
            ], MarkDirty);
            return t;
        }
    }

    private static string FunctionLabel(FunctionWeight f) => f.Kind is FrameKind.Code ? f.Frame.ShortName : f.Name;

    private void OnFunctionsKey(KeyDownEvent e, IReadOnlyList<FunctionWeight> sorted, int at)
    {
        if (e.Modifiers != KeyModifiers.None || sorted.Count == 0) return;
        int next = e.Key switch
        {
            KeyCode.Up => Math.Max(0, at - 1),
            KeyCode.Down => Math.Min(sorted.Count - 1, at + 1),
            KeyCode.Home => 0,
            KeyCode.End => sorted.Count - 1,
            KeyCode.PageUp => Math.Max(0, at - 10),
            KeyCode.PageDown => Math.Min(sorted.Count - 1, at + 10),
            _ => -2,
        };
        if (next == -2) return;
        e.Handled = true;
        if (next == at || next < 0) return;
        SelectFunction(sorted[next]);
    }

    // ── The call tree ────────────────────────────────────────────────────

    /// <summary>The call tree's rows: the root, then each open frame's callees, heaviest first.</summary>
    internal List<CallNode> TreeRows(CallNode root)
    {
        var rows = new List<CallNode>();
        var work = new Stack<CallNode>();
        work.Push(root);
        while (work.Count > 0)
        {
            var n = work.Pop();
            rows.Add(n);
            if (!_expanded.Contains(n)) continue;
            for (int i = n.Children.Count - 1; i >= 0; i--) work.Push(n.Children[i]);
        }
        return rows;
    }

    private Element CallTreeList(Profile profile, CallNode root, Theme theme)
    {
        var rows = TreeRows(root);
        int selected = _frame is null ? -1 : IndexOfItem(rows, _frame);
        var list = VirtualListElement<CallNode>.New()
            .Items(rows)
            .ItemHeight(TreeRowHeight)
            .RenderWith(n => TreeRow(profile, root, n))
            .AccessibleItemLabel(n => $"{FrameLabel(n)}, level {n.Depth - root.Depth}, {Weight(profile, n.Total)} total ({Share(n.Total, root.Total)}), " +
                $"{Weight(profile, n.Self)} self{(n.Children.Count == 0 ? "" : _expanded.Contains(n) ? ", open" : ", closed")}")
            .SelectedIndex(selected)
            .SelectionHighlight(theme.Primary with { A = 48 }, 0f)
            .HoverHighlight(theme.TextColor with { A = 14 }, 0f)
            .OnActivateItem(SelectFrame)
            .OnKeyDown(e => OnTreeKey(e, rows, selected))
            .FlexGrow(1).MinHeight(0)
            .AccessibleName("Call tree")
            .AutomationId("tempo-call-tree");
        list.IsFocusable = true;
        list.WithRef(_treeRef);
        return list;
    }

    private Element TreeRow(Profile profile, CallNode root, CallNode n)
    {
        var theme = _app.Theme;
        var row = Flex.Row(gap: 6).AlignItems(AlignItems.Center).Padding(new Thickness(0, 10, 0, 8 + (n.Depth - root.Depth) * 14))
            .OnClick(_ => SelectFrame(n));
        if (n.Children.Count > 0)
        {
            var toggle = Box.New().Width(16f).Height(16f).FlexShrink(0).AlignItems(AlignItems.Center).JustifyContent(JustifyContent.Center)
                .OnClick(e => { Toggle(n); e.Handled = true; })
                .Children(Phosphor.Draw(_expanded.Contains(n) ? "caret-down" : "caret-right", 12f, theme.Secondary));
            row.AddChild(toggle);
        }
        else
        {
            row.AddChild(Box.New().Width(16f).FlexShrink(0));
        }
        var name = Text.New(FrameLabel(n)).MaxLines(1).TextOverflow(TextOverflow.Ellipsis).FlexGrow(1).FlexShrink(1).MinWidth(0);
        if (n.Kind is FrameKind.Native or FrameKind.Activity or FrameKind.Thread) name.TextColor(theme.Secondary);
        row.AddChild(name);
        row.AddChild(Text.New(Weight(profile, n.Total)).Width(80f).FlexShrink(0).TextAlign(TextAlign.End).MaxLines(1));
        row.AddChild(Text.New(Share(n.Total, root.Total)).Width(56f).FlexShrink(0).TextAlign(TextAlign.End).MaxLines(1)
            .TextColor(theme.Secondary));
        row.AddChild(Text.New(n.Self > 0 ? Weight(profile, n.Self) : "").Width(80f).FlexShrink(0).TextAlign(TextAlign.End).MaxLines(1)
            .TextColor(theme.Secondary));
        row.Tooltip(n.Name);
        return row;
    }

    internal void Toggle(CallNode n)
    {
        if (!_expanded.Remove(n)) _expanded.Add(n);
        MarkDirty();
    }

    /// <summary>Up and Down walk the rows; Right opens a frame or goes to its heaviest callee,
    /// Left closes it or goes to its caller; Home and End go to the ends.</summary>
    private void OnTreeKey(KeyDownEvent e, IReadOnlyList<CallNode> rows, int at)
    {
        if (e.Modifiers != KeyModifiers.None || rows.Count == 0) return;
        var current = at >= 0 ? rows[at] : null;
        switch (e.Key)
        {
            case KeyCode.Up: Go(Math.Max(0, at - 1)); break;
            case KeyCode.Down: Go(Math.Min(rows.Count - 1, at + 1)); break;
            case KeyCode.Home: Go(0); break;
            case KeyCode.End: Go(rows.Count - 1); break;
            case KeyCode.Right when current is { Children.Count: > 0 }:
                if (_expanded.Add(current)) MarkDirty();
                else SelectFrame(current.Children[0]);
                break;
            case KeyCode.Left when current is not null:
                if (current.Children.Count > 0 && _expanded.Remove(current)) MarkDirty();
                else if (current.Parent is { } parent && at > 0) SelectFrame(parent);
                break;
            default:
                return;
        }
        e.Handled = true;

        void Go(int next)
        {
            if (next != at && next >= 0) SelectFrame(rows[next]);
        }
    }

    // ── Details ──────────────────────────────────────────────────────────

    private Element FrameDetails(Profile profile, CallNode root, CallNode? frame, Theme theme)
    {
        var scroll = ScrollView.Vertical().FlexGrow(1).MinHeight(0).AutomationId("tempo-details");
        var column = Flex.Column(gap: 10).Padding(new Thickness(14, 14, 16, 14));
        scroll.AddChild(column);

        if (frame is null)
        {
            column.AddChild(Text.New(FrameLabel(root)).FontSize(15f).FontWeight(FontWeight.SemiBold)
                .AutomationId("tempo-details-title"));
            var rows = new List<(string, string)> { ("Total", Weight(profile, root.Total)) };
            if (_threadIndex < profile.Threads.Count && !Measuring)
            {
                var thread = profile.Threads[_threadIndex];
                rows.Add(("Managed code", $"{Weight(profile, thread.Managed)} ({Share(thread.Managed, thread.Total)})"));
                rows.Add(("Native code", $"{Weight(profile, thread.Native)} ({Share(thread.Native, thread.Total)})"));
            }
            column.AddChild(Pairs(rows, theme));
            column.AddChild(Section("Most self time", theme));
            column.AddChild(ShareBars(Functions.Take(8).Select(f => (FunctionLabel(f), f.Self, (Action)(() => SelectFunction(f)))).ToList(),
                root.Total, profile, theme));
            column.AddChild(Text.New("Select a frame in the flame graph, the functions or the call tree to see where its time went.")
                .TextColor(theme.Secondary).FontSize(12f));
            return scroll;
        }

        var name = frame.Frame;
        column.AddChild(Text.New(FrameLabel(frame)).FontSize(15f).FontWeight(FontWeight.SemiBold)
            .AutomationId("tempo-details-title"));
        var parts = new List<(string, string)>();
        if (name.Type is not null) parts.Add(("Type", name.Namespace is { Length: > 0 } ns ? $"{ns}.{name.Type}" : name.Type));
        if (name.Module is not null) parts.Add(("Module", name.Module));
        if (name.Signature is not null) parts.Add(("Arguments", name.Signature.Length == 0 ? "none" : name.Signature));
        if (frame.Kind == FrameKind.Native) parts.Add(("Kind", "time outside managed code: the runtime, the allocator, the OS"));
        if (frame.Kind == FrameKind.Activity) parts.Add(("Kind", "a BenchmarkDotNet stage"));
        if (parts.Count > 0) column.AddChild(Pairs(parts, theme));

        column.AddChild(Section("Time", theme));
        var weights = new List<(string, string)>
        {
            ("Total", $"{Weight(profile, frame.Total)} ({Share(frame.Total, root.Total)})"),
            ("Self", $"{Weight(profile, frame.Self)} ({Share(frame.Self, root.Total)})"),
        };
        if (frame.Kind is FrameKind.Code or FrameKind.Native && Functions.FirstOrDefault(f => f.Name == frame.Name && f.Kind == frame.Kind) is { } all
            && all.Calls > 1)
            weights.Add(("In all", $"{Format.Count(all.Calls, "place", "places")}: {Weight(profile, all.Self)} self, {Weight(profile, all.Total)} total"));
        column.AddChild(Pairs(weights, theme));

        var callers = new List<CallNode>();
        for (var p = frame.Parent; p is not null && !ReferenceEquals(p, root.Parent); p = p.Parent)
        {
            callers.Add(p);
            if (ReferenceEquals(p, root)) break;
        }
        if (callers.Count > 0)
        {
            callers.Reverse();
            column.AddChild(Section("Called from", theme));
            var path = Flex.Column(gap: 1).AutomationId("tempo-callers");
            foreach (var caller in callers)
                path.AddChild(LinkRow(FrameLabel(caller), Weight(profile, caller.Total), () => SelectFrame(caller), theme));
            column.AddChild(path);
        }

        if (frame.Children.Count > 0)
        {
            column.AddChild(Section("Calls", theme));
            var callees = frame.Children.Take(10).Select(c => (FrameLabel(c), c.Total, (Action)(() => SelectFrame(c)))).ToList();
            if (frame.Self > 0) callees.Add(("(self)", frame.Self, (Action)(() => { })));
            column.AddChild(ShareBars(callees, frame.Total, profile, theme));
            if (frame.Children.Count > 10)
                column.AddChild(Text.New($"and {Format.Number(frame.Children.Count - 10)} more").FontSize(11.5f).TextColor(theme.Secondary));
        }
        return scroll;
    }

    private static Element LinkRow(string text, string value, Action onClick, Theme theme)
    {
        var b = Button.New(ButtonVariant.Ghost).OnClick(_ => onClick());
        var row = Flex.Row(gap: 8).AlignItems(AlignItems.Center).FlexGrow(1);
        row.AddChild(Text.New(text).MaxLines(1).TextOverflow(TextOverflow.Ellipsis).FlexGrow(1).FlexShrink(1).MinWidth(0));
        row.AddChild(Text.New(value).TextColor(theme.Secondary).MaxLines(1).FlexShrink(0));
        b.AddChild(row);
        b.Box.Padding = new Thickness(2, 4);
        b.AccessibleName = $"{text}, {value}";
        return b;
    }

    /// <summary>Parts of a whole as bars on one scale, each a button that selects it.</summary>
    private static Element ShareBars(IReadOnlyList<(string Name, double Value, Action OnClick)> parts, double whole, Profile profile, Theme theme)
    {
        var charts = theme.Get<ChartTheme>();
        var column = Flex.Column(gap: 2);
        for (int i = 0; i < parts.Count; i++)
        {
            var (name, value, onClick) = parts[i];
            float share = whole > 0 ? (float)Math.Clamp(value / whole, 0, 1) : 0;
            var b = Button.New(ButtonVariant.Ghost).OnClick(_ => onClick());
            b.Box.Padding = new Thickness(2, 4);
            var inner = Flex.Column(gap: 2).FlexGrow(1);
            var line = Flex.Row(gap: 8).AlignItems(AlignItems.Center);
            line.AddChild(Text.New(name).MaxLines(1).TextOverflow(TextOverflow.Ellipsis).FlexGrow(1).FlexShrink(1).MinWidth(0));
            line.AddChild(Text.New($"{Weight(profile, value)} · {Share(value, whole)}").TextColor(theme.Secondary).MaxLines(1).FlexShrink(0));
            inner.AddChild(line);
            var track = Box.New().Height(4f).CornerRadius(2f).Background(theme.TextColor with { A = 18 });
            track.AddChild(Box.New().Width(Dimension.Percent(share * 100)).Height(4f).CornerRadius(2f).Background(charts.SeriesColor(0)));
            inner.AddChild(track);
            b.AddChild(inner);
            b.AccessibleName = $"{name}: {Weight(profile, value)}, {Share(value, whole)}";
            column.AddChild(b);
        }
        return column;
    }
}
