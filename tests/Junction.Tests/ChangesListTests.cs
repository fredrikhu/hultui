using System.Reflection;
using HultUI.Core.Accessibility;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Headless;
using Xunit;

namespace Junction.Tests;

/// <summary>
/// The Changes view's file list is one virtual list of tagged rows: section headers held at the top
/// (ChangesStickyHeaderTests), folders, files, conflicts and hidden files. Only the rows on screen
/// are elements and a key makes the rows whose item changed; at 300 changed files a key built
/// all of them, 3 MB a key.
/// </summary>
public class ChangesListTests
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(30);

    /// <summary>The list draws the caret, so a key makes no row: it made the two the caret left and
    /// reached, 2.2 a key at 300 files. A reader still hears which row has it: the rows say whether
    /// they are selected and the list tells them, the caret's row the selected one, a change of the
    /// two rows' state and no tree built for it.</summary>
    [Fact]
    public void AKey_MakesNoRow_OutOfThreeHundred_AndAReaderHearsTheCaret()
    {
        WithFiles(300, (repo, session, app) =>
        {
            var bridge = session.Window.InstallAccessibilityBridge();
            session.PumpFrames(3);
            var list = ChangeList(app);
            Assert.InRange(CountElements(list), 40, 260);
            int total = RowCount(app);
            Assert.True(total >= 306, $"{total} rows");
            Assert.Equal(CaretName(app), SelectedNames(bridge.CurrentTree!).Single());

            // The first: the caret from the row it was on to the next, no row made, and the reader told.
            int made = app.ChangeRowsMade, trees = session.Window.AccessibilityTreesBuilt;
            bridge.ClearDiffs();
            string left = CaretName(app);
            session.Window.PressKey(KeyCode.Down);
            session.PumpFrames(2);
            Assert.Equal(0, app.ChangeRowsMade - made);
            string reached = CaretName(app);
            Assert.NotEqual(left, reached);
            Assert.Equal([reached], SelectedNames(bridge.CurrentTree!));
            var told = bridge.Diffs.SelectMany(d => d.PropertyChanged)
                .Where(c => c.PropertyName == AccessibilityProperties.IsSelected)
                .Select(c => $"{File(c.Node.Name)}={c.Node.IsSelected}").Order().ToList();
            Assert.Equal([$"{left}=False", $"{reached}=True"], told);
            Assert.Equal(trees, session.Window.AccessibilityTreesBuilt);

            // On past the fold: only the rows a key scrolls in are made, and no tree is built.
            made = app.ChangeRowsMade;
            const int Keys = 40;
            for (int i = 0; i < Keys; i++)
            {
                session.Window.PressKey(KeyCode.Down);
                session.PumpFrames(3);
            }
            Assert.InRange(app.ChangeRowsMade - made, 1, Keys + 4);
            Assert.Equal(trees, session.Window.AccessibilityTreesBuilt);
            Assert.Equal([CaretName(app)], SelectedNames(bridge.CurrentTree!));
            Assert.InRange(CountElements(list), 40, 260);
        });

        // "file005.cs, modified, 1 added, 1 removed".
        static string File(string? name) => name is null ? "" : name.Split(' ', ',').First(w => w.StartsWith("file", StringComparison.Ordinal));
        // The sidebar's active repository is a selected list item too: its list is left out.
        static List<string> SelectedNames(AccessibilityNode root) =>
            OutsideSidebar(root).Where(n => n.IsSelected == true).Select(n => File(n.Name)).ToList();
        static IEnumerable<AccessibilityNode> OutsideSidebar(AccessibilityNode node)
        {
            if (node.Role == AccessibilityRole.List && node.Name == "Workspaces and repositories") yield break;
            yield return node;
            foreach (var child in node.Children)
                foreach (var n in OutsideSidebar(child))
                    yield return n;
        }
        static string CaretName(JunctionApp app) => System.IO.Path.GetFileName(CaretPath(app));
    }

    /// <summary>Windows shutting down waits for git: ended in the middle it left the repository half
    /// done, its index lock behind.</summary>
    [Fact]
    public void WindowsShuttingDown_WaitsForGit()
    {
        WithFiles(2, (repo, session, app) =>
        {
            Assert.False(session.AskToEndSession().IsWaiting);
            session.CancelSessionEnd();

            var gate = new TaskCompletionSource();
            typeof(JunctionApp).GetField("_stagingChain", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(app, gate.Task);
            var answer = session.AskToEndSession();
            session.PumpFrame();
            Assert.True(answer.IsWaiting);
            Assert.Equal("Git is changing a repository.", answer.Reason);

            gate.SetResult();
            session.PumpUntil(() => !answer.IsWaiting, TimeSpan.FromSeconds(20));
            Assert.False(answer.IsBlocked);
        });
    }

    /// <summary>A stage moves its file between the lists at once and asks git behind it. The rows it
    /// shifts are the rows they were, moved (a stage made every node of the tree again, and every row
    /// on screen with it); while git has not answered, a key makes no row (the view was made again on
    /// every call, new lists each time, and every row on screen with it); and git's answer, the same
    /// lists, makes none.</summary>
    [Fact]
    public void AStage_MovesTheRowsItShifts_AndWhileItIsInFlight_AKeyMakesNoRow()
    {
        WithFiles(60, (repo, session, app) =>
        {
            var list = ChangeList(app);
            var gate = new TaskCompletionSource();
            typeof(JunctionApp).GetField("_stagingChain", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(app, gate.Task);
            var before = Rows(list);
            Assert.True(before.Count > 12, $"{before.Count} rows");

            int made = app.ChangeRowsMade;
            Invoke(app, "StagePaths", (IReadOnlyList<string>)["src/area5/file005.cs"]);
            session.PumpFrames(3);
            Assert.NotNull(session.Window.FindByText("STAGED · 1"));
            // Made: the two headers' counts, the staged folder and file, the folders the file left.
            Assert.InRange(app.ChangeRowsMade - made, 4, 8);
            AssertKept(before, Rows(list), out int kept);
            Assert.True(kept > 8, $"{kept} kept");

            made = app.ChangeRowsMade;
            var flattened = Field<object>(app, "_changeListRows");
            session.Window.PressKey(KeyCode.Down);
            session.PumpFrames(3);
            session.Window.PressKey(KeyCode.Up);
            session.PumpFrames(3);
            Assert.Equal(0, app.ChangeRowsMade - made);
            Assert.Same(flattened, Field<object>(app, "_changeListRows"));

            var moved = Rows(list);
            made = app.ChangeRowsMade;
            gate.SetResult();
            session.PumpUntil(() => repo.Repo.GetStagedChanges().Count == 1 && Pending(app) == 0, Wait);
            session.PumpFrames(3);
            Assert.Equal(0, app.ChangeRowsMade - made);
            AssertKept(moved, Rows(list), out _);
        });

        static Dictionary<string, Element> Rows(ScrollViewElement list) =>
            list.Children.Where(c => c.Key is not null).ToDictionary(c => c.Key!);

        // Every row still on screen under the key it had is the element it was.
        static void AssertKept(Dictionary<string, Element> was, Dictionary<string, Element> now, out int kept)
        {
            kept = 0;
            foreach (var (key, row) in now)
                if (was.TryGetValue(key, out var old) && key.StartsWith("u:", StringComparison.Ordinal))
                {
                    Assert.Same(old, row);
                    kept++;
                }
        }

        static int Pending(JunctionApp app) => Count(Field<object>(app, "_pendingStage")) + Count(Field<object>(app, "_settledStage"));
        static int Count(object set) => (int)set.GetType().GetProperty("Count")!.GetValue(set)!;
    }

    /// <summary>The caret moves in the view: the title bar, the sidebar, the toolbar and the composer
    /// show nothing of it, and were built for it, 305 KB a key with 21 files.</summary>
    [Fact]
    public void ACaretMove_BuildsTheView_NotTheChromeOrTheComposer()
    {
        WithFiles(12, (repo, session, app) =>
        {
            session.Window.PressKey(KeyCode.Down);
            session.PumpFrames(3);
            int chrome = app.ChromeBuilds, composer = app.ComposerBuilds, builds = app.Builds;

            session.Window.PressKey(KeyCode.Down);
            session.PumpFrames(3);
            session.Window.PressKey(KeyCode.Up);
            session.PumpFrames(3);
            // A file has nowhere to go on the right, its folder on the left; a folder closes and opens.
            session.Window.PressKey(KeyCode.Right);
            session.PumpFrames(3);
            session.Window.PressKey(KeyCode.Left);
            session.PumpFrames(3);
            session.Window.PressKey(KeyCode.Home);
            session.PumpFrames(3);
            session.Window.PressKey(KeyCode.Left);
            session.PumpFrames(3);
            session.Window.PressKey(KeyCode.Right);
            session.PumpFrames(3);
            Invoke(app, "SelectChange", "src/area1/file001.cs", false);
            session.PumpFrames(3);
            var row = ChangeList(app).Children.First(c => c.Key is { } k && k.StartsWith("u:", StringComparison.Ordinal) && !k.Contains("#s", StringComparison.Ordinal));
            session.Window.Click(row);
            session.PumpFrames(3);
            row = ChangeList(app).Children.First(c => c.Key is { } k && k.StartsWith("u:", StringComparison.Ordinal) && !k.Contains("#s", StringComparison.Ordinal));
            session.Window.Click(row, MouseButton.Right);
            session.PumpFrames(3);

            Assert.True(app.Builds > builds);
            Assert.Equal(chrome, app.ChromeBuilds);
            Assert.Equal(composer, app.ComposerBuilds);
        });
    }

    [Fact]
    public void AHeadersButton_KeepsTheFocus_ThroughANewCount()
    {
        WithFiles(12, (repo, session, app) =>
        {
            var button = session.Window.FindByRole(AccessibilityRole.Button, "Stage all")!.Element;
            button.Focus();
            session.PumpFrames(2);
            Invoke(app, "StagePaths", (IReadOnlyList<string>)["src/area0/file000.cs"]);
            session.PumpFrames(3);
            session.PumpUntil(() => session.Window.FindByText("CHANGES · 11") is not null, Wait);
            session.PumpUntil(() => repo.Repo.GetStagedChanges().Count == 1, Wait);
            session.PumpFrames(3);
            Assert.NotNull(session.Window.FindByText("CHANGES · 11"));
            Assert.Same(button, session.Window.Window.FocusedElement);
        });
    }

    [Fact]
    public void AKey_KeepsTheRowsItsRowsWereFlattenedTo()
    {
        WithFiles(60, (repo, session, app) =>
        {
            var rows = Field<object>(app, "_changeListRows");
            session.Window.PressKey(KeyCode.Down);
            session.PumpFrames(2);
            Assert.Same(rows, Field<object>(app, "_changeListRows"));
        });
    }

    [Fact]
    public void TheCaretWalksPastTheFold_AndBack_ClearOfTheHeaderHeldAtTheTop()
    {
        WithFiles(60, (repo, session, app) =>
        {
            var list = ChangeList(app);
            int rows = RowCount(app);
            for (int i = 0; i < rows; i++)
            {
                session.Window.PressKey(KeyCode.Down);
                session.PumpFrames(3);
                AssertCaretIsOnScreen(app, list);
            }
            Assert.True(list.ScrollOffsetY > 100f, $"the list stayed at {list.ScrollOffsetY}");
            float end = list.ScrollOffsetY;

            for (int i = 0; i < rows; i++)
            {
                session.Window.PressKey(KeyCode.Up);
                session.PumpFrames(3);
                AssertCaretIsOnScreen(app, list);
            }
            Assert.True(list.ScrollOffsetY < end);
        });
    }

    /// <summary>The caret's row is an element, drawn whole in the list and below the row held there.</summary>
    private static void AssertCaretIsOnScreen(JunctionApp app, ScrollViewElement list)
    {
        var key = CaretKey(app);
        Element? row = null, held = null;
        foreach (var child in list.Children)
        {
            if (child.Key is { } k && k.Split('#')[0] == key) row = child;
            if (child.Position.Type == PositionType.Sticky && child.ScreenBorderBox.Y <= list.ScreenContentBox.Y + 0.5f
                && child.ScreenBorderBox.Bottom > list.ScreenContentBox.Y + 0.5f) held = child;
        }
        Assert.NotNull(row);
        var view = list.ScreenContentBox;
        var box = row!.ScreenBorderBox;
        Assert.True(box.Y >= view.Y - 0.5f && box.Bottom <= view.Bottom + 0.5f, $"the caret's row stands at {box.Y}–{box.Bottom} in {view.Y}–{view.Bottom}");
        if (held is not null)
            Assert.True(box.Y >= held.ScreenBorderBox.Bottom - 0.5f, $"the caret's row at {box.Y} is under the held row, down to {held.ScreenBorderBox.Bottom}");
    }

    [Fact]
    public void ARowOffScreen_IsNotInTheTree_TheHeaderHeldThereIs()
    {
        WithFiles(60, (repo, session, app) =>
        {
            session.Window.InstallAccessibilityBridge();
            var list = ChangeList(app);
            list.ScrollOffsetY = 900f;
            session.PumpFrame(TimeSpan.FromMilliseconds(200));
            session.PumpFrames(2);

            var names = Nodes(session.Window.AccessibilityTree).Select(n => n.Name).ToList();
            Assert.Contains("Stage all", names);
            Assert.DoesNotContain(names, n => n is not null && n.Contains("file006", StringComparison.Ordinal));
        });
    }

    [Fact]
    public void ARowKept_TakesTheSelectionAsItStandsNow()
    {
        WithFiles(12, (repo, session, app) =>
        {
            // The caret on the first file, then a Shift range of two more.
            var list = ChangeList(app);
            session.Window.PressKey(KeyCode.Down);
            session.PumpFrames(3);
            session.Window.PressKey(KeyCode.Down, KeyModifiers.Shift);
            session.PumpFrames(3);
            session.Window.PressKey(KeyCode.Down, KeyModifiers.Shift);
            session.PumpFrames(3);

            // Every row in the selection offers all three; a row outside it, its own.
            var inside = list.Children.First(c => c.Key is { } k && k.StartsWith("u:", StringComparison.Ordinal) && k.Contains("#s", StringComparison.Ordinal));
            var check = inside.Children[0];
            Assert.Equal("Stage 3 files", check.TooltipText);
            var outside = list.Children.First(c => c.Key is { } k && k.StartsWith("u:", StringComparison.Ordinal) && !k.Contains("#s", StringComparison.Ordinal));
            Assert.Equal("Stage", outside.Children[0].TooltipText);

            session.Window.Click(check);
            session.PumpUntil(() => repo.Repo.GetStagedChanges().Count == 3, Wait);
        });
    }

    [Theory]
    [InlineData(1f)]
    [InlineData(1.5f)]
    public void EveryRow_IsTheHeightItLaysOutTo(float scale)
    {
        using var repo = TempRepo.CreateWithInitialCommit();
        foreach (var name in new[] { "c0.txt", "sub/c1.txt", "s.txt", "u.txt", "d/u2.txt", "h.txt", "d/h2.txt" })
            repo.Write(name, "base\n");
        repo.Git("add", "-A");
        repo.Git("commit", "-m", "base");
        repo.Git("checkout", "-b", "side");
        repo.Write("c0.txt", "side\n");
        repo.Write("sub/c1.txt", "side\n");
        repo.Git("commit", "-am", "side");
        repo.Git("checkout", "-");
        repo.Write("c0.txt", "main\n");
        repo.Write("sub/c1.txt", "main\n");
        repo.Git("commit", "-am", "main");
        Assert.Throws<InvalidOperationException>(() => repo.Git("merge", "side"));   // it stops on the conflict
        repo.Write("s.txt", "staged\n");
        repo.Git("add", "s.txt");
        repo.Write("u.txt", "changed\n");
        repo.Write("d/u2.txt", "changed\n");
        repo.Git("update-index", "--assume-unchanged", "h.txt", "d/h2.txt");

        WithRepo(repo, 1400, 900, scale, (session, app) =>
        {
            // Three headers with a gap, one without, a folder and a file of each section, the hidden.
            Assert.True(AssertRowsAreTheirHeights(ChangeList(app)) >= 13);
        });
    }

    [Fact]
    public void AnEmptySectionsHeader_HasNoButton_AndTheHeightOfThat()
    {
        WithFiles(6, (repo, session, app) =>
        {
            Assert.NotNull(session.Window.FindByText("STAGED · 0"));
            AssertRowsAreTheirHeights(ChangeList(app));
        });
    }

    /// <summary>Each realized row is as tall as its tallest child and its padding. How many there are.</summary>
    private static int AssertRowsAreTheirHeights(ScrollViewElement list)
    {
        int rows = 0;
        foreach (var row in list.Children)
        {
            if (row.Children.Count == 0) continue;
            rows++;
            float tallest = 0f;
            foreach (var child in row.Children) tallest = MathF.Max(tallest, child.Layout.AbsoluteBorderBox.Height);
            var padding = row.Box.Padding;
            Assert.Equal(tallest + padding.Top + padding.Bottom, row.Layout.AbsoluteBorderBox.Height, 0.01f);
        }
        return rows;
    }

    [Fact]
    public void AFolderRow_SaysWhatItHoldsAndWhetherItIsOpen()
    {
        WithFiles(12, (repo, session, app) =>
        {
            var list = ChangeList(app);
            Element Folder() => list.Children.First(c => c.Key is { } k && k.Contains(":dir:src/area0", StringComparison.Ordinal));
            // Two files of one changed line each.
            var texts = HultUI.Headless.LayoutProbe.Descendants<TextElement>(Folder(), _ => true).Select(t => t.Content).ToList();
            Assert.Contains("+2", texts);
            Assert.Contains("−2", texts);
            Assert.True(Folder().AccessibleExpanded);

            session.Window.Click(Folder());
            session.PumpFrames(3);
            Assert.False(Folder().AccessibleExpanded);
        });
    }

    [Fact]
    public void NoChanges_IsARowOfItsHeight_AndComesAndGoes()
    {
        using var repo = TempRepo.CreateWithInitialCommit();
        WithRepo(repo, 1100, 700, 1f, (session, app) =>
        {
            var list = ChangeList(app);
            Assert.NotNull(session.Window.FindByText("No changes"));
            var empty = list.Children.First(c => c.Children.Count > 0);
            Assert.Equal(52f + empty.Children[0].Layout.AbsoluteBorderBox.Height, empty.Layout.AbsoluteBorderBox.Height, 0.01f);

            repo.Write("late.txt", "late\n");
            Invoke(app, "RefreshAll");
            session.PumpUntil(() => session.Window.FindByText("No changes") is null, Wait);
            session.PumpFrames(2);
            Assert.NotNull(session.Window.FindByText("late.txt"));

            repo.Git("clean", "-fdq");
            Invoke(app, "RefreshAll");
            session.PumpUntil(() => session.Window.FindByText("No changes") is not null, Wait);
        });
    }

    // ── Harness ──────────────────────────────────────────────────────────

    /// <summary><paramref name="files"/> modified files in six folders, the Changes view on screen.</summary>
    private static void WithFiles(int files, Action<TempRepo, HeadlessSession, JunctionApp> body)
    {
        using var repo = TempRepo.CreateWithInitialCommit();
        for (int i = 0; i < files; i++) repo.Write($"src/area{i % 6}/file{i:000}.cs", $"line {i}\n");
        repo.Git("add", "-A");
        repo.Git("commit", "-m", "files");
        for (int i = 0; i < files; i++) repo.Write($"src/area{i % 6}/file{i:000}.cs", $"changed {i}\n");
        WithRepo(repo, 1100, 700, 1f, (session, app) => body(repo, session, app));
    }

    private static void WithRepo(TempRepo repo, int width, int height, float scale, Action<HeadlessSession, JunctionApp> body)
    {
        using var session = HeadlessSession.Create(width, height, scale);
        JunctionApp? app = null;
        try
        {
            app = new JunctionApp(session.Application, session.Window.Window, new JunctionSettingsData
            {
                RepositoryPaths = [repo.Path],
                ActiveRepoPath = repo.Path,
                Workspaces = [new WorkspaceData { Id = "w1", Name = "Tests", RepoPaths = [repo.Path] }],
                ActiveWorkspaceId = "w1",
            });
            session.Application.SetRoot(app.Mount());
            session.PumpFrames(3);
            session.Window.PressKey(KeyCode.Digit4);
            var ready = app;
            session.PumpUntil(() => ChangeList(ready) is { Children.Count: > 1 }, Wait);
            session.PumpFrames(10);
            body(session, app);
        }
        finally { app?.Dispose(); }
    }

    private static ScrollViewElement ChangeList(JunctionApp app)
    {
        var field = Field<object>(app, "_changeScrollRef");
        return (ScrollViewElement)field.GetType().GetProperty("Current")!.GetValue(field)!;
    }

    private static int RowCount(JunctionApp app) => ((System.Collections.ICollection)Field<object>(app, "_changeListRows")).Count;

    private static string CaretPath(JunctionApp app)
    {
        var caret = Field<object>(app, "_changeCaret");
        return (string)caret.GetType().GetProperty("Path")!.GetValue(caret)!;
    }

    /// <summary>The key of the caret's row, less the marks of its state.</summary>
    private static string CaretKey(JunctionApp app)
    {
        var caret = Field<object>(app, "_changeCaret");
        var type = caret.GetType();
        string section = type.GetProperty("Section")!.GetValue(caret)!.ToString()!;
        return (bool)type.GetProperty("IsFolder")!.GetValue(caret)!
            ? $"{section}:dir:{CaretPath(app)}"
            : (section == "Staged" ? "s:" : section == "Conflicted" ? "c:" : "u:") + CaretPath(app);
    }

    private static int CountElements(Element element)
    {
        int count = 1;
        foreach (var child in element.Children) count += CountElements(child);
        return count;
    }

    private static IEnumerable<AccessibilityNode> Nodes(AccessibilityNode node)
    {
        yield return node;
        foreach (var child in node.Children)
            foreach (var n in Nodes(child))
                yield return n;
    }

    private static T Field<T>(JunctionApp app, string field) =>
        (T)typeof(JunctionApp).GetField(field, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(app)!;

    private static void Invoke(JunctionApp app, string name, params object?[] args) =>
        typeof(JunctionApp).GetMethods(BindingFlags.NonPublic | BindingFlags.Instance)
            .First(m => m.Name == name && m.GetParameters().Length == args.Length).Invoke(app, args);
}
