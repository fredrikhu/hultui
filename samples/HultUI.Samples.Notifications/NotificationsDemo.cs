using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Layout;
using HultUI.Core.Platform;
using HultUI.Core.Primitives;
using HultUI.Core.Styling;

namespace HultUI.Samples.Notifications;

using Text = HultUI.Core.Builders.Text;

/// <summary>
/// Every call of <see cref="INotifier"/>, one button each (docs/design/NOTIFICATIONS.md §7), and
/// notifications with buttons of their own (docs/design/NOTIFICATION-BUTTONS.md). Program.cs runs it
/// on the desktop; spikes/AndroidHello runs it on Android with <c>-e sample notifications</c>.
/// </summary>
public static class NotificationsDemo
{
    /// <summary>Who the sample is to the system: what Program.cs and AndroidHello configure.</summary>
    public static NotificationSetup Setup => new()
    {
        AppId = "org.hultui.samples.Notifications",
        DisplayName = "HultUI notifications",
        IconPath = Path.Combine(AppContext.BaseDirectory, "bell.png"),
        AccentColor = Color.FromHex("#2F6FEB"),
        ChannelName = "Sample reminders",
    };

    /// <summary>The snooze a button gives: short, so a check sees it come back.</summary>
    public static readonly TimeSpan SnoozeTime = TimeSpan.FromSeconds(10);

    /// <summary>A reminder with three buttons: Done and Snooze run without opening the app; Open opens it.</summary>
    public static SystemNotification WithButtons(string tag, string title, string body) => new(tag, title, body)
    {
        Buttons =
        [
            new("done", "Done"),
            new("snooze", $"Snooze {SnoozeTime.TotalSeconds:0} s"),
            new("open", "Open") { OpensApp = true },
        ],
    };

    /// <summary>A reminder whose one button asks for the unlock first on a locked phone (Android 12
    /// and later).</summary>
    public static SystemNotification WithLockedButton(string tag, string title, string body) => new(tag, title, body)
    {
        Buttons = [new("done", "Done") { NeedsUnlock = true }],
    };

    /// <summary>
    /// What a press does, where the app runs (<see cref="INotifier.ButtonPressed"/>) and, on Android,
    /// where it doesn't (spikes/AndroidHello's <c>ButtonPressedWhileClosed</c>): one shared piece, as
    /// an app keeps it. Snooze shows the reminder again after <see cref="SnoozeTime"/>; Done and Open
    /// only say so.
    /// </summary>
    public static void HandlePress(NotificationButtonPress press, INotifier notifier, Action<string> log)
    {
        log($"pressed {press.Tag} {press.ButtonId}");
        if (press.ButtonId != "snooze") return;
        var at = DateTimeOffset.Now + SnoozeTime;
        notifier.Schedule(WithButtons(press.Tag, "Snoozed", $"Tag {press.Tag}, back at {at:HH:mm:ss}"), at);
        log($"schedule {press.Tag} at {at:O}");
    }

