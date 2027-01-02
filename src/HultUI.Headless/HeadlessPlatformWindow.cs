using System.Globalization;
using HultUI.Core.Events;
using HultUI.Core.Platform;
using HultUI.Core.Primitives;
using HultUI.Core.Rendering;
using HultUI.Core.Styling;
using HultUI.Headless.Recording;
using HultUI.Rendering.Skia;

namespace HultUI.Headless;

/// <summary>
/// A platform window with no OS window behind it: a raster Skia surface,
/// manual input injection, and recorded (rather than applied) window state.
/// Deliberately does not implement <see cref="IWindowChrome"/> — the framework
/// Window skips all native-frame wiring for chromeless platforms.
/// </summary>
internal sealed class HeadlessPlatformWindow : IPlatformWindow, ISafeAreaSource, IFilmWindow
{
    /// <summary>What the window last told the platform of the film over it: its rate (null: none), and
    /// whether to keep the display awake. Recorded, as a real window would act on them.</summary>
    internal double? FilmFrameRate { get; private set; }
    internal bool DisplayKeptAwake { get; private set; }

    void IFilmWindow.FilmFrameRateChanged(double? framesPerSecond) => FilmFrameRate = framesPerSecond;

    void IFilmWindow.KeepDisplayAwake(bool awake) => DisplayKeptAwake = awake;

    /// <summary>The simulated system bars' insets (HeadlessWindow.SetSafeArea); zero, as on the desktop.</summary>
    public Thickness SafeArea { get; private set; }

    public event Action? SafeAreaChanged;

    /// <summary>Sets the simulated safe area and tells the window at once, on this thread, as SDL's
    /// event does from the pump on Android. The same value tells nothing.</summary>
    public void SetSafeArea(Thickness insets)
    {
        if (insets == SafeArea) return;
        SafeArea = insets;
        SafeAreaChanged?.Invoke();
    }

    /// <summary>The simulated soft keyboard's height (HeadlessWindow.SetKeyboardInset); zero, as on the desktop.</summary>
    public float KeyboardInset { get; private set; }

    /// <summary>Sets the simulated keyboard's height and tells the window at once, as
    /// <see cref="SetSafeArea"/> does.</summary>
    public void SetKeyboardInset(float height)
    {
        if (height == KeyboardInset) return;
        KeyboardInset = height;
        SafeAreaChanged?.Invoke();
    }

    private readonly SkiaRasterRenderSurface _raster;
    private readonly IRenderSurface _surface;
    private float _layoutWidth;
    private float _layoutHeight;
    private float _scale;
    private bool _disposed;

    // text: the services the surface draws and measures with — the platform's, which every
    // window of the session shares and the platform disposes.
    public HeadlessPlatformWindow(string title, int width, int height, float scale, WindowStyle style,
        SkiaTextServices text, HeadlessOptions? options = null)
    {
        if (scale <= 0f) throw new ArgumentOutOfRangeException(nameof(scale));
        Title = title;
        Style = style;
        _layoutWidth = width;
        _layoutHeight = height;
        _asked = new(width, height);
        _scale = scale;
        PinnedText = options?.PinnedText == true;
        Text = text;
        _frame = options?.WindowsFrame;
        _raster = PinnedText ? PinnedFonts.CreateSurface(text) : new SkiaRasterRenderSurface(text);
        // Before the first Resize, which then makes no pixels.
        _raster.RecordOnly = options?.RecordOnly == true;

        // Recording wraps the raster surface rather than replacing it, so the
        // frame still renders and pixel capture keeps working.
        if (options?.RecordDrawCalls == true)
        {
            var recording = new RecordingRenderSurface(_raster, options.MeasureContextOverride, options.DrawThrough);
            RenderLog = recording.Log;
            _surface = recording;
        }
        else
        {
            _surface = _raster;
        }

        _surface.Resize(PixelWidth, PixelHeight, scale);
        IsOpen = true;
    }

    /// <summary>Whether text draws in the bundled fonts, as outlines (<see cref="HeadlessOptions.PinnedText"/>).</summary>
    public bool PinnedText { get; }

