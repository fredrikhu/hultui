using System.Reflection;
using HultUI.Core.Platform;

namespace HultUI;

/// <summary>
/// The system's notifications (docs/design/NOTIFICATIONS.md): toasts on Windows, the desktop's
/// notification server over D-Bus on Linux, and Android's notifications, registered by
/// <c>HultUI.Platform.Android</c>. Apps take an <see cref="INotifier"/> in their constructor and
/// default to <see cref="Default"/>, so tests can hand in HultUI.Headless's <c>HeadlessNotifier</c>.
/// </summary>
/// <example>
/// <code>
/// Notifications.Configure(new() { AppId = "org.hultui.Junction", DisplayName = "Junction", IconPath = icon });
/// using var app = new Application("Junction");
/// var notifier = Notifications.Default;
/// notifier.Activated += tag => OpenThing(tag);
/// notifier.Schedule(new("build:42", "Build finished", "main is green"), DateTimeOffset.Now.AddMinutes(5));
/// </code>
/// </example>
public static class Notifications
{
    /// <summary>What the command line a click on a toast starts the app with carries (Windows).</summary>
    internal const string LaunchArgument = "-HultUINotification";

    private static readonly Lock s_gate = new();
    private static INotifier? s_platform;
    private static NotifierBase? s_builtIn;
    private static NotificationSetup? s_setup;

    /// <summary>
    /// The platform's notifier. Never null: where there is none, <see cref="INotifier.IsSupported"/>
    /// is false and every call does nothing. Made on first use; on Windows that also registers the
    /// app with Windows (<see cref="Configure"/>).
    /// </summary>
    public static INotifier Default
    {
        get
        {
            lock (s_gate) return s_platform ?? (s_builtIn ??= CreateBuiltIn());
        }
    }

    /// <summary>
    /// Who the app is to the system. Call once at startup, before the first window. Without it,
    /// the entry assembly's name is both the id and the name.
    /// </summary>
    /// <remarks>
    /// On Windows this registers the app for the current user (its id, name and icon, and the handler
    /// a click on a toast starts it through) and, from then on, takes clicks for this process. A click
    /// on a toast while the app is closed starts it, and Windows waits only a short while for that
    /// handler: so this belongs before the first window, not where the app first shows something.
    /// </remarks>
    /// <exception cref="ArgumentException">The id is empty, has a space, or is longer than 128
    /// characters (Windows' limit).</exception>
    public static void Configure(NotificationSetup setup)
    {
        ArgumentNullException.ThrowIfNull(setup);
        ArgumentException.ThrowIfNullOrWhiteSpace(setup.AppId);
        ArgumentException.ThrowIfNullOrWhiteSpace(setup.DisplayName);
        if (setup.AppId.Length > 128 || setup.AppId.Any(char.IsWhiteSpace))
            throw new ArgumentException($"An app id has no spaces and at most 128 characters: \"{setup.AppId}\".", nameof(setup));
        NotifierBase? configure;
        lock (s_gate)
        {
            s_setup = setup;
            // On Windows the notifier is made now, so the click handler is registered before the
            // first window (Configure's remarks).
            if (s_platform is null && OperatingSystem.IsWindows()) s_builtIn ??= CreateBuiltIn();
            configure = (s_platform as NotifierBase) ?? s_builtIn;
        }
        configure?.Configure(setup);
    }

