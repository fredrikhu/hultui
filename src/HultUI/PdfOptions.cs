using HultUI.Core.Primitives;
using HultUI.Core.Styling;

namespace HultUI;

/// <summary>What <see cref="Window.SavePdf"/> can be told about the page and the document.</summary>
public sealed record PdfOptions
{
    /// <summary>The width A4 paper has, in layout units (210 mm at 96 to the inch).</summary>
    public const float A4Width = 794f;

    /// <summary>The height A4 paper has, in layout units (297 mm): what to give content as its
    /// <c>MinHeight</c> to fill a sheet.</summary>
    public const float A4Height = 1123f;

    /// <summary>The document's title, which a reader shows in its title bar.</summary>
    public string? Title { get; init; }

    /// <summary>The document's author.</summary>
    public string? Author { get; init; }

    /// <summary>What the page is filled with under the content. Null is the theme's
    /// <see cref="Theme.Background"/>, as in a window.</summary>
    public Color? Background { get; init; }

    /// <summary>The page's width in layout units, for content made for the page, which is laid out
    /// at it; the page is as tall as the content then is. Null is <see cref="A4Width"/>. An element
    /// the window shows keeps the size it has there, and takes no width.</summary>
    public float? Width { get; init; }

    /// <summary>The theme content made for the page is drawn in: a light one for paper, whatever the
    /// app is in. Null is the app's. An element the window shows keeps the window's, and takes none.</summary>
    public Theme? Theme { get; init; }
}
