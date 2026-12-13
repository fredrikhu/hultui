using HultUI.Core.Platform;
using HultUI.Testing;
using Tmds.DBus.Protocol;
using Xunit;

namespace HultUI.Headless.Tests;

/// <summary>
/// Linux's notifier (docs/design/NOTIFICATIONS.md §4) against a notification server of the test's own,
/// on a D-Bus daemon of its own: what reaches the server, one notification per tag, a click with its
/// activation token, the in-app schedule. Linux only (it needs dbus-daemon); the body's escaping
/// everywhere.
/// </summary>
public sealed class LinuxNotifierTests
{
    private static readonly NotificationSetup Setup = new()
    {
        AppId = "org.hultui.tests.Notifications",
        DisplayName = "HultUI tests",
    };

    [Fact]
    public void TheBody_IsEscaped_OnlyWhereTheServerReadsMarkup()
    {
        Assert.Equal("fish &amp; chips &lt;b&gt;", LinuxNotifier.Body("fish & chips <b>", markup: true));
        Assert.Equal("fish & chips <b>", LinuxNotifier.Body("fish & chips <b>", markup: false));
    }

    [Fact]
    public async Task Show_ReachesTheServer_AndTheSameTag_ReplacesItsNotification()
    {
        if (!OperatingSystem.IsLinux() || PrivateBus.Start() is not { } bus) return;
        using var _ = bus;
        var server = bus.Serve(LinuxNotifier.Service, new FakeNotificationServer());
        var notifier = new LinuxNotifier(bus.Address, setup: () => Setup);

        notifier.Show(new("build:42", "Build finished", "main & <b>green</b>"));
        notifier.Show(new("other", "Another", "body"));
        notifier.Show(new("build:42", "Build finished again", "still green"));
        await notifier.FlushAsync();

        var calls = server.Calls;
        Assert.Equal(3, calls.Count);
        var first = calls[0];
        Assert.Equal("HultUI tests", first.AppName);
        Assert.Equal(0u, first.Replaces);
        Assert.Equal("Build finished", first.Summary);
        Assert.Equal("main &amp; &lt;b&gt;green&lt;/b&gt;", first.Body);   // the server reads markup
        Assert.Equal(["default", "Open"], first.Actions);
        Assert.Equal("org.hultui.tests.Notifications", first.DesktopEntry);
        Assert.Equal(0u, calls[1].Replaces);
        Assert.NotEqual(first.Id, calls[1].Id);
        Assert.Equal(first.Id, calls[2].Replaces);   // the same tag: the server replaces it in place
        Assert.Equal(first.Id, calls[2].Id);
    }

    [Fact]
    public async Task Cancel_ClosesTheShownNotification_AndAfterIt_TheTagStartsAfresh()
    {
        if (!OperatingSystem.IsLinux() || PrivateBus.Start() is not { } bus) return;
        using var _ = bus;
        var server = bus.Serve(LinuxNotifier.Service, new FakeNotificationServer());
        var notifier = new LinuxNotifier(bus.Address, setup: () => Setup);

        notifier.Show(new("a", "A", "a"));
        notifier.Show(new("b", "B", "b"));
        await notifier.FlushAsync();
        uint a = server.Calls[0].Id, b = server.Calls[1].Id;

        notifier.Cancel("a");
        notifier.Cancel("never-shown");
        await notifier.FlushAsync();
        Assert.Equal([a], server.Closed);

        notifier.Show(new("a", "A", "again"));
        notifier.CancelAll();
        await notifier.FlushAsync();
        Assert.Equal(0u, server.Calls[2].Replaces);
        Assert.Equal([a, b, server.Calls[2].Id], server.Closed.Order());
    }

