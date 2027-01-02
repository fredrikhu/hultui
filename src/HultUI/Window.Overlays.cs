using HultUI.Core.Accessibility;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Rendering;
using HultUI.Core.Styling;

namespace HultUI;

// What is open over the content (IOverlayHost): dialogs, popovers, dropdown lists, menus and tooltips, each a
// tree of its own that is placed, laid out, drawn, hit-tested and closed here.
public sealed partial class Window
{
    // ──── Overlay state ────
    private readonly List<OverlayEntry> _overlays = [];
    private int _nextOverlayId = 1;

    /// <summary>Open overlay content roots (tooltips, context menus, dialogs), in z-order. For test harnesses and
    /// <see cref="Application.RebuildAll"/>.</summary>
    internal IEnumerable<Element> OverlayContents
    {
        get
        {
            foreach (var overlay in _overlays)
                yield return overlay.Content;
        }
    }

    // ──── Overlay system (IOverlayHost) ────

    public OverlayHandle ShowOverlay(Element content, float x, float y, bool dismissOnOutsideClick = true, bool hitTestable = true, Action? onDismissed = null, bool modal = false) =>
        Show(new OverlayEntry
        {
            Id = _nextOverlayId++,
            Content = content,
            X = x,
            Y = y,
            DismissOnOutsideClick = dismissOnOutsideClick,
            IsHitTestable = hitTestable,
            IsModal = modal,
            OnDismissed = onDismissed,
            FocusBefore = _focusManager.FocusedElement,
            TabFromBefore = _focusManager.TabFrom,
        });

    OverlayHandle IOverlayHost.ShowTooltip(Element content, Func<Size, Size, Point> place, Action? onDismissed) =>
        Show(new OverlayEntry
        {
            Id = _nextOverlayId++,
            Content = content,
            DismissOnOutsideClick = false,
            IsHitTestable = false,
            IsTooltip = true,
            OnDismissed = onDismissed,
            FocusBefore = _focusManager.FocusedElement,
            TabFromBefore = _focusManager.TabFrom,
            Place = place,
        });

    public OverlayHandle ShowAnchoredOverlay(Element content, Element anchor, Func<Size, Size, Point> place,
        bool dismissOnOutsideClick = true, Action? onDismissed = null, bool modal = false) =>
        Show(new OverlayEntry
        {
            Id = _nextOverlayId++,
            Content = content,
            DismissOnOutsideClick = dismissOnOutsideClick,
            IsModal = modal,
            OnDismissed = onDismissed,
            FocusBefore = _focusManager.FocusedElement,
            TabFromBefore = _focusManager.TabFrom,
            Anchor = anchor,
            Place = place,
        });

    private OverlayHandle Show(OverlayEntry entry)
    {
        // The tooltip of the button that opened a menu, open or still in its delay, would lie over the
        // menu and take the Escape meant for it. So would a control's own (a chart's).
        if (entry.IsPopup)
        {
            HideTooltip();
            for (int i = _overlays.Count - 1; i >= 0; i--) DismissTooltipAt(i);
        }

        var content = entry.Content;
        entry.WantedX = entry.X;
        entry.WantedY = entry.Y;

        OpensOverPictures(content);
        // Set overlay host so elements inside the overlay can show/close overlays
        content.OverlayHost = this;
        // And the window's focus, as the root has it, so Focus() works inside: a dialog's field
        // can take the keyboard. (Style resolution hands it down to the content's children.)
        content.FocusManager = _focusManager;
        // And the window's accessibility observer, as the root has it, when a reader sees the overlay
        // (a tooltip is not in the tree): a change inside — a check box, a field's value, a menu's
        // selection — is told as one in the main tree is. The content has no parent, so its elements
        // found no observer, and such a change waited for the next rebuild, often the close.
        if (entry.IsHitTestable) content.AccessibilityObserver = _a11yObserver;

        // Resolve style and layout immediately so we can clamp to viewport
        var theme = Application.Theme;
        StyleResolver.Resolve(content, theme, DirectionOf(entry));
        entry.StyleResolved = true;

        LayOutOverlay(entry);

        if (entry.Place is not null)
            PlaceOverlay(entry);
        else
            KeepOverlayOnScreen(entry);

        _overlays.Add(entry);
        content.MotionOwner.StartEnter();
        _root?.MarkPaintDirty();
        A11yOverlaysChanged(entry, opened: true);
        // A modal overlay takes the keys, and with them what text input is armed for.
        if (entry.IsModal) ResolveTextInput();
        return new OverlayHandle { Id = entry.Id };
    }

