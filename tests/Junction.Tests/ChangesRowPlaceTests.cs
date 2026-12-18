using System.Runtime.Versioning;
using HultUI.Core.Accessibility;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Headless;
using Xunit;
using static Junction.Tests.RowMenuKeyTests;

namespace Junction.Tests;

/// <summary>
/// A Changes row is counted within its section (plan 17 round 22 step 24). Plan 24's readers heard every row
/// counted among all the list's rows, the section headers too: with 64 changed files and none staged,
/// "f01.txt, modified, 1 added, 1 removed 3 of 66" … "66 of 66" (NVDA and Narrator). The headers are the
/// list's sticky rows, so a row is now counted among the rows between its header and the next, as a native
/// list with groups counts its items, and a header is in no set. A header is what it was: its label and its
/// button, which the list's keys never land on, at no place.
/// </summary>
[Collection("JunctionDiff")]
public class ChangesRowPlaceTests
{
    private static string F(int i) => $"f{i:00}.txt";

    /// <summary>64 files committed and each one line changed ("1 added, 1 removed"), the first
    /// <paramref name="staged"/> staged, <c>new.txt</c> made with <paramref name="untracked"/>; the Changes view
    /// open on them with a reader listening.</summary>
    [SupportedOSPlatform("windows")]
    private static void Changes(int staged, bool untracked, Action<HeadlessSession, HeadlessUiaReader, ScrollViewElement> body)
    {
        using var repo = TempRepo.CreateWithInitialCommit();
        for (int i = 1; i <= 64; i++) repo.Write(F(i), "one\n");
        repo.Git("add", "-A");
        repo.Git("commit", "-q", "-m", "64 files");
        for (int i = 1; i <= 64; i++) repo.Write(F(i), "two\n");
        if (staged > 0) repo.Git(["add", .. Enumerable.Range(1, staged).Select(F)]);
        if (untracked) repo.Write("new.txt", "new\n");
        int items = 64 + (untracked ? 1 : 0) + 2;
        Host(repo, KeyCode.Digit4, s => Ready(s, "ChangeListItem", "SelectedIndex")
            && ((IAccessibleItemSource)List(s, "ChangeListItem")!).ItemCount == items, session =>
        {
            var list = List(session, "ChangeListItem")!;
            Assert.Same(list, session.Window.Window.FocusedElement);
            using var reader = HeadlessUiaReader.Install(session.Window);
            Pump(session);
            body(session, reader, list);
        });
    }

    private static void Pump(HeadlessSession session)
    {
        for (int i = 0; i < 6; i++) session.PumpFrame(TimeSpan.FromMilliseconds(60));
    }

    /// <summary>What a reader hears of the row a key moves the reader's focus to: its role, name and place.</summary>
    [SupportedOSPlatform("windows")]
    private static string Key(HeadlessSession session, HeadlessUiaReader reader, KeyCode key)
    {
        reader.Clear();
        session.Window.PressKey(key);
        Pump(session);
        var id = Assert.IsType<ElementId>(reader.FocusEvents().LastOrDefault());
        return Heard(reader, id);
    }

    /// <summary>What a reader hears of where its focus is: the caret's row as the view opened.</summary>
    [SupportedOSPlatform("windows")]
    private static string Focus(HeadlessUiaReader reader) => Heard(reader, Assert.IsType<ElementId>(reader.GetFocus()));

    [SupportedOSPlatform("windows")]
    private static string Heard(HeadlessUiaReader reader, ElementId id)
    {
        var (at, of) = reader.Place(id);
        return $"{reader.Node(id)?.Role} '{reader.Name(id)}' {at} of {of}";
    }

    private static string Row(int file, int at, int of) =>
        $"TreeItem '{F(file)}, modified, 1 added, 1 removed' {at} of {of}";

    /// <summary>The list node's children in the reader's tree that are no file row: the headers' labels and
    /// buttons, as heard.</summary>
    [SupportedOSPlatform("windows")]
    private static string[] Headers(HeadlessUiaReader reader, ScrollViewElement list) =>
        reader.Node(list.Id)!.Children.Where(c => c.Role != AccessibilityRole.TreeItem)
            .Select(c => Heard(reader, c.ElementId)).ToArray();

    /// <summary>Every file row the reader's tree has is in a set, never "0 of 0" or "n of 0", and counted
    /// among <paramref name="of"/>.</summary>
    [SupportedOSPlatform("windows")]
    private static void AssertRowsCountedAmong(HeadlessUiaReader reader, ScrollViewElement list, Func<string, int> of)
    {
        var rows = reader.Node(list.Id)!.Children.Where(c => c.Role == AccessibilityRole.TreeItem).ToList();
        Assert.NotEmpty(rows);
        foreach (var row in rows)
        {
            var (at, size) = reader.Place(row.ElementId);
            Assert.Equal(of(row.Name!), size);
            Assert.InRange(at, 1, size);
        }
    }

    [Fact]
    [SupportedOSPlatform("windows")]   // run everywhere; the reader is Windows' only, so the body returns elsewhere
    public void WithNoneStaged_TheFilesAreCountedAmongTheChangesSection_1To64()
    {
        if (!OperatingSystem.IsWindows()) return;   // the reader is Windows' only
        Changes(staged: 0, untracked: false, (session, reader, list) =>
        {
            // The empty Staged section gives nothing a place, and its header gives the files none.
            Assert.Equal(["Label 'STAGED · 0' 0 of 0", "Label 'CHANGES · 64' 0 of 0", "Button 'Stage all' 0 of 0"],
                Headers(reader, list));
            AssertRowsCountedAmong(reader, list, _ => 64);
            Assert.Equal(Row(1, 1, 64), Focus(reader));
            Assert.Equal(Row(2, 2, 64), Key(session, reader, KeyCode.Down));
            Assert.Equal(Row(64, 64, 64), Key(session, reader, KeyCode.End));
            Assert.Equal(Row(63, 63, 64), Key(session, reader, KeyCode.Up));
            AssertRowsCountedAmong(reader, list, _ => 64);
        });
    }

