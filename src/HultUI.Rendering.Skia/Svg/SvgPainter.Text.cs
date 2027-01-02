using System.Globalization;
using HultUI.Core.Styling;
using HultUI.Text;
using SkiaSharp;

namespace HultUI.Rendering.Skia.Svg;

// Text. It is drawn as the outlines of its letters, so that it takes gradients and strokes, is as sharp as the shapes
// around it, and brings no font into a PDF.
internal sealed partial class SvgPainter
{
    /// <summary>A letter of a text element, with what its place is when the file gives one.</summary>
    private struct Letter
    {
        public int Start, Length;       // its characters
        public SvgStyle Style;
        public float X, Y, Dx, Dy;      // not a number for none
        public float Turn;              // degrees
        public float Raise;             // up, from the baseline
        public int Path;                // which textPath it is on, or -1
        public readonly bool Starts => !float.IsNaN(X) || !float.IsNaN(Y);
    }

    /// <summary>Letters that are to take up a given length.</summary>
    private readonly record struct Fitted(int From, int To, float Length, bool Glyphs);

    private sealed record Along(SKPath Path, float Start);

    /// <summary>Letters set as one: in one style and one font, one way, in a row.</summary>
    private sealed class Piece
    {
        public required SvgStyle Style;
        public required IResolvedFont Font;
        public required GlyphPosition[] Glyphs;
        public int From, To;            // its letters
        public float Dx, Dy, Turn, Raise;
        public float Natural;           // its width before anything is added
        public float Extra;             // after each glyph
        public float Less;              // not after the last, though
        public float Stretch = 1;
        public int Path;
        public byte Level;
        public float X, Y;              // where it begins
        public int Advancing;           // glyphs that move on
        public float Width => Natural * Stretch + Extra * Advancing - Less;
    }

    private sealed class TextLayer
    {
        public readonly List<Piece> Pieces = [];
        public readonly List<Along> Paths = [];
        public SKRect? Box;
    }

    private SvgNode? _laidNode;
    private TextLayer? _laid;
    private readonly Dictionary<(SKTypeface, ushort), SKPath?> _glyphs = [];

    private SKRect? TextBounds(SvgNode node, SvgStyle style) => Lay(node, style).Box;

    private SKPath TextOutline(SvgNode node, SvgStyle style)
    {
        var text = Lay(node, style);
        using var all = new SKPathBuilder();
        foreach (var piece in text.Pieces)
            if (piece.Style.Visible)
                Outlines(text, piece, all, null);
        return all.Detach();
    }

    private void Text(SvgNode node, SvgStyle style)
    {
        var text = Lay(node, style);
        SKRect Box() => text.Box ?? SKRect.Empty;

        for (int i = 0; i < text.Pieces.Count;)
        {
            // All there is of one style in a row is one outline.
            var by = text.Pieces[i].Style;
            int to = i + 1;
            while (to < text.Pieces.Count && text.Pieces[to].Style == by) to++;
            if (by.Visible)
            {
                foreach (var (lines, from) in by.Decorations)
                    if (!lines.Contains("line-through")) Decorate(text, i, to, lines, from, Box);
                using var builder = new SKPathBuilder();
                var pictures = new List<(Piece, int)>();
                for (int p = i; p < to; p++) Outlines(text, text.Pieces[p], builder, pictures);
                using var outline = builder.Detach();
                if (!outline.IsEmpty) PaintText(outline, by, Box);
                foreach (var (piece, glyph) in pictures) DrawColourGlyph(text, piece, glyph);
                foreach (var (lines, from) in by.Decorations)
                    if (lines.Contains("line-through")) Decorate(text, i, to, lines, from, Box);
            }
            i = to;
        }
    }

