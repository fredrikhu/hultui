using System.Globalization;
using System.Runtime.Versioning;
using HultUI.Core.Accessibility;
using HultUI.Core.Elements;

namespace HultUI.Platform.Accessibility.Linux;

/// <summary>
/// What an object with no node of its own reads from when it is asked (<see cref="AtSpiAccessible.ItemOf"/>):
/// an item of a list that serves its items on demand (<see cref="AtSpiServedItems"/>), or a cell of a table's
/// row (<see cref="AtSpiTableCells"/>). Read on the bus thread.
/// </summary>
[SupportedOSPlatform("linux")]
internal abstract class AtSpiOnDemand
{
    public abstract string LabelOf(int index);
    public abstract bool? ToggledOf(int index);
    public abstract bool EnabledOf(int index);
    public abstract bool SelectedOf(int index);
    public abstract bool OffscreenOf(int index);
    /// <summary>The language they are in, their list's or their table's (<see cref="AccessibilityNode.Language"/>).</summary>
    public abstract string? Language { get; }
    /// <summary>In window-relative device pixels, as an object of a node answers it.</summary>
    public abstract (int X, int Y, int Width, int Height) BoxOf(int index);

    protected static (int X, int Y, int Width, int Height) InPixels(Core.Primitives.Rect rect, float scale) =>
        ((int)MathF.Round(rect.X * scale), (int)MathF.Round(rect.Y * scale),
            (int)MathF.Round(rect.Width * scale), (int)MathF.Round(rect.Height * scale));
}

/// <summary>
/// One column's cells in the rows of a table (<see cref="AccessibleColumns"/>), which the tree has no nodes
/// for: a row's object says it has as many children as there are columns, and a cell's object is made when a
/// client first asks for it. Its path is its row's and then its column's own number. What it answers is read
/// from the table's node and the row's item when it is asked. The row that holds the focus has nodes for its
/// cells instead.
/// </summary>
/// <param name="table">The table's object, which outlives the cells: the bridge lets go of them with it.</param>
/// <param name="columns">The columns shown as the cells were made: with others, they are other cells.</param>
/// <param name="column">The column's place among them.</param>
[SupportedOSPlatform("linux")]
internal sealed class AtSpiTableCells(AtSpiAccessible table, AccessibleColumns columns, int column) : AtSpiOnDemand
{
    /// <summary>The table's node, while the cell of <paramref name="row"/> is one of this column's: the same
    /// columns are shown, there is such a row, and it has no nodes for its cells. Null for a cell that is
    /// gone.</summary>
    public AccessibilityNode? TableOf(int row) =>
        table.Node is { } node && ReferenceEquals(node.Columns, columns) && HasServedCells(node, row) ? node : null;

    /// <summary>Whether a table's row has its cells from here, and not as nodes of its own.</summary>
    private static bool HasServedCells(AccessibilityNode table, int row) =>
        table.IsVirtualItemContainer ? (uint)row < (uint)table.RowCount : table.RowAt(row) is { Children.Count: 0 };

    public static string PathFor(string rowPath, int key) =>
        string.Concat(rowPath, "_", key.ToString(CultureInfo.InvariantCulture));

    /// <summary>The object of the cell in <paramref name="row"/> of the column whose own number is
    /// <paramref name="key"/>; null when the table shows no such cell, or has a node for it.</summary>
    public static AtSpiAccessible? Make(AtSpiAccessible table, ElementId rowId, int row, int key)
    {
        if (table.Node is not { Columns: { } columns } node || !HasServedCells(node, row)
            || columns.IndexOf(key) is not (>= 0 and var column)) return null;
        string rowPath = AtSpiAccessible.PathFor(rowId);
        return new AtSpiAccessible
        {
            ElementId = rowId,
            Path = PathFor(rowPath, key),
            IsRoot = false,
            Role = AtSpiConstants.RoleTableCell,
            ItemOf = new AtSpiTableCells(table, columns, column),
            ItemIndex = row,
            Scale = table.Scale,
            ParentPath = rowPath,
            IndexInParent = column,
        };
    }

    public int Column => column;
    public AtSpiAccessible Table => table;

    public override string LabelOf(int row)
    {
        try { return TableOf(row)?.ItemSource?.GetCellText(row, column) ?? ""; }
        catch { return ""; }
    }

    public override bool? ToggledOf(int row) => null;

    public override bool EnabledOf(int row)
    {
        if (table.Node is not { } node) return true;
        try { return node.IsEnabled && (node.ItemSource?.ItemIsEnabled(row) ?? true); }
        catch { return true; }
    }

