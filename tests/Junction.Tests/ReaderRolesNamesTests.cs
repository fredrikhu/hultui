using HultUI.Core.Accessibility;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Headless;
using Xunit;
using static Junction.Tests.RowMenuKeyTests;

namespace Junction.Tests;

/// <summary>
/// What a reader is told Junction's lists and rows are (plan 17 round 22 step 11): the Files, Commit and
/// Changes lists of rows are trees, where a scroll view read as a pane ("Files pane" in Narrator, nothing in
/// NVDA).
/// </summary>
[Collection("JunctionDiff")]
public class ReaderRolesNamesTests
{
    /// <summary>A commit of <c>x.txt</c> and <c>src/y.cs</c>, then one line of <c>x.txt</c> changed, a line
    /// added to <c>src/y.cs</c> and <c>new.txt</c> made; <paramref name="view"/> opened and its list ready.</summary>
    private static void Hosted(KeyCode view, string item, string index, Action<HeadlessSession, ScrollViewElement> body)
    {
        using var repo = TempRepo.CreateWithInitialCommit();
        repo.Write("x.txt", "one\n");
        repo.Write("src/y.cs", "// y\n");
        repo.Git("add", "-A");
        repo.Git("commit", "-q", "-m", "Files");
        repo.Write("x.txt", "two\n");
        repo.Write("src/y.cs", "// y\n// more\n");
        repo.Write("new.txt", "new\n");
        Host(repo, view, s => Ready(s, item, index), session => body(session, List(session, item)!));
    }

    [Theory]
    [InlineData(KeyCode.Digit7, "FileTreeRowItem", "CurrentIndex", "Files")]
    [InlineData(KeyCode.Digit3, "CommitTreeRowItem", "CurrentIndex", "Files changed")]
    [InlineData(KeyCode.Digit4, "ChangeListItem", "SelectedIndex", "Changes")]
    public void AListOfRows_IsATree_NamedForWhatItHolds(KeyCode view, string item, string index, string name) =>
        Hosted(view, item, index, (session, list) =>
        {
            // The tree every bridge reads: UIA's control type and AT-SPI's role come from its role.
            var node = Walk(session.Window.AccessibilityTree).Single(n => n.ElementId == list.Id);
            Assert.Equal(AccessibilityRole.Tree, node.Role);
            Assert.Equal(name, node.Name);
            Assert.Contains(node.Children, c => c.Role == AccessibilityRole.TreeItem);
            if (!OperatingSystem.IsWindows()) return;   // the reader is Windows' only
            using var reader = HeadlessUiaReader.Install(session.Window);
            session.PumpFrames(2);
            Assert.Equal(name, reader.Name(list.Id));
        });

    /// <summary>A changed file's row is a tree item named for its file, its change and its counts, where it
    /// was a button named by its texts ("M x.txt +1 −1") at no place; its place is its item's among the
    /// Changes section's rows, the two headers (Staged, Changes) in no set (ChangesRowPlaceTests).</summary>
    [Fact]
    public void AChangedFile_IsATreeItem_NamedForItsChange_AtItsPlace() =>
        Hosted(KeyCode.Digit4, "ChangeListItem", "SelectedIndex", (session, list) =>
        {
            Element Row(string path) => list.Children.Single(c => c.Key is string k && k.StartsWith("u:" + path, StringComparison.Ordinal)
                && (k.Length == path.Length + 2 || k[path.Length + 2] == '#'));
            var expected = new (Element Row, string Name)[]
            {
                (Row("x.txt"), "x.txt, modified, 1 added, 1 removed"),
                (Row("src/y.cs"), "y.cs, modified, 1 added, 0 removed"),
                (Row("new.txt"), "new.txt, untracked"),
            };
            var tree = session.Window.AccessibilityTree;
            foreach (var (row, name) in expected)
            {
                var node = Walk(tree).Single(n => n.ElementId == row.Id);
                Assert.Equal(AccessibilityRole.TreeItem, node.Role);
                Assert.Equal(name, node.Name);
            }
            if (!OperatingSystem.IsWindows()) return;   // the reader is Windows' only
            using var reader = HeadlessUiaReader.Install(session.Window);
            session.PumpFrames(2);
            int items = ((IAccessibleItemSource)list).ItemCount - 2;
            var places = new HashSet<int>();
            foreach (var (row, name) in expected)
            {
                Assert.Equal(name, reader.Name(row.Id));
                var (at, of) = reader.Place(row.Id);
                Assert.Equal(items, of);
                Assert.InRange(at, 1, items);
                Assert.True(places.Add(at), $"{name} shares place {at}");
            }
        });

    /// <summary>An icon button is named by its tooltip less the key hint, where it was a button with no
    /// name (a tooltip is no name); the diff's list is named "Diff", where it was a list with none.</summary>
    [Fact]
    public void IconButtons_AreNamedWithoutTheirKeyHint_AndTheDiffsListIsNamedDiff() =>
        Hosted(KeyCode.Digit4, "ChangeListItem", "SelectedIndex", (session, _) =>
        {
            var diff = List(session, "DiffRow") ?? throw new Xunit.Sdk.XunitException("no diff list");
            var all = LayoutProbe.Descendants<ButtonElement>(Root(session), _ => true).ToList();
            var fullscreen = all.Single(b => b.TooltipText == "Fullscreen diff (F11)");
            var editor = all.Single(b => b.TooltipText?.StartsWith("Open in ", StringComparison.Ordinal) == true);
            var collapse = all.Single(b => b.TooltipText == "Collapse");
            string editorName = editor.TooltipText![..editor.TooltipText!.LastIndexOf(" (", StringComparison.Ordinal)];
            var expected = new (Element Element, string Name)[]
            {
                (fullscreen, "Fullscreen diff"), (editor, editorName), (collapse, "Collapse"), (diff, "Diff"),
            };
            var tree = session.Window.AccessibilityTree;
            foreach (var (element, name) in expected)
                Assert.Equal(name, Walk(tree).Single(n => n.ElementId == element.Id).Name);
            Assert.DoesNotContain("(", editorName);

            if (!OperatingSystem.IsWindows()) return;   // the reader is Windows' only
            using var reader = HeadlessUiaReader.Install(session.Window);
            session.PumpFrames(2);
            foreach (var (element, name) in expected)
                Assert.Equal(name, reader.Name(element.Id));
        });

    private static IEnumerable<AccessibilityNode> Walk(AccessibilityNode node) =>
        node.Children.SelectMany(Walk).Prepend(node);
}
