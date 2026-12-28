using HultUI.Core.Accessibility;
using HultUI.Core.Builders;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Localization;
using HultUI.Core.Primitives;
using HultUI.Core.Rendering;
using HultUI.Core.Styling;

namespace HultUI.Core.Elements;

/// <summary>
/// Everything a colour is chosen with, in place: a square of the hue's shades, a strip of hues, one of
/// opacity when <see cref="AllowAlpha"/> is set, and the colour as text to read, copy or type. A
/// <see cref="ColorPickerElement"/> opens one under itself.
/// </summary>
/// <remarks>
/// <para><b>What it keeps.</b> A grey has no hue and black has no saturation, so the panel holds the hue,
/// saturation and brightness the user chose, and works <see cref="Value"/> out from them: dragged down to
/// black and up again, the thumb comes back to the colour it left. Handing it the colour it already has, as a
/// rebuild does, leaves them alone.</para>
///
/// <para><b>Keyboard.</b> In the square, Left and Right change the saturation and Up and Down the brightness,
/// by 1 % or with Shift by 10 %; Page Up and Page Down the brightness by 10 %; Home and End go to its left
/// and right edge. The strips are sliders.</para>
///
/// <para><b>Text.</b> Six digits typed are taken at once, "#" or not (eight with an alpha). A short "#19F" is
/// taken with Enter or as the focus leaves, and what is no colour then goes back to the one there is.</para>
///
/// <para><b>Size.</b> 240 wide unless it is given another width. The square is two thirds as high as it is
/// wide, and lower where the panel has less height than that takes.</para>
/// </remarks>
public sealed class ColorPanelElement : BoxElement
{
    private readonly ColorAreaElement _area;
    private readonly ColorStripElement _hue, _opacity;
    private readonly SwatchElement _swatch = new();
    private readonly TextInputElement _hex = TextInput.New();

    private Hsv _color;
    private byte _alpha = 255;
    private bool _allowAlpha;

    // The parts belong to the panel, and a rebuild gives it only a colour.
    internal override bool ManagesOwnChildren => true;

    public ColorPanelElement()
    {
        Role = AccessibilityRole.Group;
        Box.Width = 240f;
        Flex.Direction = FlexDirection.Column;
        Flex.AlignItems = AlignItems.Stretch;
        Flex.Gap = 10f;

        _area = new ColorAreaElement(color => Choose(color, _alpha));
        _hue = new ColorStripElement(opacity: false) { OnChanged = hue => Choose(_color with { Hue = hue }, _alpha) };
        _opacity = new ColorStripElement(opacity: true) { OnChanged = percent => Choose(_color, (byte)Math.Round(percent * 2.55)) };

        _hex.Flex.FlexGrow = 1;
        _hex.Box.MinWidth = 0f;   // or a narrow panel would be left of its end
        _hex.TextChanged = OnTyped;
        _hex.OnOwn<KeyDownEvent>(e => { if (e.Key == KeyCode.Enter) FinishTyping(); });
        _hex.OnOwn<BlurEvent>(_ => FinishTyping());
        var row = Builders.Flex.Row(gap: 8);
        row.Flex.AlignItems = AlignItems.Stretch;
        row.Flex.FlexShrink = 0;
        row.AddChild(_swatch);
        row.AddChild(_hex);

        AddChild(_area);
        AddChild(_hue);
        AddChild(row);
        OnStringsChanged();
        ShowAlpha();
        ShowColor();
    }

    public static ColorPanelElement New(Color value, [OriginFile] string? file = null, [OriginLine] int line = 0) =>
        (ColorPanelElement)new ColorPanelElement { Value = value }.WithOrigin(file, line);

    /// <summary>The colour. Opaque unless <see cref="AllowAlpha"/> is set. Setting it from code does not
    /// raise <see cref="OnValueChanged"/>.</summary>
    public Color Value
    {
        get => _color.ToColor(_allowAlpha ? _alpha : (byte)255);
        set
        {
            var now = _color.ToColor(_alpha);
            if (now == value) return;
            // The alpha is kept whether or not it is allowed, which a build may say after the colour.
            _alpha = value.A;
            if (now with { A = value.A } != value) _color = _color.MovedTo(value);
            ShowColor();
        }
    }

