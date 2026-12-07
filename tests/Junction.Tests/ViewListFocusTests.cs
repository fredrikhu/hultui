using System.Collections;
using System.Reflection;
using HultUI.Core.Accessibility;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Reactivity;
using HultUI.Headless;
using Xunit;
using static Junction.Tests.RowMenuKeyTests;

namespace Junction.Tests;

/// <summary>
/// Each view's list holds the focus while nothing else does, as History's has since 8d9ed266: the Files
/// and Commit trees, the Changes list, the Branches and Tags tables (plan 17 round 20, question 83).
/// Before, nothing held the focus in those views, so the Menu key and Shift+F10, which open a focused
/// list's row menu (fa6f96e2), opened nothing, and a reader was told nothing as a view opened. The list
/// never takes the focus from what holds it (a field, the find bar), nor from under a panel or a dialog
/// of the app's own, nor in a view a warm-up loads for and does not show. The menus themselves:
/// <see cref="RowMenuKeyTests"/>.
/// </summary>
[Collection("JunctionDiff")]
public class ViewListFocusTests
{
    private const BindingFlags Priv = BindingFlags.NonPublic | BindingFlags.Instance;
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(30);

    /// <summary>A view opened from Overview, where nothing holds the focus: its list takes it, and a
    /// reader hears one focus event, on the caret's item in a table and on the caret's row itself where
    /// the rows are composite (round 21, question 91).</summary>
    [Theory]
    [InlineData("Files", KeyCode.Digit7, "FileTreeRowItem", "Files", true)]
    [InlineData("Commit", KeyCode.Digit3, "CommitTreeRowItem", "Files changed", true)]
    [InlineData("Changes", KeyCode.Digit4, "ChangeListItem", "Changes", true)]
    [InlineData("Branches", KeyCode.Digit5, "BranchRowItem", "Branches", false)]
    [InlineData("Tags", KeyCode.Digit6, "TreeNode`1", "Tags", false)]
    public void OpeningAView_FocusesItsList_AndAReaderHearsOneFocusEvent(string view, KeyCode key, string item, string name, bool composite)
    {
        Hosted((session, app, repo) =>
        {
            OpenOverview(session, app);
            ScrollViewElement OpenTheView()
            {
                session.Window.PressKey(key);
                session.PumpUntil(() => List(session, item) is { } l && Ready(session, item, "SelectedIndex", "CurrentIndex")
                    && ReferenceEquals(session.Window.Window.FocusedElement, l), Wait);
                DiffScrollTests.Quiet(session, app);
                for (int i = 0; i < 3; i++) session.PumpFrame(TimeSpan.FromMilliseconds(100));

                var list = List(session, item)!;
                Assert.Equal(view, app.View.ToString());
                Assert.Same(list, session.Window.Window.FocusedElement);
                Assert.True(list.IsFocusable);
                Assert.False(list.ShowsFocusVisual);   // no ring: the caret's tint is the cursor
                Assert.Equal(name, list.AccessibleName);
                Assert.Equal(composite, Get<bool>(list, "RowsAreComposite"));
                return list;
            }

            if (!OperatingSystem.IsWindows()) { OpenTheView(); return; }   // the reader is Windows' only
            using var reader = HeadlessUiaReader.Install(session.Window);
            for (int i = 0; i < 4; i++) session.PumpFrame(TimeSpan.FromMilliseconds(100));
            reader.Clear();
            var list = OpenTheView();
            var focus = reader.FocusEvents();
            Assert.Single(focus);
            if (composite)
            {
                // The caret's row itself, read by its own name.
                int caret = Get<int>(list, "CurrentIndex") is >= 0 and var current ? current : Get<int>(list, "SelectedIndex");
                var row = Row(list, caret, menu: false);
                Assert.Equal(row.Id, focus[0]);
                Assert.False(string.IsNullOrEmpty(reader.Name(row.Id)));
                Assert.NotEqual(name, reader.Name(row.Id));
            }
            else Assert.Equal(((IAccessibleItemSource)list).GetItemLabel(Get<int>(list, "SelectedIndex"))!, reader.Name(focus[0]!.Value));
        });
    }

