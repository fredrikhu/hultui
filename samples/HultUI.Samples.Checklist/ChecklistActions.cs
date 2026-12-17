using HultUI;
using HultUI.Core.Platform;
using HultUI.Core.Widgets;

namespace ChecklistSample;

/// <summary>
/// Everything that changes the list, in one place, wherever it runs:
/// <list type="bullet">
/// <item>the app's own screen</item>
/// <item>a press on a reminder's button or on the widget with the app running
/// (<see cref="INotifier.ButtonPressed"/>, <see cref="Widgets.Pressed"/>)</item>
/// <item>the same presses with the app closed, on Android: the notification hook and
/// <see cref="TodayWidget.OnAction"/></item>
/// </list>
/// Each change writes the file, brings the item's reminder up to date, and updates the widget (except
/// in <see cref="TodayWidget.OnAction"/>, which HultUI follows with an update of its own).
/// </summary>
public sealed class ChecklistActions
{
    private readonly Func<DateTimeOffset> _now;
    private readonly bool _updateWidget;

    /// <param name="store">The list.</param>
    /// <param name="notifier">The reminders' notifier: <c>Notifications.Default</c>, or a test's.</param>
    /// <param name="now">The clock. Null: the system's.</param>
    /// <param name="updateWidget">Whether a change updates the widget. False in
    /// <see cref="TodayWidget.OnAction"/>: HultUI updates the widget once it ends, so an update here
    /// would be a second one.</param>
    public ChecklistActions(ChecklistStore store, INotifier notifier, Func<DateTimeOffset>? now = null, bool updateWidget = true)
    {
        Store = store ?? throw new ArgumentNullException(nameof(store));
        Notifier = notifier ?? throw new ArgumentNullException(nameof(notifier));
        _now = now ?? (() => DateTimeOffset.Now);
        _updateWidget = updateWidget;
    }

    /// <summary>The list.</summary>
    public ChecklistStore Store { get; }

    /// <summary>The reminders' notifier.</summary>
    public INotifier Notifier { get; }

    /// <summary>After each change, with a line saying what changed: the app refreshes its screen.
    /// Raised on the thread that made the change.</summary>
    public event Action<string>? Changed;

    /// <summary>The list as the file has it now.</summary>
    public IReadOnlyList<ChecklistItem> Items => Store.Load();

    /// <summary>The item with this id, or null.</summary>
    public ChecklistItem? Find(string id) => Items.FirstOrDefault(i => i.Id == id);

    /// <summary>Ticks or unticks an item. Returns false for an id that isn't on the list.</summary>
    /// <param name="id">The item.</param>
    /// <param name="done">Ticked or not.</param>
    /// <param name="from">Where the change came from, for the log: "the app", "the widget"…</param>
    public bool SetDone(string id, bool done, string from)
    {
        ChecklistItem? changed = null;
        Store.Change(items =>
        {
            int i = items.FindIndex(x => x.Id == id);
            if (i < 0) return false;
            changed = items[i] with { Done = done };
            if (items[i] == changed) return false;
            items[i] = changed;
            return true;
        });
        if (changed is null) return Missing(id, from);
        Reminders.Plan(changed, Notifier, _now());
        Report($"{(done ? "done" : "not done")}: {changed.Text} (from {from})");
        return true;
    }

    /// <summary>Sets an item to <paramref name="isChecked"/>, or turns it over when that's null (a press
    /// that doesn't say: Android 10 and 11's drawn check box says, as do 12's).</summary>
    public bool Toggle(string id, bool? isChecked, string from) =>
        isChecked is { } done ? SetDone(id, done, from)
        : Find(id) is { } item ? SetDone(id, !item.Done, from)
        : Missing(id, from);

    /// <summary>Adds an item at the end, and schedules its reminder if it has a time to come today.</summary>
    /// <exception cref="ArgumentException">The text is empty once trimmed to one line.</exception>
    public ChecklistItem Add(string text, TimeOnly? time)
    {
        var line = ChecklistStore.OneLine(text ?? "");
        if (line.Length == 0) throw new ArgumentException("An item needs some text.", nameof(text));
        ChecklistItem? added = null;
        Store.Change(items =>
        {
            added = new ChecklistItem(ChecklistStore.NextId(items), line, time, false);
            items.Add(added);
            return true;
        });
        Reminders.Plan(added!, Notifier, _now());
        Report($"added: {added!.Label}");
        return added;
    }