    /// <summary>The direction an overlay is laid out in: that of the element it belongs to (a dropdown's
    /// list, a popover, a menu bar's menu), or the application's for one that belongs to none (a dialog, and
    /// a context menu, whose words are the application's also when it opens on a page of code).</summary>
    private LayoutDirection DirectionOf(OverlayEntry entry) =>
        entry.Direction ?? entry.Anchor?.ResolvedInherited.LayoutDirection ?? Application.LayoutDirection;

    /// <summary>Whether <see cref="OverlayEntry.WantedX"/> is the overlay's right edge.</summary>
    private bool StartsRight(OverlayEntry entry) => entry.FromItsStart && DirectionOf(entry) == LayoutDirection.Rtl;

    /// <summary>Lays an overlay out, no larger than the window less a margin (<see cref="PopupFit"/>).
    /// Every layout of every overlay is this one.</summary>
    private void LayOutOverlay(OverlayEntry entry)
    {
        // Under a keyboard there is nothing left of the system's bar at the bottom.
        var safe = _keyboardInset > 0 ? _safeArea with { Bottom = 0f } : _safeArea;
        entry.Fit.LayOut(entry.Content, _layoutEngine, new Size(PlatformWindow.LayoutWidth, OverlayAreaHeight), safe);
        entry.LayoutDone = true;
    }

    /// <summary>Puts an overlay at a point, and tells its tree where that is, so the window boxes
    /// of the elements in it (<see cref="Element.WindowBorderBox"/>) are where they are drawn.</summary>
    private static void MoveOverlay(OverlayEntry entry, float x, float y)
    {
        if (entry.X != x || entry.Y != y) entry.Moved = true;
        entry.X = x;
        entry.Y = y;
        entry.Content.OverlayOrigin = new Point(x, y);
    }

    /// <summary>Puts an overlay opened at a point where it was asked to be, as far as the window has
    /// room for it: on opening, and at each new size of the window.</summary>
    private void KeepOverlayOnScreen(OverlayEntry entry)
    {
        var content = entry.Content;
        float vw = PlatformWindow.LayoutWidth;
        float vh = OverlayAreaHeight;
        float width = content.Layout.Width;
        // No room where it was asked for: a flyout goes to its parent's other side when it fits
        // there (FlipEdge), anything else in from the window's edge.
        float x;
        if (StartsRight(entry))
            x = entry.WantedX - width >= 0 ? entry.WantedX - width
                : entry.FlipEdge is { } left && left + width <= vw ? left
                : Math.Min(0, vw - width);
        else
            x = entry.WantedX + width <= vw ? entry.WantedX
                : entry.FlipEdge is { } right && right - width >= 0 ? right - width
                : Math.Max(0, vw - width);
        float y = entry.WantedY + content.Layout.Height > vh ? Math.Max(0, vh - content.Layout.Height) : entry.WantedY;
        (x, y) = entry.Fit.Inset(x, y, new Size(width, content.Layout.Height));
        (x, y) = InsideSafeArea(x, y, width, content.Layout.Height);
        MoveOverlay(entry, x, y);
    }

    /// <summary>Asks an anchored overlay where it goes now: its anchor may have scrolled, the
    /// window may have changed size, or its own content may have grown.</summary>
    private void PlaceOverlay(OverlayEntry entry)
    {
        var content = entry.Content;
        var at = entry.Place!(new Size(content.Layout.Width, content.Layout.Height),
            new Size(PlatformWindow.LayoutWidth, OverlayAreaHeight));
        var (x, y) = entry.Fit.Inset(at.X, at.Y, new Size(content.Layout.Width, content.Layout.Height));
        (x, y) = InsideSafeArea(x, y, content.Layout.Width, content.Layout.Height);
        MoveOverlay(entry, x, y);
    }

