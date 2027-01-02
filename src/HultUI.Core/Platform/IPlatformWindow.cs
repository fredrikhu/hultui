using HultUI.Core.Events;
using HultUI.Core.Primitives;
using HultUI.Core.Rendering;
using HultUI.Core.Styling;

namespace HultUI.Core.Platform;

/// <summary>
/// Platform abstraction for a single native (or headless) window: the rendering
/// surface, logical size/scale, input delivery, and lifecycle. The framework
/// <c>Window</c> talks only to this interface; SDL3 implements it for real OS
/// windows and HultUI.Headless implements it for display-free testing.
/// </summary>
/// <remarks>
/// Native-frame/chrome integration (hit-test regions, caption height, Snap
/// Layouts) is deliberately not part of this interface — platforms that support
/// it additionally implement <see cref="IWindowChrome"/>, which the framework
/// discovers with a type test and skips otherwise.
/// </remarks>
public interface IPlatformWindow : IDisposable
{
    IRenderSurface Surface { get; }

    /// <summary>Client width in layout units (pixels / DisplayScale).</summary>
    float LayoutWidth { get; }

    /// <summary>Client height in layout units (pixels / DisplayScale).</summary>
    float LayoutHeight { get; }

    /// <summary>Scale factor from layout units to physical pixels: the scale the OS asks
    /// for, times <see cref="UserScale"/> and <see cref="TextScale"/>.</summary>
    float DisplayScale { get; }

    /// <summary>
    /// The user's own zoom on top of the OS scaling — 1.0 for "as the system says". Raising
    /// it draws the whole UI larger and fits less in the window, which is what someone asking
    /// for bigger text on a 4K panel means: growing only the font would leave every fixed
    /// row height, gutter and icon at its old size. Implementations clamp to a range the
    /// window is still usable in.
    /// </summary>
    float UserScale { get; set; }

    /// <summary>
    /// The desktop's text size as the application hands it over: 1 is the usual, 1.5 half as large
    /// again. It draws the whole UI larger, as <see cref="UserScale"/> does and beside it, so that
    /// the app's own zoom keeps the value it was given. The two together stay within the range the
    /// zoom has alone. Until the window shows, a change also changes its size, so that it opens with
    /// as much in it as the app asked for, or as its screen has room for; after that it keeps its
    /// size. A platform whose OS scale has the text size in it already (X11) stays at 1.
    /// </summary>
    float TextScale { get => 1f; set { } }

    /// <summary>
    /// The refresh rate of the display the window is on, in Hz, or 0 when the platform
    /// does not know. The frame loop paces rendered frames to it, since the swap
    /// interval is 0 and nothing else would stop an animation from rendering as fast
    /// as the GPU returns.
    /// </summary>
    float RefreshRate { get; }

    /// <summary>
    /// The window system the window is on, as the platform names it: "wayland", "x11",
    /// "windows", "cocoa"; null when there is none (headless) or the platform does not say. For
    /// something that must match it before it starts, as a browser engine picks its own
    /// display backend.
    /// </summary>
    string? WindowSystem => null;

    WindowStyle Style { get; }
    bool IsOpen { get; }
    bool IsMaximized { get; }

    /// <summary>
    /// True while the window is minimized. The frame loop does not draw a minimized window
    /// (a forced frame aside): nothing would show the frame, and on Windows a Vulkan surface
    /// has no area to draw into. False where the platform cannot tell, which keeps drawing.
    /// </summary>
    bool IsMinimized => false;

    /// <summary>
    /// True from <see cref="Hide"/> until the <see cref="Show"/> after it, and while the window's
    /// owner is hidden. The frame loop does not draw a hidden window (a forced frame aside). False for
    /// a new window that waits for its first frame: that frame is what shows it.
    /// </summary>
    bool IsHidden => false;

    /// <summary>Takes the window off the screen and the task bar until <see cref="Show"/>, with the
    /// windows it owns; before the first frame, that frame does not come. A platform whose windows
    /// cannot be hidden does nothing, and <see cref="IsHidden"/> stays false.</summary>
    void Hide() { }

    /// <summary>Undoes <see cref="Hide"/>: the window is drawn again, and <see cref="EnsureShown"/>
    /// after that frame shows it as it was, in front and with the keyboard unless
    /// <see cref="ShowWithoutActivation"/>. A minimized one is restored.</summary>
    void Show() { }

    /// <summary>How far along a long piece of work is, from 0 to 1, for the window's task bar button;
    /// null for none. A platform without one ignores it.</summary>
    void SetProgress(double? value) { }

    /// <summary>
    /// The native window title — what the OS shows in the task bar, the Alt+Tab
    /// switcher and (for a decorated window) the caption. Settable after creation
    /// so an app can reflect its current document; a borderless window still has
    /// one, because the task bar and switcher read it even when no caption is drawn.
    /// </summary>
    string Title { get; set; }

