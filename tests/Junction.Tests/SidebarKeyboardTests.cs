using System.Reflection;
using HultUI.Core.Accessibility;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Headless;
using Xunit;

namespace Junction.Tests;

/// <summary>
/// The sidebar from the keyboard (plan 17 round 21, question 90 (a)). Its rows had menus by
/// right-click only: a plain scroll view with no cursor, so the Menu key and Shift+F10 had no row to
/// open. Now its rows are a list with a cursor: one Tab stop (the cursor's row, the active one until
/// it moves), ↑ ↓ Home End PageUp PageDown to move, Enter or Space to do what a click does, the Menu
/// key and Shift+F10 for the row's right-click menu, and a reader hears each move on the row. The
/// sidebar never takes the focus itself: the view's list does, as it did, whenever nothing holds it.
/// </summary>
[Collection("JunctionDiff")]
public class SidebarKeyboardTests
{
    private const BindingFlags Priv = BindingFlags.NonPublic | BindingFlags.Instance;
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(30);

    /// <summary>Tab and Shift+Tab stop once in the sidebar, on the active repository's row, after the
    /// sidebar's own button and before the toolbar, and go round the same ring both ways: sidebar,
    /// toolbar, the view's list, the diff.</summary>
    [Fact]
    public void TabAndShiftTab_StopOnceInTheSidebar_OnTheActiveRepository()
    {
        Hosted((session, app, f) =>
        {
            f.A.Write("changed.txt", "a change\n");
            Invoke(app, "RefreshAll");
            session.Window.PressKey(KeyCode.Digit4);
            session.PumpUntil(() => RowMenuKeyTests.List(session, "ChangeListItem") is { } l && ReferenceEquals(Focused(session), l)
                && RowMenuKeyTests.List(session, "DiffRow") is not null, Wait);
            DiffScrollTests.Quiet(session, app);
            var list = Focused(session)!;

            var forward = Ring(session, list, shift: false);
            var back = Ring(session, list, shift: true);
            var sidebar = forward.Where(e => Rows(app).Contains(e)).ToList();
            Assert.Equal([Row(app, f.NameA)], sidebar);
            Assert.Equal(forward.AsEnumerable().Reverse().Skip(1).Append(list), back);

            int row = forward.IndexOf(sidebar[0]);
            Assert.IsType<ButtonElement>(forward[row - 1]);   // the sidebar's own button, before it
            var after = forward.Skip(row).Concat(forward.Take(row)).ToList();
            int view = after.IndexOf(list), diff = after.IndexOf(RowMenuKeyTests.List(session, "DiffRow")!);
            Assert.True(0 < view && view < diff, "the ring from the sidebar does not reach the view's list and then the diff");
        });
    }

    /// <summary>The arrows, Home, End and the page keys move the focus from row to row and the Tab stop
    /// with it, build nothing, and leave the view's list where it was: they are the sidebar's.</summary>
    [Fact]
    public void TheArrowsHomeEndAndPageKeys_WalkTheRows_AndBuildNothing()
    {
        Hosted((session, app, f) =>
        {
            var history = RowMenuKeyTests.List(session, "GitCommit")!;
            int selected = RowMenuKeyTests.Get<int>(history, "SelectedIndex");
            EnterSidebar(session, app, f.NameA);
            int builds = app.Builds;

            string[] order = ["One", "Two", f.NameA, "side", "New worktree", f.NameB, f.NameC];
            Assert.Equal(order, Rows(app).Select(r => Shown(r.AccessibleName)));
            Step(KeyCode.Down, "side");
            Step(KeyCode.Down, "New worktree");
            Step(KeyCode.Down, f.NameB);
            Step(KeyCode.Down, f.NameC);
            Step(KeyCode.Down, f.NameC);   // the end
            Step(KeyCode.Up, f.NameB);
            Step(KeyCode.Home, "One");
            Step(KeyCode.Up, "One");       // the start
            Step(KeyCode.End, f.NameC);
            Step(KeyCode.PageUp, "One");   // every row fits in a page
            Step(KeyCode.PageDown, f.NameC);
            Step(KeyCode.Left, f.NameC);   // the rows do not fold: nothing moves, in the view either
            Step(KeyCode.Right, f.NameC);

            Assert.Equal(builds, app.Builds);
            Assert.Equal(selected, RowMenuKeyTests.Get<int>(history, "SelectedIndex"));

            void Step(KeyCode key, string row)
            {
                Press(session, key);
                var focused = Focused(session)!;
                Assert.Equal(row, Shown(focused.AccessibleName));
                Assert.Same(Row(app, row), focused);
                Assert.All(Rows(app), r => Assert.Equal(ReferenceEquals(r, focused) ? 0 : -1, r.TabIndex));
            }
        });
    }

