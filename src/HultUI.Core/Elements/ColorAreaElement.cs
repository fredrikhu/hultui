using HultUI.Core.Accessibility;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Localization;
using HultUI.Core.Primitives;
using HultUI.Core.Rendering;
using HultUI.Core.Styling;

namespace HultUI.Core.Elements;

/// <summary>
/// The square of a <see cref="ColorPanelElement"/>: every shade of one hue, from grey to full colour
/// across and from black to full brightness up. The pointer drags both at once.
/// </summary>
/// <remarks>
/// To the keyboard and a screen reader it is two sliders, one for each direction, since no platform has a
/// slider with two values: both cover the square and draw nothing. Tab stops at the one used last, and an
/// arrow key goes to the one it moves along, so a reader says "Brightness, 60" when Up is pressed after Left. A
/// phone's reader, which has no arrow keys, meets each by itself.
/// </remarks>
internal sealed class ColorAreaElement : Element
{
    /// <summary>What a press of an arrow key with Shift, or a Page key, moves by, in per cent.</summary>
    private const int LargeStep = 10;

    private static readonly Gradient Darkness = Gradient.Vertical(new Color(0, 0, 0, 0), Color.Black);

    private readonly Action<Hsv> _chosen;
    private readonly Axis _saturation, _brightness;
    private readonly PointerFollow _follow;
    private Hsv _shade;
    private Point _pointerAt;
    private bool _dragging;

    // White to the hue, from the side a line starts on, kept while the hue stays.
    private Gradient? _shades;
    private Color _shadesHue;
    private bool _shadesRtl;

    private CornerRadius _corners = new(6f);
    private Color _edge = new(226, 232, 240);
    private Color _focusRing = new(59, 130, 246, 180);

    /// <param name="chosen">Told the shade the user moved to.</param>
    public ColorAreaElement(Action<Hsv> chosen)
    {
        _chosen = chosen;
        _follow = new PointerFollow(FollowPointer);
        Box.AspectRatio = 1.5f;
        Box.MinHeight = 64f;
        Inherited.Cursor = CursorType.Crosshair;
        AddChild(_saturation = new Axis(this, upright: false));
        AddChild(_brightness = new Axis(this, upright: true) { TabIndex = -1 });

        OnOwn<PointerDownEvent>(OnPointerDown);
        OnOwn<PointerMoveEvent>(e =>
        {
            if (!e.IsPrimary || !_dragging) return;
            _pointerAt = e.LocalPosition;
            _follow.Request(this);
        });
        OnOwn<PointerUpEvent>(OnPointerUp);
        OnOwn<PointerCancelEvent>(e => { if (e.IsPrimary) EndDrag(); });
        OnOwn<PanAxisQuery>(q => q.Axis ??= FillsItsScrollView() ? PanAxis.Horizontal : PanAxis.Both);
        OnOwn<PanStartEvent>(e =>
        {
            _dragging = true;
            _saturation.Focus();
            MoveTo(e.LocalPosition);
        });
        OnOwn<PanUpdateEvent>(e =>
        {
            _pointerAt = e.LocalPosition;
            _follow.Request(this);
        });
        OnOwn<PanEndEvent>(_ => EndDrag());
        OnOwn<KeyDownEvent>(OnKeyDown);
    }

    /// <summary>The hue it shows the shades of, and the one the thumb is on.</summary>
    public Hsv Shade
    {
        get => _shade;
        set
        {
            if (_shade == value) return;
            var was = _shade;
            _shade = value;
            MarkPaintDirty();
            if (was.Saturation != value.Saturation) _saturation.ValueChanged();
            if (was.Brightness != value.Brightness) _brightness.ValueChanged();
        }
    }

    /// <summary>Tab stops at the one that has the focus: from one it does not know, it would start again at
    /// the window's first control.</summary>
    private void FocusCame(Axis axis)
    {
        _saturation.TabIndex = _brightness.TabIndex = -1;
        axis.TabIndex = 0;
        MarkPaintDirty();
    }