    /// <summary>The text services the window draws and measures with, shared by the session's windows.</summary>
    internal SkiaTextServices Text { get; }

    /// <summary>The captured display list, or null when recording is off.</summary>
    public RenderLog? RenderLog { get; }

    public string Title { get; set; }
    public WindowStyle Style { get; }
    public bool IsOpen { get; private set; }
    public bool IsMaximized { get; private set; }

    /// <summary>Set by <see cref="HeadlessWindow.Minimized"/>; <see cref="Minimize"/> leaves it.</summary>
    public bool IsMinimized { get; set; }

    /// <summary>
    /// Recorded rather than acted on: a headless surface is a fixed-size buffer, and
    /// resizing it to "the display" would mean inventing one. The flag is what an app's
    /// fullscreen wiring is tested against — that F reaches the window at all, and that
    /// the app stops drawing its own title bar while it is set.
    /// </summary>
    public bool IsFullscreen { get; private set; }

    /// <summary>True after the first presented frame revealed the window (mirrors the real platform's hidden-until-first-frame behavior),
    /// and again after the frame that follows a <see cref="Show"/>.</summary>
    public bool IsShown { get; private set; }

    private bool _hidden;
    private bool _raiseWhenShown;

    /// <inheritdoc/>
    public bool IsHidden => _hidden || Owner is { IsHidden: true };

    /// <inheritdoc/>
    public void Hide()
    {
        if (_hidden) return;
        // The keyboard goes to another window, as a real one's does; nothing had it before the first show.
        if (IsShown) DeactivatedPending = true;
        _hidden = true;
        IsShown = _raiseWhenShown = false;
    }

    /// <inheritdoc/>
    public void Show()
    {
        if (!_hidden) return;
        _hidden = false;
        IsMinimized = false;
        _raiseWhenShown = !ShowWithoutActivation;
    }

    /// <summary>The task bar progress the framework last gave the window.</summary>
    public double? Progress { get; private set; }

    /// <inheritdoc/>
    public void SetProgress(double? value) => Progress = value;

    /// <summary>The last cursor the framework asked for — assertable in tests (e.g. the text I-beam over an input).</summary>
    public CursorType LastCursor { get; private set; } = CursorType.Default;

    /// <summary>The picture of the last cursor, when <see cref="LastCursor"/> is <see cref="CursorType.Image"/>.</summary>
    public CursorImage? LastCursorImage { get; private set; }

    public IRenderSurface Surface => SurfaceStandIn ?? _surface;

    /// <summary>Another surface in front of the raster one, for a test of what the window does with a
    /// surface that runs OpenGL for its GPU image sources.</summary>
    internal IRenderSurface? SurfaceStandIn { get; set; }

    /// <inheritdoc/>
    /// <remarks>Played (<see cref="Window.SimulateGraphicsLoss"/>): there are none to lose, and the window
    /// goes through what it does when a driver restarts.</remarks>
    public bool GraphicsLost { get; private set; }

    /// <summary>How many of the next tries for new graphics fail, as while a driver is being installed.</summary>
    internal int RestoresToRefuse { get; set; }

    /// <summary>How many times the window asked for new graphics.</summary>
    internal int RestoreTries { get; private set; }

    /// <inheritdoc/>
    public bool TryRestoreGraphics()
    {
        RestoreTries++;
        if (RestoresToRefuse > 0)
        {
            RestoresToRefuse--;
            return false;
        }
        GraphicsLost = false;
        return true;
    }

    /// <inheritdoc/>
    public void SimulateGraphicsLoss() => GraphicsLost = true;

    /// <summary>The raster surface, typed — for pixel readback.</summary>
    internal SkiaRasterRenderSurface RasterSurface => _raster;

    // The client's pixel size is what stays fixed under a zoom, as it is on a real window:
    // zooming in makes everything bigger and leaves fewer layout units on screen.
    public float LayoutWidth => _layoutWidth / Zoom;
    public float LayoutHeight => _layoutHeight / Zoom;
    public float DisplayScale => _scale * Zoom;
    private float Zoom => WindowZoom.Of(_userScale, _textScale);

