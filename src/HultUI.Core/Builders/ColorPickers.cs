using HultUI.Core.Elements;
using HultUI.Core.Primitives;

namespace HultUI.Core.Builders;

/// <summary>A field showing a colour, which opens a <see cref="ColorPanel"/> under itself.</summary>
public static class ColorPicker
{
    public static ColorPickerElement New(Color value,
        [OriginFile] string? file = null, [OriginLine] int line = 0) =>
        ColorPickerElement.New(value, file, line);
}

/// <summary>A colour chosen in place: its shades, its hue, its opacity if asked for, and its text.</summary>
public static class ColorPanel
{
    public static ColorPanelElement New(Color value,
        [OriginFile] string? file = null, [OriginLine] int line = 0) =>
        ColorPanelElement.New(value, file, line);
}
