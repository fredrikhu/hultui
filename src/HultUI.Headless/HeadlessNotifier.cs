using HultUI.Core.Platform;

namespace HultUI.Headless;

/// <summary>
/// System notifications for a headless session: nothing reaches the desktop, and the test sees what
/// was shown, scheduled and cancelled (docs/design/NOTIFICATIONS.md §6). Apps take an
/// <see cref="INotifier"/> in their constructor and default to <c>Notifications.Default</c>; a test
/// hands in one of these.
/// </summary>
/// <remarks>
/// <para><b>The rules are the real ones.</b> The fake runs on the same base every platform's notifier
/// does: a tag replaces itself, a long tag or a fourth button throws, a past time shows at once, a
/// click or a press before any handler is kept.</para>
/// <para><b>Time is the session's.</b> A scheduled notification moves to <see cref="Shown"/> once the
/// session's clock passes its time (<see cref="HeadlessSession.AdvanceTime"/>, or frames pumped).</para>
/// </remarks>
public sealed class HeadlessNotifier : INotifier
{
    private readonly Backend _backend;
    private readonly List<string> _cancelled = [];
    private readonly Lock _gate = new();

    /// <summary>A notifier whose clicks are raised on <paramref name="session"/>'s UI thread, and whose
    /// schedule runs on its clock.</summary>
    public HeadlessNotifier(HeadlessSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        _backend = new Backend(this, session);
    }

    /// <summary>What shows now: one notification per tag, oldest first, the latest for each tag.</summary>
    public IReadOnlyList<SystemNotification> Shown
    {
        get
        {
            lock (_gate)
            {
                _backend.Release();
                return [.. _backend.ShownList];
            }
        }
    }

    /// <summary>What is scheduled and not yet due, soonest first.</summary>
    public IReadOnlyList<(SystemNotification Notification, DateTimeOffset At)> Scheduled
    {
        get
        {
            lock (_gate)
            {
                _backend.Release();
                return [.. _backend.ScheduledList.OrderBy(s => s.At)];
            }
        }
    }

    /// <summary>Every tag the app cancelled, in order: <see cref="Cancel"/>'s, and each tag
    /// <see cref="CancelAll"/> removed. A tag replaced by showing or scheduling it again is not in it.</summary>
    public IReadOnlyList<string> Cancelled
    {
        get
        {
            lock (_gate) return [.. _cancelled];
        }
    }

    /// <summary>How many times the app asked for permission.</summary>
    public int PermissionRequests { get; private set; }

    /// <summary>Whether the platform shows notifications at all. False: every call does nothing, as on a
    /// platform with none.</summary>
    public bool IsSupported { get; set; } = true;

    /// <summary>What scheduling gets, to test each platform's branch. Only reported: the fake shows a
    /// scheduled notification at its time whatever this says.</summary>
    public ScheduleSupport Scheduling { get; set; } = ScheduleSupport.WhenClosed;

    /// <summary>What <see cref="INotifier.Permission"/> says.</summary>
    public NotificationPermission Permission { get; set; } = NotificationPermission.Allowed;

    /// <summary>What <see cref="RequestPermissionAsync"/> sets <see cref="Permission"/> to: the person's
    /// answer.</summary>
    public NotificationPermission PermissionAfterRequest { get; set; } = NotificationPermission.Allowed;

    public Task<NotificationPermission> RequestPermissionAsync()
    {
        PermissionRequests++;
        Permission = PermissionAfterRequest;
        return Task.FromResult(Permission);
    }

    public void Show(SystemNotification notification) => _backend.Show(notification);

    public void Schedule(SystemNotification notification, DateTimeOffset at) => _backend.Schedule(notification, at);

    public void Cancel(string tag)
    {
        _backend.Cancel(tag);
        if (!IsSupported) return;
        lock (_gate) _cancelled.Add(tag);
    }

    public void CancelAll()
    {
        if (!IsSupported) return;
        lock (_gate)
        {
            _backend.Release();
            _cancelled.AddRange(_backend.ShownList.Select(n => n.Tag)
                .Concat(_backend.ScheduledList.Select(s => s.Notification.Tag)).Distinct());
        }
        _backend.CancelAll();
    }

    public event Action<string>? Activated
    {
        add => _backend.Activated += value;
        remove => _backend.Activated -= value;
    }

