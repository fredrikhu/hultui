using System.Globalization;
using System.Runtime.CompilerServices;
using HultUI.Text;
using SkiaSharp;

namespace HultUI.Rendering.Skia.Svg;

/// <summary>
/// Draws an SVG file onto a canvas, which is mostly one that records: the recording is then drawn at any size.
///
/// <para>It draws what a file says now: scripts, animations, HTML in a <c>foreignObject</c> and anything from
/// another file are left out. A mistake in the file costs the element it is in, as in a browser.</para>
///
/// <para>A file can refer to parts of itself, and a small one that does so again and again asks for billions of
/// shapes, or for a chain of parts longer than the stack. So there is a limit to how many elements are drawn
/// (<see cref="MostElements"/>), to how deep they go and to how many layers lie on each other, and a part that
/// contains itself is left out. What is over a limit is not drawn; the rest is.</para>
/// </summary>
internal sealed partial class SvgPainter : IDisposable
{
    public const int MostElements = 500_000;
    private const int MostPicturesInside = 4;
    // Each is as large as the picture is drawn.
    private const int MostLayersInside = 32;
    // Skia draws one inside another on the stack.
    private const int MostTilesInside = 8;
    // A side of a pattern's tile on a page of PDF.
    private const float MostTilePixels = 2048;
    private const int MostDashes = 50_000;
    // What they take of the elements that may be drawn: they cost that much more.
    private const int LayerCost = 10, FilterCost = 100;

    private readonly SvgDocument _document;
    private readonly SvgStyle _initial;
    private readonly IFontCollection? _fonts;
    private readonly ITextShaper? _shaper;
    private readonly int _depth;

    private SKCanvas _canvas;
    private SKSize _viewport;
    private int _left = MostElements;
    private int _layers, _tiles;
    private readonly HashSet<SvgNode> _active = [];
    private readonly Dictionary<SvgNode, SvgStyle> _styles = [];
    private readonly Dictionary<SvgNode, SKImage?> _images = [];
    private readonly List<IDisposable> _made = [];

    /// <summary>The one colour everything is in, when there is one.</summary>
    public SKColor? Tint { get; init; }
    /// <summary>
    /// The pixels to a unit of the drawing when it is for a page of PDF; 0 on screen. A pattern's tile is then a
    /// picture of that many: PDF has one for a picture, and for a drawing Skia makes one of a point to a pixel.
    /// </summary>
    public float PageDots { get; init; }

    // A mask's colours say how much it lets through: they stay what they are.
    private bool _masking;

    private SKColor Seen(SKColor color) => Tint is { } tint && !_masking ? tint.WithAlpha((byte)((tint.Alpha * color.Alpha + 127) / 255)) : color;

    // Whose fill and stroke a marker's context-fill and context-stroke are.
    private SvgStyle? _context;
    private SKRect _contextBox;

    /// <param name="fonts">What the text is drawn with; no text without.</param>
    /// <param name="color">What <c>currentColor</c> is.</param>
    public SvgPainter(SvgDocument document, SKCanvas canvas, SKColor color, IFontCollection? fonts, ITextShaper? shaper, int depth = 0)
    {
        _document = document;
        _canvas = canvas;
        _initial = new SvgStyle { Color = color };
        _fonts = fonts;
        _shaper = shaper;
        _depth = depth;
        _viewport = Size(document);
    }

    public void Dispose()
    {
        foreach (var made in _made) made.Dispose();
        _made.Clear();
        foreach (var image in _images.Values) image?.Dispose();
        _images.Clear();
        foreach (var outline in _glyphs.Values) outline?.Dispose();
        _glyphs.Clear();
    }

    private T Keep<T>(T made) where T : IDisposable
    {
        _made.Add(made);
        return made;
    }

    /// <summary>Skia makes none of a filter with numbers that are out of bounds: that shows nothing.</summary>
    private SKImageFilter Keep(SKImageFilter? made)
    {
        made ??= SKImageFilter.CreateEmpty();
        _made.Add(made);
        return made;
    }

    private SKShader? Keep(SKShader? made)
    {
        if (made is not null) _made.Add(made);
        return made;
    }

    // ──── The whole picture ────

