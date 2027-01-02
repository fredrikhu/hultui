using System.Globalization;
using SkiaSharp;

namespace HultUI.Rendering.Skia.Svg;

/// <summary>Reads the numbers, flags and separators of SVG's attribute values, which need no space between them:
/// <c>M.5-1.2.7</c> is three numbers.</summary>
internal ref struct SvgScanner(ReadOnlySpan<char> text)
{
    private readonly ReadOnlySpan<char> _text = text;
    public int At { get; private set; }

    public readonly bool AtEnd => At >= _text.Length;
    public readonly char Peek => At < _text.Length ? _text[At] : '\0';
    public void Skip(int count = 1) => At = Math.Min(_text.Length, At + count);

    public static bool IsSpace(char c) => c is ' ' or '\t' or '\n' or '\r' or '\f';

    public void SkipSpaces()
    {
        while (At < _text.Length && IsSpace(_text[At])) At++;
    }

    /// <summary>Spaces, and one comma among them.</summary>
    public void SkipSeparator()
    {
        SkipSpaces();
        if (Peek != ',') return;
        At++;
        SkipSpaces();
    }

    public bool TryNumber(out float value)
    {
        int start = At, i = At;
        if (i < _text.Length && _text[i] is '+' or '-') i++;
        int digits = i;
        while (i < _text.Length && char.IsAsciiDigit(_text[i])) i++;
        int count = i - digits;
        if (i < _text.Length && _text[i] == '.')
        {
            int fraction = ++i;
            while (i < _text.Length && char.IsAsciiDigit(_text[i])) i++;
            count += i - fraction;
        }
        value = 0;
        if (count == 0) return false;
        // An exponent, unless it is a unit: 2em, 3ex.
        if (i < _text.Length && _text[i] is 'e' or 'E')
        {
            int e = i + 1;
            if (e < _text.Length && _text[e] is '+' or '-') e++;
            if (e < _text.Length && char.IsAsciiDigit(_text[e]))
            {
                while (e < _text.Length && char.IsAsciiDigit(_text[e])) e++;
                i = e;
            }
        }
        if (!float.TryParse(_text[start..i], NumberStyles.Float, CultureInfo.InvariantCulture, out value) || !float.IsFinite(value))
            return false;
        At = i;
        return true;
    }

    /// <summary>One of an arc's flags: a single digit, which may run into what follows it.</summary>
    public bool TryFlag(out bool value)
    {
        value = Peek == '1';
        if (Peek is not ('0' or '1')) return false;
        At++;
        return true;
    }

    /// <summary>Letters, digits, dashes and the like up to what ends a word.</summary>
    public ReadOnlySpan<char> Word()
    {
        int start = At;
        while (At < _text.Length && (char.IsLetterOrDigit(_text[At]) || _text[At] is '-' or '_' or '%')) At++;
        return _text[start..At];
    }

    public static List<float> Numbers(string? text)
    {
        var numbers = new List<float>();
        var scanner = new SvgScanner(text);
        scanner.SkipSpaces();
        while (scanner.TryNumber(out float value))
        {
            numbers.Add(value);
            scanner.SkipSeparator();
        }
        return numbers;
    }
}

internal enum SvgUnit : byte { None, Percent, Em, Ex, Rem }

