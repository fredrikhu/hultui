using HultUI.Core.Primitives;

namespace HultUI.Core.Printing;

/// <summary>
/// The system's print dialog, for one window. HultUI gives it a PDF, which every system can print; the dialog
/// gives the printer and the paper.
/// </summary>
internal interface IPrinting
{
    /// <summary>Whether there is a print dialog to show. UI thread; may wait a moment for the system's answer, once.</summary>
    bool IsAvailable { get; }

    /// <summary>Shows the dialog, and sends what the user prints. UI thread. True once the system has the pages, false when
    /// the user cancelled.</summary>
    /// <param name="closed">The window closed: take the dialog away.</param>
    Task<bool> Print(PrintJob job, CancellationToken closed);
}

/// <summary>A platform window that prints on its own, or has its own stand-in: the headless window.</summary>
internal interface IPrintingWindow
{
    IPrinting Printing { get; }
}

/// <param name="title">What the job is called in the printer's queue.</param>
/// <param name="pages">What the app asked for: what the dialog starts with.</param>
/// <param name="make">Makes the pages.</param>
internal sealed class PrintJob(string title, PageSetup pages, Func<PageSetup, PagesWanted, Task<PrintedPages>> make)
{
    public string Title => title;
    public PageSetup Pages => pages;

    /// <summary>Makes the pages for what the user picked, from any thread and as often as they pick something else. The
    /// window makes them in its next frame, so a thread that waits for them cannot be the UI thread.</summary>
    /// <param name="paper">The sheet as it lies: wider than it is tall for landscape.</param>
    /// <param name="unprintable">What the printer leaves empty along the edges, in layout units: the margins are no
    /// smaller.</param>
    /// <param name="wanted">What a dialog leaves to the app.</param>
    public Task<PrintedPages> MakePages(PaperSize paper, Thickness unprintable = default, PagesWanted? wanted = null)
    {
        var margins = pages.Margins;
        return make(pages with
        {
            Paper = paper,
            Landscape = false,
            Margins = new(Math.Max(margins.Top, unprintable.Top), Math.Max(margins.Right, unprintable.Right),
                Math.Max(margins.Bottom, unprintable.Bottom), Math.Max(margins.Left, unprintable.Left)),
        }, wanted ?? PagesWanted.All);
    }
}

/// <summary>What the user picked that the system leaves to the app to do.</summary>
/// <param name="Scale">How large the content is, 1 as it was made: the pages are split anew for it.</param>
/// <param name="Ranges">The pages to print, from 0, the last of each included. Null for all of them.</param>
internal sealed record PagesWanted(float Scale = 1f, IReadOnlyList<(int First, int Last)>? Ranges = null)
{
    public static PagesWanted All { get; } = new();

    /// <summary>What printing fails with when none of the pages the user typed is there. Not told as a cancelled dialog: the user
    /// pressed Print, and nothing comes out.</summary>
    public static InvalidOperationException NotThere() => new("None of the pages picked in the print dialog is in the document.");

    public bool Has(int page)
    {
        if (Ranges is null) return true;
        foreach (var (first, last) in Ranges)
            if (page >= first && page <= last) return true;
        return false;
    }
}

/// <summary>The pages as a PDF, and how many there are in it: none where the user asked for pages that are not there.</summary>
internal readonly record struct PrintedPages(byte[] Pdf, int Count);
