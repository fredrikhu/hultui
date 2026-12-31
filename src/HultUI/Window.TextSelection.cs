using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Primitives;

namespace HultUI;

// Selecting text with the pointer, in one field or label or across the labels of a TextSelectionGroup, and
// scrolling the view a selection is held past the edge of. A scrollbar's drag is kept track of with them.
public sealed partial class Window
{
    private TextInputElement? _textInputDragTarget;
    private TextAreaElement? _textAreaDragTarget;
    private TextElement? _textElementDragTarget;
    // The tree a scrollbar or text drag started in: the root, or an open overlay's content. The
    // window's point goes into its space on every move (ToDragTree), as a capture's does: an
    // overlay's elements are laid out from its own corner, so a popover's would otherwise take
    // the pointer as far off as the popover is from the window's corner.
    private Element? _dragTree;
    // Cross-label (group) text selection: a drag that spans several selectable labels
    // sharing a SelectionGroup token (e.g. a diff's per-line code labels).
    // The anchor lives in the group, in model coordinates, not as a reference to the label
    // the press landed in — a virtualized list recycles that label the moment it scrolls out
    // of view, and an element-anchored drag stops extending when it does.
    private TextSelectionGroup? _groupDragToken;   // non-null while a group drag is in progress
    private TextSelectionGroup? _activeTextGroup;  // group holding a live selection (cleared on outside press)
    private float _groupDragX;                     // X the drag started at, for the gutter re-probe
    private SelectionUnit _groupDragUnit;          // character / word / line, set by the press that started the drag
    private int _groupDragAnchorIndex = -1;        // line the drag started on
    private (int Start, int End) _groupDragAnchorRange; // the unit it started on, within that line

    // A label or group selection dragged past the edge of the view it is in scrolls that view
    // and carries the selection on to what comes into sight, as a text editor does
    // (TickSelectionEdgeScroll).
    private ScrollViewElement? _selectionScroll;   // the view around the label the drag started in
    private Point _selectionPointer;               // where the pointer last was, in the drag's tree (ToDragTree)
    private long _selectionScrollLastMs;
    private bool _selectionScrollStalled;          // the view is at its end: idle until the pointer moves

    /// <summary>Layout units per second of scroll, per unit the pointer is past the edge of a
    /// selection's view. Autoscroll's gain: 20 units past the edge scrolls 180 a second.</summary>
    private const float SelectionEdgeScrollGain = AutoScrollGain;

    // ── Cross-label (group) text selection ──

    /// <summary>Extends the active group selection to the pointer position.</summary>
    private void UpdateGroupDrag(Point pos)
    {
        if (_groupDragToken is null) return;
        var focus = FindGroupLabelAt(pos, _groupDragToken);
        if (focus is null || focus.SelectionIndex < 0) return;
        int offset = focus.OffsetAt(pos);
        if (_groupDragUnit == SelectionUnit.Character)
        {
            _groupDragToken.ExtendTo(focus.SelectionIndex, offset);
        }
        else
        {
            // Word- or line-granular drag: the pointer's unit is taken whole, and which end
            // of the anchor unit stays put depends on which side of it the pointer is on —
            // compared by (line, offset), since the drag runs across labels.
            var hit = focus.UnitRangeAt(offset, _groupDragUnit);
            bool before = focus.SelectionIndex < _groupDragAnchorIndex
                || (focus.SelectionIndex == _groupDragAnchorIndex && hit.Start < _groupDragAnchorRange.Start);
            _groupDragToken.Anchor(_groupDragAnchorIndex,
                before ? _groupDragAnchorRange.End : _groupDragAnchorRange.Start);
            _groupDragToken.ExtendTo(focus.SelectionIndex, before ? hit.Start : hit.End);
        }
        RepaintGroup(_groupDragToken);
    }

    // ── A selection dragged past the edge of its view ──

    private static ScrollViewElement? NearestScrollView(Element element)
    {
        for (var e = element.Parent; e is not null; e = e.Parent)
            if (e is ScrollViewElement view) return view;
        return null;
    }

    private void TrackSelectionPointer(Point pos)
    {
        _selectionPointer = pos;
        _selectionScrollStalled = false;
    }

