using HultUI.Core.Accessibility;
using HultUI.Core.Elements;
using HultUI.Core.Primitives;
using Xunit;

namespace HultUI.Core.Tests.Accessibility;

/// <summary>What a list's columns make of its nodes, and where a cell is (plan 25, step 3.2).</summary>
public class AccessibleColumnsTests
{
    /// <summary>100 px a column, the first <paramref name="frozen"/> of them at the table's start.</summary>
    private sealed class Columns(int frozen, params int[] keys) : AccessibleColumns<string>
    {
        public override int Count => keys.Length;
        public override string HeaderOf(int column) => $"Column {keys[column]}";
        public override int KeyOf(int column) => keys[column];
        public override ElementId HeaderCellOf(int column) => default;
        public override bool IsFrozen(int column) => column < frozen;
        public override (float Left, float Width) SpanOf(int column, float rowWidth) => (column * 100, 100);
        public override string? TextOf(string item, int column) => $"{item}/{keys[column]}";
    }

    private static readonly Rect View = new(50, 0, 250, 400);
    private static Rect RowAt(float scrolled) => new(50 - scrolled, 20, 600, 20);

    [Theory]
    [InlineData(0, 0, 50, false)]
    [InlineData(2, 0, 250, false)]     // half of it past the view's end
    [InlineData(3, 0, 350, true)]
    [InlineData(0, 150, 50, false)]    // frozen: stays
    [InlineData(1, 100, 50, true)]     // all of it under the frozen one
    [InlineData(1, 99, 51, false)]
    public void ACellIsWhereItIsDrawn(int column, float scrolled, float x, bool offscreen) =>
        Assert.Equal((new Rect(x, 20, 100, 20), offscreen),
            new Columns(1, 0, 1, 2, 3, 4, 5).Place(column, RowAt(scrolled), View, scrolled));

    [Fact]
    public void APointIsOnTheColumnDrawnThere()
    {
        var columns = new Columns(1, 0, 1, 2, 3, 4, 5);
        Assert.Equal(0, columns.ColumnAt(60, RowAt(200), View, 200));    // over column 2, scrolled under it
        Assert.Equal(3, columns.ColumnAt(160, RowAt(200), View, 200));
        Assert.Equal(-1, columns.ColumnAt(40, RowAt(0), View, 0));
    }

    [Theory]
    [InlineData(0, 300, 300)]   // frozen: in view whatever the scroll
    [InlineData(4, 0, 250)]     // its end at the view's end
    [InlineData(1, 300, 0)]     // clear of the frozen one
    [InlineData(3, 200, 200)]   // there already
    public void AColumnIsRevealed_ClearOfTheFrozenOnes(int column, float scrolled, float to) =>
        Assert.Equal(to, new Columns(1, 0, 1, 2, 3, 4, 5).RevealOffset(column, 600, View.Width, scrolled));

    [Fact]
    public void AColumnKeepsItsNumber_AsOthersAreHidden()
    {
        var columns = new Columns(0, 0, 2, 5);
        Assert.Equal((1, 2, -1), (columns.IndexOf(2), columns.IndexOf(5), columns.IndexOf(1)));
        Assert.Same(AccessibleColumns.CellAt(40), AccessibleColumns.CellAt(40));
        Assert.Equal(41, AccessibleColumns.CellAt(40).Column);
        Assert.False(AccessibleSemantics.Same(AccessibleColumns.CellAt(0), AccessibleColumns.CellAt(1)));
        Assert.False(AccessibleSemantics.Same(columns.Semantics, new Columns(0, 0, 2, 5).Semantics));
    }

    [Fact]
    public void AListWithColumns_IsATableOfRows_AndOtherColumnsAreToldOnIt()
    {
        var list = VirtualListElement<string>.New();
        list.Items = ["a", "b"];
        list.ItemTemplate = s => TextElement.New(s);
        var root = BoxElement.New();
        root.AddChild(list);
        var plain = AccessibilityTreeBuilder.Build(root);
        Assert.Equal((AccessibilityRole.List, AccessibilityRole.ListItem), (plain.Children[0].Role, plain.Children[0].Children[0].Role));

        var columns = new Columns(0, 0, 1);
        list.AccessibleColumns = columns;
        var tree = AccessibilityTreeBuilder.Build(root);
        var table = tree.Children[0];
        Assert.Equal((AccessibilityRole.Table, 2), (table.Role, table.RowCount));
        Assert.Same(columns, table.Columns);
        Assert.All(table.Children, row => Assert.Equal((AccessibilityRole.Row, 0), (row.Role, row.Children.Count)));
        Assert.Equal(("b/1", null, null), (list.CellText(1, 1), list.CellText(1, 2), list.CellText(2, 0)));

        list.AccessibleColumns = new Columns(0, 0);
        var change = Assert.Single(AccessibilityTreeDiffer.Diff(tree, AccessibilityTreeBuilder.Build(root)).PropertyChanged);
        Assert.Equal((AccessibilityProperties.Columns, list.Id), (change.PropertyName, change.Node.ElementId));

        // An app's own role wins: a list of its elements, with no columns.
        list.Role = AccessibilityRole.List;
        var own = AccessibilityTreeBuilder.Build(root).Children[0];
        Assert.Equal((AccessibilityRole.List, AccessibilityRole.ListItem, null), (own.Role, own.Children[0].Role, own.Columns));
    }
}

file static class CellTextExtension
{
    public static string? CellText(this VirtualListElement<string> list, int index, int column) =>
        ((IAccessibleItemSource)list).GetCellText(index, column);
}
