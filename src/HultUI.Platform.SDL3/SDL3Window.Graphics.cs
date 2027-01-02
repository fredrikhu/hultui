using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using HultUI.Core.Primitives;
using HultUI.Core.Rendering;
using HultUI.Rendering.Skia;
using SDL;
using static SDL.SDL3;

namespace HultUI.Platform.SDL3;

/// <summary>
/// Losing the graphics and making new ones (docs/THREADING.md, When the graphics driver restarts).
/// The Vulkan half of finding out is <see cref="SdlVulkanHost.IsLost"/>; here is OpenGL's, the events
/// that make a resting window look, and the making of new ones for both.
/// </summary>
public sealed unsafe partial class SDL3Window
{
    /// <summary>The OpenGL context is lost, or a loss is played (<see cref="SimulateGraphicsLoss"/>).
    /// Kept: the driver may say so only once.</summary>
    private bool _glLost;

    /// <summary>Why, for the line on stderr.</summary>
    private string _glLostReason = "";

    /// <summary>In place of a surface while the lost graphics are gone and no new ones could be made.</summary>
    private NoSurface? _noSurface;

    /// <summary>What the surfaces of this window draw text with, whoever owns it: the same before and
    /// after the graphics are made again, since the framework measures with it.</summary>
    private SkiaTextServices? _text;

    /// <inheritdoc />
    public bool GraphicsLost =>
        _glLost || _noSurface is not null
        // Skia can hear of it first, in a wait of its own, and then draws nothing for good.
        || (_vulkanHost is { } host && (host.IsLost || _vulkanSurface?.IsAbandoned == true));

    /// <inheritdoc />
    public bool TryRestoreGraphics()
    {
        if (_window == null || _disposed) return false;
        bool vulkan = _useVulkan;
        if (_noSurface is null)
        {
            Console.Error.WriteLine($"[HultUI] The graphics device was lost "
                + $"({(vulkan ? _vulkanHost?.LossReason ?? "Skia gave its context up" : _glLostReason)}); making new graphics.");
            _noSurface = new NoSurface(_text!.MeasureContext);
            DisposeVulkanRenderer();
            DisposeGLRenderer();
        }
        Exception? failure;
        if (!(vulkan ? TryCreateVulkanRenderer(_text, out failure) : TryCreateGLRenderer(_text, out failure)))
        {
            HultUI.Core.DevTools.StartupTrace.Mark($"no new graphics yet: {failure.Message}");
            return false;
        }
        _noSurface = null;
        ActiveSurface!.Resize(PixelWidth, PixelHeight, DisplayScale);
        HultUI.Core.DevTools.StartupTrace.Mark("new graphics after a loss");
        return true;
    }

    /// <inheritdoc />
    public void SimulateGraphicsLoss()
    {
        if (_vulkanHost is { } host) host.SimulateLoss();
        else if (_glContext != null) LoseGL("simulated");
    }

    /// <summary>The loss at another call than the renderer's submit. For tests.</summary>
    internal void SimulateVulkanLoss(SdlVulkanHost.LossPoint at) => _vulkanHost?.SimulateLoss(at);

    private void LoseGL(string reason)
    {
        if (_glLost) return;
        _glLost = true;
        _glLostReason = reason;
        // From here on Skia makes no GL call: what it would delete is gone with the context, and the
        // last flushes come from the sources that are about to be told.
        _surface?.Abandon();
    }

    /// <summary>Surface before host: the surface holds render targets over the swapchain's images.</summary>
    private void DisposeVulkanRenderer()
    {
        _vulkanSurface?.Dispose();
        _vulkanSurface = null;
        _vulkanHost?.Dispose();
        _vulkanHost = null;
    }