    /// <summary>Enter on a repository's row opens it, Space on a workspace's opens that, as a click
    /// does; the focus stays on the row, and the view's list does not take it.</summary>
    [Fact]
    public void EnterAndSpace_DoWhatAClickDoes_AndTheFocusStaysOnTheRow()
    {
        Hosted((session, app, f) =>
        {
            EnterSidebar(session, app, f.NameA);
            Press(session, KeyCode.Down, 3);
            Press(session, KeyCode.Enter);
            DiffScrollTests.Quiet(session, app);
            Assert.Equal(f.B.Path, Field<string>(app, "_activeRepoPath"));
            Assert.Same(Row(app, f.NameB), Focused(session));
            Assert.Equal(f.NameB + ", active", Row(app, f.NameB).AccessibleName);

            Press(session, KeyCode.Home);
            Press(session, KeyCode.Down);
            Press(session, KeyCode.Space);
            DiffScrollTests.Quiet(session, app);
            Assert.Equal("w2", Field<string>(app, "_activeWorkspaceId"));
            Assert.Same(Row(app, "Two"), Focused(session));
            Assert.Equal(0, Row(app, "Two").TabIndex);
        });
    }

    /// <summary>A worktree's row is made again as it turns active (its key says so), which takes the
    /// focus with the old row: the new row takes it back, and is the Tab stop.</summary>
    [Fact]
    public void EnterOnAWorktreeRow_OpensIt_AndItsNewRowKeepsTheFocus()
    {
        Hosted((session, app, f) =>
        {
            EnterSidebar(session, app, f.NameA);
            Press(session, KeyCode.Down);
            var before = Focused(session)!;
            Assert.Equal("side", before.AccessibleName);

            Press(session, KeyCode.Enter);
            DiffScrollTests.Quiet(session, app);
            Assert.Equal(f.Linked, Field<string>(app, "_activeRepoPath"), ignoreCase: OperatingSystem.IsWindows());
            var row = Row(app, "side");
            Assert.NotSame(before, row);
            Assert.Same(row, Focused(session));
            Assert.True(session.Window.Window.IsInTree(row));
            Assert.Equal(0, row.TabIndex);
        });
    }

    /// <summary>The Menu key and Shift+F10 open the cursor's row's menu, the one a right-click on the
    /// row opens, under the row, on its first item; the focus stays on the row through Escape.</summary>
    [Theory]
    [InlineData(KeyCode.F10, KeyModifiers.Shift, "repo")]
    [InlineData(KeyCode.Menu, KeyModifiers.None, "repo")]
    [InlineData(KeyCode.F10, KeyModifiers.Shift, "workspace")]
    [InlineData(KeyCode.Menu, KeyModifiers.None, "workspace")]
    [InlineData(KeyCode.F10, KeyModifiers.Shift, "worktree")]
    public void TheMenuKeys_OpenTheCursorRowsMenu_AsARightClickOnItDoes(KeyCode key, KeyModifiers modifiers, string kind)
    {
        Hosted((session, app, f) =>
        {
            EnterSidebar(session, app, f.NameA);
            string name = kind switch { "repo" => f.NameB, "workspace" => "Two", _ => "side" };
            if (kind == "workspace") Press(session, KeyCode.Home);
            Press(session, KeyCode.Down, kind == "repo" ? 3 : 1);
            var row = Row(app, name);
            Assert.Same(row, Focused(session));

            session.Window.PressKey(key, modifiers);
            session.PumpFrames(2);
            var menu = RowMenuKeyTests.Menu(session) ?? throw new Xunit.Sdk.XunitException("the keys opened no menu");
            var labels = Labels(menu);
            Assert.Equal(row.WindowBorderBox.X, menu.WindowBorderBox.X, 0.5f);
            Assert.Equal(row.WindowBorderBox.Bottom, menu.WindowBorderBox.Y, 0.5f);
            Assert.Equal(0, (int)menu.GetType().GetProperty("HoveredIndex")!.GetValue(menu)!);
            Assert.Same(row, Focused(session));
            session.Window.PressKey(KeyCode.Escape);
            session.PumpFrames(2);
            Assert.Null(RowMenuKeyTests.Menu(session));
            Assert.Same(row, Focused(session));

            Assert.Equal(RightClickLabels(session, row), labels);
        });
    }