    public void CloseOverlay(OverlayHandle handle)
    {
        for (int i = _overlays.Count - 1; i >= 0; i--)
        {
            if (_overlays[i].Id == handle.Id)
            {
                RemoveOverlayAt(i);
                _root?.MarkPaintDirty();
                return;
            }
        }
    }

    /// <summary>
    /// Removes an overlay. If the focus was inside it, it goes back to what had it when the
    /// overlay opened, while that is still in the window; otherwise nowhere. Left on an element
    /// that has gone, the keys would go to it and reach nothing.
    /// </summary>
    private void RemoveOverlayAt(int index)
    {
        var entry = _overlays[index];
        _overlays.RemoveAt(index);
        // The pointer may have been over it (a menu closed by its own item): hover is settled
        // after the next frame. A tooltip is never hovered.
        if (entry.IsHitTestable) _hoverMayBeStale = true;
        // A wheel gesture latched to a scroller in it lets go: nothing can be over that now, and
        // the latch would keep the overlay's whole tree alive until the next wheel event.
        if (_wheelGesture.Latched is { } latched && TopOf(latched) == entry.Content) _wheelGesture.Release();
        // A film or a pending completion in it, as one of a tree SetRoot replaced, hears of no unmount.
        ReleaseClaimsOfElementsNotShown();
        // What changes in it from now on is nothing a reader sees.
        if (ReferenceEquals(entry.Content.AccessibilityObserver, _a11yObserver))
            entry.Content.AccessibilityObserver = null;
        // Before the focus leaves it, below: its elements' nodes are found in its part until the frame.
        A11yOverlaysChanged(entry, opened: false);
        // The slots its elements took for nodes of their own (a menu's items) go with it: the
        // content was never added to a parent, so no unmount gives them back.
        AccessibleOwnerSlots.ReleaseTree(entry.Content);
        var hadFocus = _focusManager.FocusedElement;
        bool held = hadFocus is not null && TopOf(hadFocus) == entry.Content;
        if (held)
            _focusManager.SetFocus(entry.FocusBefore is { } before && IsInWindow(before) ? before : null);
        // With none to give back, Tab goes on from where it did before. A place in the overlay would keep its
        // tree alive, too.
        if (held || (_focusManager.TabFrom is { } from && TopOf(from.At) == entry.Content))
            _focusManager.TabFrom = entry.TabFromBefore is { } place && IsInWindow(place.At) ? place : null;
        // A modal overlay gone gives the keys back, and with them what text input is armed for.
        ResolveTextInput();
        EndPicturesNotShown();
        KeepOverlayPicture(entry, hadFocus);

        static Element TopOf(Element element)
        {
            while (element.Parent is { } parent) element = parent;
            return element;
        }

        bool IsInWindow(Element element)
        {
            var top = TopOf(element);
            return top == _root || _overlays.Exists(o => o.Content == top);
        }
    }

    // ──── Where the keyboard is ────
    //
    // A modal overlay holds the keyboard: keys go to it, and Tab walks only its controls. Any
    // other overlay is a scope for Tab once it holds the focus — Tab from a field in a popover
    // cycles in the popover rather than jumping to the first control of the page underneath —
    // and otherwise keys simply follow the focus, as they always have.

    /// <summary>Index of the overlay whose tree holds <paramref name="element"/>; -1 for the
    /// main tree, and -2 for an element in neither, which the window no longer shows.</summary>
    private int OverlayIndexOf(Element element)
    {
        var top = element;
        while (top.Parent is { } parent) top = parent;
        if (top == _root) return -1;
        for (int i = _overlays.Count - 1; i >= 0; i--)
            if (_overlays[i].Content == top) return i;
        return -2;
    }

    private int TopmostModalIndex()
    {
        for (int i = _overlays.Count - 1; i >= 0; i--)
            if (_overlays[i].IsModal) return i;
        return -1;
    }

    public void UpdateOverlayPosition(OverlayHandle handle, float x, float y)
    {
        for (int i = 0; i < _overlays.Count; i++)
        {
            if (_overlays[i].Id == handle.Id)
            {
                var size = new Size(_overlays[i].Content.Layout.Width, _overlays[i].Content.Layout.Height);
                _overlays[i].WantedX = StartsRight(_overlays[i]) ? x + size.Width : x;
                _overlays[i].WantedY = y;
                (x, y) = _overlays[i].Fit.Inset(x, y, size);
                MoveOverlay(_overlays[i], x, y);
                _root?.MarkPaintDirty();
                return;
            }
        }
    }

