using HultUI.Core.Accessibility;
using HultUI.Core.DevTools;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Localization;
using HultUI.Core.Platform;
using HultUI.Core.Primitives;
using HultUI.Core.Rendering;
using HultUI.Core.Spelling;
using HultUI.Core.Styling;
using HultUI.Core.Threading;

namespace HultUI;

// The window itself: what it is made of, its root, its place on the screen, its owner, and its opening and
// closing. The rest is in the other Window.*.cs files, one concern each: a frame is drawn in Window.Frame.cs
// and an input is routed in Window.Input.cs.
public sealed partial class Window : IOverlayHost, IDisposable, IAccessibilityAnnouncer, IPreFrameHost, IDisplayScaleHost, IWindowClaimHost, ICaretFollower, ISpellingHost
{
    private readonly LayoutEngine _layoutEngine;
    private readonly FocusManager _focusManager = new();
    private readonly PointerState _pointerState;
    private readonly PerformanceCounters _perf = new();
    private readonly FrameTracer _tracer = new();
    private readonly DevToolsOverlay _devTools;
    private Element? _root;
    private bool _disposed;

    internal IPlatformWindow PlatformWindow { get; }

    internal Application Application { get; }

    SpellingService ISpellingHost.Spelling => Application.Spelling;

    /// <summary>
    /// The native window title, live: assigning re-titles the window the OS already
    /// shows. A borderless window has one too — the task bar and Alt+Tab read it even
    /// though no caption paints it, so an app with custom chrome should still keep it
    /// current (and draw its own caption text from the same string).
    /// </summary>
    public string Title
    {
        get => PlatformWindow.Title;
        set
        {
            PlatformWindow.Title = value;
            if (_accessibilityBridge.IsActive) _accessibilityBridge.NotifyWindowTitleChanged();
        }
    }

    public IClipboard Clipboard { get; }

    /// <summary>The OS file and folder dialogs, parented to this window.</summary>
    public IFileDialogs FileDialogs { get; }
    public ITextInputHost TextInputHost { get; }
    /// <summary>The element with keyboard focus, or null. Keyboard events route here.</summary>
    public Element? FocusedElement => _focusManager.FocusedElement;

    public PerformanceCounters Performance => _perf;
    public FrameTracer Tracer => _tracer;
    public DevToolsOverlay DevTools => _devTools;
    public bool IsOpen => PlatformWindow.IsOpen && !_disposed;
    public WindowStyle Style => PlatformWindow.Style;

    /// <summary>
    /// True for the DevTools inspector's own window. Such a window is not
    /// inspectable (the panel would change as a result of being looked at) and does
    /// not keep <see cref="Application.Run"/> alive on its own.
    /// </summary>
    public bool IsDevToolsWindow { get; internal set; }

    /// <summary>
    /// Raised after this window presents a frame. Used by the DevTools inspector to
    /// re-read the tree it is describing; it fires on the UI thread and must stay
    /// cheap, since it runs once per rendered frame.
    /// </summary>
    internal event Action? FrameRendered;

    // ──── Window management (custom chrome) ────
    public bool IsMaximized => PlatformWindow.IsMaximized;

    /// <summary>The refresh rate of the display this window is on, in Hz; 0 when the platform
    /// does not know. The frame loop renders at most this often.</summary>
    public float RefreshRate => PlatformWindow.RefreshRate;
    public void Minimize() => PlatformWindow.Minimize();
    public void Maximize() => PlatformWindow.Maximize();
    public void Restore() => PlatformWindow.Restore();

    /// <summary>
    /// A token that lets a program this window starts come to the front. Desktops that refuse focus
    /// to windows the person did not ask for (every Wayland compositor, and X11 window managers with
    /// focus-stealing prevention) give it to the first window that presents a token made from the
    /// person's latest key or click in this window. Ask on the UI thread, in the handler of the key or
    /// click that starts the program, and give the token to the program with
    /// <see cref="ActivationTokens.ApplyTo"/> (or, for a program started over D-Bus, in its platform
    /// data). A token is good for one window and is not kept.
    /// <para>Null where there is none to give: Windows and macOS, a window system without
    /// xdg-activation, an X11 window that has had no key or click yet, and Wayland unless
    /// <see cref="Application.ActivationTokensEnabled"/> was on before the key or click (with it on
    /// but no key or click since, there is no serial, and the answer is null too). A headless
    /// window makes up tokens (<c>headless-activation-1</c>, …) so that tests can follow them.</para>
    /// </summary>
    /// <param name="appId">The desktop file id of the program being started, without
    /// <c>.desktop</c> (<c>org.gnome.TextEditor</c>), when known: a compositor uses it for launch
    /// feedback. Null when not known, as for <c>xdg-open</c>.</param>
    public string? RequestActivationToken(string? appId = null)
    {
        UIThread.VerifyAccess("Window.RequestActivationToken");
        return PlatformWindow.RequestActivationToken(appId);
    }
    public void ToggleMaximize() { if (IsMaximized) Restore(); else Maximize(); }

