using HultUI.Core.Accessibility;
using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Reactivity;
using HultUI.Core.Styling;
using Junction.Theme;

namespace Junction;

public partial class JunctionApp
{
    /// <summary>One shape of the sidebar, the rail or the expanded list — each the build of a
    /// chrome part of its own (see JunctionApp.Chrome.cs), so toggling replaces one with the other.</summary>
    private Element BuildSidebar(bool rail)
    {
        // One walk per sidebar build, shared by both shapes of the sidebar and by the keyboard
        // handlers afterwards — see _sidebarRepos for why the order has to be this one.
        var groups = SidebarRepoGroups();
        _sidebarRepos = groups.Select(g => g.Path).ToList();
        var sidebar = rail ? BuildSidebarRail(groups) : BuildSidebarExpanded(groups);
        sidebar.Key = rail ? "sidebar-rail" : "sidebar-expanded";
        // The full height of its part's host, which the body row stretches.
        sidebar.FlexGrow(1);
        return sidebar;
    }

    // ── Expanded (266px) ─────────────────────────────────────────────────

    private Element BuildSidebarExpanded(List<RepoGroup> groups)
    {
        // The rows are a list with a cursor from the keyboard (JunctionApp.SidebarKeys.cs).
        BeginSidebarRows();
        var aside = Flex.Column(gap: 0)
            .Width(266).FlexShrink(0)
            .Background(Nocturne.Bg)
            .BorderColor(Nocturne.Divider).BorderWidth(new Thickness(0, 1, 0, 0));

        // Header: app mark + brand + collapse.
        var header = Flex.Row(gap: 9).AlignItems(AlignItems.Center)
            .Padding(new Thickness(12, 14, 10, 14)).FlexShrink(0);
        header.AddChild(Box.New().Width(22).Height(22).CornerRadius(Nocturne.RadiusRow)
            .Background(Nocturne.Accent800).JustifyContent(JustifyContent.Center).AlignItems(AlignItems.Center)
            .Children(Ui.Icon(Icons.GitFork, 14f, Nocturne.Accent200)));
        header.AddChild(Text.New(Brand).FontSize(15f).FontWeight(FontWeight.Medium).FlexGrow(1));
        header.AddChild(Ui.IconButton(Icons.Sidebar, ToggleSidebar, "Collapse", 28f));
        aside.AddChild(header);

        var scroll = ScrollView.New().FlexGrow(1).Padding(new Thickness(6, 10, 16, 10));
        scroll.Role = AccessibilityRole.List;
        scroll.AccessibleName = SidebarListName;
        scroll.OnPassive(_sidebarKeys ??= OnSidebarKey);

        // Workspaces.
        scroll.AddChild(SectionLabel(Icons.Stack, "Workspaces", null,
            SectionPlus(Icons.Plus, "New workspace", OpenNewWorkspace)));
        if (_settings.Workspaces.Count > 0)
        {
            var workspaces = SidebarGroup(WorkspacesGroupName);
            foreach (var ws in _settings.Workspaces)
                workspaces.AddChild(WorkspaceRow(ws));
            scroll.AddChild(workspaces);
        }

        // Repositories. A repository's linked worktrees are nested under it rather than
        // listed beside it — see JunctionApp.SidebarWorktrees.
        scroll.AddChild(SectionLabel(Icons.Folders, "Repositories", groups.Count.ToString(),
            SectionPlus(Icons.Plus, "Add or clone repository", OpenRepoAddPopover)));
        // Draggable, so the list can be put in the order the digit shortcuts should
        // follow rather than the order the repositories happened to be added in.
        if (groups.Count > 0)
        {
            var repos = SidebarGroup(RepositoriesGroupName(ActiveWorkspace?.Name));
            for (int i = 0; i < groups.Count; i++)
            {
                repos.AddChild(DraggableRepoRow(groups[i].Path, i));
                if (groups[i].Worktrees.Count == 0) continue;
                var worktrees = SidebarGroup(WorktreesGroupName(System.IO.Path.GetFileName(groups[i].Path.TrimEnd('/', '\\'))));
                foreach (var wt in groups[i].Worktrees)
                    worktrees.AddChild(WorktreeChildRow(wt, groups[i].Path));
                worktrees.AddChild(AddWorktreeRow(groups[i].Path));
                repos.AddChild(worktrees);
            }
            scroll.AddChild(repos);
        }
        if (groups.Count > 0)
            scroll.AddChild(RepoDropTail(groups.Count));

        // Co-usage suggestions.
        var suggestions = CoUsageSuggestions();
        if (suggestions.Count > 0)
            scroll.AddChild(CoUsageCard(suggestions));

        aside.AddChild(scroll);
        EndSidebarRows();
        return aside;
    }

