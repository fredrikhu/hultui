using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using System.Runtime.Versioning;
using HultUI.Core.Platform;
using HultUI.Core.Primitives;
using HultUI.Core.Printing;
using HultUI.WindowsPrintDialog;
using HultUI.WindowsToasts;

namespace HultUI;

/// <summary>
/// Windows' print dialog, with its preview (Windows.Graphics.Printing, for a desktop window). The pages are a PDF as
/// everywhere, which Windows' own reader (Windows.Data.Pdf) draws for the preview and for the printer.
/// </summary>
/// <remarks>The dialog asks for the pages on its own threads, and again for each paper the user tries. Copies, both sides,
/// colour and the order are for the printer; a range of pages is for the app.</remarks>
[SupportedOSPlatform("windows")]
internal sealed class WindowsPrinting(IWin32WindowHandle window) : IPrinting
{
    private const string ManagerClass = "Windows.Graphics.Printing.PrintManager";

    private static readonly Lazy<bool> s_supported = new(() =>
    {
        try
        {
            WinRt.Factory<IPrintManagerStatic2>(ManagerClass, typeof(IPrintManagerStatic2).GUID).IsSupported(out byte supported);
            return supported != 0;
        }
        catch (Exception)
        {
            return false;   // a Windows from before 2016, or a Server without it
        }
    });

    public bool IsAvailable => window.Hwnd != 0 && s_supported.Value;

    public Task<bool> Print(PrintJob job, CancellationToken closed) => new Dialog(job).Show(WindowsApi.RootOf(window.Hwnd), closed);

    /// <summary>One time the dialog is open.</summary>
    private sealed class Dialog
    {
        private readonly PrintJob _job;
        private readonly TaskCompletionSource<bool> _done = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly PrintedDocument _document;
        // Held while the dialog is open: what it tells comes through this.
        private volatile ComRef<IPrintTask>? _task;
        private readonly WindowsPrintDialog.EventHandler _requested, _sourceRequested, _completed;

        public Dialog(PrintJob job)
        {
            _job = job;
            _document = new(job);
            _requested = new(Requested);
            _sourceRequested = new(GiveSource);
            _completed = new(Completed);
        }

        /// <summary>UI thread, and back on it after each wait: the manager is the window's.</summary>
        public async Task<bool> Show(nint window, CancellationToken closed)
        {
            var interop = WinRt.Factory<IPrintManagerInterop>(ManagerClass, typeof(IPrintManagerInterop).GUID);
            interop.GetForWindow(window, typeof(IPrintManager).GUID, out nint made);
            using var manager = WindowsApi.Take<IPrintManager>(made);
            manager.It.add_PrintTaskRequested(_requested, out long cookie);
            try
            {
                interop.ShowPrintUIForWindowAsync(window, new("cdb5efb3-5788-509d-9be1-71ccb8a3362a"), out made);   // IAsyncOperation<bool>
                using var showing = new Com(made);
                using (closed.Register(() => _done.TrySetCanceled(closed)))
                {
                    var shown = WindowsApi.Completed(showing, typeof(IBooleanCompletedHandler).GUID);
                    if (await Task.WhenAny(shown, _done.Task) == shown)
                    {
                        await shown;
                        if (!WindowsApi.Answer(showing) && _task is null)
                            throw new IOException("Windows could not show its print dialog.");
                    }
                    return await _done.Task;
                }
            }
            catch (COMException e)
            {
                throw new IOException("Windows could not show its print dialog.", e);
            }
            finally
            {
                manager.It.remove_PrintTaskRequested(cookie);
                _task?.Dispose();
                _requested.Dispose();
                _sourceRequested.Dispose();
                _completed.Dispose();
                // Not here: a call from the dialog can have the document, and wait for this thread to make pages.
                _ = Task.Run(_document.Dispose);
            }
        }

        private void Requested(nint args)
        {
            try
            {
                using var asked = WindowsApi.Borrow<IPrintTaskRequestedEventArgs>(args);
                asked.It.get_Request(out nint made);
                using var request = WindowsApi.Take<IPrintTaskRequest>(made);
                // The queue has to call it something.
                using var title = new HString(_job.Title is { Length: > 0 } given ? given : Path.GetFileNameWithoutExtension(Environment.ProcessPath) ?? "HultUI");
                request.It.CreatePrintTask(title.Handle, _sourceRequested, out made);
                var task = _task = WindowsApi.Take<IPrintTask>(made);
                task.It.add_Completed(_completed, out _);
                task.It.get_Options(out made);
                using var options = WindowsApi.Take<IPrintTaskOptionsCore>(made);
                StartWith(options.It);
            }
            catch (Exception e)
            {
                _done.TrySetException(e);
                throw;
            }
        }

        private void GiveSource(nint args)
        {
            using var asked = WindowsApi.Borrow<IPrintTaskSourceRequestedArgs>(args);
            asked.It.SetSource(_document);
        }

