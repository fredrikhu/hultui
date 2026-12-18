using HultUI.Core.Accessibility;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Primitives;

namespace Junction;

/// <summary>
/// The sidebar from the keyboard: its rows are a list with a cursor.
///
/// <para>The rows (workspaces, repositories, their worktrees, the "New worktree" rows and the
/// suggestions under them) are focusable, and the one the cursor is on is the sidebar's one Tab
/// stop (a roving tab index: the others are -1). Up, Down, Home, End, PageUp and PageDown move the
/// focus, and so the cursor, from row to row; Enter and Space click the row; the Menu key and
/// Shift+F10 open the row's own menu, as a right-click does (the window opens the focused element's
/// menu under it). A reader hears each move as a focus event on the row, by its name, in a list
/// named "Workspaces and repositories". The sidebar never takes the focus itself: Tab, Shift+Tab or
/// a click on a row puts it there, and the view's list takes it whenever nothing holds it
/// (OnAfterBuild), as before.</para>
///
/// <para>A move builds nothing: it focuses the next row on screen and moves the Tab stop with it.
/// The rows say what they are only in the build (<see cref="_sidebarRowIds"/>, in the order the
/// rows stand), and a build reads the cursor back from the focus, so a click on a row, which
/// focuses it, moves the cursor too. A build that makes the focused row again (a worktree row
/// turning active changes its key) takes the focus from it; the sidebar gives it to the row in
/// the cursor's place once the build is done (<see cref="SidebarAfterBuild"/>).</para>
/// </summary>
public partial class JunctionApp
{
    private enum SidebarRowKind : byte { Workspace, Repo, Worktree, AddWorktree, Suggestion }

    /// <summary>What a sidebar row is: a workspace by its id, the others by their path (an
    /// "New worktree" row by its repository's).</summary>
    private readonly record struct SidebarRowId(SidebarRowKind Kind, string Id);

    /// <summary>The name the sidebar's list has to a reader.</summary>
    private const string SidebarListName = "Workspaces and repositories";

    /// <summary>The rows of the last sidebar build, in the order they stand (the order of the
    /// focusable elements in its scroll view).</summary>
    private readonly List<SidebarRowId> _sidebarRowIds = [];

    /// <summary>The row elements of the build under way, for the Tab stop at its end.</summary>
    private readonly List<Element> _sidebarBuiltRows = [];

    /// <summary>The rows on screen, for a key; empty between keys.</summary>
    private readonly List<Element> _sidebarLiveRows = [];

    /// <summary>The row the cursor is on, the sidebar's Tab stop; null for the active row. Its
    /// place among the rows of the last build: <see cref="_sidebarCursorIndex"/>.</summary>
    private SidebarRowId? _sidebarCursor;
    private int _sidebarCursorIndex = -1;

    /// <summary>The active repository at the last sidebar build: when it moves while the sidebar
    /// does not hold the focus (Alt+↓, the palette), the cursor goes back to the active row.</summary>
    private string _sidebarCursorBeside = "";

    /// <summary>The active rows of the build under way: a repository's or a worktree's, and the
    /// workspace's.</summary>
    private int _sidebarActiveRow = -1, _sidebarActiveWorkspaceRow = -1;

    /// <summary>The sidebar held the focus as its last build began.</summary>
    private bool _sidebarRefocus;

    private Action<KeyDownEvent>? _sidebarKeys;

    /// <summary>Before the expanded sidebar's rows are made: the cursor read back from the focus,
    /// and the last build's rows forgotten.</summary>
    private void BeginSidebarRows()
    {
        _sidebarRefocus = false;
        int focused = -1;
        if (_window.FocusedElement is { } element && LiveSidebarScroll() is { } scroll)
        {
            focused = LiveSidebarRows(scroll).IndexOf(element);
            if (_sidebarLiveRows.Count != _sidebarRowIds.Count) focused = -1;
            _sidebarLiveRows.Clear();
        }
        if (focused >= 0)
        {
            _sidebarCursor = _sidebarRowIds[focused];
            _sidebarCursorIndex = focused;
            _sidebarRefocus = true;
        }
        else if (!PathEquals(_sidebarCursorBeside, _activeRepoPath))
        {
            _sidebarCursor = null;
        }
        _sidebarCursorBeside = _activeRepoPath;
        _sidebarRowIds.Clear();
        _sidebarBuiltRows.Clear();
        _sidebarActiveRow = _sidebarActiveWorkspaceRow = -1;
    }