    IClipboard Clipboard { get; }
    IFileDialogs FileDialogs { get; }
    ITextInputHost TextInputHost { get; }

    /// <summary>
    /// Raised once per translated input event, with positions already converted
    /// to layout units. The framework Window subscribes its input pipeline here.
    /// </summary>
    event Action<InputEvent>? InputReceived;

    // ──── Resize coalescing ────
    // Native resize events can arrive faster than we want to relayout (and on
    // Windows arrive inside a modal loop). The platform sets ResizePending; the
    // application loop throttles relayout via LastResizeRenderTick.

    bool ResizePending { get; set; }
    long LastResizeRenderTick { get; set; }

    // ──── Window activation ────
    // Set by the platform when the OS makes this window the foreground one, and
    // cleared by the application loop as it raises Window.Activated. A flag rather
    // than a callback for the same reason resizes use one: the native event can
    // arrive on a modal loop or between frames, and the framework wants it handed
    // to app code on the UI thread at a known point in the frame.

    bool ActivatedPending { get; set; }

    /// <summary>
    /// Set by the platform when this window stops being the foreground one (the user clicked
    /// another window or application), and cleared by the application loop as it raises
    /// <c>Window.Deactivated</c> and closes the window's light-dismiss popups. A platform that
    /// cannot tell leaves it false.
    /// </summary>
    bool DeactivatedPending { get => false; set { } }

    /// <summary>
    /// Set by the platform when a press lands on the window's frame, where the window gets no
    /// pointer event: the custom title bar or a resize edge. The application loop clears it as it
    /// closes the window's light-dismiss popups, as a press anywhere else in the window does. A
    /// platform that cannot tell leaves it false.
    /// </summary>
    bool FramePressedPending { get => false; set { } }

    /// <summary>
    /// Set by the platform when the window moved on the desktop (dragged, snapped, maximized,
    /// restored, or placed by code), and cleared by the application loop as it raises
    /// <c>Window.Moved</c>, once however many moves came in between. A platform that gives windows
    /// no position (Wayland), or cannot tell, leaves it false.
    /// </summary>
    bool MovedPending { get => false; set { } }

    /// <summary>
    /// Set by the platform when the window went to another display, and cleared by the application
    /// loop as it raises <c>Window.DisplayChanged</c>. A platform that cannot tell leaves it false.
    /// </summary>
    bool DisplayChangedPending { get => false; set { } }

    /// <summary>
    /// Invoked by platforms whose native resize runs a modal loop (Win32) to draw a frame
    /// from inside it, never throttled. The framework draws a resize frame when
    /// <see cref="ResizePending"/> is set, so a platform sets it first for a new size or an
    /// area the OS asked to have painted; otherwise it draws only a window with something new
    /// to show. Headless platforms never call it.
    /// </summary>
    Action? LiveResizeFrame { get; set; }

    /// <summary>Makes the rendering context current on this thread. No-op when the surface has no context affinity.</summary>
    void MakeCurrent();

    /// <summary>Reveals the window after its first frame is presented. No-op headless.</summary>
    void EnsureShown();

    /// <summary>Presents the back buffer. No-op for surfaces without swap chains.</summary>
    void SwapBuffers();

    /// <summary>
    /// True while the window covers a whole display with no chrome. Distinct from
    /// <see cref="IsMaximized"/>, which fills the work area and leaves the task bar and
    /// the window's own frame in place.
    /// </summary>
    bool IsFullscreen => false;

    /// <summary>
    /// Takes the window fullscreen, or brings it back to where it was.
    ///
    /// <para>This is the <i>windowed</i> kind — what games call borderless fullscreen: the
    /// window is resized to the display it is on and stripped of chrome, and the display
    /// mode is left alone. No mode switch means no black flash, no rearranged desktop when
    /// the app crashes, and an alt-tab that is instant rather than a resolution change.
    /// Exclusive fullscreen buys a video player nothing.</para>
    ///
    /// <para>A platform that cannot do it (a hosted control, a headless surface) leaves
    /// this a no-op and keeps answering false — callers treat that as "this window does
    /// not do fullscreen", not as an error.</para>
    /// </summary>
    void SetFullscreen(bool fullscreen) { }

    /// <summary>
    /// Where the window is and whether it is maximized, for an app to save and give back on
    /// its next start. See <see cref="WindowPlacement"/> for what the numbers mean.
    ///
    /// <para>Setting it before the first frame is the intended use: the window is still
    /// hidden, so it opens in place rather than jumping there. Setting it later moves a window
    /// on screen. Either way the bounds are fitted to the monitors there are now, so reading
    /// the property back can differ from what was set. Null on get means the platform cannot
    /// say (a hosted control, whose host owns its placement); null on set does nothing, so an
    /// app can pass whatever its settings hold, including nothing on a first run.</para>
    /// </summary>
    WindowPlacement? Placement { get => null; set { } }

