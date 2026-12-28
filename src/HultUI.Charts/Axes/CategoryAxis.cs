namespace HultUI.Charts;

/// <summary>
/// The axis of a bar chart's labels: one band per bar. A label longer than
/// <see cref="LabelWidth"/> ends in an ellipsis; the tooltip and the screen reader give it whole.
/// </summary>
public sealed class CategoryAxis
{
    private CategoryAxis(string? title, float? labelWidth)
    {
        TitleText = title;
        LabelWidth = labelWidth;
    }

    /// <summary>Labels as wide as the longest needs, up to 40 % of the chart.</summary>
    public static CategoryAxis Auto() => new(null, null);

    /// <summary>The axis's title, read as part of the chart's description; null for none.</summary>
    public string? TitleText { get; }

    /// <summary>The width the labels get, or null for as wide as the longest needs, up to 40 % of the
    /// chart.</summary>
    public float? LabelWidth { get; }

    /// <summary>This axis with a title.</summary>
    public CategoryAxis Title(string? title) => new(title, LabelWidth);

    /// <summary>This axis with labels <paramref name="width"/> wide.</summary>
    public CategoryAxis Width(float width) => new(TitleText, width);
}
