using System.Collections.Concurrent;
using System.Diagnostics;
using HultUI.Core.Accessibility;
using HultUI.Core.Animation;
using HultUI.Core.Components;
using HultUI.Core.DevTools;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Localization;
using HultUI.Core.Platform;
using HultUI.Core.Reactivity;
using HultUI.Core.Rendering;
using HultUI.Core.Spelling;
using HultUI.Core.Styling;
using HultUI.Core.Threading;
using HultUI.DevTools;
using HultUI.Platform.SDL3;

namespace HultUI;

/// <summary>When <see cref="Application.Run"/> ends; see <see cref="Application.ExitMode"/>.</summary>
public enum ExitMode
{
    /// <summary>With the last window. A hidden window (<see cref="Window.Hide"/>) is still open.</summary>
    OnLastWindowClosed,
    /// <summary>Only on <see cref="Application.Quit"/>, or when the system ends the application: it runs
    /// on with no window at all, in the tray for one.</summary>
    OnQuit,
}

/// <summary>How often the frame loop may render; see <see cref="Application.FramePacing"/>.</summary>
public enum FramePacing
{
    /// <summary>At most once per display interval. Events are still handled as they arrive.</summary>
    Display,
    /// <summary>Whenever anything is dirty, as fast as the GPU returns. For measuring.</summary>
    Unlimited,
}

public sealed class Application : IDisposable
{
    private static Application? _current;

    // Every application alive in this process, oldest first: one, except under HultUI.Headless,
    // whose sessions may run side by side (ISideBySidePlatform). Guarded by itself.
    private static readonly List<Application> s_live = [];

    // The application the running code is for: set where one is entered, and carried by the
    // ExecutionContext into the work that code starts (Task.Run, timers, async I/O), so a
    // worker's InvokeOnMainThread reaches the application that started it.
    private static readonly AsyncLocal<Application?> s_ambient = new();

    // This application's tweens, while another's are current (AnimationManager.Use).
    private readonly AnimationSet _animations;
    private UIThreadSynchronizationContext? _syncContext;
    // The thread this application was last entered on.
    private int _threadId;

    /// <summary>The hop <see cref="AsyncLoader{T}"/> producers take for this application (a
    /// headless session's deferred queue); null for the thread pool. See <see cref="AsyncWork"/>.</summary>
    internal Action<Func<Action?>>? AsyncScheduler { get; set; }

    /// <summary>The tweens this application steps.</summary>
    internal AnimationSet Animations => _animations;

    internal bool IsDisposed => _disposed;

    private readonly IWindowingPlatform _platform;
    private readonly List<Window> _windows = [];

    /// <summary>The icons in the tray, taken away with the application: Windows leaves the icon of an
    /// application that ended without it until the pointer passes over it.</summary>
    internal List<TrayIcon> TrayIcons { get; } = [];
    private readonly ConcurrentQueue<Action> _mainThreadQueue = new();
    private Theme _theme = Theme.Light;
    private bool _disposed;
    private bool _quitRequested;
    private bool _firstFrameTraced;
    private Action<IPlatformWindow>? _onWindowClose;

    /// <summary>The window whose GL driver's one-time thread walk waits to be set off, once it has
    /// settled and rests (<see cref="SetOffDriverThreadWalkIfResting"/>); null when none waits.</summary>
    private Window? _driverWalkWindow;
    /// <summary>When <see cref="_driverWalkWindow"/> has settled, on the platform's clock.</summary>
    private long _driverWalkAt;

    /// <summary>How long after its first frame a window's GL driver walk waits at least, and then
    /// for the window to rest: past the work an app does as it shows (Junction draws its repository
    /// view ~95 ms after the first frame and rests from ~0.18 s to ~0.5 s), and before a user's
    /// first request (the walk, 45–90 ms, was over by ~0.29 s, before a Meridian send at 0.34 s;
    /// waiting 500 ms instead, that send's second frame waited it out, 60–64 ms).</summary>
    internal const int DriverWalkSettleMs = 200;

    /// <summary>The windowing platform this application runs on.</summary>
    internal IWindowingPlatform Platform => _platform;

    /// <summary>
    /// The clock this application runs on: the system clock behind a real window, and the
    /// manually advanced one under a headless session, where it moves only when a frame is
    /// pumped.
    ///
    /// <para>Anything whose behavior depends on elapsed time should read it here rather than
    /// from <see cref="DateTime"/> or <c>Environment.TickCount64</c>. A wall clock makes such
    /// code untestable in the specific way that hurts: it passes alone and fails in a full run,
    /// because the only thing that changed was how busy the machine was. The pointer's
    /// double-click window has always been measured this way (see <c>PointerState</c>); this
    /// makes the same clock available to applications.</para>
    /// </summary>
    public TimeProvider Time => _platform.TimeProvider;

    /// <summary>
    /// The most recently created Application instance. Used by hot reload to find the running app.
    /// </summary>
    internal static Application? Current => _current;

    /// <summary>Whether this is the oldest application alive in the process (the only one, unless
    /// headless sessions run side by side). <see cref="FrameRequests"/> serves an empty request
    /// from it.</summary>
    internal bool IsOldestLive
    {
        get { lock (s_live) return s_live.Count > 0 && s_live[0] == this; }
    }

    /// <summary>Whether any application alive has an open window titled <paramref name="title"/>,
    /// read from one application's UI thread about all of them: for <see cref="FrameRequests"/>,
    /// which only says no window has the title when none does.</summary>
    internal static bool AnyOpenWindowTitled(string title)
    {
        Application[] live;
        lock (s_live) live = [.. s_live];
        foreach (var app in live)
        {
            // Another application's list, copied whole (List.CopyTo never throws on a change).
            foreach (var window in app._windows.ToArray())
                if (window is not null && window.IsOpen && window.Title == title) return true;
        }
        return false;
    }

    /// <summary>
    /// The first window created by this application.
    /// </summary>
    public Window PrimaryWindow => _windows.Count > 0
        ? _windows[0]
        : throw new InvalidOperationException("No windows created.");

    /// <summary>All currently tracked windows (including closed ones not yet disposed).</summary>
    public IReadOnlyList<Window> Windows => _windows;

    // ──── App lifecycle (docs/design/APP-LIFECYCLE.md) ────

    /// <summary>
    /// Whether the app is on screen. Always <see cref="AppLifecycleState.Foreground"/> on Windows
    /// and Linux, where minimizing a window is not leaving the app; on Android it follows Home,
    /// the app switcher and the screen lock. While it is <see cref="AppLifecycleState.Background"/>
    /// HultUI draws nothing, and the UI thread goes on running posted work, timers and
    /// <c>await</c> continuations.
    /// </summary>
    public AppLifecycleState LifecycleState =>
        (_platform as IAppLifecycleSource)?.LifecycleState ?? AppLifecycleState.Foreground;

    /// <summary>
    /// Raised on the UI thread, synchronously, as the app leaves the screen. The last moment the
    /// app can count on: Android may end the process later without telling it. Save state here,
    /// quickly. <see cref="LifecycleState"/> already reads Background, and nothing is drawn
    /// until <see cref="EnteredForeground"/>. Never raised on Windows or Linux.
    /// </summary>
    public event Action? EnteringBackground;

    /// <summary>Raised on the UI thread when the app is back on screen, before its first frame.
    /// Every window is drawn afresh after it. Never raised on Windows or Linux.</summary>
    public event Action? EnteredForeground;

    /// <summary>
    /// Raised on the UI thread when the system asks for memory back, after HultUI has emptied its
    /// own caches: the text shaping caches, and Skia's GPU caches while the app is on screen (in
    /// the background they wait: docs/design/APP-LIFECYCLE.md). Drop what can be loaded again; a full,
    /// compacting garbage collection follows the handlers. On Android this comes on most trips to
    /// the background (the system's <c>onTrimMemory</c>), not only when memory is short.
    /// </summary>
    public event Action? LowMemory;

    /// <summary>Raised on the UI thread when the system ends the app, where it says so (Android
    /// rarely does). Best effort: do not rely on it to save; save in <see cref="EnteringBackground"/>.</summary>
    public event Action? Terminating;

    /// <summary>
    /// The system's own back, run when a <see cref="Core.Events.KeyCode.Back"/> found nothing to
    /// do in the app (docs/design/ANDROID-PLATFORM.md §4): on Android, set by
    /// <c>HultUI.Platform.Android</c>'s activity, it moves the app to the background. Null on the
    /// desktop, where an unhandled Back does nothing more. Called on the UI thread.
    /// </summary>
    internal static Action? SystemBack { get; set; }

    /// <summary>
    /// Told the theme as an application starts and whenever <see cref="Theme"/> changes, so the
    /// platform's own bars can match it: on Android, set by <c>HultUI.Platform.Android</c>'s
    /// activity, the status bar's icons turn dark over a light theme, where Android's default
    /// white icons were invisible over HultUI's white background. Null on the desktop.
    /// </summary>
    internal static Action<Theme>? SystemBarsFollow { get; set; }

    /// <summary>The background gate: nothing is drawn, presented or uploaded while it holds.</summary>
    internal bool InBackground => LifecycleState == AppLifecycleState.Background;

    private void OnEnteringBackground() => UnhandledExceptions.Call(EnteringBackground);

    private void OnEnteredForeground()
    {
        // The surface the app draws into is new (Android makes one on every return), and the
        // first frame drawn into it does not show: each window draws everything twice.
        foreach (var window in _windows)
            if (window.IsOpen) window.SettleRedraw();
        UnhandledExceptions.Call(EnteredForeground);
    }

    private void OnLowMemory()
    {
        UnhandledExceptions.Call(LowMemory);
        // What the platform's caches and the app's handlers let go of, given back to the system.
        System.Runtime.GCSettings.LargeObjectHeapCompactionMode = System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce;
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
    }

    /// <summary>
    /// The desktop's monitors: bounds, work area, scale, orientation, which is primary. Empty
    /// when the platform cannot say (a hosted control, a headless session given no monitors);
    /// treat that as one screen. In no particular order — see
    /// <see cref="MonitorInfo.InReadingOrder"/>. Place a window on one with
    /// <see cref="Window.MoveToMonitor"/>.
    /// </summary>
    public IReadOnlyList<MonitorInfo> Monitors => (_platform as IMonitorSource)?.Monitors ?? [];

    /// <summary>
    /// Raised on the UI thread when a monitor is connected or disconnected, or one changes
    /// position, resolution, orientation or scale. <see cref="Monitors"/> already holds the new
    /// list. The OS has by then moved windows off a monitor that went; an app that put windows
    /// on particular monitors re-arranges them here.
    /// </summary>
    public event Action? MonitorsChanged;

    /// <summary>
    /// The desktop's light or dark preference: on Linux the XDG desktop portal's
    /// <c>org.freedesktop.appearance</c> <c>color-scheme</c>, on Windows and macOS the system's
    /// app mode. <see cref="ColorScheme.NoPreference"/> when the desktop states none or the
    /// platform cannot read it. Read it before the first frame to start in the right theme, and
    /// follow <see cref="DesktopSettingsChanged"/>; HultUI never changes <see cref="Theme"/> itself.
    /// </summary>
    public ColorScheme DesktopColorScheme => (_platform as IDesktopSettingsSource)?.ColorScheme ?? ColorScheme.NoPreference;

    /// <summary>
    /// Whether the user asked the desktop for less motion: "Animation effects" off on Windows,
    /// "Reduce animation" on GNOME, "Remove animations" on Android. HultUI follows it: tweens go to
    /// their end at once unless they are <see cref="TweenBuilder{T}.Essential"/>, and busy marks pulse
    /// where they are (docs/ANIMATIONS.md). Elements read it as <see cref="Animate.ReducedMotion"/>.
    /// </summary>
    public bool DesktopReducedMotion => _platform is IDesktopSettingsSource { ReducedMotion: true };

    /// <summary>
    /// Whether the user asked the desktop for more contrast, and on Windows the colours of their
    /// contrast theme. HultUI reports it and never changes <see cref="Theme"/> itself:
    /// <see cref="Theme.For"/> gives the theme for it.
    /// </summary>
    public ContrastPreference DesktopContrast => (_platform as IDesktopSettingsSource)?.Contrast ?? default;