    /// <summary>A search field focused in the frame its view opens keeps the focus, and keeps it as
    /// what is typed into it builds the view again.</summary>
    [Theory]
    [InlineData(KeyCode.Digit5, "_branchSearchRef", "topic")]
    [InlineData(KeyCode.Digit6, "_tagSearchRef", "v1")]
    [InlineData(KeyCode.Digit7, "_filesSearchRef", "f1")]
    public void ASearchFieldFocusedAsItsViewOpens_KeepsTheFocus_AsItsViewBuildsAgain(KeyCode view, string field, string query)
    {
        Hosted((session, app, repo) =>
        {
            OpenOverview(session, app);
            session.Window.PressKey(view);
            session.Window.PressKey(KeyCode.Slash);   // the view's search key, before its first build
            for (int i = 0; i < 5; i++) session.PumpFrame(TimeSpan.FromMilliseconds(50));

            var search = Ref<TextInputElement>(app, field).Current!;
            Assert.Same(search, session.Window.Window.FocusedElement);

            int builds = app.Builds;
            session.Window.TypeText(query);
            DiffScrollTests.Quiet(session, app);
            Invoke(app, "Rerender");
            DiffScrollTests.Quiet(session, app);
            Assert.True(app.Builds > builds, "the view did not build again");
            Assert.Same(search, session.Window.Window.FocusedElement);
        });
    }

    /// <summary>The commit message's summary keeps the focus as the Changes view loads again (a
    /// file that appears on disk) and builds again.</summary>
    [Fact]
    public void TheCommitMessage_KeepsTheFocus_AsTheChangesViewRefreshes()
    {
        Hosted((session, app, repo) =>
        {
            Open(session, app, KeyCode.Digit4, "ChangeListItem");
            var list = List(session, "ChangeListItem")!;
            Assert.Same(list, session.Window.Window.FocusedElement);

            var summary = Ref<TextInputElement>(app, "_summaryRef").Current!;
            session.Window.Click(summary);
            session.PumpFrames(2);
            Assert.Same(summary, session.Window.Window.FocusedElement);

            int builds = app.Builds;
            repo.Write("late.txt", "late\n");
            Invoke(app, "RefreshAll");
            session.PumpUntil(() => LayoutProbe.Descendants<TextElement>(list, t => t.Content == "late.txt").Any(), Wait);
            Invoke(app, "RerenderView");
            DiffScrollTests.Quiet(session, app);
            Assert.True(app.Builds > builds, "the view did not build again");
            Assert.Same(summary, session.Window.Window.FocusedElement);
        });
    }

    /// <summary>The Files view's find bar keeps the focus as the view builds again; once it closes,
    /// with nothing focused, the tree takes the focus back at the next build.</summary>
    [Fact]
    public void TheFindBar_KeepsTheFocus_AsTheViewBuildsAgain()
    {
        Hosted((session, app, repo) =>
        {
            Open(session, app, KeyCode.Digit7, "FileTreeRowItem");
            var list = List(session, "FileTreeRowItem")!;
            Assert.Same(list, session.Window.Window.FocusedElement);

            session.Window.PressKey(KeyCode.F, KeyModifiers.Ctrl);
            session.PumpFrames(2);
            var field = Assert.IsType<TextInputElement>(session.Window.Window.FocusedElement);

            session.Window.TypeText("x");
            Invoke(app, "Rerender");
            DiffScrollTests.Quiet(session, app);
            Assert.Same(field, session.Window.Window.FocusedElement);
        });
    }

