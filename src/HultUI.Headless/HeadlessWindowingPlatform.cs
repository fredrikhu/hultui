using HultUI.Core.Platform;
using HultUI.Core.Styling;
using HultUI.Rendering.Skia;
using SkiaSharp;

namespace HultUI.Headless;

/// <summary>
/// The display-free windowing platform: creates <see cref="HeadlessPlatformWindow"/>s
/// and supplies the session's virtual clock. There is no native event queue —
/// input arrives only through explicit injection, so <see cref="PumpEvents"/>
/// never requests quit; what it delivers is a change to the simulated monitors
/// (<see cref="SetMonitors"/>), as a real platform delivers a hot-plug, and to the
/// desktop's settings (<see cref="SetColorScheme"/> and the ones beside it).
/// </summary>
internal sealed class HeadlessWindowingPlatform : IWindowingPlatform, IMonitorSource, IDesktopSettingsSource, ISideBySidePlatform,
    IAppLifecycleSource, IAppFonts, IPermissionSource, ITrayPlatform, ISessionEndPlatform
{
    // ──── The tray (HeadlessSession.TrayIcons) ────

    private readonly List<HeadlessTrayIcon> _trayIcons = [];

    /// <summary>What shows: nothing on a desktop without a tray.</summary>
    public IReadOnlyList<HeadlessTrayIcon> TrayIcons => IsTraySupported ? [.. _trayIcons] : [];

    /// <inheritdoc/>
    public bool IsTraySupported { get; set; } = true;

    ITrayIcon ITrayPlatform.CreateTrayIcon(ITrayIconSource source)
    {
        var icon = new HeadlessTrayIcon(this, source);
        _trayIcons.Add(icon);
        return icon;
    }

    internal void Remove(HeadlessTrayIcon icon) => _trayIcons.Remove(icon);

    /// <summary>The session's permissions (<see cref="HeadlessSession.Permissions"/>).</summary>
    public HeadlessPermissions Permissions { get; } = new();

    IPermissionPlatform IPermissionSource.Permissions => Permissions;

    private readonly HeadlessTimeProvider _time;
    private readonly List<HeadlessPlatformWindow> _windows = [];
    private IReadOnlyList<MonitorInfo> _monitors = [];
    private bool _monitorsChangedPending;
    private ColorScheme _colorScheme;
    private bool _reducedMotion;
    private ContrastPreference _contrast;
    private float _textScale = 1f;
    private bool _desktopSettingsChangedPending;

    // One set of text services for every window, as on the real platforms: built with the
    // first window that needs it, given back when the session ends. Pinned windows measure in
    // other fonts, so they share a set of their own.
    private SkiaTextServices? _text;
    private SkiaTextServices? _pinnedText;

    // The fonts the app registered (Application.RegisterFont), given to _text now and when it is
    // made. Never to _pinnedText: a golden image's text depends on the pinned files alone.
    private readonly List<SKTypeface> _appFonts = [];

    public HeadlessWindowingPlatform(HeadlessTimeProvider time)
    {
        _time = time;
    }

    /// <summary>Scale applied to windows created through the Application (which has no scale parameter).</summary>
    public float NextWindowScale { get; set; } = 1f;

    /// <summary>Options applied to windows this platform creates.</summary>
    public HeadlessOptions? Options
    {
        get => _options;
        set
        {
            _options = value;
            _monitors = value?.Monitors is { Count: > 0 } m ? [.. m] : [];
            _colorScheme = value?.ColorScheme ?? ColorScheme.NoPreference;
            _reducedMotion = value?.ReducedMotion ?? false;
            _contrast = value?.Contrast ?? default;
            _textScale = value?.TextScale ?? 1f;
        }
    }
    private HeadlessOptions? _options;

    public TimeProvider TimeProvider => _time;

    /// <inheritdoc/>
    public IReadOnlyList<MonitorInfo> Monitors => _monitors;

    /// <inheritdoc/>
    public event Action? MonitorsChanged;

    /// <inheritdoc/>
    public ColorScheme ColorScheme => _colorScheme;

    /// <inheritdoc/>
    public bool ReducedMotion => _reducedMotion;

    /// <inheritdoc/>
    public ContrastPreference Contrast => _contrast;

    /// <inheritdoc/>
    public float TextScale => _textScale;

    /// <inheritdoc/>
    public event Action? Changed;

    /// <summary>Changes the simulated desktop's light or dark preference, announced from the next
    /// <see cref="PumpEvents"/> as SDL's theme event is; the value it already has announces nothing.</summary>
    internal void SetColorScheme(ColorScheme scheme) => Set(ref _colorScheme, scheme);

    /// <summary>As <see cref="SetColorScheme"/>, for less motion.</summary>
    internal void SetReducedMotion(bool reduced) => Set(ref _reducedMotion, reduced);

    /// <summary>As <see cref="SetColorScheme"/>, for more contrast.</summary>
    internal void SetContrast(ContrastPreference contrast) => Set(ref _contrast, contrast);

    /// <summary>As <see cref="SetColorScheme"/>, for the text size.</summary>
    internal void SetTextScale(float scale) => Set(ref _textScale, scale);

    private void Set<T>(ref T setting, T value)
    {
        if (EqualityComparer<T>.Default.Equals(setting, value)) return;
        setting = value;
        _desktopSettingsChangedPending = true;
    }

    public IPlatformWindow CreateWindow(string title, int width, int height, WindowStyle style)
    {
        var text = Options?.PinnedText == true
            ? _pinnedText ??= PinnedFonts.CreateServices()
            : _text ??= WithAppFonts(new SkiaTextServices());
        var window = new HeadlessPlatformWindow(title, width, height, NextWindowScale, style, text, Options)
        {
            Desktop = () => _monitors,
        };
        _windows.RemoveAll(w => !w.IsOpen);
        _windows.Add(window);
        window.NoteWhereItIs();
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

    // ──── App lifecycle: driven by the session (HeadlessSession.EnterBackground and the rest),
    //      raised at once on the calling thread, as SDL's event watch raises them on Android.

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
    public event Action? Terminating { add { } remove { } }

    void ISessionEndPlatform.FollowSessionEnd(ISessionEndFollower follower) => SessionEnd = follower;

    /// <summary>The application, for the session's end (<see cref="HeadlessSession.EndSession"/>).</summary>
    internal ISessionEndFollower? SessionEnd { get; private set; }

    /// <summary>The text services the session's windows share, for the low-memory tests.</summary>
    internal SkiaTextServices? TextServices => _text;

    internal void EnterBackground()
    {
        if (_lifecycle == AppLifecycleState.Background) return;
        _lifecycle = AppLifecycleState.Background;
        EnteringBackground?.Invoke();
    }

    internal void EnterForeground()
    {
        if (_lifecycle == AppLifecycleState.Foreground) return;
        _lifecycle = AppLifecycleState.Foreground;
        EnteredForeground?.Invoke();
    }

    internal void SignalLowMemory()
    {
        // A headless window draws on the CPU, so only the text caches, as SDL's platform trims
        // them (its windows also give back what Skia keeps on the GPU).
        _text?.TrimCaches();
        _pinnedText?.TrimCaches();
        LowMemory?.Invoke();
    }

    /// <summary>
    /// Replaces the simulated monitors: a hot-plug. Windows are first moved the way an OS moves
    /// them — one whose monitor went is brought onto the nearest remaining one, a maximized or
    /// full-screen one fills its (possibly resized) monitor again — and the change is announced
    /// from the next <see cref="PumpEvents"/>, as a real display change is.
    /// </summary>
    public void SetMonitors(IReadOnlyList<MonitorInfo> monitors)
    {
        _monitors = [.. monitors];
        foreach (var w in _windows)
            if (w.IsOpen) w.OnDesktopChanged();
        _monitorsChangedPending = true;
    }

    /// <summary>For tests: the next pump asks the application to quit, as SDL's does for Cmd+Q,
    /// a signal or the session ending.</summary>
    internal bool QuitAsked { get; set; }

    /// <summary>Takes the queued wake, as a real platform's pump takes its wake event, and
    /// announces a pending change of the simulated monitors or colour scheme; requests quit only when a test asked
    /// (<see cref="QuitAsked"/>).</summary>
    public bool PumpEvents(Action<IPlatformWindow>? onWindowClose)
    {
        Volatile.Write(ref _wakePending, false);
        if (QuitAsked) return false;
        // The maximize and restore a Windows-like custom frame posts land here, as posted
        // messages do in SDL's pump (HeadlessWindowsFrame), and every window's moves and changes
        // of monitor are told of.
        for (int i = 0; i < _windows.Count; i++)
            if (_windows[i].IsOpen) _windows[i].DeliverPosted();
        // The system's requests to close (HeadlessWindow.AskToClose), handed on as SDL's pump does.
        for (int i = 0; i < _windows.Count; i++)
        {
            var window = _windows[i];
            if (!window.CloseAsked) continue;
            window.CloseAsked = false;
            if (window.IsOpen) onWindowClose?.Invoke(window);
        }
        if (_monitorsChangedPending)
        {
            _monitorsChangedPending = false;
            MonitorsChanged?.Invoke();
        }
        if (_desktopSettingsChangedPending)
        {
            _desktopSettingsChangedPending = false;
            Changed?.Invoke();
        }
        return true;
    }

    // A Wake not yet taken by a pump: the next wait returns at once, as a real platform's does
    // with its wake event queued.
    private bool _wakePending;

    /// <summary>How many times a wait was ended by a <see cref="Wake"/> (tests of the producers
    /// that must wake the loop).</summary>
    internal int WakesTaken { get; private set; }

    /// <summary>The virtual time a wait with no deadline and no event to come runs to:
    /// <see cref="HeadlessSession.RunLoop"/>'s limit, past which the run fails. Null outside a run.</summary>
    internal long? Horizon { get; set; }

    /// <summary>The period of the event source <see cref="HeadlessSession.RunLoop"/> was given,
    /// or null: then nothing arrives, and a wait runs its whole timeout.</summary>
    internal TimeSpan? EventEvery { get; private set; }

    private Action? _onEvent;
    private TimeSpan _untilEvent;

    /// <summary>Starts (or, with null, stops) an event every <paramref name="every"/> of virtual
    /// time, the first one period from now, each running <paramref name="onEvent"/>. With
    /// <paramref name="endsWait"/> false an event runs inside the wait without ending it, as a
    /// message SDL makes no event of does (<c>WM_GETOBJECT</c>, a DispatcherQueue item, a
    /// WebView2 callback): only a <see cref="Wake"/> it makes, or the timeout, ends the wait.</summary>
    internal void SetEventSource(TimeSpan? every, Action? onEvent, bool endsWait = true)
    {
        if (every is { } period && period <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(every), "An event source needs a period above zero.");
        EventEvery = every;
        _onEvent = every is null ? null : onEvent;
        _untilEvent = every ?? TimeSpan.Zero;
        _eventsEndWaits = endsWait;
    }

    private bool _eventsEndWaits = true;

    /// <summary>How many times <see cref="Wake"/> was called, from any thread.</summary>
    internal int WakeCalls => Volatile.Read(ref _wakeCalls);
    private int _wakeCalls;

    /// <summary>
    /// Where <c>Application.Run</c> parks between frames. Time here is virtual, so a wait is
    /// time moving on: the whole timeout, or up to the next event of the source
    /// <see cref="HeadlessSession.RunLoop"/> set, which ends the wait early as an arriving
    /// event does on a real platform. Nothing sleeps.
    /// </summary>
    /// <remarks>
    /// A wake queued before the wait (<see cref="Wake"/>) ends it at once, without time moving.
    /// A wait with no limit (<see cref="Timeout.Infinite"/>) runs to the next event of the
    /// source, or, with none, to just past the run's <see cref="Horizon"/>: nothing can arrive,
    /// so the run's condition is asked once more and the run fails if it is still unmet.
    /// </remarks>
    public void WaitForEvents(int timeoutMs)
    {
        if (Volatile.Read(ref _wakePending))
        {
            WakesTaken++;
            return;
        }
        bool infinite = timeoutMs == Timeout.Infinite;
        var wait = TimeSpan.FromMilliseconds(Math.Max(0, timeoutMs));
        if (infinite && Horizon is not { } && !(EventEvery is not null && _eventsEndWaits))
            throw new InvalidOperationException(
                "The loop parked with no deadline and nothing that could wake it, outside HeadlessSession.RunLoop.");
        while (EventEvery is { } every)
        {
            if (!infinite && _untilEvent > wait)
            {
                _untilEvent -= wait;
                break;
            }
            if (infinite && !_eventsEndWaits && Horizon is { } limit && _time.GetTimestamp() + _untilEvent.Ticks > limit)
                break;
            _time.Advance(_untilEvent);
            wait -= _untilEvent;
            _untilEvent = every;
            _onEvent?.Invoke();
            if (_eventsEndWaits) return;
            // An event that does not end the wait: only a wake made in it does.
            if (Volatile.Read(ref _wakePending))
            {
                WakesTaken++;
                return;
            }
        }
        if (infinite)
        {
            long now = _time.GetTimestamp();
            _time.Advance(TimeSpan.FromTicks(Math.Max(0, Horizon!.Value - now) + 1));
            return;
        }
        _time.Advance(wait);
    }

    /// <summary>Ends the next wait at once (the one in progress has already ended: a wait here is
    /// time moving on, not a thread parked). Taken by the next <see cref="PumpEvents"/>, as a real
    /// platform's wake event is.</summary>
    public void Wake()
    {
        Interlocked.Increment(ref _wakeCalls);
        Volatile.Write(ref _wakePending, true);
    }

    /// <summary>Gives back the text services the windows shared; the windows are gone by now.</summary>
    public void Dispose()
    {
        _text?.Dispose();
        _pinnedText?.Dispose();
    }
}
