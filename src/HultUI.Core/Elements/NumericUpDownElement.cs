using System.Globalization;
using HultUI.Core.Accessibility;
using HultUI.Core.Animation;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Rendering;
using HultUI.Core.Styling;

namespace HultUI.Core.Elements;

/// <summary>
/// A number field with step buttons: the value on the left, an up/down strip on the
/// right. Up/Down and the wheel step by <see cref="Step"/>, PageUp/PageDown by
/// <see cref="LargeStep"/>, Home/End go to the bounds, a held button repeats, and typing
/// replaces the value on Enter (or blur) after parsing. The range is enforced here, so
/// callers stop clamping at every site.
/// </summary>
/// <remarks>
/// One self-drawing element rather than a row of a text box and two buttons, for the
/// reasons the pickers are: one focus, one hit target, one accessible node with a
/// range value, and no internal children for a rebuild to reconcile.
/// </remarks>
public class NumericUpDownElement : Element, IRangeValueElement
{
    private double _value;
    private double _min;
    private double _max = 100;
    private double _step = 1;
    private bool _focused;
    private string? _typed;          // the text being edited; null when showing the value
    private int _held;               // +1 up, -1 down, 0 none
    private int _tapStep;            // a finger's press on a button: the step its tap or hold makes; 0 none
    private TweenHandle _repeat;
    private int _repeatDone;

    private DropdownTheme _boxTheme = new();
    private NumericUpDownTheme _theme = new();
    private Color _chevronColor = new(100, 116, 139);
    private Color _pressedBackground = new(241, 245, 249);
    private Color _focusRingColor = new(59, 130, 246, 180);
    private float _textWidth = 48f;

    public NumericUpDownElement()
    {
        IsFocusable = true;
        ShowsFocusVisual = false;   // draws its own
        Role = AccessibilityRole.SpinButton;
        Inherited.Cursor = CursorType.Pointer;
        // Each handler is static and finds its stepper as the event's current target: one delegate
        // for every stepper, not one a stepper. The cancel touch added was the ninth handler, which
        // doubled the handler array; with a delegate each, a stepper cost 2,192 B, against 1,784 B
        // before, and 25 of them were most of a settings screen's 6 % growth to mount (the perf
        // suite's controls/gallery mount, plan 20 phase 3).
        OnOwn<PointerDownEvent>(static e => Of(e).OnPointerDown(e));
        OnOwn<PointerUpEvent>(static e => Of(e).Release());
        OnOwn<PointerCancelEvent>(static e => Of(e).CancelPress());
        OnOwn<ClickEvent>(static e => Of(e).OnTap(e));
        OnOwn<PointerLeaveEvent>(static e => Of(e).Release());
        OnOwn<FocusEvent>(static e => Of(e).SetFocused(true));
        OnOwn<BlurEvent>(static e => Of(e).SetFocused(false));
        OnOwn<KeyDownEvent>(static e => Of(e).OnKeyDown(e));
        OnOwn<TextInputEvent>(static e => Of(e).OnTextInput(e));
        OnOwn<ScrollEvent>(static e => Of(e).OnScroll(e));
    }

    /// <summary>The stepper an own handler runs for: the event's current target.</summary>
    private static NumericUpDownElement Of(ElementEvent e) => (NumericUpDownElement)e.CurrentTarget;

    private void SetFocused(bool focused)
    {
        _focused = focused;
        if (!focused)
        {
            Commit();
            Release();
        }
        MarkPaintDirty();
    }

    public static NumericUpDownElement New(double value = 0, double min = 0, double max = 100, double step = 1,
        [OriginFile] string? file = null, [OriginLine] int line = 0)
    {
        var n = new NumericUpDownElement { _min = min, _max = max, _step = step };
        n._value = n.Clamp(value);
        return n.WithOrigin(file, line);
    }

    // ── Model ────────────────────────────────────────────────────────────

    /// <summary>The value, clamped to the range and snapped to <see cref="Step"/> from
    /// <see cref="Minimum"/>. Setting it from code does not raise <see cref="OnChanged"/>.</summary>
    public double Value
    {
        get => _value;
        set
        {
            var v = Clamp(value);
            if (_value == v) return;
            _value = v;
            _typed = null;
            MarkPaintDirty();
            NotifyAccessibilityPropertyChanged(AccessibilityProperties.Value);
        }
    }

