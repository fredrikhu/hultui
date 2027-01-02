using HultUI.Core.Accessibility;
using HultUI.Core.Elements;
using HultUI.Core.Styling;
using HultUI.Headless.Recording;
using SkiaSharp;

namespace HultUI.Headless;

/// <summary>
/// Headless driver for a single window: content setup, window-state control,
/// and pixel capture. Input injection and element queries build on this in
/// the same type (see the input-driver and query members).
/// </summary>
public sealed partial class HeadlessWindow
{
    private readonly HeadlessSession _session;
    private readonly HeadlessPlatformWindow _platform;

    internal HeadlessWindow(HeadlessSession session, Window window, HeadlessPlatformWindow platform)
    {
        _session = session;
        Window = window;
        _platform = platform;
        _platform.Entering ??= session.Enter;
    }

    /// <summary>The framework window under test.</summary>
    public Window Window { get; }

    /// <summary>How many times the window was raised (<see cref="Window.Raise()"/>), and the
    /// activation token of the last raise — what a test of folding in a second launch checks.</summary>
    public int RaiseCount => _platform.RaiseCount;

    /// <inheritdoc cref="RaiseCount"/>
    public string? LastRaiseToken => _platform.LastRaiseToken;

    /// <summary>The window's in-memory clipboard.</summary>
    public HeadlessClipboard Clipboard => (HeadlessClipboard)_platform.Clipboard;

    /// <summary>
    /// This window's file dialogs. Nothing opens; queue what the user would have picked
    /// with <see cref="HeadlessFileDialogs.EnqueueResult"/> before triggering the action
    /// that opens one.
    /// </summary>
    public HeadlessFileDialogs FileDialogs => (HeadlessFileDialogs)_platform.FileDialogs;

    /// <summary>
    /// This window's print dialog. Nothing opens; queue what the user would have done with
    /// <see cref="HeadlessPrinter.EnqueuePrint"/> before triggering the action that prints.
    /// </summary>
    public HeadlessPrinter Printer => _platform.Printer;

    /// <summary>The window's recorded text-input host (IME arm/disarm state).</summary>
    public HeadlessTextInputHost TextInputHost => (HeadlessTextInputHost)_platform.TextInputHost;

    /// <summary>
    /// Stands in for the OS minimizing the window (true) and restoring it (false). A minimized
    /// window is not drawn: its frames stop before painting and keep their dirt for the first
    /// frame after the restore, as on a real platform, and its animations still run.
    /// <see cref="Window.Minimize"/> does not set it: there is no task bar to restore from, and
    /// an app's own minimize button would leave a test with a window that never draws.
    /// </summary>
    public bool Minimized
    {
        get => _platform.IsMinimized;
        set => _platform.IsMinimized = value;
    }

    /// <summary>
    /// Stands in for the system asking the window to close: Alt+F4, the title bar's or the task
    /// bar's close. Delivered by the next pump, as a real platform's request is, and then asked as
    /// one (<see cref="HultUI.Window.CloseRequested"/>): the window closes unless the app cancels.
    /// </summary>
    public void AskToClose() => _platform.CloseAsked = true;

    /// <summary>
    /// The display refresh rate the window reports, in Hz. 0, the default, is unknown, which the
    /// loop takes as 60 Hz. Set it to run <see cref="HeadlessSession.RunLoop"/> as on a faster
    /// display; a pump draws whenever it is asked, whatever this says.
    /// </summary>
    public float RefreshRate
    {
        get => _platform.RefreshRate;
        set => _platform.RefreshRate = value;
    }

    /// <summary>What the window told its platform of the film over it, for the tests: the rate it
    /// paces for (null: none) and whether the display is kept awake.</summary>
    internal double? FilmFrameRate => _platform.FilmFrameRate;
    internal bool DisplayKeptAwake => _platform.DisplayKeptAwake;

    /// <summary>The last cursor the framework requested (e.g. the text I-beam over an input).</summary>
    public CursorType LastCursor => _platform.LastCursor;

    /// <summary>The picture of the last cursor, when <see cref="LastCursor"/> is <see cref="CursorType.Image"/>.</summary>
    public CursorImage? LastCursorImage => _platform.LastCursorImage;

