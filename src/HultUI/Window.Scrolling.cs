using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Primitives;
using HultUI.Core.Rendering;

namespace HultUI;

// Scrolling by the pointer and by keys nothing else used: scrollbars, the middle button's autoscroll, and
// the scroller a run of wheel events belongs to.
public sealed partial class Window
{
    private IScrollbarDraggable? _scrollbarDragTarget;
    private IScrollbarDraggable? _scrollbarHoverTarget;
    // Middle-button autoscroll, the way Windows does it: the press anchors an origin and
    // the pointer's distance from it becomes a speed, so the view keeps moving while the
    // button is held and nothing else has to happen. The view is captured on press rather
    // than re-hit-tested per frame, so a pointer dragged out over another list (or off the
    // window entirely) keeps scrolling the one the gesture started in.
    private IAutoScrollable? _autoScrollTarget;
    // The tree the press was in (the root, or an open overlay's content), and whether it was an
    // overlay's: a view a rebuild replaced is found again in it, and one whose overlay closed
    // ends the gesture rather than handing it to the page underneath.
    private Element? _autoScrollTree;
    private bool _autoScrollInOverlay;
    private Point _autoScrollOrigin;
    private Point _autoScrollPointer;
    private long _autoScrollLastMs;

    // Which scroller the current run of wheel events belongs to (see WheelGesture).
    private readonly WheelGesture _wheelGesture = new();

    /// <summary>How far the pointer must leave the origin before anything moves. Also the
    /// radius the anchor marker is drawn at, so the zone you have to come back into to stop
    /// is the circle you can see.</summary>
    private const float AutoScrollDeadZone = 14f;

    /// <summary>Layout units per second of scroll, per unit of pointer displacement past the
    /// dead zone. Linear rather than one of the accelerating curves: it is the one shape
    /// where the distance you are holding the pointer at predicts the speed you get.</summary>
    private const float AutoScrollGain = 9f;

    /// <summary>
    /// A scroll key nothing used scrolls the view the focus is in, as in a browser: a page whose one link
    /// or button is at the top is read on with the keys, though Tab has nowhere further to go. In a field
    /// only the page keys do: the others are its caret's, also where the caret cannot move. False when
    /// nothing scrolled.
    /// </summary>
    private bool ScrollByUnusedKey(KeyDownEvent down, Element? target)
    {
        if (down.StopPropagation || down.Handled || down.IsComposing || _contextMenuElement is not null
            || target is null || !ReferenceEquals(target, _focusManager.FocusedElement) || !ScrollViewElement.IsScrollKey(down)
            || (down.TargetTakesText && down.Key is not (KeyCode.PageUp or KeyCode.PageDown)))
            return false;
        return ScrollViewElement.ScrollFrom(target, down.Key);
    }

    /// <summary>The nearest scrollable surface above <paramref name="target"/> that opts into
    /// middle-click autoscroll and has somewhere left to scroll. Nested lists resolve
    /// inwards, which is what a pointer inside the inner one means.</summary>
    /// <remarks>Matched on <see cref="IAutoScrollable"/> rather than on a scroll view, because
    /// a text area scrolls its own wrapped rows without being one. Looking for the class meant
    /// the gesture worked on every list in an app and did nothing on the wall of text those
    /// lists were there to open — Meridian's response body, most visibly.</remarks>
    private static IAutoScrollable? FindAutoScrollAncestor(Element? target)
    {
        for (var current = target; current is not null; current = current.Parent)
            if (current is IAutoScrollable { MiddleClickAutoScroll: true, CanAutoScroll: true } sv)
                return sv;
        return null;
    }

    /// <summary>
    /// One frame of autoscroll. The pointer's offset from the anchor is a speed, not a
    /// distance, so the view keeps moving while the button is held even though no further
    /// input arrives — which is the whole difference between this and dragging the content
    /// around by hand.
    /// </summary>
    /// <remarks>The target was captured on press and a rebuild in between can reconcile it
    /// away; writing a scroll offset on that corpse lands on state nothing consumes (and
    /// throws under strict lifetime checks), so a detached one is re-resolved from the
    /// anchor and the gesture carries on.</remarks>
    private void TickAutoScroll()
    {
        if (_autoScrollTarget is null || _root is null) return;

        // Two ways the captured view stops being the live one, and IsDetached only covers the
        // first. A patch marks the *incoming* element detached and keeps the retained one, so
        // a target that was patched is still the right object. A rebuild that *replaces* the
        // element instead drops the old one from the tree without marking anything — it looks
        // perfectly alive, and scrolling it moves something nobody can see. Junction's diff
        // does exactly that, once, part way through a gesture: the scroll stopped dead and the
        // view sat at the top. Shown in the window, not in the root: a dialog's view is never
        // in the root, and taken for replaced on every frame it was found again under the
        // pointer — the scrim once the pointer left it, a second view, the page under a popover.
        var captured = (Element)_autoScrollTarget;
        if (captured.IsDetached || !IsShownInWindow(captured))
        {
            // Found again in the tree the press was in, under the anchor the press made rather
            // than the pointer, which is off the view by then: moving it away is the gesture. A
            // replaced root is the new root; an overlay that closed took its view with it, and
            // the gesture ends rather than going on in whatever is under the anchor now.
            Element tree;
            if (!_autoScrollInOverlay) tree = _root;
            else if (_autoScrollTree is { } overlayTree && IsShownInWindow(overlayTree)) tree = overlayTree;
            else
            {
                EndAutoScroll();
                return;
            }
            var origin = tree.OverlayOrigin;
            var anchor = new Point(_autoScrollOrigin.X - origin.X, _autoScrollOrigin.Y - origin.Y);
            var live = FindAutoScrollAncestor(HitTester.HitTest(tree, anchor));
            // Nothing yet: the replacement is built but this tick runs before layout, so on
            // its first frame it has no content size and cannot say whether it scrolls. Keep
            // the old reference and ask again next frame rather than giving up — dropping it
            // here ended the gesture for good, one frame after any rebuild.
            if (live is null) return;
            // Carry the position over, so a rebuild during the gesture does not throw the
            // reader back to the top. The same promise PatchFrom already keeps for a patched
            // scroll view; a replaced one had nobody keeping it.
            live.ScrollOffsetY = _autoScrollTarget.ScrollOffsetY;
            _autoScrollTarget = live;
        }

        long now = Application.Platform.TimeProvider.GetUtcNow().ToUnixTimeMilliseconds();
        float dt = Math.Clamp((now - _autoScrollLastMs) / 1000f, 0f, 0.25f);
        _autoScrollLastMs = now;

        float vx = Ramp(_autoScrollPointer.X - _autoScrollOrigin.X);
        float vy = Ramp(_autoScrollPointer.Y - _autoScrollOrigin.Y);
        if (vx == 0f && vy == 0f) return;   // back inside the dead zone: parked, not finished

        // A scroll view hears it as the user's (UserScrolled); a text area has no listener to tell.
        if (_autoScrollTarget is ScrollViewElement view) view.ScrollByUser(view.AlongLine(vx * dt), vy * dt);
        else _autoScrollTarget.ScrollBy(vx * dt, vy * dt);

        // Speed in layout units per second from the pointer's displacement on one axis,
        // measured past the dead zone so the first unit of movement outside it crawls
        // rather than jumping.
        static float Ramp(float displacement)
        {
            float magnitude = Math.Abs(displacement) - AutoScrollDeadZone;
            return magnitude <= 0f ? 0f : Math.Sign(displacement) * magnitude * AutoScrollGain;
        }
    }

