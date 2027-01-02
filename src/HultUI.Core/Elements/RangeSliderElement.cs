using HultUI.Core.Accessibility;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Localization;
using HultUI.Core.Primitives;
using HultUI.Core.Rendering;
using HultUI.Core.Styling;

namespace HultUI.Core.Elements;

/// <summary>
/// A horizontal slider with two handles, for a range: a lowest and a highest price, the years from and to.
/// What lies between the handles is filled. Each is moved as a <see cref="SliderElement"/>'s: by dragging, a
/// press on the track, which brings the nearer one, or the keys. They stop at each other.
/// </summary>
/// <remarks>
/// <para><b>Keyboard.</b> Each handle is a Tab stop. The arrow keys move it by a <see cref="Step"/>, Home and
/// End as far as it goes. On a D-pad Left and Right move it, and Down and Up go to the other handle and out.</para>
/// <para><b>Handles on top of each other.</b> A press on both moves nothing until the pointer does: to the
/// left it takes the low one, to the right the high one, so they can always be parted.</para>
/// <para><b>Screen readers</b> meet two sliders in a group. Give the group a name, by
/// <see cref="Element.AccessibleName"/> or a <see cref="FieldElement"/>: "Price". The handles are "Minimum" and
/// "Maximum" unless <see cref="LowName"/> and <see cref="HighName"/> say otherwise.</para>
/// <para>Its colours are <see cref="SliderTheme"/>'s, so the two kinds of slider look alike.</para>
/// </remarks>
public sealed class RangeSliderElement : Element
{
    private const KeyModifiers Chord = KeyModifiers.Ctrl | KeyModifiers.Alt | KeyModifiers.Super;

    // The handles' room: as wide as the track less the two halves of a thumb at its ends, and the width of a
    // thumb more, so that a handle placed a part of the way along has its middle that far along the track.
    private readonly BoxElement _rail = new() { IsHitTestVisible = false };
    private readonly Handle _lowHandle, _highHandle;

    private double _low;
    private double _high = 100;
    private double _min;
    private double _max = 100;
    private double _step = 1;
    private double _gap;
    private string? _lowName, _highName;
    private float _trackHeight = 4f;
    private float _thumbRadius = 8f;

    private bool _dragging;
    private float _pressX, _pointerX;
    /// <summary>The handle the pointer drags; null while a press on both waits for which way it goes.</summary>
    private Handle? _held;
    /// <summary>The one drawn over the other.</summary>
    private Handle _top;
    private PointerFollow? _follow;

    private Color _trackColor = new(90, 90, 100);
    private Color _fillColor = new(66, 135, 245);
    private Color _thumbColor = Color.White;
    private Color _thumbBorderColor = new(66, 135, 245);
    private float _thumbBorderWidth = 2f;
    private Color _focusRingColor = new(66, 135, 245);

    public RangeSliderElement()
    {
        Role = AccessibilityRole.Group;
        ExtendsHitArea = true;
        Inherited.Cursor = CursorType.Pointer;

        _rail.Position.Type = PositionType.Absolute;
        _rail.Box.Width = _rail.Box.Height = Dimension.Percent(100);
        _rail.AddChild(_lowHandle = new Handle(this, high: false));
        _rail.AddChild(_highHandle = new Handle(this, high: true));
        _top = _highHandle;
        AddChild(_rail);
        SizeHandles();
        PlaceHandles();

        OnOwn<PointerDownEvent>(static e => Of(e).HandlePointerDown(e));
        OnOwn<PointerMoveEvent>(static e => Of(e).HandlePointerMove(e));
        OnOwn<PointerUpEvent>(static e => Of(e).HandlePointerUp(e));
        OnOwn<PointerCancelEvent>(static e => { if (e.IsPrimary) Of(e).EndDrag(); });
        OnOwn<PanAxisQuery>(static q => q.Axis ??= PanAxis.Horizontal);
        OnOwn<PanStartEvent>(static e => Of(e).HandlePanStart(e));
        OnOwn<PanUpdateEvent>(static e => Of(e).FollowTo(e.LocalPosition.X));
        OnOwn<PanEndEvent>(static e => Of(e).EndDrag());
    }

