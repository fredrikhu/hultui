using SkiaSharp;

namespace HultUI.Rendering.Skia.Svg;

// Colours, gradients and patterns; clips and masks.
internal sealed partial class SvgPainter
{
    /// <summary>Sets <paramref name="into"/> up for a fill or a stroke. False when there is nothing to paint with.</summary>
    private bool TryPaint(SvgPaint paint, float opacity, SvgStyle style, Func<SKRect> box, SKPaint into)
    {
        if (opacity <= 0) return false;
        for (int round = 0; round < 4 && paint.Kind is SvgPaintKind.ContextFill or SvgPaintKind.ContextStroke; round++)
        {
            if (_context is null) return false;
            var around = _contextBox;
            style = _context;
            paint = paint.Kind == SvgPaintKind.ContextFill ? _context.Fill : _context.Stroke;
            box = () => around;
        }
        switch (paint.Kind)
        {
            case SvgPaintKind.Color: return Plain(paint.Color);
            case SvgPaintKind.CurrentColor: return Plain(style.Color);
            case SvgPaintKind.Server:
                if (_document.ById(paint.Id) is { Name: "linearGradient" or "radialGradient" or "pattern" } server)
                {
                    if (Server(server, box, out var color) is { } shader)
                    {
                        into.Shader = shader;
                        into.ColorF = new SKColorF(0, 0, 0, opacity);
                        return true;
                    }
                    if (color is { } flat) return Plain(flat);
                    // A shape without an area cannot have its box filled.
                    if (server.Name == "pattern") return false;
                }
                return paint.Otherwise switch
                {
                    SvgPaintKind.Color => Plain(paint.Color),
                    SvgPaintKind.CurrentColor => Plain(style.Color),
                    _ => false,
                };
            default: return false;
        }

        bool Plain(SKColor color)
        {
            if (color.Alpha == 0) return false;
            SKColorF c = Seen(color);
            into.ColorF = c.WithAlpha(c.Alpha * opacity);
            return true;
        }
    }

    private SKShader? Server(SvgNode node, Func<SKRect> box, out SKColor? flat)
    {
        flat = null;
        return node.Name == "pattern" ? Pattern(node, box) : Gradient(node, box, out flat);
    }

    /// <summary>The element, then those it takes what it does not say from.</summary>
    private List<SvgNode> Lineage(SvgNode node)
    {
        var line = new List<SvgNode> { node };
        while (line.Count < 32 && _document.ById(line[^1].Reference) is { } next && !line.Contains(next)) line.Add(next);
        return line;
    }

    private static string? From(List<SvgNode> lineage, string name)
    {
        foreach (var node in lineage)
            if (node.Attribute(name) is { } value)
                return value;
        return null;
    }

    private SKMatrix OwnTransform(List<SvgNode> lineage, string name)
    {
        foreach (var node in lineage)
        {
            if ((node.Css?.GetValueOrDefault("transform") ?? node.Attribute(name)) is { } text)
                return SvgTransform.TryParse(text, SvgStyle.MediumFontSize, _viewport, out var matrix) ? matrix : SKMatrix.Identity;
        }
        return SKMatrix.Identity;
    }

