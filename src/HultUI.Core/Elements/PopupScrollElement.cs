using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;

namespace HultUI.Core.Elements;

/// <summary>
/// The part of a popup that scrolls when the window has no room for all of it: a popover's card, what
/// is round a dialog's panel, a message's text over its buttons, a date picker's calendar. With room
/// enough it is the plain box it replaces: laid out, drawn, pressed and read as one.
/// </summary>
/// <remarks>
/// <para><b>Shrinks first.</b> A <see cref="ScrollViewElement"/> lays its content out against
/// unbounded height, so a list in it never shrinks and a dialog's buttons go off the end. This one
/// hides its overflow instead (as CSS <c>overflow: auto</c> lays out), so what can shrink in it does, a
/// list or a scroll view of the app's, and it scrolls what is left. <see cref="ScrollsWhole"/> gives the
/// content its own height: where nothing in it can shrink but boxes that would be squeezed flat.</para>
/// <para><b>Keys.</b> The arrows, Page Up, Page Down, Home and End scroll it when nothing inside wanted
/// them, wherever in it the focus is; at its end, or while all of it is in view, they scroll the first
/// view in it that has somewhere to go. So what a dialog says scrolls while the focus is on the
/// button under it.</para>
/// </remarks>
internal class PopupScrollElement : ScrollViewElement
{
    /// <summary>The least height at which a list or a scroll view inside a popup is of any use: about
    /// a row. Squeezed below it, the popup scrolls as a whole.</summary>
    private const float LeastInnerView = 32f;

    /// <summary>Whether it scrolled as last laid out: a reader's tree has it as a scroll view while it
    /// does, and is told when that changes.</summary>
    private bool _scrolled;

    public PopupScrollElement()
    {
        Box.OverflowX = Overflow.Hidden;
        Box.OverflowY = Overflow.Hidden;
        ShowScrollbarX = true;
        OnOwn<KeyDownEvent>(e => { if (!e.Handled && ScrollByKey(e)) e.StopPropagation = true; });
    }

    /// <summary>Lay the content out at its own height and scroll all of it, rather than shrink what
    /// shrinks.</summary>
    internal bool ScrollsWhole
    {
        get => BoxRead.OverflowY == Overflow.Scroll;
        set
        {
            if (ScrollsWhole == value) return;
            Box.OverflowY = value ? Overflow.Scroll : Overflow.Hidden;
            MarkLayoutDirty();
        }
    }

    /// <summary>Whether there is more of it than its view shows.</summary>
    internal bool Scrolls => ScrollsDown || ScrollsAcross;
    private bool ScrollsDown => _contentHeight > Layout.AbsoluteContentBox.Height + 0.5f;
    private bool ScrollsAcross => _contentWidth > Layout.AbsoluteContentBox.Width + 0.5f;

    private protected override bool FingerPansDown => ScrollsDown;
    private protected override bool FingerPansAcross => ScrollsAcross;

    /// <summary>Its box inside the border while it scrolls: the content goes by under the padding, as
    /// in a browser. Nothing is cut off while it does not, so a shadow, a focus ring or a row that
    /// reaches into the padding is as in a plain box.</summary>
    internal override Rect? ContentClip
    {
        get
        {
            if (!Scrolls) return null;
            var box = Layout.AbsoluteBorderBox;
            var border = BoxRead.BorderWidth.In(ResolvedInherited.LayoutDirection);
            return new Rect(box.X + border.Left, box.Y + border.Top,
                Math.Max(0f, box.Width - border.Horizontal), Math.Max(0f, box.Height - border.Vertical));
        }
    }

    private protected override Thickness BarOutset => new(0f, BoxRead.Padding.Right, BoxRead.Padding.Bottom, 0f);

    /// <summary>
    /// How far there is to scroll: as far as its children reach, and past them as far as anything
    /// inside sticks out of its box, which would be out of reach otherwise. A part that reaches into
    /// the padding only is in view.
    /// </summary>
    internal override void UpdateScrollExtent()
    {
        var view = Layout.AbsoluteContentBox;
        var box = Layout.AbsoluteBorderBox;
        // Across, from the side a line starts on: the places are turned round 0 from right to left.
        bool rtl = IsRightToLeft;
        float right = float.NegativeInfinity, bottom = 0f;
        var children = Children;
        for (int i = 0; i < children.Count; i++)
        {
            var child = children[i];
            if (child.PositionRead.Type == PositionType.Absolute) continue;
            var at = child.Layout.AbsoluteBorderBox;
            right = Math.Max(right, EndOf(at, rtl) + child.BoxRead.Margin.Right);
            bottom = Math.Max(bottom, at.Bottom + child.BoxRead.Margin.Bottom);
        }
        var (reachRight, reachBottom) = Reach(this, rtl);
        if (reachRight > EndOf(box, rtl) + 0.5f) right = Math.Max(right, reachRight);
        if (reachBottom > box.Bottom + 0.5f) bottom = Math.Max(bottom, reachBottom);
        _contentWidth = Math.Max(0f, right - (rtl ? -view.Right : view.X));
        _contentHeight = Math.Max(0f, bottom - view.Y);

        SetOffsets(ClampX(_scrollOffsetX), ClampY(_scrollOffsetY));
        ApplyHeldOffsets();
        ApplyPendingReveal();

        if (_scrolled == Scrolls) return;
        _scrolled = Scrolls;
        // A node of its own while it scrolls, and none while it does not: the tree is built again.
        MarkChildrenDirty();
    }

