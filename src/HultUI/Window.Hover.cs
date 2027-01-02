using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Primitives;
using HultUI.Core.Styling;

namespace HultUI;

// What the pointer is over, and its cursor: hover follows a move, and is settled again where the content
// changed or scrolled under a pointer that stood still.
public sealed partial class Window
{
    private Element? _lastHoveredElement;
    // Whether the hovered element may have left the window since hover was last settled: a frame
    // changed some tree's children, a hit-testable overlay closed, or the root was replaced.
    private bool _hoverMayBeStale;
    // How far hover has followed content that scrolled under the pointer: ScrollViewElement.ContentMoves
    // when this window last hit-tested hover again for it (FollowScrollWithHover).
    private int _contentMovesFollowed;
    // The cursor the pointer move last took from the hovered element's style, and whether
    // the cursor on screen is still that one (not a scrollbar's, a drag's, an autoscroll's).
    // Lets a style change show without waiting for the next move.
    private CursorType _hoverCursor;
    private CursorImage? _hoverCursorImage;
    private bool _cursorFollowsHover;

    /// <summary>Whether nothing is marked in the main tree or any open overlay: the window shows the
    /// trees as they are styled and laid out, so hover can be hit-tested against them at once, as a
    /// move is, rather than at the end of a frame.</summary>
    private bool ShowsTreeAsLaidOut()
    {
        if (_root is null || _root.DirtyFlags != DirtyFlags.None) return false;
        for (int i = 0; i < _overlays.Count; i++)
            if (_overlays[i].Content.DirtyFlags != DirtyFlags.None) return false;
        return true;
    }

    // ──── Hover ────

    /// <summary>
    /// Points hover at what is under <paramref name="pos"/> (the overlays first, the topmost
    /// layer, then the main tree), and the cursor, the scrollbar's hover, the tooltip and the
    /// DevTools inspector with it. Returns the element and the point in its tree's coordinates.
    /// <paramref name="realize"/>: between a scroll and the drawing of its frame, the lists the
    /// point is over make the rows their offsets now show first (<see cref="HitTestRealizing"/>).
    /// </summary>
    private (Element? Target, Point At) HoverAt(Point pos, KeyModifiers modifiers, bool realize = false)
    {
        var (overlayTarget, overlayOffset) = HitTestOverlays(pos, pointer: true, realize);
        var target = overlayTarget ?? (realize ? HitTestRealizing(_root!, pos) : HitTester.PointerTarget(_root!, pos));
        // The Windows custom frame owns the maximize button as non-client
        // (HTMAXBUTTON); keep the client pipeline out of it.
        if (overlayTarget is null && IsNonClientMaximizeButton(target)) target = null;
        var at = overlayTarget is not null
            ? new Point(pos.X - overlayOffset.X, pos.Y - overlayOffset.Y)
            : pos;
        MoveHoverTo(target, at, modifiers);

        // Update cursor based on hovered element's resolved style. A scrollbar
        // track overrides to the default arrow, so a scrollable element's own
        // cursor (e.g. a TextArea's text caret) doesn't bleed onto its bar.
        // The bars are asked in their tree's space (at), as the press asks them.
        var cursor = CursorOf(target, at, modifiers);
        var cursorImage = CursorImageOf(target, cursor);
        _hoverCursorAt = (at, modifiers);
        IScrollbarDraggable? overScrollbar = null;
        for (var el = target; el is not null; el = el.Parent)
        {
            if (el is IScrollbarDraggable sb && sb.IsPointOverScrollbar(at))
            {
                cursor = CursorType.Default;
                cursorImage = null;
                overScrollbar = sb;
                break;
            }
        }
        var onBar = at;
        if (overScrollbar is null && !PointerContext.IsTouch && ScrollbarBeside(target, ref onBar) is { } beside)
        {
            cursor = CursorType.Default;
            cursorImage = null;
            overScrollbar = beside;
        }
        // A finger changes no cursor and widens no scrollbar: neither shows under a finger
        // (docs/design/POINTER-IDENTITY.md §3).
        if (PointerContext.IsTouch) return FinishHover(target, at);
        SetCursor(cursor, cursorImage);
        _hoverCursor = cursor;
        _hoverCursorImage = cursorImage;
        _cursorFollowsHover = overScrollbar is null;
        SetScrollbarHover(overScrollbar, onBar);
        return FinishHover(target, at);
    }

