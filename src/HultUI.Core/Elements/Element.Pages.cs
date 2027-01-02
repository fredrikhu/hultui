using HultUI.Core.Layout;
using HultUI.Core.Printing;
using HultUI.Core.Rendering;

namespace HultUI.Core.Elements;

// What an element says about the pages its content is split over (docs/PDF.md). Nothing here is read on screen.
public abstract partial class Element
{
    internal PageRules PageRules
    {
        get => _extras is { } extras ? extras.Pages : PageRules.None;
        private set { if (PageRules != value) MakeExtras().Pages = value; }
    }

    private void SetPageRule(PageRules rule, bool on) => PageRules = on ? PageRules | rule : PageRules & ~rule;

    /// <summary>Whether the element starts on a new page, where content is split over pages: a chapter.</summary>
    public bool StartsPage
    {
        get => PageRules.HasFlag(PageRules.StartsPage);
        set => SetPageRule(PageRules.StartsPage, value);
    }

    /// <summary>
    /// Whether the element stays on one page, where content is split over pages and it is no taller than one. True
    /// for a card or a figure with its caption. False lets even a small one be split. Null, as it is unless set, splits
    /// between and inside what it holds, but keeps whole what stands side by side (a table's row) and a box with a fill
    /// or a border, up to a quarter of a page.
    /// </summary>
    public bool? KeepTogether
    {
        get => PageRules.HasFlag(PageRules.KeptTogether) ? true : PageRules.HasFlag(PageRules.MayBeSplit) ? false : null;
        set
        {
            SetPageRule(PageRules.KeptTogether, value == true);
            SetPageRule(PageRules.MayBeSplit, value == false);
        }
    }

    /// <summary>Whether the element is never the last on its page, where content is split over pages and something comes
    /// after it: a title over a table. A heading (<see cref="HeadingLevel"/>) stays with what follows without it.</summary>
    public bool KeepWithNext
    {
        get => PageRules.HasFlag(PageRules.KeptWithNext);
        set => SetPageRule(PageRules.KeptWithNext, value);
    }

    /// <summary>
    /// Whether the element is drawn again at the top of every further page that the rest of its parent goes on to,
    /// where content is split over pages: a table's header. One taller than half a page is drawn once.
    /// </summary>
    public bool RepeatOnPages
    {
        get => PageRules.HasFlag(PageRules.OnEveryPage);
        set => SetPageRule(PageRules.OnEveryPage, value);
    }

    /// <summary>
    /// Says where an element that draws its own content can be split over pages, and is asked as the pages are made, after
    /// layout. One that adds no part stays whole, and is cut at the page's edge when it is taller than a page. Each part is
    /// drawn by <see cref="Render"/>, which then draws everything, under a clip that shows the page's parts.
    /// <para>Only an element without children is asked: another is split between and inside them.</para>
    /// </summary>
    /// <param name="parts">Takes the parts, from the top down.</param>
    /// <param name="ctx">What the element will be drawn with, to measure text with. Nothing can be drawn with it here.</param>
    protected internal virtual void AddPageParts(PageParts parts, IRenderContext ctx) { }

    /// <summary>Moves the laid out box for as long as pages are drawn: nobody is told, and it is put back.</summary>
    internal void MoveForPages(in LayoutResult layout) => _layout = layout;
}
