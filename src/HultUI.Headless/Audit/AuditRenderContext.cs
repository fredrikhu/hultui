using HultUI.Core.Elements;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Rendering;
using HultUI.Core.Styling;
using HultUI.Headless.Recording;
using HultUI.Rendering.Skia;
using SkiaSharp;

namespace HultUI.Headless;

/// <summary>How an <see cref="AuditRenderContext"/> draws text.</summary>
internal enum TextPass
{
    /// <summary>Not at all: what is left is what the text stands on.</summary>
    Without,
    /// <summary>In its own colour with no soft edges: a thin letter's pixels are all blends of its colour
    /// and the ground, and WCAG compares the colours themselves.</summary>
    Solid,
    /// <summary>The same shapes, each text in a colour of its own (<see cref="AuditRenderContext.Mark"/>)
    /// that no opacity thins: which text a pixel shows, whatever the text's colour.</summary>
    Marked,
}

/// <summary>One call that drew text: whose it is, its size in the window's units, and where on the
/// surface, with what may hang out of its lines.</summary>
internal readonly record struct DrawnText(Element? Element, string Text, float Size, bool Bold, Point Middle, SKRectI Box)
{
    /// <summary>A cross, an arrow or an emoji is an icon, whatever it is drawn with.</summary>
    public bool IsIcon => !Text.Any(char.IsLetterOrDigit);
}

/// <summary>
/// Draws as the renderer does except for text, which <see cref="Pass"/> decides. Every other call is
/// the recorder's, for its forwarding; the log is not read.
/// </summary>
internal sealed class AuditRenderContext(SkiaRenderContext skia, float scale) : RecordingRenderContext(skia), IRenderContext
{
    /// <summary>The colour that marks the text at <paramref name="index"/> in <see cref="Texts"/>.</summary>
    public static Color Mark(int index) => new(0xF7, (byte)(index >> 8), (byte)index);

    private int _marked;
    private static readonly byte[] Same = [.. Enumerable.Range(0, 256).Select(i => (byte)i)];

    public TextPass Pass { get; set; }
    /// <summary>The element that draws now.</summary>
    public Element? Element { get; set; }
    /// <summary>The text the <see cref="TextPass.Solid"/> pass drew, in order.</summary>
    public List<DrawnText> Texts { get; } = [];

    void IRenderContext.BeginFrame(float width, float height, float scaleFactor, Color? clearColor)
    {
        _marked = 0;
        BeginFrame(width, height, scaleFactor, clearColor);
    }

    void IRenderContext.PushOpacity(float opacity) => PushOpacity(Seen(opacity));

    void IRenderContext.PushOpacity(float opacity, Rect bounds) => PushOpacity(Seen(opacity), bounds);

    private float Seen(float opacity) => Pass == TextPass.Marked && opacity > 0 ? 1 : opacity;

    void IRenderContext.DrawText(string text, Rect bounds, ResolvedInheritedStyle style, TextOverflow overflow, int? maxLines) =>
        Text(text, bounds, style, overflow, maxLines, null);

    void IRenderContext.DrawText(string text, Rect bounds, ResolvedInheritedStyle style, TextOverflow overflow, int? maxLines,
        IReadOnlyList<TextSpan>? spans) => Text(text, bounds, style, overflow, maxLines, spans);

    private void Text(string text, Rect bounds, ResolvedInheritedStyle style, TextOverflow overflow, int? maxLines,
        IReadOnlyList<TextSpan>? spans) =>
        Paint(text, style, spans, skia.TextPaintBounds(text, bounds, style, overflow, maxLines, spans) ?? bounds,
            (s, sp) => skia.DrawText(text, bounds, s, overflow, maxLines, sp));

    void IRenderContext.DrawParagraph(TextParagraph p, Point origin) =>
        Paint(p.Text, p.Style, p.Spans,
            new Rect(origin.X, origin.Y, float.IsInfinity(p.MaxWidth) ? p.Size.Width : Math.Max(p.MaxWidth, p.Size.Width), p.Size.Height),
            (s, sp) => skia.DrawParagraph(skia.LayoutParagraph(p.Text, s, p.MaxWidth, sp, p.MaxLines, p.Overflow), origin));

    ICanvasDrawingContext IRenderContext.CreateCanvasContext(Rect bounds) =>
        new Canvas(this, skia.CreateCanvasContext(bounds));

    /// <summary>The style and spans with nothing to see but the spans' backgrounds.</summary>
    private static (ResolvedInheritedStyle, TextSpan[]?) Backgrounds(ResolvedInheritedStyle style, IReadOnlyList<TextSpan>? spans) =>
        (style with { TextColor = Color.Transparent, Decoration = TextDecoration.None },
            spans?.Select(s => s with { Color = Color.Transparent, Decoration = TextDecoration.None }).ToArray());