    /// <summary>Ends a middle-button autoscroll: on the release, or when its overlay closes.</summary>
    private void EndAutoScroll()
    {
        _autoScrollTarget = null;
        _autoScrollTree = null;    // held past the gesture, a closed dialog's tree could not be collected
        _root?.MarkPaintDirty();   // take the anchor marker off the screen
        SetCursorOf(_lastHoveredElement);
    }

    /// <summary>The anchor an autoscroll is measured from: a ring at the dead zone's radius,
    /// so the circle you have to bring the pointer back into to stop is the one on screen.
    /// Drawn by the window rather than by the list, because it belongs to the gesture.</summary>
    private void RenderAutoScrollAnchor(IRenderContext ctx)
    {
        var theme = Application.Theme;
        float r = AutoScrollDeadZone;
        var box = new Rect(_autoScrollOrigin.X - r, _autoScrollOrigin.Y - r, r * 2, r * 2);
        ctx.DrawRoundedRect(box, new CornerRadius(r), theme.Surface, theme.Border, new Thickness(1f));
        ctx.DrawRoundedRect(
            new Rect(_autoScrollOrigin.X - 2f, _autoScrollOrigin.Y - 2f, 4f, 4f),
            new CornerRadius(2f), theme.TextColor, Color.Transparent, default);
    }

    /// <summary>
    /// Walks from the hit target up through ancestors looking for a ScrollViewElement
    /// whose scrollbar was clicked. Returns true if a drag was started or track was clicked.
    /// </summary>
    /// <summary>
    /// Moves the "pointer is on the bar" flag from whichever scroll view had it to this one.
    ///
    /// <para>One at a time: the bars do not overlap, and the walk above stops at the innermost
    /// match. Tracking the flag here rather than letting each view work it out is what makes
    /// the *leaving* case reliable — a view whose bar the pointer has left is, by definition,
    /// no longer on the path being walked, so it will never hear about it on its own.</para>
    /// </summary>
    private void SetScrollbarHover(IScrollbarDraggable? next, Point pos)
    {
        if (!ReferenceEquals(_scrollbarHoverTarget, next))
        {
            _scrollbarHoverTarget?.SetScrollbarHover(null);
            _scrollbarHoverTarget = next;
        }
        // Told on every move, not only on the change: an element with more than one bar needs
        // the position to know which of them the pointer is on now.
        next?.SetScrollbarHover(pos);
    }

    private bool TryStartScrollbarDrag(Element target, Point pos)
    {
        Element? current = target;
        while (current is not null)
        {
            if (current is IScrollbarDraggable sb && sb.TryStartScrollbarDrag(pos))
            {
                if (sb.IsDraggingScrollbar)
                    _scrollbarDragTarget = sb;
                return true;
            }
            current = current.Parent;
        }
        if (ScrollbarBeside(target, ref pos) is not { } beside || !beside.TryStartScrollbarDrag(pos)) return false;
        if (beside.IsDraggingScrollbar) _scrollbarDragTarget = beside;
        return true;
    }

    /// <summary>
    /// The scroll view whose thumb the pointer is beside (<see cref="ScrollViewElement.BesideScrollbar"/>), over
    /// content that has no use for it: a bar is 12 wide and lies on the content, so what takes the pointer
    /// there keeps it. <paramref name="at"/> becomes the point on the bar.
    /// </summary>
    private static ScrollViewElement? ScrollbarBeside(Element? target, ref Point at)
    {
        for (var el = target; el is not null; el = el.Parent)
        {
            if (el is ScrollViewElement { TakesPointer: false } view && view.BesideScrollbar(at) is { } on)
            {
                at = on;
                return view;
            }
            if (HitTester.Claims(el, at)) break;
        }
        return null;
    }
}