    public double Minimum { get => _min; set { _min = value; Value = _value; MarkLayoutDirty(); RangeChanged(); } }
    public double Maximum { get => _max; set { _max = value; Value = _value; MarkLayoutDirty(); RangeChanged(); } }
    /// <summary>How far one press moves, and the grid values snap to. Zero disables snapping.</summary>
    public double Step { get => _step; set { _step = value; Value = _value; RangeChanged(); } }

    // Its value is told at once, as its text (AccessibilityProperties.Value); the range with it.
    private void RangeChanged() => NotifyAccessibilityPropertyChanged(AccessibilityProperties.RangeValue);
    /// <summary>How far PageUp/PageDown move; null is ten steps.</summary>
    public double? LargeStep { get; set; }

    /// <summary>
    /// How the number is written and read: with this culture's decimal separator and minus. The current
    /// culture, unless the app gives one. A point or a comma typed is the separator in every culture,
    /// since a keypad has only one of them. <see cref="Value"/> is a plain number either way.
    /// </summary>
    public CultureInfo Culture
    {
        get => _culture ?? CultureInfo.CurrentCulture;
        set { if (ReferenceEquals(_culture, value)) return; _culture = value; CultureChanged(); }
    }
    private CultureInfo? _culture;

    private void CultureChanged()
    {
        MarkLayoutDirty();
        NotifyAccessibilityPropertyChanged(AccessibilityProperties.Value);
    }

    /// <summary>How the value is written; null shows as many decimals as the step has, in
    /// <see cref="Culture"/>.</summary>
    public Func<double, string>? Formatter { get; set; }

    /// <summary>Runs when the user changes the value — buttons, keys, wheel or typing.
    /// Never raised by assigning <see cref="Value"/>.</summary>
    public Action<double>? OnChanged { get; set; }

    /// <summary>Fluent registration of <see cref="OnChanged"/>.</summary>
    public NumericUpDownElement Changed(Action<double> handler) { OnChanged = handler; return this; }

    /// <summary>The value can be read, and the user cannot change it, by its buttons, keys, the wheel,
    /// typing or a reader. The field keeps the focus and its place in Tab's order. As
    /// <see cref="TextInputElement.ReadOnly"/>.</summary>
    public bool ReadOnly { get => IsReadOnlyField; set => IsReadOnlyField = value; }

    private protected override void OnTakesEditsChanged()
    {
        RangeChanged();   // whose node says it too
        if (TakesEdits) return;
        CancelPress();
        Revert();
    }

    // Typed characters only arrive while the platform's text input is armed.
    protected internal override bool WantsTextInput => true;
    internal override bool TakesTypedText => !ReadOnly;

    /// <summary>Digits on a phone's keyboard; with the point and minus when the step has a
    /// fraction or the range goes below zero.</summary>
    internal override Platform.TextInputKind WantedInputKind =>
        _min >= 0 && _step == Math.Floor(_step) ? Platform.TextInputKind.Number : Platform.TextInputKind.Decimal;

    /// <summary>What the field shows: the text being typed, or the formatted value.</summary>
    public string DisplayText => _typed ?? FormatValue(_value);

    /// <summary>Whether a typed edit is pending (not yet committed by Enter or blur).</summary>
    public bool IsEditing => _typed is not null;

    private string FormatValue(double v)
    {
        if (Formatter is not null) return Formatter(v);

        // The field measures and draws its text on every frame it paints, so the default
        // format is kept for the value, step and culture it was last asked for. Otherwise each paint
        // formatted the value twice, each time into a new string with a new format string
        // ("F0"): ~120 bytes a frame per field. An app's Formatter is called every time, as
        // before, since it may read state of its own.
        var culture = Culture;
        if (_formatted is not null && v.Equals(_formattedValue) && _step.Equals(_formattedStep) && ReferenceEquals(culture, _formattedCulture))
            return _formatted;
        int decimals = 0;
        for (double s = _step; s > 0 && decimals < 6 && Math.Abs(s - Math.Round(s)) > 1e-9; s *= 10) decimals++;
        _formattedValue = v;
        _formattedStep = _step;
        _formattedCulture = culture;
        return _formatted = v.ToString("F" + decimals, culture);
    }

    private string? _formatted;
    private double _formattedValue;
    private double _formattedStep;
    private CultureInfo? _formattedCulture;

