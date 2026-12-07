using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Headless;
using Xunit;
using static Junction.Tests.RowMenuKeyTests;

namespace Junction.Tests;

/// <summary>
/// The Files, Commit and Changes lists build their rows from parts (<c>RowsAreComposite</c>), so they have
/// no item nodes, and a reader was told nothing as their cursor moved: a key raised no focus event, and a
/// reader stayed on the list (plan 17 round 21, question 91). The cursor's row is now the reader's focus
/// while the list holds the keyboard focus: one focus event a key, on the row's own node, read by its name,
/// with no tree built. A folder row says its folder and how many files are in it ("src/a, 5 files"), not
/// its texts one after the other ("src/a 5 +5 −0").
/// </summary>
[Collection("JunctionDiff")]
public class ReaderCursorRowTests
{
    /// <summary>A commit of five files in <c>src/a</c> and thirty at the root, then four of them changed in
    /// the working tree; <paramref name="view"/> opened, its list focused, and a reader listening.</summary>
    private static void Hosted(KeyCode view, string item, string index, Action<HeadlessSession, ScrollViewElement, HeadlessUiaReader> body)
    {
        if (!OperatingSystem.IsWindows()) return;   // the reader is Windows' only
        using var repo = TempRepo.CreateWithInitialCommit();
        for (int i = 0; i < 30; i++) repo.Write($"file{i:00}.txt", $"line {i}\n");
        for (int i = 0; i < 5; i++) repo.Write($"src/a/x{i}.cs", $"// {i}\n");
        repo.Git("add", "-A");
        repo.Git("commit", "-q", "-m", "Files");
        foreach (var path in new[] { "file01.txt", "file02.txt", "src/a/x1.cs", "src/a/x2.cs" })
            repo.Write(path, "changed\n");
        Host(repo, view, s => Ready(s, item, index), session =>
        {
            var list = List(session, item)!;
            Assert.Same(list, session.Window.Window.FocusedElement);
            using var reader = HeadlessUiaReader.Install(session.Window);
            for (int i = 0; i < 4; i++) session.PumpFrame(TimeSpan.FromMilliseconds(100));
            body(session, list, reader);
        });
    }

    /// <summary>Presses <paramref name="key"/> and lets the frames it brings run out.</summary>
    private static void Press(HeadlessSession session, KeyCode key)
    {
        session.Window.PressKey(key);
        for (int i = 0; i < 6; i++) session.PumpFrame(TimeSpan.FromMilliseconds(40));
        for (int i = 0; i < 3; i++) session.PumpFrame(TimeSpan.FromMilliseconds(120));
    }

    /// <summary>Each key moves the cursor: one focus event, on the cursor's row, which UIA's GetFocus
    /// answers, read by a name with <paramref name="steps"/>' text in it (all of it where the step says
    /// exact); and no tree built for any of them.</summary>
    private static void Walk(HeadlessSession session, ScrollViewElement list, HeadlessUiaReader reader, string index,
        params (KeyCode Key, string Name, bool Exact)[] steps)
    {
        int trees = session.Window.AccessibilityTreesBuilt;
        foreach (var (key, name, exact) in steps)
        {
            reader.Clear();
            Press(session, key);

            var focus = reader.FocusEvents();
            var row = Row(list, Get<int>(list, index), menu: false);
            Assert.Equal([row.Id], focus);
            Assert.Equal(row.Id, reader.GetFocus());
            string heard = reader.Name(row.Id) ?? "";
            if (exact) Assert.Equal(name, heard);
            else Assert.Contains(name, heard, StringComparison.Ordinal);
        }
        Assert.Equal(trees, session.Window.AccessibilityTreesBuilt);
    }

    [Fact]
    public void Files_ACursorKey_FocusesTheRowItReaches() =>
        Hosted(KeyCode.Digit7, "FileTreeRowItem", "CurrentIndex", (session, list, reader) =>
        {
            Press(session, KeyCode.End);
            Walk(session, list, reader, "CurrentIndex",
                (KeyCode.Home, "src", true),
                (KeyCode.End, "README.md", true),
                (KeyCode.Up, "file29.txt", true),
                (KeyCode.Up, "file28.txt", true),
                (KeyCode.Down, "file29.txt", true));
        });

    [Fact]
    public void Commit_ACursorKey_FocusesTheRowItReaches_AFolderByItsNameAndFiles() =>
        Hosted(KeyCode.Digit3, "CommitTreeRowItem", "CurrentIndex", (session, list, reader) =>
        {
            Press(session, KeyCode.End);
            Walk(session, list, reader, "CurrentIndex",
                (KeyCode.Home, "src/a, 5 files", true),
                (KeyCode.Down, "x0.cs", false),
                (KeyCode.Down, "x1.cs", false),
                (KeyCode.Up, "x0.cs", false),
                (KeyCode.End, "file29.txt", false));
        });

    [Fact]
    public void Changes_ACursorKey_FocusesTheRowItReaches_AFolderByItsNameAndFiles() =>
        Hosted(KeyCode.Digit4, "ChangeListItem", "SelectedIndex", (session, list, reader) =>
        {
            Press(session, KeyCode.End);
            Walk(session, list, reader, "SelectedIndex",
                (KeyCode.Home, "src/a, 2 files", true),
                (KeyCode.Down, "x1.cs", false),
                (KeyCode.Down, "x2.cs", false),
                (KeyCode.Down, "file01.txt", false),
                (KeyCode.Up, "x2.cs", false),
                (KeyCode.End, "file02.txt", false));
        });
}
