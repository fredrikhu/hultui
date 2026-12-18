#pragma warning disable CA1416
using System.Runtime.CompilerServices;
using HultUI.Core.Accessibility;
using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Platform.Accessibility.Linux;
using Xunit;
using TextB = HultUI.Core.Builders.Text;

namespace HultUI.Headless.Tests;

/// <summary>
/// A list of composite rows (<see cref="VirtualListElement{T}.RowsAreComposite"/>) has no item nodes, so a
/// reader was told nothing of its cursor: Junction's Files, Commit and Changes lists raised no focus event on
/// a key, and a reader stayed on the list. The cursor's row (<see cref="VirtualListElement{T}.CurrentIndex"/>,
/// else the selection) is now the reader's focus while the list holds the keyboard focus, or its pane does
/// with <see cref="VirtualListElement{T}.TakesAncestorFocus"/>: one focus event a move, on the row's own node,
/// marked on the applied tree in place (no tree built), and only once the row is in the tree.
/// </summary>
public class A11yCompositeRowCursorTests
{
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_a11yCurrentRows")]
    private static extern ref List<Element> PendingRows(Window window);

    private static void Settle(HeadlessSession session)
    {
        session.PumpFrames(2);
        session.PumpFrame(TimeSpan.FromMilliseconds(150));
        session.PumpFrame(TimeSpan.FromMilliseconds(150));
    }

    /// <summary>A row of two texts, a file's name and its size, with a role and no name of its own.</summary>
    private static Element FileRow(int i)
    {
        var row = Flex.Row(gap: 8).Children(TextB.New($"file{i}.txt"), TextB.New($"{i} KB"));
        row.Role = AccessibilityRole.ListItem;
        return row;
    }

    /// <summary>A focusable list of <paramref name="count"/> composite rows, its cursor on the first, under
    /// a button.</summary>
    private static (VirtualListElement<int> List, Element Root) Files(int count = 200, Func<int, Element>? row = null)
    {
        var list = VirtualListElement<int>.New().ItemHeight(20)
            .Items(Enumerable.Range(0, count).ToArray())
            .RenderWith((i, _) => (row ?? FileRow)(i))
            .FlexGrow(1);
        list.RowsAreComposite = true;
        list.IsFocusable = true;
        list.AccessibleName = "Files";
        list.CurrentIndex = 0;
        return (list, Flex.Column().FlexGrow(1).Children(Button.New("Before"), list));
    }

    private static ElementId RowId(VirtualListElement<int> list, int index) =>
        Assert.IsAssignableFrom<Element>(((IAccessibleItemSource)list).RowOfItem(index)).Id;

    private static void Move(HeadlessSession session, VirtualListElement<int> list, int to)
    {
        list.CurrentIndex = to;
        list.ScrollIndexIntoView(to);
        session.PumpFrame();
    }

    private static (HeadlessSession Session, HeadlessUiaReader Reader, VirtualListElement<int> List) Focused(
        Func<int, Element>? row = null)
    {
        var session = HeadlessSession.Create(400, 300);
        var (list, root) = Files(row: row);
        session.Window.SetRoot(root);
        var reader = HeadlessUiaReader.Install(session.Window);
        Settle(session);
        list.Focus();
        Settle(session);
        return (session, reader, list);
    }

    [WindowsFact]
    public void ACursorMove_IsOneFocusEventOnTheRowNowCurrent_ReadByItsTexts_WithNoTreeBuilt()
    {
        var (session, reader, list) = Focused();
        using var _ = session;
        using var __ = reader;
        Assert.Equal(RowId(list, 0), reader.GetFocus());
        int trees = session.Window.AccessibilityTreesBuilt;

        for (int to = 1; to <= 4; to++)
        {
            reader.Clear();
            Move(session, list, to);

            var row = RowId(list, to);
            Assert.Equal([row], reader.FocusEvents());
            Assert.Equal(row, reader.GetFocus());
            Assert.Equal($"file{to}.txt {to} KB", reader.Name(row));
            Assert.Equal(AccessibilityRole.ListItem, reader.Node(row)!.Role);
            Assert.True(reader.HasKeyboardFocus(row));
            Assert.False(reader.HasKeyboardFocus(list.Id));
            Assert.False(reader.HasKeyboardFocus(RowId(list, to - 1)));
        }
        Assert.Equal(trees, session.Window.AccessibilityTreesBuilt);
    }