    private void PaintText(SKPath outline, SvgStyle style, Func<SKRect> box)
    {
        bool strokeFirst = style.PaintOrder is { } order && order.TrimStart().StartsWith("stroke", StringComparison.Ordinal);
        if (strokeFirst) Stroke(outline, style, 1, box);
        using var paint = new SKPaint { IsAntialias = true };
        if (TryPaint(style.Fill, style.FillOpacity, style, box, paint)) _canvas.DrawPath(outline, paint);
        if (!strokeFirst) Stroke(outline, style, 1, box);
    }

    // ──── From the file to letters ────

    private TextLayer Lay(SvgNode node, SvgStyle style)
    {
        // A box and then a drawing ask for the same text one after the other.
        if (_laidNode == node && _laidStyle == style && _laid is not null) return _laid;
        var layer = new TextLayer();
        var letters = new List<Letter>();
        var characters = new System.Text.StringBuilder();
        var fitted = new List<Fitted>();
        Collect(node, style, null, -1, 0);
        // The space at the end of the text is none.
        if (letters.Count > 0 && characters[^1] == ' ' && !letters[^1].Style.KeepSpace) letters.RemoveAt(letters.Count - 1);
        Set(layer, letters, characters.ToString(), style, fitted);
        (_laidNode, _laid, _laidStyle) = (node, layer, style);
        return layer;

        void Collect(SvgNode at, SvgStyle own, List<(SvgNode Node, int From)>? around, int path, float raise)
        {
            around = around is null ? [(at, letters.Count)] : [.. around, (at, letters.Count)];
            int from = letters.Count;
            float size = own.FontSize;
            if (own.BaselineShift is { } shift)
                raise += shift switch
                {
                    // Half a line of the font, which is near 1.16 of its size in most.
                    "sub" => -size * 0.58f,
                    "super" => size * 0.58f,
                    _ => SvgLength.TryParse(shift, out var by) ? by.Resolve(size, size) : 0,
                };
            foreach (var child in at.Children)
            {
                if (child.IsText) { Add(child.Text, own, around, path, raise); continue; }
                if (!MayGoOn()) return;
                if (!Passes(child)) continue;
                var style = own.For(child);
                if (!style.Display) continue;
                if (child.Name is "tspan" or "a" or "tref") Collect(child, style, around, path, raise);
                else if (child.Name == "textPath" && AlongPath(child, style) is { } along)
                {
                    layer.Paths.Add(along);
                    int first = letters.Count;
                    Collect(child, style, around, layer.Paths.Count - 1, raise);
                    // What is on a path has a place of its own.
                    if (first < letters.Count)
                    {
                        var start = letters[first];
                        if (float.IsNaN(start.X)) start.X = 0;
                        letters[first] = start;
                    }
                }
            }
            if (at["textLength"] is not null && letters.Count > from)
            {
                float length = Length(at, "textLength", own, Side.Across);
                if (length > 0) fitted.Add(new Fitted(from, letters.Count, length, at.Attribute("lengthAdjust") == "spacingAndGlyphs"));
            }
        }

        void Add(string text, SvgStyle own, List<(SvgNode Node, int From)> around, int path, float raise)
        {
            if (own.TextTransform is { } transform)
                text = transform switch
                {
                    "uppercase" => text.ToUpper(CultureInfo.CurrentCulture),
                    "lowercase" => text.ToLower(CultureInfo.CurrentCulture),
                    "capitalize" => CultureInfo.CurrentCulture.TextInfo.ToTitleCase(text),
                    _ => text,
                };
            for (int i = 0; i < text.Length;)
            {
                int length = StringInfo.GetNextTextElementLength(text, i);
                int start = characters.Length;
                if (text[i] is ' ' or '\n' or '\r' or '\t')
                {
                    // Space after space, or at the start, is none, unless the file asks to keep it.
                    if (!own.KeepSpace && (start == 0 || characters[start - 1] == ' ')) { i += length; continue; }
                    characters.Append(' ');
                }
                else
                {
                    characters.Append(text, i, length);
                }
                i += length;
                var letter = new Letter
                {
                    Start = start, Length = characters.Length - start, Style = own, Path = path, Raise = raise,
                    X = float.NaN, Y = float.NaN, Dx = 0, Dy = 0,
                };
                int index = letters.Count;
                // The innermost element that gives a letter a place wins.
                foreach (var (n, first) in around)
                {
                    if (At(n, "x", index - first, Side.Across, own) is { } x) letter.X = x;
                    if (At(n, "y", index - first, Side.Down, own) is { } y) letter.Y = y;
                    if (At(n, "dx", index - first, Side.Across, own) is { } dx) letter.Dx = dx;
                    if (At(n, "dy", index - first, Side.Down, own) is { } dy) letter.Dy = dy;
                    if (Turns(n) is { Count: > 0 } turns) letter.Turn = turns[Math.Min(index - first, turns.Count - 1)];
                }
                letters.Add(letter);
            }
        }

        float? At(SvgNode n, string name, int index, Side side, SvgStyle own)
        {
            // textPath has no x and y of its own, and its startOffset is not one.
            if (n.Name == "textPath" || n.Attribute(name) is not { } text) return null;
            var list = Lists(n, name, text);
            return index < list.Count ? Length(list[index], own, side) : null;
        }
    }

