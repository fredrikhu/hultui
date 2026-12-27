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

/// <summary>On all there is to draw on (<see cref="GraphicsCard.All"/>): run on another computer, it tests that one's cards.
/// Windows always has one, in software.</summary>
public sealed class EachCardAttribute : TheoryAttribute
{
    public EachCardAttribute()
    {
        if (SkiaCardRenderSurfaceTests.Cards().Count == 0) Skip = "No graphics card with Vulkan, and none in software (mesa-vulkan-drivers)";
    }
}

/// <summary>One device for the class on each card, prepared once: that is seconds of shader compiling. With whatever checks
/// the use of its API, wherever that is installed.</summary>
public sealed class CardFixture : IDisposable
{
    /// <param name="Prepared">The shaders made before the first real page.</param>
    /// <param name="AfterPages">And once some were drawn. Counted here, before any test has drawn: a shader is made once
    /// for the device.</param>
    internal sealed record Opened(GraphicsCard Card, SkiaCardContext Context, int Prepared, int AfterPages);

    private readonly Dictionary<string, Opened> _opened = [];

    internal Opened On(string name)
    {
        if (_opened.TryGetValue(name, out var opened)) return opened;
        var card = GraphicsCard.Open(name);
        var context = card.NewContext();
        context.Prepare();
        int prepared = context.Pipelines;
        using var picture = SkiaCardRenderSurfaceTests.Picture(64, 64, new SKColor(200, 80, 40));
        foreach (float scale in new[] { 1f, 1.5f })
            foreach (var (width, height) in new[] { (320, 200), (300, 180), (700, 400) })
            {
                using var surface = new SkiaCardRenderSurface(context, Later(context));
                surface.Resize((int)(width * scale), (int)(height * scale), scale);
                SkiaCardRenderSurfaceTests.Page(surface, width, height, scale, picture);
                surface.Present();
            }
        return _opened[name] = new Opened(card, context, prepared, context.Pipelines);
    }

    /// <summary>For a surface whose texture nobody reads: gives it back once the card has done with it.</summary>
    internal static Action<SkiaCardTexture> Later(SkiaCardContext context) => texture =>
    {
        context.Finish();
        texture.Dispose();
    };

    internal void Finish()
    {
        foreach (var opened in _opened.Values) opened.Context.Finish();
    }

    public void Dispose()
    {
        foreach (var (card, context, _, _) in _opened.Values)
        {
            context.Dispose();
            card.Dispose();
        }
    }
}

/// <summary>
/// The surface a game engine shows, by each API: it draws what the raster surface draws, keeps the rules of the API (a card
/// may forgive a broken one, the next may not), and hands its textures back.
/// </summary>
public class SkiaCardRenderSurfaceTests(CardFixture cards) : IClassFixture<CardFixture>, IDisposable
{
    private readonly List<SkiaCardTexture> _letGo = [];

    /// <summary>After each test, when its surfaces are gone.</summary>
    public void Dispose()
    {
        cards.Finish();
        foreach (var texture in _letGo) texture.Dispose();
    }

    private static readonly TheoryData<string> All = [.. GraphicsCard.All()];

    public static TheoryData<string> Cards() => All;

    private SkiaCardRenderSurface NewSurface(SkiaCardContext context, int width, int height, float scale = 1f)
    {
        var surface = new SkiaCardRenderSurface(context, _letGo.Add);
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

    [EachCard]
    [MemberData(nameof(Cards))]
    public void ItDrawsWhatTheRasterSurfaceDraws(string name)
    {
        var (card, context, _, _) = cards.On(name);
        foreach (float scale in new[] { 1f, 1.5f })
        {
            int width = (int)(320 * scale), height = (int)(200 * scale);
            using var picture = Picture(64, 64, new SKColor(200, 80, 40));
            using var surface = NewSurface(context, width, height, scale);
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
                $"{card.Name} at {scale}: {sum / (width * height):0.000} apart on average, {far} pixels by more than 24");
        }
    }

    [EachCard]
    [MemberData(nameof(Cards))]
    public void AfterPrepare_OrdinaryPagesMakeNoShader(string name)
    {
        var (_, _, prepared, afterPages) = cards.On(name);
        Assert.InRange(prepared, 100, 400);
        Assert.Equal(prepared, afterPages);
    }

    [EachCard]
    [MemberData(nameof(Cards))]
    public void PreparingStops_WhenTheGameQuits(string name)
    {
        var card = cards.On(name).Card;
        using var context = card.NewContext();
        using var quit = new CancellationTokenSource();
        quit.Cancel();
        Assert.Throws<OperationCanceledException>(() => context.Prepare(quit.Token));
        Assert.InRange(context.Pipelines, 0, 5);

        // And the context is as good as ever.
        using var surface = new SkiaCardRenderSurface(context, CardFixture.Later(context));
        surface.Resize(300, 200, 1f);
        Page(surface, 300, 200, 1f);
        using var pixels = Pixels(surface);
        Assert.NotEqual(pixels.GetPixel(100, 55), pixels.GetPixel(5, 100));
    }