    /// <summary>A row with no menu of its own ("New worktree") opens nothing, as a right-click on it
    /// opens nothing.</summary>
    [Fact]
    public void TheMenuKeys_OnARowWithNoMenu_OpenNothing()
    {
        Hosted((session, app, f) =>
        {
            EnterSidebar(session, app, f.NameA);
            Press(session, KeyCode.Down, 2);
            Assert.Equal("New worktree", Focused(session)!.AccessibleName);
            session.Window.PressKey(KeyCode.F10, KeyModifiers.Shift);
            session.PumpFrames(2);
            Assert.Null(RowMenuKeyTests.Menu(session));
            Assert.Equal("New worktree", Focused(session)!.AccessibleName);
        });
    }

    /// <summary>Under a panel of the app's own the keys are the panel's: a focused row opens no menu
    /// for a row behind it, and the arrows do not walk the rows. Once the panel closes they do.</summary>
    [Theory]
    [InlineData(KeyCode.F10, KeyModifiers.Shift)]
    [InlineData(KeyCode.Menu, KeyModifiers.None)]
    public void UnderAPanel_TheKeysOpenNoRowMenu_AndWalkNoRow(KeyCode key, KeyModifiers modifiers)
    {
        Hosted((session, app, f) =>
        {
            EnterSidebar(session, app, f.NameA);
            var row = Focused(session)!;
            Invoke(app, "OpenRemotes");
            DiffScrollTests.Quiet(session, app);
            Assert.Same(row, Focused(session));

            session.Window.PressKey(key, modifiers);
            session.PumpFrames(2);
            Assert.Null(RowMenuKeyTests.Menu(session));
            Press(session, KeyCode.Down);
            Assert.Same(row, Focused(session));

            session.Window.PressKey(KeyCode.Escape);   // closes the panel
            DiffScrollTests.Quiet(session, app);
            Assert.Same(row, Focused(session));
            session.Window.PressKey(key, modifiers);
            session.PumpFrames(2);
            Assert.NotNull(RowMenuKeyTests.Menu(session));
        });
    }

    /// <summary>The view's list takes the focus as the app starts and on a repository switch made
    /// elsewhere (Alt+↓ from the list, or with nothing focused); a build never puts it in the
    /// sidebar.</summary>
    [Fact]
    public void TheViewsList_TakesTheFocusOnStartAndOnARepositorySwitch_TheSidebarNever()
    {
        Hosted((session, app, f) =>
        {
            Assert.Same(RowMenuKeyTests.List(session, "GitCommit"), Focused(session));

            session.Window.PressKey(KeyCode.Down, KeyModifiers.Alt);
            Settle(session, app, f.B.Path);
            Assert.Same(RowMenuKeyTests.List(session, "GitCommit"), Focused(session));

            session.Window.Window.ClearFocus();
            session.Window.PressKey(KeyCode.Down, KeyModifiers.Alt);
            Settle(session, app, f.C.Path);
            Assert.Same(RowMenuKeyTests.List(session, "GitCommit"), Focused(session));

            session.Window.Window.ClearFocus();
            Invoke(app, "Rerender");
            DiffScrollTests.Quiet(session, app);
            Assert.Same(RowMenuKeyTests.List(session, "GitCommit"), Focused(session));
            Assert.DoesNotContain(Focused(session)!, Rows(app));
        });
    }