    private static RangeSliderElement Of(ElementEvent e) => (RangeSliderElement)e.CurrentTarget;

    public static RangeSliderElement New(double low, double high, double min = 0, double max = 100,
        [OriginFile] string? file = null, [OriginLine] int line = 0)
    {
        var element = new RangeSliderElement { _min = min, _max = max };
        element.SetValue(low, high);
        element.PlaceHandles();
        return element.WithOrigin(file, line);
    }

    // ──── The range and the values ────

    public double Minimum { get => _min; set { if (_min == value) return; _min = value; RangeChanged(); } }
    public double Maximum { get => _max; set { if (_max == value) return; _max = value; RangeChanged(); } }

    /// <summary>What the values are whole numbers of, counted from <see cref="Minimum"/>, and what an arrow key
    /// moves a handle by. 0 for any value.</summary>
    public double Step { get => _step; set { if (_step == value) return; _step = value; RangeChanged(); } }

    /// <summary>How near the handles come to each other: a range of a week at least. 0, the default, lets them
    /// meet. It holds the user's moves; values set from code stand.</summary>
    public double MinimumGap { get => _gap; set { if (_gap == value) return; _gap = value; RangeChanged(); } }

    /// <summary>The value of the left handle.</summary>
    public double Low => _low;

    /// <summary>The value of the right handle.</summary>
    public double High => _high;

    /// <summary>Sets both values, within the range and by the step, in order whichever way they are given.
    /// It does not raise <see cref="OnChanged"/>.</summary>
    public void SetValue(double low, double high)
    {
        if (low > high) (low, high) = (high, low);
        low = Snap(low);
        high = Snap(high);
        if (low == _low && high == _high) return;
        bool lowMoved = low != _low, highMoved = high != _high;
        _low = low;
        _high = high;
        PlaceHandles();
        // A reader hears the values on a schedule, not every frame of a drag (AccessibilityProperties.RangeValue).
        if (lowMoved) _lowHandle.ValueChanged();
        if (highMoved) _highHandle.ValueChanged();
    }

    /// <summary>Runs with the low and the high value as the user moves a handle, at most once a frame while
    /// dragging.</summary>
    public Action<double, double>? OnChanged { get; set; }

    /// <summary>What a screen reader calls the left handle, in place of "Minimum": "Earliest".</summary>
    public string? LowName { get => _lowName; set { if (_lowName == value) return; _lowName = value; _lowHandle.NameChanged(); } }

    /// <summary>What a screen reader calls the right handle, in place of "Maximum": "Latest".</summary>
    public string? HighName { get => _highName; set { if (_highName == value) return; _highName = value; _highHandle.NameChanged(); } }

    public float TrackHeight { get => _trackHeight; set { if (_trackHeight == value) return; _trackHeight = value; MarkPaintDirty(); } }

    public float ThumbRadius
    {
        get => _thumbRadius;
        set
        {
            if (_thumbRadius == value) return;
            _thumbRadius = value;
            SizeHandles();
            MarkLayoutDirty();
        }
    }

    private void RangeChanged()
    {
        SetValue(_low, _high);
        PlaceHandles();
        _lowHandle.ValueChanged();
        _highHandle.ValueChanged();
    }

    private double Snap(double v)
    {
        v = Math.Max(_min, Math.Min(v, _max));
        return _step > 0 ? Math.Min(_min + Math.Round((v - _min) / _step) * _step, _max) : v;
    }

    /// <summary>How far to the right the low handle goes: a whole number of steps, the gap from the high one.
    /// Where code has put them nearer, as far as it is.</summary>
    private double LowLimit
    {
        get
        {
            double limit = _high - _gap;
            if (_step > 0 && _gap > 0) limit = _min + Math.Floor((limit - _min) / _step + 1e-9) * _step;
            return Math.Max(_low, limit);
        }
    }

