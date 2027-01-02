using HultUI.Core.Elements;
using HultUI.Core.Printing;
using HultUI.Core.Threading;

namespace HultUI;

public sealed partial class Window
{
    private IPrinting? _printing;
    private bool _printingLooked;
    /// <summary>What is being printed: the dialog is open, or the pages are on their way.</summary>
    private PrintRun? _printRun;

    /// <summary>
    /// Whether the system has a print dialog for this window. False on Linux without the desktop portal's
    /// (<c>org.freedesktop.portal.Print</c>) and in Godot; an app can offer <see cref="SavePdf"/> there instead. The first
    /// read on Linux asks the portal and waits up to a quarter of a second. UI thread.
    /// </summary>
    public bool CanPrint => !_disposed && Printing is { IsAvailable: true };

    private IPrinting? Printing
    {
        get
        {
            if (!_printingLooked)
            {
                _printingLooked = true;
                _printing = SystemPrinting.For(PlatformWindow);
            }
            return _printing;
        }
    }

    /// <summary>
    /// Shows the system's print dialog and prints on what the user picks there: the window's content, one element of it, or
    /// content made for the page, as <see cref="SavePdf"/> takes it. It is split over the pages as
    /// <see cref="PdfOptions.Pages"/> does, for the paper picked, and again when the user picks another.
    ///
    /// <para>The task answers true once the system has the pages, and false when the user cancelled. It fails with what went
    /// wrong, or when the window closes first. What happens at the printer after that (no paper, a cancelled job) is the
    /// system's to tell.</para>
    ///
    /// <para>Content made for the page stays in use until the task is done. An element the window shows is printed as it is
    /// when the dialog asks for the pages, so what changes while it is open shows.</para>
    ///
    /// <para>Call it on the UI thread. A second call while the window's dialog is open answers false.</para>
    /// </summary>
    /// <exception cref="NotSupportedException">There is no print dialog (<see cref="CanPrint"/>).</exception>
    /// <exception cref="ArgumentException"><paramref name="content"/> is in another tree than this window's, or is in this
    /// one and <paramref name="options"/> give it a width or a theme.</exception>
    /// <exception cref="InvalidOperationException">The window has no content yet, or the call is on another thread.</exception>
    public Task<bool> Print(Element? content = null, PrintOptions? options = null)
    {
        options ??= new PrintOptions();
        if (_printRun is not null) return Task.FromResult(false);
        var source = SourceOf(content, nameof(Print), new PageLook
        {
            Title = options.Title ?? Title, Width = options.Width, Theme = options.Theme, Background = options.Background, OnPaper = true,
        });
        if (!CanPrint)
            throw new NotSupportedException("The system has no print dialog for this window (Window.CanPrint).");

        var run = _printRun = new PrintRun(source);
        _ = Run(run, new PrintJob(options.Title ?? Title, options.Pages, (setup, wanted) => PagesToPrint(run, setup, wanted)));
        return run.Done.Task;
    }

    private sealed class PrintRun(PageSource source)
    {
        public PageSource Source => source;
        public TaskCompletionSource<bool> Done { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public CancellationTokenSource Closed { get; } = new();
    }

    private async Task Run(PrintRun run, PrintJob job)
    {
        bool printed = false;
        Exception? wrong = null;
        try
        {
            printed = await _printing!.Print(job, run.Closed.Token).ConfigureAwait(false);
        }
        catch (Exception e)
        {
            wrong = e;
        }
        if (!Application.PostUnlessGone(End)) End();

        void End()
        {
            run.Source.Dispose();
            if (_printRun == run) _printRun = null;
            if (wrong is not null) run.Done.TrySetException(wrong);
            else run.Done.TrySetResult(printed);
        }
    }

    /// <summary>The pages for one paper, made in the next frame. Any thread.</summary>
    private Task<PrintedPages> PagesToPrint(PrintRun run, PageSetup setup, PagesWanted wanted)
    {
        var made = new TaskCompletionSource<PrintedPages>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!Application.PostUnlessGone(Ask)) Gone();
        return made.Task;

        void Ask()
        {
            // The dialog can ask after it was cancelled.
            if (_disposed || _printRun != run) Gone();
            else MakePages(new PageJob(run.Source, setup, wanted, pages =>
            {
                using (pages.Pdf) made.TrySetResult(new PrintedPages(pages.Pdf?.ToArray() ?? [], pages.Count));
            }, e => made.TrySetException(e)));
        }

        void Gone() => made.TrySetException(new ObjectDisposedException(nameof(Window)));
    }

    /// <summary>The window goes: its dialog with it.</summary>
    private void FailPrint()
    {
        if (_printRun is not { } run) return;
        run.Done.TrySetException(new ObjectDisposedException(nameof(Window)));
        run.Closed.Cancel();
    }
}