    private static Task OnAThread(Action work) =>
        Task.Factory.StartNew(work, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

    // As a game does it: the shaders are made on another thread, while this one goes on with its frames.
    [EachCard]
    [MemberData(nameof(Cards))]
    public void PreparingOnAnotherThread_IsServedByTheHosts(string name)
    {
        var card = cards.On(name).Card;
        card.Broken();
        using var context = card.NewContext();
        var preparing = OnAThread(() => context.Prepare());
        while (!preparing.IsCompleted)
        {
            context.Serve();
            // The layer has a word for a queue that two threads are in at once.
            for (int i = 0; i < 200; i++) (card as VulkanCard)?.HostSubmits();
            Thread.Sleep(1);
        }
        preparing.GetAwaiter().GetResult();
        Assert.InRange(context.Pipelines, 100, 400);
        // Each waits for a frame of the game's.
        if (context is SkiaVulkanContext byVulkan) Assert.InRange(byVulkan.Served, 1, 40);

        using var quit = new CancellationTokenSource();
        using var stopped = card.NewContext();
        var stopping = OnAThread(() => stopped.Prepare(quit.Token));
        quit.Cancel();
        stopped.ServeUntil(stopping);
        Assert.IsType<OperationCanceledException>(stopping.Exception?.InnerException);
        if (card.Broken() is { } broken) Assert.Empty(broken);
    }

    [EachCard]
    [MemberData(nameof(Cards))]
    public void ItKeepsTheRules(string name)
    {
        // Where nobody counts, this only draws. With what the fixture did: the shader page draws everything there is.
        var (card, context, _, _) = cards.On(name);
        using (var surface = NewSurface(context, 320, 200))
        {
            for (int size = 0; size < 3; size++)
            {
                surface.Resize(320 + size * 200, 200 + size * 100, 1f);
                Page(surface, 320, 200, 1f);
                surface.Present();
            }
            // Drawn and never shown, before a new texture.
            Page(surface, 320, 200, 1f);
            surface.Resize(1200, 700, 1f);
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
        context.Finish();

        if (card.Broken() is { } broken) Assert.True(broken is [], $"{card.Name}: {string.Join('\n', broken)}");
    }

    // A video, or what the game draws for a portrait: new pixels in every frame, large and small.
    [EachCard]
    [MemberData(nameof(Cards))]
    public void APictureThatChanges_IsDrawnAsItIsNow(string name)
    {
        var (card, context, _, _) = cards.On(name);
        card.Broken();
        using var surface = NewSurface(context, 320, 200);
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
                Assert.True(Apart(got, want) <= 1, $"{card.Name}, {format}, frame {i}: {got} for {want}");
            }
        }
        if (card.Broken() is { } broken) Assert.Empty(broken);
    }

    // Godot takes a texture that it did not make for one that holds nothing yet, in the very frame that shows it.
    [EachCard]
    [MemberData(nameof(Cards))]
    public void WhatTheHostReads_IsWhatWasPainted(string name)
    {
        var (card, context, _, _) = cards.On(name);
        if (card is not VulkanCard vulkan) return;   // by Direct3D 12 the two are one texture
        card.Broken();
        using var surface = NewSurface(context, 300, 200);
        foreach (var (width, height, asNew) in new[] { (300, 200, true), (280, 190, false), (900, 700, true), (900, 700, false) })
        {
            surface.Resize(width, height, 1f);
            Page(surface, width, height, 1f);
            using var want = Pixels(surface);
            if (!asNew) surface.Present();   // the same once more
            Assert.Equal(want.GetPixelSpan().ToArray(), vulkan.Read(surface.Texture!.Handle, width, height, asNew));
        }
        if (card.Broken() is { } broken) Assert.Empty(broken);
    }

    [EachCard]
    [MemberData(nameof(Cards))]
    public void ACardThatIsLost_IsToldOf_AndTheFrameGoesOn(string name)
    {
        if (cards.On(name).Card is not VulkanCard vulkan) return;
        using var context = vulkan.NewContextThatFails();
        using var surface = new SkiaCardRenderSurface(context, CardFixture.Later(context));
        surface.Resize(300, 200, 1f);
        Page(surface, 300, 200, 1f);
        surface.Present();
        Assert.Null(context.Failure);
        VulkanCard.Fails = true;
        try
        {
            for (int i = 0; i < 3; i++)
            {
                Page(surface, 300, 200, 1f);
                surface.Present();
            }
            Assert.IsType<InvalidOperationException>(context.Failure);
            var texture = surface.Texture;
            Assert.Throws<InvalidOperationException>(() => surface.Resize(900, 700, 1f));
            Assert.Same(texture, surface.Texture);
        }
        finally { VulkanCard.Fails = false; }
    }