    /// <summary>0, unknown, unless <see cref="HeadlessWindow.RefreshRate"/> set it: no display,
    /// and a pump draws whenever it is asked.</summary>
    public float RefreshRate { get; set; }

    private float _userScale = 1f;

    /// <inheritdoc/>
    public float UserScale
    {
        get => _userScale;
        set
        {
            float clamped = Math.Clamp(value, WindowZoom.Min, WindowZoom.Max);
            if (Math.Abs(clamped - _userScale) < 0.0001f) return;
            _userScale = clamped;
            _surface.Resize(PixelWidth, PixelHeight, DisplayScale);
            ResizePending = true;
        }
    }

    private float _textScale = 1f;

    /// <inheritdoc/>
    /// <remarks>As the real window does it: larger until the first frame shows it, by its work area at
    /// most when there are simulated monitors, and the same size after that.</remarks>
    public float TextScale
    {
        get => _textScale;
        set
        {
            if (Math.Abs(value - _textScale) < 0.0001f) return;
            _textScale = value;
            if (!IsShown && _placement is null && !IsMaximized && !IsFullscreen)
            {
                float grown = WindowZoom.Of(1f, value);
                (_layoutWidth, _layoutHeight) = (_asked.Width * grown, _asked.Height * grown);
                if (CurrentMonitor is { } monitor)
                {
                    int b = Border(_scale);
                    _layoutWidth = Math.Min(_layoutWidth, (monitor.WorkArea.Width - 2 * b) / _scale);
                    _layoutHeight = Math.Min(_layoutHeight, (monitor.WorkArea.Height - b) / _scale);
                }
            }
            _surface.Resize(PixelWidth, PixelHeight, DisplayScale);
            ResizePending = true;
        }
    }

    /// <summary>The size the window was made with or given (<see cref="SetClientSize"/>), before the
    /// text size.</summary>
    private Size _asked;

    public int PixelWidth => (int)MathF.Round(_layoutWidth * _scale);
    public int PixelHeight => (int)MathF.Round(_layoutHeight * _scale);

    public IClipboard Clipboard { get; } = new HeadlessClipboard();
    public IFileDialogs FileDialogs { get; } = new HeadlessFileDialogs();
    public ITextInputHost TextInputHost { get; } = new HeadlessTextInputHost();

    public event Action<InputEvent>? InputReceived;

    public bool ResizePending { get; set; }
    public bool ActivatedPending { get; set; }
    public bool DeactivatedPending { get; set; }
    public bool FramePressedPending { get; set; }
    public bool MovedPending { get; set; }
    public bool DisplayChangedPending { get; set; }
    public long LastResizeRenderTick { get; set; }
    public Action? LiveResizeFrame { get; set; }

    /// <summary>Delivers an input event to the framework Window, synchronously, in layout units.</summary>
    public void RaiseInput(InputEvent evt)
    {
        Entering?.Invoke();
        InputReceived?.Invoke(evt);
    }

    /// <summary>Runs before injected input is dispatched: enters the session's application, so
    /// what its handlers start is that session's (sessions side by side).</summary>
    internal Action? Entering { get; set; }

    /// <summary>Resizes the client area, in layout units. The surface resizes immediately.</summary>
    public void SetClientSize(float layoutWidth, float layoutHeight)
    {
        if (layoutWidth <= 0 || layoutHeight <= 0)
            throw new ArgumentOutOfRangeException(nameof(layoutWidth),
                $"Client size must be positive ({layoutWidth}x{layoutHeight}).");
        _layoutWidth = layoutWidth;
        _layoutHeight = layoutHeight;
        _asked = new(layoutWidth, layoutHeight);
        _surface.Resize(PixelWidth, PixelHeight, DisplayScale);
    }

    /// <summary>Changes the display scale, keeping the layout-unit size constant (the OS DPI-change behavior).</summary>
    public void SetScale(float scale)
    {
        if (scale <= 0f) throw new ArgumentOutOfRangeException(nameof(scale));
        _scale = scale;
        _surface.Resize(PixelWidth, PixelHeight, DisplayScale);
    }

