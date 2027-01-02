using HultUI.Core.Accessibility;
using HultUI.Core.Builders;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Rendering;
using HultUI.Core.Styling;

namespace HultUI.Core.Elements;

/// <summary>
/// A field showing a colour and its text, "#1E90FF", opening a <see cref="ColorPanelElement"/> under itself.
/// </summary>
/// <remarks>
/// <para><b>Opening and closing.</b> A click, Enter, Space, Down or F4 opens the panel, and the keyboard goes
/// into it: unlike a dropdown's list it has parts to Tab between, and one to type in. It is a
/// <see cref="Popover"/>, so it stays by the field, fits a small window and gives the keyboard back as it
/// closes. Enter or a press outside keeps the colour; Escape puts back the one there was when it opened.</para>
///
/// <para><b>Live.</b> <see cref="OnValueChanged"/> runs with each colour on the way, so what the colour is for can
/// be seen in it before the panel closes. Escape's is told too.</para>
/// </remarks>
public sealed class ColorPickerElement : Element
{
    private readonly Popover _popup;
    private Color _value;
    private Color _valueAtOpen;
    private bool _allowAlpha;

    private DropdownTheme _theme = new();
    private Color _outline = new(148, 163, 184);
    private Color _focusRingColor = new(59, 130, 246, 180);

    public ColorPickerElement()
    {
        _value = Color.Black;
        _popup = new Popover(MakePanel) { AutomationId = "color-picker", Closed = MarkPaintDirty };
        IsFocusable = true;
        ShowsFocusVisual = false;   // draws its own
        Role = AccessibilityRole.ComboBox;
        AccessibleExpanded = false;
        Inherited.Cursor = CursorType.Pointer;

        OnOwn<ClickEvent>(_ =>
        {
            if (IsOpen) ClosePopup();
            else OpenPopup();
        });
        OnOwn<FocusEvent>(_ => MarkPaintDirty());
        OnOwn<BlurEvent>(_ => MarkPaintDirty());
        OnOwn<KeyDownEvent>(OnKeyDown);
    }

    public static ColorPickerElement New(Color value, [OriginFile] string? file = null, [OriginLine] int line = 0) =>
        (ColorPickerElement)new ColorPickerElement { Value = value }.WithOrigin(file, line);

    // ── Model ────────────────────────────────────────────────────────────

    /// <summary>The colour. Opaque unless <see cref="AllowAlpha"/> is set. Setting it from code does not
    /// raise <see cref="OnValueChanged"/>.</summary>
    public Color Value
    {
        get => _allowAlpha ? _value : _value with { A = 255 };
        set
        {
            if (_value == value) return;
            _value = value;
            if (Panel is { } panel) panel.Value = value;
            ValueShownChanged();
        }
    }

    /// <summary>Whether the colour can be see-through; see <see cref="ColorPanelElement.AllowAlpha"/>.</summary>
    public bool AllowAlpha
    {
        get => _allowAlpha;
        set
        {
            if (_allowAlpha == value) return;
            _allowAlpha = value;
            if (Panel is { } panel) panel.AllowAlpha = value;
            ValueShownChanged();
            MarkLayoutDirty();   // room for the alpha's digits
        }
    }

    /// <summary>The colour can be read, and the user cannot change it: the panel does not open. The field
    /// keeps the focus and its place in Tab's order. As <see cref="TextInputElement.ReadOnly"/>.</summary>
    public bool ReadOnly { get => IsReadOnlyField; set => IsReadOnlyField = value; }

    private protected override void OnTakesEditsChanged()
    {
        if (!TakesEdits) ClosePopup();
    }

    /// <summary>Runs with each colour the user passes on the way, at most once a frame while dragging, and
    /// when Escape puts the old one back; never when <see cref="Value"/> is assigned from code.</summary>
    public Action<Color>? OnValueChanged { get; set; }

    /// <summary>Fluent registration of <see cref="OnValueChanged"/>.</summary>
    public ColorPickerElement Changed(Action<Color> handler)
    {
        OnValueChanged = handler;
        return this;
    }

    /// <summary>True while the panel is open.</summary>
    public bool IsOpen => _popup.IsOpen;

    /// <summary>The open panel, or null when closed.</summary>
    public ColorPanelElement? Panel => _popup.Card is { Children: [ColorPanelElement panel, ..] } ? panel : null;

    /// <summary>What the field prints right now.</summary>
    public string DisplayText => Value.ToHex();

    internal override string? DefaultAccessibleName => DisplayText;
    internal override string? AccessibleValue => DisplayText;

    private void ValueShownChanged()
    {
        NotifyAccessibilityPropertyChanged(AccessibilityProperties.Value);
        MarkPaintDirty();
    }

    private void Commit(Color value)
    {
        if (Value == value) return;
        _value = value;
        ValueShownChanged();
        OnValueChanged?.Invoke(value);
    }

    // ── Open / close ─────────────────────────────────────────────────────

    /// <summary>Opens the panel under the field, unless it is read-only or disabled.</summary>
    public void OpenPopup()
    {
        if (IsOpen || !TakesEdits) return;
        _valueAtOpen = Value;
        _popup.AccessibleName = AccessibilityTreeBuilder.GivenName(this) ?? DisplayText;
        _popup.Open(this);
        MarkPaintDirty();
    }

    /// <summary>Closes the panel, keeping the colour.</summary>
    public void ClosePopup() => _popup.Close();