    /// <summary>The size a file asks for: its width and height, or one of them and the shape of its viewBox, or the
    /// viewBox. One that says nothing is 300 by 150, as everywhere on the web.</summary>
    public static SKSize Size(SvgDocument document)
    {
        var box = ViewBox(document.Root);
        float? width = Side("width"), height = Side("height");
        if (width is { } w && height is { } h) return new SKSize(w, h);
        if (box is { Width: > 0, Height: > 0 } b)
        {
            if (width is { } onlyWidth) return new SKSize(onlyWidth, onlyWidth * b.Height / b.Width);
            if (height is { } onlyHeight) return new SKSize(onlyHeight * b.Width / b.Height, onlyHeight);
            return b.Size;
        }
        return new SKSize(width ?? 300, height ?? 150);

        float? Side(string name) =>
            document.Root[name] is { } text && SvgLength.TryParse(text, out var length) && length.Unit != SvgUnit.Percent
                && length.Resolve(SvgStyle.MediumFontSize, 0) is var side && side > 0 ? side : null;
    }

    /// <summary>Draws the file into a rectangle at the canvas's origin of the size it asks for.</summary>
    public void DrawAll()
    {
        var root = _document.Root;
        var style = StyleOf(root);
        if (!style.Display) return;
        var place = new SKRect(0, 0, _viewport.Width, _viewport.Height);
        if (style.Background.Alpha > 0)
        {
            using var paint = new SKPaint { Color = style.Background };
            _canvas.DrawRect(place, paint);
        }
        _active.Add(root);
        // A shape that blends does so with what the file drew before it, not with what the picture lies on.
        bool apart = _document.Blends;
        if (apart) _canvas.SaveLayer();
        Layered(root, style, place, () => Viewport(root, style, place));
        if (apart) _canvas.Restore();
        _active.Remove(root);
    }

    private SvgStyle StyleOf(SvgNode node)
    {
        if (_styles.TryGetValue(node, out var style)) return style;
        style = (node.Parent is { } parent ? StyleOf(parent) : _initial).For(node);
        _styles[node] = style;
        return style;
    }

    // ──── Lengths and boxes ────

    private enum Side : byte { Across, Down, Slanted }

    private float Length(SvgNode node, string name, SvgStyle style, Side side, float otherwise = 0) =>
        node[name] is { } text && SvgLength.TryParse(text, out var length) ? Length(length, style, side) : otherwise;

    private float Length(SvgLength length, SvgStyle style, Side side) => length.Resolve(style.FontSize, side switch
    {
        Side.Across => _viewport.Width,
        Side.Down => _viewport.Height,
        _ => MathF.Sqrt((_viewport.Width * _viewport.Width + _viewport.Height * _viewport.Height) / 2),
    });

    /// <summary>A rectangle given by x, y, width and height, in shares of <paramref name="box"/> or as it stands.</summary>
    private SKRect Region(SvgNode node, SvgStyle style, bool shares, SKRect box, SKRect otherwise)
    {
        if (!shares)
        {
            float left = Length(node, "x", style, Side.Across, otherwise.Left * _viewport.Width);
            float top = Length(node, "y", style, Side.Down, otherwise.Top * _viewport.Height);
            return SKRect.Create(left, top, Length(node, "width", style, Side.Across, otherwise.Width * _viewport.Width),
                Length(node, "height", style, Side.Down, otherwise.Height * _viewport.Height));
        }
        float Share(string name, float unless) =>
            node[name] is { } text && SvgLength.TryParse(text, out var length) ? length.Resolve(style.FontSize, 1) : unless;
        return SKRect.Create(box.Left + Share("x", otherwise.Left) * box.Width, box.Top + Share("y", otherwise.Top) * box.Height,
            Share("width", otherwise.Width) * box.Width, Share("height", otherwise.Height) * box.Height);
    }

    private static SKRect? ViewBox(SvgNode node)
    {
        var n = SvgScanner.Numbers(node.Attribute("viewBox"));
        return n.Count == 4 && n[2] >= 0 && n[3] >= 0 ? SKRect.Create(n[0], n[1], n[2], n[3]) : null;
    }