    private double Clamp(double v)
    {
        if (double.IsNaN(v)) v = _min;
        v = Math.Clamp(v, _min, _max);
        if (_step > 0 && !double.IsInfinity(_min))
            v = Math.Clamp(_min + Math.Round((v - _min) / _step) * _step, _min, _max);
        return v;
    }

    // A user gesture both sets the value and reports it.
    private void ApplyUserValue(double v)
    {
        double before = _value;
        Value = v;
        if (_value != before) OnChanged?.Invoke(_value);
    }

    private void StepBy(double delta) => ApplyUserValue((_typed is not null ? ParseTyped() ?? _value : _value) + delta);

    // In the field's culture, or with a point: an app's Formatter may have written the text the edit began with.
    private double? ParseTyped() =>
        _typed is not null && (double.TryParse(_typed, NumberStyles.Float, Culture, out var v)
            || double.TryParse(_typed, NumberStyles.Float, CultureInfo.InvariantCulture, out v)) ? v : null;

    /// <summary>Applies the typed text; an unparseable edit is dropped and the value stands.</summary>
    private void Commit()
    {
        if (_typed is null) return;
        var parsed = ParseTyped();
        _typed = null;
        if (parsed is { } v) ApplyUserValue(v);
        MarkPaintDirty();
    }

    private void Revert()
    {
        _typed = null;
        MarkPaintDirty();
    }

    // ── Input ────────────────────────────────────────────────────────────

    private int ButtonAt(Point local)
    {
        var content = Layout.AbsoluteContentBox;
        // 24 wide to the pointer, whatever is drawn. Not high: two buttons share the field's height, and
        // typing in it does the same.
        if (LocalFromStart(local.X) < content.Width - Math.Max(_theme.ButtonWidth, HitTester.MinTarget)) return 0;
        return local.Y < content.Height / 2 ? 1 : -1;
    }

    private void OnPointerDown(PointerDownEvent evt)
    {
        if (evt.Button != 0 || ReadOnly) return;
        FocusOnPress(evt);
        int button = ButtonAt(evt.LocalPosition);
        _tapStep = 0;
        if (button != 0)
        {
            _held = button;
            // A finger's press may be a scroll starting, which must leave the value alone, as
            // Android's does: its tap steps (OnTap), and held still it steps as the repeat's delay
            // ends, then repeats (StartRepeat). A scroll that takes the finger cancels the press,
            // and the wait with it (CancelPress). It stepped at the press, under every such scroll.
            if (evt.PointerType == PointerType.Touch) _tapStep = button;
            else
            {
                Commit();
                StepBy(button * _step);
            }
            StartRepeat();
        }
        MarkPaintDirty();
        evt.StopPropagation = true;
    }

    /// <summary>A finger's tap on a button, its press not held into the repeat: the step it waited with.</summary>
    private void OnTap(ClickEvent evt)
    {
        if (evt.PointerType != PointerType.Touch || _tapStep == 0) return;
        TakeTapStep();
    }

    private void TakeTapStep()
    {
        int step = _tapStep;
        _tapStep = 0;
        Commit();
        StepBy(step * _step);
    }

    private void Release()
    {
        if (_held == 0) return;
        _held = 0;
        _repeat.Cancel();
        MarkPaintDirty();
    }

    /// <summary>The system took the press (a scroll claimed the finger): no step, now or at a tap.</summary>
    private void CancelPress()
    {
        _tapStep = 0;
        Release();
    }

    // A held button repeats on a tween that plays the clock: after the initial delay its
    // value is the seconds held, and the steps due are counted off it — so a frame that
    // arrives late (or a headless test that pumps a whole second at once) fires every
    // step it covers rather than one. Virtual-time driven, like everything animated.
    private const float LongestHoldSeconds = 3600f;

    private void StartRepeat()
    {
        _repeat.Cancel();
        if (_theme.RepeatIntervalSeconds <= 0f) return;
        _repeatDone = 0;
        _repeat = Animate.Value(0f, LongestHoldSeconds, seconds =>
            {
                if (_held == 0 || !IsHosted) { _repeat.Cancel(); return; }
                // A finger held still past the delay is no scroll: the step its press waited with.
                if (_tapStep != 0) TakeTapStep();
                int due = (int)(seconds / _theme.RepeatIntervalSeconds);
                while (_repeatDone < due)
                {
                    _repeatDone++;
                    StepBy(_held * _step);
                }
            })
            .Delay(_theme.RepeatDelaySeconds)
            .Duration(LongestHoldSeconds)
            .Ease(Easing.Linear)
            .Essential()   // it counts time
            .Start();
    }

