using HultUI.Core.Elements;
using HultUI.Core.Primitives;

namespace HultUI.Core.Printing;

/// <summary>Which page a header or a footer is made for.</summary>
/// <param name="Number">The page's number, from 1.</param>
/// <param name="Count">How many pages there are.</param>
public readonly record struct PageNumber(int Number, int Count)
{
    public bool IsFirst => Number == 1;
    public bool IsLast => Number == Count;
}

/// <summary>
/// The sheets content is split over, in a PDF (<c>PdfOptions.Pages</c>) or on paper (<c>PrintOptions.Pages</c>): their
/// size, their margins, and what is at the top and bottom of each.
/// </summary>
public sealed record PageSetup
{
    /// <summary>The paper, upright. Null is the paper of the user's region (<see cref="PaperSize.Local"/>) in a PDF, and
    /// what the user picks in the print dialog when printing.</summary>
    public PaperSize? Paper { get; init; }

    /// <summary>Whether the paper lies on its side. In a print dialog the user can change it.</summary>
    public bool Landscape { get; init; }

    /// <summary>What is left empty along each edge of the sheet: ¾ inch (19 mm) unless given. Most printers cannot
    /// print on the outermost 4 to 6 mm. Left and right are the sheet's, in a right-to-left app too.</summary>
    public Thickness Margins { get; init; } = new(72f);

    /// <summary>
    /// Makes what stands at the top of a page, inside the margins: <c>page => Text.New($"Page {page.Number} of {page.Count}")</c>.
    /// The content starts under it. Null, or a function that answers null, leaves the room to the content.
    /// <para>It is asked more than once for a page, as how many pages there are depends on the room it takes.</para>
    /// </summary>
    public Func<PageNumber, Element?>? Header { get; init; }

    /// <summary>Makes what stands at the bottom of a page, inside the margins, as <see cref="Header"/> does for the top.</summary>
    public Func<PageNumber, Element?>? Footer { get; init; }

    /// <summary>The sheet's size, as it lies.</summary>
    public Size PageSize
    {
        get
        {
            var paper = Paper ?? PaperSize.Local;
            return Landscape ? new(paper.Height, paper.Width) : new(paper.Width, paper.Height);
        }
    }

    /// <summary>What the margins leave of the sheet, which a header and a footer take their part of. Content made for the
    /// pages is laid out at its width.</summary>
    public Size ContentSize
    {
        get
        {
            var page = PageSize;
            return new(page.Width - Margins.Horizontal, page.Height - Margins.Vertical);
        }
    }
}
