using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Styling;
using Junction.Git;
using Junction.Theme;

namespace Junction;

public partial class JunctionApp
{
    private const string Brand = "Junction";

    // ── Chrome parts ─────────────────────────────────────────────────────
    //
    // The title bar, the sidebar and the toolbar are child components of the app, kept from
    // build to build. A key in History rebuilt all three with the view: 128 KB of the 182 KB
    // the build made (128.6 KB in the NativeAOT app), for elements that show no selection. A
    // part keeps its elements while the app rebuilds around it, and builds again when
    // something it shows changes:
    //
    //  - a signal or a loader it reads — View (the view tabs, each a part inside the toolbar's:
    //    see ViewTabPart); each repository's summary and worktrees; the GitLab project,
    //    pipelines, merge requests and to-dos: its own build reads them, so its own effect
    //    hears them, whether the app rebuilds or not;
    //  - anything else — the active repository and workspace, the settings, the compact
    //    breakpoint, the remote command running, the sidebar's drag, the theme, the display
    //    scale: _chromeRevision, which every MarkDirty and Rerender in the app bumps.
    //
    // Safe by default, then: a rebuild builds the chrome too. Only paths that change nothing
    // the chrome shows say so, with MarkViewDirty and RerenderView — the selection moves and
    // cursors of History, Branches, Tags, Files, Changes and the Commit file list (by key, click
    // or Ctrl+Space), the folders of the Branches and Tags trees, the search boxes and
    // the keys that focus them, lines and hunks picked for staging, a dialog opened or closed
    // without confirming (a confirm builds everything), a popover closed with Escape, a
    // folder opened or closed in Files or a commit's file list, a repository changing on
    // disk (OnExternalChange: of what the watcher changes, the chrome shows the summary and
    // the worktrees, whose loaders it reads), and a file staged or unstaged in Changes (the
    // move, and the reload behind it, which starts those two loads as the watcher's does:
    // RefreshAfterStaging).
    // (A character in the composer's fields builds the composer at most: see ComposerPart.)
    // ChromePartTests holds every chrome input to what a full build of the chrome makes.

    private readonly HultUI.Core.Reactivity.Signal<int> _chromeRevision = new(0);
    private readonly HultUI.Core.Components.PartGroup _chromeParts = new();
    private HultUI.Core.Components.Part? _titleBarPart, _toolbarPart, _sidebarExpandedPart, _sidebarRailPart;

    /// <summary>Builds of the title bar, sidebar and toolbar so far, for tests.</summary>
    internal int ChromeBuilds => _chromeParts.Builds;

    // A chrome part is a build of the app's that its own effect runs, reading _chromeRevision
    // besides whatever the build reads: each takes it as its own revision, and the app's build
    // mounts it rather than placing it, so a full rebuild reaches the parts through the signal.

    // Each part's host is the flex item where the part's root used to be, so it takes the
    // root's place in the layout: it never shrinks (Build gives it FlexShrink(0), as the title
    // bar, the toolbar and the sidebar have), and a sidebar fills its host's height
    // (BuildSidebar), as it filled the body row's.

    private HultUI.Core.Components.Part TitleBarPart => _titleBarPart ??= new(_chromeParts, () =>
    {
        var bar = BuildTitleBar();
        bar.Key = "titlebar";
        return bar;
    }, own: _chromeRevision);

    private HultUI.Core.Components.Part ToolbarPart => _toolbarPart ??= new(_chromeParts, () =>
    {
        var bar = BuildToolbar();
        bar.Key = "toolbar";
        return bar;
    }, own: _chromeRevision);

    // The seven view tabs are parts of their own inside the toolbar's, one a tab. A tab is lit
    // by a Computed of View that moves only when its own light does, so a view switch builds the
    // tab going dark and the one lighting up: not the five others, the git actions or the rest of
    // the toolbar, which a switch built whole when the toolbar read View itself (52.6 KB a switch,
    // the tabs 34 KB of it). Each tab takes _chromeRevision as the toolbar does, so whatever
    // builds the toolbar builds the tabs too; only the Changes tab reads the summary, for its badge.
    private static readonly (JunctionView View, string Label, string Glyph, string Num)[] s_viewTabs =
    [
        (JunctionView.Overview, "Overview", Icons.SquaresFour, "1"),
        (JunctionView.History, "History", Icons.GitCommit, "2"),
        (JunctionView.Commit, "Commit", Icons.GitDiff, "3"),
        (JunctionView.Changes, "Changes", Icons.Pencil, "4"),
        (JunctionView.Branches, "Branches", Icons.GitBranch, "5"),
        (JunctionView.Tags, "Tags", Icons.Tag, "6"),
        (JunctionView.Files, "Files", Icons.Folders, "7"),
    ];

