using HultUI.Core.Primitives;
using HultUI.Core.Styling;

namespace HultUI.Charts;

/// <summary>The mark a series' points are drawn with, so colour is never the only difference
/// between two series.</summary>
public enum MarkerShape
{
    Circle,
    Square,
    Diamond,
    Triangle,
    TriangleDown,
    Cross,
    Plus,
    Ring,
}

/// <summary>Whether a compared value moved, and which way: drawn in the theme's change colours.</summary>
public enum Change
{
    None,
    Faster,
    Slower,
}

/// <summary>
/// What charts look like (CHARTS.md §7), derived from the theme's palette as
/// <see cref="DropdownTheme"/> is: read with <c>theme.Get&lt;ChartTheme&gt;()</c>, replaced with
/// <c>theme.With(...)</c>, and laid over by one chart's <see cref="ChartStyle"/>.
/// <para>The series palette has eight colours, each moved toward black or white until it has 3:1
/// contrast with the theme's background and surface, so it holds in light and dark schemes alike.
/// Each series also has a <see cref="MarkerShape"/>.</para>
/// </summary>
public sealed class ChartTheme : IThemeExtension<ChartTheme>
{
    /// <summary>The hues the palette starts from: blue, orange, green, purple, cyan, pink, lime,
    /// brown. Red is left out, as the colour of "slower".</summary>
    internal static readonly Color[] BaseSeries =
    [
        new(59, 130, 246), new(245, 158, 11), new(16, 185, 129), new(139, 92, 246),
        new(6, 182, 212), new(236, 72, 153), new(132, 204, 22), new(180, 120, 60),
    ];

    private static readonly MarkerShape[] DefaultMarkers =
    [
        MarkerShape.Circle, MarkerShape.Square, MarkerShape.Diamond, MarkerShape.Triangle,
        MarkerShape.TriangleDown, MarkerShape.Cross, MarkerShape.Plus, MarkerShape.Ring,
    ];

    /// <summary>The 8 series colours, in order.</summary>
    public IReadOnlyList<Color> Series { get; init; } = BaseSeries;

    /// <summary>The marker of each series, in the same order as <see cref="Series"/>.</summary>
    public IReadOnlyList<MarkerShape> Markers { get; init; } = DefaultMarkers;

    /// <summary>A value that got faster (or smaller, where smaller is better).</summary>
    public Color Faster { get; init; } = new(22, 163, 74);

    /// <summary>A value that got slower.</summary>
    public Color Slower { get; init; } = new(220, 38, 38);

    /// <summary>A value that did not change past the compare rule.</summary>
    public Color Unchanged { get; init; } = new(100, 116, 139);

    /// <summary>The chart's own background, behind the plot; transparent shows what is under it.</summary>
    public Color Background { get; init; } = Color.Transparent;

    /// <summary>The axis lines and the baseline.</summary>
    public Color AxisColor { get; init; } = new(148, 163, 184);

    /// <summary>The grid lines at each tick.</summary>
    public Color GridColor { get; init; } = new(226, 232, 240);

    /// <summary>The grid's dash pattern, on and off lengths; empty draws solid lines.</summary>
    public IReadOnlyList<float> GridDashes { get; init; } = [3f, 3f];

    /// <summary>Tick labels and axis titles.</summary>
    public Color TickTextColor { get; init; } = new(100, 116, 139);

    /// <summary>Bar labels, group headings and the chart's own text.</summary>
    public Color TextColor { get; init; } = new(15, 23, 42);

    public float TickFontSize { get; init; } = 11f;
    public float LabelFontSize { get; init; } = 12f;

    /// <summary>The error bars' whiskers.</summary>
    public Color ErrorBarColor { get; init; } = new(15, 23, 42, 170);

    /// <summary>Laid over the bar or point under the pointer.</summary>
    public Color HoverColor { get; init; } = new(15, 23, 42, 20);

    /// <summary>The ring around the selected bar or point.</summary>
    public Color SelectedColor { get; init; } = new(79, 70, 229);

    /// <summary>The ring around the keyboard's current point while the chart has focus.</summary>
    public Color FocusColor { get; init; } = new(59, 130, 246, 180);

    /// <summary>The height of one bar's band, the bar and the gap around it.</summary>
    public float BarBand { get; init; } = 24f;

    /// <summary>How much of its band a bar fills, 0 to 1.</summary>
    public float BarFill { get; init; } = 0.7f;

    public float BarCornerRadius { get; init; } = 2f;

    /// <summary>The space a group heading takes above its bars.</summary>
    public float GroupHeading { get; init; } = 26f;

    public float LineWidth { get; init; } = 2f;
    public float MarkerSize { get; init; } = 7f;

    /// <summary>Space inside the chart's box around the plot and its axes.</summary>
    public float Padding { get; init; } = 8f;

    /// <summary>The height of one level of a flame graph.</summary>
    public float FlameRowHeight { get; init; } = 20f;

    /// <summary>The colour of a reference line (a percentile, a mean) and its label.</summary>
    public Color RuleColor { get; init; } = new(15, 23, 42, 150);