    /// <summary>Takes an item off the list, and its reminder with it.</summary>
    public bool Remove(string id)
    {
        ChecklistItem? removed = null;
        Store.Change(items =>
        {
            int i = items.FindIndex(x => x.Id == id);
            if (i < 0) return false;
            removed = items[i];
            items.RemoveAt(i);
            return true;
        });
        if (removed is null) return Missing(id, "the app");
        Notifier.Cancel(Reminders.Tag(id));
        Report($"removed: {removed.Text}");
        return true;
    }

    /// <summary>Puts an item's reminder off by <see cref="Reminders.SnoozeTime"/>.</summary>
    public bool Snooze(string id, string from)
    {
        if (Find(id) is not { } item) return Missing(id, from);
        var at = Reminders.Snooze(item, Notifier, _now());
        // No change to the list, so the widget stays as it is.
        Report($"snoozed: {item.Text} until {at.ToLocalTime():HH:mm} (from {from})", updateWidget: false);
        return true;
    }

    /// <summary>Shows an item's reminder now, or after <paramref name="after"/>: for trying the
    /// reminders without waiting for an item's time, and for the device checks.</summary>
    public bool Remind(string id, TimeSpan? after = null)
    {
        if (Find(id) is not { } item) return Missing(id, "the app");
        if (after is { } wait && wait > TimeSpan.Zero) Notifier.Schedule(Reminders.For(item), _now() + wait);
        else Notifier.Show(Reminders.For(item));
        Report($"reminder for {item.Text} {(after is { } w && w > TimeSpan.Zero ? $"in {w.TotalSeconds:0} s" : "now")}", updateWidget: false);
        return true;
    }

    /// <summary>Brings every item's reminder up to date (<see cref="Reminders.Plan"/>): at startup, after
    /// a change made elsewhere, and after a reset.</summary>
    public void Replan()
    {
        var now = _now();
        foreach (var item in Items) Reminders.Plan(item, Notifier, now);
    }

    /// <summary>Starts again from <see cref="ChecklistStore.Seed"/>: every reminder cancelled, the list
    /// replaced, the reminders planned again. For the device checks.</summary>
    public void Reset(IEnumerable<ChecklistItem>? items = null)
    {
        Notifier.CancelAll();
        Store.Save(items ?? ChecklistStore.Seed);
        Replan();
        Report("reset");
    }

    /// <summary>A press on a reminder's button: Done ticks the item, Snooze puts it off, Open does
    /// nothing here (the app, which it opens, shows the item).</summary>
    public void Handle(NotificationButtonPress press, string from)
    {
        ArgumentNullException.ThrowIfNull(press);
        if (Reminders.ItemId(press.Tag) is not { } id)
        {
            ChecklistLog.Write($"a press on \"{press.Tag}\", which isn't a reminder of this app's");
            return;
        }
        switch (press.ButtonId)
        {
            case Reminders.DoneButton: SetDone(id, true, from); break;
            case Reminders.SnoozeButton: Snooze(id, from); break;
            case Reminders.OpenButton: ChecklistLog.Write($"open: item {id} (from {from})"); break;
            default: ChecklistLog.Write($"a press on an unknown button \"{press.ButtonId}\" of {press.Tag}"); break;
        }
    }

    /// <summary>A press on the widget: a check box turns its item over.</summary>
    public void Handle(WidgetPress press, string from)
    {
        ArgumentNullException.ThrowIfNull(press);
        if (press.Name == TodayWidget.ToggleAction && press.Argument is { } id) Toggle(id, press.Checked, from);
        else ChecklistLog.Write($"a widget press \"{press.Name}\" this app doesn't know");
    }

    private bool Missing(string id, string from)
    {
        ChecklistLog.Write($"no item {id} on the list (from {from})");
        return false;
    }

    private void Report(string line, bool updateWidget = true)
    {
        ChecklistLog.Write(line);
        if (updateWidget && _updateWidget) Widgets.Update<TodayWidget>();
        Changed?.Invoke(line);
    }
}

/// <summary>The app's log: a line for each change and each press, which the device checks read
/// (logcat tag <c>Checklist</c> on Android; standard output and a file on the desktop).</summary>
public static class ChecklistLog
{
    /// <summary>Where lines go. Null: nowhere.</summary>
    public static Action<string>? Sink { get; set; }

    /// <summary>Writes a line.</summary>
    public static void Write(string line) => Sink?.Invoke(line);
}
