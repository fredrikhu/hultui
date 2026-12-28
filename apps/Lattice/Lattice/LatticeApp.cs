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
using HultUI.Diagrams;
using HultUI.Icons;
using Lattice.Core;
using Lattice.Core.Reading;
using Lattice.Core.Views;
using Text = HultUI.Core.Builders.Text;

namespace Lattice;

/// <summary>
/// Lattice's window (plan 23 §1.1): a solution's types and the references between them, drawn
/// from its built assemblies. The selection tree down the side says what is included and which
/// namespaces are containers; the diagram draws the view that makes; the details pane shows the
/// selected node's references. Reading is <see cref="Loader"/>'s, off the UI thread; the views are
/// <see cref="LatticeView"/>'s; this is the window around them.
/// </summary>
public sealed partial class LatticeApp : Component
{
    internal const float SidebarMin = 220, SidebarMax = 560;
    internal const float DetailsMin = 220, DetailsMax = 520;

    /// <summary>A first view with more nodes than this starts with every assembly collapsed: a
    /// whole solution's namespaces are too many to read (plan 23 §4.7).</summary>
    internal const int FirstViewMaxNodes = 60;

    // FileDialogFilter takes bare extensions, separated by semicolons.
    private static readonly FileDialogFilter[] Filters =
    [
        new("Solutions, projects and assemblies", "slnx;sln;csproj;fsproj;vbproj;dll;exe"),
        new("Solutions", "slnx;sln"),
        new("Projects", "csproj;fsproj;vbproj"),
        new("Assemblies", "dll;exe"),
        new("All files", "*"),
    ];

    private readonly Application _app;
    private readonly Window _window;
    private readonly LatticeSettings _settings;
    private readonly PaneSplitter _sidebarSplit;
    private readonly PaneSplitter _detailsSplit;
    private readonly Loader _loader = new();
    private readonly Ref<DiagramSurfaceElement> _surfaceRef = new();

    private LoadResult? _loaded;
    private string? _opening;
    private readonly List<Problem> _problems = [];
    private bool _problemsOpen;
    private ViewSettings _view = new();
    private ViewSettings _firstView = new();
    private string? _root;
    private LatticeView? _lattice;
    private DiagramView _diagram = DiagramView.Empty;
    private string? _selected;
    private CancellationTokenSource? _cancel;
    private int _reading;
    private bool _askingMsBuild;
    private bool _askedMsBuild;
    private bool _dialogOpen;
    private string? _title;

    public LatticeApp(Application app, Window window, LatticeSettings? settings = null)
    {
        _app = app;
        _window = window;
        _settings = settings ?? new LatticeSettings();
        _store = new ViewStore(_settings.ViewsFolder);
        _sidebarSplit = new PaneSplitter(MarkDirty, Persist, SidebarMin, SidebarMax, _settings.Data.SidebarWidth);
        _detailsSplit = new PaneSplitter(MarkDirty, Persist, DetailsMin, DetailsMax, _settings.Data.DetailsWidth,
            trailing: true);

        // Passive: the handler marks what it changes, so a key that does nothing here (most keys,
        // which go to the focused control) draws no frame of its own.
        Mount().OnPassive<KeyDownEvent>(OnKey);
    }

    // ── What is open ─────────────────────────────────────────────────────

    /// <summary>What the last load found, or null before one has finished.</summary>
    internal LoadResult? Loaded => _loaded;

    internal TypeGraph Graph => _loaded?.Graph ?? TypeGraph.Empty;

    /// <summary>The problems of the last load, or why it could not be done.</summary>
    internal IReadOnlyList<Problem> Problems => _problems;

    internal ViewSettings View => _view;

    /// <summary>What the diagram shows: the view of the graph under <see cref="View"/>, drilled
    /// along <see cref="DrillPath"/>.</summary>
    internal LatticeView Lattice => _lattice ??= BuildLattice();

    internal DiagramView Diagram => _diagram;

    internal string? SelectedNode => _selected;

    /// <summary>The last load handed to the thread pool, for tests to wait on; what it found is
    /// taken in by a post to the UI thread after it ends.</summary>
    internal Task LastLoad { get; private set; } = Task.CompletedTask;

    internal bool IsReading => _reading > 0;

    internal bool IsAskingMsBuild => _askingMsBuild;