    private ColorPanelElement MakePanel()
    {
        var panel = new ColorPanelElement
        {
            Role = AccessibilityRole.None,   // the card round it is a dialog with the field's name
            AllowAlpha = _allowAlpha,
            Value = _value,
            OnValueChanged = Commit,
        };
        panel.OnOwn<KeyDownEvent>(OnPanelKeyDown);
        return panel;
    }

    private void OnPanelKeyDown(KeyDownEvent evt)
    {
        if (evt.Key is not (KeyCode.Escape or KeyCode.Enter)) return;
        if (evt.Key == KeyCode.Escape)
        {
            Commit(_valueAtOpen);
            if (Panel is { } panel)
            {
                panel.Value = _valueAtOpen;
                panel.DropTyping();   // or it is taken as the focus leaves it
            }
        }
        ClosePopup();
        evt.StopPropagation = true;
    }

    private void OnKeyDown(KeyDownEvent evt)
    {
        if (ReadOnly) return;
        // On a D-pad (ArrowKeysMoveFocus) Down passes the field, as every arrow does, and Enter opens it
        // (docs/design/DPAD-FOCUS.md §4).
        if (evt.Key is not (KeyCode.Enter or KeyCode.Space or KeyCode.F4)
            && (evt.Key != KeyCode.Down || FocusManager is { ArrowKeysMoveFocus: true })) return;
        OpenPopup();
        evt.StopPropagation = true;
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
        // The dropdown's closed face, as the date and time fields have.
        _theme = theme.Dropdown.Resolve(_style);
        _outline = theme.ControlBorder;
        _focusRingColor = theme.FocusRing;
    }

    /// <summary>Between the colour and its text.</summary>
    private const float SwatchGap = 8f;

    internal override Size MeasureContent(float availableWidth, float availableHeight, IMeasureContext ctx)
    {
        var style = ResolvedInherited with { FontSize = _theme.FontSize };
        // The widest digits rather than the ones shown, so the field stays as wide while a colour is dragged.
        float digit = 0f;
        foreach (string wide in (ReadOnlySpan<string>)["0", "C", "D"])
            digit = Math.Max(digit, ctx.MeasureText(wide, style, float.MaxValue, 1).Width);
        float text = ctx.MeasureText("#", style, float.MaxValue, 1).Width + digit * (_allowAlpha ? 8 : 6);
        float height = ctx.MeasureText(ChevronPainter.Glyph, style, float.MaxValue, 1).Height;
        float chevron = ChevronPainter.Width(_theme.ChevronShape, _theme.FontSize, ctx, style);

        return new Size(
            Math.Max(_theme.MinWidth, _theme.Padding.Horizontal + height + SwatchGap + MathF.Ceiling(text) + _theme.ChevronGap + chevron),
            _theme.Padding.Vertical + height);
    }

    internal override float? MeasureBaseline(Size borderBox, IMeasureContext ctx) =>
        _theme.Padding.Top + ctx.MeasureFirstBaseline(DisplayText,
            ResolvedInherited with { FontSize = _theme.FontSize }, float.PositiveInfinity, 1, TextOverflow.Ellipsis);

    /// <summary>Unbounded: laid out shorter than it measures, it draws its text past the box.</summary>
    public override Rect? PaintBounds(IRenderContext ctx) => null;

    public override void Render(IRenderContext ctx)
    {
        var box = Layout.AbsoluteBorderBox;
        bool lit = IsFocused || IsOpen;
        ctx.DrawRoundedRect(box, new CornerRadius(_theme.CornerRadius), _theme.Background,
            lit ? _focusRingColor : _theme.BorderColor,
            new Thickness(lit ? _theme.FocusBorderWidth : _theme.BorderWidth));

        var style = ResolvedInherited with { FontSize = _theme.FontSize, TextColor = _theme.TextColor };
        var chevronStyle = style with { TextColor = _theme.ChevronColor };
        float chevron = ChevronPainter.Width(_theme.ChevronShape, _theme.FontSize, ctx, chevronStyle);

        float top = box.Y + _theme.Padding.Top;
        float height = Math.Max(0f, box.Height - _theme.Padding.Vertical);
        var swatch = new Rect(box.X + _theme.Padding.Left, top, height, height);
        ColorPaint.Swatch(ctx, FromStart(box, swatch), new CornerRadius(3f), Value, _outline);

        float left = swatch.Right + SwatchGap;
        float right = box.Right - _theme.Padding.Right - chevron - _theme.ChevronGap;
        ctx.DrawText(DisplayText, FromStart(box, new Rect(left, top, Math.Max(0f, right - left), height)), style, TextOverflow.Ellipsis, 1);

        ChevronPainter.Draw(ctx, _theme.ChevronShape,
            FromStart(box, new Rect(box.Right - _theme.Padding.Right - chevron, box.Y, chevron, box.Height)),
            _theme.ChevronColor, _theme.ChevronStrokeWidth, chevronStyle, _theme.FontSize);
    }

    internal override void PatchFrom(Element source)
    {
        base.PatchFrom(source);
        if (source is not ColorPickerElement p || ReferenceEquals(p, this)) return;
        // The build's copy is closed. An app that takes each colour builds again while this one is open.
        AccessibleExpanded = IsOpen;
        Style = p.Style;
        OnValueChanged = p.OnValueChanged;
        AllowAlpha = p._allowAlpha;
        Value = p._value;
    }
}
