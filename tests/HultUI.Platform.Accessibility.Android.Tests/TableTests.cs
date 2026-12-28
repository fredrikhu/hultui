using HultUI.Core.Accessibility;
using HultUI.Core.Builders;
using HultUI.Core.Elements;
using Xunit;

namespace HultUI.Platform.Accessibility.Android.Tests;

/// <summary>
/// A <see cref="TableView{T}"/> to TalkBack (plan 25, step 3.2): a grid of real rows and columns, whose rows
/// are one stop each, with all they say, across every column. It was a list of one column.
/// </summary>
public class TableTests
{
    private sealed record Entry(string Name, int Size);

    private static (TableView<Entry> Table, VirtualListElement<Entry> List) Make(int count)
    {
        var table = new TableView<Entry>(
        [
            new TableColumn<Entry> { Id = "name", Header = "Name", Width = 200, Text = e => e.Name },
            new TableColumn<Entry> { Id = "size", Header = "Size", Width = 100, Text = e => $"{e.Size} B" },
            new TableColumn<Entry> { Id = "kind", Header = "Kind", Width = 100, Text = _ => "File" },
        ], () => { }) { RowHeight = 20 };
        var list = table.Body([.. Enumerable.Range(0, count).Select(i => new Entry($"f{i}", i))])
            .SelectedIndex(2).Height(200).FlexShrink(0);
        list.AccessibleName = "Files";
        return (table, list);
    }

    private static Harness Page(TableView<Entry> table, Element list) =>
        new(Box.New().Width(400).Height(800).Children(table.Header(), list));

    [Theory]
    [InlineData(30)]
    [InlineData(3_000)]   // served on demand
    public void ATable_IsAGridOfItsRowsAndColumns(int count)
    {
        var (table, list) = Make(count);
        using var h = Page(table, list);

        var grid = h.Node(list);
        Assert.Equal((AndroidClasses.GridView, "Files"), (grid.ClassName, grid.ContainerTitle));
        Assert.Equal(new AndroidCollection(count, 3, false, AndroidSelectionMode.Single), grid.Collection);

        // One stop a row, with what its columns say, across them all.
        var row = h.Bridge.Node(grid.Children[2])!;
        Assert.Equal(table.RowLabel(new Entry("f2", 2)), row.Text);
        Assert.Equal(new AndroidCollectionItem(2, 0, false, true, ColumnSpan: 3), row.CollectionItem);
        Assert.Empty(row.Children);
        Assert.True(row.Has(AndroidNodeFlags.Clickable));
        Assert.True(h.Bridge.Node(grid.Children[1])!.Can(AndroidActions.Select));
    }

    /// <summary>A sort takes the chosen row to another place: nothing was chosen. TalkBack said the row's name
    /// before how the table is sorted. A row that is chosen by its place is told.</summary>
    [Fact]
    public void ASortThatMovesTheChosenRow_DoesNotTellItAsChosen()
    {
        var (table, list) = Make(30);
        using var h = Page(table, list);
        h.ReadAll();
        h.Sink.Clear();
        var rows = Enumerable.Range(0, 30).Select(i => new Entry($"f{i}", i)).ToList();
        (rows[2], rows[5]) = (rows[5], rows[2]);

        list.Items(rows).SelectedIndex(5);
        h.Apply();
        var moved = h.Bridge.Node(h.Node(list).Children[5])!;
        Assert.Equal((table.RowLabel(new Entry("f2", 2)), true), (moved.Text, moved.Has(AndroidNodeFlags.Selected)));
        Assert.DoesNotContain(h.Sink.Events, e => e.Type == AndroidEventType.ViewSelected);

        list.SelectedIndex(6);
        h.Apply();
        Assert.Contains(h.Sink.Events, e => e.Type == AndroidEventType.ViewSelected && e.Source == h.Node(list).Children[6]);
    }

    /// <summary>The keyboard's focus on a table with no row chosen says the table's name: Tab into it was
    /// silent, as a grid has no text of its own.</summary>
    [Theory]
    [InlineData(30)]
    [InlineData(3_000)]
    public void TheFocusOnATable_SaysItsName(int count)
    {
        var (table, list) = Make(count);
        using var h = Page(table, list);
        Assert.Equal("Files", AndroidNodeMapper.EventWords(h.Node(list), AndroidEventType.ViewFocused));
        Assert.Null(AndroidNodeMapper.EventWords(h.Node(list), AndroidEventType.ViewScrolled));
    }

    [Fact]
    public void AColumnHidden_IsOneFewer_AndToldOnTheTable()
    {
        var (table, list) = Make(30);
        using var h = Page(table, list);
        h.ReadAll();   // TalkBack is told of what it has read
        table.SetVisible("size", false);
        list.AccessibleColumns = table.Body([]).AccessibleColumns;
        h.Apply();
        Assert.Equal(2, h.Node(list).Collection!.Value.Columns);
        Assert.Contains(h.Sink.Events, e => e.Type == AndroidEventType.WindowContentChanged && e.Source == h.Id(list)
            && e.Changes.HasFlag(AndroidContentChange.Subtree));
    }
}