    /// <summary>The projects of a solution that no assembly was found for.</summary>
    internal IReadOnlyList<ProjectEntry> Unbuilt =>
        _loaded is null ? [] : [.. _loaded.Projects.Where(p => !_loaded.Assemblies.ContainsKey(p.Path))];

    // ── Opening ──────────────────────────────────────────────────────────

    /// <summary>Opens a solution, project, folder of assemblies or one assembly in place of what
    /// is open, reading it off the UI thread. When none of a solution's projects has an assembly
    /// under its <c>bin</c> folder, MSBuild is asked where they build.</summary>
    public void Open(string path)
    {
        string full;
        try { full = Path.GetFullPath(path); }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
        {
            Fail(path, $"not a path Lattice can open: {e.Message}");
            return;
        }
        if (!Loader.CanOpen(full))
        {
            Fail(full, File.Exists(full) || Directory.Exists(full)
                ? "Lattice opens .slnx, .sln and project files, folders of assemblies, and .dll or .exe files"
                : "there is no such file or folder");
            return;
        }
        RememberFolder(full);
        _opening = full;
        _askedMsBuild = false;
        Load(full, askMsBuild: false, first: true);
    }

    /// <summary>Reads what is open again: the cache keeps the assemblies that did not change.</summary>
    internal void Reload()
    {
        if (_loaded is null) return;
        Load(_loaded.Source, askMsBuild: false, first: false);
    }

    /// <summary>Asks MSBuild where the projects with no assembly under their <c>bin</c> folder build
    /// to, and reads what it names.</summary>
    internal void AskMsBuild()
    {
        if (_loaded is null || Unbuilt.Count == 0 || _askingMsBuild) return;
        _askingMsBuild = true;
        Load(_loaded.Source, askMsBuild: true, first: false);
    }

    /// <summary>Stops a load that is running; what is open stays.</summary>
    public void Cancel()
    {
        _cancel?.Cancel();
        _cancel = null;
    }

    private void Load(string path, bool askMsBuild, bool first)
    {
        _cancel?.Cancel();
        var cancel = _cancel = new CancellationTokenSource();
        _reading++;
        MarkDirty();
        LastLoad = _loader.LoadAsync(path, cancel.Token, askMsBuild).ContinueWith(task => _app.Post(() =>
        {
            _reading--;
            if (askMsBuild) _askingMsBuild = false;
            if (task.IsCanceled || cancel.IsCancellationRequested)
            {
                MarkDirty();
                return;
            }
            if (task.IsCompletedSuccessfully)
            {
                if (askMsBuild) _askedMsBuild = true;
                Take(task.Result, first);
            }
            else Fail(path, task.Exception?.GetBaseException().Message ?? "it could not be read");
            if (first && task.IsCompletedSuccessfully && task.Result.Assemblies.Count == 0 && Unbuilt.Count > 0)
                AskMsBuild();
        }), TaskScheduler.Default);
    }

    private void Fail(string path, string message)
    {
        _problems.Clear();
        _problems.Add(new Problem(path, message));
        _problemsOpen = true;
        _opening = null;
        MarkDirty();
    }

    /// <summary>Takes in what a load found. A first load starts where the solution was left, or
    /// else from <see cref="FirstView"/>; a load again keeps the view. Either way, assemblies the
    /// view did not have before start as a first load would.</summary>
    internal void Take(LoadResult result, bool first)
    {
        var before = _loaded;
        _loaded = result;
        _opening = null;
        _problems.Clear();
        _problems.AddRange(result.Problems);
        _problemsOpen = false;

        _root = RootOf(result.Source);
        var fresh = FirstView(result.Graph, _root);
        if (first || before is null)
        {
            _saved = _store.Load(result.Source);
            _view = _saved.Last?.ToSettings(fresh) ?? fresh;
            _drill = _saved.Last is { } last ? [.. last.Drill] : [];
            _selected = null;
            ResetTree(result.Graph);
        }
        else if (_view == _firstView)
        {
            _view = fresh;
            _selected = null;
            ResetTree(result.Graph);
        }
        else
        {
            var known = before.Graph.Assemblies.Select(a => a.Name).ToHashSet(StringComparer.Ordinal);
            bool New(string id) => !known.Contains(AssemblyOf(id));
            _view = _view with
            {
                Excluded = Union(_view.Excluded, fresh.Excluded.Where(New)),
                Containers = Union(_view.Containers, fresh.Containers.Where(New)),
                Collapsed = Union(_view.Collapsed, fresh.Collapsed.Where(New)),
            };
            RebuildTree(result.Graph);
        }
        _firstView = fresh;
        Changed();
    }