    /// <summary>
    /// The size of text the user asked the desktop for: 1 is the usual, 1.5 half as large again. Up
    /// to 2.25 on Windows, 2 on Android, and about 3 on GNOME. The windows follow it
    /// (<see cref="FollowsDesktopTextScale"/>).
    /// </summary>
    public float DesktopTextScale => (_platform as IDesktopSettingsSource)?.TextScale ?? 1f;

    private SpellingService? _spelling;
    private bool _choseSpellChecker;

    /// <summary>
    /// Who says whether a word is spelled right, in the fields that ask for it. The system's own unless set:
    /// Windows' spell-checker, Enchant on Linux where it is installed. Null marks nothing, which is
    /// also what a system without a spell-checker does, and one without a dictionary for the language. A headless
    /// session starts with null, so no test depends on the machine's dictionaries; give it a <see cref="WordListSpellChecker"/>.
    /// </summary>
    public ISpellChecker? SpellChecker
    {
        get => Spelling.Checker;
        set
        {
            UIThread.VerifyAccess("Application.SpellChecker");
            _choseSpellChecker = true;
            Spelling.Checker = value;
        }
    }

    /// <summary>
    /// The dictionaries <see cref="SpellChecker"/> holds this user's text to, by language tag ("en-GB", "sv"), the
    /// likeliest first: for a setting that says which languages are checked. Empty when nothing is checked, for want of
    /// a checker or of a dictionary for any of the user's languages. Finding them can take 60 ms, off the UI thread. A
    /// language added to the system is there when the application next starts.
    /// </summary>
    public Task<IReadOnlyList<string>> GetSpellingDictionariesAsync()
    {
        UIThread.VerifyAccess("Application.GetSpellingDictionariesAsync");
        return Spelling.Dictionaries();
    }

    /// <summary>What is known of the words in this application's fields. Made when the first one asks.</summary>
    internal SpellingService Spelling
    {
        get
        {
            if (_spelling is not null) return _spelling;
            // A headless session runs background work at a fixed place in its frame, and a test may wait for
            // the suggestions for as long as a busy machine takes.
            _spelling = new SpellingService(
                work => { if (AsyncScheduler is { } scheduler) scheduler(() => { work(); return null; }); else _ = Task.Run(work); },
                Post,
                AsyncScheduler is null ? TimeSpan.FromMilliseconds(150) : Timeout.InfiniteTimeSpan);
            if (!_choseSpellChecker && _platform is not ISideBySidePlatform) _spelling.Checker = new SystemSpellChecker();
            return _spelling;
        }
    }

    private bool _followsDesktopTextScale = true;

    /// <summary>
    /// Whether windows are drawn larger by <see cref="DesktopTextScale"/>, everything in them and not
    /// the text alone, as with <see cref="Window.UserScale"/>, which it multiplies. True by default.
    /// Set it to false in an app that sizes its text by <see cref="DesktopTextScale"/> itself; set
    /// before <see cref="Run"/>, its windows open at their usual size. On X11 the desktop has put the
    /// text size into the display's scale already, for every program, and this changes nothing
    /// (docs/THEMES.md).
    /// </summary>
    public bool FollowsDesktopTextScale
    {
        get => _followsDesktopTextScale;
        set
        {
            UIThread.VerifyAccess("Application.FollowsDesktopTextScale");
            if (_followsDesktopTextScale == value) return;
            _followsDesktopTextScale = value;
            FollowTextScale();
        }
    }

    private void FollowTextScale()
    {
        foreach (var window in _windows) FollowTextScale(window.PlatformWindow);
    }

    private void FollowTextScale(IPlatformWindow window) =>
        window.TextScale = _followsDesktopTextScale ? DesktopTextScale : 1f;

    /// <summary>Raised on the UI thread when a desktop setting changed: the colour scheme, less motion,
    /// the contrast or the text size. The properties already hold the new values.</summary>
    public event Action? DesktopSettingsChanged;

    private void OnDesktopSettingsChanged()
    {
        bool reduced = DesktopReducedMotion;
        if (_animations.ReducedMotion != reduced)
        {
            _animations.ReducedMotion = reduced;
            // A moving picture that stood still starts when it is next drawn.
            foreach (var window in _windows) window.Root?.MarkPaintDirty();
        }
        FollowTextScale();
        UnhandledExceptions.Call(DesktopSettingsChanged);
    }

    // ──── Unhandled exceptions ────

    private Action<UnhandledExceptionReport>? _unhandledException;
    private Func<UnhandledExceptionReport, bool>? _tellUnhandledException;

    /// <summary>
    /// An exception came out of the app's code and nobody caught it: an event handler, a build, an
    /// effect, posted work or the rest of an <c>async void</c> method, an animation, an element's
    /// drawing. Set <see cref="UnhandledExceptionReport.Handled"/> to go on;
    /// <see cref="UnhandledExceptionSource"/> says what is left after each. Not handled, and with
    /// nobody listening, it leaves <see cref="Run"/>.
    /// <code>
    /// app.UnhandledException += e =>
    /// {
    ///     log.Error(e.Source, e.Exception);
    ///     toasts.Flash("Something went wrong.");
    ///     e.Handled = true;
    /// };
    /// </code>
    /// </summary>
    /// <remarks>
    /// <para>On the UI thread. One thrown while a component builds or a frame is made is told when
    /// that is over, so what the handler writes, shows or opens takes effect.</para>
    ///
    /// <para>Three kinds never end the application, handled or not: what a screen reader asked for,
    /// a drag from another program, and a frame drawn during a resize. With nobody listening they
    /// are written to stderr.</para>
    ///
    /// <para>Nor does what a <see cref="Core.Components.ErrorBoundary"/> took and shows its fallback for:
    /// it is told with <see cref="UnhandledExceptionReport.Handled"/> already true.</para>
    ///
    /// <para>Not told: a <see cref="Task"/> that failed and that nobody awaits
    /// (<see cref="TaskScheduler.UnobservedTaskException"/> has those), an exception on another
    /// thread, and one from the layout pass, a theme or the graphics device, which leave
    /// <see cref="Run"/> as ever.</para>
    /// </remarks>
    public event Action<UnhandledExceptionReport>? UnhandledException
    {
        add
        {
            _unhandledException += value;
            FollowUnhandledExceptions();
        }
        remove
        {
            _unhandledException -= value;
            FollowUnhandledExceptions();
        }
    }

    /// <summary>With a listener the places that run app code catch, and tell this; with none they do
    /// not catch at all (<see cref="UnhandledExceptions"/>).</summary>
    private void FollowUnhandledExceptions()
    {
        _tellUnhandledException = _unhandledException is { } listeners
            ? report => { listeners(report); return report.Handled; }
            : null;
        if (_current == this) UnhandledExceptions.Listener = _tellUnhandledException;
    }

    /// <summary>
    /// Schedules an action to run on the main (UI) thread during the next
    /// frame, and wakes the loop if it is parked between frames so that frame
    /// starts now. Use this to safely update component state from background
    /// threads (e.g. filesystem watchers, async completions).
    /// </summary>
    /// <remarks>
    /// With headless sessions side by side, the action goes to the application the calling code
    /// runs for: the one whose synchronization context this thread has (its UI thread, its await
    /// continuations), else the one whose code started this work (it flows with the
    /// <see cref="ExecutionContext"/>), else the one entered last. With one application, it is
    /// that one. A caller that holds its application can <see cref="Post"/> to it instead.
    /// </remarks>
    public static void InvokeOnMainThread(Action action) => ForCallingCode?.Post(action);

    /// <summary>
    /// The application the calling code runs for, as <see cref="InvokeOnMainThread"/> picks it: the
    /// one whose synchronization context this thread has, else the one whose code started this work,
    /// else the one entered last. An application since disposed is no answer: work it started (a
    /// long-lived worker made in one test and used by the next) goes to the current one.
    /// </summary>
    internal static Application? ForCallingCode =>
        SynchronizationContext.Current is UIThreadSynchronizationContext { Owner: { _disposed: false } owner }
            ? owner
            : s_ambient.Value is { _disposed: false } ambient ? ambient : _current;

    // Work posted with PostUnlessGone that has not run yet: Dispose runs what is left.
    private readonly List<RunOnce> _mustRun = [];

    /// <summary>
    /// <see cref="Post"/> for work that must run even if this application goes first: a task's
    /// completion that something awaits (Permissions' answer). Should the application be disposed
    /// before its loop runs it, it runs then, on the disposing thread. False, and nothing posted,
    /// when the application is already gone: the caller runs it itself.
    /// </summary>
    internal bool PostUnlessGone(Action action)
    {
        if (_disposed) return false;
        var once = new RunOnce(action, _mustRun);
        lock (_mustRun) _mustRun.Add(once);
        Post(once.Run);
        // Disposed between the check and the post: its queue is never drained again.
        if (_disposed) once.Run();
        return true;
    }

    private sealed class RunOnce(Action action, List<RunOnce> owner)
    {
        private int _ran;

        public void Run()
        {
            if (Interlocked.Exchange(ref _ran, 1) == 1) return;
            lock (owner) owner.Remove(this);
            action();
        }
    }

    /// <summary>
    /// <see cref="InvokeOnMainThread"/> for work that belongs to this application: it runs here or
    /// nowhere, on its UI thread during its next frame, from any thread. Work that waits on another
    /// thread and posts back later (a load's retry) takes the application it was started under, not
    /// the one current when it lands: an application disposed meanwhile and its successor (a test
    /// host's next session, a replaced WinForms host) are different applications, and the
    /// successor's loop must neither wake for it nor run it. A disposed application's queue is never
    /// drained again, so what it is sent there is dropped.
    /// </summary>
    public void Post(Action action)
    {
        _mainThreadQueue.Enqueue(action);
        if (FrameLog.On) FrameLog.Post();
        WakeIfParked(WakeSource.Post);
    }

    /// <summary>
    /// Makes this the application the code on this thread runs for: <see cref="Current"/>, the
    /// target of an <see cref="InvokeOnMainThread"/> it makes or starts, its synchronization
    /// context (once one is installed), its tweens, its <see cref="AsyncLoader{T}"/> hop and the
    /// UI-thread binding. HultUI.Headless enters a session's application wherever a test drives
    /// it (a pump, input, a root), so sessions side by side keep to their own. A no-op with one
    /// application.
    /// </summary>
    internal void Enter()
    {
        if (_disposed || (_current == this && s_live.Count == 1)) return;
        Switch();
    }

    private void Switch()
    {
        _current = this;
        _threadId = Environment.CurrentManagedThreadId;
        if (s_ambient.Value != this) s_ambient.Value = this;
        if (_syncContext is not null && SynchronizationContext.Current != _syncContext)
            SynchronizationContext.SetSynchronizationContext(_syncContext);
        AnimationManager.Use(_animations);
        UnhandledExceptions.Listener = _tellUnhandledException;
        AsyncWork.SetScheduler(AsyncScheduler);
        if (UIThread.BoundThreadId != _threadId) UIThread.Bind();
    }

    /// <summary>
    /// Takes this application out of the process: hands <see cref="Current"/> and the rest of
    /// what <see cref="Enter"/> switches to the most recent application left on this thread, or
    /// returns them to their inert state when there is none here.
    /// </summary>
    private void Leave()
    {
        Application? next;
        lock (s_live)
        {
            s_live.Remove(this);
            next = s_live.Count > 0 ? s_live[^1] : null;
        }
        if (s_ambient.Value == this) s_ambient.Value = null;
        if (_current != this) return;
        UnhandledExceptions.Reset();
        if (next is not null && next._threadId == Environment.CurrentManagedThreadId)
        {
            next.Switch();
            return;
        }
        // One left behind on another thread (a session a test never disposed) stays reachable
        // through Current, but this thread is not its UI thread.
        _current = next;
        // Return the guard to its inert state. A test host that runs the next
        // session on a different pool thread would otherwise inherit this
        // binding and fail on a thread that is legitimately its UI thread.
        UIThread.Unbind();
        AsyncWork.SetScheduler(null);
    }

