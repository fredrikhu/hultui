using HultUI.Core.Layout;

namespace HultUI.Core.Elements;

/// <summary>Why a menu opened with <see cref="IOverlayHost.OpenMenu"/> closed.</summary>
public enum MenuCloseReason
{
    /// <summary>An item was chosen; its action has run.</summary>
    Chosen,
    /// <summary>Escape — a step back, not a dismissal: a menu bar returns to its titles.</summary>
    Escape,
    /// <summary>A click outside, or the owner closed it.</summary>
    Dismissed,
    /// <summary>Another menu opened in its place.</summary>
    Replaced,
}

/// <summary>
/// What an owner of menus — a menu bar — asks of <see cref="IOverlayHost.OpenMenu"/> beyond the
/// items: to be told when the menu closes and why, and to be handed ← and → when the menu has no
/// use for them, so the keys can move to the neighbouring menu.
/// </summary>
public sealed class MenuRequest
{
    /// <summary>Runs once when the menu closes, after a chosen item's action.</summary>
    public Action<MenuCloseReason>? Closed { get; init; }

    /// <summary>← with no submenu to close (-1), → with no submenu to open (+1); the other way round in a
    /// menu from right to left.</summary>
    public Action<int>? Navigate { get; init; }

    /// <summary>Starts with the first item highlighted — a menu opened from the keyboard.</summary>
    public bool HighlightFirst { get; init; }

    /// <summary>The direction of the menu, which is its owner's (<see cref="Element.IsRightToLeft"/>); null for
    /// the application's. The place it opens at is its top left corner, or its top right one from right to
    /// left: a menu under a control goes to that control's side then.</summary>
    public LayoutDirection? LayoutDirection { get; init; }
}
