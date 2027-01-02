using System.Text.Json;
using HultUI.Core.Accessibility;
using HultUI.Core.Builders;
using HultUI.Core.Components;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using Xunit;

namespace HultUI.Headless.Tests;

/// <summary>A <see cref="TableView{T}"/>'s columns put in another order: by dragging a header, by its menu, by keys
/// and by code, and remembered.</summary>
public sealed class TableViewOrderTests
{
    private sealed record Entry(string A, string B, string C, string D);

    private static TableColumn<Entry> Column(string id, bool canMove = true, bool frozen = false, float width = 100, bool hidden = false) => new()
    {
        Id = id, Header = id.ToUpperInvariant(), Width = width, CanMove = canMove, Frozen = frozen, HiddenByDefault = hidden,
        Text = e => id switch { "a" => e.A, "b" => e.B, "c" => e.C, _ => e.D },
        Compare = (x, y) => string.CompareOrdinal(x.A, y.A),
    };

    private sealed class Page : Component
    {
        public readonly TableView<Entry> Table;
        public int Saved;
        public float? ListWidth;
        public readonly Entry[] Entries = [new("a1", "b1", "c1", "d1"), new("a2", "b2", "c2", "d2")];

        public Page(params TableColumn<Entry>[] columns) => Table = new(columns, MarkDirty) { StateChanged = () => Saved++ };

        public void Refresh() => MarkDirty();

        public override Element Build()
        {
            var list = Table.List(Entries).FlexGrow(1);
            if (ListWidth is { } width) list.Width(width);
            return Flex.Column(gap: 0).AlignItems(ListWidth is null ? AlignItems.Stretch : AlignItems.FlexStart).Children(list);
        }
    }

    private sealed class Fixture : IDisposable
    {
        public readonly HeadlessSession Session = HeadlessSession.Create(800, 400);
        public readonly Page Page;
        public readonly ComponentHost Host;
        public HeadlessWindow Window => Session.Window;
        public TableView<Entry> Table => Page.Table;

        public Fixture(params TableColumn<Entry>[] columns)
        {
            Page = new(columns);
            Host = Page.Mount();
            Window.SetRoot(Host);
            Session.PumpFrames(2);
        }

        /// <summary>The headers from left to right, and the first row's cells under them.</summary>
        public string Shown => string.Concat(Headers.Select(h => h.AutomationId![^1]));
        public IEnumerable<Element> Headers => LayoutProbe.Descendants<TableView<Entry>.HeaderCellElement>(Host).OrderBy(h => h.WindowBorderBox.X);
        public string FirstRow => string.Concat(LayoutProbe.Descendants<TableView<Entry>.RowElement>(Host)
            .First(r => r is not TableView<Entry>.HeaderElement).Children
            .OrderBy(c => c.WindowBorderBox.X).Select(c => LayoutProbe.Descendants<TextElement>(c).Single().Content[0]));

        public Element Header(string id) => Window.FindByAutomationId("column-" + id)!.Element;
        public Point Middle(string id, float dx = 0)
        {
            var box = Header(id).WindowBorderBox;
            return new Point(box.X + box.Width / 2f + dx, box.Y + box.Height / 2f);
        }

        public void Press(KeyCode key, KeyModifiers modifiers = KeyModifiers.None)
        {
            Window.PressKey(key, modifiers);
            Session.PumpFrames(2);
        }

        public void Drag(string id, Point to)
        {
            Window.Drag(Middle(id), to);
            Session.PumpFrames(3);
        }

        public void Dispose() => Session.Dispose();
    }

    private static IEnumerable<AccessibilityNode> Walk(AccessibilityNode node) => node.Children.SelectMany(Walk).Prepend(node);

    private static Fixture Four() => new(Column("a"), Column("b"), Column("c"), Column("d"));

    // ── By a drag ──

