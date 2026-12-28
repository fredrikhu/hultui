using HultUI.Core.Accessibility;
using HultUI.Core.Events;
using HultUI.Core.Primitives;
using HultUI.Core.Styling;

namespace HultUI.Core.Elements;

/// <summary>
/// The links inside an element that draws them as part of its text: a label's
/// (<see cref="TextElement.Links"/>), the rich text editor's, a terminal's. One answer to what each of
/// them needs: a node per link for a reader (<see cref="IAccessibleContentSource"/>), the link the
/// keyboard is on, which link a point is on, and the boxes the focus ring goes round and a scroll view
/// brings into view.
/// </summary>
/// <remarks>
/// The element keeps the keyboard focus and the current link moves inside it (docs/FOCUS.md, "Links in
/// text"): a link is a range of text, not an element, so nothing else could hold the focus. A reader is
/// told the current link has it, as it is told a menu's highlighted entry has it
/// (<see cref="AccessibilityNode.CurrentItem"/>). An element makes one only while it has links, so one
/// without them pays for a null field. UI thread.
/// </remarks>
internal abstract class LinkNodes(Element owner) : IAccessibleContentSource
{
    /// <summary>The links of <paramref name="element"/>, or null when it has none.</summary>
    internal static LinkNodes? Of(Element? element) => element?.ContentSource as LinkNodes;

    protected Element Owner { get; } = owner;

    /// <summary>How many links there are. They are known by their index, in reading order.</summary>
    internal abstract int Count { get; }

    /// <summary>The text of link <paramref name="link"/>.</summary>
    protected abstract string NameOf(int link);

    /// <summary>Adds the boxes link <paramref name="link"/> is drawn in, one or more a line, from the
    /// corner of the element's content box; none when it is not drawn (cut off by an ellipsis, or
    /// nothing has measured the text yet).</summary>
    protected abstract void AddBoxesOf(int link, List<Rect> boxes);

    /// <summary>What link <paramref name="link"/> goes to, which also says which one it is when the links are
    /// others.</summary>
    protected abstract string TargetOf(int link);

    /// <summary>Calls the app with link <paramref name="link"/>, as a click on it does; false when nothing
    /// hears it.</summary>
    protected abstract bool Open(int link);

    /// <summary>Whether Tab stops at the links. Not in a field, where the keys are the text's.</summary>
    internal virtual bool KeyboardStops => true;

    /// <summary>Whether the links are all the element takes the focus for: a press beside them is then
    /// not on it, and goes to what is behind (a list's row).</summary>
    internal virtual bool OnlyStops => false;

    /// <summary>Whether the element is a stop of its own before its first link: a document the arrow keys
    /// scroll, which Tab would else leave for a link far down in it.</summary>
    protected virtual bool OwnerIsStop => false;

    /// <summary>The first link at the caret or after it (<see cref="Count"/> for none), in an element whose
    /// text can hold one: Tab goes on from there with no link current.</summary>
    protected virtual int FirstFromCaret => 0;

    /// <summary>Brings link <paramref name="link"/> into view inside the element, when it scrolls itself.</summary>
    internal virtual void Reveal(int link) { }

    // ──── The keyboard ────

    /// <summary>The link the keyboard is on, or was on when the element last had the focus; -1 for none.</summary>
    internal int Current
    {
        get => _current;
        private set
        {
            if (value >= Count) value = -1;
            if (_current == value) return;
            _current = value;
            // The ring is the window's, so this asks for the frame that moves it.
            Owner.MarkPaintDirty();
            Owner.NotifyAccessibilityPropertyChanged(AccessibilityProperties.CurrentItem);
        }
    }
    private int _current = -1;

    /// <summary>What the link the keyboard is on goes to; null for none.</summary>
    internal string? CurrentTarget => _current >= 0 ? TargetOf(_current) : null;

    /// <summary>With no link current: whether the keyboard is before the first one, not at the caret.</summary>
    private bool _atStart;

    /// <summary>The keyboard is on none of the links: the caret was put in the text, and Tab goes on from it.</summary>
    internal void Leave()
    {
        _atStart = false;
        Current = -1;
    }

    /// <summary>The links are others now, and the one the keyboard was on went to <paramref name="was"/>: it
    /// stays on the one that goes there, or on the one in its place.</summary>
    protected void Keep(string was)
    {
        int count = Count;
        if (_current < count && TargetOf(_current) == was) return;
        for (int i = 0; i < count; i++)
            if (TargetOf(i) == was) { Current = i; return; }
        Current = Math.Min(_current, count - 1);
    }