    [Fact]
    public void AClick_RaisesActivated_OnTheUiThread_AndBringsTheWindowForward_WithTheServersToken()
    {
        if (!OperatingSystem.IsLinux() || PrivateBus.Start() is not { } bus) return;
        using var _ = bus;
        using var session = HeadlessSession.Create();
        var server = bus.Serve(LinuxNotifier.Service, new FakeNotificationServer());
        var notifier = new LinuxNotifier(bus.Address, target: () => session.Application, setup: () => Setup);
        int uiThread = Environment.CurrentManagedThreadId;
        var clicks = new List<(string Tag, int Thread)>();
        notifier.Activated += tag => clicks.Add((tag, Environment.CurrentManagedThreadId));

        notifier.Show(new("build:42", "Build finished", "click me"));
        notifier.Show(new("other", "Other", "not this one"));
        // Not awaited: the session put its UI context on this thread, so an await would resume only
        // at a frame, and none is pumped while the test waits.
        var flushed = notifier.FlushAsync();
        session.PumpUntil(() => flushed.IsCompleted, TimeSpan.FromSeconds(10));
        server.Click(server.Calls[0].Id, "xdg-token-1");

        session.PumpUntil(() => clicks.Count > 0, TimeSpan.FromSeconds(10));
        Assert.Equal([("build:42", uiThread)], clicks);
        var window = (HeadlessPlatformWindow)session.Application.PrimaryWindow.PlatformWindow;
        Assert.Equal(1, window.RaiseCount);
        Assert.Equal("xdg-token-1", window.LastRaiseToken);
    }

    // ──── Buttons (docs/design/NOTIFICATION-BUTTONS.md §7) ────

    private static readonly SystemNotification Reminder = new("task:42", "Water the plants", "Due now")
    {
        Buttons = [new("done", "Done"), new("open", "Open it") { OpensApp = true }],
    };

    [Fact]
    public void TheActions_AreTheBodysDefault_ThenAPairPerButton()
    {
        Assert.Equal(["default", "Open", "done", "Done", "open", "Open it"], LinuxNotifier.Actions(Reminder));
        Assert.Equal(["default", "Open"], LinuxNotifier.Actions(new("t", "a", "b")));
    }

    [Fact]
    public async Task AServerWithoutActions_GetsNoButtons()
    {
        if (!OperatingSystem.IsLinux() || PrivateBus.Start() is not { } bus) return;
        using var _ = bus;
        var server = bus.Serve(LinuxNotifier.Service, new FakeNotificationServer { Capabilities = ["body"] });
        var notifier = new LinuxNotifier(bus.Address, setup: () => Setup);

        notifier.Show(Reminder);
        await notifier.FlushAsync();
        Assert.Empty(server.Calls.Single().Actions);
    }

    [Fact]
    public void APress_RaisesButtonPressed_NotActivated_AndOnlyAButtonThatOpensTheApp_UsesTheToken()
    {
        if (!OperatingSystem.IsLinux() || PrivateBus.Start() is not { } bus) return;
        using var _ = bus;
        using var session = HeadlessSession.Create();
        var server = bus.Serve(LinuxNotifier.Service, new FakeNotificationServer());
        var notifier = new LinuxNotifier(bus.Address, target: () => session.Application, setup: () => Setup);
        int uiThread = Environment.CurrentManagedThreadId;
        var presses = new List<(NotificationButtonPress Press, int Thread)>();
        var clicks = new List<string>();
        notifier.ButtonPressed += press => presses.Add((press, Environment.CurrentManagedThreadId));
        notifier.Activated += clicks.Add;
        var window = (HeadlessPlatformWindow)session.Application.PrimaryWindow.PlatformWindow;

        notifier.Show(Reminder);
        notifier.Show(Reminder with { Tag = "task:43" });
        var flushed = notifier.FlushAsync();
        session.PumpUntil(() => flushed.IsCompleted, TimeSpan.FromSeconds(10));
        Assert.Equal(["default", "Open", "done", "Done", "open", "Open it"], server.Calls[0].Actions);

        // A background button: the press, and the server's token is dropped.
        server.Invoke(server.Calls[0].Id, "done", "xdg-token-quiet");
        session.PumpUntil(() => presses.Count > 0, TimeSpan.FromSeconds(10));
        Assert.Equal([(new NotificationButtonPress("task:42", "done"), uiThread)], presses);
        Assert.Equal(0, window.RaiseCount);

        // A button that opens the app: the window comes forward with the token.
        server.Invoke(server.Calls[1].Id, "open", "xdg-token-open");
        session.PumpUntil(() => presses.Count > 1, TimeSpan.FromSeconds(10));
        Assert.Equal(new NotificationButtonPress("task:43", "open"), presses[1].Press);
        Assert.Equal(1, window.RaiseCount);
        Assert.Equal("xdg-token-open", window.LastRaiseToken);

        // A key that is no button of the notification's reaches no one; the body is a click.
        notifier.Show(Reminder with { Tag = "task:44" });
        flushed = notifier.FlushAsync();
        session.PumpUntil(() => flushed.IsCompleted, TimeSpan.FromSeconds(10));
        server.Invoke(server.Calls[2].Id, "snooze", "t", closes: false);
        server.Click(server.Calls[2].Id, "xdg-token-body");
        session.PumpUntil(() => clicks.Count > 0, TimeSpan.FromSeconds(10));
        Assert.Equal(["task:44"], clicks);
        Assert.Equal(2, presses.Count);
    }

