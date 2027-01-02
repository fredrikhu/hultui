using SkiaSharp;

namespace HultUI.Rendering.Skia.Svg;

// Filters: a graph of Skia's image filters, one for each step of the file's.
internal sealed partial class SvgPainter
{
    /// <summary>What a step made: the picture (null is what the element drew itself), whether its colours are in linear light,
    /// and the part of the page it covers.</summary>
    private readonly record struct Step(SKImageFilter? Filter, bool Linear, SKRect Region);

    /// <param name="nothing">The element is not to be drawn at all.</param>
    private SKImageFilter? Filter(string value, SvgNode user, SvgStyle style, Func<SKRect> box, out bool nothing)
    {
        nothing = false;
        if (SvgStyle.Url(value, out _) is not { } id) return Functions(value, style);
        // One that is not there: browsers draw the element as if none were asked for.
        if (_document.ById(id) is not { Name: "filter" } node) return null;

        var lineage = Lineage(node);
        var filterStyle = StyleOf(node);
        var around = box();
        bool shares = From(lineage, "filterUnits") != "userSpaceOnUse";
        if (shares && !(around.Width > 0 && around.Height > 0)) { nothing = true; return null; }
        var regionNode = lineage.Find(static n => n.Attribute("width") is not null || n.Attribute("height") is not null
            || n.Attribute("x") is not null || n.Attribute("y") is not null) ?? node;
        var region = Region(regionNode, filterStyle, shares, around, FilterRegion);
        var content = lineage.Find(static n => n.Children.Exists(static c => c.Name.StartsWith("fe", StringComparison.Ordinal)));
        // A filter that does nothing leaves nothing.
        if (content is null || !(region.Width > 0 && region.Height > 0)) { nothing = true; return null; }

        bool unitShares = From(lineage, "primitiveUnits") == "objectBoundingBox";
        var source = new Step(null, false, region);
        var last = source;
        var named = new Dictionary<string, Step>(StringComparer.Ordinal);
        foreach (var step in content.Children)
        {
            if (step.IsText || !step.Name.StartsWith("fe", StringComparison.Ordinal)) continue;
            if (--_left < 0) break;
            var made = Make(step, StyleOf(step));
            last = made;
            if (step.Attribute("result") is { Length: > 0 } name) named[name] = made;
        }
        var end = InSpace(last, linear: false);
        return Keep(SKImageFilter.CreateCrop(region, SKShaderTileMode.Decal, end));

        // ──── Where a step takes its picture from ────

        Step Input(string? name) => name?.Trim() switch
        {
            null or "" => last,
            "SourceGraphic" => source,
            "SourceAlpha" => new(Keep(SKImageFilter.CreateColorFilter(Keep(SKColorFilter.CreateColorMatrix(AlphaOnly)))), false, region),
            "FillPaint" => Paint(style.Fill, style.FillOpacity),
            "StrokePaint" => Paint(style.Stroke, style.StrokeOpacity),
            "BackgroundImage" or "BackgroundAlpha" => new(Keep(SKImageFilter.CreateEmpty()), false, region),
            { } other => named.TryGetValue(other, out var step) ? step : last,
        };

        Step Paint(SvgPaint paint, float opacity)
        {
            using var with = new SKPaint();
            if (!TryPaint(paint, opacity, style, box, with)) return new(Keep(SKImageFilter.CreateEmpty()), false, region);
            var shader = with.Shader ?? Keep(SKShader.CreateColor(with.Color));
            return new(Keep(SKImageFilter.CreateShader(shader, false, region)), false, region);
        }

        SKImageFilter? InSpace(Step step, bool linear) => step.Linear == linear ? step.Filter
            : Keep(SKImageFilter.CreateColorFilter(linear ? Keep(SKColorFilter.CreateSrgbToLinearGamma()) : Keep(SKColorFilter.CreateLinearToSrgbGamma()), step.Filter));

        Step Make(SvgNode step, SvgStyle how)
        {
            bool linear = how.FilterInLinear;
            var (ux, uy) = unitShares ? (around.Width, around.Height) : (1f, 1f);
            var first = Input(step.Attribute("in"));

            // The part of the page the step covers, when it says so.
            bool cut = step.Attribute("x") is not null || step.Attribute("y") is not null || step.Attribute("width") is not null || step.Attribute("height") is not null;
            var area = region;
            if (cut)
            {
                float left = step.Attribute("x") is null ? region.Left : Edge("x", Side.Across, around.Left, around.Width);
                float top = step.Attribute("y") is null ? region.Top : Edge("y", Side.Down, around.Top, around.Height);
                float width = step.Attribute("width") is null ? region.Width : Edge("width", Side.Across, 0, around.Width);
                float height = step.Attribute("height") is null ? region.Height : Edge("height", Side.Down, 0, around.Height);
                area = SKRect.Create(left, top, Math.Max(0, width), Math.Max(0, height));
            }

            float Edge(string name, Side side, float origin, float whole) =>
                unitShares ? origin + Value(name, 0) * whole : Length(step, name, how, side);

            float Value(string name, float otherwise) =>
                step.Attribute(name) is { } text && SvgLength.TryParse(text, out var v) ? v.Value : otherwise;

            (float X, float Y) Two(string name, float otherwise)
            {
                var n = SvgScanner.Numbers(step.Attribute(name));
                return n.Count switch { 0 => (otherwise, otherwise), 1 => (n[0], n[0]), _ => (n[0], n[1]) };
            }

            Step Done(SKImageFilter? filter, bool? space = null) =>
                new(cut ? Keep(SKImageFilter.CreateCrop(area, SKShaderTileMode.Decal, filter)) : filter, space ?? linear, area);

            switch (step.Name)
            {
                case "feGaussianBlur":
                {
                    var (x, y) = Two("stdDeviation", 0);
                    if (x < 0 || y < 0 || (x == 0 && y == 0)) return Done(first.Filter, first.Linear);
                    var edge = step.Attribute("edgeMode") switch { "duplicate" => SKShaderTileMode.Clamp, "wrap" => SKShaderTileMode.Repeat, _ => SKShaderTileMode.Decal };
                    var from = InSpace(first, linear);
                    return Done(Keep(edge == SKShaderTileMode.Decal ? SKImageFilter.CreateBlur(x * ux, y * uy, edge, from)
                        : SKImageFilter.CreateBlur(x * ux, y * uy, edge, from, first.Region)));
                }
                case "feOffset":
                    return Done(Keep(SKImageFilter.CreateOffset(Value("dx", 0) * ux, Value("dy", 0) * uy, first.Filter)), first.Linear);
                case "feFlood":
                    return new(Keep(SKImageFilter.CreateShader(Keep(SKShader.CreateColor(Seen(Faded(how.FloodColor, how.FloodOpacity)))), false, area)), false, area);
                case "feMerge":
                {
                    var layers = new List<SKImageFilter>();
                    bool all = true;
                    foreach (var child in step.Children)
                        if (child.Name == "feMergeNode")
                        {
                            var layer = InSpace(Input(child.Attribute("in")), linear);
                            // Null stands for the element itself, which a list has no place for.
                            layers.Add(layer ?? Keep(SKImageFilter.CreateOffset(0, 0)));
                            all = false;
                        }
                    return all ? new(Keep(SKImageFilter.CreateEmpty()), linear, area) : Done(Keep(SKImageFilter.CreateMerge([.. layers])));
                }
                case "feBlend":
                {
                    var under = InSpace(Input(step.Attribute("in2")), linear);
                    return Done(Keep(SKImageFilter.CreateBlendMode(SvgStyle.BlendMode(step.Attribute("mode")) ?? SKBlendMode.SrcOver, under, InSpace(first, linear))));
                }
                case "feComposite":
                {
                    var under = InSpace(Input(step.Attribute("in2")), linear);
                    var over = InSpace(first, linear);
                    if (step.Attribute("operator") == "arithmetic")
                        return Done(Keep(SKImageFilter.CreateArithmetic(Value("k1", 0), Value("k2", 0), Value("k3", 0), Value("k4", 0), true, under, over)));
                    return Done(Keep(SKImageFilter.CreateBlendMode(step.Attribute("operator") switch
                    {
                        "in" => SKBlendMode.SrcIn,
                        "out" => SKBlendMode.SrcOut,
                        "atop" => SKBlendMode.SrcATop,
                        "xor" => SKBlendMode.Xor,
                        "lighter" => SKBlendMode.Plus,
                        _ => SKBlendMode.SrcOver,
                    }, under, over)));
                }
                case "feColorMatrix":
                {
                    var values = SvgScanner.Numbers(step.Attribute("values"));
                    float[]? matrix = step.Attribute("type") switch
                    {
                        "saturate" => Saturate(values.Count > 0 ? values[0] : 1),
                        "hueRotate" => HueRotate(values.Count > 0 ? values[0] : 0),
                        "luminanceToAlpha" => [0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0.2125f, 0.7154f, 0.0721f, 0, 0],
                        _ => values.Count == 20 ? [.. values] : null,
                    };
                    if (matrix is null) return Done(first.Filter, first.Linear);
                    return Done(Keep(SKImageFilter.CreateColorFilter(Keep(SKColorFilter.CreateColorMatrix(matrix)), InSpace(first, linear))));
                }
                case "feComponentTransfer":
                {
                    var tables = new byte[4][];
                    for (int i = 0; i < 4; i++) tables[i] = Transfer(step.Children.FindLast(c => c.Name == ((string[])["feFuncA", "feFuncR", "feFuncG", "feFuncB"])[i]));
                    return Done(Keep(SKImageFilter.CreateColorFilter(Keep(SKColorFilter.CreateTable(tables[0], tables[1], tables[2], tables[3])), InSpace(first, linear))));
                }
                case "feMorphology":
                {
                    var (x, y) = Two("radius", 0);
                    if (x < 0 || y < 0 || (x == 0 && y == 0)) return Done(first.Filter, first.Linear);
                    return Done(Keep(step.Attribute("operator") == "dilate" ? SKImageFilter.CreateDilate(x * ux, y * uy, first.Filter)
                        : SKImageFilter.CreateErode(x * ux, y * uy, first.Filter)), first.Linear);
                }
                case "feDropShadow":
                {
                    var (x, y) = Two("stdDeviation", 2);
                    var color = Seen(Faded(how.FloodColor, how.FloodOpacity));
                    if (linear) color = ToLinear(color);
                    return Done(Keep(SKImageFilter.CreateDropShadow(Value("dx", 2) * ux, Value("dy", 2) * uy, Math.Max(0, x) * ux, Math.Max(0, y) * uy,
                        color, InSpace(first, linear))));
                }
                case "feTile":
                {
                    if (!(first.Region.Width > 0 && first.Region.Height > 0)) return new(Keep(SKImageFilter.CreateEmpty()), first.Linear, area);
                    return new(Keep(SKImageFilter.CreateTile(first.Region, area, first.Filter)), first.Linear, area);
                }
                case "feTurbulence":
                {
                    var (x, y) = Two("baseFrequency", 0);
                    int octaves = Math.Clamp((int)Value("numOctaves", 1), 0, 10);
                    float seed = MathF.Truncate(Value("seed", 0));
                    bool fractal = step.Attribute("type") == "fractalNoise";
                    if (x < 0 || y < 0 || octaves == 0) return new(Keep(SKImageFilter.CreateEmpty()), linear, area);
                    if (ux != 1 || uy != 1) { x /= ux; y /= uy; }
                    SKShader noise;
                    if (step.Attribute("stitchTiles") == "stitch")
                    {
                        var tile = new SKSizeI((int)MathF.Ceiling(area.Width), (int)MathF.Ceiling(area.Height));
                        noise = fractal ? SKShader.CreatePerlinNoiseFractalNoise(x, y, octaves, seed, tile) : SKShader.CreatePerlinNoiseTurbulence(x, y, octaves, seed, tile);
                    }
                    else
                    {
                        noise = fractal ? SKShader.CreatePerlinNoiseFractalNoise(x, y, octaves, seed) : SKShader.CreatePerlinNoiseTurbulence(x, y, octaves, seed);
                    }
                    return new(Keep(Keep(noise) is { } made ? SKImageFilter.CreateShader(made, false, area) : null), linear, area);
                }
                case "feDisplacementMap":
                {
                    var map = InSpace(Input(step.Attribute("in2")), linear);
                    return Done(Keep(SKImageFilter.CreateDisplacementMapEffect(Channel("xChannelSelector"), Channel("yChannelSelector"),
                        Value("scale", 0) * ux, map ?? Keep(SKImageFilter.CreateOffset(0, 0)), InSpace(first, linear))));

                    SKColorChannel Channel(string name) => step.Attribute(name) switch
                    {
                        "R" => SKColorChannel.R, "G" => SKColorChannel.G, "B" => SKColorChannel.B, _ => SKColorChannel.A,
                    };
                }
                case "feConvolveMatrix":
                {
                    var (ox, oy) = Two("order", 3);
                    int w = (int)ox, h = (int)oy;
                    var kernel = SvgScanner.Numbers(step.Attribute("kernelMatrix"));
                    if (w < 1 || h < 1 || (long)w * h > 256 || kernel.Count != w * h) return Done(first.Filter, first.Linear);
                    // Skia's kernel is the file's read backwards.
                    kernel.Reverse();
                    float sum = 0;
                    foreach (float k in kernel) sum += k;
                    float divisor = Value("divisor", 0);
                    if (divisor == 0) divisor = sum == 0 ? 1 : sum;
                    int tx = (int)Value("targetX", w / 2), ty = (int)Value("targetY", h / 2);
                    if (tx < 0 || ty < 0 || tx >= w || ty >= h) return Done(first.Filter, first.Linear);
                    var edge = step.Attribute("edgeMode") switch { "wrap" => SKShaderTileMode.Repeat, "none" => SKShaderTileMode.Decal, _ => SKShaderTileMode.Clamp };
                    return Done(Keep(SKImageFilter.CreateMatrixConvolution(new SKSizeI(w, h), kernel.ToArray(), 1 / divisor, Value("bias", 0) * 255,
                        new SKPointI(w - 1 - tx, h - 1 - ty), edge, step.Attribute("preserveAlpha") != "true", InSpace(first, linear), first.Region)));
                }
                case "feDiffuseLighting" or "feSpecularLighting":
                    return Light(step, how, InSpace(first, linear), area, linear, unitShares ? around : null);
                case "feImage":
                    return new(Picture(step, how, area, cut) ?? Keep(SKImageFilter.CreateEmpty()), false, area);
                default:
                    return last;
            }
        }
    }