    /// <summary>With a row focused the app's own keys still work: the view keys, the palette, the
    /// repository keys.</summary>
    [Fact]
    public void TheAppsKeys_StillWork_WithTheFocusInTheSidebar()
    {
        Hosted((session, app, f) =>
        {
            EnterSidebar(session, app, f.NameA);
            var row = Focused(session)!;

            session.Window.PressKey(KeyCode.Digit5);
            DiffScrollTests.Quiet(session, app);
            Assert.Equal(JunctionView.Branches, app.View);
            Assert.Same(row, Focused(session));

            session.Window.PressKey(KeyCode.K, KeyModifiers.Ctrl);
            session.PumpFrames(3);
            Assert.True((bool)typeof(JunctionApp).GetProperty("PaletteOpen", Priv)!.GetValue(app)!);
            session.Window.PressKey(KeyCode.Escape);
            session.PumpFrames(3);
            Assert.False((bool)typeof(JunctionApp).GetProperty("PaletteOpen", Priv)!.GetValue(app)!);
            Assert.Same(row, Focused(session));

            session.Window.PressKey(KeyCode.Down, KeyModifiers.Alt);
            Settle(session, app, f.B.Path);
        });
    }

    /// <summary>A click focuses the row it is on, with no build when the row is the active one's: a Tab
    /// from it goes on from that row, and a Shift+Tab comes back to it.</summary>
    [Fact]
    public void ATabFromARowAClickFocused_GoesOnFromThatRow()
    {
        Hosted((session, app, f) =>
        {
            EnterSidebar(session, app, f.NameA);
            var next = Ring(session, Row(app, f.NameA), shift: false)[0];
            Press(session, KeyCode.Down, 3);   // the cursor on another repository's row
            Assert.Same(Row(app, f.NameB), Focused(session));

            int builds = app.Builds;
            session.Window.Click(Row(app, f.NameA));
            session.PumpFrames(3);
            Assert.Equal(builds, app.Builds);
            Assert.Same(Row(app, f.NameA), Focused(session));

            Press(session, KeyCode.Tab);
            Assert.Same(next, Focused(session));
            Press(session, KeyCode.Tab, shift: true);
            Assert.Same(Row(app, f.NameA), Focused(session));
        });
    }

    /// <summary>The cursor's row taken out of the workspace from its menu: the row now in its place
    /// takes the focus, and the sidebar keeps it.</summary>
    [Fact]
    public void TheCursorsRowRemoved_TheRowInItsPlaceTakesTheFocus()
    {
        Hosted((session, app, f) =>
        {
            EnterSidebar(session, app, f.NameA);
            Press(session, KeyCode.End);
            Assert.Same(Row(app, f.NameC), Focused(session));
            typeof(JunctionApp).GetMethod("ToggleRepoInWorkspace", Priv)!.Invoke(app, [f.C.Path, "w1"]);
            DiffScrollTests.Quiet(session, app);
            Assert.DoesNotContain(f.NameC, Rows(app).Select(r => Shown(r.AccessibleName)));
            Assert.Same(Row(app, f.NameB), Focused(session));
            Assert.Equal(0, Row(app, f.NameB).TabIndex);
        });
    }