    [Theory]
    [InlineData("a", "c", 10f, "bcad")]
    [InlineData("a", "c", -10f, "bacd")]
    [InlineData("d", "a", -10f, "dabc")]
    [InlineData("d", "b", 10f, "abdc")]
    public void ADraggedHeader_GoesWhereItIsDropped_WithItsCells(string id, string over, float past, string order)
    {
        using var f = Four();
        f.Drag(id, f.Middle(over, past));
        Assert.Equal((order, order, 1), (f.Shown, f.FirstRow, f.Page.Saved));
        // A drag is no press: it sorts nothing.
        Assert.Null(f.Table.SortColumn);
    }

    [Theory]
    [InlineData(10f)]
    [InlineData(45f)]
    public void DroppedWhereItWas_ItStays_AndNothingIsSaved(float by)
    {
        using var f = Four();
        f.Drag("b", f.Middle("b", by));
        Assert.Equal(("abcd", 0), (f.Shown, f.Page.Saved));
    }

    /// <summary>A hand that moves along the header wanders off it.</summary>
    [Fact]
    public void OverTheRows_TheHeaderIsStillTaken()
    {
        using var f = Four();
        var to = f.Middle("c", 10);
        f.Drag("a", new Point(to.X, to.Y + 60));
        Assert.Equal("bcad", f.Shown);
    }

    [Fact]
    public void AMarkShowsWhereItWouldGo_AndGoesWithTheDrag()
    {
        using var f = Four();
        var from = f.Middle("a");
        f.Window.MoveMouse(from.X, from.Y);
        f.Window.MouseDown(from.X, from.Y);
        f.Window.MoveMouse(from.X + 20, from.Y);
        f.Session.PumpFrame();
        Assert.Equal(-1, f.Table.ShownDropGap);   // there it would stay where it is
        var to = f.Middle("c", 10);
        f.Window.MoveMouse(to.X, to.Y);
        f.Session.PumpFrame();
        Assert.Equal(3, f.Table.ShownDropGap);
        f.Window.MoveMouse(to.X, 390);
        f.Session.PumpFrame();
        f.Window.MouseUp(to.X, 390);
        f.Session.PumpFrame();
        Assert.Equal(-1, f.Table.ShownDropGap);
    }

    [Fact]
    public void ADrag_OverAnotherTable_IsNotTaken()
    {
        using var session = HeadlessSession.Create(800, 400);
        var left = new Page(Column("a"), Column("b"));
        var right = new Page(Column("c"), Column("d"));
        session.Window.SetRoot(Flex.Row(gap: 0).Children(
            Box.New().Width(300).Height(300).Children(left.Mount()), Box.New().Width(300).Height(300).Children(right.Mount())));
        session.PumpFrames(2);
        var from = session.Window.FindByAutomationId("column-a")!.Element.WindowBorderBox;
        var to = session.Window.FindByAutomationId("column-d")!.Element.WindowBorderBox;
        session.Window.Drag(new Point(from.X + 50, from.Y + 10), new Point(to.X + 80, to.Y + 10));
        session.PumpFrames(2);
        Assert.Equal((0, 0), (left.Saved, right.Saved));
    }

    // ── By clicks and by keys ──

    [Fact]
    public void ByClicksAlone_TheHeadersMenu_MovesItsColumn()
    {
        using var f = Four();
        var reader = f.Window.InstallAccessibilityBridge();
        f.Session.PumpFrames(2);
        f.Window.RightClick(f.Header("b"));
        f.Session.PumpFrames(2);
        var item = Walk(f.Window.AccessibilityTree).Single(n => n.Role == AccessibilityRole.MenuItem && n.Name!.StartsWith("Move right")).BoundingRect;
        f.Window.Click(item.X + item.Width / 2, item.Y + item.Height / 2);
        f.Session.PumpFrames(3);
        Assert.Equal(("acbd", "acbd", 1), (f.Shown, f.FirstRow, f.Page.Saved));
        Assert.Contains("B, column 3 of 4", reader.Announcements.Select(a => a.Text));

        var items = f.Header("d").ContextMenuItems!();
        Assert.True(items.Single(i => i.Label == "Move right").IsDisabled);
        Assert.False(items.Single(i => i.Label == "Move left").IsDisabled);
    }