    /// <summary>The layout pass has said how far it scrolls, and drawing changes nothing of that.</summary>
    internal override void UpdateContentSize() { }

    /// <summary>The edge of <paramref name="box"/> a line ends at, growing that way: its right, or what its
    /// left is with the places turned round 0.</summary>
    private static float EndOf(in Rect box, bool rtl) => rtl ? -box.X : box.Right;

    /// <summary>The end (<see cref="EndOf"/>) and bottom edges of all there is in <paramref name="element"/>
    /// to see, in layout coordinates: what sticks out of its parent counts, what a scroll view or a box
    /// with its overflow hidden cuts off does not.</summary>
    private static (float Right, float Bottom) Reach(Element element, bool rtl)
    {
        float right = float.NegativeInfinity, bottom = float.NegativeInfinity;
        var children = element.Children;
        for (int i = 0; i < children.Count; i++)
        {
            var child = children[i];
            // Out of the flow, and placed by the app: a badge hung on a corner is no content to scroll to.
            if (child.PositionRead.Type == PositionType.Absolute) continue;
            var at = child.Layout.AbsoluteBorderBox;
            right = Math.Max(right, EndOf(at, rtl));
            bottom = Math.Max(bottom, at.Bottom);
            if (child is ScrollViewElement || child.BoxRead.OverflowX == Overflow.Hidden || child.BoxRead.OverflowY == Overflow.Hidden)
                continue;
            var (r, b) = Reach(child, rtl);
            right = Math.Max(right, r);
            bottom = Math.Max(bottom, b);
        }
        return (right, bottom);
    }

    /// <summary>
    /// Whether <paramref name="part"/>, laid out no taller than <paramref name="room"/>, is too tall for
    /// it: it takes all of it, and something sticks out below, or nothing in it can take the shortage
    /// (<see cref="HasInnerView"/>). Boxes with a height of their own are squeezed flat then, where
    /// the popup should scroll.
    /// </summary>
    private protected static bool IsSqueezed(Element part, float room)
    {
        if (part.BoxRead.Height.Unit == DimensionUnit.Percent) return Reach(part, rtl: false).Bottom > part.Layout.AbsoluteBorderBox.Bottom + 0.5f;
        if (part.Layout.Height < room - 0.5f) return false;
        return Reach(part, rtl: false).Bottom > part.Layout.AbsoluteContentBox.Bottom + 0.5f || !HasInnerView(part);
    }

    /// <summary>Whether something in <paramref name="element"/> scrolls down by itself, a list, a scroll
    /// view or a text area, and has room for a row or for all it holds.</summary>
    private static bool HasInnerView(Element element)
    {
        var children = element.Children;
        for (int i = 0; i < children.Count; i++)
        {
            var child = children[i];
            bool view = child switch
            {
                PopupScrollElement => true,
                ScrollViewElement scroll => scroll.MeasuredAsLeaf || scroll.BoxRead.OverflowY == Overflow.Scroll,
                IPanScrollable => true,
                _ => false,
            };
            if (view)
            {
                float height = child.Layout.AbsoluteContentBox.Height;
                if (height >= LeastInnerView || child is ScrollViewElement { ContentHeight: var all } && all <= height + 0.5f) return true;
            }
            else if (HasInnerView(child)) return true;
        }
        return false;
    }

    /// <summary>Scrolls by a key nothing else wanted. False when it is not one that scrolls, or there
    /// is no more to scroll that way.</summary>
    internal virtual bool ScrollByKey(KeyDownEvent e)
    {
        if ((e.Modifiers & (KeyModifiers.Shift | KeyModifiers.Ctrl | KeyModifiers.Alt | KeyModifiers.Super)) != 0) return false;
        // On a D-pad the arrows move the focus, which scrolls to what it lands on.
        if (e.Key is KeyCode.Up or KeyCode.Down or KeyCode.Left or KeyCode.Right && FocusManager is { ArrowKeysMoveFocus: true })
            return false;
        if (e.Key is not (KeyCode.Up or KeyCode.Down or KeyCode.Left or KeyCode.Right
            or KeyCode.PageUp or KeyCode.PageDown or KeyCode.Home or KeyCode.End)) return false;
        return ScrollByKey(this, e.Key) || ScrollInner(this, e.Key);
    }

    private static bool ScrollInner(Element element, KeyCode key)
    {
        var children = element.Children;
        for (int i = 0; i < children.Count; i++)
        {
            // A list that takes the focus moves by its own keys: its cursor stays in view.
            if (children[i] is ScrollViewElement { MeasuredAsLeaf: true, IsFocusable: true }) continue;
            if (children[i] is ScrollViewElement view && ScrollByKey(view, key) || ScrollInner(children[i], key)) return true;
        }
        return false;
    }

    private static bool ScrollByKey(ScrollViewElement view, KeyCode key)
    {
        float line = view.ScrollSpeed, page = Math.Max(line, view.Layout.AbsoluteContentBox.Height - line);
        return view.AlongLine(key) switch
        {
            KeyCode.Down => view.ScrollByUser(0f, line),
            KeyCode.Up => view.ScrollByUser(0f, -line),
            KeyCode.Right => view.ScrollByUser(line, 0f),
            KeyCode.Left => view.ScrollByUser(-line, 0f),
            KeyCode.PageDown => view.ScrollByUser(0f, page),
            KeyCode.PageUp => view.ScrollByUser(0f, -page),
            KeyCode.End => view.ScrollByUser(0f, view.ContentHeight),
            _ => view.ScrollByUser(0f, -view.ContentHeight),
        };
    }
}