    /// <summary>
    /// Whether a scrollbar or text drag holds the pointer, after letting go of any whose element
    /// has left the window — its dialog closed, or a rebuild replaced it — as a capture ends with
    /// its element. Held on, every move went to an element nobody could see, and nothing on
    /// screen heard the pointer until the release.
    /// </summary>
    private bool HoldsElementDrag()
    {
        if (_scrollbarDragTarget is null && _textInputDragTarget is null && _textAreaDragTarget is null
            && _textElementDragTarget is null && _groupDragToken is null)
            return false;

        if (_scrollbarDragTarget is Element bar && !IsShownInWindow(bar))
        {
            _scrollbarDragTarget.EndScrollbarDrag();
            _scrollbarDragTarget = null;
        }
        if (_textInputDragTarget is { } input && !(input.IsEffectivelyEnabled && IsShownInWindow(input)))
        {
            input.EndDrag();
            _textInputDragTarget = null;
        }
        if (_textAreaDragTarget is { } area && !(area.IsEffectivelyEnabled && IsShownInWindow(area)))
        {
            area.EndDrag();
            _textAreaDragTarget = null;
        }
        if (_textElementDragTarget is { } label && !(label.IsEffectivelyEnabled && IsShownInWindow(label)))
        {
            label.EndDrag();
            _textElementDragTarget = null;
        }
        // A group's labels come and go as a list recycles them; only its whole tree going ends it.
        if (_groupDragToken is not null && (_dragTree is null || !IsShownInWindow(_dragTree)))
            _groupDragToken = null;

        if (_scrollbarDragTarget is null && _textInputDragTarget is null && _textAreaDragTarget is null
            && _textElementDragTarget is null && _groupDragToken is null)
        {
            _dragTree = null;
            _selectionScroll = null;
            return false;
        }
        return true;
    }

    /// <summary>A window point in the space of the tree the drag started in (<see cref="_dragTree"/>):
    /// less the overlay's place, read live, so a popover placed again mid-drag stays right.</summary>
    private Point ToDragTree(Point pos)
    {
        var origin = _dragTree?.OverlayOrigin ?? default;
        return new Point(pos.X - origin.X, pos.Y - origin.Y);
    }

    private static Element TopOf(Element element)
    {
        while (element.Parent is { } parent) element = parent;
        return element;
    }

    /// <summary>
    /// <paramref name="pos"/> held inside the selection's view. Past its edge the selection
    /// stops at the text on the edge, and the scroll brings the rest to it: extending to text the
    /// reader cannot see would select lines they never saw go by, and a group finds no label out
    /// there to extend to at all.
    /// </summary>
    private Point WithinSelectionView(Point pos)
    {
        if (_selectionScroll is not { IsDetached: false } view) return pos;
        var box = view.ScreenContentBox;
        return box.Height < 2f ? pos : new Point(pos.X, Math.Clamp(pos.Y, box.Y + 1f, box.Bottom - 1f));
    }

    /// <summary>How far the pointer is above (negative) or below (positive) the selection's view,
    /// or 0 while it is beside or within it.</summary>
    private float SelectionEdgeDistance(ScrollViewElement view)
    {
        var box = view.ScreenContentBox;
        if (_selectionPointer.Y < box.Y) return _selectionPointer.Y - box.Y;
        if (_selectionPointer.Y > box.Bottom) return _selectionPointer.Y - box.Bottom;
        return 0f;
    }

    private bool SelectionEdgeScrolling =>
        _selectionScroll is { IsDetached: false } view && !_selectionScrollStalled
        && (_groupDragToken is not null || _textElementDragTarget is not null)
        && SelectionEdgeDistance(view) != 0f;

    /// <summary>
    /// One frame of a selection held past the edge of its view: the view scrolls toward the
    /// pointer, faster the further past the edge it is, and the selection extends to the text now
    /// on the edge. Per frame rather than per move, because holding the pointer still is the
    /// gesture — no input arrives while the view goes on scrolling.
    /// </summary>
    private void TickSelectionEdgeScroll()
    {
        long now = Application.Platform.TimeProvider.GetUtcNow().ToUnixTimeMilliseconds();
        // At most a 30 fps frame's worth: the first tick past the edge can follow a long idle
        // stretch inside the view, and none of that was time spent scrolling.
        float dt = Math.Clamp((now - _selectionScrollLastMs) / 1000f, 0f, 1f / 30f);
        _selectionScrollLastMs = now;
        if (!SelectionEdgeScrolling) return;

        var view = _selectionScroll!;
        // Replaced by a rebuild rather than patched: scrolling it would move nothing on screen.
        // Shown rather than in the root: the view can be a dialog's.
        if (!IsShownInWindow(view)) { _selectionScroll = null; return; }

        if (!view.ScrollByUser(0f, SelectionEdgeDistance(view) * SelectionEdgeScrollGain * dt))
        {
            _selectionScrollStalled = true;   // at its end: nothing more until the pointer moves
            return;
        }
        var at = WithinSelectionView(_selectionPointer);
        if (_groupDragToken is not null) UpdateGroupDrag(at);
        else _textElementDragTarget?.UpdateDragPosition(at);
    }

