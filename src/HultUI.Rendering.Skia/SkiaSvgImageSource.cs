using HultUI.Core.Primitives;
using HultUI.Core.Rendering;
using HultUI.Rendering.Skia.Svg;
using HultUI.Text;
using SkiaSharp;

namespace HultUI.Rendering.Skia;

/// <summary>
/// An SVG file, for the Skia renderer. Give it to an <c>Image</c> as any other source: it is sharp at every
/// size and display scale, and its shapes stay shapes in a PDF.
///
/// <para><b>Size.</b> <see cref="IntrinsicSize"/> is the width and height the file gives, or its
/// <c>viewBox</c>. An icon made on a grid of 24 is 24 by 24 until you give the image another size.</para>
///
/// <para><b>Colour.</b> A file that paints with <c>currentColor</c> takes the colour of
/// <see cref="WithColor"/>, black until then. <see cref="Tinted"/> paints all of it in one colour, for icons
/// that are written in black.</para>
///
/// <para><b>What is drawn.</b> What a browser draws for a picture in a page: shapes, gradients, patterns,
/// clips, masks, markers, filters, style sheets, text and embedded pictures. Not scripts, animations or
/// HTML inside the file. Nothing outside the file is ever read, so showing one from a stranger
/// tells nobody. Text is drawn in the fonts the window draws with, the app's registered ones
/// too.</para>
///
/// <para>Make it on any thread. From then on it belongs to the UI thread, where it is disposed
/// too.</para>
/// </summary>
public sealed class SkiaSvgImageSource : IImageSource, IDisposable
{
    /// <summary>How many sizes are kept as pixels: an icon in a list, in a toolbar and in a dialog, on two monitors.</summary>
    private const int KeptSizes = 8;

    /// <summary>A picture of more pixels is drawn from its shapes each time, and the sizes kept have no more
    /// together: 4096 by 4096 take 64 MB.</summary>
    private const long MostPixels = 4096L * 4096;

    /// <summary>One of no more is made into pixels at once, however often its size changes.</summary>
    private const long FewPixels = 128 * 128;

    private const int MostColours = 32;

    // What the sources of one file share: the file, and each other by their colour.
    private sealed class File(SvgDocument document)
    {
        public readonly SvgDocument Document = document;
        public readonly Size Size = SvgPainter.Size(document) is var size ? new Size(size.Width, size.Height) : default;
        public readonly Dictionary<(Color, bool), SkiaSvgImageSource> Colours = [];
        public required SkiaSvgImageSource First;
        public bool PointsAlongTheLine;
    }

    private readonly record struct Pixels(int Width, int Height, SKRect Part);

    private File? _file;
    private readonly Color _color;
    private readonly bool _all;

    private SKPicture? _picture;
    // What its text was drawn with.
    private IFontCollection? _fonts;
    private int _fontsVersion;

    // The latest first.
    private readonly List<(Pixels Of, SkiaImageSource Source)> _made = [];
    private readonly List<Pixels> _asked = [];

    /// <summary>How many sizes it has as pixels now.</summary>
    internal int KeptSizesCount => _made.Count;

    private SkiaSvgImageSource(SvgDocument document, string? alternateText)
    {
        _file = new File(document) { First = this };
        _color = Color.Black;
        AlternateText = alternateText;
        // Text has to wait for the fonts of the window it is drawn in.
        if (!document.HasText) Picture(null);
    }

    private SkiaSvgImageSource(File file, Color color, bool all, string? alternateText)
    {
        _file = file;
        _color = color;
        _all = all;
        AlternateText = alternateText;
    }

    /// <summary>Reads the file at <paramref name="path"/>, packed (<c>.svgz</c>) or not. It is free once this
    /// returns.</summary>
    /// <exception cref="InvalidOperationException">It is not SVG, or it is broken XML.</exception>
    public static SkiaSvgImageSource FromFile(string path, string? alternateText = null) =>
        FromBytes(System.IO.File.ReadAllBytes(path), alternateText);

    /// <summary>An SVG file in memory, packed or not.</summary>
    /// <exception cref="InvalidOperationException">It is not SVG, or it is broken XML.</exception>
    public static SkiaSvgImageSource FromBytes(ReadOnlySpan<byte> data, string? alternateText = null) =>
        new(SvgDocument.Read(data), alternateText);

    /// <summary>An SVG file as text, such as one an app puts together itself.</summary>
    /// <exception cref="InvalidOperationException">It is not SVG, or it is broken XML.</exception>
    public static SkiaSvgImageSource FromText(string svg, string? alternateText = null) =>
        new(SvgDocument.Read(svg), alternateText);

    public Size IntrinsicSize => _file?.Size ?? Size.Zero;
    public bool IsLoaded => _file is not null;
    public string? AlternateText { get; set; }

    /// <summary>Set it for a picture that points along the line, such as an arrow back: it is drawn mirrored in a
    /// right-to-left layout, in a menu too. It holds for the file in every colour.</summary>
    public bool MirroredWhenRightToLeft
    {
        get => _file is { PointsAlongTheLine: true };
        set { if (_file is { } file) file.PointsAlongTheLine = value; }
    }