        private void Completed(nint args)
        {
            try
            {
                using var told = WindowsApi.Borrow<IPrintTaskCompletedEventArgs>(args);
                told.It.get_Completion(out var completion);
                if (completion == PrintTaskCompletion.Submitted) _done.TrySetResult(true);
                else if (_document.Wrong is { } wrong and not COMException) _done.TrySetException(wrong);
                else if (completion == PrintTaskCompletion.Failed || _document.Wrong is not null)
                    _done.TrySetException(new IOException("Windows could not print the pages.", _document.Wrong));
                else _done.TrySetResult(false);
            }
            catch (Exception e)
            {
                _done.TrySetException(e);
            }
        }

        /// <summary>What the dialog starts with, and what it lets the user pick.</summary>
        private void StartWith(IPrintTaskOptionsCore options)
        {
            const int portrait = 3, landscape = 5;
            Try(() =>
            {
                var start = (IPrintTaskOptionsCoreProperties)options;
                start.put_Orientation(_job.Pages.Landscape ? landscape : portrait);
                if (MediaSize(_job.Pages.Paper) is { } size) start.put_MediaSize(size);
            });
            Try(() =>
            {
                ((IPrintTaskOptions2)options).get_PageRangeOptions(out nint made);
                using var ranges = WindowsApi.Take<IPrintPageRangeOptions>(made);
                ranges.It.put_AllowCustomSetOfPages(1);
            });
            Try(() =>
            {
                const string names = "Windows.Graphics.Printing.StandardPrintTaskOptions";
                ((IPrintTaskOptionsCoreUIConfiguration)options).get_DisplayedOptions(out nint made);
                using var shown = WindowsApi.Take<IStringVector>(made);
                var standard = WinRt.Factory<IStandardPrintTaskOptionsStatic>(names, typeof(IStandardPrintTaskOptionsStatic).GUID);
                shown.It.Clear();
                standard.get_Copies(out nint name);
                Show(name);
                Try(() =>
                {
                    WinRt.Factory<IStandardPrintTaskOptionsStatic3>(names, typeof(IStandardPrintTaskOptionsStatic3).GUID).get_CustomPageRanges(out nint pages);
                    Show(pages);
                });
                standard.get_Orientation(out name);
                Show(name);
                standard.get_MediaSize(out name);
                Show(name);
                standard.get_ColorMode(out name);
                Show(name);
                standard.get_Duplex(out name);
                Show(name);

                void Show(nint option)
                {
                    try
                    {
                        shown.It.Append(option);
                    }
                    finally
                    {
                        WinRt.Take(option);
                    }
                }
            });

            // A printer without the paper, or an older Windows without the choice: the dialog opens all the same.
            static void Try(Action set)
            {
                try
                {
                    set();
                }
                catch (Exception e) when (e is COMException or InvalidCastException or ArgumentException)
                {
                }
            }
        }

        /// <summary>PrintMediaSize, for the papers HultUI has names for.</summary>
        private static int? MediaSize(PaperSize? paper) =>
            paper == PaperSize.A4 ? 12 : paper == PaperSize.A3 ? 9 : paper == PaperSize.A5 ? 15 : paper == PaperSize.Letter ? 113
            : paper == PaperSize.Legal ? 111 : paper == PaperSize.Tabloid ? 130 : null;
    }
}