    private void Choose(Hsv color)
    {
        if (color != _shade) _chosen(color);
    }

    // ── The pointer ──

    private void OnPointerDown(PointerDownEvent e)
    {
        if (e.Button != PointerEvent.LeftButton || !e.IsPrimary) return;
        // A finger's press may become a drag (PanStart) or a tap (the release).
        if (e.PointerType == PointerType.Touch) return;
        e.CapturePointer();
        _dragging = true;
        if (!_brightness.IsFocused) _saturation.Focus();
        MoveTo(e.LocalPosition);
    }

    private void OnPointerUp(PointerUpEvent e)
    {
        if (!e.IsPrimary) return;
        if (e.PointerType == PointerType.Touch && !_dragging)
        {
            _saturation.Focus();
            MoveTo(e.LocalPosition);
            return;
        }
        EndDrag();
    }

    /// <summary>A finger drags the thumb both ways, and what is round the square does not scroll from it. In
    /// a low window, where the square is about all there is to see, there would be no way on to the strips:
    /// there up and down scroll, as over a slider, and a drag starts sideways.</summary>
    private bool FillsItsScrollView()
    {
        const float finger = 44f;
        for (var e = Parent; e is not null; e = e.Parent)
            if (e is ScrollViewElement view && view.WindowContentBox.Height is var height && view.ContentHeight > height)
                return height - Layout.Height < finger;
        return false;
    }

    private void EndDrag()
    {
        _follow.Flush();
        _dragging = false;
    }

    private void FollowPointer() => MoveTo(_pointerAt);

    private void MoveTo(Point at)
    {
        var box = Layout.AbsoluteBorderBox;
        if (box.Width <= 0 || box.Height <= 0) return;
        Choose(_shade with
        {
            Saturation = Math.Clamp(LocalFromStart(at.X) / box.Width, 0, 1),
            Brightness = 1 - Math.Clamp(at.Y / box.Height, 0, 1),
        });
    }

    // ── The keyboard ──

    private void OnKeyDown(KeyDownEvent e)
    {
        if ((e.Modifiers & (KeyModifiers.Ctrl | KeyModifiers.Alt | KeyModifiers.Super)) != 0) return;
        int step = (e.Modifiers & KeyModifiers.Shift) != 0 ? LargeStep : 1;
        var key = AlongLine(e.Key);
        var (axis, to) = key switch
        {
            KeyCode.Left => (_saturation, _saturation.Percent - step),
            KeyCode.Right => (_saturation, _saturation.Percent + step),
            KeyCode.Down => (_brightness, _brightness.Percent - step),
            KeyCode.Up => (_brightness, _brightness.Percent + step),
            KeyCode.PageDown => (_brightness, _brightness.Percent - LargeStep),
            KeyCode.PageUp => (_brightness, _brightness.Percent + LargeStep),
            KeyCode.Home => (_saturation, 0),
            KeyCode.End => (_saturation, 100),
            _ => (null, 0),
        };
        if (axis is null) return;
        _follow.Flush();
        e.Handled = true;
        if (e.Key is KeyCode.Left or KeyCode.Right or KeyCode.Up or KeyCode.Down && FocusManager is { ArrowKeysMoveFocus: true })
        {
            OnDPad(e, step);
            return;
        }
        axis.Focus();
        axis.MoveTo(to);
    }

    /// <summary>A D-pad has only arrows, for the way out of the square as well (docs/design/DPAD-FOCUS.md
    /// §4). There it is as two sliders one above the other, like the strips below it: Left and Right change
    /// the one with the focus, and Up and Down go to the other and out.</summary>
    private void OnDPad(KeyDownEvent e, int step)
    {
        var on = _brightness.IsFocused ? _brightness : _saturation;
        if (e.Key is KeyCode.Left or KeyCode.Right) on.MoveTo(on.Percent + (AlongLine(e.Key) == KeyCode.Left ? -step : step));
        else if (e.Key == KeyCode.Down && on == _saturation) _brightness.Focus();
        else if (e.Key == KeyCode.Up && on == _brightness) _saturation.Focus();
        else e.Handled = false;
    }

