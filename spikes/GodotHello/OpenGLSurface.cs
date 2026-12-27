using System.Diagnostics;
using System.Runtime.CompilerServices;
using Godot;
using HultUI.Core.Rendering;
using HultUI.Rendering.Skia;
using SkiaSharp;

namespace GodotHello;

/// <summary>Whose OpenGL context Skia paints in.</summary>
public enum ContextWay
{
    /// <summary>One of our own, which shares its textures with Godot's. Nothing Skia sets is Godot's.</summary>
    Own,

    /// <summary>Godot's, whose state is read before each painted frame and put back after it.</summary>
    Godot,

    /// <summary>Godot's, and nothing is put back: what the checks have to notice.</summary>
    Raw,
}

/// <summary>Skia on Godot's OpenGL: one for the game, and every surface paints with it.</summary>
/// <remarks>
/// With a context of our own there are two arrangements. Where Godot draws on its main thread, as projects are set up,
/// that thread changes to our context for a painted frame and back again. Where Godot draws on a thread of its own
/// (thread model "Separate"), our context stays on the main thread for good, and only fences go between the two. Nobody
/// waits for the other thread: HultUI paints into one texture while Godot still draws a frame with another.
/// </remarks>
internal sealed class OpenGLCard : IDisposable
{
    public static OpenGLCard? Shared { get; private set; }

    /// <summary>Milliseconds the last painted frame spent on changing contexts, or on reading and putting back.</summary>
    public static double LastChangeMs { get; private set; }

    /// <summary>What Skia left different in Godot's context, said once for each kind of thing. Only with --check.</summary>
    public static HashSet<string> Left { get; } = [];
    public static bool CheckState { get; set; }

    private readonly GlSystem _home;     // what our context draws to: nothing of Godot's, whose windows come and go
    private GlSystem? _back;             // what was current when we came: another thing for each of the game's windows
    private readonly nint _context;      // 0 with Godot's own
    private readonly ContextWay _way;
    private readonly bool _apart;
    private Gl.Kept? _kept;
    private int _depth;
    private long _spent;
    private nint _drawn;                 // on two threads: the last frame Godot asked the card for

    public bool Apart => _apart;

    /// <summary>Deletes a texture when Godot has nothing more to ask of it.</summary>
    public void Gone(uint texture)
    {
        if (_apart) RenderingServer.CallOnRenderThread(Callable.From(() => Gl.DeleteTexture(texture)));
        else Gl.DeleteTexture(texture);
    }

    public Gl Gl { get; }
    public GRContext Skia { get; }
    public string About { get; }

    /// <summary>The surfaces that paint with it. The last one takes it along.</summary>
    public int Surfaces { get; set; }

    /// <summary>Null where Godot's OpenGL is out of reach. On Godot's main thread.</summary>
    public static OpenGLCard? Get()
    {
        if (Shared is not null) return Shared;
        if (RenderingServer.GetCurrentRenderingMethod() != "gl_compatibility") return null;
        var way = Enum.TryParse<ContextWay>(Main.Arg("way"), ignoreCase: true, out var asked) ? asked : ContextWay.Own;
        GlSystem? godots = null, home = null;
        nint context = 0;
        Exception? wrong = null;
        // Where Godot's context is current, and where a context to share with has to be.
        OnGodots(() =>
        {
            try
            {
                godots = GlSystem.Current();
                if (godots is null || way != ContextWay.Own) return;
                context = godots.Share(debug: Main.Arg("debug") is not null);
            }
            catch (Exception e) { wrong = e; }
        });
        if (wrong is not null) throw wrong;
        if (godots is null) return null;
        bool apart = !RenderingServer.IsOnRenderThread();
        if (apart && way != ContextWay.Own) return null;
        home = way != ContextWay.Own || (!apart && Main.Arg("window") == "godot") ? godots : godots.Apart();
        return Shared = new OpenGLCard(godots, home, context, way, apart);
    }