    /// <summary>A sidebar row, as the build makes it: focusable, out of the Tab order until the
    /// build's end picks the cursor's, ringed while it has the keyboard, and named to a reader. A
    /// row that can be the active one (a workspace, a repository, a worktree) is a list item, which
    /// says "active" after its name while it is; a row that only acts (a "New worktree" row, a
    /// suggestion) is a button. Active is not selected: the keys move the focus, not a selection,
    /// and a selected active row had Narrator say "selected" on it and NVDA "not selected" on every
    /// other row (plan 17 round 22).</summary>
    private void SidebarRow(Element row, SidebarRowKind kind, string id, string name, bool? active)
    {
        row.IsFocusable = true;
        row.TabIndex = -1;
        row.ShowsFocusVisual = true;
        row.Role = active is null ? AccessibilityRole.Button : AccessibilityRole.ListItem;
        row.AccessibleName = active == true ? ActiveRowName(name) : name;
        if (active == true)
        {
            if (kind == SidebarRowKind.Workspace) _sidebarActiveWorkspaceRow = _sidebarRowIds.Count;
            else _sidebarActiveRow = _sidebarRowIds.Count;
        }
        _sidebarRowIds.Add(new SidebarRowId(kind, id));
        _sidebarBuiltRows.Add(row);
    }

    /// <summary>The active row's name ("Junction, active"), made once for each name: the sidebar is
    /// built on every chrome build.</summary>
    private static string ActiveRowName(string name)
    {
        if (!ActiveRowNames.TryGetValue(name, out var named))
            ActiveRowNames[name] = named = name + ", active";
        return named;
    }

    private static readonly Dictionary<string, string> ActiveRowNames = new(StringComparer.Ordinal);

    /// <summary>After the expanded sidebar's rows are made: the cursor's row is the Tab stop. The
    /// cursor's row when it is still there; the row now in its place when it went (removed from
    /// the workspace); the active repository's or worktree's otherwise, else the workspace's, else
    /// the first.</summary>
    private void EndSidebarRows()
    {
        int count = _sidebarRowIds.Count, at = -1;
        if (_sidebarCursor is { } cursor)
        {
            at = _sidebarRowIds.IndexOf(cursor);
            if (at < 0 && _sidebarCursorIndex >= 0) at = Math.Min(_sidebarCursorIndex, count - 1);
        }
        if (at < 0) at = _sidebarActiveRow >= 0 ? _sidebarActiveRow : _sidebarActiveWorkspaceRow >= 0 ? _sidebarActiveWorkspaceRow : count > 0 ? 0 : -1;
        if (at >= 0)
        {
            _sidebarBuiltRows[at].TabIndex = 0;
            _sidebarCursor = _sidebarRowIds[at];
        }
        else _sidebarCursor = null;
        _sidebarCursorIndex = at;
        _sidebarBuiltRows.Clear();
    }

    /// <summary>After a build of the expanded sidebar (and from the app's OnAfterBuild, before its
    /// view's list may take the focus): the sidebar held the focus as the build began, and the build
    /// took it with the row it made again, so the row in the cursor's place takes it.</summary>
    private void SidebarAfterBuild()
    {
        if (!_sidebarRefocus) return;
        _sidebarRefocus = false;
        if (_window.FocusedElement is not null || AppOverlayOpen || LiveSidebarScroll() is not { } scroll) return;
        var rows = LiveSidebarRows(scroll);
        if (rows.Count == _sidebarRowIds.Count && _sidebarCursorIndex >= 0 && _sidebarCursorIndex < rows.Count)
            rows[_sidebarCursorIndex].Focus();
        rows.Clear();
    }