    private SKShader? Gradient(SvgNode node, Func<SKRect> around, out SKColor? flat)
    {
        flat = null;
        var lineage = Lineage(node);
        var stops = lineage.Find(static n => n.Children.Exists(static c => c.Name == "stop"));
        if (stops is null) return null;

        var colors = new List<SKColor>();
        var places = new List<float>();
        foreach (var stop in stops.Children)
        {
            if (stop.Name != "stop") continue;
            var style = StyleOf(stop);
            float at = stop.Attribute("offset") is { } text && SvgLength.TryParse(text, out var length) ? length.Value : 0;
            places.Add(Math.Clamp(at, places.Count > 0 ? places[^1] : 0, 1));
            colors.Add(Seen(style.StopColor.WithAlpha((byte)MathF.Round(style.StopColor.Alpha * style.StopOpacity))));
        }
        if (colors.Count == 1) { flat = colors[0]; return null; }

        bool shares = From(lineage, "gradientUnits") != "userSpaceOnUse";
        var matrix = OwnTransform(lineage, "gradientTransform");
        if (shares)
        {
            var box = around();
            if (!(box.Width > 0 && box.Height > 0)) return null;
            matrix = SKMatrix.CreateScaleTranslation(box.Width, box.Height, box.Left, box.Top).PreConcat(matrix);
        }
        if (!matrix.IsInvertible) { flat = colors[^1]; return null; }
        var mode = From(lineage, "spreadMethod") switch
        {
            "reflect" => SKShaderTileMode.Mirror,
            "repeat" => SKShaderTileMode.Repeat,
            _ => SKShaderTileMode.Clamp,
        };
        SKColor[] colorList = [.. colors];
        float[] placeList = [.. places];

        float At(string name, Side side, float otherwise)
        {
            if (From(lineage, name) is not { } text || !SvgLength.TryParse(text, out var length))
                length = new SvgLength(otherwise, SvgUnit.Percent);
            return shares ? length.Resolve(SvgStyle.MediumFontSize, 1) : Length(length, _initial, side);
        }

        if (node.Name == "linearGradient")
        {
            var from = new SKPoint(At("x1", Side.Across, 0), At("y1", Side.Down, 0));
            var to = new SKPoint(At("x2", Side.Across, 1), At("y2", Side.Down, 0));
            if (from == to) { flat = colors[^1]; return null; }
            return Keep(SKShader.CreateLinearGradient(from, to, colorList, placeList, mode, matrix));
        }

        float r = At("r", Side.Slanted, 0.5f);
        if (r <= 0) { flat = colors[^1]; return null; }
        var middle = new SKPoint(At("cx", Side.Across, 0.5f), At("cy", Side.Down, 0.5f));
        var focus = new SKPoint(From(lineage, "fx") is null ? middle.X : At("fx", Side.Across, 0.5f),
            From(lineage, "fy") is null ? middle.Y : At("fy", Side.Down, 0.5f));
        float inner = Math.Max(0, At("fr", Side.Slanted, 0));
        // A focus outside the circle is taken to lie just inside its edge.
        var off = focus - middle;
        if (off.Length > r * 0.999f) focus = middle + new SKPoint(off.X * r * 0.999f / off.Length, off.Y * r * 0.999f / off.Length);
        return Keep(focus == middle && inner == 0
            ? SKShader.CreateRadialGradient(middle, r, colorList, placeList, mode, matrix)
            : SKShader.CreateTwoPointConicalGradient(focus, Math.Min(inner, r), middle, r, colorList, placeList, mode, matrix));
    }

