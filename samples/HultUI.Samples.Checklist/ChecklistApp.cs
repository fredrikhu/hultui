using System.Globalization;
using HultUI;
using HultUI.Core.Builders;
using HultUI.Core.Components;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Platform;
using HultUI.Core.Primitives;
using HultUI.Core.Reactivity;
using HultUI.Core.Styling;
using HultUI.Core.Widgets;

namespace ChecklistSample;

/// <summary>
/// The app's screen: the list with its ticks, a row to add an item with an optional time, and the
/// reminders' and the widget's buttons. It reads the list from the file each time something changes
/// (<see cref="Refresh"/>), so a change made while it was closed shows when it opens.
/// </summary>
/// <remarks>
/// <see cref="Listen"/> connects it to everything that reaches the running app: a reminder's buttons
/// and its body, the widget's check boxes and its tap. Each is held until the app subscribes, so a
/// press or tap that started the app arrives too.
/// </remarks>
public sealed class ChecklistApp : Component
{
    private static readonly Color Accent = Color.FromHex("#0F766E");

    private readonly ChecklistActions _actions;
    private readonly bool _canPin;
    private readonly Signal<IReadOnlyList<ChecklistItem>> _items;
    private readonly Signal<string> _status = new("");
    private readonly Signal<string?> _shown = new(null);
    private string _newText = "";
    private string _newTime = "";

    /// <param name="actions">What changes the list.</param>
    /// <param name="canPin">Whether to offer "Add the widget to the home screen": Android only.</param>
    public ChecklistApp(ChecklistActions actions, bool canPin)
    {
        _actions = actions ?? throw new ArgumentNullException(nameof(actions));
        _canPin = canPin;
        _items = new Signal<IReadOnlyList<ChecklistItem>>(actions.Items);
    }

    /// <summary>The line at the bottom: the last thing that happened.</summary>
    public string Status => _status.Value;

    /// <summary>The item a reminder or the widget opened the app for, shown at the top; null for none.</summary>
    public string? ShownItem => _shown.Value;

    /// <summary>Reads the list from the file again.</summary>
    public void Refresh() => _items.Value = _actions.Items;

    /// <summary>
    /// Connects the screen to the presses and taps that reach the running app, and to the list's
    /// changes. Dispose to disconnect. Call it on the UI thread, with the app's window made.
    /// </summary>
    public IDisposable Listen()
    {
        var notifier = _actions.Notifier;
        void OnChanged(string line)
        {
            Refresh();
            _status.Value = Capital(line);
        }
        void OnButton(NotificationButtonPress press)
        {
            _actions.Handle(press, "the reminder, app open");
            if (press.ButtonId == Reminders.OpenButton) Show(Reminders.ItemId(press.Tag), "the reminder's Open");
        }
        void OnActivated(string tag) => Show(Reminders.ItemId(tag), "the reminder");
        void OnWidgetPressed(WidgetPress press) => _actions.Handle(press, "the widget, app open");
        void OnWidgetOpened(WidgetPress press) => Show(null, "the widget");

        _actions.Changed += OnChanged;
        notifier.ButtonPressed += OnButton;
        notifier.Activated += OnActivated;
        Widgets.Pressed += OnWidgetPressed;
        Widgets.Opened += OnWidgetOpened;
        ChecklistLog.Write($"app: listening, {_items.Value.Count(i => i.Done)} of {_items.Value.Count} done");
        return new Unsubscribe(() =>
        {
            _actions.Changed -= OnChanged;
            notifier.ButtonPressed -= OnButton;
            notifier.Activated -= OnActivated;
            Widgets.Pressed -= OnWidgetPressed;
            Widgets.Opened -= OnWidgetOpened;
        });
    }

    /// <summary>Shows what opened the app, and the item it was for.</summary>
    /// <param name="itemId">The item, or null for none (the widget's tap).</param>
    /// <param name="from">What opened it, for the status line.</param>
    public void Show(string? itemId, string from)
    {
        Refresh();
        var item = itemId is null ? null : _actions.Find(itemId);
        _shown.Value = item?.Id;
        _status.Value = item is null ? $"Opened from {from}" : $"Opened from {from}: {item.Text}";
        ChecklistLog.Write($"app: opened from {from}{(item is null ? "" : $", item {item.Id} ({item.Text})")}");
    }