    private static readonly float[] AlphaOnly = [0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1, 0];

    private static SKColor Faded(SKColor color, float opacity) => color.WithAlpha((byte)MathF.Round(color.Alpha * opacity));

    private static SKColor ToLinear(SKColor color)
    {
        return new SKColor(One(color.Red), One(color.Green), One(color.Blue), color.Alpha);
        static byte One(byte value)
        {
            float v = value / 255f;
            return (byte)MathF.Round(255 * (v <= 0.04045f ? v / 12.92f : MathF.Pow((v + 0.055f) / 1.055f, 2.4f)));
        }
    }

    private static float[] Saturate(float s) =>
    [
        0.213f + 0.787f * s, 0.715f - 0.715f * s, 0.072f - 0.072f * s, 0, 0,
        0.213f - 0.213f * s, 0.715f + 0.285f * s, 0.072f - 0.072f * s, 0, 0,
        0.213f - 0.213f * s, 0.715f - 0.715f * s, 0.072f + 0.928f * s, 0, 0,
        0, 0, 0, 1, 0,
    ];

    private static float[] HueRotate(float degrees)
    {
        float c = MathF.Cos(degrees * MathF.PI / 180), s = MathF.Sin(degrees * MathF.PI / 180);
        return
        [
            0.213f + c * 0.787f - s * 0.213f, 0.715f - c * 0.715f - s * 0.715f, 0.072f - c * 0.072f + s * 0.928f, 0, 0,
            0.213f - c * 0.213f + s * 0.143f, 0.715f + c * 0.285f + s * 0.140f, 0.072f - c * 0.072f - s * 0.283f, 0, 0,
            0.213f - c * 0.213f - s * 0.787f, 0.715f - c * 0.715f + s * 0.715f, 0.072f + c * 0.928f + s * 0.072f, 0, 0,
            0, 0, 0, 1, 0,
        ];
    }

