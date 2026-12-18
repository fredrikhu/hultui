using System.Numerics;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Rendering;
using SkiaSharp;
using Xunit;
using static HultUI.Rendering.Skia.Tests.PixelFrameOnWholePixelsTests;

namespace HultUI.Rendering.Skia.Tests;

/// <summary>
/// A GPU frame (a video through GL, or through Vulkan's GL interop) drawn at its own size lands on whole
/// device pixels, as a pixel frame does since step 20: a 1280x720 video drawn by Contain into an 861-pixel
/// window sat at y 70.5 and every row of it was blended with the next (plan 17, round 22, step 22). Drawn
/// at any other size, or under a rotation, a skew or an uneven scale, it draws exactly as before.
///
/// <para>A GL or Vulkan surface needs a window; the external surface here hands the render context a
/// raster image as the frame, so the draw is the one <c>DrawGpuFrame</c> makes on either. HultUI.UiTests
/// has the real surfaces.</para>
/// </summary>
public class GpuFrameOnWholePixelsTests
{
    private const int W = 20, H = 12;

    /// <summary>A raster surface whose render context composites GPU frames from <see cref="CheckerboardSurface"/>.</summary>
    private static SkiaRasterRenderSurface GpuSurface(float scale)
    {
        var surface = Surface(scale);
        ((SkiaRenderContext)surface.RenderContext).SetGLSurface(new CheckerboardSurface());
        return surface;
    }

    [Theory]
    [InlineData(1f, 10.3f, 7.7f, 0f, 0f, false)]
    [InlineData(1f, 10.5f, 7.5f, 0f, 0f, false)]
    [InlineData(1.25f, 10.3f, 7.7f, 0f, 0f, false)]
    [InlineData(1.5f, 10.3f, 7.7f, 0f, 0f, false)]
    [InlineData(2f, 10.3f, 7.7f, 0f, 0f, false)]
    [InlineData(1.5f, 10.3f, 17.7f, 0.37f, -2.61f, false)]   // under a scroll by a fraction
    [InlineData(1f, 10.3f, 7.7f, 0f, 0f, true)]              // a frame in a target the surface lent (Vulkan)
    [InlineData(1.5f, 10.3f, 7.7f, 0f, 0f, true)]
    public void AFrameDrawnAtItsOwnSize_LandsOnWholePixels(float scale, float x, float y, float dx, float dy, bool lent)
    {
        var source = new VideoSource(W, H, lent);
        using var surface = GpuSurface(scale);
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
    public void Contain_CentringAVideoAtItsCodedSize_LandsOnWholePixels(float scale)
    {
        // A box on whole device pixels (10, 8), as wide as the frame and 7 px taller: Contain alone centres
        // it 3.5 px down, as Reel centres a 1280x720 video 70.5 px down an 861-pixel window.
        var source = new VideoSource(W, H, lent: false);
        using var surface = GpuSurface(scale);
        var ctx = surface.RenderContext;
        var box = new Rect(10f / scale, 8f / scale, W / scale, (H + 7) / scale);

        ctx.BeginFrame(100, 60, scale, Clear);
        ctx.DrawImage(source, box, ImageFit.Contain);
        ctx.EndFrame();
        surface.Present();

        AssertCheckerboardAt(surface, 10, OnPixel(8f + 3.5f), W, H);
    }

    [Fact]
    public void Cover_ACropStartingBetweenTwoPixels_StartsOnOne()
    {
        // One pixel wider than the box: Cover crops half a pixel off each side, so the crop starts at
        // x 0.5 of the frame. It starts at 1 instead, and its pixels land on the device's.
        var source = new VideoSource(W + 1, H, lent: false);
        using var surface = GpuSurface(1f);
        var ctx = surface.RenderContext;

        ctx.BeginFrame(100, 60, 1f, Clear);
        ctx.DrawImage(source, new Rect(10.3f, 7.7f, W, H), ImageFit.Cover);
        ctx.EndFrame();
        surface.Present();

        AssertCheckerboardAt(surface, 10, 8, W, H, firstColumn: 1);
    }

    [Theory]
    [MemberData(nameof(NotAtItsOwnSize), MemberType = typeof(PixelFrameOnWholePixelsTests))]
    public void AFrameNotDrawnAtItsOwnSize_DrawsWhereLayoutPutIt(string how)
    {
        const float scale = 1.5f;
        var rect = how switch
        {
            "larger" => new Rect(10.3f, 7.7f, W * 1.5f / scale, H * 1.5f / scale),
            "a pixel wider" => new Rect(10.3f, 7.7f, (W + 1) / scale, H / scale),
            "smaller" => new Rect(10.3f, 7.7f, W * 0.75f / scale, H * 0.75f / scale),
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

        var source = new VideoSource(W, H, lent: false);
        using var surface = GpuSurface(scale);
        var ctx = surface.RenderContext;
        ctx.BeginFrame(100, 60, scale, Clear);
        if (transform is { } m) ctx.PushTransform(m);
        ctx.DrawImage(source, rect, ImageFit.Fill);
        if (transform is not null) ctx.Pop();
        ctx.EndFrame();
        surface.Present();

        // What the draw was before GPU frames snapped: the frame at layout's rect, sampled as frames are.
        using var reference = Surface(scale);
        var refCtx = (SkiaRenderContext)reference.RenderContext;
        refCtx.BeginFrame(100, 60, scale, Clear);
        if (transform is { } t) refCtx.PushTransform(t);
        using (var image = CheckerboardSurface.Image(W, H))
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

    /// <summary>A video source rendering into a texture of its own (GL), or into the target the surface lent
    /// it (<paramref name="lent"/>: Vulkan's interop image), of <paramref name="w"/> x <paramref name="h"/>.</summary>
    private sealed class VideoSource(int w, int h, bool lent) : IGpuImageSource
    {
        public Size IntrinsicSize => new(w, h);
        public bool IsLoaded => true;
        public string? AlternateText => null;

        public bool TryRenderFrame(IExternalGLSurface surface, out GpuFrame frame)
        {
            frame = new GpuFrame(7, w, h, false, RendererOwned: lent);
            return true;
        }
    }

    /// <summary>An external surface whose "texture" is a raster image: the frame's size in a one-pixel
    /// checkerboard, white where x + y is even.</summary>
    private sealed class CheckerboardSurface : ISkiaExternalSurface
    {
        public IRenderContext RenderContext => throw new NotSupportedException();
        public IMeasureContext MeasureContext => throw new NotSupportedException();
        public void Resize(int widthPx, int heightPx, float scaleFactor) { }
        public void Present() { }
        public void Dispose() { }
        public Func<string, nint> GetProcAddress => _ => 0;
        public void RunExternalGL(Action draw) => draw();

        public static SKImage Image(int w, int h) => SKImage.FromPixelCopy(
            new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Premul), CheckerboardBytes(w, h));

        public SKImage? WrapFrame(in GpuFrame frame) => Image(frame.Width, frame.Height);
    }
}
