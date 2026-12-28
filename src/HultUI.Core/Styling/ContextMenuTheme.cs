using HultUI.Core.Primitives;

namespace HultUI.Core.Styling;

public sealed class ContextMenuTheme : IThemeExtension<ContextMenuTheme>
{
    public Color Background { get; init; } = new(255, 255, 255);        // white
    public Color BorderColor { get; init; } = new(226, 232, 240);       // slate-200
    public Color TextColor { get; init; } = new(15, 23, 42);            // slate-900
    public Color DisabledTextColor { get; init; } = new(148, 163, 184); // slate-400
    public Color DangerTextColor { get; init; } = new(220, 38, 38);     // red-600
    public Color HoverBackground { get; init; } = new(241, 245, 249);   // slate-100
    public Color SeparatorColor { get; init; } = new(226, 232, 240);    // slate-200
    public Color ShortcutTextColor { get; init; } = new(92, 107, 130);
    /// <summary>The ring on the row the keyboard is on, whose fill alone is too close to the menu's.
    /// Null takes the theme's <see cref="Theme.FocusRing"/>, made to stand out from
    /// <see cref="Background"/> and <see cref="HoverBackground"/>; transparent draws none.</summary>
    public Color? FocusRingColor { get; init; }
    public float FocusRingWidth { get; init; } = 1.5f;

    /// <summary>The ring as it is drawn in a menu shown under <paramref name="palette"/>.</summary>
    internal Color Ring(Theme? palette) => FocusRingColor ?? ColorContrast.Readable((palette ?? Theme.Light).FocusRing,
        ColorContrast.Graphic, Background, ColorContrast.Over(HoverBackground, Background));
    public float CornerRadius { get; init; } = 6f;
    public float BorderWidth { get; init; } = 1f;
    public Thickness Padding { get; init; } = new(4, 0);
    public Thickness ItemPadding { get; init; } = new(6, 12);
    public float FontSize { get; init; } = 13f;
    public float ShortcutFontSize { get; init; } = 12f;
    public float MinWidth { get; init; } = 160f;
    public float SeparatorMargin { get; init; } = 4f;
    public float ShortcutGap { get; init; } = 24f;
    public float IconGap { get; init; } = 9f;

    /// <summary>The mark drawn in the icon column for the item in force
    /// (<see cref="Elements.ContextMenuItem.IsChecked"/>). Text, so an app with an icon
    /// font can hand over a real tick instead.</summary>
    public string CheckGlyph { get; init; } = "•";

    /// <summary>The theme's palette. A menu is raised, so it takes the lighter of the page and the
    /// surface: white on the light theme, the surface on the dark one.</summary>
    public static ContextMenuTheme CreateDefault(Theme theme)
    {
        var background = ColorContrast.Luminance(theme.Surface) > ColorContrast.Luminance(theme.Background)
            ? theme.Surface : theme.Background;
        return new()
        {
            Background = background,
            BorderColor = theme.Border,
            TextColor = theme.TextColor,
            DisabledTextColor = ColorContrast.Mix(ColorContrast.Over(theme.Secondary, background), background, 0.4),
            DangerTextColor = theme.ErrorColor,
            HoverBackground = theme.SurfaceVariant,
            SeparatorColor = theme.Border,
            ShortcutTextColor = theme.Secondary,
            FocusRingColor = theme.FocusRing,
        };
    }
}