    /// <summary>Under a panel of the app's own the keys are the panel's, and a row's menu would open
    /// over it for a row behind it. A list that held the focus as the panel opened keeps it, and the
    /// Menu key and Shift+F10 open nothing; with nothing focused, the list takes no focus while the
    /// panel is open, and takes it when the panel closes.</summary>
    [Theory]
    [InlineData(KeyCode.F10, KeyModifiers.Shift)]
    [InlineData(KeyCode.Menu, KeyModifiers.None)]
    public void UnderAPanel_TheKeysOpenNoRowMenu_AndTheListTakesNoFocus_UntilThePanelCloses(KeyCode key, KeyModifiers modifiers)
    {
        Hosted((session, app, repo) =>
        {
            Open(session, app, KeyCode.Digit5, "BranchRowItem");
            var list = List(session, "BranchRowItem")!;
            Assert.Same(list, session.Window.Window.FocusedElement);

            Invoke(app, "OpenRemotes");
            DiffScrollTests.Quiet(session, app);
            Assert.Same(list, session.Window.Window.FocusedElement);
            session.Window.PressKey(key, modifiers);
            session.PumpFrames(2);
            Assert.Null(Menu(session));
            Assert.Same(list, session.Window.Window.FocusedElement);

            session.Window.Window.ClearFocus();
            Invoke(app, "Rerender");
            DiffScrollTests.Quiet(session, app);
            Assert.Null(session.Window.Window.FocusedElement);
            session.Window.PressKey(key, modifiers);
            session.PumpFrames(2);
            Assert.Null(Menu(session));

            session.Window.PressKey(KeyCode.Escape);   // closes the panel
            DiffScrollTests.Quiet(session, app);
            Assert.Same(list, session.Window.Window.FocusedElement);
            session.Window.PressKey(key, modifiers);
            session.PumpFrames(2);
            Assert.NotNull(Menu(session));
        });
    }

    /// <summary>A warm-up loads the views it does not show (History's log and counts, Tags, Changes)
    /// and builds no list: the list the view shows keeps the focus, a field keeps it, and in a view
    /// with no list (Overview) nothing takes it.</summary>
    [Fact]
    public void AWarmUp_MovesNoFocus()
    {
        using var other = TempRepo.CreateWithInitialCommit();
        other.Write("lib/Helper.cs", "class Helper { }\n");
        other.Git("add", "-A");
        other.Git("commit", "-q", "-m", "add the helper");
        other.Git("tag", "v9");
        other.Write("notes.txt", "not yet added\n");
        Hosted((session, app, repo) =>
        {
            // Overview, nothing focused: the active repository's views warmed, in full.
            OpenOverview(session, app);
            Assert.Null(session.Window.Window.FocusedElement);
            WarmUp(session, app, repo.Path, () => Assert.Null(session.Window.Window.FocusedElement));

            // Branches, its table focused: another repository's views warmed.
            Open(session, app, KeyCode.Digit5, "BranchRowItem");
            var list = List(session, "BranchRowItem")!;
            Assert.Same(list, session.Window.Window.FocusedElement);
            WarmUp(session, app, other.Path, () => Assert.Same(list, session.Window.Window.FocusedElement));

            // Tags, its search field focused.
            Open(session, app, KeyCode.Digit6, "TreeNode`1");
            session.Window.PressKey(KeyCode.Slash);
            session.PumpFrames(3);
            var search = Ref<TextInputElement>(app, "_tagSearchRef").Current!;
            Assert.Same(search, session.Window.Window.FocusedElement);
            WarmUp(session, app, repo.Path, () => Assert.Same(search, session.Window.Window.FocusedElement));
        }, extra: other);
    }

    // ── Harness ──────────────────────────────────────────────────────────

    /// <summary>Queues a full warm-up of <paramref name="path"/>'s views, as a repository switch does,
    /// and pumps until its loads have landed, checking the focus at every frame.</summary>
    private static void WarmUp(HeadlessSession session, JunctionApp app, string path, Action check)
    {
        typeof(JunctionApp).GetMethod("RequestPreload", Priv)!.Invoke(app, [path, true]);
        Invoke(app, "Rerender");
        session.PumpUntil(() =>
        {
            check();
            return typeof(JunctionApp).GetField("_preload", Priv)!.GetValue(app) is null
                && !WarmUpLoading(app, path);
        }, Wait);
        for (int i = 0; i < 10; i++)
        {
            session.PumpFrame(TimeSpan.FromMilliseconds(50));
            check();
        }
        DiffScrollTests.Quiet(session, app);
        check();
        Assert.True(Loaded(app, "_historyLoaders", path, "Commits") && Loaded(app, "_tagsLoaders", path, "All")
            && Loaded(app, "_changesLoaders", path, "Unstaged") && Loaded(app, "_historyStatLoaders", path, null),
            "the warm-up's loads did not land");
    }