    public override Element Build()
    {
        var items = _items.Value;
        int done = items.Count(i => i.Done);
        string? shown = _shown.Value;

        return Flex.Column(gap: 0).Children(
            // The header.
            Box.New().Padding(new Thickness(20, 20, 12, 20)).Background(Accent).TextColor(Color.White).FlexShrink(0)
                .Children(
                    Flex.Column(gap: 4).Children(
                        Text.New("Checklist").FontSize(24f).FontWeight(FontWeight.Bold),
                        Text.New($"{done} of {items.Count} done").FontSize(14f).AutomationId("checklist-count"))),

            // What opened the app, when a reminder or the widget did.
            shown is not null && items.FirstOrDefault(i => i.Id == shown) is { } item
                ? Box.New().Padding(new Thickness(10, 20, 10, 20)).Background(Color.FromHex("#CCFBF1")).FlexShrink(0)
                    .Children(Text.New($"From your reminder: {item.Label}").FontSize(14f).AutomationId("checklist-shown"))
                : Box.New(),

            // The row that adds an item. It wraps, and so do the items: a phone at a font size of 200 %
            // is about 200 wide.
            Flex.Row(gap: 8).Padding(12).FlexShrink(0).AlignItems(AlignItems.Center).FlexWrap(FlexWrap.Wrap).Children(
                TextInput.New(_newText)
                    .PlaceholderText("New item")
                    .OnTextChanged(text => _newText = text)
                    .OnKeyDown(e => { if (e.Key == KeyCode.Enter) AddItem(); })
                    .FlexGrow(1).FlexBasis(140).Height(36).AutomationId("checklist-new-text"),
                TextInput.New(_newTime)
                    .PlaceholderText("09:30")
                    .OnTextChanged(text => _newTime = text)
                    .OnKeyDown(e => { if (e.Key == KeyCode.Enter) AddItem(); })
                    .Width(72).Height(36).AutomationId("checklist-new-time"),
                Button.New("Add").OnClick(_ => AddItem())),

            // The list.
            ScrollView.New().FlexGrow(1).Children(Rows(items, shown)),

            // The status line and the buttons for the reminders and the widget.
            Flex.Column(gap: 8).Padding(12).FlexShrink(0).Background(Color.FromHex("#F1F5F9")).Children(
                Text.New(_status.Value.Length == 0 ? Reminding() : _status.Value)
                    .FontSize(13f).TextColor(Color.FromHex("#475569")).AutomationId("checklist-status"),
                Flex.Row(gap: 8).Children(Buttons())));
    }

    private Element[] Rows(IReadOnlyList<ChecklistItem> items, string? shown)
    {
        if (items.Count == 0)
            return [Box.New().Padding(20).Children(Text.New("Nothing on the list. Add an item above.").TextColor(Color.FromHex("#64748B")))];
        var rows = new Element[items.Count];
        for (int i = 0; i < items.Count; i++)
        {
            var item = items[i];
            var row = Flex.Row(gap: 12).Padding(new Thickness(8, 16, 8, 12)).AlignItems(AlignItems.Center).FlexWrap(FlexWrap.Wrap)
                .Background(item.Id == shown ? Color.FromHex("#F0FDFA") : Color.Transparent);
            row.Key = $"item-{item.Id}";
            rows[i] = row.Children(
                Checkbox.New(item.Done, item.Text)
                    .OnCheckedChanged(isDone => _actions.SetDone(item.Id, isDone, "the app"))
                    .FlexGrow(1).FlexBasis(80).AutomationId($"checklist-item-{item.Id}"),
                Text.New(item.Time is { } t ? t.ToString("HH:mm", CultureInfo.InvariantCulture) : "")
                    .FontSize(13f).TextColor(Color.FromHex("#64748B")),
                // The two together, so that neither is on a line of its own.
                Flex.Row(gap: 4).AlignItems(AlignItems.Center).Children(
                    Button.New("Remind", ButtonVariant.Ghost).OnClick(_ => _actions.Remind(item.Id))
                        .AccessibleName($"Remind me now: {item.Text}"),
                    Button.New("×", ButtonVariant.Ghost).OnClick(_ => _actions.Remove(item.Id))
                        .AccessibleName($"Remove {item.Text}")));
        }
        return rows;
    }

    private Element[] Buttons()
    {
        var buttons = new List<Element>();
        if (_actions.Notifier.Permission != NotificationPermission.Allowed)
            buttons.Add(Button.New("Allow reminders", ButtonVariant.Secondary).OnClick(e => { _ = AskForReminders(); }));
        if (_canPin)
            buttons.Add(Button.New("Add the widget", ButtonVariant.Secondary).OnClick(_ =>
            {
                bool asked = Widgets.RequestPin<TodayWidget>();
                _status.Value = asked ? "Asked the launcher to add the widget" : "This launcher can't add widgets from an app: add it from the widget list";
                ChecklistLog.Write($"app: RequestPin {asked}");
            }));
        return [.. buttons];
    }

    private async Task AskForReminders()
    {
        var answer = await _actions.Notifier.RequestPermissionAsync();
        _status.Value = $"Reminders: {answer}";
        if (answer == NotificationPermission.Allowed) _actions.Replan();
    }

    private void AddItem()
    {
        var text = ChecklistStore.OneLine(_newText);
        if (text.Length == 0)
        {
            _status.Value = "Write what the item is first";
            return;
        }
        TimeOnly? time = null;
        if (_newTime.Trim().Length > 0)
        {
            if (!TimeOnly.TryParseExact(_newTime.Trim(), ["H:mm", "HH:mm", "H.mm", "HH.mm"], CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out var t))
            {
                _status.Value = "Write the time as 09:30, or leave it empty";
                return;
            }
            time = t;
        }
        _newText = "";
        _newTime = "";
        _actions.Add(text, time);
    }

    /// <summary>What the reminders can do here, for the status line before anything has happened.</summary>
    private string Reminding()
    {
        var notifier = _actions.Notifier;
        if (!notifier.IsSupported) return "No reminders on this system";
        return notifier.Scheduling switch
        {
            ScheduleSupport.WhenClosed => "Reminders come at their time, with the app open or closed",
            ScheduleSupport.WhenClosedApproximate => "Reminders come near their time: exact alarms aren't allowed",
            ScheduleSupport.WhileRunning => "Reminders come at their time while the app is open",
            _ => "No reminders on this system",
        };
    }

    private static string Capital(string line) => line.Length == 0 ? line : char.ToUpperInvariant(line[0]) + line[1..];

    private sealed class Unsubscribe(Action action) : IDisposable
    {
        private Action? _action = action;
        public void Dispose() => Interlocked.Exchange(ref _action, null)?.Invoke();
    }
}
