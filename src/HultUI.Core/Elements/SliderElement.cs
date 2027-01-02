using HultUI.Core.Accessibility;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Rendering;
using HultUI.Core.Styling;

namespace HultUI.Core.Elements;

/// <summary>
/// A horizontal slider: drag the thumb or click the track to set a value in
/// [<see cref="Minimum"/>, <see cref="Maximum"/>], snapped to <see cref="Step"/>.
/// Arrow keys nudge by a step; Home/End jump to the ends. Exposes the UIA
/// RangeValue pattern to assistive tech.
/// </summary>
public class SliderElement : Element, IRangeValueElement
{
    private double _value;
    private double _min;
    private double _max = 100;
    private double _step = 1;
    private bool _focused;
    private bool _dragging;
    private float _touchPressX;
    private Color _trackColor = new(90, 90, 100);
    private Color _fillColor = new(66, 135, 245);
    private Color _thumbColor = Color.White;
    private Color _thumbBorderColor = new(66, 135, 245);
    private float _thumbBorderWidth = 2f;
    private Color _focusRingColor = new(66, 135, 245);
    private Color _hoverFillColor = new(66, 135, 245, 120);

    public double Minimum { get => _min; set { if (_min == value) return; _min = value; Value = _value; RangeChanged(); } }
    public double Maximum { get => _max; set { if (_max == value) return; _max = value; Value = _value; RangeChanged(); } }
    public double Step { get => _step; set { if (_step == value) return; _step = value; RangeChanged(); } }

    public double Value
    {
        get => _value;
        set
        {
            double clamped = Clamp(value);
            if (clamped == _value) return;
            _value = clamped;
            MarkPaintDirty();
            RangeChanged();
        }
    }

    // A reader is told the value on a schedule, not every frame of a drag or a playback
    // (AccessibilityProperties.RangeValue).
    private void RangeChanged() => NotifyAccessibilityPropertyChanged(AccessibilityProperties.RangeValue);

    public Action<double>? OnChanged { get; set; }

    /// <summary>
    /// The value under the pointer as it moves across the track, and null when it leaves.
    /// Hovering is not changing: a video scrubber previews the frame you are pointing at
    /// before you commit to seeking there, and a volume slider could show the level the
    /// same way.
    /// </summary>
    public Action<double?>? OnHoverValue { get; set; }

    /// <summary>
    /// Values inside the range where the track is cut into pieces, with
    /// <see cref="SegmentGap"/> between them — a video scrubber divided by its chapter
    /// marks. Null or empty is one continuous track, which is what a slider has always
    /// been. Values outside the range, and duplicates, are ignored.
    /// </summary>
    public IReadOnlyList<double>? Segments
    {
        get => _segments;
        set { _segments = value; MarkPaintDirty(); }
    }
    private IReadOnlyList<double>? _segments;

    /// <summary>The gap drawn between segments.</summary>
    public float SegmentGap { get; set; } = 2f;

    /// <summary>
    /// Whether the track fills to the pointer as it crosses, in a paler colour than the
    /// played part — how a video scrubber says "release here and this is where you land".
    /// Off by default: on an ordinary slider it would read as a second value.
    /// </summary>
    public bool ShowHoverFill { get; set; }

    /// <summary>Where the pointer is, while it is over the track.</summary>
    private double? _hoverValue;

    public float TrackHeight { get; set; } = 4f;
    public float ThumbRadius { get; set; } = 8f;

