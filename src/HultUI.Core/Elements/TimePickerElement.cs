using System.Globalization;
using HultUI.Core.Accessibility;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Localization;
using HultUI.Core.Primitives;
using HultUI.Core.Rendering;
using HultUI.Core.Styling;

namespace HultUI.Core.Elements;

/// <summary>
/// A time of day, as a segmented field: <c>14:30</c>, or <c>02:30 PM</c> where the culture has a
/// twelve-hour clock, with seconds when asked for. Each part is its own segment — click one, or step
/// between them with Left and Right; Up and Down change the one you are on, digits type
/// into it, and the wheel over it nudges it.
///
/// <para><b>Why not a dropdown of times.</b> A list is fine for "9:00, 9:30, 10:00" and
/// useless for 14:37: it either has 1,440 rows or it cannot express the value. A field
/// with segments is what every operating system settles on, it needs no popup at all, and
/// it is reachable by keyboard alone.</para>
///
/// <para><b>Typing.</b> Digits fill the active segment left to right and move on when no
/// further digit could fit — <c>5</c> in the hour is 05 and moves on, because 5x is not an
/// hour, while <c>1</c> waits to see whether 1, 13 or 19 was meant. That rule is what
/// makes typing a time feel like typing rather than like operating a spinner.</para>
/// </summary>
public class TimePickerElement : Element
{
    /// <summary>Which part of the time a segment edits.</summary>
    public enum Segment { Hour, Minute, Second, Meridiem }

    private const string Empty = "--";

    private TimeOnly? _value;
    private bool _focused;
    // The one the keyboard was put on. The format may show it no longer: ActiveSegment is the one in use.
    private Segment _segment;
    // The segment a finger's press found, which its tap picks (OnTap).
    private Segment? _tapSegment;
    // Digits typed into the current segment since it was entered. Cleared by moving
    // segments, by any non-typing edit, and once the segment is full.
    private int _typed;
    private int _typedCount;

    private DropdownTheme _boxTheme = new();
    private TimeFieldTheme _theme = new();
    private Color _focusRingColor = new(59, 130, 246, 180);

    public TimePickerElement()
    {
        IsFocusable = true;
        ShowsFocusVisual = false;   // draws its own
        // A spinner is a text field with structure, and TextInput is the role in this
        // model that carries a readable value. The segments are not separately exposed:
        // they are one value being edited, and the value is what a reader needs.
        Role = AccessibilityRole.TextInput;
        Inherited.Cursor = CursorType.Pointer;

        OnOwn<PointerDownEvent>(OnPointerDown);
        OnOwn<ClickEvent>(OnTap);
        OnOwn<FocusEvent>(_ => { _focused = true; MarkPaintDirty(); });
        OnOwn<BlurEvent>(_ => { _focused = false; ResetTyping(); MarkPaintDirty(); });
        OnOwn<KeyDownEvent>(OnKeyDown);
        OnOwn<ScrollEvent>(OnScroll);
        NotifyValueChanged();
    }

    public static TimePickerElement New(TimeOnly? value = null,
        [OriginFile] string? file = null, [OriginLine] int line = 0)
    {
        var picker = new TimePickerElement();
        picker.Value = value;
        return (TimePickerElement)picker.WithOrigin(file, line);
    }

    // ── Model ────────────────────────────────────────────────────────────

    /// <summary>The time, or null for an empty field: to the minute, or to the second while
    /// <see cref="ShowSeconds"/> is on. Setting it from code does not raise
    /// <see cref="OnValueChanged"/>.</summary>
    /// <remarks>Kept to the second whatever is shown, and cut only as it is read, so the order
    /// a build sets things in does not matter: <c>TimePicker.New(14:30:15)</c> followed by
    /// <c>ShowSeconds = true</c> shows 14:30:15. Cut as it was set, the seconds were gone before
    /// the segment was asked for, and a rebuild patched every typed second back to 00.</remarks>
    public TimeOnly? Value
    {
        get => _value is { } t ? Truncate(t) : null;
        set
        {
            var normalized = value is { } t ? new TimeOnly(t.Hour, t.Minute, t.Second) : (TimeOnly?)null;
            if (_value == normalized) return;
            _value = normalized;
            ResetTyping();
            NotifyValueChanged();
            MarkPaintDirty();
        }
    }

