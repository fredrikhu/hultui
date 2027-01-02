using HultUI.Core.Animation;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Rendering;

namespace HultUI.Core.Elements;

/// <summary>Where a press on the bar landed.</summary>
internal enum ScrollbarHit
{
    None,
    Thumb,
    Track,
}

/// <summary>
/// One scrollbar: its colours, its widths, its hover state, and the arithmetic that turns a
/// scroll offset into a thumb and back.
///
/// <para>Extracted because there were two copies of it. <see cref="ScrollViewElement"/> scrolls
/// child elements and <see cref="TextAreaElement"/> scrolls its own wrapped rows, so they share
/// no base class below <c>BoxElement</c> — and each had grown its own version of the same
/// thumb-length formula, the same track-click centring, and the same drag maths. They stayed in
/// step through the rounded-corner change by luck and a grep. Everything here takes the numbers
/// as arguments (viewport, content length, offset) precisely so it does not care where they
/// came from.</para>
/// </summary>
/// <param name="owner">The element it scrolls, which says which way its lines go: in a right-to-left one
/// the vertical bar is on the left, and the horizontal one has its start on the right.</param>
internal sealed class Scrollbar(Element owner)
{
    /// <summary>Shortest a thumb may get, so a very long document still leaves something to
    /// grab.</summary>
    internal const float MinThumbLength = 20f;

    // ──── Appearance ────

    internal static readonly Color DefaultTrack = new(128, 128, 128, 100);

    public Color TrackColor = DefaultTrack;

    /// <summary>The app's, or else the theme's.</summary>
    public Color ThumbColor { get => _thumb ?? ThemeThumb; set => _thumb = value; }
    private Color? _thumb;

    /// <summary><see cref="Styling.Theme.ScrollThumb"/>, which the owner's ApplyTheme writes. A grey
    /// before it has.</summary>
    public Color ThemeThumb = new(128, 128, 128, 180);

    /// <summary>Track colour while expanded. Null keeps <see cref="TrackColor"/>.</summary>
    public Color? TrackHoverColor;

    public float Width = 6f;

    /// <summary>Negative means "half the drawn width" — a pill. See
    /// <see cref="ScrollViewElement.ScrollbarRadius"/>.</summary>
    public float Radius = -1f;

    // ──── Expand on hover ────

    public bool ExpandOnHover = true;
    public float ExpandedWidth = 12f;
    public float ExpandDuration = 0.12f;

    private float _t;                // 0 at rest, 1 fully expanded
    private TweenHandle _tween;
    private bool _hovered;

    /// <summary>What the pointer has to be within for this bar to expand, and for a press to
    /// count as a press on it. The expanded width even at rest — otherwise a hairline bar is a
    /// hairline target and nothing would ever expand it.</summary>
    public float HitWidth => ExpandOnHover ? Math.Max(Width, ExpandedWidth) : Width;

    public float TrackWidthNow => ExpandOnHover ? Width + (ExpandedWidth - Width) * _t : Width;

    /// <summary>Half the expanded width, the proportion Windows uses (a 12px bar around a 6px
    /// thumb), and never narrower than at rest.</summary>
    public float ThumbWidthNow =>
        ExpandOnHover ? Width + (Math.Max(Width, ExpandedWidth / 2f) - Width) * _t : Width;

    public Color TrackColorNow =>
        TrackHoverColor is { } hover ? Lerp.Color(TrackColor, hover, _t) : TrackColor;

    /// <summary>Starts or reverses the expansion. The owner is marked dirty on
    /// every animation step — the bar is painted by its owner, so nothing else would.</summary>
    public void SetHover(bool hovered)
    {
        if (hovered == _hovered) return;
        _hovered = hovered;
        if (ExpandOnHover) Expand(hovered);
    }

    // Apart from SetHover, which every pointer move over a bar calls: the closure is made on entry.
    private void Expand(bool hovered)
    {
        float target = hovered ? 1f : 0f;
        _tween.Cancel();

        if (ExpandDuration <= 0f)
        {
            _t = target;
            owner.MarkPaintDirty();
            return;
        }

        // The ease-out's last steps move the bar by less than half a device pixel in all, and each
        // one drew the whole window again: at 120 Hz and 150 % a visit drew 15 frames each way,
        // the last 6 of them that half pixel, up to 6 the same pixels as the frame before (plan 17
        // round 14). Once what is left is under half a pixel, and under half a step of the track's
        // colour, the bar takes its end value in that step and the tween stops. The steps before
        // it are the curve's own.
        float reach = Reach();

        // Scaled by the distance left to travel, so reversing part-way through does not take a
        // full duration to cover the little that remains.
        _tween = Animate.Value(_t, target, v =>
            {
                if (MathF.Abs(target - v) * reach < 0.5f) { v = target; _tween.Cancel(); }
                _t = v;
                owner.MarkPaintDirty();
            })
            .Duration(ExpandDuration * MathF.Abs(target - _t))
            .Ease(Easing.EaseOutCubic)
            .Start();
    }