    private void DisposeGLRenderer()
    {
        _surface?.Dispose();
        _surface = null;
        _hdrOutput = null;
        if (_glContext != null) SDL_GL_DestroyContext(_glContext);
        _glContext = null;
        _resetStatus = null;
        _glLost = false;
        _nvidiaGL = false;
        // A new context's swaps do not wait, as a film's do.
        _filmSwapsSet = false;
    }

    private void DisposeDisplayInformation()
    {
        if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22621)) _displayInformation?.Dispose();
        _displayInformation = null;
    }

    // ──── OpenGL: a context that says when it is lost ────

    /// <summary><c>HULTUI_GL_RESET_NOTIFICATION=0</c>: contexts are made without it, as before.</summary>
    private static readonly bool ResetNotificationAllowed =
        Environment.GetEnvironmentVariable("HULTUI_GL_RESET_NOTIFICATION") != "0";

    private static bool s_resetNotificationAsked;

    /// <summary>
    /// Has the contexts made from here on say when the GPU was reset under them, and be lost then
    /// (GL_ARB_robustness, LOSE_CONTEXT_ON_RESET). Without it OpenGL has no way to tell: the context
    /// goes on taking calls and draws nothing, or, with NVIDIA's driver on Windows, the driver shows a
    /// message and ends the process.
    ///
    /// <para>SDL passes its attribute on to WGL and GLX, where the driver has the extension. To EGL
    /// (Wayland, Android) it does not, so there the attribute goes through SDL's callback.</para>
    /// </summary>
    private static void AskForResetNotification(bool ask)
    {
        ask &= ResetNotificationAllowed;
        s_resetNotificationAsked = ask;
        // SDL_GL_CONTEXT_RESET_LOSE_CONTEXT, SDL_GL_CONTEXT_RESET_NO_NOTIFICATION
        SDL_GL_SetAttribute(SDL_GLAttr.SDL_GL_CONTEXT_RESET_NOTIFICATION, ask ? 1 : 0);
        if (ask && !OperatingSystem.IsWindows())
            SDL_EGL_SetAttributeCallbacks(null, null, &EglContextAttributes, 0);
    }

    private const int EglExtensions = 0x3055, EglNone = 0x3038, EglLoseContextOnReset = 0x31BF;

    /// <summary>What SDL adds to the attributes of an EGL context it makes. SDL frees the answer, and
    /// takes null for a failure.</summary>
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int* EglContextAttributes(nint userdata, nint display, nint config)
    {
        var attributes = (int*)SDL_malloc(3 * sizeof(int));
        if (attributes == null) return null;
        int attribute = s_resetNotificationAsked ? EglResetAttribute(display) : 0;
        attributes[0] = attribute != 0 ? attribute : EglNone;
        attributes[1] = EglLoseContextOnReset;
        attributes[2] = EglNone;
        return attributes;
    }

    private static int EglResetAttribute(nint display)
    {
        nint address;
        fixed (byte* name = "eglQueryString"u8) address = SDL_EGL_GetProcAddress(name);
        if (address == 0) return 0;
        var all = ((delegate* unmanaged<nint, int, byte*>)address)(display, EglExtensions);
        string extensions = all == null ? "" : Marshal.PtrToStringUTF8((nint)all) ?? "";
        // EGL_CONTEXT_OPENGL_RESET_NOTIFICATION_STRATEGY_EXT for OpenGL ES, and ..._KHR for OpenGL.
        return OperatingSystem.IsAndroid()
            ? extensions.Contains("EGL_EXT_create_context_robustness", StringComparison.Ordinal) ? 0x3138 : 0
            : extensions.Contains("EGL_KHR_create_context", StringComparison.Ordinal) ? 0x31BD : 0;
    }

    /// <summary><c>glGetGraphicsResetStatus</c> of this window's context, or null where it could only
    /// ever say that nothing happened.</summary>
    private delegate* unmanaged<uint> _resetStatus;

    private const uint GlNumExtensions = 0x821D, GlExtensions = 0x1F03,
        GlResetNotificationStrategy = 0x8256, GlLoseContextOnReset = 0x8252;

    private static delegate* unmanaged<uint> FindResetStatus()
    {
        if (!s_resetNotificationAsked) return null;
        // By the extension list and not by the address: GLX gives one for any name.
        var getIntegerv = (delegate* unmanaged<uint, int*, void>)GetGLProcAddress("glGetIntegerv");
        var getStringi = (delegate* unmanaged<uint, uint, byte*>)GetGLProcAddress("glGetStringi");
        if (getIntegerv == null || getStringi == null) return null;
        int count = 0;
        getIntegerv(GlNumExtensions, &count);
        string suffix = "none";
        for (uint i = 0; i < count && suffix != ""; i++)
        {
            string extension = Utf8OrFallback(getStringi(GlExtensions, i));
            suffix = extension switch
            {
                "GL_KHR_robustness" => OperatingSystem.IsAndroid() ? "KHR" : "",
                "GL_ARB_robustness" => "ARB",
                "GL_EXT_robustness" => "EXT",
                _ => suffix,
            };
            if (suffix == "KHR") break;
        }
        if (suffix == "none") return null;
        int strategy = 0;
        getIntegerv(GlResetNotificationStrategy, &strategy);
        if (strategy != GlLoseContextOnReset) return null;
        return (delegate* unmanaged<uint>)GetGLProcAddress("glGetGraphicsResetStatus" + suffix);
    }

    /// <summary>
    /// Once a frame, after its swap, while the context is current: whether the GPU was reset under it.
    /// After rather than before, so a loss in the middle of the frame, or one long past that this
    /// first frame since is the first to meet, is found by the frame that was lost to it.
    /// </summary>
    private void LookForGLLoss(bool swapped)
    {
        if (_glLost) return;
        if (_resetStatus != null && _resetStatus() is var status and not 0)
            LoseGL($"glGetGraphicsResetStatus: 0x{status:X}");
        // EGL says it here too, with or without robustness. Of other failures nothing is known.
        else if (!swapped && GetError().Contains("EGL_CONTEXT_LOST", StringComparison.Ordinal))
            LoseGL("eglSwapBuffers: EGL_CONTEXT_LOST");
    }

    // ──── A window at rest ────

    /// <summary>
    /// Looks whether the graphics were lost while nothing was drawn. A window at rest draws no frame
    /// that would find out, and after a restart it shows black, or its last picture until something
    /// moves over it; so it looks when the system says something that comes with one: the displays
    /// changed, the window has to be painted again, it came to the front.
    /// </summary>
    private void LookForLoss()
    {
        if (DrawingFrame || GraphicsLost) return;
        if (_vulkanHost is { } host) host.LookForLoss();
        else if (_resetStatus != null)
        {
            MakeCurrent();
            LookForGLLoss(swapped: true);
        }
    }

    private static void LookForLossEverywhere()
    {
        foreach (var window in _registry.Values) window.LookForLoss();
    }

    /// <summary>
    /// Android: SDL found the context lost as the app came back, and made one of its own in its place.
    /// That one goes, and this window makes its own as after any loss.
    /// </summary>
    private void ContextReplacedBySdl()
    {
        if (_surface is null) return;
        var made = SDL_GL_GetCurrentContext();
        if (made != null && made != _glContext) SDL_GL_DestroyContext(made);
        LoseGL("SDL_EVENT_RENDER_DEVICE_RESET");
    }

    /// <summary>Measures text and draws nothing.</summary>
    private sealed class NoSurface(IMeasureContext measure) : IRenderSurface
    {
        public IRenderContext RenderContext =>
            throw new InvalidOperationException("The window's graphics were lost, and there are no new ones yet.");
        public IMeasureContext MeasureContext => measure;
        public void Resize(int widthPx, int heightPx, float scaleFactor) { }
        public bool BeginFrame() => false;
        public void Present() { }
        public void Dispose() { }
    }
}