/// <summary>A length as written. Absolute units are pixels already; the others wait for what they are of.</summary>
internal readonly record struct SvgLength(float Value, SvgUnit Unit)
{
    public static bool TryParse(ReadOnlySpan<char> text, out SvgLength length)
    {
        var scanner = new SvgScanner(text);
        scanner.SkipSpaces();
        return TryRead(ref scanner, out length) && Rest(scanner);

        static bool Rest(SvgScanner s) { s.SkipSpaces(); return s.AtEnd; }
    }

    public static bool TryRead(ref SvgScanner scanner, out SvgLength length)
    {
        length = default;
        if (!scanner.TryNumber(out float value)) return false;
        length = scanner.Word() switch
        {
            "" or "px" => new(value, SvgUnit.None),
            "%" => new(value / 100f, SvgUnit.Percent),
            "em" => new(value, SvgUnit.Em),
            "ex" or "ch" => new(value, SvgUnit.Ex),
            "rem" => new(value, SvgUnit.Rem),
            "pt" => new(value * 96f / 72f, SvgUnit.None),
            "pc" => new(value * 16f, SvgUnit.None),
            "mm" => new(value * 96f / 25.4f, SvgUnit.None),
            "cm" => new(value * 96f / 2.54f, SvgUnit.None),
            "in" => new(value * 96f, SvgUnit.None),
            "Q" => new(value * 96f / 101.6f, SvgUnit.None),
            _ => new(float.NaN, SvgUnit.None),
        };
        return !float.IsNaN(length.Value);
    }

    /// <param name="whole">What a percentage is of.</param>
    public float Resolve(float fontSize, float whole) => Unit switch
    {
        SvgUnit.Percent => Value * whole,
        SvgUnit.Em => Value * fontSize,
        SvgUnit.Ex => Value * fontSize * 0.5f,
        SvgUnit.Rem => Value * SvgStyle.MediumFontSize,
        _ => Value,
    };

    public static List<SvgLength> List(string? text)
    {
        var lengths = new List<SvgLength>();
        var scanner = new SvgScanner(text);
        scanner.SkipSpaces();
        while (TryRead(ref scanner, out var length))
        {
            lengths.Add(length);
            scanner.SkipSeparator();
        }
        return lengths;
    }
}

internal static class SvgTransform
{
    /// <summary>A <c>transform</c> attribute or property: a list of functions, the last applied first. False for one
    /// that is not written right.</summary>
    public static bool TryParse(string text, float fontSize, SKSize box, out SKMatrix matrix)
    {
        matrix = SKMatrix.Identity;
        var scanner = new SvgScanner(text);
        Span<float> v = stackalloc float[6];
        for (scanner.SkipSeparator(); !scanner.AtEnd; scanner.SkipSeparator())
        {
            var name = scanner.Word();
            if (name is "none") continue;
            scanner.SkipSpaces();
            if (scanner.Peek != '(') return false;
            scanner.Skip();
            scanner.SkipSpaces();
            int n = 0;
            bool lengths = name.StartsWith("translate");
            while (scanner.Peek != ')')
            {
                if (n == 6) return false;
                if (lengths)
                {
                    if (!SvgLength.TryRead(ref scanner, out var length)) return false;
                    v[n] = length.Resolve(fontSize, n == 0 && name is not "translateY" ? box.Width : box.Height);
                }
                else
                {
                    if (!scanner.TryNumber(out v[n])) return false;
                    switch (scanner.Word())
                    {
                        case "" or "deg" or "px": break;
                        case "rad": v[n] *= 180f / MathF.PI; break;
                        case "turn": v[n] *= 360f; break;
                        case "grad": v[n] *= 0.9f; break;
                        case "%": v[n] /= 100f; break;
                        default: return false;
                    }
                }
                n++;
                scanner.SkipSeparator();
                if (scanner.AtEnd) return false;
            }
            scanner.Skip();
            SKMatrix? next = name switch
            {
                "matrix" when n == 6 => new SKMatrix(v[0], v[2], v[4], v[1], v[3], v[5], 0, 0, 1),
                "translate" or "translateX" when n == 1 => SKMatrix.CreateTranslation(v[0], 0),
                "translateY" when n == 1 => SKMatrix.CreateTranslation(0, v[0]),
                "translate" when n == 2 => SKMatrix.CreateTranslation(v[0], v[1]),
                "scale" when n == 1 => SKMatrix.CreateScale(v[0], v[0]),
                "scale" when n == 2 => SKMatrix.CreateScale(v[0], v[1]),
                "scaleX" when n == 1 => SKMatrix.CreateScale(v[0], 1),
                "scaleY" when n == 1 => SKMatrix.CreateScale(1, v[0]),
                "rotate" when n == 1 => SKMatrix.CreateRotationDegrees(v[0]),
                "rotate" when n == 3 => SKMatrix.CreateRotationDegrees(v[0], v[1], v[2]),
                "skewX" or "skew" when n == 1 => SKMatrix.CreateSkew(Tan(v[0]), 0),
                "skewY" when n == 1 => SKMatrix.CreateSkew(0, Tan(v[0])),
                "skew" when n == 2 => SKMatrix.CreateSkew(Tan(v[0]), Tan(v[1])),
                _ => null,
            };
            if (next is null) return false;
            matrix = matrix.PreConcat(next.Value);
        }
        return true;

        static float Tan(float degrees) => MathF.Tan(degrees * MathF.PI / 180f);
    }
}