    /// <summary>Where a graph's first view starts: <see cref="ViewSettings.Initial"/> without its
    /// tests, benchmarks and samples (<see cref="AssemblyRoles"/>) when it has anything else, and
    /// with every assembly collapsed when that shows more than <see cref="FirstViewMaxNodes"/>
    /// nodes.</summary>
    /// <param name="root">The folder <see cref="AssemblyRoles.Of"/> looks below.</param>
    internal static ViewSettings FirstView(TypeGraph graph, string? root = null)
    {
        var view = ViewSettings.Initial(graph);
        var aside = graph.Assemblies.Where(a => AssemblyRoles.Of(a, root) != AssemblyRole.Code).ToList();
        if (aside.Count < graph.Assemblies.Count)
            foreach (var a in aside) view = view.Exclude(ViewIds.Assembly(a.Name));
        if (LatticeView.Build(graph, view).Nodes.Count <= FirstViewMaxNodes) return view;
        foreach (var asm in graph.Assemblies) view = view.Collapse(ViewIds.Assembly(asm.Name));
        return view;
    }

    /// <summary>The folder a source's assemblies are looked at from: the folder itself, or the one
    /// the solution, project or DLL is in.</summary>
    internal static string RootOf(string source) =>
        Directory.Exists(source) ? source : Path.GetDirectoryName(source) ?? source;

    private static IReadOnlySet<string> Union(IReadOnlySet<string> set, IEnumerable<string> more)
    {
        var copy = new HashSet<string>(set, StringComparer.Ordinal);
        copy.UnionWith(more);
        return copy;
    }

    /// <summary>The assembly an id of <see cref="ViewIds"/> belongs to.</summary>
    internal static string AssemblyOf(string id) => ViewIds.AssemblyOf(id);

    public void OpenDialog()
    {
        if (_dialogOpen || !_window.FileDialogs.IsAvailable) return;
        _ = OpenDialogAsync(folder: false);
    }

    public void OpenFolderDialog()
    {
        if (_dialogOpen || !_window.FileDialogs.IsAvailable) return;
        _ = OpenDialogAsync(folder: true);
    }

