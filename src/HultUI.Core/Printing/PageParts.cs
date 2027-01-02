namespace HultUI.Core.Printing;

/// <summary>
/// Where an element that draws its own content can be split over pages
/// (<see cref="Elements.Element.AddPageParts"/>): the parts that each stay whole, from the top down.
/// </summary>
public sealed class PageParts
{
    internal readonly record struct Part(float Top, float Bottom, bool WithNext);

    internal List<Part> Items { get; } = [];

    /// <summary>A part that is not cut, unless it is taller than a page.</summary>
    /// <param name="top">Where it starts, from the top of the element's border box.</param>
    /// <param name="height">How tall it is.</param>
    /// <param name="withNext">Whether it stays on one page with the part after it.</param>
    public void Add(float top, float height, bool withNext = false)
    {
        if (!(height >= 0f) || !float.IsFinite(top) || !float.IsFinite(height))
            throw new ArgumentOutOfRangeException(nameof(height), height, "A part of a page has a place and a height.");
        Items.Add(new Part(top, top + height, withNext));
    }

    /// <summary>The lines of a paragraph: neither its first line nor its last is left alone on a page.</summary>
    internal void AddLines(IReadOnlyList<Rendering.TextLineBox> lines, float top, bool together = false)
    {
        for (int i = 0; i < lines.Count; i++)
            Add(top + lines[i].OffsetY, lines[i].Height, together || i == 0 && lines.Count > 1 || i == lines.Count - 2);
    }
}
