using System.Numerics;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Rendering;
using SkiaSharp;
using Xunit;

namespace HultUI.Rendering.Skia.Tests;

/// <summary>
/// A pixel frame drawn at its own size (one of its pixels to one device pixel) lands on whole
/// device pixels while the canvas only moves and scales evenly, so it is copied rather than
/// resampled. Left where layout put it, Reel's seek-bar still at 100 % sat at x 221.555 and was
/// blended bilinearly across every pixel (plan 17, round 22, step 20). A frame drawn at any other
/// size, or under a rotation or an uneven scale, draws exactly as before.
/// </summary>
public class PixelFrameOnWholePixelsTests
{
    private const int W = 20, H = 12;
    internal static readonly Color Clear = new(0, 128, 255, 255);

    /// <summary>A one-pixel checkerboard, white where x + y is even: any resampling shows as grey.</summary>
    internal static byte[] CheckerboardBytes(int w, int h)
    {
        var bytes = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                byte v = (x + y) % 2 == 0 ? (byte)255 : (byte)0;
                int i = (y * w + x) * 4;
                bytes[i] = v; bytes[i + 1] = v; bytes[i + 2] = v; bytes[i + 3] = 255;
            }
        return bytes;
    }

    private static TestPixelSource Checkerboard(int w = W, int h = H) =>
        TestPixelSource.FromBytes(w, h, PixelFormat.Bgra8888, CheckerboardBytes(w, h));

    internal static SkiaRasterRenderSurface Surface(float scale)
    {
        var surface = new SkiaRasterRenderSurface();
        surface.Resize((int)(100 * scale), (int)(60 * scale), scale);
        return surface;
    }

    internal static int OnPixel(float device) => (int)MathF.Round(device, MidpointRounding.AwayFromZero);

    [Theory]
    [InlineData(1f, 10.3f, 7.7f, 0f, 0f)]
    [InlineData(1f, 10.5f, 7.5f, 0f, 0f)]
    [InlineData(1f, 221.555f - 200f, 418.709f - 400f, 0f, 0f)]   // where Reel's card was probed
    [InlineData(1.25f, 10.3f, 7.7f, 0f, 0f)]
    [InlineData(1.5f, 10.3f, 7.7f, 0f, 0f)]
    [InlineData(2f, 10.3f, 7.7f, 0f, 0f)]
    [InlineData(1.5f, 10.3f, 17.7f, 0.37f, -2.61f)]   // under a scroll by a fraction
    public void AFrameDrawnAtItsOwnSize_LandsOnWholePixels(float scale, float x, float y, float dx, float dy)
    {
        using var source = Checkerboard();
        using var surface = Surface(scale);
        var ctx = surface.RenderContext;

        ctx.BeginFrame(100, 60, scale, Clear);
        ctx.PushTranslate(dx, dy);
        ctx.DrawImage(source, new Rect(x, y, W / scale, H / scale), ImageFit.Fill);
        ctx.Pop();
        ctx.EndFrame();
        surface.Present();

        AssertCheckerboardAt(surface, OnPixel(scale * (x + dx)), OnPixel(scale * (y + dy)), W, H);
    }

    [Theory]
    [InlineData(1f)]
    [InlineData(1.5f)]
    [InlineData(2f)]
    public void Contain_CentringAFrameAtItsOwnSize_LandsOnWholePixels(float scale)
    {
        // As tall as the frame and wider: Contain centres it at its own size, 3.5 px in.
        using var source = Checkerboard();
        using var surface = Surface(scale);
        var ctx = surface.RenderContext;
        var box = new Rect(10.3f, 7.7f, (W + 7) / scale, H / scale);

        ctx.BeginFrame(100, 60, scale, Clear);
        ctx.DrawImage(source, box, ImageFit.Contain);
        ctx.EndFrame();
        surface.Present();

        AssertCheckerboardAt(surface, OnPixel(scale * box.X + 3.5f), OnPixel(scale * box.Y), W, H);
    }

    [Fact]
    public void Cover_ACropStartingBetweenTwoPixels_StartsOnOne()
    {
        // One pixel wider than the box: Cover crops half a pixel off each side, so the crop starts at
        // x 0.5 of the frame. It starts at 1 instead, and its pixels land on the device's.
        using var source = Checkerboard(W + 1, H);
        using var surface = Surface(1f);
        var ctx = surface.RenderContext;

        ctx.BeginFrame(100, 60, 1f, Clear);
        ctx.DrawImage(source, new Rect(10.3f, 7.7f, W, H), ImageFit.Cover);
        ctx.EndFrame();
        surface.Present();

        AssertCheckerboardAt(surface, 10, 8, W, H, firstColumn: 1);
    }

    [Theory]
    [InlineData(1f)]
    [InlineData(1.25f)]
    [InlineData(1.5f)]
    [InlineData(2f)]
    public void APicture_KeepsItsPlaceInTheRoundedCardAroundIt(float scale)
    {
        // Reel's preview card: a rounded scrim, 4 px of padding round the still, at a fraction. The
        // scrim's edges snap as fills do and the picture's origin the same way, so the padding
        // stays 4 px on every side at every scale.
        var scrim = new Color(30, 30, 30, 255);
        using var source = Checkerboard();
        using var surface = Surface(scale);
        var ctx = surface.RenderContext;
        var card = new Rect(9.555f, 6.709f, W / scale + 8f, H / scale + 8f);

        ctx.BeginFrame(100, 60, scale, Clear);
        ctx.DrawRoundedRect(card, new CornerRadius(6f), scrim, default, default);
        ctx.DrawImage(source, new Rect(card.X + 4f, card.Y + 4f, W / scale, H / scale), ImageFit.Fill);
        ctx.EndFrame();
        surface.Present();

        int x0 = OnPixel(scale * (card.X + 4f)), y0 = OnPixel(scale * (card.Y + 4f));
        AssertCheckerboardAt(surface, x0, y0, W, H, around: scrim);
        var pixels = surface.ReadPixels(out _, out _, out int rowBytes);
        // A level either way on the scrim's own outer edge: a snapped fill's edge maps back through
        // 1/scale, and at 1.5 its last column came out 29 for 30.
        const int Level = 1;
        int pad = (int)(4f * scale), midY = y0 + H / 2, midX = x0 + W / 2;
        for (int i = 1; i <= pad; i++)
        {
            AssertPixel(pixels, rowBytes, x0 - i, midY, scrim, "the scrim left of the picture", Level);
            AssertPixel(pixels, rowBytes, x0 + W - 1 + i, midY, scrim, "the scrim right of the picture", Level);
            AssertPixel(pixels, rowBytes, midX, y0 - i, scrim, "the scrim above the picture", Level);
            AssertPixel(pixels, rowBytes, midX, y0 + H - 1 + i, scrim, "the scrim below the picture", Level);
        }
        AssertPixel(pixels, rowBytes, x0 - pad - 1, midY, Clear, "outside the card on the left", Level);
        AssertPixel(pixels, rowBytes, x0 + W + pad, midY, Clear, "outside the card on the right", Level);
        AssertPixel(pixels, rowBytes, midX, y0 - pad - 1, Clear, "outside the card above", Level);
        AssertPixel(pixels, rowBytes, midX, y0 + H + pad, Clear, "outside the card below", Level);
    }

    public static TheoryData<string> NotAtItsOwnSize => new()
    {
        "larger", "a pixel wider", "smaller", "rotated", "skewed", "scaled unevenly",
    };

    [Theory]
    [MemberData(nameof(NotAtItsOwnSize))]
    public void AFrameNotDrawnAtItsOwnSize_DrawsWhereLayoutPutIt(string how)
    {
        const float scale = 1.5f;
        Matrix3x2? transform = null;
        var rect = how switch
        {
            "larger" => new Rect(10.3f, 7.7f, W * 1.5f / scale, H * 1.5f / scale),
            "a pixel wider" => new Rect(10.3f, 7.7f, (W + 1) / scale, H / scale),
            "smaller" => new Rect(10.3f, 7.7f, W * 0.75f / scale, H * 0.75f / scale),
            // At its own size in device pixels along both axes, but with no grid to land on.
            "scaled unevenly" => new Rect(10.3f, 7.7f, W / (scale * 1.25f), H / scale),
            _ => new Rect(10.3f, 7.7f, W / scale, H / scale),
        };
        transform = how switch
        {
            "rotated" => Matrix3x2.CreateRotation(0.2f, new Vector2(20f, 14f)),
            "skewed" => Matrix3x2.CreateSkew(0.15f, 0f),
            "scaled unevenly" => Matrix3x2.CreateScale(1.25f, 1f),
            _ => null,
        };

        using var source = Checkerboard();
        using var surface = Surface(scale);
        var ctx = surface.RenderContext;
        ctx.BeginFrame(100, 60, scale, Clear);
        if (transform is { } m) ctx.PushTransform(m);
        ctx.DrawImage(source, rect, ImageFit.Fill);
        if (transform is not null) ctx.Pop();
        ctx.EndFrame();
        surface.Present();

        // What the draw was before frames snapped: the frame at layout's rect, sampled as frames are.
        using var reference = Surface(scale);
        var refCtx = (SkiaRenderContext)reference.RenderContext;
        refCtx.BeginFrame(100, 60, scale, Clear);
        if (transform is { } t) refCtx.PushTransform(t);
        using (var image = SKImage.FromPixelCopy(new SKImageInfo(W, H, SKColorType.Bgra8888, SKAlphaType.Premul), CheckerboardBytes(W, H)))
        using (var paint = new SKPaint { IsAntialias = true })
            refCtx.Canvas.DrawImage(image, new SKRect(0, 0, W, H), SKRect.Create(rect.X, rect.Y, rect.Width, rect.Height),
                new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None), paint);
        if (transform is not null) refCtx.Pop();
        refCtx.EndFrame();
        reference.Present();

        var drawn = surface.ReadPixels(out _, out _, out _);
        var before = reference.ReadPixels(out _, out _, out _);
        int differing = 0;
        for (int i = 0; i < drawn.Length; i++) if (drawn[i] != before[i]) differing++;
        Assert.True(differing == 0, $"{how}: {differing} bytes differ from the frame drawn where layout put it");
    }

    /// <summary>The checkerboard's pixels one to one from (<paramref name="x0"/>, <paramref name="y0"/>),
    /// each pure black or white, and <paramref name="around"/> (the clear colour unless given) all round it.</summary>
    internal static void AssertCheckerboardAt(SkiaRasterRenderSurface surface, int x0, int y0, int w, int h,
        int firstColumn = 0, Color? around = null)
    {
        var ring = around ?? Clear;
        var pixels = surface.ReadPixels(out _, out _, out int rowBytes);
        int wrong = 0;
        string? first = null;
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                byte v = (x + firstColumn + y) % 2 == 0 ? (byte)255 : (byte)0;
                int i = (y0 + y) * rowBytes + (x0 + x) * 4;
                if (pixels[i] == v && pixels[i + 1] == v && pixels[i + 2] == v) continue;
                wrong++;
                first ??= $"({x0 + x},{y0 + y}) is ({pixels[i]},{pixels[i + 1]},{pixels[i + 2]}), not {v}";
            }
        Assert.True(wrong == 0, $"{wrong} of {w * h} pixels of the picture are not the frame's own; first {first}");
        for (int x = -1; x <= w; x++)
        {
            AssertPixel(pixels, rowBytes, x0 + x, y0 - 1, ring, "above the picture");
            AssertPixel(pixels, rowBytes, x0 + x, y0 + h, ring, "below the picture");
        }
        for (int y = 0; y < h; y++)
        {
            AssertPixel(pixels, rowBytes, x0 - 1, y0 + y, ring, "left of the picture");
            AssertPixel(pixels, rowBytes, x0 + w, y0 + y, ring, "right of the picture");
        }
    }

    internal static void AssertPixel(byte[] pixels, int rowBytes, int x, int y, Color c, string where, int levels = 0)
    {
        int i = y * rowBytes + x * 4;
        Assert.True(Math.Abs(pixels[i] - c.R) <= levels && Math.Abs(pixels[i + 1] - c.G) <= levels
                    && Math.Abs(pixels[i + 2] - c.B) <= levels,
            $"{where}: ({x},{y}) is ({pixels[i]},{pixels[i + 1]},{pixels[i + 2]}), not ({c.R},{c.G},{c.B})");
    }
}
