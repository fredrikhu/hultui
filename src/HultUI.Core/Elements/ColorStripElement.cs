using HultUI.Core.Layout;
using HultUI.Core.Localization;
using HultUI.Core.Primitives;
using HultUI.Core.Rendering;
using HultUI.Core.Styling;

namespace HultUI.Core.Elements;

/// <summary>
/// A <see cref="ColorPanelElement"/>'s hue or opacity: a slider whose track shows what each place on it
/// gives.
/// </summary>
internal sealed class ColorStripElement : SliderElement
{
    private readonly bool _opacity;
    private Color _solid = Color.Black;
    private Gradient? _track;
    private float _trackWidth;
    private bool _trackRtl;
    private Color _edge = new(226, 232, 240);
    private Color _focusRing = new(59, 130, 246, 180);

    /// <param name="opacity">Opacity, in per cent; otherwise hue, in degrees.</param>
    public ColorStripElement(bool opacity)
    {
        _opacity = opacity;
        Maximum = opacity ? 100 : 360;
        TrackHeight = 12f;
        ThumbRadius = ColorPaint.ThumbRadius;
        Flex.FlexShrink = 0;
    }

    internal override string? DefaultAccessibleName =>
        _opacity ? HultUIStrings.Current.ColorOpacity : HultUIStrings.Current.ColorHue;

    /// <summary>What an opacity strip fades to.</summary>
    public Color Solid
    {
        get => _solid;
        set
        {
            if (_solid == value) return;
            _solid = value;
            _track = null;
            MarkPaintDirty();
        }
    }

    protected internal override void ApplyTheme(Theme theme)
    {
        base.ApplyTheme(theme);
        _edge = theme.Border;
        _focusRing = theme.FocusRing;
    }

    public override void Render(IRenderContext ctx)
    {
        var box = Layout.AbsoluteContentBox;
        var track = new Rect(box.X, box.Y + (box.Height - TrackHeight) / 2, box.Width, TrackHeight);
        var corners = new CornerRadius(TrackHeight / 2);
        if (_opacity) ColorPaint.Checkerboard(ctx, track, corners);
        ctx.DrawGradientRect(track, corners, Track(box.Width));
        ctx.DrawRoundedRect(track, corners, Color.Transparent, _edge, new Thickness(1f));

        var thumb = new Point(ThumbX(box), box.Y + box.Height / 2);
        // The opacity's shows the track in it, which is the colour as see-through as it is there.
        ColorPaint.Thumb(ctx, thumb, _opacity ? Color.Transparent : new Hsv(Value, 1, 1).ToColor());
        if (IsFocused) ColorPaint.Ring(ctx, thumb, ThumbRadius + 3f, 2f, _focusRing);
    }

    /// <summary>The track reaches the strip's ends and the thumb's centre stops short of them, so the
    /// colours do too: the one under the thumb is the one it gives.</summary>
    private Gradient Track(float width)
    {
        if (_track is { } kept && _trackWidth == width && _trackRtl == IsRightToLeft) return kept;
        (_trackWidth, _trackRtl) = (width, IsRightToLeft);
        float start = width > 0 ? Math.Min(ThumbRadius / width, 0.5f) : 0f, span = 1 - 2 * start;
        var (none, whole) = (_solid with { A = 0 }, _solid);
        if (_opacity) return _track = Gradient.Linear(0f, new GradientStop(start, _trackRtl ? whole : none), new GradientStop(start + span, _trackRtl ? none : whole));
        var stops = new GradientStop[7];
        for (int i = 0; i < stops.Length; i++)
            stops[i] = new GradientStop(start + span * i / 6, new Hsv((_trackRtl ? 6 - i : i) * 60, 1, 1).ToColor());
        return _track = Gradient.Linear(0f, stops);
    }
}