    public void MakeCurrent() { }

    public void EnsureShown()
    {
        IsShown = true;
        if (!_raiseWhenShown) return;
        _raiseWhenShown = false;
        ActivatedPending = true;
    }

    public void SwapBuffers() { }

    public void Close() => IsOpen = false;

    public void Minimize() { }

    public void Maximize()
    {
        if (WindowsLike) { Post(maximize: true); return; }
        IsMaximized = true;
        ApplyDesktop();
    }

    public void Restore()
    {
        if (WindowsLike) { Post(maximize: false); return; }
        IsMaximized = false;
        ApplyDesktop();
    }

    public void SetFullscreen(bool fullscreen)
    {
        bool changed = IsFullscreen != fullscreen;
        IsFullscreen = fullscreen;
        ApplyDesktop();
        // Windows-like: the custom frame moves the window over its monitor with SetWindowPos, which
        // sends the new size inside the call, and SDL's event watch draws it there
        // (Application.RenderLiveResizeFrame); SDL3Window then flags the resize again, so the next
        // pass raises Resized and draws once more. A toggle is two frames, the first inside the call.
        if (!changed || !WindowsLike || !IsShown || LiveResizeFrame is not { } live) return;
        live();
        ResizePending = true;
        LastResizeRenderTick = 0;   // no real-time throttle headless
    }

    private WindowPlacement? _placement;

    /// <summary>
    /// Without simulated monitors: recorded, not applied, for the reason <see cref="IsFullscreen"/>
    /// is — there is no desktop to place the window on, and resizing the surface to saved bounds
    /// would make a test's geometry depend on whatever the app last saved. What it gives a test is
    /// the app's wiring: that a saved placement reaches the window and the window's comes back out
    /// to be saved. The maximized flag is applied, as <see cref="Maximize"/> applies it. Before
    /// anything is set it reports the client area at the origin.
    ///
    /// <para>With simulated monitors (<see cref="HeadlessOptions.Monitors"/>) there is a desktop,
    /// and the window lives on it the way a real one does: a placement is fitted to the work
    /// areas and applied, maximized fills its monitor's work area, full screen its bounds, and
    /// the window takes its monitor's scale. The surface is resized to match, so a frame
    /// captured afterwards is the size it would be on that monitor.</para>
    /// </summary>
    public WindowPlacement? Placement
    {
        get => (_placement ?? DefaultPlacement()) with { Maximized = IsMaximized };
        set
        {
            if (value is not { IsUsable: true }) return;
            if (WindowsLike) { PlaceLikeWindows(value); return; }
            var monitors = Monitors;
            _placement = monitors.Count > 0 ? value.FitTo(monitors.Select(m => m.WorkArea).ToList()) : value;
            IsMaximized = value.Maximized;
            if (monitors.Count > 0) IsFullscreen = false;
            ApplyDesktop();
        }
    }

    /// <summary>
    /// Windows-like mode: <c>SDL3Window.VisiblePlacement</c>. The placement less the invisible
    /// borders round the sides and bottom (the content of a window not maximized; a maximized
    /// one's restored bounds less them), and set by that: fitted to the work areas as it is, then
    /// grown by the borders of the monitor it lands on. Otherwise <see cref="Placement"/>.
    /// </summary>
    public WindowPlacement? VisiblePlacement
    {
        get
        {
            if (!WindowsLike) return Placement;
            var outer = IsMaximized ? _placement ?? DefaultPlacement() : Outer;
            int b = Border(MonitorOf(outer).Scale);
            return new WindowPlacement(outer.X + b, outer.Y, outer.Width - 2 * b, outer.Height - b, IsMaximized);
        }
        set
        {
            if (value is not { IsUsable: true }) return;
            if (!WindowsLike) { Placement = value; return; }
            var visible = value.FitTo(Monitors.Select(m => m.WorkArea).ToList());
            int b = Border(MonitorOf(visible).Scale);
            PlaceLikeWindows(new WindowPlacement(visible.X - b, visible.Y, visible.Width + 2 * b, visible.Height + b,
                visible.Maximized), fitToWorkAreas: false);
        }
    }