    // ──── Owned windows ────

    private Window? _owner;
    private readonly List<Window> _owned = [];

    /// <summary>
    /// The window this one belongs to — a tool or detail window beside a main one — or null
    /// for none, the default. An owned window stays above its owner, is hidden while its owner
    /// is minimized, and closes when its owner closes, before it, raising its own
    /// <see cref="Closed"/>. Set before or after the window first shows; null makes it a window
    /// of its own again. See docs/MULTI-WINDOW.md.
    /// </summary>
    /// <exception cref="ArgumentException">The window would own itself, through any number of
    /// windows, or belongs to another application.</exception>
    public Window? Owner
    {
        get => _owner;
        set
        {
            if (ReferenceEquals(value, _owner)) return;
            if (value is not null)
            {
                if (!ReferenceEquals(value.Application, Application))
                    throw new ArgumentException("An owner must belong to the same application.", nameof(value));
                for (var w = value; w is not null; w = w._owner)
                    if (ReferenceEquals(w, this))
                        throw new ArgumentException("A window cannot own itself, or a window that owns it.", nameof(value));
            }
            _owner?._owned.Remove(this);
            _owner = value;
            value?._owned.Add(this);
            if (_disposed) return;
            bool hidden = IsHidden;
            PlatformWindow.SetOwner(value?.PlatformWindow);
            if (hidden && !IsHidden) _root?.MarkPaintDirty();   // it was hidden with the owner it had
        }
    }

    /// <summary>The windows this one owns (<see cref="Owner"/>), in the order they were given it.</summary>
    public IReadOnlyList<Window> OwnedWindows => _owned;

    /// <summary>
    /// Whether showing the window leaves the keyboard with the window that has it: a
    /// window that follows another's selection opens beside it without taking the keys away
    /// from it. Read when the window first shows, which is after its first frame, and at each
    /// <see cref="Show()"/> after a <see cref="Hide"/>; set it before then. It can be activated as
    /// any other window afterwards — a click does.
    /// </summary>
    public bool ShowWithoutActivation
    {
        get => PlatformWindow.ShowWithoutActivation;
        set => PlatformWindow.ShowWithoutActivation = value;
    }

    private Color? _frameBorderColor;

    /// <summary>
    /// The thin border the system draws around the window, for chrome that should match an
    /// app's own title bar; null, the default, for the system's colour. Windows 11 draws it
    /// (<c>DWMWA_BORDER_COLOR</c>); elsewhere it is ignored. Full screen takes it away and
    /// gives this back.
    /// </summary>
    public Color? FrameBorderColor
    {
        get => _frameBorderColor;
        set
        {
            if (_frameBorderColor == value) return;
            _frameBorderColor = value;
            PlatformWindow.SetFrameBorderColor(value);
        }
    }

    /// <summary>
    /// True while the window covers its whole display with no chrome — the borderless
    /// kind games call windowed fullscreen. Not the same as <see cref="IsMaximized"/>,
    /// which fills the work area and leaves the task bar showing.
    /// </summary>
    public bool IsFullscreen => PlatformWindow.IsFullscreen;

    /// <summary>
    /// Takes the window fullscreen or brings it back. The display mode is never changed,
    /// so there is no black flash on the way in and alt-tab stays instant.
    ///
    /// <para>The chrome is the window's, not the app's: an app that draws its own title
    /// bar has to stop drawing it while this is true.</para>
    /// </summary>
    public void SetFullscreen(bool fullscreen) => PlatformWindow.SetFullscreen(fullscreen);

