using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using HultUI.Core.Platform;
using HultUI.Core.Rendering;
using HultUI.Core.Styling;
using HultUI.Rendering.Skia;
using SDL;
using static SDL.SDL3;

namespace HultUI.Platform.SDL3;

/// <summary>
/// The real-display windowing platform: SDL3 windows with GL-backed Skia
/// surfaces, driven by SDL's event queue.
/// </summary>
public sealed unsafe class SdlWindowingPlatform : IWindowingPlatform, IMonitorSource, IDesktopSettingsSource, IAppLifecycleSource,
    IAppFonts, ITrayPlatform, ISessionEndPlatform
{
    // The event type Wake pushes. SDL hands types out from a counter it never
    // rewinds, so this is registered once per process and shared by every
    // instance (one test session after another would otherwise leak a type each).
    private static uint _wakeEventType;

    // 1 from a Wake that pushed an event until the next PumpEvents has polled: until then
    // the loop is sure to come round before it waits for good, so another Wake need not
    // push. A chatty producer — a file-watcher storm, progress reported at 10 kHz — then
    // costs one atomic exchange per call instead of one queued event each: SDL's queue is
    // finite, and every push also runs the event watchers on the pushing thread.
    private int _wakePending;

    // The text services every window draws and measures with: fonts resolved once, caches
    // shared, and nothing of them left behind when a window closes (a window that built its
    // own leaked its HarfBuzz fonts). The preloaded set when HULTUI_GL_PRELOAD made one.
    // Shared on one thread only: an application's windows all run on its UI thread.
    private SkiaTextServices? _text;

    // The fonts the app registered (Application.RegisterFont): given to _text now, or when it is
    // made or taken from the preload.
    private readonly List<SkiaSharp.SKTypeface> _appFonts = [];

    public SdlWindowingPlatform() : this(RendererKind.Default)
    {
    }

    /// <summary>
    /// Creates the platform, asking for a graphics API.
    ///
    /// <para>The request is recorded now rather than passed to each window, because it is
    /// process-wide: the GL driver preload, the shared text pipeline and the video interop's
    /// hidden GL context all assume one backend. <c>HULTUI_RENDERER</c> still overrides it in
    /// both directions — it is how the design docs' commands select a renderer, and how a
    /// machine where Vulkan misbehaves is got working again without a rebuild.</para>
    /// </summary>
    public SdlWindowingPlatform(RendererKind renderer) : this(renderer, displayColorEvents: false)
    {
    }

    /// <summary>
    /// Creates the platform, asking for a graphics API and for whether Vulkan windows follow
    /// display-colour changes by event.
    /// </summary>
    /// <param name="renderer">See <see cref="SdlWindowingPlatform(RendererKind)"/>.</param>
    /// <param name="displayColorEvents">On Windows 11 22H2 and later, subscribe each Vulkan
    /// window to WinRT's <c>AdvancedColorInfoChanged</c>, so that switching HDR or dragging the
    /// SDR brightness slider reaches it immediately rather than on the next 100 ms poll. For
    /// apps that show HDR content; <c>HULTUI_DISPLAY_INFORMATION</c> overrides it either
    /// way.</param>
    public SdlWindowingPlatform(RendererKind renderer, bool displayColorEvents)
        : this(renderer, displayColorEvents, TimeProvider.System)
    {
    }

    /// <summary>Creates the platform with the timer resolution's hold counted on a clock of the
    /// caller's.</summary>
    /// <param name="renderer">See <see cref="SdlWindowingPlatform(RendererKind)"/>.</param>
    /// <param name="displayColorEvents">See <see cref="SdlWindowingPlatform(RendererKind, bool)"/>.</param>
    /// <param name="timerResolutionClock">What the timer resolution's hold is counted on (see
    /// <see cref="SdlTimerResolution"/>): a test's own clock, so that whether the hold is out at a
    /// wait is the test's to say. The waits themselves are SDL's, in real time.</param>
    /// <param name="preferences">Makes the reader of the desktop's preferences, given what it wakes the
    /// loop with: the system's when null, or a test's.</param>
    internal SdlWindowingPlatform(RendererKind renderer, bool displayColorEvents, TimeProvider timerResolutionClock,
        Func<Action, IDesktopPreferences?>? preferences = null)
    {
        _timerResolution = new SdlTimerResolution(timerResolutionClock);
        SDL3Window.RequestRenderer(renderer);
        SDL3Window.RequestDisplayColorEvents(displayColorEvents);

        // No SDL_Init needed: registering a type only claims a number.
        if (_wakeEventType == 0)
            _wakeEventType = SDL_RegisterEvents(1);

        _preferences = (preferences ?? IDesktopPreferences.Create)(Wake);
    }

    public TimeProvider TimeProvider => TimeProvider.System;

    public IPlatformWindow CreateWindow(string title, int width, int height, WindowStyle style)
    {
        // The portal answers while the window is made.
        if (OperatingSystem.IsLinux()) _preferences?.Start();
        var window = new SDL3Window(title, width, height, style,
            _text ??= WithAppFonts(SDL3Window.TakePreloadedText() ?? new SkiaTextServices()));
        DestroyWaitWindow();
        // After the first window, which is what initializes SDL.
        if (!_self.IsAllocated)
        {
            _self = GCHandle.Alloc(this);
            SDL_AddEventWatch(&LifecycleWatch, GCHandle.ToIntPtr(_self));
            _preferences?.Start();
            if (_sessionEndFollower is { } follower)
                _sessionEnd = OperatingSystem.IsWindows() ? WatchSessionEnd(follower, title)
                    : OperatingSystem.IsLinux() ? new TerminationSignal(follower) : null;
        }
        if (OperatingSystem.IsWindows()) (_sessionEnd as WindowsSessionEnd)?.Follow(window.GetWin32Hwnd());
        return window;
    }

    /// <inheritdoc/>
    public void RegisterFont(Stream font)
    {
        var face = SkiaFontCollection.Read(font);
        _appFonts.Add(face);
        _text?.Register(face);
    }

    private SkiaTextServices WithAppFonts(SkiaTextServices text)
    {
        foreach (var face in _appFonts) text.Register(face);
        return text;
    }

    // ──── The tray (docs/design/DESKTOP-INTEGRATION.md §4) ────

    private readonly List<SdlTray> _trays = [];
    private LinuxTrayPanel? _panel;

    /// <summary>For tests: the bus the Linux panel is looked for on, as <see cref="LinuxTrayPanel"/> takes it.</summary>
    internal string? TrayBus { get; init; }

    /// <inheritdoc/>
    public bool IsTraySupported => OperatingSystem.IsWindows()
        || OperatingSystem.IsLinux() && (_panel ??= new LinuxTrayPanel(Wake, TrayBus)).IsThere;

    ITrayIcon ITrayPlatform.CreateTrayIcon(ITrayIconSource source)
    {
        var tray = new SdlTray(this, source);
        _trays.Add(tray);
        Wake();   // the next pump makes it
        return tray;
    }

    internal void Remove(SdlTray tray) => _trays.Remove(tray);

    /// <summary>Calls back from a worker, and wakes the pump, when the Linux panel has answered
    /// (<see cref="LinuxTrayPanel.WhenItAnswers"/>).</summary>
    internal void WhenTrayPanelAnswers(TimeSpan after, Action then) => _panel?.WhenItAnswers(after, () => { then(); Wake(); });

    private void UpdateTrays(bool displaysChanged)
    {
        if (_trays.Count == 0) return;
        bool supported = IsTraySupported, panelChanged = false;
        if (_panel is { } panel) (supported, panelChanged) = panel.Update();
        // By index: on Linux an icon asks the app for its menu as it is made, and that may add or dispose one.
        for (int i = 0; i < _trays.Count; i++)
        {
            var tray = _trays[i];
            if (panelChanged) tray.PanelChanged();
            if (displaysChanged) tray.DisplaysChanged();
            if (supported) tray.Update();
        }
    }

    // ──── App lifecycle (docs/design/APP-LIFECYCLE.md) ────
    //
    // SDL reports leaving and returning to the screen, and the system's low-memory and ending
    // signals, as events. On Android it pushes them on its own thread, which is HultUI's UI
    // thread (measured: spikes/AndroidHello); on iOS SDL's README asks for them to be handled as
    // they are pushed, since the system may suspend the app before the queue is read. So an event
    // watch handles them, synchronously, when it runs on the UI thread, and the queue brings the
    // rest there; the watch records what it handled so the queue does not handle it twice.
    // SDL never sends them on Windows or Linux, where the app stays in the foreground. The session's end
    // there comes another way (_sessionEnd, docs/design/SESSION-END.md).

    private ISessionEndFollower? _sessionEndFollower;
    private IDisposable? _sessionEnd;

    void ISessionEndPlatform.FollowSessionEnd(ISessionEndFollower follower) => _sessionEndFollower = follower;

    [SupportedOSPlatform("windows")]
    private WindowsSessionEnd WatchSessionEnd(ISessionEndFollower follower, string title) => new(follower, title)
    {
        // Thrown from PumpEvents, as what an app's handler throws inside SDL's watch is.
        Failed = e => _watchFailure ??= ExceptionDispatchInfo.Capture(e),
        Wake = Wake,
    };

    /// <summary>For tests.</summary>
    internal IDisposable? SessionEnd => _sessionEnd;

    private readonly int _uiThread = Environment.CurrentManagedThreadId;
    private GCHandle _self;
    private readonly HashSet<(uint Type, ulong Timestamp)> _handledByWatch = [];
    private ExceptionDispatchInfo? _watchFailure;
    private AppLifecycleState _lifecycle = AppLifecycleState.Foreground;

    /// <inheritdoc/>
    public AppLifecycleState LifecycleState => _lifecycle;

    /// <inheritdoc/>
    public event Action? EnteringBackground;

    /// <inheritdoc/>
    public event Action? EnteredForeground;

    /// <inheritdoc/>
    public event Action? LowMemory;

    /// <inheritdoc/>
    public event Action? Terminating;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static SDLBool LifecycleWatch(IntPtr userdata, SDL_Event* evt)
    {
        // Every event passes through here, mouse motion included: out at once for all but four.
        uint type = evt->type;
        if (type is not ((uint)SDL_EventType.SDL_EVENT_WILL_ENTER_BACKGROUND
            or (uint)SDL_EventType.SDL_EVENT_DID_ENTER_FOREGROUND
            or (uint)SDL_EventType.SDL_EVENT_LOW_MEMORY
            or (uint)SDL_EventType.SDL_EVENT_TERMINATING))
            return true;
        SdlWindowingPlatform? platform = null;
        try
        {
            platform = GCHandle.FromIntPtr(userdata).Target as SdlWindowingPlatform;
            // Another thread pushed it: the queue brings it to the UI thread.
            if (platform is null || Environment.CurrentManagedThreadId != platform._uiThread)
                return true;
            platform._handledByWatch.Add((type, evt->common.timestamp));
            platform.HandleAppEvent(type);
        }
        catch (Exception e)
        {
            // An exception may not cross SDL's C frames: an app handler's is thrown from
            // PumpEvents, on the same thread, once SDL has returned.
            if (platform is not null) platform._watchFailure ??= ExceptionDispatchInfo.Capture(e);
        }
        return true;
    }

    /// <summary>The queue's share: what the watch did not handle as it was pushed.</summary>
    private void DrainAppEvents()
    {
        var events = SDL3Window.AppEvents;
        if (events.Count == 0) return;
        var drained = events.ToArray();
        events.Clear();
        foreach (var (type, timestamp) in drained)
            if (!_handledByWatch.Remove((type, timestamp)))
                HandleAppEvent(type);
    }

    private void HandleAppEvent(uint type)
    {
        switch (type)
        {
            case (uint)SDL_EventType.SDL_EVENT_WILL_ENTER_BACKGROUND:
                if (_lifecycle == AppLifecycleState.Background) return;
                _lifecycle = AppLifecycleState.Background;
                EnteringBackground?.Invoke();
                break;
            case (uint)SDL_EventType.SDL_EVENT_DID_ENTER_FOREGROUND:
                if (_lifecycle == AppLifecycleState.Foreground) return;
                _lifecycle = AppLifecycleState.Foreground;
                EnteredForeground?.Invoke();
                break;
            case (uint)SDL_EventType.SDL_EVENT_LOW_MEMORY:
                // The GPU's caches only on screen (SDL3Window.TrimMemory); the text caches always.
                bool gpu = _lifecycle == AppLifecycleState.Foreground;
                foreach (var window in SDL3Window.All.ToArray()) window.TrimMemory(gpu);
                _text?.TrimCaches();
                LowMemory?.Invoke();
                break;
            case (uint)SDL_EventType.SDL_EVENT_TERMINATING:
                Terminating?.Invoke();
                break;
        }
    }

    /// <remarks>
    /// <para><b>The wake flag is cleared after the poll, not before.</b> Cleared before, a
    /// <see cref="Wake"/> landing between the clear and the poll set it again and pushed an
    /// event the poll then took: the flag said a wake event was queued with none queued, so
    /// every later <see cref="Wake"/> returned without pushing one until the next pump. That
    /// cost at most the 16 ms the idle wait used to last; since the idle loop waits with no
    /// timeout when it owns no deadline, the post waited for the next input. The window is
    /// wide: SDL's first poll pumps the OS (window messages, the event watchers that draw a live
    /// resize, callbacks queued for the main thread) before it takes the queue.</para>
    ///
    /// <para>Cleared after, no wake is lost wherever it lands. Before the clear, its work was
    /// put where the loop looks before it next waits (a post is queued before its wake), and
    /// the loop drains and checks that after this returns. After the clear, it pushes an event
    /// the next wait finds: SDL's wait only peeks. An event pushed during the poll that the
    /// poll left queued (SDL takes, in one poll, only what was queued when it pumped) ends the
    /// next wait at once: a spare pass, not a lost wake. So the work a wake announces must be
    /// read after <see cref="PumpEvents"/> returns, as everything the loop drains is. And
    /// cleared in a <c>finally</c>: a throwing handler must not leave the flag set.</para>
    /// </remarks>
    public bool PumpEvents(Action<IPlatformWindow>? onWindowClose)
    {
        try
        {
            // Passed straight through: an Action<IPlatformWindow> is an Action<SDL3Window>
            // (Action is contravariant), so no adapter is needed. A lambda wrapping it here was
            // a new closure and delegate on every pass of the loop, idle ones included: 88 B
            // (72 B on NativeAOT), 5.7 KB/s in an idle window and 3–4 MB/s while animating.
            bool running = SDL3Window.PollAllEvents(onWindowClose);
            UpdateTrays(SDL3Window.DisplaysChanged);
            if (SDL3Window.DisplaysChanged)
            {
                // A plug, unplug, rotation or scale change usually arrives as several events in one
                // batch; one re-list and one notification covers them all.
                SDL3Window.DisplaysChanged = false;
                _monitors = null;
                MonitorsChanged?.Invoke();
            }
            if ((_preferences?.Update() ?? false) | SDL3Window.DesktopSettingsChanged)
            {
                SDL3Window.DesktopSettingsChanged = false;
                Changed?.Invoke();
            }
            DrainAppEvents();
            if (_watchFailure is { } failure)
            {
                _watchFailure = null;
                failure.Throw();
            }
            return running;
        }
        finally
        {
            // A full fence: the loop's look at its queue after this cannot move before it.
            Interlocked.Exchange(ref _wakePending, 0);
        }
    }

    private IReadOnlyList<MonitorInfo>? _monitors;

    /// <inheritdoc/>
    /// <remarks>Windows lists them through Win32 (<c>EnumDisplayMonitors</c>), in the physical
    /// pixels <see cref="IPlatformWindow.Placement"/> uses there; elsewhere through SDL, in its
    /// window coordinates. Cached until SDL reports a display change.</remarks>
    public IReadOnlyList<MonitorInfo> Monitors =>
        _monitors ??= OperatingSystem.IsWindows() ? WindowsPlacement.Monitors() : SDL3Window.SdlMonitors();

    /// <inheritdoc/>
    public event Action? MonitorsChanged;

    /// <inheritdoc/>
    /// <remarks>SDL reads it at video init and keeps it current (on Linux the XDG desktop
    /// portal's <c>org.freedesktop.appearance</c> <c>color-scheme</c>).</remarks>
    public ColorScheme ColorScheme => SDL3Window.ToColorScheme(SDL_GetSystemTheme());

    // What SDL does not read. Null on a system without a reader.
    private readonly IDesktopPreferences? _preferences;

    /// <summary>For tests, which make no window to start it.</summary>
    internal IDesktopPreferences? Preferences => _preferences;

    /// <inheritdoc/>
    public bool ReducedMotion => _preferences?.ReducedMotion ?? false;

    /// <inheritdoc/>
    public ContrastPreference Contrast => _preferences?.Contrast ?? default;

    /// <inheritdoc/>
    public float TextScale => _preferences?.TextScale ?? 1f;

    /// <inheritdoc/>
    /// <remarks>On Linux SDL reads the portal's change signal only as it pumps events, and
    /// <see cref="WaitForEvents"/> waits on the display connection alone: a change of the colour
    /// scheme wakes the loop through <see cref="LinuxDesktopPreferences"/>, which hears it too.</remarks>
    public event Action? Changed;

    /// <summary>
    /// Idle-frame wait. A null event peeks without popping: whatever arrives stays
    /// queued for the next <see cref="PumpEvents"/>, the one place events are routed.
    /// </summary>
    /// <remarks>
    /// This used to be a hand-written <c>MsgWaitForMultipleObjectsEx</c> on Windows
    /// (and a plain sleep elsewhere) because a sleeping thread does not process Win32
    /// <em>sent</em> messages, which stalled every UI Automation query for the whole
    /// interval. SDL's own wait is the same Win32 call with the same
    /// <c>QS_ALLINPUT</c> mask followed by a pump, so that behaviour is kept — and,
    /// unlike either of the old paths, it is interrupted on every platform by
    /// <see cref="Wake"/> from another thread. The real-window suite in
    /// HultUI.UiTests is the proof for both halves.
    ///
    /// <para><b>A millisecond more on Windows.</b> SDL starts its clock, pumps, and hands
    /// <c>MsgWaitForMultipleObjects</c> what is left of the timeout in whole milliseconds,
    /// rounded down — so a wait of <i>n</i> ms parked for <i>n</i> − 1, and a wait of 1 ms
    /// returned at once. <c>Application.Run</c> waits out the last of a display
    /// interval with exactly such a wait while a window is dirty, so it spun instead: on a
    /// 200 Hz display ~45,000 loop passes a second for 200 frames, each pass pumping,
    /// draining posts and ticking animations. One more millisecond in, the microseconds
    /// SDL spends before it waits come off that instead, and Windows gets the <i>n</i> asked
    /// for. Only Windows: SDL's X11 and Wayland waits take the remainder in nanoseconds
    /// (or round it up), and Cocoa's in seconds, so there it already waits what it is
    /// asked to.</para>
    ///
    /// <para><b>Timer resolution on Windows.</b> A short wait (what is left of a display
    /// interval) asks SDL for 1 ms timer resolution before it starts; a long one gives it back,
    /// partway in, a second after the last short one (<see cref="SdlTimerResolution"/>). Split
    /// there, the wait still ends only when something arrives or its timeout is out.</para>
    /// </remarks>
    public void WaitForEvents(int timeoutMs)
    {
        // An application of a tray icon alone (ExitMode.OnQuit). SDL waits for the system's messages with a
        // window, hidden or not; with none it looks once a millisecond.
        if (_waitWindow == null && !SDL3Window.Any)
        {
            SDL3Window.EnsureSDLInitialized();
            _waitWindow = SDL_CreateWindow((byte*)null, 1, 1, SDL_WindowFlags.SDL_WINDOW_HIDDEN);
            // What SDL tells of the new window would end the wait. No window of ours is there to miss any.
            SDL_FlushEvents((uint)SDL_EventType.SDL_EVENT_WINDOW_FIRST, (uint)SDL_EventType.SDL_EVENT_WINDOW_LAST);
        }
        if (OperatingSystem.IsWindows())
        {
            int releaseIn = _timerResolution.BeforeWait(timeoutMs);
            if (timeoutMs is > 0 and < int.MaxValue)
                timeoutMs++;
            if (releaseIn > 0)
            {
                long start = Stopwatch.GetTimestamp();
                if (Wait(releaseIn + 1)) return;
                _timerResolution.Release();
                if (timeoutMs != Timeout.Infinite)
                {
                    timeoutMs -= (int)Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                    if (timeoutMs <= 0) return;
                }
            }
        }
        Wait(timeoutMs);

        static bool Wait(int ms)
        {
            SDL3Window.AtRest = true;
            try { return SDL_WaitEventTimeout(null, ms); }
            finally { SDL3Window.AtRest = false; }
        }
    }

    private SDL_Window* _waitWindow;

    private void DestroyWaitWindow()
    {
        if (_waitWindow != null) SDL_DestroyWindow(_waitWindow);
        _waitWindow = null;
    }

    // Windows' timer resolution: 1 ms while the loop paces frames, the default while it rests.
    private readonly SdlTimerResolution _timerResolution;

    /// <summary>
    /// Pushes a wake event so a <see cref="WaitForEvents"/> in progress returns at
    /// once. Thread-safe; coalesced until the next <see cref="PumpEvents"/> has polled.
    /// The event carries no window id, so the pump's routing ignores it.
    /// </summary>
    public void Wake()
    {
        if (Interlocked.Exchange(ref _wakePending, 1) == 1)
            return;

        SDL_Event evt = default;
        evt.type = _wakeEventType;
        // Fails (returns false) only before SDL's event subsystem exists, in which
        // case nothing can be waiting either; PumpEvents clears the flag next pass.
        SDL_PushEvent(&evt);
    }

    public void Dispose()
    {
        if (_self.IsAllocated)
        {
            SDL_RemoveEventWatch(&LifecycleWatch, GCHandle.ToIntPtr(_self));
            _self.Free();
        }
        _preferences?.Dispose();
        _sessionEnd?.Dispose();
        _panel?.Dispose();
        DestroyWaitWindow();
        _text?.Dispose();
        _text = null;
        SDL3Window.ShutdownSDL();
    }
}
