using System.Runtime.Versioning;
using HultUI.Core.Accessibility;
using HultUI.Core.Elements;
using HultUI.Core.Localization;

namespace HultUI.Platform.Accessibility.Windows;

/// <summary>
/// Grid and Table for a table (<see cref="AccessibilityNode.Columns"/>): how many rows and columns it has,
/// its header cells, and a cell by its row and column, made when it is asked for. A table gives no row
/// headers, as WPF's and Explorer's do not.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class UiaTableProvider(WindowsAccessibilityBridge bridge, ElementId tableId) : INativeGrid, INativeTable, IElementBound
{
    public bool Gone => bridge.IsGone(tableId);

    public int GetItem(int row, int column, out IntPtr pRetVal)
    {
        pRetVal = bridge.NativeCell(tableId, row, column, NativeProvider.As.Simple);
        return pRetVal == IntPtr.Zero ? InvalidArgument : 0;
    }

    /// <summary>E_INVALIDARG: a row or a column the table does not have.</summary>
    private const int InvalidArgument = unchecked((int)0x80070057);

    public int GetRowCount(out int pRetVal) { pRetVal = bridge.TableOf(tableId)?.RowCount ?? 0; return 0; }
    public int GetColumnCount(out int pRetVal) { pRetVal = bridge.TableOf(tableId)?.Columns?.Count ?? 0; return 0; }

    public int GetRowHeaders(out IntPtr pRetVal) { pRetVal = UiaInterop.BuildProviderArray([]); return 0; }

    public int GetColumnHeaders(out IntPtr pRetVal)
    {
        pRetVal = bridge.NativeColumnHeaders(tableId, 0, bridge.TableOf(tableId)?.Columns?.Count ?? 0);
        return 0;
    }

    /// <summary>RowOrColumnMajor_RowMajor: a table is read row by row.</summary>
    public int GetRowOrColumnMajor(out int pRetVal) { pRetVal = 0; return 0; }
}

/// <summary>
/// GridItem and TableItem for a cell: its row and column, its table and its column's header cell. The
/// column is held by its own number (<see cref="AccessibleColumns.KeyOf"/>), so its place is right after
/// others are shown or hidden.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class UiaCellProvider(WindowsAccessibilityBridge bridge, ElementId tableId, int row, int key)
    : INativeGridItem, INativeTableItem, IElementBound
{
    public bool Gone => bridge.CellGone(tableId, row, key);

    public int GetRow(out int pRetVal) { pRetVal = row; return 0; }
    public int GetColumn(out int pRetVal) { pRetVal = Math.Max(0, bridge.ColumnOf(tableId, key)); return 0; }
    public int GetRowSpan(out int pRetVal) { pRetVal = 1; return 0; }
    public int GetColumnSpan(out int pRetVal) { pRetVal = 1; return 0; }
    public int GetContainingGrid(out IntPtr pRetVal) { pRetVal = bridge.NativeFragmentSimple(tableId); return 0; }
    public int GetRowHeaderItems(out IntPtr pRetVal) { pRetVal = UiaInterop.BuildProviderArray([]); return 0; }

    public int GetColumnHeaderItems(out IntPtr pRetVal)
    {
        pRetVal = bridge.NativeColumnHeaders(tableId, bridge.ColumnOf(tableId, key), 1);
        return 0;
    }
}

/// <summary>ScrollItem for a cell: its row, and then its column when the table scrolls sideways.</summary>
[SupportedOSPlatform("windows")]
internal sealed class UiaCellScrollProvider(WindowsAccessibilityBridge bridge, ElementId tableId, int row, int key)
    : INativeScrollItem, IElementBound
{
    public bool Gone => bridge.CellGone(tableId, row, key);

    public int ScrollIntoView()
    {
        bridge.ScrollCellIntoView(tableId, row, key);
        return 0;
    }
}

/// <summary>Invoke for a cell that can be edited in place: its editor opens, and has the focus.</summary>
[SupportedOSPlatform("windows")]
internal sealed class UiaCellEditProvider(WindowsAccessibilityBridge bridge, ElementId tableId, int row, int key)
    : INativeInvoke, IElementBound
{
    public bool Gone => bridge.CellGone(tableId, row, key);

    public int Invoke()
    {
        bridge.EditCell(tableId, row, key);
        return 0;
    }
}

