using HultUI.Core.Styling;
using SkiaSharp;

namespace HultUI.Rendering.Skia.Svg;

internal enum SvgPaintKind : byte { None, Color, CurrentColor, Server, ContextFill, ContextStroke }

/// <summary>What <c>fill</c> or <c>stroke</c> says. <paramref name="Id"/> names a gradient or pattern;
/// <paramref name="Color"/> and <paramref name="Otherwise"/> then say what to paint with when there is none of the name.</summary>
internal readonly record struct SvgPaint(SvgPaintKind Kind, SKColor Color = default, string? Id = null, SvgPaintKind Otherwise = SvgPaintKind.None)
{
    public static bool TryParse(string value, out SvgPaint paint)
    {
        paint = default;
        switch (value)
        {
            case "none": return true;
            case "context-fill": paint = new(SvgPaintKind.ContextFill); return true;
            case "context-stroke": paint = new(SvgPaintKind.ContextStroke); return true;
        }
        if (value.Equals("currentcolor", StringComparison.OrdinalIgnoreCase)) { paint = new(SvgPaintKind.CurrentColor); return true; }
        if (SvgStyle.Url(value, out var rest) is { } id)
        {
            SvgPaint other = default;
            if (rest.Length > 0) TryParse(rest, out other);
            paint = new(SvgPaintKind.Server, other.Color, id, other.Kind);
            return true;
        }
        if (!SvgColor.TryParse(value, out var color)) return false;
        paint = new(SvgPaintKind.Color, color);
        return true;
    }
}

internal enum SvgAnchor : byte { Start, Middle, End }

/// <summary>What an element looks like, worked out: its own properties, and those it has from the element it is in.</summary>
internal sealed class SvgStyle
{
    public const float MediumFontSize = 16f;

    // ──── From the element around it, unless it says otherwise ────
    public SKColor Color = SKColors.Black;
    public SvgPaint Fill = new(SvgPaintKind.Color, SKColors.Black), Stroke;
    public float FillOpacity = 1, StrokeOpacity = 1;
    public bool FillEvenOdd, ClipEvenOdd;
    public SvgLength StrokeWidth = new(1, SvgUnit.None), DashOffset;
    public List<SvgLength>? Dashes;
    public SKStrokeCap Cap = SKStrokeCap.Butt;
    public SKStrokeJoin Join = SKStrokeJoin.Miter;
    public float MiterLimit = 4;
    public string? MarkerStart, MarkerMid, MarkerEnd;
    public string? PaintOrder;
    public bool Visible = true;
    public bool Crisp;
    public string? ImageRendering;
    public bool FilterInLinear = true;
    public string FontFamily = "serif";
    public float FontSize = MediumFontSize;
    public FontWeight FontWeight = FontWeight.Regular;
    public FontSlant FontSlant;
    public SvgAnchor Anchor;
    public SvgLength LetterSpacing, WordSpacing;
    public string? Baseline;
    public bool KeepSpace;
    public bool RightToLeft;
    public string? TextTransform;
    /// <summary>Lines at the text, each in the paint of the element that asked for it.</summary>
    public (string Lines, SvgStyle By)[] Decorations = [];
    private Dictionary<string, string>? _variables;

    // ──── Its own ────
    public bool Display = true;
    public float Opacity = 1;
    public string? ClipPath, Mask, Filter;
    public SKBlendMode Blend = SKBlendMode.SrcOver;
    public bool Isolate;
    public string? Transform, TransformOrigin;
    public bool TransformBoxFill;
    public SKColor StopColor = SKColors.Black, FloodColor = SKColors.Black, LightColor = SKColors.White;
    public float StopOpacity = 1, FloodOpacity = 1;
    public bool Overflow;
    public string? BaselineShift;
    public bool SameStroke;
    public bool AlphaMask;
    /// <summary>How long the file says the outline is, for its dashes; 0 when it does not.</summary>
    public float PathLength;
    public SKColor Background;

