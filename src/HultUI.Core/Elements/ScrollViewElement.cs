using HultUI.Core.Accessibility;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Rendering;

namespace HultUI.Core.Elements;

public partial class ScrollViewElement : BoxElement, IScrollbarDraggable, IAutoScrollable, IPanScrollable
{
    protected float _scrollOffsetX;
    protected float _scrollOffsetY;
    protected float _contentWidth;
    protected float _contentHeight;

    /// <summary>An offset set from code while this view had nothing to clamp it against on that
    /// axis (no size yet, or no content), kept as given for the layout pass to apply
    /// (<see cref="ApplyHeldOffsets"/>). NaN when none is held.</summary>
    private float _heldOffsetX = float.NaN, _heldOffsetY = float.NaN;

    /// <summary>
    /// How far the content is scrolled sideways, from the side a line starts on: from its left edge, or
    /// from its right one in a right-to-left view (<see cref="Element.IsRightToLeft"/>), so 0 is the start
    /// in both. Setting it clamps it to the content: between 0 and how far the content reaches past the
    /// view.
    ///
    /// <para>Set before the view has a size or content to clamp against (before its first layout,
    /// say, on the build that makes it), the offset is kept as given, and the layout pass applies
    /// it, clamped to the content as laid out then. It used to clamp to 0 at once, so a view made
    /// with an offset opened at the start. Reading it back meanwhile gives the offset kept. A later
    /// setting replaces it, the user's scroll (the wheel, the scrollbar, the autoscroll) drops it,
    /// and applying it calls no <see cref="UserScrolled"/>: it is a scroll from code.</para>
    /// </summary>
    public float ScrollOffsetX
    {
        get => float.IsNaN(_heldOffsetX) ? _scrollOffsetX : _heldOffsetX;
        set
        {
            ThrowIfDetached(nameof(ScrollOffsetX));
            if (!CanClampX) { _heldOffsetX = Math.Max(0f, value); return; }
            MoveOffsetX(value);
        }
    }

    /// <summary>
    /// How far the content is scrolled down, from its top. Setting it clamps it to the content, and
    /// an offset set before the view has a size or content to clamp against is kept for the layout
    /// pass, as <see cref="ScrollOffsetX"/>'s is. A reveal asked for after it
    /// (<see cref="ScrollRangeIntoView(float, float)"/>) is applied from it.
    /// </summary>
    public float ScrollOffsetY
    {
        get => float.IsNaN(_heldOffsetY) ? _scrollOffsetY : _heldOffsetY;
        set
        {
            // Scrolling a discarded element is the shape this guard exists for: an overlay
            // that captured the list during a build keeps setting an offset nothing reads.
            ThrowIfDetached(nameof(ScrollOffsetY));
            if (!CanClampY) { _heldOffsetY = Math.Max(0f, value); return; }
            MoveOffsetY(value);
        }
    }

    /// <summary>What scrolling adds to a place on screen across to give the place in the layout there, and
    /// drawing takes off: <see cref="ScrollOffsetX"/>, or its negative in a right-to-left view, whose
    /// content goes on to the left.</summary>
    internal float ScrollShiftX => IsRightToLeft ? -ScrollOffsetX : ScrollOffsetX;

    /// <summary>How far <paramref name="box"/>, in the layout space of this view's content, is from the side
    /// the content starts on: what <see cref="ScrollRangeIntoViewHorizontal"/> takes as its left.</summary>
    public float FromContentStart(in Rect box)
    {
        var content = Layout.AbsoluteContentBox;
        return IsRightToLeft ? content.Right - box.Right : box.X - content.X;
    }

    /// <summary>Where <paramref name="cell"/>, a place in the content measured from its start and top, is
    /// drawn in the view's content box as given, which says in which space: on screen, or in the layout.</summary>
    internal Rect ShownAt(in Rect contentBox, in Rect cell) => FromStart(contentBox,
        new Rect(contentBox.X + cell.X - ScrollOffsetX, contentBox.Y + cell.Y - ScrollOffsetY, cell.Width, cell.Height));

    /// <summary>Moves the view sideways now, clamped to the content, and drops an offset held for
    /// a layout to come: the setter once the view can clamp, and the user's input, which moves what
    /// is on screen or nothing.</summary>
    private protected void MoveOffsetX(float value)
    {
        _heldOffsetX = float.NaN;
        float clamped = ClampX(value);
        if (clamped == _scrollOffsetX) return;
        _scrollOffsetX = clamped;
        NoteContentMoved();
        OffsetsMoved();
        MarkPaintDirty();
        // Children's on-screen positions shifted, so every descendant node's
        // accessibility bounds changed — refresh the a11y tree.
        NotifyAccessibilityPropertyChanged(AccessibilityProperties.BoundingRect);
    }

    /// <summary><see cref="MoveOffsetX"/> down the view.</summary>
    private protected void MoveOffsetY(float value)
    {
        _heldOffsetY = float.NaN;
        float clamped = ClampY(value);
        if (clamped == _scrollOffsetY) return;
        _scrollOffsetY = clamped;
        NoteContentMoved();
        OffsetsMoved();
        MarkPaintDirty();
        NotifyAccessibilityPropertyChanged(AccessibilityProperties.BoundingRect);
    }