    /// <summary>
    /// The same picture where <c>currentColor</c> is <paramref name="color"/>. Ask for it each time you build:
    /// for a colour it was asked for before you get the same source, with what it has drawn. Disposing the source
    /// that was read from the file disposes these too.
    /// </summary>
    public SkiaSvgImageSource WithColor(Color color) => In(color, all: false);

    /// <summary>The same picture all in <paramref name="color"/>, whatever colours the file has: each shape as
    /// see-through as it was. Kept as <see cref="WithColor"/>'s are.</summary>
    public SkiaSvgImageSource Tinted(Color color) => In(color, all: true);

    private SkiaSvgImageSource In(Color color, bool all)
    {
        if (_file is not { } file) return this;
        if (color == _color && all == _all) return this;
        if (!all && !file.First._all && color == file.First._color) return file.First;
        if (file.Colours.TryGetValue((color, all), out var source)) return source;
        // A colour that fades from one to another asks for a new one each frame. What is let go here may still be
        // shown, so it is left to the garbage collector.
        if (file.Colours.Count == MostColours) file.Colours.Clear();
        return file.Colours[(color, all)] = new SkiaSvgImageSource(file, color, all, AlternateText);
    }

    // ──── Drawing ────

    /// <summary>The drawing, in a rectangle of <see cref="IntrinsicSize"/>; null once disposed.</summary>
    /// <param name="text">Whose fonts its text is in.</param>
    internal SKPicture? Picture(TextPipeline? text)
    {
        if (_file is not { } file) return null;
        bool hasText = file.Document.HasText;
        int version = (text?.Fonts as SkiaFontCollection)?.Version ?? 0;
        if (_picture is not null && (!hasText || (_fonts == text?.Fonts && _fontsVersion == version))) return _picture;

        Forget();
        (_fonts, _fontsVersion) = (text?.Fonts, version);
        return _picture = Record(file, text, 0);
    }

    /// <summary>The drawing for a page of PDF, which the caller disposes, when it is not the one for the screen:
    /// that is when it has a pattern.</summary>
    /// <param name="dots">The device pixels to one of its units.</param>
    internal SKPicture? PagePicture(TextPipeline? text, float dots) =>
        _file is { Document.HasPattern: true } file && dots > 0f && float.IsFinite(dots) ? Record(file, text, dots) : null;

    private SKPicture Record(File file, TextPipeline? text, float pageDots)
    {
        using var recorder = new SKPictureRecorder();
        var canvas = recorder.BeginRecording(new SKRect(0, 0, file.Size.Width, file.Size.Height));
        var color = new SKColor(_color.R, _color.G, _color.B, _color.A);
        using var painter = new SvgPainter(file.Document, canvas, color, text?.Fonts, text?.Shaper)
        {
            Tint = _all ? color : null,
            PageDots = pageDots,
        };
        painter.DrawAll();
        return recorder.EndRecording();
    }

    /// <summary>
    /// A part of the drawing as pixels, which are kept for the next frame; null when it is better drawn from its
    /// shapes. That is when it is very large, or when it has another size than in the frame before: while it grows
    /// or a window is resized, pixels would be made for each frame and thrown away.
    /// </summary>
    internal SkiaImageSource? Raster(SKPicture picture, int width, int height, SKRect part)
    {
        long count = (long)width * height;
        if (count > MostPixels) return null;
        var of = new Pixels(width, height, part);
        for (int i = 0; i < _made.Count; i++)
        {
            if (_made[i].Of != of) continue;
            var found = _made[i];
            if (i > 0)
            {
                _made.RemoveAt(i);
                _made.Insert(0, found);
            }
            return found.Source;
        }

        if (count > FewPixels && _made.Count > 0 && !_asked.Remove(of))
        {
            if (_asked.Count == KeptSizes) _asked.RemoveAt(0);
            _asked.Add(of);
            return null;
        }

        var bitmap = new SKBitmap(new SKImageInfo(width, height, SKImageInfo.PlatformColorType, SKAlphaType.Premul));
        bitmap.Erase(SKColors.Transparent);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Scale(width / part.Width, height / part.Height);
            canvas.Translate(-part.Left, -part.Top);
            canvas.DrawPicture(picture);
        }
        while (_made.Count > 0 && (_made.Count == KeptSizes || _made.Sum(static m => (long)m.Of.Width * m.Of.Height) + count > MostPixels))
        {
            _made[^1].Source.Dispose();
            _made.RemoveAt(_made.Count - 1);
        }
        var source = new SkiaImageSource(bitmap);
        _made.Insert(0, (of, source));
        return source;
    }

    private void Forget()
    {
        _picture?.Dispose();
        _picture = null;
        foreach (var (_, source) in _made) source.Dispose();
        _made.Clear();
        _asked.Clear();
    }

    public void Dispose()
    {
        if (_file is not { } file) return;
        _file = null;
        Forget();
        if (file.First != this)
        {
            file.Colours.Remove((_color, _all));
            return;
        }
        foreach (var other in file.Colours.Values.ToArray()) other.Dispose();
    }
}
