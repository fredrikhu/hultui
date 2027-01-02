using HultUI.Core.Accessibility;
using HultUI.Core.Elements;
using HultUI.Core.Primitives;
using HultUI.Platform.Accessibility.Linux;
using Xunit;

namespace HultUI.Platform.Accessibility.Linux.Tests;

/// <summary>
/// A table on the bus (plan 25, step 3.2): a list that tells its columns is a table of rows, and a row has a
/// child for each column that is made when a client asks for it (<see cref="AtSpiTableCells"/>). A caching
/// client (libatspi, <see cref="AtSpiClientCache"/>) sizes its list of a row's children by the row's
/// cache-add; these pin that the list stays right as columns are hidden, rows go and a row gets nodes for its
/// cells with the focus, and that a cell the client holds is disposed when it is gone.
/// </summary>
public class AtSpiTableTests
{
    /// <summary>Columns of 100 px, their text the item's and the column's number.</summary>
    private sealed class Columns(params int[] keys) : AccessibleColumns<string>
    {
        public ElementId Header;
        /// <summary>The number of the column whose cells can be edited, but for those of "row 1".</summary>
        public int Editable = -1;
        public override int Count => keys.Length;
        public override string HeaderOf(int column) => $"Column {keys[column]}";
        public override int KeyOf(int column) => keys[column];
        public override ElementId HeaderCellOf(int column) => column == 0 ? Header : default;
        public override bool IsFrozen(int column) => false;
        public override (float Left, float Width) SpanOf(int column, float rowWidth) => (column * 100, 100);
        public override string? TextOf(string item, int column) => $"{item}/{keys[column]}";
        public override bool CanEdit(string item, int column) => keys[column] == Editable && item != "row 1";
    }

    private sealed class Host : IAccessibilityActionHost
    {
        public readonly List<(ElementId Table, int Row, int Column)> Edits = [];
        public void InvokeElement(ElementId id) { }
        public void ToggleElement(ElementId id) { }
        public void SelectElement(ElementId id) { }
        public void EditCell(ElementId tableId, int row, int column) => Edits.Add((tableId, row, column));
    }

    private sealed class Scene
    {
        public readonly VirtualListElement<string> List = VirtualListElement<string>.New();
        public readonly BoxElement Root = BoxElement.New();
        public readonly TextElement Title = TextElement.New("Title");
        public readonly AtSpiClientCache Client = new();
        public readonly SignalRecorder Recorder = new();
        public readonly LinuxAccessibilityBridge Bridge;
        public AccessibilityNode Now = null!;
        public readonly Host Actions = new();
        /// <summary>The row whose cells have nodes, as the row that holds the focus has; -1 for none.</summary>
        public int Open = -1;

        public Scene(int count)
        {
            List.Items = Rows(count);
            List.ItemTemplate = s => TextElement.New(s);
            List.AccessibleColumns = new Columns(0, 1, 2) { Header = Title.Id };
            Root.AddChild(Title);
            Root.AddChild(List);
            Bridge = new LinuxAccessibilityBridge(new AtSpiServedItemsTests.Both(Client, Recorder), Actions);
            Apply();
        }

        public IAtSpiTree Tree => Bridge;

        public List<string> Apply()
        {
            Recorder.Lines.Clear();
            var tree = AccessibilityTreeBuilder.Build(Root);
            if (Open >= 0)
                for (int i = 0; i < List.AccessibleColumns!.Count; i++)
                    tree.Children[1].Children[Open].AddChild(new AccessibilityNode(_openCells[i], AccessibilityRole.Cell, $"node {i}", null, default)
                    {
                        Semantics = AccessibleColumns.CellAt(i),
                    });
            Bridge.ApplyChanges(AccessibilityTreeDiffer.Diff(Now, tree), tree);
            Now = tree;
            return [.. Recorder.Lines];
        }

        private readonly ElementId[] _openCells = [ElementId.New(), ElementId.New(), ElementId.New()];
        public string OpenCell(int i) => Path(_openCells[i]);

        public string RowPath(int row) => Path(VirtualItemId.For(List.Id, row));
        public string CellPath(int row, int key) => $"{RowPath(row)}_{key}";
        public AtSpiAccessible Row(int row) => Tree.Find(RowPath(row))!;
        public AtSpiAccessible Table => Tree.Find(Path(List.Id))!;

