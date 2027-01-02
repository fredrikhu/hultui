#pragma warning disable CA1416
using System.Runtime.InteropServices;
using HultUI.Core.Accessibility;
using HultUI.Core.Builders;
using HultUI.Core.Components;
using HultUI.Core.Elements;
using HultUI.Core.Primitives;
using HultUI.Core.Reactivity;
using HultUI.Platform.Accessibility.Windows;
using Xunit;

namespace HultUI.Headless.Tests;

/// <summary>
/// A <see cref="TableView{T}"/> to a screen reader (plan 25, step 3.2): a table of rows, each row's cells by
/// their columns. The cells are in no tree, but for those of the row that holds the focus; a bridge makes one
/// when a reader asks. The keyboard moves by row, as in a WPF list with columns, and the reader's own cursor
/// by cell.
/// </summary>
public sealed class TableAccessibilityTests : IDisposable
{
    public TableAccessibilityTests() => AccessibilityClients.Force = true;
    public void Dispose() => AccessibilityClients.Force = null;

    private sealed record Entry(string Name, long Size);

    /// <summary>Name (frozen), Size, a column of buttons with no text, Kind and a wide Notes: 120 + 90 + 80 +
    /// 110 + 300 px, in a list 400 px wide, whose header is the list's own.</summary>
    private sealed class Page(int count, bool headerInList = true, bool editable = false) : Component
    {
        public readonly Entry[] Entries = [.. Enumerable.Range(0, count).Select(i => new Entry($"f{i}.txt", 100 + i))];
        public readonly Dictionary<string, ButtonElement> Buttons = [];
        public int Selected = 1;

        private TableView<Entry>? _table;
        public TableView<Entry> Table => _table ??= new(
        [
            new TableColumn<Entry> { Id = "name", Header = "Name", Width = 120, Frozen = headerInList, Text = e => e.Name,
                Compare = (a, b) => string.CompareOrdinal(a.Name, b.Name) },
            new TableColumn<Entry> { Id = "size", Header = "Size", Width = 90, Align = ColumnAlign.End, Text = e => $"{e.Size} B",
                Compare = (a, b) => a.Size.CompareTo(b.Size) },
            new TableColumn<Entry> { Id = "open", Header = "Action", Width = 80, Cell = e =>
                Buttons[e.Name] = Button.New("Open").OnClick(_ => { }) },
            new TableColumn<Entry> { Id = "kind", Header = "Kind", Width = 110, Text = _ => "File" },
            new TableColumn<Entry> { Id = "notes", Header = "Notes", Width = 300, Text = e => "about " + e.Name,
                SetText = editable ? (_, _) => { } : null, CanEdit = e => e.Size != 101 },
        ], MarkDirty);

        public override Element Build()
        {
            var list = headerInList ? Table.List(Entries) : Table.Body(Entries);
            list.SelectedIndex(Selected).FlexGrow(1);
            list.IsFocusable = true;
            return Flex.Column().FlexGrow(1).Children(headerInList ? [list] : [Table.Header(), list]);
        }
    }

    private sealed class Active(IAccessibilityBridge inner) : IAccessibilityBridge, IEagerItemsLimit
    {
        public int MaxEagerVirtualItems => AccessibilityTreeBuilder.MaxEagerVirtualItemsOf(inner);
        public bool IsActive => true;
        public AccessibilityNode? Root { get; private set; }
        public void ApplyChanges(TreeDiff diff, AccessibilityNode root) { Root = root; inner.ApplyChanges(diff, root); }
        public void ApplyPatchedProperties(TreeDiff patch, AccessibilityNode root) { Root = root; inner.ApplyPatchedProperties(patch, root); }
        public void NotifyFocusChanged(AccessibilityNode? focused) => inner.NotifyFocusChanged(focused);
        public void NotifyFocusChanged(AccessibilityNode? focused, AccessibilityNode? previous) => inner.NotifyFocusChanged(focused, previous);
        public void NotifyChangesApplied(AccessibilityNode root) => inner.NotifyChangesApplied(root);
    }