    /// <summary>What one channel's value becomes, for each of the 256.</summary>
    private static byte[] Transfer(SvgNode? function)
    {
        var table = new byte[256];
        var values = SvgScanner.Numbers(function?.Attribute("tableValues"));
        string type = function?.Attribute("type") ?? "identity";
        float slope = Number("slope", 1), intercept = Number("intercept", 0);
        float amplitude = Number("amplitude", 1), exponent = Number("exponent", 1), offset = Number("offset", 0);
        for (int i = 0; i < 256; i++)
        {
            float c = i / 255f;
            float v = c;
            switch (type)
            {
                case "table" when values.Count > 0:
                    int n = values.Count - 1;
                    int k = Math.Min((int)(c * n), Math.Max(0, n - 1));
                    v = n == 0 ? values[0] : values[k] + (c - (float)k / n) * n * (values[k + 1] - values[k]);
                    break;
                case "discrete" when values.Count > 0:
                    v = values[Math.Min((int)(c * values.Count), values.Count - 1)];
                    break;
                case "linear": v = slope * c + intercept; break;
                case "gamma": v = amplitude * MathF.Pow(c, exponent) + offset; break;
            }
            table[i] = (byte)Math.Clamp(MathF.Round(v * 255), 0, 255);
        }
        return table;

        float Number(string name, float otherwise) =>
            function?.Attribute(name) is { } text && new SvgScanner(text).TryNumber(out float v) ? v : otherwise;
    }