    /// <summary>
    /// <see cref="Placement"/> by what is seen of the window: its rectangle without the invisible
    /// resize borders a platform keeps outside its edges (Windows: left, right and bottom). For
    /// placing windows against each other or a work area's edges. A platform with no such borders
    /// gives <see cref="Placement"/>.
    /// </summary>
    WindowPlacement? VisiblePlacement { get => Placement; set => Placement = value; }

    void Close();
    void Minimize();
    void Maximize();
    void Restore();
    /// <summary>Bring the window to the front / request the OS's attention.</summary>
    void Raise();

    /// <summary>Bring the window to the front on the strength of <paramref name="activationToken"/>,
    /// a token another program's launcher made (Wayland's <c>XDG_ACTIVATION_TOKEN</c>): what lets a
    /// window the person is not using come forward where the compositor refuses it otherwise. A
    /// platform with no use for one raises as <see cref="Raise()"/> does.</summary>
    void Raise(string? activationToken) => Raise();

    /// <summary>A token for a program this window starts; see <c>Window.RequestActivationToken</c>.
    /// Null where the platform has none.</summary>
    string? RequestActivationToken(string? appId) => null;

    /// <summary>
    /// Makes <paramref name="owner"/> this window's owner, or none for null: the window stays
    /// above its owner and is hidden while its owner is minimized (Windows: the window's
    /// <c>GWLP_HWNDPARENT</c>). A platform without owned windows ignores it.
    /// </summary>
    void SetOwner(IPlatformWindow? owner) { }

    /// <summary>
    /// Whether the window's first show leaves the keyboard with the window that has it, rather
    /// than taking it. Read when the window first shows. A platform that cannot show a window
    /// without activating it ignores it.
    /// </summary>
    bool ShowWithoutActivation { get => false; set { } }

    /// <summary>
    /// The thin border the system draws around the window (Windows 11:
    /// <c>DWMWA_BORDER_COLOR</c>); null for the system's own. A platform without one ignores it.
    /// </summary>
    void SetFrameBorderColor(Color? color) { }

    void SetMinimumSize(int layoutWidth, int layoutHeight);
    void SetIcon(int width, int height, ReadOnlySpan<byte> rgbaPixels);
    void SetCursor(CursorType cursor);
    /// <summary>A cursor drawn from pixels (<see cref="CursorType.Image"/>). A platform that cannot
    /// show one shows the default arrow.</summary>
    void SetCursor(CursorImage image) => SetCursor(CursorType.Default);

    /// <summary>
    /// One-line description of the *achieved* graphics configuration — renderer,
    /// video driver, swap interval, MSAA samples, drawable size — or null when
    /// the backend has nothing meaningful to report (headless). Logged once at
    /// window creation and stamped into frame traces, so cross-OS performance
    /// comparisons carry the config they ran under (a llvmpipe fallback, an
    /// unrequested MSAA framebuffer, or a vsync'd swap all masquerade as "slow
    /// rendering" otherwise). Diagnostic only — not a stable format, do not parse.
    /// </summary>
    string? DescribeGraphics() => null;

    // ──── Lost graphics (docs/THREADING.md, When the graphics driver restarts) ────

    /// <summary>
    /// Whether what this window draws with is gone: its graphics driver restarted or was updated, or
    /// the GPU hung and was reset, and everything made on it went with it. Nothing the window draws
    /// reaches the screen until <see cref="TryRestoreGraphics"/> has made new graphics. Read by every
    /// pass of the frame loop, so it says what the platform has already found and asks the driver
    /// nothing. A platform that draws without a GPU never loses anything.
    /// </summary>
    bool GraphicsLost => false;

    /// <summary>
    /// Lets the lost graphics go, if the window still holds them, and makes new ones:
    /// <see cref="Surface"/> is another object afterwards, with the same
    /// <see cref="Rendering.IRenderSurface.MeasureContext"/>. False while there are none to be had
    /// (a driver takes seconds to install); <see cref="Surface"/> then draws nothing, and the caller
    /// asks again later. UI thread, not inside a frame's drawing, and only once the window's GPU image
    /// sources have been told (<see cref="Rendering.IGpuImageSource.GraphicsLost"/>).
    /// </summary>
    bool TryRestoreGraphics() => false;

    /// <summary>
    /// Makes the window lose its graphics as a driver restart would, for trying what follows:
    /// <see cref="GraphicsLost"/> is true by the end of the next frame. A platform with nothing to
    /// lose ignores it.
    /// </summary>
    void SimulateGraphicsLoss() { }
}
