using System.Buffers.Binary;
using SkiaSharp;
using Xunit;

namespace HultUI.Platform.SDL3.Tests;

/// <summary>
/// The bitmap a Windows screenshot is on the clipboard as (CF_DIB), made a PNG. The real clipboard is in
/// <c>WindowsClipboardPictureTests</c> (UiTests); these need none, so they run in every suite.
/// </summary>
public sealed class WindowsBitmapTests
{
    private static readonly SKColor[] Row0 = [new(255, 0, 0), new(0, 255, 0), new(0, 0, 255)];
    private static readonly SKColor[] Row1 = [new(1, 2, 3), new(40, 50, 60), new(255, 255, 255)];

    // A header, what stands between it and the pixels, and the pixels: 3 × 2, bottom row first unless topDown.
    private static byte[] Dib(int bits, uint compression, byte[] between, byte[] pixels, int header = 40, bool topDown = false, uint colors = 0)
    {
        var dib = new byte[header + between.Length + pixels.Length];
        BinaryPrimitives.WriteInt32LittleEndian(dib, header);
        BinaryPrimitives.WriteInt32LittleEndian(dib.AsSpan(4), 3);
        BinaryPrimitives.WriteInt32LittleEndian(dib.AsSpan(8), topDown ? -2 : 2);
        BinaryPrimitives.WriteInt16LittleEndian(dib.AsSpan(12), 1);
        BinaryPrimitives.WriteInt16LittleEndian(dib.AsSpan(14), (short)bits);
        BinaryPrimitives.WriteUInt32LittleEndian(dib.AsSpan(16), compression);
        BinaryPrimitives.WriteUInt32LittleEndian(dib.AsSpan(32), colors);
        between.CopyTo(dib, header);
        pixels.CopyTo(dib, header + between.Length);
        return dib;
    }

    private static byte[] Bgr(SKColor[] row, int bytes, byte fourth = 0) =>
        [.. row.SelectMany(c => bytes == 4 ? new[] { c.Blue, c.Green, c.Red, fourth } : [c.Blue, c.Green, c.Red]),
            .. new byte[(4 - row.Length * bytes % 4) % 4]];

    private static void IsThePicture(byte[]? png)
    {
        Assert.NotNull(png);
        Assert.Equal([0x89, (byte)'P', (byte)'N', (byte)'G'], png[..4]);
        using var picture = SKBitmap.Decode(png);
        Assert.Equal((3, 2), (picture.Width, picture.Height));
        Assert.Equal([.. Row0, .. Row1], picture.Pixels);   // each opaque
    }

    /// <summary>What Print Screen leaves: 32 bits a pixel, the fourth byte 0.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(255)]
    [InlineData(7)]
    public void AScreenshot_IsOpaque_WhateverItsFourthByte(byte fourth) =>
        IsThePicture(WindowsBitmap.ToPng(Dib(32, 0, [], [.. Bgr(Row1, 4, fourth), .. Bgr(Row0, 4, fourth)])));

    [Fact]
    public void Masks_AfterTheHeader_AreNotPixels()
    {
        byte[] masks = [0, 0, 0xFF, 0, 0, 0xFF, 0, 0, 0xFF, 0, 0, 0];   // red, green, blue
        IsThePicture(WindowsBitmap.ToPng(Dib(32, 3, masks, [.. Bgr(Row1, 4), .. Bgr(Row0, 4)])));
    }

    /// <summary>A version 5 header holds its masks, one for alpha among them, which is left out.</summary>
    [Fact]
    public void ALaterHeader_HoldsItsMasks()
    {
        var dib = Dib(32, 3, [], [.. Bgr(Row1, 4), .. Bgr(Row0, 4)], header: 124);
        BinaryPrimitives.WriteUInt32LittleEndian(dib.AsSpan(40), 0x00FF0000);
        BinaryPrimitives.WriteUInt32LittleEndian(dib.AsSpan(44), 0x0000FF00);
        BinaryPrimitives.WriteUInt32LittleEndian(dib.AsSpan(48), 0x000000FF);
        BinaryPrimitives.WriteUInt32LittleEndian(dib.AsSpan(52), 0xFF000000);
        IsThePicture(WindowsBitmap.ToPng(dib));
    }

    [Fact]
    public void TwentyFourBits_TopDown_AndAPalette_AreReadToo()
    {
        IsThePicture(WindowsBitmap.ToPng(Dib(24, 0, [], [.. Bgr(Row1, 3), .. Bgr(Row0, 3)])));
        IsThePicture(WindowsBitmap.ToPng(Dib(32, 0, [], [.. Bgr(Row0, 4), .. Bgr(Row1, 4)], topDown: true)));
        byte[] palette = [.. Bgr(Row0, 4), .. Bgr(Row1, 4)];
        IsThePicture(WindowsBitmap.ToPng(Dib(8, 0, palette, [3, 4, 5, 0, 0, 1, 2, 0], colors: 6)));
    }

    [Fact]
    public void WhatIsNoBitmap_IsNoPicture()
    {
        Assert.Null(WindowsBitmap.ToPng([]));
        Assert.Null(WindowsBitmap.ToPng(new byte[39]));
        Assert.Null(WindowsBitmap.ToPng(new byte[400]));
        Assert.Null(WindowsBitmap.ToPng(Dib(32, 0, [], [])));
        Assert.Null(WindowsBitmap.ToPng(Dib(8, 0, [], new byte[8])));           // shorter than its palette
        Assert.Null(WindowsBitmap.ToPng(Dib(32, 0, [], new byte[24], colors: uint.MaxValue)));
        foreach (int width in new[] { int.MaxValue, 30_000, 4, 0, -3 })   // not as many pixels as it says
        {
            var wrong = Dib(32, 0, [], new byte[24]);
            BinaryPrimitives.WriteInt32LittleEndian(wrong.AsSpan(4), width);
            Assert.Null(WindowsBitmap.ToPng(wrong));
        }
    }
}
