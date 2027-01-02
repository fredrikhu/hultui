using HultUI.Core.Primitives;

namespace HultUI.Core.Styling;

/// <summary>
/// The look of every <see cref="Elements.SegmentedElement"/>: a strip that holds the segments, and the
/// chosen one raised out of it with an outline. The outline is what tells the chosen segment apart, so keep
/// it, or a fill, at 3 to 1 against the strip (WCAG 1.4.11).
/// </summary>
public sealed class SegmentedTheme : IThemeExtension<SegmentedTheme>
{
    /// <summary>The strip behind the segments.</summary>
    public Color Background { get; init; } = new(241, 245, 249);          // slate-100
    /// <summary>The strip's edge.</summary>
    public Color BorderColor { get; init; } = new(226, 232, 240);         // slate-200
    public float BorderWidth { get; init; } = 1f;
    public float CornerRadius { get; init; } = 7f;
    /// <summary>Between the strip's edge and the segments.</summary>
    public Thickness Padding { get; init; } = new(2f);
    /// <summary>Between two segments.</summary>
    public float Gap { get; init; } = 2f;

    public Color TextColor { get; init; } = new(15, 23, 42);              // slate-900
    /// <summary>A segment that is not chosen, under the pointer.</summary>
    public Color HoverBackground { get; init; } = new(226, 232, 240);
    public Color SelectedBackground { get; init; } = Color.White;
    public Color SelectedBorderColor { get; init; } = new(79, 70, 229);   // indigo-600
    /// <summary>The label of the chosen segment.</summary>
    public Color SelectedTextColor { get; init; } = new(79, 70, 229);
    /// <summary>The outline of the chosen segment. The others keep room for it, so choosing moves nothing.</summary>
    public float SelectedBorderWidth { get; init; } = 1f;

    public Thickness SegmentPadding { get; init; } = new(4f, 11f);
    public float SegmentCornerRadius { get; init; } = 5f;
    public float FontSize { get; init; } = 13f;
    public FontWeight FontWeight { get; init; } = FontWeight.Medium;
    /// <summary>The side of a segment's picture.</summary>
    public float IconSize { get; init; } = 14f;

    public static SegmentedTheme CreateDefault(Theme theme) => new()
    {
        Background = theme.SurfaceVariant,
        BorderColor = theme.Border,
        TextColor = theme.TextColor,
        // Half way to what it is when chosen. Darkened or lightened the other way, its label would be harder to read.
        HoverBackground = theme.Background with { A = 128 },
        SelectedBackground = theme.Background,
        SelectedBorderColor = theme.LinkColor,
        SelectedTextColor = theme.LinkColor,
    };

    /// <summary>This theme with one element's <see cref="SegmentedStyle"/> laid over it; itself for none.</summary>
    public SegmentedTheme Resolve(SegmentedStyle? style) => style is null ? this : new SegmentedTheme
    {
        Background = style.Background ?? Background,
        BorderColor = style.BorderColor ?? BorderColor,
        BorderWidth = style.BorderWidth ?? BorderWidth,
        CornerRadius = style.CornerRadius ?? CornerRadius,
        Padding = style.Padding ?? Padding,
        Gap = style.Gap ?? Gap,
        TextColor = style.TextColor ?? TextColor,
        HoverBackground = style.HoverBackground ?? HoverBackground,
        SelectedBackground = style.SelectedBackground ?? SelectedBackground,
        SelectedBorderColor = style.SelectedBorderColor ?? SelectedBorderColor,
        SelectedTextColor = style.SelectedTextColor ?? SelectedTextColor,
        SelectedBorderWidth = style.SelectedBorderWidth ?? SelectedBorderWidth,
        SegmentPadding = style.SegmentPadding ?? SegmentPadding,
        SegmentCornerRadius = style.SegmentCornerRadius ?? SegmentCornerRadius,
        FontSize = style.FontSize ?? FontSize,
        FontWeight = style.FontWeight ?? FontWeight,
        IconSize = style.IconSize ?? IconSize,
    };
}

/// <summary>
/// What one <see cref="Elements.SegmentedElement"/> looks like, every knob optional: what it does not name
/// is <see cref="SegmentedTheme"/>'s. Declare one as a static and hand the same instance each build, since it
/// is compared by reference.
/// </summary>
public sealed class SegmentedStyle
{
    public Color? Background { get; init; }
    public Color? BorderColor { get; init; }
    public float? BorderWidth { get; init; }
    public float? CornerRadius { get; init; }
    public Thickness? Padding { get; init; }
    public float? Gap { get; init; }
    public Color? TextColor { get; init; }
    public Color? HoverBackground { get; init; }
    public Color? SelectedBackground { get; init; }
    public Color? SelectedBorderColor { get; init; }
    public Color? SelectedTextColor { get; init; }
    public float? SelectedBorderWidth { get; init; }
    public Thickness? SegmentPadding { get; init; }
    public float? SegmentCornerRadius { get; init; }
    public float? FontSize { get; init; }
    public FontWeight? FontWeight { get; init; }
    public float? IconSize { get; init; }
}