    /// <summary>What puts <paramref name="box"/> into <paramref name="place"/>, as <c>preserveAspectRatio</c> says.</summary>
    private static SKMatrix Fit(SKRect box, SKRect place, string? how)
    {
        float sx = place.Width / box.Width, sy = place.Height / box.Height;
        float across = 0.5f, down = 0.5f;
        if (how is not null)
        {
            var words = how.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            int first = words.Length > 0 && words[0] == "defer" ? 1 : 0;
            string align = words.Length > first ? words[first] : "";
            if (align == "none") return SKMatrix.CreateScaleTranslation(sx, sy, place.Left - box.Left * sx, place.Top - box.Top * sy);
            if (align.StartsWith("xMin")) across = 0; else if (align.StartsWith("xMax")) across = 1;
            if (align.EndsWith("YMin")) down = 0; else if (align.EndsWith("YMax")) down = 1;
            sx = sy = words.Length > first + 1 && words[first + 1] == "slice" ? MathF.Max(sx, sy) : MathF.Min(sx, sy);
        }
        else
        {
            sx = sy = MathF.Min(sx, sy);
        }
        return SKMatrix.CreateScaleTranslation(sx, sy,
            place.Left - box.Left * sx + (place.Width - box.Width * sx) * across,
            place.Top - box.Top * sy + (place.Height - box.Height * sy) * down);
    }

    private SKMatrix Transform(SvgNode node, SvgStyle style)
    {
        if (style.Transform is null) return SKMatrix.Identity;
        var box = style.TransformBoxFill ? Bounds(node, style) ?? SKRect.Empty : new SKRect(0, 0, _viewport.Width, _viewport.Height);
        if (!SvgTransform.TryParse(style.Transform, style.FontSize, box.Size, out var matrix)) return SKMatrix.Identity;
        if (style.TransformOrigin is not { } origin && !style.TransformBoxFill) return matrix;

        float x = 0, y = 0;
        var words = (style.TransformOrigin ?? "0 0").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words is ["top" or "bottom", ..]) words = words.Length > 1 ? [words[1], words[0]] : ["center", words[0]];
        x = At(words[0], box.Width);
        y = words.Length > 1 ? At(words[1], box.Height) : box.Height / 2;
        if (style.TransformBoxFill) { x += box.Left; y += box.Top; }
        return SKMatrix.CreateTranslation(x, y).PreConcat(matrix).PreConcat(SKMatrix.CreateTranslation(-x, -y));