    /// <summary>
    /// Unparks the frame loop after queued work. Not from the UI thread while the loop runs:
    /// the loop drains the work in this pass, or, posted after the drain, names it as due now
    /// before it waits (NextDeadline); a wake would only queue a spurious event. From the UI thread while the loop is parked,
    /// yes: that is a callback the wait itself dispatched (a WebView2 event, a DispatcherQueue
    /// item), and the wait, which may have no deadline, would not end for it.
    /// </summary>
    private void WakeIfParked(WakeSource source)
    {
        if (Environment.CurrentManagedThreadId == UIThread.BoundThreadId && !_parked) return;
        WakeLoop(source);
    }

    /// <summary>Unparks the frame loop, or makes its next wait return at once. Any thread.</summary>
    internal void WakeLoop(WakeSource source)
    {
        if (FrameLog.On) FrameLog.Wake(source);
        _platform.Wake();
    }

    // Whether the loop is in the platform's wait (RunUntil). UI thread only.
    private bool _parked;

    // The parked loop's wake for UI-thread work done inside the wait (UIThread.Park), made once.
    private Action? _wakeFromParked;

    private Action? _wakeForAwait;

    public Theme Theme
    {
        get => _theme;
        set
        {
            _theme = value ?? throw new ArgumentNullException(nameof(value));
            foreach (var w in _windows)
                w.MarkStyleDirty();
            SystemBarsFollow?.Invoke(_theme);
        }
    }

    private LayoutDirection _layoutDirection;

    /// <summary>
    /// Which side a line starts on in every window: <see cref="LayoutDirection.Rtl"/> for an app shown in
    /// Hebrew, Arabic or another language read from the right, and then the whole interface is the mirror
    /// image of the left-to-right one. Left to right unless it is set: HultUI does not take it from the
    /// system, since only the app knows whether it is translated. An app that is sets it as it starts, and
    /// again when its language changes:
    /// <code>
    /// app.LayoutDirection = CultureInfo.CurrentUICulture.TextInfo.IsRightToLeft
    ///     ? LayoutDirection.Rtl : LayoutDirection.Ltr;
    /// </code>
    /// What reads from the left in every language, such as code, says so for itself:
    /// <c>.LayoutDirection(LayoutDirection.Ltr)</c>. See docs/RIGHT-TO-LEFT.md.
    /// </summary>
    public LayoutDirection LayoutDirection
    {
        get => _layoutDirection;
        set
        {
            if (_layoutDirection == value) return;
            _layoutDirection = value;
            foreach (var w in _windows)
                w.MarkStyleDirty();
        }
    }

    // Convenience accessors that delegate to PrimaryWindow
    public PerformanceCounters Performance => PrimaryWindow.Performance;
    public DevToolsOverlay DevTools => PrimaryWindow.DevTools;
    public IClipboard Clipboard => PrimaryWindow.Clipboard;
    public IFileDialogs FileDialogs => PrimaryWindow.FileDialogs;

    // ──── DevTools inspector ────

    private InspectorHost? _inspectorHost;

    /// <summary>The inspector host, or null until the panel is opened for the first time.</summary>
    internal InspectorHost? InspectorHost => _inspectorHost;

    /// <summary>
    /// Whether the framework's built-in developer chords are live: <b>Ctrl+Shift+I</b>
    /// (element inspector), <b>F12</b> (performance HUD), and <b>F11</b> (trace
    /// recording). Set false in apps that bind those chords themselves, or in shipped
    /// builds where a developer surface has no business appearing.
    ///
    /// Turning it off suppresses only the chords. <see cref="OpenInspector"/>,
    /// <see cref="DevTools"/>, and the <c>HULTUI_TRACE</c> environment variable all
    /// still work, so an app can offer any of it on its own terms.
    /// </summary>
    public bool DevToolsHotkeysEnabled { get; set; } = true;

    /// <summary>
    /// Whether this application's windows can make activation tokens on Wayland
    /// (<see cref="Window.RequestActivationToken"/>). A compositor lets a token's window take focus
    /// only when the token carries the serial of the person's latest key or click, which SDL keeps to
    /// itself; with this on, the platform also listens to the seat — a second keyboard and pointer
    /// listener that records the serial of each key and each button press. Off by default: an app
    /// that starts no programs has no use for it. Turn it on once, on the UI thread, right after
    /// creating the application; before the first key or click after that there is no serial, and
    /// <see cref="Window.RequestActivationToken"/> returns null. Turning it off leaves the
    /// listeners with the compositor until the app ends (the protocol version used has no way to
    /// release them), so do not toggle it.
    /// No effect off Wayland, where tokens need no listening, or in a headless session.
    /// </summary>
    public bool ActivationTokensEnabled
    {
        get => _activationTokensEnabled;
        set
        {
            UIThread.VerifyAccess("Application.ActivationTokensEnabled");
            if (_activationTokensEnabled == value) return;
            _activationTokensEnabled = value;
            if (_platform is SdlWindowingPlatform) SDL3Window.SetActivationTracking(value);
        }
    }

    private bool _activationTokensEnabled;

    /// <summary>True while the inspector panel is open.</summary>
    public bool IsInspectorOpen => _inspectorHost?.IsOpen ?? false;

    /// <summary>
    /// Opens the DevTools inspector against <paramref name="target"/> (default: the
    /// primary window), raising it if it is already open. With
    /// <paramref name="startPicking"/> the picker is armed immediately, so the next
    /// click in the inspected window selects an element instead of operating it.
    /// </summary>
    public void OpenInspector(Window? target = null, bool startPicking = false)
    {
        _inspectorHost ??= new InspectorHost(this);
        _inspectorHost.Open(target ?? PrimaryWindow, startPicking);
    }

    /// <summary>Closes the inspector panel. No-op when it isn't open.</summary>
    public void CloseInspector() => _inspectorHost?.Close();

    internal void ToggleInspector(Window target, bool startPicking)
    {
        _inspectorHost ??= new InspectorHost(this);
        _inspectorHost.Toggle(target, startPicking);
    }

    /// <summary>
    /// Creates the inspector's window. Flagged as DevTools so it is excluded from
    /// inspection and from the run loop's "is anything still open" test.
    /// </summary>
    internal Window CreateDevToolsWindow(string title, int width, int height)
    {
        var window = CreateWindow(title, width, height);
        window.IsDevToolsWindow = true;
        return window;
    }

    /// <summary>
    /// Starts the graphics driver loading on a worker thread, so the work an app does
    /// before its first window — settings, project discovery, theme, the first element
    /// tree — overlaps with it instead of following it. Call it as the first statement
    /// in <c>Main</c>, on the main thread; the <see cref="Application"/> constructor
    /// joins the load before it creates the window.
    ///
    /// <para>Opt-in via <c>HULTUI_GL_PRELOAD=1</c> and a no-op otherwise, because
    /// loading the driver off the main thread is outside SDL's documented threading
    /// contract (see <c>SDL3Window.BeginPreload</c>). Set <c>HULTUI_STARTUP=1</c> to
    /// print the phase timings it is meant to move.</para>
    /// </summary>
    public static void BeginGraphicsPreload() => BeginGraphicsPreload(RendererKind.Default);

    /// <summary>
    /// <see cref="BeginGraphicsPreload()"/> for an app that will ask for a renderer in its
    /// <see cref="Application"/> constructor, told here too because the preload is decided
    /// now, before that constructor runs.
    ///
    /// <para>A preload warms the <b>OpenGL</b> driver, which a Vulkan window never loads. Told
    /// nothing, this cannot know the app is about to ask for Vulkan: Reel did exactly that, and
    /// loaded the GL driver on every launch only for the Vulkan window to wait on it.</para>
    /// </summary>
    /// <param name="renderer">The same renderer the app passes to its constructor.</param>
    public static void BeginGraphicsPreload(RendererKind renderer)
    {
        StartupTrace.Mark("main entry");
        if (renderer != RendererKind.Default) SDL3Window.RequestRenderer(renderer);
        SDL3Window.BeginPreload();
    }

    /// <summary>
    /// Names the application to the desktop. On Linux <paramref name="identifier"/> becomes the
    /// Wayland <c>app_id</c> and the class of the X11 <c>WM_CLASS</c> of every window, which is how
    /// the desktop finds the app's <c>.desktop</c> file: name that file <c>identifier.desktop</c>
    /// and give it <c>StartupWMClass=identifier</c>. <paramref name="name"/> is what the system
    /// shows where it names the app apart from a window title.
    /// <para>Call it once, before the first <see cref="Application"/> is created; before or after
    /// <see cref="BeginGraphicsPreload()"/> both work. A window keeps the id it was created with,
    /// so a call once a window exists throws. The <c>SDL_APP_ID</c> environment variable, when
    /// set, still wins over <paramref name="identifier"/>: it is a packager's override.</para>
    /// <para>Windows and macOS do not use the identifier for windows at the SDL version HultUI
    /// pins; the call is harmless there.</para>
    /// </summary>
    /// <param name="name">The app's name for people, such as "Example".</param>
    /// <param name="version">The app's version, or null.</param>
    /// <param name="identifier">A reverse-domain id such as <c>org.example.App</c>: letters,
    /// digits, <c>.</c>, <c>_</c> and <c>-</c>, no empty part between dots, at most 255
    /// characters.</param>
    /// <exception cref="ArgumentException"><paramref name="name"/> is empty or
    /// <paramref name="identifier"/> is not an id of that form.</exception>
    /// <exception cref="InvalidOperationException">A window already exists.</exception>
    public static void SetAppMetadata(string name, string? version, string identifier) =>
        SDL3Window.SetAppMetadata(name, version, identifier);

    /// <summary>
    /// Creates an application with a primary window on the default (SDL3)
    /// windowing platform.
    /// </summary>
    /// <param name="renderer">
    /// Which graphics API to draw through. <see cref="RendererKind.Vulkan"/> is what an app
    /// wanting HDR output asks for — it is the only renderer that can present it — and costs
    /// more at start-up and through a resize, both measured in <c>docs/design/HDR.md</c>.
    /// <c>HULTUI_RENDERER</c> overrides this in both directions.
    /// </param>
    /// <param name="displayColorEvents">
    /// On Windows 11 22H2 and later, have Vulkan windows follow display-colour changes — HDR
    /// switched on or off, the SDR brightness slider dragged — the moment they happen, through
    /// WinRT's <c>DisplayInformation</c>, instead of on a 100 ms poll that visibly trails a
    /// dragged slider. Off by default: it is only worth having for HDR content, and it hooks
    /// the window's message loop. <c>HULTUI_DISPLAY_INFORMATION</c> overrides this either way.
    /// </param>
    public Application(string title = "HultUI Application", int width = 800, int height = 600,
        WindowStyle style = WindowStyle.Default, RendererKind renderer = RendererKind.Default,
        bool displayColorEvents = false)
        : this(new SdlWindowingPlatform(renderer, displayColorEvents), title, width, height, style)
    {
    }