    private HultUI.Core.Components.Part?[]? _viewTabParts;

    private HultUI.Core.Components.Part ViewTabPart(int i)
    {
        _viewTabParts ??= new HultUI.Core.Components.Part?[s_viewTabs.Length];
        if (_viewTabParts[i] is { } part) return part;
        var (view, label, glyph, num) = s_viewTabs[i];
        var lit = new HultUI.Core.Reactivity.Computed<bool>(() => View == view);
        return _viewTabParts[i] = new(_chromeParts, () =>
        {
            if (view != JunctionView.Changes) return ViewTab(view, label, glyph, num, lit.Value, 0);
            // The Changes tab is where an unfinished operation is resolved, so its badge counts
            // the conflicts — in the danger colour — rather than the working-tree total while
            // one is in flight. Same tab, same place, but it now reads as something to go to.
            var sum = HasActiveRepo ? SummaryFor(_activeRepoPath) : RepoSummary.Pending;
            return sum.InSequencer && sum.Conflicts > 0
                ? ViewTab(view, label, glyph, num, lit.Value, sum.Conflicts, alarm: true)
                : ViewTab(view, label, glyph, num, lit.Value, sum.Dirty);
        }, own: _chromeRevision);
    }

    // One part per shape: the host is the sidebar's identity in the body, so a toggle replaces
    // the expanded list with the rail instead of patching one into the other.
    private HultUI.Core.Components.Part SidebarPart => _sidebarCollapsed
        ? _sidebarRailPart ??= new(_chromeParts, () => BuildSidebar(rail: true), _chromeRevision)
        : _sidebarExpandedPart ??= new(_chromeParts, () => BuildSidebar(rail: false), _chromeRevision, SidebarAfterBuild);

    /// <summary>Rebuilds the window, the chrome with it. Hides <c>Component.MarkDirty</c>, so
    /// every rebuild this app asks for — and every helper it hands its MarkDirty to: the
    /// toasts, the splitters, the find bars, the tree models — builds the chrome as well.</summary>
    private new void MarkDirty()
    {
        _chromeRevision.Value++;
        base.MarkDirty();
    }

    /// <summary><see cref="MarkDirty"/> for a change the chrome does not show: the view on
    /// screen rebuilds, the title bar, sidebar and toolbar stay as they are.</summary>
    private void MarkViewDirty() => base.MarkDirty();

    // ── Title bar ────────────────────────────────────────────────────────