    private SvgStyle? _laidStyle;
    private readonly Dictionary<(SvgNode, string), List<SvgLength>> _lists = [];
    private readonly Dictionary<SvgNode, List<float>> _turns = [];

    private List<SvgLength> Lists(SvgNode node, string name, string text)
    {
        if (!_lists.TryGetValue((node, name), out var list)) _lists[(node, name)] = list = SvgLength.List(text);
        return list;
    }

    private List<float>? Turns(SvgNode node)
    {
        if (node.Attribute("rotate") is not { } text) return null;
        if (!_turns.TryGetValue(node, out var list)) _turns[node] = list = SvgScanner.Numbers(text);
        return list;
    }

    private Along? AlongPath(SvgNode node, SvgStyle style)
    {
        SKPath path;
        if (node.Attribute("path") is { } data)
        {
            using var outline = new SvgOutline(vertices: false);
            outline.Data(data);
            path = outline.Detach();
        }
        else
        {
            if (_document.ById(node.Reference) is not { } target || !IsShape(target)) return null;
            using var outline = new SvgOutline(vertices: false);
            var targetStyle = StyleOf(target);
            Outline(target, targetStyle, outline);
            path = outline.Detach();
            if (targetStyle.Transform is not null) path.Transform(Transform(target, targetStyle));
        }
        Keep(path);
        float start = 0;
        if (node.Attribute("startOffset") is { } offset && SvgLength.TryParse(offset, out var length))
            start = length.Unit == SvgUnit.Percent ? length.Value * PathLength(path) : Length(length, style, Side.Across);
        return new Along(path, start);
    }

    private static float PathLength(SKPath path)
    {
        using var measure = new SKPathMeasure(path);
        float length = 0;
        do length += measure.Length; while (measure.NextContour());
        return length;
    }

    // ──── From letters to glyphs in their places ────

    private void Set(TextLayer layer, List<Letter> letters, string text, SvgStyle style, List<Fitted> fitted)
    {
        if (letters.Count == 0) return;
        var ends = new HashSet<int>();
        foreach (var f in fitted) { ends.Add(f.From); ends.Add(f.To); }

        // A chunk begins where the file gives a place, and is anchored there.
        float x = 0, y = 0;
        for (int from = 0; from < letters.Count;)
        {
            int to = from + 1;
            while (to < letters.Count && !letters[to].Starts && letters[to].Path == letters[from].Path) to++;
            var pieces = Pieces(letters, from, to, text, ends, style);
            Fit(pieces, fitted);

            var first = letters[from];
            if (!float.IsNaN(first.X)) x = first.X;
            if (!float.IsNaN(first.Y)) y = first.Y;
            float width = 0;
            foreach (var piece in pieces) width += piece.Dx + piece.Width;
            // The spacing after the last letter counts for the anchor, as in the browsers.
            float back = first.Style.Anchor switch
            {
                SvgAnchor.Middle => width / 2,
                SvgAnchor.End => width,
                _ => 0,
            };
            if (first.Style.RightToLeft && first.Style.Anchor != SvgAnchor.Middle) back = width - back;
            x -= back;
            float baseline = first.Path >= 0 ? 0 : y;
            foreach (var piece in Visual(pieces))
            {
                x += piece.Dx;
                baseline += piece.Dy;
                piece.X = x;
                piece.Y = baseline - piece.Raise + Baseline(piece);
                x += piece.Width;
                Cover(layer, piece);
            }
            if (first.Path < 0) y = baseline;
            layer.Pieces.AddRange(pieces);
            from = to;
        }
    }