        /// <summary>The row's children as a client holds them once it has asked for each.</summary>
        public List<string> Walk(int row)
        {
            var paths = Client.ChildrenOf(Tree, RowPath(row));
            foreach (var path in paths) Tree.Find(path);
            return paths;
        }

        public static string[] Rows(int count) => [.. Enumerable.Range(0, count).Select(i => $"row {i}")];
        public static string Path(ElementId id) => AtSpiConstants.AccessiblePathPrefix + id.Value;
    }

    private static string Short(string path) => path[AtSpiConstants.AccessiblePathPrefix.Length..];

    [Theory]
    [InlineData(50)]
    [InlineData(3_000)]   // served on demand
    public void ATablesRows_HaveACellForEachColumn_MadeWhenAsked(int count)
    {
        var scene = new Scene(count);
        var table = scene.Table;
        Assert.Equal((AtSpiConstants.RoleTable, count), (table.Role, table.ChildCount));
        Assert.Contains(AtSpiConstants.TableInterface, table.Interfaces);
        // The application, its window, the title, the table and the rows that have nodes: no object for a cell.
        Assert.Equal(count > 2_000 ? 4 : 4 + count, scene.Tree.All.Count);

        var row = scene.Row(7);
        Assert.Equal((AtSpiConstants.RoleTableRow, 3, true), (row.Role, row.ChildCount, row.HasAction));
        Assert.DoesNotContain(AtSpiConstants.TableCellInterface, row.Interfaces);

        var cell = scene.Tree.Find(row.ChildPathAt(1)!)!;
        Assert.Equal(("row 7/1", AtSpiConstants.RoleTableCell, scene.RowPath(7), 1, 0),
            (cell.Name, cell.Role, cell.ParentPath, cell.IndexInParent, cell.ChildCount));
        Assert.Contains(AtSpiConstants.TableCellInterface, cell.Interfaces);
        Assert.False(cell.HasAction);
        Assert.Same(cell, scene.Tree.Find(cell.Path));

        Assert.Null(row.ChildPathAt(3));
        Assert.Null(scene.Tree.Find(scene.CellPath(7, 3)));
        Assert.Null(scene.Tree.Find(scene.CellPath(count, 0)));
        Assert.Null(scene.Tree.Find(scene.CellPath(7, 1) + "_1"));
        Assert.Null(scene.Tree.Find($"{scene.RowPath(7)}_01"));   // not its own path
        Assert.Null(scene.Tree.Find(Scene.Path(scene.Title.Id) + "_0"));
    }

    [Fact]
    public void ATable_SaysWhereItsCellsAre()
    {
        var scene = new Scene(50);
        scene.List.SelectedIndex = 4;
        scene.Apply();
        var table = scene.Table;
        Assert.Equal(scene.CellPath(4, 2), AtSpiTable.CellPath(table, 4, 2));
        Assert.Null(AtSpiTable.CellPath(table, 50, 0));
        Assert.Null(AtSpiTable.CellPath(table, 0, -1));
        Assert.Equal([4], AtSpiTable.SelectedRows(table.Node!));

        var cell = scene.Tree.Find(scene.CellPath(4, 2))!;
        var place = AtSpiTable.PlaceOf(cell, scene.Tree.Find)!.Value;
        Assert.Equal((table.Path, 4, 2), (place.Path, place.Row, place.Column));
        Assert.Equal(Scene.Path(scene.Title.Id), AtSpiTable.HeaderPath(place.Table, 0));
        Assert.Null(AtSpiTable.HeaderPath(place.Table, 1));
        Assert.Null(AtSpiTable.PlaceOf(scene.Row(4), scene.Tree.Find));
    }

