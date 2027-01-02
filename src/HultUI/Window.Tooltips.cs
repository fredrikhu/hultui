using HultUI.Core.Animation;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Primitives;

namespace HultUI;

// Tooltips: whose is due, by hover or by keyboard focus, when it opens and where, and what closes it.
public sealed partial class Window
{
    // ──── Tooltip state ────
    private Element? _tooltipOwner;
    private TweenHandle? _tooltipDelayTween;
    private OverlayHandle _tooltipOverlay;
    private Element? _tooltipContent;
    // The keyboard put the tooltip's owner in focus: the focus holds the tooltip, not the pointer.
    private bool _tooltipByFocus;
    // The pointer moved onto the open tooltip, which stays while it is there.
    private bool _pointerOnTooltip;
    // The last input was a key that may move the focus: a focus that moves now opens a tooltip.
    private bool _keyMovesFocus;

    // ──── Tooltip ────

    private void UpdateTooltipHover(Element? hitTarget)
    {
        // A finger hovers nothing: no tooltip opens for touch (a long press will show one,
        // docs/design/GESTURES.md §4), and one showing goes.
        if (PointerContext.IsTouch) hitTarget = null;
        var (owner, text) = FindTooltipOwner(hitTarget);

        // Same owner — nothing to do
        if (owner == _tooltipOwner) return;

        // The keyboard's tooltip stays while its owner has the focus, whatever the pointer crosses;
        // another owner under the pointer takes over.
        if (owner is null && _tooltipByFocus && !PointerContext.IsTouch) return;

        // The pointer is on the tooltip itself, or on its way there: it stays, to be read with a
        // magnifier that follows the pointer (WCAG 1.4.13, hoverable). Only once a move of the
        // pointer brought it there: a scroll that takes the owner away from under it closes it.
        if (_pointerOnTooltip && PointerIsOnTooltip()) return;

        // Owner changed — hide current tooltip/cancel pending timer
        HideTooltip();

        if (owner is null || text is null) return;

        ScheduleTooltip(owner, text);
    }

    /// <summary>The focus moved to <paramref name="element"/>. Moved by a key, it opens the tooltip a
    /// pointer over the element would, after the same delay; a tooltip the focus opened goes with it.</summary>
    private void UpdateTooltipFocus(Element? element)
    {
        var (owner, text) = _keyMovesFocus ? FindTooltipOwner(element) : (null, null);
        if (owner is null || text is null)
        {
            if (_tooltipByFocus) HideTooltip();
            return;
        }
        if (owner != _tooltipOwner)
        {
            HideTooltip();
            ScheduleTooltip(owner, text);
        }
        _tooltipByFocus = true;
    }

    /// <summary>Whether the pointer is on the open tooltip, or in the gap between it and its owner.</summary>
    private bool PointerIsOnTooltip()
    {
        if (!_tooltipOverlay.IsValid || _tooltipContent is not { } tip || _tooltipOwner is not { } owner) return false;
        var box = tip.WindowBorderBox;
        var from = owner.WindowBorderBox;
        float top = box.Y >= from.Bottom ? from.Bottom : box.Y;
        float bottom = box.Bottom <= from.Y ? from.Y : box.Bottom;
        return new Rect(box.X, top, box.Width, bottom - top).Contains(_pointerAt);
    }

    /// <summary>Closes the topmost tooltip, a control's own (a chart's) included, for Escape: it stays
    /// closed until the pointer or the focus comes to its owner anew. False when none is open, or the key is
    /// for what the tip is about (<see cref="TooltipElement.LeavesEscapeTo"/>).</summary>
    private bool DismissTooltip()
    {
        for (int i = _overlays.Count - 1; i >= 0; i--)
        {
            if (i < _overlays.Count && _overlays[i].Content is TooltipElement { LeavesEscapeTo: { } about }
                && _focusManager.FocusedElement is { } focused && FocusTraversal.Encloses(about, focused)) continue;
            if (DismissTooltipAt(i)) return true;
        }
        return false;
    }