    /// <summary>
    /// How many times the content of a scroll view, in any window, has moved: an offset changed by
    /// the user (the wheel, a key, the scrollbar, the autoscroll), by code (the setters, a reveal) or
    /// by the layout (a clamp after the content shrank, an offset held for it). A window compares it
    /// from one drawn frame to the next and, when it changed, hit-tests hover again where the pointer
    /// rests, so the row that scrolled under a still pointer takes its hover in the scroll's own frame.
    /// Bumped with <see cref="Interlocked"/>: headless tests drive windows on several threads at once.
    /// </summary>
    internal static int ContentMoves => Volatile.Read(ref s_contentMoves);
    private static int s_contentMoves;

    private static void NoteContentMoved() => Interlocked.Increment(ref s_contentMoves);

    /// <summary>Writes both offsets as a pass clamps or applies them (the layout's, drawing's), and
    /// counts a change in <see cref="ContentMoves"/>.</summary>
    private protected void SetOffsets(float x, float y)
    {
        if (x == _scrollOffsetX && y == _scrollOffsetY) return;
        _scrollOffsetX = x;
        _scrollOffsetY = y;
        NoteContentMoved();
        OffsetsMoved();
    }

    /// <summary>Puts the view back where it was scrolled to, as far as the content reaches now: after
    /// a layout of several passes, one of which left it less to scroll through
    /// (<see cref="PopupFit"/>).</summary>
    internal void RestoreOffsets(float x, float y) => SetOffsets(ClampX(x), ClampY(y));

    /// <summary>Called after either offset moved, by any path: the user's input, code, a reveal, a
    /// clamp or a held offset applied by the layout pass. <see cref="VirtualListElement{T}"/> keeps
    /// its header at the top of the viewport here. Runs inside the layout pass too, so it moves
    /// boxes and marks nothing.</summary>
    private protected virtual void OffsetsMoved() { }

    /// <summary>
    /// How much of the viewport's top a band the content scrolls under takes: a
    /// <see cref="VirtualListElement{T}"/>'s header. A reveal shows a band below it, and the vertical
    /// bar starts under it. 0 for a plain view.
    /// </summary>
    private protected virtual float ViewportTopInset => 0f;

    // ──── Room for the bars ────
    //
    // The bars are drawn over the content, inside the viewport. Content laid out at the viewport's
    // size leaves room for them itself (a row's end padding), but content that scrolls past the
    // viewport ends under a bar at its far end, where no scroll can move it out: the last row under
    // the horizontal bar, which took its presses too, and the last column's end under the vertical
    // one. So an axis that scrolls to its end there takes the other bar's reach (Scrollbar.HitWidth,
    // what takes a press at rest and what is drawn while hovered) past the content.

    /// <summary>
    /// The room the content takes past its end down the view for the horizontal bar: the bar's
    /// reach while it is shown (<see cref="ShowScrollbarX"/>) over content wider than the viewport,
    /// in a view that scrolls down (its OverflowY is Scroll); else 0. A strip that only scrolls
    /// sideways (<see cref="Builders.ScrollView.Horizontal"/>) takes none.
    /// </summary>
    private protected float RoomForHorizontalBar(float contentWidth, float viewportWidth) =>
        ShowScrollbarX && BoxRead.OverflowY == Overflow.Scroll && contentWidth > viewportWidth + 0.5f
            ? _hBar.HitWidth : 0f;

    /// <summary>
    /// The room the content takes past its end across the view for the vertical bar: the bar's
    /// reach while both bars are shown, the content is wider than the viewport and taller than it
    /// (<paramref name="contentHeight"/> with its own room). A view that does not scroll sideways
    /// takes none: content laid out at the viewport's width leaves room for the bar itself.
    /// </summary>
    private protected float RoomForVerticalBar(float contentWidth, float contentHeight, float viewportWidth, float viewportHeight) =>
        ShowScrollbarX && ShowScrollbarY && contentWidth > viewportWidth + 0.5f && contentHeight > viewportHeight + 0.5f
            ? _vBar.HitWidth : 0f;

    /// <summary>The horizontal bar's reach: what takes a press at rest, and what is drawn while
    /// hovered (Scrollbar.HitWidth).</summary>
    private protected float HorizontalBarReach => _hBar.HitWidth;

    /// <summary>The room at the bottom of the viewport a reveal keeps clear: the horizontal bar's
    /// while it is shown over content that scrolls under it. <see cref="VirtualListElement{T}"/>
    /// works it out from its rows, which a reveal before layout reads.</summary>
    private protected virtual float RevealRoomBottom =>
        RoomForHorizontalBar(_contentWidth, Layout.AbsoluteContentBox.Width);

    /// <summary>Whether an offset set now can be clamped to the content: the view has a width and
    /// its content reaches somewhere. Before the first layout neither is known.</summary>
    private bool CanClampX => Layout.AbsoluteContentBox.Width > 0 && _contentWidth > 0;

    /// <summary><see cref="CanClampX"/> down the view, against <see cref="ScrollExtentY"/>.</summary>
    private bool CanClampY => Layout.AbsoluteContentBox.Height > 0 && ScrollExtentY > 0;

    /// <summary>How far down the content reaches, as <see cref="ClampY"/> clamps against it: the
    /// children's extent as last laid out. <see cref="VirtualListElement{T}"/> knows its rows'.</summary>
    private protected virtual float ScrollExtentY => _contentHeight;