    /// <summary>
    /// The command line without what Windows adds when a click on a toast starts the app: HultUI's
    /// <c>-HultUINotification</c>, and COM's <c>-Embedding</c>. For an app that reads its arguments
    /// (files to open), so a click doesn't read as a file named <c>-Embedding</c>.
    /// </summary>
    public static string[] RemoveLaunchArguments(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);
        return [.. args.Where(a => a is not (LaunchArgument or "-Embedding" or "/Embedding"))];
    }

    /// <summary>The setup <see cref="Configure"/> was given, or the entry assembly's name for both.</summary>
    internal static NotificationSetup Setup
    {
        get
        {
            lock (s_gate) return s_setup ??= DefaultSetup();
        }
    }

    /// <summary>Whether the app has called <see cref="Configure"/>.</summary>
    internal static bool IsConfigured
    {
        get
        {
            lock (s_gate) return s_setup is not null;
        }
    }

    /// <summary>A platform package's notifier, which <see cref="Default"/> returns from now on:
    /// Android's, whose Java APIs this <c>net11.0</c> assembly cannot call itself. Null goes back to
    /// the built-in one.</summary>
    internal static void UsePlatform(INotifier? notifier)
    {
        lock (s_gate) s_platform = notifier;
    }

    /// <summary>An application has started: clicks held for it can be delivered now. Doesn't make the
    /// notifier (which on Windows writes to the registry).</summary>
    internal static void ApplicationStarted()
    {
        NotifierBase? made;
        lock (s_gate) made = (s_platform as NotifierBase) ?? s_builtIn;
        made?.Activations.Deliver();
        made?.Presses.Deliver();
    }

    private static NotifierBase CreateBuiltIn()
    {
        if (OperatingSystem.IsWindows())
        {
            try
            {
                return new WindowsNotifier();
            }
            catch (Exception e)
            {
                Console.Error.WriteLine($"[HultUI] Notifications: Windows' toasts are not available ({e.Message}).");
            }
        }
        else if (OperatingSystem.IsLinux())
        {
            return new LinuxNotifier();
        }
        return new NoNotifier();
    }

    private static NotificationSetup DefaultSetup()
    {
        var name = Assembly.GetEntryAssembly()?.GetName().Name ?? "HultUI";
        return new NotificationSetup { AppId = string.Concat(name.Where(c => !char.IsWhiteSpace(c))), DisplayName = name };
    }
}

/// <summary>
/// What every platform's notifier shares: the rules (a tag's checks, the buttons' checks, a past time
/// shown at once, one notification per tag) and the clicks and presses held until a handler
/// subscribes. A platform supplies the five calls underneath. Failures of the platform's own calls are written to stderr, not thrown: a
/// notification that could not be shown must not take the app down.
/// </summary>
internal abstract class NotifierBase : INotifier
{
    private readonly Lock _gate = new();
    private bool _reported;

    private readonly Func<NotificationSetup> _setup;

    /// <param name="target">The application clicks are raised in: the current one, or a test's.</param>
    /// <param name="setup">Who the app is: <see cref="Notifications.Setup"/>, or a test's.</param>
    protected NotifierBase(Func<Application?>? target = null, Func<NotificationSetup>? setup = null)
    {
        var application = target ?? (() => Application.Current);
        Activations = new HeldActivations<string>(application, BringsWindowForward);
        Presses = new HeldActivations<NotificationButtonPress>(application, BringsWindowForward);
        _setup = setup ?? (() => Notifications.Setup);
    }

    /// <summary>Who the app is to the system, now.</summary>
    protected NotificationSetup Setup => _setup();

    /// <summary>The clicks on their way to <see cref="Activated"/>.</summary>
    internal HeldActivations<string> Activations { get; }

    /// <summary>The presses on their way to <see cref="ButtonPressed"/>.</summary>
    internal HeldActivations<NotificationButtonPress> Presses { get; }

    /// <summary>Whether a click, or a press on a button that opens the app, brings the primary window
    /// forward before the event.</summary>
    protected virtual bool BringsWindowForward => true;

    public abstract bool IsSupported { get; }
    public abstract ScheduleSupport Scheduling { get; }
    public virtual NotificationPermission Permission => NotificationPermission.Unknown;
    public virtual Task<NotificationPermission> RequestPermissionAsync() => Task.FromResult(Permission);

    /// <summary>The time a scheduled notification is compared with.</summary>
    protected virtual DateTimeOffset Now => DateTimeOffset.UtcNow;

    /// <summary>The app's setup changed (<see cref="Notifications.Configure"/>).</summary>
    internal virtual void Configure(NotificationSetup setup) { }

    public void Show(SystemNotification notification)
    {
        Check(notification);
        if (!IsSupported) return;
        Run("show", () =>
        {
            CancelScheduledCore(notification.Tag);
            ShowCore(notification);
        });
    }