    /// <summary>A reader is told the list by its name, and hears each move as one focus event on the
    /// row it lands on, by the row's name: a list item, or a button for a row that only acts.</summary>
    [Fact]
    public void AReaderHearsOneFocusEventAMove_OnTheRow()
    {
        if (!OperatingSystem.IsWindows()) return;
        Hosted((session, app, f) =>
        {
            if (!OperatingSystem.IsWindows()) return;   // for the analyzer: the reader is Windows' only
            using var reader = HeadlessUiaReader.Install(session.Window);
            for (int i = 0; i < 4; i++) session.PumpFrame(TimeSpan.FromMilliseconds(100));
            EnterSidebar(session, app, f.NameA);
            for (int i = 0; i < 3; i++) session.PumpFrame(TimeSpan.FromMilliseconds(100));

            var sidebar = Sidebar(app);
            Assert.Equal("Workspaces and repositories", reader.Name(sidebar.Id));
            Assert.Equal(AccessibilityRole.List, reader.Node(sidebar.Id)!.Role);

            foreach (var (key, name, role) in new[]
            {
                (KeyCode.Down, "side", AccessibilityRole.ListItem),
                (KeyCode.Down, "New worktree", AccessibilityRole.Button),
                (KeyCode.Down, f.NameB, AccessibilityRole.ListItem),
                (KeyCode.Home, "One", AccessibilityRole.ListItem),
            })
            {
                reader.Clear();
                session.Window.PressKey(key);
                for (int i = 0; i < 3; i++) session.PumpFrame(TimeSpan.FromMilliseconds(100));
                var focus = reader.FocusEvents();
                Assert.Single(focus);
                var row = Row(app, name);
                Assert.Equal(row.Id, focus[0]);
                Assert.Equal(row.AccessibleName, reader.Name(row.Id));
                Assert.Equal(role, reader.Node(row.Id)!.Role);
            }
            Assert.Equal("One, active", reader.Name(Row(app, "One").Id));
        });
    }

    /// <summary>The active workspace's row and the active repository's say "active" after their names,
    /// once, and no row is selected for being active (plan 17 round 22): every row was a selected list
    /// item or an unselected one, so Narrator said "selected" on the active rows and NVDA "not selected"
    /// on every other. A row with no selected state offers UI Automation none.</summary>
    [Fact]
    public void TheActiveRows_SayActiveInTheirNames_AndNoRowIsSelected()
    {
        Hosted((session, app, f) =>
        {
            var rows = Rows(app);
            string[] names = ["One, active", "Two", f.NameA + ", active", "side", "New worktree", f.NameB, f.NameC];
            Assert.Equal(names, rows.Select(r => r.AccessibleName));
            Assert.All(rows, r => Assert.Null(r.AccessibleSelected));
            // The tree every bridge reads, AT-SPI's too: no row says it is selected.
            var tree = session.Window.AccessibilityTree;
            Assert.All(rows, r => Assert.Null(Find(tree, r.Id)!.IsSelected));

            if (!OperatingSystem.IsWindows()) return;   // the reader is Windows' only
            using var reader = HeadlessUiaReader.Install(session.Window);
            for (int i = 0; i < 3; i++) session.PumpFrame(TimeSpan.FromMilliseconds(100));
            foreach (var row in rows)
            {
                string heard = reader.Name(row.Id) ?? "";
                Assert.Equal(row.AccessibleName, heard);
                Assert.Equal(heard.EndsWith(", active", StringComparison.Ordinal) ? 1 : 0,
                    heard.Split("active").Length - 1);
                Assert.Null(reader.IsSelected(row.Id));
            }
        });

        static AccessibilityNode? Find(AccessibilityNode node, ElementId id) =>
            node.ElementId == id ? node : node.Children.Select(c => Find(c, id)).FirstOrDefault(n => n is not null);
    }