    /// <summary>The style of <paramref name="node"/>, an element in the one this is the style of.</summary>
    public SvgStyle For(SvgNode node)
    {
        var style = (SvgStyle)MemberwiseClone();
        style.Display = true;
        style.Opacity = 1;
        style.ClipPath = style.Mask = style.Filter = null;
        style.Blend = SKBlendMode.SrcOver;
        style.Isolate = false;
        style.Transform = style.TransformOrigin = null;
        style.TransformBoxFill = false;
        style.StopColor = style.FloodColor = SKColors.Black;
        style.LightColor = SKColors.White;
        style.StopOpacity = style.FloodOpacity = 1;
        style.Overflow = false;
        style.BaselineShift = null;
        style.SameStroke = false;
        style.AlphaMask = false;
        style.PathLength = 0;
        style.Background = SKColors.Empty;

        var css = node.Css;
        if (css is not null)
        {
            foreach (var (name, value) in css)
            {
                if (!name.StartsWith("--", StringComparison.Ordinal)) continue;
                if (ReferenceEquals(style._variables, _variables))
                    style._variables = _variables is null ? new(StringComparer.Ordinal) : new(_variables, StringComparer.Ordinal);
                style._variables![name] = value;
            }
        }
        // What the others may be in terms of.
        if (node["font"] is { } font) style.SetFont(style.Resolve(font), this);
        if (node["font-size"] is { } size) style.Set("font-size", size, this);
        if (node["color"] is { } color) style.Set("color", color, this);
        foreach (var (name, value) in node.Attributes)
            if (css is null || !css.ContainsKey(name))
                style.Set(name, value, this);
        if (css is not null)
            foreach (var (name, value) in css)
                style.Set(name, value, this);
        return style;
    }

    /// <summary><paramref name="value"/> with what its variables stand for in their place; null when one stands for
    /// nothing.</summary>
    private string? Resolve(string value)
    {
        for (int round = 0; round < 32; round++)
        {
            int at = value.LastIndexOf("var(", StringComparison.OrdinalIgnoreCase);
            if (at < 0) return value.Trim();
            int inside = 0, end = at + 3;
            for (; end < value.Length; end++)
            {
                if (value[end] == '(') inside++;
                else if (value[end] == ')' && --inside == 0) break;
            }
            if (end == value.Length) return null;
            string what = value[(at + 4)..end];
            int comma = what.IndexOf(',');
            string name = (comma < 0 ? what : what[..comma]).Trim();
            string? by = _variables?.GetValueOrDefault(name) ?? (comma < 0 ? null : what[(comma + 1)..].Trim());
            if (by is null || value.Length + by.Length > 100_000) return null;
            value = value[..at] + by + value[(end + 1)..];
        }
        return null;
    }