internal static class SvgColor
{
    /// <summary>A CSS colour other than <c>currentColor</c>.</summary>
    public static bool TryParse(ReadOnlySpan<char> text, out SKColor color)
    {
        text = text.Trim();
        color = default;
        if (text.IsEmpty) return false;
        if (text[0] == '#') return Hex(text[1..], out color);
        int open = text.IndexOf('(');
        if (open > 0) return text[^1] == ')' && Function(text[..open].Trim(), text[(open + 1)..^1], out color);
        Span<char> lower = stackalloc char[24];
        if (text.Length > lower.Length) return false;
        text.ToLowerInvariant(lower);
        var name = lower[..text.Length];
        if (name is "transparent") { color = SKColor.Empty; return true; }
        if (!Named.GetAlternateLookup<ReadOnlySpan<char>>().TryGetValue(name, out uint rgb)) return false;
        color = new SKColor(0xFF000000 | rgb);
        return true;
    }

    private static bool Hex(ReadOnlySpan<char> hex, out SKColor color)
    {
        color = default;
        if (!uint.TryParse(hex, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out uint v)) return false;
        uint Twice(int shift) => ((v >> shift) & 0xF) * 0x11;
        switch (hex.Length)
        {
            case 3: color = new SKColor((byte)Twice(8), (byte)Twice(4), (byte)Twice(0)); return true;
            case 4: color = new SKColor((byte)Twice(12), (byte)Twice(8), (byte)Twice(4), (byte)Twice(0)); return true;
            case 6: color = new SKColor(0xFF000000 | v); return true;
            case 8: color = new SKColor(v >> 8 | v << 24); return true;
            default: return false;
        }
    }

    private static bool Function(ReadOnlySpan<char> name, ReadOnlySpan<char> arguments, out SKColor color)
    {
        color = default;
        bool rgb = name.Equals("rgb", StringComparison.OrdinalIgnoreCase) || name.Equals("rgba", StringComparison.OrdinalIgnoreCase);
        bool hsl = name.Equals("hsl", StringComparison.OrdinalIgnoreCase) || name.Equals("hsla", StringComparison.OrdinalIgnoreCase);
        if (!rgb && !hsl) return false;
        Span<float> v = [0, 0, 0, 1];
        var scanner = new SvgScanner(arguments);
        scanner.SkipSpaces();
        int n = 0;
        while (!scanner.AtEnd && n < 4)
        {
            if (!scanner.TryNumber(out v[n])) return false;
            var unit = scanner.Word();
            if (unit is "%") v[n] *= n == 3 || hsl ? 0.01f : 2.55f;
            else if (unit is "turn") v[n] *= 360f;
            else if (unit is "rad") v[n] *= 180f / MathF.PI;
            else if (unit is not ("" or "deg")) return false;
            n++;
            scanner.SkipSeparator();
            if (scanner.Peek == '/') { scanner.Skip(); scanner.SkipSpaces(); }
        }
        if (n < 3 || !scanner.AtEnd) return false;
        byte alpha = Byte(v[3] * 255f);
        if (rgb)
        {
            color = new SKColor(Byte(v[0]), Byte(v[1]), Byte(v[2]), alpha);
            return true;
        }
        float hue = v[0] % 360f, s = Math.Clamp(v[1], 0, 1), l = Math.Clamp(v[2], 0, 1);
        if (hue < 0) hue += 360f;
        float a = s * Math.Min(l, 1 - l);
        float Channel(float from)
        {
            float k = (from + hue / 30f) % 12f;
            return 255f * (l - a * Math.Max(-1f, Math.Min(Math.Min(k - 3f, 9f - k), 1f)));
        }
        color = new SKColor(Byte(Channel(0)), Byte(Channel(8)), Byte(Channel(4)), alpha);
        return true;
    }

    private static byte Byte(float value) => (byte)Math.Clamp(MathF.Round(value, MidpointRounding.AwayFromZero), 0f, 255f);