    private Step Light(SvgNode step, SvgStyle style, SKImageFilter? input, SKRect area, bool linear, SKRect? shares)
    {
        var light = step.Children.Find(static c => c.Name is "feDistantLight" or "fePointLight" or "feSpotLight");
        if (light is null) return new(Keep(SKImageFilter.CreateEmpty()), linear, area);
        float Of(SvgNode node, string name, float otherwise) =>
            node.Attribute(name) is { } text && new SvgScanner(text).TryNumber(out float v) ? v : otherwise;
        var color = linear ? ToLinear(style.LightColor) : style.LightColor;
        float surface = Of(step, "surfaceScale", 1);
        bool diffuse = step.Name == "feDiffuseLighting";
        float k = diffuse ? Of(step, "diffuseConstant", 1) : Of(step, "specularConstant", 1);
        float shine = Of(step, "specularExponent", 1);

        SKPoint3 Point(string x, string y, string z)
        {
            var p = new SKPoint3(Of(light, x, 0), Of(light, y, 0), Of(light, z, 0));
            return shares is { } box ? new SKPoint3(box.Left + p.X * box.Width, box.Top + p.Y * box.Height, p.Z * (box.Width + box.Height) / 2) : p;
        }

        SKImageFilter made;
        if (light.Name == "feDistantLight")
        {
            float azimuth = Of(light, "azimuth", 0) * MathF.PI / 180, elevation = Of(light, "elevation", 0) * MathF.PI / 180;
            var direction = new SKPoint3(MathF.Cos(azimuth) * MathF.Cos(elevation), MathF.Sin(azimuth) * MathF.Cos(elevation), MathF.Sin(elevation));
            made = diffuse ? SKImageFilter.CreateDistantLitDiffuse(direction, color, surface, k, input, area)
                : SKImageFilter.CreateDistantLitSpecular(direction, color, surface, k, shine, input, area);
        }
        else if (light.Name == "fePointLight")
        {
            var at = Point("x", "y", "z");
            made = diffuse ? SKImageFilter.CreatePointLitDiffuse(at, color, surface, k, input, area)
                : SKImageFilter.CreatePointLitSpecular(at, color, surface, k, shine, input, area);
        }
        else
        {
            var at = Point("x", "y", "z");
            var to = Point("pointsAtX", "pointsAtY", "pointsAtZ");
            float focus = Of(light, "specularExponent", 1), cone = Math.Abs(Of(light, "limitingConeAngle", 90));
            if (cone > 90) cone = 90;
            made = diffuse ? SKImageFilter.CreateSpotLitDiffuse(at, to, focus, cone, color, surface, k, input, area)
                : SKImageFilter.CreateSpotLitSpecular(at, to, focus, cone, color, surface, k, shine, input, area);
        }
        return new(Keep(made), linear, area);
    }