    private OpenGLCard(GlSystem godots, GlSystem home, nint context, ContextWay way, bool apart)
    {
        (_home, _context, _way, _apart) = (home, context, way, apart);
        if (apart) home.Use(context);
        Gl = new Gl(godots.Function);
        Begin();
        try
        {
            using var functions = (godots.Es ? GRGlInterface.CreateGles(godots.Function) : GRGlInterface.CreateOpenGl(godots.Function))
                ?? throw new InvalidOperationException("Skia finds no OpenGL here.");
            Skia = GRContext.CreateGl(functions, new GRContextOptions { AvoidStencilBuffers = true })
                ?? throw new InvalidOperationException("Skia has no OpenGL here.");
            About = $"{godots.Name}; {Gl.Text(0x1F02)}; {Gl.Text(0x1F01)}; way {way}{(apart ? ", on two threads" : "")}";
            if (way == ContextWay.Own && Main.Arg("debug") is not null) { Gl.Set(0x92E0, true); Gl.Set(0x8242, true); }   // debug output, as it happens
        }
        finally { End(); }
    }

    private static void OnGodots(Action what)
    {
        if (RenderingServer.IsOnRenderThread()) { what(); return; }
        RenderingServer.CallOnRenderThread(Callable.From(what));
        RenderingServer.ForceSync();
    }

    /// <summary>From here to <see cref="End"/> Skia may work. Once inside another it does nothing.</summary>
    public void Begin()
    {
        if (_depth++ > 0) return;
        long from = Stopwatch.GetTimestamp();
        if (_apart)
        {
            // Godot opens a window on this thread, and tries to have its own context here for that.
            if (!_home.Has(_context)) _home.Use(_context);
            // The frame Godot's thread draws at this moment reads the other texture. This one was in the frame before,
            // which it has asked of the card since: Godot itself waits for its thread before it sends another frame.
            Gl.WaitFor(Interlocked.Exchange(ref _drawn, 0));
        }
        else if (_way == ContextWay.Own)
        {
            // Not before Godot's last frame, which may still read what is painted over now.
            _back = GlSystem.Current();
            nint read = _back is null ? 0 : Gl.Fence();
            _home.Use(_context);
            Gl.WaitFor(read);
        }
        else
        {
            _kept = new Gl.Kept(Gl, CheckState ? 31 : 8);
            Skia?.ResetContext();
        }
        _spent = Stopwatch.GetTimestamp() - from;
    }

    /// <summary>Everything Skia did is Godot's to see.</summary>
    public void End()
    {
        if (_depth == 0 || --_depth > 0) return;
        long from = Stopwatch.GetTimestamp();
        if (_way == ContextWay.Own)
        {
            nint painted = Gl.Fence();
            if (_apart) RenderingServer.CallOnRenderThread(Callable.From(() => Gl.WaitFor(painted)));
            else
            {
                if (_back is { } back)
                {
                    back.Back();
                    Gl.WaitFor(painted);
                }
                else _home.Leave();
            }
        }
        else if (_way == ContextWay.Godot) _kept!.PutBack();
        LastChangeMs = Stopwatch.GetElapsedTime(0, _spent + Stopwatch.GetTimestamp() - from).TotalMilliseconds;
        if (CheckState && _kept is not null)
            foreach (var (was, now) in _kept.Lines().Zip(new Gl.Kept(Gl, 31).Lines()))
                if (was != now) Left.Add($"{was} -> {now}");
    }

    /// <summary>Once in each of Godot's frames, before HultUI's part of it.</summary>
    public void NewFrame()
    {
        if (_apart) RenderingServer.CallOnRenderThread(Callable.From(() =>
        {
            nint old = Interlocked.Exchange(ref _drawn, Gl.Fence());
            if (old != 0) Gl.Forget(old);
        }));
    }

    public void EndAll()
    {
        if (_depth == 0) return;
        _depth = 1;
        End();
    }

    /// <summary>What our context's driver complains of; null without --debug=yes.</summary>
    public List<string>? Messages(bool fault)
    {
        if (_way != ContextWay.Own || Main.Arg("debug") is null) return null;
        Begin();
        if (fault) Gl.Bind(0x1234, 1);
        var said = Gl.Messages();
        if (Gl.Error() is not 0 and var error) said.Add($"error {error:x} from glGetError");
        End();
        return said;
    }