    /// <summary>Whether a seconds segment is shown and edited.</summary>
    public bool ShowSeconds
    {
        get => _showSeconds;
        set
        {
            if (_showSeconds == value) return;
            _showSeconds = value;
            // The value reads differently now (see Value): the seconds come or go.
            NotifyValueChanged();
            MarkLayoutDirty();
        }
    }
    private bool _showSeconds;

    /// <summary>Twelve-hour form with an AM/PM segment: what <see cref="Culture"/> has, unless the app
    /// says which. The stored <see cref="Value"/> is always a plain time of day either way.</summary>
    public bool Use12Hour
    {
        get => _use12Hour ?? Clock.Of(Culture).TwelveHours;
        set { if (_use12Hour == value) return; _use12Hour = value; FormatChanged(); }
    }
    private bool? _use12Hour;

    /// <summary>How far Up and Down move the minute segment. Fifteen makes a field that
    /// only ever wants quarter hours reachable in four presses; the default of one leaves
    /// every minute typeable.</summary>
    public int MinuteStep { get; set; } = 1;

    /// <summary>
    /// Says whether the clock has twelve hours or twenty-four (<see cref="Use12Hour"/>), what is between
    /// the hour and the minute, what AM and PM are called and which side of the time they go. The
    /// current culture, unless the app gives one.
    /// </summary>
    public CultureInfo Culture
    {
        get => _culture ?? CultureInfo.CurrentCulture;
        set { if (ReferenceEquals(_culture, value)) return; _culture = value; FormatChanged(); }
    }
    private CultureInfo? _culture;

    private void FormatChanged()
    {
        NotifyValueChanged();
        MarkLayoutDirty();
    }

    /// <summary>What a culture's short time says of its clock, read once for each culture in turn: a field
    /// asks for it several times on every frame it paints.</summary>
    private sealed record Clock(CultureInfo Culture, bool TwelveHours, bool MeridiemFirst, string Separator)
    {
        private static Clock? s_last;

        public static Clock Of(CultureInfo culture)
        {
            var last = s_last;
            if (last is not null && ReferenceEquals(last.Culture, culture)) return last;

            var format = culture.DateTimeFormat;
            string pattern = format.ShortTimePattern;
            int hour = -1, meridiem = -1;
            char quote = '\0';
            for (int i = 0; i < pattern.Length; i++)
            {
                char c = pattern[i];
                // Words are quoted, and may hold these letters: a time in French Canada is "HH 'h' mm".
                if (quote != '\0') { if (c == quote) quote = '\0'; }
                else if (c is '\'' or '"') quote = c;
                else if (c == '\\') i++;
                else if (c == 'h' && hour < 0) hour = i;
                else if (c == 't' && meridiem < 0) meridiem = i;
            }
            return s_last = new Clock(culture, hour >= 0, meridiem >= 0 && meridiem < hour, format.TimeSeparator);
        }
    }

    /// <summary>Whether Delete and Backspace empty the field.</summary>
    public bool AllowClear { get; set; } = true;

    /// <summary>The time can be read, and the user cannot change it. The field keeps the focus and its
    /// place in Tab's order. As <see cref="TextInputElement.ReadOnly"/>.</summary>
    public bool ReadOnly { get => IsReadOnlyField; set => IsReadOnlyField = value; }

    private protected override void OnTakesEditsChanged()
    {
        if (!TakesEdits) ResetTyping();
    }

    /// <summary>Runs when the user changes the time — arrows, typing, wheel or clearing.
    /// Never raised by assigning <see cref="Value"/>.</summary>
    public Action<TimeOnly?>? OnValueChanged { get; set; }

    /// <summary>Fluent registration of <see cref="OnValueChanged"/>.</summary>
    public TimePickerElement Changed(Action<TimeOnly?> handler)
    {
        OnValueChanged = handler;
        return this;
    }

    /// <summary>Which segment the keyboard is on.</summary>
    public Segment ActiveSegment => IndexOf(_segment) >= 0 ? _segment : SegmentAt(SegmentCount - 1);

    /// <summary>What the field reads, with <c>--</c> for the parts that are unset.</summary>
    public string DisplayText => string.Concat(Parts().Select(p => p.Text));

    private int SegmentCount => 2 + (_showSeconds ? 1 : 0) + (Use12Hour ? 1 : 0);