    [Fact]
    [SupportedOSPlatform("windows")]   // run everywhere; the reader is Windows' only, so the body returns elsewhere
    public void WithThreeStaged_TheStagedAreCountedAmongThree_AndTheOthersAmong61()
    {
        if (!OperatingSystem.IsWindows()) return;   // the reader is Windows' only
        Changes(staged: 3, untracked: false, (session, reader, list) =>
        {
            Assert.Equal(["Label 'STAGED · 3' 0 of 0", "Button 'Unstage all' 0 of 0", "Label 'CHANGES · 61' 0 of 0",
                "Button 'Stage all' 0 of 0"], Headers(reader, list));
            Assert.Equal(Row(1, 1, 3), Focus(reader));
            Assert.Equal(Row(2, 2, 3), Key(session, reader, KeyCode.Down));
            Assert.Equal(Row(3, 3, 3), Key(session, reader, KeyCode.Down));
            // Down from the last staged file: past the Changes header, which the keys never land on.
            Assert.Equal(Row(4, 1, 61), Key(session, reader, KeyCode.Down));
            Assert.Equal(Row(5, 2, 61), Key(session, reader, KeyCode.Down));
            Assert.Equal(Row(4, 1, 61), Key(session, reader, KeyCode.Up));
            // And back up past it into the Staged section.
            Assert.Equal(Row(3, 3, 3), Key(session, reader, KeyCode.Up));
            Assert.Equal(Row(64, 61, 61), Key(session, reader, KeyCode.End));
            AssertRowsCountedAmong(reader, list, _ => 61);
        });
    }

    [Fact]
    [SupportedOSPlatform("windows")]   // run everywhere; the reader is Windows' only, so the body returns elsewhere
    public void AnUntrackedFile_IsCountedWithTheOtherChanges()
    {
        if (!OperatingSystem.IsWindows()) return;   // the reader is Windows' only
        Changes(staged: 0, untracked: true, (session, reader, list) =>
        {
            Assert.Equal(["Label 'STAGED · 0' 0 of 0", "Label 'CHANGES · 65' 0 of 0", "Button 'Stage all' 0 of 0"],
                Headers(reader, list));
            Assert.Equal(Row(1, 1, 65), Focus(reader));
            Assert.Equal("TreeItem 'new.txt, untracked' 65 of 65", Key(session, reader, KeyCode.End));
        });
    }

    /// <summary>The places the keys left in the reader's tree (each move written in place, the rows a scroll
    /// brought by the layout refresh) are the places a full build gives: a second reader, installed fresh,
    /// builds the tree whole.</summary>
    [Fact]
    [SupportedOSPlatform("windows")]   // run everywhere; the reader is Windows' only, so the body returns elsewhere
    public void ThePlacesTheKeysLeave_AreTheOnesAFullBuildGives()
    {
        if (!OperatingSystem.IsWindows()) return;   // the reader is Windows' only
        Changes(staged: 3, untracked: false, (session, reader, list) =>
        {
            for (int i = 0; i < 6; i++) Key(session, reader, KeyCode.Down);
            Key(session, reader, KeyCode.End);
            Key(session, reader, KeyCode.Up);
            var patched = Places(reader, list);
            Assert.Contains(patched, p => p.Place == (61, 61));
            reader.Dispose();
            // A frame with nobody listening, which drops the window's tree: the pointer over a row and off
            // the window again, a tint that comes and goes.
            var box = list.WindowContentBox;
            session.Window.MoveMouse(box.X + box.Width / 2, box.Y + box.Height / 2);
            Pump(session);
            session.Window.MouseLeaveWindow();
            Pump(session);

            using var fresh = HeadlessUiaReader.Install(session.Window);
            Pump(session);
            Assert.Equal(patched, Places(fresh, list));
        });

        [SupportedOSPlatform("windows")]
        static List<(ElementId Id, (int, int) Place)> Places(HeadlessUiaReader reader, ScrollViewElement list) =>
            reader.Node(list.Id)!.Children.Select(c => (c.ElementId, reader.Place(c.ElementId))).ToList();
    }

    /// <summary>A list with no headers is one set, as it was: the Files view on 64 files reads "1 of 64" …
    /// "64 of 64".</summary>
    [Fact]
    [SupportedOSPlatform("windows")]   // run everywhere; the reader is Windows' only, so the body returns elsewhere
    public void TheFilesList_HasNoHeaders_AndCountsAllItsRows()
    {
        if (!OperatingSystem.IsWindows()) return;   // the reader is Windows' only
        using var repo = TempRepo.CreateEmpty();
        for (int i = 1; i <= 64; i++) repo.Write(F(i), "one\n");
        repo.Git("add", "-A");
        repo.Git("commit", "-q", "-m", "64 files");
        Host(repo, KeyCode.Digit7, s => Ready(s, "FileTreeRowItem", "CurrentIndex"), session =>
        {
            var list = List(session, "FileTreeRowItem")!;
            using var reader = HeadlessUiaReader.Install(session.Window);
            Pump(session);
            Assert.Equal($"TreeItem '{F(1)}' 1 of 64", Focus(reader));
            Assert.Equal($"TreeItem '{F(2)}' 2 of 64", Key(session, reader, KeyCode.Down));
            Assert.Equal($"TreeItem '{F(64)}' 64 of 64", Key(session, reader, KeyCode.End));
            Assert.All(reader.Node(list.Id)!.Children, c => Assert.Equal(64, reader.Place(c.ElementId).Of));
        });
    }
}