    public void Schedule(SystemNotification notification, DateTimeOffset at)
    {
        Check(notification);
        if (!IsSupported) return;
        Run("schedule", () =>
        {
            CancelScheduledCore(notification.Tag);
            if (at <= Now)
            {
                ShowCore(notification);
                return;
            }
            CancelShownCore(notification.Tag);
            ScheduleCore(notification, at);
        });
    }

    public void Cancel(string tag)
    {
        SystemNotification.CheckTag(tag);
        if (!IsSupported) return;
        Run("cancel", () =>
        {
            CancelShownCore(tag);
            CancelScheduledCore(tag);
        });
    }

    public void CancelAll()
    {
        if (!IsSupported) return;
        Run("cancel", CancelAllCore);
    }

    public event Action<string>? Activated
    {
        add => Activations.Add(value);
        remove => Activations.Remove(value);
    }

    /// <summary>A click: from any thread, held until a handler subscribes, then raised on the UI
    /// thread.</summary>
    /// <param name="activationToken">What lets the window come forward, where the platform needs one
    /// (Wayland's xdg-activation token).</param>
    internal void OnActivated(string tag, string? activationToken = null) => Activations.Raise(tag, activationToken);

    public event Action<NotificationButtonPress>? ButtonPressed
    {
        add => Presses.Add(value);
        remove => Presses.Remove(value);
    }

    /// <summary>A press on a button: from any thread, held until a handler subscribes, then raised on
    /// the UI thread. The window comes forward first only for a button that opens the app.</summary>
    internal void OnPressed(NotificationButtonPress press, bool opensApp, string? activationToken = null) =>
        Presses.Raise(press, activationToken, forward: opensApp);

    protected abstract void ShowCore(SystemNotification notification);
    protected abstract void ScheduleCore(SystemNotification notification, DateTimeOffset at);
    protected abstract void CancelShownCore(string tag);
    protected abstract void CancelScheduledCore(string tag);
    protected abstract void CancelAllCore();

    private static void Check(SystemNotification notification)
    {
        ArgumentNullException.ThrowIfNull(notification);
        SystemNotification.CheckTag(notification.Tag);
        ArgumentNullException.ThrowIfNull(notification.Title);
        ArgumentNullException.ThrowIfNull(notification.Body);
        CheckButtons(notification);
    }

    /// <summary>The buttons' rules (docs/design/NOTIFICATION-BUTTONS.md §3): at most three, each id
    /// 1 to 32 characters every platform carries unescaped and unique, each label not blank.</summary>
    internal static void CheckButtons(SystemNotification notification)
    {
        var buttons = notification.Buttons;
        if (buttons.Count > SystemNotification.MaxButtons)
            throw new ArgumentException(
                $"A notification has at most {SystemNotification.MaxButtons} buttons (Android's limit); \"{notification.Tag}\" has {buttons.Count}.",
                nameof(notification));
        for (int i = 0; i < buttons.Count; i++)
        {
            var button = buttons[i] ?? throw new ArgumentException($"Button {i} of \"{notification.Tag}\" is null.", nameof(notification));
            CheckButtonId(button.Id, notification.Tag);
            if (string.IsNullOrWhiteSpace(button.Label))
                throw new ArgumentException($"Button \"{button.Id}\" of \"{notification.Tag}\" has no label.", nameof(notification));
            for (int j = 0; j < i; j++)
                if (string.Equals(buttons[j].Id, button.Id, StringComparison.Ordinal))
                    throw new ArgumentException($"Two buttons of \"{notification.Tag}\" have the id \"{button.Id}\".", nameof(notification));
        }
    }