    /// <summary>
    /// Creates an application with a primary window on the given windowing
    /// platform. Used by HultUI.Headless to run apps without a display; apps
    /// normally use the default constructor.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// Another application is already running in this process. See the remarks.
    /// </exception>
    /// <remarks>
    /// One application per process is not a limitation to work around, it is what the
    /// framework is: <see cref="Current"/>, <see cref="InvokeOnMainThread"/> and the
    /// UI-thread binding are all static, and a second instance would take them over
    /// while the first kept running. Several windows — and several hosted controls —
    /// share one application, which is also what makes <c>InvokeOnMainThread</c> from a
    /// background worker land correctly whichever window's tree it updates.
    ///
    /// <para>This used to be a silent rebind, whose symptom was
    /// <c>InvokeOnMainThread</c> quietly posting to a queue nothing drained. Disposing
    /// an application releases the claim, so creating one, disposing it, and creating
    /// another is fine.</para>
    ///
    /// <para>The exception is HultUI.Headless: its sessions may run side by side (two desks of
    /// one system in one test), each its own application, entered wherever the test drives it
    /// (see <see cref="Enter"/>). Only when they are all headless; a real window beside any
    /// other application still throws.</para>
    /// </remarks>
    public Application(IWindowingPlatform platform, string title = "HultUI Application",
        int width = 800, int height = 600, WindowStyle style = WindowStyle.Default)
    {
        // Read before anything is claimed: a script that does not parse ends the application here.
        var envScript = string.IsNullOrWhiteSpace(EnvInputScript) ? null : InputScript.Parse(EnvInputScript);

        lock (s_live)
        {
            if (s_live.Count > 0 && !(platform is ISideBySidePlatform
                    && s_live.TrueForAll(a => a._platform is ISideBySidePlatform)))
                throw new InvalidOperationException(
                "A HultUI Application is already running in this process. Application.Current, " +
                "InvokeOnMainThread and the UI-thread binding are static, so a second one would " +
                "take them from the first. Use the existing application's CreateWindow for another " +
                "window (or, when hosting, HultUIApplicationHost, which owns the one application " +
                "every HultUIControl shares), and dispose the current application before creating " +
                "a replacement.");
            s_live.Add(this);
        }

        _platform = platform ?? throw new ArgumentNullException(nameof(platform));
        _createdAt = _platform.TimeProvider.GetTimestamp();
        // Before the first window: a window picks its input handler when it is made.
        FrameTimes = FrameTimes.FromEnvironment(_platform.TimeProvider, _createdAt);
        // The one application steps the tweens that were current already, as it always has.
        _animations = s_live.Count == 1 ? AnimationManager.CurrentSet : new AnimationSet();
        if (_platform is IMonitorSource monitors) monitors.MonitorsChanged += () => UnhandledExceptions.Call(MonitorsChanged);
        if (_platform is IDesktopSettingsSource desktop) desktop.Changed += OnDesktopSettingsChanged;
        if (_platform is IAppLifecycleSource lifecycle)
        {
            lifecycle.EnteringBackground += OnEnteringBackground;
            lifecycle.EnteredForeground += OnEnteredForeground;
            lifecycle.LowMemory += OnLowMemory;
            lifecycle.Terminating += () => UnhandledExceptions.Call(Terminating);
        }
        SystemBarsFollow?.Invoke(_theme);
        // Claim this thread before any window (and therefore any element) exists, so
        // the tree can never be built on one thread and driven from another.
        Switch();

        try
        {
            CreateWindow(title, width, height, style);
        }
        catch
        {
            // The claim is only released by Dispose, and there is nothing to dispose:
            // this instance never escaped the constructor. Without this, one failed
            // window creation — no GL context, no display — would leave the process
            // unable to create any application at all, and the second attempt would
            // report the first one as "already running".
            Leave();
            throw;
        }

        // Assistive technology switched on or off, or forced, on whichever thread: the windows
        // read it in their frames (Linux bridges also say so through their action host).
        AccessibilityClients.ActiveChanged += _onAccessibilityClients = _ => WakeIfParked(WakeSource.A11yClient);

        Strings.Changed += OnStringsChanged;

        // Read here, after the first window: that one may have set the platform up.
        _animations.ReducedMotion = DesktopReducedMotion;

        // A tool's requests for a frame (Window.SaveFrame), when it asked for the hook.
        _frameRequests = FrameRequests.Start(this, Environment.GetEnvironmentVariable(FrameRequests.Variable));

        if (envScript is not null) Schedule(envScript);

        // A click on a system notification that started the app waits for it (docs/design/NOTIFICATIONS.md).
        Notifications.ApplicationStarted();
        // So does a tap on a home-screen widget (docs/design/WIDGETS.md §5.3).
        Widgets.ApplicationStarted();

        StartupTrace.Mark("application ready");
    }

    private Action<bool>? _onAccessibilityClients;
    private IDisposable? _frameRequests;

    // ──── Scripted input and per-frame times (docs/ENVIRONMENT.md) ────

    private const string InputScriptVariable = "HULTUI_INPUT_SCRIPT";
    private static readonly string? EnvInputScript = Environment.GetEnvironmentVariable(InputScriptVariable);

    /// <summary>When the application was created, on the platform's clock: where an input script's
    /// <c>@ms</c> and the frame-times log's <c>ms</c> count from.</summary>
    private readonly long _createdAt;

    /// <summary>The input script running, or null.</summary>
    private InputScript? _inputScript;

    /// <summary>Windows made so far; the next one's <see cref="Window.Number"/> is one more.</summary>
    private int _windowsMade;

    /// <summary>The per-frame log (<c>HULTUI_FRAME_TIMES</c>), or null when off.</summary>
    internal FrameTimes? FrameTimes { get; private set; }

    /// <summary>
    /// The application's own steps for an input script (<c>HULTUI_INPUT_SCRIPT</c>, or
    /// <see cref="StartInputScript"/>): a step the framework does not know — anything but
    /// <c>key:</c>, <c>wheel:</c>, <c>sweep:</c>, <c>move:</c>, <c>click:</c>, <c>type:</c>,
    /// <c>dump:</c> and <c>close</c> — is handed here as written, without its <c>@ms</c>, on the UI
    /// thread when it is due. Junction's are its view names and <c>row:N</c>. Set it before
    /// <see cref="Run"/>; a script with such a step and nothing here stops the application with an
    /// <see cref="InvalidOperationException"/> when it begins.
    /// </summary>
    public Action<string>? InputScriptSteps { get; set; }

    /// <summary>
    /// Runs an input script on the primary window, as <c>HULTUI_INPUT_SCRIPT</c> does: input sent
    /// through the window's own input path, with no focus taken and no device, for measuring a
    /// real window. The steps and their timing are in docs/ENVIRONMENT.md; an <c>@ms</c> counts from
    /// when the application was created, so a step whose time has passed starts at once. For an
    /// application's own switch with its own name (Junction's <c>JUNCTION_BENCH</c>). UI thread.
    /// </summary>
    /// <exception cref="FormatException">A step is not one the framework reads.</exception>
    /// <exception cref="InvalidOperationException">A script is running already.</exception>
    public void StartInputScript(string script)
    {
        var parsed = InputScript.Parse(script);
        if (_inputScript is not null)
            throw new InvalidOperationException(
                $"An input script is running already ({InputScriptVariable}, or an earlier StartInputScript).");
        Schedule(parsed);
    }

    private void Schedule(InputScript script)
    {
        script.Schedule(_platform.TimeProvider, _createdAt);
        _inputScript = script;
    }

    /// <summary>Sends the script's input that is due, at the point in a pass where the platform's
    /// own events have just been handled.</summary>
    private void RunInputScript(InputScript script)
    {
        try
        {
            script.RunDue(this, _platform.TimeProvider.GetTimestamp());
        }
        catch
        {
            // A step that throws ends the script, not every pass after it.
            _inputScript = null;
            throw;
        }
        if (script.Done) _inputScript = null;
    }

    /// <summary>Starts the per-frame log on <paramref name="writer"/>, as <c>HULTUI_FRAME_TIMES</c>
    /// does, for a test: windows open now take the logging input handler.</summary>
    internal void StartFrameTimes(TextWriter writer)
    {
        FrameTimes?.Dispose();
        FrameTimes = new FrameTimes(writer, _platform.TimeProvider, _createdAt);
        foreach (var window in _windows)
            window.ChooseInputHandler();
    }

    /// <summary>
    /// Sets the root element of the primary window.
    /// </summary>
    public void SetRoot(Element root) => PrimaryWindow.SetRoot(root);

    /// <summary>
    /// Creates a new window managed by this application. Shares the application's theme.
    /// </summary>
    public Window CreateWindow(string title, int width = 800, int height = 600,
        WindowStyle style = WindowStyle.Default)
    {
        var platformWindow = _platform.CreateWindow(title, width, height, style);
        FollowTextScale(platformWindow);
        var window = new Window(this, platformWindow) { Number = ++_windowsMade };
        platformWindow.LiveResizeFrame = () => RenderLiveResizeFrame(window);
        _windows.Add(window);
        return window;
    }

    /// <summary>
    /// Adds a font the app ships — a .ttf or .otf from a resource or a file — to every window's
    /// text, the windows open now and those made later, without the font being installed: a
    /// <c>FontFamily</c> that names the face's family (a terminal's
    /// <c>"FiraCode Nerd Font Mono, monospace"</c>) finds it ahead of an installed face of that
    /// name. Register each face of a family (regular, bold, italic) that the app draws in; a
    /// style without its own face takes the nearest registered one. The stream is read whole now,
    /// and the caller keeps it. Open windows lay their text out again. Windows with pinned fonts
    /// (golden images) do not take it. A one-time call, on the UI thread, best made before the
    /// first content is set.
    /// </summary>
    /// <exception cref="ArgumentException">The stream is not a font the platform can read.</exception>
    /// <exception cref="NotSupportedException">The platform does not take fonts (it is not
    /// <see cref="IAppFonts"/>).</exception>
    public void RegisterFont(Stream font)
    {
        ArgumentNullException.ThrowIfNull(font);
        UIThread.VerifyAccess("Application.RegisterFont");
        if (_platform is not IAppFonts fonts)
            throw new NotSupportedException($"{_platform.GetType().Name} does not take an app's fonts.");
        fonts.RegisterFont(font);
        foreach (var window in _windows)
            window.FontsChanged();
    }

    /// <summary>When a live frame last drew for a GPU source's request (the platform clock's
    /// timestamp; 0 for never). UI thread.</summary>
    private long _lastLiveRequest;

    /// <summary>How long after a live frame drew for a request the sources still count as asking
    /// for their own frames, so posted work is no reason to draw: well past the gap between two
    /// frames of a video playing (42 ms at 24 fps), short enough that a source that only posts
    /// draws again soon after a video beside it stops.</summary>
    internal static readonly TimeSpan LiveRequestsQuietAfter = TimeSpan.FromMilliseconds(100);

    /// <summary>How many posts waited in the main-thread queue when a live frame last drew, none of
    /// which can have run since; once a pass of the loop drains, the count it left (0 when it
    /// emptied the queue, more when its budget ran out first). A count above it is a post made
    /// since. UI thread.</summary>
    private int _liveFrameQueued;