    /// <summary>
    /// Applies an offset held since before this view could clamp it, once it can: clamped to the
    /// content as just laid out. Called from the layout pass, before a held reveal (which is applied
    /// from it), so it writes the offset fields, as <see cref="ApplyPendingReveal"/> does; and it
    /// calls no <see cref="UserScrolled"/>.
    /// </summary>
    private protected void ApplyHeldOffsets()
    {
        if (!float.IsNaN(_heldOffsetX) && CanClampX)
        {
            SetOffsets(ClampX(_heldOffsetX), _scrollOffsetY);
            _heldOffsetX = float.NaN;
        }
        if (!float.IsNaN(_heldOffsetY) && CanClampY)
        {
            SetOffsets(_scrollOffsetX, ClampY(_heldOffsetY));
            _heldOffsetY = float.NaN;
        }
    }

    /// <summary>How far the content reaches across, as the offset clamps against it: with the room
    /// it keeps at its end for the vertical bar when it scrolls sideways under it.</summary>
    public float ContentWidth => _contentWidth;

    /// <summary>How far the content reaches down, as the offset clamps against it: with the room it
    /// keeps at its end for the horizontal bar while that bar is shown over it, and a
    /// <see cref="VirtualListElement{T}"/>'s header.</summary>
    public float ContentHeight => _contentHeight;

    public float ScrollSpeed { get; set; } = 40f;

    public bool ShowScrollbarX { get; set; }
    public bool ShowScrollbarY { get; set; } = true;

    /// <summary>
    /// Windows-style autoscroll: holding the middle button anchors an origin, and moving the
    /// pointer away from it scrolls continuously in that direction — faster the further out,
    /// stopping when the pointer comes back inside the dead zone or the button is released.
    /// On by default, because in a list the middle button otherwise does nothing at all — set
    /// it false where the middle button already means something (a tab strip that closes tabs
    /// with it, say).
    ///
    /// <para>Autoscroll is only claimed when this view can actually scroll, so a middle press
    /// in a short list falls through to the app's own handlers untouched.</para>
    /// </summary>
    public bool MiddleClickAutoScroll { get; set; } = true;

    /// <summary>
    /// Whether a vertical wheel scrolls this view sideways when it cannot use the wheel
    /// vertically itself — the way a list in Windows' list mode moves through its columns.
    /// On for <see cref="Builders.ScrollView.Horizontal"/>: without it a mouse with no tilt
    /// wheel can only reach the rest of a horizontal view with Shift held.
    ///
    /// <para>It defers to the page. While a scroll view around this one can still move the
    /// way the wheel turned, the wheel is left to it, so a horizontal strip inside a scrolling
    /// page does not trap the wheel on its way down the page. Only when nothing around can — a
    /// strip that fills its pane, or a page already at its end — does the strip take it.</para>
    /// </summary>
    public bool VerticalWheelScrollsSideways { get; set; }

    /// <summary>
    /// Who really scrolls this view's content sideways, when it is not the view itself.
    ///
    /// <para>An app that pans one cell of a list beside fixed gutters (a diff's line numbers)
    /// keeps the position elsewhere (<see cref="Builders.HorizontalPan"/>), while the list's own
    /// <see cref="ScrollOffsetX"/> stays at zero. Set this to that, and the wheel's sideways
    /// motion and the middle-click autoscroll's go there — otherwise a reader swiping sideways,
    /// or aiming right of the anchor, over a list with a horizontal scrollbar plainly under it,
    /// gets nothing. Null means the view scrolls sideways with its own offset, as a plain one
    /// does, and as a <see cref="VirtualListElement{T}"/> does with wide rows
    /// (<see cref="VirtualListElement{T}.RowWidth"/>).</para>
    /// </summary>
    public ISidewaysScroller? SidewaysScroller { get; set; }

    /// <summary>
    /// Called after the user moves this view's offset: the wheel, the scrollbar (a track click,
    /// each move of a thumb drag), the autoscroll (the middle button held, a selection held past
    /// the view's edge) and a <see cref="VirtualListElement{T}"/>'s own scroll keys. Read
    /// <see cref="ScrollOffsetX"/> and <see cref="ScrollOffsetY"/> for where it went.
    ///
    /// <para>It is what a view that makes only what is in view, picked from the offset, listens
    /// to (Vesper's Brief columns). The scrollbar and the autoscroll raise no
    /// <see cref="ScrollEvent"/>, so such a view that built again only on the wheel's event showed
    /// blank columns after a track click or a drag. Called once per move that changed the offset,
    /// and last, after the view has moved, so the listener may build its owner again from inside
    /// the call.</para>
    ///
    /// <para>A scroll from code calls nothing: setting the offsets, <see cref="ScrollBy"/>, a
    /// reveal (<see cref="ScrollRangeIntoView(float, float)"/>, including one assistive technology asks for).
    /// Nor does sideways motion handed to a <see cref="SidewaysScroller"/>, which moves the
    /// app's own pan and not this offset. The wheel's <see cref="ScrollEvent"/> is unchanged: its
    /// handlers run as before, and this comes after the view's own handler has moved it.</para>
    /// </summary>
    public Action? UserScrolled { get; set; }

    /// <summary>Calls <see cref="UserScrolled"/> when the user's input moved the offset from
    /// (<paramref name="beforeX"/>, <paramref name="beforeY"/>). The last thing each path does: the
    /// listener may build the view's owner again.</summary>
    private protected void NotifyUserScrolled(float beforeX, float beforeY)
    {
        if (UserScrolled is { } scrolled && (_scrollOffsetX != beforeX || _scrollOffsetY != beforeY))
            scrolled();
    }

    public ScrollViewElement()
    {
        _vBar = new Scrollbar(this);
        _hBar = new Scrollbar(this);

        // Default: vertical scroll. OverflowY=Scroll gives children unlimited
        // vertical space in layout. OverflowX=Hidden clips horizontally.
        Box.OverflowX = Overflow.Hidden;
        Box.OverflowY = Overflow.Scroll;

        OnOwn<ScrollEvent>(OnScroll);
        OnOwn<KeyDownEvent>(OnKeyDown);
    }