    /// <summary>A group of the sidebar's rows, to a reader only: the workspaces, the active workspace's
    /// repositories, a repository's worktrees. Each row is counted within its group: a reader hears
    /// "Repositories in Main grouping" as the focus enters, and "2 of 3" among them, where every row
    /// was one of a flat list of all of them ("1 of 155", plan 17 round 22). A column with no gap, no
    /// box and no focus of its own, so it shows nothing and the keys walk through it.</summary>
    private static Element SidebarGroup(string name)
    {
        var group = Flex.Column(gap: 0);
        group.Role = AccessibilityRole.Group;
        group.AccessibleName = name;
        return group;
    }

    private const string WorkspacesGroupName = "Workspaces";

    // Made once for each name: the sidebar is built on every chrome build.
    private static string RepositoriesGroupName(string? workspace) =>
        workspace is null ? "Repositories" : SidebarGroupName(RepositoriesGroupNames, workspace, "Repositories in ");

    private static string WorktreesGroupName(string repository) =>
        SidebarGroupName(WorktreesGroupNames, repository, "Worktrees of ");

    private static string SidebarGroupName(Dictionary<string, string> names, string of, string prefix)
    {
        if (!names.TryGetValue(of, out var name))
            names[of] = name = prefix + of;
        return name;
    }

    private static readonly Dictionary<string, string> RepositoriesGroupNames = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, string> WorktreesGroupNames = new(StringComparer.Ordinal);

    private Element SectionLabel(string glyph, string text, string? count, Element? action = null)
    {
        var row = Flex.Row(gap: 6).AlignItems(AlignItems.Center)
            .Padding(new Thickness(12, 6, 6, 6));
        row.AddChild(Ui.Icon(glyph, 12f, Nocturne.On(0.42)));
        row.AddChild(Text.New(text.ToUpperInvariant()).FontSize(10f).TextColor(Nocturne.On(0.42)).FlexGrow(1));
        if (count != null)
            row.AddChild(Text.New(count).FontSize(11f).TextColor(Nocturne.On(0.45)));
        if (action != null)
            row.AddChild(action);
        return row;
    }

    /// <summary>A small borderless "+" affordance for a section header. The click
    /// handler receives the button's on-screen box so popovers can anchor to it.</summary>
    private Element SectionPlus(string glyph, string tooltip, Action onClick)
    {
        var b = Box.New()
            .Width(22).Height(22).FlexShrink(0).CornerRadius(Nocturne.RadiusSm)
            .JustifyContent(JustifyContent.Center).AlignItems(AlignItems.Center)
            .Cursor(CursorType.Pointer).Tooltip(tooltip)
            .Children(Ui.Icon(glyph, 14f, Nocturne.On(0.6)));
        b.On<ClickEvent>(e =>
        {
            e.StopPropagation = true;
            // Read the live button's laid-out box so popovers anchor under it.
            var box = e.CurrentTarget.Layout.AbsoluteBorderBox;
            _popoverX = box.X;
            _popoverY = box.Y + box.Height + 4;
            onClick();
        });
        b.HoverBg(Nocturne.Neutral900, Color.Transparent);
        return b;
    }

    private void OpenRepoAddPopover()
    {
        _popover = RepoAddMenuItems();
        MarkDirty();
    }