    /// <summary>The sample's page. Clicks on its notifications and presses on their buttons are listed
    /// on it.</summary>
    /// <param name="notifier">The notifier: <c>Notifications.Default</c>.</param>
    /// <param name="onClick">Told about each click as well: Program.cs writes them to a file, so a
    /// script can see a click that started the app.</param>
    /// <param name="onPress">Told about each press as well, before <see cref="HandlePress"/> runs.</param>
    public static Element Mount(INotifier notifier, Action<string>? onClick = null, Action<NotificationButtonPress>? onPress = null)
    {
        var status = Text.New("").FontSize(13f);
        var log = Text.New("No clicks yet. Click a notification, or one of its buttons, and it is listed here.").FontSize(12.5f)
            .FontFamily("monospace");
        var clicks = new List<string>();
        int shown = 0;

        void Report(string what) => status.Content = $"{DateTime.Now:HH:mm:ss}  {what}";

        string Facts() =>
            $"Supported: {notifier.IsSupported}    Scheduling: {notifier.Scheduling}    " +
            $"Permission: {notifier.Permission}";
        var facts = Text.New(Facts()).FontSize(12.5f).FontFamily("monospace");

        notifier.Activated += tag =>
        {
            onClick?.Invoke(tag);
            clicks.Insert(0, $"{DateTime.Now:HH:mm:ss}  clicked \"{tag}\"");
            log.Content = string.Join('\n', clicks.Take(12));
            Report($"Activated(\"{tag}\")");
        };

        notifier.ButtonPressed += press =>
        {
            onPress?.Invoke(press);
            HandlePress(press, notifier, line => clicks.Insert(0, $"{DateTime.Now:HH:mm:ss}  {line}"));
            log.Content = string.Join('\n', clicks.Take(12));
            Report($"ButtonPressed(\"{press.Tag}\", \"{press.ButtonId}\")");
        };

        void Schedule(TimeSpan after, string what)
        {
            var at = DateTimeOffset.Now + after;
            notifier.Schedule(new("later", "Scheduled", $"{what}, due {at:HH:mm:ss}"), at);
            Report($"Schedule(\"later\", {at:HH:mm:ss}): {What(notifier.Scheduling)}");
        }

        return ScrollView.New().FlexGrow(1).Children(
            Flex.Column(gap: 16).Padding(24).Children(
                Flex.Column(gap: 6).Children(
                    Text.New("System notifications").FontSize(21f).FontWeight(FontWeight.Bold),
                    Text.New("Each button is one call of INotifier. A tag names a notification: showing or " +
                             "scheduling the same tag replaces it, and Cancel takes it down wherever it is.")
                        .FontSize(13f).MaxWidth(Dimension.Px(640)),
                    facts),

                Flex.Row(gap: 8).FlexWrap(FlexWrap.Wrap).Children(
                    Button.New("Ask for permission").OnClick(async _ =>
                    {
                        var answer = await notifier.RequestPermissionAsync();
                        facts.Content = Facts();
                        Report($"RequestPermissionAsync() → {answer}");
                    }),
                    Button.New("Show now").OnClick(_ =>
                    {
                        shown++;
                        notifier.Show(new("now", "Shown now", $"Number {shown}. Show again and it replaces this one."));
                        Report($"Show(\"now\"), number {shown}");
                    }),
                    Button.New("Show another").OnClick(_ =>
                    {
                        string tag = $"other-{Guid.NewGuid():N}"[..14];
                        notifier.Show(new(tag, "Another one", $"Tag {tag}: a tag of its own, so it stays beside the others."));
                        Report($"Show(\"{tag}\")");
                    })),

                Flex.Row(gap: 8).FlexWrap(FlexWrap.Wrap).Children(
                    Button.New("Show with buttons").OnClick(_ =>
                    {
                        notifier.Show(WithButtons("buttons", "With buttons", "Tag buttons: Done and Snooze leave the app where it is; Open brings it forward."));
                        Report("Show(\"buttons\") with Done, Snooze and Open");
                    }),
                    Button.New("Schedule with buttons in 10 seconds").OnClick(_ =>
                    {
                        var at = DateTimeOffset.Now.AddSeconds(10);
                        notifier.Schedule(WithButtons("buttons-later", "Scheduled, with buttons", $"Tag buttons-later, due {at:HH:mm:ss}"), at);
                        Report($"Schedule(\"buttons-later\", {at:HH:mm:ss}) with Done, Snooze and Open");
                    }),
                    Button.New("Show with a locked button").OnClick(_ =>
                    {
                        notifier.Show(WithLockedButton("locked", "A locked button", "Tag locked: on a locked phone, Done asks for the unlock first."));
                        Report("Show(\"locked\") with Done, which needs the unlock");
                    })),

                Flex.Row(gap: 8).FlexWrap(FlexWrap.Wrap).Children(
                    Button.New("Schedule in 10 seconds").OnClick(_ => Schedule(TimeSpan.FromSeconds(10), "Ten seconds")),
                    Button.New("Schedule in 1 minute").OnClick(_ => Schedule(TimeSpan.FromMinutes(1), "One minute: close the app to see it come anyway")),
                    Button.New("Schedule 30 seconds ago").OnClick(_ =>
                    {
                        notifier.Schedule(new("late", "Already due", "A time that has passed shows at once."),
                            DateTimeOffset.Now.AddSeconds(-30));
                        Report("Schedule(\"late\", 30 seconds ago): shown at once");
                    })),

                Flex.Row(gap: 8).FlexWrap(FlexWrap.Wrap).Children(
                    Button.New("Cancel \"now\"").OnClick(_ =>
                    {
                        notifier.Cancel("now");
                        Report("Cancel(\"now\")");
                    }),
                    Button.New("Cancel \"later\"").OnClick(_ =>
                    {
                        notifier.Cancel("later");
                        Report("Cancel(\"later\"): the scheduled one will not come");
                    }),
                    Button.New("Cancel all").OnClick(_ =>
                    {
                        notifier.CancelAll();
                        Report("CancelAll()");
                    })),

                status,

                Flex.Column(gap: 6).Children(
                    Text.New("Clicks and presses").FontSize(14f).FontWeight(FontWeight.SemiBold),
                    Box.New().Padding(12).CornerRadius(6f).Background(Theme.Light.SurfaceVariant).Children(log))));
    }