    /// <summary>
    /// Makes Skia's shaders on a thread of its own, on which our context is current for as long as that takes. No other
    /// thread may use this object until it is done.
    /// </summary>
    public Task Prepare()
    {
        if (_apart) _home.Leave();   // off this thread
        var done = new TaskCompletionSource();
        var thread = new Thread(() =>
        {
            try
            {
                _home.Use(_context);
                using (var text = new SkiaTextServices())
                using (var surface = new OpenGLSurface(this, text, shown: false))
                {
                    surface.Resize(ShaderPageSide, ShaderPageSide, 1f);
                    PaintShaderPage((SkiaRenderContext)surface.RenderContext, () => Skia.Flush(submit: true, synchronous: false));
                }
                Skia.Flush(submit: true, synchronous: true);
                _home.Leave();
                done.SetResult();
            }
            catch (Exception e) { done.SetException(e); }
        }) { IsBackground = true, Name = "HultUI shaders", Priority = ThreadPriority.BelowNormal };
        thread.Start();
        return done.Task;
    }

    /// <summary>After <see cref="Prepare"/>, on Godot's main thread.</summary>
    public void Prepared()
    {
        if (_apart) _home.Use(_context);
    }

    // HultUI.Rendering.Skia's page of everything HultUI draws, which only its own surfaces can reach.
    private static readonly Type ShaderPage = typeof(SkiaRenderContext).Assembly.GetType("HultUI.Rendering.Skia.SkiaShaderPage", throwOnError: true)!;
    private static int ShaderPageSide => (int)ShaderPage.GetField("Side")!.GetRawConstantValue()!;
    private static void PaintShaderPage(SkiaRenderContext on, Action flush) => ShaderPage.GetMethod("Paint")!.Invoke(null, [on, flush]);

    public void Dispose()
    {
        Begin();
        Skia.Flush(submit: true, synchronous: true);
        Skia.Dispose();
        _depth = 1;
        End();
        if (_apart) _home.Leave();
        if (_context != 0) _home.Delete(_context);
        Shared = null;
    }
}

