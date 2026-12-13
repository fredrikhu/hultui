using HultUI.Core.Platform;
using HultUI.Core.Primitives;

namespace ChecklistSample;

/// <summary>
/// The reminders: one system notification per timed item that isn't done, at its time today, with
/// three buttons (docs/design/NOTIFICATION-BUTTONS.md). Done and Snooze run without opening the app;
/// Open opens it.
/// </summary>
public static class Reminders
{
    /// <summary>Who the app is to the system, for its notifications: what the desktop's Program.cs and
    /// Android's <c>[Application]</c> configure.</summary>
    public static NotificationSetup Setup => new()
    {
        AppId = "org.hultui.samples.Checklist",
        DisplayName = "HultUI checklist",
        IconPath = Path.Combine(AppContext.BaseDirectory, "checklist.png"),
        AccentColor = Color.FromHex("#0F766E"),
        ChannelName = "Reminders",
    };

    /// <summary>How long Snooze puts a reminder off.</summary>
    public static readonly TimeSpan SnoozeTime = TimeSpan.FromMinutes(10);

    /// <summary>The buttons' ids.</summary>
    public const string DoneButton = "done", SnoozeButton = "snooze", OpenButton = "open";

    private const string TagStart = "item-";

    /// <summary>The tag of an item's reminder.</summary>
    public static string Tag(string itemId) => TagStart + itemId;

    /// <summary>The item a reminder's tag names; null for a tag that isn't one of the app's.</summary>
    public static string? ItemId(string tag) =>
        tag.StartsWith(TagStart, StringComparison.Ordinal) && tag.Length > TagStart.Length ? tag[TagStart.Length..] : null;

    /// <summary>An item's reminder, with its three buttons.</summary>
    /// <param name="item">The item.</param>
    /// <param name="body">The text under the title. Null: its time, or "On your list".</param>
    public static SystemNotification For(ChecklistItem item, string? body = null) =>
        new(Tag(item.Id), item.Text, body ?? (item.Time is { } time ? $"Due at {time:HH:mm}" : "On your list"))
        {
            Buttons =
            [
                new(DoneButton, "Done"),
                new(SnoozeButton, "Snooze 10 min"),
                new(OpenButton, "Open") { OpensApp = true },
            ],
        };

    /// <summary>
    /// Brings one item's reminder up to date: a done item has none; one that isn't done, with a time
    /// still to come today, is scheduled for it. One whose time has passed is left as it is, so a
    /// reminder already showing, or snoozed, stays.
    /// </summary>
    public static void Plan(ChecklistItem item, INotifier notifier, DateTimeOffset now)
    {
        if (item.Done)
        {
            notifier.Cancel(Tag(item.Id));
            return;
        }
        if (item.Time is not { } time) return;
        var at = Today(time, now);
        if (at > now) notifier.Schedule(For(item), at);
    }

    /// <summary>Puts an item's reminder off by <see cref="SnoozeTime"/>; returns when it comes back.</summary>
    public static DateTimeOffset Snooze(ChecklistItem item, INotifier notifier, DateTimeOffset now)
    {
        var at = now + SnoozeTime;
        notifier.Schedule(For(item, $"Snoozed until {at.ToLocalTime():HH:mm}"), at);
        return at;
    }

    /// <summary><paramref name="time"/> on <paramref name="now"/>'s day, in its offset.</summary>
    public static DateTimeOffset Today(TimeOnly time, DateTimeOffset now) =>
        new(DateOnly.FromDateTime(now.DateTime), time, now.Offset);
}