    public new static ScrollViewElement New([OriginFile] string? file = null, [OriginLine] int line = 0) =>
        new ScrollViewElement().WithOrigin(file, line);

    /// <summary>
    /// Takes the axes it can move on and leaves the rest to the scroll views around it — see
    /// <see cref="ScrollEvent.Consume"/>. It used to stop the event outright, which cost twice:
    /// a list at the end of its range kept the wheel from the page around it, and an app's own
    /// wheel handler on the list never ran, since stopping also ends the element's remaining
    /// handlers.
    /// </summary>
    private void OnScroll(ScrollEvent evt)
    {
        if (!evt.IsFor(this)) return;
        float dx = evt.RemainingAlongLine * SidewaysWheelStep;
        float dy = evt.RemainingDeltaY * ScrollSpeed;
        if (dx == 0 && dy == 0) return;

        float beforeX = _scrollOffsetX, beforeY = _scrollOffsetY;
        if (dy != 0) MoveOffsetY(beforeY - dy);
        bool movedY = _scrollOffsetY != beforeY;

        // A vertical wheel this view had no use for goes sideways, when it is that kind of
        // view and nothing around it wants the wheel vertically. The motion it then uses is
        // the vertical one, so that is the axis reported used.
        if (dy != 0 && !movedY && dx == 0 && VerticalWheelScrollsSideways && !AncestorCanScrollVertically(dy))
        {
            movedY = ScrollSideways(evt.RemainingDeltaY * SidewaysWheelStep);
            dy = 0;
        }

        // Sideways goes to whoever really scrolls it, as the autoscroll's does (see ScrollBy),
        // and last, for the same reason: a pan rebuilds its owner from inside the call.
        bool movedX = dx != 0 && ScrollSideways(dx);

        evt.Consume(this, movedX, movedY);
        NotifyUserScrolled(beforeX, beforeY);
    }

    /// <summary>Moves the content sideways by a wheel's <paramref name="delta"/> (positive is
    /// back towards the start of a line, as a wheel turned up is), through <see cref="SidewaysScroller"/>
    /// when one is set. True when something moved.</summary>
    private bool ScrollSideways(float delta)
    {
        if (SidewaysScroller is { } sideways)
            return sideways.ScrollSidewaysBy(-delta);
        float before = _scrollOffsetX;
        MoveOffsetX(before - delta);
        return _scrollOffsetX != before;
    }

    /// <summary>Whether a scroll view around this one could move vertically by a wheel's
    /// <paramref name="delta"/> — in which case the vertical wheel is that view's, not ours to
    /// turn sideways.</summary>
    private bool AncestorCanScrollVertically(float delta)
    {
        for (var e = Parent; e is not null; e = e.Parent)
            if (e is ScrollViewElement sv && sv.ClampY(sv._scrollOffsetY - delta) != sv._scrollOffsetY)
                return true;
        return false;
    }

    /// <summary>
    /// How far this view can scroll, from the children's laid-out boxes. Called by the layout
    /// pass, for every scroll view in the tree, whether or not it is on screen.
    ///
    /// <para>This used to be computed by the renderer, which is the pass that <i>culls</i>:
    /// anything falling outside a clipping ancestor is skipped, so a scroll view that had not
    /// been painted reported a content size of zero. That zero is not inert, because the offset
    /// setters clamp against it — setting <see cref="ScrollOffsetY"/> on such a view silently
    /// did nothing, and silent failure is the worse of the two ways to be wrong. A vertical
    /// scroll view nested inside another vertical one hit it every time: whatever sits above it
    /// in the outer view is usually tall enough to push it outside the outer's clip on the
    /// first frame, so it arrived permanently unable to scroll.</para>
    /// </summary>
    internal virtual void UpdateScrollExtent()
    {
        float maxRight = 0;
        float maxBottom = 0;
        bool rtl = IsRightToLeft;

        // By index: this runs for every scroll view every frame, and foreach over the
        // Children interface boxes an enumerator.
        var children = Children;
        for (int i = 0; i < children.Count; i++)
        {
            var childBox = children[i].Layout;
            // From the start of a line, so its end margin is the one on the left from right to left.
            float childRight = childBox.X + childBox.Width + (rtl ? childBox.Margin.Left : childBox.Margin.Right);
            float childBottom = childBox.Y + childBox.Height + childBox.Margin.Bottom;
            maxRight = Math.Max(maxRight, childRight);
            maxBottom = Math.Max(maxBottom, childBottom);
        }

        // With the room each scrolling axis keeps at its end for the other bar (RoomForHorizontalBar).
        var viewport = Layout.AbsoluteContentBox;
        _contentHeight = maxBottom + RoomForHorizontalBar(maxRight, viewport.Width);
        _contentWidth = maxRight + RoomForVerticalBar(maxRight, _contentHeight, viewport.Width, viewport.Height);

        // Re-clamp offsets after content size change
        SetOffsets(ClampX(_scrollOffsetX), ClampY(_scrollOffsetY));
        ApplyHeldOffsets();
        ApplyPendingReveal();
    }

    /// <summary>
    /// The render-time hook. Separate from <see cref="UpdateScrollExtent"/> because
    /// <see cref="VirtualListElement{T}"/> also realizes and lays out its visible rows here, and
    /// that cannot happen from inside the layout pass it would re-enter.
    /// </summary>
    internal virtual void UpdateContentSize() => UpdateScrollExtent();