    /// <summary>Gives the letters of an element with a textLength that length.</summary>
    private static void Fit(List<Piece> pieces, List<Fitted> fitted)
    {
        // Those inside others come first.
        foreach (var fit in fitted)
        {
            float natural = 0;
            int advancing = 0;
            foreach (var piece in pieces)
                if (piece.From >= fit.From && piece.To <= fit.To)
                {
                    natural += piece.Width + piece.Dx;
                    advancing += piece.Advancing;
                }
            if (advancing == 0 || natural <= 0) continue;
            float scale = fit.Length / natural, each = advancing > 1 ? (fit.Length - natural) / (advancing - 1) : 0;
            Piece? last = null;
            foreach (var piece in pieces)
                if (piece.From >= fit.From && piece.To <= fit.To)
                {
                    if (fit.Glyphs)
                    {
                        piece.Stretch *= scale;
                        piece.Extra *= scale;
                        piece.Less *= scale;
                    }
                    else
                    {
                        piece.Extra += each;
                        if (piece.Advancing > 0) last = piece;
                    }
                }
            // Between the letters, and none after the last.
            if (last is not null) last.Less += each;
        }
    }

    private List<Piece> Pieces(List<Letter> letters, int from, int to, string text, HashSet<int> ends, SvgStyle style)
    {
        var pieces = new List<Piece>();
        int start = letters[from].Start, end = letters[to - 1].Start + letters[to - 1].Length;
        string chunk = text[start..end];
        byte[]? levels = null;
        if (style.RightToLeft || NeedsLevels(chunk))
            levels = BidiAnalyzer.Levels(chunk, style.RightToLeft ? TextDirection.Rtl : TextDirection.Ltr).Levels;

        var runs = new List<FontRun>();
        for (int i = from; i < to;)
        {
            var first = letters[i];
            byte level = levels?[first.Start - start] ?? 0;
            int next = i + 1;
            while (next < to && letters[next] is var l && l.Style == first.Style && l.Dx == 0 && l.Dy == 0 && l.Turn == first.Turn
                && l.Raise == first.Raise && first.Turn == 0 && !ends.Contains(next) && (levels?[l.Start - start] ?? 0) == level) next++;
            string part = text[first.Start..(letters[next - 1].Start + letters[next - 1].Length)];
            var (family, weight, slant, size) = (Family(first.Style.FontFamily), first.Style.FontWeight, first.Style.FontSlant, first.Style.FontSize);
            FontItemizer.Itemize(part, _fonts!, family, weight, slant, null, runs);
            float letterSpacing = Length(first.Style.LetterSpacing, first.Style, Side.Across), wordSpacing = Length(first.Style.WordSpacing, first.Style, Side.Across);
            bool began = false;
            foreach (var run in runs)
            {
                if (size <= 0) continue;
                // Letters apart are set apart: no fi as one.
                var glyphs = letterSpacing != 0 && level == 0 ? Apart(run, size) : _shaper!.Shape(run.Text, run.Font, size, (level & 1) == 1).Glyphs;
                float width = 0;
                int advancing = 0;
                foreach (var glyph in glyphs)
                {
                    width += glyph.Advance;
                    if (glyph.Advance != 0) advancing++;
                }
                var piece = new Piece
                {
                    Style = first.Style, Font = run.Font, Glyphs = glyphs, From = i, To = next, Turn = first.Turn, Raise = first.Raise,
                    Natural = width, Extra = letterSpacing, Path = first.Path, Level = level, Advancing = advancing,
                };
                if (!began) { piece.Dx = first.Dx; piece.Dy = first.Dy; began = true; }
                if (wordSpacing != 0 && run.Text.Contains(' ')) Space(piece, run.Text, wordSpacing);
                pieces.Add(piece);
            }
            i = next;
        }
        return pieces;

        GlyphPosition[] Apart(FontRun run, float size)
        {
            var all = new List<GlyphPosition>();
            float x = 0;
            for (int i = 0; i < run.Text.Length;)
            {
                int length = StringInfo.GetNextTextElementLength(run.Text, i);
                foreach (var glyph in _shaper!.Shape(run.Text.Substring(i, length), run.Font, size).Glyphs)
                {
                    all.Add(glyph with { X = x + glyph.X });
                }
                float width = 0;
                foreach (var glyph in all) width += glyph.Advance;
                x = width;
                i += length;
            }
            return [.. all];
        }

        // Wider spaces, found by the space's own glyph.
        static void Space(Piece piece, string text, float by)
        {
            using var font = new SKFont((SKTypeface)piece.Font.NativeHandle);
            ushort space = font.GetGlyph(' ');
            var glyphs = (GlyphPosition[])piece.Glyphs.Clone();
            float add = 0;
            for (int i = 0; i < glyphs.Length; i++)
            {
                var glyph = glyphs[i];
                glyphs[i] = glyph with { X = glyph.X + add, Advance = glyph.GlyphId == space ? glyph.Advance + by : glyph.Advance };
                if (glyph.GlyphId == space) add += by;
            }
            piece.Glyphs = glyphs;
            piece.Natural += add;
        }
    }

