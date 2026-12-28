using System.Numerics;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Rendering;
using SkiaSharp;
using Xunit;
using static HultUI.Rendering.Skia.Tests.PixelFrameOnWholePixelsTests;

namespace HultUI.Rendering.Skia.Tests;

/// <summary>
/// A still bitmap (<see cref="SkiaImageSource"/>) drawn at its own size lands on whole device pixels, as a
/// pixel frame does since step 20: an icon rasterized at its drawn size times the scale, or a poster fetched at
/// its card's, drawn between two device pixels was blended with its neighbours (linear sampling with mipmaps;
/// plan 17, round 22, step 22). Whole, cropped from a sheet or faded. Drawn at any other size, or under a
/// rotation, a skew or an uneven scale, it draws exactly as before.
/// </summary>
public class StillImageOnWholePixelsTests
{
    private const int W = 20, H = 12;

    private static SkiaImageSource Checkerboard(int w = W, int h = H) =>
        SkiaImageSource.FromPixels(CheckerboardBytes(w, h), w, h, w * 4, PixelFormat.Bgra8888);

    [Theory]
    [InlineData(1f, 10.3f, 7.7f, 0f, 0f)]
    [InlineData(1f, 10.5f, 7.5f, 0f, 0f)]
    [InlineData(1.25f, 10.3f, 7.7f, 0f, 0f)]
    [InlineData(1.5f, 10.3f, 7.7f, 0f, 0f)]
    [InlineData(2f, 10.3f, 7.7f, 0f, 0f)]
    [InlineData(1.5f, 10.3f, 17.7f, 0.37f, -2.61f)]   // under a scroll by a fraction
    public void ABitmapDrawnAtItsOwnSize_LandsOnWholePixels(float scale, float x, float y, float dx, float dy)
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
    [InlineData(1f, 14f)]
    [InlineData(1.5f, 16f)]
    [InlineData(2f, 12.5f)]   // an icon box of 12.5 at 200 %: a 25-pixel raster
    [InlineData(1.25f, 16f)]
    public void AnIcon_RasterizedAtItsBoxTimesTheScale_LandsOnWholePixels(float scale, float box)
    {
        // Phosphor's rule: ceil(size x scale) pixels, drawn Contain into the size x size box.
        int px = (int)MathF.Ceiling(box * scale);
        using var source = Checkerboard(px, px);
        using var surface = Surface(scale);
        var ctx = surface.RenderContext;
        var rect = new Rect(10.3f, 7.7f, box, box);

        ctx.BeginFrame(100, 60, scale, Clear);
        ctx.DrawImage(source, rect, ImageFit.Contain);
        ctx.EndFrame();
        surface.Present();

        AssertCheckerboardAt(surface, OnPixel(scale * rect.X), OnPixel(scale * rect.Y), px, px);
    }

