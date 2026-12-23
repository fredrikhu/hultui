using HultUI.Core.Platform;
using HultUI.Core.Primitives;
using HultUI.Core.Styling;

namespace HultUI.Testing;

/// <summary>The themes for a user who asked for more contrast, by name: the two built in, and the ones
/// made from the colours of Windows 11's own four contrast themes (<c>Resources\Ease of Access
/// Themes</c>, which its settings page calls Aquatic, Desert, Dusk and Night sky).</summary>
internal static class ContrastThemes
{
    public static readonly Dictionary<string, ContrastColors> Windows = new()
    {
        ["Windows Aquatic"] = Of(new(32, 32, 32), Color.White, new(117, 233, 252), new(166, 166, 166), new(38, 59, 80), new(142, 227, 240), Color.White, new(32, 32, 32)),
        ["Windows Desert"] = Of(new(255, 250, 239), new(61, 61, 61), new(28, 94, 117), new(103, 103, 103), new(255, 245, 227), new(144, 57, 9), new(32, 32, 32), new(255, 250, 239)),
        ["Windows Dusk"] = Of(new(45, 50, 54), Color.White, new(112, 235, 222), new(166, 166, 166), new(33, 45, 59), new(161, 191, 222), new(182, 246, 240), new(45, 50, 54)),
        ["Windows Night sky"] = Of(Color.Black, Color.White, new(128, 128, 255), new(166, 166, 166), new(43, 43, 43), new(214, 180, 253), new(255, 238, 50), Color.Black),
    };

    public static IEnumerable<string> Names => ["High contrast light", "High contrast dark", .. Windows.Keys];

    /// <summary>The theme of that name, or null for another.</summary>
    public static Theme? Named(string name) => name switch
    {
        "High contrast light" => Theme.HighContrastLight,
        "High contrast dark" => Theme.HighContrastDark,
        _ => Windows.TryGetValue(name, out var colors) ? Theme.For(ColorScheme.NoPreference, new(true, colors)) : null,
    };

    private static ContrastColors Of(Color background, Color text, Color hyperlink, Color inactive, Color selectedText,
        Color selected, Color buttonText, Color button) => new()
    {
        Background = background, Text = text, Hyperlink = hyperlink, InactiveText = inactive, SelectedText = selectedText,
        SelectedBackground = selected, ButtonText = buttonText, ButtonBackground = button,
    };
}
