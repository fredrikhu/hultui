using System.Runtime.InteropServices;
using HultUI.Core.Events;
using HultUI.Core.DevTools;
using HultUI.Core.Platform;
using HultUI.Core.Primitives;
using HultUI.Core.Rendering;
using HultUI.Core.Styling;
using HultUI.Rendering.Skia;
using SDL;
using static SDL.SDL3;

namespace HultUI.Platform.SDL3;

public sealed unsafe partial class SDL3Window : IPlatformWindow, IWindowChrome, INativeDragSource, IWin32WindowHandle, ISafeAreaSource,
    IFilmWindow
{
    private static bool _sdlInitialized;
    private WindowsDropTarget? _dropTarget;
    private static readonly Dictionary<SDL_WindowID, SDL3Window> _registry = new();

    // ──── Graphics preload (HULTUI_GL_PRELOAD=1) ────
    // Loading the GL driver — opengl32.dll plus the vendor ICD, and the WGL/GLX
    // extension probe — costs ~130-150 ms on Windows, and SDL does it lazily inside
    // the first SDL_CreateWindow for a window with SDL_WINDOW_OPENGL. Nothing else in
    // start-up needs it, so BeginPreload starts it on a worker and the constructor
    // joins just before it creates the window; whatever the caller does in between
    // (settings, fonts, the first element tree) is time the load no longer costs.
    //
    // This is deliberately opt-in. SDL documents its video functions as main-thread
    // work, and while WGL tolerates the load off-thread, the GLX path touches the
    // Xlib display SDL opened on the main thread. Off by default until it has been
    // exercised on X11 and Wayland.
    private static Task<bool>? _glPreload;
    private static SkiaTextServices? _preloadedText;
    private static bool _preloadStarted;

    private SDL_Window* _window;

    // The preloaded text services, when this window was built without the platform's shared
    // set and took them; disposed with the window. Null otherwise.
    private SkiaTextServices? _ownedText;

    /// <summary>The native handle, for sibling platform services (file dialogs) that
    /// need to parent a dialog to this window.</summary>
    internal SDL_Window* NativeWindow => _window;
    private SDL_GLContextState* _glContext;
    private SkiaGLRenderSurface? _surface;

    /// <summary>The Vulkan path, when the app asked for it or HULTUI_RENDERER=vulkan did (see
    /// <see cref="UseVulkan"/>). At most one of this, <see cref="_surface"/> and
    /// <see cref="_rasterSurface"/> is ever non-null. Phase 1 of docs/design/HDR.md.</summary>
    private SkiaVulkanRenderSurface? _vulkanSurface;
    private SdlVulkanHost? _vulkanHost;

    /// <summary>The software path (<see cref="RendererKind.Software"/>): Skia draws into main
    /// memory and <see cref="SwapBuffers"/> copies the frame into SDL's window surface. When the
    /// app or HULTUI_RENDERER asked for it, or when OpenGL could not start.</summary>
    private SkiaRasterRenderSurface? _rasterSurface;

    /// <summary>
    /// What the app asked for, if anything. Set by <c>Application</c> before its first window
    /// exists; null means nothing was asked and the default stands.
    ///
    /// <para>Process-wide rather than per-window on purpose. Two windows on different backends
    /// is untested and buys nothing: the GL driver preload, the shared text pipeline and the
    /// interop's hidden GL context are all process-level, and a mixed process would pay for
    /// both stacks.</para>
    /// </summary>
    private static RendererKind? _requestedRenderer;

    /// <summary>
    /// <c>HULTUI_RENDERER</c>, when it names something. An override in both directions —
    /// <c>vulkan</c> turns it on for an app that never asked, anything else turns it off for one
    /// that did — because it is how every command in the design docs selects a renderer, and how
    /// a machine where Vulkan misbehaves is got working again without a rebuild.
    /// </summary>
    private static RendererKind? EnvironmentRenderer =>
        RendererSelection.ParseEnvironment(Environment.GetEnvironmentVariable("HULTUI_RENDERER"));

    /// <summary>
    /// Records what the app asked for. Called before the first window is created; a later call
    /// that disagrees is ignored, because a window already exists on a backend that cannot be
    /// changed under it.
    /// </summary>
    internal static void RequestRenderer(RendererKind kind)
    {
        if (!_anyWindowCreated)
        {
            // Nothing is drawing yet, so a second application in the same process — which the
            // framework allows once the first is disposed — may still have its say.
            _requestedRenderer = kind;
            return;
        }

        // A window exists on a backend that cannot be changed under it. Saying so beats
        // returning quietly: an app that asked for Vulkan and got GL would otherwise look like
        // a renderer bug rather than an ordering one.
        if (kind != RendererKind.Default && kind != (_requestedRenderer ?? RendererKind.Default))
            Console.Error.WriteLine(
                $"[HultUI] {kind} was asked for after a window already exists on " +
                $"{_requestedRenderer ?? RendererKind.Default}; the renderer is chosen once per " +
                "process and this request is ignored.");
    }

    internal static bool _anyWindowCreated;   // internal for tests

    /// <summary>What the app asked for about display-colour events; see
    /// <see cref="UseDisplayColorEvents"/>. Process-wide like the renderer, and read when each
    /// window is created.</summary>
    private static bool _requestedDisplayColorEvents;

    /// <summary>Records whether the app wants display-colour events. Called before the first
    /// window, alongside <see cref="RequestRenderer"/>.</summary>
    internal static void RequestDisplayColorEvents(bool enabled) => _requestedDisplayColorEvents = enabled;

    /// <summary>
    /// Gives SDL the app's name, version and id, which its Wayland and X11 backends read when each
    /// window is created (the <c>app_id</c>, and the class of <c>WM_CLASS</c>). Called by
    /// <c>Application.SetAppMetadata</c>; throws once a window exists.
    /// </summary>
    internal static void SetAppMetadata(string name, string? version, string identifier)
    {
        AppMetadata.Validate(name, identifier, _anyWindowCreated);
        var nameBytes = MarshalUtf8(name);
        var versionBytes = version is null ? null : MarshalUtf8(version);
        var identifierBytes = MarshalUtf8(identifier);
        fixed (byte* n = nameBytes)
        fixed (byte* v = versionBytes)
        fixed (byte* i = identifierBytes)
            SDL_SetAppMetadata(n, v, i);
    }

    /// <summary>
    /// Whether a Vulkan window subscribes to WinRT's <c>AdvancedColorInfoChanged</c> (Windows 11
    /// 22H2 and later) instead of polling the display configuration every 100 ms. The event
    /// follows a dragged SDR brightness slider immediately where the poll trails it; it is off
    /// by default because it is hand-rolled COM hooked into the window's message loop, which an
    /// app without HDR content has no use for. <c>HULTUI_DISPLAY_INFORMATION</c> overrides the
    /// app in either direction.
    /// </summary>
    private static bool UseDisplayColorEvents =>
        RendererSelection.ResolveDisplayColorEvents(
            Environment.GetEnvironmentVariable("HULTUI_DISPLAY_INFORMATION"), _requestedDisplayColorEvents);

    /// <summary>What this window was actually created with, latched at construction. Every path
    /// after the window exists asks this rather than the process-wide preference — including
    /// after a fallback, which is the one thing that can change it and only before the window
    /// exists.</summary>
    private bool _useVulkan;

    /// <summary>Whether windows in this process draw through Vulkan. The environment wins over
    /// the app, and the app over the default.</summary>
    internal static bool UseVulkan =>
        RendererSelection.Resolve(EnvironmentRenderer, _requestedRenderer) == RendererKind.Vulkan;

    /// <summary>Whether windows in this process draw on the CPU from the start, rather than only
    /// after OpenGL failed.</summary>
    private static bool UseSoftware =>
        RendererSelection.Resolve(EnvironmentRenderer, _requestedRenderer) == RendererKind.Software;
    private bool _disposed;
    private readonly Dictionary<CursorType, nint> _cursorCache = [];
    private CursorType _currentCursor = CursorType.Default;
    // Native cursors made from CursorImages, by instance. A remote desktop's pointer shapes come
    // and go, so the cache is bounded: past ImageCursorLimit the ones not on screen are destroyed.
    private readonly Dictionary<CursorImage, nint> _imageCursors = new(ReferenceEqualityComparer.Instance);
    private CursorImage? _currentImage;
    private const int ImageCursorLimit = 32;
    private GCHandle _gcHandle;
    private bool _textInputActive;
    private TextInputKind _textInputKind;
    private bool _textInputMultiline;
    private SDL3Clipboard? _clipboard;
    private SDL3FileDialogs? _fileDialogs;
    private SDL3TextInputHost? _textInputHost;

    public bool ResizePending { get; set; }
    public bool ActivatedPending { get; set; }
    public bool DeactivatedPending { get; set; }
    public bool FramePressedPending { get; set; }
    public bool MovedPending { get; set; }
    public bool DisplayChangedPending { get; set; }
    public long LastResizeRenderTick { get; set; }

    /// <summary>Set by the framework while it draws a frame of this window: the event watcher
    /// then leaves a new size pending instead of resizing the surface under the frame.</summary>
    internal bool DrawingFrame { get; set; }

    /// <summary>
    /// Invoked from the event watcher during a Win32 modal resize loop,
    /// when <see cref="SDL_PollEvent"/> is blocked and the main loop cannot
    /// drive frames itself. Implementers are expected to throttle.
    /// </summary>
    public Action? LiveResizeFrame { get; set; }

    public SDL_WindowID WindowId { get; private set; }

    private string _title = "";

    /// <summary>The native title. Kept in a field as well as pushed to SDL so the
    /// getter costs nothing and needs no UTF-8 round trip.</summary>
    public string Title
    {
        get => _title;
        set
        {
            value ??= "";
            if (_title == value) return;
            _title = value;
            if (_window == null) return;
            var bytes = MarshalUtf8(value);
            fixed (byte* ptr = bytes)
                SDL_SetWindowTitle(_window, ptr);
        }
    }

    /// <summary>Framebuffer width in physical pixels.</summary>
    public int PixelWidth { get; private set; }

    /// <summary>Framebuffer height in physical pixels.</summary>
    public int PixelHeight { get; private set; }

    /// <summary>
    /// Content scale (1.0, 1.5, 2.0…): the OS-recommended one times the user's own zoom and
    /// the desktop's text size (<see cref="WindowZoom"/>).
    /// Drives how large the UI appears and how many physical pixels each density-independent
    /// unit maps to. The OS part — not pixel density — is what makes the UI track the
    /// monitor's scaling setting; on Windows pixel density stays 1.0 at every scale.
    /// </summary>
    public float DisplayScale { get; private set; } = 1f;

    /// <inheritdoc />
    /// <remarks>While a film has the display in a mode of its own (<see cref="FilmDisplayRate"/>), that
    /// mode's rate.</remarks>
    public float RefreshRate
    {
        get => s_filmDisplayRate is > 0f and var film ? film : _refreshRate;
        private set => _refreshRate = value;
    }

    private float _refreshRate;
    private static volatile float s_filmDisplayRate;

    /// <summary>
    /// The rate of the display mode a film switched an Android TV to, or null once the film has gone
    /// (HultUI.Platform.Android's activity, docs/design/TV-VIDEO.md §5 and §6). The frame loop paces at
    /// it meanwhile: at the display's peak, 59.94 Hz on a Shield, under a display at 23.976 Hz whose
    /// swaps wait for it, the player's bar fading in queued frames faster than the display took them,
    /// and two stayed queued from then on: each frame reached the screen 110–120 ms after it was
    /// queued, where one queued frame takes 70–90. Set from Android's UI thread, read on HultUI's.
    /// </summary>
    internal static float? FilmDisplayRate
    {
        get => s_filmDisplayRate is > 0f and var rate ? rate : null;
        set => s_filmDisplayRate = value ?? 0f;
    }

    /// <summary>
    /// The display's rate as the platform knows it, over SDL's: on Android the peak of the
    /// display's modes, read by HultUI.Platform.Android's activity. SDL reads the rate the display
    /// happens to run at when the app starts, and an adaptive screen idles low: a Galaxy S25 said
    /// 30 Hz while it runs at up to 120 (spikes/AndroidHello, "On a real phone"), and HultUI paced
    /// its frames at 30. The activity also asks Android for the peak while frames are drawn
    /// (Surface.setFrameRate). Null elsewhere.
    /// </summary>
    internal static float? PlatformRefreshRate { get; set; }

    /// <summary>
    /// How many surface pixels there are to one of the platform's view pixels: 2 on an Android TV
    /// that draws at its panel's 4K under a 1080p UI (HultUI.Platform.Android, docs/design/TV-VIDEO.md
    /// §3), 1 everywhere else. The display scale grows by it, so the layout keeps its DIP size. What
    /// the platform hands over in its view pixels (the mouse, a finger, the insets, the keyboard's
    /// caret rectangle) goes through <see cref="ViewScale"/>, not <see cref="InputScale"/>.
    /// </summary>
    internal static float PlatformSurfaceScale { get; set; } = 1f;

    /// <summary>Layout units per platform view pixel: <see cref="InputScale"/> on a surface the size
    /// of its view, more where the surface is drawn larger (<see cref="PlatformSurfaceScale"/>). On
    /// Android SDL passes on the view's own coordinates for the mouse, and normalises a finger by the
    /// surface's size.</summary>
    private float ViewScale => InputScale * PlatformSurfaceScale;

    /// <inheritdoc />
    /// <remarks>SDL's video driver: one per process, so it is read once (the element asks on
    /// every layout, and the binding allocates a string per call).</remarks>
    public string? WindowSystem => s_videoDriver ??= SDL_GetCurrentVideoDriver();

    private static string? s_videoDriver;

    /// <summary>What the OS asks for on its own, before the user's zoom and the text size.</summary>
    private float _osDisplayScale = 1f;
    private float _userScale = 1f;
    private float _textScale = 1f;

    private float WantedDisplayScale => _osDisplayScale * WindowZoom.Of(_userScale, _textScale) * PlatformSurfaceScale;

    /// <summary>
    /// The user's own zoom, multiplied onto the OS scale. 1.0 is "what the system says";
    /// larger draws everything bigger and fits less on screen, which is the point — an app
    /// that only grew its font would leave every fixed-size row, gutter and icon behind.
    /// Clamped to a range a window is still usable in.
    /// </summary>
    public float UserScale
    {
        get => _userScale;
        set
        {
            float clamped = Math.Clamp(value, MinUserScale, MaxUserScale);
            if (Math.Abs(clamped - _userScale) < 0.0001f) return;
            _userScale = clamped;
            Rescale();
        }
    }

    /// <summary>Bounds on <see cref="UserScale"/>: below the first the chrome stops being
    /// clickable, above the second a normal window holds almost nothing.</summary>
    public const float MinUserScale = WindowZoom.Min;
    public const float MaxUserScale = WindowZoom.Max;

    /// <inheritdoc/>
    /// <remarks>
    /// <para>Always 1 on X11: GNOME writes the text size into <c>Xft.dpi</c>, for every program, and
    /// SDL reads the display's scale from there. Wayland, Windows and Android have the display's
    /// scale alone.</para>
    /// <para>The minimum size (<see cref="SetMinimumSize"/>) follows, so an open window smaller than
    /// its new one grows.</para>
    /// </remarks>
    public float TextScale
    {
        get => _textScale;
        set
        {
            if (WindowSystem == "x11") return;
            if (Math.Abs(value - _textScale) < 0.0001f) return;
            _textScale = value;
            Rescale();
            if (!_shown && !_placed) OpenAtTextSize();
            ApplyMinimumSize();
            // And once more: Windows' title bars follow the text size too, a moment after it says so.
            ApplyMinimumSizeLater();
        }
    }

    private void Rescale()
    {
        float scale = WantedDisplayScale;
        if (scale == DisplayScale) return;
        DisplayScale = scale;
        EventTranslator.InputScale = ViewScale;
        ActiveSurface?.Resize(PixelWidth, PixelHeight, DisplayScale);
        RefreshSafeArea();   // layout units
        // The pixel size did not change, but the layout viewport did: the app relayouts
        // on the same path a real resize takes.
        ResizePending = true;
    }

    /// <summary>The size the window was made with, in layout units before the text size.</summary>
    private readonly (int Width, int Height) _askedSize;

    /// <summary>The app has said where the window goes (<see cref="Placement"/>).</summary>
    private bool _placed;

    /// <summary>
    /// Before the window shows: gives it the size it was made with, as much larger as the text and
    /// no larger than its screen, so that it opens with as much in it as the app asked for. On
    /// Android the window is the screen.
    /// </summary>
    private void OpenAtTextSize()
    {
        if (_window == null || OperatingSystem.IsAndroid() || IsMaximized || IsFullscreen) return;
        float perUnit = _osDisplayScale / PixelDensity * WindowZoom.Of(1f, _textScale);
        var (mostWidth, mostHeight) = LargestSize();
        var live = LiveResizeFrame;   // as in Place: no frame from inside the change
        LiveResizeFrame = null;
        try
        {
            SetClientSize(
                Math.Min(mostWidth, (int)MathF.Round(_askedSize.Width * perUnit)),
                Math.Min(mostHeight, (int)MathF.Round(_askedSize.Height * perUnit)));
            UpdateSize();
            CentreOnRequestedDisplay();
            KeepOnScreen();
        }
        finally { LiveResizeFrame = live; }
    }

    /// <summary>The largest client size that fits the usable part of the window's screen with its
    /// frame, in window coordinates.</summary>
    private (int Width, int Height) LargestSize()
    {
        SDL_Rect area;
        if (!SDL_GetDisplayUsableBounds(SDL_GetDisplayForWindow(_window), &area) || area.w <= 0 || area.h <= 0)
            return (int.MaxValue, int.MaxValue);
        int top, left, bottom, right;
        if (!SDL_GetWindowBordersSize(_window, &top, &left, &bottom, &right)) top = left = bottom = right = 0;
        return (Math.Max(1, area.w - left - right), Math.Max(1, area.h - top - bottom));
    }

    /// <summary>
    /// Sets the client size, in window coordinates.
    ///
    /// <para>Not through SDL on Windows: it works out the outer size with <c>AdjustWindowRectEx</c>,
    /// which assumes the standard caption that a window with the Windows custom frame does not have
    /// (see WindowsCustomFrame.HandleNcCalcSize), so it comes out a caption taller every time. SDL
    /// hears of the size from the window's messages.</para>
    /// </summary>
    private void SetClientSize(int width, int height)
    {
        if (OperatingSystem.IsWindows() && GetWin32Hwnd() is var hwnd && hwnd != 0)
            WindowsPlacement.SetClientSize(hwnd, width, height);
        else
            SDL_SetWindowSize(_window, width, height);
        SDL_SyncWindow(_window);
    }

    /// <summary>Moves a window that grew back inside its screen, where the growth took its right or
    /// bottom edge out of it. Not on Wayland, which says no positions and takes none.</summary>
    private void KeepOnScreen()
    {
        if (IsMaximized || IsFullscreen || WindowSystem == "wayland") return;
        if (OperatingSystem.IsWindows())
        {
            var hwnd = GetWin32Hwnd();
            if (hwnd == 0) return;
            var now = WindowsPlacement.Read(hwnd);
            var inside = now.Inside(WindowsPlacement.WorkAreas());
            if (inside != now) WindowsPlacement.Move(hwnd, inside);
        }
        else
        {
            NoteNormalBounds();
            var b = _normalBounds;
            var now = new WindowPlacement(b.X, b.Y, b.Width, b.Height, false);
            var inside = now.Inside(SdlWorkAreas());
            if (inside == now) return;
            SDL_SetWindowPosition(_window, inside.X, inside.Y);
            SDL_SyncWindow(_window);
            NoteNormalBounds();
        }
    }

    /// <summary>
    /// Physical pixels per SDL window coordinate (pixel_size / window_size).
    /// Only used to translate incoming SDL input coordinates into layout units.
    /// On Windows this is 1.0; on macOS Retina it is the backing-store scale.
    /// </summary>
    public float PixelDensity { get; private set; } = 1f;

    /// <summary>Layout viewport width in density-independent units (<see cref="PixelWidth"/> / <see cref="DisplayScale"/>).</summary>
    public float LayoutWidth => PixelWidth / DisplayScale;

    /// <summary>Layout viewport height in density-independent units (<see cref="PixelHeight"/> / <see cref="DisplayScale"/>).</summary>
    public float LayoutHeight => PixelHeight / DisplayScale;

    /// <summary>
    /// Factor converting SDL window-coordinate input into layout units
    /// (<see cref="PixelDensity"/> / <see cref="DisplayScale"/>). SDL delivers
    /// pointer positions in window coordinates; layout, hit-testing and events
    /// all run in layout units.
    /// </summary>
    public float InputScale => PixelDensity / DisplayScale;

    public IRenderSurface Surface =>
        ActiveSurface ?? throw new InvalidOperationException("Window not initialized");

    /// <summary>
    /// Whichever surface this window was built with, or null before it has one.
    ///
    /// <para>Every path that used to say <c>_surface?.Something()</c> goes through here.
    /// Naming the GL field directly is how the Vulkan window went unresized on every resize
    /// — the calls were there and quietly did nothing, and the window kept presenting a
    /// swapchain of the old size with the rest of it black.</para>
    /// </summary>
    private IRenderSurface? ActiveSurface =>
        (IRenderSurface?)_surface ?? (IRenderSurface?)_vulkanSurface ?? _rasterSurface;
    public bool IsOpen { get; private set; }

    public EventTranslator EventTranslator { get; } = new();

    /// <summary>
    /// Layout-unit input events, forwarded from <see cref="EventTranslator"/>.
    /// The framework Window subscribes here rather than to the translator so
    /// the input path is identical across platform backends.
    /// </summary>
    public event Action<InputEvent>? InputReceived;

    public WindowStyle Style { get; }

    public IClipboard Clipboard => _clipboard ??= new SDL3Clipboard(this);
    public IFileDialogs FileDialogs => _fileDialogs ??= new SDL3FileDialogs(this);

    public ITextInputHost TextInputHost => _textInputHost ??= new SDL3TextInputHost(this);

    /// <summary>
    /// Delegate called by the SDL hit test callback. Receives logical (x, y) and
    /// returns an SDL_HitTestResult value as int.
    /// Set by Window.cs for borderless windows (non-Windows path).
    /// </summary>
    public Func<int, int, int>? HitTestHandler { get; set; }

    private WindowsCustomFrame? _customFrame;

    /// <summary>Fullscreen for a window that kept its OS title bar — the same windowed
    /// fullscreen the custom frame does, for apps that did not ask for custom chrome.</summary>
    private WindowsPlainFullscreen? _plainFullscreen;

    /// <summary>Tells the Vulkan host when Win32's modal size/move loop starts and ends, with
    /// either frame (<see cref="WindowsSizeMoveWatch"/>). Vulkan windows on Windows only.</summary>
    private IDisposable? _sizeMoveWatch;

    /// <summary>Reads a pen from the window's messages, on Windows.</summary>
    private IDisposable? _penWatch;

    /// <summary>
    /// True when this window uses the native Windows custom frame (borderless on
    /// Windows) rather than SDL's borderless + hit-test path. In that mode Windows
    /// drives resize/move through <see cref="IsWindowDragPoint"/> and
    /// <see cref="ResizableEdges"/> instead of <see cref="HitTestHandler"/>.
    /// </summary>
    public bool UsesWindowsNativeFrame => _customFrame is not null;

    /// <summary>Which edges the native frame allows resizing from. Set by Window.cs.</summary>
    public ResizeEdges ResizableEdges { get; set; } = ResizeEdges.All;

    /// <summary>Resize-border grab thickness in density-independent units. Set by Window.cs.</summary>
    public int ResizeBorderDip { get; set; } = 8;

    /// <summary>
    /// Returns true when the given layout-unit point is a window drag region
    /// (and not over an interactive element). Used by the native frame's
    /// <c>WM_NCHITTEST</c> to report the caption area. Set by Window.cs.
    /// </summary>
    public Func<int, int, bool>? IsWindowDragPoint { get; set; }

    /// <summary>
    /// Returns true when the given layout-unit point is over the window's
    /// maximize/restore button. Lets the native frame report <c>HTMAXBUTTON</c>
    /// so Windows 11 shows its Snap Layouts flyout on hover. Set by Window.cs.
    /// </summary>
    public Func<int, int, bool>? IsWindowMaximizePoint { get; set; }

    /// <summary>Returns the maximize/restore button's bounds in layout units
    /// (client-relative), or null when there is none. The Windows custom frame
    /// reports it via WM_GETTITLEBARINFOEX so the shell can anchor the Snap
    /// Layouts flyout to the button. Set by Window.cs.</summary>
    public Func<Rect?>? GetWindowMaximizeButtonBounds { get; set; }

    /// <summary>Called (true) when the pointer enters the maximize button in the
    /// non-client area and (false) when it leaves, so the app can drive the
    /// button's hover highlight itself (Windows won't). Set by Window.cs.</summary>
    public Action<bool>? OnMaximizeButtonHover { get; set; }

    /// <summary>Extends the Windows custom frame's DWM caption region to
    /// <paramref name="px"/> physical pixels so the maximize button sits inside it
    /// (needed for the Snap Layouts flyout when not maximized). No-op off Windows
    /// or when unchanged. Called by Window.Chrome.cs once the button's layout is known.</summary>
    public void SetCaptionHeightPx(int px)
    {
        // The redundant IsWindows() check (implied by _customFrame being non-null)
        // satisfies the platform-compatibility analyzer, as at the other custom
        // frame call sites.
        if (OperatingSystem.IsWindows() && _customFrame is { } frame)
            frame.SetCaptionHeight(px);
    }

    public SDL3Window(string title, int width, int height, WindowStyle style = WindowStyle.Default)
        : this(title, width, height, style, sharedText: null)
    {
    }

    // sharedText: the platform's text services, which its windows share and it disposes. Null
    // gives the window its own: the preloaded set if there is one, which the window then
    // disposes with itself, or one its surface builds and disposes.
    internal SDL3Window(string title, int width, int height, WindowStyle style, SkiaTextServices? sharedText)
    {
        Style = style;
        _askedSize = (width, height);
        EventTranslator.OnInputEvent += evt => InputReceived?.Invoke(evt);
        EnsureSDLInitialized();

        // Set OpenGL attributes for SkiaSharp compatibility
        // Android has EGL and GL ES only. Asked for a desktop core profile, SDL looks for desktop
        // GL and window creation fails ("Could not initialize OpenGL / GLES library"), and the
        // window falls back to the software renderer (spikes/AndroidHello). GL ES 3.0, which the
        // devices of HultUI's minimum (Android 10) have: the render target is GL_RGBA8, which ES 2.0
        // lacks.
        // SkiaGLRenderSurface builds Skia's GLES interface to match.
        if (OperatingSystem.IsAndroid())
        {
            SDL_GL_SetAttribute(SDL_GLAttr.SDL_GL_CONTEXT_MAJOR_VERSION, 3);
            SDL_GL_SetAttribute(SDL_GLAttr.SDL_GL_CONTEXT_MINOR_VERSION, 0);
            SDL_GL_SetAttribute(SDL_GLAttr.SDL_GL_CONTEXT_PROFILE_MASK, (int)SDL_GLProfile.SDL_GL_CONTEXT_PROFILE_ES);
        }
        else
        {
            SDL_GL_SetAttribute(SDL_GLAttr.SDL_GL_CONTEXT_MAJOR_VERSION, 3);
            SDL_GL_SetAttribute(SDL_GLAttr.SDL_GL_CONTEXT_MINOR_VERSION, 3);
            SDL_GL_SetAttribute(SDL_GLAttr.SDL_GL_CONTEXT_PROFILE_MASK, (int)SDL_GLProfile.SDL_GL_CONTEXT_PROFILE_CORE);
        }
        SDL_GL_SetAttribute(SDL_GLAttr.SDL_GL_DOUBLEBUFFER, 1);
        // Skia wants a stencil (SkiaGLRenderSurface tells it 8 bits) and never a depth buffer.
        // Left alone, SDL asks for 16 bits of depth, and NVIDIA hands back 24 packed with the
        // stencil: about 3 bytes a pixel nobody reads, 22 MB for a window at 3818x2032. Depth
        // is a minimum in WGL, GLX and EGL alike, so 0 only widens the formats a driver may
        // pick and cannot fail where 16 succeeded; a driver without a stencil-only format gives
        // depth 24 as before. The [HultUI] gfx: line reports what was granted.
        SDL_GL_SetAttribute(SDL_GLAttr.SDL_GL_DEPTH_SIZE, 0);
        SDL_GL_SetAttribute(SDL_GLAttr.SDL_GL_STENCIL_SIZE, 8);
        SDL_GL_SetAttribute(SDL_GLAttr.SDL_GL_RED_SIZE, 8);
        SDL_GL_SetAttribute(SDL_GLAttr.SDL_GL_GREEN_SIZE, 8);
        SDL_GL_SetAttribute(SDL_GLAttr.SDL_GL_BLUE_SIZE, 8);
        SDL_GL_SetAttribute(SDL_GLAttr.SDL_GL_ALPHA_SIZE, 8);
        // An Android TV that takes HDR10: a half-float framebuffer, which its buffers are tagged sRGB
        // or PQ in as an HDR video comes and goes (AndroidHdrOutput, docs/design/TV-VIDEO.md §4).
        _askedHalfFloat = OperatingSystem.IsAndroid() && PlatformHdrOutput && SkiaVulkanRenderSurface.HdrVideoEnabled;
        if (_askedHalfFloat) AskForHalfFloat(true);

        // Create the window hidden. Its GL back buffer is uninitialized until we
        // render and swap the first frame; if the window were visible before then
        // the OS would composite that garbage (a black/white flash), made worse on
        // Windows by the custom frame's SWP_FRAMECHANGED repaint below. The app
        // loop calls Show() right after the first frame is presented instead.
        // Latched here, not read again: the rest of this constructor and every frame afterwards
        // must agree with the flag the window was actually created with. A process that somehow
        // changed its mind between the two would build a Vulkan surface on a GL window.
        _useVulkan = UseVulkan;
        bool useSoftware = UseSoftware;
        _anyWindowCreated = true;

        // A software window has neither flag: SDL gives it a window surface in main memory.
        var api = _useVulkan ? SDL_WindowFlags.SDL_WINDOW_VULKAN
            : useSoftware ? default
            : SDL_WindowFlags.SDL_WINDOW_OPENGL;
        var flags = api
            | SDL_WindowFlags.SDL_WINDOW_RESIZABLE
            | SDL_WindowFlags.SDL_WINDOW_HIGH_PIXEL_DENSITY
            | SDL_WindowFlags.SDL_WINDOW_HIDDEN;

        // On Windows a borderless window keeps its native frame and hides the
        // title bar via a WndProc subclass (see WindowsCustomFrame) so it still
        // gets the DWM shadow, accent border and Aero Snap. Everywhere else the
        // SDL borderless flag + hit-test path is used.
        bool useWindowsNativeFrame = style == WindowStyle.Borderless && OperatingSystem.IsWindows();
        if (style == WindowStyle.Borderless && !useWindowsNativeFrame)
            flags |= SDL_WindowFlags.SDL_WINDOW_BORDERLESS;

        // Joins the driver load started by BeginPreload, if any. Without a preload
        // this is a no-op and SDL_CreateWindow does the load itself, as before.
        JoinPreload();

        var titleBytes = MarshalUtf8(title);
        _window = CreateNativeWindow(titleBytes, width, height, flags);
        // Without a preload this covers the lazy GL driver load too — SDL does it here.
        StartupTrace.Mark("SDL_CreateWindow");

        // A machine with no usable Vulkan must not take the app down with it. An app that asks
        // for Vulkan is stating a preference — it wants HDR — and the right answer to "this
        // machine cannot" is an SDR window and a line saying so, not a crash on startup.
        //
        // Only for a request the APP made. When HULTUI_RENDERER asked, the failure is the
        // answer: that variable is how the design docs test a renderer, and silently handing
        // back the other one would make every such run a false negative.
        //
        // This catches the machine with no Vulkan driver at all: SDL refuses a Vulkan window
        // when the loader offers no surface extension. A driver that is present but cannot
        // give a device, a swapchain or a Skia context gets this far and is caught below.
        if (_window == null && _useVulkan && RendererSelection.MayFallBack(EnvironmentRenderer))
        {
            Console.Error.WriteLine(
                $"[HultUI] Vulkan window creation failed ({GetError()}); falling back to OpenGL. " +
                "HDR output is not available on this machine.");
            _useVulkan = false;
            flags = (flags & ~SDL_WindowFlags.SDL_WINDOW_VULKAN) | SDL_WindowFlags.SDL_WINDOW_OPENGL;
            _window = CreateNativeWindow(titleBytes, width, height, flags);
            StartupTrace.Mark("SDL_CreateWindow (fell back to GL)");
        }

        // No half-float EGL config (Android makes the EGL surface with the window): 8-bit, SDR only.
        if (_window == null && _askedHalfFloat)
        {
            Console.Error.WriteLine($"[HultUI] No half-float surface ({GetError()}); HDR10 output is off.");
            _askedHalfFloat = false;
            AskForHalfFloat(false);
            _window = CreateNativeWindow(titleBytes, width, height, flags);
        }

        // No OpenGL driver SDL can load. Like Vulkan above, only when the environment did not
        // choose: the window is made again without OpenGL and drawn on the CPU.
        if (_window == null && !_useVulkan && !useSoftware && RendererSelection.MayFallBack(EnvironmentRenderer))
        {
            Console.Error.WriteLine(
                $"[HultUI] OpenGL window creation failed ({GetError()}); falling back to software rendering.");
            useSoftware = true;
            flags &= ~SDL_WindowFlags.SDL_WINDOW_OPENGL;
            _window = CreateNativeWindow(titleBytes, width, height, flags);
            StartupTrace.Mark("SDL_CreateWindow (fell back to software)");
        }

        if (_window == null)
            throw new InvalidOperationException($"SDL_CreateWindow failed: {GetError()}");

        _title = title;

        // Taken once, so that a Vulkan attempt that fails does not lose it to the GL surface
        // built instead. Nothing in it touches the GPU.
        var text = sharedText;
        if (text is null)
            text = _ownedText = TakePreloadedText();
        try
        {
            SettleInitialSize(width, height);

            if (_useVulkan && !TryCreateVulkanRenderer(text, out var vulkanFailure))
            {
                if (!RendererSelection.MayFallBack(EnvironmentRenderer))
                    System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(vulkanFailure).Throw();

                // The common case is a driver with no GPU that can present here — a remote
                // session, a VM, a filtered loader — which SDL cannot see when it creates the
                // window. A window made SDL_WINDOW_VULKAN cannot take a GL context, so it is
                // replaced, and the size is settled again for the new one.
                Console.Error.WriteLine(
                    $"[HultUI] The Vulkan renderer could not start ({vulkanFailure.Message}); " +
                    "falling back to OpenGL. HDR output is not available on this machine.");
                SDL_DestroyWindow(_window);
                _window = null;
                _useVulkan = false;
                flags = (flags & ~SDL_WindowFlags.SDL_WINDOW_VULKAN) | SDL_WindowFlags.SDL_WINDOW_OPENGL;
                _window = CreateNativeWindow(titleBytes, width, height, flags);
                StartupTrace.Mark("SDL_CreateWindow (fell back to GL)");
                if (_window == null)
                    throw new InvalidOperationException($"SDL_CreateWindow failed: {GetError()}");
                PixelWidth = PixelHeight = 0;
                SettleInitialSize(width, height);
            }

            if (!_useVulkan && !useSoftware && !TryCreateGLRenderer(text, out var glFailure))
            {
                if (!RendererSelection.MayFallBack(EnvironmentRenderer))
                    System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(glFailure).Throw();

                // The window opened but OpenGL is too old for Skia, as on Windows without a GPU
                // driver, which offers OpenGL 1.1 in software: a remote desktop session on a
                // server, a VM. SDL's window surface may not be combined with 3D on the same
                // window, so the window is replaced, as for the Vulkan fallback.
                Console.Error.WriteLine(
                    $"[HultUI] The OpenGL renderer could not start ({glFailure.Message}); " +
                    "falling back to software rendering.");
                SDL_DestroyWindow(_window);
                _window = null;
                useSoftware = true;
                flags &= ~SDL_WindowFlags.SDL_WINDOW_OPENGL;
                _window = CreateNativeWindow(titleBytes, width, height, flags);
                StartupTrace.Mark("SDL_CreateWindow (fell back to software)");
                if (_window == null)
                    throw new InvalidOperationException($"SDL_CreateWindow failed: {GetError()}");
                PixelWidth = PixelHeight = 0;
                SettleInitialSize(width, height);
            }

            if (useSoftware)
            {
                // Into the window surface itself when Skia can draw its pixels, which is always on
                // Windows; otherwise into Skia's own memory, copied each frame (PresentSoftware).
                _rasterSurface = WindowSurfaceTarget() is not null
                    ? new SkiaRasterRenderSurface(text, WindowSurfaceTarget)
                    : new SkiaRasterRenderSurface(text);
                StartupTrace.Mark("skia raster surface");
            }
        }
        catch
        {
            // Nothing else knows about the window yet — it is in no registry and has no event
            // watch — so without this a constructor that throws leaks a hidden native window.
            _surface?.Dispose();
            _surface = null;
            _rasterSurface?.Dispose();
            _rasterSurface = null;
            if (_glContext != null) SDL_GL_DestroyContext(_glContext);
            _glContext = null;
            if (_window != null) SDL_DestroyWindow(_window);
            _window = null;
            _ownedText?.Dispose();
            _ownedText = null;
            throw;
        }

        // Tell the surface its size explicitly, once, now that it exists.
        //
        // The GL surface used to get this incidentally: the DIP-to-pixel correction ran after
        // the surface was built, so `UpdateSize` saw a change and passed the size on. Moving
        // that correction earlier left `UpdateSize` with nothing to report — it early-returns
        // when the size has not changed — and the GL surface reached its first frame with no
        // canvas at all ("No canvas set. Call BeginFrame first."). The Vulkan path never
        // depended on it, because its host is constructed with the size. An explicit call
        // beats a side effect that only happened to fire on scaled displays.
        ActiveSurface?.Resize(PixelWidth, PixelHeight, DisplayScale);

        // Text input is enabled on focus (see StartTextInput) — leaving it
        // always on would make the Win32 IMM/TSF consume dead keys and
        // IME-toggle hotkeys even over non-text UI.

        // Register in the static window registry
        WindowId = SDL_GetWindowID(_window);
        _registry[WindowId] = this;
        EventTranslator.Window = _window;

        // Register event watcher for live resize rendering.
        // SDL_AddEventWatch fires even during the modal resize loop
        // where SDL_PollEvent is blocked.
        _gcHandle = GCHandle.Alloc(this);
        SDL_AddEventWatch(&EventWatchCallback, GCHandle.ToIntPtr(_gcHandle));

        // For SDL-borderless windows, register the hit test callback so SDL
        // knows which regions are draggable (title bar) and resizable (edges).
        // The Windows native frame drives this through WM_NCHITTEST instead.
        if (style == WindowStyle.Borderless && !useWindowsNativeFrame)
            SDL_SetWindowHitTest(_window, &HitTestNativeCallback, GCHandle.ToIntPtr(_gcHandle));

        // The redundant IsWindows() check (implied by useWindowsNativeFrame)
        // satisfies the platform-compatibility analyzer at the call site.
        if (useWindowsNativeFrame && OperatingSystem.IsWindows())
            _customFrame = WindowsCustomFrame.Install(this, GetWin32Hwnd());
        else if (OperatingSystem.IsWindows())
            _plainFullscreen = new WindowsPlainFullscreen(GetWin32Hwnd());
        // HultUI's own drop target in place of SDL's, which knows what is dragged only on the
        // drop (see WindowsDropTarget). Not on a thread that cannot host OLE: SDL's stays.
        if (OperatingSystem.IsWindows())
            _dropTarget = WindowsDropTarget.Install(GetWin32Hwnd(), e => InputReceived?.Invoke(e), () => DisplayScale);
        // Win32's modal size/move loop: a drag over-allocates a Vulkan swapchain and its end
        // rebuilds it exact (SdlVulkanHost.FixedExtentOverride), and on either renderer a GPU
        // source's request for a frame is answered from inside the loop (LiveFrameRequests).
        // After the custom frame, so it sees the messages first.
        if (OperatingSystem.IsWindows())
        {
            _sizeMoveWatch = WindowsSizeMoveWatch.Install(GetWin32Hwnd(), OnSizeMoveStarted, OnSizeMoveEnded, OnLiveFrameMessage);
            _penWatch = WindowsPen.Install(GetWin32Hwnd(), EventTranslator.Pens.ReadFromWindows());
        }
        else if (WindowSystem == "x11")
        {
            X11Pen.Install(WindowPointer(SDL_PROP_WINDOW_X11_DISPLAY_POINTER));
            EventTranslator.Pens.TiltUnit = X11Pen.TiltRange;
        }

        // The DIP-to-pixel correction already happened, before the renderer was built. This
        // re-sync stays for a size the system changed after that point; the custom frame leaves
        // the client area as it was (WindowsCustomFrame.Install). It normally finds nothing:
        // `UpdateSize` returns false and no swapchain is rebuilt.
        SDL_SyncWindow(_window);
        UpdateSize();
        NoteNormalBounds();
        _safeArea = ReadSafeArea();
        _keyboardInset = ReadKeyboardInset();

        IsOpen = true;
        StartupTrace.Mark("platform window ready");
    }

    private static SDL_Window* CreateNativeWindow(byte[] titleBytes, int width, int height,
        SDL_WindowFlags flags)
    {
        if (RequestedDisplay() is not { } display)
        {
            fixed (byte* titlePtr = titleBytes)
                return SDL_CreateWindow(titlePtr, width, height, flags);
        }

        // Centred on the display HULTUI_WINDOW_DISPLAY names. Created there, the window has
        // that display's scale from the start; moving it afterwards would hop DPI, which SDL
        // gets wrong on the first move (see WindowsPlacement). An app that restores a saved
        // placement still moves it there afterwards.
        var props = SDL_CreateProperties();
        try
        {
            long position = SDL_WINDOWPOS_CENTERED_DISPLAY(display);
            fixed (byte* titlePtr = titleBytes)
            fixed (byte* titleKey = SDL_PROP_WINDOW_CREATE_TITLE_STRING)
            fixed (byte* xKey = SDL_PROP_WINDOW_CREATE_X_NUMBER)
            fixed (byte* yKey = SDL_PROP_WINDOW_CREATE_Y_NUMBER)
            fixed (byte* widthKey = SDL_PROP_WINDOW_CREATE_WIDTH_NUMBER)
            fixed (byte* heightKey = SDL_PROP_WINDOW_CREATE_HEIGHT_NUMBER)
            fixed (byte* flagsKey = SDL_PROP_WINDOW_CREATE_FLAGS_NUMBER)
            {
                SDL_SetStringProperty(props, titleKey, titlePtr);
                SDL_SetNumberProperty(props, xKey, position);
                SDL_SetNumberProperty(props, yKey, position);
                SDL_SetNumberProperty(props, widthKey, width);
                SDL_SetNumberProperty(props, heightKey, height);
                SDL_SetNumberProperty(props, flagsKey, (long)flags);
                return SDL_CreateWindowWithProperties(props);
            }
        }
        finally { SDL_DestroyProperties(props); }
    }

    /// <summary>The display <c>HULTUI_WINDOW_DISPLAY</c> names (see
    /// <see cref="WindowDisplayChoice"/>), or null when it is unset or names none.</summary>
    private static SDL_DisplayID? RequestedDisplay()
    {
        var value = Environment.GetEnvironmentVariable("HULTUI_WINDOW_DISPLAY");
        if (string.IsNullOrWhiteSpace(value)) return null;
        int count;
        var ids = SDL_GetDisplays(&count);
        if (ids == null) return null;
        try
        {
            var displays = new List<WindowDisplayChoice.Display>(count);
            for (int i = 0; i < count; i++)
            {
                SDL_Rect r;
                if (SDL_GetDisplayBounds(ids[i], &r))
                    displays.Add(new((uint)ids[i], r.x));
            }
            return WindowDisplayChoice.Pick(value, displays, (uint)SDL_GetPrimaryDisplay()) is { } id
                ? (SDL_DisplayID)id
                : null;
        }
        finally { SDL_free(ids); }
    }

    /// <summary>
    /// Settles the real pixel size BEFORE the renderer exists, not after.
    ///
    /// <para>The requested size is in density-independent units and SDL created the window in
    /// window coordinates, so on a scaled display the pixel size is about to change: a 500x300
    /// request is 750x450 at 150%. This used to be corrected after the renderer had been built,
    /// which cost the Vulkan path an entire wasted swapchain — built at the requested size, then
    /// thrown away and rebuilt at the real one, with a second surface query for the present mode
    /// on the way. GL never cared, because its drawable follows the window.
    /// <c>ActiveSurface</c> is still null here, so the <c>Resize</c> inside
    /// <c>UpdateSize</c> is a no-op rather than an early rebuild.</para>
    /// </summary>
    private void SettleInitialSize(int width, int height)
    {
        SDL_SyncWindow(_window);
        UpdateSize();
        if (Math.Abs(InputScale - 1f) > 0.001f)
        {
            SDL_SetWindowSize(_window,
                (int)MathF.Round(width / InputScale),
                (int)MathF.Round(height / InputScale));
            SDL_SyncWindow(_window);
            UpdateSize();
            CentreOnRequestedDisplay();
        }
    }

    /// <summary>A resize keeps the top-left corner, so a window HULTUI_WINDOW_DISPLAY centred is
    /// centred again. On the display it is already on: no DPI hop.</summary>
    private void CentreOnRequestedDisplay()
    {
        if (RequestedDisplay() is not { } display) return;
        int centred = SDL_WINDOWPOS_CENTERED_DISPLAY(display);
        SDL_SetWindowPosition(_window, centred, centred);
        SDL_SyncWindow(_window);
        // As in SetClientSize: SDL left room for a standard caption above the client area.
        if (OperatingSystem.IsWindows() && _customFrame is { } frame)
        {
            var hwnd = GetWin32Hwnd();
            var now = WindowsPlacement.Read(hwnd);
            WindowsPlacement.Move(hwnd, now with { Y = now.Y + frame.StandardCaption() });
        }
    }

    /// <summary>
    /// Builds the Vulkan device, swapchain and Skia surface, or reports why it could not and
    /// leaves nothing half-built behind. Everything here can fail on a machine whose driver is
    /// present but unusable — no GPU that can present to this window, a device the driver will
    /// not create, a surface without the usage Skia needs — and none of it is visible to SDL
    /// when it creates the window.
    /// </summary>
    private bool TryCreateVulkanRenderer(SkiaTextServices? text,
        [System.Diagnostics.CodeAnalysis.NotNullWhen(false)] out Exception? failure)
    {
        failure = null;
        try
        {
            UpdateSize();
            // Before the display is asked anything, so the first answer comes from the best source.
            if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22621))
            {
                if (UseDisplayColorEvents)
                    _displayInformation = WindowsDisplayInformation.TryCreate(GetWin32Hwnd(), () =>
                    {
                        _displayColorDirty = true;
                        // The event is a DispatcherQueue item the loop's wait runs on this thread,
                        // which SDL does not end its wait for (PollDisplayColor applies the flag).
                        HultUI.Core.Threading.UIThread.WakeIfParked();
                    });
                else
                    StartupTrace.Mark("display colour polled; HULTUI_DISPLAY_INFORMATION=1 or the app turns on events");
            }
            // Asked before the device exists, because the answer decides the surface format.
            var displayColor = ReadDisplayColor();
            _vulkanHost = SdlVulkanHost.Create(_window, PixelWidth, PixelHeight, displayColor.Hdr);
            // Only meaningful for an scRGB surface; the host ignores it otherwise.
            _vulkanHost.SdrWhiteScale = displayColor.WhiteScale;
            _vulkanHost.SdrIsGamma22 = SdrIsGamma22();
            // Here as well as on display events: a window that never gets one before its first
            // video would otherwise have mpv tone-map to an assumed 1000 nits.
            _vulkanHost.DisplayPeakNits = displayColor.PeakNits;
            _appliedDisplayColor = displayColor;
            StartupTrace.Mark("vulkan device");
            _vulkanSurface = new SkiaVulkanRenderSurface(_vulkanHost, text);
            StartupTrace.Mark("skia surface");
            return true;
        }
        catch (Exception ex)
        {
            _vulkanSurface?.Dispose();
            _vulkanSurface = null;
            _vulkanHost?.Dispose();
            _vulkanHost = null;
            // Bound to this window, which the GL fallback is about to destroy.
            if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22621)) _displayInformation?.Dispose();
            _displayInformation = null;
            failure = ex;
            return false;
        }
    }

    /// <summary>
    /// Builds the GL context and Skia surface, or reports why it could not and leaves nothing
    /// half-built behind. Without a GPU driver, Windows still makes the context, at OpenGL 1.1,
    /// and Skia's GL interface is what fails.
    /// </summary>
    private bool TryCreateGLRenderer(SkiaTextServices? text,
        [System.Diagnostics.CodeAnalysis.NotNullWhen(false)] out Exception? failure)
    {
        try
        {
            CreateGLRenderer(text);
            failure = null;
            return true;
        }
        catch (Exception ex)
        {
            _surface?.Dispose();
            _surface = null;
            _hdrOutput = null;
            if (_glContext != null) SDL_GL_DestroyContext(_glContext);
            _glContext = null;
            _nvidiaGL = false;
            failure = ex;
            return false;
        }
    }

    private void CreateGLRenderer(SkiaTextServices? text)
    {
        _glContext = SDL_GL_CreateContext(_window);
        if (_glContext == null)
            throw new InvalidOperationException($"SDL_GL_CreateContext failed: {GetError()}");

        SDL_GL_MakeCurrent(_window, _glContext);
        // Disable driver-level vsync — on Wayland the compositor handles
        // vsync, and swap interval 1 can block during interactive resize.
        SDL_GL_SetSwapInterval(0);
        if (OperatingSystem.IsWindows())
        {
            var getString = (delegate* unmanaged<uint, byte*>)GetGLProcAddress("glGetString");
            _nvidiaGL = getString != null
                && Utf8OrFallback(getString(0x1F00 /* GL_VENDOR */)).StartsWith("NVIDIA", StringComparison.Ordinal);
        }
        StartupTrace.Mark("gl context");

        // Create SkiaSharp surface with SDL3 GL proc resolver, adopting the preloaded
        // text pipeline when there is one (null → the surface builds its own).
        _surface = new SkiaGLRenderSurface(GetGLProcAddress, text);
        StartupTrace.Mark("skia surface");

        int red = 0;
        if (_askedHalfFloat && SDL_GL_GetAttribute(SDL_GLAttr.SDL_GL_RED_SIZE, &red) && red >= 16)
        {
            _hdrOutput = new AndroidHdrOutput(_window);
            _surface.HdrOutput = _hdrOutput;
        }
    }

    // ──── HDR10 on an Android TV (docs/design/TV-VIDEO.md §4) ────

    /// <summary>Set by HultUI.Platform.Android before the first window: the device is a TV
    /// (navigated by a D-pad) whose display takes HDR10, so its windows get a half-float framebuffer
    /// and show HDR video as HDR10 (<see cref="AndroidHdrOutput"/>). <c>HULTUI_VIDEO_HDR=0</c> turns
    /// it off.</summary>
    internal static bool PlatformHdrOutput { get; set; }

    private bool _askedHalfFloat;
    private AndroidHdrOutput? _hdrOutput;

    /// <summary>RGBA 16-bit float colour (a Tegra X1's only deep EGL config: it has no 10-bit one),
    /// or back to RGBA 8.</summary>
    private static void AskForHalfFloat(bool halfFloat)
    {
        int bits = halfFloat ? 16 : 8;
        SDL_GL_SetAttribute(SDL_GLAttr.SDL_GL_RED_SIZE, bits);
        SDL_GL_SetAttribute(SDL_GLAttr.SDL_GL_GREEN_SIZE, bits);
        SDL_GL_SetAttribute(SDL_GLAttr.SDL_GL_BLUE_SIZE, bits);
        SDL_GL_SetAttribute(SDL_GLAttr.SDL_GL_ALPHA_SIZE, bits);
        SDL_GL_SetAttribute(SDL_GLAttr.SDL_GL_FLOATBUFFERS, halfFloat ? 1 : 0);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static SDLBool EventWatchCallback(IntPtr userdata, SDL_Event* evt)
    {
        // Exceptions escaping an [UnmanagedCallersOnly] method tear down the
        // runtime with no managed stack trace — the process just dies. Guard
        // the whole body so a stale GCHandle or a throwing live-resize frame
        // is logged and swallowed instead of silently killing the app.
        try
        {
            if (userdata == IntPtr.Zero)
                return true;
            var handle = GCHandle.FromIntPtr(userdata);
            if (!handle.IsAllocated || handle.Target is not SDL3Window window)
                return true;

            switch (evt->type)
            {
                case (uint)SDL_EventType.SDL_EVENT_WINDOW_RESIZED:
                case (uint)SDL_EventType.SDL_EVENT_WINDOW_PIXEL_SIZE_CHANGED:
                case (uint)SDL_EventType.SDL_EVENT_WINDOW_DISPLAY_SCALE_CHANGED:
                case (uint)SDL_EventType.SDL_EVENT_WINDOW_DISPLAY_CHANGED:
                case (uint)SDL_EventType.SDL_EVENT_WINDOW_SHOWN:
                case (uint)SDL_EventType.SDL_EVENT_WINDOW_EXPOSED:
                    // Only handle events for this specific window
                    if (!evt->window.windowID.Equals(window.WindowId))
                        break;

                    // Inside a frame of this window (a wait in its draw pumped the size loop's
                    // messages): resizing now disposed the canvas under it, and the rest of the
                    // frame drew unscaled and uncleared onto a fresh one. The size stays pending
                    // for the drag's next event or the loop's next pass, which read it.
                    if (window.DrawingFrame)
                    {
                        window.ResizePending = true;
                        break;
                    }

                    bool changed = window.UpdateSize();

                    // Win32 enters a modal resize loop (WM_ENTERSIZEMOVE) that
                    // blocks SDL_PollEvent until the mouse is released. The
                    // event watcher is the only code path that runs during
                    // that pump, so drive a live frame from here on Windows.
                    //
                    // Not before the window is shown, which no one can drag. A window put in
                    // place maximized is visible to Windows, only cloaked, so it gets an
                    // EXPOSED of its own; a frame drawn from here then cleared the dirty flags
                    // without revealing anything, the loop saw nothing left to draw, and the
                    // first frame that uncloaks it never came.
                    if (!OperatingSystem.IsWindows() || !window._shown)
                    {
                        window.ResizePending = true;
                        break;
                    }

                    // One frame for each change, not one for each event. A step of a resize
                    // raises RESIZED and PIXEL_SIZE_CHANGED for the same new size, growing adds
                    // a WM_PAINT for the area it exposed, and SDL's live-resize timer sends an
                    // EXPOSED (data1 1) every ~10 ms while an edge is held still or the window is
                    // moved: each was a whole frame, relaid out, three to a step. Now a new size,
                    // and a WM_PAINT (data1 0: Windows wants that area painted), draw as a resize;
                    // any other event draws only a window with something new to show
                    // (Application.RenderLiveResizeFrame). The frame at a new size always draws:
                    // nothing comes round again inside the modal loop.
                    if (changed || (evt->type == (uint)SDL_EventType.SDL_EVENT_WINDOW_EXPOSED && evt->window.data1 == 0))
                        window.ResizePending = true;
                    if (changed) window._sizeChangedAt = System.Diagnostics.Stopwatch.GetTimestamp();
                    long presented = window._presents;
                    window.LiveResizeFrame?.Invoke();
                    // A frame covers the whole client area, so it is painted; told so, Windows
                    // does not ask for the area a growing step exposed with a WM_PAINT of its
                    // own, which drew that size a second time.
                    if (window._presents != presented && OperatingSystem.IsWindows())
                        ValidateRect(window.GetWin32Hwnd(), 0);
                    break;
            }
        }
        catch (Exception ex)
        {
            UnhandledExceptions.ReportOnly(ex, UnhandledExceptionSource.LiveResize, "EventWatchCallback");
        }

        return true;
    }

    /// <summary>Win32's modal size/move loop started: the Vulkan host over-allocates from the
    /// first size change inside it, if it is a sizing loop, and a GPU source's request for a frame
    /// is posted to this window until the loop ends.</summary>
    private void OnSizeMoveStarted(VulkanSwapchainChoice.SizeMoveLoop loop)
    {
        _vulkanHost?.SizeMoveStarted(loop);
        if (!OperatingSystem.IsWindows()) return;
        Volatile.Write(ref s_liveFramePosted, 0);
        Volatile.Write(ref s_liveFrameWindow, GetWin32Hwnd());
        LiveFrameRequests.SetPoster(s_postLiveFrame);
    }

    /// <summary>The window in Win32's modal size/move loop (one at a time: the loop holds its
    /// thread), and whether a request for a frame is posted to it and not yet handled.</summary>
    private static nint s_liveFrameWindow;
    private static int s_liveFramePosted;
    private static readonly Action s_postLiveFrame = PostLiveFrame;

    /// <summary>When a frame was last drawn for a new size, in <see cref="System.Diagnostics.Stopwatch"/> ticks.</summary>
    private long _sizeChangedAt;

    /// <summary>
    /// A GPU source's request for a frame, from its own thread: one message posted at a time. A
    /// post never waits, so this is safe from a thread a frame waits for (docs/THREADING.md).
    /// </summary>
    private static void PostLiveFrame()
    {
        if (!OperatingSystem.IsWindows()) return;
        nint hwnd = Volatile.Read(ref s_liveFrameWindow);
        if (hwnd == 0 || Interlocked.Exchange(ref s_liveFramePosted, 1) == 1) return;
        if (!WindowsSizeMoveWatch.PostMessageW(hwnd, WindowsSizeMoveWatch.LiveFrameMessage, 0, 0))
            Volatile.Write(ref s_liveFramePosted, 0);
    }

    /// <summary>
    /// The modal loop dispatched a request for a frame: drawn from here, as a step of a drag is,
    /// because nothing else comes round until the loop returns. Not within 20 ms of a new size,
    /// whose frame took the newest picture: drawn as well, they competed with the drag's own
    /// frames (Reel, 1080p120, 80-step drag: mpv dropped 16 frames instead of 11). Never in place
    /// of a resize frame, which always draws (the stretch otherwise). A request skipped here waits
    /// for the next frame drawn.
    /// </summary>
    private void OnLiveFrameMessage()
    {
        if (!OperatingSystem.IsWindows()) return;
        Volatile.Write(ref s_liveFramePosted, 0);
        if (!_shown || Volatile.Read(ref s_liveFrameWindow) != GetWin32Hwnd()) return;
        if (System.Diagnostics.Stopwatch.GetElapsedTime(_sizeChangedAt) < LiveFrameAfterResize) return;
        long presented = _presents;
        LiveResizeFrame?.Invoke();
        if (_presents != presented)
            ValidateRect(GetWin32Hwnd(), 0);
    }

    private static readonly TimeSpan LiveFrameAfterResize = TimeSpan.FromMilliseconds(20);

    /// <summary>
    /// The loop ended. When the drag left the swapchain over-allocated, the host has just rebuilt
    /// it at the window's size, and its first frame is drawn now, from the window procedure, as a
    /// step of the drag is: the old swapchain is gone, and nothing else comes round until the
    /// loop that sent this returns. A move rebuilt nothing and draws nothing.
    /// </summary>
    private void OnSizeMoveEnded()
    {
        if (OperatingSystem.IsWindows() && Volatile.Read(ref s_liveFrameWindow) == GetWin32Hwnd())
        {
            LiveFrameRequests.SetPoster(null);
            Volatile.Write(ref s_liveFrameWindow, 0);
        }
        if (_vulkanHost is not { } host || !host.SizeMoveEnded()) return;
        ResizePending = true;
        if (!_shown) return;
        long presented = _presents;
        LiveResizeFrame?.Invoke();
        if (_presents != presented && OperatingSystem.IsWindows())
            ValidateRect(GetWin32Hwnd(), 0);
    }

    /// <summary>Set by <see cref="PollAllEvents"/> when SDL reported a display added, removed,
    /// moved, rotated or re-scaled; cleared by the platform as it re-lists the monitors.</summary>
    internal static bool DisplaysChanged { get; set; }

    /// <summary>Set by <see cref="PollAllEvents"/> when SDL reported a change of the desktop's
    /// theme; cleared by the platform as it raises <see cref="IDesktopSettingsSource.Changed"/>.</summary>
    internal static bool DesktopSettingsChanged { get; set; }

    /// <summary>The app-lifecycle events <see cref="PollAllEvents"/> took from the queue (type and
    /// timestamp), in order; drained by the platform, which handled most already from its event
    /// watch as they were pushed (SdlWindowingPlatform).</summary>
    internal static List<(uint Type, ulong Timestamp)> AppEvents { get; } = [];

    /// <summary>Every open SDL window, for what the platform does to all of them at once.</summary>
    internal static IEnumerable<SDL3Window> All => _registry.Values;
    internal static bool Any => _registry.Count > 0;

    // ──── Safe area (docs/design/ANDROID-PLATFORM.md §3) ────

    private Thickness _safeArea;
    private Action? _safeAreaChanged;

    Thickness ISafeAreaSource.SafeArea => _safeArea;

    event Action? ISafeAreaSource.SafeAreaChanged
    {
        add => _safeAreaChanged += value;
        remove => _safeAreaChanged -= value;
    }

    /// <summary>
    /// SDL's safe area (<c>SDL_GetWindowSafeArea</c>: the part of the window clear of the status
    /// bar, the gesture bar and a cutout, in window coordinates) as insets from each edge, in
    /// layout units. Zero where SDL reports the whole window, which is every desktop window.
    /// </summary>
    private Thickness ReadSafeArea()
    {
        if (_window == null) return default;
        // Android, through HultUI.Platform.Android: the bars and the cutout alone. SDL's own area
        // also takes out the system-gesture zones (78 px down each side for Back on a Pixel 6, and
        // the taller gesture strips top and bottom), which Android keeps for edge swipes, not
        // content: 30 DIP of a 411 DIP phone lost on each side (measured on the emulator).
        if (ContentInsets is { } px)
        {
            float k = ViewScale;
            return new Thickness(px.Top * k, px.Right * k, px.Bottom * k, px.Left * k);
        }
        SDL_Rect r;
        if (!SDL_GetWindowSafeArea(_window, &r) || r.w <= 0 || r.h <= 0) return default;
        int w, h;
        SDL_GetWindowSize(_window, &w, &h);
        float s = InputScale;
        return new Thickness(r.y * s, Math.Max(0, w - r.x - r.w) * s, Math.Max(0, h - r.y - r.h) * s, r.x * s);
    }

    private float _keyboardInset;

    float ISafeAreaSource.KeyboardInset => _keyboardInset;

    /// <summary>The soft keyboard's height over the window's bottom edge, in layout units, from
    /// Android's <c>ime()</c> inset (docs/design/SOFT-KEYBOARD.md §3); 0 anywhere else.</summary>
    private float ReadKeyboardInset() =>
        _window != null && ContentInsets is { Keyboard: > 0 } px ? px.Keyboard * ViewScale : 0f;

    /// <summary>Insets in window pixels, top, right, bottom, left, and the soft keyboard's height
    /// over the bottom edge.</summary>
    internal sealed record PixelInsets(int Top, int Right, int Bottom, int Left, int Keyboard = 0);

    /// <summary>The insets content should clear, from the platform rather than SDL (Android's
    /// system bars and display cutout, read by HultUI.Platform.Android's activity); null to use
    /// SDL's safe area. Swapped whole, so the UI thread never sees half of a change.</summary>
    internal static PixelInsets? ContentInsets { get; private set; }

    /// <summary>
    /// Sets <see cref="ContentInsets"/> from any thread (Android's UI thread, where its insets
    /// arrive) and has every window read its safe area again on the UI thread: an event SDL's
    /// queue carries there, as SDL's own <c>SDL_EVENT_WINDOW_SAFE_AREA_CHANGED</c>, for window 0,
    /// which <see cref="PollAllEvents"/> takes to mean all of them.
    /// </summary>
    internal static void SetContentInsets(PixelInsets insets)
    {
        if (insets == ContentInsets) return;
        ContentInsets = insets;
        if (!_sdlInitialized) return;   // the first window reads it as it is made
        SDL_Event evt = default;
        evt.type = (uint)SDL_EventType.SDL_EVENT_WINDOW_SAFE_AREA_CHANGED;
        evt.window.windowID = 0;
        SDL_PushEvent(&evt);
    }

    /// <summary>Reads the safe area and the keyboard's inset again, and tells the window when
    /// either changed.</summary>
    internal void RefreshSafeArea()
    {
        var now = ReadSafeArea();
        float keyboard = ReadKeyboardInset();
        if (now == _safeArea && keyboard == _keyboardInset) return;
        _safeArea = now;
        _keyboardInset = keyboard;
        _safeAreaChanged?.Invoke();
    }

    /// <summary>
    /// The system's low-memory signal (docs/design/APP-LIFECYCLE.md): the text caches always, and
    /// with <paramref name="gpu"/> what Skia keeps on the GPU. Only while the app is on screen:
    /// in the background Android has taken the surface, and making the context current without
    /// one is not proven safe on every driver, so the GPU's caches wait.
    /// </summary>
    internal void TrimMemory(bool gpu)
    {
        if (gpu && _surface is not null) MakeCurrent();
        _surface?.TrimMemory(gpu);
        _vulkanSurface?.TrimMemory(gpu);
        _rasterSurface?.TrimMemory();
    }

    /// <summary>SDL's reading of the desktop's light or dark preference (the portal's
    /// <c>color-scheme</c> on Linux); NoPreference before video init and when SDL cannot tell.</summary>
    internal static ColorScheme ToColorScheme(SDL_SystemTheme theme) => theme switch
    {
        SDL_SystemTheme.SDL_SYSTEM_THEME_DARK => ColorScheme.Dark,
        SDL_SystemTheme.SDL_SYSTEM_THEME_LIGHT => ColorScheme.Light,
        _ => ColorScheme.NoPreference,
    };

    /// <summary>
    /// Polls all SDL events and routes them to the correct window.
    /// Input events are dispatched via each window's EventTranslator.
    /// Returns false if a quit event was received.
    /// </summary>

    public static bool PollAllEvents(Action<SDL3Window>? onWindowClose = null)
    {
        bool quit = false;
        SDL_Event evt;
        while (SDL_PollEvent(&evt))
        {
            // Off Windows the restored bounds are only known by watching for them (see
            // NoteNormalBounds). Both events still go on to their cases below.
            if (evt.type is (uint)SDL_EventType.SDL_EVENT_WINDOW_MOVED or (uint)SDL_EventType.SDL_EVENT_WINDOW_RESIZED
                && !OperatingSystem.IsWindows()
                && _registry.TryGetValue(evt.window.windowID, out var placed))
                placed.NoteNormalBounds();

            if (evt.type == _inputMethodEditEventType && _inputMethodEditEventType != 0)
            {
                DispatchInputMethodEdit(evt.user.code);
                continue;
            }

            switch (evt.type)
            {
                case (uint)SDL_EventType.SDL_EVENT_QUIT:
                    quit = true;
                    break;

                case (uint)SDL_EventType.SDL_EVENT_DISPLAY_ADDED:
                case (uint)SDL_EventType.SDL_EVENT_DISPLAY_REMOVED:
                case (uint)SDL_EventType.SDL_EVENT_DISPLAY_MOVED:
                case (uint)SDL_EventType.SDL_EVENT_DISPLAY_ORIENTATION:
                case (uint)SDL_EventType.SDL_EVENT_DISPLAY_DESKTOP_MODE_CHANGED:
                case (uint)SDL_EventType.SDL_EVENT_DISPLAY_CURRENT_MODE_CHANGED:
                case (uint)SDL_EventType.SDL_EVENT_DISPLAY_CONTENT_SCALE_CHANGED:
                    // The desktop changed; the platform re-lists its monitors once the queue is
                    // drained. Not routed to a window: a display event's id is a display's, and
                    // it sits where a window event keeps its window id.
                    DisplaysChanged = true;
                    break;

                case (uint)SDL_EventType.SDL_EVENT_SYSTEM_THEME_CHANGED:
                    // Like a display change: the platform tells the app once the queue is drained.
                    DesktopSettingsChanged = true;
                    break;

                case (uint)SDL_EventType.SDL_EVENT_WILL_ENTER_BACKGROUND:
                case (uint)SDL_EventType.SDL_EVENT_DID_ENTER_FOREGROUND:
                case (uint)SDL_EventType.SDL_EVENT_LOW_MEMORY:
                case (uint)SDL_EventType.SDL_EVENT_TERMINATING:
                    // The platform's event watch handled it as it was pushed, when that was on
                    // the UI thread; it handles the rest from here, once the queue is drained.
                    AppEvents.Add((evt.type, evt.common.timestamp));
                    break;

                case (uint)SDL_EventType.SDL_EVENT_WINDOW_CLOSE_REQUESTED:
                    if (_registry.TryGetValue(evt.window.windowID, out var closeWin))
                        onWindowClose?.Invoke(closeWin);
                    break;

                case (uint)SDL_EventType.SDL_EVENT_WINDOW_FOCUS_GAINED:
                    // Flagged, not dispatched: the application loop raises Window.Activated
                    // on the UI thread at a fixed point in the frame, so an app handler can
                    // do real work (read a file, open a dialog) without running inside the
                    // event pump.
                    if (_registry.TryGetValue(evt.window.windowID, out var focusWin))
                    {
                        focusWin.ActivatedPending = true;
                        // On screen again, whatever SDL's minimized flag still says (Wayland).
                        // The event itself wakes an idle loop to draw what waited.
                        focusWin._focusedSinceMinimize = true;
                        // SDL has just started text input again for the focused window, which
                        // on Windows re-arms the input method in a password field.
                        focusWin.KeepInputMethodOut();
                    }
                    break;

                // Flagged as a gain is: the loop closes the window's light-dismiss popups (a
                // menu, a dropdown's list) and raises Window.Deactivated. A menu stayed open over
                // a window the user had left for another.
                case (uint)SDL_EventType.SDL_EVENT_WINDOW_FOCUS_LOST:
                    if (_registry.TryGetValue(evt.window.windowID, out var leftWin))
                        leftWin.DeactivatedPending = true;
                    break;

                // A press on a part of the window SDL's hit test gave to the system (a custom
                // title bar to drag, an edge to resize), which the window gets no press for. Off
                // Windows only: X11 sends it for the press that starts the move or resize; Windows
                // runs its hit test on every pointer move, and the custom frame reports its frame
                // presses itself (WindowsCustomFrame). Not verified on Wayland.
                case (uint)SDL_EventType.SDL_EVENT_WINDOW_HIT_TEST when !OperatingSystem.IsWindows():
                    if (_registry.TryGetValue(evt.window.windowID, out var hitWin))
                        hitWin.FramePressedPending = true;
                    break;

                // Flagged, so a drag's stream of moves is told once a frame (Window.Moved). Wayland
                // sends none: a window there has no position.
                case (uint)SDL_EventType.SDL_EVENT_WINDOW_MOVED:
                    if (_registry.TryGetValue(evt.window.windowID, out var shiftedWin))
                        shiftedWin.MovedPending = true;
                    break;

                case (uint)SDL_EventType.SDL_EVENT_WINDOW_DISPLAY_CHANGED:
                    // Window.DisplayChanged, then on to what any change of display refreshes.
                    if (_registry.TryGetValue(evt.window.windowID, out var displayWin))
                    {
                        displayWin.DisplayChangedPending = true;
                        displayWin.ApplyMinimumSizeLater();   // that screen's size, too
                    }
                    goto case (uint)SDL_EventType.SDL_EVENT_WINDOW_HDR_STATE_CHANGED;

                case (uint)SDL_EventType.SDL_EVENT_WINDOW_HDR_STATE_CHANGED:
                    // What decides the swapchain's format and white scale: a different monitor,
                    // or the same monitor with HDR switched or its SDR brightness moved. The
                    // second never changes the display, so without its own event an app open
                    // across Win+Alt+B kept an scRGB swapchain at white scale 3 on an SDR screen.
                    //
                    // Only these two. A resize changes neither, and on Windows each refresh is
                    // several display-configuration queries — which used to run on every
                    // resize event, on the path already measured as Vulkan's costliest.
                    if (_registry.TryGetValue(evt.window.windowID, out var movedWin))
                        movedWin.RefreshDisplayColor();
                    goto case (uint)SDL_EventType.SDL_EVENT_WINDOW_SHOWN;

                case (uint)SDL_EventType.SDL_EVENT_WINDOW_RESIZED:
                case (uint)SDL_EventType.SDL_EVENT_WINDOW_PIXEL_SIZE_CHANGED:
                case (uint)SDL_EventType.SDL_EVENT_WINDOW_DISPLAY_SCALE_CHANGED:
                case (uint)SDL_EventType.SDL_EVENT_WINDOW_SHOWN:
                case (uint)SDL_EventType.SDL_EVENT_WINDOW_EXPOSED:
                    // After startup, monitor moves, or the modal resize loop,
                    // render the final size only if the watcher observed
                    // an unhandled size/scale change. This preserves resize
                    // throttling for events already handled by live resize.
                    if (_registry.TryGetValue(evt.window.windowID, out var resizeWin) && resizeWin.ResizePending)
                    {
                        resizeWin.UpdateSize();
                        resizeWin.ResizePending = true;
                    }
                    // A new size can move the bars (a rotation); SDL says so too, but a scale change
                    // alone changes the safe area's layout units with no event of its own.
                    if (resizeWin is not null) resizeWin.RefreshSafeArea();
                    if (evt.type == (uint)SDL_EventType.SDL_EVENT_WINDOW_DISPLAY_SCALE_CHANGED)
                    {
                        resizeWin?.ApplyMinimumSizeLater();
                        resizeWin?.CoverMonitorAgain();
                    }
                    break;

                case (uint)SDL_EventType.SDL_EVENT_WINDOW_RESTORED:
                    if (_registry.TryGetValue(evt.window.windowID, out var restoredWin))
                        restoredWin.CoverMonitorAgain();
                    break;

                case (uint)SDL_EventType.SDL_EVENT_WINDOW_SAFE_AREA_CHANGED:
                    if (evt.window.windowID == 0)
                    {
                        // SetContentInsets: the platform's insets changed, for every window.
                        foreach (var each in _registry.Values) each.RefreshSafeArea();
                    }
                    else if (_registry.TryGetValue(evt.window.windowID, out var safeWin))
                        safeWin.RefreshSafeArea();
                    break;

                // A tablet pulled out, with no window named (X11): whichever window the pen was over.
                case (uint)SDL_EventType.SDL_EVENT_PEN_PROXIMITY_OUT when evt.pproximity.windowID == 0:
                    foreach (var each in _registry.Values.ToArray()) each.EventTranslator.ProcessEvent(&evt);
                    break;

                default:
                    var windowId = ExtractWindowId(&evt);
                    if (_registry.TryGetValue(windowId, out var inputWin))
                        inputWin.EventTranslator.ProcessEvent(&evt);
                    break;
            }
        }

        if (OperatingSystem.IsWindows()) PollDisplayColor();
        if (s_sizesWait) ApplyWaitingSizes();
        PenEvents.SendRead();
        WaylandActivation.Current?.DispatchPending();
        WaylandFileDrag.Current?.DispatchPending();
        PurgeRestedSurfaces();
        return !quit;
    }

    /// <summary>When the first Vulkan window's purge is due (<see cref="SkiaVulkanRenderSurface.NextPurgeAt"/>),
    /// on the <see cref="System.Diagnostics.Stopwatch"/>, or null when none is owed. The idle frame
    /// loop waits for it: a second after the last of a run of size changes, and once a rest, when a
    /// window has drawn nothing for <see cref="SkiaVulkanRenderSurface.RestPurgeDelay"/>.</summary>
    internal static long? NextSurfacePurge
    {
        get
        {
            long at = long.MaxValue;
            foreach (var window in _registry.Values)
                if (window._vulkanSurface is { } surface && surface.NextPurgeAt < at)
                    at = surface.NextPurgeAt;
            return at == long.MaxValue ? null : at;
        }
    }

    /// <summary>
    /// Runs the Vulkan windows' purges that are due (<see cref="SkiaVulkanRenderSurface.PurgeAfterSizeRest"/>,
    /// <see cref="SkiaVulkanRenderSurface.PurgeAfterRest"/>), at the end of the pump, between frames.
    /// Win32's modal size/move loop runs inside the pump and never reaches here; the check on it is
    /// for any other way in.
    /// </summary>
    private static void PurgeRestedSurfaces()
    {
        long now = 0;
        foreach (var window in _registry.Values)
        {
            if (window._vulkanSurface is not { } surface) continue;
            long at = surface.NextPurgeAt;
            if (at == long.MaxValue) continue;
            if (window.DrawingFrame || window._vulkanHost?.InSizeMoveLoop == true) continue;
            if (now == 0) now = System.Diagnostics.Stopwatch.GetTimestamp();
            if (now < at) continue;
            surface.PurgeAfterSizeRest(now);
            surface.PurgeAfterRest(now);
        }
    }

    /// <summary>
    /// Makes this window's GL context current, for an app driving more than one window.
    ///
    /// <para>Nothing to do on the Vulkan path — there is no context, and a Vulkan device is
    /// not bound to a thread the way a GL context is. The guard is not tidiness: SDL takes
    /// the null context straight into the backend, and on Wayland that is a segfault inside
    /// <c>Wayland_GLES_MakeCurrent</c> rather than an error return. Windows happens to
    /// tolerate it, which is how this shipped for a day without anyone noticing.</para>
    /// </summary>
    public void MakeCurrent()
    {
        if (_glContext == null) return;
        SDL_GL_MakeCurrent(_window, _glContext);
    }

    public void Close()
    {
        IsOpen = false;
    }

    // ──── Window management (for custom chrome) ────

    public void Minimize()
    {
        if (IsHidden) return;   // out of sight already, and shown it comes back open
        // From here only a focus gain says the window is back on Wayland (see MinimizedState).
        _focusedSinceMinimize = false;
        // A window that was raised asks for its own activation as it minimizes, even through
        // SW_SHOWMINNOACTIVE (see WindowsActivation).
        using var quiet = WindowsActivation.RefuseIfUnwanted();
        SDL_MinimizeWindow(_window);
    }

    /// <summary>The keyboard focus came to this window after <see cref="Minimize"/>.</summary>
    private bool _focusedSinceMinimize;

    private static bool? s_wayland;

    private static bool IsWayland =>
        s_wayland ??= string.Equals(SDL_GetCurrentVideoDriver(), "wayland", StringComparison.Ordinal);

    // With the Windows custom frame installed, SDL_MaximizeWindow/SDL_RestoreWindow
    // only flip SDL's maximized flag without resizing the window, so route through
    // the frame's native WM_SYSCOMMAND path instead (posted; the frame refuses the
    // activation when it runs). Both activate the window on Windows, which an app told
    // not to activate when shown must not do (see WindowsActivation).
    public void Maximize()
    {
        if (OperatingSystem.IsWindows() && IsHidden) KeepHidden(WindowsPlacement.MaximizeNow);
        else if (OperatingSystem.IsWindows() && _customFrame is { } frame) frame.Maximize();
        else
        {
            using var quiet = WindowsActivation.RefuseIfUnwanted();
            SDL_MaximizeWindow(_window);
        }
    }

    public void Restore()
    {
        if (OperatingSystem.IsWindows() && IsHidden) KeepHidden(WindowsPlacement.OpenNow);
        else if (OperatingSystem.IsWindows() && _customFrame is { } frame) frame.Restore();
        else
        {
            using var quiet = WindowsActivation.RefuseIfUnwanted();
            SDL_RestoreWindow(_window);
        }
    }

    public void Raise()
    {
        if (RaiseLater(null)) return;
        // Un-minimize first, then bring to front — and only un-minimize. Restoring was
        // unconditional, and a restore is also what takes a window out of maximized, so every
        // raise of a maximized window (a file handed over from a second launch) shrank it.
        if (((uint)SDL_GetWindowFlags(_window) & (uint)SDL_WindowFlags.SDL_WINDOW_MINIMIZED) != 0)
            Restore();
        // A raise asks Windows for the foreground unless SDL's raise hint says not to; a process
        // that said not to activate a window when it shows one means a raise too.
        using var quiet = WindowsActivation.RefuseIfUnwanted();
        SDL_RaiseWindow(_window);
    }

    /// <inheritdoc />
    /// <remarks>Wayland: xdg-activation-v1's <c>activate</c> with the token, which is how a window the
    /// person is not using may come forward there — SDL's own raise asks for a token from this
    /// window's latest input, and a window in the background has none. Elsewhere, and without a
    /// token, <see cref="Raise()"/>. (X11 does not use the token yet.)</remarks>
    public void Raise(string? activationToken)
    {
        if (RaiseLater(activationToken)) return;
        if (!string.IsNullOrEmpty(activationToken) && OperatingSystem.IsLinux() && _window != null && IsWayland
            && WaylandActivation.Open(GlobalWaylandDisplay()) is { } activation
            && activation.Activate(activationToken, WindowPointer(SDL_PROP_WINDOW_WAYLAND_SURFACE_POINTER)))
            return;
        Raise();
    }

    /// <inheritdoc />
    /// <remarks>Wayland: xdg-activation-v1 with the serial of the person's latest key or click, which
    /// HultUI records only while <see cref="SetActivationTracking"/> is on (<see cref="WaylandActivation"/>).
    /// X11: a startup id carrying the window's <c>_NET_WM_USER_TIME</c> (<see cref="X11Activation"/>).
    /// Null elsewhere.</remarks>
    public string? RequestActivationToken(string? appId)
    {
        if (_window == null || !OperatingSystem.IsLinux()) return null;
        if (IsWayland)
            return WaylandActivation.Open(GlobalWaylandDisplay())?.RequestToken(WindowPointer(SDL_PROP_WINDOW_WAYLAND_SURFACE_POINTER), appId);
        if (WindowSystem == "x11" && Environment.Is64BitProcess)
            return X11Activation.RequestToken(WindowPointer(SDL_PROP_WINDOW_X11_DISPLAY_POINTER), (nuint)WindowNumber(SDL_PROP_WINDOW_X11_WINDOW_NUMBER));
        return null;
    }

    /// <summary>
    /// Starts or stops listening to the Wayland seat for the serial an activation token needs
    /// (<c>Application.ActivationTokensEnabled</c>). Nothing off Wayland, or before SDL is up.
    /// </summary>
    internal static void SetActivationTracking(bool on)
    {
        if (!_sdlInitialized || !OperatingSystem.IsLinux() || !IsWayland) return;
        var activation = WaylandActivation.Open(GlobalWaylandDisplay());
        if (on) activation?.StartTracking();
        else activation?.StopTracking();
    }

    private nint WindowPointer(ReadOnlySpan<byte> name)
    {
        var props = SDL_GetWindowProperties(_window);
        fixed (byte* p = name)
            return SDL_GetPointerProperty(props, p, IntPtr.Zero);
    }

    private long WindowNumber(ReadOnlySpan<byte> name)
    {
        var props = SDL_GetWindowProperties(_window);
        fixed (byte* p = name)
            return SDL_GetNumberProperty(props, p, 0);
    }

    private static nint GlobalWaylandDisplay()
    {
        fixed (byte* p = SDL_PROP_GLOBAL_VIDEO_WAYLAND_WL_DISPLAY_POINTER)
            return SDL_GetPointerProperty(SDL_GetGlobalProperties(), p, IntPtr.Zero);
    }

    public bool IsMaximized =>
        ((uint)SDL_GetWindowFlags(_window) & (uint)SDL_WindowFlags.SDL_WINDOW_MAXIMIZED) != 0;

    public bool ShowWithoutActivation { get; set; }

    public void SetOwner(IPlatformWindow? owner)
    {
        if (_window == null) return;
        _owner = owner as SDL3Window;
        if (IsHidden) HideWithOwner();
        // SDL's parent of a top-level window is its owner (Windows: GWLP_HWNDPARENT): it stays
        // above the parent and is hidden with it. An owner of another platform cannot be one.
        if (owner is null) SDL_SetWindowParent(_window, null);
        else if (owner is SDL3Window { _window: not null } parent) SDL_SetWindowParent(_window, parent._window);
    }

    public void SetFrameBorderColor(Color? color)
    {
        if (!OperatingSystem.IsWindows()) return;
        // COLORREF is 0x00BBGGRR. Full screen takes the border away and puts this back.
        int border = color is { } c ? c.R | c.G << 8 | c.B << 16 : unchecked((int)0xFFFFFFFF);
        if (_customFrame is { } frame) frame.BorderColor = border;
        else if (_plainFullscreen is { } plain) plain.BorderColor = border;
    }

    /// <summary>
    /// SDL's flag, read live rather than kept from events: on Windows SDL sets and clears it
    /// inside the window procedure, so a <c>ShowWindow</c> on this thread is seen before it
    /// returns, and the restore queues an event that wakes an idle loop to draw what waited.
    /// On Wayland the flag can outlive the restore; a focus gain since the minimize ends it
    /// there (see <see cref="MinimizedState"/>).
    /// </summary>
    public bool IsMinimized => _window != null
        && MinimizedState.IsMinimized(
            ((uint)SDL_GetWindowFlags(_window) & (uint)SDL_WindowFlags.SDL_WINDOW_MINIMIZED) != 0,
            IsWayland, _focusedSinceMinimize);

    public bool IsFullscreen =>
        _customFrame is { } frame ? frame.IsFullscreen
        : _plainFullscreen is { } plain ? plain.IsFullscreen
        : _window != null && ((uint)SDL_GetWindowFlags(_window) & (uint)SDL_WindowFlags.SDL_WINDOW_FULLSCREEN) != 0;

    /// <summary>Which edges could be dragged before fullscreen took them away.</summary>
    private ResizeEdges _edgesBeforeFullscreen = ResizeEdges.All;

    /// <summary>The windowed size to come back to, in SDL window coordinates.</summary>
    private (int Width, int Height) _sizeBeforeFullscreen;

    /// <summary>
    /// Borderless fullscreen: the window grows to the display it is on, keeping the
    /// display's own mode.
    ///
    /// <para>SDL3 makes that the default meaning of a fullscreen window — an exclusive
    /// mode only happens when one has been set with <c>SDL_SetWindowFullscreenMode</c> —
    /// so the mode is cleared first rather than trusted to be unset. The call is
    /// asynchronous on every backend (Wayland in particular answers on its own schedule),
    /// and <c>SDL_SyncWindow</c> waits for the size to actually land, so the frame after
    /// this one lays out against the new size instead of the old one.</para>
    ///
    /// <para>The resize edges go with the chrome. Windows drives resizing through the
    /// custom frame's hit test, which would otherwise keep reporting <c>HTLEFT</c> and
    /// friends along the screen border — a resize cursor on the edge of a fullscreen
    /// picture, and a drag that half-restores the window.</para>
    /// </summary>
    public void SetFullscreen(bool fullscreen)
    {
        if (_window == null || IsFullscreen == fullscreen) return;
        // The way in restores a maximized window and the way out maximizes it, which show it.
        if (OperatingSystem.IsWindows() && IsHidden) ChangeFullscreenHidden(fullscreen);
        else ChangeFullscreen(fullscreen);
    }

    private void ChangeFullscreen(bool fullscreen)
    {
        // A maximized window is restored first and maximized again on the way out, and both
        // activate it (see WindowsActivation).
        using var quiet = WindowsActivation.RefuseIfUnwanted();

        // Windows: the custom frame owns this one. SDL's fullscreen makes the window a
        // popup exactly the size of the monitor, which is the shape the display driver
        // takes as a request for the screen itself — and alt-tabbing out of that blacks
        // the display out while the compositor takes it back. The frame instead moves an
        // ordinary window over the monitor, which switches like any other window.
        if (OperatingSystem.IsWindows() && _customFrame is { } frame)
        {
            if (fullscreen) _edgesBeforeFullscreen = ResizableEdges;
            ResizableEdges = fullscreen ? ResizeEdges.None : _edgesBeforeFullscreen;
            frame.SetFullscreen(fullscreen);
            FullscreenChanged(fullscreen);
            return;
        }

        // The same treatment for a window that kept its title bar. Without this it fell
        // through to SDL's fullscreen below, which is what black-flashed the display on
        // every toggle and every alt-tab — the bug was never about custom chrome, only
        // about which windows happened to have it.
        if (OperatingSystem.IsWindows() && _plainFullscreen is { } plain)
        {
            if (fullscreen) _edgesBeforeFullscreen = ResizableEdges;
            ResizableEdges = fullscreen ? ResizeEdges.None : _edgesBeforeFullscreen;
            plain.SetFullscreen(fullscreen);
            FullscreenChanged(fullscreen);
            return;
        }

        if (fullscreen)
        {
            _edgesBeforeFullscreen = ResizableEdges;
            ResizableEdges = ResizeEdges.None;
            int w, h;
            SDL_GetWindowSize(_window, &w, &h);
            _sizeBeforeFullscreen = (w, h);
            SDL_SetWindowFullscreenMode(_window, null);   // desktop mode, never exclusive
        }
        else
        {
            ResizableEdges = _edgesBeforeFullscreen;
        }

        SDL_SetWindowFullscreen(_window, fullscreen);
        SDL_SyncWindow(_window);

        // Coming back, put the size back by hand: SDL restores the windowed rect it saved
        // through the standard caption's size, and the window grew by a caption on every round
        // trip — 900x631 in, 900x662 back, 900x693 after the next one, and so on up the screen.
        if (!fullscreen && _sizeBeforeFullscreen is { Width: > 0, Height: > 0 } size)
            SetClientSize(size.Width, size.Height);

        ResizePending = true;
    }

    /// <summary>Windows: the window has gone full screen or come back. Its own size may be waiting for a
    /// scale that changed before.</summary>
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private void FullscreenChanged(bool fullscreen)
    {
        if (fullscreen && _ownSizeWaits)
        {
            _ownSizeWaits = false;
            SetFullscreenReturn();
        }
        // Maximized again: the minimum size may still be the one for another scale, and hold the window
        // to it when it is restored.
        if (!fullscreen && IsMaximized) _ownSizeWaits = s_sizesWait = true;
        ResizePending = true;
    }

    /// <summary>Has full screen go back to the window's own size at the scale there is now.</summary>
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private void SetFullscreenReturn()
    {
        var (width, height) = OwnSizeNow;
        _customFrame?.ReturnTo(width, height, _osDisplayScale);
        _plainFullscreen?.ReturnTo(width, height, _osDisplayScale);
    }

    /// <summary>A full screen window that Windows or SDL has moved, or given its frame back.</summary>
    private void CoverMonitorAgain()
    {
        if (!OperatingSystem.IsWindows() || !IsFullscreen || IsMinimized) return;
        _customFrame?.CoverMonitor();
        _plainFullscreen?.CoverMonitor();
        ResizePending = true;
    }

    // ──── Placement ────

    /// <summary>The last bounds the window had while neither maximized, minimized nor full
    /// screen, in SDL window coordinates. Off Windows only: SDL has no call that answers it for
    /// a maximized window, so it is noted as the window moves. Windows asks the HWND.</summary>
    private (int X, int Y, int Width, int Height) _normalBounds;

    /// <summary>The window was shown maximized and cloaked to put it in place before its first
    /// frame; <see cref="EnsureShown"/> uncloaks it.</summary>
    private bool _cloaked;

    /// <inheritdoc/>
    /// <remarks>
    /// <para>Windows reads and moves the HWND's outer rectangle (see
    /// <see cref="WindowsPlacement"/>); elsewhere it is SDL's client rectangle in window
    /// coordinates, and Wayland takes the size and maximized state but no position.</para>
    /// <para>No live-resize frames are drawn while the window moves into place: before the
    /// first frame there is nothing to draw into a hidden window, and after it the loop draws
    /// the new size on its next pass, flagged by <see cref="ResizePending"/>.</para>
    /// </remarks>
    public WindowPlacement? Placement
    {
        get
        {
            if (_window == null) return null;
            if (OperatingSystem.IsWindows())
            {
                if (_customFrame is { IsFullscreen: true } frame) return frame.PlacementBeforeFullscreen;
                if (_plainFullscreen is { IsFullscreen: true } plain) return plain.PlacementBeforeFullscreen;
                var hwnd = GetWin32Hwnd();
                var bounds = WindowsPlacement.Read(hwnd);
                if (!_ownSizeWaits) return bounds;
                var (width, height) = OwnSizeNow;
                return WindowsPlacement.WithClient(bounds, width, height, WindowsPlacement.StyleOf(hwnd), _customFrame is not null, _osDisplayScale);
            }
            var b = _normalBounds;
            return new WindowPlacement(b.X, b.Y, b.Width, b.Height, IsMaximized);
        }
        set
        {
            if (_window == null || value is not { IsUsable: true }) return;
            Place(value, fit: true);
        }
    }

    /// <summary>
    /// Windows: the placement by the window's visible rectangle, without the invisible resize
    /// borders round its left, right and bottom (the custom frame's client area, the standard
    /// frame's DWM bounds); fitted to the work areas as that rectangle, so two windows placed on a
    /// display's halves meet edge to edge, and one on the work area's edge reaches it. Elsewhere
    /// <see cref="Placement"/>, which is the client area already.
    /// </summary>
    public WindowPlacement? VisiblePlacement
    {
        get
        {
            if (_window == null) return null;
            if (!OperatingSystem.IsWindows()) return Placement;
            var hwnd = GetWin32Hwnd();
            // The bounds it goes back to, by what will be seen of them.
            if ((IsFullscreen || _ownSizeWaits) && Placement is { } before) return WindowsPlacement.Inset(before, hwnd);
            return WindowsPlacement.ReadVisible(hwnd, _customFrame is not null);
        }
        set
        {
            if (_window == null || value is not { IsUsable: true }) return;
            if (!OperatingSystem.IsWindows()) { Placement = value; return; }
            var visible = value.FitTo(WindowsPlacement.WorkAreas());
            Place(WindowsPlacement.OuterFor(visible), fit: false);
            // The borders were worked out at the target monitor's scale; landed, the window says
            // what they are, and a difference is moved out once. The standard frame needs it: its
            // DWM bounds keep a visible one-pixel edge inside the invisible border (measured on a
            // 100 % monitor: 1 px off on the left, right and bottom without it).
            var hwnd = GetWin32Hwnd();
            if (!visible.Maximized && WindowsPlacement.ReadVisible(hwnd, _customFrame is not null) is var landed && landed != visible)
            {
                var outer = WindowsPlacement.Read(hwnd);
                WindowsPlacement.Move(hwnd, new WindowPlacement(
                    outer.X + visible.X - landed.X, outer.Y + visible.Y - landed.Y,
                    outer.Width + visible.Width - landed.Width, outer.Height + visible.Height - landed.Height, false));
                UpdateSize();
            }
        }
    }

    private void Place(WindowPlacement value, bool fit)
    {
        // Leaving maximized or full screen, and a maximized placement, activate the window
        // (see WindowsActivation).
        using var quiet = WindowsActivation.RefuseIfUnwanted();
        var live = LiveResizeFrame;
        LiveResizeFrame = null;
        try
        {
            _placed = true;
            if (IsFullscreen) SetFullscreen(false);
            // These bounds are for the scale there is now. After leaving full screen, which back to
            // maximized has the window's old size wait, and that undid the size given here.
            _ownSizeWaits = false;
            if (OperatingSystem.IsWindows() && IsHidden) PlaceHidden(value, fit);
            else if (OperatingSystem.IsWindows()) PlaceWin32(value, fit);
            else PlaceSdl(value);
            UpdateSize();
        }
        finally
        {
            LiveResizeFrame = live;
            ResizePending = true;
        }
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private void PlaceWin32(WindowPlacement placement, bool fitToWorkAreas)
    {
        var hwnd = GetWin32Hwnd();
        // Not fitted again for a placement by the visible rectangle (VisiblePlacement), fitted as
        // that: its outer rectangle reaches past the work area by the borders, and fitting it
        // shrank the window by them.
        var fit = fitToWorkAreas ? placement.FitTo(WindowsPlacement.WorkAreas()) : placement;
        // A maximized window cannot be moved: Windows keeps the state and snaps the rect back.
        // Restored here and now, not through Restore: the custom frame posts its restore
        // (WindowsCustomFrame.Restore), which landed after the move and took the window back to
        // the bounds from before the maximize, so a placement on a maximized window was undone,
        // and a maximized one moved to another monitor was maximized again where it had been.
        if (WindowsPlacement.IsMaximizedOrMinimized(hwnd))
        {
            using var quiet = WindowsActivation.RefuseIfUnwanted();
            WindowsPlacement.RestoreNow(hwnd);
            // Minimized from maximized, that was only the first half of the way.
            if (WindowsPlacement.IsMaximizedOrMinimized(hwnd)) WindowsPlacement.RestoreNow(hwnd);
        }
        WindowsPlacement.Move(hwnd, fit);
        // Saved at a smaller text size than now: the minimum size has made it larger.
        if (WindowsPlacement.Read(hwnd) is var landed && (landed.Width > fit.Width || landed.Height > fit.Height)) KeepOnScreen();
        if (!fit.Maximized) return;
        if (_shown) Maximize();
        else if (IsHidden) WindowsPlacement.MaximizeNow(hwnd);
        else
        {
            WindowsPlacement.ShowMaximizedCloaked(hwnd);
            _cloaked = true;
        }
    }

    private void PlaceSdl(WindowPlacement placement)
    {
        var fit = placement.FitTo(SdlWorkAreas());
        uint flags = (uint)SDL_GetWindowFlags(_window);
        if (_shown && (flags & (uint)(SDL_WindowFlags.SDL_WINDOW_MAXIMIZED | SDL_WindowFlags.SDL_WINDOW_MINIMIZED)) != 0)
            SDL_RestoreWindow(_window);
        // Wayland refuses the position — a client does not place its own windows there — and
        // keeps the size; that refusal is the whole of the difference.
        SDL_SetWindowPosition(_window, fit.X, fit.Y);
        SDL_SetWindowSize(_window, fit.Width, fit.Height);
        SDL_SyncWindow(_window);
        _normalBounds = (fit.X, fit.Y, fit.Width, fit.Height);
        int width, height;
        SDL_GetWindowSize(_window, &width, &height);
        if (width > fit.Width || height > fit.Height) KeepOnScreen();   // as in PlaceWin32
        // A hidden window holds the request until it is shown, so it maps maximized.
        if (fit.Maximized) SDL_MaximizeWindow(_window);
    }

    /// <summary>Every display SDL knows, in SDL window coordinates: bounds, usable bounds,
    /// content scale, refresh rate, and which one is primary.</summary>
    internal static List<MonitorInfo> SdlMonitors()
    {
        var monitors = new List<MonitorInfo>();
        int count;
        var ids = SDL_GetDisplays(&count);
        if (ids == null) return monitors;
        try
        {
            var primary = SDL_GetPrimaryDisplay();
            for (int i = 0; i < count; i++)
            {
                var id = ids[i];
                SDL_Rect b, u;
                if (!SDL_GetDisplayBounds(id, &b)) continue;
                if (!SDL_GetDisplayUsableBounds(id, &u)) u = b;
                float scale = SDL_GetDisplayContentScale(id);
                var mode = SDL_GetCurrentDisplayMode(id);
                float hz = mode == null ? 0f : mode->refresh_rate;
                string name = SDL_GetDisplayName(id) ?? $"Display {i + 1}";
                monitors.Add(new MonitorInfo(((uint)id).ToString(System.Globalization.CultureInfo.InvariantCulture), name,
                    new Rect(b.x, b.y, b.w, b.h), new Rect(u.x, u.y, u.w, u.h),
                    scale > 0 ? scale : 1f, id == primary, hz));
            }
        }
        finally { SDL_free(ids); }
        return monitors;
    }

    /// <summary>The usable bounds of every display, in SDL window coordinates.</summary>
    private static List<Rect> SdlWorkAreas()
    {
        var areas = new List<Rect>();
        int count;
        var ids = SDL_GetDisplays(&count);
        if (ids == null) return areas;
        try
        {
            for (int i = 0; i < count; i++)
            {
                SDL_Rect r;
                if (SDL_GetDisplayUsableBounds(ids[i], &r))
                    areas.Add(new Rect(r.x, r.y, r.w, r.h));
            }
        }
        finally { SDL_free(ids); }
        return areas;
    }

    /// <summary>Notes the window's bounds as its restored ones, unless it is maximized,
    /// minimized or full screen, when they are not.</summary>
    private void NoteNormalBounds()
    {
        if (_window == null || IsFullscreen) return;
        uint flags = (uint)SDL_GetWindowFlags(_window);
        const uint notNormal = (uint)(SDL_WindowFlags.SDL_WINDOW_MAXIMIZED | SDL_WindowFlags.SDL_WINDOW_MINIMIZED
            | SDL_WindowFlags.SDL_WINDOW_FULLSCREEN);
        if ((flags & notNormal) != 0) return;
        int x, y, w, h;
        SDL_GetWindowPosition(_window, &x, &y);
        SDL_GetWindowSize(_window, &w, &h);
        if (w > 0 && h > 0) _normalBounds = (x, y, w, h);
    }

    /// <summary>The size SDL has for the window, in its window coordinates: while the window is
    /// minimized, the one from before.</summary>
    internal (int Width, int Height) SizeInSdl
    {
        get
        {
            int w, h;
            SDL_GetWindowSize(_window, &w, &h);
            return (w, h);
        }
    }

    /// <summary>
    /// Constrains how small the user can resize the window, in density-independent
    /// (layout) units. SDL takes the limit in window coordinates, so convert via
    /// <see cref="InputScale"/> (layout = windowCoord · InputScale) exactly as the
    /// DPI-preserving resize above does. Pass 0 for a dimension to leave it
    /// unconstrained.
    /// </summary>
    public void SetMinimumSize(int layoutWidth, int layoutHeight)
    {
        _minimumSize = (layoutWidth, layoutHeight);
        ApplyMinimumSize();
    }

    private (int Width, int Height)? _minimumSize;

    /// <summary>The limit is to be worked out again, by <see cref="PollAllEvents"/>: the window came to a
    /// display, or a scale, where it is another. Or it changed while the window was maximized, minimized or
    /// full screen, where it has another size than its own, and waits for it to be back.</summary>
    private bool _minimumWaits;

    /// <summary>A window has its minimum or its own size to be given by <see cref="ApplyWaitingSizes"/>.</summary>
    private static bool s_sizesWait;

    private bool HasItsOwnSize => !IsMaximized && !IsFullscreen && !IsMinimized;

    /// <summary>The client size, in pixels, the window had when it last had its own, and the display's scale
    /// then. Windows only.</summary>
    private (int Width, int Height, float Scale) _ownSize;

    /// <summary>The display's scale changed while the window was maximized or minimized. Windows and SDL
    /// bring it back with the pixels it had, so it is given its size at the new scale once it is back. (A
    /// full screen window's bounds are HultUI's own: <see cref="SetFullscreenReturn"/>.)</summary>
    private bool _ownSizeWaits;

    /// <summary><see cref="_ownSize"/> at the scale there is now.</summary>
    private (int Width, int Height) OwnSizeNow => (
        (int)MathF.Round(_ownSize.Width * _osDisplayScale / _ownSize.Scale),
        (int)MathF.Round(_ownSize.Height * _osDisplayScale / _ownSize.Scale));

    private void ApplyOwnSize()
    {
        _ownSizeWaits = false;
        int w, h, leastW, leastH;
        SDL_GetWindowSize(_window, &w, &h);
        SDL_GetWindowMinimumSize(_window, &leastW, &leastH);
        var (width, height) = OwnSizeNow;
        // Another size than it had is one the user gave it on the way back, by snapping it to half the screen.
        bool asItWas = w == Math.Max(_ownSize.Width, leastW) && h == Math.Max(_ownSize.Height, leastH);
        ApplyMinimumSize();   // first: the limit is still the one for the scale before
        if (!asItWas) return;
        var live = LiveResizeFrame;   // as in Place
        LiveResizeFrame = null;
        try
        {
            SetClientSize(width, height);
            UpdateSize();
            ResizePending = true;
        }
        finally { LiveResizeFrame = live; }
    }

    private void ApplyMinimumSizeLater()
    {
        if (_minimumSize is not null && !OperatingSystem.IsAndroid()) _minimumWaits = s_sizesWait = true;
    }

    private static void ApplyWaitingSizes()
    {
        s_sizesWait = false;
        foreach (var window in _registry.Values)
        {
            if (!window._minimumWaits && !window._ownSizeWaits) continue;
            s_sizesWait = true;
            if (!window.HasItsOwnSize) continue;
            if (window._ownSizeWaits) window.ApplyOwnSize();
            else window.ApplyMinimumSize();
            return;   // the next pass takes the next one: this one's messages may have changed the list
        }
    }

    /// <summary>
    /// Hands SDL the minimum size at the scale there is now. Never more than the screen has room for:
    /// at a text size of 200 %, 900 x 600 units are more than a 1080p screen, and a window that cannot
    /// be made smaller than its screen has its edges, and its buttons, outside it.
    /// </summary>
    private void ApplyMinimumSize()
    {
        // On Android the window is the screen, or the part of it the user gave the app.
        if (_window == null || OperatingSystem.IsAndroid() || _minimumSize is not var (width, height)) return;
        _minimumWaits = !HasItsOwnSize;
        if (_minimumWaits) { s_sizesWait = true; return; }
        float scale = InputScale;
        if (scale <= 0f) scale = 1f;
        var (mostWidth, mostHeight) = LargestSize();
        width = width <= 0 ? 0 : Math.Min(mostWidth, (int)MathF.Round(width / scale));
        height = height <= 0 ? 0 : Math.Min(mostHeight, (int)MathF.Round(height / scale));

        // No live frame from inside the changes, as in Place: the loop draws the size they end at.
        var live = LiveResizeFrame;
        LiveResizeFrame = null;
        try
        {
            int w, h, gotW, gotH;
            SDL_GetWindowMinimumSize(_window, &gotW, &gotH);
            SDL_GetWindowSize(_window, &w, &h);
            if (gotW == width && gotH == height && w >= width && h >= height) return;
            SDL_SetWindowMinimumSize(_window, width, height);
            // SDL also sets the size again: the same, or larger where the limit asks for it.
            SDL_GetWindowSize(_window, &gotW, &gotH);
            bool grows = w < width || h < height;
            (w, h) = (Math.Max(w, width), Math.Max(h, height));
            if (!grows && gotW == w && gotH == h) return;
            SetClientSize(w, h);
            UpdateSize();
            if (grows) KeepOnScreen();
            ResizePending = true;
        }
        finally { LiveResizeFrame = live; }
    }

    /// <summary>
    /// Sets the window/taskbar icon from decoded image pixels. SDL copies the
    /// surface, so the pixel buffer only needs to live for the call. On Windows
    /// the exe's embedded .ico usually already covers this; on Linux this is the
    /// only way the window manager gets an icon.
    /// </summary>
    public void SetIcon(int width, int height, ReadOnlySpan<byte> rgbaPixels)
    {
        if (_window == null || width <= 0 || height <= 0 || rgbaPixels.Length < width * height * 4)
            return;
        // The binding lacks the byte-order RGBA32 alias, so pick the packed
        // format that reads R,G,B,A in memory for this endianness.
        var format = BitConverter.IsLittleEndian
            ? SDL_PixelFormat.SDL_PIXELFORMAT_ABGR8888
            : SDL_PixelFormat.SDL_PIXELFORMAT_RGBA8888;
        fixed (byte* pixels = rgbaPixels)
        {
            var surface = SDL_CreateSurfaceFrom(width, height,
                format, (IntPtr)pixels, width * 4);
            if (surface == null) return;
            SDL_SetWindowIcon(_window, surface);
            SDL_DestroySurface(surface);
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static SDL_HitTestResult HitTestNativeCallback(SDL_Window* window, SDL_Point* area, IntPtr data)
    {
        // Exceptions out of an [UnmanagedCallersOnly] method tear down the
        // runtime, so guard against a stale/freed GCHandle — SDL can fire
        // this during window destruction after Dispose freed it.
        if (area == null || data == IntPtr.Zero)
            return SDL_HitTestResult.SDL_HITTEST_NORMAL;
        var handle = GCHandle.FromIntPtr(data);
        if (!handle.IsAllocated || handle.Target is not SDL3Window self)
            return SDL_HitTestResult.SDL_HITTEST_NORMAL;
        if (self.HitTestHandler is { } handler)
        {
            // area is in SDL window coordinates; the handler works in layout units.
            float s = self.InputScale;
            return (SDL_HitTestResult)handler((int)(area->x * s), (int)(area->y * s));
        }
        return SDL_HitTestResult.SDL_HITTEST_NORMAL;
    }

    public void SwapBuffers()
    {
        _presents++;
        // Vulkan has already presented inside Surface.Present(): the swapchain image is
        // handed to the presentation engine there, because that is where the frame's work
        // is known to be finished. There is nothing left to swap.
        if (_vulkanSurface is not null) return;
        if (_rasterSurface is not null)
        {
            PresentSoftware(_rasterSurface);
            return;
        }
        if (_filmSwaps != _filmSwapsSet) SetFilmSwaps();
        SDL_GL_SwapWindow(_window);
        _hdrOutput?.AfterSwap();
    }

    // ──── A film over the window (docs/design/TV-VIDEO.md §6 and §7) ────

    /// <summary>Whether the swaps wait for the display while a film plays (Android), and whether they
    /// were last set to.</summary>
    private bool _filmSwaps, _filmSwapsSet;

    /// <summary><c>HULTUI_VIDEO_VSYNC=0</c>: the swaps never wait, as before, to compare on a device.</summary>
    private static readonly bool FilmSwapsAllowed = Environment.GetEnvironmentVariable("HULTUI_VIDEO_VSYNC") != "0";

    /// <summary>
    /// On Android, while a film plays over the window, each swap waits for the display as Android's own
    /// default does (swap interval 1), and goes back to not waiting after.
    ///
    /// <para>Not waiting (interval 0, <see cref="CreateGLRenderer"/>) puts Android's buffer queue in its
    /// async mode, where a buffer queued before the compositor took the one before it replaces it. On a
    /// Shield at 23.976 Hz for a 23.976 fps film, two frames now and then landed between two refreshes:
    /// the older was thrown away and the newer shown for two refreshes. 511 frames of 729 reached the
    /// screen in 30 s, 42 % of the gaps 83 ms, and the stutter came and went as the film's audio clock
    /// drifted against the display's. Waiting, the queue keeps every frame in order, one a refresh;
    /// a frame that is late holds the one before it for a refresh once, and the queue then has the slack
    /// the late one made.</para>
    /// </summary>
    void IFilmWindow.FilmFrameRateChanged(double? framesPerSecond) =>
        _filmSwaps = framesPerSecond is not null && OperatingSystem.IsAndroid() && FilmSwapsAllowed;

    /// <summary>Before a swap, with the context current: the interval the film wants.</summary>
    private void SetFilmSwaps()
    {
        _filmSwapsSet = _filmSwaps;
        bool set = SDL_GL_SetSwapInterval(_filmSwaps ? 1 : 0);
        Console.Error.WriteLine(_filmSwaps
            ? $"[HultUI] a film plays: each swap waits for the display{(set ? "" : $" (refused: {GetError()})")}"
            : "[HultUI] the film went: swaps no longer wait for the display");
    }

    /// <summary>How many windows keep the display awake; SDL's switch is one for the process.</summary>
    private static int s_windowsKeepingAwake;
    private bool _keepsAwake;

    /// <summary>
    /// SDL's screen saver switch, which on Android is the activity's <c>FLAG_KEEP_SCREEN_ON</c> and on
    /// Windows the thread's execution state. HultUI lets the display sleep by default
    /// (<c>SDL_HINT_VIDEO_ALLOW_SCREENSAVER</c>, <see cref="EnsureSDLInitialized"/>) and keeps it awake only while a
    /// window says a film plays over it.
    /// </summary>
    void IFilmWindow.KeepDisplayAwake(bool awake)
    {
        if (awake == _keepsAwake) return;
        _keepsAwake = awake;
        s_windowsKeepingAwake += awake ? 1 : -1;
        if (awake && s_windowsKeepingAwake == 1) SDL_DisableScreenSaver();
        else if (!awake && s_windowsKeepingAwake == 0) SDL_EnableScreenSaver();
    }

    private bool _softwarePresentFailed;

    /// <summary>
    /// SDL's window surface as somewhere Skia can draw, or null. Asked at the start of every
    /// frame: SDL makes the surface again after a resize and frees the old one. Null when there
    /// is none, as for a minimized window, or when its pixels are in an order Skia cannot draw.
    /// </summary>
    private SkiaRasterRenderSurface.PixelTarget? WindowSurfaceTarget()
    {
        var surface = SDL_GetWindowSurface(_window);
        if (surface == null || surface->w <= 0 || surface->h <= 0 || !BitConverter.IsLittleEndian)
            return null;
        // Packed formats, read as bytes on a little-endian machine: XRGB8888 is B, G, R, X.
        SkiaSharp.SKColorType? colorType = surface->format switch
        {
            SDL_PixelFormat.SDL_PIXELFORMAT_XRGB8888 or SDL_PixelFormat.SDL_PIXELFORMAT_ARGB8888
                => SkiaSharp.SKColorType.Bgra8888,
            SDL_PixelFormat.SDL_PIXELFORMAT_XBGR8888 or SDL_PixelFormat.SDL_PIXELFORMAT_ABGR8888
                => SkiaSharp.SKColorType.Rgba8888,
            _ => null,
        };
        return colorType is { } type
            ? new(surface->pixels, surface->w, surface->h, surface->pitch, type)
            : null;
    }

    /// <summary>
    /// Shows the frame Skia drew on the CPU. On Windows SDL keeps the window surface as a GDI
    /// bitmap and draws it with BitBlt, which a remote desktop session carries well.
    /// </summary>
    private void PresentSoftware(SkiaRasterRenderSurface frame)
    {
        bool shown = frame.DrawsIntoTarget
            ? SDL_UpdateWindowSurface(_window)
            : CopyAndShow(frame);

        // Once, not every frame: a window that cannot show its frames stays black, and this says why.
        if (!shown && !_softwarePresentFailed)
        {
            _softwarePresentFailed = true;
            Console.Error.WriteLine($"[HultUI] Showing a software frame failed: {GetError()}");
        }
    }

    /// <summary>For a window surface Skia cannot draw into: copies the frame from Skia's own
    /// memory into it, converting the pixels, and shows it.</summary>
    private bool CopyAndShow(SkiaRasterRenderSurface frame)
    {
        var target = SDL_GetWindowSurface(_window);
        SDL_Surface* source = null;
        if (target != null && frame.PeekPixels(out nint pixels, out int rowBytes))
        {
            // Skia's native order in memory (BGRA on the desktop OSes; PixelColorType). Copied as
            // it is, no blending. SDL names packed formats by the 32-bit word: a little-endian
            // ARGB8888 word is B, G, R, A in memory, and ABGR8888 is R, G, B, A.
            bool bgra = frame.PixelColorType == SkiaSharp.SKColorType.Bgra8888;
            var format = (bgra, BitConverter.IsLittleEndian) switch
            {
                (true, true) => SDL_PixelFormat.SDL_PIXELFORMAT_ARGB8888,
                (true, false) => SDL_PixelFormat.SDL_PIXELFORMAT_BGRA8888,
                (false, true) => SDL_PixelFormat.SDL_PIXELFORMAT_ABGR8888,
                (false, false) => SDL_PixelFormat.SDL_PIXELFORMAT_RGBA8888,
            };
            source = SDL_CreateSurfaceFrom(frame.PixelWidth, frame.PixelHeight, format, pixels, rowBytes);
        }
        bool shown = source != null
            && SDL_SetSurfaceBlendMode(source, SDL_BLENDMODE_NONE)
            && SDL_BlitSurface(source, null, target, null)
            && SDL_UpdateWindowSurface(_window);
        if (source != null) SDL_DestroySurface(source);
        return shown;
    }

    /// <summary>
    /// Whether the display this window is on is <i>currently</i> in HDR mode.
    ///
    /// <para>Not the same question as "can the surface do HDR". A Vulkan surface lists every
    /// format and colour space the driver supports whatever the monitor is set to — the list
    /// is identical with HDR on and off, which was checked rather than assumed — so
    /// enumeration cannot answer this and phase 3 of docs/design/HDR.md needs an answer. The
    /// compositor is the only thing that knows.</para>
    ///
    /// <para><b>On Windows it is asked directly, not through SDL.</b> SDL calls a display HDR
    /// when its headroom exceeds 1, so an HDR monitor whose SDR brightness slider sits above
    /// its peak (480 nits on a 455-nit panel) read as SDR and got an 8-bit swapchain; and SDL
    /// kept saying HDR for a monitor that had just been switched out of it. See
    /// <see cref="WindowsDisplayColor.QueryHdr"/>. Elsewhere SDL's answer stands.</para>
    /// </summary>
    public bool IsHdrDisplay
    {
        get
        {
            if (_window == null) return false;
            if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22621) && _displayInformation?.Read() is { } info)
                return info.Hdr;
            if (OperatingSystem.IsWindows() && WindowsDisplayColor.QueryHdr(GetWin32Hwnd()) is { } windows)
                return windows;
            var display = SDL_GetDisplayForWindow(_window);
            if ((uint)display == 0) return false;
            var properties = SDL_GetDisplayProperties(display);
            return SDL_GetBooleanProperty(properties, SDL_PROP_DISPLAY_HDR_ENABLED_BOOLEAN, false);
        }
    }

    /// <summary>
    /// What Windows is currently drawing SDR white at, in nits, or scRGB's 80 elsewhere.
    /// The number an scRGB surface has to scale by, since scRGB's own 1.0 is 80.
    ///
    /// <para>Elsewhere is not the whole answer: on Wayland the scale is a protocol constant
    /// rather than a property of the display, so <see cref="WhiteScale"/> does not go through
    /// this. See <see cref="WaylandScRgbReferenceWhite"/>.</para>
    /// </summary>
    public float SdrWhiteLevelNits => OperatingSystem.IsWindows()
        ? WindowsDisplayColor.Query(GetWin32Hwnd())
        : ScRgbReferenceNits;

    /// <summary>scRGB's 1.0, in nits.</summary>
    private const float ScRgbReferenceNits = 80f;

    /// <summary>What the Vulkan host was last told, so a refresh that finds nothing new does
    /// nothing — it runs ten times a second on Windows.</summary>
    private (bool Hdr, float WhiteScale, float PeakNits)? _appliedDisplayColor;

    /// <summary>
    /// Re-asks the display what it is and, when the answer changed, hands it to the Vulkan host
    /// and redraws. A no-op on the GL path, which has no format to change.
    ///
    /// <para>Called on a monitor change and on SDL's HDR event, and on Windows also whenever
    /// the display's colour information changes — because nothing SDL sees announces the
    /// commonest change of all. Dragging the SDR brightness slider sends no window message
    /// whatever (a subclassed window logging every sent message saw <c>WM_DISPLAYCHANGE</c> for
    /// Win+Alt+B and nothing for the slider), so SDR windows beside this one followed it live
    /// and this one kept the old brightness until it was restarted.</para>
    ///
    /// <para>When the app or <c>HULTUI_DISPLAY_INFORMATION=1</c> turns on display-colour
    /// events (Windows 11 22H2 and later), the trigger is WinRT's
    /// <c>AdvancedColorInfoChanged</c>, which fires within milliseconds of each step of a drag —
    /// see <see cref="WindowsDisplayInformation"/>. Otherwise the display configuration is
    /// polled every 100 ms: a poll costs about 12 µs (median of 300; 69 µs at worst). An idle
    /// loop that waits for its next deadline wakes for it (<see cref="NextDisplayColorPoll"/>),
    /// ten times a second, and only for such a window. A poll a second trailed a dragged slider
    /// visibly; 100 ms still did, a little.</para>
    /// </summary>
    internal void RefreshDisplayColor()
    {
        if (_vulkanHost is not { } host) return;

        var now = ReadDisplayColor();
        if (_appliedDisplayColor == now) return;
        _appliedDisplayColor = now;

        host.DisplayPeakNits = now.PeakNits;
        host.DisplayChanged(now.Hdr, now.WhiteScale);
        // Nothing else redraws an idle window, and a change found by the poll arrives with no
        // event to cause one. The flag is the platform's way to ask for a relayout and paint.
        ResizePending = true;
    }

    // On the Stopwatch, the clock the frame loop waits on: Environment.TickCount64 moves in
    // 15.6 ms steps, and a loop woken at the deadline could still read it as not yet due.
    private static long _nextDisplayColorPoll;
    private static readonly long DisplayColorPollTicks = System.Diagnostics.Stopwatch.Frequency / 10; // 100 ms

    /// <summary>When the next display-colour poll is due, on the <see cref="System.Diagnostics.Stopwatch"/>
    /// (the system <see cref="TimeProvider"/>'s timestamps), or null when no window polls: one
    /// polls only with a Vulkan host and no display-colour event, and not while minimized or hidden. The
    /// idle frame loop waits for it; a GL window, which has no format to change, an event-driven
    /// one and a minimized one cost nothing. A minimized window is polled again by the pass its
    /// restore wakes, which pumps (and so polls, the poll being long due) before it draws.</summary>
    internal static long? NextDisplayColorPoll
    {
        get
        {
            if (!OperatingSystem.IsWindows()) return null;
            foreach (var window in _registry.Values)
                if (window._vulkanHost is not null && window._displayInformation is null && !window.IsMinimized && !window.IsHidden)
                    return _nextDisplayColorPoll;
            return null;
        }
    }

    /// <summary>Applies what the <c>DisplayInformation</c> event flagged, and polls the windows
    /// that have no such event — see <see cref="RefreshDisplayColor"/>. Windows only: Wayland's
    /// white is a protocol constant.</summary>
    private static void PollDisplayColor()
    {
        // Event-driven windows first: every pass, because the event has already said something
        // changed and the flag only makes a burst of them cost one refresh.
        foreach (var window in _registry.Values)
        {
            if (!window._displayColorDirty) continue;
            window._displayColorDirty = false;
            window.RefreshDisplayColor();
        }

        long now = System.Diagnostics.Stopwatch.GetTimestamp();
        if (now < _nextDisplayColorPoll) return;
        _nextDisplayColorPoll = now + DisplayColorPollTicks;
        foreach (var window in _registry.Values)
            if (window._displayInformation is null)
                window.RefreshDisplayColor();
    }

    /// <summary>
    /// Where SDR white sits on the scRGB scale under a Wayland compositor: 203 nits over
    /// scRGB's own 80, which is 2.5375.
    ///
    /// <para><b>A protocol constant, not a per-display query</b> — which is what makes this
    /// different from Windows. <c>color-management-v1</c> defines Windows-scRGB (what a
    /// compositor takes <c>VK_COLOR_SPACE_EXTENDED_SRGB_LINEAR_EXT</c> to be) as 1.0 = 80
    /// cd/m², and says that where a reference white must be assumed it should be 2.5375,
    /// the BT.2408 reference of 203 cd/m². The compositor then maps that onto whatever its
    /// output is actually driving SDR white at. So the number does not change with the
    /// monitor, and asking the monitor is the wrong move.</para>
    ///
    /// <para>Measured by eye against the GL window on KDE/KWin with two HDR monitors at 408
    /// and 455 nits: 1 and 2.0 are visibly dim, 5.1 (408/80) is too bright, and 2.54 matches
    /// on both. A scale proportional to the monitor's brightness would have had to differ
    /// between those two and did not — see <c>docs/design/HDR-LINUX-BRIEF.md</c>.</para>
    ///
    /// <para><b>SDL's own <c>SDR_white_level</c> is not used here.</b> Up to SDL 3.5.0-550394e
    /// (ppy.SDL3-CS 2026.320) it read 1.0 on Wayland, following the EGL convention where 1.0
    /// already <i>is</i> reference white, and feeding that in reproduced the dim picture exactly.
    /// From ea7a2da (ppy.SDL3-CS 2026.1002.1) SDL reports the output's reference luminance over
    /// 80 (libsdl-org/SDL 2a623fd22): 2.5375 where the compositor names 203 nits, but its own
    /// SDR brightness where it names that instead, which is the too-bright 5.1 above. Not yet
    /// measured on KWin, so the protocol constant stays.</para>
    /// </summary>
    private const float WaylandScRgbReferenceWhite = 2.5375f;

    /// <summary>
    /// What this display can show at its brightest, in nits, or 0 when it will not say.
    ///
    /// <para>SDL reports headroom as a multiple of SDR white rather than an absolute
    /// luminance, which turns out to be the more useful of the two: multiplied by what that
    /// SDR white is on the scRGB scale it gives an absolute peak.</para>
    ///
    /// <para><b>Which SDR white is platform-specific.</b> On Windows it is SDL's own, because
    /// headroom is SDL's peak over SDL's white and the two are one snapshot. SDL re-reads them
    /// only on a display-configuration change, which the brightness slider is not, while this
    /// window's white is polled — so mixing the two would turn a slider move from 240 to 480
    /// nits into a peak of 910 on a 455-nit panel. On Wayland the 203-nit protocol reference is
    /// used instead of SDL's white (see <c>WaylandScRgbReferenceWhite</c>); its headroom is
    /// real compositor data.</para>
    ///
    /// <para>Zero when the window is not on an HDR display or SDL has no number, and the
    /// caller then assumes rather than believes.</para>
    /// </summary>
    public float DisplayPeakNits => PeakNitsFor(IsHdrDisplay);

    private float PeakNitsFor(bool hdr)
    {
        if (_window == null || !hdr) return 0f;
        var props = SDL_GetWindowProperties(_window);
        float headroom, sdlWhite;
        fixed (byte* name = SDL_PROP_WINDOW_HDR_HEADROOM_FLOAT)
            headroom = SDL_GetFloatProperty(props, name, 0f);
        fixed (byte* name = SDL_PROP_WINDOW_SDR_WHITE_LEVEL_FLOAT)
            sdlWhite = SDL_GetFloatProperty(props, name, 0f);
        // A headroom of exactly 1 is a real answer, not a missing one: it says this display
        // peaks at its own SDR white, which the Linux machine nearly does (1.0022, 456 nits
        // over 455). Treating it as unknown would hand the producer the assumed 1000 instead —
        // the one number guaranteed to be wrong here. Below 1 is real too: SDR white set
        // brighter than the panel can go.
        if (headroom <= 0f) return 0f;
        float white = OperatingSystem.IsWindows() && sdlWhite > 0f ? sdlWhite : WhiteScale();
        return white * ScRgbReferenceNits * headroom;
    }

    /// <summary>
    /// What to multiply linear output by so 1.0 lands on the display's SDR white. Only ever
    /// applied to an scRGB swapchain — the Vulkan surface ignores it for an sRGB one, where
    /// the colour space already says what white is.
    /// </summary>
    private float WhiteScale()
    {
        if (ForcedWhiteScale is { } forced) return forced;

        if (!OperatingSystem.IsWindows()
            && string.Equals(SDL_GetCurrentVideoDriver(), "wayland", StringComparison.Ordinal))
            return WaylandScRgbReferenceWhite;

        return SdrWhiteLevelNits / ScRgbReferenceNits;
    }

    /// <summary><c>HULTUI_VULKAN_WHITE_SCALE</c>, when it holds a positive number: a white scale
    /// that wins over every source, for comparing by eye.</summary>
    private static float? ForcedWhiteScale =>
        float.TryParse(Environment.GetEnvironmentVariable("HULTUI_VULKAN_WHITE_SCALE"),
            System.Globalization.CultureInfo.InvariantCulture, out float forced) && forced > 0f
            ? forced : null;

    /// <summary>
    /// HDR state, white scale and peak for the display this window is on: from Windows' own
    /// <c>DisplayInformation</c> when display-colour events are on (Windows 11 22H2 and later,
    /// see <see cref="WindowsDisplayInformation"/>), otherwise from the display configuration
    /// and SDL.
    ///
    /// <para><c>DisplayInformation</c> gives all three in one answer, including the peak as an
    /// absolute luminance — so on that path the peak does not depend on SDL's headroom at all.
    /// An SDR display reports an SDR white that means nothing for an sRGB swapchain, so its
    /// scale is 1.</para>
    /// </summary>
    private (bool Hdr, float WhiteScale, float PeakNits) ReadDisplayColor()
    {
        if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22621)
            && _displayInformation?.Read() is { } info)
        {
            float white = ForcedWhiteScale
                ?? (info.Hdr && info.SdrWhiteNits > 0f ? info.SdrWhiteNits / ScRgbReferenceNits : 1f);
            return (info.Hdr, white, info.Hdr ? info.MaxLuminanceNits : 0f);
        }

        bool hdr = IsHdrDisplay;
        return (hdr, WhiteScale(), PeakNitsFor(hdr));
    }

    /// <summary>Windows' <c>DisplayInformation</c> for this window, when the OS has it,
    /// display-colour events are on, and this is a Vulkan window — the only kind with a format
    /// and a white scale to keep right.</summary>
    private WindowsDisplayInformation? _displayInformation;

    /// <summary>Set by the <c>DisplayInformation</c> event, cleared when the event loop applies
    /// it. The event fires once per 4-nit step of a slider drag, a few milliseconds apart, and
    /// each refresh would relayout; the flag folds a burst into one refresh per loop pass.</summary>
    private bool _displayColorDirty;
    /// <summary>
    /// Whether an sRGB window beside this one is shown through a pure 2.2 gamma — true on
    /// Wayland, where KWin does. A property of the compositor rather than of the display, so
    /// asked once. <c>HULTUI_SDR_TRANSFER=srgb</c> or <c>=2.2</c> forces either, which is how
    /// the two are compared by eye.
    /// </summary>
    private static bool SdrIsGamma22() => Environment.GetEnvironmentVariable("HULTUI_SDR_TRANSFER")?.Trim().ToLowerInvariant() switch
    {
        "srgb" => false,
        "2.2" => true,
        _ => !OperatingSystem.IsWindows()
            && string.Equals(SDL_GetCurrentVideoDriver(), "wayland", StringComparison.Ordinal),
    };

    /// <summary>
    /// Describes the graphics configuration this window actually got (not what was
    /// requested). On GL: renderer/vendor/version strings, SDL video driver, achieved
    /// swap interval, default-framebuffer MSAA samples, depth and stencil bits, and the
    /// drawable geometry. On Vulkan: the device, present mode, format and colour space, and
    /// the display's HDR state. See <see cref="IPlatformWindow.DescribeGraphics"/> for why.
    /// </summary>
    public string? DescribeGraphics()
    {
        if (_window == null) return null;

        // The Vulkan window has no GL anything to describe, and everything below would
        // either return "?" or, for MakeCurrent, take a null context into the backend.
        if (_vulkanHost is { } vulkan)
        {
            int vw = 0, vh = 0;
            SDL_GetWindowSize(_window, &vw, &vh);
            return $"video={SDL_GetCurrentVideoDriver() ?? "?"} "
                + vulkan.Describe(PixelWidth, PixelHeight, DisplayScale, RefreshRate)
                + $" hdrDisplay={(IsHdrDisplay ? "on" : "off")} sdrWhite={SdrWhiteLevelNits:0}nits window={vw}x{vh}";
        }

        if (_rasterSurface is not null)
            return $"video={SDL_GetCurrentVideoDriver() ?? "?"} software window={PixelWidth}x{PixelHeight}"
                + $" framebuffer={(_rasterSurface.DrawsIntoTarget ? "drawn" : "copied")}";

        if (_glContext == null) return null;
        SDL_GL_MakeCurrent(_window, _glContext);

        // glGetString/glGetIntegerv via SDL's proc resolver — the binding has no
        // GL wrapper, and these two calls aren't worth pulling one in for.
        string vendor = "?", renderer = "?", version = "?";
        var getString = (delegate* unmanaged<uint, byte*>)GetGLProcAddress("glGetString");
        if (getString != null)
        {
            renderer = Utf8OrFallback(getString(0x1F01)); // GL_RENDERER
            vendor = Utf8OrFallback(getString(0x1F00));   // GL_VENDOR
            version = Utf8OrFallback(getString(0x1F02));  // GL_VERSION
        }

        int samples = 0;
        var getIntegerv = (delegate* unmanaged<uint, int*, void>)GetGLProcAddress("glGetIntegerv");
        if (getIntegerv != null)
            getIntegerv(0x80A9, &samples); // GL_SAMPLES

        // The default framebuffer's real depth and stencil. Depth is asked for at 0; a driver
        // that has no stencil-only format still gives 24 here, and that costs memory per pixel.
        int depthBits = 0, stencilBits = 0;
        bool haveDepth = SDL_GL_GetAttribute(SDL_GLAttr.SDL_GL_DEPTH_SIZE, &depthBits);
        bool haveStencil = SDL_GL_GetAttribute(SDL_GLAttr.SDL_GL_STENCIL_SIZE, &stencilBits);

        // The achieved interval, not the requested one — SDL_GL_SetSwapInterval(0)
        // can fail silently (Wayland/EGL), leaving the app vsync'd without knowing.
        int swapInterval = 0;
        bool haveInterval = SDL_GL_GetSwapInterval(&swapInterval);

        int ww = 0, wh = 0;
        SDL_GetWindowSize(_window, &ww, &wh);

        string driver = SDL_GetCurrentVideoDriver() ?? "?";

        // Invariant culture: this line gets diffed across machines with
        // different locales — "scale=1,5" vs "scale=1.5" is a fake difference.
        return string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"video={driver} renderer=\"{renderer}\" vendor=\"{vendor}\" gl=\"{version}\""
            + $" swapInterval={(haveInterval ? swapInterval.ToString() : "?")} samples={samples}"
            + $" depth={(haveDepth ? depthBits.ToString() : "?")} stencil={(haveStencil ? stencilBits.ToString() : "?")}"
            + $" drawable={PixelWidth}x{PixelHeight}px window={ww}x{wh}"
            + $" density={PixelDensity} scale={DisplayScale} refresh={RefreshRate}Hz"
            + $" hdrDisplay={(IsHdrDisplay ? "on" : "off")} sdrWhite={SdrWhiteLevelNits:0}nits");
    }

    private static string Utf8OrFallback(byte* s)
        => s == null ? "?" : Marshal.PtrToStringUTF8((IntPtr)s) ?? "?";

    /// <summary>
    /// Reveals the window (created hidden). Call once, right after the first
    /// frame has been rendered and swapped, so the window's first visible
    /// composite shows real content instead of the uninitialized GL surface.
    /// No-op on subsequent calls, until <see cref="Show"/> after a <see cref="Hide"/>.
    /// </summary>
    public void EnsureShown()
    {
        if (_shown || _window == null || IsHidden) return;
        _shown = true;
        bool quietly = ShowWithoutActivation || _followsOwner;
        _followsOwner = false;
        if (quietly && OperatingSystem.IsWindows())
        {
            // The activation the show asks for is refused on this thread. Not through SDL's hint,
            // which the environment or an override can pin to activating.
            using var quiet = WindowsActivation.Refuse();
            SDL_ShowWindow(_window);
        }
        else if (quietly)
        {
            // SDL reads the hint as it shows a window. Only for this show: the app's own
            // setting, if it has one, comes back after it.
            string? before = SDL_GetHint(SDL_HINT_WINDOW_ACTIVATE_WHEN_SHOWN);
            SDL_SetHint(SDL_HINT_WINDOW_ACTIVATE_WHEN_SHOWN, "0");
            SDL_ShowWindow(_window);
            if (before is null) SDL_ResetHint(SDL_HINT_WINDOW_ACTIVATE_WHEN_SHOWN);
            else SDL_SetHint(SDL_HINT_WINDOW_ACTIVATE_WHEN_SHOWN, before);
        }
        else
        {
            SDL_ShowWindow(_window);
        }
        if (_cloaked && OperatingSystem.IsWindows())
        {
            _cloaked = false;
            WindowsPlacement.Uncloak(GetWin32Hwnd());
        }
        RaiseShown();
    }
    private bool _shown;

    /// <summary>
    /// Sets NVIDIA's one-time thread walk off while the window rests, before the user's first
    /// request can start it. The caller (<c>Application</c>) calls this once the window has shown
    /// and settled and then rests; true when it should present one more frame now.
    ///
    /// <para>NVIDIA's GL driver on Windows walks every thread on the system once per process
    /// (a Toolhelp snapshot, two passes of <c>Thread32Next</c> over the ~7,500 threads of a
    /// desktop, hundreds of <c>OpenThread</c>), on its own thread, right after the first present
    /// that follows a thread starting in the process — any thread, made after the first frame (one
    /// made before the first present does not count). The UI thread's next GL call waits it out:
    /// 55–75 ms. Left alone, that is the second frame of the first thing the user does that starts
    /// a thread: Meridian's first response (its send starts 8), a first palette open while the
    /// thread pool grows. It never comes again in the process. So a no-op thread starts and ends
    /// here, and the caller's next frame (the same picture again) sets the walk off while nothing
    /// else is drawn. The frame's present is handed on before the walk starts. Set off right
    /// after the first frame instead, the walk made the frame ~45 ms after it wait, which in
    /// Junction was the first frame of the repository view.</para>
    ///
    /// <para>Only the first GL window of the process, only on Windows, only when the driver is
    /// NVIDIA's: Vulkan has no walk, and other drivers were not seen to make one.</para>
    /// </summary>
    internal bool StartDriverThreadWalk()
    {
        if (!WantsDriverThreadWalk) return false;
        s_driverThreadWalkStarted = true;
        var thread = new Thread(static () => { }) { IsBackground = true };
        thread.Start();
        thread.Join();
        return true;
    }

    /// <summary>Whether <see cref="StartDriverThreadWalk"/> would set the walk off: a GL window on
    /// NVIDIA's driver, on Windows, in a process that has not set it off yet.</summary>
    internal bool WantsDriverThreadWalk =>
        !s_driverThreadWalkStarted && _nvidiaGL && _glContext != null && OperatingSystem.IsWindows();

    /// <summary>The GL driver is NVIDIA's (GL_VENDOR), read once when the context is made, on Windows.</summary>
    private bool _nvidiaGL;

    /// <summary>The driver's thread walk was set off (<see cref="StartDriverThreadWalk"/>); once a process.</summary>
    private static bool s_driverThreadWalkStarted;

    /// <summary>Frames presented, for the live-resize watch to tell whether its call drew one.</summary>
    private long _presents;

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern int ValidateRect(nint hwnd, nint rect);

    public void SetCursor(CursorImage image)
    {
        if (_currentCursor == CursorType.Image && ReferenceEquals(image, _currentImage)) return;

        if (!_imageCursors.TryGetValue(image, out var sdlCursor))
        {
            sdlCursor = CreateImageCursor(image);
            // SDL could not make it (no colour cursors on this video driver): the arrow, as
            // IPlatformWindow promises, rather than whatever was on screen before.
            if (sdlCursor == 0)
            {
                SetCursor(CursorType.Default);
                return;
            }
            _imageCursors[image] = sdlCursor;
        }

        var previous = _currentCursor;
        _currentCursor = CursorType.Image;
        _currentImage = image;
        if (previous == CursorType.None) SDL_ShowCursor();
        SDL_SetCursor((SDL_Cursor*)sdlCursor);

        // After the new one is on screen, so none of those destroyed is the cursor in use.
        if (_imageCursors.Count > ImageCursorLimit)
            DestroyImageCursors(keep: image);
    }

    private static nint CreateImageCursor(CursorImage image)
    {
        // RGBA in memory, as Window.SetIcon: the packed format that reads that way here.
        var format = BitConverter.IsLittleEndian
            ? SDL_PixelFormat.SDL_PIXELFORMAT_ABGR8888
            : SDL_PixelFormat.SDL_PIXELFORMAT_RGBA8888;
        fixed (byte* pixels = image.Pixels)
        {
            var surface = SDL_CreateSurfaceFrom(image.Width, image.Height, format, (IntPtr)pixels, image.Width * 4);
            if (surface == null) return 0;
            // SDL copies the pixels into the cursor, so the surface can go at once.
            var cursor = (nint)SDL_CreateColorCursor(surface, image.HotspotX, image.HotspotY);
            SDL_DestroySurface(surface);
            return cursor;
        }
    }

    private void DestroyImageCursors(CursorImage? keep)
    {
        foreach (var (image, cursor) in _imageCursors.ToArray())
        {
            if (ReferenceEquals(image, keep)) continue;
            SDL_DestroyCursor((SDL_Cursor*)cursor);
            _imageCursors.Remove(image);
        }
    }

    public void SetCursor(CursorType cursor)
    {
        if (cursor == _currentCursor) return;
        var previous = _currentCursor;
        _currentCursor = cursor;
        _currentImage = null;

        // None hides the cursor rather than naming a shape; any other shows it again.
        if (cursor == CursorType.None)
        {
            SDL_HideCursor();
            return;
        }
        if (previous == CursorType.None) SDL_ShowCursor();

        if (!_cursorCache.TryGetValue(cursor, out var sdlCursor))
        {
            sdlCursor = (nint)SDL_CreateSystemCursor(MapCursorType(cursor));
            _cursorCache[cursor] = sdlCursor;
        }

        SDL_SetCursor((SDL_Cursor*)sdlCursor);
    }

    public string? GetClipboardText()
    {
        return SDL_GetClipboardText();
    }

    public void SetClipboardText(string text)
    {
        var bytes = MarshalUtf8(text);
        fixed (byte* ptr = bytes)
        {
            SDL_SetClipboardText(ptr);
        }
    }

    public void StartTextInput() => StartTextInput(TextInputKind.Text, multiline: false);

    public void StartTextInput(TextInputKind kind) => StartTextInput(kind, multiline: false);

    /// <summary>
    /// Text input for a field of <paramref name="kind"/>, as SDL's text-input properties
    /// (docs/design/SOFT-KEYBOARD.md §2): the type, capitalization, correction and lines, which
    /// pick a phone's keyboard, and Android's own input type where SDL has no type for the kind.
    /// The lines are always said: SDL takes a field to be multiline unless told, and Android's
    /// keyboard then shows a new-line key on a one-line field. A switch restarts input on the
    /// desktop, because SDL's Windows backend arms its input method only on a start. On Android
    /// no start reaches a keyboard already up: SDL sends the type to Java only when it shows the
    /// keyboard, which it skips while the keyboard is shown, and a stop first does not help, as the
    /// hide is asynchronous. So focus moved from a text field to a number field kept the letters
    /// (measured on the emulator). There <see cref="TextInputSwitched"/> hands
    /// HultUI.Platform.Android the new Android input type, as SDL would have made it
    /// (<see cref="AndroidInputType"/>), to give SDL's Java and restart the keyboard's input with.
    /// A password goes to SDL as <c>TEXT_PASSWORD_HIDDEN</c>, which its Wayland
    /// backend hands the input method as the password purpose; its Windows backend ignores the
    /// type, so <see cref="KeepInputMethodOut"/> does what a native password box does there.
    /// </summary>
    public void StartTextInput(TextInputKind kind, bool multiline)
    {
        // SDL stops input by itself where the system puts the keyboard away (Android's Back, through
        // SDL's nativeKeyboardFocusLost), and ours stayed on: a start for the same field returned
        // here, and the keyboard never came back for it.
        bool on = _textInputActive && SDL_TextInputActive(_window);
        if (on && _textInputKind == kind && _textInputMultiline == multiline) return;
        bool switching = on;
        if (switching && !OperatingSystem.IsAndroid()) SDL_StopTextInput(_window);
        _textInputActive = true;
        _textInputKind = kind;
        _textInputMultiline = multiline;

        var (type, caps, correct, _) = TextInputProperties(kind);
        // SDL copies the properties into the window, so they are ours to destroy.
        var props = SDL_CreateProperties();
        fixed (byte* name = SDL_PROP_TEXTINPUT_TYPE_NUMBER)
            SDL_SetNumberProperty(props, name, (long)type);
        fixed (byte* name = SDL_PROP_TEXTINPUT_CAPITALIZATION_NUMBER)
            SDL_SetNumberProperty(props, name, (long)caps);
        fixed (byte* name = SDL_PROP_TEXTINPUT_AUTOCORRECT_BOOLEAN)
            SDL_SetBooleanProperty(props, name, correct);
        fixed (byte* name = SDL_PROP_TEXTINPUT_MULTILINE_BOOLEAN)
            SDL_SetBooleanProperty(props, name, multiline);
        // Android's input type always HultUI's own (AndroidInputType): SDL's says auto-complete
        // wherever it says correct, which tells a keyboard the app shows the suggestions. Only Android
        // reads it.
        fixed (byte* name = SDL_PROP_TEXTINPUT_ANDROID_INPUTTYPE_NUMBER)
            SDL_SetNumberProperty(props, name, AndroidInputType(kind, multiline));
        SDL_StartTextInputWithProperties(_window, props);
        SDL_DestroyProperties(props);
        KeepInputMethodOut();
        if (switching && TextInputSwitched is { } switched)
            switched(AndroidInputType(kind, multiline), _textInputArea);
    }

    /// <summary>
    /// Raised on the UI thread after input switched to another kind of field while it was on,
    /// with Android's input type for the new field and the text-input area in window pixels.
    /// HultUI.Platform.Android hands both to SDL's Java and restarts the keyboard's input there
    /// (see <see cref="StartTextInput(TextInputKind, bool)"/>).
    /// </summary>
    internal static Action<int, SDL_Rect>? TextInputSwitched { get; set; }

    /// <summary>
    /// The focused field's text and selection, for an input method that keeps a copy of it
    /// (<see cref="ITextInputHost.SyncTextInput"/>): on Android, through <see cref="TextInputSynced"/>,
    /// with the last keyboard edit taken, so the keyboard lets go of a word older than an edit still
    /// on its way (docs/design/SOFT-KEYBOARD.md §11). Nothing elsewhere: SDL's desktop input methods
    /// ask the app for nothing.
    /// </summary>
    public void SyncTextInput(string? text, int selectionStart, int selectionEnd)
    {
        if (TextInputSynced is { } synced)
            synced(text, selectionStart, selectionEnd, Volatile.Read(ref _inputMethodEditsTaken));
    }

    /// <summary>
    /// Raised on the UI thread with a field's text (null for one the keyboard is not to know), its
    /// anchor and caret, and the number of the last keyboard edit taken. HultUI.Platform.Android hands
    /// them to its keyboard view.
    /// </summary>
    internal static Action<string?, int, int, int>? TextInputSynced { get; set; }

    // The keyboard's edits on their way from Android's UI thread, by number, each with an event of
    // this type in SDL's queue behind the keys SDL sent for it.
    private static uint _inputMethodEditEventType;
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<int, InputEvent.InputMethodEditInput> _inputMethodEdits = new();
    private static int _inputMethodEditsTaken;

    /// <summary>
    /// An edit the keyboard made in its copy of the field, <paramref name="seq"/> counting them from
    /// 1, on the text it was told (<paramref name="baseLength"/> long, with Java's hash
    /// <paramref name="baseHash"/>). Android's UI thread: it goes to the window with text input on
    /// through SDL's queue, so it comes after the keys SDL sent before it.
    /// </summary>
    internal static void PostInputMethodEdit(int seq, int baseLength, int baseHash, int start, int end, string text,
        int selectionStart, int selectionEnd)
    {
        _inputMethodEdits[seq] = new InputEvent.InputMethodEditInput(start, end, text, selectionStart, selectionEnd,
            baseLength, baseHash);
        SDL_Event evt = default;
        evt.type = _inputMethodEditEventType;
        evt.user.code = seq;
        if (_inputMethodEditEventType != 0 && SDL_PushEvent(&evt)) return;
        // Lost: taken all the same, or the keyboard would let go of every word after it.
        if (_inputMethodEdits.TryRemove(seq, out _)) TakeInputMethodEdit(seq);
    }

    /// <summary>Counts edit <paramref name="seq"/> taken, from either thread.</summary>
    private static void TakeInputMethodEdit(int seq)
    {
        int seen;
        do seen = Volatile.Read(ref _inputMethodEditsTaken);
        while (seq > seen && Interlocked.CompareExchange(ref _inputMethodEditsTaken, seq, seen) != seen);
    }

    /// <summary>Hands edit <paramref name="seq"/> to the window with text input on; dropped when none
    /// has it. Taken first, so a word the window gives during it counts it.</summary>
    private static void DispatchInputMethodEdit(int seq)
    {
        if (!_inputMethodEdits.TryRemove(seq, out var edit)) return;
        TakeInputMethodEdit(seq);
        foreach (var window in _registry.Values)
        {
            if (!window._textInputActive) continue;
            window.InputReceived?.Invoke(edit);
            return;
        }
    }

    /// <summary>The text-input area last given to SDL, in window coordinates.</summary>
    private SDL_Rect _textInputArea;

    /// <summary>
    /// Android's <c>InputType</c> bits for a kind, which <see cref="StartTextInput(TextInputKind, bool)"/>
    /// gives SDL as Android's own: as SDL's <c>Android_ShowScreenKeyboard</c> makes them from the other
    /// properties (Android's own bits where <see cref="TextInputProperties"/> has them, else the class
    /// and variation for SDL's type, the capitalization, auto-correct with correction, and multi-line),
    /// but never <c>TYPE_TEXT_FLAG_AUTO_COMPLETE</c>, which SDL adds with correction. That flag says the
    /// app shows its own completions and the keyboard should not show candidates. Gboard shows them
    /// anyway; SwiftKey offered none and took no swipe on a Galaxy S25, the likely reason
    /// (docs/design/SOFT-KEYBOARD.md §12). A one-line text field is <c>0xc001</c>; SDL made it
    /// <c>0x1c001</c>, as the emulator's keyboard reported.
    /// </summary>
    internal static int AndroidInputType(TextInputKind kind, bool multiline)
    {
        var (type, caps, correct, android) = TextInputProperties(kind);
        if (android != 0) return android;
        const int ClassText = 0x1, ClassNumber = 0x2;
        int bits = type switch
        {
            SDL_TextInputType.SDL_TEXTINPUT_TYPE_TEXT_NAME => ClassText | 0x60,          // PERSON_NAME
            SDL_TextInputType.SDL_TEXTINPUT_TYPE_TEXT_EMAIL => ClassText | 0x20,         // EMAIL_ADDRESS
            SDL_TextInputType.SDL_TEXTINPUT_TYPE_TEXT_PASSWORD_HIDDEN => ClassText | 0x80,   // PASSWORD
            SDL_TextInputType.SDL_TEXTINPUT_TYPE_TEXT_PASSWORD_VISIBLE => ClassText | 0x90,  // VISIBLE_PASSWORD
            SDL_TextInputType.SDL_TEXTINPUT_TYPE_NUMBER => ClassNumber,
            SDL_TextInputType.SDL_TEXTINPUT_TYPE_NUMBER_PASSWORD_HIDDEN => ClassNumber | 0x10,   // NUMBER_PASSWORD
            SDL_TextInputType.SDL_TEXTINPUT_TYPE_NUMBER_PASSWORD_VISIBLE => ClassNumber,
            _ => ClassText,   // TEXT and USERNAME: NORMAL
        };
        bits |= caps switch
        {
            SDL_Capitalization.SDL_CAPITALIZE_LETTERS => 0x1000,     // CAP_CHARACTERS
            SDL_Capitalization.SDL_CAPITALIZE_WORDS => 0x2000,       // CAP_WORDS
            SDL_Capitalization.SDL_CAPITALIZE_SENTENCES => 0x4000,   // CAP_SENTENCES
            _ => 0,
        };
        if (correct) bits |= 0x8000;             // AUTO_CORRECT
        if (multiline) bits |= 0x20000;          // MULTI_LINE
        return bits;
    }

    /// <summary>
    /// SDL's type, capitalization and correction for a kind (SOFT-KEYBOARD.md §2's table), and
    /// Android's <c>InputType</c> bits for the kinds SDL has no type for (0 for none). Android's
    /// bits replace everything else there, so they carry no-suggestions themselves.
    /// </summary>
    internal static (SDL_TextInputType Type, SDL_Capitalization Caps, bool Correct, int Android) TextInputProperties(TextInputKind kind)
    {
        // android.text.InputType
        const int ClassText = 0x1, ClassNumber = 0x2, ClassPhone = 0x3;
        const int NumberSigned = 0x1000, NumberDecimal = 0x2000;
        const int TextUri = 0x10, TextNoSuggestions = 0x80000;
        return kind switch
        {
            TextInputKind.Password => (SDL_TextInputType.SDL_TEXTINPUT_TYPE_TEXT_PASSWORD_HIDDEN, SDL_Capitalization.SDL_CAPITALIZE_NONE, false, 0),
            TextInputKind.Number => (SDL_TextInputType.SDL_TEXTINPUT_TYPE_NUMBER, SDL_Capitalization.SDL_CAPITALIZE_NONE, false, ClassNumber),
            TextInputKind.Decimal => (SDL_TextInputType.SDL_TEXTINPUT_TYPE_NUMBER, SDL_Capitalization.SDL_CAPITALIZE_NONE, false, ClassNumber | NumberDecimal | NumberSigned),
            TextInputKind.Phone => (SDL_TextInputType.SDL_TEXTINPUT_TYPE_TEXT, SDL_Capitalization.SDL_CAPITALIZE_NONE, false, ClassPhone),
            TextInputKind.Email => (SDL_TextInputType.SDL_TEXTINPUT_TYPE_TEXT_EMAIL, SDL_Capitalization.SDL_CAPITALIZE_NONE, false, 0),
            TextInputKind.Url => (SDL_TextInputType.SDL_TEXTINPUT_TYPE_TEXT, SDL_Capitalization.SDL_CAPITALIZE_NONE, false, ClassText | TextUri | TextNoSuggestions),
            TextInputKind.Username => (SDL_TextInputType.SDL_TEXTINPUT_TYPE_TEXT_USERNAME, SDL_Capitalization.SDL_CAPITALIZE_NONE, false, 0),
            TextInputKind.Name => (SDL_TextInputType.SDL_TEXTINPUT_TYPE_TEXT_NAME, SDL_Capitalization.SDL_CAPITALIZE_WORDS, false, 0),
            TextInputKind.Search => (SDL_TextInputType.SDL_TEXTINPUT_TYPE_TEXT, SDL_Capitalization.SDL_CAPITALIZE_NONE, true, 0),
            _ => (SDL_TextInputType.SDL_TEXTINPUT_TYPE_TEXT, SDL_Capitalization.SDL_CAPITALIZE_SENTENCES, true, 0),
        };
    }

    /// <summary>
    /// On Windows, while a password field has input, the window has no input context: no
    /// composition, and nothing for an input method to learn — what an <c>ES_PASSWORD</c> edit
    /// control does for itself. SDL associates its context again whenever the window regains
    /// keyboard focus, so the focus-gained event calls this too.
    /// </summary>
    private void KeepInputMethodOut()
    {
        if (OperatingSystem.IsWindows() && _textInputActive && _textInputKind == TextInputKind.Password)
            WindowsInputMethod.Detach(GetWin32Hwnd());
    }

    public void StopTextInput()
    {
        if (!_textInputActive) return;
        _textInputActive = false;
        SDL_StopTextInput(_window);
    }

    public void SetTextInputArea(Rect caretRect, int cursorOffset)
    {
        // caretRect is in layout units; SDL wants window coordinates, which on Android it hands to
        // the view system as its own (ViewScale).
        float toWindow = 1f / ViewScale;
        var rect = new SDL_Rect
        {
            x = (int)(caretRect.X * toWindow),
            y = (int)(caretRect.Y * toWindow),
            w = Math.Max(1, (int)(caretRect.Width * toWindow)),
            h = Math.Max(1, (int)(caretRect.Height * toWindow))
        };
        _textInputArea = rect;
        SDL_SetTextInputArea(_window, &rect, cursorOffset);
    }

    public void ClearComposition() => SDL_ClearComposition(_window);

    private static SDL_SystemCursor MapCursorType(CursorType cursor) => cursor switch
    {
        CursorType.Pointer => SDL_SystemCursor.SDL_SYSTEM_CURSOR_POINTER,
        CursorType.Text => SDL_SystemCursor.SDL_SYSTEM_CURSOR_TEXT,
        CursorType.Crosshair => SDL_SystemCursor.SDL_SYSTEM_CURSOR_CROSSHAIR,
        CursorType.Move => SDL_SystemCursor.SDL_SYSTEM_CURSOR_MOVE,
        CursorType.ResizeNS => SDL_SystemCursor.SDL_SYSTEM_CURSOR_NS_RESIZE,
        CursorType.ResizeEW => SDL_SystemCursor.SDL_SYSTEM_CURSOR_EW_RESIZE,
        CursorType.ResizeNESW => SDL_SystemCursor.SDL_SYSTEM_CURSOR_NESW_RESIZE,
        CursorType.ResizeNWSE => SDL_SystemCursor.SDL_SYSTEM_CURSOR_NWSE_RESIZE,
        CursorType.NotAllowed => SDL_SystemCursor.SDL_SYSTEM_CURSOR_NOT_ALLOWED,
        CursorType.Wait => SDL_SystemCursor.SDL_SYSTEM_CURSOR_WAIT,
        CursorType.Progress => SDL_SystemCursor.SDL_SYSTEM_CURSOR_PROGRESS,
        CursorType.ColResize => SDL_SystemCursor.SDL_SYSTEM_CURSOR_EW_RESIZE,
        CursorType.RowResize => SDL_SystemCursor.SDL_SYSTEM_CURSOR_NS_RESIZE,
        _ => SDL_SystemCursor.SDL_SYSTEM_CURSOR_DEFAULT
    };

    /// <summary>
    /// Updates cached size fields from SDL. Returns true if the size actually changed.
    /// </summary>
    internal bool UpdateSize()
    {
        int pw, ph;
        SDL_GetWindowSizeInPixels(_window, &pw, &ph);

        // Pixel density (pixel_size / window_size) only tells us how many
        // physical pixels back a window coordinate — on Windows it is 1.0 at
        // every scale. DisplayScale carries the OS DPI preference (1.5 at
        // 150%, etc.); laying out in DIP units and scaling the canvas by it is
        // what makes the UI grow with the monitor's scaling setting instead of
        // rendering 1:1 in raw pixels.
        float density = SDL_GetWindowPixelDensity(_window);
        float displayScale = SDL_GetWindowDisplayScale(_window);
        if (density <= 0f) density = 1f;
        if (displayScale <= 0f) displayScale = 1f;

        // Re-read here because this runs on every display change as well as every resize.
        // The desktop's mode, not the "current" one: they differ only under an exclusive
        // fullscreen mode, which HultUI never sets (its fullscreen is a window over the
        // monitor), and asking for the current mode makes SDL list every mode the display
        // offers first. The first time per display that took 115 ms on a 4K HDR monitor,
        // on the way to the first frame — a quarter of the app's start-up.
        var mode = SDL_GetDesktopDisplayMode(SDL_GetDisplayForWindow(_window));
        RefreshRate = PlatformRefreshRate is > 0f and var platformRate ? platformRate
            : mode is not null && mode->refresh_rate > 0f ? mode->refresh_rate : 0f;

        if (pw == PixelWidth && ph == PixelHeight
            && density == PixelDensity && displayScale == _osDisplayScale)
            return false;

        // The window moved to a monitor with a different scaling setting, but
        // its physical pixel size stayed the same — so the DIP viewport (and
        // thus the amount of visible content) would jump. Resize to keep the
        // DIP size constant, the standard DPI-change behavior. We only correct
        // this when the pixel size was left untouched; if the platform already
        // resized the window for the new scale, the DIP size is preserved and
        // there's nothing to do. Skipped while maximized (the OS owns the size), while
        // full screen (the display does) and on the first sync (PixelWidth == 0, handled
        // by the constructor). On Windows also while minimized: it takes no size then, and
        // gets it once it is back, as from maximized (_ownSizeWaits).
        // Never on Wayland, where the compositor owns this and we make it worse.
        //
        // A window on a mixed-scale desktop arrives as two events, not one: SDL creates it
        // believing the scale of one output, the compositor places it on another, and the
        // pixel size changes first with the scale following in a second event. That second
        // event looks exactly like a pure DPI change, so this branch "preserved" a DIP size
        // that was already wrong — derived from the new pixels over the stale scale — and
        // shrank a 500x300 window to 333x200. Six launches out of six on KDE with outputs at
        // 1.0 and 1.5. It is not a Vulkan or an HDR problem: GL did the same.
        //
        // Wayland window coordinates are logical already, so the compositor preserves the
        // logical size across an output change without being asked. There is nothing here
        // for this branch to fix and one thing for it to break.
        bool rescaled = displayScale != _osDisplayScale && PixelWidth > 0;
        bool scaleOnlyChange = rescaled && pw == PixelWidth && ph == PixelHeight
            && (OperatingSystem.IsWindows() ? HasItsOwnSize : !IsMaximized && !IsFullscreen)
            && !string.Equals(SDL_GetCurrentVideoDriver(), "wayland", StringComparison.Ordinal);
        float prevLayoutW = LayoutWidth;
        float prevLayoutH = LayoutHeight;

        PixelWidth = pw;
        PixelHeight = ph;
        PixelDensity = density;
        _osDisplayScale = displayScale;
        DisplayScale = WantedDisplayScale;
        EventTranslator.InputScale = ViewScale;

        if (scaleOnlyChange)
        {
            // Resize to preserve the DIP viewport. SDL_SetWindowSize takes
            // window coordinates (pixels / density); the resulting resize event
            // re-enters with the new pixel size (scale now unchanged, so no
            // further resize). Re-query so the surface below matches this pass.
            int w = (int)MathF.Round(prevLayoutW / InputScale), h = (int)MathF.Round(prevLayoutH / InputScale);
            if (OperatingSystem.IsWindows() && _customFrame is { } frame)
            {
                frame.ClientSizeFromSdl = (w, h);
                SDL_SetWindowSize(_window, w, h);
                frame.ClientSizeFromSdl = null;
            }
            else
            {
                // SDL keeps to the minimum size, which is still the one for the scale before.
                int leastW, leastH;
                SDL_GetWindowMinimumSize(_window, &leastW, &leastH);
                if (leastW > w || leastH > h)
                {
                    SDL_SetWindowMinimumSize(_window, Math.Min(leastW, w), Math.Min(leastH, h));
                    ApplyMinimumSizeLater();
                }
                SDL_SetWindowSize(_window, w, h);
            }
            SDL_GetWindowSizeInPixels(_window, &pw, &ph);
            PixelWidth = pw;
            PixelHeight = ph;
        }

        if (OperatingSystem.IsWindows())
        {
            if (HasItsOwnSize)
            {
                if (!_ownSizeWaits) _ownSize = (pw, ph, displayScale);
            }
            else if (rescaled && _ownSize.Scale > 0f)
            {
                if (IsFullscreen) SetFullscreenReturn();
                else _ownSizeWaits = s_sizesWait = true;
            }
        }

        ActiveSurface?.Resize(pw, ph, DisplayScale);
        return true;
    }

    private static SDL_WindowID ExtractWindowId(SDL_Event* evt)
    {
        return evt->type switch
        {
            (uint)SDL_EventType.SDL_EVENT_MOUSE_BUTTON_DOWN or
            (uint)SDL_EventType.SDL_EVENT_MOUSE_BUTTON_UP => evt->button.windowID,
            (uint)SDL_EventType.SDL_EVENT_MOUSE_MOTION => evt->motion.windowID,
            (uint)SDL_EventType.SDL_EVENT_MOUSE_WHEEL => evt->wheel.windowID,
            (uint)SDL_EventType.SDL_EVENT_FINGER_DOWN or
            (uint)SDL_EventType.SDL_EVENT_FINGER_UP or
            (uint)SDL_EventType.SDL_EVENT_FINGER_MOTION or
            (uint)SDL_EventType.SDL_EVENT_FINGER_CANCELED => evt->tfinger.windowID,
            (uint)SDL_EventType.SDL_EVENT_PEN_PROXIMITY_OUT => evt->pproximity.windowID,
            (uint)SDL_EventType.SDL_EVENT_PEN_DOWN or
            (uint)SDL_EventType.SDL_EVENT_PEN_UP => evt->ptouch.windowID,
            (uint)SDL_EventType.SDL_EVENT_PEN_BUTTON_DOWN or
            (uint)SDL_EventType.SDL_EVENT_PEN_BUTTON_UP => evt->pbutton.windowID,
            (uint)SDL_EventType.SDL_EVENT_PEN_MOTION => evt->pmotion.windowID,
            (uint)SDL_EventType.SDL_EVENT_PEN_AXIS => evt->paxis.windowID,
            (uint)SDL_EventType.SDL_EVENT_WINDOW_MOUSE_LEAVE => evt->window.windowID,
            (uint)SDL_EventType.SDL_EVENT_KEY_DOWN or
            (uint)SDL_EventType.SDL_EVENT_KEY_UP => evt->key.windowID,
            (uint)SDL_EventType.SDL_EVENT_TEXT_INPUT => evt->text.windowID,
            (uint)SDL_EventType.SDL_EVENT_TEXT_EDITING => evt->edit.windowID,
            (uint)SDL_EventType.SDL_EVENT_DROP_BEGIN or
            (uint)SDL_EventType.SDL_EVENT_DROP_FILE or
            (uint)SDL_EventType.SDL_EVENT_DROP_TEXT or
            (uint)SDL_EventType.SDL_EVENT_DROP_COMPLETE or
            (uint)SDL_EventType.SDL_EVENT_DROP_POSITION => evt->drop.windowID,
            _ => default
        };
    }

    /// <summary>
    /// Starts loading the OpenGL driver on a worker thread and builds the (GL-free)
    /// text pipeline the platform's windows will share, so both overlap with whatever the
    /// caller does next. No-op unless <c>HULTUI_GL_PRELOAD=1</c>; calling it twice is
    /// harmless. Must be called on the main thread — it initialises SDL's video
    /// subsystem first, which SDL requires there.
    /// </summary>
    public static void BeginPreload()
    {
        if (_preloadStarted) return;
        if (Environment.GetEnvironmentVariable("HULTUI_GL_PRELOAD") != "1") return;
        // Nothing to warm: a Vulkan window never loads the GL driver at start-up (only for its
        // first video frame), so preloading it would be pure cost — and Reel turns the preload
        // on by itself on Windows. A software window never loads it at all.
        if (UseVulkan || UseSoftware) return;
        _preloadStarted = true;

        EnsureSDLInitialized();

        _glPreload = Task.Run(() =>
        {
            // A preload that fails is not an error to propagate: the constructor falls
            // through to SDL_CreateWindow, which loads the driver itself and reports the
            // real failure with the window it couldn't create.
            try
            {
                bool ok = SDL_GL_LoadLibrary((byte*)null);
                StartupTrace.Mark(ok ? "gl-driver loaded (worker)" : "gl-driver load FAILED (worker)");
                return ok;
            }
            catch (Exception ex)
            {
                StartupTrace.Mark($"gl-driver load threw: {ex.GetType().Name}");
                return false;
            }
        });

        // Main-thread work that has no business waiting for a GPU: the font manager,
        // the family lookup and the metrics path. The platform shares this pipeline between
        // its windows instead of building one.
        var text = new SkiaTextServices();
        text.Warm();
        _preloadedText = text;
        StartupTrace.Mark("text pipeline warm");
    }

    /// <summary>The preloaded text pipeline, handed over once: to the platform, which shares
    /// it between all its windows, or to a window built without the platform.</summary>
    internal static SkiaTextServices? TakePreloadedText()
        => Interlocked.Exchange(ref _preloadedText, null);

    /// <summary>
    /// Waits for <see cref="BeginPreload"/>'s driver load. On failure the wait is
    /// still correct to fall through: SDL_CreateWindow will retry the load itself and
    /// report the real error.
    /// </summary>
    private static void JoinPreload()
    {
        if (_glPreload is not { } preload) return;
        _glPreload = null;
        preload.Wait();
        StartupTrace.Mark("gl-driver join");
    }

    internal static void EnsureSDLInitialized()
    {
        if (_sdlInitialized) return;
        _sdlInitialized = true;

        // Tell SDL the app renders the IME composition (preedit) itself. Without
        // this, SDL leaves composition to the OS's native overlay, which never
        // appears because we draw our own text via Skia — so the candidate
        // window shows but the inline preedit does not. With it, SDL delivers
        // the composition as SDL_EVENT_TEXT_EDITING events for inline drawing,
        // while the native candidate list stays (we don't claim "candidates").
        // Must be set before text input starts.
        SDL_SetHint(SDL_HINT_IME_IMPLEMENTED_UI, "composition");

        // Deliver the click that focuses a background window to the app, instead of
        // eating it. SDL's default swallows the activating click, so a click into an
        // inactive window only raises it and the control under the cursor never fires
        // — the user has to click a second time. With click-through the same click
        // both focuses the window and hits the control, as users expect.
        SDL_SetHint(SDL_HINT_MOUSE_FOCUS_CLICKTHROUGH, "1");

        // A request to close the last window is only that: no quit with it. By default SDL sends
        // SDL_EVENT_QUIT along with the last window's close request, in the same poll, so an app
        // that kept the window open (Window.CloseRequested, unsaved work) was quit anyway. The
        // application ends when its last window has closed (Application.IsRunning). A quit SDL
        // sends for anything else (Cmd+Q, SIGTERM, the session ending) still comes.
        SDL_SetHint(SDL_HINT_QUIT_ON_LAST_WINDOW_CLOSE, "0");

        // Fingers are touch pointers, on every platform, a desktop touchscreen too
        // (docs/design/POINTER-IDENTITY.md §5): SDL makes no mouse from a finger, and the window
        // maps a primary finger onto the mouse's paths itself, with the touch rules. A pen makes no
        // finger either, nor does the mouse: each would press twice. SDL goes on making a mouse of a
        // pen, which keeps the cursor right, and PenEvents drops it (docs/design/PEN.md).
        SDL_SetHint(SDL_HINT_TOUCH_MOUSE_EVENTS, "0");
        SDL_SetHint(SDL_HINT_MOUSE_TOUCH_EVENTS, "0");
        SDL_SetHint(SDL_HINT_PEN_TOUCH_EVENTS, "0");

        // The display sleeps as the system decides, unless a film plays. SDL's default turns the screen
        // saver off at SDL_Init for good: a Shield never went to sleep while Aperture was open, paused
        // or on its Home page, and on a desktop every HultUI app held the monitor awake. A window
        // asks for the display while a film plays over it (IFilmWindow.KeepDisplayAwake).
        SDL_SetHint(SDL_HINT_VIDEO_ALLOW_SCREENSAVER, "1");

        // Windows only: no 1 ms timer resolution for the life of the process, which SDL asks for
        // by default; the frame loop's waits ask for it while frames are paced (SdlTimerResolution).
        SdlTimerResolution.AtRest();

        // Android: SDL must not park its thread, which is HultUI's UI thread, while the app is in
        // the background. Parked, nothing posted to the UI thread ran there: a network reply, a
        // timer, the media layer's events, and later audio with the screen locked. HultUI's own
        // background gate (Application.InBackground) keeps it off the GPU instead. Measured on the
        // emulator: a 1 s ticker ran 0 times in 7.4 s away with SDL's default and 7 times with
        // this, no frame drawn, no GL error (docs/design/APP-LIFECYCLE.md §2 item 8).
        if (OperatingSystem.IsAndroid())
        {
            SDL_SetHint(SDL_HINT_ANDROID_BLOCK_ON_PAUSE, "0");
            // Back as a key (KeyCode.Back), so the app hears it: a menu or dialog closes, a page
            // goes back. Untrapped, Android's own Back left the app with a menu still open. When
            // nothing takes it, the window hands it back to the system (Application.SystemBack,
            // set by HultUI.Platform.Android's activity). docs/design/ANDROID-PLATFORM.md §4.
            SDL_SetHint(SDL_HINT_ANDROID_TRAP_BACK_BUTTON, "1");
        }

        if (!SDL_Init(SDL_InitFlags.SDL_INIT_VIDEO))
            throw new InvalidOperationException($"SDL_Init failed: {GetError()}");
        StartupTrace.Mark("SDL_Init");

        // Android: no poll sentinel. SDL 3.5.0 as ppy.SDL3-CS 2026.1002.1 ships it (ea7a2da) pumps on
        // every pass of its Android wait, the pump puts a fresh sentinel in the queue, and adding
        // an event wakes the wait it is in. SDL_WaitEventTimeout never slept: HultUI's UI thread
        // took a whole core while the app sat idle (a Galaxy S25 and the emulator alike, the
        // frame loop parked all the while). SDL fixed it upstream in 8dc8694 ("Don't wake up for
        // poll sentinel events"). HultUI's event loop does not use the sentinel: SDL_PollEvent
        // then ends a pass when the queue is empty, as in SDL 2. Drop this with that SDL.
        if (OperatingSystem.IsAndroid())
            SDL_SetEventEnabled((uint)SDL_EventType.SDL_EVENT_POLL_SENTINEL, false);

        // Android: the keyboard's edits of its copy of the field (PostInputMethodEdit).
        if (OperatingSystem.IsAndroid())
            _inputMethodEditEventType = SDL_RegisterEvents(1);

    }

    public static void ShutdownSDL()
    {
        if (!_sdlInitialized) return;
        _sdlInitialized = false;
        s_videoDriver = null;   // the next start may choose another
        WaylandActivation.Close();
        WaylandFileDrag.Close();
        SDL_Quit();
    }

    /// <remarks>
    /// EGL names go to SDL's EGL resolver, which answers NULL when the context is not EGL.
    /// Skia asks this same callback for <c>eglQueryString</c> and <c>eglGetCurrentDisplay</c>,
    /// and under GLX (X11) libglvnd's glXGetProcAddress returns a dispatch stub for any name
    /// at all — so Skia called a stub, got a garbage "extension string" back and crashed in
    /// GrGLExtensions::init on every X11 GL launch. NULL is what tells it there is no EGL.
    /// </remarks>
    private static IntPtr GetGLProcAddress(string name)
    {
        var nameBytes = MarshalUtf8(name);
        fixed (byte* namePtr = nameBytes)
        {
            return name.StartsWith("egl", StringComparison.Ordinal)
                ? SDL_EGL_GetProcAddress(namePtr)
                : SDL_GL_GetProcAddress(namePtr);
        }
    }

    private static string GetError()
    {
        return SDL_GetError() ?? "Unknown error";
    }

    /// <inheritdoc/>
    /// <remarks>Same handle as <see cref="GetWin32Hwnd"/>; the interface is how the
    /// accessibility bridge finds it without knowing this type.</remarks>
    public nint Hwnd => GetWin32Hwnd();

    /// <summary>
    /// Returns the native Win32 <c>HWND</c> for this window on Windows, or
    /// <see cref="IntPtr.Zero"/> on other platforms / if the window was
    /// destroyed. Used by the UIA accessibility bridge.
    /// </summary>
    public IntPtr GetWin32Hwnd()
    {
        if (_window == null) return IntPtr.Zero;
        if (!OperatingSystem.IsWindows()) return IntPtr.Zero;

        var props = SDL_GetWindowProperties(_window);
        fixed (byte* name = SDL_PROP_WINDOW_WIN32_HWND_POINTER)
            return SDL_GetPointerProperty(props, name, IntPtr.Zero);
    }

    // ──── Native drag source ────

    /// <summary>Windows, from an STA thread — an outbound drag is an OLE operation, and OLE will
    /// not initialise on an MTA one (which is what a .NET process gets unless its entry point is
    /// marked <c>[STAThread]</c>). Wayland, where the compositor offers a data device manager of
    /// version 3 (<see cref="WaylandFileDrag"/>). Not X11, whose drag protocol (XDND) HultUI does
    /// not speak, nor macOS. The capability reports itself absent in those cases rather than
    /// offering a gesture that would quietly do nothing.
    /// <para>On Wayland, asking is what arms it: the first answer binds the seat, and from then on
    /// the serial of each press is recorded — a drag can only start from a press seen after that.
    /// Ask before the first press can matter (while building the first frame, say).</para></summary>
    public bool CanDragFiles =>
        OperatingSystem.IsWindows() ? GetWin32Hwnd() != IntPtr.Zero && WindowsFileDrag.IsAvailable
        : OperatingSystem.IsLinux() && _window != null && IsWayland && WaylandFileDrag.Open(GlobalWaylandDisplay()) is not null;

    public DragEffect DragFiles(IReadOnlyList<string> paths, DragEffect allowed)
    {
        if (OperatingSystem.IsWindows())
        {
            var hwnd = GetWin32Hwnd();
            return hwnd == IntPtr.Zero ? DragEffect.None : WindowsFileDrag.Drag(hwnd, paths, allowed);
        }
        if (OperatingSystem.IsLinux() && _window != null && IsWayland && WaylandFileDrag.Current is { } wayland)
            return wayland.Drag(WindowPointer(SDL_PROP_WINDOW_WAYLAND_SURFACE_POINTER), paths, allowed);
        return DragEffect.None;
    }

    internal static byte[] MarshalUtf8(string text)
    {
        var bytes = new byte[System.Text.Encoding.UTF8.GetByteCount(text) + 1];
        System.Text.Encoding.UTF8.GetBytes(text, bytes);
        bytes[^1] = 0; // null terminator
        return bytes;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        _registry.Remove(WindowId);
        // A window closed with its film playing gives the display back.
        ((IFilmWindow)this).KeepDisplayAwake(false);

        // Restore SDL's window procedure before the window is destroyed. The pen's and the size/move
        // watch were hooked after the custom frame, so they go before it.
        _penWatch?.Dispose();
        _penWatch = null;
        _sizeMoveWatch?.Dispose();
        _sizeMoveWatch = null;
        if (OperatingSystem.IsWindows() && s_liveFrameWindow != 0 && Volatile.Read(ref s_liveFrameWindow) == GetWin32Hwnd())
        {
            LiveFrameRequests.SetPoster(null);
            Volatile.Write(ref s_liveFrameWindow, 0);
        }
        if (OperatingSystem.IsWindows())
        {
            _customFrame?.Dispose();
            _dropTarget?.Dispose();
        }
        _customFrame = null;
        _dropTarget = null;

        SDL_RemoveEventWatch(&EventWatchCallback, GCHandle.ToIntPtr(_gcHandle));

        // Clear the hit test before freeing the handle — SDL_DestroyWindow
        // can fire the callback during teardown, and a freed GCHandle would
        // crash the runtime via the [UnmanagedCallersOnly] callback.
        if (_window != null && Style == WindowStyle.Borderless)
            SDL_SetWindowHitTest(_window, null, IntPtr.Zero);

        if (_gcHandle.IsAllocated)
            _gcHandle.Free();

        _surface?.Dispose();
        // Surface before host: the surface holds render targets over the swapchain's images.
        _vulkanSurface?.Dispose();
        _vulkanHost?.Dispose();
        _surface = null;
        _rasterSurface?.Dispose();
        _rasterSurface = null;
        // After the surface that drew with it. Null when the platform's shared set was used.
        _ownedText?.Dispose();
        _ownedText = null;
        // Before the window goes: DisplayInformation hooks its message loop.
        if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22621)) _displayInformation?.Dispose();
        _displayInformation = null;

        foreach (var cursor in _cursorCache.Values)
            SDL_DestroyCursor((SDL_Cursor*)cursor);
        _cursorCache.Clear();
        DestroyImageCursors(keep: null);

        if (_glContext != null)
        {
            SDL_GL_DestroyContext(_glContext);
            _glContext = null;
        }

        if (_window != null)
        {
            EventTranslator.Window = null;
            SDL_DestroyWindow(_window);
            _window = null;
        }
    }
}