    /// <summary>
    /// What the content is seen through, in layout coordinates: the viewport. Null cuts nothing off,
    /// for a popup's part while it has nothing to scroll (<see cref="PopupScrollElement"/>). The
    /// renderer and the hit tester read it.
    /// </summary>
    internal virtual Rect? ContentClip => Layout.AbsoluteContentBox;

    /// <summary>
    /// Whether a parent measuring this view measures it as a leaf: its own size, padding and
    /// border, without its children (LayoutEngine.MeasureSize). False for a plain view, which is as
    /// big as its content wherever nothing sets or stretches its size. <see cref="VirtualListElement{T}"/>
    /// says true: its children are only the rows realized for its viewport, so they never were its
    /// content's size, and measuring through them laid every visible row out at each width an
    /// ancestor measured at, though the list lays its rows out at its own width.
    /// </summary>
    internal virtual bool MeasuredAsLeaf => false;

    /// <summary>
    /// Asked by the walks that read the accessibility tree, as they reach this view and before they
    /// read it: what the tree takes from elements that drawing makes is made here. A plain view's
    /// content is there already; <see cref="VirtualListElement{T}"/> overrides it.
    /// </summary>
    internal virtual void RealizeForAccessibility() { }

    /// <summary>
    /// The render-time hook for what this view draws under its content: called inside the
    /// view's clip and scroll translation, after <see cref="UpdateContentSize"/> and before the
    /// children, in the children's coordinates. <see cref="VirtualListElement{T}"/> draws its
    /// selection here (<see cref="VirtualListElement{T}.SelectionHighlight"/>).
    /// </summary>
    internal virtual void RenderUnderContent(IRenderContext ctx) { }

    /// <summary>
    /// The render-time hook for what this view draws on a sticky child of its own: called with
    /// the child in place, where it is drawn, after its own background and before its content.
    /// <see cref="VirtualListElement{T}"/> draws a held row's highlights here.
    /// </summary>
    internal virtual void RenderOverStickyRow(IRenderContext ctx, Element row) { }

    /// <summary>
    /// The same for a sticky element deeper in this view's content, <paramref name="cell"/>, in its
    /// child <paramref name="row"/>: a frozen column in a list's row, <c>.Sticky(left: 0)</c>. Called
    /// where the cell is drawn (moved by its own shift), after its background and before its content.
    /// <see cref="VirtualListElement{T}"/> draws the row's highlights here, on the cell's fill.
    /// </summary>
    internal virtual void RenderOverStickyCell(IRenderContext ctx, Element cell, Element row) { }

    /// <summary>
    /// What bounds a sticky child of this view (<see cref="Element.StickyShift"/>), where the
    /// child's box is <paramref name="box"/> and <paramref name="view"/> is this view's content box:
    /// everything that scrolls. <see cref="VirtualListElement{T}"/> ends it at the next sticky row.
    /// </summary>
    internal virtual Rect StickyRoom(in Rect box, in Rect view) => FromStart(view,
        new Rect(view.X, view.Y, MathF.Max(view.Width, ContentWidth), MathF.Max(view.Height, ContentHeight)));

    /// <summary>How far one wheel notch moves the content sideways, the vertical wheel turned
    /// sideways included. <see cref="ScrollSpeed"/> unless a view has a step of its own (a list
    /// in columns moves a column).</summary>
    protected virtual float SidewaysWheelStep => ScrollSpeed;

    protected virtual float ClampX(float value)
    {
        var viewportWidth = Layout.AbsoluteContentBox.Width;
        float maxScroll = Math.Max(0, _contentWidth - viewportWidth);
        return Math.Clamp(value, 0, maxScroll);
    }

    protected virtual float ClampY(float value)
    {
        var viewportHeight = Layout.AbsoluteContentBox.Height;
        float maxScroll = Math.Max(0, _contentHeight - viewportHeight);
        return Math.Clamp(value, 0, maxScroll);
    }

    // ──── Autoscroll ────

    /// <summary>Whether either axis has anywhere left to go — what decides if a middle
    /// press starts an autoscroll or is just a middle press.</summary>
    public bool CanAutoScroll
    {
        get
        {
            var box = Layout.AbsoluteContentBox;
            if (_contentHeight > box.Height + 0.5f) return true;
            return SidewaysScroller is { } sideways
                ? sideways.CanScrollSideways
                : _contentWidth > box.Width + 0.5f;
        }
    }

    /// <summary>Moves the view by a scroll delta — positive is further down and further along
    /// a line through the content, the same sense as <see cref="ScrollOffsetY"/> and
    /// <see cref="ScrollOffsetX"/>: to the right, or to the left in a right-to-left view. The
    /// horizontal part goes to the <see cref="SidewaysScroller"/> when there is one.</summary>
    /// <returns>True when something actually moved, so a caller can tell a scroll that ran
    /// from one already pinned against its end.</returns>
    public bool ScrollBy(float dx, float dy) => ScrollBy(dx, dy, user: false);

    // The gesture's, by where the pointer is: positive is to the right.
    bool IAutoScrollable.ScrollBy(float dx, float dy) => ScrollBy(AlongLine(dx), dy);

    /// <summary><see cref="ScrollBy"/> for the window's autoscroll (the middle button held, a
    /// selection held past the edge), which is the user's and so tells <see cref="UserScrolled"/>.
    /// <see cref="ScrollBy"/> itself is a scroll from code.</summary>
    internal bool ScrollByUser(float dx, float dy)
    {
        float beforeX = _scrollOffsetX, beforeY = _scrollOffsetY;
        bool moved = ScrollBy(dx, dy, user: true);
        NotifyUserScrolled(beforeX, beforeY);
        return moved;
    }