/// <summary>What the dialog prints: called on its threads, never the UI thread, which makes the pages these calls wait for.</summary>
[GeneratedComClass, SupportedOSPlatform("windows")]
internal sealed unsafe partial class PrintedDocument(PrintJob job) : AgileObject, IPrintDocumentSource, IPrintDocumentPageSource,
    IPrintPreviewPageCollection, IDisposable
{
    private readonly Lock _gate = new();
    private PrintJob? _job = job;
    private Com? _preview;
    private PageDrawing? _drawing;
    private PdfPages? _pages;
    private (PaperSize, Thickness) _pagesFor;
    private bool _disposed;

    /// <summary>What went wrong with the pages. The dialog only says that there is nothing to print.</summary>
    public volatile Exception? Wrong;

    void IPrintDocumentPageSource.GetPreviewPageCollection(nint target, out IPrintPreviewPageCollection pages)
    {
        // IPrintDocumentPackageTarget.GetPackageTarget: the preview's type is named by its own IID.
        Guid preview = new("1a6dd0ad-1e2a-4e99-a5ba-91f17818290e");
        nint made;
        WinRt.Check(((delegate* unmanaged[Stdcall]<nint, Guid*, Guid*, nint*, int>)(*(void***)target)[4])(target, &preview, &preview, &made),
            "IPrintDocumentPackageTarget.GetPackageTarget");
        lock (_gate)
        {
            _preview?.Dispose();
            _preview = new(made);
            if (_disposed) _preview.Dispose();
        }
        pages = this;
    }

    void IPrintPreviewPageCollection.Paginate(uint page, nint options) => Do(() =>
    {
        var pages = Pages(Sheet(options));
        if (_preview is not { } preview) return;
        WinRt.Check(((delegate* unmanaged[Stdcall]<nint, int>)preview[5])(preview), "IPrintPreviewDxgiPackageTarget.InvalidatePreview");
        const int final = 0;
        WinRt.Check(((delegate* unmanaged[Stdcall]<nint, int, uint, int>)preview[3])(preview, final, (uint)pages.Count),
            "IPrintPreviewDxgiPackageTarget.SetJobPageCount");
    });

    void IPrintPreviewPageCollection.MakePage(uint page, float width, float height) => Do(() =>
    {
        if (_preview is not { } preview || _pages is not { } pages || !(width > 0f && height > 0f)) throw new COMException("No preview.", Aborted);
        if (page == uint.MaxValue) page = 1;   // JOB_PAGE_APPLICATION_DEFINED: whichever page the app would show first
        using var drawn = pages.Page((int)page - 1);
        Drawing.Preview(drawn, preview, page, width, height);
    });

    void IPrintDocumentPageSource.MakeDocument(nint options, nint target) => Do(() =>
    {
        try
        {
            var sheet = Sheet(options);
            var pages = Pages(sheet);
            var ranges = new PagesWanted(Ranges: Ranges(options));
            int[] wanted = [.. Enumerable.Range(0, pages.Count).Where(ranges.Has)];
            if (wanted.Length == 0) throw PagesWanted.NotThere();
            Drawing.Print(pages, wanted, target, sheet);
        }
        catch
        {
            // IPrintDocumentPackageTarget.Cancel: no half of a job stays in the queue.
            ((delegate* unmanaged[Stdcall]<nint, int>)(*(void***)target)[5])(target);
            throw;
        }
    });

    private const int Aborted = unchecked((int)0x80004004);   // E_ABORT

    /// <summary>One call at a time: they come on several threads.</summary>
    private void Do(Action action)
    {
        lock (_gate)
        {
            if (_disposed) throw new COMException("The dialog is closed.", Aborted);
            try
            {
                action();
            }
            catch (Exception e) when (e is not COMException { HResult: Aborted })
            {
                Wrong ??= e;
                throw;
            }
        }
    }

    private PageDrawing Drawing => _drawing ??= new();

    private static PrintPageDescription Sheet(nint options)
    {
        using var picked = WindowsApi.Borrow<IPrintTaskOptionsCore>(options);
        picked.It.GetPageDescription(1, out var sheet);
        return sheet;
    }

    /// <summary>The pages for the sheet picked: what the user sees in the preview is what is printed.</summary>
    private PdfPages Pages(in PrintPageDescription sheet)
    {
        var (paper, unprintable) = Paper(sheet);
        if (_pages is { } made && _pagesFor == (paper, unprintable)) return made;
        var printed = _job!.MakePages(paper, unprintable).GetAwaiter().GetResult();
        var pages = new PdfPages(printed.Pdf);
        _pages?.Dispose();
        (_pages, _pagesFor) = (pages, (paper, unprintable));
        return pages;
    }

    internal static (PaperSize Paper, Thickness Unprintable) Paper(in PrintPageDescription sheet) =>
        (new(sheet.Width, sheet.Height), new(Math.Max(0f, sheet.PrintableY),
            Math.Max(0f, sheet.Width - sheet.PrintableX - sheet.PrintableWidth),
            Math.Max(0f, sheet.Height - sheet.PrintableY - sheet.PrintableHeight), Math.Max(0f, sheet.PrintableX)));

    /// <summary>The pages the user typed: none for all of them.</summary>
    private static List<(int First, int Last)>? Ranges(nint options)
    {
        using var all = WindowsApi.Borrow<IPrintTaskOptionsCore>(options);
        if (all.It is not IPrintTaskOptions2 more) return null;
        more.get_CustomPageRanges(out nint made);
        using var picked = WindowsApi.Take<IPrintPageRangeVector>(made);
        picked.It.get_Size(out uint count);
        if (count == 0) return null;
        var ranges = new List<(int, int)>();
        for (uint i = 0; i < count; i++)
        {
            picked.It.GetAt(i, out made);
            using var range = WindowsApi.Take<IPrintPageRange>(made);
            range.It.get_FirstPageNumber(out int first);
            range.It.get_LastPageNumber(out int last);
            ranges.Add((first - 1, last - 1));
        }
        return ranges;
    }

    /// <summary>Lets go of everything, the app's content with the job: Windows can keep this object long after the dialog has closed.</summary>
    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            _preview?.Dispose();
            _pages?.Dispose();
            _drawing?.Dispose();
            (_job, _preview, _pages, _drawing) = (null, null, null, null);
        }
    }

    // IInspectable, which a WinRT object is: no more to tell.
    public void GetIids(out uint count, out nint iids) => (count, iids) = (0, 0);
    public void GetRuntimeClassName(out nint name) => name = 0;
    public void GetTrustLevel(out int level) => level = 0;
}
