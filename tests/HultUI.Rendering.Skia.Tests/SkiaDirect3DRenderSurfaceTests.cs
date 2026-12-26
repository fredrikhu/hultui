using System.Diagnostics;
using System.Runtime.InteropServices;
using HultUI.Core.Elements;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Rendering;
using HultUI.Core.Styling;
using HultUI.Rendering.Skia;
using HultUI.Testing;
using SkiaSharp;
using Xunit;

namespace HultUI.Rendering.Skia.Tests;

/// <summary>Windows only: there it always has a card to draw on, Windows' own in software.</summary>
public sealed class Direct3DFactAttribute : FactAttribute
{
    public Direct3DFactAttribute()
    {
        if (!OperatingSystem.IsWindows()) Skip = "Direct3D 12 is Windows only";
    }
}

/// <summary>On Windows' software card, and on each the computer has: run on another computer, it tests that one's.</summary>
public sealed class EachDirect3DCardAttribute : TheoryAttribute
{
    public EachDirect3DCardAttribute()
    {
        if (!OperatingSystem.IsWindows()) Skip = "Direct3D 12 is Windows only";
    }
}

/// <summary>One device for the class, prepared once: that is seconds of shader compiling. The debug layer has to be on
/// before the process has a device, so it is, wherever there is one.</summary>
public sealed class Direct3DFixture : IDisposable
{
    private readonly Dictionary<int, (Direct3DCard Card, SkiaDirect3DContext Context)> _others = [];

    /// <summary>A device on one of the computer's own cards, prepared too.</summary>
    internal (Direct3DCard Card, SkiaDirect3DContext Context) On(int number)
    {
        if (number == Direct3DCard.Software) return (Card, Context);
        if (_others.TryGetValue(number, out var other)) return other;
        var card = Direct3DCard.Open(number, checkedByWindows: Direct3DCard.CanBeChecked)!;
        var context = new SkiaDirect3DContext(card.Device, card.Adapter, card.Queue);
        context.Prepare();
        return _others[number] = (card, context);
    }

    internal Direct3DCard Card { get; }
    internal SkiaDirect3DContext Context { get; }

    /// <summary>The shaders made before the first real page, and once some were drawn. Counted here, before any test
    /// has drawn: a shader is made once for the device.</summary>
    internal int Prepared { get; }
    internal int AfterPages { get; }

    public Direct3DFixture()
    {
        (Card, Context) = (null!, null!);
        if (!OperatingSystem.IsWindows()) return;
        Card = Direct3DCard.Open(checkedByWindows: Direct3DCard.CanBeChecked)
            ?? throw new InvalidOperationException("Windows' software card did not open.");
        Context = new SkiaDirect3DContext(Card.Device, Card.Adapter, Card.Queue);
        Context.Prepare();
        Prepared = Context.Pipelines;
        using var picture = SkiaDirect3DRenderSurfaceTests.Picture(64, 64, new SKColor(200, 80, 40));
        foreach (float scale in new[] { 1f, 1.5f })
            foreach (var (width, height) in new[] { (320, 200), (300, 180), (700, 400) })
            {
                using var surface = new SkiaDirect3DRenderSurface(Context, texture => Marshal.Release(texture));
                surface.Resize((int)(width * scale), (int)(height * scale), scale);
                SkiaDirect3DRenderSurfaceTests.Page(surface, width, height, scale, picture);
                surface.Present();
            }
        AfterPages = Context.Pipelines;
    }

    public void Dispose()
    {
        foreach (var (card, context) in _others.Values)
        {
            context.Dispose();
            card.Dispose();
        }
        Context?.Dispose();
        Card?.Dispose();
    }
}

/// <summary>
/// The surface a game engine shows: it draws what the raster surface draws, keeps the rules of Direct3D 12 (a card may
/// forgive a broken one, the next may not), and hands its textures back.
/// </summary>
public class SkiaDirect3DRenderSurfaceTests(Direct3DFixture direct3D) : IClassFixture<Direct3DFixture>
{
    private readonly List<nint> _letGo = [];