    private SKShader? Pattern(SvgNode node, Func<SKRect> around)
    {
        var lineage = Lineage(node);
        var content = lineage.Find(static n => n.Children.Exists(static c => !c.IsText));
        if (content is null || _tiles >= MostTilesInside) return null;

        bool shares = From(lineage, "patternUnits") != "userSpaceOnUse";
        bool contentShares = From(lineage, "patternContentUnits") == "objectBoundingBox";
        var box = shares || contentShares ? around() : SKRect.Empty;
        if ((shares || contentShares) && !(box.Width > 0 && box.Height > 0)) return null;

        float At(string name, Side side)
        {
            if (From(lineage, name) is not { } text || !SvgLength.TryParse(text, out var length)) return 0;
            return shares ? length.Resolve(SvgStyle.MediumFontSize, 1) * (side == Side.Across ? box.Width : box.Height)
                : Length(length, _initial, side);
        }
        float width = At("width", Side.Across), height = At("height", Side.Down);
        if (!(width > 0 && height > 0)) return null;
        var tile = SKRect.Create(At("x", Side.Across) + (shares ? box.Left : 0), At("y", Side.Down) + (shares ? box.Top : 0), width, height);
        var matrix = OwnTransform(lineage, "patternTransform");
        if (!matrix.IsInvertible || !MayGoOn() || !_active.Add(content)) return null;

        var style = StyleOf(content);
        using var recorder = new SKPictureRecorder();
        var (outerCanvas, outerViewport) = (_canvas, _viewport);
        // Recorded at the origin and put in its place by the matrix: the shader leaves out where a tile begins.
        var from = new SKRect(0, 0, width, height);
        _canvas = recorder.BeginRecording(from);
        if (!style.Overflow) _canvas.ClipRect(from);
        var view = lineage.Find(static n => n.Attribute("viewBox") is not null);
        if (view is not null && ViewBox(view) is { Width: > 0, Height: > 0 } viewBox)
        {
            _canvas.Concat(Fit(viewBox, from, From(lineage, "preserveAspectRatio")));
            _viewport = viewBox.Size;
        }
        else if (contentShares)
        {
            _canvas.Scale(box.Width, box.Height);
        }
        _tiles++;
        Children(content, style);
        _tiles--;
        (_canvas, _viewport) = (outerCanvas, outerViewport);
        _active.Remove(content);
        using var picture = recorder.EndRecording();
        matrix = matrix.PreConcat(SKMatrix.CreateTranslation(tile.Left, tile.Top));
        if (PageDots <= 0) return Keep(picture.ToShader(SKShaderTileMode.Repeat, SKShaderTileMode.Repeat, SKFilterMode.Linear, matrix, from));

        var all = _canvas.TotalMatrix.PreConcat(matrix);
        int across = Pixels(width, all.ScaleX, all.SkewY), down = Pixels(height, all.SkewX, all.ScaleY);
        using var surface = SKSurface.Create(new SKImageInfo(across, down, SKImageInfo.PlatformColorType, SKAlphaType.Premul));
        surface.Canvas.Scale(across / width, down / height);
        surface.Canvas.DrawPicture(picture);
        using var image = surface.Snapshot();
        return Keep(image.ToShader(SKShaderTileMode.Repeat, SKShaderTileMode.Repeat, new SKSamplingOptions(SKFilterMode.Linear),
            matrix.PreConcat(SKMatrix.CreateScale(width / across, height / down))));

        int Pixels(float length, float x, float y) => (int)Math.Clamp(MathF.Ceiling(length * MathF.Sqrt(x * x + y * y) * PageDots), 1f, MostTilePixels);
    }

    // ──── Clips ────

    /// <summary>Clips to what <paramref name="value"/> names. False when nothing is left to see.</summary>
    private bool Clip(string value, SvgStyle style, Func<SKRect> box)
    {
        if (SvgStyle.Url(value, out _) is not { } id)
        {
            using var basic = BasicShape(value, style, box);
            if (basic is null) return true;
            _canvas.ClipPath(basic, SKClipOperation.Intersect, antialias: true);
            return true;
        }
        if (_document.ById(id) is not { Name: "clipPath" } node) return true;
        using var outline = ClipOutline(node, box);
        if (outline is null || outline.IsEmpty) return false;
        _canvas.ClipPath(outline, SKClipOperation.Intersect, antialias: true);
        return true;
    }

    private SKPath? ClipOutline(SvgNode node, Func<SKRect> box)
    {
        if (!MayGoOn() || !_active.Add(node)) return null;
        var style = StyleOf(node);
        var parts = new List<SKPath>();
        foreach (var child in node.Children)
            if (ClipPart(child, style) is { } part)
                parts.Add(part);
        var outline = Together(parts);

        var matrix = Transform(node, style);
        if (node.Attribute("clipPathUnits") == "objectBoundingBox")
        {
            var b = box();
            matrix = matrix.PreConcat(SKMatrix.CreateScaleTranslation(b.Width, b.Height, b.Left, b.Top));
        }
        if (outline is not null && !matrix.IsIdentity) outline.Transform(matrix);
        if (outline is not null) outline = ClipAgain(outline, style, box);
        _active.Remove(node);
        return outline;
    }