    /// <summary>Closes overlay <paramref name="i"/> if it is a tooltip, and tells its control.</summary>
    private bool DismissTooltipAt(int i)
    {
        // A control that is told can close other overlays.
        if (i >= _overlays.Count || !_overlays[i].IsTooltip) return false;
        var dismissed = _overlays[i].OnDismissed;
        // The owner is kept: a move over it is no news, and does not open the tooltip again.
        if (_overlays[i].Id == _tooltipOverlay.Id)
        {
            _tooltipOverlay = default;
            _tooltipContent = null;
        }
        RemoveOverlayAt(i);
        _root?.MarkPaintDirty();
        UnhandledExceptions.Call(dismissed);
        return true;
    }

    // A method of its own: the show callback captures owner and text, and C# allocates a
    // captured local's closure where the local's scope begins. In UpdateTooltipHover that was
    // its first line, which every pointer move runs, tooltip or not.
    private void ScheduleTooltip(Element owner, string text)
    {
        // Start show delay
        _tooltipOwner = owner;
        var theme = Application.Theme;
        float delay = theme.Tooltip.ShowDelay;
        // A timer: the loop wakes once for it, not every frame interval of the delay.
        _tooltipDelayTween = Animate.After(delay, () => ShowTooltipOverlay(owner, text));
    }

    private void ShowTooltipOverlay(Element owner, string text)
    {
        _tooltipDelayTween = null;

        // Owner may have left the window during the delay: removed itself, or under an ancestor
        // that was (which keeps the owner's OverlayHost), or in an overlay that has closed.
        if (owner.OverlayHost is null || !IsShownInWindow(owner)) return;

        var theme = Application.Theme;
        var tt = theme.Tooltip;

        var tooltip = new TooltipElement(text, tt);

        _tooltipContent = tooltip;
        _tooltipOverlay = ((IOverlayHost)this).ShowTooltip(tooltip, (tip, window) => PlaceTooltip(owner, tip, window));
    }

    /// <summary>Below the owner, or above it where the window has no room below: a tooltip pushed up
    /// from the window's edge covered the very control it is about.</summary>
    private Point PlaceTooltip(Element owner, Size tip, Size window)
    {
        // Window box rather than layout box: a tooltip on a row in a scrolled list would otherwise
        // appear beside where that row would be if nothing had scrolled, and one in a popover where
        // the popover's corner is.
        var at = owner.WindowContentBox;
        float gap = Application.Theme.Tooltip.Gap;
        float below = at.Y + owner.Layout.Height + gap;
        float above = owner.WindowBorderBox.Y - gap - tip.Height;
        float y = below + tip.Height <= window.Height ? below
            : above >= 0 ? above
            : Math.Max(0f, window.Height - tip.Height);
        return new Point(Math.Clamp(at.X, 0f, Math.Max(0f, window.Width - tip.Width)), y);
    }

    private void HideTooltip()
    {
        if (_tooltipDelayTween is { } tween)
        {
            tween.Cancel();
            _tooltipDelayTween = null;
        }

        if (_tooltipOverlay.IsValid)
        {
            CloseOverlay(_tooltipOverlay);
            _tooltipOverlay = default;
        }

        _tooltipContent = null;
        _tooltipOwner = null;
        _tooltipByFocus = false;
        _pointerOnTooltip = false;
    }

    /// <summary>The nearest element with a tooltip, from <paramref name="element"/> up, and its text;
    /// none while it has a popup open.</summary>
    private (Element? owner, string? text) FindTooltipOwner(Element? element)
    {
        var current = element;
        while (current is not null)
        {
            if (current.TooltipText is not null)
                return HasPopupOpen(current) ? (null, null) : (current, current.TooltipText);
            current = current.Parent;
        }
        return (null, null);
    }

    /// <summary>Whether a popup opened from <paramref name="owner"/>, or from inside it, is showing. A
    /// menu counts for every element: it has the keys, Escape among them, whatever it opened on.</summary>
    private bool HasPopupOpen(Element owner)
    {
        if (_contextMenuElement is not null) return true;
        for (int i = 0; i < _overlays.Count; i++)
            if (_overlays[i] is { IsPopup: true } popup && (IsIn(popup.Anchor) || IsIn(popup.FocusBefore)))
                return true;
        return false;

        bool IsIn(Element? element)
        {
            for (; element is not null; element = element.Parent)
                if (ReferenceEquals(element, owner)) return true;
            return false;
        }
    }

    bool IOverlayHost.HasPopupOpen(Element owner) => HasPopupOpen(owner);
}