    /// <summary>From the offset as set, a held one included (<see cref="ScrollOffsetY"/>); an axis
    /// with no motion is left alone. The <paramref name="user"/>'s moves the view now, as the
    /// wheel does: it holds nothing for a layout to come.</summary>
    private bool ScrollBy(float dx, float dy, bool user)
    {
        float beforeX = _scrollOffsetX, beforeY = _scrollOffsetY;
        if (dy != 0)
        {
            if (user) MoveOffsetY(_scrollOffsetY + dy);
            else ScrollOffsetY += dy;
        }
        bool moved = _scrollOffsetY != beforeY;
        // The delegate goes last: a pan is app state, and moving it rebuilds the owner from
        // inside this call. Writing this view's own offset after that would be writing it on
        // whatever the rebuild left behind, so all of that is done before the rebuild runs.
        if (SidewaysScroller is { } sideways)
        {
            if (dx != 0 && sideways.ScrollSidewaysBy(dx)) moved = true;
            return moved;
        }
        if (dx != 0)
        {
            if (user) MoveOffsetX(_scrollOffsetX + dx);
            else ScrollOffsetX += dx;
        }
        return moved || _scrollOffsetX != beforeX;
    }

    // ──── Pan (IPanScrollable) ────
    //
    // A finger's scroll (docs/design/GESTURES.md §3), along an axis the view scrolls (its overflow
    // is Scroll): a vertical list whose rows are a little too wide is not a sideways scroller for
    // a finger, unless it asks to be (VirtualListElement.PansSideways). Sideways, a HorizontalPan
    // shelf answers for its own offset; another sideways scroller can only say whether it moves
    // at all.

    /// <summary>Whether a finger moves this view's own offset sideways: its overflow across is
    /// Scroll, or it is a list that pans its rows (<see cref="VirtualListElement{T}.PansSideways"/>)
    /// or scrolls only sideways (<see cref="ListFlow.Columns"/>).</summary>
    private protected virtual bool FingerPansAcross => Box.OverflowX == Overflow.Scroll;

    /// <summary>Whether a finger moves this view down and up: its overflow down is Scroll.</summary>
    private protected virtual bool FingerPansDown => Box.OverflowY == Overflow.Scroll;

    /// <summary>Whether a swipe on this view, where it could move both ways, moves it only the way the
    /// swipe starts (docs/design/GESTURES.md §3): a table's rows go down or across, and a swipe
    /// down them does not drift sideways. False: a two-way view follows the finger both ways.</summary>
    internal virtual bool PansOneAxisAtATime => false;

    // A finger goes right or left whichever way a line goes, so what it says across is turned here
    // (AlongLine) to go along one, and back.

    bool IPanScrollable.CanPan(PanAxis axis, int direction) => axis switch
    {
        PanAxis.Vertical => FingerPansDown
            && Math.Abs(ClampY(_scrollOffsetY + direction) - _scrollOffsetY) > 0.01f,
        PanAxis.Horizontal => SidewaysScroller switch
        {
            Builders.HorizontalPan pan => AlongLine(direction) > 0 ? pan.Offset < pan.MaxOffset - 0.01f : pan.Offset > 0.01f,
            { } sideways => sideways.CanScrollSideways,
            null => FingerPansAcross
                && Math.Abs(ClampX(_scrollOffsetX + AlongLine(direction)) - _scrollOffsetX) > 0.01f,
        },
        _ => ((IPanScrollable)this).CanPan(PanAxis.Vertical, direction) || ((IPanScrollable)this).CanPan(PanAxis.Horizontal, direction),
    };

    Point IPanScrollable.PanBy(float dx, float dy)
    {
        float beforeX = SidewaysOffset, beforeY = _scrollOffsetY;
        bool movedSideways = ScrollByUser(AlongLine(dx), dy) && _scrollOffsetY == beforeY;
        float movedX = SidewaysScroller is null or Builders.HorizontalPan
            ? AlongLine(SidewaysOffset - beforeX)
            : movedSideways ? dx : 0;   // a scroller that keeps its offset to itself
        return new Point(movedX, _scrollOffsetY - beforeY);
    }

    Point IPanScrollable.PanOffset
    {
        get => new(AlongLine(SidewaysOffset), ScrollOffsetY);
        set
        {
            ScrollOffsetY = value.Y;
            if (SidewaysScroller is Builders.HorizontalPan pan) pan.PanTo(AlongLine(value.X));
            else if (SidewaysScroller is null) ScrollOffsetX = AlongLine(value.X);
        }
    }

    private float SidewaysOffset => SidewaysScroller is Builders.HorizontalPan pan ? pan.Offset : _scrollOffsetX;

    // ──── Scroll into view ────

    /// <summary>
    /// How far out of the viewport, in layout units, a band <see cref="ScrollRangeIntoView(float, float)"/> is
    /// asked for may be and still count as in view. A reveal asked before the layout and checked
    /// after it (Junction's caret, plan 17 round 15) reads the viewport of two layouts, and the
    /// same box can lay out 711 high in one and 711.00006 in the next: the check moved the content
    /// by the difference and the window drew a second frame of the same pixels.
    /// </summary>
    private const float RevealSlack = 0.01f;

