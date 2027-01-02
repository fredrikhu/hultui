using HultUI.Core.Events;
using HultUI.Core.Layout;

namespace HultUI.Core.Elements;

internal sealed class OverlayEntry
{
    public required int Id { get; init; }
    public required Element Content { get; init; }
    public float X { get; set; }
    public float Y { get; set; }
    /// <summary>Where the overlay was asked to be, which <see cref="X"/> and <see cref="Y"/> are
    /// unless the window held it back: what a window of another size keeps on screen, so one that
    /// grows again gives the overlay its place back.</summary>
    public float WantedX { get; set; }
    /// <summary>The vertical half of <see cref="WantedX"/>.</summary>
    public float WantedY { get; set; }
    /// <summary>Where the overlay's other edge goes when it has no room at <see cref="WantedX"/>:
    /// a menu's flyout opens on its parent's other side then, rather than being pushed back over the
    /// parent it belongs to. Null shifts the overlay in from the window's edge.</summary>
    public float? FlipEdge { get; init; }
    /// <summary>The direction it is laid out in when it is not its anchor's, nor the application's.</summary>
    public LayoutDirection? Direction { get; init; }
    /// <summary><see cref="WantedX"/> is the side a line starts on in the overlay: its left edge, or its
    /// right one from right to left. A menu, which goes on from the place it was opened at.</summary>
    public bool FromItsStart { get; init; }
    public bool DismissOnOutsideClick { get; init; }
    /// <summary>Runs when the host dismisses the overlay on an outside click — the one
    /// close the owner did not initiate, so the one it has to be told about. An explicit
    /// <c>CloseOverlay</c> does not raise it; the caller already knows.</summary>
    public Action? OnDismissed { get; init; }
    public bool IsHitTestable { get; init; } = true;
    /// <summary>A tooltip (<c>IOverlayHost.ShowTooltip</c>): Escape closes it before any other
    /// overlay hears the key.</summary>
    public bool IsTooltip { get; init; }
    /// <summary>Holds the keyboard while open — see <c>IOverlayHost.ShowOverlay</c>.</summary>
    public bool IsModal { get; init; }
    /// <summary>A menu, a dropdown's list, a popover or a dialog, rather than something shown beside what
    /// the user is doing: no tooltip of what opened it lies over it.</summary>
    public bool IsPopup => IsHitTestable && (DismissOnOutsideClick || IsModal);
    /// <summary>What had the focus when the overlay opened: where it goes back to when the
    /// overlay closes holding it.</summary>
    public Element? FocusBefore { get; init; }
    /// <summary>Where Tab went on from when it opened (<see cref="FocusManager.TabFrom"/>), as it does again once
    /// it closes.</summary>
    public TabPlace? TabFromBefore { get; init; }
    /// <summary>The element an anchored overlay belongs to: a press on it while the overlay is
    /// open closes the overlay and goes no further.</summary>
    public Element? Anchor { get; init; }
    /// <summary>Where an anchored overlay goes, from its laid-out size and the window's; asked
    /// again every frame, so the overlay follows its anchor.</summary>
    public Func<Primitives.Size, Primitives.Size, Primitives.Point>? Place { get; init; }
    /// <summary>What lays the overlay out no larger than the window (<c>Window.LayOutOverlay</c>).</summary>
    public PopupFit Fit { get; } = new();
    /// <summary>Set when the overlay opens and when the window changes size: its next frame scrolls the
    /// focused control in it into view, where it scrolls.</summary>
    public bool RevealFocus { get; set; } = true;
    public bool StyleResolved { get; set; }
    /// <summary>Set when a frame has shown it. One that closes before has nothing to fade away.</summary>
    public bool Drawn { get; set; }
    public bool LayoutDone { get; set; }
    /// <summary>Set when the window changes size: its next frame, once the overlay is laid out at
    /// that size, keeps it on screen, as an opening does.</summary>
    public bool WindowResized { get; set; }
    /// <summary>Set when the overlay is put somewhere else; the window's next frame takes it as a
    /// move of everything in it, for the accessibility tree's bounds, and clears it.</summary>
    public bool Moved { get; set; }
    /// <summary>Set when something in the overlay changed that its part of the accessibility tree
    /// does not have yet (its children, its layout, its place); cleared when that part is built.</summary>
    public bool A11yStale { get; set; }
    /// <summary>Set when an overlay a reader sees opens: the applied accessibility tree has no part for
    /// it yet. Cleared when its part is built, on its own or with the tree.</summary>
    public bool A11yOpened { get; set; }
    /// <summary>Set when one of a set in the overlay was selected (a palette's chosen row): the
    /// window's next frame builds its part of the accessibility tree at once, as for a change of
    /// its children, and clears it.</summary>
    public bool A11ySelected { get; set; }
}