    private Element BuildTitleBar()
    {
        var sum = HasActiveRepo ? SummaryFor(_activeRepoPath) : RepoSummary.Pending;
        var pb = BranchName.Parse(sum.Branch);
        var repoName = HasActiveRepo ? System.IO.Path.GetFileName(_activeRepoPath.TrimEnd('/', '\\')) : "—";
        var wsName = ActiveWorkspace?.Name ?? "";

        var bar = Flex.Row(gap: 0)
            .Height(40).FlexShrink(0)
            .AlignItems(AlignItems.Stretch)
            .Background(Nocturne.Surface)
            .BorderColor(Nocturne.Divider).BorderWidth(new Thickness(0, 0, 1, 0));

        // Breadcrumb pinned to the left with a fixed inset (draggable — no handlers
        // on these children). A grow-based spacer here would size from the leftover
        // space, which rounds differently as the active repo's name/branch width
        // changes and jitters "Junction" by ~1px; a fixed left inset keeps its left
        // edge constant. The right group's own grow filler pushes the controls flush
        // right.
        var crumb = Flex.Row(gap: 8).FlexShrink(0).AlignItems(AlignItems.Center)
            .Padding(new Thickness(0, 0, 0, 14));
        crumb.AddChild(Text.New(Brand).FontSize(13f).FontWeight(FontWeight.Medium).TextColor(Nocturne.On(0.70)));
        crumb.AddChild(Sep());
        crumb.AddChild(Ui.Icon(Icons.GitRepository, 13f, Nocturne.Accent300));
        crumb.AddChild(Text.New(repoName).FontSize(13f).TextColor(Nocturne.On(0.70)));
        if (HasActiveRepo && GitLabMarkFor(_activeRepoPath) is { } gitlabMark)
            crumb.AddChild(gitlabMark);
        // Narrow windows drop the branch + workspace segments so the breadcrumb
        // doesn't run into the search box; they're still visible in the sidebar.
        if (!_compactChrome)
        {
            crumb.AddChild(Sep());
            crumb.AddChild(Ui.Icon(Icons.GitBranch, 12f, Nocturne.Accent300));
            crumb.AddChild(Ui.Mono(pb.Title, 12f, Nocturne.On(0.70)));
            if (wsName.Length > 0)
            {
                crumb.AddChild(Sep());
                crumb.AddChild(Text.New(wsName).FontSize(13f).TextColor(Nocturne.On(0.75)));
            }
        }
        crumb.WindowDrag();
        bar.AddChild(crumb);

        // Right group: search button + Windows-style window controls (flush right).
        var right = Flex.Row(gap: 0).FlexGrow(1).AlignItems(AlignItems.Center);

        // Leading draggable filler so the gap between the breadcrumb and the search
        // box drags the window too (a plain FlexEnd spacer here has no WindowDrag
        // ancestor, so hits on it fall through as non-draggable).
        right.AddChild(Flex.Row(gap: 0).FlexGrow(1).AlignSelf(AlignSelf.Stretch).WindowDrag());

        // GitLab's todos, when there are any: a bell with the count, left of the search.
        if (TodosBell() is { } bell)
        {
            right.AddChild(bell);
            right.AddChild(Box.New().Width(8));
        }

        var search = Flex.Row(gap: 8)
            .Height(26).AlignItems(AlignItems.Center)
            .Padding(_compactChrome ? new Thickness(0, 7, 0, 7) : new Thickness(0, 8, 0, 10))
            .Background(Nocturne.Bg)
            .BorderColor(Nocturne.Divider).BorderWidth(1f)
            .CornerRadius(Nocturne.RadiusMd)
            .Cursor(CursorType.Pointer)
            .Tooltip($"Search & commands ({Shortcuts.Keys("palette")})");
        search.AddChild(Ui.Icon(Icons.MagnifyingGlass, 13f, Nocturne.On(0.55)));
        // Narrow windows collapse the search box to just its icon.
        const string searchLabel = "Search & commands";
        var paletteKey = Shortcuts.Map["palette"].Keys[0].ToString();
        if (!_compactChrome)
        {
            search.AddChild(Text.New(searchLabel).FontSize(12f).TextColor(Nocturne.On(0.55)));
            search.AddChild(Kbd(paletteKey));
        }
        else
        {
            // The icon leaves no text to name the box from, and a tooltip is no name: it says what
            // the wide box's texts read, so a reader hears the same button on both sides of the
            // breakpoint and a resize across it renames nothing.
            search.AccessibleName($"{searchLabel} {paletteKey}");
        }
        search.OnClick(_ => TogglePalette());
        search.HoverBg(Nocturne.Alpha(Nocturne.Accent, 0.08), Nocturne.Bg);
        right.AddChild(search);

        right.AddChild(Box.New().Width(10));

        var controls = Flex.Row(gap: 0).AlignItems(AlignItems.Stretch);
        controls.AddChild(WinButton(Icons.WinMinimize, "Minimize", () => _window.Minimize(), Nocturne.Neutral800));
        // Flag the maximize button so the Windows custom frame reports HTMAXBUTTON
        // there and Windows 11 shows its Snap Layouts flyout on hover.
        controls.AddChild(WinButton(Icons.WinMaximize, "Maximize", () => _window.ToggleMaximize(), Nocturne.Neutral800)
            .WindowMaximizeButton());
        controls.AddChild(WinButton(Icons.WinClose, "Close", () => _window.Close(), new Color(232, 17, 35)));
        right.AddChild(controls);

        bar.AddChild(right);
        return bar;
    }

    private static Element Sep() => Text.New("·").FontSize(13f).TextColor(Nocturne.On(0.35));

    private BoxElement WinButton(string glyph, string tooltip, Action onClick, Color hoverBg)
    {
        // No pointer cursor: Windows caption buttons keep the arrow, and the maximize
        // button here has to anyway — it is non-client so Snap Layouts works, which puts
        // the cursor under the OS. Setting it on the other two only made the trio
        // inconsistent with each other and with every other window on the desktop.
        var b = Flex.Row(gap: 0).Width(46).Height(40)
            .AlignItems(AlignItems.Center).JustifyContent(JustifyContent.Center)
            .Tooltip(tooltip);
        // 13 rather than 11: the caption marks are hairlines, and below this the bar
        // in the minimize glyph lands under one device pixel and washes out.
        b.AddChild(Ui.Icon(glyph, 13f, Nocturne.On(0.75)));
        b.OnClick(_ => onClick());
        return b.HoverBg(hoverBg, Color.Transparent);
    }

    /// <summary>The framework's key chip; its look is <c>Kbd</c> in <see cref="Nocturne.ToHultTheme"/>.</summary>
    private static KbdElement Kbd(string text) => HultUI.Core.Builders.Kbd.New(text);

    // ── Toolbar (view tabs + git actions) ────────────────────────────────