    /// <summary>
    /// Where the window is and whether it is maximized — what to save as the app closes and
    /// give back as it starts, so the window opens where the person left it.
    /// </summary>
    /// <remarks>
    /// <para>Set it before <see cref="Application.Run"/>: the window is hidden until its first
    /// frame, so it opens in place, already maximized if it was, rather than appearing at its
    /// default size and jumping. Read it in a <see cref="Closed"/> handler, where the native
    /// window still exists. Null on set does nothing, so a first run with nothing saved needs
    /// no special case:</para>
    /// <code>
    /// window.Placement = settings.Placement;
    /// window.Closed += () => { settings.Placement = window.Placement; settings.Save(); };
    /// </code>
    /// <para>The values belong to this platform and this machine — see
    /// <see cref="WindowPlacement"/>. Bounds left off screen by a monitor that has gone are
    /// brought back within reach.</para>
    /// </remarks>
    public WindowPlacement? Placement
    {
        get => PlatformWindow.Placement;
        set => PlatformWindow.Placement = value;
    }

    /// <summary>
    /// The window's placement by what the person sees of it: its rectangle without the invisible
    /// resize borders Windows keeps outside a window's left, right and bottom edges (8 px at 100 %,
    /// 11 at 150 %). For placing windows by their edges, which <see cref="Placement"/> (the outer
    /// rectangle, a value to save and give back) is not for: two windows given the halves of a
    /// work area this way meet edge to edge, where by <see cref="Placement"/> a gap of two borders
    /// was left between them, and one could not reach the work area's edges, since the bounds are
    /// fitted to it and the borders reach past it.
    /// </summary>
    /// <remarks>
    /// <para>Setting it fits the visible rectangle to the monitors' work areas and grows it by the
    /// borders at the scale of the monitor it lands on. Maximized, it is the bounds the window
    /// restores to. Off Windows it is <see cref="Placement"/>, which there is the client area: a
    /// title bar the window system draws (X11) is outside both.</para>
    /// </remarks>
    public WindowPlacement? VisiblePlacement
    {
        get => PlatformWindow.VisiblePlacement;
        set => PlatformWindow.VisiblePlacement = value;
    }

    public void ToggleFullscreen() => SetFullscreen(!IsFullscreen);

    /// <summary>
    /// The monitor the window is on: the one its <see cref="Placement"/> overlaps most (for a
    /// maximized or full-screen window, the one it fills). Null when the platform lists no
    /// monitors (<see cref="Application.Monitors"/>) or cannot say where the window is.
    /// </summary>
    public MonitorInfo? Monitor
    {
        get
        {
            var monitors = Application.Monitors;
            if (monitors.Count == 0 || Placement is not { IsUsable: true } p) return null;
            return MonitorInfo.For(new Rect(p.X, p.Y, p.Width, p.Height), monitors);
        }
    }

    /// <summary>
    /// Puts the window on <paramref name="monitor"/>: maximized over its work area (the
    /// default), full screen over all of it, or at its current size centred on it.
    /// </summary>
    /// <remarks>
    /// <para>The window leaves full screen first, since a full-screen window belongs to the
    /// monitor it covers, and its restored bounds land on the new monitor too, so
    /// un-maximizing it later keeps it there. Called before <see cref="Application.Run"/>, the
    /// window opens in place, like a <see cref="Placement"/> set then.</para>
    /// <para>Built on <see cref="Placement"/>, so it inherits that property's platform rules:
    /// Wayland takes the size and state but never a position, and a headless session moves the
    /// window only when it was given monitors (<c>HeadlessOptions.Monitors</c>).</para>
    /// </remarks>
    public void MoveToMonitor(MonitorInfo monitor, MonitorFit fit = MonitorFit.Maximized)
    {
        ArgumentNullException.ThrowIfNull(monitor);
        if (IsFullscreen) SetFullscreen(false);
        var current = Placement;
        int width = current is { IsUsable: true } c ? c.Width : (int)(LayoutWidth * DisplayScale);
        int height = current is { IsUsable: true } d ? d.Height : (int)(LayoutHeight * DisplayScale);
        Placement = monitor.Center(width, height, maximized: fit != MonitorFit.Centered);
        if (fit == MonitorFit.Fullscreen) SetFullscreen(true);
    }

    /// <summary>
    /// The operating system's window behind this one: the HWND on Windows, zero on other
    /// platforms and in a headless session. For an element that parents something native
    /// to the window — a browser engine needs a window to create its view under and to
    /// place its own popups against.
    /// </summary>
    public nint NativeHandle => PlatformWindow is IWin32WindowHandle win32 ? win32.Hwnd : 0;