    /// <summary>
    /// The person clicks the tag's notification: <see cref="Activated"/> is raised on the session's UI
    /// thread at its next frame, as a real click is, or held until a handler subscribes. The
    /// notification goes, as a clicked one does.
    /// </summary>
    /// <exception cref="InvalidOperationException">Nothing with that tag shows.</exception>
    public void Click(string tag)
    {
        lock (_gate)
        {
            _backend.Release();
            if (!_backend.ShownList.Any(n => n.Tag == tag))
                throw new InvalidOperationException($"No notification tagged \"{tag}\" shows; shown: {string.Join(", ", _backend.ShownList.Select(n => n.Tag))}.");
            _backend.Dismiss(tag);
        }
        _backend.Click(tag);
    }

    /// <summary>How many clicks wait for a handler.</summary>
    public int HeldClicks => _backend.Activations.HeldCount;

    public event Action<NotificationButtonPress>? ButtonPressed
    {
        add => _backend.ButtonPressed += value;
        remove => _backend.ButtonPressed -= value;
    }

    /// <summary>
    /// The person presses a button on the tag's notification: <see cref="ButtonPressed"/> is raised
    /// on the session's UI thread at its next frame, or held until a handler subscribes. The window
    /// comes forward only for a button with <see cref="NotificationButton.OpensApp"/>. The
    /// notification goes, as a pressed one does (docs/design/NOTIFICATION-BUTTONS.md §8).
    /// </summary>
    /// <exception cref="InvalidOperationException">Nothing with that tag shows, or it has no button
    /// with that id.</exception>
    public void Press(string tag, string buttonId)
    {
        NotificationButton button;
        lock (_gate)
        {
            _backend.Release();
            var shown = _backend.ShownList.Find(n => n.Tag == tag)
                ?? throw new InvalidOperationException($"No notification tagged \"{tag}\" shows; shown: {string.Join(", ", _backend.ShownList.Select(n => n.Tag))}.");
            button = shown.Buttons.FirstOrDefault(b => b.Id == buttonId)
                ?? throw new InvalidOperationException($"\"{tag}\" has no button \"{buttonId}\"; it has: {string.Join(", ", shown.Buttons.Select(b => b.Id))}.");
            _backend.Dismiss(tag);
        }
        _backend.Press(new(tag, buttonId), button.OpensApp);
    }

    /// <summary>How many presses wait for a handler.</summary>
    public int HeldPresses => _backend.Presses.HeldCount;

    private sealed class Backend(HeadlessNotifier owner, HeadlessSession session)
        : NotifierBase(() => session.Application, () => new NotificationSetup { AppId = "headless", DisplayName = "Headless" })
    {
        public readonly List<SystemNotification> ShownList = [];
        public readonly List<(SystemNotification Notification, DateTimeOffset At)> ScheduledList = [];

        public override bool IsSupported => owner.IsSupported;
        public override ScheduleSupport Scheduling => owner.Scheduling;
        protected override DateTimeOffset Now => session.Application.Time.GetUtcNow();

        /// <summary>Moves what is due to <see cref="ShownList"/>, in time order.</summary>
        public void Release()
        {
            var now = Now;
            foreach (var due in ScheduledList.Where(s => s.At <= now).OrderBy(s => s.At).ToList())
            {
                ScheduledList.Remove(due);
                Put(due.Notification);
            }
        }

        public void Dismiss(string tag) => ShownList.RemoveAll(n => n.Tag == tag);

        public void Click(string tag) => OnActivated(tag, "headless-notification");

        public void Press(NotificationButtonPress press, bool opensApp) => OnPressed(press, opensApp, "headless-notification");

        protected override void ShowCore(SystemNotification notification)
        {
            lock (owner._gate) Put(notification);
        }

        protected override void ScheduleCore(SystemNotification notification, DateTimeOffset at)
        {
            lock (owner._gate) ScheduledList.Add((notification, at));
        }

        protected override void CancelShownCore(string tag)
        {
            lock (owner._gate) Dismiss(tag);
        }

        protected override void CancelScheduledCore(string tag)
        {
            lock (owner._gate) ScheduledList.RemoveAll(s => s.Notification.Tag == tag);
        }

        protected override void CancelAllCore()
        {
            lock (owner._gate)
            {
                ShownList.Clear();
                ScheduledList.Clear();
            }
        }

        private void Put(SystemNotification notification)
        {
            Dismiss(notification.Tag);
            ShownList.Add(notification);
        }
    }
}