    public SliderElement()
    {
        IsFocusable = true;
        ExtendsHitArea = true;
        ShowsFocusVisual = false;   // draws its own
        Inherited.Cursor = CursorType.Pointer;
        // Each handler is static and finds its slider as the event's current target: one delegate
        // for every slider, not one a slider. Twelve handlers that each held their slider cost
        // 2,200 B a slider; the four touch added (pans and a cancel) made 640 B of that, and a
        // settings screen of 25 sliders and steppers allocated 6 % more to mount (the perf suite's
        // controls/gallery mount, plan 20 phase 3).
        OnOwn<PointerDownEvent>(static e => Of(e).HandlePointerDown(e));
        OnOwn<PointerMoveEvent>(static e => Of(e).HandlePointerMove(e));
        OnOwn<PointerLeaveEvent>(static e => Of(e).HandlePointerLeave());
        OnOwn<PointerUpEvent>(static e => Of(e).HandlePointerUp(e));
        OnOwn<PanAxisQuery>(static q => q.Axis ??= PanAxis.Horizontal);
        OnOwn<PanStartEvent>(static e => Of(e).HandlePanStart(e));
        OnOwn<PanUpdateEvent>(static e => Of(e).HandlePanUpdate(e));
        // Lifted or taken, the value reached stays.
        OnOwn<PanEndEvent>(static e => Of(e).EndDrag());
        // A press the system took ends as a release does: the value it reached stays.
        OnOwn<PointerCancelEvent>(static e => { if (e.IsPrimary) Of(e).EndDrag(); });
        OnOwn<FocusEvent>(static e => Of(e).SetFocused(true));
        OnOwn<BlurEvent>(static e => Of(e).SetFocused(false));
        OnOwn<KeyDownEvent>(static e => Of(e).HandleKeyDown(e));
    }

    /// <summary>The slider an own handler runs for: the event's current target.</summary>
    private static SliderElement Of(ElementEvent e) => (SliderElement)e.CurrentTarget;

    // The press captures the pointer, so a drag that wanders above or below the
    // track keeps moving the thumb, as sliders do everywhere; only the release ends it.
    private void HandlePointerDown(PointerDownEvent e)
    {
        // A second finger reaches the capture holder too (docs/design/POINTER-IDENTITY.md §2):
        // the thumb follows the first. The same in every handler below.
        if (e.Button != PointerEvent.LeftButton || !e.IsPrimary) return;
        // What the moves before the press were to show comes first.
        _follow?.Flush();
        // A finger is a horizontal pan here, not a capture (docs/design/GESTURES.md §2): a
        // vertical swipe that starts on the slider scrolls the page around it, a sideways one
        // drags the thumb (the Pan handlers below), and a tap sets the value (the release).
        if (e.PointerType == PointerType.Touch)
        {
            // The focus waits too: the window moves it at the tap, and the drag takes it (PanStart).
            _touchPressX = e.LocalPosition.X;
            return;
        }
        e.CapturePointer();
        _dragging = true;
        Focus();
        ApplyUserValue(ValueFromLocalX(e.LocalPosition.X));
    }

    private void HandlePointerMove(PointerMoveEvent e)
    {
        if (!e.IsPrimary) return;
        // Recorded, and applied once per frame that may be drawn (FollowPointer): a drag's
        // OnChanged and the hover's OnHoverValue rebuild their owner, a video player for the
        // scrubber's preview, and a 1,000 Hz mouse rebuilt it about sixteen times a frame
        // drawn. A hover nothing shows or hears needs no frame at all.
        _pointerAt = ValueFromLocalX(e.LocalPosition.X);
        if (_dragging || OnHoverValue is not null || ShowHoverFill)
            (_follow ??= new PointerFollow(FollowPointer)).Request(this);
        else
            SetHover(_pointerAt);
    }

    private void HandlePointerLeave()
    {
        // A drag's value still lands; a hover the next frame was to show goes with the pointer.
        if (_dragging) _follow?.Flush();
        else _follow?.Cancel();
        SetHover(null);
        OnHoverValue?.Invoke(null);
    }

    private void HandlePointerUp(PointerUpEvent e)
    {
        if (!e.IsPrimary) return;
        // A finger's tap: the value under it. One that slid past the slop did something else.
        if (e.PointerType == PointerType.Touch && !_dragging)
        {
            float x = e.LocalPosition.X;
            if (Math.Abs(x - _touchPressX) <= PointerState.TouchSlop) ApplyUserValue(ValueFromLocalX(x));
            return;
        }
        // The drag ends exactly where the pointer did, whether or not a frame came between.
        EndDrag();
    }