    /// <summary>A focused list of <paramref name="count"/> composite rows with <paramref name="role"/>, its cursor
    /// on the first, the rows that <paramref name="sticky"/> says held at the top, under a button; a reader
    /// listening.</summary>
    private static (HeadlessSession Session, HeadlessUiaReader Reader, VirtualListElement<int> List) Listed(
        AccessibilityRole role, int count, Func<int, int, bool>? sticky = null)
    {
        var session = HeadlessSession.Create(400, 300);
        var list = VirtualListElement<int>.New().ItemHeight(20)
            .Items(Enumerable.Range(0, count).ToArray())
            .RenderWith((i, _) =>
            {
                var row = FileRow(i);
                row.Role = role;
                return row;
            })
            .StickyRows(sticky)
            .FlexGrow(1);
        list.RowsAreComposite = true;
        list.IsFocusable = true;
        list.AccessibleName = "Files";
        list.CurrentIndex = 0;
        session.Window.SetRoot(Flex.Column().FlexGrow(1).Children(Button.New("Before"), list));
        var reader = HeadlessUiaReader.Install(session.Window);
        Settle(session);
        list.Focus();
        Settle(session);
        return (session, reader, list);
    }

    /// <summary>The place every child of the list's node in a fresh build would be told (UiaFragment.PlaceInSet),
    /// against the reader's tree as the moves left it.</summary>
    private static void AssertPlacesAsAFreshBuild(HeadlessSession session, HeadlessUiaReader reader, Element list)
    {
        static AccessibilityNode? Find(AccessibilityNode node, ElementId id) =>
            node.ElementId == id ? node : node.Children.Select(c => Find(c, id)).FirstOrDefault(n => n is not null);
        static List<(ElementId, (int, int))> Places(AccessibilityNode node) =>
            node.Children.Select(c => (c.ElementId, HultUI.Platform.Accessibility.Windows.UiaFragment.PlaceInSet(c))).ToList();
        var applied = Assert.IsType<AccessibilityNode>(Find(reader.Tree!, list.Id));
        var fresh = Assert.IsType<AccessibilityNode>(Find(session.Window.Window.BuildAccessibilityTree()!, list.Id));
        Assert.Equal(Places(fresh), Places(applied));
        Assert.Equal(Places(applied).Select(p => p.Item2), applied.Children.Select(c => reader.Place(c.ElementId)));
    }

    /// <summary>
    /// A row's place in the set is its item's among all the list's (plan 17 round 22 step 10): a folder of 64
    /// files was told "n of 17" (the rows on screen; "32 of 32" in a taller window) on every row, and a row
    /// that is a button (Junction's Changes) "0 of 0". The rows a scroll brings and a new listing are told
    /// their items too. A list with no sticky rows (Junction's Files) is one set (step 24).
    /// </summary>
    [WindowsTheory]
    [InlineData(AccessibilityRole.ListItem)]
    [InlineData(AccessibilityRole.TreeItem)]
    [InlineData(AccessibilityRole.Button)]
    public void ARowsPlaceInTheSet_IsItsItemAmongAllTheLists(AccessibilityRole role)
    {
        var (session, reader, list) = Listed(role, 64);
        using var _ = session;
        using var __ = reader;

        Assert.Equal((1, 64), reader.Place(RowId(list, 0)));
        Assert.Equal((6, 64), reader.Place(RowId(list, 5)));

        // Down to 40, a key a move: the rows the scroll brought.
        for (int to = 1; to <= 40; to++) Move(session, list, to);
        Settle(session);
        Assert.Equal(RowId(list, 40), reader.GetFocus());
        Assert.Equal((41, 64), reader.Place(RowId(list, 40)));
        Assert.Equal((33, 64), reader.Place(RowId(list, 32)));
        Assert.Null(((IAccessibleItemSource)list).RowOfItem(17));
        AssertPlacesAsAFreshBuild(session, reader, list);

        // A longer listing: the same rows, other numbers.
        list.Items = Enumerable.Range(0, 80).ToArray();
        Settle(session);
        Assert.Equal((41, 80), reader.Place(RowId(list, 40)));
        Assert.Equal((33, 80), reader.Place(RowId(list, 32)));
        AssertPlacesAsAFreshBuild(session, reader, list);
    }