    /// <summary>The app id of each activation token the app asked this window for, in order (null where it named none). The n-th request got <c>headless-activation-n</c>.</summary>
    public IReadOnlyList<string?> ActivationTokenRequests => _platform.ActivationTokenRequests;

    /// <summary>Whether this window's text is pinned to the bundled fonts — see <see cref="HeadlessOptions.PinnedText"/>.</summary>
    public bool PinnedText => _platform.PinnedText;

    /// <summary>
    /// The captured display list, when the session was created with
    /// <c>RecordDrawCalls</c>. Compare <c>RenderLog.ToString()</c> against a
    /// checked-in baseline for snapshot testing.
    /// </summary>
    public RenderLog RenderLog => _platform.RenderLog
        ?? throw new InvalidOperationException(
            "Draw-call recording is off. Create the session with " +
            "HeadlessOptions.DeterministicRecording() or { RecordDrawCalls = true }.");

    /// <summary>Snapshot of the open overlay content roots (tooltips, context menus, dialogs), in z-order.</summary>
    public IReadOnlyList<Element> OverlayContents => Window.OverlayContents.ToList();

    /// <summary>
    /// How many accessibility trees the window's frames have built for a listening bridge. A
    /// tree is built when the structure or a property changed, and at most every 100 ms for a
    /// scroll or a layout change; a list's selection move is patched on the applied tree and
    /// builds none. The count says how often that work ran, whatever the trees held.
    /// </summary>
    public int AccessibilityTreesBuilt => Window.AccessibilityTreesBuilt;

    /// <summary>
    /// How many strings the window's text pipeline has handed its shaper, one HarfBuzz call each
    /// (<see cref="HultUI.Text.TextPipeline.ShaperCalls"/>). The session's windows share one
    /// pipeline (those with <see cref="HeadlessOptions.PinnedText"/> another), so read it before and
    /// after what is measured: the difference is the text shaped in between, and 0 means every
    /// string came out of the caches.
    /// </summary>
    public long TextShaperCalls => _platform.Text.Pipeline.ShaperCalls;

    /// <summary>
    /// Installs a recording accessibility bridge, turning on the window's real
    /// per-frame a11y build/diff path (normally gated on an assistive
    /// technology being attached). Pump a frame afterwards to get the initial
    /// full-tree diff.
    /// </summary>
    public HeadlessAccessibilityBridge InstallAccessibilityBridge()
    {
        var bridge = new HeadlessAccessibilityBridge();
        Window.SetAccessibilityBridge(bridge);
        return bridge;
    }

    /// <summary>
    /// Installs a specific <see cref="IAccessibilityBridge"/> — for driving a
    /// real platform bridge (UIA / AT-SPI) through the window's true per-frame
    /// build/diff path with no display attached. Returns the bridge for chaining.
    /// </summary>
    public T InstallAccessibilityBridge<T>(T bridge) where T : IAccessibilityBridge
    {
        Window.SetAccessibilityBridge(bridge);
        return bridge;
    }

    /// <summary>
    /// Installs the platform-neutral accessibility action router and registers it
    /// with the window (so its queued invoke/toggle/select actions are drained on
    /// the pump thread each frame). Returns the router as an
    /// <see cref="IAccessibilityActionHost"/> for injecting into a platform bridge
    /// — lets a bridge's action path be driven under headless with no real window.
    /// </summary>
    public IAccessibilityActionHost InstallActionRouter()
    {
        var router = new AccessibilityActionRouter(Window);
        Window.SetActionRouter(router);
        return router;
    }

    public void SetRoot(Element root)
    {
        _session.Application.Enter();
        Window.SetRoot(root);
    }

    /// <summary>
    /// Resizes the client area, in layout units, and relayouts immediately —
    /// no resize throttling headless, so the new layout is visible to the very
    /// next assertion.
    /// </summary>
    public void SetClientSize(int layoutWidth, int layoutHeight)
    {
        _platform.SetClientSize(layoutWidth, layoutHeight);
        Window.OnWindowResized();
    }

