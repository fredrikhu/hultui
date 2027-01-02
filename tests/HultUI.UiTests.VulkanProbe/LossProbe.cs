using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using HultUI;
using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Rendering;
using HultUI.Core.Styling;
using HultUI.Media;
using HultUI.Media.Mpv;
using HultUI.Platform.SDL3;
using HultUI.Rendering.Skia;
using HultUI.WebView;
using HultUI.WebView.Cef;
using HultUI.WebView.WebView2;
using SkiaSharp;

/// <summary>
/// <c>--lose-graphics[=submit|acquire|present] [--losses=N]</c>: takes the window's graphics from it N
/// times (1) and checks after each that the window drew itself again, whole, and only as often as it
/// had to. Left to right the window shows
/// <list type="number">
/// <item>a box (red), which is the framework's own drawing;</item>
/// <item>a raster picture (orange), which Skia uploads;</item>
/// <item>an app's own <see cref="IGpuImageSource"/> (green), with a texture it made itself;</item>
/// <item>a <see cref="GpuFrameSink"/> over an app's <see cref="IGpuFrameRenderer"/> that has one frame and
/// no more, as a paused video (magenta);</item>
/// <item>and a second such sink (cyan), which is out of the tree during every loss and back after it.</item>
/// </list>
/// The GPU content is skipped where foreign OpenGL cannot run (a Vulkan device without the extensions),
/// which it says. Runs on any platform; exits 1 when a colour is wrong.
/// </summary>
internal static class LossProbe
{
    /// <summary><c>--real=&lt;seconds&gt;</c>, beside any mode: nothing is played. The probe prints
    /// "probe: ready" and waits that long for the driver to be restarted by somebody else, in the real
    /// frame loop, and then checks as it does after a played loss. At rest, or drawing at the display's
    /// rate with <c>--busy</c>; a video plays, or is paused first with <c>--paused</c>. Exits 6 when
    /// nothing was lost, and 1 when the graphics were lost and never came back.</summary>
    public static int RealSeconds;
    public static bool Busy, Paused;

    /// <summary>Waits for a real loss to come and go. 0 when it did, and otherwise what to exit with.</summary>
    private static int WaitForRealLoss(Application app)
    {
        var sdl = (SDL3Window)app.PrimaryWindow.PlatformWindow;
        var old = sdl.Surface;
        bool lost = false;
        long start = Stopwatch.GetTimestamp();
        Console.WriteLine($"probe: ready {DateTime.Now:HH:mm:ss.fff}");
        // A wake makes a pass of the loop, which asks the driver nothing.
        using var wakes = new Timer(_ => Application.InvokeOnMainThread(() =>
        {
            if (Busy) app.PrimaryWindow.Root?.MarkPaintDirty();
        }), null, 0, Busy ? 8 : 50);
        app.RunUntil(() =>
        {
            if (!lost && (sdl.GraphicsLost || !ReferenceEquals(old, sdl.Surface)))
            {
                lost = true;
                Console.WriteLine($"probe: lost {DateTime.Now:HH:mm:ss.fff}");
            }
            return (lost && !sdl.GraphicsLost) || Stopwatch.GetElapsedTime(start).TotalSeconds > RealSeconds;
        });
        if (!lost) Console.WriteLine("probe: nothing was lost");
        else Console.WriteLine($"probe: {(sdl.GraphicsLost ? "no new graphics yet" : "new graphics")} {DateTime.Now:HH:mm:ss.fff}");
        return !lost ? 6 : sdl.GraphicsLost ? 1 : 0;
    }