    /// <summary>How far to the left the high handle goes.</summary>
    private double HighLimit
    {
        get
        {
            double limit = _low + _gap;
            if (_step > 0 && _gap > 0) limit = _min + Math.Ceiling((limit - _min) / _step - 1e-9) * _step;
            return Math.Min(_high, limit);
        }
    }

    /// <summary>What a user's drag, a key or a screen reader does.</summary>
    private void Move(Handle handle, double to)
    {
        double low = _low, high = _high;
        if (handle == _lowHandle) SetValue(Math.Min(Snap(to), LowLimit), _high);
        else SetValue(_low, Math.Max(Snap(to), HighLimit));
        if (_low != low || _high != high) OnChanged?.Invoke(_low, _high);
    }

    // ──── The pointer ────

    private float TrackWidth => Layout.AbsoluteContentBox.Width - 2 * _thumbRadius;

    private double Part(double value) => _max > _min ? (value - _min) / (_max - _min) : 0;

    /// <summary>A thumb's middle, from the left edge of the content.</summary>
    private float XOf(double value) => _thumbRadius + TrackWidth * (float)Part(value);

    private double ValueAt(float x) =>
        TrackWidth is > 0 and var width ? _min + Math.Clamp((x - _thumbRadius) / width, 0, 1) * (_max - _min) : _min;

    /// <summary>The handle a press at <paramref name="x"/> takes, or null on both, where it is the way the
    /// pointer goes that says.</summary>
    private Handle? HandleAt(float x) =>
        Math.Abs(x - XOf(_low)) <= _thumbRadius && Math.Abs(x - XOf(_high)) <= _thumbRadius ? null : Nearer(x);

    private Handle Nearer(float x)
    {
        float toLow = Math.Abs(x - XOf(_low)), toHigh = Math.Abs(x - XOf(_high));
        if (toLow != toHigh) return toLow < toHigh ? _lowHandle : _highHandle;
        return x > XOf(_high) ? _highHandle : _lowHandle;   // one on the other: the one that can come
    }

    // As a slider: the mouse holds it from the press to the release, and a finger drags it sideways or taps.
    private void HandlePointerDown(PointerDownEvent e)
    {
        if (e.Button != PointerEvent.LeftButton || !e.IsPrimary) return;
        _pressX = e.LocalPosition.X;
        if (e.PointerType == PointerType.Touch) return;
        e.CapturePointer();
        _dragging = true;
        Take(HandleAt(_pressX), _pressX);
    }

    private void Take(Handle? handle, float x)
    {
        _held = handle;
        (handle ?? Nearer(x)).Focus();
        if (handle is not null) Move(handle, ValueAt(x));
    }

    private void HandlePointerMove(PointerMoveEvent e)
    {
        if (e.IsPrimary && _dragging) FollowTo(e.LocalPosition.X);
    }

    private void HandlePointerUp(PointerUpEvent e)
    {
        if (!e.IsPrimary) return;
        if (e.PointerType == PointerType.Touch && !_dragging)
        {
            float x = e.LocalPosition.X;
            if (Math.Abs(x - _pressX) <= PointerState.TouchSlop) Take(HandleAt(x), x);
            _held = null;
            return;
        }
        EndDrag();
    }

    private void HandlePanStart(PanStartEvent e)
    {
        _dragging = true;
        float x = e.LocalPosition.X;
        Take(HandleAt(_pressX) ?? Toward(x), x);
    }

    private Handle Toward(float x) => x < _pressX ? _lowHandle : _highHandle;

    private void FollowTo(float x)
    {
        _pointerX = x;
        (_follow ??= new PointerFollow(FollowPointer)).Request(this);
    }