    private Element BuildToolbar()
    {
        var sum = HasActiveRepo ? SummaryFor(_activeRepoPath) : RepoSummary.Pending;

        bool compact = _compactChrome;
        var bar = Flex.Row(gap: compact ? 8 : 14)
            .Height(52).FlexShrink(0)
            .AlignItems(AlignItems.Center)
            .Padding(new Thickness(0, compact ? 10 : 16, 0, compact ? 10 : 16))
            .BorderColor(Nocturne.Divider).BorderWidth(new Thickness(0, 0, 1, 0));

        // Segmented view tabs, each a part of its own (see ViewTabPart). FlexShrink(0) so the
        // row never compresses the tabs (which would let each tab's shortcut-number badge creep
        // into its label); the compact breakpoint switches them to icon-only before they'd overflow.
        var seg = Flex.Row(gap: 2).FlexShrink(0)
            .Padding(new Thickness(3))
            .Background(Nocturne.Surface)
            .BorderColor(Nocturne.Divider).BorderWidth(1f)
            .CornerRadius(Nocturne.RadiusMd)
            .AlignItems(AlignItems.Center);
        for (int i = 0; i < s_viewTabs.Length; i++)
            seg.AddChild(ViewTabPart(i).Mount().FlexShrink(0));
        bar.AddChild(seg);

        bar.AddChild(Box.New().FlexGrow(1));

        // The current branch's head on GitLab: its latest pipeline and the merge request it
        // is the source of. Absent — not greyed — when the repository is not GitLab-backed,
        // when there is no account, and when the host knows nothing about the head.
        if (HeadPipelineButton(compact) is { } head)
        {
            head.Key = "head-pipeline";
            bar.AddChild(head);
        }

        // Git actions. Narrow windows drop the button labels (keeping the
        // ahead/behind counts) so Fetch/Pull/Push don't crowd the view tabs.
        // Keyed: the compact breakpoint swaps each button between its labelled and
        // its icon-only build at the same position, which is exactly the case that
        // must reconcile by identity rather than by index.
        var actions = Flex.Row(gap: 6).FlexShrink(0).AlignItems(AlignItems.Center);
        var fetch = ActionButton("Fetch", Icons.ArrowsClockwise, DoFetch, primary: false, compact, RemoteOp.Fetch);
        // Keyed on whether it is the one running: the busy build swaps the label and
        // hands in an animated icon, so it has to reconcile as a different button.
        fetch.Key = "fetch" + (_remoteOp == RemoteOp.Fetch ? "#busy" : "");
        actions.AddChild(fetch);

        var pull = ActionButton("Pull", Icons.ArrowDown, DoPull, primary: false, compact, RemoteOp.Pull,
            sum.Behind, Nocturne.Accent300);
        pull.Key = "pull" + (_remoteOp == RemoteOp.Pull ? "#busy" : "");
        actions.AddChild(pull);

        var push = ActionButton("Push", Icons.ArrowUp, DoPush, primary: true, compact, RemoteOp.Push,
            sum.Ahead, Nocturne.Accent);
        push.Key = "push" + (_remoteOp == RemoteOp.Push ? "#busy" : "");
        actions.AddChild(push);

        var stash = StashButton();
        stash.Key = "stash";
        actions.AddChild(stash);

        var tools = RepositoryToolsButton();
        tools.Key = "repo-tools";
        actions.AddChild(tools);
        bar.AddChild(actions);

        return bar;
    }