    /// <summary><see cref="HoverAt"/>'s tail, the mouse's and a finger's alike.</summary>
    private (Element? Target, Point At) FinishHover(Element? target, Point at)
    {
        // Tooltip tracking
        UpdateTooltipHover(target);

        // Update DevTools inspector
        if (_devTools.IsEnabled)
            _devTools.HoveredElement = target;
        return (target, at);
    }

    /// <summary>
    /// Moves hover to <paramref name="target"/>. When a build has removed the element hover was on
    /// since (or its overlay closed), the removed part of the chain leaves first and hover goes on
    /// from the deepest part still shown, which never lost the pointer: exactly one leave for each
    /// element that went and one enter for each that is new.
    /// </summary>
    private void MoveHoverTo(Element? target, Point at, KeyModifiers modifiers)
    {
        if (_lastHoveredElement is { } was && !ReferenceEquals(was, target) && !IsShownInWindow(was))
            _pointerState.LeaveRemoved(DeepestHoveredShown(), at, modifiers);
        _pointerState.UpdateHover(target, at, modifiers);
        _lastHoveredElement = target;
    }

    /// <summary>
    /// Hit-tests hover again where the pointer rests when the element it was over has left the
    /// window: a build removed it (a key switched the view, a list made its rows again) or its
    /// overlay closed. Left there, that element kept the whole old view alive through its Parent
    /// and Children links until the pointer next moved or left the window: Meridian with a
    /// 2,000-endpoint spec, 7.8 of 28 MB after a key switched the view. As a move there would,
    /// and as browsers do, the removed part of the chain gets its leave and the element now under
    /// the pointer its enter and its hover look, which the next frame draws. A tooltip owned by
    /// what went closes; one for the new element opens after the usual delay.
    ///
    /// <para>Not while a press holds the pointer (a capture, a drag, a selection, a slider, an
    /// autoscroll): hover stays as it is until the release, as on a move, and the release settles it,
    /// at once when nothing is marked, or else at the end of the frame it marked (HandleInputEvent's
    /// tail). Nothing when nothing is hovered (the pointer is outside the window or has
    /// never been in it), or when the hovered element is still shown, as after most builds: then this
    /// is one walk up from the hovered element, and only in a frame that changed some tree's children.</para>
    /// </summary>
    private void SettleHover()
    {
        if (PointerHeld) return;
        _hoverMayBeStale = false;
        if (_lastHoveredElement is not { } hovered || IsShownInWindow(hovered)) return;
        long handlers = EventDispatcher.HandlerInvocationCount;
        int drawn = _pointerState.DrawnHoverChanges;
        HoverAt(_pointerAt, _pointerModifiers);
        // What the new hover changes on screen mostly asks for its frame itself: a hover or pressed
        // look marks its element (InteractionStyles), a scrollbar its bar, a tooltip that closes the
        // window. Three things do not, and only they need a frame from here: a list's tint under the
        // row the pointer is on, drawn from the row's hover (VirtualListElement.HoverHighlight), an
        // app's enter or leave handler, which may change what is drawn without marking it (as after a
        // move, HandleInputEvent's tail), and the DevTools inspector, which draws the hovered element.
        // The frame was asked for every time: Junction's commit file walk, with the pointer resting on
        // the diff, drew each key twice, the second frame the same pixels (plan 17 round 12).
        if (EventDispatcher.HandlerInvocationCount != handlers || _pointerState.DrawnHoverChanges != drawn
            || _devTools.IsEnabled)
            _root?.MarkPaintDirty();
    }