    /// <summary>The simulated monitors this window lives on; null or empty for no desktop.</summary>
    internal Func<IReadOnlyList<MonitorInfo>>? Desktop { get; init; }

    private IReadOnlyList<MonitorInfo> Monitors => Desktop?.Invoke() ?? [];

    /// <summary>Before any placement: the client area at the top left of the primary monitor's
    /// work area, or at the origin with no desktop.</summary>
    private WindowPlacement DefaultPlacement()
    {
        var monitors = Monitors;
        var home = monitors.FirstOrDefault(m => m.IsPrimary) ?? monitors.FirstOrDefault();
        int b = Border(_scale);   // Windows-like: the outer rectangle, larger by the borders
        return home is null
            ? new WindowPlacement(0, 0, PixelWidth, PixelHeight, false)
            : new WindowPlacement((int)home.WorkArea.X, (int)home.WorkArea.Y, PixelWidth + 2 * b, PixelHeight + b, false);
    }

    /// <summary>The monitors changed: brought back within reach, as an OS moves a window whose
    /// monitor went, and re-fitted to its monitor when maximized or full screen.</summary>
    internal void OnDesktopChanged()
    {
        var monitors = Monitors;
        if (monitors.Count == 0) return;
        _placement = (_placement ?? DefaultPlacement()).FitTo(monitors.Select(m => m.WorkArea).ToList());
        if (_frame is not null) _outer = IsMaximized ? MaximizedOuter(MonitorOf(_placement)) : _placement;
        ApplyDesktop();
    }

    /// <summary>
    /// With simulated monitors, sizes the surface to where the window now is: its monitor's
    /// bounds when full screen, the work area when maximized, the restored bounds otherwise, at
    /// the monitor's scale. Flags a resize so the next frame lays out at the new size. A no-op
    /// without monitors, which keeps the record-only behaviour.
    /// </summary>
    private void ApplyDesktop()
    {
        var monitors = Monitors;
        if (monitors.Count == 0) return;
        MonitorInfo monitor;
        Rect area;
        if (_frame is not null) (monitor, area) = WindowsContent();
        else
        {
            var restored = _placement ?? DefaultPlacement();
            monitor = MonitorOf(restored);
            area = IsFullscreen ? monitor.Bounds
                : IsMaximized ? monitor.WorkArea
                : new Rect(restored.X, restored.Y, restored.Width, restored.Height);
        }
        _scale = monitor.Scale;
        _layoutWidth = Math.Max(1f, area.Width / _scale);
        _layoutHeight = Math.Max(1f, area.Height / _scale);
        _surface.Resize(PixelWidth, PixelHeight, DisplayScale);
        ResizePending = true;
        LastResizeRenderTick = 0;   // relayout on the very next frame: no real-time throttle headless
    }

    private MonitorInfo MonitorOf(WindowPlacement p) => MonitorInfo.For(new Rect(p.X, p.Y, p.Width, p.Height), Monitors)!;

    // ──── Windows-like (HeadlessOptions.WindowsFrame) ────

    private readonly HeadlessWindowsFrame? _frame;

    /// <summary>The outer rectangle now, set once the window is placed. <see cref="_placement"/>
    /// keeps the restored one (the normal position), which it equals while not maximized.</summary>
    private WindowPlacement? _outer;

    /// <summary>Maximize (true) and restore (false) commands posted and not yet delivered.</summary>
    private List<bool>? _posted;

    /// <summary>Where the pump last told of the window being (<see cref="Moved"/>); null while a
    /// window that is not Windows-like has not been placed.</summary>
    private (int X, int Y)? _movedAt;

    /// <summary>The bounds of the monitor the pump last told of the window being on
    /// (<see cref="IPlatformWindow.DisplayChangedPending"/>); null with no simulated monitors.</summary>
    private Rect? _displayAt;