    /// <summary>The segments in the order they are shown.</summary>
    private Segment SegmentAt(int index)
    {
        if (MeridiemFirst)
        {
            if (index == 0) return Segment.Meridiem;
            index--;
        }
        return index switch
        {
            0 => Segment.Hour,
            1 => Segment.Minute,
            2 when _showSeconds => Segment.Second,
            _ => Segment.Meridiem,
        };
    }

    private bool MeridiemFirst => Use12Hour && Clock.Of(Culture).MeridiemFirst;

    /// <summary>Where a segment is, or -1 when it is not shown.</summary>
    private int IndexOf(Segment segment)
    {
        for (int i = SegmentCount - 1; i >= 0; i--)
            if (SegmentAt(i) == segment) return i;
        return -1;
    }

    private TimeOnly Truncate(TimeOnly t) =>
        _showSeconds ? new TimeOnly(t.Hour, t.Minute, t.Second) : new TimeOnly(t.Hour, t.Minute);

    /// <summary>What a reader reads as the field's name when the app gave none: the time, or that
    /// there is none (AccessibilityTreeBuilder.ResolveName).</summary>
    internal override string? DefaultAccessibleName => _value is null ? HultUIStrings.Current.NoTime : DisplayText;

    // The node is made again: the time is its value, and its name too when the app gave none.
    // Writing the time into AccessibleName replaced the name an app gave: "Start" read as "09:30".
    private void NotifyValueChanged() => NotifyAccessibilityPropertyChanged(AccessibilityProperties.Value);

    private void ResetTyping()
    {
        _typed = 0;
        _typedCount = 0;
    }

    // ── Editing ──────────────────────────────────────────────────────────

    /// <summary>Applies an edit and raises <see cref="OnValueChanged"/> if it changed
    /// anything. An edit on an empty field starts from midnight — every other starting
    /// point is a guess, and midnight is the one the user can see is a starting point.</summary>
    private void Edit(Func<TimeOnly, TimeOnly> change)
    {
        if (ReadOnly) return;
        var before = Value;
        var next = Truncate(change(_value ?? new TimeOnly(0, 0)));
        _value = next;
        NotifyValueChanged();
        MarkPaintDirty();
        if (before != next) OnValueChanged?.Invoke(next);
    }

    /// <summary>Steps the active segment, wrapping at its own end: 23:59 up a minute is
    /// 23:00, not tomorrow. A time of day has no days to carry into.</summary>
    public void Step(int direction)
    {
        ResetTyping();
        var segment = ActiveSegment;
        Edit(t => segment switch
        {
            Segment.Hour => t.AddHours(direction),
            Segment.Minute => WrapMinutes(t, direction * Math.Max(1, MinuteStep)),
            Segment.Second => WrapSeconds(t, direction),
            // AM/PM is a twelve-hour swing whichever way you press it.
            _ => t.AddHours(12),
        });
    }

    // AddMinutes would roll into the hour; a segment spinner changes its own field only.
    private static TimeOnly WrapMinutes(TimeOnly t, int delta) =>
        new(t.Hour, ((t.Minute + delta) % 60 + 60) % 60, t.Second);

    private static TimeOnly WrapSeconds(TimeOnly t, int delta) =>
        new(t.Hour, t.Minute, ((t.Second + delta) % 60 + 60) % 60);

    /// <summary>Empties the field, unless it is read-only.</summary>
    public void Clear()
    {
        if (ReadOnly || _value is null) return;
        _value = null;
        ResetTyping();
        NotifyValueChanged();
        MarkPaintDirty();
        OnValueChanged?.Invoke(null);
    }

    /// <summary>Moves the active segment, clamped at both ends rather than wrapping —
    /// Right at the last segment should leave Tab free to move on.</summary>
    public void MoveSegment(int delta)
    {
        var active = ActiveSegment;
        var next = SegmentAt(Math.Clamp(IndexOf(active) + delta, 0, SegmentCount - 1));
        if (next == active) return;
        _segment = next;
        ResetTyping();
        MarkPaintDirty();
    }

    /// <summary>To the segment beside this one on screen: the arrow keys' way.</summary>
    private void MoveOnScreen(int delta)
    {
        if (!MeridiemTurned)
        {
            MoveSegment(delta);
            return;
        }
        var shown = PartsOnScreen().Where(p => p.Segment is not null).Select(p => p.Segment!.Value).ToList();
        MoveSegment(IndexOf(shown[Math.Clamp(shown.IndexOf(ActiveSegment) + delta, 0, shown.Count - 1)]) - IndexOf(ActiveSegment));
    }

