using System.Globalization;

namespace HultUI.Core.Primitives;

public readonly record struct Color(byte R, byte G, byte B, byte A)
{
    public Color(byte r, byte g, byte b) : this(r, g, b, 255) { }

    public static Color Transparent => new(0, 0, 0, 0);
    public static Color Black => new(0, 0, 0);
    public static Color White => new(255, 255, 255);
    public static Color Red => new(255, 0, 0);
    public static Color Green => new(0, 128, 0);
    public static Color Blue => new(0, 0, 255);
    public static Color Gray => new(128, 128, 128);

    /// <summary>Reads a colour written as CSS writes one: "#RRGGBB", or "#RRGGBBAA" with the alpha last, or
    /// the short "#RGB" and "#RGBA". The "#" may be left out.</summary>
    /// <exception cref="ArgumentException"><paramref name="hex"/> is none of these.</exception>
    public static Color FromHex(string hex) =>
        TryFromHex(hex, out var color) ? color : throw new ArgumentException($"Invalid hex color: {hex}");

    /// <summary>As <see cref="FromHex"/>, for text that may be no colour, such as what someone typed.</summary>
    /// <returns>Whether <paramref name="hex"/> is a colour; <paramref name="color"/> is transparent when not.</returns>
    public static bool TryFromHex(ReadOnlySpan<char> hex, out Color color)
    {
        color = default;
        if (hex.Length > 0 && hex[0] == '#') hex = hex[1..];
        if (hex.Length is not (3 or 4 or 6 or 8)) return false;

        bool brief = hex.Length <= 4;
        int digits = brief ? 1 : 2;
        Span<byte> parts = [0, 0, 0, 255];
        for (int i = 0; i * digits < hex.Length; i++)
        {
            if (!byte.TryParse(hex.Slice(i * digits, digits), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out byte part))
                return false;
            parts[i] = brief ? (byte)(part * 17) : part;   // "F" is "FF"
        }
        color = new Color(parts[0], parts[1], parts[2], parts[3]);
        return true;
    }

    /// <summary>The colour as <see cref="FromHex"/> reads it: "#1E90FF", or "#1E90FF80" when it is not opaque.</summary>
    public string ToHex() => A == 255 ? $"#{R:X2}{G:X2}{B:X2}" : $"#{R:X2}{G:X2}{B:X2}{A:X2}";
}