    private static bool NeedsLevels(string text)
    {
        foreach (char c in text)
            if (c >= 0x0590 && (c <= 0x08FF || c is >= '\uFB1D' and <= '\uFEFC' || char.IsSurrogate(c) || c is '\u200F' or '\u202B' or '\u202E' or '\u2067')) return true;
        return false;
    }

    /// <summary>The pieces from left to right (UAX #9, rule L2).</summary>
    private static List<Piece> Visual(List<Piece> pieces)
    {
        int highest = 0;
        foreach (var piece in pieces) highest = Math.Max(highest, piece.Level);
        if (highest == 0) return pieces;
        var order = new List<Piece>(pieces);
        for (int level = highest; level > 0; level--)
            for (int i = 0; i < order.Count; i++)
            {
                if (order[i].Level < level) continue;
                int end = i + 1;
                while (end < order.Count && order[end].Level >= level) end++;
                order.Reverse(i, end - i);
                i = end;
            }
        return order;
    }

    /// <summary>CSS's generic names, for a font collection that knows one of them.</summary>
    private static string Family(string written)
    {
        if (!written.Contains(',') && !written.Contains('"') && !written.Contains('\'')) return Generic(written.Trim());
        return string.Join(", ", written.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(static n => Generic(n.Trim('"', '\''))));

        static string Generic(string name) => name.ToLowerInvariant() switch
        {
            // The faces browsers have for these, which files are made with; Linux has others of the same widths.
            "serif" or "ui-serif" => "Times New Roman, serif",
            "sans-serif" or "ui-sans-serif" => "Arial, sans-serif",
            "system-ui" or "-apple-system" or "blinkmacsystemfont" => OperatingSystem.IsWindows() ? "Segoe UI" : OperatingSystem.IsMacOS() ? ".AppleSystemUIFont" : "sans-serif",
            "ui-monospace" => FontFamilies.Monospace,
            _ => name,
        };
    }

