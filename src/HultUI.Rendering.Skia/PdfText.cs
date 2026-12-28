using System.Text;
using HultUI.Text;
using SkiaSharp;

namespace HultUI.Rendering.Skia;

/// <summary>
/// How a <see cref="SkiaRenderContext"/> draws text into a PDF (<see cref="SkiaPdf"/>), where what is
/// drawn is also searched and copied. A run's characters go with its glyphs, so a ligature, or an
/// Arabic letter's form, copies as what was typed. And each glyph is drawn once: on a screen a glyph
/// at the edge of a coloured stretch is drawn for both stretches under a clip, which would copy the
/// letter twice.
///
/// <para>The page is drawn twice. The first time only notes which glyphs of each face it uses;
/// <see cref="CutFonts"/> then makes the faces that are drawn with the second time, which hold
/// those glyphs alone (<see cref="FontSubset"/>).</para>
/// </summary>
internal sealed class PdfText : IDisposable
{
    private readonly Dictionary<SKTypeface, HashSet<ushort>> _used = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<SKTypeface, SKTypeface> _cut = new(ReferenceEqualityComparer.Instance);
    private readonly SKTextBlobBuilder _builder = new();
    private readonly SKFont _font = new() { Subpixel = true, LinearMetrics = true, Hinting = SKFontHinting.None };
    private bool _drawing;
    private ShapedRun? _hyphened;

    /// <summary>Ends the first drawing: the page's faces are cut down to the glyphs it used.</summary>
    public void CutFonts()
    {
        _drawing = true;
        foreach (var (typeface, glyphs) in _used)
            if (FontSubset.Of(typeface, glyphs) is { } cut)
                _cut[typeface] = cut;
    }

    /// <summary>Before the runs of a line of <paramref name="text"/> that wraps. Where it is broken at a soft
    /// hyphen its last run ends in the hyphen drawn there, which is not in the word: the file gets the soft
    /// hyphen, so a reader can join the word again.</summary>
    public void StartLine(string text, TextLine line)
    {
        int end = line.Start + line.Length;
        var runs = line.Runs;
        _hyphened = end > 0 && end <= text.Length && text[end - 1] == '\u00AD' && runs.Count > 0
            && runs[runs.Count - 1] is { Text: [.., '\u2010' or '-'] } last ? last : null;
    }

    /// <summary>A whole run at a baseline.</summary>
    public void DrawRun(SKCanvas canvas, ShapedRun run, float x, float y, SKPaint paint) =>
        Draw(canvas, run, 0, run.Glyphs.Length, x, y, paint);

    /// <summary>The glyphs of a run whose middle is from <paramref name="x0"/> up to
    /// <paramref name="x1"/>, from its left edge: of the stretches a line is coloured in, each glyph is in
    /// one. A ligature that two colours meet in is drawn in one of them.</summary>
    public void DrawRunPart(SKCanvas canvas, ShapedRun run, float x, float y, float x0, float x1, SKPaint paint)
    {
        var glyphs = run.Glyphs;
        int start = 0;
        for (int i = 0; i <= glyphs.Length; i++)
        {
            if (i < glyphs.Length && IsIn(glyphs[i])) continue;
            if (i > start) Draw(canvas, run, start, i, x, y, paint);
            start = i + 1;
        }

        // A mark can stand at the run's very end, or be pulled out past its start.
        bool IsIn(in GlyphPosition glyph)
        {
            float middle = Math.Clamp(glyph.X + glyph.Advance / 2f, 0f, MathF.BitDecrement(run.Width));
            return middle >= x0 && middle < x1;
        }
    }

    /// <summary>A string in one face, unshaped: a canvas's own text.</summary>
    public void DrawString(SKCanvas canvas, string text, float x, float y, SKFont font, SKPaint paint)
    {
        var glyphs = font.GetGlyphs(text);
        var places = font.GetGlyphPositions(text);
        Draw(canvas, font.Typeface ?? SKTypeface.Default, font.Size, glyphs, places,
            glyphs.Length == text.Length ? text : null, rightToLeft: false, x, y, paint);
    }

    private void Draw(SKCanvas canvas, ShapedRun run, int start, int end, float x, float y, SKPaint paint)
    {
        int count = end - start;
        if (count <= 0) return;
        var ids = new ushort[count];
        var places = new SKPoint[count];
        for (int i = 0; i < count; i++)
        {
            ref readonly var glyph = ref run.Glyphs[start + i];
            ids[i] = (ushort)glyph.GlyphId;
            places[i] = new SKPoint(glyph.X, glyph.Y);
        }

        // Glyphs are laid out left to right, so a right-to-left run's first is its last character's.
        // A part of a run whose glyphs and characters do not pair off has no text of its own to say:
        // a reader then takes the characters the font names for the glyphs.
        string all = ReferenceEquals(run, _hyphened) ? run.Text[..^1] + '\u00AD' : run.Text;
        int length = all.Length;
        string? text = count == run.Glyphs.Length ? all
            : run.Glyphs.Length != length ? null
            : run.IsRtl ? all[(length - end)..(length - start)] : all[start..end];
        Draw(canvas, (SKTypeface)run.Font.NativeHandle, run.FontSize, ids, places, text, run.IsRtl, x, y, paint);
    }

    private void Draw(SKCanvas canvas, SKTypeface typeface, float size, ushort[] glyphs, SKPoint[] places,
        string? text, bool rightToLeft, float x, float y, SKPaint paint)
    {
        if (glyphs.Length == 0) return;
        if (!_drawing)
        {
            if (!_used.TryGetValue(typeface, out var used)) _used[typeface] = used = [];
            foreach (ushort glyph in glyphs) used.Add(glyph);
            return;
        }

        // A canvas can draw other characters this time (a clock): what the copy lacks is drawn with the face itself.
        _font.Typeface = _cut.TryGetValue(typeface, out var cut) && _used[typeface].IsSupersetOf(glyphs) ? cut : typeface;
        _font.Size = size;
        if (string.IsNullOrEmpty(text))
        {
            var plain = _builder.AllocateRawPositionedRun(_font, glyphs.Length);
            glyphs.CopyTo(plain.Glyphs);
            places.CopyTo(plain.Positions);
        }
        else
        {
            var run = _builder.AllocateRawPositionedTextRun(_font, glyphs.Length, Encoding.UTF8.GetByteCount(text));
            glyphs.CopyTo(run.Glyphs);
            places.CopyTo(run.Positions);
            Encoding.UTF8.GetBytes(text, run.Text);
            WriteClusters(run.Clusters, text, rightToLeft);
        }
        using var blob = _builder.Build();
        if (blob is not null) canvas.DrawText(blob, x, y, paint);
    }

    // Where in the UTF-8 text each glyph's characters start: its own character where they pair off,
    // and otherwise the whole text for all the glyphs together.
    private static void WriteClusters(Span<uint> clusters, string text, bool rightToLeft)
    {
        clusters.Clear();
        if (clusters.Length != text.Length || text.AsSpan().ContainsAnyInRange('\uD800', '\uDFFF')) return;
        uint at = 0;
        for (int i = 0; i < text.Length; i++)
        {
            clusters[rightToLeft ? text.Length - 1 - i : i] = at;
            at += text[i] < 0x80 ? 1u : text[i] < 0x800 ? 2u : 3u;
        }
    }

    public void Dispose()
    {
        foreach (var cut in _cut.Values) cut.Dispose();
        _cut.Clear();
        _builder.Dispose();
        _font.Dispose();
    }
}
