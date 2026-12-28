using System.Buffers.Binary;
using SkiaSharp;

namespace HultUI.Platform.SDL3;

/// <summary>
/// A bitmap as Windows passes one between applications (<c>CF_DIB</c>: a .bmp file without its file header), as
/// the PNG an app can use. Print Screen, the Snipping Tool and many programs put a picture on the clipboard in
/// no other form (<see cref="WindowsClipboard"/>).
/// </summary>
internal static class WindowsBitmap
{
    private const int FileHeader = 14, InfoHeader = 40;
    private const uint BI_RGB = 0, BI_BITFIELDS = 3, BI_ALPHABITFIELDS = 6;

    /// <summary>The bitmap as a PNG; null for bytes that are not a bitmap.</summary>
    /// <remarks>It is opaque: a fourth byte to a pixel is padding in a CF_DIB, zero more often than not, and
    /// taken for transparency it would make a screenshot invisible. A program whose picture has transparency
    /// puts a PNG beside it, which is read first.</remarks>
    public static byte[]? ToPng(ReadOnlySpan<byte> dib)
    {
        if (PixelOffset(dib) is not { } pixels) return null;

        // With the header a .bmp file has, it is one, which Skia reads.
        var file = new byte[FileHeader + dib.Length];
        file[0] = (byte)'B';
        file[1] = (byte)'M';
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(2), file.Length);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(10), FileHeader + pixels);
        dib.CopyTo(file.AsSpan(FileHeader));

        using var data = SKData.CreateCopy(file);
        using var codec = SKCodec.Create(data);
        if (codec is null) return null;
        var info = new SKImageInfo(codec.Info.Width, codec.Info.Height, SKColorType.Bgra8888, codec.Info.AlphaType);
        using var bitmap = new SKBitmap(info);
        if (codec.GetPixels(info, bitmap.GetPixels()) != SKCodecResult.Success) return null;
        using var pixmap = bitmap.PeekPixels();
        using var opaque = pixmap.WithAlphaType(SKAlphaType.Opaque);
        using var png = opaque.Encode(new SKPngEncoderOptions(SKPngEncoderFilterFlags.Sub, zLibLevel: 4));
        return png?.ToArray();
    }

    // Where the pixels start: after the header, the masks of a header too old to hold them, and the palette.
    // Null where there are fewer of them than its size asks for.
    private static int? PixelOffset(ReadOnlySpan<byte> dib)
    {
        if (dib.Length < InfoHeader) return null;
        uint header = BinaryPrimitives.ReadUInt32LittleEndian(dib);
        int bits = BinaryPrimitives.ReadUInt16LittleEndian(dib[14..]);
        uint compression = BinaryPrimitives.ReadUInt32LittleEndian(dib[16..]);
        uint colors = BinaryPrimitives.ReadUInt32LittleEndian(dib[32..]);
        if (header < InfoHeader || colors > 256) return null;
        if (colors == 0 && bits <= 8) colors = 1u << bits;
        long masks = header > InfoHeader ? 0 : compression switch { BI_BITFIELDS => 12, BI_ALPHABITFIELDS => 16, _ => 0 };
        long at = header + masks + colors * 4L;
        long width = BinaryPrimitives.ReadInt32LittleEndian(dib[4..]), height = Math.Abs((long)BinaryPrimitives.ReadInt32LittleEndian(dib[8..]));
        bool packed = compression is not (BI_RGB or BI_BITFIELDS or BI_ALPHABITFIELDS);
        long needed = packed ? 1 : (width * bits + 31) / 32 * 4 * height;
        return needed > 0 && at + needed <= dib.Length ? (int)at : null;
    }
}