    public static TheoryData<int, string> Cards()
    {
        var cards = new TheoryData<int, string> { { Direct3DCard.Software, "Windows' software card" } };
        foreach (int number in Direct3DCard.OfThisComputer())
        {
            using var card = Direct3DCard.Open(number)!;
            cards.Add(number, card.Name);
        }
        return cards;
    }

    private SkiaDirect3DRenderSurface NewSurface(int width, int height, float scale = 1f, SkiaDirect3DContext? context = null)
    {
        var surface = new SkiaDirect3DRenderSurface(context ?? direct3D.Context, _letGo.Add);
        surface.Resize(width, height, scale);
        return surface;
    }

    private static readonly Color Blue = new(79, 70, 229), Grey = new(120, 130, 150), Shade = new(0, 0, 0, 90);

    /// <summary>A form behind a dialog: what an ordinary application is made of.</summary>
    internal static void Page(IRenderSurface surface, float width, float height, float scale, params SkiaImageSource[] pictures)
    {
        var c = surface.RenderContext;
        var style = StyleResolver.DefaultStyle;
        c.BeginFrame(width, height, scale, Color.White);
        c.DrawRect(new Rect(0, 0, width, 30), new Color(240, 242, 246));
        c.DrawText("Settings of the game", new Rect(10, 5, 200, 22), style, TextOverflow.Ellipsis, 1);
        c.PushClip(new Rect(10, 40.5f, width - 20, 90));
        c.PushTranslate(0, -7);
        for (int i = 0; i < 4; i++)
        {
            float y = 40 + i * 30;
            c.DrawRoundedRect(new Rect(12, y, width - 24, 26), new CornerRadius(6), i == 1 ? Blue : Color.White, Grey, new Thickness(1));
            c.DrawText($"Row {i}", new Rect(20, y + 3, 200, 22), style with { TextColor = i == 1 ? Color.White : Color.Black }, TextOverflow.Clip, 1);
        }
        c.Pop();
        c.Pop();
        c.DrawGradientRect(new Rect(10, height - 30, width - 20, 20), new CornerRadius(4), Gradient.Linear(0, Blue, Color.White));
        for (int i = 0; i < pictures.Length; i++) c.DrawImage(pictures[i], new Rect(10 + i * 40, 135, 32, 32), ImageFit.Fill);

        c.DrawRect(new Rect(0, 0, width, height), new Color(0, 0, 0, 40));
        var dialog = new Rect(60, 50, width - 120, height - 100);
        c.PushOpacity(0.9f, new Rect(0, 0, width, height));
        c.DrawBoxShadow(dialog, new CornerRadius(10), new BoxShadow(0, 6, 20, Shade));
        c.DrawRoundedRect(dialog, new CornerRadius(10), Color.White, Grey, new Thickness(1));
        c.PushRoundedClip(dialog, new CornerRadius(10));
        c.DrawRect(new Rect(dialog.X, dialog.Y, dialog.Width, 24), Blue);
        c.DrawText("Quit?", new Rect(dialog.X + 10, dialog.Y + 3, 100, 20), style with { TextColor = Color.White }, TextOverflow.Clip, 1);
        c.Pop();
        c.DrawPolyline([new Point(80, 90), new Point(86, 96), new Point(98, 82)], Blue, 2f);
        c.DrawBorder(new Rect(110, 80, 60, 24), new CornerRadius(4), Grey, new Thickness(2), BorderStyle.Dashed);
        c.Pop();
        c.EndFrame();
    }