    /// <summary>What a frame's overlays did before its accessibility phase (<see cref="PrepareOverlays"/>).</summary>
    [Flags]
    private enum OverlayChanges : byte
    {
        None = 0,
        /// <summary>Children added, removed or replaced in an overlay a reader sees.</summary>
        Structure = 1,
        /// <summary>An overlay a reader sees was laid out again or put somewhere else.</summary>
        Bounds = 2,
        /// <summary>Some overlay, a tooltip too, was styled or laid out again.</summary>
        Work = 4,
    }

    /// <summary>
    /// Styles, lays out and places the open overlays, as the root is styled and laid out, before
    /// the frame's accessibility phase; and says what changed in the ones a reader sees (any but a
    /// tooltip, <see cref="BuildAccessibilityTreeWithOverlays"/>): children (the tree is built again)
    /// or bounds (the coalesced layout refresh, as a scroll or a resize). Overlay trees are separate
    /// roots, so no flag of theirs reaches the root's. This ran in <see cref="RenderOverlays"/>, after
    /// the phase: a component that changed its children in an open dialog or command palette, a
    /// label that moved others in a menu, built no tree until something else did, and a reader kept
    /// the list it saw when the overlay opened. A window that draws nothing (minimized) runs it too.
    /// </summary>
    private OverlayChanges PrepareOverlays(Theme theme)
    {
        var changes = OverlayChanges.None;
        for (int i = 0; i < _overlays.Count; i++)
        {
            var overlay = _overlays[i];
            var content = overlay.Content;
            bool seen = overlay.IsHitTestable;

            if (!overlay.StyleResolved || (content.DirtyFlags & DirtyFlags.Style) != 0)
            {
                StyleResolver.Resolve(content, theme, DirectionOf(overlay));
                // As the root's: what the pass resolved is not resolved again under a list that
                // realizes rows while it is drawn.
                ClearFlags(content, DirtyFlags.Style | DirtyFlags.StyleSubtree);
                overlay.StyleResolved = true;
                changes |= OverlayChanges.Work;
            }

            if (!overlay.LayoutDone || (content.DirtyFlags & DirtyFlags.Layout) != 0)
            {
                LayOutOverlay(overlay);
                changes |= OverlayChanges.Work;
                if (seen)
                {
                    changes |= OverlayChanges.Bounds;
                    overlay.A11yStale = true;
                }
            }

            // Every frame, not only on a relayout: the anchor moves with the page under it.
            if (overlay.Place is not null)
                PlaceOverlay(overlay);
            else if (overlay.WindowResized)
                KeepOverlayOnScreen(overlay);
            overlay.WindowResized = false;
            if (overlay.Moved)
            {
                overlay.Moved = false;
                if (seen)
                {
                    changes |= OverlayChanges.Bounds;
                    overlay.A11yStale = true;
                }
            }

            // The keyboard's place, where the popup scrolls: a dialog opens with its first control in
            // view, and a window that shrank under it shows the control the user was on. Scrolled with
            // the frame's other reveals (RevealMovedFocus).
            if (overlay.RevealFocus)
            {
                overlay.RevealFocus = false;
                if (_revealFocusOf is null && FocusedElement is { } focused && OverlayIndexOf(focused) == i)
                    _revealFocusOf = focused;
            }

            // A virtual list realizes its rows as it is drawn, after the accessibility phase. In an
            // overlay a reader sees, that would leave the part of the tree built in this frame
            // without them, and the flags that say so end with the frame: a command palette's list
            // was told a key late, or not at all. With a reader listening, a part about to be built
            // gets the rows now. What realizing marks on the way up (the layout a list has just done
            // itself) would have ended with the frame too: left set, the overlay was laid out again
            // as it was drawn.
            if (seen && (overlay.A11yStale || (content.DirtyFlags & DirtyFlags.Children) != 0)
                && _accessibilityBridge.IsActive)
            {
                UpdateScrollContent(content);
                ClearFlags(content, DirtyFlags.Layout);
            }
            if (seen && (overlay.A11ySelected || (content.DirtyFlags & DirtyFlags.Children) != 0))
            {
                overlay.A11ySelected = false;
                overlay.A11yStale = true;
                changes |= OverlayChanges.Structure | OverlayChanges.Work;
            }
        }
        return changes;
    }

