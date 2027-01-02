using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Rendering;
using HultUI.Core.Styling;
using HultUI.Core.Threading;
using HultUI.Rendering.Skia;
using SkiaSharp;

namespace HultUI;

public sealed partial class Window
{
    /// <summary>What <see cref="SavePdf"/> was asked for, written by the next frame. UI thread only.</summary>
    private readonly List<PdfSave> _pdfSaves = [];

    private sealed record PdfSave(string Path, Element? Content, bool Shown, PdfOptions Options, TaskCompletionSource Done);

    /// <summary>
    /// Writes a PDF of one page to <paramref name="path"/>: the window's content, one element of it, or
    /// content made for the page. Text and shapes stay text and shapes, sharp at any size, and the
    /// text can be searched and copied. A layout unit is 1/96 inch, so a box 96 wide is an inch.
    ///
    /// <list type="bullet">
    /// <item>Without <paramref name="content"/>, the page is the window's content, without what is
    /// open over it (dialogs, menus, tooltips).</item>
    /// <item>An element the window shows is drawn as it is laid out there, on a page of its size. A
    /// scroll view is the part in view; its content element is all of it.</item>
    /// <item>An element in no window is content made for the page: it is laid out at
    /// <see cref="PdfOptions.Width"/>, in <see cref="PdfOptions.Theme"/>, on a page as tall as it
    /// comes out, and unmounted once it is written. What it shows has to be there from the start:
    /// a picture still loading is left out.</item>
    /// </list>
    ///
    /// <para>There is always one page, however long: nothing is split over sheets. A video or a web
    /// page the graphics card draws is left out.</para>
    ///
    /// <para>Call it on the UI thread. The page is drawn in the window's next frame, after its layout,
    /// so it has what was just changed, also when the window is minimized. The task completes once
    /// the file is written, whole, in place of any there was. It fails with what went wrong, or when
    /// the window closes first.</para>
    /// </summary>
    /// <exception cref="ArgumentException"><paramref name="content"/> is in another tree than this
    /// window's, or is in this one and <paramref name="options"/> give it a width or a theme.</exception>
    /// <exception cref="InvalidOperationException">The window has no content yet, or the call is on
    /// another thread.</exception>
    public Task SavePdf(string path, Element? content = null, PdfOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        UIThread.VerifyAccess("Window.SavePdf");
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_root is null) throw new InvalidOperationException("The window has no content yet (SetRoot), so it draws no frame to save.");

        options ??= new PdfOptions();
        bool shown = content is null || IsShownInWindow(content);
        if (!shown && (content!.Parent is not null || content.IsHosted))
            throw new ArgumentException("The element is in another tree than this window's. Save it from its own window, or make one for the page.", nameof(content));
        if (shown && (options.Width is not null || options.Theme is not null))
            throw new ArgumentException("What the window shows keeps its width and theme. Make an element for the page to give it others.", nameof(options));
        if (options.Width is { } width && !(width > 0f && float.IsFinite(width)))
            throw new ArgumentOutOfRangeException(nameof(options), width, "The page's width is not a positive number.");

        var save = new PdfSave(Path.GetFullPath(path), content, shown, options,
            new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));
        _pdfSaves.Add(save);
        _root.MarkPaintDirty();
        return save.Done.Task;
    }

    /// <summary>Draws the pages asked for, in a frame whose layout is done, and writes them off the
    /// UI thread.</summary>
    private void WritePdfs(Theme theme)
    {
        var saves = _pdfSaves.ToArray();
        _pdfSaves.Clear();
        foreach (var save in saves)
        {
            SKData pdf;
            try
            {
                pdf = save.Shown ? ShownPage(save, theme) : MadePage(save, theme);
            }
            catch (Exception e)
            {
                save.Done.TrySetException(e);
                continue;
            }
            _ = Task.Run(() =>
            {
                try
                {
                    using (pdf) WriteWhole(save.Path, pdf);
                    save.Done.TrySetResult();
                }
                catch (Exception e)
                {
                    save.Done.TrySetException(e);
                }
            });
        }
    }

    private SKData ShownPage(PdfSave save, Theme theme)
    {
        var element = save.Content ?? _root!;
        if (!IsShownInWindow(element))
            throw new InvalidOperationException("The element left the window before it was saved: a build replaced it, or its overlay closed.");
        return Page(element, theme, save.Options);
    }

    private SKData MadePage(PdfSave save, Theme theme)
    {
        theme = save.Options.Theme ?? theme;
        float width = save.Options.Width ?? PdfOptions.A4Width;
        // In a box of the page's width, which mounts it and, once it is drawn, unmounts it: what its
        // components listen to is let go.
        var page = Flex.Column().Width(width);
        page.AddChild(save.Content!);
        try
        {
            StyleResolver.Resolve(page, theme, Application.LayoutDirection);
            new LayoutEngine(PlatformWindow.Surface.MeasureContext)
                .PerformLayout(page, width, float.PositiveInfinity, forceRootFill: false);
            return Page(page, theme, save.Options);
        }
        finally
        {
            page.RemoveChild(save.Content!);
        }
    }

    private SKData Page(Element element, Theme theme, PdfOptions options)
    {
        if (PlatformWindow.Surface.MeasureContext is not SkiaMeasureContext text)
            throw new NotSupportedException("This window's surface does not draw with Skia.");
        var box = element.Layout.AbsoluteBorderBox;
        if (!(box.Width > 0f && box.Height > 0f))
            throw new InvalidOperationException($"There is nothing to save: the content is {box.Width} × {box.Height}.");
        return SkiaPdf.Page(text, new Size(box.Width, box.Height), options.Background ?? theme.Background, ctx =>
        {
            ctx.PushTranslate(-box.X, -box.Y);
            ElementRenderer.RenderTree(element, ctx);
            ctx.Pop();
        }, options.Title, options.Author);
    }

    /// <summary>What <see cref="SavePdf"/> still waited for when the window went.</summary>
    private void FailPdfSaves()
    {
        foreach (var save in _pdfSaves)
            save.Done.TrySetException(new ObjectDisposedException(nameof(Window)));
        _pdfSaves.Clear();
    }
}