    /// <summary>The same, by an owner that knows which of them it is; -1 for none.</summary>
    protected void Keep(int link) => Current = link;

    private void GoTo(int link)
    {
        Current = link;
        if (link >= 0) Reveal(link);
    }

    /// <summary>Follows link <paramref name="link"/> for a press on it, and puts the keyboard on it, so Tab goes
    /// on from there; false for none (-1), or when nothing hears it.</summary>
    internal bool Follow(int link)
    {
        if (link < 0) return false;
        if (KeyboardStops) Current = link;
        return Open(link);
    }

    /// <summary><see cref="Move"/> in <paramref name="focused"/>, when it has links and is in
    /// <paramref name="scope"/>, the tree Tab walks.</summary>
    internal static bool MoveWithin(Element scope, Element? focused, bool forward)
    {
        if (Of(focused) is not { } links) return false;
        for (var e = focused; e is not null; e = e.Parent)
            if (ReferenceEquals(e, scope)) return links.Move(forward);
        return false;
    }

    /// <summary>Tab or Shift+Tab with the element focused: on to the next link or back to the one
    /// before; false past the last one that way, where the focus leaves the element.</summary>
    internal bool Move(bool forward)
    {
        if (!KeyboardStops || Count == 0 || Owner is { TabIndex: < 0 } or { IsEffectivelyEnabled: false }) return false;
        int next;
        if (_current >= 0) next = forward ? _current + 1 : _current - 1;
        else next = (_atStart ? 0 : FirstFromCaret) - (forward ? 0 : 1);
        if ((uint)next < (uint)Count)
        {
            GoTo(next);
            return true;
        }
        if (forward || _current < 0 || !OwnerIsStop) return false;
        // Back from the first link: the element itself, then out.
        _atStart = true;
        Current = -1;
        return true;
    }

    /// <summary>The focus arrived: at the first link by Tab (or at the element, when it is a stop itself), at
    /// the last by Shift+Tab. A press picks no link here (its click does), and anything else keeps the one
    /// there was: a dialog a link opened gives the focus back to that link.</summary>
    internal void Arrive(FocusReason reason)
    {
        if (!KeyboardStops) return;
        switch (reason)
        {
            case FocusReason.Next:
                _atStart = true;
                GoTo(OwnerIsStop ? -1 : 0);
                break;
            case FocusReason.Previous: GoTo(Count - 1); break;
            case FocusReason.Pointer: Leave(); break;
            default:
                if (_current < 0 && OnlyStops) GoTo(0);
                break;
        }
    }

    /// <summary>Enter with a link current follows it, once for a held key. True when it took the key.</summary>
    internal bool OnKeyDown(KeyDownEvent evt)
    {
        if (evt.Key is not (KeyCode.Enter or KeyCode.NumpadEnter) || _current < 0 || !Owner.IsFocused || evt.Handled) return false;
        if ((evt.Modifiers & (KeyModifiers.Ctrl | KeyModifiers.Alt | KeyModifiers.Super)) != 0) return false;
        // Handled, repeated or not: an app's root that acts on Enter leaves a key the link took.
        return evt.Handled = evt.IsRepeat || Open(_current);
    }

    // ──── Where the links are ────

    /// <summary>The link under <paramref name="pointer"/>, where the element's pointer events arrive; -1
    /// for none. By the boxes, so what shows the hand is what a click follows.</summary>
    internal int At(Point pointer)
    {
        if (Count == 0) return -1;
        var at = Owner.PointerToLayout(pointer);
        var content = Owner.Layout.AbsoluteContentBox;
        at = new Point(at.X - content.X, at.Y - content.Y);
        var (from, to) = Near(at);
        var boxes = t_boxes ??= [];
        try
        {
            for (int link = from; link < to; link++)
            {
                boxes.Clear();
                AddBoxesOf(link, boxes);
                foreach (var box in boxes)
                    if (box.Contains(at)) return link;
            }
            return -1;
        }
        finally { boxes.Clear(); }
    }

    /// <summary>The first link after <paramref name="pointer"/>, where the element's pointer events arrive, in
    /// reading order: lower down, or further along on its line. <see cref="Count"/> for none.</summary>
    internal int FirstAfter(Point pointer)
    {
        var at = Owner.PointerToLayout(pointer);
        var content = Owner.Layout.AbsoluteContentBox;
        at = new Point(at.X - content.X, at.Y - content.Y);
        var boxes = t_boxes ??= [];
        try
        {
            for (int link = 0; link < Count; link++)
            {
                boxes.Clear();
                AddBoxesOf(link, boxes);
                // One that is not drawn is past the end of what is.
                if (boxes.Count == 0 || boxes[0].Y > at.Y || (boxes[0].Bottom > at.Y && boxes[0].X > at.X)) return link;
            }
            return Count;
        }
        finally { boxes.Clear(); }
    }

