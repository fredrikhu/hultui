using HultUI.Core.Events;
using HultUI.Core.Primitives;
using HultUI.Core.Styling;

namespace HultUI.Core.Elements;

// Scrollbar appearance and drag interaction for ScrollViewElement.
//
// The arithmetic and the painting live in Scrollbar, shared with TextAreaElement. What is here
// is what only a scroll view knows: that it has two axes, and where its content size comes from.
public partial class ScrollViewElement
{
    // One per axis, so pointing at the vertical bar expands the vertical bar and leaves the
    // horizontal one where it was.
    private readonly Scrollbar _vBar;
    private readonly Scrollbar _hBar;

    public bool IsDraggingScrollbar { get; private set; }

    private enum DragAxis { None, Vertical, Horizontal }
    private DragAxis _dragAxis;
    private float _dragGrabOffset;

    protected internal override void ApplyTheme(Theme theme) =>
        _vBar.ThemeThumb = _hBar.ThemeThumb = theme.ScrollThumb;

    // ──── Appearance ────
    //
    // Facades over both bars: apps set these per element (Junction and Vesper both do), and a
    // scroll view's two bars have never looked different from one another. Reads answer for the
    // vertical one, which is the one that exists in almost every view.

    public Color ScrollbarColor
    {
        get => _vBar.TrackColor;
        set { _vBar.TrackColor = value; _hBar.TrackColor = value; }
    }

    /// <summary>When not set: from the theme, 3 to 1 on its page and on the track.</summary>
    public Color ScrollbarThumbColor
    {
        get => _vBar.ThumbColor;
        set { _vBar.ThumbColor = value; _hBar.ThumbColor = value; }
    }

    public float ScrollbarWidth
    {
        get => _vBar.Width;
        set { _vBar.Width = value; _hBar.Width = value; }
    }

    /// <summary>
    /// Corner radius of the track and thumb. Defaults to half the width, which makes the thumb
    /// a pill — every current platform draws it that way, and a square-ended bar is the single
    /// most dated-looking thing in an otherwise modern window. Set 0 for square ends.
    /// </summary>
    public float ScrollbarRadius
    {
        get => _vBar.Radius;
        set { _vBar.Radius = value; _hBar.Radius = value; }
    }

    /// <summary>
    /// Whether the bar grows under the pointer. Windows 11 rests at a hairline and widens into a
    /// real bar with a track when you reach for it, which is how it stays out of the way without
    /// becoming impossible to grab.
    /// </summary>
    public bool ScrollbarExpandOnHover
    {
        get => _vBar.ExpandOnHover;
        set { _vBar.ExpandOnHover = value; _hBar.ExpandOnHover = value; }
    }

    /// <summary>
    /// Width of the whole bar while the pointer is on it; the thumb inside grows to half of it.
    ///
    /// <para>It is also the width of the region that counts as "on the bar", at rest as well —
    /// otherwise a 2px resting bar would be a 2px target, and nothing would ever expand it.</para>
    /// </summary>
    public float ScrollbarExpandedWidth
    {
        get => _vBar.ExpandedWidth;
        set { _vBar.ExpandedWidth = value; _hBar.ExpandedWidth = value; }
    }

    /// <summary>Track colour while expanded. Null keeps <see cref="ScrollbarColor"/>, so a view
    /// that says nothing about hover just gets a wider version of the bar it already had.</summary>
    public Color? ScrollbarTrackHoverColor
    {
        get => _vBar.TrackHoverColor;
        set { _vBar.TrackHoverColor = value; _hBar.TrackHoverColor = value; }
    }

    /// <summary>How long the expansion takes, in seconds.</summary>
    public float ScrollbarExpandDuration
    {
        get => _vBar.ExpandDuration;
        set { _vBar.ExpandDuration = value; _hBar.ExpandDuration = value; }
    }

    // ──── Hover ────

    /// <summary>
    /// Told by the window where the pointer is, or null when it is not on this view's bars.
    ///
    /// <para>The position rather than a bool, because a scroll view has two bars and only the
    /// one under the pointer should expand. See <see cref="IScrollbarDraggable"/> for why the
    /// window has to deliver this at all.</para>
    /// </summary>
    public void SetScrollbarHover(Point? position)
    {
        var box = ScreenContentBox;
        bool onVertical = ShowScrollbarY && position is { } p
            && _vBar.Contains(VerticalBarBox(box), VerticalBarLength, p, vertical: true);
        bool onHorizontal = ShowScrollbarX && position is { } q
            && _hBar.Contains(HorizontalBarBox(box), _contentWidth, q, vertical: false);

        _vBar.SetHover(onVertical);
        _hBar.SetHover(onHorizontal);
    }

    // ──── Press, drag, release ────
    //
    // Each takes the window's point against the bars where they are drawn (ScreenContentBox),
    // not the layout box: layout is unscrolled, so inside a scrolled page the layout box is as far
    // below the bars as the page has scrolled, and a press on a bar's top part missed it.