    /// <summary>Where the window is for the pump's moves: its outer rectangle in Windows-like mode,
    /// else the placement it was given. Null while it has none.</summary>
    private (int X, int Y)? Where() => (WindowsLike ? _outer : _placement) is { } p ? (p.X, p.Y) : null;

    /// <summary>The monitor the window is on, with simulated monitors.</summary>
    private MonitorInfo? CurrentMonitor => Monitors.Count == 0 ? null
        : MonitorOf(WindowsLike ? Outer : _placement ?? DefaultPlacement());

    private bool WindowsLike => _frame is not null && Monitors.Count > 0;

    private WindowPlacement Outer => _outer ?? DefaultPlacement();

    /// <summary>Raised from the pump after the outer position changed, as SDL's window-moved event.</summary>
    internal event Action? Moved;

    // ponytail: a Default-style window gets no borders and no caption; model its frame when a test needs one.
    /// <summary>The invisible resize border at <paramref name="scale"/>: the custom frame's
    /// (borderless windows) in Windows-like mode, else none.</summary>
    private int Border(float scale) =>
        _frame is not null && Style == WindowStyle.Borderless ? _frame.ResizeBorderAt(scale) : 0;

    /// <summary>A maximized window's outer rectangle: its monitor's work area, grown by the
    /// border on every side so the frame sits off it.</summary>
    private WindowPlacement MaximizedOuter(MonitorInfo monitor)
    {
        int b = Border(monitor.Scale);
        var w = monitor.WorkArea;
        return new WindowPlacement((int)w.X - b, (int)w.Y - b, (int)w.Width + 2 * b, (int)w.Height + 2 * b, false);
    }

    /// <summary>The window's monitor and its content (client area) in screen pixels: the outer
    /// rectangle less the borders on the sides and bottom, on every side when maximized; the
    /// monitor's bounds when full screen.</summary>
    private (MonitorInfo Monitor, Rect Content) WindowsContent()
    {
        var outer = Outer;
        var monitor = MonitorOf(outer);
        if (IsFullscreen) return (monitor, monitor.Bounds);
        int b = Border(monitor.Scale);
        int top = IsMaximized ? b : 0;
        return (monitor, new Rect(outer.X + b, outer.Y + top, outer.Width - 2 * b, outer.Height - top - b));
    }

    /// <summary>The content in screen pixels, Windows-like mode only.</summary>
    internal Rect ContentBounds => WindowsLike
        ? WindowsContent().Content
        : throw new InvalidOperationException("Content bounds need HeadlessOptions.WindowsFrame and Monitors.");

    /// <summary>The custom frame posts its maximize and restore (<c>WM_SYSCOMMAND</c>); a plain
    /// window's take effect at once.</summary>
    private void Post(bool maximize)
    {
        if (Style == WindowStyle.Borderless) (_posted ??= []).Add(maximize);
        else SystemCommand(maximize);
    }

    /// <summary>What the system command does when it lands: maximize over the monitor the window
    /// is on, keeping its outer rectangle as the restored one, or go back to that.</summary>
    private void SystemCommand(bool maximize)
    {
        if (maximize == IsMaximized) return;
        if (maximize) _placement = Outer;
        IsMaximized = maximize;
        _outer = maximize ? MaximizedOuter(MonitorOf(Outer)) : _placement;
        ApplyDesktop();
    }

    /// <summary>
    /// <c>SDL3Window.PlaceWin32</c>: fitted to the work areas, a maximized window restored at once
    /// (<c>ShowWindow</c>, not the custom frame's posted restore), the outer rectangle set, then
    /// maximized — posted when shown, at once before.
    /// </summary>
    private void PlaceLikeWindows(WindowPlacement value, bool fitToWorkAreas = true)
    {
        var fit = (fitToWorkAreas ? value.FitTo(Monitors.Select(m => m.WorkArea).ToList()) : value) with { Maximized = false };
        IsFullscreen = false;
        if (IsMaximized) SystemCommand(maximize: false);
        _outer = fit;
        _placement = fit;
        if (value.Maximized)
        {
            if (IsShown) Post(maximize: true);
            else SystemCommand(maximize: true);
        }
        ApplyDesktop();
    }

