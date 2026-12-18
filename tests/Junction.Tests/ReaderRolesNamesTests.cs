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

    private static IEnumerable<AccessibilityNode> Walk(AccessibilityNode node) =>
        node.Children.SelectMany(Walk).Prepend(node);
}
