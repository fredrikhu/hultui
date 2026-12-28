using System.Text;

namespace HultUI.Testing;

/// <summary>
/// A video whose colour says what time it is: an uncompressed YUV4MPEG2 clip, 640 × 360 at four
/// frames a second, flat <see cref="Colours"/>[n] from half a second before second n to half a
/// second after it. A still taken there can be checked against the colour of its time, which a
/// black frame or the frame of another time cannot pass for: any two of the colours are at least
/// 160 apart in a channel. A keyframe seek that lands a frame early (a quarter of a second) still
/// lands in its colour. YUV in BT.601's video range, which mpv assumes for a picture this size.
/// </summary>
internal static class ColourClip
{
    public const int Width = 640, Height = 360, Fps = 4;

    public static readonly (byte R, byte G, byte B)[] Colours =
    [
        (200, 40, 40), (40, 200, 40), (40, 40, 200), (200, 200, 40),
        (40, 200, 200), (200, 40, 200), (230, 230, 230), (40, 40, 40),
    ];

    /// <summary>The colour of the clip at that time.</summary>
    public static (byte R, byte G, byte B) At(TimeSpan time) =>
        Colours[(int)Math.Floor(time.TotalSeconds + 0.5) % Colours.Length];

    /// <returns>The path written.</returns>
    public static string Write(string path, int seconds)
    {
        using var file = File.Create(path);
        file.Write(Encoding.ASCII.GetBytes($"YUV4MPEG2 W{Width} H{Height} F{Fps}:1 Ip A1:1 C420jpeg\n"));
        var luma = new byte[Width * Height];
        var u = new byte[Width * Height / 4];
        var v = new byte[Width * Height / 4];
        for (int frame = 0; frame < seconds * Fps; frame++)
        {
            var (r, g, b) = At(TimeSpan.FromSeconds(frame / (double)Fps));
            Array.Fill(luma, (byte)Math.Round(16 + (65.481 * r + 128.553 * g + 24.966 * b) / 255));
            Array.Fill(u, (byte)Math.Round(128 + (-37.797 * r - 74.203 * g + 112.0 * b) / 255));
            Array.Fill(v, (byte)Math.Round(128 + (112.0 * r - 93.786 * g - 18.214 * b) / 255));
            file.Write("FRAME\n"u8);
            file.Write(luma);
            file.Write(u);
            file.Write(v);
        }
        return path;
    }

    /// <summary>Whether a decoded colour is the one asked for, within what a colour matrix and
    /// rounding move it.</summary>
    public static bool Near((byte R, byte G, byte B) want, (byte R, byte G, byte B) got) =>
        Math.Abs(want.R - got.R) <= 24 && Math.Abs(want.G - got.G) <= 24 && Math.Abs(want.B - got.B) <= 24;
}