    // CSS's names, each with its colour.
    private static readonly Dictionary<string, uint> Named = Names(
        "aliceblue f0f8ff antiquewhite faebd7 aqua 00ffff aquamarine 7fffd4 azure f0ffff beige f5f5dc bisque ffe4c4 " +
        "black 000000 blanchedalmond ffebcd blue 0000ff blueviolet 8a2be2 brown a52a2a burlywood deb887 cadetblue 5f9ea0 " +
        "chartreuse 7fff00 chocolate d2691e coral ff7f50 cornflowerblue 6495ed cornsilk fff8dc crimson dc143c cyan 00ffff " +
        "darkblue 00008b darkcyan 008b8b darkgoldenrod b8860b darkgray a9a9a9 darkgreen 006400 darkgrey a9a9a9 " +
        "darkkhaki bdb76b darkmagenta 8b008b darkolivegreen 556b2f darkorange ff8c00 darkorchid 9932cc darkred 8b0000 " +
        "darksalmon e9967a darkseagreen 8fbc8f darkslateblue 483d8b darkslategray 2f4f4f darkslategrey 2f4f4f " +
        "darkturquoise 00ced1 darkviolet 9400d3 deeppink ff1493 deepskyblue 00bfff dimgray 696969 dimgrey 696969 " +
        "dodgerblue 1e90ff firebrick b22222 floralwhite fffaf0 forestgreen 228b22 fuchsia ff00ff gainsboro dcdcdc " +
        "ghostwhite f8f8ff gold ffd700 goldenrod daa520 gray 808080 grey 808080 green 008000 greenyellow adff2f " +
        "honeydew f0fff0 hotpink ff69b4 indianred cd5c5c indigo 4b0082 ivory fffff0 khaki f0e68c lavender e6e6fa " +
        "lavenderblush fff0f5 lawngreen 7cfc00 lemonchiffon fffacd lightblue add8e6 lightcoral f08080 lightcyan e0ffff " +
        "lightgoldenrodyellow fafad2 lightgray d3d3d3 lightgreen 90ee90 lightgrey d3d3d3 lightpink ffb6c1 " +
        "lightsalmon ffa07a lightseagreen 20b2aa lightskyblue 87cefa lightslategray 778899 lightslategrey 778899 " +
        "lightsteelblue b0c4de lightyellow ffffe0 lime 00ff00 limegreen 32cd32 linen faf0e6 magenta ff00ff maroon 800000 " +
        "mediumaquamarine 66cdaa mediumblue 0000cd mediumorchid ba55d3 mediumpurple 9370db mediumseagreen 3cb371 " +
        "mediumslateblue 7b68ee mediumspringgreen 00fa9a mediumturquoise 48d1cc mediumvioletred c71585 midnightblue 191970 " +
        "mintcream f5fffa mistyrose ffe4e1 moccasin ffe4b5 navajowhite ffdead navy 000080 oldlace fdf5e6 olive 808000 " +
        "olivedrab 6b8e23 orange ffa500 orangered ff4500 orchid da70d6 palegoldenrod eee8aa palegreen 98fb98 " +
        "paleturquoise afeeee palevioletred db7093 papayawhip ffefd5 peachpuff ffdab9 peru cd853f pink ffc0cb plum dda0dd " +
        "powderblue b0e0e6 purple 800080 rebeccapurple 663399 red ff0000 rosybrown bc8f8f royalblue 4169e1 saddlebrown 8b4513 " +
        "salmon fa8072 sandybrown f4a460 seagreen 2e8b57 seashell fff5ee sienna a0522d silver c0c0c0 skyblue 87ceeb " +
        "slateblue 6a5acd slategray 708090 slategrey 708090 snow fffafa springgreen 00ff7f steelblue 4682b4 tan d2b48c " +
        "teal 008080 thistle d8bfd8 tomato ff6347 turquoise 40e0d0 violet ee82ee wheat f5deb3 white ffffff whitesmoke f5f5f5 " +
        "yellow ffff00 yellowgreen 9acd32");

    private static Dictionary<string, uint> Names(string list)
    {
        var words = list.Split(' ');
        var names = new Dictionary<string, uint>(words.Length / 2, StringComparer.Ordinal);
        for (int i = 0; i < words.Length; i += 2)
            names[words[i]] = uint.Parse(words[i + 1], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);
        return names;
    }
}
