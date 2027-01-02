using HultUI.Core.Elements;

namespace HultUI.Core.Builders;

/// <summary>A button that stays down: <c>ToggleButton.New("Bold", bold).OnToggled(on => SetBold(on))</c>.</summary>
public static class ToggleButton
{
    public static ToggleButtonElement New(string label, bool isOn = false, ButtonVariant variant = ButtonVariant.Secondary,
        [OriginFile] string? file = null, [OriginLine] int line = 0) =>
        ToggleButtonElement.New(label, isOn, variant, file, line);

    /// <summary>One without a label: add a glyph or a picture as a child, and give it an
    /// <see cref="Element.AccessibleName"/>.</summary>
    public static ToggleButtonElement New(bool isOn, ButtonVariant variant = ButtonVariant.Secondary,
        [OriginFile] string? file = null, [OriginLine] int line = 0) =>
        ToggleButtonElement.New(isOn, variant, file, line);
}