    /// <summary>Tab from before link <paramref name="link"/>, where a press was, the element not having the focus:
    /// to that link, or back to the one before it. False when there is none that way.</summary>
    internal bool GoFrom(int link, bool forward)
    {
        if (!forward) link--;
        if ((uint)link >= (uint)Count) return false;
        GoTo(link);
        return true;
    }

    /// <summary>The links that may be at <paramref name="at"/>, from the corner of the content box: all of
    /// them, or those of one block in a document that may have thousands.</summary>
    protected virtual (int From, int To) Near(Point at) => (0, Count);

    /// <summary>The cursor over <paramref name="pointer"/>: a hand on a link; null for the element's own.</summary>
    internal virtual CursorType? CursorAt(Point pointer, KeyModifiers modifiers) =>
        At(pointer) >= 0 ? CursorType.Pointer : null;

    /// <summary>Adds the boxes of the link the keyboard is on, in the element's layout space; none with no
    /// link current, or one that is not drawn.</summary>
    internal void AddFocusBoxes(List<Rect> boxes) => AddLayoutBoxes(_current, boxes);

    /// <summary>The box round link <paramref name="link"/> in the element's layout space, or null when it
    /// is not drawn.</summary>
    internal Rect? BoxOf(int link)
    {
        var boxes = t_boxes ??= [];
        try
        {
            boxes.Clear();
            AddLayoutBoxes(link, boxes);
            return boxes.Count == 0 ? null : Around(boxes);
        }
        finally { boxes.Clear(); }
    }

    private void AddLayoutBoxes(int link, List<Rect> boxes)
    {
        if ((uint)link >= (uint)Count) return;
        int from = boxes.Count;
        AddBoxesOf(link, boxes);
        var content = Owner.Layout.AbsoluteContentBox;
        for (int i = from; i < boxes.Count; i++) boxes[i] = boxes[i].Translate(content.X, content.Y);
    }

    private static Rect Around(List<Rect> boxes)
    {
        var all = boxes[0];
        for (int i = 1; i < boxes.Count; i++) all = all.Union(boxes[i]);
        return all;
    }

    [ThreadStatic] private static List<Rect>? t_boxes;

    // ──── A reader's nodes ────

    /// <summary>What the links' boxes come from, a layout: the nodes are kept while it is the same.</summary>
    protected abstract object? NodesOf { get; }

    /// <summary>The links are others, or their text is: their nodes are made again.</summary>
    protected void Forget() => _nodes = null;

    private AccessibleContentNode[]? _nodes;
    private (object? Of, bool Enabled, bool Focusable) _nodesFor;

    public IReadOnlyList<AccessibleContentNode> AccessibleContent
    {
        get
        {
            var now = (Of: NodesOf, Enabled: Owner.IsEnabledForAccessibility, Focusable: KeyboardStops && Owner.IsFocusable);
            if (_nodes is { } kept && kept.Length == Count && _nodesFor == now) return kept;
            var nodes = Count == 0 ? [] : new AccessibleContentNode[Count];
            var boxes = t_boxes ??= [];
            for (int link = 0; link < nodes.Length; link++)
            {
                boxes.Clear();
                AddBoxesOf(link, boxes);
                nodes[link] = new AccessibleContentNode(link, AccessibilityRole.Link, NameOf(link),
                    boxes.Count == 0 ? default : Around(boxes))
                {
                    Parts = boxes.Count == 1 ? null : boxes.ToArray(),
                    IsEnabled = now.Enabled,
                    IsFocusable = now.Focusable,
                };
            }
            boxes.Clear();
            _nodesFor = now;
            return _nodes = nodes;
        }
    }

    public float AccessibleContentScale => 1f;

    public void PerformAccessibleAction(int key, AccessibleContentAction action, string? value = null)
    {
        // Gone since the reader read it, or in a label that is not enabled.
        if ((uint)key >= (uint)Count || !Owner.IsEnabledForAccessibility) return;
        switch (action)
        {
            case AccessibleContentAction.Invoke:
                Open(key);
                break;
            case AccessibleContentAction.Focus when KeyboardStops && Owner.IsFocusable:
                GoTo(key);
                Owner.Focus();
                break;
        }
    }
}