    /// <summary>How far down from where the file puts it the baseline is.</summary>
    private static float Baseline(Piece piece)
    {
        if (piece.Style.Baseline is not { } baseline) return 0;
        using var font = new SKFont((SKTypeface)piece.Font.NativeHandle, piece.Style.FontSize);
        var metrics = font.Metrics;
        return baseline switch
        {
            "middle" => metrics.XHeight / 2,
            "central" => -(metrics.Ascent + metrics.Descent) / 2,
            "hanging" => -metrics.Ascent * 0.8f,
            "mathematical" => -metrics.Ascent * 0.5f,
            "text-before-edge" or "before-edge" or "text-top" or "top" => -metrics.Ascent,
            "text-after-edge" or "after-edge" or "ideographic" or "text-bottom" or "bottom" => -metrics.Descent,
            _ => 0,
        };
    }

    private static void Cover(TextLayer layer, Piece piece)
    {
        using var font = new SKFont((SKTypeface)piece.Font.NativeHandle, piece.Style.FontSize);
        var metrics = font.Metrics;
        SKRect box;
        if (piece.Path >= 0)
        {
            // Near enough: the line it is on, and a letter's height around it.
            box = layer.Paths[piece.Path].Path.TightBounds;
            box.Inflate(piece.Style.FontSize, piece.Style.FontSize);
        }
        else
        {
            box = new SKRect(0, metrics.Ascent, piece.Width, metrics.Descent);
            if (piece.Turn != 0) box = SKMatrix.CreateRotationDegrees(piece.Turn).MapRect(box);
            box.Offset(piece.X, piece.Y);
        }
        layer.Box = layer.Box is { } all ? Around(all, box) : box;
    }

    // ──── Drawing them ────

    private const float OutlineSize = 1024;

    /// <summary>Adds the outlines of a piece's glyphs, and tells which are pictures instead.</summary>
    private void Outlines(TextLayer layer, Piece piece, SKPathBuilder into, List<(Piece, int)>? pictures)
    {
        var typeface = (SKTypeface)piece.Font.NativeHandle;
        bool colour = HasColour(typeface);
        for (int i = 0; i < piece.Glyphs.Length; i++)
        {
            ushort id = (ushort)piece.Glyphs[i].GlyphId;
            if (colour) { pictures?.Add((piece, i)); continue; }
            if (!_glyphs.TryGetValue((typeface, id), out var outline))
            {
                // Read at a large size: a font's outlines come in 64ths of a pixel, and a picture may set text in
                // letters of half a unit.
                using var font = new SKFont(typeface, OutlineSize) { Hinting = SKFontHinting.None, LinearMetrics = true, Subpixel = true };
                _glyphs[(typeface, id)] = outline = font.GetGlyphPath(id);
            }
            if (outline is null || outline.IsEmpty || Matrix(layer, piece, i) is not { } matrix) continue;
            float scale = piece.Style.FontSize / OutlineSize;
            into.AddPath(outline, matrix.PreConcat(SKMatrix.CreateScale(scale, scale)), SKPathAddMode.Append);
        }
    }

    /// <summary>What puts a glyph in its place. Null for one that is past the end of its path.</summary>
    private static SKMatrix? Matrix(TextLayer layer, Piece piece, int index)
    {
        var glyph = piece.Glyphs[index];
        int before = 0;
        if (piece.Extra != 0)
            for (int i = 0; i < index; i++)
                if (piece.Glyphs[i].Advance != 0) before++;
        // In a right-to-left run the glyphs are in the order they are seen in too.
        float x = glyph.X * piece.Stretch + before * piece.Extra;
        if (piece.Path < 0)
        {
            var matrix = SKMatrix.CreateTranslation(piece.X, piece.Y);
            if (piece.Turn != 0) matrix = matrix.PreConcat(SKMatrix.CreateRotationDegrees(piece.Turn));
            matrix = matrix.PreConcat(SKMatrix.CreateTranslation(x, glyph.Y));
            return piece.Stretch == 1 ? matrix : matrix.PreConcat(SKMatrix.CreateScale(piece.Stretch, 1));
        }

        var along = layer.Paths[piece.Path];
        float half = glyph.Advance * piece.Stretch / 2;
        float at = along.Start + piece.X + x + half;
        if (at < 0) return null;
        using var measure = new SKPathMeasure(along.Path);
        while (at > measure.Length)
        {
            at -= measure.Length;
            if (!measure.NextContour()) return null;
        }
        if (!measure.GetPositionAndTangent(at, out var position, out var tangent)) return null;
        var onPath = SKMatrix.CreateTranslation(position.X, position.Y)
            .PreConcat(SKMatrix.CreateRotation(MathF.Atan2(tangent.Y, tangent.X)))
            .PreConcat(SKMatrix.CreateTranslation(-half, piece.Y + glyph.Y));
        if (piece.Turn != 0) onPath = onPath.PreConcat(SKMatrix.CreateRotationDegrees(piece.Turn));
        return piece.Stretch == 1 ? onPath : onPath.PreConcat(SKMatrix.CreateScale(piece.Stretch, 1));
    }