    /// <summary>
    /// Draws one frame from inside the platform's modal resize loop.
    ///
    /// <para><b>Deliberately not throttled.</b> This is the only code that runs while Win32 owns
    /// the thread in <c>WM_ENTERSIZEMOVE</c>, so a frame skipped here is not deferred to the next
    /// pass the way <see cref="ProcessPendingResizes"/>'s throttle defers one — there is no next
    /// pass until the drag pauses. The window has already been resized by the OS, so what the
    /// compositor shows meanwhile is the previous frame scaled to the new size: on Vulkan that
    /// is a visible stretch-then-snap, measured at 402 device pixels for a bar drawn 300 wide.
    /// It was mistaken for a present-mode problem because MAILBOX makes it much rarer than
    /// IMMEDIATE, but both stretch and neither does once this draws every time.</para>
    ///
    /// <para>It costs about 36% more resize frames while a drag is in progress, which is the
    /// right trade: those frames are the ones the user is looking at.</para>
    ///
    /// <para>A resize, when the platform flagged one (a new size, or an area Windows asked to
    /// have painted): laid out again, Resized raised, drawn. Anything else — the second event
    /// of a step, SDL's live-resize timer every ~10 ms while an edge is held or the window is
    /// moved — draws only a window with something new to show: one that is dirty, or one a GPU
    /// source asked to draw. Each of those events was a whole resize frame before, three to a
    /// step of a drag at one size, and one every ~10 ms of the same picture while the mouse held
    /// still.</para>
    ///
    /// <para>A GPU source's request (<see cref="LiveFrameRequests"/>) is answered by the platform,
    /// which calls this for it, so a video keeps its own frame rate while its window is moved or a
    /// drag is held. Before, the source's post waited in the queue the held loop cannot run, and
    /// the timer drew for that post: about 64 frames a second, whatever the video's rate. A
    /// platform that does not answer requests still draws for posted work, and so does one that
    /// does once no request has come for <see cref="LiveRequestsQuietAfter"/>: a GPU source that
    /// signals only by posting (any <c>IGpuImageSource</c> outside HultUI.Media and WebView) is
    /// drawn at the timer's rate, as before requests were answered, rather than not at all.</para>
    ///
    /// <para>Only while such a source can be on screen (<see cref="GpuFrameSink.MaySignalOnlyByPosting"/>):
    /// otherwise a post draws once, at the first event after it was made. A post the loop cannot
    /// run changes nothing by waiting — the web view's placement, queued at a drag's first step,
    /// or an await's continuation — and it drew the same picture again on every timer tick, 64 to
    /// 65 frames a second while an edge was held, and a second frame at every step of a drag. A
    /// source that only posts keeps one post in flight and posts no more until it runs, so for it
    /// the post that waits is still a reason to draw on every event.</para>
    ///
    /// <para>Never inside a frame of the same window: a wait on the UI thread in a draw can pump
    /// the size loop's messages, and the frame drawn from there drew the same elements again
    /// inside the first. That request waits for the next event, the resize still pending.</para>
    ///
    /// <para>Outside the batches open around it, as a nested pass of the loop is
    /// (<see cref="RunFrameCore"/>). A resize the app makes itself — <c>SetWindowPos</c> or a
    /// fullscreen toggle from posted work or an event's handler — sends the size inside the call,
    /// so this frame ran inside that action's batch, which held what the Resized handlers wrote: it
    /// drew the new size with the old build, and the batch's flush then built and drew the same
    /// size again (Junction's wrapped diff resized by posted steps: 1.90 frames a step, a user's
    /// drag 0.95; plan 17 round 16). Now what the batches held is flushed first, the handlers'
    /// writes build at once, and the frame shows them. A user's own drag reaches here from the
    /// pump, with no batch open, and is unchanged. A build that throws in that flush leaves this
    /// frame undrawn and the resize pending, as one that throws in a Resized handler does; the
    /// platform's caller (SDL's event watch) logs it, and the action's batch closes as before.</para>
    /// </summary>
    private void RenderLiveResizeFrame(Window window)
    {
        // Inside a frame of this window (a wait in its draw pumped the size loop's messages): not
        // laid out or drawn mid-draw. ResizePending stays set, so the next event of the drag (the
        // live-resize timer's, ~10 ms on) or the loop after it draws the new size.
        if (window.IsDrawingFrame) return;
        // This can run inside the loop's own wait (the modal loop was entered from a message the
        // wait dispatched), where the frame's own changes would count as work done while parked
        // and wake the loop (UIThread.Park): an SDL_PushEvent from inside SDL's event watcher, for
        // nothing, since the end of the drag delivers the window's own events anyway.
        bool parked = _parked;
        if (parked)
        {
            _parked = false;
            UIThread.Unpark();
        }
        // Inside an open batch (see above): set aside for the frame, what it held so far flushed
        // first. Given back in the finally, so a build that throws in the flush cannot lose it.
        int outer = ReactiveRuntime.SetAsideBatches();
        try
        {
            if (outer > 0) ReactiveRuntime.FlushNow();
            var platform = window.PlatformWindow;
            // Taken whichever frame draws: any frame takes the newest picture.
            bool requested = LiveFrameRequests.TakeWaiting();
            var clock = _platform.TimeProvider;
            long at = clock.GetTimestamp();
            if (requested) _lastLiveRequest = at;
            // Posted work no frame can run: a reason to draw, since it may be a GPU source's next
            // frame that waits — except while sources are asking for their frames themselves
            // (LiveFrameRequests), whose frames come by request: SDL's timer then drew the same
            // picture again some 64 times a second beside them. Only while they ask: a source that
            // signals by posting alone, as any IGpuImageSource may, froze for the whole move when
            // every posted-work frame was dropped once requests could be answered.
            bool asking = LiveFrameRequests.Answering && _lastLiveRequest != 0
                && clock.GetElapsedTime(_lastLiveRequest, at) < LiveRequestsQuietAfter;
            // And only a post made since the last live frame, unless a source that signals by
            // posting alone may be on screen: a post that waits for the loop to end changes nothing
            // by waiting, and SDL's timer drew the same picture again for it 64 times a second.
            int queued = _mainThreadQueue.Count;
            bool posted = queued != 0 && !asking
                && (queued != _liveFrameQueued || GpuFrameSink.MaySignalOnlyByPosting);
            if (platform.ResizePending)
            {
                long now = Environment.TickCount64;
                platform.MakeCurrent();
                window.OnWindowResized();
                window.RenderFrame();
                platform.LastResizeRenderTick = now;
                platform.ResizePending = false;
            }
            else if (requested || posted || window.NeedsRender)
            {
                platform.MakeCurrent();
                window.RenderFrame(drawClean: requested || posted);
            }
            else return;
            // Any frame drawn shows whatever the posts waiting so far had to show.
            _liveFrameQueued = queued;
            UnhandledExceptions.Release();
        }
        finally
        {
            ReactiveRuntime.RestoreBatches(outer);
            if (parked)
            {
                _parked = true;
                UIThread.Park(_wakeFromParked!);
            }
        }
    }

    /// <summary>
    /// Whether the application still has work to do: no quit has been requested and
    /// at least one of its own windows is open, or <see cref="ExitMode"/> does not ask
    /// for one. <see cref="Run"/> loops on this, and a host driving <see cref="RunFrame"/>
    /// from its own message loop uses it to decide when to stop.
    /// </summary>
    /// <remarks>
    /// The DevTools window is excluded deliberately: once the app's own windows are
    /// gone there is nothing left to inspect, and an inspector left open would
    /// otherwise keep a closed application running.
    /// </remarks>
    public bool IsRunning => !_quitRequested
        && (ExitMode == ExitMode.OnQuit || _windows.Any(w => w.IsOpen && !w.IsDevToolsWindow));

    /// <summary>
    /// When <see cref="Run"/> ends: with the last window (the default), or only on <see cref="Quit"/>.
    /// With <see cref="ExitMode.OnQuit"/> the application may have no window for a while:
    /// <see cref="PrimaryWindow"/> throws then, and <see cref="CreateWindow"/> makes a new one.
    /// </summary>
    public ExitMode ExitMode { get; set; }

    /// <summary>
    /// Ends the application, whatever its <see cref="ExitMode"/>: every window still open closes, with
    /// <see cref="Window.Closed"/>, and <see cref="Run"/> returns. No window can refuse, as none can when
    /// the system ends the application: <see cref="Window.CloseRequested"/> is not asked, so ask about
    /// unsaved work before calling this. From any thread; off the UI thread it takes effect with the
    /// next pass of the loop.
    /// </summary>
    public void Quit()
    {
        if (_disposed || _quitRequested) return;
        if (!UIThread.IsCurrent)
        {
            Post(Quit);
            return;
        }
        _quitRequested = true;
        CloseWindowsOnQuit();
        // From a callback the wait dispatched, the loop has to come round to end.
        WakeIfParked(WakeSource.Parked);
    }

    /// <summary>
    /// Runs one frame: pumps native events, applies pending resizes and activations,
    /// drains work posted from background threads (and <c>await</c> continuations),
    /// ticks animations, and renders every window that needs a frame. Returns true
    /// when any window rendered.
    ///
    /// <para>This is the whole of <see cref="Run"/>'s loop body, exposed for hosts
    /// that own their own message loop — a WinForms or WPF application embedding
    /// HultUI, a game loop, a test harness. Such a host calls this once per tick and
    /// watches <see cref="IsRunning"/> to know when to stop; it must <em>not</em>
    /// call <see cref="Run"/>, which would block on a loop of its own.</para>
    ///
    /// <para>Nothing here waits: an idle frame returns immediately having rendered
    /// nothing, and parking the thread until the next event is the caller's policy.
    /// <see cref="Run"/> parks until the next deadline it owns (an animation's step, a
    /// coalesced accessibility refresh) or until something wakes it; a host with its own
    /// timer or idle handler does whatever suits it.</para>
    ///
    /// <para>Dirty tracking is respected, so an idle UI costs a walk and no drawing.
    /// Pass <paramref name="forceRender"/> to render regardless — a host that must
    /// repaint on demand (a <c>WM_PAINT</c> after occlusion, where the back buffer's
    /// contents are undefined) needs it, and so does golden-image capture.</para>
    ///
    /// <para>Every call steps animations by <paramref name="delta"/>, and a tween that writes
    /// a signal a <c>Build</c> reads, or calls <c>MarkDirty</c>, rebuilds on every step. Call
    /// it once per frame the host may draw, as <see cref="Run"/> steps them once per frame it
    /// may draw — not once per message.</para>
    /// </summary>
    /// <param name="delta">Time since the previous call, for animation.</param>
    /// <param name="forceRender">Render every open window even when nothing is dirty.</param>
    public bool RunFrame(TimeSpan delta, bool forceRender = false) => RunFrameCore(delta, forceRender, allowRender: true);

