using HultUI.Core.Accessibility;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Styling;

namespace HultUI.Core.Elements;

public enum ButtonVariant
{
    /// <summary>Filled with the primary colour: the one action a view is for.</summary>
    Primary,
    /// <summary>Outlined on no fill: every other button in a row of them.</summary>
    Secondary,
    /// <summary>Filled with the danger colour: deletes and discards.</summary>
    Danger,
    /// <summary>Neither fill nor border until hovered: toolbar and inline actions.</summary>
    Ghost,
}

/// <summary>
/// A push button. Its look comes from the theme and is re-imposed on every style pass, so
/// style the theme or give the element a <see cref="Style"/>, not its box: each knob
/// resolves from the element's own <see cref="Style"/>, then the theme's style for its
/// <see cref="Variant"/>, then the shared values on <see cref="ButtonTheme"/>, then the
/// palette. The variant is the button's meaning and supplies its colours; the style is
/// its shape, and a reusable one is declared once and applied per element.
///
/// <para>Any children: a label, a glyph, or both. <see cref="Label"/> is the shorthand for
/// the text-only case. Focus shows through the window's focus visual, which the theme
/// keeps to keyboard focus by default, so a click does not leave a ring behind.</para>
///
/// <para>Hover and pressed are interaction styles, the same mechanism as <c>.OnHover</c>,
/// so an app's <c>.Transition(TransitionProperty.Background, …)</c> fades them and its own
/// <c>.OnHover</c> layers over them rather than fighting them.</para>
///
/// <para>A disabled button is drawn at <see cref="ButtonTheme.DisabledOpacity"/>, leaves
/// the Tab ring, and swallows its click before any handler sees it — but stays under the
/// pointer, so a tooltip can still say why.</para>
/// </summary>
public class ButtonElement : BoxElement
{
    private ButtonVariant _variant = ButtonVariant.Primary;
    private ButtonStyle? _style;
    private bool _enabled = true;
    private bool _circular;
    private float _disabledOpacity = 0.45f;
    private Color _baseColor;
    private Color _hoverColor;
    private Color _pressedColor;
    private Color _borderBase;
    private Color _borderHover;
    private Color _textColor;

    public ButtonVariant Variant
    {
        get => _variant;
        set
        {
            if (_variant == value) return;
            _variant = value;
            MarkStyleDirty();
        }
    }

    /// <summary>
    /// This button's own look, layered over its variant's. Null: the variant as the theme
    /// styles it. Compared by reference, so hand the same instance each build — a static
    /// on the app's UI helpers — rather than a fresh one.
    /// </summary>
    public ButtonStyle? Style
    {
        get => _style;
        set
        {
            if (ReferenceEquals(_style, value)) return;
            _style = value;
            MarkStyleDirty();
        }
    }

    /// <summary>
    /// Off: dimmed, out of the Tab ring, and its click goes nowhere. It stays hit-testable so
    /// a tooltip can explain why. Turning a focused button off does not move focus; the
    /// window's next traversal skips it. A change is told: UIA's IsEnabled, AT-SPI's enabled
    /// and sensitive states.
    /// </summary>
    public bool IsEnabled
    {
        get => _enabled;
        set
        {
            if (_enabled == value) return;
            _enabled = value;
            IsFocusable = value;
            MarkStyleDirty();
            // It marks only style: set on the live button (through a Ref) it was never told, and
            // through its owner's rebuild only by the layout refresh the patch happened to bring.
            NotifyAccessibilityPropertyChanged(AccessibilityProperties.IsEnabled);
        }
    }

    /// <summary>The text of the button's label: its first child, when that is a text. With
    /// <see cref="UseMnemonic"/>, as written, with its <c>&amp;</c>.</summary>
    public string Label
    {
        get => MnemonicShown ? _mnemonicLabel : Children.Count > 0 && Children[0] is TextElement te ? te.Content : "";
        set
        {
            if (_useMnemonic) _mnemonicLabel = value;
            ShowLabel(value);
        }
    }

