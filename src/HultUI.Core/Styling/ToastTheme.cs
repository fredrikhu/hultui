using HultUI.Core.Primitives;

namespace HultUI.Core.Styling;

/// <summary>
/// The pill a <see cref="Elements.ToastElement"/> draws. Colours are nullable so a
/// one-knob override keeps the palette's: the pill is a raised surface with the theme's
/// border, the action verb is the link colour, and success and warning are a green and an
/// amber, since the palette has neither, made to stand out from the pill. Timings
/// live on the <see cref="Builders.ToastHost"/>, which owns the clock.
/// </summary>
public sealed class ToastTheme : IThemeExtension<ToastTheme>
{
    /// <summary>Pill fill; null takes the theme's surface.</summary>
    public Color? Background { get; init; }
    /// <summary>Pill outline; null takes the theme's border.</summary>
    public Color? Border { get; init; }
    public float BorderWidth { get; init; } = 1f;
    /// <summary>Message colour; null takes the theme's text colour.</summary>
    public Color? TextColor { get; init; }
    /// <summary>The action verb's colour; null takes the theme's link colour.</summary>
    public Color? ActionColor { get; init; }
    /// <summary>Bar and mark for <see cref="Elements.ToastSeverity.Success"/>; null takes a green that
    /// stands out from the pill.</summary>
    public Color? Success { get; init; }
    /// <summary>Bar and mark for <see cref="Elements.ToastSeverity.Warning"/>; null takes an amber that
    /// stands out from the pill.</summary>
    public Color? Warning { get; init; }
    /// <summary>Bar and mark for <see cref="Elements.ToastSeverity.Error"/>; null takes the theme's error colour.</summary>
    public Color? Error { get; init; }

    public float CornerRadius { get; init; } = 8f;
    public Thickness Padding { get; init; } = new(9, 16);
    public float FontSize { get; init; } = 12.5f;
    /// <summary>Space between the message and the action verb.</summary>
    public float ActionGap { get; init; } = 12f;
    /// <summary>Width of the severity bar at the pill's leading edge.</summary>
    public float AccentWidth { get; init; } = 3f;
    /// <summary>Space between the severity bar, its mark and the message.</summary>
    public float AccentGap { get; init; } = 10f;
    /// <summary>Size of the mark that tells the severity by its shape. Zero draws none, for an app
    /// whose messages say it themselves.</summary>
    public float MarkSize { get; init; } = 14f;

    public static ToastTheme CreateDefault(Theme theme) => new();
}