    [Fact]
    public async Task ANotificationThePersonDismissed_IsNotReplaced_ButShownAnew()
    {
        if (!OperatingSystem.IsLinux() || PrivateBus.Start() is not { } bus) return;
        using var _ = bus;
        var server = bus.Serve(LinuxNotifier.Service, new FakeNotificationServer());
        var notifier = new LinuxNotifier(bus.Address, setup: () => Setup);

        notifier.Show(new("a", "A", "first"));
        await notifier.FlushAsync();
        server.Dismiss(server.Calls[0].Id);
        await WaitFor(() => notifier.KnownTags().Count == 0);

        notifier.Show(new("a", "A", "second"));
        await notifier.FlushAsync();
        Assert.Equal(0u, server.Calls[1].Replaces);
    }

    [Fact]
    public async Task AScheduledNotification_ShowsAtItsTime_WhileTheAppRuns()
    {
        if (!OperatingSystem.IsLinux() || PrivateBus.Start() is not { } bus) return;
        using var _ = bus;
        var server = bus.Serve(LinuxNotifier.Service, new FakeNotificationServer());
        var time = new ManualTime(new DateTimeOffset(2026, 12, 12, 9, 0, 0, TimeSpan.Zero));
        var notifier = new LinuxNotifier(bus.Address, time, setup: () => Setup);
        Assert.Equal(ScheduleSupport.WhileRunning, notifier.Scheduling);

        notifier.Schedule(new("soon", "Soon", "ten seconds"), time.GetUtcNow().AddSeconds(10));
        notifier.Schedule(new("later", "Later", "two hours"), time.GetUtcNow().AddHours(2));
        notifier.Schedule(new("dropped", "Dropped", "cancelled"), time.GetUtcNow().AddSeconds(20));
        notifier.Cancel("dropped");
        await notifier.FlushAsync();
        Assert.Empty(server.Calls);

        time.Advance(TimeSpan.FromSeconds(11));
        await notifier.FlushAsync();
        Assert.Equal(["Soon"], server.Calls.Select(c => c.Summary));
        Assert.Equal(["later"], notifier.ScheduledTags());

        // It wakes at least every minute and reads the clock, so a clock that jumps (the computer
        // slept) still shows it about on time.
        Assert.True(time.NextDue <= time.GetUtcNow().AddMinutes(1), $"next wake {time.NextDue}");
        time.Jump(TimeSpan.FromHours(2));
        time.Advance(TimeSpan.FromMinutes(1));
        await notifier.FlushAsync();
        Assert.Equal(["Soon", "Later"], server.Calls.Select(c => c.Summary));
        Assert.Empty(notifier.ScheduledTags());
        Assert.Null(time.NextDue);   // nothing left: the timer is gone
    }

    [Fact]
    public async Task WithNoServerOnTheBus_CallsDoNothing_UntilOneAppears()
    {
        if (!OperatingSystem.IsLinux() || PrivateBus.Start() is not { } bus) return;
        using var _ = bus;
        var notifier = new LinuxNotifier(bus.Address, setup: () => Setup);

        notifier.Show(new("a", "A", "nobody hears this"));
        await notifier.FlushAsync();
        Assert.Equal(NotificationPermission.Unknown, notifier.Permission);

        var server = bus.Serve(LinuxNotifier.Service, new FakeNotificationServer());
        notifier.Show(new("b", "B", "this one arrives"));
        await notifier.FlushAsync();
        Assert.Equal(["B"], server.Calls.Select(c => c.Summary));
        Assert.Equal(NotificationPermission.Allowed, notifier.Permission);
    }