    private sealed class Rig : IDisposable
    {
        private readonly TestHwnd _hwnd = TestHwnd.Create();
        private readonly Active _active;
        public readonly HeadlessSession Session = HeadlessSession.Create(400, 300);
        public readonly WindowsAccessibilityBridge Bridge;
        public readonly List<UiaRaised> Raised = [];
        public readonly Page Page;
        public readonly ComponentHost Host;

        public Rig(int count = 50, bool headerInList = true, bool editable = false)
        {
            var window = Session.Window.Window;
            var router = new AccessibilityActionRouter(window);
            var host = new UiaHostBridge(window, router);
            window.SetUiaHostBridge(host);
            window.SetActionRouter(router);
            Bridge = new WindowsAccessibilityBridge(_hwnd.Handle, host);
            Page = new Page(count, headerInList, editable);
            Host = Page.Mount();
            Session.Window.SetRoot(Host);
            Session.Window.InstallAccessibilityBridge(_active = new Active(Bridge));
            Session.PumpFrames(3);
            Bridge.Raised = Raised.Add;
        }

        public VirtualListElement<Entry> List => LayoutProbe.Descendants<VirtualListElement<Entry>>(Host).Single();
        public ElementId TableId => List.Id;
        public AccessibilityNode Table => _active.Root!.Find(TableId)!;
        public AccessibilityNode Row(int i) => Table.Children[i];

        /// <summary>The realized row's cell element in column <paramref name="column"/>.</summary>
        public Element CellElement(int row, int column) =>
            List.Children.OfType<TableView<Entry>.RowElement>()
                .Single(r => Math.Abs(r.Layout.AbsoluteBorderBox.Y - (List.Layout.AbsoluteContentBox.Y + List.HeaderHeightForTest() + row * 28f)) < 1f)
                .Children[column];

        public Cell? CellAt(int row, int column)
        {
            var grid = Pattern<UiaTableProvider>(UiaInterop.UIA_GridPatternId);
            grid.GetItem(row, column, out var cell);
            return Read(cell);
        }

        /// <summary>Until a scroll is told: a reader hears of one once it is over.</summary>
        public void Settle()
        {
            Session.PumpFrames(2);
            Session.PumpFrame(TimeSpan.FromMilliseconds(150));
            Session.PumpFrame(TimeSpan.FromMilliseconds(150));
        }

        public T Pattern<T>(int id) where T : class
        {
            var native = Bridge.NativeFragment(TableId);
            try
            {
                ((INativeSimple)NativeProvider.LogicOf(native)!).GetPatternProvider(id, out var pattern);
                Assert.NotEqual(IntPtr.Zero, pattern);
                try { return Assert.IsType<T>(NativeProvider.LogicOf(pattern)); }
                finally { Marshal.Release(pattern); }
            }
            finally { Marshal.Release(native); }
        }

        public Cell? At(float x, float y)
        {
            var root = Bridge.NativeRootFragmentRoot();
            try
            {
                var screen = Bridge.ToScreen(new Rect(x, y, 0, 0));
                ((INativeFragmentRoot)NativeProvider.LogicOf(root)!).ElementProviderFromPoint(screen.X, screen.Y, out var hit);
                return Read(hit);
            }
            finally { Marshal.Release(root); }
        }

        public void Dispose()
        {
            Bridge.Dispose();
            Session.Dispose();
            _hwnd.Dispose();
        }
    }

    /// <summary>What a client reads of a provider, and where it gets from it.</summary>
    private sealed class Cell(object logic)
    {
        public object Logic => logic;
        private INativeSimple Simple => (INativeSimple)logic;
        private INativeFragment Fragment => (INativeFragment)logic;

        public string? Name => Property(UiaInterop.UIA_NamePropertyId) as string;
        public int Type => (int)Property(UiaInterop.UIA_ControlTypePropertyId)!;
        public bool Offscreen => (bool)Property(UiaInterop.UIA_IsOffscreenPropertyId)!;

        private object? Property(int id)
        {
            Assert.Equal(0, Simple.GetPropertyValue(id, out var v));
            try
            {
                return v.Vt switch
                {
                    UiaVariant.VT_BSTR => v.AsString(),
                    UiaVariant.VT_I4 => v.IntValue,
                    UiaVariant.VT_BOOL => v.ShortValue != 0,
                    _ => null,
                };
            }
            finally { v.Free(); }
        }