    /// <summary>
    /// Hit-tests hover again where the pointer rests after some scroll view's content moved
    /// (<see cref="ScrollViewElement.ContentMoves"/>): the wheel, a key, a reveal, an offset set from
    /// code, a clamp, and with them a sticky header's shift. Called from a frame that draws, after its
    /// style, layout and overlays and before its accessibility phase and its drawing, so the frame
    /// that shows the scroll shows the hover where the pointer is, as browsers do: the row that
    /// scrolled away gets its leave, the row now under the pointer its enter, its hover look, a list's
    /// tint under it, the cursor it asks for, and a tooltip after the usual delay; a tooltip showing for
    /// what scrolled away closes, as on a move off it. Until plan 17's round 14 hover stayed on the row
    /// that scrolled away until the pointer moved (Junction's History after 4 of 4 wheel series). Also
    /// called from a release with nothing marked (below).
    ///
    /// <para>The lists under the pointer make the rows their offsets now show first, as drawing would
    /// next (<see cref="HitTestRealizing"/>). Nothing while a press holds the pointer (a drag keeps
    /// its target): the release follows, at once when nothing is marked and the window shows the
    /// trees as laid out, or else in the frame it marked (HandleInputEvent's tail). Nothing but a read when the
    /// pointer is outside the window or has never been in it. Touch arrives as SDL's mouse events and
    /// is followed as the mouse is.</para>
    /// </summary>
    /// <returns>Whether an enter or leave handler ran, which may have marked style or layout.</returns>
    private bool FollowScrollWithHover()
    {
        if (PointerHeld) return false;
        _contentMovesFollowed = ScrollViewElement.ContentMoves;
        if (_lastHoveredElement is null) return false;
        long handlers = EventDispatcher.HandlerInvocationCount;
        HoverAt(_pointerAt, _pointerModifiers, realize: true);
        return EventDispatcher.HandlerInvocationCount != handlers;
    }

    /// <summary>
    /// A hit test under <paramref name="top"/> (the root or an open overlay's content) that first
    /// makes the rows of the lists the point is over (<see cref="HitTester.PointerTarget"/>), as
    /// drawing would next, and drops what that marks on the way up, as the end of the frame drops what
    /// drawing marks: the style and layout the lists have done themselves for their new rows, and their
    /// change of children unless the tree had one already (a build). Left set, the layout marks would
    /// lay the window out again and the children's change would build the accessibility tree again
    /// in a scroll's frame, which drawing's rows never did.
    /// </summary>
    private static Element? HitTestRealizing(Element top, Point point)
    {
        var children = top.DirtyFlags & DirtyFlags.Children;
        var hit = HitTester.PointerTarget(top, point, realize: true);
        ClearFlags(top, DirtyFlags.Style | DirtyFlags.StyleSubtree | DirtyFlags.Layout | (DirtyFlags.Children & ~children));
        return hit;
    }

    /// <summary>Before a frame's flags are cleared: a change of some tree's children in it (a build
    /// before it, or a list that realized its rows as it was drawn) may have taken away the hovered
    /// element, or the scroller the last wheel gesture latched to. Nothing when neither is held;
    /// otherwise a flag read, one per open overlay, and the walk up from a latched scroller only
    /// in a frame that changed some tree.</summary>
    private void NoteStructureChange()
    {
        if (_lastHoveredElement is null && _wheelGesture.Latched is null) return;
        if (!SomeTreeChangedChildren()) return;
        if (_lastHoveredElement is not null) _hoverMayBeStale = true;
        // A latched scroller the build removed: held until the next wheel event — which may be
        // minutes away, or never — it kept the whole view it was in alive (Meridian's Discovery
        // map behind the Requests view, 8 MB at 2,000 endpoints). Checked whether or not anything
        // is hovered: the pointer may have left the window.
        if (_wheelGesture.Latched is { } latched && !IsShownInWindow(latched))
            _wheelGesture.Release();
    }

    /// <summary>Whether the children of the window's tree or an open overlay's changed in this
    /// frame (<see cref="DirtyFlags.Children"/> reaches the top of its tree).</summary>
    private bool SomeTreeChangedChildren()
    {
        if ((_root!.DirtyFlags & DirtyFlags.Children) != 0) return true;
        for (int i = 0; i < _overlays.Count; i++)
            if ((_overlays[i].Content.DirtyFlags & DirtyFlags.Children) != 0) return true;
        return false;
    }