    /// <summary>Steps on the vertical wheel. Not while a page is being scrolled past it (see
    /// <see cref="ScrollEvent.IsFor"/>), and not on a sideways swipe, which has no DeltaY and
    /// used to read as "down".</summary>
    private void OnScroll(ScrollEvent evt)
    {
        if (ReadOnly || !evt.IsFor(this) || evt.RemainingDeltaY == 0) return;
        StepBy(evt.RemainingDeltaY > 0 ? _step : -_step);
        evt.Consume(this, movedX: false, movedY: true);
    }

    private void OnKeyDown(KeyDownEvent evt)
    {
        if (!_focused || ReadOnly) return;
        double large = LargeStep ?? _step * 10;
        switch (evt.Key)
        {
            case KeyCode.Up: StepBy(_step); break;
            case KeyCode.Down: StepBy(-_step); break;
            case KeyCode.PageUp: StepBy(large); break;
            case KeyCode.PageDown: StepBy(-large); break;
            case KeyCode.Home when !double.IsInfinity(_min): ApplyUserValue(_min); break;
            case KeyCode.End when !double.IsInfinity(_max): ApplyUserValue(_max); break;
            case KeyCode.Enter: Commit(); break;
            case KeyCode.Escape when _typed is not null: Revert(); break;
            case KeyCode.Backspace:
                _typed = WithoutLast(_typed ?? FormatValue(_value));
                MarkPaintDirty();
                break;
            default: return;
        }
        evt.StopPropagation = true;
    }

    private void OnTextInput(TextInputEvent evt)
    {
        if (!_focused || ReadOnly) return;
        var numbers = Culture.NumberFormat;
        foreach (var ch in evt.Text)
        {
            // Any script's digit, as the plain one .NET reads and writes, and what was typed for a
            // decimal separator or a minus as this culture writes it.
            string? typed = char.IsDigit(ch) ? ((char)('0' + CharUnicodeInfo.GetDecimalDigitValue(ch))).ToString()
                : ch is '.' or ',' || numbers.NumberDecimalSeparator.Contains(ch) ? numbers.NumberDecimalSeparator
                : ch is '-' or '\u2212' ? numbers.NegativeSign
                : null;
            if (typed is null) continue;
            // The first keystroke replaces the shown value rather than appending to it,
            // which is what a field that was not visibly in edit mode should do.
            _typed = (_typed ?? "") + typed;
        }
        MarkPaintDirty();
        evt.StopPropagation = true;
    }

    /// <summary>The text with its last character gone. A minus can be more than one: in Hebrew and Arabic
    /// a direction mark, which nobody sees, goes with it.</summary>
    private string WithoutLast(string text)
    {
        string minus = Culture.NumberFormat.NegativeSign;
        return text.EndsWith(minus, StringComparison.Ordinal) ? text[..^minus.Length] : text.Length > 0 ? text[..^1] : text;
    }

    // ── Theme / measure / render ─────────────────────────────────────────

    /// <summary>
    /// This field's own look for the box it borrows from the dropdown, laid over the theme's —
    /// see <see cref="DropdownStyle"/>. Compared by reference, so hand the same instance each build.
    /// </summary>
    public DropdownStyle? Style
    {
        get => _style;
        set
        {
            if (ReferenceEquals(_style, value)) return;
            _style = value;
            MarkStyleDirty();
        }
    }
    private DropdownStyle? _style;

    protected internal override void ApplyTheme(Theme theme)
    {
        var box = theme.Dropdown.Resolve(_style);
        var own = theme.NumericUpDown;
        // Laid out again only when what it measures with changed: a light/dark switch keeps every
        // size, and laid out each field of a settings screen again, and everything up to the root.
        bool resized = box.FontSize != _boxTheme.FontSize || box.Padding != _boxTheme.Padding
            || box.ChevronGap != _boxTheme.ChevronGap || own.ButtonWidth != _theme.ButtonWidth;
        _boxTheme = box;
        _theme = own;
        _chevronColor = _theme.ChevronColor ?? theme.Secondary;
        _pressedBackground = _theme.PressedBackground ?? theme.SurfaceVariant;
        _focusRingColor = theme.FocusRing;
        if (resized) MarkLayoutDirty();
    }