    /// <summary>
    /// The window system this window is on: "wayland", "x11", "windows", "cocoa"; null in a
    /// headless session. A browser engine on Linux needs it before it starts, to draw for the
    /// same display server and, on Wayland, to share GPU buffers with this window.
    /// </summary>
    public string? WindowSystem => PlatformWindow.WindowSystem;

    /// <summary>
    /// Where <paramref name="element"/>'s content box is in this window, in layout units:
    /// <see cref="Element.ScreenContentBox"/> — every ancestor scroll applied — plus the
    /// position of the overlay the element is in, if it is in one: its
    /// <see cref="Element.WindowContentBox"/>. Multiply by <see cref="DisplayScale"/> for
    /// device pixels.
    /// </summary>
    public Rect ContentBoxInWindow(Element element) => element.WindowContentBox;

    /// <summary>
    /// Sets the smallest size the user may resize the window to, in
    /// density-independent (layout) units. Pass 0 for a dimension to leave it
    /// unconstrained. It grows with the desktop's text size, and is never larger than
    /// the screen the window is on.
    /// </summary>
    public void SetMinimumSize(int width, int height) => PlatformWindow.SetMinimumSize(width, height);

    /// <summary>
    /// Sets the window/taskbar icon from an image file (PNG etc.). On Windows
    /// the exe's embedded .ico usually already covers the taskbar; on Linux this
    /// is how the window manager gets an icon. No-op when the file is missing or
    /// can't be decoded — a broken icon shouldn't stop the app from starting.
    /// </summary>
    public void SetIcon(string path)
    {
        if (!File.Exists(path)) return;
        using var bitmap = SkiaSharp.SKBitmap.Decode(path);
        if (bitmap is null) return;

        // SKColor is unpremultiplied; repack to the byte-order RGBA SDL expects.
        var colors = bitmap.Pixels;
        var rgba = new byte[colors.Length * 4];
        for (int i = 0; i < colors.Length; i++)
        {
            var c = colors[i];
            rgba[i * 4 + 0] = c.Red;
            rgba[i * 4 + 1] = c.Green;
            rgba[i * 4 + 2] = c.Blue;
            rgba[i * 4 + 3] = c.Alpha;
        }
        PlatformWindow.SetIcon(bitmap.Width, bitmap.Height, rgba);
    }

    public Theme? ActiveTheme => Application.Theme;

    public event Action? Closed;

    /// <summary>
    /// Raised when the OS makes this window the foreground one — the user clicked it, or
    /// alt-tabbed back to it. Fires on the UI thread, once per activation.
    ///
    /// <para>This is the <em>window</em> becoming active, not an element taking keyboard
    /// focus (<see cref="Element.Focus"/>). Apps use it to re-check the world they left
    /// behind: a file another program may have changed while they were in the background,
    /// a folder that may have been written to, a clipboard that may have new contents.</para>
    /// </summary>
    public event Action? Activated;

    /// <summary>
    /// Raised when the window stops being the foreground one: the user clicked another window or
    /// application, or Alt+Tabbed away. On the UI thread, after the window's light-dismiss popups
    /// (a menu, a dropdown's list, a popover) have closed, as a native menu closes when its window
    /// loses the foreground. Not raised by a WinForms host, which cannot tell; a headless test
    /// raises it with <c>HeadlessWindow.Deactivate()</c>.
    /// </summary>
    public event Action? Deactivated;

    /// <summary>
    /// Raised after the window moved on the desktop: dragged by its title bar, snapped, maximized
    /// or restored, or placed by code (<see cref="Placement"/>, <see cref="MoveToMonitor"/>). On the
    /// UI thread, once a frame however many moves the platform reported, so a drag raises it about
    /// once a frame; read <see cref="Placement"/> for where the window is. A move onto a monitor at
    /// another scale raises <see cref="Resized"/> as well, and one onto another monitor
    /// <see cref="DisplayChanged"/>.
    /// <para>Not raised on Wayland, which tells a window nothing of its position, nor by a
    /// WinForms host. On Windows, while the person drags the title bar, the system runs the drag
    /// and the moves may arrive together when it ends.</para>
    /// </summary>
    public event Action? Moved;