    private void Paint(string text, ResolvedInheritedStyle style, IReadOnlyList<TextSpan>? spans, Rect box,
        Action<ResolvedInheritedStyle, IReadOnlyList<TextSpan>?> draw)
    {
        if (string.IsNullOrEmpty(text)) return;
        // A highlight under some of the text is what that text stands on.
        if (spans?.Any(s => s.Background.A > 0) == true)
        {
            var (clear, highlights) = Backgrounds(style, spans);
            draw(clear, highlights);
        }
        int alpha = Math.Max(style.TextColor.A, spans?.Max(s => (int?)s.Color.A) ?? 0);
        if (Pass == TextPass.Without || alpha == 0) return;

        var canvas = skia.Canvas;
        var ink = new SKRect(box.X, box.Y, box.Right, box.Bottom);
        ink.Inflate(style.FontSize / 2, style.FontSize / 2);   // what hangs out of the line
        if (Pass == TextPass.Solid)
        {
            var matrix = canvas.TotalMatrix;
            float zoom = MathF.Sqrt(MathF.Abs(matrix.ScaleX * matrix.ScaleY - matrix.SkewX * matrix.SkewY)) / scale;
            float size = Math.Min(style.FontSize, spans?.Min(s => s.FontSize) ?? float.MaxValue);
            var lines = matrix.MapRect(new SKRect(box.X, box.Y, box.Right, box.Bottom));
            var pixels = SKRectI.Ceiling(matrix.MapRect(ink), outwards: true);
            Texts.Add(new DrawnText(Element, text, size * zoom, style.FontWeight >= FontWeight.Bold, new Point(lines.MidX / scale, lines.MidY / scale),
                pixels.IntersectsWith(canvas.DeviceClipBounds) ? SKRectI.Intersect(pixels, canvas.DeviceClipBounds) : default));
        }

        var own = Mark(Pass == TextPass.Marked ? _marked++ : 0);
        // The text goes into a layer whose alpha is then all or nothing: "all" is the text's own. In
        // half floats: eight bits lose some of the colour of an edge that is hardly covered, and 4.54
        // to 1 was read as 4.47.
        using var edges = SKColorFilter.CreateTable(Edges(Pass == TextPass.Solid ? alpha : 255, alpha), Same, Same, Same);
        using var mark = SKColorFilter.CreateBlendMode(new SKColor(own.R, own.G, own.B), SKBlendMode.SrcIn);
        using var marked = SKColorFilter.CreateCompose(mark, edges);
        using var paint = new SKPaint { ColorFilter = Pass == TextPass.Solid ? edges : marked };
        canvas.Save();
        canvas.ClipRect(ink);   // not the record's Bounds: with those SkiaSharp 4.158 draws nothing
        canvas.SaveLayer(new SKCanvasSaveLayerRec { Paint = paint, Flags = SKCanvasSaveLayerRecFlags.F16ColorType });
        draw(style, spans?.Select(s => s with { Background = default }).ToArray());
        canvas.Restore();
        canvas.Restore();
    }

    private static byte[] Edges(int full, int alpha)
    {
        var table = new byte[256];
        for (int a = Math.Max(1, alpha * 15 / 100); a < 256; a++) table[a] = (byte)full;
        return table;
    }

    private sealed class Canvas(AuditRenderContext owner, ICanvasDrawingContext drawing) : RecordingCanvasContext(drawing, owner.Log, 0), ICanvasDrawingContext
    {
        private readonly ICanvasDrawingContext skia = drawing;

        void ICanvasDrawingContext.DrawText(string text, Point position, Color color, float fontSize) =>
            Text(text, position, color, fontSize, default, 0);

        void ICanvasDrawingContext.DrawText(string text, Point position, Color color, float fontSize, Color halo, float haloWidth) =>
            Text(text, position, color, fontSize, halo, haloWidth);

        private void Text(string text, Point position, Color color, float fontSize, Color halo, float haloWidth)
        {
            // The halo is what the text stands on.
            if (halo.A > 0 && haloWidth > 0) skia.DrawText(text, position, halo, fontSize, halo, haloWidth);
            owner.Paint(text, Style(fontSize, color), null, Box(position, skia.MeasureText(text, fontSize), fontSize * 1.4f),
                (s, _) => skia.DrawText(text, position, s.TextColor, fontSize));
        }

        float ICanvasDrawingContext.DrawTextLine(string text, Point origin, ResolvedInheritedStyle style, IReadOnlyList<TextSpan>? spans)
        {
            var (clear, _) = Backgrounds(style, null);
            float width = skia.DrawTextLine(text, origin, clear, spans?.Select(s => s with { Color = Color.Transparent, Background = default }).ToArray());
            owner.Paint(text, style, spans, Box(origin, width, style.FontSize * 1.4f),
                (s, sp) => skia.DrawTextLine(text, origin, s, sp));
            return width;
        }

        private Rect Box(Point at, float width, float height) => new(Bounds.X + at.X, Bounds.Y + at.Y, width, height);

        private static ResolvedInheritedStyle Style(float size, Color color) =>
            new("", size, FontWeight.Regular, color, TextDirection.Auto, CursorType.Default);
    }
}
