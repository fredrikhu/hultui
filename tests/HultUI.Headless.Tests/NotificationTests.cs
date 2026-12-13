using HultUI.Core.Platform;
using HultUI.Testing;
using Xunit;

namespace HultUI.Headless.Tests;

/// <summary>
/// System notifications' rules (docs/design/NOTIFICATIONS.md §2), through the headless fake, which
/// runs on the same base as every platform's notifier: one notification per tag, a past time shown at
/// once, the tag's limits, and clicks raised on the UI thread, kept until a handler subscribes.
/// </summary>
public sealed class NotificationTests
{
    private static SystemNotification N(string tag, string title = "Title", string body = "Body") => new(tag, title, body);

    [Fact]
    public void ShowingATagAgain_ReplacesItsNotification()
    {
        using var session = HeadlessSession.Create();
        var notifier = new HeadlessNotifier(session);

        notifier.Show(N("a", "first"));
        notifier.Show(N("b"));
        notifier.Show(N("a", "second"));

        Assert.Equal(["b", "a"], notifier.Shown.Select(n => n.Tag));
        Assert.Equal("second", notifier.Shown.Single(n => n.Tag == "a").Title);
        Assert.Empty(notifier.Cancelled);
    }

    [Fact]
    public void AScheduledNotification_ShowsOnceTheSessionClockPassesItsTime()
    {
        using var session = HeadlessSession.Create();
        var notifier = new HeadlessNotifier(session);
        var now = session.Application.Time.GetUtcNow();

        notifier.Schedule(N("later"), now.AddMinutes(5));
        notifier.Schedule(N("soon"), now.AddMinutes(1));

        Assert.Empty(notifier.Shown);
        Assert.Equal(["soon", "later"], notifier.Scheduled.Select(s => s.Notification.Tag));

        session.AdvanceTime(TimeSpan.FromMinutes(2));
        Assert.Equal(["soon"], notifier.Shown.Select(n => n.Tag));
        Assert.Equal(["later"], notifier.Scheduled.Select(s => s.Notification.Tag));

        session.AdvanceTime(TimeSpan.FromMinutes(3));
        Assert.Equal(["soon", "later"], notifier.Shown.Select(n => n.Tag));
        Assert.Empty(notifier.Scheduled);
    }

    [Fact]
    public void ATimeThatHasPassed_ShowsTheNotificationAtOnce()
    {
        using var session = HeadlessSession.Create();
        var notifier = new HeadlessNotifier(session);

        notifier.Schedule(N("missed"), session.Application.Time.GetUtcNow().AddSeconds(-30));

        Assert.Equal(["missed"], notifier.Shown.Select(n => n.Tag));
        Assert.Empty(notifier.Scheduled);
    }

    [Fact]
    public void SchedulingATag_TakesDownWhatItShows_AndShowingIt_DropsWhatItHadScheduled()
    {
        using var session = HeadlessSession.Create();
        var notifier = new HeadlessNotifier(session);
        var now = session.Application.Time.GetUtcNow();

        // A snooze: the reminder that shows goes now, and comes back later.
        notifier.Show(N("task"));
        notifier.Schedule(N("task", "again"), now.AddMinutes(10));
        Assert.Empty(notifier.Shown);
        Assert.Single(notifier.Scheduled);

        // Shown early: the later one is gone, so it doesn't show twice.
        notifier.Show(N("task", "now"));
        Assert.Empty(notifier.Scheduled);
        session.AdvanceTime(TimeSpan.FromMinutes(11));
        Assert.Equal(["now"], notifier.Shown.Select(n => n.Title));
    }

    [Fact]
    public void Cancel_RemovesTheShownAndTheScheduled_AndCancelAll_Everything()
    {
        using var session = HeadlessSession.Create();
        var notifier = new HeadlessNotifier(session);
        var now = session.Application.Time.GetUtcNow();
        notifier.Show(N("shown"));
        notifier.Schedule(N("scheduled"), now.AddHours(1));
        notifier.Show(N("other"));
        notifier.Schedule(N("other-later"), now.AddHours(2));

        notifier.Cancel("shown");
        notifier.Cancel("scheduled");
        notifier.Cancel("never-there");
        Assert.Equal(["other"], notifier.Shown.Select(n => n.Tag));
        Assert.Equal(["other-later"], notifier.Scheduled.Select(s => s.Notification.Tag));

        notifier.CancelAll();
        Assert.Empty(notifier.Shown);
        Assert.Empty(notifier.Scheduled);
        Assert.Equal(["shown", "scheduled", "never-there", "other", "other-later"], notifier.Cancelled);

        session.AdvanceTime(TimeSpan.FromHours(3));
        Assert.Empty(notifier.Shown);
    }