    /// <param name="allowRender">False lets the frame pump and drain but not render,
    /// which is how <see cref="Run"/> holds a dirty window back until the display's next
    /// interval; the dirt stays, so the next allowed frame draws it.</param>
    /// <param name="tick">Whether to step animations, by <paramref name="delta"/>.</param>
    /// <param name="boundFirstStep">Whether a tween's first step is <paramref name="delta"/> but
    /// at most one display interval, and 0 for one that starts with a delay (<see cref="Run"/>, whose
    /// waits can be minutes long).</param>
    private bool RunFrameCore(TimeSpan delta, bool forceRender, bool allowRender, bool tick = true,
        bool boundFirstStep = false)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        // A pass inside an open batch: a posted action (whose pass batches it) or an event handler
        // that runs a loop of its own, a modal dialog under a host whose timer runs whole frames
        // (HultUI.WinForms). The batch would hold every write until the dialog closed, and the
        // dialog's frames would show none of them, the pass's own included: it is set aside for the
        // pass, what it held so far flushed first.
        int outer = ReactiveRuntime.SetAsideBatches();
        var outside = UnhandledExceptions.PassBegins();
        try
        {
            if (outer > 0) ReactiveRuntime.FlushNow();
            if (!FrameLog.On) return RunPass(delta, forceRender, allowRender, tick, boundFirstStep);

            FrameLog.PassStart(this, _platform.TimeProvider);
            long before = GC.GetAllocatedBytesForCurrentThread();
            bool rendered = RunPass(delta, forceRender, allowRender, tick, boundFirstStep);
            FrameLog.PassEnd(rendered, tick, GC.GetAllocatedBytesForCurrentThread() - before);
            return rendered;
        }
        finally
        {
            UnhandledExceptions.PassEnds(outside);
            ReactiveRuntime.RestoreBatches(outer);
        }
    }

    private bool RunPass(TimeSpan delta, bool forceRender, bool allowRender, bool tick, bool boundFirstStep)
    {
        // Poll and route all native events. A platform asking to quit ends the frame
        // here, before anything touches a tree the platform may already have torn down.
        // The callback is created once: a method group passed as an argument is a new
        // delegate on every call, 64 bytes on every pass of the loop, idle ones included.
        if (!_platform.PumpEvents(onWindowClose: _onWindowClose ??= OnWindowCloseRequested))
        {
            _quitRequested = true;
            CloseWindowsOnQuit();
            return false;
        }

        ProcessPendingResizes();
        ProcessPendingActivations();
        ProcessPendingCloseRequests();

        // Scripted input, where the platform's own would have been handled.
        if (_inputScript is { } script) RunInputScript(script);

        // Drain actions posted from background threads
        DrainMainThreadQueue();

        // Tick animations (marks elements dirty as needed). Run asks for it once per frame
        // it may draw, not once per pass (see RunUntil).
        if (tick)
        {
            float seconds = (float)delta.TotalSeconds;
            if (boundFirstStep)
                AnimationManager.Tick(seconds, 1f / DisplayHz());
            else
                AnimationManager.Tick(seconds);
        }

        // Run any inspector refresh its rate limit deferred, so the panel still
        // catches up after the inspected window goes idle mid-interval.
        _inspectorHost?.Tick();

        if (_driverWalkWindow is not null) SetOffDriverThreadWalkIfResting();

        bool anyRendered = allowRender && RenderDirtyWindows(forceRender);

        // Text input a window's keys stopped asking for in this pass stops now, once: a move away
        // and back within the pass made no call (Window.ResolveTextInput).
        for (int i = 0; i < _windows.Count; i++)
            if (_windows[i].IsOpen) _windows[i].ApplyPendingTextInputStop();
        // And an input method that keeps a copy of the field hears of what changed in it other than by
        // its own edits: a value the app set, a caret the user moved (Window.TextInputSync.cs).
        for (int i = 0; i < _windows.Count; i++)
            if (_windows[i].IsOpen) _windows[i].UpdateTextInputSync();
        // And a password manager hears of what was typed, and of a form that is gone.
        if (Window.AutofillPlatform is not null)
            for (int i = 0; i < _windows.Count; i++)
                if (_windows[i].IsOpen) _windows[i].UpdateAutofill();

        // Clean up closed windows
        CleanupClosedWindows();

        // What the frames held, now that no list of windows is being walked: the app may open one.
        UnhandledExceptions.Release();

        return anyRendered;
    }

    /// <summary>
    /// Runs the application event loop until all windows are closed, or, with
    /// <see cref="ExitMode.OnQuit"/>, until <see cref="Quit"/>. A host that owns
    /// its own message loop drives <see cref="RunFrame"/> instead.
    /// </summary>
    public void Run() => RunUntil(null);

    /// <summary>
    /// <see cref="Run"/>'s loop, which also ends when <paramref name="done"/> returns true; it
    /// is asked once per pass, before the pass. HultUI.Headless runs the real loop this way on
    /// its virtual clock, to see what only the loop does: how often it passes, ticks and
    /// renders.
    /// </summary>
    /// <remarks>
    /// The loop reads time from the platform's <see cref="IWindowingPlatform.TimeProvider"/>:
    /// the system clock behind a real window (whose timestamps are the
    /// <see cref="Stopwatch"/>'s), the virtual one under a headless session, where a wait is
    /// virtual time moving on.
    /// </remarks>
    internal void RunUntil(Func<bool>? done)
    {
        if (_windows.Count == 0 && ExitMode != ExitMode.OnQuit)
            throw new InvalidOperationException("No windows created.");

        InstallSynchronizationContext();

        var clock = _platform.TimeProvider;
        long frequency = clock.TimestampFrequency;
        long slack = frequency / 1000;
        long lastTick = clock.GetTimestamp();
        // Clock ticks; the earliest the next frame may render. A second ago: the first frame
        // may render at once, and starts the schedule (a virtual clock starts near 0, where a
        // deadline of 0 put the first frame on the schedule and let the next pass draw again).
        long nextRenderAt = lastTick - frequency;
        // The earliest animations may step again after a step that drew nothing.
        long nextTickAt = nextRenderAt;
        // Whether the last step was drawn: a tween is moving on screen, and its next step
        // is due with the next frame.
        bool stepDrawn = false;
        // Idle waits in a row that asked for nothing (a deadline already due): a third is held
        // to a millisecond, so a deadline nothing consumes cannot spin the loop.
        int zeroWaits = 0;
        _wakeFromParked ??= () => WakeLoop(WakeSource.Parked);

        while (IsRunning && done?.Invoke() != true)
        {
            long now = clock.GetTimestamp();

            // Rendering is paced to the display. The swap interval is 0 (a vsync'd swap
            // blocks the modal resize loop), so nothing else would stop a 300 ms fade
            // from rendering two thousand frames, or a 1000 Hz mouse from making every
            // report a frame. Events are pumped and handled every iteration regardless;
            // only the render waits for its deadline, with a millisecond of slack so the
            // wait below never has to be shorter than one. Unpaced (FramePacing.Unlimited,
            // or the DevTools continuous-redraw mode) renders whenever anything is dirty.
            bool unpaced = FramePacing == FramePacing.Unlimited || AnyWindowContinuousRedraw();
            bool due = unpaced || now >= nextRenderAt - slack;

            // Animations step once per frame that may be drawn, by all the time since their
            // last step: what a browser's requestAnimationFrame does. They stepped on every
            // pass, and every event that ends a wait early is a pass (a 1,000 Hz mouse, a
            // worker's post, a playing video's frames), so a tween writing a signal a Build
            // reads rebuilt that component on each: 15 times a frame with an event every
            // millisecond, 2.2 in Reel while its bar faded. A step that draws nothing (a pure
            // delay, a minimized window, which is not drawn) puts the next one an interval on,
            // so events arriving in between do not step them either.
            // A tween that has not had its first step takes it with this frame, whatever the
            // others wait for: a hover transition started while a toast holds is not left
            // behind the hold's deadline. That step is the time since the last one but at most an
            // interval (AnimationManager.Tick), so one started after minutes of idle does not jump
            // to its end, and its first frame is not its start value drawn again.
            bool tick = due && (unpaced || now >= nextTickAt - slack || AnimationManager.HasFreshTweens);
            var elapsed = TimeSpan.Zero;
            if (tick)
            {
                elapsed = clock.GetElapsedTime(lastTick, now);
                lastTick = now;
            }

            if (RunFrameCore(elapsed, forceRender: false, allowRender: due, tick, boundFirstStep: true))
            {
                if (tick)
                {
                    stepDrawn = true;
                    // A drawn step's next is due with the next frame. A new tween's first step is
                    // taken whatever the others wait for, and nextTickAt still held their deadline:
                    // its steps after the first waited for that (a swiped toast slid one frame and
                    // stood until its cancelled hold would have ended), on 1 ms waits.
                    nextTickAt = now;
                }
                // The next deadline follows the schedule, not this render: a frame that
                // took its slack and drew a millisecond early shifts the phase, not the
                // rate (anchored to now it read 136 fps on a 120 Hz display). A frame
                // more than an interval late restarts the schedule instead of catching up.
                // An unpaced frame keeps no schedule: advancing it per frame at thousands
                // of frames a second once pushed the deadline tens of seconds out, and the
                // window stayed frozen after continuous redraw was switched off.
                long interval = (long)(frequency / DisplayHz());
                nextRenderAt = unpaced ? now
                    : now > nextRenderAt + interval ? now + interval
                    : nextRenderAt + interval;
                continue;
            }

            // A pass that closed the last window or took a quit ends the loop here. The wait below
            // owns no deadline with no window open, and nothing may be left to send it anything:
            // closed by a WM_CLOSE another process posted, the app stayed running, windowless,
            // until some unrelated wake.
            if (!IsRunning) break;

            if (tick)
            {
                stepDrawn = false;
                // A step that drew nothing. Tweens that all wait out a delay (a toast's hold, a
                // tooltip's show delay, a player's auto-hide) are stepped when the first delay
                // is out, once, where they were stepped every interval of it: 118 steps for a
                // 2 s toast's 20 frames. A running tween nothing shows (a minimized window's) an
                // interval on, and not sooner than the 16 ms an idle pass used to take.
                if (AnimationManager.HasActiveAnimations)
                {
                    float changeIn = AnimationManager.NextChangeIn;
                    nextTickAt = changeIn > 0f
                        ? now + (long)Math.Ceiling(Math.Min(changeIn, 86_400f) * frequency)
                        : now + Math.Max((long)(frequency / DisplayHz()), frequency * IdleStepMs / 1000);
                }
            }

            // Dirty, but too soon: wait out what is left of the interval. An event ends the
            // wait early and is handled on the next iteration; the render still waits its
            // turn. A tween being drawn waits the same way, though nothing is dirty yet: it
            // steps (and dirties) when its frame is due, and the idle wait below would hold
            // it to ~60 frames a second on a faster display.
            if (AnyWindowNeedsRender() || (stepDrawn && AnimationManager.HasActiveAnimations))
            {
                long remainingMs = (nextRenderAt - clock.GetTimestamp()) * 1000 / frequency;
                Wait(clock, idle: false, IdleDeadline.None, (int)Math.Max(1, remainingMs));
            }
            else
            {
                // Nothing to draw: wait for the next deadline the loop owns — an animation's next
                // step, a coalesced accessibility refresh, a throttled resize, the inspector's
                // refresh, a display-colour poll — or, with none, until an event or a wake. This
                // waited 16 ms at a time, ~60 passes a second in every idle window, so that
                // anything set aside for later was looked at again soon enough; whatever is
                // set aside now names when it is due, and whatever arrives wakes the loop.
                long at = NextDeadline(nextRenderAt, nextTickAt, out var deadline);
                int timeoutMs = Timeout.Infinite;
                if (at != long.MaxValue)
                {
                    long ticks = at - clock.GetTimestamp();
                    // Rounded up: a wait that ends a fraction short of the deadline finds it not
                    // yet due and has to wait again. In doubles: ticks × 1000 overflows a long
                    // for a deadline days away.
                    double ms = Math.Ceiling(ticks * 1000.0 / frequency);
                    timeoutMs = ticks <= 0 ? 0 : ms >= int.MaxValue - 1 ? int.MaxValue - 1 : (int)ms;
                    zeroWaits = timeoutMs == 0 ? zeroWaits + 1 : 0;
                    if (zeroWaits > 2) timeoutMs = 1;
                }
                Wait(clock, idle: true, deadline, timeoutMs);
            }
        }
        if (FrameLog.On) FrameLog.LoopEnded(this);
        FrameTimes?.Flush();
    }

    /// <summary>What an idle pass of the loop took when it parked 16 ms at a time: the shortest
    /// step of a running tween whose last step drew nothing.</summary>
    private const int IdleStepMs = 16;

    /// <summary>
    /// The earliest moment, on the platform's clock, at which the loop owes something while
    /// nothing needs a frame now, and what it is; <see cref="long.MaxValue"/> and
    /// <see cref="IdleDeadline.None"/> when it owes nothing until an event or a wake.
    /// </summary>
    private long NextDeadline(long nextRenderAt, long nextTickAt, out IdleDeadline deadline)
    {
        long at = long.MaxValue;
        deadline = IdleDeadline.None;
        // An animation steps with the next frame it may draw: a new tween's first step, or one
        // after a step that drew nothing, an interval on, or when the first delay is out. Not in
        // the background, where a looping spinner would wake a phone 60 times a second for
        // frames nobody sees: a tween steps there only when something else wakes the loop, by
        // the time that has passed, and lands where it would have when the app returns. Nor with
        // every window hidden, which is the same: an app in the tray.
        if (AnimationManager.HasActiveAnimations && !InBackground && !AllWindowsHidden())
            Earliest(ref at, ref deadline,
                AnimationManager.HasFreshTweens ? nextRenderAt : Math.Max(nextTickAt, nextRenderAt),
                IdleDeadline.Animation);
        foreach (var w in _windows)
            if (w.IsOpen) w.NextDeadline(ref at, ref deadline);
        if (_inspectorHost?.NextRefreshAt is { } inspector)
            Earliest(ref at, ref deadline, inspector, IdleDeadline.Inspector);
        if (_inputScript is { } script)
            Earliest(ref at, ref deadline, script.DueAt, IdleDeadline.InputScript);
        // Work posted on the UI thread after this pass drained the queue — by a frame (a menu's
        // close callback), by an await its code resumed, by a terminal's resize — is due now: a
        // post from the UI thread while the loop runs does not wake it.
        if (!_mainThreadQueue.IsEmpty)
            Earliest(ref at, ref deadline, _platform.TimeProvider.GetTimestamp(), IdleDeadline.Posted);
        // A Vulkan window without display-colour events re-reads the display every 100 ms
        // (SDL3Window.PollDisplayColor): the slider for SDR content brightness sends no message.
        if (_platform is SdlWindowingPlatform && SDL3Window.NextDisplayColorPoll is { } poll)
            Earliest(ref at, ref deadline, poll, IdleDeadline.DisplayColor);
        // A Vulkan window frees what Skia kept for its old sizes once a size change has rested
        // (SkiaVulkanRenderSurface.PurgeAfterSizeRest), and what its last frame did not draw with
        // once it has drawn nothing for a while (PurgeAfterRest), at the end of the pump this
        // deadline wakes.
        if (_platform is SdlWindowingPlatform && SDL3Window.NextSurfacePurge is { } purge)
            Earliest(ref at, ref deadline, purge, IdleDeadline.SurfacePurge);
        // An OpenGL window that came to rest within a quarter of a second of asking the driver whether it
        // was reset asks once more, at the end of the pump this deadline wakes.
        if (_platform is SdlWindowingPlatform && SDL3Window.NextLookForLoss is { } look)
            Earliest(ref at, ref deadline, look, IdleDeadline.Graphics);
        // The GL driver's thread walk, set off once the window has settled. Only while that is to
        // come: once it has, a pass that finds the window resting sets it off, and one that finds
        // it busy leaves it to the pass after the work, which the work's own frames or deadlines
        // bring (a due deadline here would spin the loop while a tween waits out its delay).
        if (_driverWalkWindow is not null && _driverWalkAt > _platform.TimeProvider.GetTimestamp())
            Earliest(ref at, ref deadline, _driverWalkAt, IdleDeadline.DriverThreadWalk);
        return at;
    }

    /// <summary>
    /// Sets the GL driver's one-time thread walk off (<c>SDL3Window.StartDriverThreadWalk</c>) once
    /// the window it waits for has settled and rests: nothing to draw in any window, no tween, no
    /// work posted. Its frame (the same picture again) is drawn with this pass when one may be, else
    /// with the next. Left to come with the user's first request, the walk made that request's
    /// second frame wait ~60 ms (Meridian's first send); set off right after the first frame, it
    /// made the frame ~45 ms after it wait, Junction's first frame of its repository view.
    /// </summary>
    private void SetOffDriverThreadWalkIfResting()
    {
        var window = _driverWalkWindow!;
        if (!window.IsOpen)
        {
            // Another GL window takes it up with its own first frame.
            _driverWalkWindow = null;
            return;
        }
        if (_platform.TimeProvider.GetTimestamp() < _driverWalkAt
            || AnyWindowNeedsRender()
            || AnimationManager.HasActiveAnimations
            || !_mainThreadQueue.IsEmpty
            // A minimized window draws nothing, and the walk waits for a present: its restore.
            // An app in the background draws nothing either, and waits for its return.
            // So does a hidden one.
            || window.PlatformWindow.IsMinimized
            || window.PlatformWindow.IsHidden
            || InBackground)
            return;
        _driverWalkWindow = null;
        if (window.PlatformWindow is SDL3Window sdl && sdl.StartDriverThreadWalk())
            window.Root?.MarkPaintDirty();
    }

    // ──── A host's own loop (HultUI.WinForms): what Run does between frames, for a pump that is
    //      a timer in someone else's message loop.

    /// <summary><see cref="RunFrame"/> for a host that waits for the loop's deadlines, which can be
    /// minutes apart: a new tween's first step is at most one display interval, as in <see cref="Run"/>.</summary>
    internal bool HostRunFrame(TimeSpan delta, bool forceRender = false) =>
        RunFrameCore(delta, forceRender, allowRender: true, tick: true, boundFirstStep: true);

    /// <summary>
    /// How long a host may wait after a frame before its next <see cref="HostRunFrame"/>:
    /// <paramref name="frameInterval"/> while a window needs a frame or a tween moves, the time to
    /// the next deadline the loop owns (a delay, a coalesced accessibility refresh, the inspector),
    /// or null with none — then the platform's <c>Wake</c>, or a change made on the UI thread
    /// while the host is parked (<see cref="HostPark"/>), says when.
    /// </summary>
    internal TimeSpan? HostNextFrameIn(TimeSpan frameInterval)
    {
        if (AnyWindowNeedsRender() || AnimationManager.HasFreshTweens) return frameInterval;
        // Posted on the UI thread after the frame drained the queue (see NextDeadline).
        if (!_mainThreadQueue.IsEmpty) return TimeSpan.Zero;
        var clock = _platform.TimeProvider;
        long frequency = clock.TimestampFrequency;
        long now = clock.GetTimestamp();
        long at = long.MaxValue;
        var deadline = IdleDeadline.None;
        if (AnimationManager.HasActiveAnimations)
        {
            float changeIn = AnimationManager.NextChangeIn;
            if (changeIn <= 0f) return frameInterval;
            Earliest(ref at, ref deadline, now + (long)Math.Ceiling(Math.Min(changeIn, 86_400f) * frequency),
                IdleDeadline.Animation);
        }
        foreach (var w in _windows)
            if (w.IsOpen) w.NextDeadline(ref at, ref deadline);
        if (_inspectorHost?.NextRefreshAt is { } inspector)
            Earliest(ref at, ref deadline, inspector, IdleDeadline.Inspector);
        if (_inputScript is { } script)
            Earliest(ref at, ref deadline, script.DueAt, IdleDeadline.InputScript);
        if (at == long.MaxValue) return null;
        return TimeSpan.FromSeconds(Math.Max(0, at - now) / (double)frequency);
    }

    /// <summary>The host waits for its next tick: work posted or done on the UI thread meanwhile
    /// wakes it through <paramref name="wake"/>, as it ends Run's wait.</summary>
    internal void HostPark(Action wake)
    {
        _parked = true;
        UIThread.Park(wake);
    }

    /// <summary>The host is about to run a frame.</summary>
    internal void HostUnpark()
    {
        UIThread.Unpark();
        _parked = false;
    }

    internal static void Earliest(ref long at, ref IdleDeadline deadline, long candidate, IdleDeadline kind)
    {
        if (candidate >= at) return;
        at = candidate;
        deadline = kind;
    }

    /// <summary>Parks the loop in the platform's wait, timed for <see cref="FrameLog"/>. Work the
    /// wait itself runs on this thread (a callback a message dispatches) and leaves for the loop
    /// wakes it (<see cref="UIThread.Park"/>).</summary>
    private void Wait(TimeProvider clock, bool idle, IdleDeadline deadline, int timeoutMs)
    {
        _parked = true;
        UIThread.Park(_wakeFromParked!);
        try
        {
            if (!FrameLog.On)
            {
                _platform.WaitForEvents(timeoutMs);
                return;
            }
            long start = clock.GetTimestamp();
            _platform.WaitForEvents(timeoutMs);
            FrameLog.Waited(idle, deadline, timeoutMs, clock.GetTimestamp() - start);
        }
        finally
        {
            UIThread.Unpark();
            _parked = false;
        }
    }

    /// <summary>The refresh rate of the fastest display any open window is on, in Hz;
    /// 60 when no platform window knows its rate.</summary>
    private float DisplayHz()
    {
        float hz = 0f;
        foreach (var w in _windows)
            if (w.IsOpen) hz = Math.Max(hz, w.PlatformWindow.RefreshRate);
        return hz > 0f ? hz : 60f;
    }

    /// <summary>Whether a window is waiting for its next frame. A minimized one is not: it is
    /// drawn after its restore, whose event wakes the loop (see RenderDirtyWindows). Nor is a hidden
    /// one (<see cref="Window.Show()"/> marks it), or any window while the app is in the background:
    /// they are drawn after its return. Nor one that waits to try for new graphics, which has a
    /// deadline of its own.</summary>
    private bool AnyWindowNeedsRender()
    {
        if (InBackground) return false;
        foreach (var w in _windows)
            if (w.IsOpen && w.NeedsRender && !w.IsOutOfSight && !w.WaitsForGraphics) return true;
        return false;
    }

    /// <summary>Whether the application has no window but hidden ones, or none (<see cref="ExitMode.OnQuit"/>).</summary>
    private bool AllWindowsHidden()
    {
        foreach (var w in _windows)
            if (w.IsOpen && !w.PlatformWindow.IsHidden) return false;
        return true;
    }

    private bool AnyWindowContinuousRedraw()
    {
        foreach (var w in _windows)
            if (w.IsOpen && w.ContinuousRedraw) return true;
        return false;
    }

    /// <summary>
    /// How often <see cref="Run"/> may render: once per display interval (the default,
    /// see <see cref="Window.RefreshRate"/>), or whenever anything is dirty. This is the
    /// loop's own pacing, not the driver's vsync: the swap interval stays 0 either way,
    /// because a vsync'd swap blocks the modal resize loop. Unlimited is for measuring,
    /// which is also what the DevTools continuous-redraw mode does on its own.
    /// </summary>
    public FramePacing FramePacing { get; set; } = FramePacing.Display;

    /// <summary>
    /// Binds async/await continuations on this thread to the UI thread.
    /// Any `await` reached from UI-thread code resumes via _mainThreadQueue
    /// on the next frame, so user code no longer needs InvokeOnMainThread
    /// after awaits. Library I/O can opt out with ConfigureAwait(false).
    /// Returns the previously installed context so callers that don't own the
    /// thread for good (the headless pump) can restore it on teardown.
    /// </summary>
    internal SynchronizationContext? InstallSynchronizationContext()
    {
        var previous = SynchronizationContext.Current;
        _syncContext ??= new UIThreadSynchronizationContext(this, _mainThreadQueue,
            _wakeForAwait ??= () => WakeIfParked(WakeSource.Await),
            // Another application's context is not the one to give the thread back: what it replaced is.
            previous is UIThreadSynchronizationContext other ? other.Replaced : previous);
        SynchronizationContext.SetSynchronizationContext(_syncContext);
        return previous;
    }

    /// <summary>Relayouts windows whose platform reported a resize, honoring the throttle.</summary>
    private void ProcessPendingResizes()
    {
        // By index, here and in the two below: a handler may open a window.
        for (int i = 0; i < _windows.Count; i++)
        {
            var window = _windows[i];
            if (window.PlatformWindow.ResizePending)
            {
                long now = Environment.TickCount64;
                // Only relayout when the resize throttle interval has passed.
                if (now - window.PlatformWindow.LastResizeRenderTick >= window.ResizeThrottleMs)
                {
                    window.OnWindowResized();
                    window.PlatformWindow.LastResizeRenderTick = now;
                    window.PlatformWindow.ResizePending = false;
                }
                window.Root?.MarkPaintDirty();
            }
        }
    }

    /// <summary>Raises <see cref="Window.Activated"/> for windows the platform reported as
    /// newly foregrounded, and <see cref="Window.Deactivated"/>, <see cref="Window.Moved"/> and
    /// <see cref="Window.DisplayChanged"/> for the others it reported. Runs before the main-thread queue drains, so a handler that posts
    /// work gets it picked up in the same frame rather than the next one.</summary>
    private void ProcessPendingActivations()
    {
        for (int i = 0; i < _windows.Count; i++)
        {
            var window = _windows[i];
            var platform = window.PlatformWindow;
            // A loss before a gain: a window that lost the foreground and got it back in one pump
            // is the foreground one after both.
            if (platform.DeactivatedPending)
            {
                platform.DeactivatedPending = false;
                // Into the inspector the window's popups stay, so one can be inspected open.
                if (window.IsOpen) window.RaiseDeactivated(keepPopups: _inspectorHost is { IsOpen: true } inspector
                    && ReferenceEquals(inspector.Target, window));
            }
            // A press on the frame: the popups close, as for a press anywhere outside them.
            if (platform.FramePressedPending)
            {
                platform.FramePressedPending = false;
                if (window.IsOpen) window.DismissPopups();
            }
            // Moves, however many the pump brought, told once; then the display, which a move
            // may have changed. Before the main-thread queue, like the activations.
            if (platform.MovedPending)
            {
                platform.MovedPending = false;
                if (window.IsOpen) window.RaiseMoved();
            }
            if (platform.DisplayChangedPending)
            {
                platform.DisplayChangedPending = false;
                if (window.IsOpen) window.RaiseDisplayChanged();
            }
            if (!platform.ActivatedPending) continue;
            platform.ActivatedPending = false;
            if (window.IsOpen) window.RaiseActivated();
        }
    }

    /// <summary>
    /// Runs actions posted from background threads and await continuations, in the order they
    /// were posted, until the queue is empty or the pass has spent its budget
    /// (<see cref="DrainBudget"/>): at least one, then none once the budget is spent, the rest left
    /// for the next pass. The loop ran every action, those posted while it drained included, so
    /// work posted faster than the UI thread ran it held the thread here: no input was handled and
    /// no frame drawn until the stream stopped (a framework user's list, rebuilt on each of a
    /// loader's posts, drew one frame of 10.6 s for a burst of 500). An action that throws leaves
    /// the rest queued, unless the application handles it (<see cref="UnhandledException"/>): then the
    /// rest runs, in order.
    ///
    /// <para>The actions run in one reactive batch (while <see cref="ReactiveRuntime.AutoBatch"/>
    /// is on, as an event's handlers do), flushed when the pass's work is done, before animations,
    /// layout and drawing: what they write rebuilds once, in the same frame. A post was a rebuild
    /// for every signal write in it, 100 posts that each bump a signal a component reads 100
    /// rebuilds in one pass. <c>MarkDirty</c> still rebuilds at once, batch or not. What the flush's
    /// rebuilds post (an <c>OnAfterBuild</c>'s follow-up) runs in the same pass while it has time,
    /// as it did when every write rebuilt at once.</para>
    /// </summary>
    private void DrainMainThreadQueue()
    {
        if (!_mainThreadQueue.TryDequeue(out var action))
        {
            // Nothing waits now: the next post is a new one to a live frame (RenderLiveResizeFrame).
            _liveFrameQueued = 0;
            return;
        }
        var clock = _platform.TimeProvider;
        long start = clock.GetTimestamp();
        long budget = DrainBudget(clock);
        bool batch = ReactiveRuntime.AutoBatch;
        try
        {
            do
            {
                if (batch) ReactiveRuntime.BeginBatch();
                bool ran = false;
                try
                {
                    do
                    {
                        try
                        {
                            action();
                        }
                        catch (Exception e) when (UnhandledExceptions.Catches(e))
                        {
                            if (!UnhandledExceptions.Handle(e, UnhandledExceptionSource.PostedWork)) throw;
                        }
                    }
                    while (clock.GetTimestamp() - start < budget && _mainThreadQueue.TryDequeue(out action));
                    ran = true;
                }
                finally
                {
                    if (batch) EndPassBatch(ran);
                }
            }
            while (batch && clock.GetTimestamp() - start < budget && _mainThreadQueue.TryDequeue(out action));
        }
        finally
        {
            // What waits now waited when this pass ended; a post since is a new one to a live frame.
            _liveFrameQueued = _mainThreadQueue.IsEmpty ? 0 : _mainThreadQueue.Count;
        }
    }

    /// <summary>Closes a pass's batch, which flushes it. After an action threw, the flush still runs
    /// (what the actions before it wrote is applied), but a build in it that throws as well is not
    /// let take the action's exception's place: that one is on its way out, and it is the one the
    /// pass ended on.</summary>
    private static void EndPassBatch(bool ran)
    {
        if (ran)
        {
            ReactiveRuntime.EndBatch();
            return;
        }
        try { ReactiveRuntime.EndBatch(); }
        catch (Exception) { /* the action's exception propagates instead */ }
    }

    /// <summary>How long a pass of the loop may run posted work for, on <paramref name="clock"/>: half
    /// the display's interval (8.3 ms at 60 Hz), so a pass that spends it still leaves the frame its
    /// time. Under a headless session the clock moves only between passes, so a pass there runs
    /// everything posted, as it always has, unless the work itself moves the clock.</summary>
    private long DrainBudget(TimeProvider clock) => (long)(clock.TimestampFrequency / DisplayHz() / 2);

    /// <summary>
    /// Renders every open window that needs a frame (or all open windows when
    /// <paramref name="force"/> is set). Returns true when any frame was rendered.
    /// </summary>
    internal bool RenderDirtyWindows(bool force)
    {
        bool anyRendered = false;
        for (int i = 0; i < _windows.Count; i++)
        {
            var window = _windows[i];
            if (!window.IsOpen || (!force && !window.NeedsRender)) continue;
            // A minimized window's frame stops before drawing (see Window.RenderFrame). It is
            // neither timed nor counted as rendered, so a dirty one leaves Run waiting as if
            // idle instead of pacing frames nobody would see: on Vulkan they could not be drawn
            // at all, and the loop retried one every display interval until the restore.
            // A frame only accessibility asked for (Window.NeedsDraw false) stops there too: it
            // builds and tells the tree and draws nothing, so it is not a frame either.
            // In the background every window stops there, forced or not: the surface is gone on
            // Android, and iOS ends an app that does GPU work while it is not on screen.
            // A hidden window (Window.Hide) is as a minimized one: not drawn, and so not shown below.
            // So is one whose graphics are lost, between tries for new ones (Window.WaitsForGraphics).
            if (InBackground || window.WaitsForGraphics || (!force && (window.IsOutOfSight || !window.NeedsDraw)))
            {
                window.RenderFrame();
                continue;
            }
            window.PlatformWindow.MakeCurrent();
            window.Performance.DisplayHz = window.PlatformWindow.RefreshRate;
            window.Performance.Unpaced = FramePacing == FramePacing.Unlimited || window.ContinuousRedraw;
            var frameTimes = FrameTimes;
            long bytesBefore = frameTimes is null ? 0 : GC.GetAllocatedBytesForCurrentThread();
            window.Performance.BeginFrame();
            window.RenderFrame(evenIfMinimized: force);
            window.Performance.EndFrame();
            frameTimes?.Frame(window, GC.GetAllocatedBytesForCurrentThread() - bytesBefore);
            // Its graphics were lost, and it found in this frame that there are no new ones yet.
            if (window.WaitsForGraphics) continue;
            if (FrameLog.On) FrameLog.Frame();
            // The window is created hidden; reveal it only now that its first
            // frame has been presented, so the OS never composites the blank
            // GL surface. No-op after the first frame, but for the first one after Window.Show. A
            // frame forced on a hidden window does not show it.
            if (!window.PlatformWindow.IsHidden) window.PlatformWindow.EnsureShown();
            if (StartupTrace.Enabled && !_firstFrameTraced)
            {
                _firstFrameTraced = true;
                StartupTrace.Mark("first frame shown");
            }
            // The GL driver's one-time walk of the system's threads, to be set off once this
            // window has settled and rests rather than in the first response to the user
            // (SetOffDriverThreadWalkIfResting).
            if (_driverWalkWindow is null && window.PlatformWindow is SDL3Window { WantsDriverThreadWalk: true })
            {
                _driverWalkWindow = window;
                _driverWalkAt = _platform.TimeProvider.GetTimestamp()
                    + DriverWalkSettleMs * _platform.TimeProvider.TimestampFrequency / 1000;
            }
            anyRendered = true;
        }
        return anyRendered;
    }

    // Inside the platform's pump: noted, and asked after it (ProcessPendingCloseRequests), where a
    // handler of Window.CloseRequested may open a dialog, as Activated's may.
    private void OnWindowCloseRequested(IPlatformWindow platformWindow)
    {
        var window = _windows.FirstOrDefault(w => w.PlatformWindow == platformWindow);
        if (window is null) return;
        _closeRequests ??= [];
        if (!_closeRequests.Contains(window)) _closeRequests.Add(window);
    }
    private List<Window>? _closeRequests;

    /// <summary>The windows the system asked to close in this pass's events, asked now
    /// (<see cref="Window.RequestClose"/>): each closes unless its app cancels.</summary>
    private void ProcessPendingCloseRequests()
    {
        if (_closeRequests is not { Count: > 0 } asked) return;
        _closeRequests = null;
        foreach (var window in asked) window.RequestClose();
    }

    /// <summary>A quit (Cmd+Q, a signal, the session ending) is no request a window can refuse:
    /// every window still open closes, with <see cref="Window.Closed"/>, so an app saves what it
    /// saves on a close. The loop ended without it, and no Closed was raised.</summary>
    private void CloseWindowsOnQuit()
    {
        _closeRequests = null;
        foreach (var window in _windows.ToArray())
            if (window.IsOpen) window.Close();
    }

    private void CleanupClosedWindows()
    {
        for (int i = _windows.Count - 1; i >= 0; i--)
        {
            if (!_windows[i].IsOpen)
            {
                _windows[i].Dispose();
                _windows.RemoveAt(i);
            }
        }
    }

    /// <summary>
    /// Forces every component host across all windows to rebuild, those in open
    /// overlays (a dialog, a popover) too, then marks all windows for re-render.
    /// Use after changing global state (e.g. a theme palette swap) that components
    /// read but don't subscribe to reactively. Hot reload also uses this when code
    /// changes apply. An <see cref="ErrorBoundary"/> that shows its fallback tries its
    /// content again, as the build of a component around it has it do.
    /// </summary>
    public void RebuildAll()
    {
        foreach (var window in _windows)
        {
            if (window.Root is not null)
                ForceRebuildTree(window.Root);
            // Copied first: a component's build may open or close an overlay.
            foreach (var overlay in window.OverlayContents.ToArray())
                ForceRebuildTree(overlay);
            window.MarkStyleDirty();
        }
    }


    /// <summary>The app's language changed (<see cref="Strings.Use"/>): the components build again with the
    /// new words, and then the controls take them.</summary>
    private void OnStringsChanged()
    {
        RebuildAll();
        foreach (var window in _windows) window.StringsChanged();
    }

    private static void ForceRebuildTree(Element element, bool inComponent = false)
    {
        if (element is ComponentHost host)
        {
            host.ForceRebuild();
            inComponent = true;
        }
        else if (!inComponent && element is ErrorBoundary { Error: not null } boundary)
        {
            // Nothing around it builds it again, as around the root's component. Inside a
            // component the build just made it anew, and what failed there has been tried.
            boundary.TryAgain();
        }

        // By index: a build that fails can have an ErrorBoundary replace what is in it.
        for (int i = 0; i < element.Children.Count; i++)
            ForceRebuildTree(element.Children[i], inComponent);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        Leave();

        if (_onAccessibilityClients is not null)
            AccessibilityClients.ActiveChanged -= _onAccessibilityClients;
        Strings.Changed -= OnStringsChanged;
        _frameRequests?.Dispose();

        foreach (var tray in TrayIcons.ToArray())
            tray.Dispose();
        foreach (var window in _windows)
            window.Dispose();
        _windows.Clear();
        FrameTimes?.Dispose();

        _platform.Dispose();

        // Last, with the application gone: what PostUnlessGone was promised runs here.
        RunOnce[] left;
        lock (_mustRun) left = [.. _mustRun];
        foreach (var once in left) once.Run();
    }
}