    /// <summary>A clip that is clipped itself: what both let through.</summary>
    private SKPath? ClipAgain(SKPath outline, SvgStyle style, Func<SKRect> box)
    {
        if (style.ClipPath is null || SvgStyle.Url(style.ClipPath, out _) is not { } id
            || _document.ById(id) is not { Name: "clipPath" } other) return outline;
        using var second = ClipOutline(other, box);
        using var first = outline;
        return second is null ? null : first.Op(second, SKPathOp.Intersect);
    }

    private SKPath? ClipPart(SvgNode child, SvgStyle outer)
    {
        if (child.IsText || !MayGoOn()) return null;
        var style = outer.For(child);
        if (!style.Display || !style.Visible) return null;
        SKPath? path = null;
        if (IsShape(child))
        {
            using var shape = new SvgOutline(vertices: false);
            Outline(child, style, shape);
            path = shape.Detach();
        }
        else if (child.Name == "text" && _fonts is not null)
        {
            path = TextOutline(child, style);
        }
        else if (child.Name == "use" && _document.ById(child.Reference) is { } target && (IsShape(target) || target.Name == "text"))
        {
            path = ClipPart(target, style);
            path?.Transform(SKMatrix.CreateTranslation(Length(child, "x", style, Side.Across), Length(child, "y", style, Side.Down)));
        }
        if (path is null) return null;
        if (child.Name != "use") path.FillType = style.ClipEvenOdd ? SKPathFillType.EvenOdd : SKPathFillType.Winding;
        if (path.IsEmpty) { path.Dispose(); return null; }
        if (style.ClipPath is not null)
        {
            var box = path.TightBounds;
            path = ClipAgain(path, style, () => box);
        }
        if (style.Transform is not null) path?.Transform(Transform(child, style));
        return path;
    }

    private static SKPath? Together(List<SKPath> parts)
    {
        if (parts.Count == 0) return null;
        if (parts.Count == 1) return parts[0];
        int points = 0;
        foreach (var part in parts) points += part.PointCount;
        // Working out where outlines cross takes long for very many of them.
        if (points < 20_000)
        {
            using var builder = new SKPath.OpBuilder();
            foreach (var part in parts) builder.Add(part, SKPathOp.Union);
            var all = new SKPath();
            if (builder.Resolve(all))
            {
                foreach (var part in parts) part.Dispose();
                return all;
            }
            all.Dispose();
        }
        using var added = new SKPathBuilder { FillType = SKPathFillType.Winding };
        foreach (var part in parts)
        {
            added.AddPath(part, SKPathAddMode.Append);
            part.Dispose();
        }
        return added.Detach();
    }