    /// <summary>
    /// Raised when the window went to another display: dragged or snapped across, placed there by
    /// code, or left on another when its display was removed. On the UI thread, after
    /// <see cref="Moved"/> when both happened since the last frame. <see cref="Monitor"/> says which
    /// display it is on. Raised on Wayland too, where <see cref="Moved"/> is not; there
    /// <see cref="Monitor"/>, which reads the window's place, cannot follow it.
    /// </summary>
    public event Action? DisplayChanged;

    internal void RaiseMoved() => UnhandledExceptions.Call(Moved);

    internal void RaiseDisplayChanged() => UnhandledExceptions.Call(DisplayChanged);

    /// <summary>The window lost the foreground: its popups close, unless the DevTools inspector
    /// took it (<paramref name="keepPopups"/>), so a menu can be inspected while it is open.</summary>
    internal void RaiseDeactivated(bool keepPopups)
    {
        IsForeground = false;
        if (_accessibilityBridge.IsActive) _accessibilityBridge.NotifyWindowDeactivated();
        // An Alt held as the window lost the foreground (Alt+Tab) is let go elsewhere.
        SetMnemonicCues(false);
        // The click that would place it goes to another window now.
        CancelPointerHold();
        ForgetSentPresses();
        if (!keepPopups) DismissPopups();
        _a11yActivatedMs = -1;
        _a11yActivationHeld = false;
        UnhandledExceptions.Call(Deactivated);
    }

    /// <summary>Whether the window is the foreground one, by the activations the platform reported.</summary>
    internal bool IsForeground { get; private set; }

    internal void RaiseActivated()
    {
        IsForeground = true;
        // A reader is told where the focus is as the window comes to the front, as a WPF or a WinForms
        // window tells it: a click on the window, or Alt+Tab to it, said nothing, or only the window. In
        // the accessibility phase this asks for, after whatever the activation changes.
        if (_accessibilityBridge.IsActive)
        {
            // A press whose release went to another window holds the move no longer.
            EndA11yPressHold();
            TellA11yActivation();
        }
        else _a11yActivatedMs = A11yClockMs;
        // An input method ends a composition when the window loses the keyboard, and no key reaches
        // an inactive window: whatever it was composing then is gone.
        _composing = false;
        UnhandledExceptions.Call(Activated);
    }

    // ──── Env-driven tracing (HULTUI_TRACE=<path>) ────
    // When set, recording starts at window creation and the trace is written to
    // the given path when the window is disposed. Lets benchmarks and automation
    // capture a full-session trace without needing the F11 hotkey (which requires
    // keyboard focus). F11 still works and takes precedence: pressing it stops
    // the env-driven recording and saves to the default path.
    private readonly string? _envTracePath = Environment.GetEnvironmentVariable("HULTUI_TRACE");