/// <summary>Marks a windowing platform whose applications may run side by side in one process
/// (HultUI.Headless): see the <see cref="Application"/> constructor.</summary>
internal interface ISideBySidePlatform;

internal sealed class UIThreadSynchronizationContext : SynchronizationContext
{
    private readonly ConcurrentQueue<Action> _queue;
    private readonly Action _wake;

    public UIThreadSynchronizationContext(Application owner, ConcurrentQueue<Action> queue, Action wake,
        SynchronizationContext? replaced)
    {
        Owner = owner;
        _queue = queue;
        _wake = wake;
        Replaced = replaced;
    }

    /// <summary>The application whose queue this posts to.</summary>
    public Application Owner { get; }

    /// <summary>The thread's context before the first application's was installed (xunit's, under
    /// xunit): the one to restore when the last goes.</summary>
    public SynchronizationContext? Replaced { get; }

    // A continuation whose antecedent completed on another thread (file I/O, a
    // Task.Run) posts from that thread; without the wake it would sit in the queue
    // for the rest of the idle wait.
    public override void Post(SendOrPostCallback d, object? state)
    {
        _queue.Enqueue(() => d(state));
        if (FrameLog.On) FrameLog.Post();
        _wake();
    }

    public override void Send(SendOrPostCallback d, object? state)
        => throw new NotSupportedException(
            "Synchronous Send across threads is not supported; use Post or Application.InvokeOnMainThread.");
}