    /// <summary>A cell that can be edited has an action for it, by GTK's name, whether it has a node or not.</summary>
    [Theory]
    [InlineData(10)]
    [InlineData(3_000)]
    public void ACellThatCanBeEdited_HasAnActionForIt(int count)
    {
        var scene = new Scene(count);
        scene.List.AccessibleColumns = new Columns(0, 1, 2) { Editable = 2 };
        if (count < 2_000) scene.Open = 3;
        scene.Apply();

        var cell = scene.Tree.Find(scene.CellPath(5, 2))!;
        Assert.Equal(("edit", "edit"), (cell.ActionName, cell.LocalizedActionName));
        Assert.Contains(AtSpiConstants.ActionInterface, cell.Interfaces);
        Assert.True(scene.Tree.DoAction(cell));
        List<(ElementId, int, int)> edits = [(scene.List.Id, 5, 2)];
        Assert.Equal(edits, scene.Actions.Edits);

        foreach (var other in (string[])[scene.CellPath(5, 1), scene.CellPath(1, 2)])
        {
            Assert.DoesNotContain(AtSpiConstants.ActionInterface, scene.Tree.Find(other)!.Interfaces);
            Assert.False(scene.Tree.DoAction(scene.Tree.Find(other)!));
        }
        if (count < 2_000)
        {
            Assert.True(scene.Tree.DoAction(scene.Tree.Find(scene.OpenCell(2))!));
            Assert.False(scene.Tree.DoAction(scene.Tree.Find(scene.OpenCell(0))!));
            edits.Add((scene.List.Id, 3, 2));
        }
        // By the column's own number, which it keeps as another is hidden.
        scene.List.AccessibleColumns = new Columns(0, 2) { Editable = 2 };
        scene.Open = -1;
        scene.Apply();
        Assert.True(scene.Tree.DoAction(scene.Tree.Find(scene.CellPath(5, 2))!));
        edits.Add((scene.List.Id, 5, 2));
        Assert.Equal(edits, scene.Actions.Edits);
        Assert.False(scene.Tree.DoAction(cell));   // gone with its columns
    }

    [Fact]
    public void AListWithNoColumns_IsAsBefore()
    {
        var scene = new Scene(50);
        scene.List.AccessibleColumns = null;
        scene.Apply();
        Assert.Equal((AtSpiConstants.RoleList, AtSpiConstants.RoleListItem, 0), (scene.Table.Role, scene.Row(0).Role, scene.Row(0).ChildCount));
        Assert.DoesNotContain(AtSpiConstants.TableInterface, scene.Table.Interfaces);
        Assert.Null(scene.Tree.Find(scene.CellPath(0, 0)));
    }

    [Theory]
    [InlineData(4)]
    [InlineData(3_000)]
    public void AColumnHidden_TakesTheCellsAClientHolds_AndSizesItsRows(int count)
    {
        var scene = new Scene(count);
        scene.Row(2);
        // A long table's row is published to a client as it reads it.
        if (count > 2_000) ((IAtSpiSignals)scene.Client).EmitCacheAdd(scene.Tree, scene.Row(2));
        Assert.Equal([scene.CellPath(2, 0), scene.CellPath(2, 1), scene.CellPath(2, 2)], scene.Walk(2));

        scene.List.AccessibleColumns = new Columns(0, 2);
        var signals = scene.Apply();

        Assert.Equal([0, 1, 2], signals.Where(s => s.StartsWith("cache-remove", StringComparison.Ordinal))
            .Select(s => int.Parse(s[(s.LastIndexOf('_') + 1)..])).Order());
        // Every row that has a node, or that a client may hold, is published with its new number of cells.
        Assert.Equal(count > 2_000 ? 1 : count, signals.Count(s => s.StartsWith("cache-add", StringComparison.Ordinal)));
        Assert.Equal([scene.CellPath(2, 0), scene.CellPath(2, 2)], scene.Walk(2));
        var last = scene.Tree.Find(scene.CellPath(2, 2))!;
        Assert.Equal((1, "row 2/2"), (last.IndexInParent, last.Name));
    }

    [Fact]
    public void ARowThatGetsNodesForItsCells_AndLosesThem_KeepsTheClientsListRight()
    {
        var scene = new Scene(10);
        scene.Walk(3);
        scene.Open = 3;
        var signals = scene.Apply();
        Assert.Equal([0, 1, 2], signals.Where(s => s.StartsWith($"cache-remove {Short(scene.RowPath(3))}_", StringComparison.Ordinal))
            .Select(s => int.Parse(s[(s.LastIndexOf('_') + 1)..])).Order());
        Assert.Equal([scene.OpenCell(0), scene.OpenCell(1), scene.OpenCell(2)], scene.Walk(3));
        Assert.Equal(scene.OpenCell(1), AtSpiTable.CellPath(scene.Table, 3, 1));
        Assert.Null(scene.Tree.Find(scene.CellPath(3, 1)));
        var place = AtSpiTable.PlaceOf(scene.Tree.Find(scene.OpenCell(1))!, scene.Tree.Find)!.Value;
        Assert.Equal((3, 1), (place.Row, place.Column));

        scene.Open = -1;
        scene.Apply();
        Assert.Equal([scene.CellPath(3, 0), scene.CellPath(3, 1), scene.CellPath(3, 2)], scene.Walk(3));
    }