    [Fact]
    public void ATagIsAtMost64Characters_AndNeverEmpty()
    {
        using var session = HeadlessSession.Create();
        var notifier = new HeadlessNotifier(session);
        var longest = new string('x', SystemNotification.MaxTagLength);

        notifier.Show(N(longest));
        Assert.Throws<ArgumentException>(() => notifier.Show(N(longest + "y")));
        Assert.Throws<ArgumentException>(() => notifier.Schedule(N(longest + "y"), DateTimeOffset.MaxValue));
        Assert.Throws<ArgumentException>(() => notifier.Cancel(longest + "y"));
        Assert.Throws<ArgumentException>(() => notifier.Show(N("")));
        Assert.Equal([longest], notifier.Shown.Select(n => n.Tag));
    }

    [Fact]
    public void AClick_RaisesActivated_OnTheUiThread_AtTheNextFrame()
    {
        using var session = HeadlessSession.Create();
        var notifier = new HeadlessNotifier(session);
        int uiThread = Environment.CurrentManagedThreadId;
        var clicks = new List<(string Tag, int Thread)>();
        notifier.Activated += tag => clicks.Add((tag, Environment.CurrentManagedThreadId));
        notifier.Show(N("build:42"));

        // From another thread, as COM's and D-Bus's clicks come.
        OtherThread.Run(() => notifier.Click("build:42"));
        Assert.Empty(clicks);

        session.PumpFrame();
        Assert.Equal([("build:42", uiThread)], clicks);
        Assert.Empty(notifier.Shown);   // a clicked notification goes
    }

    [Fact]
    public void AClickBeforeAnyHandler_IsKept_AndRaisedWhenTheFirstSubscribes()
    {
        using var session = HeadlessSession.Create();
        var notifier = new HeadlessNotifier(session);
        notifier.Show(N("started-the-app"));
        notifier.Click("started-the-app");
        session.PumpFrames(3);
        Assert.Equal(1, notifier.HeldClicks);

        var clicks = new List<string>();
        notifier.Activated += clicks.Add;
        Assert.Empty(clicks);   // not inside the subscription: at the next frame
        session.PumpFrame();

        Assert.Equal(["started-the-app"], clicks);
        Assert.Equal(0, notifier.HeldClicks);
    }

    [Fact]
    public void AnUnsupportedPlatform_DoesNothing_ButStillChecksTags()
    {
        using var session = HeadlessSession.Create();
        var notifier = new HeadlessNotifier(session) { IsSupported = false, Scheduling = ScheduleSupport.None };

        notifier.Show(N("a"));
        notifier.Schedule(N("b"), DateTimeOffset.MaxValue);
        notifier.Cancel("a");
        notifier.CancelAll();

        Assert.Empty(notifier.Shown);
        Assert.Empty(notifier.Scheduled);
        Assert.Empty(notifier.Cancelled);
        Assert.Throws<ArgumentException>(() => notifier.Show(N(new string('x', 65))));
    }

    [Fact]
    public async Task AskingForPermission_ReturnsThePersonsAnswer()
    {
        using var session = HeadlessSession.Create();
        var notifier = new HeadlessNotifier(session)
        {
            Permission = NotificationPermission.Denied,
            PermissionAfterRequest = NotificationPermission.Allowed,
        };

        Assert.Equal(NotificationPermission.Allowed, await notifier.RequestPermissionAsync());
        Assert.Equal(NotificationPermission.Allowed, notifier.Permission);
        Assert.Equal(1, notifier.PermissionRequests);
    }

    // ──── Buttons (docs/design/NOTIFICATION-BUTTONS.md §3) ────