    private void FollowPointer()
    {
        if (!_dragging) return;
        if (_held is null)
        {
            if (Math.Abs(_pointerX - _pressX) < 1f) return;
            _held = Toward(_pointerX);
            _held.Focus();
        }
        Move(_held, ValueAt(_pointerX));
    }

    private void EndDrag()
    {
        _follow?.Flush();
        _dragging = false;
        _held = null;
    }

    // ──── The keyboard ────

    private void OnHandleKey(Handle handle, KeyDownEvent e)
    {
        if ((e.Modifiers & Chord) != 0) return;
        bool high = handle == _highHandle;
        double at = high ? _high : _low;
        if (e.Key is KeyCode.Up or KeyCode.Down && FocusManager is { ArrowKeysMoveFocus: true })
        {
            // Like two sliders one above the other (docs/design/DPAD-FOCUS.md §4).
            if (e.Key == KeyCode.Down == high) return;
            (high ? _lowHandle : _highHandle).Focus();
            e.Handled = true;
            return;
        }
        double? to = e.Key switch
        {
            KeyCode.Left or KeyCode.Down => at - _step,
            KeyCode.Right or KeyCode.Up => at + _step,
            KeyCode.Home => _min,
            KeyCode.End => _max,
            _ => null,
        };
        if (to is not { } value) return;
        _follow?.Flush();
        e.Handled = true;
        Move(handle, value);
    }

    internal override Element? LabelTakesFocus => _lowHandle.LabelTakesFocus;

    private void FocusChanged(Handle handle)
    {
        if (handle.IsFocused) _top = handle;
        MarkPaintDirty();
    }

    // ──── Layout, theme and drawing ────

    private void SizeHandles()
    {
        _rail.Box.Padding = new Thickness(0, 2 * _thumbRadius, 0, 0);
        _lowHandle.Box.Width = _highHandle.Box.Width = _thumbRadius * 2;
        PlaceHandles();
    }

    /// <summary>A handle is where its thumb is drawn, for what a reader shows and a tooltip or a test aims at.</summary>
    private void PlaceHandles()
    {
        _lowHandle.Position.Left = Dimension.Percent(100 * (float)Part(_low));
        _highHandle.Position.Left = Dimension.Percent(100 * (float)Part(_high));
        _lowHandle.MarkLayoutDirty();
        _highHandle.MarkLayoutDirty();
        MarkPaintDirty();
    }

    internal override Size MeasureContent(float availableWidth, float availableHeight, IMeasureContext ctx) =>
        new(160f, Math.Max(20f, _thumbRadius * 2));

    protected internal override void ApplyTheme(Theme theme)
    {
        var st = theme.Slider;
        _fillColor = st.FillColor ?? theme.Primary;
        _focusRingColor = theme.FocusRing;
        _trackColor = st.TrackColor ?? theme.ControlBorder;
        _thumbColor = st.ThumbColor ?? Color.White;
        _thumbBorderColor = st.ThumbBorderColor ?? _fillColor;
        _thumbBorderWidth = st.ThumbBorderWidth;
    }

    /// <summary>The box, the track and both thumbs with the ring of the focus (<see cref="SliderElement.PaintBounds"/>).</summary>
    public override Rect? PaintBounds(IRenderContext ctx)
    {
        var box = Layout.AbsoluteContentBox;
        float cy = box.Y + box.Height / 2, reach = _thumbRadius + 4f;
        float left = box.X + XOf(_low) - reach, right = box.X + XOf(_high) + reach;
        var bounds = Layout.AbsoluteBorderBox;
        if (TrackWidth is > 0 and var width)
            bounds = bounds.Union(new Rect(box.X + _thumbRadius, cy - _trackHeight / 2, width, _trackHeight));
        return bounds.Union(new Rect(left, cy - reach, right - left, reach * 2));
    }