    private Element WorkspaceRow(WorkspaceData ws)
    {
        var active = ws.Id == _activeWorkspaceId;
        var row = Flex.Row(gap: 9).AlignItems(AlignItems.Center)
            .Padding(new Thickness(7, 8, 7, 8)).CornerRadius(Nocturne.RadiusMd)
            .Cursor(CursorType.Pointer);
        if (active)
            row.Background(Nocturne.Accent900).BorderColor(Nocturne.Accent).BorderWidth(new Thickness(0, 0, 0, 2));

        row.AddChild(Ui.Icon(WorkspaceGlyph(ws.Icon), 15f, Nocturne.Accent300));
        row.AddChild(Text.New(ws.Name).FontSize(13f).FlexGrow(1)
            .OverflowMode(HultUI.Core.Layout.TextOverflow.Ellipsis).MaxLines(1));
        row.AddChild(Text.New(ws.RepoPaths.Count.ToString()).FontSize(11f).TextColor(Nocturne.On(0.45)));

        row.OnClick(_ => SelectWorkspace(ws.Id));
        row.OnPassive<PointerDownEvent>(e => { if (e.Button == 2) SelectWorkspace(ws.Id); });
        row.ContextMenu(() => WorkspaceMenuItems(ws));
        if (!active) row.HoverBg(Nocturne.Neutral900, Color.Transparent);
        SidebarRow(row, SidebarRowKind.Workspace, ws.Id, ws.Name, active);
        return row;
    }

    private Element RepoRow(string path)
    {
        var active = PathEquals(path, _activeRepoPath);
        var name = System.IO.Path.GetFileName(path.TrimEnd('/', '\\'));
        var sum = SummaryFor(path);
        var (tileBg, tileFg) = RepoTile(path);

        var row = Flex.Row(gap: 9).AlignItems(AlignItems.Center)
            .Padding(new Thickness(7, 8, 7, 8)).CornerRadius(Nocturne.RadiusMd)
            .Cursor(CursorType.Pointer).Tooltip(path);
        if (active)
            row.Background(Nocturne.Accent900).BorderColor(Nocturne.Accent).BorderWidth(new Thickness(0, 0, 0, 2));

        row.AddChild(Ui.InitialTile(name, tileBg, tileFg, 24f, 11f));

        var text = Flex.Column(gap: 0).FlexGrow(1).FlexShrink(1);
        var nameRow = Flex.Row(gap: 6).AlignItems(AlignItems.Center);
        nameRow.AddChild(Text.New(name).FontSize(13f).FontWeight(FontWeight.Medium).FlexShrink(1)
            .OverflowMode(HultUI.Core.Layout.TextOverflow.Ellipsis).MaxLines(1));
        // The GitLab mark rides after the name, not the description: the name line is the
        // one that survives a narrow sidebar with its meaning intact.
        if (GitLabMarkFor(path) is { } mark) nameRow.AddChild(mark);
        text.AddChild(nameRow);
        text.AddChild(Text.New(RepoSubtitle(path)).FontSize(10.5f).TextColor(Nocturne.On(0.45))
            .OverflowMode(HultUI.Core.Layout.TextOverflow.Ellipsis).MaxLines(1));
        row.AddChild(text);

        var status = Flex.Row(gap: 6).AlignItems(AlignItems.Center).FlexShrink(0);
        // A half-finished merge or rebase takes the dot's place rather than sitting beside
        // it. The dot means "there is work here"; an unfinished operation means "git is
        // waiting on you", and a repository in that state read as ordinary dirt — which is
        // the whole reason a conflicted pull could sit unnoticed in another workspace.
        // Keyed: a repository entering or leaving an operation swaps a 7px dot for a chip
        // at the same position, which is the shape of change the reconciler must make by
        // identity rather than patch in place.
        if (sum.InSequencer)
        {
            var badge = SequencerBadge(sum);
            badge.Key = "seq";
            status.AddChild(badge);
        }
        else if (sum.Dirty > 0)
        {
            var dot = Box.New().Width(7).Height(7).CornerRadius(3.5f).Background(Nocturne.Accent)
                .Tooltip("Uncommitted changes");
            dot.Key = "dirty";
            status.AddChild(dot);
        }
        status.AddChild(AheadBehind(sum.Ahead, sum.Behind));
        row.AddChild(status);

        row.OnClick(_ => SelectRepo(path));
        row.OnPassive<PointerDownEvent>(e => { if (e.Button == 2) SelectRepo(path); });
        row.ContextMenu(() => RepoMenuItems(path));
        if (!active) row.HoverBg(Nocturne.Neutral900, Color.Transparent);
        SidebarRow(row, SidebarRowKind.Repo, path, name, active);
        return row;
    }

