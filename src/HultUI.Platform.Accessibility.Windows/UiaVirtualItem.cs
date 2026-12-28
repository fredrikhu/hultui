using System.Runtime.Versioning;
using HultUI.Core.Accessibility;
using HultUI.Core.Elements;
using HultUI.Core.Localization;
using HultUI.Core.Primitives;

namespace HultUI.Platform.Accessibility.Windows;

/// <summary>
/// Provider logic for a single item of a large virtualized list, provisioned on
/// demand rather than materialized as an <see cref="AccessibilityNode"/>. It
/// carries only its owning list and index; name, bounds, sibling count and
/// activation are resolved live through the bridge/host each time UIA asks — so a
/// list of any size costs nothing until assistive tech actually walks into it.
/// Its selected state and its list's number of items are what the list's node carries
/// (<see cref="AccessibilityNode.Served"/>), as the selection's events told them.
/// </summary>
/// <remarks>
/// A fresh native object is created per navigation result (see
/// <see cref="WindowsAccessibilityBridge.NativeVirtualItem"/>); UIA tracks
/// identity by the stable runtime id from <see cref="VirtualItemId"/>, so these
/// need no caching. One a client still holds after its item went with the list's end, or with
/// the list, answers <see cref="ElementNotAvailable"/>; after the list shrank to item nodes, its
/// item's node answers for it.
/// </remarks>
[SupportedOSPlatform("windows")]
internal sealed class UiaVirtualItem(WindowsAccessibilityBridge bridge, ElementId listId, int index)
    : INativeSimple, INativeFragment, IElementBound
{
    /// <summary>UIA_E_ELEMENTNOTAVAILABLE: what an element that is gone answers.</summary>
    private const int ElementNotAvailable = unchecked((int)0x80040201);

    /// <summary>An item of a list that left the tree is gone with it.</summary>
    public bool Gone => bridge.IsGone(listId);

    /// <summary>The owning list, so ItemContainer can decode a startAfter item.</summary>
    public ElementId ListId => listId;

    /// <summary>This item's index within the list.</summary>
    public int Index => index;

    // ── IRawElementProviderSimple ──

    public int GetProviderOptions(out int pRetVal)
    {
        pRetVal = UiaInterop.ProviderOptions_ServerSideProvider;
        return 0;
    }

    public int GetPatternProvider(int patternId, out IntPtr pPatternProvider)
    {
        pPatternProvider = IntPtr.Zero;
        if (bridge.EagerItem(listId, index) is { } node) return node.GetPatternProvider(patternId, out pPatternProvider);
        if (bridge.ServedItemGone(listId, index)) return ElementNotAvailable;
        // Invoke and SelectionItem both route through the synthetic id back to the
        // list — the same path materialized list items use.
        var id = VirtualItemId.For(listId, index);
        object? provider = patternId switch
        {
            UiaInterop.UIA_InvokePatternId => new UiaInvokeProvider(bridge, id),
            // A menu's entry is no SelectionItem (UiaFragment.OffersSelection).
            UiaInterop.UIA_SelectionItemPatternId when !bridge.ServesMenuItems(listId) => new UiaSelectionItemProvider(bridge, id),
            UiaInterop.UIA_ScrollItemPatternId => new UiaScrollItemProvider(bridge, id),
            _ => null,
        };
        pPatternProvider = provider is null ? IntPtr.Zero : NativeProvider.Create(provider);
        return 0;
    }

    public int GetPropertyValue(int propertyId, out UiaVariant pRetVal)
    {
        if (bridge.EagerItem(listId, index) is { } node) return node.GetPropertyValue(propertyId, out pRetVal);
        if (bridge.ServedItemGone(listId, index))
        {
            pRetVal = UiaVariant.Empty;
            return ElementNotAvailable;
        }
        pRetVal = propertyId switch
        {
            UiaInterop.UIA_NamePropertyId when bridge.GetVirtualItemLabel(listId, index) is { } name
                => UiaVariant.FromBStr(name),
            UiaInterop.UIA_ControlTypePropertyId => UiaVariant.FromInt(bridge.ServedItemControlType(listId)),
            UiaInterop.UIA_CulturePropertyId when UiaInterop.LocaleOf(bridge.LanguageOf(listId) ?? Strings.Language) is { } locale
                => UiaVariant.FromInt(locale),
            UiaInterop.UIA_IsEnabledPropertyId => UiaVariant.FromBool(bridge.GetVirtualItemEnabled(listId, index)),
            UiaInterop.UIA_IsOffscreenPropertyId => UiaVariant.FromBool(bridge.GetVirtualItemOffscreen(listId, index)),
            // As an item node's wrapper answers it, from the state its events told.
            UiaInterop.UIA_SelectionItemIsSelectedPropertyId when !bridge.ServesMenuItems(listId)
                => UiaVariant.FromBool(bridge.GetServedItemSelected(listId, index)),
            // The list's current item has the reader's focus while the list holds it, as an item node does.
            UiaInterop.UIA_IsKeyboardFocusablePropertyId => UiaVariant.FromBool(true),
            // "2 of 3,000": its place among the items the list serves, as an item node's.
            UiaInterop.UIA_PositionInSetPropertyId => UiaVariant.FromInt(index + 1),
            UiaInterop.UIA_SizeOfSetPropertyId => UiaVariant.FromInt(bridge.GetVirtualItemCount(listId)),
            UiaInterop.UIA_HasKeyboardFocusPropertyId => UiaVariant.FromBool(bridge.HasReaderFocus(VirtualItemId.For(listId, index))),
            _ => UiaVariant.Empty,
        };
        return 0;
    }

    public int GetHostRawElementProvider(out IntPtr pRetVal)
    {
        pRetVal = IntPtr.Zero;
        return 0;
    }

    // ── IRawElementProviderFragment ──

    public int Navigate(int direction, out IntPtr pRetVal)
    {
        if (bridge.EagerItem(listId, index) is { } node) return node.Navigate(direction, out pRetVal);
        pRetVal = IntPtr.Zero;
        if (bridge.ServedItemGone(listId, index)) return ElementNotAvailable;
        pRetVal = direction switch
        {
            UiaInterop.NavigateDirection_Parent => bridge.NativeFragment(listId),
            UiaInterop.NavigateDirection_NextSibling when index + 1 < bridge.GetVirtualItemCount(listId)
                => bridge.NativeVirtualItem(listId, index + 1),
            UiaInterop.NavigateDirection_PreviousSibling when index > 0
                => bridge.NativeVirtualItem(listId, index - 1),
            // A table's row has its cells. A list's item has no children: Zero, which a cell of no table is.
            UiaInterop.NavigateDirection_FirstChild => bridge.NativeCell(listId, index, 0, NativeProvider.As.Fragment),
            UiaInterop.NavigateDirection_LastChild => bridge.NativeCell(listId, index,
                (bridge.TableOf(listId)?.Columns?.Count ?? 0) - 1, NativeProvider.As.Fragment),
            _ => IntPtr.Zero,
        };
        return 0;
    }

    public int GetRuntimeId(out IntPtr pRetVal)
    {
        // Answered even once gone: it is how UI Automation knows which element went.
        pRetVal = UiaInterop.BuildRuntimeId(VirtualItemId.For(listId, index).Value);
        return 0;
    }

    public int GetBoundingRectangle(out UiaRect pRetVal)
    {
        if (bridge.EagerItem(listId, index) is { } node) return node.GetBoundingRectangle(out pRetVal);
        pRetVal = default;
        if (bridge.ServedItemGone(listId, index)) return ElementNotAvailable;
        if (bridge.TryGetVirtualItemScreenRect(listId, index, out Rect screen))
            pRetVal = new UiaRect { Left = screen.X, Top = screen.Y, Width = screen.Width, Height = screen.Height };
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