    private readonly Dictionary<SKTypeface, bool> _colourFaces = new(ReferenceEqualityComparer.Instance);

    private bool HasColour(SKTypeface typeface)
    {
        if (!_colourFaces.TryGetValue(typeface, out bool colour)) _colourFaces[typeface] = colour = SkiaFontCollection.HasColourTable(typeface);
        return colour;
    }

    private void DrawColourGlyph(TextLayer layer, Piece piece, int index)
    {
        if (Matrix(layer, piece, index) is not { } matrix) return;
        using var font = new SKFont((SKTypeface)piece.Font.NativeHandle, piece.Style.FontSize) { Subpixel = true, Hinting = SKFontHinting.None };
        using var builder = new SKTextBlobBuilder();
        builder.AddPositionedRun([(ushort)piece.Glyphs[index].GlyphId], font, [SKPoint.Empty]);
        using var blob = builder.Build();
        if (blob is null) return;
        using var paint = new SKPaint { IsAntialias = true };
        if (!TryPaint(piece.Style.Fill, piece.Style.FillOpacity, piece.Style, () => layer.Box ?? SKRect.Empty, paint)) return;
        using var tint = Tint is { } color && !_masking ? SKColorFilter.CreateBlendMode(color, SKBlendMode.SrcIn) : null;
        paint.ColorFilter = tint;
        _canvas.Save();
        _canvas.Concat(matrix);
        _canvas.DrawText(blob, 0, 0, paint);
        _canvas.Restore();
    }

    /// <summary>A line under, over or through the pieces, as thick and where the font has it.</summary>
    private void Decorate(TextLayer layer, int from, int to, string lines, SvgStyle by, Func<SKRect> box)
    {
        using var builder = new SKPathBuilder();
        for (int i = from; i < to; i++)
        {
            var piece = layer.Pieces[i];
            if (piece.Path >= 0 || piece.Width <= 0) continue;
            using var font = new SKFont((SKTypeface)piece.Font.NativeHandle, by.FontSize);
            var metrics = font.Metrics;
            float thick = metrics.UnderlineThickness is > 0 and var t ? t : by.FontSize / 14;
            if (lines.Contains("underline")) Line(metrics.UnderlinePosition ?? by.FontSize / 10);
            if (lines.Contains("overline")) Line(metrics.Ascent + thick);
            if (lines.Contains("line-through")) Line(metrics.StrikeoutPosition ?? -metrics.XHeight / 2);

            void Line(float y)
            {
                using var line = new SKPathBuilder();
                line.AddRect(SKRect.Create(0, y - thick / 2, piece.Width, thick), SKPathDirection.Clockwise);
                using var path = line.Detach();
                var matrix = SKMatrix.CreateTranslation(piece.X, piece.Y);
                if (piece.Turn != 0) matrix = matrix.PreConcat(SKMatrix.CreateRotationDegrees(piece.Turn));
                builder.AddPath(path, matrix, SKPathAddMode.Append);
            }
        }
        using var all = builder.Detach();
        if (!all.IsEmpty) PaintText(all, by, box);
    }
}