    internal static SkiaImageSource Picture(int width, int height, SKColor color)
    {
        var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul));
        bitmap.Erase(color);
        return new SkiaImageSource(bitmap);
    }

    private static SKBitmap Pixels(ISkiaFrameCapture surface)
    {
        using var image = surface.PresentCapturing();
        var pixels = new SKBitmap(new SKImageInfo(image.Width, image.Height, SKColorType.Rgba8888, SKAlphaType.Premul));
        Assert.True(image.ReadPixels(pixels.Info, pixels.GetPixels(), pixels.RowBytes, 0, 0));
        return pixels;
    }

    private static int Apart(SKColor a, SKColor b) => Math.Max(Math.Max(Math.Abs(a.Red - b.Red), Math.Abs(a.Green - b.Green)),
        Math.Max(Math.Abs(a.Blue - b.Blue), Math.Abs(a.Alpha - b.Alpha)));

    [EachDirect3DCard]
    [MemberData(nameof(Cards))]
    public void ItDrawsWhatTheRasterSurfaceDraws(int number, string name)
    {
        var context = direct3D.On(number).Context;
        foreach (float scale in new[] { 1f, 1.5f })
        {
            int width = (int)(320 * scale), height = (int)(200 * scale);
            using var picture = Picture(64, 64, new SKColor(200, 80, 40));
            using var surface = NewSurface(width, height, scale, context);
            using var raster = new SkiaRasterRenderSurface();
            raster.Resize(width, height, scale);
            Page(surface, 320, 200, scale, picture);
            Page(raster, 320, 200, scale, picture);
            using var got = Pixels(surface);
            using var want = Pixels(raster);

            int far = 0;
            double sum = 0;
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                {
                    int apart = Apart(got.GetPixel(x, y), want.GetPixel(x, y));
                    sum += apart;
                    if (apart > 24) far++;
                }
            // An area is one level off at most, by rounding. The edges of curves are worked out in another way.
            Assert.True(sum / (width * height) < 1 && far < width * height / 500,
                $"{name} at {scale}: {sum / (width * height):0.000} apart on average, {far} pixels by more than 24");
        }
    }

    [Direct3DFact]
    public void AfterPrepare_OrdinaryPagesMakeNoShader()
    {
        Assert.InRange(direct3D.Prepared, 100, 400);
        Assert.Equal(direct3D.Prepared, direct3D.AfterPages);
    }

    [Direct3DFact]
    public void PreparingStops_WhenTheGameQuits()
    {
        var card = direct3D.Card;
        using var context = new SkiaDirect3DContext(card.Device, card.Adapter, card.Queue);
        using var quit = new CancellationTokenSource();
        quit.Cancel();
        Assert.Throws<OperationCanceledException>(() => context.Prepare(quit.Token));
        Assert.InRange(context.Pipelines, 0, 5);

        // And the context is as good as ever.
        using var surface = new SkiaDirect3DRenderSurface(context, _letGo.Add);
        surface.Resize(300, 200, 1f);
        Page(surface, 300, 200, 1f);
        using var pixels = Pixels(surface);
        Assert.NotEqual(pixels.GetPixel(100, 55), pixels.GetPixel(5, 100));
    }

    [EachDirect3DCard]
    [MemberData(nameof(Cards))]
    public void ItKeepsTheRulesOfDirect3D(int number, string name)
    {
        // Without the debug layer nobody counts, and this only draws.
        var (card, context) = direct3D.On(number);
        // With what the fixture did: the shader page draws everything there is.
        using (var surface = NewSurface(320, 200, 1f, context))
        {
            for (int size = 0; size < 3; size++)
            {
                surface.Resize(320 + size * 200, 200 + size * 100, 1f);
                Page(surface, 320, 200, 1f);
                surface.Present();
            }
            // Large, then small, then another small one of the same size.
            using SkiaImageSource first = Picture(64, 64, SKColors.Red), second = Picture(64, 64, SKColors.Lime);
            foreach (var (picture, side) in new[] { (first, 128), (first, 16), (second, 16), (second, 128) })
            {
                surface.RenderContext.BeginFrame(320, 200, 1f, Color.White);
                surface.RenderContext.DrawImage(picture, new Rect(10, 10, side, side), ImageFit.Fill);
                surface.RenderContext.EndFrame();
                surface.Present();
            }
        }
        context.Skia.Flush(submit: true, synchronous: true);

        if (card.Messages() is { } said) Assert.True(Direct3DMessages.Broken(said) is [], $"{name}: {string.Join('\n', Direct3DMessages.Broken(said))}");
    }

    // A video, or what the game draws for a portrait: new pixels in every frame, large and small.
    [EachDirect3DCard]
    [MemberData(nameof(Cards))]
    public void APictureThatChanges_IsDrawnAsItIsNow(int number, string name)
    {
        var (card, context) = direct3D.On(number);
        card.Messages();
        using var surface = NewSurface(320, 200, 1f, context);
        foreach (var format in new[] { PixelFormat.Rgba8888, PixelFormat.Bgrx8888, PixelFormat.Gray8 })
        {
            using var sink = new PixelFrameSink();
            for (int i = 0; i < 6; i++)
            {
                byte red = (byte)(200 - i * 30), green = (byte)(40 + i * 20);
                byte[] pixel = format switch
                {
                    PixelFormat.Rgba8888 => [red, green, 90, 255],
                    PixelFormat.Bgrx8888 => [90, green, red, (byte)(i * 50)],   // the last says nothing
                    _ => [red],
                };
                var pixels = new byte[64 * 48 * pixel.Length];
                for (int at = 0; at < pixels.Length; at++) pixels[at] = pixel[at % pixel.Length];
                sink.Write(64, 48, format, pixels, 64 * pixel.Length);

                float side = i % 2 == 0 ? 120 : 12;
                surface.RenderContext.BeginFrame(320, 200, 1f, Color.White);
                surface.RenderContext.DrawImage(sink, new Rect(10, 10, side, side), ImageFit.Fill);
                surface.RenderContext.EndFrame();
                using var seen = Pixels(surface);
                var want = format == PixelFormat.Gray8 ? new SKColor(red, red, red) : new SKColor(red, green, 90);
                var got = seen.GetPixel(10 + (int)side / 2, 10 + (int)side / 2);
                Assert.True(Apart(got, want) <= 1, $"{name}, {format}, frame {i}: {got} for {want}");
            }
        }
        if (card.Messages() is { } said) Assert.Empty(Direct3DMessages.Broken(said));
    }

    [Direct3DFact]
    public void TheTextureStays_WhileThePictureFitsAndFillsAQuarterOfIt()
    {
        using var surface = NewSurface(300, 200);
        nint first = surface.Texture;
        Assert.Equal((512, 256), (surface.TextureWidth, surface.TextureHeight));

        surface.Resize(512, 256, 1f);
        surface.Resize(200, 256, 1.5f);   // 256 x 256 of it
        Assert.Equal((first, 200, 256), (surface.Texture, surface.PixelWidth, surface.PixelHeight));
        Assert.Empty(_letGo);

        surface.Resize(513, 256, 1f);
        Assert.NotEqual(first, surface.Texture);
        Assert.Equal((768, 256), (surface.TextureWidth, surface.TextureHeight));
        Assert.Equal([first], _letGo);

        surface.Resize(100, 100, 1f);   // a third
        Assert.Single(_letGo);
        surface.Resize(2000, 1000, 1f);
        surface.Resize(100, 100, 1f);
        Assert.Equal((256, 256), (surface.TextureWidth, surface.TextureHeight));
        Assert.Equal(3, _letGo.Count);
    }

    [Direct3DFact]
    public void ATextureItIsDoneWith_IsTheHostsAlone()
    {
        var surface = NewSurface(300, 200);
        Page(surface, 300, 200, 1f);
        surface.Present();
        nint texture = surface.Texture;
        surface.Dispose();
        surface.Dispose();
        Assert.Equal([texture], _letGo);
        direct3D.Context.Skia.Flush(submit: true, synchronous: true);
        Assert.Equal(1, Direct3DCard.Holders(texture));
        Assert.Equal(0, Marshal.Release(texture));
    }

    [Direct3DFact]
    public void ASmallerPicture_LeavesTheRestOfTheTextureAlone()
    {
        using var surface = NewSurface(400, 200);
        void Fill(Color color)
        {
            surface.RenderContext.BeginFrame(surface.PixelWidth, surface.PixelHeight, 1f, color);
            surface.RenderContext.DrawRect(new Rect(-50, -50, 5000, 5000), color);
            surface.RenderContext.EndFrame();
            surface.Present();
        }
        Fill(Color.White);
        surface.Resize(300, 100, 1f);
        Fill(Color.Red);
        surface.Resize(400, 200, 1f);
        using var pixels = Pixels(surface);
        Assert.Equal(SKColors.Red, pixels.GetPixel(299, 99));
        Assert.Equal(SKColors.White, pixels.GetPixel(300, 50));
        Assert.Equal(SKColors.White, pixels.GetPixel(50, 100));
    }

    [Direct3DFact]
    public void APicture_IsOnTheCardOnce_AndLeavesItWhenUnusedOrDisposed()
    {
        using var context = new SkiaDirect3DContext(direct3D.Card.Device, direct3D.Card.Adapter, direct3D.Card.Queue);
        using SkiaImageSource kept = Picture(64, 64, SKColors.Red), gone = Picture(64, 64, SKColors.Lime);
        using (var one = new SkiaDirect3DRenderSurface(context, _letGo.Add))
        using (var two = new SkiaDirect3DRenderSurface(context, _letGo.Add))
        {
            foreach (var surface in new[] { one, two })
            {
                surface.Resize(300, 200, 1f);
                Page(surface, 300, 200, 1f, kept, gone);
                surface.Present();
            }
            Assert.Equal(2, context.KeptPictures);

            long second = Stopwatch.Frequency, now = Stopwatch.GetTimestamp();
            gone.Dispose();
            context.Tidy(now + 2 * second);
            Assert.Equal(1, context.KeptPictures);

            long unused = (long)(SkiaDirect3DContext.Unused.TotalSeconds * second);
            context.Tidy(now + unused - 2 * second);
            Assert.Equal(1, context.KeptPictures);
            context.Tidy(now + unused + 2 * second);
            Assert.Equal(0, context.KeptPictures);

            Page(one, 300, 200, 1f, kept);
            using var pixels = Pixels(one);
            Assert.Equal(1, context.KeptPictures);
            Assert.True(pixels.GetPixel(20, 145).Red > 3 * pixels.GetPixel(20, 145).Green, pixels.GetPixel(20, 145).ToString());
        }
    }

    [Direct3DFact]
    public void AContextThatIsDisposed_HoldsNothingOfTheHosts()
    {
        var card = direct3D.Card;
        int[] Held() => [Direct3DCard.Holders(card.Device), Direct3DCard.Holders(card.Adapter), Direct3DCard.Holders(card.Queue)];
        var before = Held();
        var context = new SkiaDirect3DContext(card.Device, card.Adapter, card.Queue);
        using (var surface = new SkiaDirect3DRenderSurface(context, texture => Marshal.Release(texture)))
        {
            surface.Resize(300, 200, 1f);
            Page(surface, 300, 200, 1f);
            surface.Present();
        }
        context.Dispose();
        Assert.Equal(before, Held());
    }

    [Direct3DFact]
    public void WithoutADevice_ItSaysSo()
    {
        Assert.Throws<InvalidOperationException>(() => new SkiaDirect3DContext(0, 0, 0));
        using var surface = new SkiaDirect3DRenderSurface(direct3D.Context, _letGo.Add);
        Assert.Throws<ArgumentOutOfRangeException>(() => surface.Resize(0, 100, 1f));
        surface.Present();   // nothing yet, and nothing to do
        Assert.Equal(0, surface.Texture);
    }
}