    [EachCard]
    [MemberData(nameof(Cards))]
    public void ABrokenRule_IsHeardOf(string name)
    {
        var card = cards.On(name).Card;
        if (card is not VulkanCard vulkan || card.Broken() is null) return;
        vulkan.BreakARule();
        Assert.NotEmpty(card.Broken()!);
    }

    [EachCard]
    [MemberData(nameof(Cards))]
    public void TheTextureStays_WhileThePictureFitsAndFillsAQuarterOfIt(string name)
    {
        using var surface = NewSurface(cards.On(name).Context, 300, 200);
        (int, int) Size() => (surface.Texture!.Width, surface.Texture.Height);
        var first = surface.Texture!;
        Assert.Equal((512, 256), Size());

        surface.Resize(512, 256, 1f);
        surface.Resize(200, 256, 1.5f);   // 256 x 256 of it
        Assert.Equal((first, 200, 256), (surface.Texture, surface.PixelWidth, surface.PixelHeight));
        Assert.Empty(_letGo);

        surface.Resize(513, 256, 1f);
        Assert.NotSame(first, surface.Texture);
        Assert.Equal((768, 256), Size());
        Assert.Same(first, Assert.Single(_letGo));

        surface.Resize(100, 100, 1f);   // a third
        Assert.Single(_letGo);
        surface.Resize(2000, 1000, 1f);
        surface.Resize(100, 100, 1f);
        Assert.Equal((256, 256), Size());
        Assert.Equal(3, _letGo.Count);
    }

    [EachCard]
    [MemberData(nameof(Cards))]
    public void ATextureItIsDoneWith_IsTheHostsAlone(string name)
    {
        var (card, context, _, _) = cards.On(name);
        var surface = NewSurface(context, 300, 200);
        Page(surface, 300, 200, 1f);
        surface.Present();
        var texture = surface.Texture!;
        surface.Dispose();
        surface.Dispose();
        Assert.Equal([texture], _letGo);
        context.Finish();
        nint handle = (nint)texture.Handle;
        if (card is Direct3DCard)
        {
            Assert.Equal(1, Direct3DCard.Holders(handle));
            Marshal.AddRef(handle);
        }
        texture.Dispose();
        texture.Dispose();
        if (card is Direct3DCard) Assert.Equal(0, Marshal.Release(handle));
    }

    [EachCard]
    [MemberData(nameof(Cards))]
    public void ASmallerPicture_LeavesTheRestOfTheTextureAlone(string name)
    {
        using var surface = NewSurface(cards.On(name).Context, 400, 200);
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

    [EachCard]
    [MemberData(nameof(Cards))]
    public void APicture_IsOnTheCardOnce_AndLeavesItWhenUnusedOrDisposed(string name)
    {
        using var context = cards.On(name).Card.NewContext();
        using SkiaImageSource kept = Picture(64, 64, SKColors.Red), gone = Picture(64, 64, SKColors.Lime);
        using (var one = new SkiaCardRenderSurface(context, CardFixture.Later(context)))
        using (var two = new SkiaCardRenderSurface(context, CardFixture.Later(context)))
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

            long unused = (long)(SkiaCardContext.Unused.TotalSeconds * second);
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

    // Vulkan counts for nobody: there the validation layer names what is left when a device goes.
    [EachCard]
    [MemberData(nameof(Cards))]
    public void AContextThatIsDisposed_HoldsNothingOfTheHosts(string name)
    {
        void DrawOnce(GraphicsCard card)
        {
            var context = card.NewContext();
            using (var surface = new SkiaCardRenderSurface(context, CardFixture.Later(context)))
            {
                surface.Resize(300, 200, 1f);
                Page(surface, 300, 200, 1f);
                surface.Present();
            }
            context.Dispose();
        }
        if (cards.On(name).Card is Direct3DCard direct3D)
        {
            int[] Held() => [Direct3DCard.Holders(direct3D.Device), Direct3DCard.Holders(direct3D.Adapter), Direct3DCard.Holders(direct3D.Queue)];
            var before = Held();
            DrawOnce(direct3D);
            Assert.Equal(before, Held());
            return;
        }
        var own = (VulkanCard)GraphicsCard.Open(name);
        DrawOnce(own);
        own.CloseDevice();
        if (own.Broken() is { } broken) Assert.Empty(broken);
        own.Dispose();
    }

    [EachCard]
    [MemberData(nameof(Cards))]
    public void WithoutADevice_ItSaysSo(string name)
    {
        Assert.Throws<InvalidOperationException>(() => new SkiaDirect3DContext(0, 0, 0));
        Assert.Throws<InvalidOperationException>(() => new SkiaVulkanContext(0, 0, 0, 0, 0, 0));
        using var surface = new SkiaCardRenderSurface(cards.On(name).Context, _letGo.Add);
        Assert.Throws<ArgumentOutOfRangeException>(() => surface.Resize(0, 100, 1f));
        surface.Present();   // nothing yet, and nothing to do
        Assert.Null(surface.Texture);
    }
}