    /// <summary>CSS's shapes, for a clip that is written out: <c>circle(50%)</c>, <c>inset(…)</c> and the like. Null for what
    /// is none of them.</summary>
    private static SKPath? BasicShape(string value, SvgStyle style, Func<SKRect> around)
    {
        int open = value.IndexOf('('), close = value.LastIndexOf(')');
        if (open <= 0 || close < open) return null;
        string name = value[..open].Trim(), inside = value[(open + 1)..close];
        var box = around();
        using var outline = new SvgOutline(vertices: false);
        switch (name)
        {
            case "polygon":
                bool first = true;
                bool evenOdd = false;
                foreach (var pair in inside.Split(','))
                {
                    if (pair.Trim() is "evenodd" or "nonzero") { evenOdd = pair.Trim() == "evenodd"; continue; }
                    var xy = SvgLength.List(pair);
                    if (xy.Count != 2) return null;
                    var point = new SKPoint(box.Left + xy[0].Resolve(style.FontSize, box.Width), box.Top + xy[1].Resolve(style.FontSize, box.Height));
                    if (first) outline.Move(point); else outline.Line(point);
                    first = false;
                }
                outline.Close();
                var polygon = outline.Detach();
                polygon.FillType = evenOdd ? SKPathFillType.EvenOdd : SKPathFillType.Winding;
                return polygon;
            case "circle" or "ellipse":
                int at = inside.IndexOf("at ", StringComparison.Ordinal);
                var middle = new SKPoint(box.MidX, box.MidY);
                if (at >= 0)
                {
                    var xy = SvgLength.List(inside[(at + 3)..].Replace("center", "50%").Replace("left", "0%").Replace("top", "0%")
                        .Replace("right", "100%").Replace("bottom", "100%"));
                    if (xy.Count > 0) middle.X = box.Left + xy[0].Resolve(style.FontSize, box.Width);
                    if (xy.Count > 1) middle.Y = box.Top + xy[1].Resolve(style.FontSize, box.Height);
                    inside = inside[..at];
                }
                var radii = SvgLength.List(inside);
                float slanted = MathF.Sqrt((box.Width * box.Width + box.Height * box.Height) / 2);
                float nearX = MathF.Min(middle.X - box.Left, box.Right - middle.X), nearY = MathF.Min(middle.Y - box.Top, box.Bottom - middle.Y);
                float rx, ry;
                if (name == "circle") rx = ry = radii.Count > 0 ? radii[0].Resolve(style.FontSize, slanted) : MathF.Min(nearX, nearY);
                else
                {
                    rx = radii.Count > 0 ? radii[0].Resolve(style.FontSize, box.Width) : nearX;
                    ry = radii.Count > 1 ? radii[1].Resolve(style.FontSize, box.Height) : nearY;
                }
                if (rx > 0 && ry > 0) outline.Ellipse(middle, rx, ry);
                return outline.Detach();
            case "inset":
                int round = inside.IndexOf("round", StringComparison.Ordinal);
                var sides = SvgLength.List(round < 0 ? inside : inside[..round]);
                if (sides.Count == 0) return null;
                float top = sides[0].Resolve(style.FontSize, box.Height);
                float right = (sides.Count > 1 ? sides[1] : sides[0]).Resolve(style.FontSize, box.Width);
                float bottom = (sides.Count > 2 ? sides[2] : sides[0]).Resolve(style.FontSize, box.Height);
                float left = (sides.Count > 3 ? sides[3] : sides.Count > 1 ? sides[1] : sides[0]).Resolve(style.FontSize, box.Width);
                var corner = round < 0 ? [] : SvgLength.List(inside[(round + 5)..]);
                var rect = new SKRect(box.Left + left, box.Top + top, box.Right - right, box.Bottom - bottom);
                if (rect.Width > 0 && rect.Height > 0)
                    outline.Rect(rect, corner.Count > 0 ? corner[0].Resolve(style.FontSize, box.Width) : 0, corner.Count > 0 ? corner[0].Resolve(style.FontSize, box.Height) : 0);
                return outline.Detach();
            case "path":
                int quote = inside.IndexOfAny(['"', '\'']);
                if (quote < 0) return null;
                outline.Data(inside[(quote + 1)..].TrimEnd().TrimEnd('"', '\''));
                var path = outline.Detach();
                path.FillType = inside[..quote].Contains("evenodd") ? SKPathFillType.EvenOdd : SKPathFillType.Winding;
                return path;
            default:
                return null;
        }
    }

    // ──── Masks ────

    /// <summary>Lets through what was drawn since the layer began only where the mask is light.</summary>
    private void DrawMask(SvgNode node, SvgStyle style, Func<SKRect> box)
    {
        using var paint = new SKPaint { BlendMode = SKBlendMode.DstIn };
        using var light = style.AlphaMask ? null : SKColorFilter.CreateLumaColor();
        paint.ColorFilter = light;
        _canvas.SaveLayer(paint);
        _active.Add(node);
        int before = _canvas.Save();
        if (node.Attribute("maskContentUnits") == "objectBoundingBox")
        {
            var b = box();
            _canvas.Translate(b.Left, b.Top);
            _canvas.Scale(b.Width, b.Height);
        }
        bool outer = _masking;
        _masking = true;
        var inner = (style.Transform, style.Opacity);
        style.Transform = null;     // a mask has none
        style.Opacity = 1;
        Layered(node, style, null, () => Children(node, style));
        (style.Transform, style.Opacity) = inner;
        _masking = outer;
        _canvas.RestoreToCount(before);
        _active.Remove(node);
        _canvas.Restore();
    }
}