    // A toolbar git action. Full width shows an icon + label; compact drops the
    // label to an icon-only button (with the label as its tooltip) but keeps the
    // trailing ahead/behind count, when there is one.
    //
    // While its own command is running the icon is handed in already in motion (see
    // RemoteOpIcon) and the label goes present-tense, so the button itself reports the
    // work rather than leaving it to a toast that has already faded. The count goes
    // meanwhile: the command is what will change it.
    private BoxElement ActionButton(string label, string glyph, Action onClick, bool primary, bool compact,
        RemoteOp op = RemoteOp.None, int count = 0, Color countInk = default)
    {
        bool busy = op != RemoteOp.None && _remoteOp == op;
        var shownLabel = busy ? RemoteOpLabel(op) : label;
        var counted = count > 0 && !busy
            ? Text.New(count.ToString()).FontSize(13f).TextColor(countInk)
            : null;
        // One remote command at a time, so while any of them is in flight every entry point
        // refuses (see RemoteOpRunning) — including the two buttons that are not the one
        // running. They have to *look* refused as well: they kept their pointer and their
        // hover tint and then swallowed the click, which reads as a dropped press rather
        // than as a busy app.
        bool blocked = op != RemoteOp.None && RemoteOpRunning;
        var fg = primary ? Nocturne.Accent : Nocturne.Text;
        // The running one already says so, in motion and in the present tense; its idle
        // siblings have only the tooltip to explain why they will not answer.
        var tooltip = busy ? RemoteOpLabel(op)
            : blocked ? $"{label} — {RemoteOpLabel(_remoteOp)}"
            : label;

        if (!compact)
        {
            // Built without its glyph, then given the icon as a child: Ui.Icon's artwork
            // is an ordinary element, so a transform on it moves the mark alone and
            // leaves the label sitting still beside it.
            var full = primary
                ? Ui.PrimaryButton(shownLabel, null, onClick)
                : Ui.SecondaryButton(shownLabel, null, onClick);
            full.InsertChild(0, RemoteOpIcon(glyph, 14f, fg, op));
            if (counted != null) full.AddChild(counted);
            full.Tooltip(tooltip);
            if (blocked) full.Enabled(false);
            return full;
        }

        // Compact is a plain box rather than a ButtonElement, so there is no Enabled(false)
        // to lean on here: the refused build simply leaves out the pointer, the hover tint
        // and the handler, and dims what remains. The one that is running keeps full-strength
        // ink — dimming the thing you just pressed would read as the press having failed.
        var ink = blocked && !busy ? Nocturne.Alpha(fg, 0.38) : fg;
        var edge = primary ? Nocturne.Accent : Nocturne.Divider;
        if (blocked && !busy) edge = Nocturne.Alpha(edge, 0.38);

        var b = Flex.Row(gap: 5).Height(34).MinWidth(34)
            .AlignItems(AlignItems.Center).JustifyContent(JustifyContent.Center)
            .Padding(new Thickness(0, 9, 0, 9))
            .CornerRadius(Nocturne.RadiusMd)
            .BorderColor(edge).BorderWidth(1f)
            .Tooltip(tooltip);
        b.AddChild(RemoteOpIcon(glyph, 15f, ink, op));
        if (counted != null) b.AddChild(counted);
        // Named as the labelled button's texts read it ("Pull 2", "Fetching…"): a tooltip is
        // no name, and the count alone would be all a reader heard.
        b.AccessibleName(counted != null ? $"{shownLabel} {count}" : shownLabel);
        if (blocked)
            return b;

        b.Cursor(CursorType.Pointer);
        b.OnClick(_ => onClick());
        return b.HoverBg(Nocturne.Alpha(fg, primary ? 0.12 : 0.07), Color.Transparent);
    }

    private Element ViewTab(JunctionView view, string label, string glyph, string num, bool active, int badge,
        bool alarm = false)
    {
        var fg = active ? Nocturne.Accent : Nocturne.On(0.60);
        bool compact = _compactChrome;

        // Every tab reserves a 1px border always; only the active one colors it.
        // Layout sizes the border box from BorderWidth regardless of color, so a
        // transparent border on inactive tabs keeps all five fixed in place —
        // otherwise selecting a tab would grow its box 2px and nudge its siblings.
        var tab = Flex.Row(gap: 6).FlexShrink(0)
            .AlignItems(AlignItems.Center)
            .Padding(compact ? new Thickness(5, 8, 5, 8) : new Thickness(5, 10, 5, 10))
            .CornerRadius(Nocturne.RadiusRow)
            .BorderColor(active ? Nocturne.Accent : Color.Transparent).BorderWidth(1f)
            .Cursor(CursorType.Pointer)
            .Tooltip($"{label} ({num})");
        if (active)
            tab.Background(Nocturne.Bg);

        tab.AddChild(Ui.Icon(glyph, 13f, fg));
        // Narrow windows show icon-only tabs (the shortcut number and label move to
        // the tooltip) so all five fit without overlapping the git actions.
        if (!compact)
        {
            tab.AddChild(Text.New(label).FontSize(12.5f).FontWeight(FontWeight.Medium).TextColor(fg));
            tab.AddChild(
                Box.New().Padding(new Thickness(1, 4, 1, 4)).CornerRadius(3f)
                    .BorderColor(Nocturne.Divider).BorderWidth(1f)
                    .Children(Ui.Mono(num, 9f, Nocturne.On(active ? 0.8 : 0.5))));
        }
        else
        {
            // Named as the labelled tab's texts read it, badge and all ("Changes 4 3"): a
            // tooltip is no name, so a reader heard the badge alone or nothing.
            tab.AccessibleName(badge > 0 ? $"{label} {num} {badge}" : $"{label} {num}");
        }

        if (badge > 0)
            tab.AddChild(
                Box.New().MinWidth(15).Height(15).Padding(new Thickness(0, 4, 0, 4)).CornerRadius(8f)
                    .Background(alarm ? Nocturne.Alpha(Nocturne.DangerText, 0.28) : Nocturne.Accent700)
                    .JustifyContent(JustifyContent.Center).AlignItems(AlignItems.Center)
                    .Children(Text.New(badge.ToString()).FontSize(9f)
                        .TextColor(alarm ? Nocturne.DangerText : Nocturne.Accent100)));

        tab.OnClick(_ => SetView(view));
        // Declarative hover: the interaction config follows the latest build, so the
        // tint attaches only while inactive and disappears when the tab becomes active
        // (un-hover then restores the active build's Bg base, no guard needed).
        if (!active)
            tab.HoverBg(Nocturne.Alpha(Nocturne.Text, 0.05), Color.Transparent);
        return tab;
    }