    [Fact]
    public void ByKeysAlone_TheFocusedHeader_MovesItsColumn_AndKeepsTheFocus()
    {
        using var f = Four();
        f.Press(KeyCode.Tab);
        Assert.True(f.Header("a").IsFocused);
        f.Press(KeyCode.Right, KeyModifiers.Ctrl | KeyModifiers.Shift);
        f.Press(KeyCode.Right, KeyModifiers.Ctrl | KeyModifiers.Shift);
        Assert.Equal("bcad", f.Shown);
        Assert.True(f.Header("a").IsFocused);
        f.Press(KeyCode.Left, KeyModifiers.Ctrl | KeyModifiers.Shift);
        Assert.Equal("bacd", f.Shown);
        // And its width is untouched: that is Ctrl alone.
        Assert.Empty(f.Table.State.Widths);

        f.Press(KeyCode.Left, KeyModifiers.Ctrl | KeyModifiers.Shift);
        int saved = f.Page.Saved;
        f.Press(KeyCode.Left, KeyModifiers.Ctrl | KeyModifiers.Shift);
        Assert.Equal(("abcd", saved), (f.Shown, f.Page.Saved));
    }

    // ── What stays where it is ──

    [Fact]
    public void AColumnThatStays_IsNotDragged_AndIsNotPassed()
    {
        using var f = new Fixture(Column("a", canMove: false), Column("b"), Column("c"), Column("d", canMove: false));
        Assert.False(f.Header("a").Draggable);
        f.Drag("a", f.Middle("c", 10));
        Assert.Equal("abcd", f.Shown);
        f.Drag("c", f.Middle("a", -20));
        Assert.Equal("acbd", f.Shown);
        f.Drag("c", f.Middle("d", 20));
        Assert.Equal("abcd", f.Shown);
        Assert.DoesNotContain(f.Header("a").ContextMenuItems!(), i => i.Label.StartsWith("Move"));
    }

    [Fact]
    public void FrozenColumns_MoveAmongThemselves()
    {
        using var f = new Fixture(Column("a", frozen: true), Column("b", frozen: true), Column("c"), Column("d"));
        f.Drag("a", f.Middle("d", 20));
        Assert.Equal("bacd", f.Shown);
        f.Drag("d", f.Middle("b", -20));
        Assert.Equal("badc", f.Shown);
    }

    [Fact]
    public void WithNowhereToGo_NoHeaderIsDragged()
    {
        using var f = new Fixture(Column("a", canMove: false), Column("b"));
        Assert.False(f.Header("b").Draggable);
        Assert.DoesNotContain(f.Header("b").ContextMenuItems!(), i => i.Label.StartsWith("Move"));
    }

    // ── A table that scrolls sideways ──

    [Fact]
    public void AtTheListsEdge_TheDragScrollsIt_AndAKeyBringsTheColumnIntoView()
    {
        using var f = new Fixture(Column("a", frozen: true), Column("b", width: 200), Column("c", width: 200), Column("d", width: 200));
        f.Page.ListWidth = 300;
        f.Page.Refresh();
        f.Session.PumpFrames(2);
        var list = LayoutProbe.Descendants<VirtualListElement<Entry>>(f.Host).Single();
        Assert.Equal(0f, list.ScrollOffsetX);
        var from = f.Middle("b");
        f.Window.MouseDown(from.X, from.Y);
        for (int i = 0; i < 20; i++) f.Window.MoveMouse(290 + i % 2, from.Y);
        f.Session.PumpFrame();
        Assert.True(list.ScrollOffsetX > 100f, $"{list.ScrollOffsetX}");
        f.Window.MouseUp(290, from.Y);
        f.Session.PumpFrames(3);
        Assert.NotEqual("abcd", f.Shown);

        list.ScrollOffsetX = 0f;
        f.Table.MoveColumn("b", 1);
        f.Session.PumpFrames(2);
        f.Header("b").Focus();
        f.Press(KeyCode.Right, KeyModifiers.Ctrl | KeyModifiers.Shift);
        f.Press(KeyCode.Right, KeyModifiers.Ctrl | KeyModifiers.Shift);
        var box = f.Header("b").WindowBorderBox;
        Assert.InRange(box.X, 99.5f, 100.5f);
        Assert.InRange(box.Right, 299.5f, 300.5f);
    }