    /// <summary>
    /// Whether <see cref="Label"/> marks its mnemonic with <c>&amp;</c>: <c>"&amp;Apply"</c> is shown
    /// as "Apply", with the A underlined while Alt is held, and <see cref="Mnemonic"/> is 'a'.
    /// <c>&amp;&amp;</c> is an ampersand. False, the default: the label is shown as written. The
    /// button only shows the letter: choosing it with Alt and the letter is the app's (a dialog
    /// matching <see cref="Mnemonic"/>), as a <see cref="Builders.MenuBar"/> is routed.
    /// </summary>
    public bool UseMnemonic
    {
        get => _useMnemonic;
        set
        {
            if (_useMnemonic == value) return;
            var label = Label;
            _useMnemonic = value;
            _mnemonicLabel = value ? label : "";
            // Only a label child there is is marked: a button with no children, or whose first is a
            // glyph, is left as it is (a later Label makes one).
            if (Children.Count > 0 && Children[0] is TextElement) ShowLabel(label);
            else _parsed = (label, -1);
        }
    }
    private bool _useMnemonic;
    private string _mnemonicLabel = "";
    private (string Label, int Index) _parsed = ("", -1);

    /// <summary>The label as shown and read out: <see cref="Label"/> without its marker where
    /// <see cref="UseMnemonic"/> is set, <see cref="Label"/> otherwise.</summary>
    public string DisplayLabel => MnemonicShown ? _parsed.Label : Label;

    /// <summary>The mnemonic, lower case, or '\0' for none.</summary>
    public char Mnemonic =>
        MnemonicShown && _parsed.Index >= 0 && !char.IsSurrogate(_parsed.Label[_parsed.Index])
            ? char.ToLowerInvariant(_parsed.Label[_parsed.Index]) : '\0';

    // The mnemonic holds while the label child shows what the button gave it: children replaced
    // since, or the child's text set directly, leave a button with none, rather than one a dialog
    // would match against a label no longer there.
    private bool MnemonicShown =>
        _useMnemonic && Children.Count > 0 && Children[0] is TextElement te
        && te.MnemonicIndex == _parsed.Index && te.Content == _parsed.Label;

    /// <summary>Puts <paramref name="label"/> on the label child (making one if there is none),
    /// without its marker and with the mnemonic marked where the button uses mnemonics.</summary>
    private void ShowLabel(string label)
    {
        _parsed = _useMnemonic ? Mnemonics.Parse(label) : (label, -1);
        if (Children.Count > 0 && Children[0] is TextElement te)
            te.Content = _parsed.Label;
        else
            ReplaceChildren(te = TextElement.New(_parsed.Label));
        te.MnemonicIndex = _parsed.Index;
    }

    /// <summary>The resolved rest fill, after the theme and palette have had their say.</summary>
    public Color ResolvedBackground => _baseColor;
    /// <summary>The resolved hover fill.</summary>
    public Color ResolvedHoverBackground => _hoverColor;
    /// <summary>The resolved pressed fill.</summary>
    public Color ResolvedPressedBackground => _pressedColor;
    /// <summary>The resolved rest border colour; transparent for a variant with no visible border.</summary>
    public Color ResolvedBorder => _borderBase;
    /// <summary>The resolved label colour.</summary>
    public Color ResolvedText => _textColor;

    public ButtonElement()
    {
        IsFocusable = true;
        ShowsFocusVisual = true;
        Flex.FlexShrink = 0;
        // A row with its content centred: a glyph sits beside its label, and a label in a
        // button wider than itself sits in the middle, which is what a button is.
        Flex.Direction = FlexDirection.Row;
        Flex.AlignItems = AlignItems.Center;
        Flex.JustifyContent = JustifyContent.Center;
        Inherited.Cursor = CursorType.Pointer;

        // Static, and reading the element they are handed: reconciliation copies the
        // incoming build's interaction config onto the retained element, so a lambda
        // that closed over `this` would light the retained button in a discarded one's
        // colours.
        AddHoverStyle(static e => ((ButtonElement)e).ApplyLit(pressed: false));
        AddPressedStyle(static e => ((ButtonElement)e).ApplyLit(pressed: true));

        // Registered before any app handler, so a disabled button's click stops here: the
        // app's OnClick never runs, and nor does a row's behind it.
        OnOwn<ClickEvent>(evt =>
        {
            if (!_enabled) evt.StopPropagation = true;
        });
        OnOwn<KeyDownEvent>(evt =>
        {
            if (!IsFocused || !_enabled) return;
            if (evt.Key is KeyCode.Enter or KeyCode.Space)
            {
                // Synthesize a click event for keyboard activation
                EventDispatcher.DispatchDirect(new ClickEvent { Position = Point.Zero }, this);
                // Pressed: an app's root that acts on Enter or Space (a list's open, a player's
                // play) leaves a key the button took, as it leaves one a text field took.
                evt.Handled = true;
            }
        });
    }