    // ── Git actions ──────────────────────────────────────────────────────

    private static Task<string?> NoAskPass(string _) => Task.FromResult<string?>(null);

    // Every one of these ends its busy state in a finally. The state is no longer just a
    // re-entrancy flag: it also owns a looping animation, so a git call that throws would
    // otherwise leave the toolbar spinning and every later remote command refused, for the
    // rest of the session.
    private async void DoFetch()
    {
        if (ActiveRepo is not { } repo || RemoteOpRunning) return;
        BeginRemoteOp(RemoteOp.Fetch);
        GitResult result;
        try { result = await repo.FetchAsync(NoAskPass, _settings.Git.PruneOnFetch); }
        finally { EndRemoteOp(); }
        Flash(result.Success ? "Fetched all remotes" : FirstLine(result.Stderr, "Fetch failed"));
        RefreshAll();
        // A fetch is the moment someone expects the hosted side to be current too.
        RefreshHosted(_activeRepoPath);
    }

    private async void DoPull()
    {
        if (ActiveRepo is not { } repo || RemoteOpRunning) return;
        BeginRemoteOp(RemoteOp.Pull);
        GitResult result;
        try
        {
            result = await repo.PullAsync(NoAskPass, new PullOptions
            {
                Strategy = _settings.Git.PullStrategy,
                AutoStash = _settings.Git.PullAutoStash,
                Prune = _settings.Git.PruneOnFetch,
            });
        }
        finally { EndRemoteOp(); }
        if (result.Success)
            Flash("Pulled latest changes");
        else if (!StoppedOnConflict(repo, "Pull"))
            Flash(FirstLine(result.Stderr, "Pull failed"));
        RefreshAll();
    }

    /// <summary>
    /// Pushes the checked-out branch, publishing it when it has nowhere to go yet.
    ///
    /// <para>A branch created locally has no upstream, and a bare <c>git push</c> answers
    /// that with a fatal error and a command to run by hand — which is the one thing a git
    /// client exists to save you from. The plan is worked out first (off the UI thread,
    /// since it reads git config) so the card can say <i>publish</i> rather than
    /// <i>push</i>: setting an upstream is a decision the user should see recorded.</para>
    ///
    /// <para>It asks before it pushes. Not because a push is dangerous — it is the one
    /// remote command that cannot lose anything — but because this is where force-with-lease
    /// belongs: after a rebase or an amend the ordinary push is refused, and the only way
    /// through it used to be a terminal. One card says what is about to leave, and offers
    /// the lease as a deliberate second choice rather than a second button to mis-click.</para>
    /// </summary>
    private async void DoPush()
    {
        if (ActiveRepo is not { } repo || RemoteOpRunning) return;
        var plan = await Task.Run(() => repo.PlanPush());
        if (plan.Problem is { } problem) { Flash(problem); return; }
        // What the host will say, said first: a protected branch's rule sits under the body,
        // the lease is greyed where force is not allowed, and a branch nobody can push to
        // says so and offers to try anyway rather than pretending.
        var guard = PushGuard(plan.Branch);
        OpenDialog(new DialogSpec(
            Title: plan.SetUpstream ? $"Publish {plan.Branch}" : $"Push {plan.Branch}",
            Body: guard.NobodyCanPush
                ? $"{plan.Remote} will reject a direct push to {plan.Branch}. Open a merge request instead."
                : PushDialogBody(plan),
            Placeholder: null,
            ConfirmLabel: guard.NobodyCanPush ? "Try anyway" : plan.SetUpstream ? "Publish" : "Push",
            OnConfirm: (_, force) => RunPush(plan, force),
            CheckboxLabel: ForceWithLeaseLabel,
            CheckboxInitial: false,
            Info: guard.Info,
            CheckboxDisabledReason: guard.ForceDisabledReason));
    }

    /// <summary>What GitLab's protected-branch rule says about pushing <paramref name="branch"/>,
    /// for the confirm card. Everything null/false on a branch it does not protect, or a
    /// repository that is not on GitLab.</summary>
    private (string? Info, string? ForceDisabledReason, bool NobodyCanPush) PushGuard(string branch)
    {
        if (!HasActiveRepo || !GitLabActive(_activeRepoPath) || GitLabRemoteFor(_activeRepoPath) is not { } remote)
            return (null, null, false);
        if (ProtectionFor(_activeRepoPath, branch) is not { } rule) return (null, null, false);
        return (PushRuleSummary(branch, rule, remote.Host),
            rule.AllowForcePush ? null : "— not allowed on this branch",
            rule.PushLevel == 0);
    }