    private void HandlePanStart(PanStartEvent e)
    {
        // A sideways drag is the slider's, not a scroll: it takes the focus, as a mouse's press does.
        Focus();
        _dragging = true;
        ApplyUserValue(ValueFromLocalX(e.LocalPosition.X));
    }

    private void HandlePanUpdate(PanUpdateEvent e)
    {
        _pointerAt = ValueFromLocalX(e.LocalPosition.X);
        (_follow ??= new PointerFollow(FollowPointer)).Request(this);
    }

    private void EndDrag()
    {
        _follow?.Flush();
        _dragging = false;
    }

    private void SetFocused(bool focused)
    {
        _focused = focused;
        MarkPaintDirty();
    }

    private void HandleKeyDown(KeyDownEvent e)
    {
        if (!_focused) return;
        // On a D-pad (ArrowKeysMoveFocus) Up and Down leave the slider, which is horizontal, as
        // Android's SeekBar does: the focus moves on. docs/design/DPAD-FOCUS.md §4.
        if (e.Key is KeyCode.Up or KeyCode.Down && FocusManager is { ArrowKeysMoveFocus: true }) return;
        _follow?.Flush();
        switch (e.Key)
        {
            case KeyCode.Left or KeyCode.Down: ApplyUserValue(_value - _step); break;
            case KeyCode.Right or KeyCode.Up: ApplyUserValue(_value + _step); break;
            case KeyCode.Home: ApplyUserValue(_min); break;
            case KeyCode.End: ApplyUserValue(_max); break;
            default: return;
        }
        // Used: nothing else acts on it, and on a D-pad the focus stays (it used to be left unmarked,
        // so the player's own check for a slider target was what kept its seek off it).
        e.Handled = true;
    }

    public static SliderElement New(double value = 0, double min = 0, double max = 100, [OriginFile] string? file = null, [OriginLine] int line = 0) =>
        new SliderElement { _min = min, _max = max, _value = Math.Clamp(value, min, max) }
            .WithOrigin(file, line);

    protected internal override void ApplyTheme(Theme theme)
    {
        var st = theme.Get<SliderTheme>();
        _fillColor = st.FillColor ?? theme.Primary;
        _focusRingColor = theme.FocusRing;
        _trackColor = st.TrackColor ?? theme.ControlBorder;
        _thumbColor = st.ThumbColor ?? Color.White;
        _thumbBorderColor = st.ThumbBorderColor ?? _fillColor;
        _thumbBorderWidth = st.ThumbBorderWidth;
        // Paler than the played part by default, so "where you would land" never reads as
        // "where you are".
        _hoverFillColor = st.HoverFillColor ?? new Color(_fillColor.R, _fillColor.G, _fillColor.B, 120);
    }

    /// <summary>The pointer's latest place on the track, as a value, applied once per frame.</summary>
    private double _pointerAt;
    private PointerFollow? _follow;

    private void FollowPointer()
    {
        double at = _pointerAt;
        if (_dragging) ApplyUserValue(at);
        SetHover(at);
        // Reported while dragging too: the thumb is under the pointer either way, and
        // a preview that vanished the moment you pressed would be the wrong way round.
        OnHoverValue?.Invoke(at);
    }

    private void SetHover(double? at)
    {
        if (_hoverValue == at) return;
        _hoverValue = at;
        if (ShowHoverFill) MarkPaintDirty();
    }

    private double Clamp(double v)
    {
        v = Math.Clamp(v, _min, _max);
        if (_step > 0)
            v = Math.Clamp(_min + Math.Round((v - _min) / _step) * _step, _min, _max);
        return v;
    }