    internal Window(Application application, IPlatformWindow platformWindow)
    {
        Application = application;
        PlatformWindow = platformWindow;
        _chrome = platformWindow as IWindowChrome;
        _displayScale = platformWindow.DisplayScale;
        _pointerState = new PointerState(application.Platform.TimeProvider);
        if (!string.IsNullOrEmpty(_envTracePath))
            _tracer.StartRecording();
        _layoutEngine = new LayoutEngine(platformWindow.Surface.MeasureContext, _tracer);
        // Expose the surface's measure context as ambient state so Build()-time code
        // can measure text (sizing, budgeting, path collapse) without a layout pass.
        TextMeasure.Context = platformWindow.Surface.MeasureContext;
        Clipboard = platformWindow.Clipboard;
        FileDialogs = platformWindow.FileDialogs;
        TextInputHost = platformWindow.TextInputHost;
        _devTools = new DevToolsOverlay(_perf);
        _a11yObserver = new AccessibilityObserverAdapter(this);
        _inputHandler = InputHandler();
        PlatformWindow.InputReceived += _inputHandler;
        if (platformWindow is ISafeAreaSource safeArea)
        {
            _safeArea = safeArea.SafeArea;
            _keyboardInset = safeArea.KeyboardInset;
            safeArea.SafeAreaChanged += OnPlatformSafeAreaChanged;
        }

        if (platformWindow.Style == WindowStyle.Borderless && _chrome is { } chrome)
        {
            chrome.ResizeBorderDip = _resizeBorderWidth;
            chrome.ResizableEdges = _resizableEdges;

            if (chrome.UsesWindowsNativeFrame)
            {
                // Native Windows frame: Windows resizes/moves the window itself
                // via WM_NCHITTEST; it only needs to know the drag regions and the
                // maximize button (so it can show the Snap Layouts flyout).
                chrome.IsWindowDragPoint = IsWindowDragRegion;
                chrome.IsWindowMaximizePoint = IsWindowMaximizeRegion;
                chrome.GetWindowMaximizeButtonBounds = () => FindMaximizeButton()?.Layout.AbsoluteBorderBox;
                chrome.OnMaximizeButtonHover = SetMaximizeButtonHover;
            }
            else
                chrome.HitTestHandler = HandleWindowHitTest;
        }

        _focusManager.FocusChanged += OnFocusChanged;
        ArrowKeysMoveFocus = DefaultArrowKeysMoveFocus;
        _focusManager.TextInputChanged = () => ResolveTextInput();
        _focusManager.EnabledChanged = () => _enabledChanged = true;

        // Platform accessibility bridge: inactive until an AT probes. On
        // Windows this wires an SDL message hook for WM_GETOBJECT; on Linux
        // it attempts a connection to the AT-SPI bus. Either way it falls
        // back to NullAccessibilityBridge if the platform can't be reached.
        SetAccessibilityBridge(AccessibilityBridgeFactory.Create(this));

        // One-line graphics diagnostic: the renderer/driver/vsync config the
        // platform *actually* gave us. Cross-OS perf comparisons are meaningless
        // without it — a llvmpipe fallback, an unrequested MSAA framebuffer, or
        // a silently vsync'd swap all read as "slow rendering" in a trace.
        // Stamped into env-driven traces for the same reason (null headless).
        if (platformWindow.DescribeGraphics() is { } gfx)
        {
            string osDesc = System.Runtime.InteropServices.RuntimeInformation.OSDescription;
            Console.WriteLine($"[HultUI] gfx: {gfx} os=\"{osDesc}\"");
            if (_tracer.IsRecording)
                _tracer.Annotate("Graphics", $"{gfx} os=\"{osDesc}\"");
        }
    }

    public void SetRoot(Element root)
    {
        // The old tree is gone; anything held from it is a reference to a discarded element.
        // Releasing its host is what lets an element still animating in it (a looping
        // progress sweep) notice on its next tick — see Element.IsHosted.
        bool replaced = !ReferenceEquals(_root, root);
        if (_root is not null && replaced)
        {
            _root.OverlayHost = null;
            _rootsLeft.AddOrUpdate(_root, new RootLeft(_displayScale, _fontsChanges, _stringsChanges));
        }
        _root = root;
        if (replaced) MarkRootTaken(root);
        _maxButtonCache = null;
        _hoverMayBeStale = true;   // hover may be on the old tree: settled after the next frame
        // A wheel gesture latched to a scroller of the old tree lets go of it, and so of the tree.
        if (_wheelGesture.Latched is { } latched && !IsShownInWindow(latched)) _wheelGesture.Release();
        // A film of the old tree hears of no unmount: told here, it takes back its frame rate and the
        // display it kept awake, and the window lets go of it. So does a pending completion.
        ReleaseClaimsOfElementsNotShown();
        EndPicturesNotShown();
        SetScrollbarHover(null, default);
        root.OverlayHost = this;
        root.FocusManager = _focusManager;
        root.AccessibilityObserver = _a11yObserver;
        _previousA11yTree = null;
        _a11yFocusElement = null;   // of the old tree: the next one's build marks what it marks
        if (_focusManager.TabFrom is { } from && !IsShownInWindow(from.At)) _focusManager.TabFrom = null;
        // With nothing focused the new root has the keys, and its request.
        ResolveTextInput();
    }

    internal Element? Root => _root;

    /// <summary>
    /// The roots <see cref="SetRoot"/> replaced, each with the display scale and the counts of font
    /// registrations (<see cref="FontsChanged()"/>) and of changes of language
    /// (<see cref="StringsChanged()"/>) at the time: a root set again is told what it
    /// missed. Weak, so a root the app drops goes as it would without this.
    /// </summary>
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<Element, RootLeft> _rootsLeft = new();
    private sealed record RootLeft(float DisplayScale, int FontsChanges, int StringsChanges);
    private int _fontsChanges, _stringsChanges;