    internal override Size MeasureContent(float availableWidth, float availableHeight, IMeasureContext ctx)
    {
        var style = ResolvedInherited with { FontSize = _boxTheme.FontSize };
        var digit = ctx.MeasureText("0", style, float.MaxValue, 1);
        // Room for the widest value the range allows, so the field does not resize as
        // the number grows; an unbounded range gets eight digits.
        float widest = Math.Max(
            WidthOf(_min, ctx, style), WidthOf(_max, ctx, style));
        if (double.IsInfinity(_min) || double.IsInfinity(_max)) widest = Math.Max(widest, digit.Width * 8);
        _textWidth = Math.Max(widest, ctx.MeasureText(DisplayText, style, float.MaxValue, 1).Width);
        return new Size(
            _boxTheme.Padding.Left + _textWidth + _boxTheme.ChevronGap + _theme.ButtonWidth,
            _boxTheme.Padding.Top + digit.Height + _boxTheme.Padding.Bottom);
    }

    private float WidthOf(double v, IMeasureContext ctx, ResolvedInheritedStyle style) =>
        double.IsInfinity(v) ? 0f : ctx.MeasureText(FormatValue(v), style, float.MaxValue, 1).Width;

    // The value, in the theme's font, centred on the content box's height as Render places it.
    internal override float? MeasureBaseline(Size borderBox, IMeasureContext ctx)
    {
        var style = ResolvedInherited with { FontSize = _boxTheme.FontSize };
        float line = ctx.MeasureText(DisplayText, style, float.PositiveInfinity, 1).Height;
        return ContentTop + (ContentSizeOf(borderBox).Height - line) / 2
            + ctx.MeasureFirstBaseline(DisplayText, style, float.PositiveInfinity, 1);
    }

    /// <summary>
    /// The box, the value's ink and the step strip, grown by a pixel for antialiasing. The value
    /// is one line centred on the content box's height, so a field laid out shorter or narrower
    /// than it measures (or holding an edit longer than its range) draws it past the box, and the
    /// chevrons keep the font's size in a strip squeezed smaller than they are. Everything
    /// <see cref="Render"/> draws lies inside, focused, held or mid-edit: the focused border is
    /// drawn inside the box, and the keyboard focus ring is the window's, drawn after the tree.
    /// Null only when the context cannot tell where text inks. Without it a faded row of fields
    /// (Vesper's Multi-rename) was drawn through a layer the size of the whole clip (plan 17,
    /// round 18).
    /// </summary>
    public override Rect? PaintBounds(IRenderContext ctx)
    {
        var box = Layout.AbsoluteBorderBox;
        var content = Layout.AbsoluteContentBox;
        var strip = ButtonStrip(content);
        var style = ValueStyle;
        if (ctx.TextPaintBounds(DisplayText, ValueRect(ctx, content, style), style, TextOverflow.Clip, 1, null)
            is not Rect ink)
            return null;

        // The hairline (1 wide, centred on the strip's edge at the value, the box's height less a pixel each end), the
        // pressed halves, and both chevrons with half their stroke on every side.
        float w = ChevronWidth, h = w / 2f, reach = _theme.ChevronStrokeWidth / 2f;
        float half = content.Height / 2;
        float cx = strip.X + strip.Width / 2f;
        float upY = content.Y + half / 2f, downY = content.Y + half + half / 2f;
        var chevrons = new Rect(cx - w / 2f - reach, upY - h / 2f - reach, w + 2 * reach, downY - upY + h + 2 * reach);
        return box.Union(ink)
            .Union(new Rect(StripEdge(strip) - 1f, box.Y, 2f, box.Height))
            .Union(strip)
            .Union(chevrons)
            .Inflate(new Thickness(1f));
    }