    private Element AheadBehind(int ahead, int behind)
    {
        var row = Flex.Row(gap: 6).AlignItems(AlignItems.Center);
        row.AddChild(Flex.Row(gap: 1).AlignItems(AlignItems.Center).Children(
            Ui.Icon(Icons.ArrowUp, 9f, Nocturne.On(0.55)),
            Text.New(ahead.ToString()).FontSize(10f).TextColor(Nocturne.On(0.55))));
        row.AddChild(Flex.Row(gap: 1).AlignItems(AlignItems.Center).Children(
            Ui.Icon(Icons.ArrowDown, 9f, Nocturne.On(0.55)),
            Text.New(behind.ToString()).FontSize(10f).TextColor(Nocturne.On(0.55))));
        return row;
    }

    private Element CoUsageCard(List<string> suggestions)
    {
        var activeName = HasActiveRepo
            ? System.IO.Path.GetFileName(_activeRepoPath.TrimEnd('/', '\\')) : "";

        var card = Flex.Column(gap: 0)
            .Padding(new Thickness(11))
            .BorderColor(Nocturne.Divider).BorderWidth(1f)
            .CornerRadius(Nocturne.RadiusMd)
            .Background(Nocturne.Alpha(Nocturne.Accent, 0.05));

        var head = Flex.Row(gap: 6).AlignItems(AlignItems.Center).Padding(new Thickness(0, 0, 8, 0));
        head.AddChild(Ui.Icon(Icons.Sparkle, 12f, Nocturne.Accent300));
        head.AddChild(Text.New($"Often opened with {activeName}").FontSize(10.5f).TextColor(Nocturne.Accent300));
        card.AddChild(head);

        foreach (var path in suggestions)
        {
            var name = System.IO.Path.GetFileName(path.TrimEnd('/', '\\'));
            var (bg, fg) = RepoTile(path);
            var tip = $"Add {name} to this workspace";
            var row = Flex.Row(gap: 8).AlignItems(AlignItems.Center)
                .Padding(new Thickness(5, 6, 5, 6)).CornerRadius(Nocturne.RadiusRow)
                .Cursor(CursorType.Pointer).Tooltip(tip);
            row.AddChild(Ui.InitialTile(name, bg, fg, 18f, 9f));
            row.AddChild(Text.New(name).FontSize(12f).FlexGrow(1));
            row.AddChild(Ui.Icon(Icons.Plus, 11f, Nocturne.On(0.5)));
            row.OnClick(_ => AddRepoToActiveWorkspace(path));
            row.HoverBg(Nocturne.Neutral900, Color.Transparent);
            SidebarRow(row, SidebarRowKind.Suggestion, path, tip, null);
            card.AddChild(row);
        }

        // Small top margin via a spacer row.
        return Flex.Column(gap: 0).Padding(new Thickness(18, 0, 0, 0)).Children(card);
    }

    // ── Collapsed rail (58px) ────────────────────────────────────────────