        public Rect Box
        {
            get
            {
                Fragment.GetBoundingRectangle(out var r);
                return new Rect((float)r.Left, (float)r.Top, (float)r.Width, (float)r.Height);
            }
        }

        public Cell? Go(int direction)
        {
            Assert.Equal(0, Fragment.Navigate(direction, out var next));
            return Read(next);
        }

        public T? Pattern<T>(int id) where T : class
        {
            Assert.Equal(0, Simple.GetPatternProvider(id, out var pattern));
            if (pattern == IntPtr.Zero) return null;
            try { return Assert.IsAssignableFrom<T>(NativeProvider.LogicOf(pattern)); }
            finally { Marshal.Release(pattern); }
        }

        public (int Row, int Column) Place
        {
            get
            {
                var item = Pattern<INativeGridItem>(UiaInterop.UIA_GridItemPatternId)!;
                item.GetRow(out int row);
                item.GetColumn(out int column);
                return (row, column);
            }
        }

        public string?[] Headers()
        {
            Pattern<INativeTableItem>(UiaInterop.UIA_TableItemPatternId)!.GetColumnHeaderItems(out var array);
            return Names(array);
        }

        public int[] RuntimeId
        {
            get
            {
                Fragment.GetRuntimeId(out var array);
                try
                {
                    SafeArrayGetUBound(array, 1, out int last);
                    var id = new int[last + 1];
                    SafeArrayAccessData(array, out var data);
                    Marshal.Copy(data, id, 0, id.Length);
                    SafeArrayUnaccessData(array);
                    return id;
                }
                finally { SafeArrayDestroy(array); }
            }
        }
    }

    private static Cell? Read(IntPtr provider)
    {
        if (provider == IntPtr.Zero) return null;
        try { return new Cell(NativeProvider.LogicOf(provider)!); }
        finally { Marshal.Release(provider); }
    }

    private static string?[] Names(IntPtr array)
    {
        try
        {
            SafeArrayGetUBound(array, 1, out int last);
            var names = new string?[last + 1];
            SafeArrayAccessData(array, out var data);
            for (int i = 0; i < names.Length; i++)
                names[i] = new Cell(NativeProvider.LogicOf(Marshal.ReadIntPtr(data, i * IntPtr.Size))!).Name;
            SafeArrayUnaccessData(array);
            return names;
        }
        finally { SafeArrayDestroy(array); }
    }

    [DllImport("oleaut32.dll")] private static extern int SafeArrayGetUBound(IntPtr psa, uint dim, out int bound);
    [DllImport("oleaut32.dll")] private static extern int SafeArrayAccessData(IntPtr psa, out IntPtr data);
    [DllImport("oleaut32.dll")] private static extern int SafeArrayUnaccessData(IntPtr psa);
    [DllImport("oleaut32.dll")] private static extern int SafeArrayDestroy(IntPtr psa);

    private static int CountNodes(AccessibilityNode node) => 1 + node.Children.Sum(CountNodes);

    // ── The tree ──

    [Fact]
    public void TheListIsATable_OfRowsNamedAsBefore_WithNoNodeForACell()
    {
        using var session = HeadlessSession.Create(400, 300);
        var page = new Page(50);
        session.Window.SetRoot(page.Mount());
        session.PumpFrames(2);

        var table = session.Window.Window.BuildAccessibilityTree()!.Find(AccessibilityRole.Table)!;
        Assert.Equal(50, table.Children.Count);
        Assert.All(table.Children, row => Assert.Equal((AccessibilityRole.Row, 0), (row.Role, row.Children.Count)));
        Assert.Equal(page.Table.RowLabel(page.Entries[2]), table.Children[2].Name);
        Assert.True(table.Children[1].IsSelected);
        Assert.Equal(["Name", "Size", "Action", "Kind", "Notes"],
            Enumerable.Range(0, table.Columns!.Count).Select(table.Columns.HeaderOf));
    }