    private double ValueFromLocalX(float localX)
    {
        float trackWidth = Layout.AbsoluteContentBox.Width - 2 * ThumbRadius;
        double t = trackWidth > 0 ? Math.Clamp((localX - ThumbRadius) / trackWidth, 0, 1) : 0;
        return _min + t * (_max - _min);
    }

    // A user gesture (drag/keyboard/AT) both sets the value and fires the change.
    private void ApplyUserValue(double v)
    {
        double before = _value;
        Value = v;
        if (_value != before) OnChanged?.Invoke(_value);
    }

    internal override Size MeasureContent(float availableWidth, float availableHeight, IMeasureContext ctx) =>
        new(160f, Math.Max(20f, ThumbRadius * 2));

    /// <summary>
    /// The box, the track and the thumb with its focus ring, which reach past the track's ends and
    /// can stand taller than the box: the square <c>ThumbRadius + 4</c> around the thumb's centre
    /// (the ring sits 3 out and is stroked inside that, plus a pixel of antialiasing), at the
    /// value's place, focused or not. Everything <see cref="Render"/> draws lies inside. Without
    /// it a faded panel holding a slider (a video player's bar) was drawn through a window-sized
    /// layer (plan 17, round 17).
    /// </summary>
    public override Rect? PaintBounds(IRenderContext ctx)
    {
        var box = Layout.AbsoluteContentBox;
        float cy = box.Y + box.Height / 2;
        float trackWidth = box.Width - 2 * ThumbRadius;
        var bounds = Layout.AbsoluteBorderBox;
        if (trackWidth > 0)
            bounds = bounds.Union(new Rect(box.X + ThumbRadius, cy - TrackHeight / 2, trackWidth, TrackHeight));
        float reach = ThumbRadius + 4f;
        float thumbX = ThumbX(box);
        return bounds.Union(new Rect(thumbX - reach, cy - reach, reach * 2, reach * 2));
    }

    /// <summary>The thumb's centre: along the track by the value, which is clamped to the range.</summary>
    private protected float ThumbX(in Rect box)
    {
        double range = _max - _min;
        float t = range > 0 ? (float)((_value - _min) / range) : 0f;
        return box.X + ThumbRadius + (box.Width - 2 * ThumbRadius) * t;
    }

    /// <summary>The track and the thumb are drawn from the value and keep nothing. Not a
    /// subclass: its <see cref="Render"/> may do more.</summary>
    internal override bool RenderOnlyPaints => GetType() == typeof(SliderElement);