        float At(string word, float whole) => word switch
        {
            "left" or "top" => 0,
            "center" => whole / 2,
            "right" or "bottom" => whole,
            _ => SvgLength.TryParse(word, out var length) ? length.Resolve(style.FontSize, whole) : 0,
        };
    }

    // ──── Elements ────

    private static bool IsDrawn(SvgNode node) => node.Name is "g" or "a" or "svg" or "use" or "switch" or "path" or "rect" or "circle"
        or "ellipse" or "line" or "polyline" or "polygon" or "text" or "image";

    private static bool IsShape(SvgNode node) => node.Name is "path" or "rect" or "circle" or "ellipse" or "line" or "polyline" or "polygon";

    /// <summary>Whether the element is for us: not one that needs an extension, or another language than the user's.</summary>
    private static bool Passes(SvgNode node)
    {
        if (node.Attributes.Count == 0) return true;
        if (node.Attribute("requiredExtensions") is { } needs && needs.Trim().Length > 0) return false;
        if (node.Attribute("systemLanguage") is not { } languages) return true;
        string mine = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
        foreach (var language in languages.Split(','))
        {
            var l = language.Trim();
            if (l.Equals(mine, StringComparison.OrdinalIgnoreCase) || l.StartsWith(mine + "-", StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    private void Children(SvgNode node, SvgStyle style)
    {
        if (node.Name == "switch")
        {
            foreach (var child in node.Children)
                // HTML is not drawn, and diagram programs put text beside it for that.
                if (!child.IsText && child.Name != "foreignObject" && Passes(child))
                {
                    Draw(child, style);
                    return;
                }
            return;
        }
        foreach (var child in node.Children) Draw(child, style);
    }

    private void Draw(SvgNode node, SvgStyle outer, SvgNode? user = null)
    {
        if (node.IsText || (!IsDrawn(node) && !(user is not null && node.Name == "symbol"))) return;
        if (!MayGoOn()) return;
        if (!Passes(node)) return;
        var style = outer.For(node);
        if (!style.Display) return;

        if (IsShape(node))
        {
            if (!style.Visible) return;
            using var shape = new Shape(this, node, style);
            if (shape.Path.IsEmpty) return;
            // One that is only filled, or only outlined, fades as its paint does: no layer for it.
            bool one = style.Opacity < 1 && style.Filter is null && style.Mask is null && style.Blend == SKBlendMode.SrcOver
                && (style.Fill.Kind == SvgPaintKind.None || style.Stroke.Kind == SvgPaintKind.None)
                && style.MarkerStart is null && style.MarkerMid is null && style.MarkerEnd is null;
            float fade = one ? style.Opacity : 1;
            if (one) style.Opacity = 1;
            Layered(node, style, null, () => Paint(shape, style, fade));
            return;
        }

        Layered(node, style, null, () =>
        {
            switch (node.Name)
            {
                case "use": Use(node, style); break;
                case "svg" or "symbol": Viewport(node, style, Place(node, style, user)); break;
                case "text": if (_fonts is not null) Text(node, style); break;
                case "image": if (style.Visible) Image(node, style); break;
                default: Children(node, style); break;
            }
        });
    }

    /// <summary>Counts one more element, and says whether it may be drawn.</summary>
    private bool MayGoOn(int cost = 1)
    {
        if (_left <= 0 || !RuntimeHelpers.TryEnsureSufficientExecutionStack()) return false;
        _left -= cost;
        return true;
    }

    /// <summary>Draws with the element's transform, clip, mask, filter, opacity and blend mode around it.</summary>
    /// <param name="box">What their shares are of, when it is known.</param>
    private void Layered(SvgNode node, SvgStyle style, SKRect? box, Action draw)
    {
        bool layer = style.Opacity < 1 || style.Blend != SKBlendMode.SrcOver || style.Isolate;
        if (!layer && style.Transform is null && style.ClipPath is null && style.Mask is null && style.Filter is null)
        {
            draw();
            return;
        }
        if (style.Opacity <= 0) return;

        int before = _canvas.Save(), layers = _layers;
        try
        {
            var matrix = Transform(node, style);
            if (!matrix.IsInvertible) return;
            _canvas.Concat(matrix);

            SKRect Box() => box ??= Bounds(node, style) ?? SKRect.Empty;

            if (style.ClipPath is { } clip && !Clip(clip, style, Box)) return;

            SvgNode? mask = null;
            SvgStyle? maskStyle = null;
            if (style.Mask is not null && _document.ById(style.Mask) is { Name: "mask" } found)
            {
                if (_active.Contains(found)) return;
                mask = found;
                maskStyle = StyleOf(found);
                _canvas.ClipRect(Region(found, maskStyle, found.Attribute("maskUnits") != "userSpaceOnUse", Box(), FilterRegion), antialias: true);
            }

            SKImageFilter? filter = null;
            if (style.Filter is not null)
            {
                filter = Filter(style.Filter, node, style, Box, out bool nothing);
                if (nothing) return;
            }

            if (layer || mask is not null || filter is not null)
            {
                if (_layers + 2 > MostLayersInside || !MayGoOn(filter is null ? LayerCost : FilterCost)) return;
                _layers += 2;
                using var paint = new SKPaint { BlendMode = style.Blend };
                paint.ColorF = new SKColorF(0, 0, 0, style.Opacity);
                if (mask is null) paint.ImageFilter = filter;
                _canvas.SaveLayer(paint);
                if (mask is not null && filter is not null)
                {
                    using var inner = new SKPaint { ImageFilter = filter };
                    _canvas.SaveLayer(inner);
                }
            }
            draw();
            if (mask is not null)
            {
                if (filter is not null) _canvas.Restore();
                DrawMask(mask, maskStyle!, Box);
            }
        }
        finally
        {
            _layers = layers;
            _canvas.RestoreToCount(before);
        }
    }

    private static readonly SKRect FilterRegion = SKRect.Create(-0.1f, -0.1f, 1.2f, 1.2f);

    /// <summary>Where a nested picture goes. A <c>use</c> may give it another size.</summary>
    private SKRect Place(SvgNode node, SvgStyle style, SvgNode? user)
    {
        float Side1(string name, Side side) =>
            user?[name] is { } text && SvgLength.TryParse(text, out var length) ? Length(length, style, side)
            : node[name] is { } own && own != "auto" ? Length(node, name, style, side)
            : side == Side.Across ? _viewport.Width : _viewport.Height;
        bool symbol = node.Name == "symbol";
        return SKRect.Create(symbol ? 0 : Length(node, "x", style, Side.Across), symbol ? 0 : Length(node, "y", style, Side.Down),
            Side1("width", Side.Across), Side1("height", Side.Down));
    }

    private void Viewport(SvgNode node, SvgStyle style, SKRect place)
    {
        if (!(place.Width > 0 && place.Height > 0)) return;
        int before = _canvas.Save();
        var outer = _viewport;
        // The edge of the whole picture is the edge of what it is drawn on.
        if (!style.Overflow && node.Parent is not null) _canvas.ClipRect(place, antialias: true);
        if (ViewBox(node) is { } box)
        {
            if (box.Width > 0 && box.Height > 0)
            {
                _canvas.Concat(Fit(box, place, node.Attribute("preserveAspectRatio")));
                _viewport = box.Size;
                Children(node, style);
            }
        }
        else
        {
            _canvas.Translate(place.Left, place.Top);
            _viewport = place.Size;
            Children(node, style);
        }
        _viewport = outer;
        _canvas.RestoreToCount(before);
    }

    private void Use(SvgNode node, SvgStyle style)
    {
        if (_document.ById(node.Reference) is not { } target || node.IsUnder(target) || !_active.Add(target)) return;
        _canvas.Save();
        _canvas.Translate(Length(node, "x", style, Side.Across), Length(node, "y", style, Side.Down));
        Draw(target, style, node);
        _canvas.Restore();
        _active.Remove(target);
    }

    // ──── Shapes ────

    /// <summary>A shape's outline, and its box when something asks for it.</summary>
    private sealed class Shape : IDisposable
    {
        public readonly SKPath Path;
        public readonly List<SvgVertex>? Vertices;
        private SKRect? _box;
        public SKRect Box => _box ??= Path.ComputeTightBounds();

        public Shape(SvgPainter painter, SvgNode node, SvgStyle style)
        {
            bool markers = node.Name is "path" or "line" or "polyline" or "polygon"
                && (style.MarkerStart ?? style.MarkerMid ?? style.MarkerEnd) is not null;
            using var outline = new SvgOutline(markers);
            painter.Outline(node, style, outline);
            Vertices = outline.Vertices;
            Path = outline.Detach();
        }

        public void Dispose() => Path.Dispose();
    }

    private void Outline(SvgNode node, SvgStyle style, SvgOutline into)
    {
        float X(string name, float otherwise = 0) => Length(node, name, style, Side.Across, otherwise);
        float Y(string name, float otherwise = 0) => Length(node, name, style, Side.Down, otherwise);
        switch (node.Name)
        {
            case "path":
                string? data = node["d"];
                if (data is not null && data.StartsWith("path(")) data = data[5..].TrimEnd(')', ' ').Trim('"', '\'');
                into.Data(data);
                break;
            case "rect":
                float width = X("width"), height = Y("height");
                if (!(width > 0 && height > 0)) break;
                float rx = X("rx", -1), ry = Y("ry", -1);
                if (rx < 0) rx = ry;
                if (ry < 0) ry = rx;
                into.Rect(SKRect.Create(X("x"), Y("y"), width, height), rx, ry);
                break;
            case "circle":
                float r = Length(node, "r", style, Side.Slanted);
                if (r > 0) into.Ellipse(new SKPoint(X("cx"), Y("cy")), r, r);
                break;
            case "ellipse":
                rx = X("rx", -1);
                ry = Y("ry", -1);
                if (rx < 0) rx = ry;
                if (ry < 0) ry = rx;
                if (rx > 0 && ry > 0) into.Ellipse(new SKPoint(X("cx"), Y("cy")), rx, ry);
                break;
            case "line":
                into.Move(new SKPoint(X("x1"), Y("y1")));
                into.Line(new SKPoint(X("x2"), Y("y2")));
                break;
            case "polyline" or "polygon":
                into.Points(node.Attribute("points"), node.Name == "polygon");
                break;
        }
    }

    private void Paint(Shape shape, SvgStyle style, float fade)
    {
        // Fill, stroke and markers in that order, unless paint-order puts some first.
        ReadOnlySpan<char> order = style.PaintOrder;
        bool fill = false, stroke = false, markers = false;
        foreach (var range in order.Split(' '))
        {
            switch (order[range])
            {
                case "fill": Fill(); break;
                case "stroke": Stroke(); break;
                case "markers": Markers(); break;
            }
        }
        Fill();
        Stroke();
        Markers();

        void Fill()
        {
            if (fill) return;
            fill = true;
            shape.Path.FillType = style.FillEvenOdd ? SKPathFillType.EvenOdd : SKPathFillType.Winding;
            using var paint = new SKPaint { IsAntialias = !style.Crisp };
            if (TryPaint(style.Fill, style.FillOpacity * fade, style, () => shape.Box, paint))
                _canvas.DrawPath(shape.Path, paint);
        }

        void Stroke()
        {
            if (stroke) return;
            stroke = true;
            this.Stroke(shape.Path, style, fade, () => shape.Box);
        }

        void Markers()
        {
            if (markers) return;
            markers = true;
            if (shape.Vertices is { Count: > 0 } vertices) this.Markers(vertices, style, shape.Box);
        }
    }

    private void Stroke(SKPath path, SvgStyle style, float fade, Func<SKRect> box)
    {
        if (style.Stroke.Kind == SvgPaintKind.None) return;
        float width = Length(style.StrokeWidth, style, Side.Slanted);
        if (!(width > 0)) return;
        using var paint = new SKPaint
        {
            IsAntialias = !style.Crisp,
            Style = SKPaintStyle.Stroke,
            StrokeWidth = width,
            StrokeCap = style.Cap,
            StrokeJoin = style.Join,
            StrokeMiter = style.MiterLimit,
        };
        if (!TryPaint(style.Stroke, style.StrokeOpacity * fade, style, box, paint)) return;
        using var dashes = Dashes(path, style);
        paint.PathEffect = dashes;

        if (!style.SameStroke)
        {
            _canvas.DrawPath(path, paint);
            return;
        }
        // The line as wide as it says in the picture's own units, whatever the shape is scaled by.
        var matrix = _canvas.TotalMatrix;
        if (!matrix.TryInvert(out var back)) return;
        using var scaled = new SKPath();
        path.Transform(matrix, scaled);
        using var shader = paint.Shader?.WithLocalMatrix(matrix);
        if (shader is not null) paint.Shader = shader;
        _canvas.Save();
        _canvas.Concat(back);
        _canvas.DrawPath(scaled, paint);
        _canvas.Restore();
    }

    private SKPathEffect? Dashes(SKPath path, SvgStyle style)
    {
        if (style.Dashes is not { } lengths) return null;
        int count = lengths.Count;
        var intervals = new float[count % 2 == 0 ? count : count * 2];
        float all = 0;
        for (int i = 0; i < intervals.Length; i++) all += intervals[i] = Length(lengths[i % count], style, Side.Slanted);
        if (!(all > 0) || !float.IsFinite(all)) return null;
        float from = Length(style.DashOffset, style, Side.Slanted), length = PathLength(path);
        if (style.PathLength > 0)
        {
            // The file says how long it takes the outline to be.
            float scale = length / style.PathLength;
            if (!(scale > 0)) return null;
            for (int i = 0; i < intervals.Length; i++) intervals[i] *= scale;
            from *= scale;
            all *= scale;
        }
        // Dashes too fine to see take minutes to draw.
        float dashes = length / all * intervals.Length;
        if (!(dashes < MostDashes) || !float.IsFinite(from)) return null;
        _left -= (int)dashes / 100;
        return SKPathEffect.CreateDash(intervals, from);
    }

    private void Markers(List<SvgVertex> vertices, SvgStyle style, SKRect box)
    {
        float width = Length(style.StrokeWidth, style, Side.Slanted);
        for (int i = 0; i < vertices.Count; i++)
        {
            var id = i == 0 ? style.MarkerStart : i == vertices.Count - 1 ? style.MarkerEnd : style.MarkerMid;
            if (id is not null) Marker(id, vertices[i], style, width, i == 0, box);
            // A line of one point begins and ends there.
            if (i == 0 && vertices.Count == 1 && style.MarkerEnd is { } end) Marker(end, vertices[0], style, width, false, box);
        }
    }

    private void Marker(string id, SvgVertex at, SvgStyle user, float strokeWidth, bool first, SKRect userBox)
    {
        if (_document.ById(id) is not { Name: "marker" } node || !MayGoOn() || !_active.Add(node)) return;
        var style = StyleOf(node);
        float width = Length(node, "markerWidth", style, Side.Across, 3), height = Length(node, "markerHeight", style, Side.Down, 3);
        float scale = node.Attribute("markerUnits") == "userSpaceOnUse" ? 1 : strokeWidth;
        if (width > 0 && height > 0 && scale > 0)
        {
            var box = ViewBox(node);
            var fit = SKMatrix.Identity;
            if (box is { Width: > 0, Height: > 0 } b)
                // Its own origin stays where it is: what counts is the reference point.
                fit = Fit(b, new SKRect(0, 0, width, height), node.Attribute("preserveAspectRatio"));
            var size = box?.Size ?? new SKSize(width, height);
            var origin = box?.Location ?? default;
            var reference = fit.MapPoint(new SKPoint(
                Reference("refX", "left", "right", origin.X, size.Width), Reference("refY", "top", "bottom", origin.Y, size.Height)));
            float turn = node.Attribute("orient") switch
            {
                "auto" => at.Angle,
                "auto-start-reverse" => first ? at.Angle + 180 : at.Angle,
                { } angle when SvgTransform.TryParse($"rotate({angle})", 0, default, out var m) =>
                    MathF.Atan2(m.SkewY, m.ScaleX) * 180 / MathF.PI,
                _ => 0,
            };

            int before = _canvas.Save();
            _canvas.Translate(at.At.X, at.At.Y);
            _canvas.RotateDegrees(turn);
            _canvas.Scale(scale);
            _canvas.Translate(-reference.X, -reference.Y);
            if (!style.Overflow) _canvas.ClipRect(new SKRect(0, 0, width, height), antialias: true);
            var (outerViewport, outerContext, outerBox) = (_viewport, _context, _contextBox);
            (_viewport, _context, _contextBox) = (size, user, userBox);
            _canvas.Concat(fit);
            if (style.Opacity < 1)
            {
                using var fade = new SKPaint { ColorF = new SKColorF(0, 0, 0, style.Opacity) };
                _canvas.SaveLayer(fade);
            }
            Children(node, style);
            (_viewport, _context, _contextBox) = (outerViewport, outerContext, outerBox);
            _canvas.RestoreToCount(before);

            float Reference(string name, string low, string high, float start, float whole) => node.Attribute(name) switch
            {
                null => 0,
                "center" => start + whole / 2,
                { } word when word == low => start,
                { } word when word == high => start + whole,
                _ => Length(node, name, style, name == "refX" ? Side.Across : Side.Down),
            };
        }
        _active.Remove(node);
    }

    // ──── Pictures ────

    private void Image(SvgNode node, SvgStyle style)
    {
        if (Data(node) is not { Length: > 0 } data) return;
        float x = Length(node, "x", style, Side.Across), y = Length(node, "y", style, Side.Down);
        float width = node["width"] is null or "auto" ? float.NaN : Length(node, "width", style, Side.Across);
        float height = node["height"] is null or "auto" ? float.NaN : Length(node, "height", style, Side.Down);
        if (width <= 0 || height <= 0) return;

        SKRect Place(SKSize own)
        {
            if (float.IsNaN(width)) width = float.IsNaN(height) ? own.Width : height * own.Width / own.Height;
            if (float.IsNaN(height)) height = width * own.Height / own.Width;
            return SKRect.Create(x, y, width, height);
        }

        string? how = node.Attribute("preserveAspectRatio");
        if (SvgDocument.Looks(data))
        {
            if (_depth >= MostPicturesInside) return;
            SvgDocument inner;
            try { inner = SvgDocument.Read(data); }
            catch (InvalidOperationException) { return; }
            var own = Size(inner);
            var place = Place(own);
            int before = _canvas.Save();
            _canvas.ClipRect(place, antialias: true);
            _canvas.Concat(Fit(new SKRect(0, 0, own.Width, own.Height), place, how));
            using var painter = new SvgPainter(inner, _canvas, SKColors.Black, _fonts, _shaper, _depth + 1) { _left = _left, Tint = _masking ? null : Tint, PageDots = PageDots };
            painter.DrawAll();
            _left = painter._left;
            _canvas.RestoreToCount(before);
            return;
        }

        if (!_images.TryGetValue(node, out var image)) _images[node] = image = SKImage.FromEncodedData(data);
        if (image is null) return;
        {
            var own = new SKRect(0, 0, image.Width, image.Height);
            var place = Place(own.Size);
            var to = Fit(own, place, how).MapRect(own);
            bool over = to.Width > place.Width * 1.0001f || to.Height > place.Height * 1.0001f;
            if (over)
            {
                _canvas.Save();
                _canvas.ClipRect(place, antialias: true);
            }
            bool pixels = style.ImageRendering is "pixelated" or "crisp-edges" or "-webkit-optimize-contrast";
            using var paint = new SKPaint { IsAntialias = true };
            using var tint = Tint is { } color && !_masking ? SKColorFilter.CreateBlendMode(color, SKBlendMode.SrcIn) : null;
            paint.ColorFilter = tint;
            _canvas.DrawImage(image, own, to, pixels ? new SKSamplingOptions(SKFilterMode.Nearest)
                : new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear), paint);
            if (over) _canvas.Restore();
        }
    }

    /// <summary>The picture written into the file itself, as a <c>data:</c> address. A picture anywhere else is not
    /// fetched.</summary>
    private static byte[]? Data(SvgNode node)
    {
        if (node.Attribute("href") is not { } href) return null;
        var address = href.AsSpan().Trim();
        if (!address.StartsWith("data:", StringComparison.OrdinalIgnoreCase)) return null;
        int comma = address.IndexOf(',');
        if (comma < 0) return null;
        var body = address[(comma + 1)..];
        if (!address[..comma].TrimEnd().EndsWith("base64", StringComparison.OrdinalIgnoreCase))
            return System.Text.Encoding.UTF8.GetBytes(Uri.UnescapeDataString(body.ToString()));
        string text = body.ToString();
        if (text.Contains('%')) text = Uri.UnescapeDataString(text);
        try { return Convert.FromBase64String(text); }
        catch (FormatException) { return null; }
    }

    // ──── What an element covers ────

    /// <summary>The box around an element's shapes, without their lines' width, in its own space: what
    /// <c>objectBoundingBox</c> is. Null when it has none.</summary>
    private SKRect? Bounds(SvgNode node, SvgStyle style, SvgNode? user = null)
    {
        if (IsShape(node))
        {
            using var shape = new Shape(this, node, style);
            return shape.Path.IsEmpty ? null : shape.Box;
        }
        switch (node.Name)
        {
            case "text":
                return _fonts is null ? null : TextBounds(node, style);
            case "image":
                return SKRect.Create(Length(node, "x", style, Side.Across), Length(node, "y", style, Side.Down),
                    Length(node, "width", style, Side.Across), Length(node, "height", style, Side.Down));
            case "use":
                if (_document.ById(node.Reference) is not { } target || node.IsUnder(target) || !_active.Add(target)) return null;
                var used = Inside(target, style, node);
                _active.Remove(target);
                return used is { } u
                    ? SKRect.Create(u.Left + Length(node, "x", style, Side.Across), u.Top + Length(node, "y", style, Side.Down), u.Width, u.Height)
                    : null;
            case "svg" or "symbol":
                var place = node.Parent is null ? new SKRect(0, 0, _viewport.Width, _viewport.Height) : Place(node, style, user);
                if (!(place.Width > 0 && place.Height > 0)) return null;
                var outer = _viewport;
                SKMatrix fit;
                if (ViewBox(node) is { } box)
                {
                    if (!(box.Width > 0 && box.Height > 0)) return null;
                    fit = Fit(box, place, node.Attribute("preserveAspectRatio"));
                    _viewport = box.Size;
                }
                else
                {
                    fit = SKMatrix.CreateTranslation(place.Left, place.Top);
                    _viewport = place.Size;
                }
                var within = All();
                _viewport = outer;
                return within is { } w ? fit.MapRect(w) : null;
            default:
                return All();
        }

        SKRect? All()
        {
            SKRect? all = null;
            foreach (var child in node.Children)
            {
                if (child.IsText || !IsDrawn(child)) continue;
                if (Inside(child, style, null) is not { } one) continue;
                all = all is { } sum ? Around(sum, one) : one;
            }
            return all;
        }

        // A child's box, where its transform puts it.
        SKRect? Inside(SvgNode child, SvgStyle outerStyle, SvgNode? by)
        {
            if ((!IsDrawn(child) && !(by is not null && child.Name == "symbol")) || !MayGoOn()) return null;
            var s = outerStyle.For(child);
            if (!s.Display || Bounds(child, s, by) is not { } own) return null;
            return s.Transform is null ? own : Transform(child, s).MapRect(own);
        }
    }

    // SKRect.Union leaves a flat box out, and a line has one.
    private static SKRect Around(SKRect a, SKRect b) =>
        new(MathF.Min(a.Left, b.Left), MathF.Min(a.Top, b.Top), MathF.Max(a.Right, b.Right), MathF.Max(a.Bottom, b.Bottom));
}