    /// <summary>
    /// <paramref name="root"/> is the root from now on. A tree drawn before comes back with its flags
    /// clear, so it is marked as a new tree comes from its builder: for style (the theme may have
    /// changed while it was out), layout (the window's size may have) and paint. Unmarked, nothing
    /// asked for a frame, and the window went on showing the tree it replaced until an input or a
    /// reader's frame happened to draw one. In a real GL window with accessibility off, the old tree
    /// was still on screen ten passes after the swap. A root this window let go of is also told of a
    /// display scale change it missed, as a resize tells the tree (a list's kept rows hold rasters cut
    /// for the old scale), of a font registration, as <see cref="FontsChanged()"/> tells it, and of another
    /// language (its components build again anyway, as they mount). A new tree is dirty throughout already, and these marks stop at its root.
    /// </summary>
    private void MarkRootTaken(Element root)
    {
        if (_rootsLeft.TryGetValue(root, out var left))
        {
            _rootsLeft.Remove(root);
            if (left.DisplayScale != _displayScale) TellDisplayScaleChanged(root);
            if (left.FontsChanges != _fontsChanges) FontsChanged(root);
            if (left.StringsChanges != _stringsChanges) StringsChanged(root);
        }
        root.MarkStyleDirty();
        root.MarkLayoutDirty();
        root.MarkPaintDirty();
    }

    /// <summary>
    /// True when the element is currently part of this window's live tree — reachable
    /// from the root by walking <see cref="Element.Parent"/>. A <see cref="Core.Reactivity.Ref{T}"/>
    /// keeps pointing at an element after a rebuild unmounts it, so a non-null ref is
    /// not proof the element is on screen; anything holding work for an element across
    /// frames (a deferred scroll, a focus) should check this before spending it.
    /// </summary>
    public bool IsInTree(Element element) => IsAttachedToRoot(element);

    /// <summary>
    /// The fonts changed under the tree (<see cref="Application.RegisterFont"/>): every element of
    /// the root's tree and the open overlays' is told (<see cref="Element.OnFontsChanged"/>) and
    /// measured and laid out again, since its kept measurements were made in the face its family
    /// name found before. Once per registration; nothing per frame.
    /// </summary>
    internal void FontsChanged()
    {
        _fontsChanges++;   // a root SetRoot took away is told when it comes back (MarkRootTaken)
        if (_root is not null) FontsChanged(_root);
        foreach (var overlay in _overlays)
            FontsChanged(overlay.Content);
    }

    private static void FontsChanged(Element element)
    {
        element.OnFontsChanged();
        element.MarkLayoutDirty();
        element.MarkPaintDirty();
        var children = element.Children;   // by index: foreach over the interface boxes an enumerator
        for (int i = 0; i < children.Count; i++) FontsChanged(children[i]);
    }

    /// <summary>
    /// The text HultUI shows by itself is in another language (<see cref="Strings.Use"/>): after the
    /// components built again (<see cref="Application.RebuildAll"/>), every element of the root's tree and
    /// the open overlays' is told (<see cref="Element.OnStringsChanged"/>), measured and laid out again,
    /// and the accessibility tree is built again, since any name in it may be another.
    /// </summary>
    internal void StringsChanged()
    {
        _stringsChanges++;   // a root SetRoot took away is told when it comes back (MarkRootTaken)
        if (_root is not null) StringsChanged(_root);
        foreach (var overlay in _overlays)
            StringsChanged(overlay.Content);
        if (_accessibilityBridge.IsActive) _a11yPropertyDirty = true;
    }

    private static void StringsChanged(Element element)
    {
        element.OnStringsChanged();
        element.MarkLayoutDirty();
        var children = element.Children;   // by index: foreach over the interface boxes an enumerator
        for (int i = 0; i < children.Count; i++) StringsChanged(children[i]);
    }

    /// <summary>The root's tree, and every open overlay's, which is outside it, resolves its style again.</summary>
    internal void MarkStyleDirty()
    {
        _root?.MarkStyleDirty();
        foreach (var overlay in _overlays)
            overlay.Content.MarkStyleDirty();
    }

    /// <summary>Which of the application's windows this is: 1 for the first it made. Rows of the
    /// frame-times log name their window by it.</summary>
    internal int Number { get; init; }