    public static int Run(RendererKind renderer, string point, int losses)
    {
        using var app = Foreground.NoActivate(new Application("loss-probe", 500, 200, renderer: renderer));
        var window = app.PrimaryWindow;
        var sdl = (SDL3Window)window.PlatformWindow;
        Console.WriteLine($"probe: {sdl.DescribeGraphics()}");

        using var picture = Solid(new SKColor(0xFF, 0x80, 0x00));
        var own = new OwnSource(0, 1, 0);
        var shown = new StillRenderer(1, 0, 1);
        var away = new StillRenderer(0, 1, 1);
        using var shownSink = new GpuFrameSink(new PixelFrameSink(), shown);
        using var awaySink = new GpuFrameSink(new PixelFrameSink(), away);
        var awayImage = Strip(new Drawn { Source = awaySink });
        var row = Flex.Row().Width(500f).Height(200f).Children(
            Box.New().Width(100f).Height(200f).Background(Color.FromHex("#FF0000")),
            Strip(Image.New(picture)), Strip(new Drawn { Source = own }), Strip(new Drawn { Source = shownSink }), awayImage);
        app.SetRoot(row);
        for (int i = 0; i < 5; i++) app.RunFrame(TimeSpan.FromMilliseconds(16));

        bool gpu = own.Made > 0;
        if (!gpu) Console.WriteLine("probe: no foreign OpenGL here; only the framework's own drawing is checked");
        bool ok = Check(app, "before", gpu);

        if (RealSeconds > 0)
        {
            if (WaitForRealLoss(app) is var exit and not 0) return exit;
            Settle(app);
            ok &= Check(app, "after", gpu);
            Console.WriteLine($"probe: own source told {own.Lost}, shown sink prepared {shown.Prepared} released {shown.Released}, "
                + $"away sink prepared {away.Prepared} released {away.Released}");
            losses = 0;
        }
        for (int loss = 1; loss <= losses; loss++)
        {
            var measured = sdl.Surface.MeasureContext;
            row.RemoveChild(awayImage);
            Settle(app);
            // As if the last loss were long past: one right after another waits before it is mended.
            RestoredAt.SetValue(window, 0L);

            switch (point)
            {
                case "submit": window.SimulateGraphicsLoss(); break;
                case "acquire": sdl.SimulateVulkanLoss(SdlVulkanHost.LossPoint.Acquire); break;
                case "present": sdl.SimulateVulkanLoss(SdlVulkanHost.LossPoint.Present); break;
                default: throw new ArgumentException(point);
            }
            row.Children[0].MarkPaintDirty();
            long start = Stopwatch.GetTimestamp();
            var old = sdl.Surface;
            int frames = Settle(app);
            double ms = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            bool renewed = !ReferenceEquals(old, sdl.Surface);
            bool sameText = ReferenceEquals(measured, sdl.Surface.MeasureContext);
            row.AddChild(awayImage);
            Settle(app);

            ok &= renewed && sameText && !sdl.GraphicsLost;
            ok &= Check(app, $"after {loss}", gpu);
            if (gpu)
            {
                ok &= own.Lost == loss && shown.Prepared == loss + 1 && shown.Released == loss
                    && away.Prepared == loss + 1 && away.Released == loss;
            }
            if (loss <= 2 || loss == losses)
            {
                using var process = Process.GetCurrentProcess();
                Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                    $"probe: loss {loss}: {frames} frames, {ms:0} ms, new surface {renewed}, same text {sameText}, "
                    + $"own source told {own.Lost}, shown sink prepared {shown.Prepared} released {shown.Released}, "
                    + $"away sink prepared {away.Prepared} released {away.Released}, "
                    + $"private {process.PrivateMemorySize64 >> 20} MB, working set {process.WorkingSet64 >> 20} MB"));
            }
        }
        Console.WriteLine($"probe: {(ok ? "recovered" : "FAILED")}");
        return ok ? 0 : 1;
    }

    /// <summary>
    /// <c>--lose-graphics-at-rest --renderer=default</c>: the OpenGL driver is reset under the last frame
    /// before the window comes to rest, one that followed another too closely to ask it. The window has to
    /// find out by itself, in the real loop with nothing to draw. The reset is not over at first, and until
    /// it is the window keeps its old graphics.
    /// </summary>
    public static int RunAtRest()
    {
        using var app = Foreground.NoActivate(new Application("loss-probe-rest", 300, 200));
        var sdl = (SDL3Window)app.PrimaryWindow.PlatformWindow;
        var box = Box.New().Width(300f).Height(200f).Background(Color.FromHex("#FF0000"));
        app.SetRoot(box);
        bool early = false;
        double ms = double.NaN, foundMs = double.NaN;
        _ = Task.Run(async () =>
        {
            await Task.Delay(800);
            Application.InvokeOnMainThread(box.MarkPaintDirty);    // asks
            await Task.Delay(50);
            IRenderSurface? old = null;
            Application.InvokeOnMainThread(() =>
            {
                old = sdl.Surface;
                sdl.SimulateGLReset(asks: 3);
                box.MarkPaintDirty();
            });
            long start = Stopwatch.GetTimestamp();
            await Task.Delay(50);
            early = sdl.GraphicsLost || !ReferenceEquals(old, sdl.Surface);
            while (Stopwatch.GetElapsedTime(start).TotalMilliseconds < 2500)
            {
                await Task.Delay(5);
                if (double.IsNaN(foundMs) && sdl.GraphicsLost) foundMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                if (ReferenceEquals(old, sdl.Surface) || sdl.GraphicsLost) continue;
                ms = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                break;
            }
            Application.InvokeOnMainThread(app.PrimaryWindow.Close);
        });
        app.Run();
        // Asked when it is found, and refused at the first two tries, 100 and 250 ms apart.
        bool ok = !early && foundMs < 600 && ms - foundMs is > 300 and < 1200;
        Console.WriteLine($"probe: found at rest after {foundMs:0} ms{(early ? ", but by the frame itself" : "")}, new graphics after {ms:0} ms");
        Console.WriteLine($"probe: {(ok ? "recovered" : "FAILED")}");
        return ok ? 0 : 1;
    }

    private static readonly FieldInfo RestoredAt =
        typeof(Window).GetField("_graphicsRestoredAt", BindingFlags.Instance | BindingFlags.NonPublic)!;

    private static ImageElement Strip(ImageElement image) => image.Width(100f).Height(200f).ImageFit(ImageFit.Fill);

    private static SkiaImageSource Solid(SKColor color)
    {
        var pixels = new byte[16 * 16 * 4];
        for (int i = 0; i < pixels.Length; i += 4)
            (pixels[i], pixels[i + 1], pixels[i + 2], pixels[i + 3]) = (color.Red, color.Green, color.Blue, 255);
        return SkiaImageSource.FromPixels(pixels, 16, 16, 64, PixelFormat.Rgba8888);
    }

    /// <summary>Runs the loop's passes until one has nothing to draw, as it would by itself, and returns
    /// how many drew.</summary>
    private static int Settle(Application app)
    {
        int frames = 0;
        for (int quiet = 0, passes = 0; quiet < 2 && passes < 2000; passes++)
        {
            if (app.RunFrame(TimeSpan.FromMilliseconds(16))) { frames++; quiet = 0; }
            else if (!app.PrimaryWindow.WaitsForGraphics) quiet++;
            Thread.Sleep(1);
        }
        return frames;
    }

    private static SKBitmap Capture(Application app)
    {
        string path = Path.Combine(Path.GetTempPath(), $"hultui-loss-{Guid.NewGuid():N}.png");
        try
        {
            var saved = app.PrimaryWindow.SaveFrame(path);
            for (int i = 0; i < 500 && !saved.IsCompleted; i++)
            {
                app.RunFrame(TimeSpan.FromMilliseconds(16));
                Thread.Sleep(2);
            }
            saved.GetAwaiter().GetResult();
            return SKBitmap.Decode(path);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static bool Check(Application app, string when, bool gpu)
    {
        using var frame = Capture(app);
        (string Name, SKColor Wanted, bool Gpu)[] strips =
        [
            ("box", new(255, 0, 0), false), ("picture", new(255, 128, 0), false),
            ("own source", new(0, 255, 0), true), ("shown sink", new(255, 0, 255), true),
            ("away sink", new(0, 255, 255), true),
        ];
        bool ok = true;
        for (int i = 0; i < strips.Length; i++)
        {
            if (strips[i].Gpu && !gpu) continue;
            var got = frame.GetPixel(frame.Width * (2 * i + 1) / 10, frame.Height / 2);
            var want = strips[i].Wanted;
            if (Math.Abs(got.Red - want.Red) <= 8 && Math.Abs(got.Green - want.Green) <= 8 && Math.Abs(got.Blue - want.Blue) <= 8)
                continue;
            ok = false;
            Console.WriteLine($"probe: {when}: the {strips[i].Name} is {got}, expected {want}");
        }
        return ok;
    }

    /// <summary>
    /// <c>--lose-graphics-video --clip=&lt;file&gt;</c>: loses the graphics under a video through
    /// MpvBackend, while it plays, while it is paused and where it has ended, and checks that the picture
    /// comes back each time: moving where it played, the same one where it stood. The clip has to move in
    /// every frame, and last ten seconds or more.
    /// </summary>
    public static int RunVideo(RendererKind renderer, string clip)
    {
        if (!MpvBackend.IsAvailable) { Console.WriteLine("probe: no libmpv"); return 4; }
        using var app = Foreground.NoActivate(new Application("loss-probe", 640, 360, renderer: renderer));
        var window = app.PrimaryWindow;
        using var player = new MediaPlayer(new MpvBackend()) { Muted = true };
        app.SetRoot(Flex.Row().Width(640f).Height(360f).Children(VideoElement.New(player).FlexGrow(1)));
        player.Open(MediaSource.FromFile(clip), autoPlay: true);
        Run(app, 1500);
        Console.WriteLine($"probe: {((SDL3Window)window.PlatformWindow).DescribeGraphics()}");
        Console.WriteLine($"probe: {player.State}, {player.VideoSize}, {player.SinkMode}");
        bool ok = true;
        int waited = 0;
        if (RealSeconds > 0)
        {
            if (Paused) player.Pause();
            Run(app, 300);
            ok = Lose(Paused ? "paused" : "playing", Paused ? PlaybackState.Paused : PlaybackState.Playing, still: Paused);
            if (waited != 0) return waited;
            Console.WriteLine($"probe: {(ok ? "recovered" : "FAILED")}");
            return ok ? 0 : 1;
        }

        // Playing.
        ok &= Lose("playing", PlaybackState.Playing, still: false);
        player.Pause();
        Run(app, 300);
        ok &= Lose("paused", PlaybackState.Paused, still: true);
        // And it plays on from there.
        player.Play();
        Run(app, 500);
        ok &= Moves("played on");
        player.Seek(player.Duration!.Value - TimeSpan.FromSeconds(1));
        Run(app, 2500);
        ok &= Lose("ended", player.State, still: true);
        Console.WriteLine($"probe: {(ok ? "recovered" : "FAILED")}");
        return ok ? 0 : 1;

        bool Lose(string when, PlaybackState state, bool still)
        {
            using var before = Capture(app);
            var at = player.Position;
            RestoredAt.SetValue(window, 0L);
            if (RealSeconds == 0) window.SimulateGraphicsLoss();
            else if ((waited = WaitForRealLoss(app)) != 0) return false;
            long start = Stopwatch.GetTimestamp();
            while (RealSeconds == 0 && !window.PlatformWindow.GraphicsLost && Stopwatch.GetElapsedTime(start).TotalSeconds < 2) Run(app, 1);
            double back = double.NaN;
            while (Stopwatch.GetElapsedTime(start).TotalSeconds < 3)
            {
                Run(app, 1);
                using var now = Capture(app);
                if (Shows(now) && !window.PlatformWindow.GraphicsLost)
                {
                    back = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                    break;
                }
            }
            Run(app, 500);
            using var after = Capture(app);
            double difference = Difference(before, after);
            bool good = !double.IsNaN(back) && Shows(after) && player.State == state && player.Error is null
                && (still ? difference < 1 && Math.Abs((player.Position - at).TotalSeconds) < 0.15 : Moves(when));
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"probe: {when}: picture back after {back:0} ms, {player.State} at {at.TotalSeconds:0.0} s then "
                + $"{player.Position.TotalSeconds:0.0} s, differs by {difference:0.0} from before: {(good ? "good" : "BAD")} {player.Error}"));
            return good;
        }

        bool Moves(string when)
        {
            using var one = Capture(app);
            Run(app, 300);
            using var two = Capture(app);
            double difference = Difference(one, two);
            if (difference < 0.5) Console.WriteLine($"probe: {when}: the picture stands still");
            return difference >= 0.5;
        }

        // Neither the window's own white nor mpv's black, over most of it.
        static bool Shows(SKBitmap frame)
        {
            int plain = 0, count = 0;
            for (int y = 5; y < frame.Height; y += 10)
                for (int x = 5; x < frame.Width; x += 10, count++)
                    if (frame.GetPixel(x, y) is { Red: 255, Green: 255, Blue: 255 } or { Red: 0, Green: 0, Blue: 0 }) plain++;
            return plain < count / 2;
        }

        static double Difference(SKBitmap a, SKBitmap b)
        {
            double sum = 0;
            int count = 0;
            for (int y = 2; y < Math.Min(a.Height, b.Height); y += 5)
                for (int x = 2; x < Math.Min(a.Width, b.Width); x += 5, count++)
                {
                    var (p, q) = (a.GetPixel(x, y), b.GetPixel(x, y));
                    sum += Math.Abs(p.Red - q.Red) + Math.Abs(p.Green - q.Green) + Math.Abs(p.Blue - q.Blue);
                }
            return sum / count;
        }
    }

    /// <summary>
    /// <c>--lose-graphics-page</c>: loses the graphics under a page that stands still, and checks that it is
    /// there again and that a change of it still arrives. WebView2 on Windows, CEF on Linux.
    /// </summary>
    public static int RunPage(RendererKind renderer, int losses)
    {
        using var app = Foreground.NoActivate(new Application("loss-probe", 480, 240, renderer: renderer));
        using IWebEngine engine = OperatingSystem.IsWindows() ? new WebView2Engine() : new CefEngine();
        if (!engine.Availability.IsAvailable) { Console.WriteLine("probe: no engine: " + engine.Availability.Reason); return 3; }
        using var page = new WebViewController(engine, OperatingSystem.IsWindows()
            ? new WebViewOptions { UserDataFolder = Path.Combine(Path.GetTempPath(), "hultui-webview2-tests") }
            : new WebViewOptions());
        page.NavigateToString("<body style='margin:0;background:#00FF00'></body>");
        app.SetRoot(Flex.Row().Width(480f).Height(240f).Children(WebViewElement.New(page).FlexGrow(1)));
        bool ok = Becomes("at first", new(0, 255, 0), 20);
        Console.WriteLine($"probe: {((SDL3Window)app.PrimaryWindow.PlatformWindow).DescribeGraphics()}");
        for (int loss = 1; loss <= losses && ok; loss++)
        {
            RestoredAt.SetValue(app.PrimaryWindow, 0L);
            if (RealSeconds == 0) app.PrimaryWindow.SimulateGraphicsLoss();
            else if (WaitForRealLoss(app) is var exit and not 0) return exit;
            Run(app, 100);
            ok = Becomes($"after {loss}, standing still", loss % 2 == 1 ? new(0, 255, 0) : new(255, 0, 255), 5);
            _ = page.ExecuteScriptAsync($"document.body.style.background = '{(loss % 2 == 1 ? "#FF00FF" : "#00FF00")}'");
            ok &= Becomes($"after {loss}, changed", loss % 2 == 1 ? new(255, 0, 255) : new(0, 255, 0), 5);
        }
        Console.WriteLine($"probe: {(ok ? "recovered" : "FAILED")}");
        return ok ? 0 : 1;

        bool Becomes(string when, SKColor want, int seconds)
        {
            long start = Stopwatch.GetTimestamp();
            SKColor got = default;
            while (Stopwatch.GetElapsedTime(start).TotalSeconds < seconds)
            {
                Run(app, 20);
                using var frame = Capture(app);
                got = frame.GetPixel(frame.Width / 2, frame.Height / 2);
                if (Math.Abs(got.Red - want.Red) <= 8 && Math.Abs(got.Green - want.Green) <= 8 && Math.Abs(got.Blue - want.Blue) <= 8)
                {
                    Console.WriteLine($"probe: {when}: good after {Stopwatch.GetElapsedTime(start).TotalMilliseconds:0} ms");
                    return true;
                }
            }
            Console.WriteLine($"probe: {when}: the page is {got}, expected {want}");
            return false;
        }
    }

    /// <summary>The loop's passes for so many milliseconds.</summary>
    private static void Run(Application app, int ms)
    {
        long start = Stopwatch.GetTimestamp();
        do
        {
            app.RunFrame(TimeSpan.FromMilliseconds(16));
            Thread.Sleep(1);
        }
        while (Stopwatch.GetElapsedTime(start).TotalMilliseconds < ms);
    }

    /// <summary>Draws its source before there is a frame, as a video element does: a sink learns from
    /// its first draw which kind of frame it is to make.</summary>
    private sealed class Drawn : ImageElement
    {
        public override void Render(IRenderContext ctx) => ctx.DrawImage(Source!, Layout.AbsoluteContentBox, Fit);
    }

    /// <summary>An app's own GPU source: one texture of its own, cleared to a colour once.</summary>
    private sealed class OwnSource(float r, float g, float b) : IGpuImageSource
    {
        private uint _texture, _framebuffer;
        public int Made, Lost;
        public Size IntrinsicSize => new(32, 32);
        public bool IsLoaded => true;
        public string? AlternateText => null;

        public bool TryRenderFrame(IExternalGLSurface surface, out GpuFrame frame)
        {
            if (_texture == 0)
            {
                Made++;
                surface.RunExternalGL(() =>
                {
                    var gl = new Gl(surface.GetProcAddress);
                    _framebuffer = gl.Target(32, 32, out _texture);
                    gl.Clear(_framebuffer, 32, 32, r, g, b);
                });
            }
            // On a Vulkan surface an app's own texture is nothing it can show: that takes the target the
            // surface lends, which the sink below asks for.
            if (surface is SkiaVulkanRenderSurface)
            {
                GpuFrameTarget lent = default;
                bool have = false;
                surface.RunExternalGL(() =>
                {
                    have = surface.TryAcquireFrameTarget(this, 32, 32, out lent);
                    if (have) new Gl(surface.GetProcAddress).Clear(lent.Framebuffer, 32, 32, r, g, b);
                });
                frame = new GpuFrame(lent.TextureId, 32, 32, true, lent.InternalFormat, RendererOwned: true);
                return have;
            }
            frame = new GpuFrame(_texture, 32, 32, true);
            return true;
        }

        public void GraphicsLost(IExternalGLSurface surface)
        {
            Lost++;
            surface.RunExternalGL(() => new Gl(surface.GetProcAddress).Delete(ref _framebuffer, ref _texture));
        }
    }

    /// <summary>A renderer with one frame to show and nothing new after it, as a paused video.</summary>
    private sealed class StillRenderer(float r, float g, float b) : IGpuFrameRenderer
    {
        private Gl? _gl;
        private bool _drawn;
        public int Prepared, Released;
        public void OnModeDecided(GpuSinkMode mode) { }
        public void PrepareGL(Func<string, nint> getProcAddress)
        {
            Prepared++;
            _gl = new Gl(getProcAddress);
        }
        public bool TryGetFrameSize(out int width, out int height)
        {
            width = height = 32;
            return true;
        }
        public bool RendersBottomUp => true;
        public bool Render(Func<string, nint> getProcAddress, in GpuFrameTarget target, int width, int height)
        {
            if (_drawn) return false;
            _drawn = true;
            _gl!.Clear(target.Framebuffer, width, height, r, g, b);
            return true;
        }
        public void ReleaseGL()
        {
            Released++;
            _gl = null;
            _drawn = false;
        }
    }

    private sealed unsafe class Gl(Func<string, nint> resolve)
    {
        public uint Target(int width, int height, out uint texture)
        {
            uint t = 0, f = 0;
            ((delegate* unmanaged<int, uint*, void>)resolve("glGenTextures"))(1, &t);
            ((delegate* unmanaged<uint, uint, void>)resolve("glBindTexture"))(0x0DE1, t);
            ((delegate* unmanaged<uint, int, int, int, int, int, uint, uint, void*, void>)resolve("glTexImage2D"))(
                0x0DE1, 0, 0x8058, width, height, 0, 0x1908, 0x1401, null);
            var parameter = (delegate* unmanaged<uint, uint, int, void>)resolve("glTexParameteri");
            parameter(0x0DE1, 0x2801, 0x2601);
            parameter(0x0DE1, 0x2800, 0x2601);
            ((delegate* unmanaged<int, uint*, void>)resolve("glGenFramebuffers"))(1, &f);
            ((delegate* unmanaged<uint, uint, void>)resolve("glBindFramebuffer"))(0x8D40, f);
            ((delegate* unmanaged<uint, uint, uint, uint, int, void>)resolve("glFramebufferTexture2D"))(
                0x8D40, 0x8CE0, 0x0DE1, t, 0);
            texture = t;
            return f;
        }

        public void Clear(uint framebuffer, int width, int height, float r, float g, float b)
        {
            ((delegate* unmanaged<uint, uint, void>)resolve("glBindFramebuffer"))(0x8D40, framebuffer);
            ((delegate* unmanaged<int, int, int, int, void>)resolve("glViewport"))(0, 0, width, height);
            ((delegate* unmanaged<uint, void>)resolve("glDisable"))(0x0C11);
            ((delegate* unmanaged<float, float, float, float, void>)resolve("glClearColor"))(r, g, b, 1);
            ((delegate* unmanaged<uint, void>)resolve("glClear"))(0x4000);
        }

        public void Delete(ref uint framebuffer, ref uint texture)
        {
            uint t = texture, f = framebuffer;
            ((delegate* unmanaged<int, uint*, void>)resolve("glDeleteFramebuffers"))(1, &f);
            ((delegate* unmanaged<int, uint*, void>)resolve("glDeleteTextures"))(1, &t);
            texture = framebuffer = 0;
        }
    }
}