    /// <summary>
    /// A sticky row is a section's header (plan 17 round 22 step 24): a row is counted among its section's
    /// rows, the ones between the header before it and the next, and a header is in no set, whatever its
    /// role, as a native list with groups counts its items within their group. Junction's Changes rows were
    /// counted among every row, the headers too: "f01.txt … 3 of 66" with 64 changed files and none staged.
    /// The rows a scroll brings, the header held above them, a new listing and an empty section are told so
    /// too, the same as a fresh build tells them.
    /// </summary>
    [WindowsTheory]
    [InlineData(AccessibilityRole.ListItem)]
    [InlineData(AccessibilityRole.TreeItem)]
    [InlineData(AccessibilityRole.Button)]
    public void ARowsPlaceInTheSet_IsItsItemAmongItsSections_AHeaderInNone(AccessibilityRole role)
    {
        // Headers at 0, 16, 32 and 48: four sections of 15 rows.
        var (session, reader, list) = Listed(role, 64, (_, i) => i % 16 == 0);
        using var _ = session;
        using var __ = reader;

        Assert.Equal((0, 0), reader.Place(RowId(list, 0)));
        Assert.Equal((1, 15), reader.Place(RowId(list, 1)));
        Assert.Equal((5, 15), reader.Place(RowId(list, 5)));
        Assert.Equal((15, 15), reader.Place(RowId(list, 15)));
        Assert.Equal((0, 0), reader.Place(RowId(list, 16)));
        AssertPlacesAsAFreshBuild(session, reader, list);

        // Down to 40, a key a move: the rows the scroll brought, and the section's header held above them.
        for (int to = 1; to <= 40; to++) Move(session, list, to);
        Settle(session);
        Assert.Equal(RowId(list, 40), reader.GetFocus());
        Assert.Equal((8, 15), reader.Place(RowId(list, 40)));
        Assert.Equal((1, 15), reader.Place(RowId(list, 33)));
        Assert.Equal((0, 0), reader.Place(RowId(list, 32)));
        // Row 16 is held above the rows on screen, which start past it; row 17 is gone.
        Assert.Null(((IAccessibleItemSource)list).RowOfItem(17));
        Assert.Equal((0, 0), reader.Place(RowId(list, 16)));
        AssertPlacesAsAFreshBuild(session, reader, list);

        // Another listing: an empty section (headers at 32 and 33), then a last section of 46 rows.
        list.StickyRowFor = (_, i) => i is 0 or 32 or 33;
        list.Items = Enumerable.Range(0, 80).ToArray();
        Settle(session);
        Assert.Equal((0, 0), reader.Place(RowId(list, 32)));
        Assert.Equal((0, 0), reader.Place(RowId(list, 33)));
        Assert.Equal((7, 46), reader.Place(RowId(list, 40)));
        AssertPlacesAsAFreshBuild(session, reader, list);
    }

    [WindowsFact]
    public void ARowWithANameOfItsOwn_IsReadByIt()
    {
        var (session, reader, list) = Focused(i =>
        {
            var row = FileRow(i);
            row.AccessibleName = $"File {i}";
            return row;
        });
        using var _ = session;
        using var __ = reader;
        reader.Clear();

        Move(session, list, 3);

        Assert.Equal([RowId(list, 3)], reader.FocusEvents());
        Assert.Equal("File 3", reader.Name(RowId(list, 3)));
    }