    public static ChartTheme CreateDefault(Theme theme)
    {
        var bg = theme.Background;
        var surface = theme.Surface;
        var series = new Color[BaseSeries.Length];
        for (int i = 0; i < series.Length; i++)
            series[i] = ColorContrast.Readable(BaseSeries[i], 3, bg, surface);
        bool dark = ColorContrast.Luminance(bg) < 0.4;
        return new ChartTheme
        {
            Series = series,
            Faster = ColorContrast.Readable(new Color(22, 163, 74), 3, bg, surface),
            Slower = ColorContrast.Readable(theme.Danger, 3, bg, surface),
            Unchanged = ColorContrast.Readable(theme.Secondary, 3, bg, surface),
            AxisColor = ChartColors.Mix(theme.Border, theme.TextColor, 0.25),
            GridColor = theme.Border,
            TickTextColor = ColorContrast.Readable(theme.Secondary, 4.5, bg),
            TextColor = theme.TextColor,
            ErrorBarColor = ChartColors.WithAlpha(theme.TextColor, 0.7),
            HoverColor = ChartColors.WithAlpha(theme.TextColor, dark ? 0.12 : 0.08),
            SelectedColor = theme.Primary,
            FocusColor = theme.FocusRing,
            RuleColor = ChartColors.WithAlpha(theme.TextColor, 0.6),
        };
    }

    /// <summary>The colour of series <paramref name="index"/>, the palette repeating past eight.</summary>
    public Color SeriesColor(int index) => Series.Count == 0 ? TextColor : Series[(index % Series.Count + Series.Count) % Series.Count];

    /// <summary>The marker of series <paramref name="index"/>, repeating past eight.</summary>
    public MarkerShape SeriesMarker(int index) => Markers.Count == 0 ? MarkerShape.Circle : Markers[(index % Markers.Count + Markers.Count) % Markers.Count];

    /// <summary>The colour a change is drawn in.</summary>
    public Color ChangeColor(Change change) => change switch
    {
        Change.Faster => Faster,
        Change.Slower => Slower,
        _ => Unchanged,
    };

    /// <summary>
    /// This theme with one chart's <see cref="ChartStyle"/> laid over it: every knob the style
    /// names replaces the theme's, every null keeps it. The same instance back when there is no
    /// style.
    /// </summary>
    public ChartTheme Resolve(ChartStyle? style) => style is null ? this : new ChartTheme
    {
        Series = style.Series ?? Series,
        Markers = style.Markers ?? Markers,
        Faster = style.Faster ?? Faster,
        Slower = style.Slower ?? Slower,
        Unchanged = style.Unchanged ?? Unchanged,
        Background = style.Background ?? Background,
        AxisColor = style.AxisColor ?? AxisColor,
        GridColor = style.GridColor ?? GridColor,
        GridDashes = style.GridDashes ?? GridDashes,
        TickTextColor = style.TickTextColor ?? TickTextColor,
        TextColor = style.TextColor ?? TextColor,
        TickFontSize = style.TickFontSize ?? TickFontSize,
        LabelFontSize = style.LabelFontSize ?? LabelFontSize,
        ErrorBarColor = style.ErrorBarColor ?? ErrorBarColor,
        HoverColor = style.HoverColor ?? HoverColor,
        SelectedColor = style.SelectedColor ?? SelectedColor,
        FocusColor = style.FocusColor ?? FocusColor,
        BarBand = style.BarBand ?? BarBand,
        BarFill = style.BarFill ?? BarFill,
        BarCornerRadius = style.BarCornerRadius ?? BarCornerRadius,
        GroupHeading = style.GroupHeading ?? GroupHeading,
        LineWidth = style.LineWidth ?? LineWidth,
        MarkerSize = style.MarkerSize ?? MarkerSize,
        Padding = style.Padding ?? Padding,
        FlameRowHeight = style.FlameRowHeight ?? FlameRowHeight,
        RuleColor = style.RuleColor ?? RuleColor,
    };
}

/// <summary>What one chart looks like, every knob optional: a null keeps the theme's
/// (<see cref="ChartTheme.Resolve"/>).</summary>
public sealed record ChartStyle
{
    public IReadOnlyList<Color>? Series { get; init; }
    public IReadOnlyList<MarkerShape>? Markers { get; init; }
    public Color? Faster { get; init; }
    public Color? Slower { get; init; }
    public Color? Unchanged { get; init; }
    public Color? Background { get; init; }
    public Color? AxisColor { get; init; }
    public Color? GridColor { get; init; }
    public IReadOnlyList<float>? GridDashes { get; init; }
    public Color? TickTextColor { get; init; }
    public Color? TextColor { get; init; }
    public float? TickFontSize { get; init; }
    public float? LabelFontSize { get; init; }
    public Color? ErrorBarColor { get; init; }
    public Color? HoverColor { get; init; }
    public Color? SelectedColor { get; init; }
    public Color? FocusColor { get; init; }
    public float? BarBand { get; init; }
    public float? BarFill { get; init; }
    public float? BarCornerRadius { get; init; }
    public float? GroupHeading { get; init; }
    public float? LineWidth { get; init; }
    public float? MarkerSize { get; init; }
    public float? Padding { get; init; }
    public float? FlameRowHeight { get; init; }
    public Color? RuleColor { get; init; }
}
