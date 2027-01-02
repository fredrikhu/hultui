using HultUI.Core.Events;
using HultUI.Core.Styling;

namespace HultUI.Core.Elements;

/// <summary>
/// A button that stays down: on or off, as Bold in a toolbar or a filter over a list. A click, Enter or
/// Space turns it. It is a <see cref="ButtonElement"/> in every other way: a label, a glyph or both, the
/// same variants and styles.
/// </summary>
/// <remarks>
/// <para><b>Look.</b> Off, it is its <see cref="ButtonElement.Variant"/>, <see cref="ButtonVariant.Secondary"/>
/// unless the app says otherwise. On, it is filled with the primary colour; a ghost one, as in a toolbar,
/// gets a fill and an outline instead. <see cref="VariantWhenOn"/>, <see cref="StyleWhenOn"/> and, for the
/// whole app, <see cref="ButtonTheme.ToggledOn"/> change that. It is the same size either way, unless a
/// style for on says otherwise.</para>
/// <para><b>Screen readers</b> say "Bold, toggle button, pressed". So keep the label the same in both states:
/// a button that reads "Mute" and then "Unmute" is a plain button that changes its label, not this.</para>
/// <para>For a setting, use a <see cref="ToggleSwitchElement"/> or a <see cref="CheckboxElement"/>; for one of
/// a few choices, a <see cref="SegmentedElement"/>.</para>
/// </remarks>
public sealed class ToggleButtonElement : ButtonElement
{
    private bool _isOn;
    private ButtonVariant? _variantWhenOn;
    private ButtonStyle? _styleWhenOn;

    // The styles laid over each other for on, and what they were: made once, not in every style pass.
    private ButtonStyle? _on;
    private (ButtonStyle? Own, ButtonStyle? WhenOn, ButtonStyle? Theme, Primitives.Color? Fill) _onOf;

    public ToggleButtonElement()
    {
        Variant = ButtonVariant.Secondary;
        AccessibleToggled = false;
        // The keys click it too (ButtonElement).
        OnOwn<ClickEvent>(static e =>
        {
            var button = (ToggleButtonElement)e.CurrentTarget;
            button.IsOn = !button.IsOn;
            button.OnChanged?.Invoke(button.IsOn);
        });
    }

    public static ToggleButtonElement New(string label, bool isOn = false, ButtonVariant variant = ButtonVariant.Secondary,
        [OriginFile] string? file = null, [OriginLine] int line = 0)
    {
        var button = new ToggleButtonElement { Variant = variant, IsOn = isOn };
        button.AddChild(TextElement.New(label, file, line));
        return button.WithOrigin(file, line);
    }

    /// <summary>One without a label, for a glyph or a picture added as a child. Give it an
    /// <see cref="Element.AccessibleName"/>.</summary>
    public static ToggleButtonElement New(bool isOn, ButtonVariant variant = ButtonVariant.Secondary,
        [OriginFile] string? file = null, [OriginLine] int line = 0) =>
        new ToggleButtonElement { Variant = variant, IsOn = isOn }.WithOrigin(file, line);

    /// <summary>Whether it is on. Setting it from code does not raise <see cref="OnChanged"/>.</summary>
    public bool IsOn
    {
        get => _isOn;
        set
        {
            if (_isOn == value) return;
            _isOn = value;
            AccessibleToggled = value;
            MarkStyleDirty();
        }
    }

    /// <summary>Runs when the user turns it on or off, with what it is now.</summary>
    public Action<bool>? OnChanged { get; set; }

    /// <summary>The variant it is drawn in while it is on. Null, the default: <see cref="ButtonVariant.Primary"/>,
    /// or for a ghost one <see cref="ButtonVariant.Secondary"/> with a fill.</summary>
    public ButtonVariant? VariantWhenOn
    {
        get => _variantWhenOn;
        set
        {
            if (_variantWhenOn == value) return;
            _variantWhenOn = value;
            MarkStyleDirty();
        }
    }

    /// <summary>
    /// What is different while it is on. Of <see cref="ButtonElement.Style"/>, its sizes, weight and shape
    /// hold for both states, and its colours only for off. Compared by reference, as that is.
    /// </summary>
    public ButtonStyle? StyleWhenOn
    {
        get => _styleWhenOn;
        set
        {
            if (ReferenceEquals(_styleWhenOn, value)) return;
            _styleWhenOn = value;
            MarkStyleDirty();
        }
    }

    private protected override (ButtonVariant Variant, ButtonStyle? Style) LookNow(Theme theme)
    {
        if (!_isOn) return (Variant, Style);
        // A ghost button has no outline and no fill until now: both, so it is told from one under the pointer.
        bool ghost = _variantWhenOn is null && Variant == ButtonVariant.Ghost;
        var variant = _variantWhenOn ?? (ghost ? ButtonVariant.Secondary : ButtonVariant.Primary);
        Primitives.Color? fill = ghost ? theme.SurfaceVariant : null;
        var of = (Style, _styleWhenOn, theme.Button.ToggledOn, fill);
        if (_on is null || _onOf != of)
        {
            _on = Over(Style, _styleWhenOn, theme.Button.ToggledOn, fill);
            _onOf = of;
        }
        return (variant, _on);
    }

    private static ButtonStyle Over(ButtonStyle? own, ButtonStyle? on, ButtonStyle theme, Primitives.Color? fill) => new()
    {
        Background = on?.Background ?? theme.Background ?? fill,
        HoverBackground = on?.HoverBackground ?? theme.HoverBackground,
        PressedBackground = on?.PressedBackground ?? theme.PressedBackground,
        Border = on?.Border ?? theme.Border,
        HoverBorder = on?.HoverBorder ?? theme.HoverBorder,
        Text = on?.Text ?? theme.Text,
        Padding = on?.Padding ?? own?.Padding ?? theme.Padding,
        CornerRadius = on?.CornerRadius ?? own?.CornerRadius ?? theme.CornerRadius,
        BorderWidth = on?.BorderWidth ?? own?.BorderWidth ?? theme.BorderWidth,
        FontSize = on?.FontSize ?? own?.FontSize ?? theme.FontSize,
        FontWeight = on?.FontWeight ?? own?.FontWeight ?? theme.FontWeight,
        Size = on?.Size ?? own?.Size ?? theme.Size,
        MinWidth = on?.MinWidth ?? own?.MinWidth ?? theme.MinWidth,
        MinHeight = on?.MinHeight ?? own?.MinHeight ?? theme.MinHeight,
        Circular = on?.Circular ?? own?.Circular ?? theme.Circular,
    };

    // As a button's: its geometry is the theme's, and the state reaches layout only through ApplyTheme.
    private protected override bool PatchMarksOwnLayout => true;
    private protected override bool PatchThemesTwin => true;

    internal override void PatchFrom(Element source)
    {
        base.PatchFrom(source);
        if (source is not ToggleButtonElement b) return;
        VariantWhenOn = b.VariantWhenOn;
        StyleWhenOn = b.StyleWhenOn;
        OnChanged = b.OnChanged;
        IsOn = b.IsOn;
    }
}
