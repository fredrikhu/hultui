using HultUI.Core.Elements;
using HultUI.Core.Printing;
using HultUI.Core.Styling;
using HultUI.Core.Threading;
using SkiaSharp;

namespace HultUI;

public sealed partial class Window
{
    /// <summary>The pages asked for, made by the next frame. UI thread only.</summary>
    private readonly List<PageJob> _pageJobs = [];

    /// <param name="Source">What to make pages of.</param>
    /// <param name="Setup">The sheets; null for one page of the content's size.</param>
    /// <param name="Wanted">Which of the pages, and how large the content is on them.</param>
    /// <param name="Done">Takes them, on the UI thread, in the frame.</param>
    /// <param name="Failed">Takes what went wrong, or that the window closed first.</param>
    private sealed record PageJob(PageSource Source, PageSetup? Setup, PagesWanted Wanted, Action<MadePages> Done, Action<Exception> Failed);

    /// <summary>
    /// Writes a PDF to <paramref name="path"/>: the window's content, one element of it, or content made for the page.
    /// Text and shapes stay text and shapes, sharp at any size, and the text can be searched and copied. A layout unit is
    /// 1/96 inch, so a box 96 wide is an inch.
    ///
    /// <list type="bullet">
    /// <item>Without <paramref name="content"/>, it is the window's content, without what is open over it (dialogs, menus,
    /// tooltips).</item>
    /// <item>An element the window shows is drawn as it is laid out there. A scroll view is the part in view; its content
    /// element is all of it.</item>
    /// <item>An element in no window is content made for the page: it is laid out at <see cref="PdfOptions.Width"/>, in
    /// <see cref="PdfOptions.Theme"/>, as tall as it comes out, and unmounted once it is written. What it shows has to be
    /// there from the start: a picture still loading is left out.</item>
    /// </list>
    ///
    /// <para>There is one page as large as the content, however long, unless <see cref="PdfOptions.Pages"/> says what
    /// sheets to split it over. A video or a web page the graphics card draws is left out.</para>
    ///
    /// <para>Call it on the UI thread. The pages are drawn in the window's next frame, after its layout, so they have what was
    /// just changed, also when the window is minimized. The task completes once the file is written, whole, in place of any
    /// there was. It fails with what went wrong, or when the window closes first.</para>
    /// </summary>
    /// <exception cref="ArgumentException"><paramref name="content"/> is in another tree than this
    /// window's, or is in this one and <paramref name="options"/> give it a width or a theme.</exception>
    /// <exception cref="InvalidOperationException">The window has no content yet, or the call is on
    /// another thread.</exception>
    public Task SavePdf(string path, Element? content = null, PdfOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        options ??= new PdfOptions();
        var source = SourceOf(content, nameof(SavePdf), new PageLook
        {
            Title = options.Title, Author = options.Author, Width = options.Width, Theme = options.Theme, Background = options.Background,
        });
        path = Path.GetFullPath(path);

        var written = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        MakePages(new PageJob(source, options.Pages, PagesWanted.All, made =>
        {
            source.Dispose();
            _ = Task.Run(() =>
            {
                try
                {
                    using (made.Pdf) WriteWhole(path, made.Pdf!);
                    written.TrySetResult();
                }
                catch (Exception e)
                {
                    written.TrySetException(e);
                }
            });
        }, e =>
        {
            source.Dispose();
            written.TrySetException(e);
        }));
        return written.Task;
    }

    /// <summary>What a call was given to make pages of, checked at once.</summary>
    private PageSource SourceOf(Element? content, string call, PageLook look)
    {
        UIThread.VerifyAccess("Window." + call);
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_root is null) throw new InvalidOperationException("The window has no content yet (SetRoot), so it draws no frame to save.");

        bool shown = content is null || IsShownInWindow(content);
        if (!shown && (content!.Parent is not null || content.IsHosted))
            throw new ArgumentException("The element is in another tree than this window's. Save it from its own window, or make one for the page.", nameof(content));
        if (shown && (look.Width is not null || look.Theme is not null))
            throw new ArgumentException("What the window shows keeps its width and theme. Make an element for the page to give it others.", "options");
        if (look.Width is { } width && !(width > 0f && float.IsFinite(width)))
            throw new ArgumentOutOfRangeException("options", width, "The page's width is not a positive number.");
        return new PageSource(content, shown, look);
    }

    private void MakePages(PageJob job)
    {
        _pageJobs.Add(job);
        _root!.MarkPaintDirty();
    }

    /// <summary>Makes the pages asked for, in a frame whose layout is done.</summary>
    private void RunPageJobs(Theme theme)
    {
        var jobs = _pageJobs.ToArray();
        _pageJobs.Clear();
        foreach (var job in jobs)
        {
            MadePages made;
            try
            {
                if (job.Source is { Shown: true, Content: { } element } && !IsShownInWindow(element))
                    throw new InvalidOperationException("The element left the window before it was saved: a build replaced it, or its overlay closed.");
                made = job.Source.Make(_root!, job.Setup, job.Wanted, theme, Application.LayoutDirection, PlatformWindow.Surface.MeasureContext);
            }
            catch (Exception e)
            {
                job.Failed(e);
                continue;
            }
            job.Done(made);
        }
    }

    /// <summary>What was still waited for when the window went.</summary>
    private void FailPageJobs()
    {
        var jobs = _pageJobs.ToArray();
        _pageJobs.Clear();
        foreach (var job in jobs) job.Failed(new ObjectDisposedException(nameof(Window)));
    }
}