    /// <summary>The toast after a push: on a GitLab-backed repository it offers to create the
    /// merge request the branch does not have yet, or to open the one it has.</summary>
    private void AfterPushToast(string branch, string message)
    {
        if (!HasActiveRepo || !GitLabActive(_activeRepoPath)) { Flash(message); return; }
        var defaultBranch = ProjectFor(_activeRepoPath).Value?.Project.DefaultBranch ?? "main";
        if (branch == defaultBranch) { Flash(message); return; }
        if (MergeRequestForBranch(_activeRepoPath, branch) is { } mr)
            Flash(message, ($"Open !{mr.Iid}", () => OpenMergeRequest(_activeRepoPath, mr.Iid)));
        else
            Flash(message, ("Create merge request", () => OpenCreateMergeRequest(branch)));
    }

    /// <summary>The wording of the force option, shared by every push that offers it. It
    /// names the safety rather than the danger, because the safety is the point: the lease
    /// is what makes an overwrite refuse rather than erase.</summary>
    internal const string ForceWithLeaseLabel =
        "Force push (with lease) — replace the remote branch, unless it has moved since the last fetch";

    /// <summary>What the push card says is about to happen. The ahead/behind counts are the
    /// ones the sidebar is already showing, so the card cannot disagree with the chrome.</summary>
    private string PushDialogBody(PushPlan plan)
    {
        if (plan.SetUpstream)
            return $"{plan.Branch} has no upstream yet. Pushing publishes it to {plan.Remote} and tracks it from now on.";

        var sum = HasActiveRepo ? SummaryFor(_activeRepoPath) : RepoSummary.Pending;
        var counts = sum.Ahead == 0 && sum.Behind == 0
            ? "Nothing to send — the branch and its upstream are level."
            : sum.Behind == 0
                ? $"{Commits(sum.Ahead)} to send."
                : $"{Commits(sum.Ahead)} to send, {sum.Behind} behind the upstream — an ordinary push will be refused until you pull or force with the lease.";
        return $"Pushes {plan.Branch} to its upstream. {counts}";

        static string Commits(int n) => n == 1 ? "1 commit" : $"{n} commits";
    }

    private async void RunPush(PushPlan plan, bool forceWithLease)
    {
        if (ActiveRepo is not { } repo || RemoteOpRunning) return;
        BeginRemoteOp(RemoteOp.Push);
        GitResult result;
        try { result = await repo.RunPushAsync(plan, NoAskPass, forceWithLease); }
        finally { EndRemoteOp(); }
        if (!result.Success)
        {
            Flash(FirstLine(result.Stderr, "Push failed"));
            RefreshAll();
            return;
        }
        var message = plan.SetUpstream ? $"Published {plan.Branch} to {plan.Remote}"
            : forceWithLease ? $"Force-pushed {plan.Branch}" : $"Pushed {plan.Branch} to {plan.Remote}";
        RefreshAll();
        AfterPushToast(plan.Branch, message);
    }

    // Stash affordance: a toolbar button that opens a small popover offering
    // "stash" and "stash including untracked".
    private BoxElement StashButton() =>
        ToolbarMenuButton(Icons.TrayArrowDown, "Stash…", StashMenuItems, accessibleName: "Stash");

    private IReadOnlyList<ContextMenuItem> StashMenuItems() =>
    [
        Item(Icons.TrayArrowDown, "Stash changes", () => DoStash(includeUntracked: false)),
        Item(Icons.Stack, "Stash including untracked", () => DoStash(includeUntracked: true)),
    ];

    // ── Repository tools ─────────────────────────────────────────────────

    // Worktrees, submodules, remotes and the reflog are complete panels that used to
    // be reachable only by opening the palette and typing their name — which is to
    // say, only by someone who already knew they existed (the app's owner asked for
    // worktree support months after it shipped). They are still overlays rather than
    // numbered views: this is occasional upkeep, not a daily tab, and eight tabs would
    // dilute the ones people do use every day. What they were missing was a home in
    // the chrome, so here it is — one menu, beside the other repository-wide actions,
    // that any future panel of the same kind joins.
    //
    // Icon-only at every width, unlike Fetch/Pull/Push: the labelled toolbar already
    // needs all but ~75 dip of the default 1440 window's content width, and a labelled
    // button here costs about 130 — which would drop the *default* window below the
    // compact breakpoint and take every toolbar label with it. The tooltip names the
    // four, so a hover answers "what is in here" without opening it.
    private BoxElement RepositoryToolsButton() =>
        ToolbarMenuButton(Icons.Wrench, "Repository tools — worktrees, submodules, remotes, reflog",
            RepositoryToolMenuItems, caret: true, accessibleName: "Repository tools");