    [Theory]
    [InlineData(10)]
    [InlineData(3_000)]
    public void ACellIsGoneWithItsRow_AndWithItsTable(int count)
    {
        var scene = new Scene(count);
        scene.Walk(count - 1);
        scene.Walk(1);
        scene.List.Items = Scene.Rows(count - 1);
        Assert.Equal(3, scene.Apply().Count(s => s.StartsWith($"cache-remove {Short(scene.RowPath(count - 1))}_", StringComparison.Ordinal)));
        Assert.Equal("row 1/0", scene.Tree.Find(scene.CellPath(1, 0))!.Name);

        string row = scene.RowPath(1);   // a list's ids go with it
        scene.Root.RemoveChild(scene.List);
        Assert.Equal(3, scene.Apply().Count(s => s.StartsWith($"cache-remove {Short(row)}_", StringComparison.Ordinal)));
        Assert.Null(scene.Tree.Find(row + "_0"));
    }

    /// <summary>The window patches the number of a long list's items into the tree in place.</summary>
    [Fact]
    public void ACellIsGoneWithItsRow_WhenTheNumberOfRowsIsPatched()
    {
        var scene = new Scene(3_000);
        scene.Walk(2_999);
        scene.List.Items = Scene.Rows(2_999);
        var tree = AccessibilityTreeBuilder.Build(scene.Root);
        var patch = new TreeDiff();
        patch.PropertyChanged.Add(new PropertyChange(tree.Children[1], AccessibilityProperties.ItemCount) { Previous = scene.Now.Children[1] });
        scene.Recorder.Lines.Clear();
        scene.Bridge.ApplyPatchedProperties(patch, tree);
        Assert.Equal(3, scene.Recorder.Lines.Count(s => s.StartsWith($"cache-remove {Short(scene.RowPath(2_999))}_", StringComparison.Ordinal)));
    }

    /// <summary>A client asks on the bus thread, in the middle of a change too. The cell it held is told gone
    /// all the same, once, and its row is published after it.</summary>
    [Fact]
    public void ACellAskedForInTheMiddleOfAChange_IsStillToldGone()
    {
        var scene = new Scene(4);
        scene.Walk(2);
        var before = scene.Tree.Find(scene.CellPath(2, 2));
        scene.List.AccessibleColumns = new Columns(0, 2);
        scene.Root.RemoveChild(scene.Title);   // told first
        scene.Client.CacheRemoved = () => scene.Tree.Find(scene.CellPath(2, 2));
        var signals = scene.Apply();
        scene.Client.CacheRemoved = null;

        int gone = signals.IndexOf($"cache-remove {Short(scene.CellPath(2, 2))}");
        Assert.True(gone >= 0 && gone < signals.FindIndex(s => s.StartsWith($"cache-add {Short(scene.RowPath(2))} ", StringComparison.Ordinal)));
        Assert.Single(signals, signals[gone]);
        var after = scene.Tree.Find(scene.CellPath(2, 2))!;
        Assert.NotSame(before, after);
        Assert.Equal(1, after.IndexInParent);
        Assert.Equal([scene.CellPath(2, 0), scene.CellPath(2, 2)], scene.Walk(2));
    }

    /// <summary>A client keeps the names it read: a row that says something else tells its cells' too.</summary>
    [Fact]
    public void ARowRenamed_TellsTheNamesOfTheCellsAClientHolds()
    {
        var scene = new Scene(10);
        scene.Tree.Find(scene.CellPath(2, 1));
        var rows = Scene.Rows(10);
        rows[2] = "other";
        rows[5] = "too";
        scene.List.Items = rows;
        Assert.Equal(
        [
            $"property-change:accessible-name {Short(scene.RowPath(2))} other",
            $"property-change:accessible-name {Short(scene.CellPath(2, 1))} other/1",
            $"property-change:accessible-name {Short(scene.RowPath(5))} too",
        ], scene.Apply().Order(StringComparer.Ordinal));
    }
}
