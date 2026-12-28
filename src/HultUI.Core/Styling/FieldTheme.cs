using HultUI.Core.Primitives;

namespace HultUI.Core.Styling;

/// <summary>
/// How a <see cref="Elements.FieldElement"/> looks: the label over the control, and the error and the
/// hint under it. Colours left null come from the palette.
/// </summary>
public sealed class FieldTheme : IThemeExtension<FieldTheme>
{
    /// <summary>Between the label, the control, the error and the hint.</summary>
    public float Gap { get; init; } = 4f;

    public float LabelFontSize { get; init; } = 13f;
    public FontWeight LabelFontWeight { get; init; } = FontWeight.Medium;
    /// <summary>The label's colour; null takes the palette's text colour.</summary>
    public Color? Label { get; init; }

    /// <summary>The size of the hint and of the error.</summary>
    public float MessageFontSize { get; init; } = 12f;
    /// <summary>The hint's colour; null takes the palette's secondary colour.</summary>
    public Color? Hint { get; init; }

    /// <summary>The error's text, sign and outline, and the star of a required field; null takes
    /// <see cref="Theme.ErrorColor"/>.</summary>
    public Color? Error { get; init; }
    /// <summary>The outline round a control with an error; zero draws none.</summary>
    public float OutlineWidth { get; init; } = 1.5f;

    public static FieldTheme CreateDefault(Theme theme) => new();
}