    [WindowsFact]
    public void ARowScrolledIntoViewByTheMove_IsFocusedOnceItIsInTheTree()
    {
        var (session, reader, list) = Focused();
        using var _ = session;
        using var __ = reader;
        // A move that scrolled just before: the layout refresh it brought is less than its 100 ms old, so
        // the next scroll's rows come in with the refresh after it, frames after the move.
        Move(session, list, 16);
        Assert.Null(((IAccessibleItemSource)list).RowOfItem(60));
        reader.Clear();

        list.CurrentIndex = 60;
        list.ScrollIndexIntoView(60);
        session.PumpFrame(TimeSpan.FromMilliseconds(16));
        var row = RowId(list, 60);
        Assert.Null(reader.Node(row));   // realized, and not in the tree yet
        Assert.Empty(reader.FocusEvents());   // so the reader stays where it was
        for (int i = 0; i < 12; i++)
        {
            session.PumpFrame(TimeSpan.FromMilliseconds(16));
            // Never on anything but the row, and never before the row's node is there.
            foreach (var id in reader.FocusEvents())
                Assert.NotNull(reader.Node(Assert.IsType<ElementId>(id)));
        }

        Assert.Equal([row], reader.FocusEvents());
        Assert.Equal(row, reader.GetFocus());
        Assert.Equal("file60.txt 60 KB", reader.Name(row));
        // The row came into the tree (a structure change) before the focus event that went to it.
        var raised = reader.Raised.ToList();
        int focusAt = raised.FindIndex(e => e.Kind == HeadlessUiaEventKind.Event && e.Id == HeadlessUiaReader.FocusChangedEvent);
        Assert.Contains(raised.Take(focusAt), e => e.Kind == HeadlessUiaEventKind.Structure);
    }

    [WindowsFact]
    public void APaneThatHoldsTheFocus_HasItsListsCursorRowAsTheReadersFocus()
    {
        using var session = HeadlessSession.Create(400, 300);
        var (list, _) = Files();
        list.IsFocusable = false;
        list.TakesAncestorFocus = true;
        var pane = Flex.Column().FlexGrow(1).Children(TextB.New("Name  Size"), list);
        pane.IsFocusable = true;
        pane.Role = AccessibilityRole.Group;
        pane.AccessibleName = "Left pane";
        session.Window.SetRoot(Flex.Column().FlexGrow(1).Children(Button.New("Before"), pane));
        using var reader = HeadlessUiaReader.Install(session.Window);
        Settle(session);
        pane.Focus();
        Settle(session);
        Assert.Equal(RowId(list, 0), reader.GetFocus());
        int trees = session.Window.AccessibilityTreesBuilt;

        reader.Clear();
        Move(session, list, 2);

        Assert.Equal([RowId(list, 2)], reader.FocusEvents());
        Assert.False(reader.HasKeyboardFocus(pane.Id));
        Assert.Equal(trees, session.Window.AccessibilityTreesBuilt);
    }

    [WindowsFact]
    public void WithNoCursorKept_TheSelectionIsTheCursor()
    {
        var (session, reader, list) = Focused();
        using var _ = session;
        using var __ = reader;
        list.CurrentIndex = -1;
        list.SelectedIndex = 0;
        Settle(session);
        reader.Clear();

        list.SelectedIndex = 2;
        session.PumpFrame();

        Assert.Equal([RowId(list, 2)], reader.FocusEvents());
        Assert.Equal(RowId(list, 2), reader.GetFocus());
    }

    [WindowsFact]
    public void ARowWithNoNodeOfItsOwn_LeavesTheFocusOnTheList()
    {
        var (session, reader, list) = Focused(i => Flex.Row(gap: 8).Children(TextB.New($"file{i}.txt"), TextB.New($"{i} KB")));
        using var _ = session;
        using var __ = reader;
        Assert.Equal(list.Id, reader.GetFocus());
        reader.Clear();

        Move(session, list, 2);

        Assert.Empty(reader.FocusEvents());
        Assert.Equal(list.Id, reader.GetFocus());
    }

    [Fact]
    public void WithNoClient_AMoveMakesNothingForAReader()
    {
        using var session = HeadlessSession.Create(400, 300);
        var (list, root) = Files();
        session.Window.SetRoot(root);
        Settle(session);
        list.Focus();
        Settle(session);
        Move(session, list, 1);   // warm

        for (int to = 2; to <= 5; to++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            list.CurrentIndex = to;
            Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
            Assert.Empty(PendingRows(session.Window.Window));
            session.PumpFrame();
        }
        Assert.Equal(0, session.Window.AccessibilityTreesBuilt);
    }