    [WindowsFact]
    public void AListAnAppNamesAList_StaysOne()
    {
        using var rig = new Rig();
        rig.List.Role = AccessibilityRole.List;
        rig.Session.PumpFrames(2);
        Assert.Equal((AccessibilityRole.List, AccessibilityRole.ListItem), (rig.Table.Role, rig.Row(0).Role));
        Assert.Null(rig.Table.Columns);
        Assert.Null(rig.Bridge.TableOf(rig.TableId));
    }

    [WindowsFact]
    public void TheRowThatHoldsTheFocus_HasNodesForItsCells_AndLosesThemWithIt()
    {
        using var rig = new Rig();
        rig.Page.Buttons["f2.txt"].Focus();
        rig.Session.PumpFrames(2);

        var row = rig.Row(2);
        var cells = Descendants(row).Where(n => n.Role == AccessibilityRole.Cell).ToArray();
        Assert.Equal([0, 1, 2, 3, 4], cells.Select(c => c.Column));
        Assert.Equal(["f2.txt", "102 B", "Open", "File", "about f2.txt"], cells.Select(c => c.Name));
        // A cell's text is its name; a control in one is under it.
        Assert.Equal([0, 0, 1, 0, 0], cells.Select(c => c.Children.Count));
        Assert.True(cells[2].Children[0] is { Role: AccessibilityRole.Button, IsFocused: true });
        Assert.All(rig.Table.Children, r => Assert.True(r.ElementId == row.ElementId || r.Children.Count == 0));

        rig.List.Focus();
        rig.Session.PumpFrames(2);
        Assert.Empty(rig.Row(2).Children);
    }

    private static IEnumerable<AccessibilityNode> Descendants(AccessibilityNode node) =>
        node.Children.SelectMany(c => Descendants(c).Prepend(c));

    // ── UI Automation ──

    [WindowsFact]
    public void ATable_OffersItsRowsAndColumns_AndItsHeaders()
    {
        using var rig = new Rig();
        var grid = rig.Pattern<UiaTableProvider>(UiaInterop.UIA_GridPatternId);
        grid.GetRowCount(out int rows);
        grid.GetColumnCount(out int columns);
        Assert.Equal((50, 5), (rows, columns));

        rig.Page.Table.SortBy("size", SortDirection.Descending);
        rig.Session.PumpFrames(2);
        var table = rig.Pattern<UiaTableProvider>(UiaInterop.UIA_TablePatternId);
        table.GetColumnHeaders(out var headers);
        Assert.Equal(["Name", "Size, sorted descending", "Action", "Kind", "Notes"], Names(headers));
        table.GetRowHeaders(out var none);
        Assert.Empty(Names(none));

        rig.Pattern<UiaSelectionProvider>(UiaInterop.UIA_SelectionPatternId);
        rig.Pattern<UiaItemContainerProvider>(UiaInterop.UIA_ItemContainerPatternId);
        Assert.Equal((UiaInterop.UIA_DataGridControlTypeId, UiaInterop.UIA_DataItemControlTypeId),
            (UiaFragment.MapControlType(rig.Table.Role), UiaFragment.MapControlType(rig.Row(0).Role)));
    }

    /// <summary>A row's cells by the steps a reader takes, the same whether the row has a node (50 rows) or
    /// is served on demand (UI Automation's limit is 200).</summary>
    [WindowsTheory]
    [InlineData(50)]
    [InlineData(1_000)]
    public void ARowsCells_AreReachedFromIt_AndSayTheirPlace(int count)
    {
        using var rig = new Rig(count);
        Assert.Equal(count > 200, rig.Table.IsVirtualItemContainer);
        var row = Read(rig.Bridge.NativeRow(rig.TableId, 3))!;
        Assert.Equal((rig.Page.Table.RowLabel(rig.Page.Entries[3]), UiaInterop.UIA_DataItemControlTypeId), (row.Name, row.Type));

        var cell = row.Go(UiaInterop.NavigateDirection_FirstChild)!;
        var said = new List<(string?, int, (int, int), string?)>();
        for (var at = cell; at is not null; at = at.Go(UiaInterop.NavigateDirection_NextSibling))
            said.Add((at.Name, at.Type, at.Place, at.Headers().Single()));
        const int text = UiaInterop.UIA_TextControlTypeId;
        Assert.Equal(
        [
            ("f3.txt", text, (3, 0), "Name"), ("103 B", text, (3, 1), "Size"), ("Open", text, (3, 2), "Action"),
            ("File", text, (3, 3), "Kind"), ("about f3.txt", text, (3, 4), "Notes"),
        ], said);

        var last = row.Go(UiaInterop.NavigateDirection_LastChild)!;
        Assert.Equal((3, 4), last.Place);
        Assert.Equal((3, 3), last.Go(UiaInterop.NavigateDirection_PreviousSibling)!.Place);
        Assert.Null(cell.Go(UiaInterop.NavigateDirection_PreviousSibling));
        Assert.Equal(row.Name, last.Go(UiaInterop.NavigateDirection_Parent)!.Name);
        // A cell is known by its row's id and its column's number.
        Assert.Equal([.. row.RuntimeId, 4], last.RuntimeId);

        Assert.Equal("about f40.txt", rig.CellAt(40, 4)!.Name);
        Assert.Null(rig.CellAt(count, 0));
        Assert.Null(rig.CellAt(0, 5));
        Assert.Null(rig.CellAt(-1, 0));
    }