    /// <summary>The rows are grouped, each counted within its group (plan 17 round 22): the workspaces,
    /// the active workspace's repositories, a repository's worktrees with its "New worktree" row. They
    /// were one flat list, every row one of all of them ("1 of 155" in a big one). The groups show
    /// nothing and the keys walk through them as they did (the other tests here).</summary>
    [Fact]
    public void TheRows_AreGroupedPerWorkspace_AndCountedWithinTheirGroup()
    {
        Hosted((session, app, f) =>
        {
            // The tree every bridge reads, AT-SPI's too: the list holds the groups, a group its rows.
            var list = Find(session.Window.AccessibilityTree, Sidebar(app).Id)!;
            var groups = list.Children.Where(n => n.Role == AccessibilityRole.Group).ToList();
            Assert.Equal(["Workspaces", "Repositories in One"], groups.Select(g => g.Name));
            Assert.Equal(["One, active", "Two"], Items(groups[0]));
            Assert.Equal([f.NameA + ", active", f.NameB, f.NameC], Items(groups[1]));
            var worktrees = Assert.Single(groups[1].Children, n => n.Role == AccessibilityRole.Group);
            Assert.Equal("Worktrees of " + f.NameA, worktrees.Name);
            Assert.Equal(["side"], Items(worktrees));
            Assert.Contains(worktrees.Children, n => n.Role == AccessibilityRole.Button && n.Name == "New worktree");
            Assert.DoesNotContain(list.Children, n => n.Role is AccessibilityRole.ListItem);

            if (!OperatingSystem.IsWindows()) return;   // the reader is Windows' only
            using var reader = HeadlessUiaReader.Install(session.Window);
            for (int i = 0; i < 3; i++) session.PumpFrame(TimeSpan.FromMilliseconds(100));
            Assert.Equal("Repositories in One", reader.Name(groups[1].ElementId));
            Assert.Equal(AccessibilityRole.Group, reader.Node(groups[1].ElementId)!.Role);
            foreach (var (name, at, of) in new[]
            {
                ("One", 1, 2), ("Two", 2, 2),
                (f.NameA, 1, 3), (f.NameB, 2, 3), (f.NameC, 3, 3),
                ("side", 1, 1),
            })
                Assert.Equal((at, of), reader.Place(Row(app, name).Id));
        });

        static List<string?> Items(AccessibilityNode group) =>
            group.Children.Where(n => n.Role == AccessibilityRole.ListItem).Select(n => n.Name).ToList();

        static AccessibilityNode? Find(AccessibilityNode node, ElementId id) =>
            node.ElementId == id ? node : node.Children.Select(c => Find(c, id)).FirstOrDefault(n => n is not null);
    }

    // ── Harness ──────────────────────────────────────────────────────────

    private sealed record Fixture(TempRepo A, TempRepo B, TempRepo C, string Linked)
    {
        public string NameA => Path.GetFileName(A.Path);
        public string NameB => Path.GetFileName(B.Path);
        public string NameC => Path.GetFileName(C.Path);
    }

    /// <summary>Two workspaces ("One": three repositories, the first with a linked worktree on
    /// branch "side"; "Two": the second), History shown, its list focused.</summary>
    private static void Hosted(Action<HeadlessSession, JunctionApp, Fixture> body)
    {
        using var a = TempRepo.CreateWithInitialCommit();
        using var b = TempRepo.CreateWithInitialCommit();
        using var c = TempRepo.CreateWithInitialCommit();
        // A sibling of the fixture, so the junction-git-* sweeper reaches it too.
        var linked = Path.Combine(Path.GetDirectoryName(a.Path)!, Path.GetFileName(a.Path) + "-wt");
        var added = a.Repo.AddWorktree(linked, newBranch: "side");
        Assert.True(added.Success, added.Stderr);
        try
        {
            using var session = HeadlessSession.Create(1400, 900);
            JunctionApp? app = null;
            try
            {
                app = new JunctionApp(session.Application, session.Window.Window, new JunctionSettingsData
                {
                    RepositoryPaths = [a.Path, b.Path, c.Path],
                    ActiveRepoPath = a.Path,
                    Workspaces =
                    [
                        new WorkspaceData { Id = "w1", Name = "One", RepoPaths = [a.Path, b.Path, c.Path] },
                        new WorkspaceData { Id = "w2", Name = "Two", RepoPaths = [b.Path] },
                    ],
                    ActiveWorkspaceId = "w1",
                });
                session.Application.SetRoot(app.Mount());
                session.PumpFrames(3);
                session.PumpUntil(() => LayoutProbe.Descendants<Element>(Sidebar(app), e => e.Key?.StartsWith("wtchild:", StringComparison.Ordinal) == true).Any()
                    && RowMenuKeyTests.List(session, "GitCommit") is { } l && ReferenceEquals(Focused(session), l), Wait);
                DiffScrollTests.Quiet(session, app);
                body(session, app, new Fixture(a, b, c, linked));
            }
            finally { app?.Dispose(); }
        }
        finally
        {
            a.Repo.RemoveWorktree(linked, force: true);
            if (Directory.Exists(linked)) Directory.Delete(linked, recursive: true);
        }
    }