    /// <summary>Whether the colour can be see-through: adds the strip of opacity, and the alpha to the
    /// text when it is not 255.</summary>
    public bool AllowAlpha
    {
        get => _allowAlpha;
        set
        {
            if (_allowAlpha == value) return;
            _allowAlpha = value;
            ShowAlpha();
            ShowColor();
        }
    }

    /// <summary>Runs with each colour the user passes on the way, at most once a frame while dragging, never
    /// when <see cref="Value"/> is assigned from code.</summary>
    public Action<Color>? OnValueChanged { get; set; }

    /// <summary>Fluent registration of <see cref="OnValueChanged"/>.</summary>
    public ColorPanelElement Changed(Action<Color> handler)
    {
        OnValueChanged = handler;
        return this;
    }

    /// <summary>What the user chose, which may be another shade of the same colour: the hue of a grey.</summary>
    private void Choose(Hsv color, byte alpha, bool typed = false)
    {
        var before = Value;
        _color = color;
        _alpha = alpha;
        ShowColor(typed);
        if (Value != before) OnValueChanged?.Invoke(Value);
    }

    // ── Typing ──

    private void OnTyped(string text)
    {
        // Three or four digits are the start of six more often than a colour of their own.
        if (text.AsSpan().TrimStart('#').Length >= 6) TakeText(text);
    }

    private void TakeText(string text)
    {
        if (Color.TryFromHex(text, out var color))
            Choose(_color.MovedTo(color), _allowAlpha ? color.A : _alpha, typed: true);
    }

    private void FinishTyping()
    {
        if (_hex.Text == Value.ToHex()) return;
        TakeText(_hex.Text);
        DropTyping();
    }

    /// <summary>The text is the colour's again, whatever was typed.</summary>
    internal void DropTyping() => _hex.Text = Value.ToHex();

    // ── The parts ──

    private void ShowAlpha()
    {
        if (_allowAlpha) InsertChild(2, _opacity);
        else if (_opacity.Parent is not null) RemoveChild(_opacity);
        _hex.MaxLength = _allowAlpha ? 9 : 7;
    }

    /// <param name="typed">The colour came from the text, which is left as it is being typed.</param>
    private void ShowColor(bool typed = false)
    {
        _area.Shade = _color;
        _hue.Value = _color.Hue;
        _opacity.Value = _alpha / 2.55;
        _opacity.Solid = _color.ToColor();
        _swatch.Color = Value;
        if (!typed) DropTyping();
    }

    internal override void OnStringsChanged() => _hex.AccessibleName = HultUIStrings.Current.ColorHex;

    internal override void PatchFrom(Element source)
    {
        base.PatchFrom(source);
        if (source is not ColorPanelElement p || ReferenceEquals(p, this)) return;
        OnValueChanged = p.OnValueChanged;
        AllowAlpha = p._allowAlpha;
        Value = p._color.ToColor(p._alpha);
    }

    /// <summary>The colour as it is, beside its text, which says the same to a reader.</summary>
    private sealed class SwatchElement : Element
    {
        private Color _color;
        private CornerRadius _corners;
        private Color _outline;

        public SwatchElement()
        {
            Box.Width = 32f;
            Flex.FlexShrink = 0;
            AccessibilityHidden = true;
        }

        public Color Color
        {
            get => _color;
            set
            {
                if (_color == value) return;
                _color = value;
                MarkPaintDirty();
            }
        }

        protected internal override void ApplyTheme(Theme theme)
        {
            _corners = theme.TextInput.CornerRadius;
            _outline = theme.ControlBorder;
        }

        public override void Render(IRenderContext ctx) =>
            ColorPaint.Swatch(ctx, Layout.AbsoluteBorderBox, _corners, _color, _outline);
    }
}