    /// <summary>A picture as a filter's step: one in the file itself, or another of its elements.</summary>
    private SKImageFilter? Picture(SvgNode step, SvgStyle style, SKRect area, bool cut)
    {
        using var recorder = new SKPictureRecorder();
        var outer = _canvas;
        _canvas = recorder.BeginRecording(area);
        try
        {
            if (step.Reference is { } id)
            {
                if (_document.ById(id) is not { } target || _tiles >= MostTilesInside || !_active.Add(target)) return null;
                if (cut) _canvas.Translate(area.Left, area.Top);
                _tiles++;
                Draw(target, target.Parent is { } parent ? StyleOf(parent) : _initial);
                _tiles--;
                _active.Remove(target);
            }
            else
            {
                var image = new SvgNode("image", step.Parent)
                {
                    Attributes = new(StringComparer.Ordinal)
                    {
                        ["href"] = step.Attribute("href") ?? "",
                        ["x"] = Text(area.Left), ["y"] = Text(area.Top), ["width"] = Text(area.Width), ["height"] = Text(area.Height),
                        ["preserveAspectRatio"] = step.Attribute("preserveAspectRatio") ?? "xMidYMid",
                    },
                };
                Image(image, style);
            }
        }
        finally
        {
            _canvas = outer;
        }
        return Keep(SKImageFilter.CreatePicture(Keep(recorder.EndRecording()), area));

        static string Text(float value) => value.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>CSS's filter functions: <c>blur(2px) drop-shadow(0 1px 2px #0004)</c>.</summary>
    private SKImageFilter? Functions(string value, SvgStyle style)
    {
        SKImageFilter? last = null;
        foreach (var function in SvgStyleSheet.Split(value, ' '))
        {
            int open = function.IndexOf('(');
            if (open <= 0 || function[^1] != ')') return null;
            string inside = function[(open + 1)..^1].Trim();
            float amount = SvgLength.TryParse(inside, out var given) ? given.Resolve(style.FontSize, 1) : 1;
            float part = Math.Clamp(amount, 0, 1);
            SKColorFilter? color = null;
            switch (function[..open])
            {
                case "blur":
                    if (inside.Length > 0 && amount > 0) last = Keep(SKImageFilter.CreateBlur(amount, amount, last));
                    continue;
                case "drop-shadow":
                    var lengths = new List<float>();
                    var tint = style.Color;
                    foreach (var word in SvgStyleSheet.Split(inside, ' '))
                    {
                        if (SvgLength.TryParse(word, out var length)) lengths.Add(length.Resolve(style.FontSize, 0));
                        else if (SvgColor.TryParse(word, out var c)) tint = c;
                    }
                    if (lengths.Count < 2) return null;
                    float sigma = lengths.Count > 2 ? Math.Max(0, lengths[2]) : 0;
                    last = Keep(SKImageFilter.CreateDropShadow(lengths[0], lengths[1], sigma, sigma, Seen(tint), last));
                    continue;
                case "brightness": color = Scale(Math.Max(0, amount), 0); break;
                case "contrast": color = Scale(Math.Max(0, amount), 0.5f - 0.5f * Math.Max(0, amount)); break;
                case "invert": color = Scale(1 - 2 * part, part); break;
                case "saturate": color = SKColorFilter.CreateColorMatrix(Saturate(Math.Max(0, amount))); break;
                case "grayscale": color = SKColorFilter.CreateColorMatrix(Saturate(1 - part)); break;
                case "hue-rotate":
                    SvgTransform.TryParse($"rotate({inside})", 0, default, out var turn);
                    color = SKColorFilter.CreateColorMatrix(HueRotate(MathF.Atan2(turn.SkewY, turn.ScaleX) * 180 / MathF.PI));
                    break;
                case "opacity": color = SKColorFilter.CreateColorMatrix([1, 0, 0, 0, 0, 0, 1, 0, 0, 0, 0, 0, 1, 0, 0, 0, 0, 0, part, 0]); break;
                case "sepia":
                    float s = 1 - part;
                    color = SKColorFilter.CreateColorMatrix(
                    [
                        0.393f + 0.607f * s, 0.769f - 0.769f * s, 0.189f - 0.189f * s, 0, 0,
                        0.349f - 0.349f * s, 0.686f + 0.314f * s, 0.168f - 0.168f * s, 0, 0,
                        0.272f - 0.272f * s, 0.534f - 0.534f * s, 0.131f + 0.869f * s, 0, 0,
                        0, 0, 0, 1, 0,
                    ]);
                    break;
                default: return null;
            }
            last = Keep(SKImageFilter.CreateColorFilter(Keep(color), last));
        }
        return last;

        static SKColorFilter Scale(float by, float plus) =>
            SKColorFilter.CreateColorMatrix([by, 0, 0, 0, plus, 0, by, 0, 0, plus, 0, 0, by, 0, plus, 0, 0, 0, 1, 0]);
    }
}