    /// <summary>The keys of a focused sidebar row, heard on the sidebar's scroll view. Passive: the
    /// keys it does not act on go on to the app's handler, as they did, and draw what they drew; the
    /// ones it acts on mark what they change.</summary>
    private void OnSidebarKey(KeyDownEvent e)
    {
        if (e.Handled || e.CurrentTarget is not ScrollViewElement scroll || e.Target is not { } target) return;
        // Under a panel or a dialog of the app's own the keys are its own (HandleKeyDown), and a
        // row's menu would open over it for a row behind it.
        if (AppOverlayOpen)
        {
            if (IsContextMenuKey(e)) e.StopPropagation = true;
            return;
        }
        var rows = LiveSidebarRows(scroll);
        try
        {
            int at = rows.IndexOf(target);
            if (at < 0) return;
            // Tab reaches the focused element before the window moves the focus: the row it leaves
            // from is the Tab stop, so Tab goes on from it and Shift+Tab back from it (a row a click
            // focused is still out of the order until a build reads the cursor back).
            if (e.Key == KeyCode.Tab)
            {
                for (int i = 0; i < rows.Count; i++) rows[i].TabIndex = i == at ? 0 : -1;
                SetSidebarCursor(at);
                return;
            }
            if ((e.Modifiers & (KeyModifiers.Ctrl | KeyModifiers.Alt | KeyModifiers.Super | KeyModifiers.Shift)) != 0) return;

            int to;
            switch (e.Key)
            {
                case KeyCode.Up: to = Math.Max(at - 1, 0); break;
                case KeyCode.Down: to = Math.Min(at + 1, rows.Count - 1); break;
                case KeyCode.Home: to = 0; break;
                case KeyCode.End: to = rows.Count - 1; break;
                case KeyCode.PageUp: to = PageFrom(scroll, rows, at, -1); break;
                case KeyCode.PageDown: to = PageFrom(scroll, rows, at, 1); break;
                case KeyCode.Enter or KeyCode.NumpadEnter or KeyCode.Space:
                {
                    // What a click on the row does, on the row on screen: its handler is the latest
                    // build's.
                    var box = rows[at].WindowBorderBox;
                    EventDispatcher.DispatchDirect(new ClickEvent { Position = new Point(box.X + box.Width / 2, box.Y + box.Height / 2) }, rows[at]);
                    rows[at].MarkPaintDirty();
                    to = -1;
                    break;
                }
                // The rows do not fold: Left and Right are the sidebar's, and do nothing, rather than
                // folding a tree in the view beside it.
                case KeyCode.Left or KeyCode.Right: to = -1; break;
                default: return;
            }
            e.Handled = true;
            e.StopPropagation = true;
            if (to < 0 || to == at) return;

            rows[at].TabIndex = -1;
            rows[to].TabIndex = 0;
            rows[to].Focus();
            scroll.ScrollIntoView(rows[to]);
            SetSidebarCursor(to);
            // The rings: the one going and the one coming.
            rows[at].MarkPaintDirty();
            rows[to].MarkPaintDirty();
        }
        finally { rows.Clear(); }
    }

    private void SetSidebarCursor(int index)
    {
        if (index >= _sidebarRowIds.Count) return;
        _sidebarCursor = _sidebarRowIds[index];
        _sidebarCursorIndex = index;
    }

    /// <summary>Where PageUp (<paramref name="way"/> -1) or PageDown (1) lands from row
    /// <paramref name="at"/>: the furthest row that way still in one viewport's height with it.</summary>
    private static int PageFrom(ScrollViewElement scroll, List<Element> rows, int at, int way)
    {
        float page = scroll.WindowContentBox.Height;
        var from = rows[at].WindowBorderBox;
        int to = at;
        for (int i = at + way; i >= 0 && i < rows.Count; i += way)
        {
            var box = rows[i].WindowBorderBox;
            float span = way > 0 ? box.Bottom - from.Y : from.Bottom - box.Y;
            if (span > page) break;
            to = i;
        }
        return to == at ? Math.Clamp(at + way, 0, rows.Count - 1) : to;
    }

    private bool IsContextMenuKey(KeyDownEvent e)
    {
        var keys = _window.ContextMenuKeys;
        for (int i = 0; i < keys.Count; i++)
            if (keys[i].Matches(e)) return true;
        return false;
    }

    /// <summary>The expanded sidebar's scroll view on screen: the second child of the part's root
    /// (the header is the first). Null while the rail shows, before the first build, and while the
    /// part's host is not in the window (its first build).</summary>
    private ScrollViewElement? LiveSidebarScroll()
    {
        if (_sidebarCollapsed || _sidebarExpandedPart?.Mount() is not { Parent: not null } host) return null;
        return host.Children is [{ Children: [_, ScrollViewElement scroll, ..] }] ? scroll : null;
    }

    /// <summary>The rows on screen, in order: the focusable elements in the sidebar's scroll view
    /// (nothing else in it takes the focus), not looking inside them. In
    /// <see cref="_sidebarLiveRows"/>, which the caller clears.</summary>
    private List<Element> LiveSidebarRows(ScrollViewElement scroll)
    {
        _sidebarLiveRows.Clear();
        CollectSidebarRows(scroll, _sidebarLiveRows);
        return _sidebarLiveRows;
    }

    private static void CollectSidebarRows(Element element, List<Element> rows)
    {
        var children = element.Children;
        for (int i = 0; i < children.Count; i++)
        {
            var child = children[i];
            if (child.IsFocusable) rows.Add(child);
            else CollectSidebarRows(child, rows);
        }
    }
}