    public static ButtonElement New(string label, ButtonVariant variant = ButtonVariant.Primary, [OriginFile] string? file = null, [OriginLine] int line = 0)
    {
        var btn = new ButtonElement { _variant = variant };
        btn.AddChild(TextElement.New(label, file, line));
        return btn.WithOrigin(file, line);
    }

    /// <summary>An empty button of one variant, for content that is not a plain label —
    /// a glyph, or a glyph and a label — added as children.</summary>
    public static ButtonElement New(ButtonVariant variant, [OriginFile] string? file = null, [OriginLine] int line = 0) =>
        new ButtonElement { _variant = variant }.WithOrigin(file, line);

    protected internal override void ApplyTheme(Theme theme)
    {
        var bt = theme.Button;
        var v = bt.For(_variant);
        var s = _style;

        // Geometry: the element's style, the variant's, then the theme's shared values. Written
        // only where it differs, and a pass that changes any of it — another theme, a style or
        // variant set on the live button — lays the button out again: a rebuild no longer does
        // that for every button it patches (Element.PatchThemesTwin), and the label's font goes
        // through the style pass's own check.
        var box = BoxRead;
        bool resized = false;
        var padding = s?.Padding ?? v.Padding ?? bt.Padding;
        if (box.Padding != padding) { Box.Padding = padding; resized = true; }
        var borderWidth = s?.BorderWidth ?? v.BorderWidth ?? bt.BorderWidth;
        if (box.BorderWidth != borderWidth) { Box.BorderWidth = borderWidth; resized = true; }
        Inherited.FontSize = s?.FontSize ?? v.FontSize ?? bt.FontSize;
        Inherited.FontWeight = s?.FontWeight ?? v.FontWeight ?? bt.FontWeight;
        Inherited.Cursor = _enabled ? CursorType.Pointer : CursorType.Default;
        _disabledOpacity = bt.DisabledOpacity;

        // A size the style does not name is left to the app: a primary button stretched to
        // the width of its composer keeps that width across style passes.
        float? size = s?.Size ?? v.Size;
        if (size is { } fixed_)
        {
            var side = Dimension.Px(fixed_);
            if (box.Width != side) { Box.Width = side; resized = true; }
            if (box.Height != side) { Box.Height = side; resized = true; }
        }
        if ((s?.MinWidth ?? v.MinWidth) is { } minW && box.MinWidth != minW) { Box.MinWidth = minW; resized = true; }
        if ((s?.MinHeight ?? v.MinHeight) is { } minH && box.MinHeight != minH) { Box.MinHeight = minH; resized = true; }
        if (resized) MarkLayoutDirty();

        // Round is a statement about the radius, so a nearer layer saying "round" beats a
        // farther one naming a radius, the same as it would beat a farther "round".
        _circular = s?.Circular ?? v.Circular ?? false;
        CornerRadius = RadiusOf(s) ?? RadiusOf(v) ?? bt.CornerRadius;

        CornerRadius? RadiusOf(ButtonStyle? st) => st is null ? null
            : st.CornerRadius ?? (st.Circular == true && size is { } d ? new CornerRadius(d / 2f) : null);

        // The palette's answer for each variant, then whatever the styles override.
        var (fill, border, text) = _variant switch
        {
            ButtonVariant.Secondary => (Color.Transparent, theme.ControlBorder, theme.TextColor),
            ButtonVariant.Danger => (theme.Danger, Color.Transparent, theme.DangerText),
            ButtonVariant.Ghost => (Color.Transparent, Color.Transparent, theme.LinkColor),
            _ => (theme.Primary, Color.Transparent, theme.PrimaryText),
        };
        _baseColor = s?.Background ?? v.Background ?? fill;
        _borderBase = s?.Border ?? v.Border ?? border;
        _textColor = s?.Text ?? v.Text ?? text;
        _borderHover = s?.HoverBorder ?? v.HoverBorder ?? _borderBase;

        // A filled button darkens under the pointer; an unfilled one takes a wash of its
        // own text colour, which is what reads as "the same button, lit" on any ground (moved
        // away from the label where the label would not read on it: Theme.WashFor).
        bool filled = _baseColor.A > 0;
        _hoverColor = s?.HoverBackground ?? v.HoverBackground
            ?? (filled ? Shade(_baseColor, _textColor, bt.HoverDarken) : Tint(theme.WashFor(_textColor), bt.HoverTint));
        _pressedColor = s?.PressedBackground ?? v.PressedBackground
            ?? (filled ? Shade(_baseColor, _textColor, bt.PressedDarken) : Tint(theme.WashFor(_textColor), bt.PressedTint));

        Inherited.TextColor = _textColor;

        // The rest look is the interaction base: write it, re-snapshot, and re-apply
        // whatever state the pointer is in — a theme change mid-hover keeps the button lit,
        // in the new theme's colours.
        BackgroundColor = _baseColor;
        BorderColor = _borderBase;
        RefreshInteractionAfterPatch();
    }