    private Element BuildSidebarRail(List<RepoGroup> groups)
    {
        var rail = Flex.Column(gap: 6)
            .Width(58).FlexShrink(0).AlignItems(AlignItems.Center)
            .Padding(new Thickness(12, 0, 12, 0))
            .Background(Nocturne.Bg)
            .BorderColor(Nocturne.Divider).BorderWidth(new Thickness(0, 1, 0, 0));

        rail.AddChild(Ui.IconButton(Icons.Sidebar, ToggleSidebar, "Expand", 32f));
        rail.AddChild(Box.New().Width(24).Height(1).Background(Nocturne.Divider));

        foreach (var group in groups)
        {
            var path = group.Path;
            // The rail has no room for a nested list, so a repository whose *worktree* is
            // the active one still reads as active: the tile stands for the repository, and
            // one of its checkouts is what the window is showing. The tooltip names which.
            var activeChild = group.Worktrees.FirstOrDefault(w => PathEquals(w.Path, _activeRepoPath));
            var active = PathEquals(path, _activeRepoPath) || activeChild != null;
            var name = System.IO.Path.GetFileName(path.TrimEnd('/', '\\'));
            var (bg, fg) = RepoTile(path);
            // The rail has room for a 34px square and nothing else, so an unfinished merge
            // shows as the tile's border rather than as a chip — the one property that can
            // change without moving the letter it frames.
            var sum = SummaryFor(path);
            var tooltip = activeChild != null ? $"{name} · {activeChild.RefLabel}" : name;
            if (sum.InSequencer) tooltip = $"{name} · {SequencerSummary(sum)}";
            var tile = Box.New()
                .Width(34).Height(34).FlexShrink(0).CornerRadius(Nocturne.RadiusMd)
                .Background(active ? Nocturne.Accent800 : Nocturne.Neutral900)
                .BorderColor(sum.InSequencer ? Nocturne.DangerIcon
                    : active ? Nocturne.Accent : Nocturne.Divider).BorderWidth(1f)
                .JustifyContent(JustifyContent.Center).AlignItems(AlignItems.Center)
                .Cursor(CursorType.Pointer)
                .Tooltip(tooltip)
                .Children(Text.New(string.IsNullOrEmpty(name) ? "?" : char.ToUpperInvariant(name[0]).ToString())
                    .FontSize(12f).FontWeight(FontWeight.SemiBold).TextColor(fg));
            // Both colours and the tooltip change with the active flag, so the two states
            // are different rows to the reconciler rather than one patched in place.
            tile.Key = "rail:" + path + (active ? "#a" : "") + (sum.InSequencer ? "#c" : "");
            // Clicking the tile goes to the repository itself; the checkouts need the
            // expanded sidebar, where they have rows of their own.
            tile.OnClick(_ => SelectRepo(path));
            rail.AddChild(tile);
        }

        return rail;
    }

    // ── Helpers ──────────────────────────────────────────────────────────

    private void AddRepoToActiveWorkspace(string path)
    {
        var ws = ActiveWorkspace;
        if (ws == null) return;
        if (!ws.RepoPaths.Any(p => PathEquals(p, path)))
            ws.RepoPaths.Add(path);
        Persist();
        SelectRepo(path);
        var name = System.IO.Path.GetFileName(path.TrimEnd('/', '\\'));
        Flash($"Added {name} to {ws.Name}");
    }

    private static string RepoSubtitle(string path)
    {
        var dir = System.IO.Path.GetDirectoryName(path.TrimEnd('/', '\\'));
        return string.IsNullOrEmpty(dir) ? path : dir;
    }

    internal static string WorkspaceGlyph(string icon) => icon switch
    {
        "browsers" => Icons.Browsers,
        "shapes" => Icons.Shapes,
        "rocket-launch" => Icons.RocketLaunch,
        "package" => Icons.Package,
        "cube" => Icons.Cube,
        "database" => Icons.Database,
        "cloud" => Icons.Cloud,
        "flask" => Icons.Flask,
        "tree-structure" => Icons.TreeStructure,
        "git-fork" => Icons.GitFork,
        "lightning" => Icons.Lightning,
        "palette" => Icons.Palette,
        "wrench" => Icons.Wrench,
        "bug" => Icons.Bug,
        "squares-four" => Icons.SquaresFour,
        "stack" => Icons.Stack,
        _ => Icons.Stack,
    };
}