/// <summary>
/// HultUI painted by the graphics card into a texture of ours, which Godot shows as it is: no pixel passes through the
/// processor, and none is copied.
/// </summary>
internal sealed class OpenGLSurface : CardSurface
{
    // As in Direct3DSurface: a real surface would live in HultUI.Rendering.Skia.
    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "SetCanvas")]
    private static extern void SetCanvas(SkiaRenderContext context, SKCanvas canvas, int baseSaveCount);
    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "SetPipeline")]
    private static extern void SetPipeline(SkiaRenderContext context, HultUI.Text.TextPipeline pipeline);
    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "SetGpuContext")]
    private static extern void SetGpuContext(SkiaRenderContext context, GRContext gpu);

    private readonly OpenGLCard _card;
    private readonly SkiaTextServices _text;
    private readonly bool _shown;
    private readonly SkiaRenderContext _renderContext = new();
    private SKSurface? _surface;
    private bool _disposed;

    /// <summary>A texture Skia paints into, as OpenGL, Skia and Godot know it.</summary>
    private sealed record Target(uint Texture, GRBackendTexture Backend, SKSurface Surface, Rid Shown);
    private Target[] _targets = [];
    private int _at;

    public OpenGLSurface(OpenGLCard card, SkiaTextServices text, bool shown = true)
    {
        (_card, _text, _shown) = (card, text, shown);
        if (shown) card.Surfaces++;
        SetPipeline(_renderContext, text.Pipeline);
        SetGpuContext(_renderContext, card.Skia);
    }

    public static new OpenGLSurface? Create(SkiaTextServices text) => OpenGLCard.Get() is { } card ? new OpenGLSurface(card, text) : null;

    public override IRenderContext RenderContext => _renderContext;
    public override IMeasureContext MeasureContext => _text.MeasureContext;

    public override void Begin()
    {
        _card.Begin();
        if (_targets.Length < 2) return;
        _at = 1 - _at;
        UseTarget();
    }

    private void UseTarget()
    {
        _surface = _targets[_at].Surface;
        SetCanvas(_renderContext, _surface.Canvas, 1);
        Texture = _targets[_at].Shown;
    }

    public override void End() => _card.EndAll();

    public override void Resize(int widthPx, int heightPx, float scaleFactor)
    {
        // The shader page is painted on another thread, where our context is current already.
        if (_shown) _card.Begin();
        try
        {
            Free();
            PixelWidth = widthPx;
            PixelHeight = heightPx;
            _targets = new Target[_shown && _card.Apart ? 2 : 1];
            for (int i = 0; i < _targets.Length; i++) _targets[i] = Make(widthPx, heightPx);
            UseTarget();
        }
        finally { if (_shown) _card.EndAll(); }
    }

    private Target Make(int width, int height)
    {
        uint texture = _card.Gl.MakeTexture(width, height);
        _card.Skia.ResetContext(GRGlBackendState.TextureBinding);
        var backend = new GRBackendTexture(width, height, false, new GRGlTextureInfo(Gl.Texture2D, texture, Gl.Rgba8));
        var surface = SKSurface.Create(_card.Skia, backend, GRSurfaceOrigin.TopLeft, 1, SKColorType.Rgba8888)
            ?? throw new InvalidOperationException("Skia cannot paint into the texture.");
        surface.Canvas.Clear(SKColors.Transparent);
        return new Target(texture, backend, surface,
            _shown ? RenderingServer.TextureCreateFromNativeHandle(RenderingServer.TextureType.Type2D, Image.Format.Rgba8, texture, width, height, 1) : default);
    }

    public override void Present()
    {
        long start = Stopwatch.GetTimestamp();
        _surface!.Canvas.Flush();
        _card.Skia.Flush(submit: true, synchronous: WaitForPaint);
        LastSubmitMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
    }

    private long _tidied = Stopwatch.GetTimestamp();

    public override void Tidy()
    {
        // Once a second: this one costs a change of context.
        if (Stopwatch.GetElapsedTime(_tidied).TotalSeconds < 1) return;
        _tidied = Stopwatch.GetTimestamp();
        _card.Begin();
        _card.Skia.PurgeUnusedResources(2000);
        _card.EndAll();
    }

    public override string Kept(bool letGo = false)
    {
        _card.Begin();
        if (letGo)
        {
            _card.Skia.Flush(submit: true, synchronous: true);
            _card.Skia.PurgeResources();
        }
        _card.Skia.GetResourceCacheUsage(out int count, out long bytes);
        _card.EndAll();
        return $"Skia keeps {count} things of {bytes / 1e6:0} MB, limit {_card.Skia.GetResourceCacheLimit() / 1e6:0}";
    }

    public override unsafe byte[] ReadPixels(int x, int y, int width, int height)
    {
        var pixels = new byte[width * height * 4];
        _card.Begin();
        try
        {
            fixed (byte* to = pixels)
                if (!_surface!.ReadPixels(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul), (nint)to, width * 4, x, y))
                    throw new InvalidOperationException("Nothing could be read back.");
        }
        finally { _card.EndAll(); }
        return pixels;
    }

    private void Free()
    {
        if (_surface is null) return;
        _card.Skia.Flush(submit: true, synchronous: false);
        foreach (var old in _targets)
        {
            old.Surface.Dispose();
            old.Backend.Dispose();
            // Godot forgets it, and does not delete what it did not make. OpenGL keeps a deleted texture until the card
            // has done all that reads it, but a frame that Godot's own thread has yet to ask for would not find it.
            if (_shown) RenderingServer.FreeRid(old.Shown);
            _card.Gone(old.Texture);
        }
        _targets = [];
        _at = 0;
        _surface = null;
        Texture = default;
    }

    public override void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_shown) _card.Begin();
        Free();
        _renderContext.Dispose();
        if (!_shown) return;
        _card.EndAll();
        if (--_card.Surfaces == 0) _card.Dispose();
    }
}
