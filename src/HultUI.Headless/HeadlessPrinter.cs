using HultUI.Core.Primitives;
using HultUI.Core.Printing;

namespace HultUI.Headless;

/// <summary>
/// The print dialog for a headless session: nothing opens and nothing is printed, the test says what the user would
/// have picked, and the pages that would have gone to the printer are in <see cref="Printed"/>.
/// <code>
/// session.Window.Printer.EnqueuePrint(PaperSize.Letter);
/// session.Window.GetByText("Print").Click();
/// session.PumpFrames(2);
/// Assert.Equal(2, session.Window.Printer.Printed.Single().PageCount);
/// </code>
/// <para>Unscripted, the user cancels.</para>
/// </summary>
public sealed class HeadlessPrinter : IPrinting
{
    private readonly Queue<Answer?> _scripted = new();
    private readonly List<HeadlessPrintout> _printed = [];

    private sealed record Answer(PaperSize[] Papers, Thickness Unprintable, Exception? Error);

    /// <summary>What <see cref="Window.CanPrint"/> says: false for a system with no print dialog.</summary>
    public bool IsAvailable { get; set; } = true;

    /// <summary>How many times the dialog was opened.</summary>
    public int OpenCount { get; private set; }

    /// <summary>What was printed, the oldest first.</summary>
    public IReadOnlyList<HeadlessPrintout> Printed => _printed;

    /// <summary>The user prints: on the paper the app asked for, or A4, or on <paramref name="paper"/>, which is as it lies
    /// (wider than tall for landscape).</summary>
    /// <param name="paper">What the user picks in the dialog.</param>
    /// <param name="unprintable">What the printer leaves empty along the edges, in layout units.</param>
    public void EnqueuePrint(PaperSize? paper = null, Thickness unprintable = default) =>
        _scripted.Enqueue(new Answer(paper is { } picked ? [picked] : [], unprintable, null));

    /// <summary>The user picks one paper after another, each of which the dialog shows a preview of, and prints on the last.</summary>
    public void EnqueuePrintAfterPreviews(params PaperSize[] papers) => _scripted.Enqueue(new Answer(papers, default, null));

    /// <summary>The user cancels, as when nothing is scripted.</summary>
    public void EnqueueCancel() => _scripted.Enqueue(null);

    /// <summary>The system fails: <see cref="Window.Print"/>'s task fails with <paramref name="error"/>.</summary>
    public void EnqueueFailure(Exception error) => _scripted.Enqueue(new Answer([], default, error));

    async Task<bool> IPrinting.Print(PrintJob job, CancellationToken closed)
    {
        OpenCount++;
        if (!_scripted.TryDequeue(out var answer) || answer is null) return false;
        if (answer.Error is { } error) throw error;
        var papers = answer.Papers;
        if (papers.Length == 0)
        {
            var size = (job.Pages with { Paper = job.Pages.Paper ?? PaperSize.A4 }).PageSize;
            papers = [new PaperSize(size.Width, size.Height)];
        }
        PrintedPages pages = default;
        foreach (var paper in papers) pages = await job.MakePages(paper, answer.Unprintable);
        _printed.Add(new HeadlessPrintout(job.Title, papers[^1], pages.Count, pages.Pdf));
        return true;
    }
}

/// <summary>What a headless session printed.</summary>
/// <param name="Title">What the job is called.</param>
/// <param name="Paper">The sheet, as it lies.</param>
/// <param name="PageCount">How many pages there are.</param>
/// <param name="Pdf">The pages.</param>
public sealed record HeadlessPrintout(string Title, PaperSize Paper, int PageCount, byte[] Pdf);