    public override void Render(IRenderContext ctx)
    {
        var box = Layout.AbsoluteContentBox;
        float cy = box.Y + box.Height / 2, top = cy - _trackHeight / 2;
        float low = box.X + XOf(_low), high = box.X + XOf(_high);
        var radius = new CornerRadius(_trackHeight / 2);
        if (TrackWidth is > 0 and var width)
            ctx.DrawRoundedRect(new Rect(box.X + _thumbRadius, top, width, _trackHeight), radius, _trackColor, Color.Transparent, default);
        if (high > low)
            ctx.DrawRoundedRect(new Rect(low, top, high - low, _trackHeight), radius, _fillColor, Color.Transparent, default);
        Draw(_top == _lowHandle ? _highHandle : _lowHandle);
        Draw(_top);

        void Draw(Handle handle) => SliderElement.DrawThumb(ctx, handle == _lowHandle ? low : high, cy, _thumbRadius,
            _thumbColor, _thumbBorderColor, _thumbBorderWidth, handle.IsFocused ? _focusRingColor : null);
    }

    internal override bool ManagesOwnChildren => true;

    // What is measured is the thumb's radius, whose setter marks the layout.
    private protected override bool PatchMarksOwnLayout => true;

    internal override void PatchFrom(Element source)
    {
        base.PatchFrom(source);
        if (source is not RangeSliderElement s || ReferenceEquals(s, this)) return;
        bool range = _min != s._min || _max != s._max || _step != s._step || _gap != s._gap;
        _min = s._min;
        _max = s._max;
        _step = s._step;
        _gap = s._gap;
        OnChanged = s.OnChanged;
        LowName = s._lowName;
        HighName = s._highName;
        TrackHeight = s._trackHeight;
        ThumbRadius = s._thumbRadius;
        SetValue(s._low, s._high);
        if (range) RangeChanged();
    }

    /// <summary>One handle: a slider to the keyboard and to a screen reader. The pointer is the whole
    /// control's, which draws it too.</summary>
    private sealed class Handle : Element, IRangeValueElement
    {
        private readonly RangeSliderElement _slider;
        private readonly bool _high;

        public Handle(RangeSliderElement slider, bool high)
        {
            _slider = slider;
            _high = high;
            IsFocusable = true;
            ShowsFocusVisual = false;
            IsHitTestVisible = false;
            Role = AccessibilityRole.Slider;
            Position.Type = PositionType.Absolute;
            Box.Height = Dimension.Percent(100);
            OnOwn<FocusEvent>(static e => ((Handle)e.CurrentTarget).FocusChanged());
            OnOwn<BlurEvent>(static e => ((Handle)e.CurrentTarget).FocusChanged());
            OnOwn<KeyDownEvent>(static e => ((Handle)e.CurrentTarget).KeyPressed(e));
        }

        private void FocusChanged() => _slider.FocusChanged(this);
        private void KeyPressed(KeyDownEvent e) => _slider.OnHandleKey(this, e);

        internal override string? DefaultAccessibleName =>
            _high ? _slider._highName ?? HultUIStrings.Current.RangeHigh : _slider._lowName ?? HultUIStrings.Current.RangeLow;

        public void NameChanged() => NotifyAccessibilityPropertyChanged(AccessibilityProperties.Name);
        public void ValueChanged() => NotifyAccessibilityPropertyChanged(AccessibilityProperties.RangeValue);

        // How far it goes now, as WAI-ARIA has a slider with several thumbs say.
        double IRangeValueElement.Value => _high ? _slider._high : _slider._low;
        double IRangeValueElement.Minimum => _high ? _slider.HighLimit : _slider._min;
        double IRangeValueElement.Maximum => _high ? _slider._max : _slider.LowLimit;
        double IRangeValueElement.SmallChange => _slider._step;
        double IRangeValueElement.LargeChange => _slider._step * 10;
        bool IRangeValueElement.IsReadOnly => false;
        void IRangeValueElement.SetAccessibleValue(double value)
        {
            _slider._follow?.Flush();
            _slider.Move(this, value);
        }
    }
}