    // ── By code, and remembered ──

    [Fact]
    public void MoveColumn_GoesAsFarAsItCan()
    {
        var table = new TableView<Entry>([Column("a", canMove: false), Column("b"), Column("c"), Column("d")], () => { });
        table.MoveColumn("d", 0);
        Assert.Equal("adbc", Ids(table));
        table.MoveColumn("d", 99);
        Assert.Equal("abcd", Ids(table));
        table.MoveColumn("a", 2);
        table.MoveColumn("nothing", 2);
        Assert.Equal("abcd", Ids(table));
    }

    /// <summary>A hidden column keeps its place among the others, for when it is shown.</summary>
    [Fact]
    public void AHiddenColumn_StaysBesideItsNeighbour()
    {
        var table = new TableView<Entry>([Column("a"), Column("b", hidden: true), Column("c"), Column("d")], () => { });
        table.MoveColumn("a", 1);
        Assert.Equal("cad", Ids(table));
        table.SetVisible("b", true);
        Assert.Equal("bcad", Ids(table));
    }

    private static string Ids(TableView<Entry> table) => string.Concat(table.VisibleColumns.Select(c => c.Id));

    [Fact]
    public void TheOrder_IsInTheState_AndComesBack()
    {
        TableColumn<Entry>[] columns = [Column("a"), Column("b"), Column("c"), Column("d")];
        var table = new TableView<Entry>(columns, () => { });
        Assert.Empty(table.State.Order);
        table.MoveColumn("a", 2);
        var saved = JsonSerializer.Deserialize<TableState>(JsonSerializer.Serialize(table.State));
        Assert.Equal(["b", "c", "a", "d"], saved!.Order);

        var next = new TableView<Entry>(columns, () => { });
        next.Restore(saved);
        Assert.Equal("bcad", Ids(next));
        // A state from before, and one with the app's own order, put that back.
        next.Restore(JsonSerializer.Deserialize<TableState>("""{"Hidden":[]}"""));
        Assert.Equal("abcd", Ids(next));
    }

    /// <summary>Another version of the app: a column is gone, two are new, one stays where it is now.</summary>
    [Fact]
    public void AnOrderFromAnotherVersion_StillApplies()
    {
        var state = new TableState { Order = ["d", "gone", "b", "a", "b"] };
        var table = new TableView<Entry>([Column("a"), Column("new1"), Column("b"), Column("new2"), Column("d")], () => { });
        table.Restore(state);
        Assert.Equal(["d", "b", "new2", "a", "new1"], table.Columns.Select(c => c.Id));

        table = new([Column("a", canMove: false), Column("b"), Column("d")], () => { });
        table.Restore(state);
        Assert.Equal(["a", "d", "b"], table.Columns.Select(c => c.Id));

        table = new([Column("a", frozen: true), Column("b", frozen: true), Column("c"), Column("d")], () => { });
        table.Restore(state);
        Assert.Equal(["b", "a", "c", "d"], table.Columns.Select(c => c.Id));
    }

    // ── What a reader is told ──

    [Fact]
    public void AReader_ReadsTheCellsInTheNewOrder_AndACellKeepsItsNumber()
    {
        using var f = Four();
        Assert.NotNull(f.Window.AccessibilityTree);
        var list = LayoutProbe.Descendants<VirtualListElement<Entry>>(f.Host).Single();
        int key = list.AccessibleColumns!.KeyOf(0);
        f.Table.MoveColumn("a", 2);
        f.Session.PumpFrames(2);
        var columns = LayoutProbe.Descendants<VirtualListElement<Entry>>(f.Host).Single().AccessibleColumns!;
        Assert.Equal(["B", "C", "A", "D"], Enumerable.Range(0, 4).Select(columns.HeaderOf));
        Assert.Equal(key, columns.KeyOf(2));
        Assert.Equal("a1", ((IAccessibleItemSource)list).GetCellText(0, 2));
    }
}