    private async Task OpenDialogAsync(bool folder)
    {
        _dialogOpen = true;
        try
        {
            string? picked = folder
                ? await _window.FileDialogs.OpenFolderAsync(_settings.Data.LastFolder).ConfigureAwait(false)
                : (await _window.FileDialogs.OpenFilesAsync(_settings.Data.LastFolder, Filters).ConfigureAwait(false)).FirstOrDefault();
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

    // ── Changing the view ────────────────────────────────────────────────

    /// <summary>The view settings changed: the view and the diagram are made again. A diagram of
    /// the same shape keeps its places.</summary>
    private void Changed()
    {
        _lattice = BuildLattice();
        var lattice = _lattice;
        _diagram = new DiagramView(
            lattice.Nodes.Select(n => new DiagramNode(n.Id, n.Label, n.Container) { Data = n }),
            lattice.Containers.Select(c => new DiagramContainer(c.Id, c.Title, c.Parent) { Data = c }),
            lattice.Edges.Select(e => new DiagramEdge(e.From, e.To, e.Count) { Tag = e.Kinds }));
        if (_selected is not null && _diagram.Node(_selected) is null) _selected = null;
        RememberView();
        _kindsPopover?.Refresh();
        MarkDirty();
    }

    internal void SetView(ViewSettings view)
    {
        if (view == _view) return;
        _view = view;
        Changed();
    }

    /// <summary>Includes or leaves out an assembly, namespace or type. A namespace takes the
    /// namespaces below it in the tree with it, as its check box does.</summary>
    internal void SetIncluded(string id, bool included)
    {
        var view = _view.Exclude(id, !included);
        if (id.StartsWith("ns:", StringComparison.Ordinal) && _treeItems.TryGetValue(id, out var item))
            foreach (var below in item.Below())
                if (below.Kind == RowKind.Namespace) view = view.Exclude(below.Id, !included);
        SetView(view);
    }

    internal void SetContainer(string namespaceId, bool container) => SetView(_view.Container(namespaceId, container));

    internal void SetCollapsed(string containerId, bool collapsed)
    {
        var view = _view.Collapse(containerId, collapsed);
        // Expanding a namespace that is not a container makes it one: that is what there is to expand.
        if (!collapsed && containerId.StartsWith("ns:", StringComparison.Ordinal)) view = view.Container(containerId);
        SetView(view);
        if (collapsed && Lattice.Nodes.Any(n => n.Id == containerId)) Select(containerId);
    }

    internal void ToggleExternal() => SetView(_view with { ShowExternal = !_view.ShowExternal });

    internal void Select(string? nodeId)
    {
        if (nodeId is not null && _diagram.Node(nodeId) is null) nodeId = null;
        if (_selected == nodeId) return;
        _selected = nodeId;
        MarkDirty();
    }

    internal void FitDiagram() => _surfaceRef.Current?.Camera.Fit(animate: !_settings.Data.ReducedMotion);

    internal void ToggleTheme()
    {
        _settings.Data.Light = !_settings.Data.Light;
        _settings.Save();
        _app.Theme = ThemeFor(_settings.Data);
        MarkDirty();
    }

    public static Theme ThemeFor(LatticeSettingsData data) => data.Light ? Theme.Light : Theme.Dark;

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
                OpenDialog();
                break;
            case "openFolder":
                OpenFolderDialog();
                break;
            case "reload":
                if (_loaded is null) return;
                Reload();
                break;
            case "find":
                if (_filterRef.Current is not { IsHosted: true } filter) return;
                filter.Focus();
                break;
            case "external":
                if (_loaded is null) return;
                ToggleExternal();
                break;
            case "back":
                // The diagram backs out on its own when it has the keyboard; the key still comes here.
                if (e.Handled || _drill.Count == 0) return;
                DrillOut();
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
            .AutomationId("lattice")
            .OnDragOver(e => e.Accepted = e.DragData.HasFiles)
            .OnDrop(e =>
            {
                if (e.DragData.HasFiles && e.DragData.Files.Count > 0) Open(e.DragData.Files[0]);
            });

        root.AddChild(Toolbar(theme));
        if (_problems.Count > 0) root.AddChild(ProblemStrip(theme));

        if (_loaded is null)
        {
            root.AddChild(EmptyState(theme));
            return root;
        }

        var body = Flex.Row(gap: 0).FlexGrow(1).AlignItems(AlignItems.Stretch).MinWidth(0).MinHeight(0);
        body.AddChild(Sidebar(theme).Width(_sidebarSplit.Size).FlexShrink(0));
        var handle = _sidebarSplit.Handle();
        handle.AccessibleName = "Resize the selection tree";
        body.AddChild(handle);
        body.AddChild(DiagramPane(theme).FlexGrow(1).MinWidth(0));
        var detailsHandle = _detailsSplit.Handle();
        detailsHandle.AccessibleName = "Resize the details";
        body.AddChild(detailsHandle);
        body.AddChild(Details(theme).Width(_detailsSplit.Size).FlexShrink(0));
        root.AddChild(body);

        _sidebarSplit.AttachDrag(root);
        _detailsSplit.AttachDrag(root);
        return root;
    }

    private void UpdateTitle()
    {
        string title = _loaded is null ? "Lattice" : $"{SourceName(_loaded.Source)} — Lattice";
        if (title == _title) return;
        _title = title;
        _window.Title = title;
    }

    private static string SourceName(string path) => Path.GetFileName(path.TrimEnd('/', '\\'));

    private Element Toolbar(Theme theme)
    {
        var bar = Flex.Row(gap: 6).AlignItems(AlignItems.Center)
            .Padding(new Thickness(6, 10))
            .Background(theme.Surface)
            .Border(new Thickness(0, 0, 1, 0), theme.Border)
            .FlexShrink(0)
            .AutomationId("lattice-toolbar");

        bar.AddChild(ToolButton("folder-open", "Open…", $"Open a solution, project or assembly ({Shortcuts.Keys("open")})",
            OpenDialog, "lattice-open", theme));
        bar.AddChild(ToolButton("folders", "Open folder…", $"Open a folder of assemblies ({Shortcuts.Keys("openFolder")})",
            OpenFolderDialog, "lattice-open-folder", theme));
        if (_loaded is not null)
        {
            bar.AddChild(ToolButton("arrows-clockwise", null, $"Read the assemblies again ({Shortcuts.Keys("reload")})",
                Reload, "lattice-reload", theme));
            bar.AddChild(Separator(theme));
            var external = ToolButton("share-network", "External", _view.ShowExternal
                    ? $"Hide the assemblies that were not read ({Shortcuts.Keys("external")})"
                    : $"Show the assemblies that were not read, one node each ({Shortcuts.Keys("external")})",
                ToggleExternal, "lattice-external", theme);
            external.AccessibleName = _view.ShowExternal ? "Hide external assemblies" : "Show external assemblies";
            if (_view.ShowExternal) external.Background(theme.Primary with { A = 40 });
            bar.AddChild(external);
            bar.AddChild(KindsButton(theme));
            bar.AddChild(ViewsButton(theme));
            bar.AddChild(ToolButton("corners-out", null, "Fit the diagram to the window (0)", FitDiagram, "lattice-fit", theme));
        }

        if (_reading > 0)
        {
            string what = _askingMsBuild ? $"Asking MSBuild about {Count(Unbuilt.Count, "project", "projects")}…"
                : _opening is not null ? $"Reading {SourceName(_opening)}…"
                : "Reading…";
            bar.AddChild(Text.New(what).TextColor(theme.Secondary).MaxLines(1).AutomationId("lattice-reading"));
        }

        bar.AddChild(Flex.Row().FlexGrow(1));
        if (_loaded is not null)
            bar.AddChild(Text.New(Summary()).FontSize(12f).TextColor(theme.Secondary).MaxLines(1)
                .TextOverflow(TextOverflow.Ellipsis).AutomationId("lattice-summary"));
        var reduced = _settings.Data.ReducedMotion;
        var motion = ToolButton("film-strip", null, reduced ? "Animate the diagram again" : "Jump instead of animating the diagram (reduce motion)",
            ToggleReducedMotion, "lattice-motion", theme);
        motion.AccessibleName = "Reduce motion";
        motion.AccessibleToggled = reduced;
        if (reduced) motion.Background(theme.Primary with { A = 40 });
        bar.AddChild(motion);
        var light = _settings.Data.Light;
        bar.AddChild(ToolButton(light ? "circle-half" : "sun-dim", null,
            light ? "Use the dark theme" : "Use the light theme", ToggleTheme, "lattice-theme", theme));
        return bar;
    }

    /// <summary>"20 assemblies · 1,094 types · 24 nodes, 61 edges shown".</summary>
    internal string Summary()
    {
        var g = Graph;
        int types = g.Types.Count(t => !t.IsExternal);
        return $"{Count(g.Assemblies.Count, "assembly", "assemblies")} · {Count(types, "type", "types")} · " +
            $"{Count(_diagram.Nodes.Count, "node", "nodes")}, {Count(_diagram.Edges.Count, "edge", "edges")} shown";
    }

    internal static string Count(int n, string one, string many) =>
        n.ToString("N0", System.Globalization.CultureInfo.InvariantCulture) + " " + (n == 1 ? one : many);

    private Element KindsButton(Theme theme)
    {
        string label = KindsLabel();
        var kinds = ToolButton("funnel", label, "Choose the kinds of reference drawn as edges", () => { }, "lattice-kinds", theme);
        kinds.OnClick(e => KindsPopover.Toggle(e.CurrentTarget));
        kinds.AccessibleName = label == "Kinds" ? "Kinds of reference: all" : $"Kinds of reference: {label}";
        kinds.AccessibleExpanded = _kindsPopover?.IsOpen == true;
        if (_view.Kinds != RefKind.All) kinds.Background(theme.Primary with { A = 40 });
        return kinds;
    }

    private Element ViewsButton(Theme theme)
    {
        var views = ToolButton("bookmark-simple", "Views", "Save what is shown, or show a view saved before", () => { }, "lattice-views", theme);
        views.OnClick(e => ViewsPopover.Toggle(e.CurrentTarget));
        views.AccessibleName = "Saved views";
        views.AccessibleExpanded = _viewsPopover?.IsOpen == true;
        return views;
    }

    private static Element Separator(Theme theme) =>
        Box.New().Width(1).Height(18).Background(theme.Border).Margin(new Thickness(0, 4));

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
            .AutomationId("lattice-empty");
        column.AddChild(Phosphor.Draw("tree-structure", 40f, theme.Secondary));
        column.AddChild(Text.New(_reading > 0 ? "Reading…" : _problems.Count > 0 ? "Nothing could be opened" : "Nothing open")
            .FontSize(18f).FontWeight(FontWeight.SemiBold));
        column.AddChild(Text.New(
                "Lattice draws a .NET solution's types and the references between them, from its built assemblies: " +
                "open a .slnx, .sln or project file (build it first), a folder of assemblies, or one .dll.")
            .TextColor(theme.Secondary).MaxLines(4));
        column.AddChild(Text.New(
                $"Open one with {Shortcuts.Keys("open")}, a folder with {Shortcuts.Keys("openFolder")}, or drop it on the window.")
            .TextColor(theme.Secondary).MaxLines(3));

        if (_window.FileDialogs.IsAvailable)
        {
            var buttons = Flex.Row(gap: 8);
            var open = Button.New("Open…").OnClick(_ => OpenDialog()).AutomationId("lattice-empty-open");
            open.AccessibleName = "Open";
            var folder = Button.New("Open folder…", ButtonVariant.Secondary).OnClick(_ => OpenFolderDialog())
                .AutomationId("lattice-empty-open-folder");
            folder.AccessibleName = "Open folder";
            buttons.AddChild(open);
            buttons.AddChild(folder);
            column.AddChild(buttons);
        }
        return column;
    }