    /// <summary>Whether <paramref name="element"/> is in this window's tree or an open overlay's: what
    /// the pointer can be over. Not one a build removed, nor one in an overlay that has closed (which
    /// keeps its host, so <see cref="Element.IsHosted"/> does not tell).</summary>
    private bool IsShownInWindow(Element element)
    {
        var top = element;
        while (top.Parent is { } parent) top = parent;
        if (ReferenceEquals(top, _root)) return true;
        for (int i = 0; i < _overlays.Count; i++)
            if (ReferenceEquals(_overlays[i].Content, top)) return true;
        return false;
    }

    /// <summary>Closes the window at once: <see cref="CloseRequested"/> is not asked, as an app
    /// that calls this has decided. <see cref="Closed"/> is raised.</summary>
    public void Close()
    {
        // The windows it owns first, each with its own Closed while this one is still open:
        // the platform takes an owner's windows down with it, which would leave them closed
        // without a word.
        foreach (var owned in _owned.ToArray())
            if (owned.IsOpen) owned.Close();
        PlatformWindow.Close();
        UnhandledExceptions.Call(Closed);
        // Out of its owner's list; the native window is gone, so nothing to tell it.
        _owner?._owned.Remove(this);
        _owner = null;
    }

    /// <summary>
    /// Raised when the window is asked to close, before it does: Alt+F4, the title bar's or the
    /// taskbar's close, the window menu's, another program's WM_CLOSE, or
    /// <see cref="RequestClose"/>. Call <see cref="WindowCloseRequest.Cancel"/> to keep it open, to
    /// ask "Close? There is unsaved work", and call <see cref="Close"/> once the user has answered.
    /// <para>On the UI thread, after the platform's events are taken, as <see cref="Activated"/>
    /// is: a handler may open a dialog. Not raised by <see cref="Close"/>, nor when the
    /// application quits, which no window can stop: each window still open then closes, with
    /// <see cref="Closed"/>. Before Windows signs out or shuts down
    /// <see cref="Application.SessionEnding"/> asks.</para>
    /// </summary>
    public event Action<WindowCloseRequest>? CloseRequested;

    /// <summary>
    /// Asks the window to close as the system's close does: <see cref="CloseRequested"/> runs, and
    /// the window closes unless a handler cancels. A custom title bar's close button calls this
    /// rather than <see cref="Close"/>, so the app's question is asked there too. Asked again from
    /// inside a handler, it does nothing.
    /// </summary>
    public void RequestClose()
    {
        if (!IsOpen || _closeRequesting) return;
        var request = new WindowCloseRequest();
        _closeRequesting = true;
        try { CloseRequested?.Invoke(request); }
        catch (Exception e) when (UnhandledExceptions.Catches(e))
        {
            // Not asked to the end, so not closed: what it was to ask about may be unsaved work.
            request.Cancel();
            if (!UnhandledExceptions.Handle(e, UnhandledExceptionSource.EventHandler)) throw;
        }
        finally { _closeRequesting = false; }
        // A handler may have closed the window itself.
        if (!request.IsCancelled && IsOpen) Close();
    }
    private bool _closeRequesting;

    private bool IsAttachedToRoot(Element e)
    {
        for (Element? cur = e; cur is not null; cur = cur.Parent)
            if (ReferenceEquals(cur, _root)) return true;
        return false;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        // A closed window shows nothing, though its tree keeps its host: what asked to hear of its
        // going (a pending completion, a spinner's loop) hears it now.
        if (_goneWatchers.Count > 0)
        {
            var left = _goneWatchers.ToArray();
            _goneWatchers.Clear();
            foreach (var owner in left) (owner as IWindowClaimant)?.LeftWindow();
        }
        EndPictures(static (_, _) => true);
        _repaintHandle?.Close();
        // Out of its owner's list, and its own owned windows on their own.
        _owner?._owned.Remove(this);
        _owner = null;
        foreach (var owned in _owned) owned._owner = null;
        _owned.Clear();
        FailFrameSaves();
        FailPdfSaves();
        if (_tracer.IsRecording && !string.IsNullOrEmpty(_envTracePath))
            _tracer.StopRecording(_envTracePath);
        // The handler the constructor subscribed: the logging one while a frame log is on.
        PlatformWindow.InputReceived -= _inputHandler;
        (_accessibilityBridge as IDisposable)?.Dispose();
        PlatformWindow.Dispose();
    }
}