    private IReadOnlyList<ContextMenuItem> RepositoryToolMenuItems()
    {
        // With no repository open the panels have nothing to show. They stay in the
        // menu, greyed: dropping the rows instead would leave a reader wondering
        // whether the app has worktrees at all — the very question this menu exists
        // to answer. (See Unavailable.)
        if (!HasActiveRepo)
            return
            [
                Unavailable(Icons.TreeStructure, "Worktrees…"),
                Unavailable(Icons.Cube, "Submodules…"),
                Unavailable(Icons.Cloud, "Remotes…"),
                ContextMenuItem.Separator(),
                Unavailable(Icons.CounterClockwise, "Reflog (recover work)…"),
            ];

        var items = new List<ContextMenuItem>
        {
            Item(Icons.TreeStructure, "Worktrees…", OpenWorktrees),
            Item(Icons.Cube, "Submodules…", OpenSubmodules),
            Item(Icons.Cloud, "Remotes…", OpenRemotes),
            ContextMenuItem.Separator(),
            // Set apart: the other three manage a repository, this one recovers from
            // an accident with it.
            Item(Icons.CounterClockwise, "Reflog (recover work)…", OpenReflog),
        };
        // The hosted group, only for a repository whose remote reads as GitLab. Signed
        // out, the entry leads to the accounts pane rather than to an empty panel.
        if (GitLabRemoteFor(_activeRepoPath) is { } remote)
        {
            items.Add(ContextMenuItem.Separator());
            items.Add(_gitlab.HasAccount(remote.Host)
                ? Item(Icons.GitPullRequest, "Merge requests…", () => OpenMergeRequests())
                : Item(Icons.GitPullRequest, "Merge requests…", () => OpenOptions(OptionsSection.GitLabAccounts)));
            if (_gitlab.HasAccount(remote.Host))
            {
                items.Add(Item(Icons.GitPullRequest, "Create merge request…", () => OpenCreateMergeRequest()));
                items.Add(Item(Icons.GitBranch, "Create branch from issue…", OpenBranchFromIssue));
            }
        }
        return items;
    }

    /// <summary>A square toolbar button that drops a menu under itself, right-aligned so
    /// the fixed-width menu cannot run off the window edge. The anchor comes from the live
    /// element's box inside the handler — a Ref read during Build() has not been laid out
    /// yet, and the box captured while building is a frame stale.</summary>
    private BoxElement ToolbarMenuButton(string glyph, string tooltip,
        Func<IReadOnlyList<ContextMenuItem>> items, bool caret = false, string? accessibleName = null)
    {
        var b = Flex.Row(gap: 2).Width(caret ? 44 : 34).Height(34)
            .AlignItems(AlignItems.Center).JustifyContent(JustifyContent.Center)
            .CornerRadius(Nocturne.RadiusMd)
            .BorderColor(Nocturne.Divider).BorderWidth(1f)
            .Cursor(CursorType.Pointer).Tooltip(tooltip);
        b.AddChild(Ui.Icon(glyph, 15f, Nocturne.Text));
        if (caret)
            b.AddChild(Ui.Icon(Icons.CaretDown, 9f, Nocturne.On(0.55)));
        // An icon-only button has no text for the accessibility tree to name it from, and
        // a tooltip is not a name — spell it out so screen readers (and tests) find it.
        if (accessibleName != null) b.AccessibleName(accessibleName);
        b.On<ClickEvent>(e =>
        {
            e.StopPropagation = true;
            var box = e.CurrentTarget.Layout.AbsoluteBorderBox;   // live element's box, not the captured build's
            _popoverX = Math.Max(8f, box.X + box.Width - PopoverWidth);
            _popoverY = box.Y + box.Height + 4f;
            _popover = items();
            MarkDirty();
        });
        return b.HoverBg(Nocturne.Alpha(Nocturne.Text, 0.07), Color.Transparent);
    }

    private void DoStash(bool includeUntracked)
    {
        if (ActiveRepo is not { } repo) return;
        var result = repo.StashCreate(null, includeUntracked);
        Flash(result.Success
            ? (includeUntracked ? "Stashed changes and untracked files" : "Stashed changes")
            : FirstLine(result.Stderr, "Nothing to stash"));
        RefreshAll();
    }

    private static string FirstLine(string s, string fallback)
    {
        var line = s.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0);
        return string.IsNullOrEmpty(line) ? fallback : line;
    }
}