/// <summary>
/// Provider logic for a cell of a table's row that has no node: made when a client goes into a row, asks
/// the table for a cell or points at one, and read through the table's node and its columns each time it is
/// asked. So a table's cells cost a tree nothing (<see cref="AccessibleColumns"/>), and need no telling when
/// a row changes. A text, as a cell of a WPF ListView's row is; the row that holds the focus has nodes for
/// its cells, which <see cref="UiaFragment"/> answers for.
/// </summary>
/// <remarks>UI Automation knows it by its runtime id, its row's and then its column's number. One of a row
/// that is gone, or of a column that is hidden now, answers UIA_E_ELEMENTNOTAVAILABLE.</remarks>
[SupportedOSPlatform("windows")]
internal sealed class UiaTableCell(WindowsAccessibilityBridge bridge, ElementId tableId, int row, int key)
    : INativeSimple, INativeFragment, IElementBound
{
    public bool Gone => bridge.CellGone(tableId, row, key);

    public int GetProviderOptions(out int pRetVal)
    {
        pRetVal = UiaInterop.ProviderOptions_ServerSideProvider;
        return 0;
    }

    public int GetPatternProvider(int patternId, out IntPtr pPatternProvider)
    {
        pPatternProvider = bridge.CellPattern(patternId, tableId, row, key) is { } provider
            ? NativeProvider.Create(provider) : IntPtr.Zero;
        return 0;
    }

    public int GetPropertyValue(int propertyId, out UiaVariant pRetVal)
    {
        pRetVal = propertyId switch
        {
            UiaInterop.UIA_NamePropertyId when bridge.CellText(tableId, row, key) is { } text => UiaVariant.FromBStr(text),
            UiaInterop.UIA_ControlTypePropertyId => UiaVariant.FromInt(UiaFragment.MapControlType(AccessibilityRole.Cell)),
            UiaInterop.UIA_CulturePropertyId when UiaInterop.LocaleOf(bridge.LanguageOf(tableId) ?? Strings.Language) is { } locale
                => UiaVariant.FromInt(locale),
            UiaInterop.UIA_IsEnabledPropertyId => UiaVariant.FromBool(bridge.GetVirtualItemEnabled(tableId, row)),
            UiaInterop.UIA_IsOffscreenPropertyId => UiaVariant.FromBool(
                bridge.TableOf(tableId)?.TryGetCellBox(row, bridge.ColumnOf(tableId, key), out _, out bool offscreen) != true || offscreen),
            _ => UiaVariant.Empty,
        };
        return 0;
    }

    public int GetHostRawElementProvider(out IntPtr pRetVal)
    {
        pRetVal = IntPtr.Zero;
        return 0;
    }

    public int Navigate(int direction, out IntPtr pRetVal)
    {
        pRetVal = direction switch
        {
            UiaInterop.NavigateDirection_Parent => bridge.NativeRow(tableId, row),
            UiaInterop.NavigateDirection_NextSibling => bridge.NativeCell(tableId, row, bridge.ColumnOf(tableId, key) + 1, NativeProvider.As.Fragment),
            UiaInterop.NavigateDirection_PreviousSibling => bridge.NativeCell(tableId, row, bridge.ColumnOf(tableId, key) - 1, NativeProvider.As.Fragment),
            _ => IntPtr.Zero,
        };
        return 0;
    }

    public int GetRuntimeId(out IntPtr pRetVal)
    {
        pRetVal = UiaInterop.BuildRuntimeId(VirtualItemId.For(tableId, row).Value, key);
        return 0;
    }

    public int GetBoundingRectangle(out UiaRect pRetVal)
    {
        pRetVal = default;
        if (bridge.TableOf(tableId)?.TryGetCellBox(row, bridge.ColumnOf(tableId, key), out var box, out _) == true)
        {
            var screen = bridge.ToScreen(box);
            pRetVal = new UiaRect { Left = screen.X, Top = screen.Y, Width = screen.Width, Height = screen.Height };
        }
        return 0;
    }

    public int GetEmbeddedFragmentRoots(out IntPtr pRetVal)
    {
        pRetVal = IntPtr.Zero;
        return 0;
    }

    public int SetFocus() => 0;

    public int GetFragmentRoot(out IntPtr pRetVal)
    {
        pRetVal = bridge.NativeRootFragmentRoot();
        return 0;
    }
}
