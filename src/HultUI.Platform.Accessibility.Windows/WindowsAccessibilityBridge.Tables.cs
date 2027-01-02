using System.Runtime.InteropServices;
using HultUI.Core.Accessibility;
using HultUI.Core.Elements;

namespace HultUI.Platform.Accessibility.Windows;

public sealed partial class WindowsAccessibilityBridge
{
    // ── A table's cells (AccessibleColumns) ──
    //
    // Any thread. What is read of the columns and of the rows' items is the table's own, read on a client's
    // thread as a served item's label is, so whatever it throws is no answer.

    /// <summary>A table's node in the current tree; null for an element that is no table, or gone.</summary>
    internal AccessibilityNode? TableOf(ElementId tableId) => NodeOf(tableId) is { Columns: not null } node ? node : null;

    /// <summary>Where the column whose own number is <paramref name="key"/> is among those shown, or -1.</summary>
    internal int ColumnOf(ElementId tableId, int key) => TableOf(tableId)?.Columns?.IndexOf(key) ?? -1;

    /// <summary>Whether a cell is gone: with its table, with its row, or with its column, hidden since.</summary>
    internal bool CellGone(ElementId tableId, int row, int key) =>
        TableOf(tableId) is not { } table || (uint)row >= (uint)table.RowCount || table.Columns!.IndexOf(key) < 0;

    /// <summary>What a cell says, from its row's item as it is now.</summary>
    internal string? CellText(ElementId tableId, int row, int key)
    {
        try { return TableOf(tableId) is { } table ? table.ItemSource?.GetCellText(row, table.Columns!.IndexOf(key)) : null; }
        catch { return null; }
    }

    /// <summary>Whether a cell can be edited in place, as its row's item is now.</summary>
    internal bool CellIsEditable(ElementId tableId, int row, int key)
    {
        try { return TableOf(tableId) is { IsEnabled: true } table && table.ItemSource?.CellIsEditable(row, table.Columns!.IndexOf(key)) == true; }
        catch { return false; }
    }

    internal void EditCell(ElementId tableId, int row, int key) => _host.EditCell(tableId, row, key);

    /// <summary>
    /// The patterns of a cell, whether it has a node or not; null for one it does not offer. One that can be
    /// edited in place is invoked for that, as a WPF DataGrid's is. It has no Value: its name is its text
    /// already, and a reader would read it twice. Its editor has one.
    /// </summary>
    internal object? CellPattern(int patternId, ElementId tableId, int row, int key) => patternId switch
    {
        UiaInterop.UIA_GridItemPatternId or UiaInterop.UIA_TableItemPatternId => new UiaCellProvider(this, tableId, row, key),
        UiaInterop.UIA_ScrollItemPatternId => new UiaCellScrollProvider(this, tableId, row, key),
        UiaInterop.UIA_InvokePatternId when CellIsEditable(tableId, row, key) => new UiaCellEditProvider(this, tableId, row, key),
        _ => null,
    };

    /// <summary>
    /// A cell as tear-off <paramref name="which"/>, carrying one reference: its node's, in the row that holds
    /// the focus, else one made for the call (<see cref="UiaTableCell"/>). Zero for a cell the table does not
    /// have.
    /// </summary>
    internal IntPtr NativeCell(ElementId tableId, int row, int column, NativeProvider.As which)
    {
        if (TableOf(tableId) is not { } table || (uint)row >= (uint)table.RowCount
            || (uint)column >= (uint)table.Columns!.Count) return IntPtr.Zero;
        if (table.RowAt(row)?.CellNodeAt(column) is { } node)
            return ElementRef(node.ElementId, which);
        IntPtr primary = NativeProvider.Create(new UiaTableCell(this, tableId, row, table.Columns.KeyOf(column)));
        IntPtr tearoff = NativeProvider.Tearoff(primary, which);
        Marshal.Release(primary); // hand the caller the tear-off's single reference
        return tearoff;
    }

    /// <summary>A cell's row as IRawElementProviderFragment*: its item's node, or the item a long table serves.</summary>
    internal IntPtr NativeRow(ElementId tableId, int row)
    {
        if (TableOf(tableId) is not { } table || (uint)row >= (uint)table.RowCount) return IntPtr.Zero;
        return table.IsVirtualItemContainer ? NativeVirtualItem(tableId, row)
            : table.RowAt(row) is { } node ? NativeFragment(node.ElementId) : IntPtr.Zero;
    }

    /// <summary>The header cells of <paramref name="count"/> columns from <paramref name="first"/> as a
    /// SAFEARRAY of providers: those the table shows, none for one with no header on screen.</summary>
    internal IntPtr NativeColumnHeaders(ElementId tableId, int first, int count)
    {
        var headers = new List<IntPtr>(count);
        try
        {
            if (first >= 0 && TableOf(tableId)?.Columns is { } columns)
                for (int i = first; i < first + count && i < columns.Count; i++)
                    if (columns.HeaderCellOf(i) is var id && id != default && NativeFragmentSimple(id) is var header && header != IntPtr.Zero)
                        headers.Add(header);
        }
        catch { /* the live header row, read on a client's thread */ }
        return UiaInterop.BuildProviderArray(CollectionsMarshal.AsSpan(headers));
    }

    /// <summary>
    /// Whether a node is a table's row or cell, and which: the row's item and, for a cell, its column's own
    /// number, else -1. What the row's and the cells' providers are made from.
    /// </summary>
    internal static bool TryPlaceInTable(AccessibilityNode node, out ElementId tableId, out int row, out int key)
    {
        tableId = default;
        row = key = -1;
        int column = node.Column;
        var line = node;
        while (line is not null && line.Role != AccessibilityRole.Row) line = line.Parent;
        if (line?.Parent is not { Columns: { } columns } table || column >= columns.Count
            || !VirtualItemId.TryDecode(line.ElementId, out _, out row)) return false;
        tableId = table.ElementId;
        if (column >= 0) key = columns.KeyOf(column);
        return true;
    }

    /// <summary>
    /// Brings a cell into view: its row, then sideways its column, clear of the frozen ones, which cover
    /// what scrolls under them.
    /// </summary>
    internal void ScrollCellIntoView(ElementId tableId, int row, int key)
    {
        if (TableOf(tableId) is not { ScrollExtent: { } extent } table) return;
        ScrollElementIntoView(VirtualItemId.For(tableId, row));
        float most = extent.Content.Width - extent.Viewport.Width;
        int column = table.Columns!.IndexOf(key);
        if (most <= 0f || column < 0) return;
        float to = table.Columns.RevealOffset(column, extent.Content.Width, extent.Viewport.Width, table.ScrollOffset.X);
        _host.SetScrollPercent(tableId, Math.Clamp(to / most * 100.0, 0.0, 100.0), NoScroll);
    }
}
