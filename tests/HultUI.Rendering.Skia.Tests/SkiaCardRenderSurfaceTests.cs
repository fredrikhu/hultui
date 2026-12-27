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
        if (_opened.TryGetValue(name, out var opened))
        {
            opened.Card.ToThisThread();
            return opened;
        }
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

    /// <summary>And no host is on this thread after, since the next test may be on another. Linux has no two OpenGLs, by EGL
    /// and by GLX, on a thread together.</summary>
    internal void Finish()
    {
        foreach (var opened in _opened.Values) opened.Card.LeaveThisThread();
        foreach (var opened in _opened.Values)
        {
            opened.Card.ToThisThread();
            opened.Context.Finish();
            opened.Card.LeaveThisThread();
        }
    }

    public void Dispose()
    {
        foreach (var (card, context, _, _) in _opened.Values)
        {
            card.ToThisThread();
            context.Dispose();
            card.LeaveThisThread();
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
        Assert.True(surface.BeginFrame());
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
            context.HandBack();   // as at the end of each of its frames
            if (card is OpenGLCard openGL) Assert.Equal(openGL.Context, openGL.Now);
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
                surface.BeginFrame();
                surface.RenderContext.BeginFrame(320, 200, 1f, Color.White);
                surface.RenderContext.DrawImage(picture, new Rect(10, 10, side, side), ImageFit.Fill);
                surface.RenderContext.EndFrame();
                surface.Present();
            }
        }
        context.Finish();

        if (card.Broken() is { } broken) Assert.True(broken is [], $"{card.Name}: {string.Join('\n', broken)}");
    }

    // With OpenGL the new texture is made behind Skia's back, where the picture's was.
    [EachCard]
    [MemberData(nameof(Cards))]
    public void APicture_IsStillThere_WhenTheSurfaceHasANewSize(string name)
    {
        using var picture = Picture(64, 64, SKColors.Orange);
        using var surface = NewSurface(cards.On(name).Context, 200, 100);
        for (int i = 0; i < 3; i++)
        {
            surface.Resize(200 + 400 * i, 100, 1f);
            surface.BeginFrame();
            surface.RenderContext.BeginFrame(200, 100, 1f, Color.White);
            surface.RenderContext.DrawImage(picture, new Rect(10, 10, 64, 64), ImageFit.Fill);
            surface.RenderContext.EndFrame();
            using var pixels = Pixels(surface);
            Assert.Equal((SKColors.Orange, SKColors.White), (pixels.GetPixel(40, 40), pixels.GetPixel(100, 40)));
        }
    }

    // An app draws a map itself, and loads a picture of it there through the host: in the middle of Skia's turn. Another
    // picture in each frame, for what is lost would leave the last one. After it comes nothing new, a picture that the card
    // does not have yet, or a video's: Skia asks something of the card at another time for each.
    [EachCard]
    [MemberData(nameof(Cards))]
    public void WhatAnAppDoesWithOpenGL_InTheMiddleOfItsDrawing_IsNotSeen(string name)
    {
        var (card, context, _, _) = cards.On(name);
        if (card is not OpenGLCard) return;
        card.Broken();
        using var orange = Picture(64, 64, SKColors.Orange);
        using var video = new PixelFrameSink();
        using var surface = NewSurface(context, 300, 100);
        foreach (string then in new[] { "nothing new", "a picture", "a video" })
        for (int i = 0; i < 4; i++)
        {
            byte shade = (byte)(60 + i * 40);
            var (ground, color) = (new SKColor(shade, shade, shade), new SKColor(shade, 20, 200));
            using var fresh = Picture(64, 64, color);
            video.Write(1, 1, PixelFormat.Rgba8888, [shade, 20, 200, 255], 4);
            surface.BeginFrame();
            surface.RenderContext.BeginFrame(300, 100, 1f, new Color(shade, shade, shade));
            surface.RenderContext.DrawImage(orange, new Rect(i * 10, 10, 64, 64), ImageFit.Fill);
            if (i > 0) OpenGLCard.UseWithoutAWord(((SkiaOpenGLContext)context).Function);
            if (then != "nothing new")
                surface.RenderContext.DrawImage(then == "a video" ? video : fresh, new Rect(220, 10, 64, 64), ImageFit.Fill);
            surface.RenderContext.DrawImage(orange, new Rect(110 + i * 10, 10, 64, 64), ImageFit.Fill);
            surface.RenderContext.EndFrame();
            using var pixels = Pixels(surface);
            var seen = (then, i, pixels.GetPixel(40, 40), pixels.GetPixel(102, 40), pixels.GetPixel(142, 40), pixels.GetPixel(250, 40));
            Assert.Equal((then, i, SKColors.Orange, ground, SKColors.Orange, then == "nothing new" ? ground : color), seen);
            if (card.Broken() is { } broken) Assert.True(broken is [], $"{then}, {i}: {string.Join('\n', broken)}");
        }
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
                surface.BeginFrame();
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
        if (card is Direct3DCard) return;   // the two are one texture, which the card sees to
        card.Broken();
        using var surface = NewSurface(context, 300, 200);
        foreach (var (width, height, asNew) in new[] { (300, 200, true), (280, 190, false), (900, 700, true), (900, 700, false) })
        {
            surface.Resize(width, height, 1f);
            Page(surface, width, height, 1f);
            using var want = Pixels(surface);
            if (!asNew) surface.Present();   // the same once more
            ulong texture = surface.Texture!.Handle;
            Assert.Equal(want.GetPixelSpan().ToArray(),
                card is VulkanCard vulkan ? vulkan.Read(texture, width, height, asNew) : ((OpenGLCard)card).Read(texture, width, height));
        }
        if (card.Broken() is { } broken) Assert.Empty(broken);
    }

    // An engine sets what it needs for its next frame, and leaves the rest as it knows it to be. Skia changes most of it.
    [EachCard]
    [MemberData(nameof(Cards))]
    public void TheHostHasItsOwnOpenGLBack_AfterEverythingThatDraws(string name)
    {
        var (card, context, _, _) = cards.On(name);
        if (card is not OpenGLCard openGL) return;
        var before = openGL.Settings();
        using var picture = Picture(64, 64, SKColors.Red);
        var surface = NewSurface(context, 300, 200);
        void Same(string after)
        {
            Assert.True(openGL.Context == openGL.Now, $"{after}: the host has another context");
            Assert.Equal(before, openGL.Settings());
        }
        Same("a new size");
        Page(surface, 300, 200, 1f, picture);
        Assert.NotEqual(openGL.Context, openGL.Now);
        surface.Present();
        Same("a frame");
        surface.Present();
        Same("the same once more");
        Page(surface, 300, 200, 1f, picture);
        surface.PresentCapturing().Dispose();
        Same("a frame that is kept");

        // One that threw as it was drawn, in the middle of something else that has a turn.
        surface.BeginFrame();
        context.Use();
        surface.RenderContext.BeginFrame(300, 200, 1f, Color.White);
        context.HandBack();
        Same("half a frame");
        context.HandBack();
        Same("half a frame, twice given back");
        Page(surface, 300, 200, 1f, picture);
        Assert.NotEqual(openGL.Context, openGL.Now);
        surface.Present();
        Same("the frame after");

        context.Tidy(Stopwatch.GetTimestamp() + 60 * Stopwatch.Frequency);
        Same("tidying up");
        surface.Dispose();
        Same("a surface that is gone");
        _letGo[^1].Dispose();
        Same("its texture");
        if (card.Broken() is { } broken) Assert.Empty(broken);
    }

    /// <summary>A host that draws on a thread of its own, with a frame of it for each of this one's, as Godot has it with
    /// --render-thread separate.</summary>
    private sealed class HostsThread : IDisposable
    {
        private readonly System.Collections.Concurrent.BlockingCollection<Action> _asked = [];
        private readonly Thread _thread;
        private Exception? _wrong;

        public HostsThread(OpenGLCard card)
        {
            card.LeaveThisThread();
            _thread = new Thread(() =>
            {
                card.ToThisThread();
                foreach (var work in _asked.GetConsumingEnumerable())
                    try { work(); }
                    catch (Exception e) { _wrong ??= e; }
                card.LeaveThisThread();
            });
            _thread.Start();
        }

        public void Ask(Action work) => _asked.Add(work);

        /// <summary>All that was asked is done.</summary>
        public void Sync()
        {
            using var done = new ManualResetEventSlim();
            _asked.Add(done.Set);
            done.Wait();
            if (_wrong is not null) throw new InvalidOperationException("On the host's thread: " + _wrong.Message, _wrong);
        }

        public void Dispose()
        {
            _asked.CompleteAdding();
            _thread.Join();
            _asked.Dispose();
        }
    }

    private static Color ColorOf(int frame) => new((byte)(frame * 7), (byte)(255 - frame * 5), 90);

    /// <summary>One colour in the end, and until then others: some milliseconds of work for the card, so that whoever does not
    /// wait for it sees one of those.</summary>
    private static void PaintSlowly(OpenGLCard card, SkiaCardRenderSurface surface, Color color)
    {
        int layers = card.Name.Contains("llvmpipe", StringComparison.Ordinal) ? 30 : 1000;
        var all = new Rect(0, 0, surface.PixelWidth, surface.PixelHeight);
        Assert.True(surface.BeginFrame());
        surface.RenderContext.BeginFrame(all.Width, all.Height, 1f, Color.Black);
        for (int n = 0; n < layers; n++) surface.RenderContext.DrawRect(all, new Color((byte)n, 0, 200, 90));
        surface.RenderContext.DrawRect(all, color);
        surface.RenderContext.EndFrame();
        surface.Present();
    }

    /// <summary>The first pixel that is not of the colour.</summary>
    private static string? OtherThan(Color color, byte[] seen)
    {
        for (int at = 0; at < seen.Length; at += 4)
            if (seen[at] != color.R || seen[at + 1] != color.G || seen[at + 2] != color.B)
                return $"{seen[at]}, {seen[at + 1]}, {seen[at + 2]} at pixel {at / 4}";
        return null;
    }

    // Two contexts are two streams of work to the card, and neither waits for the other by itself.
    [EachCard]
    [MemberData(nameof(Cards))]
    public void TheHostsNextFrame_ComesAfterThePainting_AndBeforeTheNext(string name)
    {
        var (card, context, _, _) = cards.On(name);
        if (card is not OpenGLCard openGL) return;
        using var surface = NewSurface(context, 2000, 1000);
        for (int i = 0; i < 12; i++)
        {
            PaintSlowly(openGL, surface, ColorOf(i));
            // What the host asks of the card for this frame. It looks at the answer when the next is painted.
            var read = openGL.StartReading(surface.Texture!.Handle, 2000, 1000);
            PaintSlowly(openGL, surface, Color.Red);
            Assert.Null(OtherThan(ColorOf(i), read()));
        }
    }

    [EachCard]
    [MemberData(nameof(Cards))]
    public void AHostThatDrawsOnItsOwnThread_NeverShowsWhatIsBeingPainted(string name)
    {
        if (cards.On(name).Card is not OpenGLCard card) return;
        using var host = new HostsThread(card);
        using var context = card.NewContext(host.Ask);
        // On a third thread, and then on this one.
        OnAThread(() => context.Prepare()).GetAwaiter().GetResult();
        List<SkiaCardTexture> letGo = [];
        using var one = new SkiaCardRenderSurface(context, letGo.Add);
        using var two = new SkiaCardRenderSurface(context, letGo.Add);
        List<string> wrong = [];
        HashSet<ulong> shown = [];
        void Paint(SkiaCardRenderSurface surface, int i) => PaintSlowly(card, surface, ColorOf(i));
        for (int i = 0; i < 36; i++)
        {
            int frame = i;
            if (i % 12 == 0)
            {
                one.Resize(1500 + i * 25, 700, 1f);
                two.Resize(1500 + i * 25, 700, 1f);
            }
            // The host's frame before this one is under way.
            Paint(one, i);
            if (i % 5 == 0) Paint(one, i);   // twice in one of the host's
            if (i % 3 == 0) Paint(two, i);
            ulong first = one.Texture!.Handle, second = two.Texture!.Handle;
            shown.Add(first);
            host.Sync();
            host.Ask(() =>
            {
                foreach (var (texture, painted) in new[] { (first, frame), (second, frame - frame % 3) })
                    for (int again = 0; again < 3; again++)
                    {
                        if (OtherThan(ColorOf(painted), card.Read(texture, 500, 250)) is { } other) wrong.Add($"frame {frame}: {other}");
                    }
            });
        }
        host.Sync();
        Assert.Empty(wrong);
        Assert.Equal(6, shown.Count);   // two, of each size
        Assert.Equal(8, letGo.Count);
        foreach (var texture in letGo) texture.Dispose();
        host.Ask(() => { if (card.CanBeChecked) wrong.AddRange(OpenGLMessages.Take(card.Function).Select(s => "the host's: " + s)); });
        host.Sync();
        context.Use();
        if (card.CanBeChecked) wrong.AddRange(OpenGLMessages.Take(context.Function));
        context.Done();
        Assert.Empty(wrong);
    }

    // As if another program part had taken it: the system refuses a context that is on another thread. GLX ends the process.
    [EachCard]
    [MemberData(nameof(Cards))]
    public void AContextOpenGLNoLongerGives_IsToldOf_AndTheHostGoesOn(string name)
    {
        if (cards.On(name).Card is not OpenGLCard card || name == "opengl-glx") return;
        var context = (SkiaOpenGLContext)card.NewContext();
        var surface = new SkiaCardRenderSurface(context, texture => texture.Dispose());
        surface.Resize(300, 200, 1f);
        Page(surface, 300, 200, 1f);
        surface.Present();
        using (var taken = new ManualResetEventSlim())
        using (var enough = new ManualResetEventSlim())
        {
            var skias = card.Of(context);
            var other = OnAThread(() =>
            {
                bool has = card.Make(skias.Draws, skias.Context);
                taken.Set();
                enough.Wait();
                card.LeaveThisThread();
                Assert.True(has);
            });
            taken.Wait();
            Assert.False(surface.BeginFrame());
            enough.Set();
            other.GetAwaiter().GetResult();
        }
        Assert.IsType<InvalidOperationException>(context.Failure);
        Assert.Equal(card.Context, card.Now);
        // It stays so, whatever is asked of it.
        Assert.False(surface.BeginFrame());
        surface.Present();
        Assert.Throws<InvalidOperationException>(() => surface.Resize(900, 700, 1f));
        context.Tidy(Stopwatch.GetTimestamp() + 60 * Stopwatch.Frequency);
        ulong texture = surface.Texture!.Handle;
        surface.Dispose();
        Assert.False(card.IsTexture(texture));
        context.Dispose();
        Assert.Equal(card.Context, card.Now);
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
        var (card, context, _, _) = cards.On(name);
        if (card is Direct3DCard || card.Broken() is null) return;
        if (card is VulkanCard vulkan) vulkan.BreakARule();
        else OpenGLCard.BreakARule(((OpenGLCard)card).Function);
        Assert.NotEmpty(card.Broken()!);
        if (context is not SkiaOpenGLContext ours) return;
        ours.Use();
        OpenGLCard.BreakARule(ours.Function);
        ours.Done();
        Assert.NotEmpty(card.Broken()!);
        Assert.Empty(card.Broken()!);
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
        if (card is OpenGLCard before) Assert.True(before.IsTexture(texture.Handle));
        texture.Dispose();
        texture.Dispose();
        if (card is Direct3DCard) Assert.Equal(0, Marshal.Release(handle));
        if (card is OpenGLCard after) Assert.False(after.IsTexture(texture.Handle));
    }

    [EachCard]
    [MemberData(nameof(Cards))]
    public void ASmallerPicture_LeavesTheRestOfTheTextureAlone(string name)
    {
        using var surface = NewSurface(cards.On(name).Context, 400, 200);
        void Fill(Color color)
        {
            surface.BeginFrame();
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
        if (cards.On(name).Card is OpenGLCard openGL)
        {
            var before = openGL.Shared();
            DrawOnce(openGL);
            Assert.Equal(before, openGL.Shared());
            Assert.Equal(openGL.Context, openGL.Now);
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
        Assert.False(surface.BeginFrame());
        surface.Present();   // nothing yet, and nothing to do
        Assert.Null(surface.Texture);
    }
}