    private static SystemNotification WithButtons(string tag, params NotificationButton[] buttons) =>
        N(tag) with { Buttons = buttons };

    private static NotificationButton B(string id, string label = "Label") => new(id, label);

    [Fact]
    public void Buttons_BreakingTheirRules_Throw_OnShowAndOnSchedule()
    {
        using var session = HeadlessSession.Create();
        var notifier = new HeadlessNotifier(session);
        var broken = new[]
        {
            WithButtons("four", B("a"), B("b"), B("c"), B("d")),
            WithButtons("empty-id", B("")),
            WithButtons("long-id", B(new string('x', NotificationButton.MaxIdLength + 1))),
            WithButtons("space", B("two words")),
            WithButtons("colon", B("a:b")),
            WithButtons("non-ascii", B("klarå")),
            WithButtons("default", B("default")),
            WithButtons("twice", B("done"), B("done")),
            WithButtons("no-label", B("done", "")),
            WithButtons("blank-label", B("done", "  ")),
            WithButtons("null-button", [null!]),
        };

        foreach (var notification in broken)
        {
            Assert.Throws<ArgumentException>(() => notifier.Show(notification));
            Assert.Throws<ArgumentException>(() => notifier.Schedule(notification, DateTimeOffset.MaxValue));
        }
        Assert.Empty(notifier.Shown);
        Assert.Empty(notifier.Scheduled);

        // The edges that are fine: three buttons, a 32-character id of every kind of character allowed,
        // ids that differ only in case.
        var longest = "Az09.-_" + new string('q', NotificationButton.MaxIdLength - 7);
        notifier.Show(WithButtons("fine", B(longest), B("done"), B("Done")));
        Assert.Equal(3, notifier.Shown.Single().Buttons.Count);
    }

    [Fact]
    public void ATag_StartingWithWindowsButtonPrefix_Throws()
    {
        using var session = HeadlessSession.Create();
        var notifier = new HeadlessNotifier(session);

        Assert.Throws<ArgumentException>(() => notifier.Show(N("hultui-button:b:done:x")));
        Assert.Throws<ArgumentException>(() => notifier.Cancel("hultui-button:"));
        Assert.Throws<ArgumentException>(() => SystemNotification.CheckTag("hultui-button:"));
        notifier.Show(N("x-hultui-button:"));   // only the start is reserved
        notifier.Show(N("hultui-buttons"));
        Assert.Equal(2, notifier.Shown.Count);
    }

    [Fact]
    public void APress_RaisesButtonPressed_OnTheUiThread_AndRemovesTheNotification_ButNotActivated()
    {
        using var session = HeadlessSession.Create();
        var notifier = new HeadlessNotifier(session);
        int uiThread = Environment.CurrentManagedThreadId;
        var presses = new List<(NotificationButtonPress Press, int Thread)>();
        var clicks = new List<string>();
        notifier.ButtonPressed += press => presses.Add((press, Environment.CurrentManagedThreadId));
        notifier.Activated += clicks.Add;
        notifier.Show(WithButtons("task:42", B("done", "Done"), B("snooze", "Snooze")));
        notifier.Show(WithButtons("other", B("done", "Done")));

        OtherThread.Run(() => notifier.Press("task:42", "snooze"));
        Assert.Empty(presses);
        session.PumpFrame();

        Assert.Equal([(new NotificationButtonPress("task:42", "snooze"), uiThread)], presses);
        Assert.Equal(["other"], notifier.Shown.Select(n => n.Tag));   // a pressed notification goes
        Assert.Empty(clicks);

        // And a tap on the body is a tap, not a press.
        notifier.Click("other");
        session.PumpFrame();
        Assert.Equal(["other"], clicks);
        Assert.Single(presses);
    }

    [Fact]
    public void APressBeforeAnyHandler_IsKept_AndRaisedWhenTheFirstSubscribes()
    {
        using var session = HeadlessSession.Create();
        var notifier = new HeadlessNotifier(session);
        notifier.Activated += _ => { };   // a click handler doesn't take presses
        notifier.Show(WithButtons("started-the-app", B("open", "Open") with { OpensApp = true }));
        notifier.Press("started-the-app", "open");
        session.PumpFrames(3);
        Assert.Equal(1, notifier.HeldPresses);
        Assert.Equal(0, notifier.HeldClicks);

        var presses = new List<NotificationButtonPress>();
        notifier.ButtonPressed += presses.Add;
        Assert.Empty(presses);   // not inside the subscription: at the next frame
        session.PumpFrame();

        Assert.Equal([new NotificationButtonPress("started-the-app", "open")], presses);
        Assert.Equal(0, notifier.HeldPresses);
    }