    /// <summary>Shift+Tab from the view's list until a sidebar row has the focus: the one named
    /// <paramref name="expected"/>.</summary>
    private static void EnterSidebar(HeadlessSession session, JunctionApp app, string expected)
    {
        for (int i = 0; i < 20 && !Rows(app).Contains(Focused(session)!); i++)
            Press(session, KeyCode.Tab, shift: true);
        Assert.Same(Row(app, expected), Focused(session));
    }

    /// <summary>The focus stops of Tab (or Shift+Tab) from <paramref name="from"/> round to it.</summary>
    private static List<Element> Ring(HeadlessSession session, Element from, bool shift)
    {
        var start = Focused(session);
        from.Focus();
        var ring = new List<Element>();
        for (int i = 0; i < 40; i++)
        {
            Press(session, KeyCode.Tab, shift: shift);
            var f = Focused(session)!;
            if (ReferenceEquals(f, from)) break;
            ring.Add(f);
        }
        ring.Add(from);
        start?.Focus();
        session.PumpFrames(1);
        return ring;
    }

    private static void Press(HeadlessSession session, KeyCode key, int times = 1, bool shift = false)
    {
        for (int i = 0; i < times; i++)
        {
            session.Window.PressKey(key, shift ? KeyModifiers.Shift : KeyModifiers.None);
            session.PumpFrames(2);
        }
    }

    private static void Settle(HeadlessSession session, JunctionApp app, string active)
    {
        session.PumpUntil(() => string.Equals(Field<string>(app, "_activeRepoPath"), active, StringComparison.OrdinalIgnoreCase), Wait);
        DiffScrollTests.Quiet(session, app);
    }

    private static Element? Focused(HeadlessSession session) => session.Window.Window.FocusedElement;

    /// <summary>The expanded sidebar's scroll view, under its header.</summary>
    private static ScrollViewElement Sidebar(JunctionApp app) =>
        (ScrollViewElement)LayoutProbe.Descendants<Element>(app.Mount(), e => e.Key == "sidebar-expanded").Single().Children[1];

    /// <summary>The sidebar's rows on screen, in order: its focusable elements.</summary>
    private static List<Element> Rows(JunctionApp app)
    {
        var rows = new List<Element>();
        Collect(Sidebar(app), rows);
        return rows;

        static void Collect(Element e, List<Element> rows)
        {
            foreach (var child in e.Children)
                if (child.IsFocusable) rows.Add(child);
                else Collect(child, rows);
        }
    }

    /// <summary>A row's name as the row shows it: the active one's less the ", active" a reader hears.</summary>
    private static string? Shown(string? name) =>
        name is not null && name.EndsWith(", active", StringComparison.Ordinal) ? name[..^", active".Length] : name;

    private static Element Row(JunctionApp app, string name) =>
        Rows(app).SingleOrDefault(r => Shown(r.AccessibleName) == name) ?? throw new Xunit.Sdk.XunitException($"no sidebar row named {name}");

    /// <summary>What a right-click on the row opens, closed again with Escape.</summary>
    private static string[] RightClickLabels(HeadlessSession session, Element row)
    {
        var box = row.WindowBorderBox;
        float x = box.X + box.Width / 3, y = box.Y + box.Height / 2;
        session.Window.MouseDown(x, y, MouseButton.Right);
        session.Window.MouseUp(x, y, MouseButton.Right);
        session.PumpFrames(2);
        var labels = Labels(RowMenuKeyTests.Menu(session) ?? throw new Xunit.Sdk.XunitException("a right-click on the row opened no menu"));
        session.Window.PressKey(KeyCode.Escape);
        session.PumpFrames(2);
        return labels;
    }

    private static string[] Labels(Element menu)
    {
        var source = (IAccessibleItemSource)menu;
        return Enumerable.Range(0, source.ItemCount).Select(i => source.GetItemLabel(i) ?? "").ToArray();
    }

    private static T Field<T>(JunctionApp app, string name) => (T)typeof(JunctionApp).GetField(name, Priv)!.GetValue(app)!;

    private static void Invoke(JunctionApp app, string method) =>
        typeof(JunctionApp).GetMethod(method, Priv, Type.EmptyTypes)!.Invoke(app, null);
}