    public override void Render(IRenderContext ctx)
    {
        var box = Layout.AbsoluteContentBox;
        float cy = box.Y + box.Height / 2;
        float trackLeft = box.X + ThumbRadius;
        float trackWidth = box.Width - 2 * ThumbRadius;
        double range = _max - _min;
        float t = range > 0 ? (float)((_value - _min) / range) : 0f;

        float hoverT = ShowHoverFill && _hoverValue is { } hover && range > 0
            ? (float)Math.Clamp((hover - _min) / range, 0, 1)
            : 0f;

        // One piece per segment, so a chapter is a thing you can see and aim at. Each is
        // drawn as its own little track, filled by however much of it is behind the thumb
        // (and, while pointed at, by however much is behind the pointer).
        float top = cy - TrackHeight / 2;
        var radius = new CornerRadius(TrackHeight / 2);
        if (range <= 0 || trackWidth <= 0 || _segments is not { Count: > 0 } segments)
        {
            DrawPiece(0f, 1f);
        }
        else
        {
            // The track as fractions of its width: one piece per segment with the gap taken out
            // of each piece's right-hand end. Worked out here every frame, as it always was, but
            // in a span: a LINQ chain and an iterator per frame were most of what a steady
            // repaint allocated on a screen with sliders, and a video's scrubber repaints with
            // every frame it plays.
            Span<float> cuts = segments.Count <= 256 ? stackalloc float[segments.Count] : new float[segments.Count];
            int count = 0;
            for (int i = 0; i < segments.Count; i++)
            {
                double v = segments[i];
                if (v > _min && v < _max) cuts[count++] = (float)((v - _min) / range);
            }
            cuts = cuts[..count];
            cuts.Sort();

            float gap = Math.Min(SegmentGap / trackWidth, 0.02f);
            float start = 0f;
            for (int i = 0; i < cuts.Length; i++)
            {
                float cut = cuts[i];
                if (i > 0 && cut.Equals(cuts[i - 1])) continue;   // duplicates are one cut
                if (cut - start > gap) DrawPiece(start, cut - gap);
                start = cut;
            }
            if (start < 1f) DrawPiece(start, 1f);
        }

        void DrawPiece(float from, float to)
        {
            float x = trackLeft + trackWidth * from;
            float width = trackWidth * (to - from);
            if (width <= 0) return;

            ctx.DrawRoundedRect(new Rect(x, top, width, TrackHeight), radius, _trackColor, Color.Transparent, default);

            float hoverPart = Math.Clamp((hoverT - from) / (to - from), 0f, 1f);
            if (hoverPart > 0)
                ctx.DrawRoundedRect(new Rect(x, top, width * hoverPart, TrackHeight), radius,
                    _hoverFillColor, Color.Transparent, default);

            float playedPart = Math.Clamp((t - from) / (to - from), 0f, 1f);
            if (playedPart > 0)
                ctx.DrawRoundedRect(new Rect(x, top, width * playedPart, TrackHeight), radius,
                    _fillColor, Color.Transparent, default);
        }

        DrawThumb(ctx, trackLeft + trackWidth * t, cy, ThumbRadius, _thumbColor, _thumbBorderColor, _thumbBorderWidth,
            _focused ? _focusRingColor : null);
    }

    /// <summary>A thumb with its middle at <paramref name="x"/>, <paramref name="y"/>, and round it the ring of
    /// the focus where it has one. It reaches 4 past <paramref name="radius"/> (<see cref="PaintBounds"/>).</summary>
    internal static void DrawThumb(IRenderContext ctx, float x, float y, float radius, Color fill, Color border, float borderWidth, Color? ring)
    {
        ctx.DrawRoundedRect(new Rect(x - radius, y - radius, radius * 2, radius * 2), new CornerRadius(radius),
            fill, border, new Thickness(borderWidth));
        if (ring is not { } color) return;
        float outer = radius + 3f;
        ctx.DrawRoundedRect(new Rect(x - outer, y - outer, outer * 2, outer * 2), new CornerRadius(outer),
            Color.Transparent, color, new Thickness(2f));
    }

    // ── IRangeValueElement ──
    double IRangeValueElement.Value => _value;
    double IRangeValueElement.Minimum => _min;
    double IRangeValueElement.Maximum => _max;
    double IRangeValueElement.SmallChange => _step;
    double IRangeValueElement.LargeChange => _step * 10;
    bool IRangeValueElement.IsReadOnly => false;
    void IRangeValueElement.SetAccessibleValue(double value)
    {
        _follow?.Flush();
        ApplyUserValue(value);
    }

    // Its measure reads ThumbRadius and nothing else it copies; the patch marks the layout
    // when that changes.
    private protected override bool PatchMarksOwnLayout => GetType() == typeof(SliderElement);

    internal override void PatchFrom(Element source)
    {
        base.PatchFrom(source);
        if (source is SliderElement s)
        {
            bool range = _min != s._min || _max != s._max || _step != s._step;
            _min = s._min;
            _max = s._max;
            _step = s._step;
            if (range) RangeChanged();
            TrackHeight = s.TrackHeight;
            if (ThumbRadius != s.ThumbRadius)
            {
                ThumbRadius = s.ThumbRadius;
                MarkLayoutDirty();
            }
            OnChanged = s.OnChanged;
            OnHoverValue = s.OnHoverValue;
            Segments = s.Segments;
            SegmentGap = s.SegmentGap;
            ShowHoverFill = s.ShowHoverFill;
            Value = s._value;
        }
    }
}