    /// <summary>The person moved or resized the window by its title bar or borders: the outer
    /// rectangle as given, not fitted; a maximized window dragged comes out of maximized.</summary>
    internal void MoveByUser(WindowPlacement outer)
    {
        if (!WindowsLike)
            throw new InvalidOperationException("A move by the user needs HeadlessOptions.WindowsFrame and Monitors.");
        IsFullscreen = false;
        IsMaximized = false;
        _outer = _placement = outer with { Maximized = false };
        ApplyDesktop();
    }

    /// <summary>Notes where the window is now, and on which monitor, so the first pump tells of no
    /// move and no change of display.</summary>
    internal void NoteWhereItIs()
    {
        _movedAt = WindowsLike ? (Outer.X, Outer.Y) : Where();
        _displayAt = CurrentMonitor?.Bounds;
    }

    /// <summary>The system asked the window to close (<see cref="HeadlessWindow.AskToClose"/>), for
    /// the next pump to hand on, as a real platform's close request.</summary>
    internal bool CloseAsked { get; set; }

    /// <summary>The pump: delivers the posted commands in order, then raises <see cref="Moved"/>
    /// and flags <see cref="MovedPending"/> when the window is somewhere else than the pump last
    /// told of, and flags <see cref="DisplayChangedPending"/> when that is on another monitor, as
    /// SDL's window-moved and display-changed events.</summary>
    internal void DeliverPosted()
    {
        if (_posted is { Count: > 0 } posted)
        {
            for (int i = 0; i < posted.Count; i++) SystemCommand(posted[i]);
            posted.Clear();
        }
        if (Where() is { } at && at != _movedAt)
        {
            _movedAt = at;
            MovedPending = true;
            Moved?.Invoke();
        }
        if (CurrentMonitor?.Bounds is { } display && display != _displayAt)
        {
            if (_displayAt is not null) DisplayChangedPending = true;
            _displayAt = display;
        }
    }

    public void Raise() => Raise(null);

    public void Raise(string? activationToken)
    {
        RaiseCount++;
        LastRaiseToken = activationToken;
    }

    /// <summary>How many times the window was raised, and with what token the last time. For tests
    /// of code that folds a second launch in.</summary>
    public int RaiseCount { get; private set; }

    /// <inheritdoc cref="RaiseCount"/>
    public string? LastRaiseToken { get; private set; }

    private readonly List<string?> _activationTokenRequests = [];

    /// <summary>The app id of each activation token asked for, in order.</summary>
    public IReadOnlyList<string?> ActivationTokenRequests => _activationTokenRequests;

    public string? RequestActivationToken(string? appId)
    {
        _activationTokenRequests.Add(appId);
        return "headless-activation-" + _activationTokenRequests.Count.ToString(CultureInfo.InvariantCulture);
    }

    // Recorded, not applied: there is no desktop to stack, activate or frame windows on. A test
    // reads what the framework asked for.

    /// <summary>The owner the framework last gave the window, or null.</summary>
    public IPlatformWindow? Owner { get; private set; }
    public void SetOwner(IPlatformWindow? owner) => Owner = owner;

    public bool ShowWithoutActivation { get; set; }

    /// <summary>The frame border colour the framework last asked for, or null for the system's.</summary>
    public Color? FrameBorderColor { get; private set; }
    public void SetFrameBorderColor(Color? color) => FrameBorderColor = color;

    public void SetMinimumSize(int layoutWidth, int layoutHeight) { }

    public void SetIcon(int width, int height, ReadOnlySpan<byte> rgbaPixels) { }

    public void SetCursor(CursorType cursor)
    {
        LastCursor = cursor;
        LastCursorImage = null;
    }

    public void SetCursor(CursorImage image)
    {
        LastCursor = CursorType.Image;
        LastCursorImage = image;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        IsOpen = false;
        _surface.Dispose();
    }
}