    public override void Render(IRenderContext ctx)
    {
        var box = Layout.AbsoluteBorderBox;
        var radius = new CornerRadius(_boxTheme.CornerRadius);
        ctx.DrawRoundedRect(box, radius, _boxTheme.Background,
            _focused ? _focusRingColor : _boxTheme.BorderColor,
            new Thickness(_focused ? _boxTheme.FocusBorderWidth : _boxTheme.BorderWidth));

        var content = Layout.AbsoluteContentBox;
        var strip = ButtonStrip(content);

        var style = ValueStyle;
        ctx.DrawText(DisplayText, ValueRect(ctx, content, style), style, TextOverflow.Clip, 1);

        // The strip: a hairline off the text, an up half and a down half.
        float edge = StripEdge(strip);
        ctx.DrawLine(new Point(edge, box.Y + 1), new Point(edge, box.Bottom - 1), _boxTheme.BorderColor, 1f);
        float half = content.Height / 2;
        var up = strip with { Height = half };
        var down = up.Translate(0, half);
        if (_held > 0) ctx.DrawRect(up, _pressedBackground);
        if (_held < 0) ctx.DrawRect(down, _pressedBackground);
        DrawChevron(ctx, up, pointsUp: true);
        DrawChevron(ctx, down, pointsUp: false);
    }

    /// <summary>Where the two buttons are: at the field's end, the left one from right to left.</summary>
    private Rect ButtonStrip(in Rect content) =>
        FromStart(content, new Rect(content.Right - _theme.ButtonWidth, content.Y, _theme.ButtonWidth, content.Height));

    private float StripEdge(in Rect strip) => IsRightToLeft ? strip.Right : strip.X;

    private ResolvedInheritedStyle ValueStyle =>
        ResolvedInherited with { FontSize = _boxTheme.FontSize, TextColor = _boxTheme.TextColor };

    // Value (or the edit in progress), from the side a line starts on in what the buttons leave and centred on
    // the box's height — the measure reserved the theme's padding, but a row that stretches
    // the field gives it more, and the text should sit in the middle of whatever it got rather
    // than at the top.
    private Rect ValueRect(IRenderContext ctx, Rect content, ResolvedInheritedStyle style)
    {
        float lineHeight = ctx.MeasureText(DisplayText, style).Height;
        return FromStart(content, new Rect(content.X + _boxTheme.Padding.Left, content.Y + (content.Height - lineHeight) / 2,
            Math.Max(0f, content.Width - _theme.ButtonWidth - _boxTheme.ChevronGap - _boxTheme.Padding.Left), lineHeight));
    }

    private float ChevronWidth => MathF.Round(_boxTheme.FontSize * 0.5f);

    private void DrawChevron(IRenderContext ctx, Rect area, bool pointsUp)
    {
        float w = ChevronWidth;
        float h = w / 2f;
        float cx = area.X + area.Width / 2f;
        float cy = area.Y + area.Height / 2f;
        float tip = pointsUp ? cy - h / 2f : cy + h / 2f;
        float baseY = pointsUp ? cy + h / 2f : cy - h / 2f;
        ctx.DrawLine(new Point(cx - w / 2f, baseY), new Point(cx, tip), _chevronColor, _theme.ChevronStrokeWidth);
        ctx.DrawLine(new Point(cx, tip), new Point(cx + w / 2f, baseY), _chevronColor, _theme.ChevronStrokeWidth);
    }

    // ── IRangeValueElement ──
    double IRangeValueElement.Value => _value;
    double IRangeValueElement.Minimum => _min;
    double IRangeValueElement.Maximum => _max;
    double IRangeValueElement.SmallChange => _step;
    double IRangeValueElement.LargeChange => LargeStep ?? _step * 10;
    bool IRangeValueElement.IsReadOnly => ReadOnly;
    void IRangeValueElement.SetAccessibleValue(double value) => ApplyUserValue(value);

    protected override void OnUnmounted()
    {
        base.OnUnmounted();
        _held = 0;
        _repeat.Cancel();
    }

    internal override void PatchFrom(Element source)
    {
        base.PatchFrom(source);
        if (source is not NumericUpDownElement n) return;
        if (_min != n._min || _max != n._max || _step != n._step) RangeChanged();
        _min = n._min;
        _max = n._max;
        _step = n._step;
        LargeStep = n.LargeStep;
        Formatter = n.Formatter;
        if (!ReferenceEquals(_culture, n._culture)) { _culture = n._culture; CultureChanged(); }
        Style = n.Style;
        OnChanged = n.OnChanged;
        // A rebuild while the user is typing keeps the edit; the value under it moves.
        var typed = _typed;
        Value = n._value;
        _typed = typed;
    }
}
