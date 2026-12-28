using HultUI.Core.Primitives;

namespace HultUI.Core.Platform;

/// <summary>The desktop's light or dark preference.</summary>
public enum ColorScheme : byte
{
    /// <summary>The desktop states none, or it cannot be read (no portal, no session bus, a host
    /// that does not ask). An app picks its own default.</summary>
    NoPreference,
    Light,
    Dark,
}

/// <summary>
/// Whether the desktop asks for more contrast than usual, and on Windows with which colours.
/// <c>Theme.For</c> gives the theme for it.
/// </summary>
/// <param name="IsHigh">The user asks for more contrast: a contrast theme on Windows, "High
/// contrast" on GNOME, more than the standard contrast on Android.</param>
/// <param name="Colors">The colours the user chose, where the desktop has them: those of Windows'
/// contrast theme. Null elsewhere.</param>
public readonly record struct ContrastPreference(bool IsHigh, ContrastColors? Colors = null);

/// <summary>
/// The colours of a Windows contrast theme: the eight its settings page shows, by the name it gives
/// them there. The user may have made them, so any of them can be any colour.
/// </summary>
public sealed record ContrastColors
{
    public required Color Background { get; init; }
    public required Color Text { get; init; }
    public required Color Hyperlink { get; init; }
    public required Color InactiveText { get; init; }
    /// <summary>Text on <see cref="SelectedBackground"/>.</summary>
    public required Color SelectedText { get; init; }
    public required Color SelectedBackground { get; init; }
    /// <summary>Text on <see cref="ButtonBackground"/>.</summary>
    public required Color ButtonText { get; init; }
    public required Color ButtonBackground { get; init; }
}

/// <summary>
/// Implemented by a windowing platform that can read the desktop's appearance settings. The
/// framework discovers it with a type test, as it does <see cref="IMonitorSource"/>; a platform
/// without it reports <see cref="ColorScheme.NoPreference"/>, and so for the others: what a source
/// does not say, it does not ask for.
/// </summary>
public interface IDesktopSettingsSource
{
    /// <summary>The desktop's light or dark preference now. Cheap to read.</summary>
    ColorScheme ColorScheme { get; }

    /// <summary>Whether the user asks for less motion. Cheap to read.</summary>
    bool ReducedMotion => false;

    /// <summary>Whether the user asks for more contrast, and with which colours. Cheap to read.</summary>
    ContrastPreference Contrast => default;

    /// <summary>The size of text the user asks for: 1 is the usual, 1.5 half as large again. Cheap to
    /// read.</summary>
    float TextScale => 1f;

    /// <summary>Raised on the UI thread, from the event pump, after a desktop setting changed;
    /// the properties already hold the new values.</summary>
    event Action? Changed;
}