    /// <summary>
    /// The calls as words, for scripted checks that don't touch the window: <c>show TAG</c>,
    /// <c>schedule TAG SECONDS</c>, <c>show-buttons TAG</c> and <c>schedule-buttons TAG SECONDS</c>
    /// (<see cref="WithButtons"/>), <c>show-locked TAG</c> (<see cref="WithLockedButton"/>),
    /// <c>cancel TAG</c>, <c>cancel-all</c>, <c>facts</c>. Program.cs takes them after <c>--run</c>;
    /// AndroidHello after <c>-e run</c>.
    /// </summary>
    /// <returns>False, with a line on <paramref name="log"/>, for words it doesn't know.</returns>
    public static bool Run(IReadOnlyList<string> words, INotifier notifier, Action<string> log)
    {
        for (int i = 0; i < words.Count; i++)
        {
            switch (words[i])
            {
                case "show" when i + 1 < words.Count:
                    string tag = words[++i];
                    notifier.Show(new(tag, "Shown from a script", $"Tag {tag}, at {DateTime.Now:HH:mm:ss}"));
                    log($"show {tag}");
                    break;
                case "schedule" when i + 2 < words.Count && double.TryParse(words[i + 2],
                        System.Globalization.CultureInfo.InvariantCulture, out double seconds):
                    tag = words[++i];
                    i++;
                    var at = DateTimeOffset.Now.AddSeconds(seconds);
                    notifier.Schedule(new(tag, "Scheduled from a script", $"Tag {tag}, due {at:HH:mm:ss}"), at);
                    log($"schedule {tag} at {at:O}");
                    break;
                case "show-buttons" when i + 1 < words.Count:
                    tag = words[++i];
                    notifier.Show(WithButtons(tag, "Shown from a script", $"Tag {tag}, at {DateTime.Now:HH:mm:ss}"));
                    log($"show-buttons {tag}");
                    break;
                case "show-locked" when i + 1 < words.Count:
                    tag = words[++i];
                    notifier.Show(WithLockedButton(tag, "Shown from a script", $"Tag {tag}, at {DateTime.Now:HH:mm:ss}"));
                    log($"show-locked {tag}");
                    break;
                case "schedule-buttons" when i + 2 < words.Count && double.TryParse(words[i + 2],
                        System.Globalization.CultureInfo.InvariantCulture, out double after):
                    tag = words[++i];
                    i++;
                    var due = DateTimeOffset.Now.AddSeconds(after);
                    notifier.Schedule(WithButtons(tag, "Scheduled from a script", $"Tag {tag}, due {due:HH:mm:ss}"), due);
                    log($"schedule-buttons {tag} at {due:O}");
                    break;
                case "cancel" when i + 1 < words.Count:
                    notifier.Cancel(words[++i]);
                    log($"cancel {words[i]}");
                    break;
                case "cancel-all":
                    notifier.CancelAll();
                    log("cancel-all");
                    break;
                case "facts":
                    log($"supported={notifier.IsSupported} scheduling={notifier.Scheduling} permission={notifier.Permission}");
                    break;
                default:
                    log($"not a call: {string.Join(' ', words.Skip(i))}");
                    return false;
            }
        }
        return true;
    }

    private static string What(ScheduleSupport support) => support switch
    {
        ScheduleSupport.WhenClosed => "comes on time, even with the app closed",
        ScheduleSupport.WhenClosedApproximate => "comes with the app closed, within some minutes of its time",
        ScheduleSupport.WhileRunning => "comes on time while the app runs; not if it is closed",
        _ => "this platform cannot schedule",
    };
}