    private static void CheckButtonId(string? id, string tag)
    {
        if (string.IsNullOrEmpty(id) || id.Length > NotificationButton.MaxIdLength)
            throw new ArgumentException(
                $"A button's id is 1 to {NotificationButton.MaxIdLength} characters; \"{tag}\" has one of {id?.Length ?? 0}: \"{id}\".",
                nameof(id));
        foreach (char c in id)
            if (!(char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_'))
                throw new ArgumentException(
                    $"A button's id holds only A–Z, a–z, 0–9, '.', '-' and '_'; \"{tag}\" has \"{id}\".", nameof(id));
        // Linux's key for a tap on the body.
        if (id == "default")
            throw new ArgumentException($"A button's id can't be \"default\", which Linux keeps for the body (\"{tag}\").", nameof(id));
    }

    private void Run(string what, Action call)
    {
        lock (_gate)
        {
            try
            {
                call();
            }
            catch (Exception e)
            {
                // Once in full; later failures in a line, so a broken platform doesn't flood stderr.
                Console.Error.WriteLine(_reported
                    ? $"[HultUI] Notifications: {what} failed: {e.Message}"
                    : $"[HultUI] Notifications: {what} failed: {e}");
                _reported = true;
            }
        }
    }
}

/// <summary>
/// The clicks on their way to <see cref="INotifier.Activated"/>, or the presses on their way to
/// <see cref="INotifier.ButtonPressed"/>. One that comes before any handler (one that started the
/// app, delivered while it starts) is kept until the first handler subscribes; each is raised on the
/// UI thread of <c>target</c>'s application, once there is one.
/// </summary>
internal sealed class HeldActivations<T>(Func<Application?> target, bool bringForward = true)
{
    private readonly Lock _gate = new();
    private readonly List<T> _held = [];
    private Action<T>? _handlers;

    public void Add(Action<T>? handler)
    {
        if (handler is null) return;
        lock (_gate) _handlers += handler;
        Deliver();
    }

    public void Remove(Action<T>? handler)
    {
        if (handler is null) return;
        lock (_gate) _handlers -= handler;
    }

    /// <summary>How many wait for a handler or an application.</summary>
    public int HeldCount
    {
        get
        {
            lock (_gate) return _held.Count;
        }
    }

    /// <summary>Whether any handler is subscribed.</summary>
    public bool HasHandlers
    {
        get
        {
            lock (_gate) return _handlers is not null;
        }
    }

    /// <summary>Drops the held ones (a headless fake's end).</summary>
    public void ClearHeld()
    {
        lock (_gate) _held.Clear();
    }

    /// <param name="forward">False: the window stays where it is (a button that doesn't open the
    /// app), whatever the platform does for a click.</param>
    public void Raise(T item, string? activationToken, bool forward = true)
    {
        lock (_gate) _held.Add(item);
        if (forward && bringForward && Live() is { } app) app.Post(() => BringForward(app, activationToken));
        Deliver();
    }

    /// <summary>Posts the held ones to the application, when there are handlers and an application.</summary>
    public void Deliver()
    {
        Application? app;
        lock (_gate)
        {
            if (_handlers is null || _held.Count == 0) return;
            app = Live();
        }
        app?.Post(Drain);
    }

    private Application? Live() => target() is { IsDisposed: false } app ? app : null;

    private void Drain()
    {
        T[] batch;
        Action<T>? handlers;
        lock (_gate)
        {
            handlers = _handlers;
            if (handlers is null || _held.Count == 0) return;
            batch = [.. _held];
            _held.Clear();
        }
        foreach (var item in batch) handlers(item);
    }

    private static void BringForward(Application app, string? activationToken)
    {
        if (app.IsDisposed || app.Windows.Count == 0) return;
        var window = app.PrimaryWindow;
        if (window.PlatformWindow.IsMinimized) window.Restore();
        window.Raise(activationToken);   // a hidden one too
    }
}

/// <summary>A platform with no notifications: every call does nothing, as the interface asks.</summary>
internal sealed class NoNotifier : NotifierBase
{
    public override bool IsSupported => false;
    public override ScheduleSupport Scheduling => ScheduleSupport.None;
    protected override void ShowCore(SystemNotification notification) { }
    protected override void ScheduleCore(SystemNotification notification, DateTimeOffset at) { }
    protected override void CancelShownCore(string tag) { }
    protected override void CancelScheduledCore(string tag) { }
    protected override void CancelAllCore() { }
}