    /// <summary>What drawing does first in each scroll view under <paramref name="element"/>
    /// (<see cref="ScrollViewElement.UpdateContentSize"/>): a list realizes the rows on screen.</summary>
    private static void UpdateScrollContent(Element element)
    {
        if (element is ScrollViewElement view) view.UpdateContentSize();
        var children = element.Children;   // by index, as in ClearFlags
        for (int i = 0; i < children.Count; i++)
            UpdateScrollContent(children[i]);
    }

    // An overlay is drawn from a whole pixel across, as everything in the page is: its boxes are put on pixels
    // from there. One placed by its right edge, its width no whole number of pixels, had both its sides blurred.
    private float OnPixel(float x) =>
        MathF.Round(x * PlatformWindow.DisplayScale, MidpointRounding.AwayFromZero) / PlatformWindow.DisplayScale;

    private void RenderOverlays(IRenderContext ctx, Element? focused, int focusLayer)
    {
        var theme = Application.Theme;
        int picture = 0;
        for (int i = 0; i < _overlays.Count; i++)
        {
            var overlay = _overlays[i];
            var content = overlay.Content;
            RenderOverlayPictures(ctx, ref picture, overlay.Id);

            // Done before the accessibility phase (PrepareOverlays); here for an overlay opened or
            // changed since, while the root was drawn.
            if (!overlay.StyleResolved || (content.DirtyFlags & DirtyFlags.Style) != 0)
            {
                StyleResolver.Resolve(content, theme, DirectionOf(overlay));
                overlay.StyleResolved = true;
            }

            if (!overlay.LayoutDone || (content.DirtyFlags & DirtyFlags.Layout) != 0)
            {
                LayOutOverlay(overlay);
            }

            // Again after the root is drawn: an anchor can be placed by its own drawing (a row
            // realized as its list draws). The same place as before, when it is not.
            if (overlay.Place is not null)
                PlaceOverlay(overlay);

            ctx.PushTranslate(OnPixel(overlay.X), overlay.Y);
            ElementRenderer.RenderTree(content, ctx);
            ctx.Pop();
            overlay.Drawn = true;
            if (i == focusLayer) RenderFocusVisual(ctx, focused!);
        }
        RenderOverlayPictures(ctx, ref picture, int.MaxValue);
    }

    /// <param name="pointer">What a press or hover there goes to (<see cref="HitTester.PointerTarget"/>),
    /// rather than what is drawn there.</param>
    private (Element? element, Point offset) HitTestOverlays(Point pos, bool pointer = false, bool realize = false)
    {
        // Test back-to-front: last overlay = topmost, checked first
        for (int i = _overlays.Count - 1; i >= 0; i--)
        {
            var overlay = _overlays[i];
            if (!overlay.IsHitTestable) continue;
            var localPoint = new Point(pos.X - overlay.X, pos.Y - overlay.Y);
            var hit = realize ? HitTestRealizing(overlay.Content, localPoint)
                : pointer ? HitTester.PointerTarget(overlay.Content, localPoint)
                : HitTester.HitTest(overlay.Content, localPoint);
            if (hit is not null)
                return (hit, new Point(overlay.X, overlay.Y));
        }
        return (null, default);
    }

    /// <summary>Whether <paramref name="pos"/>, a press on <paramref name="target"/>, is on the anchor of a
    /// light-dismiss overlay above level <paramref name="above"/> (-1 for the main tree).</summary>
    private bool PressIsOnAnchorAbove(Point pos, Element target, int above)
    {
        for (int i = _overlays.Count - 1; i > above; i--)
        {
            var overlay = _overlays[i];
            if (overlay.DismissOnOutsideClick && overlay.Anchor is { IsHosted: true } anchor
                && (anchor.WindowBorderBox.Contains(pos) || ReferenceEquals(anchor, target)))
                // A typed date picker's date: the press closes its calendar and puts the keyboard
                // on the part under it (IOverlayAnchor).
                return anchor is not IOverlayAnchor own || own.TakesPressWhileOpen(pos);
        }
        return false;
    }