    /// <summary>Puts the keyboard on a segment (ignored when it is not shown).</summary>
    public void FocusSegment(Segment segment)
    {
        if (IndexOf(segment) < 0 || segment == ActiveSegment) return;
        _segment = segment;
        ResetTyping();
        MarkPaintDirty();
    }

    /// <summary>
    /// Feeds one digit into the active segment.
    /// </summary>
    /// <remarks>
    /// The accumulated value is what has been typed so far in this segment, so a second
    /// digit extends the first rather than replacing it. The segment advances as soon as
    /// no further digit could be valid — which is after one digit for 3–9 in the hour, and
    /// after two everywhere else.
    /// </remarks>
    public void TypeDigit(int digit)
    {
        if (digit is < 0 or > 9) return;
        var segment = ActiveSegment;
        if (segment == Segment.Meridiem) return;

        int candidate = _typedCount == 0 ? digit : _typed * 10 + digit;
        int max = segment switch
        {
            Segment.Hour => Use12Hour ? 12 : 23,
            _ => 59,
        };
        int min = segment == Segment.Hour && Use12Hour ? 1 : 0;

        // A second digit that would overshoot starts a fresh number instead of being
        // dropped: typing 9 then 9 into the minutes means 09 and then 09, not 09 and a
        // beep.
        if (candidate > max)
        {
            candidate = digit;
            _typedCount = 0;
        }

        _typed = candidate;
        _typedCount++;
        ApplyTyped(segment, Math.Max(min, candidate));

        // Full, or no digit could follow: move on.
        if (_typedCount >= 2 || candidate * 10 > max)
        {
            ResetTyping();
            MoveSegment(1);
        }
    }

    private void ApplyTyped(Segment segment, int number)
    {
        Edit(t => segment switch
        {
            Segment.Hour => new TimeOnly(Use12Hour ? To24Hour(number, t.Hour >= 12) : number, t.Minute, t.Second),
            Segment.Minute => new TimeOnly(t.Hour, number, t.Second),
            _ => new TimeOnly(t.Hour, t.Minute, number),
        });
    }

    private static int To24Hour(int hour12, bool pm)
    {
        int h = hour12 % 12;
        return pm ? h + 12 : h;
    }

    // ── Input ────────────────────────────────────────────────────────────

    // Typed digits reach an element only while the platform's text input is armed, and a phone
    // shows its keyboard only then: without it a time field on Android took a tap and nothing else
    // (2026-12-13). The digits still arrive as keys (SDL sends a key for each typed digit).
    protected internal override bool WantsTextInput => true;
    internal override bool TakesTypedText => !ReadOnly;

    /// <summary>The digits keyboard: hours and minutes are typed as digits, and AM/PM is a tap
    /// (<see cref="OnPointerDown"/>).</summary>
    internal override Platform.TextInputKind WantedInputKind => Platform.TextInputKind.Number;

    private void OnPointerDown(PointerDownEvent evt)
    {
        if (evt.Button != 0 || ReadOnly) return;
        FocusOnPress(evt);
        var segment = SegmentUnder(evt.LocalPosition.X);
        // A finger's press may be a scroll starting, which must leave the field alone, as Android's
        // does: the segment it found is picked, or AM/PM swung, at its tap (OnTap). A scroll that
        // takes the finger cancels the press. A swipe from the AM/PM segment swung it.
        if (evt.PointerType == PointerType.Touch)
        {
            _tapSegment = segment;
            evt.StopPropagation = true;
            return;
        }
        if (segment is { } s) PressSegment(s, swings: evt.PointerType != PointerType.Mouse);
        MarkPaintDirty();
        evt.StopPropagation = true;
    }

    private void OnTap(ClickEvent evt)
    {
        if (evt.PointerType != PointerType.Touch || _tapSegment is not { } segment) return;
        _tapSegment = null;
        if (IndexOf(segment) < 0) return;   // the format lost the segment meanwhile
        PressSegment(segment, swings: true);
        MarkPaintDirty();
    }

