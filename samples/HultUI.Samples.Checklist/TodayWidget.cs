using HultUI;
using HultUI.Core.Platform;
using HultUI.Core.Widgets;

namespace ChecklistSample;

/// <summary>
/// The "Today" home-screen widget (docs/design/WIDGETS.md): the items with their ticks, and a tap
/// that opens the app. Two sizes. A tick on a check box changes the list, with the app open or
/// closed: <see cref="Widgets.Pressed"/> takes it in the app, <see cref="OnAction"/> without it.
/// </summary>
public sealed class TodayWidget : WidgetContent
{
    /// <summary>A check box's action; its argument is the item's id.</summary>
    public const string ToggleAction = "toggle";

    /// <summary>The tap that opens the app.</summary>
    public const string OpenAction = "open";

    // Heights measured on One UI (WIDGETS.md §13.4), whose text is a little taller than the Pixel
    // launcher's: a tree must fit its size, or the launcher cuts off its bottom.
    private const float RootPadding = 24, TitleRow = 22, BodyRow = 19, CheckRow = 40;

    /// <summary>The header and one line: what's next.</summary>
    public static readonly WidgetSize Small = new(110, RootPadding + TitleRow + BodyRow);

    /// <summary>The header and three items, or two and a "+N more" line. One UI's 2 × 2 is 194 dp tall,
    /// so this one shows there.</summary>
    public static readonly WidgetSize Large = new(110, 190);

    /// <summary>The longest label a check box shows: longer ones end in "…", so a row stays one line
    /// tall.</summary>
    public const int MaxLabel = 24;

    /// <inheritdoc/>
    public override IReadOnlyList<WidgetSize> Sizes => [Small, Large];

    /// <inheritdoc/>
    public override WidgetNode Build(WidgetSize size) => Build(size, ChecklistStore.Default.Load());

    /// <summary>The tree for a size and a list: what <see cref="Build(WidgetSize)"/> shows, for tests.</summary>
    public static WidgetNode Build(WidgetSize size, IReadOnlyList<ChecklistItem> items)
    {
        int done = items.Count(i => i.Done);
        var parts = new List<WidgetNode>
        {
            Widget.Row(
                Widget.Text("Today").Style(WidgetTextStyle.Title),
                Widget.Spacer(),
                Widget.Text($"{done}/{items.Count}").Style(WidgetTextStyle.Caption).Color(WidgetColor.Accent)),
        };
        if (items.Count == 0)
            parts.Add(Widget.Text("Nothing on the list").Color(WidgetColor.Muted));
        else if (size.Height < Large.Height)
        {
            var next = ByTime(items).FirstOrDefault(i => !i.Done);
            parts.Add(Widget.Text(next is null ? "All done" : $"Next: {next.Label}").Color(WidgetColor.Muted));
        }
        else
        {
            float room = size.Height - RootPadding - TitleRow;
            int fits = (int)(room / CheckRow);
            bool overflow = items.Count > fits;
            // With more items than rows, the ones still to do come first, and a line counts the rest.
            int shown = overflow ? Math.Max(0, (int)((room - BodyRow) / CheckRow)) : items.Count;
            var ordered = overflow ? ByTime(items).OrderBy(i => i.Done).ToList() : ByTime(items).ToList();
            foreach (var item in ordered.Take(shown))
                parts.Add(Widget.Check(Short(item.Label), item.Done, WidgetAction.Background(ToggleAction, item.Id)));
            if (overflow)
                parts.Add(Widget.Text($"+{items.Count - shown} more").Style(WidgetTextStyle.Caption).Color(WidgetColor.Muted));
        }
        return Widget.Column(parts).OnTap(WidgetAction.Open(OpenAction, "today"));
    }

    /// <summary>A press with no HultUI app listening (Android, the app closed): the same change the app
    /// makes, through <see cref="ChecklistActions"/>. HultUI updates the widget afterwards.</summary>
    public override Task OnAction(WidgetPress press)
    {
        Handle(press, Notifications.Default);
        return Task.CompletedTask;
    }

    /// <summary>What <see cref="OnAction"/> does, with a notifier and a clock: for tests. It leaves the
    /// widget alone, since HultUI updates it once <see cref="OnAction"/> ends.</summary>
    public static void Handle(WidgetPress press, INotifier notifier, Func<DateTimeOffset>? now = null) =>
        new ChecklistActions(ChecklistStore.Default, notifier, now, updateWidget: false).Handle(press, "the widget, app closed");

    /// <summary>Timed items by time, then the rest in list order.</summary>
    private static IEnumerable<ChecklistItem> ByTime(IEnumerable<ChecklistItem> items) =>
        items.OrderBy(i => i.Time is null).ThenBy(i => i.Time ?? default);

    private static string Short(string label) => label.Length <= MaxLabel ? label : label[..(MaxLabel - 1)].TrimEnd() + "…";
}