    /// <summary>
    /// Simulates the system's bars and cutouts, as on Android: <c>Window.SafeArea</c> becomes
    /// <paramref name="insets"/> (layout units), <c>Window.SafeAreaChanged</c> is raised at once,
    /// and the next pump lays the root out inside it unless <c>Window.LaysOutInSafeArea</c> is off
    /// (docs/design/ANDROID-PLATFORM.md §3). Zero, the default, is the desktop.
    /// </summary>
    public void SetSafeArea(HultUI.Core.Primitives.Thickness insets) => _platform.SetSafeArea(insets);

    /// <summary>
    /// Simulates the soft keyboard, as on Android: <c>Window.KeyboardInset</c> becomes
    /// <paramref name="height"/> (layout units over the window's bottom edge; 0 hides it),
    /// <c>Window.KeyboardInsetChanged</c> is raised at once, and the next pump lays the root out
    /// above it unless <c>Window.LaysOutAboveKeyboard</c> is off, and scrolls the focused field
    /// above it (docs/design/SOFT-KEYBOARD.md §3). The headless text input never shows one itself.
    /// </summary>
    public void SetKeyboardInset(float height) => _platform.SetKeyboardInset(height);

    /// <summary>Changes the display scale (DPI), keeping the layout-unit size constant.</summary>
    public void SetScale(float scale)
    {
        _platform.SetScale(scale);
        Window.OnWindowResized();
    }

    /// <summary>
    /// Raised from the event pump (the next <see cref="HeadlessSession.PumpFrame()"/>) after the
    /// window's outer position changed — placed, maximized, restored, moved by the person or off
    /// a monitor that went — as SDL's window-moved event is, before the frame raises
    /// <see cref="HultUI.Window.Moved"/>. A Windows-like window (<see cref="HeadlessOptions.WindowsFrame"/>)
    /// moves by its outer rectangle; any other once it has been given a <see cref="HultUI.Window.Placement"/>
    /// somewhere else (maximizing it moves nothing). The frame raises
    /// <see cref="HultUI.Window.DisplayChanged"/> when, with simulated monitors, the move took it to another.
    /// </summary>
    public event Action? Moved
    {
        add => _platform.Moved += value;
        remove => _platform.Moved -= value;
    }

    /// <summary>
    /// Where the window's content (client area) is, in screen pixels: what <c>ClientToScreen</c>
    /// and <c>GetClientRect</c> give on Windows. Smaller than <see cref="Window.Placement"/> by the
    /// invisible resize borders. Windows-like windows only (<see cref="HeadlessOptions.WindowsFrame"/>).
    /// </summary>
    public Core.Primitives.Rect ContentBounds => _platform.ContentBounds;

    /// <summary>
    /// Stands in for the person moving or resizing the window by its title bar or borders (or
    /// snapping it): the outer rectangle, in pixels, is set as given, without fitting, and a
    /// maximized window comes out of maximized. <see cref="Moved"/> follows from the next pump.
    /// Windows-like windows only (<see cref="HeadlessOptions.WindowsFrame"/>).
    /// </summary>
    public void MoveByUser(int x, int y, int width, int height) =>
        _platform.MoveByUser(new Core.Platform.WindowPlacement(x, y, width, height, false));

    /// <summary>
    /// Renders a fresh frame and returns its pixels. The caller owns the
    /// returned image and must dispose it. Pixel dimensions are layout size ×
    /// scale. The image is in Skia's native byte order, BGRA on the desktop OSes
    /// (<see cref="Rendering.Skia.SkiaRasterRenderSurface.PixelColorType"/>): read colours through
    /// <c>PeekPixels().GetPixelColor</c> or <c>ReadPixels</c> into an RGBA bitmap, not by
    /// indexing its bytes as RGBA. Cross-machine caution: text glyphs come from system fonts unless
    /// the session was created with <see cref="HeadlessOptions.Golden"/>, so
    /// without it assert on your own drawing, not text rasterization, if the
    /// test must pass on more than one OS.
    /// </summary>
    public SKImage CapturePixels()
    {
        _session.RenderNow();
        return _platform.RasterSurface.Snapshot();
    }

    /// <summary>Whether this window is drawing a frame now: true for code running inside one (a
    /// build, a draw callback), where <see cref="CapturePixels"/> cannot draw another and
    /// <c>Window.SaveFrame</c> waits for the next.</summary>
    public bool IsDrawingFrame => Window.IsDrawingFrame;
}