    /// <summary>Closes the light-dismiss overlays above level <paramref name="above"/>: all of
    /// them for a press in the main tree (-1) or in a modal dialog, which is a page of its own;
    /// only anchored ones for a press in any other overlay, as a menu whose flyout stays open
    /// while its own rows are pressed. A context menu or a dropdown's list opened from a dialog
    /// (unanchored) stayed open on a press elsewhere in the dialog.</summary>
    private void DismissOverlaysOnOutsideClick(int above = -1)
    {
        bool all = above < 0 || _overlays[above].IsModal;
        for (int i = _overlays.Count - 1; i > above; i--)
        {
            // A dismissal callback can close other overlays.
            if (i >= _overlays.Count) continue;
            if (_overlays[i].DismissOnOutsideClick && (all || _overlays[i].Anchor is not null))
            {
                // Clear context menu state if this overlay is the context menu
                if (_overlays[i].Id == _contextMenuOverlay.Id)
                {
                    _contextMenuOverlay = default;
                    _contextMenuElement = null;
                    _contextMenuNavigate = null;
                    NotifyContextMenuClosed(MenuCloseReason.Dismissed);
                }
                // A flyout: it and the flyouts inside it leave the stack (those, above it, have gone
                // already in this loop), and the item it belonged to is no longer pinned open. Left
                // pinned, a hover back over that item opened nothing: its flyout was taken as open.
                for (int level = _contextSubmenus.Count - 1; level >= 0; level--)
                {
                    if (_contextSubmenus[level].Overlay.Id != _overlays[i].Id) continue;
                    _contextSubmenus.RemoveRange(level, _contextSubmenus.Count - level);
                    if (ContextMenuAt(level) is { } parent) PinContextMenuItem(parent, -1);
                    break;
                }
                var dismissed = _overlays[i].OnDismissed;
                RemoveOverlayAt(i);
                _root?.MarkPaintDirty();
                UnhandledExceptions.Call(dismissed);
            }
        }
    }

    /// <summary>
    /// Closes every light-dismiss overlay — context menus, dropdown lists, popovers — as a press
    /// outside them does. The window does it itself when it loses the foreground
    /// (<see cref="Deactivated"/>) and on a press on its custom title bar or edges; this is for the
    /// presses it still never hears of, as one on a standard (non-custom) title bar on Windows.
    /// Overlays shown with <c>dismissOnOutsideClick: false</c> (dialogs, tooltips) stay.
    /// </summary>
    public void DismissPopups()
    {
        if (_overlays.Count > 0) DismissOverlaysOnOutsideClick();
    }

    /// <summary>
    /// Closes every overlay the window shows — menus, dropdown lists, popovers, tooltips and
    /// overlays their owners close themselves — and, with <paramref name="includeDialogs"/>, the
    /// modal ones too: <see cref="Core.Dialogs.Dialog.Confirm"/>, <see cref="Core.Dialogs.Dialog.Show{TResult}"/>
    /// and any other overlay shown with <c>modal: true</c>. Each closes the way a dismissal
    /// closes it: a menu's owner is told <see cref="MenuCloseReason.Dismissed"/>, an overlay's
    /// <c>onDismissed</c> runs, and a dialog resolves with its default result, as Escape gives
    /// (false for a confirmation), even one that does not close on Escape. For a window whose
    /// content is replaced at once, a lock screen: nothing it showed stays above it.
    /// </summary>
    public void CloseOverlays(bool includeDialogs = false)
    {
        // Before the early return: a tooltip still in its show delay is no overlay yet, and
        // would otherwise open over whatever replaced its owner's content.
        HideTooltip();
        if (_overlays.Count > 0)
        {
            CloseContextMenu(MenuCloseReason.Dismissed);
            for (int i = _overlays.Count - 1; i >= 0; i--)
            {
                // A dismissal callback can close other overlays.
                if (i >= _overlays.Count) continue;
                var entry = _overlays[i];
                if (entry.IsModal && !includeDialogs) continue;
                RemoveOverlayAt(i);
                _root?.MarkPaintDirty();
                UnhandledExceptions.Call(entry.OnDismissed);
            }
        }
        // Nor does one fade away over it.
        EndOverlayPictures();
    }
}
