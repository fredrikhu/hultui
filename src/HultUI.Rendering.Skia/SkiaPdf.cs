using HultUI.Core.Primitives;
using HultUI.Core.Rendering;
using SkiaSharp;

namespace HultUI.Rendering.Skia;

/// <summary>
/// Draws pages of PDF through the renderer that draws windows: what <c>Window.SavePdf</c> writes.
/// Shapes and text stay shapes and text, sharp at any size, and text can be searched and copied.
/// What PDF has no shapes for, a shadow's blur, is a picture at <see cref="DotsPerUnit"/>.
/// </summary>
public static class SkiaPdf
{
    /// <summary>A layout unit is 1/96 inch and PDF's point 1/72, as in CSS.</summary>
    public const float PointsPerUnit = 0.75f;

    /// <summary>The device pixels to a layout unit the page is drawn at, as a display at 300 %: what
    /// edges and borders are snapped to, and how finely a blur is drawn.</summary>
    public const float DotsPerUnit = 3f;

    /// <summary>The longest side a page may have, in points (200 inches): Acrobat opens none longer.
    /// A longer page is made smaller as a whole.</summary>
    public const float LongestSide = 14400f;

    /// <summary>
    /// A document of one page, as the bytes of a PDF file. On the thread that lays text out with
    /// <paramref name="text"/>.
    /// </summary>
    /// <param name="text">The text services the content was laid out with.</param>
    /// <param name="size">The page's size, in layout units.</param>
    /// <param name="background">What the page is filled with; nothing when transparent.</param>
    /// <param name="draw">Draws the content, from the page's top left corner. Called twice: first to
    /// find which characters of each font to put in the file.</param>
    /// <param name="title">The document's title, which a reader shows in its title bar.</param>
    /// <param name="author">The document's author.</param>
    public static SKData Page(SkiaMeasureContext text, Size size, Color background, Action<IRenderContext> draw,
        string? title = null, string? author = null)
    {
        using var document = new SkiaPdfDocument(text, title, author);
        return document.Write([new SkiaPdfPage(size, background, draw)]);
    }
}

/// <summary>A page of a <see cref="SkiaPdfDocument"/>.</summary>
/// <param name="Size">Its size, in layout units.</param>
/// <param name="Background">What it is filled with; nothing when transparent.</param>
/// <param name="Draw">Draws its content, from its top left corner. Called twice: first to find which characters of each
/// font to put in the file.</param>
public readonly record struct SkiaPdfPage(Size Size, Color Background, Action<IRenderContext> Draw);

/// <summary>A PDF file of several pages, which share its fonts. <see cref="SkiaPdf.Page"/> is the short way to one page.
/// Everything here is for the thread that lays text out with the same text services.</summary>
public sealed class SkiaPdfDocument : IDisposable
{
    private readonly PdfText _pdfText = new();
    private readonly SkiaRenderContext _context;
    private readonly string? _title, _author;
    private bool _written;

    /// <param name="text">The text services the content was laid out with.</param>
    /// <param name="title">The document's title, which a reader shows in its title bar.</param>
    /// <param name="author">The document's author.</param>
    public SkiaPdfDocument(SkiaMeasureContext text, string? title = null, string? author = null)
    {
        _context = new SkiaRenderContext { PdfText = _pdfText };
        _context.SetPipeline(text.Pipeline);
        (_title, _author) = (title, author);
    }

    /// <summary>What the pages are drawn with. It can measure text before they are: to work out what goes on which page.</summary>
    public IRenderContext Context => _context;

    /// <summary>Draws the pages, and returns the file's bytes. Once for each document.</summary>
    public SKData Write(IReadOnlyList<SkiaPdfPage> pages)
    {
        ArgumentOutOfRangeException.ThrowIfZero(pages.Count, nameof(pages));
        if (_written) throw new InvalidOperationException("The document has been written.");
        _written = true;
        float longest = 0f;
        foreach (var (size, _, _) in pages)
        {
            if (!(size.Width > 0f && size.Height > 0f) || !float.IsFinite(size.Width) || !float.IsFinite(size.Height))
                throw new ArgumentOutOfRangeException(nameof(pages), size, "A page has a width and a height.");
            longest = MathF.Max(longest, MathF.Max(size.Width, size.Height));
        }

        foreach (var page in pages)
            using (var nowhere = new SKNoDrawCanvas((int)MathF.Ceiling(page.Size.Width * SkiaPdf.DotsPerUnit),
                (int)MathF.Ceiling(page.Size.Height * SkiaPdf.DotsPerUnit)))
                Draw(nowhere, page);
        _pdfText.CutFonts();

        float points = MathF.Min(SkiaPdf.PointsPerUnit, SkiaPdf.LongestSide / longest);
        var metadata = new SKDocumentPdfMetadata
        {
            Title = _title,
            Author = _author,
            Creator = "HultUI",
            // Skia gives the page's canvas this many device pixels to the inch.
            RasterDpi = 72f * SkiaPdf.DotsPerUnit / points,
            // Pictures as they are, not compressed as JPEG again.
            EncodingQuality = 101,
        };
        using var stream = new SKDynamicMemoryWStream();
        using (var document = SKDocument.CreatePdf(stream, metadata)
            ?? throw new NotSupportedException("This build of SkiaSharp cannot write PDF."))
        {
            foreach (var page in pages)
            {
                Draw(document.BeginPage(page.Size.Width * points, page.Size.Height * points), page);
                document.EndPage();
            }
            document.Close();
        }
        return stream.DetachAsData();
    }

    private void Draw(SKCanvas canvas, in SkiaPdfPage page)
    {
        _context.SetCanvas(canvas, canvas.SaveCount);
        _context.BeginFrame(page.Size.Width, page.Size.Height, SkiaPdf.DotsPerUnit, page.Background);
        page.Draw(_context);
        _context.EndFrame();
    }

    public void Dispose()
    {
        _context.Dispose();
        _pdfText.Dispose();
    }
}