    /// <summary>A long list with no columns has items with nothing under them, as before.</summary>
    [WindowsFact]
    public void AListsItems_HaveNoCells()
    {
        using var rig = new Rig(1_000);
        rig.List.Role = AccessibilityRole.List;
        rig.Session.PumpFrames(2);
        var item = Read(rig.Bridge.NativeVirtualItem(rig.TableId, 3))!;
        Assert.Equal(UiaInterop.UIA_ListItemControlTypeId, item.Type);
        Assert.Null(item.Go(UiaInterop.NavigateDirection_FirstChild));
    }

    [WindowsTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void ACellIsWhereItIsDrawn(bool headerInList)
    {
        using var rig = new Rig(headerInList: headerInList);
        for (int column = 0; column < 5; column++)
        {
            var drawn = rig.Bridge.ToScreen(rig.CellElement(2, column).WindowBorderBox);
            var told = rig.CellAt(2, column)!.Box;
            Assert.Equal(drawn.X, told.X, 1f);
            Assert.Equal(drawn.Y, told.Y, 1f);
            Assert.Equal(drawn.Width, told.Width, 1f);
            Assert.Equal(drawn.Height, told.Height, 1f);
        }
    }

    /// <summary>The frozen column is drawn at the table's start however far the rest is scrolled under it, and
    /// what is under it or past the table's end is out of view.</summary>
    [WindowsFact]
    public void ScrolledSideways_TheFrozenCellStays_AndTheOnesUnderItAreOffscreen()
    {
        using var rig = new Rig();
        Assert.Equal([false, false, false, false, true], Enumerable.Range(0, 5).Select(c => rig.CellAt(2, c)!.Offscreen));
        var frozen = rig.CellAt(2, 0)!.Box;

        rig.List.ScrollOffsetX = 170;   // past Size and Action
        rig.Settle();
        Assert.Equal(frozen.X, rig.CellAt(2, 0)!.Box.X, 1f);
        Assert.Equal([false, true, true, false, false], Enumerable.Range(0, 5).Select(c => rig.CellAt(2, c)!.Offscreen));
        // Under the pointer: the frozen cell over what is scrolled under it.
        float y = rig.CellElement(2, 0).WindowBorderBox.Y + 10;
        Assert.Equal((2, 0), rig.At(60, y)!.Place);
        Assert.Equal((2, 3), rig.At(150, y)!.Place);
        // A row far down the list is out of view, whatever its column.
        Assert.True(rig.CellAt(40, 0)!.Offscreen);
    }

    [WindowsFact]
    public void ACellBroughtIntoView_IsClearOfTheFrozenColumn()
    {
        using var rig = new Rig(1_000);
        Show(rig.CellAt(500, 4)!);
        Assert.False(rig.CellAt(500, 4)!.Offscreen);
        float across = rig.List.ScrollOffsetX;
        Assert.True(across > 200f);

        // The next row, all of it: down to it, and no way across. It went to the row's other end.
        Show(Read(rig.Bridge.NativeRow(rig.TableId, 520))!);
        Assert.Equal(across, rig.List.ScrollOffsetX);
        Assert.False(rig.CellAt(520, 4)!.Offscreen);

        Show(rig.CellAt(501, 1)!);
        var cell = rig.CellAt(501, 1)!;
        Assert.False(cell.Offscreen);
        Assert.True(cell.Box.X >= rig.CellAt(501, 0)!.Box.Right - 1f);

        void Show(Cell of)
        {
            of.Pattern<INativeScrollItem>(UiaInterop.UIA_ScrollItemPatternId)!.ScrollIntoView();
            rig.Settle();
        }
    }

    [WindowsFact]
    public void AColumnHidden_IsToldOnTheTable_AndItsCellsAreGone()
    {
        using var rig = new Rig();
        var size = rig.CellAt(2, 1)!;
        var kind = rig.CellAt(2, 3)!;
        var id = kind.RuntimeId;
        rig.Raised.Clear();

        rig.Page.Table.SetVisible("size", false);
        rig.Session.PumpFrames(2);

        Assert.Contains(rig.Raised, r => r is { Kind: UiaRaisedKind.Structure, Id: UiaInterop.StructureChangeType_ChildrenInvalidated }
            && r.Element == rig.TableId);
        Assert.True(((IElementBound)size.Logic).Gone);
        // The others keep their id and say their new place.
        Assert.False(((IElementBound)kind.Logic).Gone);
        Assert.Equal((2, 2), kind.Place);
        Assert.Equal(("File", "Kind"), (kind.Name, kind.Headers().Single()));
        Assert.Equal(id, rig.CellAt(2, 2)!.RuntimeId);
    }

    /// <summary>A column's resize is no change of the tree: a cell's box follows it, and nothing is told but
    /// what the rows' own boxes are.</summary>
    [WindowsFact]
    public void AColumnResized_MovesTheCells_AndTellsNoStructure()
    {
        using var rig = new Rig();
        rig.Raised.Clear();
        rig.Page.Table.SetWidth("size", 150);
        rig.Session.PumpFrames(2);
        Assert.Equal(rig.Bridge.ToScreen(rig.CellElement(2, 1).WindowBorderBox).Width, rig.CellAt(2, 1)!.Box.Width, 1f);
        Assert.Equal(150f, rig.CellElement(2, 1).WindowBorderBox.Width, 1f);
        Assert.DoesNotContain(rig.Raised, r => r.Kind == UiaRaisedKind.Structure);
    }

    /// <summary>In the row that holds the focus a cell is its node's: the same place and headers, and a cell
    /// with a control in it is no text.</summary>
    [WindowsFact]
    public void TheFocusedRowsCells_AreTheirNodes()
    {
        using var rig = new Rig();
        rig.Page.Buttons["f2.txt"].Focus();
        rig.Session.PumpFrames(2);
        var cells = Enumerable.Range(0, 5).Select(c => rig.CellAt(2, c)!).ToArray();
        Assert.All(cells, c => Assert.IsType<UiaFragment>(c.Logic));
        Assert.Equal([(2, 0), (2, 1), (2, 2), (2, 3), (2, 4)], cells.Select(c => c.Place));
        Assert.Equal(["Name", "Size", "Action", "Kind", "Notes"], cells.Select(c => c.Headers().Single()));
        Assert.Equal((UiaInterop.UIA_TextControlTypeId, UiaInterop.UIA_CustomControlTypeId), (cells[1].Type, cells[2].Type));
        Assert.IsType<UiaTableCell>(rig.CellAt(3, 2)!.Logic);
    }

    /// <summary>A cell that can be edited is invoked for it, with a node or without, and no other cell is. It
    /// says no value, which would be its name again; its editor does.</summary>
    [WindowsTheory]
    [InlineData(50)]
    [InlineData(1_000)]
    public void ACellThatCanBeEdited_IsInvokedForIt(int count)
    {
        using var rig = new Rig(count, editable: true);
        Assert.Null(rig.CellAt(3, 3)!.Pattern<INativeInvoke>(UiaInterop.UIA_InvokePatternId));
        Assert.Null(rig.CellAt(1, 4)!.Pattern<INativeInvoke>(UiaInterop.UIA_InvokePatternId));   // not this row's
        Assert.Null(rig.CellAt(3, 4)!.Pattern<INativeValue>(UiaInterop.UIA_ValuePatternId));
        Assert.Equal(0, rig.CellAt(3, 4)!.Pattern<INativeInvoke>(UiaInterop.UIA_InvokePatternId)!.Invoke());
        rig.Session.PumpFrames(3);
        Assert.Equal(("notes", "f3.txt"), (rig.Page.Table.Editing!.Column.Id, rig.Page.Table.Editing.Item.Name));
        // Its row has the focus now, and so nodes for its cells.
        var cell = rig.CellAt(3, 4)!;
        Assert.IsType<UiaFragment>(cell.Logic);
        Assert.NotNull(cell.Pattern<INativeInvoke>(UiaInterop.UIA_InvokePatternId));
        var field = cell.Go(UiaInterop.NavigateDirection_FirstChild)!;
        Assert.Equal(("Notes", UiaInterop.UIA_EditControlTypeId), (field.Name, field.Type));
        Assert.NotNull(field.Pattern<INativeValue>(UiaInterop.UIA_ValuePatternId));
    }

    /// <summary>A table's keys are its app's, which move its cursor by row, and that is what a reader is
    /// told: the row, no cell.</summary>
    [WindowsFact]
    public void TheFocusIsOnARow()
    {
        using var rig = new Rig();
        rig.List.Focus();
        rig.Session.PumpFrames(2);
        rig.Raised.Clear();
        rig.List.SelectedIndex = 2;
        rig.Session.PumpFrames(2);
        Assert.Equal([VirtualItemId.For(rig.TableId, 2)], rig.Raised
            .Where(r => r.Kind == UiaRaisedKind.Event && r.Id == UiaInterop.UIA_AutomationFocusChangedEventId).Select(r => r.Element!.Value));
    }

    /// <summary>What a frame makes of a change in place is what a build makes.</summary>
    [WindowsFact]
    public void ATreeRefreshedInPlace_IsTheOneABuildMakes()
    {
        using var rig = new Rig();
        Same();
        int built = rig.Session.Window.AccessibilityTreesBuilt;
        rig.Page.Table.SetVisible("size", false);
        rig.Session.PumpFrames(2);
        Assert.Equal(built, rig.Session.Window.AccessibilityTreesBuilt);
        Same();
        rig.Page.Table.SortBy("name", SortDirection.Descending);
        Same();
        rig.Page.Table.SetVisible("size", true);
        rig.Page.Buttons["f2.txt"].Focus();
        Same();
        // Nothing but what the list tells of its columns: no build and no layout comes with it.
        rig.List.AccessibleColumns = null;
        Same();
        Assert.Equal((AccessibilityRole.List, AccessibilityRole.ListItem), (rig.Table.Role, rig.Row(0).Role));

        void Same()
        {
            rig.Session.PumpFrames(2);
            var made = rig.Session.Window.Window.BuildAccessibilityTree()!.Find(rig.TableId)!;
            Assert.Equal((made.Role, CountNodes(made)), (rig.Table.Role, CountNodes(rig.Table)));
            Assert.Same(made.Columns, rig.Table.Columns);
            Assert.Equal(Descendants(made).Select(n => (n.Role, n.Name, n.Column)),
                Descendants(rig.Table).Select(n => (n.Role, n.Name, n.Column)));
        }
    }
}

file static class TableTestExtensions
{
    /// <summary>The first node of a role, in the tree's order.</summary>
    public static AccessibilityNode? Find(this AccessibilityNode node, AccessibilityRole role)
    {
        if (node.Role == role) return node;
        foreach (var child in node.Children)
            if (child.Find(role) is { } found) return found;
        return null;
    }

    public static AccessibilityNode? Find(this AccessibilityNode node, ElementId id)
    {
        if (node.ElementId == id) return node;
        foreach (var child in node.Children)
            if (child.Find(id) is { } found) return found;
        return null;
    }

    /// <summary>How high a list's own header is; 0 for a list with none.</summary>
    public static float HeaderHeightForTest<T>(this VirtualListElement<T> list) =>
        ((IAccessibleItemSource)list).ItemBounds(0)?.Top ?? 0f;
}
