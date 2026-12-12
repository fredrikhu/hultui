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

    [Fact]
    public void Configure_RefusesAnAppIdWindowsWouldRefuse()
    {
        // Refused before anything is registered: these never reach the registry.
        Assert.Throws<ArgumentException>(() => Notifications.Configure(new() { AppId = "My App", DisplayName = "My App" }));
        Assert.Throws<ArgumentException>(() => Notifications.Configure(new() { AppId = new string('a', 129), DisplayName = "A" }));
        Assert.Throws<ArgumentException>(() => Notifications.Configure(new() { AppId = " ", DisplayName = "A" }));
    }
}