    /// <summary>
    /// Tests if a pointer-down at the given position should start a scrollbar drag.
    /// Returns true if the click was on the scrollbar (consumed), false otherwise.
    /// </summary>
    public bool TryStartScrollbarDrag(Point position)
    {
        var box = ScreenContentBox;
        float beforeX = _scrollOffsetX, beforeY = _scrollOffsetY;

        if (ShowScrollbarY)
        {
            var hit = _vBar.HitTest(VerticalBarBox(box), VerticalBarLength, _scrollOffsetY, position, vertical: true,
                out float grab, out float trackOffset);
            if (hit != ScrollbarHit.None)
            {
                if (hit == ScrollbarHit.Thumb)
                {
                    _dragAxis = DragAxis.Vertical;
                    _dragGrabOffset = grab;
                    IsDraggingScrollbar = true;
                }
                else
                {
                    MoveOffsetY(trackOffset);
                    MarkPaintDirty();
                    NotifyUserScrolled(beforeX, beforeY);
                }
                return true;
            }
        }

        if (ShowScrollbarX)
        {
            var hit = _hBar.HitTest(HorizontalBarBox(box), _contentWidth, _scrollOffsetX, position, vertical: false,
                out float grab, out float trackOffset);
            if (hit != ScrollbarHit.None)
            {
                if (hit == ScrollbarHit.Thumb)
                {
                    _dragAxis = DragAxis.Horizontal;
                    _dragGrabOffset = grab;
                    IsDraggingScrollbar = true;
                }
                else
                {
                    MoveOffsetX(trackOffset);
                    MarkPaintDirty();
                    NotifyUserScrolled(beforeX, beforeY);
                }
                return true;
            }
        }

        return false;
    }

    /// <summary>True when the position (screen coords) falls on a visible scrollbar track.</summary>
    public bool IsPointOverScrollbar(Point position)
    {
        var box = ScreenContentBox;
        return (ShowScrollbarY && _vBar.Contains(VerticalBarBox(box), VerticalBarLength, position, vertical: true))
            || (ShowScrollbarX && _hBar.Contains(HorizontalBarBox(box), _contentWidth, position, vertical: false));
    }

    /// <summary>
    /// The point on a bar's thumb that a mouse at <paramref name="position"/> stands for when it is beside
    /// the thumb, up to <see cref="HitTester.MinTarget"/> in from this view's edge; null anywhere else. Not
    /// beside the track, where a press would throw the content to another place. The window asks where the
    /// content there takes no press.
    /// </summary>
    internal Point? BesideScrollbar(Point position)
    {
        var box = ScreenContentBox;
        float across = FromStart(box, position.X);
        if (ShowScrollbarY && across >= box.Right - HitTester.MinTarget && across <= box.Right)
        {
            var on = position with { X = FromStart(box, box.Right) };
            if (_vBar.HitTest(VerticalBarBox(box), VerticalBarLength, _scrollOffsetY, on, vertical: true, out _, out _)
                == ScrollbarHit.Thumb) return on;
        }
        if (ShowScrollbarX && position.Y >= box.Bottom - HitTester.MinTarget && position.Y <= box.Bottom)
        {
            var on = position with { Y = box.Bottom };
            if (_hBar.HitTest(box, _contentWidth, _scrollOffsetX, on, vertical: false, out _, out _)
                == ScrollbarHit.Thumb) return on;
        }
        return null;
    }

    /// <summary>
    /// Called during a scrollbar drag to update scroll position based on pointer position.
    /// </summary>
    public void UpdateScrollbarDrag(Point position)
    {
        if (!IsDraggingScrollbar) return;
        var box = ScreenContentBox;
        float beforeX = _scrollOffsetX, beforeY = _scrollOffsetY;

        if (_dragAxis == DragAxis.Vertical)
            MoveOffsetY(_vBar.OffsetFromDrag(VerticalBarBox(box), VerticalBarLength, position, _dragGrabOffset, vertical: true));
        else if (_dragAxis == DragAxis.Horizontal)
            MoveOffsetX(_hBar.OffsetFromDrag(HorizontalBarBox(box), _contentWidth, position, _dragGrabOffset, vertical: false));

        MarkPaintDirty();
        NotifyUserScrolled(beforeX, beforeY);
    }

    /// <summary>
    /// Ends a scrollbar drag.
    /// </summary>
    public void EndScrollbarDrag()
    {
        IsDraggingScrollbar = false;
        _dragAxis = DragAxis.None;
    }

    /// <summary>Where the vertical bar runs in <paramref name="contentBox"/>: under the band at the
    /// viewport's top the content scrolls under (<see cref="ViewportTopInset"/>, a list's header),
    /// down to the bottom. The content below the band is what it scrolls.</summary>
    private Rect VerticalBarBox(Rect contentBox)
    {
        if (BarOutset.Right is not 0f and var right)
            contentBox = FromStart(contentBox, new Rect(contentBox.X, contentBox.Y, contentBox.Width + right, contentBox.Height));
        float inset = ViewportTopInset;
        if (inset <= 0f) return contentBox;
        inset = Math.Min(inset, contentBox.Height);
        return new Rect(contentBox.X, contentBox.Y + inset, contentBox.Width, contentBox.Height - inset);
    }

    private Rect HorizontalBarBox(Rect contentBox) => BarOutset.Bottom is not 0f and var bottom
        ? new Rect(contentBox.X, contentBox.Y, contentBox.Width, contentBox.Height + bottom) : contentBox;

    /// <summary>How far past the viewport's right edge (its left one in a right-to-left view, where the bar
    /// is then) the vertical bar runs, and past its bottom edge
    /// the horizontal one: in the padding of a popup's part (<see cref="PopupScrollElement"/>), whose
    /// content is not laid out to leave room for a bar. None for a scroll view.</summary>
    private protected virtual Thickness BarOutset => default;

    /// <summary>The content the vertical bar scrolls through: all of it below the band at the top.
    /// With <see cref="VerticalBarBox"/> its thumb ends where the offset does.</summary>
    private float VerticalBarLength => _contentHeight - ViewportTopInset;

    internal void CopyScrollbarsFrom(ScrollViewElement source)
    {
        _vBar.CopyFrom(source._vBar);
        _hBar.CopyFrom(source._hBar);
    }
}