    /// <summary>How far the whole way moves what is drawn: the track's width in device pixels
    /// (the thumb's moves less), and, when the track changes colour too, the largest step of a
    /// colour channel.</summary>
    private float Reach()
    {
        float scale = owner.OverlayHost is IDisplayScaleHost { DisplayScale: > 0f and var s } ? s : 1f;
        float reach = MathF.Abs(ExpandedWidth - Width) * scale;
        if (TrackHoverColor is { } hover)
        {
            reach = MathF.Max(reach, Math.Max(
                Math.Max(Math.Abs(TrackColor.R - hover.R), Math.Abs(TrackColor.G - hover.G)),
                Math.Max(Math.Abs(TrackColor.B - hover.B), Math.Abs(TrackColor.A - hover.A))));
        }
        return reach;
    }

    public void CopyFrom(Scrollbar other)
    {
        TrackColor = other.TrackColor;
        _thumb = other._thumb;   // the theme's stays: the style pass writes it on the live element
        TrackHoverColor = other.TrackHoverColor;
        Width = other.Width;
        Radius = other.Radius;
        ExpandOnHover = other.ExpandOnHover;
        ExpandedWidth = other.ExpandedWidth;
        ExpandDuration = other.ExpandDuration;
        // Not _t / _hovered: those belong to the live element and the pointer that is on it,
        // not to the freshly built one being patched in.
    }

    // ──── Geometry ────
    //
    // One axis at a time. `vertical` picks which of the content box's dimensions is the track
    // and which is the bar's thickness; everything else is the same arithmetic either way.

    private static float Viewport(Rect contentBox, bool vertical) =>
        vertical ? contentBox.Height : contentBox.Width;

    private static float TrackStart(Rect contentBox, bool vertical) =>
        vertical ? contentBox.Y : contentBox.X;

    private static float ThumbLength(float viewport, float contentLength) =>
        Math.Max(MinThumbLength, viewport * (viewport / contentLength));

    private float ThumbStart(Rect contentBox, float contentLength, float offset, bool vertical)
    {
        float viewport = Viewport(contentBox, vertical);
        float thumb = ThumbLength(viewport, contentLength);
        float ratio = Ratio(Math.Clamp(offset / Math.Max(1, contentLength - viewport), 0, 1), vertical);
        return TrackStart(contentBox, vertical) + ratio * (viewport - thumb);
    }

    /// <summary>How far along its track a thumb is for how far the content is scrolled, both 0 to 1, or the
    /// other way round: the same, but for a horizontal bar whose content starts on the right.</summary>
    private float Ratio(float ratio, bool vertical) => !vertical && owner.IsRightToLeft ? 1f - ratio : ratio;

    /// <summary>The bar's box, <paramref name="thickness"/> thick, along the edge of the content box it
    /// runs at: the bottom one, or the one a line ends at.</summary>
    private Rect BarBox(Rect contentBox, float thickness, bool vertical) =>
        !vertical ? new Rect(contentBox.X, contentBox.Y + contentBox.Height - thickness, contentBox.Width, thickness)
        : new Rect(owner.IsRightToLeft ? contentBox.X : contentBox.X + contentBox.Width - thickness,
            contentBox.Y, thickness, contentBox.Height);

    /// <summary>Whether this bar is drawn at all: a view with nothing to scroll has none.</summary>
    public static bool IsVisible(Rect contentBox, float contentLength, bool vertical) =>
        contentLength > Viewport(contentBox, vertical);

    /// <summary>Whether <paramref name="p"/> is within the bar's reach.</summary>
    public bool Contains(Rect contentBox, float contentLength, Point p, bool vertical)
    {
        if (!IsVisible(contentBox, contentLength, vertical)) return false;

        var bar = BarBox(contentBox, HitWidth, vertical);
        return p.X >= bar.X && p.X <= bar.X + bar.Width && p.Y >= bar.Y && p.Y <= bar.Y + bar.Height;
    }