    // ── AT-SPI ──

    /// <summary>Forwards everything to a real bridge, reported active whether or not a client listens.</summary>
    private sealed class Active(IAccessibilityBridge inner) : IAccessibilityBridge
    {
        public bool IsActive => true;
        public void ApplyChanges(TreeDiff diff, AccessibilityNode root) => inner.ApplyChanges(diff, root);
        public void ApplyPatchedProperties(TreeDiff patch, AccessibilityNode root) => inner.ApplyPatchedProperties(patch, root);
        public void NotifyFocusChanged(AccessibilityNode? focused) => inner.NotifyFocusChanged(focused);
        public void NotifyFocusChanged(AccessibilityNode? focused, AccessibilityNode? previous) => inner.NotifyFocusChanged(focused, previous);
        public void NotifyChangesApplied(AccessibilityNode root) => inner.NotifyChangesApplied(root);
        public void NotifyWindowActivated() => inner.NotifyWindowActivated();
        public void Announce(AccessibilityNode? source, string text, AnnouncementPoliteness politeness) =>
            inner.Announce(source, text, politeness);
    }

    private sealed class Signals : IAtSpiSignals
    {
        public readonly List<string> Lines = [];
        private static string Short(string path) => path[(path.LastIndexOf('/') + 1)..];
        public void EmitChildrenChanged(string parentPath, string childPath, int index, bool isAdd) => Lines.Add($"children-changed {Short(childPath)}");
        public void EmitPropertyChange(string path, string atSpiProperty, string newValue) => Lines.Add($"property-change:{atSpiProperty} {Short(path)}");
        public void EmitValueChanged(string path, double value) => Lines.Add($"property-change:accessible-value {Short(path)}");
        public void EmitRoleChange(string path, uint role) => Lines.Add($"property-change:accessible-role {Short(path)}");
        public void EmitStateChanged(string path, string state, bool active) => Lines.Add($"state-changed:{state} {Short(path)} {(active ? 1 : 0)}");
        public void EmitTextChanged(string path, bool insert, int offset, string text) => Lines.Add($"text-changed {Short(path)}");
        public void EmitTextCaretMoved(string path, int offset) => Lines.Add($"text-caret-moved {Short(path)}");
        public void EmitTextSelectionChanged(string path) => Lines.Add($"text-selection-changed {Short(path)}");
        public void EmitAnnouncement(string path, string text, int politeness) => Lines.Add($"announcement {Short(path)}");
        public void EmitCacheAdd(IAtSpiTree tree, AtSpiAccessible node) => Lines.Add($"cache-add {Short(node.Path)}");
        public void EmitCacheRemove(string path) => Lines.Add($"cache-remove {Short(path)}");

        public List<string> Focus() => Lines.Where(l => l.StartsWith("state-changed:focused", StringComparison.Ordinal)).ToList();
    }

    private static string Focused(ElementId id, bool on) => $"state-changed:focused {id.Value} {(on ? 1 : 0)}";

    [Fact]
    public void ATSPI_ACursorMove_MovesTheFocusedStateToTheRowNowCurrent()
    {
        using var session = HeadlessSession.Create(400, 300);
        var signals = new Signals();
        using var bridge = new LinuxAccessibilityBridge(signals);
        session.Window.InstallAccessibilityBridge(new Active(bridge));
        var (list, root) = Files();
        session.Window.SetRoot(root);
        Settle(session);
        list.Focus();
        Settle(session);
        Assert.True(((IAtSpiTree)bridge).Find(AtSpiAccessible.PathFor(RowId(list, 0)))!.Focused);
        int trees = session.Window.AccessibilityTreesBuilt;
        signals.Lines.Clear();

        Move(session, list, 1);

        Assert.Equal([Focused(RowId(list, 0), false), Focused(RowId(list, 1), true)], signals.Focus());
        var row = ((IAtSpiTree)bridge).Find(AtSpiAccessible.PathFor(RowId(list, 1)))!;
        Assert.True(row.Focused);
        Assert.Equal("file1.txt 1 KB", row.Name);
        Assert.Equal(trees, session.Window.AccessibilityTreesBuilt);
    }
}
