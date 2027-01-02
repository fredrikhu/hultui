using HultUI.Core.DevTools;
using HultUI.Core.Rendering;
using SkiaSharp;

namespace HultUI.Rendering.Skia;

/// <summary>
/// Skia drawing through Vulkan, for a window whose swapchain the platform layer owns.
///
/// <para>Phase 1 of <c>docs/design/HDR.md</c>. It exists because HDR needs an HDR-capable
/// swapchain and OpenGL on Windows cannot ask for one; Vulkan can, on Windows and Linux
/// both. It draws 8-bit sRGB, indistinguishable from <see cref="SkiaGLRenderSurface"/>, except
/// while an HDR video is on screen on an HDR display: then scRGB, with the UI's white at the
/// display's SDR white and video carrying its HDR range (<see cref="HdrPictureFollower"/>).</para>
///
/// <para><b>How it differs from the GL surface.</b> A GL frame has no beginning: Skia draws
/// into framebuffer 0 whenever it likes and the platform swaps buffers afterwards. A Vulkan
/// frame has to acquire an image from the swapchain first, and that image is one of several
/// that rotate. So each image gets a render target and surface of its own, kept for as long as
/// the swapchain lives (see <see cref="_kept"/>).</para>
///
/// <para>This assembly knows nothing about Vulkan beyond what SkiaSharp needs, which is
/// handles and integers. <see cref="IVulkanSurfaceHost"/> is the whole of the contract.</para>
/// </summary>
public sealed class SkiaVulkanRenderSurface : IRenderSurface, ISkiaExternalSurface, ISkiaFrameCapture,
    IPictureRangeSurface
{
    private readonly IVulkanSurfaceHost _host;

    /// <summary>Whether an HDR picture is on screen, which the host's swapchain format follows.</summary>
    private readonly HdrPictureFollower _pictures = new();

    /// <summary>The host, when its swapchain follows the pictures on screen.</summary>
    private readonly IVulkanPictureHost? _pictureHost;

    /// <summary>The host rebuilds its swapchain as the next frame begins, for what this one showed:
    /// that frame is owed (<see cref="IPictureRangeSurface.TakeOwedFrame"/>).</summary>
    private bool _frameOwed;
    private readonly GRVkExtensions _extensions;
    private readonly GRVkBackendContext _backend;
    private readonly GRContext _grContext;
    private readonly SkiaRenderContext _renderContext = new();
    private readonly SkiaTextServices _text;
    private readonly bool _ownsText;

    /// <summary>A render target and surface over one swapchain image, and the canvas Skia keeps
    /// for the surface.</summary>
    private sealed class WrappedImage : IDisposable
    {
        private GRBackendRenderTarget? _target;
        public SKSurface Surface { get; private set; } = null!;
        public SKCanvas Canvas { get; private set; } = null!;

        /// <summary>The window size the canvas is clipped to while the target is larger than the
        /// window, or (0, 0); see <see cref="ClipTo"/>.</summary>
        private (int Width, int Height) _clip;

        /// <summary>The canvas's save count with the clip on it (1 with none), handed to the render
        /// context with the canvas so its <c>BeginFrame</c> restores to it and keeps the clip.</summary>
        public int BaseSaveCount { get; private set; } = 1;

        public void Hold(GRBackendRenderTarget target, SKSurface surface)
        {
            _target = target;
            Surface = surface;
            Canvas = surface.Canvas;
            _clip = (0, 0);
            BaseSaveCount = 1;
        }

        /// <summary>
        /// Clips the canvas to the window's top-left <paramref name="width"/> by
        /// <paramref name="height"/> pixels, or unclips it with (0, 0), when that changes. Skia keeps
        /// the clip across frames (the render context's <c>BeginFrame</c> restores the canvas only
        /// down to <see cref="BaseSaveCount"/>: a frame's pushes go, the clip stays), and the frame's
        /// scale is set after this: the clip is in device pixels.
        /// </summary>
        public void ClipTo(int width, int height)
        {
            if (_clip == (width, height)) return;
            Canvas.RestoreToCount(1);
            if (width > 0)
            {
                Canvas.Save();
                Canvas.ResetMatrix();
                Canvas.ClipRect(SKRect.Create(width, height));
            }
            _clip = (width, height);
            BaseSaveCount = Canvas.SaveCount;
        }

        /// <summary>Disposes what it holds; the holder itself can hold again.</summary>
        public void Dispose()
        {
            Surface?.Dispose();
            _target?.Dispose();
            Surface = null!;
            Canvas = null!;
            _target = null;
        }
    }

    /// <summary>
    /// A render target per swapchain image, kept for as long as the swapchain lives.
    ///
    /// <para><b>Kept only because the host puts the layout back.</b> Skia tracks an image's
    /// layout inside the render target, and the host moves the image to PRESENT_SRC_KHR behind
    /// Skia's back on the way to the screen — SkiaSharp 3.119.2 can neither tell Skia so nor ask
    /// it. Kept without anything more, the next time an image came round Skia drew into it from a
    /// layout it no longer had: with three images, the first three frames drew and every frame
    /// after was black (2026-09-25; NVIDIA 610 now draws them right, and only the validation layer
    /// objects). So before any of Skia's work on a kept target's image is submitted, the host
    /// moves the image back to COLOR_ATTACHMENT_OPTIMAL, the layout Skia left it in
    /// (<see cref="IVulkanSurfaceHost.TransitionAcquiredImage"/>; when, see
    /// <see cref="SwapchainTargetUses"/>); and it calls <see cref="DropSwapchainTargets"/> before it
    /// destroys the images, so no target outlives its image
    /// (<see cref="IVulkanSurfaceHost.SetSwapchainReleasing"/>).</para>
    ///
    /// <para><b>Why keep them.</b> Built every frame, the target and surface cost 2,048 bytes of
    /// managed allocation a frame — all of an idle-animating window's, and of Aperture's quiet
    /// frames — and Skia made and destroyed an image view and a framebuffer over the image every
    /// frame. A host that cannot do both gets a target for that frame only, declared in the layout
    /// the frame says, as before (<see cref="_once"/>).</para>
    /// </summary>
    private readonly SwapchainTargets<WrappedImage> _kept = new();

    /// <summary>Whether the host restores an image's layout when asked and says before it
    /// destroys the images; see <see cref="_kept"/>.</summary>
    private readonly bool _keepTargets;

    /// <summary>This frame's wrapped image: one of <see cref="_kept"/>, or <see cref="_once"/>.</summary>
    private WrappedImage? _frame;

    /// <summary>A wrapped image made for one frame, where it cannot be kept; dropped when the
    /// next frame begins.</summary>
    private WrappedImage? _once;

    /// <summary>What <see cref="_once"/> is when there is one: a frame that cannot keep its target
    /// still makes a render target and surface, as every frame did before, but no holder.</summary>
    private readonly WrappedImage _onceHolder = new();

    private bool _disposed;

    /// <summary>
    /// Where the frame is drawn when the swapchain needs values past 1 — see
    /// <see cref="ColorSpaceFor"/>. Plain 0..1 linear sRGB, or sRGB-encoded under a gamma-2.2
    /// compositor (see <see cref="_offscreenEncoded"/>), so a glyph and a fill agree, and
    /// multiplied once on the way to the swapchain.
    /// </summary>
    private SKSurface? _offscreen;
    private SKCanvas? _offscreenCanvas;
    private SKPaint? _blit;

    /// <summary>
    /// The offscreen holds sRGB-encoded values rather than light, and the blit decodes them
    /// with a 2.2 gamma — the host's <see cref="IVulkanSurfaceHost.SdrIsGamma22"/>.
    ///
    /// <para>Not a colour-space tag, because a tag cannot do it. Skia reads every
    /// <see cref="SKColor"/> as piecewise sRGB and converts it into whatever the canvas says
    /// it is, faithfully: a canvas tagged "2.2" gets the piecewise light re-expressed, which
    /// is the thing being got rid of. So the canvas is tagged sRGB, colours land in it
    /// unconverted — as on an 8-bit swapchain, blending included — and the decoding happens
    /// in the blit, where nothing converts behind it.</para>
    /// </summary>
    private bool _offscreenEncoded;
    private int _offscreenWidth, _offscreenHeight;

    /// <summary>The frame size the offscreen's canvas is clipped to while it is larger than the
    /// frame, or (0, 0); see <see cref="OffscreenFor"/>.</summary>
    private (int Width, int Height) _offscreenClip;

    /// <summary>The offscreen canvas's save count with that clip on it (1 with none), handed to
    /// the render context with the canvas; see <see cref="WrappedImage.BaseSaveCount"/>.</summary>
    private int _offscreenBaseSaveCount = 1;

    private int _width;
    private int _height;
    private bool _frameOpen;

    /// <summary>The colour space of the image being drawn into this frame. What decides
    /// whether a video may keep its range: only an scRGB target can carry values past 1.</summary>
    private uint _frameColorSpace;

    private bool? _tracedLinear;
    private SKColorFilter? _frameScale;
    private float _frameScaleFor;
    private bool _frameScaleEncoded;

    public IRenderContext RenderContext => _renderContext;

    /// <summary>Skia found the device lost and gave its context up: it draws nothing any more.</summary>
    internal bool IsAbandoned => !_disposed && _grContext.IsAbandoned;
    public IMeasureContext MeasureContext => _text.MeasureContext;

    /// <param name="host">The window's Vulkan device and swapchain.</param>
    /// <param name="text">A text pipeline to use rather than build. Nothing in it touches
    /// the GPU, so a caller that warmed one on another thread can hand it over, and the
    /// windows of an application share one — the same arrangement
    /// <see cref="SkiaGLRenderSurface"/> has. The caller keeps it and disposes it; the
    /// surface does not. Null builds a fresh one, which the surface disposes with itself.</param>
    public SkiaVulkanRenderSurface(IVulkanSurfaceHost host, SkiaTextServices? text = null)
    {
        ArgumentNullException.ThrowIfNull(host);
        _host = host;

        // The size the swapchain already has. Starting from zero instead made the window's
        // explicit Resize after construction look like a change, and every launch built a
        // second swapchain identical to the first.
        _width = host.WidthPx;
        _height = host.HeightPx;

        // Skia has to be told what is enabled before it will validate anything against the
        // device. Leaving this null lets the context be created and then makes every surface
        // over a perfectly ordinary BGRA swapchain image come back null.
        _extensions = GRVkExtensions.Create(host.GetProcedureAddress,
            host.Instance, host.PhysicalDevice,
            host.EnabledInstanceExtensions, host.EnabledDeviceExtensions);

        _backend = new GRVkBackendContext
        {
            VkInstance = host.Instance,
            VkPhysicalDevice = host.PhysicalDevice,
            VkDevice = host.Device,
            VkQueue = host.GraphicsQueue,
            GraphicsQueueIndex = host.GraphicsQueueFamily,
            MaxAPIVersion = host.ApiVersion,
            GetProcedureAddress = host.GetProcedureAddress,
            Extensions = _extensions,
            VkPhysicalDeviceFeatures2 = host.PhysicalDeviceFeatures2,
        };

        _grContext = GRContext.CreateVulkan(_backend)
            ?? throw new InvalidOperationException("Failed to create a Skia Vulkan context");

        _ownsText = text is null;
        _text = text ?? new SkiaTextServices();
        _renderContext.SetPipeline(_text.Pipeline);
        _renderContext.SetGpuContext(_grContext);

        // Offered unconditionally; whether it is taken up is decided per frame by
        // SupportsExternalGL, which is the only thing that knows whether this host can
        // actually share an image with a GL context.
        _renderContext.SetGLSurface(this);

        _keepTargets = host.SetSwapchainReleasing(DropSwapchainTargets);
        _pictureHost = host as IVulkanPictureHost;
    }

    void IPictureRangeSurface.PictureDrawn(PictureRange range) => _pictures.Drawn(range);

    bool IPictureRangeSurface.TakeOwedFrame()
    {
        bool owed = _frameOwed;
        _frameOwed = false;
        return owed;
    }

    // ──── Foreign GL inside the frame: phase 4 of docs/design/HDR.md ────

    private IVulkanInteropHost? Interop => _host as IVulkanInteropHost;

    /// <summary>The images lent out this frame, and to whom, by the GL texture each is imported
    /// as, so that <see cref="ISkiaExternalSurface.WrapFrame"/> knows what it is wrapping — the
    /// <see cref="GpuFrame"/> itself carries GL names, which name nothing a Vulkan renderer can
    /// draw, but each source's image has a texture name of its own.</summary>
    private readonly Dictionary<uint, (VulkanInteropImage Image, object Owner)> _lent = [];

    /// <summary>
    /// The image the canvas draws a source's frames through, made once for the shared image it
    /// was lent and kept while that image lives: by owner (the source), and made again when the
    /// <c>VkImage</c>, the size or what the wrapper declares changes (see
    /// <see cref="ISkiaExternalSurface.WrapFrame"/>). Made every frame, it was a
    /// <see cref="GRBackendTexture"/> (a finalizable object, never disposed) and an
    /// <see cref="SKImage"/> with their handle-table entries: 216 of the 527 bytes a Reel video
    /// frame allocated.
    /// </summary>
    private readonly Dictionary<object, KeptFrame> _keptFrames = new(ReferenceEqualityComparer.Instance);

    /// <summary>Sources that gave their image up, from any thread: their kept images go on the
    /// render thread, when the next frame begins.</summary>
    private readonly System.Collections.Concurrent.ConcurrentQueue<object> _releasedOwners = new();

    /// <summary>A kept wrapper and what it was made for.</summary>
    private readonly record struct KeptFrame(ulong Image, int Width, int Height, bool BottomLeft, bool LinearSpace,
        bool Opaque, SKImage Wrapper);

    /// <summary>
    /// Which sources have been lent their image in the frame now open, and at what size.
    ///
    /// <para>Each source has an image of its own (seam W7), so a video and a web page both draw.
    /// What stays refused is one source asking twice in a frame <b>at another size</b>: Skia
    /// reads the image only when the frame flushes, and resizing it would destroy it under a
    /// draw already recorded against it. The same source at the same size — one video shown by
    /// two elements — renders into its image again, which is harmless.</para>
    /// </summary>
    private readonly Dictionary<object, (int Width, int Height)> _lentThisFrame = new(ReferenceEqualityComparer.Instance);
    private bool _tracedResizeInFrame;

    /// <inheritdoc />
    /// <remarks>
    /// The first read does the work: a hidden GL context, a check that it landed on the same
    /// GPU, a check that the driver will import external memory. False leaves the producer to
    /// its pixel path, which is what a video did on this renderer before phase 4 — slower,
    /// and working.
    /// </remarks>
    public bool SupportsExternalGL => Interop?.TryEnableInterop() ?? false;

    /// <inheritdoc />
    public Func<string, nint> GetProcAddress =>
        Interop?.GlGetProcAddress ?? (_ => 0);

    /// <inheritdoc />
    /// <remarks>
    /// Unlike the GL surface there is no Skia state to protect here: Skia is drawing with
    /// Vulkan and shares nothing with this context. What does need care is <i>order</i> —
    /// Skia reads the image later in the frame, when the canvas flushes, so GL has to be
    /// finished with it by then. That is what <c>FinishExternalFrame</c> is, and it runs even
    /// if the draw threw, because an unordered image is worse than a missed frame.
    /// </remarks>
    public void RunExternalGL(Action draw)
    {
        ArgumentNullException.ThrowIfNull(draw);
        if (Interop is not { } interop) return;
        try
        {
            interop.RunOnGLContext(draw);
        }
        finally
        {
            interop.FinishExternalFrame();
        }
    }

    /// <inheritdoc />
    public bool TryAcquireFrameTarget(object owner, int width, int height, out GpuFrameTarget target)
    {
        ArgumentNullException.ThrowIfNull(owner);
        target = default;
        if (_lentThisFrame.TryGetValue(owner, out var earlier) && earlier != (width, height))
        {
            if (!_tracedResizeInFrame && StartupTrace.Enabled)
                StartupTrace.Mark("video: a GPU source asked for its target twice in one frame at two sizes; the second draws nothing");
            _tracedResizeInFrame = true;
            return false;
        }
        // At another size the host destroys the image and makes a new one: the wrapper over the old
        // one goes first. And one the host could not lend may have gone too.
        if (_keptFrames.TryGetValue(owner, out var kept) && (kept.Width != width || kept.Height != height))
            DropKeptFrame(owner);
        if (Interop?.LendInteropImage(owner, width, height) is not { } image)
        {
            DropKeptFrame(owner);
            return false;
        }

        _lent[image.GlTexture] = (image, owner);
        _lentThisFrame[owner] = (width, height);
        // Linear light only where it can survive. An 8-bit sRGB swapchain has no room above
        // white, and the offscreen that carries the extra range exists only for scRGB — ask a
        // producer for HDR into an SDR target and it comes out clipped rather than bright.
        bool linear = HdrVideoEnabled && _frameColorSpace == VkColorSpaceExtendedSrgbLinear;
        if (linear != _tracedLinear && StartupTrace.Enabled)
        {
            _tracedLinear = linear;
            StartupTrace.Mark($"video target {(linear ? "linear light" : "encoded")} " +
                $"(peak {(_host.DisplayPeakNits > 0f ? $"{_host.DisplayPeakNits:0} nits" : "unknown")})");
        }

        target = new GpuFrameTarget(image.GlFramebuffer, image.GlTexture, image.GlInternalFormat,
            WantsLinearLight: linear,
            PeakNits: linear
                ? HdrVideoLuminance.ProducerPeakNits(_host.DisplayPeakNits, _host.SdrWhiteScale, MatchVideoWhiteToUi)
                : 0f,
            WideGamut: linear && WideGamutEnabled);
        return true;
    }

    /// <inheritdoc />
    public void ReleaseFrameTarget(object owner)
    {
        Interop?.ForgetInteropImage(owner);
        _releasedOwners.Enqueue(owner);
    }

    /// <summary>Disposes the wrapper kept for <paramref name="owner"/>, if any. Render thread.</summary>
    private void DropKeptFrame(object owner)
    {
        if (_keptFrames.Remove(owner, out var kept)) kept.Wrapper.Dispose();
    }

    /// <summary>
    /// Whether the scRGB target is offered to the producer as wide-gamut:
    /// <c>HULTUI_VIDEO_WIDE_GAMUT=0</c> turns it off.
    ///
    /// <para>scRGB carries a colour outside BT.709 as negative channel values, and every step
    /// from the shared image to the swapchain is half-float and keeps them — the offscreen, the
    /// blit, the scaled colour space, and on the gamma-2.2 path the encode and decode, which
    /// preserve the sign for exactly this. Measured with BT.2020 colour bars through mpv: asked
    /// for wide gamut, the green bar arrives as (-0.26, 0.50, -0.04), the BT.2020→709 matrix
    /// exactly; not asked, as (0, 0.41, 0.12), pulled inside BT.709 and shifted toward cyan.
    /// The in-gamut controls come out identical either way.</para>
    /// </summary>
    private static readonly bool WideGamutEnabled =
        Environment.GetEnvironmentVariable("HULTUI_VIDEO_WIDE_GAMUT") != "0";

    /// <summary>
    /// The lent image as something the canvas can draw. The surface keeps it (see
    /// <see cref="_keptFrames"/>): the caller draws it and neither disposes nor holds it.
    ///
    /// <para><b>Kept because the image is always handed back in the layout it declares.</b> Skia
    /// tracks an image's layout and queue family inside the wrapper, which is why the swapchain's
    /// render targets need the host's help (<see cref="_kept"/>). This image needs none: every
    /// frame that draws it lends it first, and the host's acquire barrier
    /// (<see cref="IVulkanInteropHost.FinishExternalFrame"/>) puts it in SHADER_READ_ONLY_OPTIMAL on
    /// the graphics queue before Skia's work on it is submitted — the state declared here — and
    /// Skia only samples it, which moves nothing. The release to GL at the present and the
    /// acquire back happen outside Skia, and end where Skia's belief started. Made again when the
    /// host could have replaced the image (a new size, a failed lend, the source let go: see
    /// <see cref="TryAcquireFrameTarget"/>), and when what is declared here would change.</para>
    ///
    /// <para>The colour space is sRGB rather than the swapchain's. mpv writes ordinary
    /// sRGB-encoded values into the half-float target; saying so is what lets Skia convert
    /// them when the frame is being drawn into a linear offscreen, instead of treating
    /// encoded values as linear light and showing a washed-out picture.</para>
    /// </summary>
    SKImage? ISkiaExternalSurface.WrapFrame(in GpuFrame frame)
    {
        if (!frame.RendererOwned) return null;
        if (!_lent.TryGetValue(frame.TextureId, out var lent)) return null;
        var (image, owner) = lent;

        // Linear when the producer says it wrote light rather than an encoded picture. Get
        // this wrong and Skia applies a transfer that is not there: an HDR frame declared sRGB
        // is decoded a second time and comes out crushed and dark.
        // Into an encoded offscreen, linear light is declared sRGB too so that Skia leaves it
        // alone; FrameColorFilter then encodes it with the 2.2 the blit will undo.
        bool linearSpace = frame.IsLinearLight && !_offscreenEncoded;
        // Opaque for linear light, and not as a detail. Premultiplied colour is defined only
        // up to its alpha, so a premul image whose channels exceed 1 is describing something
        // invalid and Skia is entitled to clamp it — which is exactly what an HDR highlight
        // is. Video is opaque anyway, so saying so costs nothing and keeps the range.
        bool opaque = frame.IsLinearLight;

        if (_keptFrames.TryGetValue(owner, out var kept))
        {
            if (kept.Image == image.Image && kept.Width == frame.Width && kept.Height == frame.Height
                && kept.BottomLeft == frame.BottomLeftOrigin && kept.LinearSpace == linearSpace && kept.Opaque == opaque)
                return kept.Wrapper;
            DropKeptFrame(owner);
        }

        var info = new GRVkImageInfo
        {
            Image = image.Image,
            Alloc = new GRVkAlloc { Memory = image.Memory, Offset = 0, Size = image.MemorySize, Flags = 0 },
            ImageTiling = VkImageTilingOptimal,
            ImageLayout = image.Layout,
            Format = image.Format,
            ImageUsageFlags = image.Usage,
            SampleCount = 1,
            LevelCount = 1,
            CurrentQueueFamily = _host.GraphicsQueueFamily,
            SharingMode = VkSharingModeExclusive,
        };

        // Skia copies what it needs out of the backend texture, so it goes as soon as the image
        // exists. Left to the finalizer, it was one finalizable object per video frame.
        using var texture = new GRBackendTexture(frame.Width, frame.Height, info);
        if (!texture.IsValid) return null;

        var wrapper = SKImage.FromTexture(_grContext, texture,
            frame.BottomLeftOrigin ? GRSurfaceOrigin.BottomLeft : GRSurfaceOrigin.TopLeft,
            SKColorType.RgbaF16, opaque ? SKAlphaType.Opaque : SKAlphaType.Premul,
            linearSpace ? SKColorSpace.CreateSrgbLinear() : SKColorSpace.CreateSrgb());
        if (wrapper is null) return null;
        _keptFrames[owner] = new KeptFrame(image.Image, frame.Width, frame.Height, frame.BottomLeftOrigin,
            linearSpace, opaque, wrapper);
        return wrapper;
    }

    /// <summary>
    /// A new size may mean a new swapchain, and a new swapchain means the wrapped surfaces name
    /// images that no longer exist. They go before the images do, deliberately: destroying a
    /// swapchain while Skia still holds render targets over its images is a use-after-free
    /// that the validation layers catch and a release build does not.
    ///
    /// <para><b>Only when the host rebuilds.</b> A host that calls before its images go
    /// (<see cref="IVulkanSurfaceHost.SetSwapchainReleasing"/>) drops them itself, at the rebuild;
    /// a resize that keeps the swapchain — an over-allocated one, during a drag — keeps them. On an
    /// 8-bit swapchain a kept target is the images' allocated size and serves every size of the
    /// drag; on the half-float one a target made for the old size is replaced when its image next
    /// comes round (the size is part of its key; see <see cref="TargetFor"/>). Dropped here, every
    /// step of a drag paid a synchronous submit and every kept target. A host that cannot say so
    /// gets them dropped first, as before.</para>
    ///
    /// <para>Only a new <i>pixel</i> size. The scale is not a property of the swapchain, and
    /// on Wayland a move between outputs arrives as two calls — the new pixels at the old
    /// scale, then the same pixels at the new one — so keying on the scale too built every
    /// crossing's swapchain twice, a device-wide wait each time.</para>
    /// </summary>
    public void Resize(int widthPx, int heightPx, float scaleFactor)
    {
        if (widthPx == _width && heightPx == _height)
            return;

        _width = widthPx;
        _height = heightPx;
        _sizeRest.Changed(System.Diagnostics.Stopwatch.GetTimestamp());

        if (!_keepTargets) DropWrappedSurfaces();
        if (widthPx > 0 && heightPx > 0) _host.RecreateSwapchain(widthPx, heightPx);
    }

    /// <summary>
    /// Takes the next swapchain image and points the render context at it. Returns false
    /// when there is nothing to draw into — a resize in flight, or a minimised window — and
    /// the caller skips the frame rather than treating it as a failure.
    /// </summary>
    public bool BeginFrame()
    {
        if (_frameOpen) return true;
        while (_releasedOwners.TryDequeue(out var released)) DropKeptFrame(released);
        if (_host.AcquireNextImage() is not { } frame) return false;

        var path = PathFor(frame);
        // Before the target: a new offscreen may wait for the GPU and submit, which is harmless
        // while nothing of this frame is recorded against the swapchain image yet.
        bool throughOffscreen = OffscreenFor(frame, path) is not null;
        var use = SwapchainTargetUses.Choose(_keepTargets, throughOffscreen);
        var target = TargetFor(frame, path, use);
        if (target is null) return false;

        // Straight onto the swapchain, the image has to be in the kept target's layout before
        // any of Skia's work on it is submitted, which may be whenever Skia likes: asked for now,
        // and submitted by the host with Skia's first submit, ahead of Skia's work. Through the
        // offscreen, asked for before the blit (SwapchainTargetUses).
        if (use == SwapchainTargetUse.KeptTransitionAtBegin) _host.TransitionAcquiredImage();
        _transitionBeforeBlit = use == SwapchainTargetUse.KeptTransitionBeforeBlit;

        _frameColorSpace = frame.ColorSpace;
        // With the count its clip to the window left it at, if it has one: the context's BeginFrame
        // restores to that, not to 1, and the clip stays.
        if (throughOffscreen) _renderContext.SetCanvas(_offscreenCanvas!, _offscreenBaseSaveCount);
        else _renderContext.SetCanvas(target.Canvas, target.BaseSaveCount);
        _frameOpen = true;
        _lentThisFrame.Clear();
        _lent.Clear();
        _pictures.BeginFrame();
        return true;
    }

    /// <summary>The kept target is used through the offscreen this frame, and the host's barrier
    /// is still to be submitted, just before the blit; see <see cref="SwapchainTargetUses"/>.</summary>
    private bool _transitionBeforeBlit;

    /// <summary>
    /// Flushes Skia's work, submits it, and hands the image to the presentation engine.
    ///
    /// <para>The submit is not optional here, and that is the part that differs from GL. A
    /// flush only records; presenting an image whose drawing has not been submitted shows
    /// the frame before last, intermittently, in a way that looks like a tearing bug.</para>
    /// </summary>
    public void Present()
    {
        if (!_frameOpen) return;
        long presenting = System.Diagnostics.Stopwatch.GetTimestamp();
        if (_sizeRest.Owed) _sizeRest.Presenting(presenting);
        bool throughOffscreen = _offscreen is not null && _frame is not null;
        if (throughOffscreen) _rest.Presenting(presenting);
        // The frame was drawn at 0..1; this is where it gets the display's SDR white level,
        // once, as an image rather than as a property of every paint. Drawn as a surface rather
        // than through Snapshot: the same draw of the same texture, without a managed SKImage
        // made and disposed every frame.
        if (_offscreen is { } offscreen && _frame is { } target)
        {
            offscreen.Flush();
            if (_capturing) Capture(offscreen);
            // Nothing of Skia's on the swapchain image is recorded before the blit below, so
            // nothing of it can have been submitted before this.
            if (_transitionBeforeBlit) _host.TransitionAcquiredImage();
            target.Canvas.DrawSurface(offscreen, 0, 0, _blit);
        }
        else if (_transitionBeforeBlit)
        {
            _host.TransitionAcquiredImage();
        }
        _transitionBeforeBlit = false;

        _grContext.Flush();
        _grContext.Submit();
        // Straight onto the swapchain, after the submit, so the rest purge reaches what this frame's
        // flush let go (RestPurge).
        if (!throughOffscreen) _rest.Submitted(System.Diagnostics.Stopwatch.GetTimestamp());
        if (_capturing) Capture(null);
        _host.PresentAcquiredImage();
        _frameOpen = false;

        // An HDR picture came on screen or left it: the host rebuilds its swapchain as the next
        // frame begins, if the format changes, and that frame is owed even if nothing else is.
        if (_pictures.EndFrame(HdrVideoEnabled) && _pictureHost?.SetHdrPictureShown(_pictures.Shown) == true)
            _frameOwed = true;

        int disposals = SkiaImageSource.DrawnDisposals;
        bool images = _imagePurge.HasNew(disposals)
            && _imagePurge.IsDue(disposals, System.Diagnostics.Stopwatch.GetTimestamp());
        if (_purgeScratch || images) PurgeScratch(images);
        if (images) _imagePurge.Purged(disposals, System.Diagnostics.Stopwatch.GetTimestamp());
    }

    /// <summary>The next <see cref="Present"/> reads its frame back; see <see cref="PresentCapturing"/>.</summary>
    private bool _capturing;
    private SKImage? _captured;
    private Exception? _captureFailed;

    /// <inheritdoc />
    /// <remarks>
    /// <para>Through the offscreen, the offscreen is read, before the blit: a texture of Skia's own,
    /// whose layouts Skia tracks, holding the frame at 0..1 before any SDR white scale. Straight
    /// onto the swapchain, the host copies the image after Skia's work is submitted and before the
    /// present transition (<see cref="IVulkanSurfaceHost.ReadAcquiredImage"/>): Skia reading it
    /// would leave it in a layout neither the host's present barrier nor a kept target expects.</para>
    /// </remarks>
    public SKImage PresentCapturing()
    {
        _capturing = _frameOpen;
        try { Present(); }
        finally { _capturing = false; }
        var (frame, failed) = (_captured, _captureFailed);
        (_captured, _captureFailed) = (null, null);
        if (failed is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(failed);
        return frame ?? throw new InvalidOperationException("No frame was open to capture.");
    }

    /// <summary>Reads this frame back, once, keeping what failed for <see cref="PresentCapturing"/>
    /// to throw after the present.</summary>
    private void Capture(SKSurface? offscreen)
    {
        _capturing = false;
        try
        {
            if (offscreen is not null)
            {
                _captured = SkiaFrameCapture.Copy(offscreen, _width, _height);
                return;
            }
            int width = _host.WidthPx, height = _host.HeightPx;
            var rgba = new byte[width * height * 4];
            if (!_host.ReadAcquiredImage(rgba))
                throw new NotSupportedException("This Vulkan host cannot read its swapchain image back.");
            _captured = SkiaFrameCapture.FromRgba(rgba, width, height);
        }
        catch (Exception ex)
        {
            _captureFailed = ex;
        }
    }

    /// <summary>An offscreen was let go since the last purge; see <see cref="ReleaseOffscreen"/>.</summary>
    private bool _purgeScratch;

    /// <summary>Whether images drawn here have been disposed since the last purge, and whether
    /// it is time for another; see <see cref="DisposedImagePurge"/>.</summary>
    private readonly DisposedImagePurge _imagePurge = new(SkiaImageSource.DrawnDisposals);

    /// <summary>
    /// Frees the scratch resources nothing uses: the offscreen let go among them, and the
    /// textures of disposed images (<see cref="DisposedImagePurge"/>). Run after a
    /// frame has been submitted rather than when the offscreen goes: what that frame drew with —
    /// an opacity layer's texture, vertex and uniform buffers — is still in flight, so Skia
    /// keeps it for the next frame. The rest of the pool goes and is made again as frames need
    /// it: Skia made 1,324 resources over 28 resizes against 322 before (1,562 purged at the
    /// resize itself). The resize is no slower on a drag or between two sizes; cycling through
    /// four sizes, each of which used to find its old offscreen in the pool, it takes about
    /// 1 ms longer.
    /// </summary>
    /// <param name="afterDisposedImages">Images were disposed: only for the trace. Not waiting
    /// for the GPU, unlike <see cref="ReleaseOffscreen"/>: a texture still in submitted work is
    /// kept and goes at a later purge, and the wait cost a scrolling poster grid up to 12 ms on
    /// the frame that purged, against 0.02 to 0.2 ms without. Eight photos disposed right after
    /// the frame that last drew them were all freed by the first purge anyway: the GPU had
    /// finished that frame by the next one.</param>
    private void PurgeScratch(bool afterDisposedImages = false)
    {
        bool offscreenWent = _purgeScratch;
        _purgeScratch = false;
        long start = StartupTrace.Enabled ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
        _grContext.PurgeUnlockedResources(scratchResourcesOnly: true);
        // The offscreen let go is freed here, and the stencil Skia attached to it is unused from now:
        // a keyed resource, which this purge keeps (SizeRestPurge).
        if (offscreenWent) _sizeRest.Released(System.Diagnostics.Stopwatch.GetTimestamp());
        if (StartupTrace.Enabled)
        {
            // What the scratch test reads: everything Skia still holds, the offscreen in use
            // included, against what a kept offscreen per size would add.
            double ms = System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            _grContext.GetResourceCacheUsage(out int resources, out long bytes);
            StartupTrace.Mark(string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"vulkan scratch purged in {ms:0.00} ms with a {_offscreenWidth}x{_offscreenHeight} offscreen: " +
                $"skia cache {bytes / 1048576.0:0.0} MB in {resources} resources{(afterDisposedImages ? " (images were disposed)" : "")}"));
        }
    }

    /// <summary>When the purge after a size change is owed and the size has rested; see
    /// <see cref="SizeRestPurge"/>.</summary>
    private readonly SizeRestPurge _sizeRest = new();

    /// <summary>How long a window draws nothing before <see cref="PurgeAfterRest"/>:
    /// <see cref="RestPurge.Delay"/>, or less for a probe that sets it before the window is made.</summary>
    internal static TimeSpan RestPurgeDelay { get; set; } = RestPurge.Delay;

    /// <summary>When the purge of what the last frame did not draw with is owed, once the window
    /// rests; see <see cref="RestPurge"/>.</summary>
    private readonly RestPurge _rest = new(RestPurgeDelay);

    /// <summary>When the first of this surface's purges is due, as a
    /// <see cref="System.Diagnostics.Stopwatch"/> timestamp, or <see cref="long.MaxValue"/> with none
    /// owed: the one after the last size change (<see cref="PurgeAfterSizeRest"/>) and the one at
    /// rest (<see cref="PurgeAfterRest"/>). The window's frame loop waits for it.</summary>
    internal long NextPurgeAt => _disposed ? long.MaxValue : Math.Min(_sizeRest.DueAt, _rest.DueAt);

    /// <summary>
    /// Frees what Skia keeps that the last frame did not draw with, once a size change has rested
    /// (<see cref="SizeRestPurge"/>): the stencils of the sizes the window had before, among them.
    /// The window calls it between frames, from its event pump, which Win32's modal size/move loop
    /// never reaches; a frame open, or a purge not yet due, and it does nothing.
    /// </summary>
    /// <param name="now">A <see cref="System.Diagnostics.Stopwatch"/> timestamp.</param>
    /// <returns>Whether it purged.</returns>
    internal bool PurgeAfterSizeRest(long now)
    {
        if (_disposed || _frameOpen || !_sizeRest.TakeDue(now, out long msNotUsed)) return false;
        long start = StartupTrace.Enabled ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
        int resourcesBefore = 0;
        long bytesBefore = 0;
        if (StartupTrace.Enabled) _grContext.GetResourceCacheUsage(out resourcesBefore, out bytesBefore);
        // What was let go with the old targets or before, and not used since (SizeRestPurge.TakeDue).
        // Skia finds the last frame's work finished as it starts, so what that frame drew with is
        // let go now, after the time purged up to, and stays.
        _grContext.PurgeUnusedResources(msNotUsed);
        if (StartupTrace.Enabled)
        {
            double ms = System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            _grContext.GetResourceCacheUsage(out int resources, out long bytes);
            StartupTrace.Mark(string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"vulkan size rest purge in {ms:0.00} ms, unused for {msNotUsed} ms: skia cache " +
                $"{bytesBefore / 1048576.0:0.0} MB in {resourcesBefore} resources -> {bytes / 1048576.0:0.0} MB in {resources}"));
        }
        return true;
    }

    /// <summary>
    /// Frees what Skia keeps that the last frame did not draw with, once the window has drawn
    /// nothing for <see cref="RestPurgeDelay"/> (<see cref="RestPurge"/>): the textures of pictures
    /// off screen, and the spares, upload staging among them. Called as
    /// <see cref="PurgeAfterSizeRest"/> is; a frame open, or a purge not yet due, and it does nothing.
    ///
    /// <para>Vulkan only. On NVIDIA's GL driver the same purge takes Skia's cache down 36 to 45 MB
    /// and the process's GPU memory not at all (DXGI local 82.5 → 80.0 MB, private −2.2 MB): the
    /// driver keeps what Skia gives back.</para>
    /// </summary>
    /// <param name="now">A <see cref="System.Diagnostics.Stopwatch"/> timestamp.</param>
    /// <returns>Whether it purged.</returns>
    internal bool PurgeAfterRest(long now)
    {
        if (_disposed || _frameOpen || !_rest.TakeDue(now, out long msNotUsed)) return false;
        long start = StartupTrace.Enabled ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
        int resourcesBefore = 0;
        long bytesBefore = 0;
        if (StartupTrace.Enabled) _grContext.GetResourceCacheUsage(out resourcesBefore, out bytesBefore);
        // Up to the end of the last frame's submit (RestPurge.TakeDue): Skia finds that frame's work
        // finished as it starts, so what the frame drew with became unused after that time, and stays.
        _grContext.PurgeUnusedResources(msNotUsed);
        // Then the spares, the upload staging among them: unused only from the moment just above.
        _grContext.PurgeUnlockedResources(scratchResourcesOnly: true);
        if (StartupTrace.Enabled)
        {
            double ms = System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            _grContext.GetResourceCacheUsage(out int resources, out long bytes);
            StartupTrace.Mark(string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"vulkan rest purge in {ms:0.00} ms, unused for {msNotUsed} ms: skia cache " +
                $"{bytesBefore / 1048576.0:0.0} MB in {resourcesBefore} resources -> {bytes / 1048576.0:0.0} MB in {resources}"));
        }
        return true;
    }

    /// <summary>
    /// The render target over this frame's image: the one kept for it if it was made for this
    /// image, size and colour space, otherwise a new one, kept when the host allows
    /// (<see cref="_kept"/>) and this frame's only when it does not.
    ///
    /// <para>While a drag keeps an over-allocated 8-bit swapchain, a kept target is made at the
    /// images' allocated size, and kept across the drag's sizes with its canvas clipped to the
    /// window (<see cref="SwapchainTargetUses.TargetSize"/>): the window's size is not part of its
    /// key then. The swapchain shows the images one-to-one from their top-left corner, so what lies
    /// outside the clip is never shown.</para>
    /// </summary>
    private WrappedImage? TargetFor(in VulkanFrameTarget frame, ScRgbFramePath path, SwapchainTargetUse use)
    {
        ReleaseOnce();

        bool keep = use != SwapchainTargetUse.ThisFrameOnly;
        var (width, height) = SwapchainTargetUses.TargetSize(keep, frame.Format, frame.WidthPx, frame.HeightPx,
            frame.AllocatedWidthPx, frame.AllocatedHeightPx);
        var key = new SwapchainTargetKey(frame.Image, width, height, frame.Format,
            frame.Usage, frame.ColorSpace, path,
            path == ScRgbFramePath.ScaledSpace ? _host.SdrWhiteScale : 0f);
        if (!keep || !_kept.TryGet(frame.Index, key, out var target))
        {
            // A kept target is declared in the layout Skia leaves it in, which is where the host's
            // barrier puts the image before any of Skia's work on it runs; one for this frame only,
            // in the layout the image has.
            target = keep ? new WrappedImage() : _onceHolder;
            if (!Wrap(frame, path, keep ? VkImageLayoutColorAttachmentOptimal : frame.Layout, target, width, height))
                return _frame = null;
            if (keep) _kept.Put(frame.Index, key, target);
            else _once = target;
        }
        bool largerThanWindow = width != frame.WidthPx || height != frame.HeightPx;
        target.ClipTo(largerThanWindow ? frame.WidthPx : 0, largerThanWindow ? frame.HeightPx : 0);
        return _frame = target;
    }

    private bool Wrap(in VulkanFrameTarget frame, ScRgbFramePath path, uint layout, WrappedImage into,
        int widthPx, int heightPx)
    {
        var imageInfo = new GRVkImageInfo
        {
            Image = frame.Image,
            // A swapchain image's memory belongs to the presentation engine, so there is no
            // allocation to describe — this is the documented shape for wrapping one.
            Alloc = new GRVkAlloc { Memory = 0, Offset = 0, Size = 0, Flags = 0 },
            ImageTiling = VkImageTilingOptimal,
            // For a target made for this frame only, what the host says the image is in:
            // UNDEFINED, which is true whatever happened to the image between presents, and free,
            // since the whole frame is overwritten. For a kept one, COLOR_ATTACHMENT_OPTIMAL (see
            // TargetFor).
            ImageLayout = layout,
            Format = frame.Format,
            ImageUsageFlags = frame.Usage,
            SampleCount = 1,
            LevelCount = 1,
            CurrentQueueFamily = _host.GraphicsQueueFamily,
            SharingMode = VkSharingModeExclusive,
        };

        var target = new GRBackendRenderTarget(widthPx, heightPx, imageInfo);
        if (!target.IsValid)
        {
            target.Dispose();
            return false;
        }

        // The colour type has to match the swapchain's format or SKSurface.Create quietly
        // returns null — which looks exactly like a driver refusing the render target, and
        // is not that. Most Windows surfaces offer BGRA first.
        // With an encoded offscreen the swapchain is tagged the same as it, so the blit reaches
        // the swapchain unconverted and the shader's own decoding is the only one applied.
        var space = path switch
        {
            ScRgbFramePath.EncodedOffscreen => SKColorSpace.CreateSrgb(),
            ScRgbFramePath.ScaledSpace => ScaledLinear(_host.SdrWhiteScale),
            _ => ColorSpaceFor(frame.ColorSpace),
        };
        var surface = SKSurface.Create(_grContext, target, GRSurfaceOrigin.TopLeft,
            ColorTypeFor(frame.Format), space);
        if (surface is null)
        {
            target.Dispose();
            return false;
        }
        into.Hold(target, surface);
        return true;
    }

    /// <summary>
    /// The host is about to destroy the swapchain's images — a rebuild for any reason, a
    /// minimized window's swapchain, or its own disposal — and calls this first, so no render
    /// target outlives its image. Everything Skia has in flight against them finishes first.
    /// </summary>
    private void DropSwapchainTargets()
    {
        if (_disposed || (_kept.Count == 0 && _once is null)) return;
        _grContext.Flush();
        _grContext.Submit(synchronous: true);
        _kept.Clear();
        ReleaseOnce();
        _frame = null;
        _transitionBeforeBlit = false;
        _frameOpen = false;
        // New images, perhaps of another size (the exact one at a drag's end comes without a
        // resize) or format: the stencils attached to the old targets are unused from here.
        _sizeRest.Released(System.Diagnostics.Stopwatch.GetTimestamp());
    }

    /// <summary>
    /// Whether a video producer is asked for linear light with its range intact — phase 5.
    /// On, and <c>HULTUI_VIDEO_HDR=0</c> turns it off.
    ///
    /// <para>On by default because the alternative is incoherent: a renderer that went to the
    /// trouble of picking an HDR swapchain and then asked the decoder for a tone-mapped SDR
    /// picture has thrown away the only thing the swapchain was for. On a film mastered at
    /// 1000 nits, with mpv told a 1000-nit peak, the shared image reaches 4.926 (1000/203) and
    /// the swapchain 12.5, which is 1000 nits; on a dimmer panel mpv tone-maps to its peak.</para>
    ///
    /// <para>The off switch is for a driver that mishandles it, the same reason
    /// <c>HULTUI_VULKAN_INTEROP=0</c> exists. Nothing else is affected: a producer that does
    /// not understand the request keeps writing encoded pixels and says so through
    /// <see cref="GpuFrame.ReferenceWhiteNits"/>, and this asks only on an scRGB
    /// swapchain. Off, no picture counts as HDR, so the swapchain stays 8-bit
    /// (<see cref="HdrPictureFollower"/>).</para>
    /// </summary>
    internal static readonly bool HdrVideoEnabled =
        Environment.GetEnvironmentVariable("HULTUI_VIDEO_HDR") != "0";

    /// <summary>
    /// <c>HULTUI_VIDEO_WHITE</c>: where a video's reference white is put.
    ///
    /// <para><c>reference</c>, the default, puts it at the luminance it actually names — 203
    /// nits — so the picture is absolutely correct and a 1000-nit highlight is 1000 nits.
    /// The cost is that the UI around it is drawn at the display's SDR white, which on this
    /// machine is 240, so a white transport bar sits 18% brighter than white in the film.</para>
    ///
    /// <para><c>ui</c> instead stretches the video so its white matches the interface's. The
    /// two then agree, and every absolute luminance in the film is wrong by the same factor.
    /// Which of those is better is a judgement about the app, not about the renderer, and the
    /// only way to have that judgement is to look at both.</para>
    /// </summary>
    private static readonly bool MatchVideoWhiteToUi =
        string.Equals(Environment.GetEnvironmentVariable("HULTUI_VIDEO_WHITE"), "ui",
            StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// What a frame of linear light must be multiplied by to land in this canvas.
    ///
    /// <para>The canvas here is the 0..1 offscreen, whose 1.0 becomes
    /// <see cref="IVulkanSurfaceHost.SdrWhiteScale"/> × 80 nits when it is blitted to the
    /// scRGB swapchain. The frame's 1.0 is whatever the producer says. So the factor is the
    /// ratio of the two, and on Wayland it comes out at exactly 1: the white scale there is
    /// 203/80, and libplacebo's reference white is 203, which is the same number arrived at
    /// from the colour-management protocol and from a readback.</para>
    /// </summary>
    SKColorFilter? ISkiaExternalSurface.FrameColorFilter(in GpuFrame frame)
    {
        if (!frame.IsLinearLight) return null;

        float scale = HdrVideoLuminance.FrameScale(frame.ReferenceWhiteNits, _host.SdrWhiteScale,
            MatchVideoWhiteToUi);

        if (!HdrVideoLuminance.NeedsFrameFilter(scale, _offscreenEncoded)) return null;
        if (_frameScale is not null && Math.Abs(scale - _frameScaleFor) < 0.001f
            && _frameScaleEncoded == _offscreenEncoded)
            return _frameScale;

        _frameScale?.Dispose();
        _frameScaleFor = scale;
        _frameScaleEncoded = _offscreenEncoded;
        // A shader, not a colour matrix: the matrix clamps at 1 and an HDR frame is made of
        // the values above it. Alpha is left alone — the video is opaque and scaling it would
        // make the frame translucent in exactly the bright places. The 2.2 encode keeps the
        // sign: a wide-gamut frame holds colours outside BT.709 as negative values, and
        // clamping them at zero here is the gamut mapping WideGamutEnabled exists to avoid.
        using var effect = SKRuntimeEffect.CreateColorFilter(_offscreenEncoded
            ? "uniform half k; half4 main(half4 c) { half3 v = c.rgb * k; return half4(sign(v) * pow(abs(v), half3(1.0 / 2.2)), c.a); }"
            : "uniform half k; half4 main(half4 c) { return half4(c.rgb * k, c.a); }", out _);
        if (effect is null) { _frameScale = null; return null; }

        var uniforms = new SKRuntimeEffectUniforms(effect) { ["k"] = scale };
        _frameScale = effect.ToColorFilter(uniforms);
        return _frameScale;
    }

    /// <summary>
    /// The offscreen to draw into this frame, or null when the swapchain can be drawn on
    /// directly. Needed only when white has to exceed 1, which is scRGB's case and not an
    /// ordinary sRGB swapchain's.
    /// </summary>
    private SKSurface? OffscreenFor(in VulkanFrameTarget frame, ScRgbFramePath path)
    {
        // A 2.2 decode is needed even at a white scale of 1, and only the offscreen can do it.
        // The scaled destination colour space already applied the white scale as the frame was
        // drawn, so an offscreen as well would square it.
        if (path is not (ScRgbFramePath.Offscreen or ScRgbFramePath.EncodedOffscreen))
        {
            ReleaseOffscreen();
            return null;
        }
        bool encoded = path == ScRgbFramePath.EncodedOffscreen;

        // While a drag keeps an over-allocated swapchain, the offscreen is made at the swapchain's
        // size and kept with it: the frame is drawn into its top-left corner and the blit, clipped
        // to the render target (the window's size), carries only that. Remade at every size, each
        // kept step of an 80-step drag paid a new F16 surface (18-26 MB), a synchronous submit to
        // free the old one and a scratch purge: 82 creations against 5 swapchain builds.
        int width = frame.AllocatedWidthPx > 0 ? Math.Max(frame.AllocatedWidthPx, frame.WidthPx) : frame.WidthPx;
        int height = frame.AllocatedWidthPx > 0 ? Math.Max(frame.AllocatedHeightPx, frame.HeightPx) : frame.HeightPx;
        if (_offscreen is null || _offscreenWidth != width || _offscreenHeight != height
            || _offscreenEncoded != encoded)
        {
            ReleaseOffscreen();

            var info = new SKImageInfo(width, height, SKColorType.RgbaF16,
                SKAlphaType.Premul, encoded ? SKColorSpace.CreateSrgb() : SKColorSpace.CreateSrgbLinear());
            _offscreen = SKSurface.Create(_grContext, budgeted: true, info);
            if (_offscreen is null) return null;
            _offscreenCanvas = _offscreen.Canvas;

            _offscreenWidth = width;
            _offscreenHeight = height;
            _offscreenEncoded = encoded;
            _offscreenClip = (0, 0);
            _offscreenBaseSaveCount = 1;
        }

        // Larger than the frame, the canvas is clipped to it, so the drawing culls as it does on an
        // offscreen of the window's size (Skia keeps the clip across frames; the render context's
        // BeginFrame restores the canvas only down to the count with the clip on).
        var clip = width != frame.WidthPx || height != frame.HeightPx ? (frame.WidthPx, frame.HeightPx) : (0, 0);
        if (clip != _offscreenClip)
        {
            _offscreenCanvas!.RestoreToCount(1);
            if (clip != (0, 0))
            {
                _offscreenCanvas.Save();
                _offscreenCanvas.ClipRect(SKRect.Create(clip.Item1, clip.Item2));
            }
            _offscreenClip = clip;
            _offscreenBaseSaveCount = _offscreenCanvas.SaveCount;
        }

        // Apart from the surface, because the white scale changes without the size: a move
        // between two HDR monitors with different SDR white, or the brightness slider. Baked in
        // with the surface, the UI kept the old monitor's brightness while video — which reads
        // the scale every frame — took the new one's.
        float scale = _host.SdrWhiteScale;
        if (_blit is null || _blitScale != scale)
        {
            _blit?.Dispose();
            _blit = null;

            // A shader rather than a colour matrix: the matrix filter clamps to 1, which is the
            // whole thing being worked around. Src rather than SrcOver — the offscreen is the
            // entire frame and there is nothing underneath worth blending with. The decode is on
            // premultiplied colour, which is exact only at alpha 1 — true of a window's frame —
            // and keeps the sign, for the same wide-gamut reason as the video's encode.
            using var effect = SKRuntimeEffect.CreateColorFilter(encoded
                ? "uniform half k; half4 main(half4 c) { return half4(sign(c.rgb) * pow(abs(c.rgb), half3(2.2)) * k, c.a); }"
                : "uniform half k; half4 main(half4 c) { return half4(c.rgb * k, c.a); }", out _);
            if (effect is null) { ReleaseOffscreen(); return null; }

            var uniforms = new SKRuntimeEffectUniforms(effect) { ["k"] = scale };
            _blit = new SKPaint { ColorFilter = effect.ToColorFilter(uniforms), BlendMode = SKBlendMode.Src };
            _blitScale = scale;
        }
        return _offscreen;
    }

    /// <summary>The white scale <see cref="_blit"/> was built with.</summary>
    private float _blitScale;

    /// <summary>
    /// Drops the offscreen and its blit. Called every frame that needs no offscreen, so it
    /// returns at once when there is nothing to drop — and it leaves the video's colour filter
    /// alone: that one is keyed on its own inputs, and disposing it here recompiled its SkSL on
    /// every frame of every video drawn without an offscreen.
    ///
    /// <para><b>The offscreen's texture is freed, not kept.</b> A disposed Skia surface leaves
    /// its texture in the context's scratch pool, for a later surface of exactly its size, and a
    /// resized window never asks for that size again. Every size a resize passed through kept
    /// width × height × 8 bytes of GPU memory until the context's 256 MB budget pushed it out:
    /// 203 MB of them after a 40-step drag. So the next <see cref="Present"/> purges the pool's
    /// unused scratch (<see cref="PurgeScratch"/>). Making the offscreen unbudgeted does not
    /// help: Skia budgets an unbudgeted scratch texture when its last reference goes, if it
    /// fits, and pools it all the same.</para>
    ///
    /// <para>A texture is purgeable only once no submitted work uses it, hence the wait for the
    /// GPU unless the caller has just waited. The wait is on paths that run once per resize or
    /// per change of display, never per frame.</para>
    /// </summary>
    /// <param name="gpuIdle">The caller has just submitted synchronously, so nothing Skia has
    /// in flight uses the offscreen.</param>
    private void ReleaseOffscreen(bool gpuIdle = false)
    {
        if (_offscreen is null && _blit is null) return;
        if (_offscreen is { } offscreen)
        {
            if (!gpuIdle)
            {
                _grContext.Flush();
                _grContext.Submit(synchronous: true);
            }
            offscreen.Dispose();
            _offscreen = null;
            _offscreenCanvas = null;
            _purgeScratch = true;
        }
        _blit?.Dispose();
        _blit = null;
        _blitScale = 0f;
        _offscreenWidth = _offscreenHeight = 0;
        _offscreenEncoded = false;
    }

    /// <summary>Drops a target made for one frame only (<see cref="_once"/>).</summary>
    private void ReleaseOnce()
    {
        if (_once is null) return;
        if (_frame == _once) _frame = null;
        _once.Dispose();
        _once = null;
    }

    /// <summary>
    /// The colour space of the swapchain, told to Skia so that it converts rather than
    /// assumes — phase 2 of <c>docs/design/HDR.md</c>.
    ///
    /// <para>Untagged, Skia writes an <see cref="SKColor"/>'s bytes through untransformed,
    /// which is right only because the destination happens to be sRGB too. Say so, and the
    /// output is identical while every later step — a linear F16 surface, an HDR colour
    /// space — becomes a conversion Skia performs instead of a mismatch nobody notices.</para>
    ///
    /// <para>A null here is not "no colour management": it is Skia's legacy path, where
    /// blending happens in whatever space the bytes are already in.</para>
    ///
    /// <para><b>The SDR white scale is deliberately not here.</b> scRGB fixes 1.0 at 80 nits
    /// while Windows draws SDR white at whatever its brightness slider says, so an scRGB
    /// surface has to emit more than 1 for white — and the obvious place to put that factor,
    /// the destination colour space, does not work. Dividing the primaries by k makes fills
    /// come out at k and leaves glyphs at 1: <c>spikes/HdrInterop --text</c> shows it, and
    /// also shows that Skia converts text and fills identically for a real colour space
    /// (sRGB red into linear Display P3 lands at 0.823 for both). <b>No paint can put a
    /// glyph past 1</b> — not a scaled colour space, not a colour matrix, not an SkSL colour
    /// filter. The scale has to stop being a property of the drawing and become a property
    /// of the finished image: draw at 0..1 offscreen and multiply once on the way to the
    /// swapchain (see <see cref="OffscreenFor"/>), or, with <c>HULTUI_VULKAN_SCALED_SPACE=1</c>,
    /// let a transfer function store k where Skia wanted 1.0 (see <see cref="ScaledLinear"/>).
    /// This method returns only the plain space.</para>
    /// </summary>
    private static SKColorSpace ColorSpaceFor(uint colorSpace) => colorSpace switch
    {
        VkColorSpaceExtendedSrgbLinear => SKColorSpace.CreateSrgbLinear(),
        _ => SKColorSpace.CreateSrgb(),
    };

    /// <summary>
    /// Linear sRGB with the display's SDR white scale folded into its transfer function, so
    /// Skia applies the scale as it writes and nothing has to multiply the frame afterwards.
    ///
    /// <para>A transfer function maps <i>stored</i> to <i>linear</i>. Declaring the destination
    /// as <c>linear = stored / k</c> makes Skia solve for a stored value of <c>k</c> when it
    /// wants linear 1.0 — which is exactly the multiply the offscreen pass existed to do, done
    /// inside the colour pipeline instead of after it. Measured at k=3: a solid colour, a 50%
    /// alpha blend and a gradient midpoint all land at exactly 3x their plain-linear values, so
    /// blending scales with them rather than being scaled afterwards.</para>
    ///
    /// <para>The direction is the easy thing to get backwards, and it is silent when wrong:
    /// <c>a = k</c> divides instead of multiplying, which looks like a dim window rather than
    /// an error.</para>
    /// </summary>
    private static SKColorSpace ScaledLinear(float whiteScale) =>
        SKColorSpace.CreateRgb(
            new SKColorSpaceTransferFn(1f, 1f / whiteScale, 0f, 0f, 0f, 0f, 0f),
            SKColorSpaceXyz.Srgb);

    /// <summary>
    /// <c>HULTUI_VULKAN_SCALED_SPACE=1</c> carries the white scale in the destination colour
    /// space instead of the offscreen pass. <b>Opt-in, and the memory is why.</b>
    ///
    /// <para>It works, and the output is identical: a capture of the presented swapchain differs
    /// from the offscreen path in <b>0 of 5,335,200 channels</b>. It takes the present pass from
    /// 0.40 ms to 0.30, and deletes a full-screen F16 surface, an SkSL colour filter and a blit.
    /// Video is unaffected.</para>
    ///
    /// <para><b>But the memory saving does not appear.</b> Removing the offscreen while keeping a
    /// plain linear space frees about 17 MB across two windows; removing it in favour of this one
    /// frees nothing — 132 MB either way, reproducibly. Skia evidently spends about what the
    /// offscreen cost on a destination space whose transfer function is not one it knows. So the
    /// trade is 0.10 ms a frame for no memory, on a path off Skia's well-trodden one, which is
    /// worth having available and not worth making the default.</para>
    ///
    /// <para>Untested on Linux: KWin reports gamma 2.2 and takes the offscreen path regardless,
    /// but an X11 or non-KDE session would reach this, and nothing there has run it.</para>
    /// </summary>
    private static readonly bool ScaledSpaceEnabled =
        Environment.GetEnvironmentVariable("HULTUI_VULKAN_SCALED_SPACE") == "1";

    /// <summary>How this frame reaches the swapchain. The gamma-2.2 case cannot carry its white
    /// scale in the destination colour space: it re-encodes rather than scaling, and that is not
    /// a gain a transfer function expresses.</summary>
    private ScRgbFramePath PathFor(in VulkanFrameTarget frame) => ScRgbFramePaths.Choose(
        frame.ColorSpace == VkColorSpaceExtendedSrgbLinear, _host.SdrWhiteScale, _host.SdrIsGamma22,
        ScaledSpaceEnabled);

    /// <summary>
    /// The Skia colour type for a <c>VkFormat</c>.
    /// </summary>
    private static SKColorType ColorTypeFor(uint format) => format switch
    {
        VkFormatR8G8B8A8Unorm or VkFormatR8G8B8A8Srgb => SKColorType.Rgba8888,
        VkFormatB8G8R8A8Unorm or VkFormatB8G8R8A8Srgb => SKColorType.Bgra8888,
        VkFormatR16G16B16A16Sfloat => SKColorType.RgbaF16,
        VkFormatA2B10G10R10UnormPack32 => SKColorType.Rgba1010102,
        _ => SKColorType.Bgra8888,
    };

    private void DropWrappedSurfaces()
    {
        if (_kept.Count == 0 && _once is null) return;

        // Everything Skia has in flight against these images has to have finished before the
        // swapchain that owns them is destroyed.
        _grContext.Flush();
        _grContext.Submit(synchronous: true);

        _kept.Clear();
        ReleaseOnce();
        _frame = null;
        _transitionBeforeBlit = false;
        ReleaseOffscreen(gpuIdle: true);
        _frameOpen = false;
        if (!_disposed) _sizeRest.Released(System.Diagnostics.Stopwatch.GetTimestamp());
    }

    /// <summary>The system's low-memory signal: the text caches always, and with
    /// <paramref name="gpu"/> every GPU resource Skia keeps unlocked, as
    /// <see cref="SkiaGLRenderSurface"/> does (docs/design/APP-LIFECYCLE.md).</summary>
    internal void TrimMemory(bool gpu)
    {
        _text.TrimCaches();
        if (gpu && !_disposed && !_frameOpen) _grContext.PurgeUnlockedResources(scratchResourcesOnly: false);
    }

    public void Dispose()
    {
        if (_disposed) return;
        // The host may outlive this surface by a moment, and destroys its swapchain when it goes.
        _host.SetSwapchainReleasing(null);
        DropWrappedSurfaces();
        _disposed = true;
        ReleaseOffscreen();
        _frameScale?.Dispose();
        _frameScale = null;
        foreach (var kept in _keptFrames.Values) kept.Wrapper.Dispose();
        _keptFrames.Clear();
        _renderContext.Dispose();
        _grContext.Dispose();
        _backend.Dispose();
        _extensions.Dispose();
        if (_ownsText) _text.Dispose();
    }

    // The handful of Vulkan enum values this file needs, as literals rather than as a
    // dependency on a Vulkan binding — see the note on IVulkanSurfaceHost.
    private const uint VkImageTilingOptimal = 0;
    private const uint VkSharingModeExclusive = 0;
    private const uint VkImageUsageTransferDst = 0x00000002;
    private const uint VkImageUsageColorAttachment = 0x00000010;
    private const uint VkImageLayoutColorAttachmentOptimal = 2;
    private const uint VkColorSpaceExtendedSrgbLinear = 1000104002;
    private const uint VkFormatR8G8B8A8Unorm = 37;
    private const uint VkFormatR8G8B8A8Srgb = 43;
    private const uint VkFormatB8G8R8A8Unorm = 44;
    private const uint VkFormatB8G8R8A8Srgb = 50;
    private const uint VkFormatA2B10G10R10UnormPack32 = 64;
    private const uint VkFormatR16G16B16A16Sfloat = 97;
}