    /// <summary>A press of a segment: it is picked, and a press of the AM/PM
    /// segment it is on already swings it where <paramref name="swings"/>. A finger has no Up, Down,
    /// A or P (a phone's digits keyboard has no letters); a mouse keeps the keys.</summary>
    private void PressSegment(Segment segment, bool swings)
    {
        if (segment != ActiveSegment)
        {
            _segment = segment;
            ResetTyping();
        }
        else if (swings && segment == Segment.Meridiem)
            SetMeridiem(pm: _value is not { Hour: >= 12 });
    }

    private void OnScroll(ScrollEvent evt)
    {
        // Not while a page is scrolled past it, and not on a sideways swipe — see
        // NumericUpDownElement.OnScroll.
        if (ReadOnly || !evt.IsFor(this) || evt.RemainingDeltaY == 0) return;
        if (SegmentUnder(evt.LocalPosition.X) is { } segment && segment != ActiveSegment)
        {
            _segment = segment;
            ResetTyping();
        }
        // Wheel up is away from the user, which reads as "later".
        Step(evt.RemainingDeltaY > 0 ? 1 : -1);
        evt.Consume(this, movedX: false, movedY: true);
    }

    private void OnKeyDown(KeyDownEvent evt)
    {
        if (!_focused || ReadOnly) return;

        if (evt.Digit is { } digit)
        {
            TypeDigit(digit);
            evt.StopPropagation = true;
            return;
        }

        switch (evt.Key)
        {
            case KeyCode.Left: MoveOnScreen(-1); break;
            case KeyCode.Right: MoveOnScreen(1); break;
            case KeyCode.Up: Step(1); break;
            case KeyCode.Down: Step(-1); break;
            case KeyCode.Home: Edit(t => new TimeOnly(0, 0)); ResetTyping(); break;
            case KeyCode.End: Edit(_ => _showSeconds ? new TimeOnly(23, 59, 59) : new TimeOnly(23, 59)); ResetTyping(); break;
            // A for AM and P for PM, which is what the segment's own letters suggest and
            // what every native time field accepts.
            case KeyCode.A when Use12Hour: SetMeridiem(pm: false); break;
            case KeyCode.P when Use12Hour: SetMeridiem(pm: true); break;
            case KeyCode.Delete or KeyCode.Backspace when AllowClear: Clear(); break;
            default: return;
        }
        evt.StopPropagation = true;
    }

    private void SetMeridiem(bool pm)
    {
        ResetTyping();
        Edit(t => t.Hour >= 12 == pm ? t : t.AddHours(12));
    }