    private void Set(string name, string written, SvgStyle outer)
    {
        if (name.Length == 0 || name[0] == '-') return;
        string? value = written.Contains("var(", StringComparison.OrdinalIgnoreCase) ? Resolve(written) : written.Trim();
        if (string.IsNullOrEmpty(value)) return;
        // The properties that an element has anyway from the one around it need nothing for "inherit".
        bool inherit = value is "inherit";
        if (value is "unset" or "revert") return;
        switch (name)
        {
            case "color":
                if (!inherit && !IsCurrent(value) && SvgColor.TryParse(value, out var color)) Color = color;
                else if (inherit || IsCurrent(value)) Color = outer.Color;
                break;
            case "fill": if (inherit) Fill = outer.Fill; else if (SvgPaint.TryParse(value, out var fill)) Fill = fill; break;
            case "stroke": if (inherit) Stroke = outer.Stroke; else if (SvgPaint.TryParse(value, out var stroke)) Stroke = stroke; break;
            case "fill-opacity": Share(value, ref FillOpacity); break;
            case "stroke-opacity": Share(value, ref StrokeOpacity); break;
            case "fill-rule": if (!inherit) FillEvenOdd = value == "evenodd"; break;
            case "clip-rule": if (!inherit) ClipEvenOdd = value == "evenodd"; break;
            case "stroke-width": if (SvgLength.TryParse(value, out var width) && width.Value >= 0) StrokeWidth = width; break;
            case "stroke-dashoffset": if (SvgLength.TryParse(value, out var offset)) DashOffset = offset; break;
            case "stroke-dasharray":
                if (inherit) break;
                var dashes = SvgLength.List(value);
                Dashes = dashes.Count == 0 || dashes.Exists(static d => d.Value < 0) || !dashes.Exists(static d => d.Value > 0) ? null : dashes;
                break;
            case "stroke-linecap":
                Cap = value switch { "round" => SKStrokeCap.Round, "square" => SKStrokeCap.Square, "butt" => SKStrokeCap.Butt, _ => Cap };
                break;
            case "stroke-linejoin":
                Join = value switch
                {
                    "round" => SKStrokeJoin.Round,
                    "bevel" => SKStrokeJoin.Bevel,
                    "miter" or "miter-clip" or "arcs" => SKStrokeJoin.Miter,
                    _ => Join,
                };
                break;
            case "stroke-miterlimit": if (Number(value) is >= 1 and var limit) MiterLimit = limit; break;
            case "marker": if (!inherit) MarkerStart = MarkerMid = MarkerEnd = Url(value, out _); break;
            case "marker-start": if (!inherit) MarkerStart = Url(value, out _); break;
            case "marker-mid": if (!inherit) MarkerMid = Url(value, out _); break;
            case "marker-end": if (!inherit) MarkerEnd = Url(value, out _); break;
            case "paint-order": if (!inherit) PaintOrder = value is "normal" ? null : value; break;
            case "visibility": if (!inherit) Visible = value is "visible"; break;
            case "shape-rendering": if (!inherit) Crisp = value is "crispEdges" or "optimizeSpeed"; break;
            case "image-rendering": if (!inherit) ImageRendering = value; break;
            case "color-interpolation-filters": if (!inherit) FilterInLinear = value is not "sRGB"; break;

            case "font-family": if (!inherit) FontFamily = value; break;
            case "font-size": if (!inherit) FontSize = Size(value, outer.FontSize); break;
            case "font-weight": if (!inherit) FontWeight = Weight(value, outer.FontWeight); break;
            case "font-style":
                if (!inherit) FontSlant = value.StartsWith("oblique") ? FontSlant.Oblique : value is "italic" ? FontSlant.Italic : FontSlant.Normal;
                break;
            case "text-anchor":
                Anchor = value switch { "start" => SvgAnchor.Start, "middle" => SvgAnchor.Middle, "end" => SvgAnchor.End, _ => Anchor };
                break;
            case "letter-spacing": if (!inherit) LetterSpacing = SvgLength.TryParse(value, out var letters) ? letters : default; break;
            case "word-spacing": if (!inherit) WordSpacing = SvgLength.TryParse(value, out var words) ? words : default; break;
            case "dominant-baseline": if (!inherit) Baseline = value is "auto" ? null : value; break;
            case "alignment-baseline": if (!inherit && value is not ("auto" or "baseline")) Baseline = value; break;
            case "xml:space": KeepSpace = value is "preserve"; break;
            case "white-space": if (!inherit) KeepSpace = value.StartsWith("pre") || value is "break-spaces"; break;
            case "direction": if (!inherit) RightToLeft = value is "rtl"; break;
            case "text-transform": if (!inherit) TextTransform = value is "none" ? null : value; break;
            case "text-decoration" or "text-decoration-line":
                if (!inherit && value is not "none") Decorations = [.. outer.Decorations, (value, this)];
                break;

            case "display": Display = inherit ? outer.Display : value is not "none"; break;
            case "opacity": if (inherit) Opacity = outer.Opacity; else Share(value, ref Opacity); break;
            case "clip-path": ClipPath = inherit ? outer.ClipPath : value is "none" ? null : value; break;
            case "mask": Mask = inherit ? outer.Mask : Url(value, out _); break;
            case "filter": Filter = inherit ? outer.Filter : value is "none" ? null : value; break;
            case "mix-blend-mode": Blend = BlendMode(value) ?? SKBlendMode.SrcOver; break;
            case "isolation": Isolate = value is "isolate"; break;
            case "transform": Transform = inherit ? outer.Transform : value is "none" ? null : value; break;
            case "transform-origin": TransformOrigin = value; break;
            case "transform-box": TransformBoxFill = value is "fill-box"; break;
            case "stop-color": StopColor = inherit ? outer.StopColor : Plain(value, StopColor); break;
            case "flood-color": FloodColor = inherit ? outer.FloodColor : Plain(value, FloodColor); break;
            case "lighting-color": LightColor = inherit ? outer.LightColor : Plain(value, LightColor); break;
            case "stop-opacity": if (inherit) StopOpacity = outer.StopOpacity; else Share(value, ref StopOpacity); break;
            case "flood-opacity": if (inherit) FloodOpacity = outer.FloodOpacity; else Share(value, ref FloodOpacity); break;
            case "overflow": Overflow = value is "visible" or "auto"; break;
            case "baseline-shift": BaselineShift = value is "baseline" ? null : value; break;
            case "vector-effect": SameStroke = value is "non-scaling-stroke"; break;
            case "pathLength": PathLength = Number(value) ?? 0; break;
            case "mask-type": AlphaMask = value is "alpha"; break;
            case "background" or "background-color": Background = Plain(value, SKColors.Empty); break;
        }
    }

    private static bool IsCurrent(string value) => value.Equals("currentcolor", StringComparison.OrdinalIgnoreCase);

