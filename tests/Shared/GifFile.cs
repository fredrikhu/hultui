namespace HultUI.Tests.Shared;

/// <summary>What happens to a GIF frame's rectangle before the next is drawn.</summary>
internal enum GifDisposal { Keep = 1, Clear = 2, Restore = 3 }

/// <summary>One frame: a rectangle of pixels, each a colour's place in the palette, or -1 to leave what is there.</summary>
internal sealed record GifFrame(int X, int Y, int Width, int Height, int[] Pixels,
    int Milliseconds = 100, GifDisposal Disposal = GifDisposal.Keep)
{
    /// <summary>A rectangle of one colour.</summary>
    public static GifFrame Fill(int colour, int x, int y, int width, int height, int ms = 100, GifDisposal disposal = GifDisposal.Keep) =>
        new(x, y, width, height, Enumerable.Repeat(colour, width * height).ToArray(), ms, disposal);
}

/// <summary>Writes GIF files for tests, so what each frame holds stands in the test.</summary>
internal static class GifFile
{
    private const int Transparent = 127;

    /// <param name="palette">Up to 127 colours, 0xRRGGBB.</param>
    /// <param name="again">What the file says of playing it again: null for nothing, which is once; 0 for
    /// ever; else how many times more.</param>
    public static byte[] Write(int width, int height, int[] palette, int? again, params GifFrame[] frames)
    {
        var file = new List<byte>();
        file.AddRange("GIF89a"u8);
        Short(width);
        Short(height);
        file.AddRange([0xF6, 0, 0]);                       // a palette of 128 colours
        for (int i = 0; i < 128; i++)
        {
            int c = i < palette.Length ? palette[i] : 0;
            file.AddRange([(byte)(c >> 16), (byte)(c >> 8), (byte)c]);
        }
        if (again is { } times)
        {
            file.AddRange([0x21, 0xFF, 11]);
            file.AddRange("NETSCAPE2.0"u8);
            file.AddRange([3, 1]);
            Short(times);
            file.Add(0);
        }
        foreach (var frame in frames)
        {
            file.AddRange([0x21, 0xF9, 4, (byte)((int)frame.Disposal << 2 | 1)]);
            Short(frame.Milliseconds / 10);
            file.AddRange([Transparent, 0, 0x2C]);
            Short(frame.X);
            Short(frame.Y);
            Short(frame.Width);
            Short(frame.Height);
            file.AddRange([0, 7]);
            // Eight bits a code: the pixel itself, with the table cleared before its codes need nine.
            var codes = new List<byte>();
            for (int i = 0; i < frame.Pixels.Length; i++)
            {
                if (i % 100 == 0) codes.Add(128);
                codes.Add((byte)(frame.Pixels[i] < 0 ? Transparent : frame.Pixels[i]));
            }
            codes.Add(129);
            foreach (var block in codes.Chunk(255))
            {
                file.Add((byte)block.Length);
                file.AddRange(block);
            }
            file.Add(0);
        }
        file.Add(0x3B);
        return [.. file];

        void Short(int value) => file.AddRange([(byte)value, (byte)(value >> 8)]);
    }
}
