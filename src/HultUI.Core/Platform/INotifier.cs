using HultUI.Core.Primitives;

namespace HultUI.Core.Platform;

/// <summary>
/// The system's notifications: shown now, scheduled for later, cancelled by tag, and the click
/// that comes back (docs/design/NOTIFICATIONS.md). Not HultUI's in-app toasts
/// (<c>ToastHost</c>), which live inside a window and vanish with it.
/// </summary>
/// <remarks>
/// <para><b>One notification per tag.</b> Showing or scheduling a tag replaces whatever that tag
/// showed or had scheduled, so an app that re-plans can schedule the same tags again.</para>
/// <para><b>Every call works from any thread.</b> <see cref="Activated"/> is raised on HultUI's UI
/// thread.</para>
/// <para>Apps take an <see cref="INotifier"/> in their constructor and default to
/// <c>Notifications.Default</c>, so tests can hand in HultUI.Headless's <c>HeadlessNotifier</c>.</para>
/// </remarks>
public interface INotifier
{
    /// <summary>Whether this platform can show a notification at all. False: every call does
    /// nothing.</summary>
    bool IsSupported { get; }

    /// <summary>What <see cref="Schedule"/> gets here. Read it each time: on Android it changes when
    /// the person allows or refuses exact alarms.</summary>
    ScheduleSupport Scheduling { get; }

    /// <summary>Whether the person lets this app's notifications show.</summary>
    NotificationPermission Permission { get; }

    /// <summary>Asks the person to allow notifications where the platform asks (Android 13 and later);
    /// elsewhere returns <see cref="Permission"/>. Completes with the answer.</summary>
    Task<NotificationPermission> RequestPermissionAsync();

    /// <summary>Shows the notification now, replacing whatever its tag showed or had scheduled.</summary>
    /// <exception cref="ArgumentException">The tag is empty or longer than
    /// <see cref="SystemNotification.MaxTagLength"/>.</exception>
    void Show(SystemNotification notification);

    /// <summary>Shows the notification at <paramref name="at"/>, replacing whatever its tag showed or
    /// had scheduled. A time that has already passed shows it at once. See
    /// <see cref="Scheduling"/> for whether it can show while the app is closed.</summary>
    /// <exception cref="ArgumentException">The tag is empty or longer than
    /// <see cref="SystemNotification.MaxTagLength"/>.</exception>
    void Schedule(SystemNotification notification, DateTimeOffset at);

    /// <summary>Removes the tag's notification: shown, scheduled, or both. Nothing there is fine.</summary>
    void Cancel(string tag);

    /// <summary>Removes every notification this app showed or scheduled, and only this app's.</summary>
    void CancelAll();

    /// <summary>
    /// The person clicked a notification: its tag, on HultUI's UI thread. A click that arrives before
    /// any handler (one that started the app) is kept, and raised once the first handler subscribes.
    /// HultUI brings the primary window forward first, where the platform allows it.
    /// </summary>
    event Action<string>? Activated;
}

/// <summary>A notification: the tag that names it, and what it says.</summary>
/// <param name="Tag">Names the notification for replacing, cancelling and <see cref="INotifier.Activated"/>.
/// At most <see cref="MaxTagLength"/> characters.</param>
/// <param name="Title">The first line, in bold on most systems.</param>
/// <param name="Body">The text under it, as plain text.</param>
public sealed record SystemNotification(string Tag, string Title, string Body)
{
    /// <summary>The longest tag: Windows' limit for a toast's tag, kept everywhere so a tag that works
    /// on one platform works on all of them.</summary>
    public const int MaxTagLength = 64;

    /// <summary>Throws when <paramref name="tag"/> is not a usable tag.</summary>
    /// <exception cref="ArgumentException">Null, empty, or longer than <see cref="MaxTagLength"/>.</exception>
    public static void CheckTag(string tag)
    {
        ArgumentException.ThrowIfNullOrEmpty(tag);
        if (tag.Length > MaxTagLength)
            throw new ArgumentException(
                $"A notification tag is at most {MaxTagLength} characters (Windows' limit); this one has {tag.Length}: \"{tag}\".",
                nameof(tag));
    }
}

/// <summary>What <see cref="INotifier.Schedule"/> gets on this platform.</summary>
public enum ScheduleSupport
{
    /// <summary>No notifications here.</summary>
    None,

    /// <summary>A timer in the app: the notification shows only if the app is still running then
    /// (Linux, which has no system scheduler).</summary>
    WhileRunning,

    /// <summary>The system shows it at the time, also with the app closed (Windows; Android with exact
    /// alarms allowed).</summary>
    WhenClosed,

    /// <summary>The system shows it with the app closed, but within minutes of the time, or later while
    /// the device dozes (Android when the app may not set exact alarms).</summary>
    WhenClosedApproximate,
}

/// <summary>Whether the person lets the app's notifications show.</summary>
public enum NotificationPermission
{
    /// <summary>The platform can't say yet (Windows before the app's first toast).</summary>
    Unknown,

    /// <summary>They show.</summary>
    Allowed,

    /// <summary>The person turned them off, or (Android 13 and later) hasn't allowed them yet.</summary>
    Denied,
}

/// <summary>Who the app is to the system's notifications. Handed to <c>Notifications.Configure</c> once,
/// at startup.</summary>
public sealed record NotificationSetup
{
    /// <summary>The app's id: Windows' app user model id (AUMID) and the Linux notification's
    /// <c>desktop-entry</c>. Reverse-DNS, no spaces: <c>org.hultui.Junction</c>.</summary>
    public required string AppId { get; init; }

    /// <summary>The app's name as notifications show it.</summary>
    public required string DisplayName { get; init; }

    /// <summary>A PNG for the notification's icon on Windows and Linux, as an absolute path. Null: the
    /// system's default.</summary>
    public string? IconPath { get; init; }

    /// <summary>The colour behind the icon on Windows, and the accent on Android.</summary>
    public Color? AccentColor { get; init; }

    /// <summary>Android's channel: the name of the one switch the person sees in the app's notification
    /// settings.</summary>
    public string ChannelName { get; init; } = "Notifications";

    /// <summary>Android's status-bar icon: the name of a drawable of the app's, white on transparent
    /// (<c>ic_stat_organizer</c>). Null: HultUI's bell.</summary>
    public string? AndroidSmallIcon { get; init; }
}