    private SKColor Plain(string value, SKColor otherwise) =>
        IsCurrent(value) ? Color : SvgColor.TryParse(value, out var color) ? color : otherwise;

    private static float? Number(string value)
    {
        var scanner = new SvgScanner(value);
        return scanner.TryNumber(out float number) && scanner.AtEnd ? number : null;
    }

    private static void Share(string value, ref float share)
    {
        if (SvgLength.TryParse(value, out var v) && v.Unit is SvgUnit.None or SvgUnit.Percent) share = Math.Clamp(v.Value, 0, 1);
    }

    private static float Size(string value, float outer) => value switch
    {
        "xx-small" => 9, "x-small" => 10, "small" => 13, "medium" => 16, "large" => 18, "x-large" => 24, "xx-large" => 32,
        "smaller" => outer / 1.2f,
        "larger" => outer * 1.2f,
        _ => SvgLength.TryParse(value, out var size) && size.Value >= 0 ? size.Resolve(outer, outer) : outer,
    };

    private static FontWeight Weight(string value, FontWeight outer) => value switch
    {
        "normal" => FontWeight.Regular,
        "bold" => FontWeight.Bold,
        "bolder" => outer < FontWeight.Regular ? FontWeight.Regular : outer < FontWeight.SemiBold ? FontWeight.Bold : FontWeight.Black,
        "lighter" => outer < FontWeight.SemiBold ? FontWeight.Thin : outer < FontWeight.ExtraBold ? FontWeight.Regular : FontWeight.Bold,
        _ => Number(value) switch
        {
            null => outer,
            < 150 => FontWeight.Thin,
            < 350 => FontWeight.Light,
            < 450 => FontWeight.Regular,
            < 550 => FontWeight.Medium,
            < 650 => FontWeight.SemiBold,
            < 750 => FontWeight.Bold,
            < 850 => FontWeight.ExtraBold,
            _ => FontWeight.Black,
        },
    };

    /// <summary>The shorthand: a style and a weight, if any, the size with perhaps a line height, and the family.</summary>
    private void SetFont(string? value, SvgStyle outer)
    {
        if (value is null) return;
        FontWeight = FontWeight.Regular;
        FontSlant = FontSlant.Normal;
        while (true)
        {
            value = value.TrimStart();
            int space = value.IndexOf(' ');
            if (space < 0) return;
            string word = value[..space];
            value = value[(space + 1)..];
            if (word is "normal" or "small-caps") continue;
            if (word is "italic" or "oblique") { FontSlant = word is "italic" ? FontSlant.Italic : FontSlant.Oblique; continue; }
            if (word is "bold" or "bolder" or "lighter" || (Number(word) is >= 1 and <= 1000)) { FontWeight = Weight(word, outer.FontWeight); continue; }
            int slash = word.IndexOf('/');
            FontSize = Size(slash < 0 ? word : word[..slash], outer.FontSize);
            FontFamily = value.Trim();
            return;
        }
    }

    /// <summary>The name in <c>url(#name)</c>, and what is written after it.</summary>
    public static string? Url(string value, out string rest)
    {
        rest = "";
        if (!value.StartsWith("url(", StringComparison.OrdinalIgnoreCase)) return null;
        int close = value.IndexOf(')');
        if (close < 0) return null;
        rest = value[(close + 1)..].Trim();
        var inside = value.AsSpan(4, close - 4).Trim().Trim("\"'").Trim();
        int hash = inside.IndexOf('#');
        // "file.svg#name" means this file as often as not, and another is never read.
        return hash < 0 ? "" : inside[(hash + 1)..].ToString();
    }

    public static SKBlendMode? BlendMode(string? value) => value switch
    {
        "normal" => SKBlendMode.SrcOver,
        "multiply" => SKBlendMode.Multiply,
        "screen" => SKBlendMode.Screen,
        "overlay" => SKBlendMode.Overlay,
        "darken" => SKBlendMode.Darken,
        "lighten" => SKBlendMode.Lighten,
        "color-dodge" => SKBlendMode.ColorDodge,
        "color-burn" => SKBlendMode.ColorBurn,
        "hard-light" => SKBlendMode.HardLight,
        "soft-light" => SKBlendMode.SoftLight,
        "difference" => SKBlendMode.Difference,
        "exclusion" => SKBlendMode.Exclusion,
        "hue" => SKBlendMode.Hue,
        "saturation" => SKBlendMode.Saturation,
        "color" => SKBlendMode.Color,
        "luminosity" => SKBlendMode.Luminosity,
        "plus-lighter" => SKBlendMode.Plus,
        _ => null,
    };
}