    /// <summary>A row is selected, not its cells.</summary>
    public override bool SelectedOf(int row) => false;

    public override string? Language => table.Node?.Language;

    public override bool OffscreenOf(int row) =>
        TableOf(row)?.TryGetCellBox(row, column, out _, out bool offscreen) != true || offscreen;

    public override (int X, int Y, int Width, int Height) BoxOf(int row) =>
        TableOf(row) is { } node && node.TryGetCellBox(row, column, out var box, out _) ? InPixels(box, table.Scale) : default;
}

/// <summary>
/// What the Table and TableCell interfaces answer, read from a table's node: its rows by their items, its
/// columns as shown. A cell's index is its place row by row; it is in one row and one column. Read on the
/// bus thread.
/// </summary>
[SupportedOSPlatform("linux")]
internal static class AtSpiTable
{
    /// <summary>Whether the object is a table, which its columns make it.</summary>
    public static bool IsTable(AtSpiAccessible acc) => acc.Node?.Columns is not null;

    /// <summary>The path of a cell: its node's, in the row that has nodes for its cells; null for none.</summary>
    public static string? CellPath(AtSpiAccessible table, int row, int column)
    {
        if (table.Node is not { Columns: { } columns } node || (uint)row >= (uint)node.RowCount
            || (uint)column >= (uint)columns.Count) return null;
        if (node.RowAt(row) is { Children.Count: > 0 } line)
            return line.CellNodeAt(column) is { } cell ? AtSpiAccessible.PathFor(cell.ElementId) : null;
        // An item's id is its place, whether the item has a node or not.
        return AtSpiTableCells.PathFor(AtSpiAccessible.PathFor(VirtualItemId.For(table.ElementId, row)), columns.KeyOf(column));
    }

    /// <summary>The path of a column's header cell; null when none is shown.</summary>
    public static string? HeaderPath(AccessibilityNode? table, int column)
    {
        try
        {
            return table?.Columns is { } columns && (uint)column < (uint)columns.Count
                && columns.HeaderCellOf(column) is var id && id != default ? AtSpiAccessible.PathFor(id) : null;
        }
        catch { return null; }   // the live header row, read on the bus thread
    }

    public static bool IsRowSelected(AccessibilityNode table, int row) =>
        table.IsVirtualItemContainer ? (uint)row < (uint)table.RowCount && table.Served.IsSelected(row)
            : table.RowAt(row)?.IsSelected == true;

    /// <summary>The rows that are selected, in order.</summary>
    public static IReadOnlyList<int> SelectedRows(AccessibilityNode table)
    {
        if (table.IsVirtualItemContainer) return table.Served.SelectedArray;
        var rows = new List<int>();
        for (int i = 0, count = table.RowCount; i < count; i++)
            if (IsRowSelected(table, i)) rows.Add(i);
        return rows;
    }

    /// <summary>Where a cell is: its table's path and node, its row and its column among those shown; null for
    /// an object that is no table's cell. Its table is looked up by <paramref name="find"/>.</summary>
    public static (string Path, AccessibilityNode Table, int Row, int Column)? PlaceOf(AtSpiAccessible cell, Func<string, AtSpiAccessible?> find)
    {
        if (PlaceOf(cell) is not var (table, row, column)) return null;
        if (cell.ItemOf is AtSpiTableCells cells) return (cells.Table.Path, table, row, column);
        return find(AtSpiAccessible.PathFor(table.ElementId)) is { } acc ? (acc.Path, table, row, column) : null;
    }

    /// <summary>A cell's table, its row and its column among those shown; null for an object that is no
    /// table's cell, or one that is gone.</summary>
    public static (AccessibilityNode Table, int Row, int Column)? PlaceOf(AtSpiAccessible cell)
    {
        if (cell.ItemOf is AtSpiTableCells cells)
            return cells.TableOf(cell.ItemIndex) is { } served ? (served, cell.ItemIndex, cells.Column) : null;
        if (cell.Node is not { Column: >= 0 and var column } node) return null;
        var line = node.Parent;
        while (line is not null && line.Role != AccessibilityRole.Row) line = line.Parent;
        return line?.Parent is { Columns: not null } table && VirtualItemId.TryDecode(line.ElementId, out _, out int row)
            ? (table, row, column) : null;
    }

    /// <summary>Whether a cell can be edited in place, as its row's item is now.</summary>
    public static bool IsEditable(AtSpiAccessible cell)
    {
        try { return PlaceOf(cell) is var (table, row, column) && table.IsEnabled && table.ItemSource?.CellIsEditable(row, column) == true; }
        catch { return false; }
    }
}