    [Fact]
    public void Cover_ACropStartingBetweenTwoPixels_StartsOnOne()
    {
        // A poster one pixel wider than its card: Cover crops half a pixel off each side, so the crop
        // starts at x 0.5. It starts at 1 instead, and its pixels land on the device's.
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
    [InlineData(1.5f)]
    public void AFrameCutFromASheet_AtItsOwnSize_LandsOnWholePixels(float scale)
    {
        // A sprite sheet two frames wide (a trickplay sheet); the second frame, drawn at its own size.
        using var source = Checkerboard(2 * W, H);
        using var surface = Surface(scale);
        var ctx = surface.RenderContext;
        var rect = new Rect(10.3f, 7.7f, W / scale, H / scale);

        ctx.BeginFrame(100, 60, scale, Clear);
        ctx.DrawImage(source, rect, new Rect(W, 0, W, H));
        ctx.EndFrame();
        surface.Present();

        // The sheet's checkerboard runs on across the cut: the second frame starts at an even column (20).
        AssertCheckerboardAt(surface, OnPixel(scale * rect.X), OnPixel(scale * rect.Y), W, H);
    }

    [Theory]
    [InlineData(1f)]
    [InlineData(1.5f)]
    public void AFadedBitmap_LandsWhereItDoesUnfaded(float scale)
    {
        // A cut file's icon in a list fades in one draw (IFadingImageContext), not a group: it lands on the
        // same whole pixels as when drawn at full opacity, so a fade neither starts nor ends with a jump.
        using var source = Checkerboard();
        using var surface = Surface(scale);
        var ctx = surface.RenderContext;
        var rect = new Rect(10.3f, 7.7f, W / scale, H / scale);

        ctx.BeginFrame(100, 60, scale, Clear);
        Assert.True(((IFadingImageContext)ctx).TryDrawImage(source, rect, ImageFit.Fill, 0.5f));
        ctx.EndFrame();
        surface.Present();

        int x0 = OnPixel(scale * rect.X), y0 = OnPixel(scale * rect.Y);
        var pixels = surface.ReadPixels(out _, out _, out int rowBytes);
        // Half white or half black over the clear colour, and nothing in between.
        var white = Blend(new Color(255, 255, 255, 255)); var black = Blend(new Color(0, 0, 0, 255));
        for (int y = 0; y < H; y++)
            for (int x = 0; x < W; x++)
                AssertPixel(pixels, rowBytes, x0 + x, y0 + y, (x + y) % 2 == 0 ? white : black, "the faded picture", 2);
        for (int x = -1; x <= W; x++)
        {
            AssertPixel(pixels, rowBytes, x0 + x, y0 - 1, Clear, "above the picture");
            AssertPixel(pixels, rowBytes, x0 + x, y0 + H, Clear, "below the picture");
        }
        for (int y = 0; y < H; y++)
        {
            AssertPixel(pixels, rowBytes, x0 - 1, y0 + y, Clear, "left of the picture");
            AssertPixel(pixels, rowBytes, x0 + W, y0 + y, Clear, "right of the picture");
        }

        static Color Blend(Color c) => new((byte)((c.R + Clear.R + 1) / 2), (byte)((c.G + Clear.G + 1) / 2),
            (byte)((c.B + Clear.B + 1) / 2), 255);
    }

    [Theory]
    [InlineData(1f, 10.3f, 7.7f)]
    [InlineData(1f, 10.7f, 7.3f)]
    [InlineData(1.5f, 10.3f, 7.7f)]
    [InlineData(1.25f, 10.7f, 7.3f)]
    [InlineData(2f, 10.3f, 7.7f)]
    public void APoster_FillsItsRoundedCard_ToTheClipsStraightEdges(float scale, float x, float y)
    {
        // Aperture's cards: a poster fetched at the card's size times the scale, drawn Cover over the whole
        // card, inside the card's rounded clip (Overflow.Hidden). The clip is not antialiased and rounds its
        // edges as the picture's origin rounds, so along the straight edges every pixel inside the clip is
        // the poster's own and none outside is touched.
        const int Pw = 24, Ph = 36;
        using var source = Checkerboard(Pw, Ph);
        using var surface = Surface(scale);
        var ctx = surface.RenderContext;
        var card = new Rect(x, y, Pw / scale, Ph / scale);

        ctx.BeginFrame(100, 60, scale, Clear);
        ctx.PushRoundedClip(card, new CornerRadius(4f));
        ctx.DrawImage(source, card, ImageFit.Cover);
        ctx.Pop();
        ctx.EndFrame();
        surface.Present();

        int x0 = OnPixel(scale * x), y0 = OnPixel(scale * y);
        var pixels = surface.ReadPixels(out _, out _, out int rowBytes);
        int corner = (int)MathF.Ceiling(4f * scale) + 1;
        for (int j = corner; j < Ph - corner; j++)
        {
            byte left = j % 2 == 0 ? (byte)255 : (byte)0, right = (Pw - 1 + j) % 2 == 0 ? (byte)255 : (byte)0;
            AssertPixel(pixels, rowBytes, x0, y0 + j, new Color(left, left, left, 255), "the card's left edge");
            AssertPixel(pixels, rowBytes, x0 + Pw - 1, y0 + j, new Color(right, right, right, 255), "the card's right edge");
            AssertPixel(pixels, rowBytes, x0 - 1, y0 + j, Clear, "left of the card");
            AssertPixel(pixels, rowBytes, x0 + Pw, y0 + j, Clear, "right of the card");
        }
        for (int i = corner; i < Pw - corner; i++)
        {
            byte top = i % 2 == 0 ? (byte)255 : (byte)0, bottom = (i + Ph - 1) % 2 == 0 ? (byte)255 : (byte)0;
            AssertPixel(pixels, rowBytes, x0 + i, y0, new Color(top, top, top, 255), "the card's top edge");
            AssertPixel(pixels, rowBytes, x0 + i, y0 + Ph - 1, new Color(bottom, bottom, bottom, 255), "the card's bottom edge");
            AssertPixel(pixels, rowBytes, x0 + i, y0 - 1, Clear, "above the card");
            AssertPixel(pixels, rowBytes, x0 + i, y0 + Ph, Clear, "below the card");
        }
    }

    public static TheoryData<string> NotAtItsOwnSizeOrCropped => new()
    {
        "larger", "a pixel wider", "smaller", "rotated", "skewed", "scaled unevenly", "a sheet's frame, smaller",
    };

    [Theory]
    [MemberData(nameof(NotAtItsOwnSizeOrCropped))]
    public void ABitmapNotDrawnAtItsOwnSize_DrawsWhereLayoutPutIt(string how)
    {
        const float scale = 1.5f;
        var rect = how switch
        {
            "larger" => new Rect(10.3f, 7.7f, W * 1.5f / scale, H * 1.5f / scale),
            "a pixel wider" => new Rect(10.3f, 7.7f, (W + 1) / scale, H / scale),
            "smaller" or "a sheet's frame, smaller" => new Rect(10.3f, 7.7f, W * 0.75f / scale, H * 0.75f / scale),
            // At its own size in device pixels along both axes, but with no grid to land on.
            "scaled unevenly" => new Rect(10.3f, 7.7f, W / (scale * 1.25f), H / scale),
            _ => new Rect(10.3f, 7.7f, W / scale, H / scale),
        };
        Matrix3x2? transform = how switch
        {
            "rotated" => Matrix3x2.CreateRotation(0.2f, new Vector2(20f, 14f)),
            "skewed" => Matrix3x2.CreateSkew(0.15f, 0f),
            "scaled unevenly" => Matrix3x2.CreateScale(1.25f, 1f),
            _ => null,
        };
        bool sheet = how == "a sheet's frame, smaller";
        int sheetW = sheet ? 2 * W : W;
        var crop = sheet ? new SKRect(W, 0, 2 * W, H) : new SKRect(0, 0, W, H);

        using var source = Checkerboard(sheetW, H);
        using var surface = Surface(scale);
        var ctx = surface.RenderContext;
        ctx.BeginFrame(100, 60, scale, Clear);
        if (transform is { } m) ctx.PushTransform(m);
        if (sheet) ctx.DrawImage(source, rect, new Rect(crop.Left, crop.Top, crop.Width, crop.Height));
        else ctx.DrawImage(source, rect, ImageFit.Fill);
        if (transform is not null) ctx.Pop();
        ctx.EndFrame();
        surface.Present();

        // What the draw was before still bitmaps snapped: the bitmap at layout's rect, sampled as stills are.
        using var reference = Surface(scale);
        var refCtx = (SkiaRenderContext)reference.RenderContext;
        refCtx.BeginFrame(100, 60, scale, Clear);
        if (transform is { } t) refCtx.PushTransform(t);
        using (var image = SKImage.FromPixelCopy(new SKImageInfo(sheetW, H, SKColorType.Bgra8888, SKAlphaType.Premul), CheckerboardBytes(sheetW, H)))
        using (var paint = new SKPaint { IsAntialias = true })
            refCtx.Canvas.DrawImage(image, crop, SKRect.Create(rect.X, rect.Y, rect.Width, rect.Height),
                new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear), paint);
        if (transform is not null) refCtx.Pop();
        refCtx.EndFrame();
        reference.Present();

        var drawn = surface.ReadPixels(out _, out _, out _);
        var before = reference.ReadPixels(out _, out _, out _);
        int differing = 0;
        for (int i = 0; i < drawn.Length; i++) if (drawn[i] != before[i]) differing++;
        Assert.True(differing == 0, $"{how}: {differing} bytes differ from the bitmap drawn where layout put it");
    }
}
