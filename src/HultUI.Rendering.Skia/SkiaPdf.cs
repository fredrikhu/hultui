using HultUI.Core.Primitives;
using HultUI.Core.Rendering;
using SkiaSharp;

namespace HultUI.Rendering.Skia;

/// <summary>
/// Draws one page of PDF through the renderer that draws windows: what <c>Window.SavePdf</c> writes.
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
    /// The page, as the bytes of a PDF file. On the thread that lays text out with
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
        if (!(size.Width > 0f && size.Height > 0f) || !float.IsFinite(size.Width) || !float.IsFinite(size.Height))
            throw new ArgumentOutOfRangeException(nameof(size), size, "A page has a width and a height.");

        using var pdfText = new PdfText();
        using var context = new SkiaRenderContext { PdfText = pdfText };
        context.SetPipeline(text.Pipeline);

        using (var nowhere = new SKNoDrawCanvas((int)MathF.Ceiling(size.Width * DotsPerUnit),
            (int)MathF.Ceiling(size.Height * DotsPerUnit)))
            Draw(nowhere);
        pdfText.CutFonts();

        float points = MathF.Min(PointsPerUnit, LongestSide / MathF.Max(size.Width, size.Height));
        var metadata = new SKDocumentPdfMetadata
        {
            Title = title,
            Author = author,
            Creator = "HultUI",
            // Skia gives the page's canvas this many device pixels to the inch.
            RasterDpi = 72f * DotsPerUnit / points,
            // Pictures as they are, not compressed as JPEG again.
            EncodingQuality = 101,
        };
        using var stream = new SKDynamicMemoryWStream();
        using (var document = SKDocument.CreatePdf(stream, metadata)
            ?? throw new NotSupportedException("This build of SkiaSharp cannot write PDF."))
        {
            Draw(document.BeginPage(size.Width * points, size.Height * points));
            document.EndPage();
            document.Close();
        }
        return stream.DetachAsData();

        void Draw(SKCanvas canvas)
        {
            context.SetCanvas(canvas, canvas.SaveCount);
            context.BeginFrame(size.Width, size.Height, DotsPerUnit, background);
            draw(context);
            context.EndFrame();
        }
    }
}