    /// <summary>
    /// Marks every realized label of a group for repaint, and has each tell a screen reader what is
    /// selected in it now. The labels derive their highlight from the group, so this is all that is needed
    /// after the selection moves — and the labels that are not realized need nothing, which is the point.
    /// </summary>
    private void RepaintGroup(TextSelectionGroup group) =>
        ForEachShownGroupLabel(group, static label => label.SelectionMoved());

    /// <summary>The group of a selectable label that is a line of one, or null.</summary>
    private static TextSelectionGroup? GroupOf(Element? element) =>
        element is TextElement { Selectable: true, SelectionIndex: >= 0 } label ? label.SelectionGroup : null;

    /// <summary>The selection of <paramref name="group"/> moved by other means than a drag, from a key or a
    /// reader: it is the one Ctrl+C copies and a press elsewhere clears from now on, as a drag's is, and
    /// another group's goes.</summary>
    private void GroupSelectionMoved(TextSelectionGroup group)
    {
        if (_activeTextGroup is { } other && !ReferenceEquals(other, group))
        {
            other.Clear();
            RepaintGroup(other);
        }
        _activeTextGroup = group;
        RepaintGroup(group);
    }

    /// <summary>
    /// A reader's selection in a label, offsets in its text; the caret alone where they are equal. A label
    /// something is selected in takes the keyboard focus, as one the mouse selects in does: Ctrl+C then
    /// copies it, and the selection goes when the focus does. The caret alone takes none: a reader may place
    /// it as it reads.
    /// </summary>
    internal void SelectInLabelFromAssistiveTool(TextElement label, int anchor, int caret)
    {
        label.SetSelectionFromAssistiveTool(anchor, caret);
        if (GroupOf(label) is { } group) GroupSelectionMoved(group);
        if (anchor != caret && label.IsFocusable && !label.IsFocused) label.Focus();
    }

    /// <summary><see cref="ForEachGroupLabel"/> over the root and every open overlay: a group can
    /// be in a dialog, whose labels the root's walk never reaches. No overlays, no extra walk.</summary>
    private void ForEachShownGroupLabel(TextSelectionGroup token, Action<TextElement> visit)
    {
        ForEachGroupLabel(_root, token, visit);
        for (int i = 0; i < _overlays.Count; i++)
            ForEachGroupLabel(_overlays[i].Content, token, visit);
    }

    /// <summary>
    /// Calls <paramref name="visit"/> on every realized label of <paramref name="token"/> under
    /// <paramref name="el"/>. Order does not matter: each label knows its own model index, so the
    /// highlight no longer depends on tree order. Visited in place rather than collected: a drag
    /// walks the group on every move and, held past its view's edge, every frame, and a list of
    /// the labels was 1.1 KB a move over Vesper's viewer (plan 17, round 9). The callers pass
    /// static lambdas, which are made once.
    /// </summary>
    private static void ForEachGroupLabel(Element? el, TextSelectionGroup token, Action<TextElement> visit)
    {
        if (el is null) return;
        if (el is TextElement te && te.Selectable && ReferenceEquals(te.SelectionGroup, token))
            visit(te);
        var children = el.Children;   // by index: foreach over the interface boxes an enumerator
        for (int i = 0; i < children.Count; i++) ForEachGroupLabel(children[i], token, visit);
    }

    /// <summary>The group label at <paramref name="pos"/>. Uses <see cref="HitTester"/> so it
    /// stays correct inside a scrolled list (row layout is unscrolled; the renderer applies the
    /// scroll offset, so raw layout coordinates can't be compared to the screen point). If the
    /// pointer is over the gutter/gap beside the code, it re-probes the code column (the anchor's
    /// X) at the pointer's Y so the drag still lands on the right line.</summary>
    private TextElement? FindGroupLabelAt(Point pos, TextSelectionGroup token)
    {
        // The tree the drag started in, whose space pos is in: a group in a dialog is not in the root.
        var tree = _dragTree ?? _root;
        if (tree is null) return null;
        if (GroupLabelFromHit(HitTester.HitTest(tree, pos), token) is { } direct)
            return direct;
        // Re-probe at the X the drag started from — remembered as a coordinate rather than as
        // the anchor label, which a virtualized list may already have recycled. The column
        // does not move, so the coordinate stays good for the life of the drag.
        return _groupDragX > 0
            ? GroupLabelFromHit(HitTester.HitTest(tree, new Point(_groupDragX, pos.Y)), token)
            : null;
    }

    private static TextElement? GroupLabelFromHit(Element? hit, TextSelectionGroup token)
    {
        for (var e = hit; e is not null; e = e.Parent)
            if (e is TextElement te && te.Selectable && ReferenceEquals(te.SelectionGroup, token))
                return te;
        return null;
    }
}