    /// <summary>The deepest element still shown of a hover chain whose bottom has gone: down from the
    /// root, or the open overlay the chain is in, through the child that still has the hover. Null
    /// when nothing of it is shown (its overlay closed, or the root was replaced).</summary>
    private Element? DeepestHoveredShown()
    {
        Element? at = _root is { IsHovered: true } ? _root : null;
        for (int i = 0; at is null && i < _overlays.Count; i++)
            if (_overlays[i].Content.IsHovered) at = _overlays[i].Content;
        while (at is not null)
        {
            var children = at.Children;   // by index: foreach over the interface boxes an enumerator
            Element? next = null;
            for (int i = 0; i < children.Count && next is null; i++)
                if (children[i].IsHovered) next = children[i];
            if (next is null) return at;
            at = next;
        }
        return null;
    }

    /// <summary>
    /// After a style pass: the hovered element may want a different cursor now — a web page
    /// reports the one it wants just after the move that caused it — and the pointer need not
    /// move again for it to show. Only while the cursor on screen came from that element.
    /// </summary>
    private void ReapplyHoverCursor()
    {
        if (!_cursorFollowsHover || _lastHoveredElement is not { } hovered) return;
        if (_pointerCaptureTarget is not null || _isDragging || _autoScrollTarget is not null) return;
        var cursor = CursorOf(hovered, _hoverCursorAt.At, _hoverCursorAt.Modifiers);
        var cursorImage = CursorImageOf(hovered, cursor);
        if (cursor == _hoverCursor && ReferenceEquals(cursorImage, _hoverCursorImage)) return;
        _hoverCursor = cursor;
        _hoverCursorImage = cursorImage;
        SetCursor(cursor, cursorImage);
    }

    /// <summary>The cursor over <paramref name="element"/> at <paramref name="at"/>, in its tree's space: a
    /// hand on a link in its text, the arrow on a text area's line numbers, else what its resolved style asks for.</summary>
    private static CursorType CursorOf(Element? element, Point at, KeyModifiers modifiers) =>
        (element is { IsEffectivelyEnabled: true } ? LinkNodes.Of(element)?.CursorAt(at, modifiers) : null)
        ?? (element as TextAreaElement)?.CursorAt(at) ?? CursorOf(element);

    /// <summary>Where the pointer was in the hovered element's tree when <see cref="HoverAt"/> last chose
    /// a cursor, and the modifiers held.</summary>
    private (Point At, KeyModifiers Modifiers) _hoverCursorAt;

    /// <summary>The cursor an element's resolved style asks for, or the default arrow for none.</summary>
    private void SetCursorOf(Element? element)
    {
        var cursor = CursorOf(element);
        SetCursor(cursor, CursorImageOf(element, cursor));
    }

    /// <summary>The cursor type <paramref name="element"/>'s resolved style asks for. Over a disabled
    /// element the arrow, in place of one that invites a click, typing or a drag.</summary>
    private static CursorType CursorOf(Element? element)
    {
        var cursor = element?.ResolvedInherited.Cursor ?? CursorType.Default;
        return element is { IsEffectivelyEnabled: false }
            && cursor is not (CursorType.NotAllowed or CursorType.Wait or CursorType.Progress or CursorType.None)
            // Nor the hand over a read-only date; the text cursor stays over text that can be selected.
            || element is { TakesEdits: false } && cursor == CursorType.Pointer
            ? CursorType.Default : cursor;
    }

    /// <summary>The picture behind <see cref="CursorType.Image"/>, looked up only for that type.</summary>
    private static CursorImage? CursorImageOf(Element? element, CursorType cursor) =>
        cursor == CursorType.Image && element is not null ? StyleResolver.CursorImageOf(element) : null;

    /// <summary>A cursor type, or the app's picture when the type is <see cref="CursorType.Image"/>.
    /// The platform only ever gets <see cref="CursorType.Image"/> with its picture.</summary>
    private void SetCursor(CursorType cursor, CursorImage? image)
    {
        if (cursor == CursorType.Image && image is not null)
            PlatformWindow.SetCursor(image);
        else
            PlatformWindow.SetCursor(cursor == CursorType.Image ? CursorType.Default : cursor);
    }
}