    /// <summary>
    /// Scrolls the minimum distance needed to bring the vertical band
    /// <c>[top, top + height]</c> fully into the viewport, and no further. A no-op
    /// when the band is already visible. Coordinates are in this scroll's own
    /// content space — the unscrolled space layout positions live in, where 0 is
    /// the top of the content — so callers with a fixed row height can pass
    /// <c>index * rowHeight</c> without materialising the row element.
    /// </summary>
    public void ScrollRangeIntoView(float top, float height) => ScrollRangeIntoView(top, height, ScrollAlignment.Nearest);

    /// <summary>
    /// Scrolls the vertical band <c>[top, top + height]</c> into the viewport and leaves it where
    /// <paramref name="alignment"/> says: <see cref="ScrollAlignment.Nearest"/> is the least scroll
    /// that shows it, as <see cref="ScrollRangeIntoView(float, float)"/> does; the others put its
    /// top, middle or bottom at the viewport's. Coordinates are in this scroll's content space.
    /// </summary>
    public void ScrollRangeIntoView(float top, float height, ScrollAlignment alignment)
    {
        var viewportHeight = Layout.AbsoluteContentBox.Height;
        if (viewportHeight <= 0)
        {
            // Asked to reveal a band before this view has been laid out — which is exactly
            // where a component naturally asks: OnAfterBuild, right after the rebuild that
            // put the row there and before the layout pass that measures it. "Scroll the
            // minimum distance" has no answer without a viewport, and answering anyway
            // parks the band a viewport off. Hold the request; the layout pass honours it
            // the moment the geometry exists.
            _pendingReveal = (top, height, alignment);
            return;
        }
        _pendingReveal = null;
        // From the offset as set: one held for the layout (no content laid out yet) counts.
        float cur = ScrollOffsetY;
        // Layout is unscrolled, so the band's coordinates don't move as we scroll;
        // only the [cur, cur + viewportHeight] window does. (The setter clamps, so an
        // over-shoot near the ends is corrected.) For Nearest, a band out by less than
        // RevealSlack is in view: that is the rounding of two layouts' sums, and moving by it
        // drew another frame of the same pixels.
        float target = RevealOffsetClear(top, height, viewportHeight, cur, alignment, RevealSlack);
        if (target != cur) ScrollOffsetY = target;

        // A sticky header held at the top would now cover the band's top — a row revealed by
        // arrowing up would land under its own section's header. Scroll back by as much.
        float covered = StuckHeaderReach(top) - (top - ScrollOffsetY);
        if (covered > 0.5f) ScrollOffsetY -= covered;
    }

    /// <summary>
    /// How far below the viewport's top edge the sticky elements held against it reach, at the
    /// current offset, for a reveal of the band from <paramref name="top"/>; 0 when none is held. A
    /// shallow walk — sections are a level or two down — run on a reveal, never per frame; nested
    /// scroll views hold their own.
    /// </summary>
    private protected virtual float StuckHeaderReach(float top)
    {
        float viewTop = Layout.AbsoluteContentBox.Y + _scrollOffsetY;
        float reach = 0f;
        Walk(this, 0);
        return reach;

        void Walk(Element element, int depth)
        {
            var children = element.Children;
            for (int i = 0; i < children.Count; i++)
            {
                var child = children[i];
                if (child is ScrollViewElement) continue;
                var pos = child.PositionRead;
                if (pos.Type == HultUI.Core.Layout.PositionType.Sticky && !pos.Top.IsNone && child.StickyShift.Y > 0f)
                    reach = MathF.Max(reach, child.Layout.AbsoluteBorderBox.Bottom + child.StickyShift.Y - viewTop);
                if (depth < 3) Walk(child, depth + 1);
            }
        }
    }

    /// <summary><see cref="RevealOffset"/> in the part of the viewport the content shows clear:
    /// below a header (<see cref="ViewportTopInset"/>) and above the horizontal bar while it is
    /// drawn over content that scrolls under it (<see cref="RevealRoomBottom"/>).</summary>
    private float RevealOffsetClear(float top, float height, float viewportHeight, float current, ScrollAlignment alignment, float slack)
    {
        float inset = ViewportTopInset;
        float clear = Math.Max(1f, viewportHeight - inset - RevealRoomBottom);
        return RevealOffset(top - inset, height, clear, current, alignment, slack);
    }

    /// <summary>The offset that leaves the band <c>[top, top + height]</c> where
    /// <paramref name="alignment"/> says, from the offset <paramref name="current"/>; not
    /// clamped. For <see cref="ScrollAlignment.Nearest"/>, a band out by no more than
    /// <paramref name="slack"/> counts as in view.</summary>
    private static float RevealOffset(float top, float height, float viewportHeight, float current, ScrollAlignment alignment, float slack)
    {
        float bottom = top + height;
        return alignment switch
        {
            ScrollAlignment.Start => top,
            ScrollAlignment.Center => top + ((height - viewportHeight) / 2),
            ScrollAlignment.End => bottom - viewportHeight,
            // The nearer edge: the top when it is above, the bottom when it is below, else stay.
            _ => top < current - slack ? top : bottom > current + viewportHeight + slack ? bottom - viewportHeight : current,
        };
    }

    /// <summary>A reveal that arrived before this view knew its own size, waiting for the
    /// layout pass that gives it one.</summary>
    private (float Top, float Height, ScrollAlignment Alignment)? _pendingReveal;