    [Fact]
    public void ReadingPermission_OnTheUiThread_BeforeAnyCall_DoesNotWaitForAFrame()
    {
        if (!OperatingSystem.IsLinux() || PrivateBus.Start() is not { } bus) return;
        using var _ = bus;
        using var session = HeadlessSession.Create();   // HultUI's UI context on this thread, as in an app
        bus.Serve(LinuxNotifier.Service, new FakeNotificationServer());
        var notifier = new LinuxNotifier(bus.Address, target: () => session.Application, setup: () => Setup);

        var clock = System.Diagnostics.Stopwatch.StartNew();
        Assert.Equal(NotificationPermission.Allowed, notifier.Permission);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(2), $"took {clock.Elapsed}");
    }

    [Fact]
    public void WithNoSessionBus_ItIsNotSupported()
    {
        var notifier = new LinuxNotifier(busAddress: "", setup: () => Setup);
        Assert.False(notifier.IsSupported);
        Assert.Equal(ScheduleSupport.None, notifier.Scheduling);
        notifier.Show(new("a", "A", "nowhere"));
    }

    private static async Task WaitFor(Func<bool> condition)
    {
        for (int i = 0; i < 200 && !condition(); i++) await Task.Delay(25);
        Assert.True(condition(), "timed out");
    }

    /// <summary>A desktop's notification server, as the spec has it: ids, replacing, closing, and the
    /// signals a click and a dismissal send.</summary>
    private sealed class FakeNotificationServer : IPathMethodHandler
    {
        private readonly Lock _gate = new();
        private readonly List<NotifyCall> _calls = [];
        private readonly List<uint> _closed = [];
        private DBusConnection? _connection;
        private uint _lastId;

        public string[] Capabilities { get; init; } = ["body", "body-markup", "actions"];
        public string Path => LinuxNotifier.ObjectPath;
        public bool HandlesChildPaths => false;

        public IReadOnlyList<NotifyCall> Calls
        {
            get
            {
                lock (_gate) return [.. _calls];
            }
        }

        public IReadOnlyList<uint> Closed
        {
            get
            {
                lock (_gate) return [.. _closed];
            }
        }

        public ValueTask HandleMethodAsync(MethodContext context)
        {
            var request = context.Request;
            lock (_gate) _connection ??= context.Connection;
            if (request.InterfaceAsString != LinuxNotifier.Service)
            {
                context.ReplyUnknownMethodError();
                return default;
            }
            var reader = request.GetBodyReader();
            switch (request.MemberAsString)
            {
                case "GetCapabilities":
                {
                    using var writer = context.CreateReplyWriter("as");
                    writer.WriteArray(Capabilities);
                    context.Reply(writer.CreateMessage());
                    break;
                }
                case "Notify":
                {
                    string app = reader.ReadString();
                    uint replaces = reader.ReadUInt32();
                    string icon = reader.ReadString();
                    string summary = reader.ReadString();
                    string body = reader.ReadString();
                    string[] actions = reader.ReadArrayOfString();
                    var hints = reader.ReadDictionaryOfStringToVariantValue();
                    int timeout = reader.ReadInt32();
                    uint id;
                    lock (_gate)
                    {
                        id = replaces != 0 && _calls.Any(c => c.Id == replaces) ? replaces : ++_lastId;
                        _calls.Add(new(id, app, replaces, icon, summary, body, actions,
                            hints.TryGetValue("desktop-entry", out var entry) ? entry.GetString() : null, timeout));
                    }
                    using var writer = context.CreateReplyWriter("u");
                    writer.WriteUInt32(id);
                    context.Reply(writer.CreateMessage());
                    break;
                }
                case "CloseNotification":
                {
                    uint id = reader.ReadUInt32();
                    lock (_gate) _closed.Add(id);
                    using (var writer = context.CreateReplyWriter(null)) context.Reply(writer.CreateMessage());
                    SignalClosed(id, reason: 3);   // closed by a call, as the spec says to signal
                    break;
                }
                default:
                    context.ReplyUnknownMethodError();
                    break;
            }
            return default;
        }

        /// <summary>The person clicks the notification's body: the token first (spec 1.2), then the
        /// default action.</summary>
        public void Click(uint id, string token) => Invoke(id, "default", token);

        /// <summary>The person invokes one of the notification's actions: the token, the action, and
        /// then, as servers do for a notification that isn't resident, its closing.</summary>
        public void Invoke(uint id, string key, string token, bool closes = true)
        {
            Send("ActivationToken", id, token);
            Send("ActionInvoked", id, key);
            if (closes && key != "default") SignalClosed(id, reason: 2);
        }

        /// <summary>The person dismisses it.</summary>
        public void Dismiss(uint id) => SignalClosed(id, reason: 2);

        private void Send(string member, uint id, string text)
        {
            var connection = Connection();
            using var writer = connection.GetMessageWriter();
            writer.WriteSignalHeader(null, Path, LinuxNotifier.Service, member, "us");
            writer.WriteUInt32(id);
            writer.WriteString(text);
            connection.TrySendMessage(writer.CreateMessage());
        }

        private void SignalClosed(uint id, uint reason)
        {
            var connection = Connection();
            using var writer = connection.GetMessageWriter();
            writer.WriteSignalHeader(null, Path, LinuxNotifier.Service, "NotificationClosed", "uu");
            writer.WriteUInt32(id);
            writer.WriteUInt32(reason);
            connection.TrySendMessage(writer.CreateMessage());
        }

        private DBusConnection Connection()
        {
            lock (_gate) return _connection ?? throw new InvalidOperationException("No call has reached the server yet.");
        }
    }

    private sealed record NotifyCall(uint Id, string AppName, uint Replaces, string Icon, string Summary, string Body,
        string[] Actions, string? DesktopEntry, int Timeout);

    /// <summary>A clock the test moves, with timers that fire as it passes them.</summary>
    private sealed class ManualTime(DateTimeOffset start) : TimeProvider
    {
        private readonly Lock _gate = new();
        private readonly List<ManualTimer> _timers = [];
        private DateTimeOffset _now = start;

        public override DateTimeOffset GetUtcNow()
        {
            lock (_gate) return _now;
        }

        /// <summary>When the next timer fires; null with none.</summary>
        public DateTimeOffset? NextDue
        {
            get
            {
                lock (_gate) return _timers.Where(t => t.Due is not null).Min(t => t.Due);
            }
        }

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = new ManualTimer(this, callback, state);
            lock (_gate) _timers.Add(timer);
            timer.Change(dueTime, period);
            return timer;
        }

        /// <summary>Moves the clock, firing each timer it passes at its time.</summary>
        public void Advance(TimeSpan by)
        {
            DateTimeOffset target;
            lock (_gate) target = _now + by;
            while (true)
            {
                ManualTimer? next;
                lock (_gate)
                {
                    next = _timers.Where(t => t.Due <= target).MinBy(t => t.Due);
                    if (next is null)
                    {
                        _now = target;
                        return;
                    }
                    _now = next.Due!.Value;
                    next.Due = null;
                }
                next.Fire();
            }
        }

        /// <summary>Moves the wall clock and fires nothing, as a computer waking from sleep sees it: the
        /// timers' own clock stood still.</summary>
        public void Jump(TimeSpan by)
        {
            lock (_gate)
            {
                _now += by;
                foreach (var timer in _timers) timer.Due += by;
            }
        }

        private sealed class ManualTimer(ManualTime owner, TimerCallback callback, object? state) : ITimer
        {
            public DateTimeOffset? Due;

            public bool Change(TimeSpan dueTime, TimeSpan period)
            {
                lock (owner._gate) Due = dueTime == Timeout.InfiniteTimeSpan ? null : owner._now + dueTime;
                return true;
            }

            public void Fire() => callback(state);

            public void Dispose()
            {
                lock (owner._gate)
                {
                    Due = null;
                    owner._timers.Remove(this);
                }
            }

            public ValueTask DisposeAsync()
            {
                Dispose();
                return default;
            }
        }
    }
}