    /// <summary>Whether a load of the warm-up's (History's log and counts, Tags, Changes) is still
    /// under way for <paramref name="path"/>.</summary>
    private static bool WarmUpLoading(JunctionApp app, string path) =>
        new[] { "_historyLoaders", "_historyStatLoaders", "_tagsLoaders", "_changesLoaders" }
            .Any(loaders => (bool)Loader(app, loaders, path).GetType().GetProperty("IsLoading")!.GetValue(Loader(app, loaders, path))!);

    private static object Loader(JunctionApp app, string loaders, string path)
    {
        var keyed = typeof(JunctionApp).GetField(loaders, Priv)!.GetValue(app)!;
        return keyed.GetType().GetMethod("For")!.Invoke(keyed, [path])!;
    }

    private static bool Loaded(JunctionApp app, string loaders, string path, string? member)
    {
        var loader = Loader(app, loaders, path);
        var value = loader.GetType().GetProperty("Value")!.GetValue(loader)!;
        var items = member is null ? value : value.GetType().GetProperty(member)!.GetValue(value)!;
        return ((ICollection)items).Count > 0;
    }

    private static void OpenOverview(HeadlessSession session, JunctionApp app)
    {
        session.Window.PressKey(KeyCode.Digit1);
        for (int i = 0; i < 5; i++) session.PumpFrame(TimeSpan.FromMilliseconds(50));
        DiffScrollTests.Quiet(session, app);
        Assert.Equal(JunctionView.Overview, app.View);
        Assert.Null(session.Window.Window.FocusedElement);
    }

    private static void Open(HeadlessSession session, JunctionApp app, KeyCode key, string item)
    {
        session.Window.PressKey(key);
        session.PumpUntil(() => Ready(session, item, "SelectedIndex", "CurrentIndex"), Wait);
        DiffScrollTests.Quiet(session, app);
    }

    /// <summary>The list of <paramref name="item"/>s is there with the row of one of its indexes
    /// realized.</summary>
    private static bool Ready(HeadlessSession session, string item, string index, string orIndex) =>
        RowMenuKeyTests.Ready(session, item, index) || RowMenuKeyTests.Ready(session, item, orIndex);

    /// <summary>One repository with something in every view: folders, branches, tags, changes.</summary>
    private static void Hosted(Action<HeadlessSession, JunctionApp, TempRepo> body, TempRepo? extra = null)
    {
        using var repo = TempRepo.CreateWithInitialCommit();
        for (int i = 0; i < 4; i++) repo.Write($"f{i}/x.txt", $"{i}\n");
        repo.Git("add", "-A");
        repo.Git("commit", "-q", "-m", "four folders");
        for (int i = 0; i < 3; i++) repo.Git("branch", $"topic-{i}");
        for (int i = 0; i < 3; i++) repo.Git("tag", $"v1.{i}");
        repo.Write("a.txt", "a\n");
        repo.Write("f0/x.txt", "changed\n");
        string[] paths = extra is null ? [repo.Path] : [repo.Path, extra.Path];

        using var session = HeadlessSession.Create(1400, 900);
        JunctionApp? app = null;
        try
        {
            app = new JunctionApp(session.Application, session.Window.Window, new JunctionSettingsData
            {
                RepositoryPaths = [.. paths],
                ActiveRepoPath = repo.Path,
                Workspaces = [new WorkspaceData { Id = "w1", Name = "Tests", RepoPaths = [.. paths] }],
                ActiveWorkspaceId = "w1",
            });
            session.Application.SetRoot(app.Mount());
            session.PumpFrames(3);
            body(session, app, repo);
        }
        finally { app?.Dispose(); }
    }

    private static Ref<T> Ref<T>(JunctionApp app, string name) where T : Element =>
        (Ref<T>)typeof(JunctionApp).GetField(name, Priv)!.GetValue(app)!;

    private static void Invoke(JunctionApp app, string method) =>
        typeof(JunctionApp).GetMethod(method, Priv, Type.EmptyTypes)!.Invoke(app, null);
}