    /// <summary>
    /// Which segment a horizontal offset into the field lands in.
    ///
    /// <para>Nearest rather than exact: the separators and the field's own padding belong
    /// to nobody, and a click in one that did nothing would read as the control being
    /// broken. Every point in the field picks the segment closest to it, which is also
    /// what makes the two ends of the field big targets.</para>
    /// </summary>
    private Segment? SegmentUnder(float localX)
    {
        Segment? best = null;
        float bestDistance = float.MaxValue;
        // The same lead the render uses, so the segment under the pointer is the one that
        // was drawn there. Nearest-segment would paper over a mismatch, which is exactly why
        // it has to be derived from one place rather than assumed to be zero.
        float x = PartsLeadX(Layout.AbsoluteContentBox.Width);
        int before = 0;
        foreach (var part in PartsOnScreen())
        {
            float right = x + part.Width;
            if (part.Segment is not null)
            {
                if (localX >= x && localX < right) return part.Segment;
                int at = before++;
                float distance = localX < x ? x - localX : localX - right;
                // One between two others has no end of the field to grow into: of what is between them it
                // takes what makes it a target's width.
                if (at > 0 && at < SegmentCount - 1)
                    distance -= Math.Max(0, (HitTester.MinTarget - part.Width) / 2);
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    best = part.Segment;
                }
            }
            x = right;
        }
        return best;
    }

    // ── Layout of the parts ──────────────────────────────────────────────

    /// <summary>
    /// How far in from the content edge the first segment starts: the parts, centred in
    /// whatever width the field ended up with.
    ///
    /// <para>Measure reserves <see cref="TimeFieldTheme.PaddingX"/> either side, and the
    /// render used to start flush at the content edge — which spent all of it on the right
    /// and left the digits visibly off-centre in their own box. Centring also keeps them put
    /// when a layout stretches the field past its natural width.</para>
    /// </summary>
    private float PartsLeadX(float contentWidth) =>
        Math.Max(0f, (contentWidth - Parts().Sum(p => p.Width)) / 2f);

    /// <summary>One drawn run of the field: a segment, or a separator (null), its text, and how
    /// much room it takes. Widths are in character cells rather than measured text, so the
    /// digits do not shuffle sideways as they change.</summary>
    private readonly record struct Part(string Text, Segment? Segment, float Width);

    // Every part's width comes off these, set at measure time from the font.
    private float _digitWidth = 8f;
    private float _separatorWidth = 4f;
    // AM/PM is words, not digits, and the two are not always the same length — measured
    // as the wider of the pair so the field does not resize at noon.
    private float _meridiemWidth = 20f;

    private IEnumerable<Part> Parts()
    {
        float pad = _theme.SegmentPaddingX * 2;
        float twoDigits = _digitWidth * 2 + pad;

        bool twelve = Use12Hour, first = MeridiemFirst;
        string separator = Clock.Of(Culture).Separator;
        if (first)
        {
            yield return new Part(MeridiemText(), Segment.Meridiem, _meridiemWidth + pad);
            yield return new Part(" ", null, _separatorWidth);
        }
        yield return new Part(HourText(), Segment.Hour, twoDigits);
        yield return new Part(separator, null, _separatorWidth);
        yield return new Part(TwoDigits(_value?.Minute), Segment.Minute, twoDigits);
        if (_showSeconds)
        {
            yield return new Part(separator, null, _separatorWidth);
            yield return new Part(TwoDigits(_value?.Second), Segment.Second, twoDigits);
        }
        if (twelve && !first)
        {
            yield return new Part(" ", null, _separatorWidth);
            yield return new Part(MeridiemText(), Segment.Meridiem, _meridiemWidth + pad);
        }
    }

    /// <summary>Whether the word for morning and afternoon stands on the other side of the digits than it is
    /// written: in a right-to-left field, when it is a word read from the right. The digits read from the left in
    /// Hebrew and Arabic too, and so does "02:30 PM" in them.</summary>
    private bool MeridiemTurned => IsRightToLeft && Use12Hour && (RtlText.Has(Designator(am: true)) || RtlText.Has(Designator(am: false)));

    /// <summary><see cref="Parts"/> as they are on screen, from the left.</summary>
    private IEnumerable<Part> PartsOnScreen()
    {
        if (!MeridiemTurned) return Parts();
        // The word and the space beside it, and the digits.
        var parts = Parts().ToList();
        var (word, digits) = MeridiemFirst ? (parts[..2], parts[2..]) : (parts[^2..], parts[..^2]);
        word.Reverse();
        return MeridiemFirst ? digits.Concat(word) : word.Concat(digits);
    }

    private string HourText()
    {
        if (_value is not { } t) return Empty;
        int hour = Use12Hour ? (t.Hour % 12 == 0 ? 12 : t.Hour % 12) : t.Hour;
        return hour.ToString("00", CultureInfo.InvariantCulture);
    }

    private string MeridiemText() =>
        _value is { } t ? Designator(am: t.Hour < 12) : Empty;

    /// <summary>The culture's own AM/PM word, falling back to our own pair for the
    /// cultures (and the invariant one, on some runtimes) that define neither.</summary>
    private string Designator(bool am)
    {
        var text = am ? Culture.DateTimeFormat.AMDesignator : Culture.DateTimeFormat.PMDesignator;
        return string.IsNullOrEmpty(text) ? (am ? HultUIStrings.Current.Am : HultUIStrings.Current.Pm) : text;
    }

    private static string TwoDigits(int? n) =>
        n is { } v ? v.ToString("00", CultureInfo.InvariantCulture) : Empty;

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
        var own = theme.Get<TimeFieldTheme>();
        // Laid out again only when what it measures with changed: the box's font size and
        // padding, the field's and the segments' side padding.
        bool resized = box.FontSize != _boxTheme.FontSize || box.Padding != _boxTheme.Padding
            || own.PaddingX != _theme.PaddingX || own.SegmentPaddingX != _theme.SegmentPaddingX;
        _boxTheme = box;
        _theme = own;
        _focusRingColor = theme.FocusRing;
        if (resized) MarkLayoutDirty();
    }

    internal override Size MeasureContent(float availableWidth, float availableHeight, IMeasureContext ctx)
    {
        var style = ResolvedInherited with { FontSize = _boxTheme.FontSize };
        // "0" rather than the live digits: every digit has to occupy the same cell or the
        // field twitches as the time changes.
        var digit = ctx.MeasureText("0", style, float.MaxValue, 1);
        _digitWidth = digit.Width;
        // A part between two others has only the separators to be 24 wide to the pointer with (SegmentUnder): both,
        // or one and a half when its neighbour is such a part too. In a font with narrow colons they give way.
        float missing = Math.Max(0, (HitTester.MinTarget - _digitWidth * 2 - _theme.SegmentPaddingX * 2) / 2);
        _separatorWidth = Math.Max(ctx.MeasureText(Clock.Of(Culture).Separator, style, float.MaxValue, 1).Width,
            missing * SegmentCount switch { 2 => 0, 3 => 1, _ => 1.5f });
        _meridiemWidth = Math.Max(
            Math.Max(ctx.MeasureText(Designator(am: true), style, float.MaxValue, 1).Width,
                     ctx.MeasureText(Designator(am: false), style, float.MaxValue, 1).Width),
            ctx.MeasureText(Empty, style, float.MaxValue, 1).Width);

        // Exactly its parts, with no minimum: a time field has a fixed number of digits in
        // it, so padding it out to some other control's minimum would only add space that
        // belongs to no segment.
        float content = Parts().Sum(p => p.Width);
        return new Size(
            _theme.PaddingX * 2 + content,
            _boxTheme.Padding.Top + digit.Height + _boxTheme.Padding.Bottom);
    }

    // The digits, in the box theme's font, below its top padding from the top of the border
    // box — where Render draws every segment.
    internal override float? MeasureBaseline(Size borderBox, IMeasureContext ctx) =>
        _boxTheme.Padding.Top + ctx.MeasureFirstBaseline("0",
            ResolvedInherited with { FontSize = _boxTheme.FontSize }, float.PositiveInfinity, 1);

    /// <summary>Unbounded: laid out smaller than it measures, it draws its parts past the box.</summary>
    public override Rect? PaintBounds(IRenderContext ctx) => null;

    public override void Render(IRenderContext ctx)
    {
        var box = Layout.AbsoluteBorderBox;
        ctx.DrawRoundedRect(box, new CornerRadius(_boxTheme.CornerRadius), _boxTheme.Background,
            _focused ? _focusRingColor : _boxTheme.BorderColor,
            new Thickness(_focused ? _boxTheme.FocusBorderWidth : _boxTheme.BorderWidth));

        var content = Layout.AbsoluteContentBox;
        var baseStyle = ResolvedInherited with
        {
            FontSize = _boxTheme.FontSize,
            TextAlign = TextAlign.Center,
        };

        var on = ActiveSegment;
        float x = content.X + PartsLeadX(content.Width);
        float top = box.Y + _boxTheme.Padding.Top;
        float height = box.Height - _boxTheme.Padding.Top - _boxTheme.Padding.Bottom;

        foreach (var part in PartsOnScreen())
        {
            var rect = new Rect(x, top, part.Width, height);
            bool active = _focused && !ReadOnly && part.Segment == on;
            bool separator = part.Segment is null;

            if (active)
                ctx.DrawRoundedRect(rect, new CornerRadius(_theme.SegmentCornerRadius),
                    _theme.ActiveSegmentBackground, Color.Transparent, default);

            var color = active ? _theme.ActiveSegmentTextColor
                : separator || _value is null ? _theme.SeparatorColor
                : _boxTheme.TextColor;
            ctx.DrawText(part.Text, rect, baseStyle with { TextColor = color }, TextOverflow.Clip, 1);
            x += part.Width;
        }
    }

    internal override void PatchFrom(Element source)
    {
        string shown = DisplayText;
        base.PatchFrom(source);
        if (source is not TimePickerElement p) return;
        MinuteStep = p.MinuteStep;
        Style = p.Style;
        if (!ReferenceEquals(_culture, p._culture) || _use12Hour != p._use12Hour)
        {
            (_culture, _use12Hour) = (p._culture, p._use12Hour);
            MarkLayoutDirty();
        }
        AllowClear = p.AllowClear;
        OnValueChanged = p.OnValueChanged;
        ShowSeconds = p._showSeconds;
        Value = p._value;
        // Seconds, twelve hours or a culture print the same time differently: what a reader
        // reads changes with it (the value setter tells only a new time).
        if (DisplayText != shown) NotifyValueChanged();
    }
}