    [Fact]
    public void OnlyAButtonThatOpensTheApp_BringsTheWindowForward()
    {
        using var session = HeadlessSession.Create();
        var notifier = new HeadlessNotifier(session);
        var presses = new List<string>();
        notifier.ButtonPressed += press => presses.Add(press.ButtonId);
        var window = (HeadlessPlatformWindow)session.Application.PrimaryWindow.PlatformWindow;
        int before = window.RaiseCount;

        notifier.Show(WithButtons("a", B("quiet", "Done"), B("open", "Open") with { OpensApp = true }));
        notifier.Press("a", "quiet");
        session.PumpFrame();
        Assert.Equal(before, window.RaiseCount);

        notifier.Show(WithButtons("a", B("quiet", "Done"), B("open", "Open") with { OpensApp = true }));
        notifier.Press("a", "open");
        session.PumpFrame();
        Assert.Equal(before + 1, window.RaiseCount);
        Assert.Equal(["quiet", "open"], presses);
    }

    [Fact]
    public void Press_OnAMissingNotificationOrButton_Throws()
    {
        using var session = HeadlessSession.Create();
        var notifier = new HeadlessNotifier(session);
        notifier.Show(WithButtons("a", B("done")));

        Assert.Throws<InvalidOperationException>(() => notifier.Press("b", "done"));
        Assert.Throws<InvalidOperationException>(() => notifier.Press("a", "snooze"));
        Assert.Single(notifier.Shown);
    }

    [Fact]
    public void AScheduledNotification_KeepsItsButtons_WhenItShows()
    {
        using var session = HeadlessSession.Create();
        var notifier = new HeadlessNotifier(session);
        var reminder = WithButtons("later", B("done", "Done"), B("snooze", "Snooze 10 min") with { NeedsUnlock = true });

        notifier.Schedule(reminder, session.Application.Time.GetUtcNow().AddMinutes(1));
        session.AdvanceTime(TimeSpan.FromMinutes(2));

        Assert.Equal(reminder, notifier.Shown.Single());
        notifier.Press("later", "snooze");
        Assert.Empty(notifier.Shown);
    }

    [Fact]
    public void TwoNotificationsBuiltAlike_AreEqual_ButtonsIncluded()
    {
        var buttons = new List<NotificationButton> { B("done", "Done"), B("snooze", "Snooze") };
        var a = WithButtons("t", [.. buttons]);
        var b = N("t") with { Buttons = buttons };

        Assert.Equal(a, b);
        Assert.Equal(a.GetHashCode(), b.GetHashCode());
        Assert.NotEqual(a, N("t"));
        Assert.NotEqual(a, WithButtons("t", B("snooze", "Snooze"), B("done", "Done")));   // the order counts
        Assert.NotEqual(a, WithButtons("t", B("done", "Done") with { OpensApp = true }, B("snooze", "Snooze")));
        Assert.Contains("Buttons = [", a.ToString());

        // The list is copied: changing it afterwards changes nothing.
        buttons.Add(B("skip", "Skip"));
        Assert.Equal(2, b.Buttons.Count);
        Assert.Throws<ArgumentNullException>(() => N("t") with { Buttons = null! });
    }

    [Fact]
    public void Configure_RefusesAnAppIdWindowsWouldRefuse()
    {
        // Refused before anything is registered: these never reach the registry.
        Assert.Throws<ArgumentException>(() => Notifications.Configure(new() { AppId = "My App", DisplayName = "My App" }));
        Assert.Throws<ArgumentException>(() => Notifications.Configure(new() { AppId = new string('a', 129), DisplayName = "A" }));
        Assert.Throws<ArgumentException>(() => Notifications.Configure(new() { AppId = " ", DisplayName = "A" }));
    }
}