    // ── Theme and render ──

    protected internal override void ApplyTheme(Theme theme)
    {
        _corners = new CornerRadius(theme.Dropdown.CornerRadius);
        _edge = theme.Border;
        _focusRing = theme.FocusRing;
    }

    /// <summary>The thumb reaches past the edges, and so does the ring of the focus.</summary>
    public override Rect? PaintBounds(IRenderContext ctx) =>
        Layout.AbsoluteBorderBox.Inflate(new Thickness(ColorPaint.ThumbReach));

    public override void Render(IRenderContext ctx)
    {
        var box = Layout.AbsoluteBorderBox;
        var hue = new Hsv(_shade.Hue, 1, 1).ToColor();
        if (_shades is null || _shadesHue != hue || _shadesRtl != IsRightToLeft)
        {
            (_shadesHue, _shadesRtl) = (hue, IsRightToLeft);
            _shades = _shadesRtl ? Gradient.Horizontal(hue, Color.White) : Gradient.Horizontal(Color.White, hue);
        }
        ctx.DrawGradientRect(box, _corners, _shades);
        ctx.DrawGradientRect(box, _corners, Darkness);
        ctx.DrawRoundedRect(box, _corners, Color.Transparent, _edge, new Thickness(1f));
        // Round the square and not the thumb, where the ring's colour could be the one under it.
        if (_saturation.IsFocused || _brightness.IsFocused)
            ctx.DrawRoundedRect(box.Inflate(new Thickness(4f)), _corners.Inflate(4f), Color.Transparent, _focusRing, new Thickness(2f));
        ColorPaint.Thumb(ctx, new Point(
            FromStart(box, box.X + (float)_shade.Saturation * box.Width), box.Y + (float)(1 - _shade.Brightness) * box.Height), _shade.ToColor());
    }

    /// <summary>One direction of the square, as a slider in per cent.</summary>
    private sealed class Axis : Element, IRangeValueElement
    {
        private readonly ColorAreaElement _area;
        private readonly bool _upright;

        public Axis(ColorAreaElement area, bool upright)
        {
            _area = area;
            _upright = upright;
            IsFocusable = true;
            ShowsFocusVisual = false;   // the square draws it
            IsHitTestVisible = false;   // the square takes the pointer
            Role = AccessibilityRole.Slider;
            Position.Type = PositionType.Absolute;
            Box.Width = Box.Height = Dimension.Percent(100);
            OnOwn<FocusEvent>(_ => _area.FocusCame(this));
            OnOwn<BlurEvent>(_ => _area.MarkPaintDirty());
        }

        internal override string? DefaultAccessibleName =>
            _upright ? HultUIStrings.Current.ColorBrightness : HultUIStrings.Current.ColorSaturation;

        /// <summary>Whole per cents, which the keys and a reader step by; the pointer goes between them.</summary>
        public int Percent => (int)Math.Round(100 * (_upright ? _area._shade.Brightness : _area._shade.Saturation));

        public void MoveTo(double percent)
        {
            double part = Math.Clamp(Math.Round(percent), 0, 100) / 100;
            _area.Choose(_upright ? _area._shade with { Brightness = part } : _area._shade with { Saturation = part });
        }

        public void ValueChanged() => NotifyAccessibilityPropertyChanged(AccessibilityProperties.RangeValue);

        double IRangeValueElement.Value => Percent;
        double IRangeValueElement.Minimum => 0;
        double IRangeValueElement.Maximum => 100;
        double IRangeValueElement.SmallChange => 1;
        double IRangeValueElement.LargeChange => LargeStep;
        bool IRangeValueElement.IsReadOnly => false;
        void IRangeValueElement.SetAccessibleValue(double value) => MoveTo(value);
    }
}