    /// <summary>
    /// Honours a held <see cref="ScrollRangeIntoView(float, float)"/> now that the geometry is known.
    /// Called from the layout pass, so it writes the offset field rather than the property:
    /// the property marks paint dirty and notifies accessibility, neither of which belongs
    /// in the middle of a layout.
    /// </summary>
    protected void ApplyPendingReveal()
    {
        if (_pendingReveal is not { } band) return;
        float viewportHeight = Layout.AbsoluteContentBox.Height;
        if (viewportHeight <= 0) return;   // still nothing to measure against; keep holding it

        _pendingReveal = null;
        float target = RevealOffsetClear(band.Top, band.Height, viewportHeight, _scrollOffsetY, band.Alignment, 0f);
        SetOffsets(_scrollOffsetX, ClampY(target));
        // As ScrollRangeIntoView: a header held at the top must not cover the band's top.
        float covered = StuckHeaderReach(band.Top) - (band.Top - _scrollOffsetY);
        if (covered > 0.5f) SetOffsets(_scrollOffsetX, ClampY(_scrollOffsetY - covered));
    }

    /// <summary>
    /// Horizontal counterpart of <see cref="ScrollRangeIntoView(float, float)"/>: scrolls the
    /// minimum distance needed to bring the horizontal band <c>[left, left + width]</c>
    /// fully into the viewport. Coordinates are in this scroll's own content space: 0 is the
    /// edge the content starts on, as for <see cref="ScrollOffsetX"/>, the right one in a right-to-left
    /// view, and <paramref name="left"/> the band's distance from it.
    /// </summary>
    public void ScrollRangeIntoViewHorizontal(float left, float width)
    {
        var viewportWidth = Layout.AbsoluteContentBox.Width;
        // With no width there is no least distance to scroll, and an offset set now would be kept
        // for the layout (ScrollOffsetX): the band's right edge, which scrolls the band out of view.
        // Left as it is, as a reveal before layout always was.
        if (viewportWidth <= 0) return;
        // Clear of the vertical bar where content that scrolls sideways ends under it.
        if (RoomForVerticalBar(_contentWidth, _contentHeight, viewportWidth, Layout.AbsoluteContentBox.Height) is > 0f and var room)
            viewportWidth = Math.Max(1f, viewportWidth - room);
        float cur = ScrollOffsetX;
        float right = left + width;
        if (left < cur) ScrollOffsetX = left;
        else if (right > cur + viewportWidth) ScrollOffsetX = right - viewportWidth;
    }

    /// <summary>
    /// Scrolls <paramref name="child"/> — a descendant laid out inside this view —
    /// fully into vertical view. Reads the child's laid-out box, so it handles
    /// variable-height rows; call it after the frame the child was laid out in.
    /// </summary>
    public void ScrollIntoView(Element child)
    {
        if (InHeader(child)) return;
        // Layout positions are unscrolled (the renderer applies ScrollOffsetY as a
        // render-time translation), so the child's gap from the viewport top is
        // already its offset in content space — no ScrollOffsetY term is added.
        var box = child.Layout.AbsoluteBorderBox;
        ScrollRangeIntoView(box.Y - Layout.AbsoluteContentBox.Y, box.Height);
    }

    /// <summary>
    /// Whether <paramref name="descendant"/> is in this view's list header
    /// (<see cref="VirtualListElement{T}.Header"/>), which stands at the top of the viewport at any
    /// vertical offset: no vertical scroll brings it into view, and one would only move the rows. A
    /// reveal scrolls it into view sideways only.
    /// </summary>
    internal bool InHeader(Element descendant)
    {
        for (var below = descendant; below.Parent is { } above; below = above)
            if (ReferenceEquals(above, this)) return below is ListHeaderHost;
        return false;
    }

    public override void Render(IRenderContext ctx)
    {
        base.Render(ctx);
    }

    /// <summary>The box's, while the scrollbars fit inside it; unbounded when one does not.</summary>
    public override Rect? PaintBounds(IRenderContext ctx)
    {
        var contentBox = Layout.AbsoluteContentBox;
        if ((ShowScrollbarY && !_vBar.PaintsInside(VerticalBarBox(contentBox), vertical: true))
            || (ShowScrollbarX && !_hBar.PaintsInside(HorizontalBarBox(contentBox), vertical: false)))
            return null;
        return base.PaintBounds(ctx);
    }

    public void RenderScrollbars(IRenderContext ctx)
    {
        var contentBox = Layout.AbsoluteContentBox;

        if (ShowScrollbarY)
            _vBar.Paint(ctx, VerticalBarBox(contentBox), VerticalBarLength, _scrollOffsetY, vertical: true);
        if (ShowScrollbarX)
            _hBar.Paint(ctx, HorizontalBarBox(contentBox), _contentWidth, _scrollOffsetX, vertical: false);
    }

    // What it copies below is scrolling behaviour and the scrollbars' looks; layout reads none of it.
    private protected override bool PatchMarksOwnLayout => GetType() == typeof(ScrollViewElement);

    internal override void PatchFrom(Element source)
    {
        base.PatchFrom(source);
        if (source is ScrollViewElement sv)
        {
            ScrollSpeed = sv.ScrollSpeed;
            MiddleClickAutoScroll = sv.MiddleClickAutoScroll;
            VerticalWheelScrollsSideways = sv.VerticalWheelScrollsSideways;
            SidewaysScroller = sv.SidewaysScroller;
            UserScrolled = sv.UserScrolled;
            ShowScrollbarX = sv.ShowScrollbarX;
            ShowScrollbarY = sv.ShowScrollbarY;
            CopyScrollbarsFrom(sv);
            // Preserve scroll offset — don't copy from incoming
        }
    }
}