    /// <summary>
    /// Where a press landed. <paramref name="grabOffset"/> is how far into the thumb it was (for
    /// a drag), and <paramref name="trackOffset"/> is the scroll offset a track click jumps to —
    /// the one that centres the thumb under the pointer.
    /// </summary>
    public ScrollbarHit HitTest(
        Rect contentBox, float contentLength, float offset, Point p, bool vertical,
        out float grabOffset, out float trackOffset)
    {
        grabOffset = 0f;
        trackOffset = 0f;
        if (!Contains(contentBox, contentLength, p, vertical)) return ScrollbarHit.None;

        float viewport = Viewport(contentBox, vertical);
        float thumb = ThumbLength(viewport, contentLength);
        float thumbStart = ThumbStart(contentBox, contentLength, offset, vertical);
        float along = vertical ? p.Y : p.X;

        if (along >= thumbStart && along <= thumbStart + thumb)
        {
            grabOffset = along - thumbStart;
            return ScrollbarHit.Thumb;
        }

        float ratio = Ratio(Math.Clamp(
            (along - TrackStart(contentBox, vertical) - thumb / 2f) / (viewport - thumb), 0, 1), vertical);
        trackOffset = ratio * (contentLength - viewport);
        return ScrollbarHit.Track;
    }

    /// <summary>The scroll offset a drag has moved the thumb to.</summary>
    public float OffsetFromDrag(
        Rect contentBox, float contentLength, Point p, float grabOffset, bool vertical)
    {
        float viewport = Viewport(contentBox, vertical);
        float thumb = ThumbLength(viewport, contentLength);
        float thumbStart = (vertical ? p.Y : p.X) - grabOffset;
        float ratio = Ratio(Math.Clamp(
            (thumbStart - TrackStart(contentBox, vertical)) / (viewport - thumb), 0, 1), vertical);
        return ratio * (contentLength - viewport);
    }

    // ──── Paint ────

    /// <summary>Whether <see cref="Paint"/> stays inside the content box. It does unless the
    /// viewport is shorter than the shortest thumb, the bar is thicker than the box, or the thumb
    /// is wider than its track.</summary>
    public bool PaintsInside(Rect contentBox, bool vertical) =>
        Viewport(contentBox, vertical) >= MinThumbLength
        && ThumbWidthNow <= TrackWidthNow
        && TrackWidthNow <= (vertical ? contentBox.Width : contentBox.Height);

    public void Paint(IRenderContext ctx, Rect contentBox, float contentLength, float offset, bool vertical)
    {
        if (!IsVisible(contentBox, contentLength, vertical)) return;

        PaintAt(ctx, contentBox,
            ThumbStart(contentBox, contentLength, offset, vertical),
            ThumbLength(Viewport(contentBox, vertical), contentLength), vertical);
    }

    /// <summary>Paints the bar along the content box's edge with its thumb at
    /// <paramref name="thumbStart"/> (absolute, along the track) and <paramref name="thumbLength"/>
    /// long. For a bar whose thumb is placed by other arithmetic than a float offset:
    /// <see cref="ScrollbarElement"/>'s <c>long</c> range.</summary>
    public void PaintAt(IRenderContext ctx, Rect contentBox, float thumbStart, float thumbLength, bool vertical)
    {
        float barW = TrackWidthNow;
        float thumbW = ThumbWidthNow;

        // Off the drawn width, not the resting one: a radius fixed to the resting width leaves
        // the expanding thumb with blunt ends halfway through the animation.
        var trackRadius = new CornerRadius(Radius < 0 ? barW / 2f : Radius);
        var thumbRadius = new CornerRadius(Radius < 0 ? thumbW / 2f : Radius);

        // The thumb is centred in the track, so it grows outward from the line it rests on.
        float inset = (barW - thumbW) / 2f;

        var bar = BarBox(contentBox, barW, vertical);
        ctx.DrawRoundedRect(bar, trackRadius, TrackColorNow, Color.Transparent, default);
        ctx.DrawRoundedRect(
            vertical ? new Rect(bar.X + inset, thumbStart, thumbW, thumbLength) : new Rect(thumbStart, bar.Y + inset, thumbLength, thumbW),
            thumbRadius, ThumbColor, Color.Transparent, default);
    }
}