    private void ApplyLit(bool pressed)
    {
        if (!_enabled) return;
        BackgroundColor = pressed ? _pressedColor : _hoverColor;
        BorderColor = _borderHover;
    }

    protected override CornerRadius RenderCornerRadius(in Rect box) =>
        _circular ? new CornerRadius(MathF.Min(box.Width, box.Height) / 2f) : CornerRadius;

    internal override float RenderOpacity => _enabled ? base.RenderOpacity : base.RenderOpacity * _disabledOpacity;

    internal override bool IsEnabledForAccessibility => _enabled && base.IsEnabledForAccessibility;

    /// <summary>The fill under the pointer or pressed: darker, or as much lighter where its text is
    /// dark and a darker fill would take the contrast away.</summary>
    private static Color Shade(Color fill, Color text, float factor)
    {
        var darker = new Color((byte)(fill.R * factor), (byte)(fill.G * factor), (byte)(fill.B * factor), fill.A);
        // Light text, on nearly every button, only gains by it: nothing to work out in each style pass.
        // Nor on a see-through fill, whose contrast is with what is under it.
        if (fill.A < 255 || text.R + text.G + text.B >= fill.R + fill.G + fill.B) return darker;
        return ColorContrast.Ratio(text, darker) >= ColorContrast.Text
            ? darker : ColorContrast.Mix(fill, Color.White, 1 - factor);
    }

    private static Color Tint(Color c, float alpha) => new(c.R, c.G, c.B, (byte)Math.Clamp(alpha * 255f, 0f, 255f));

    // Its geometry is the theme's (compared on a themed twin), and what it copies below reaches
    // layout only through ApplyTheme, which marks it.
    private protected override bool PatchMarksOwnLayout => GetType() == typeof(ButtonElement);
    private protected override bool PatchThemesTwin => GetType() == typeof(ButtonElement);

    internal override void PatchFrom(Element source)
    {
        base.PatchFrom(source);
        if (source is ButtonElement btn)
        {
            Variant = btn.Variant;
            Style = btn.Style;
            IsEnabled = btn.IsEnabled;
            // The label child is patched from the built one's, which holds the shown text and the
            // marked index already; only what the button keeps of it is copied.
            _useMnemonic = btn._useMnemonic;
            _mnemonicLabel = btn._mnemonicLabel;
            _parsed = btn._parsed;
        }
    }
}