    /// <summary>A line under the toolbar saying what could not be read, with the list behind a
    /// button; for a solution with projects not built, a button that asks MSBuild where they go.</summary>
    private Element ProblemStrip(Theme theme)
    {
        var strip = Flex.Column(gap: 0).FlexShrink(0)
            .Background(theme.Surface)
            .Border(new Thickness(0, 0, 1, 0), theme.Border)
            .AutomationId("lattice-problems");
        var head = Flex.Row(gap: 8).AlignItems(AlignItems.Center).Padding(new Thickness(4, 12));
        head.AddChild(Phosphor.Draw("warning", 14f, theme.Danger));
        head.AddChild(Text.New(ProblemSummary()).MaxLines(1).TextOverflow(TextOverflow.Ellipsis).FlexShrink(1)
            .AutomationId("lattice-problem-summary"));
        head.AddChild(Flex.Row().FlexGrow(1));
        if (Unbuilt.Count > 0 && !_askingMsBuild && !_askedMsBuild)
        {
            var ask = Button.New("Ask MSBuild", ButtonVariant.Ghost).OnClick(_ => AskMsBuild()).AutomationId("lattice-ask-msbuild");
            ask.Tooltip("Ask MSBuild where the projects with nothing under their bin folder build to (it evaluates each project)");
            ask.AccessibleName = "Ask MSBuild where the projects build";
            head.AddChild(ask);
        }
        var toggle = Button.New(_problemsOpen ? "Hide" : "Show", ButtonVariant.Ghost)
            .OnClick(_ => { _problemsOpen = !_problemsOpen; MarkDirty(); })
            .AutomationId("lattice-problems-toggle");
        toggle.AccessibleName = _problemsOpen ? "Hide the problems" : "Show the problems";
        head.AddChild(toggle);
        strip.AddChild(head);

        if (_problemsOpen)
        {
            var scroll = ScrollView.Vertical().FlexShrink(1).MinHeight(0);
            scroll.Box.MaxHeight = 220;
            var items = Flex.Column(gap: 6).Padding(new Thickness(0, 12, 10, 34));
            foreach (var problem in _problems)
            {
                var row = Flex.Row(gap: 8).AlignItems(AlignItems.FlexStart);
                row.AddChild(Text.New(SourceName(problem.Subject)).FontWeight(FontWeight.SemiBold).MaxLines(1).FlexShrink(0));
                row.AddChild(Text.New(problem.Message).TextColor(theme.Secondary).FlexShrink(1).MinWidth(0));
                row.Tooltip(problem.Subject);
                items.AddChild(row);
            }
            scroll.AddChild(items);
            strip.AddChild(scroll);
        }
        return strip;
    }

    internal string ProblemSummary()
    {
        int unbuilt = Unbuilt.Count;
        if (unbuilt > 0 && unbuilt == _problems.Count)
            return $"{Count(unbuilt, "project has", "projects have")} no built assembly";
        return _problems.Count == 1 ? $"{SourceName(_problems[0].Subject)}: {_problems[0].Message}" : $"{_problems.Count} problems";
    }
}
