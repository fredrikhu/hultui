using HultUI.Core.Accessibility;
using HultUI.Core.Platform;
using HultUI.Core.Widgets;
using HultUI.Headless;
using Xunit;

namespace ChecklistSample.Tests;

/// <summary>
/// The checklist app headless (plan 21 §4.2): the list's file, the reminders, the presses that change
/// the list wherever they run, the widget's trees, and the running app taking presses from a reminder
/// and the widget. One collection, run in turn: <see cref="ChecklistStore.Default"/>, HultUI's
/// <c>Widgets</c> and its reactive runtime are each one per process.
/// </summary>
[Collection("Checklist")]
public sealed class ChecklistTests : IDisposable
{
    // A Tuesday at 10:00, so the seed's 12:30 and 21:00 are still to come and 09:00 has passed.
    private static readonly DateTimeOffset Now = new(2026, 12, 15, 10, 0, 0, TimeSpan.FromHours(1));

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "hultui-checklist-tests", Guid.NewGuid().ToString("N"));
    private readonly List<string> _log = [];

    public ChecklistTests()
    {
        ChecklistStore.Default = new ChecklistStore(Path.Combine(_folder, "checklist.txt"));
        ChecklistLog.Sink = _log.Add;
    }

    public void Dispose()
    {
        ChecklistLog.Sink = null;
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    private static ChecklistStore Store => ChecklistStore.Default;

    private static ChecklistActions Actions(INotifier notifier) => new(Store, notifier, () => Now);

    private static ChecklistItem Item(string id) => Store.Load().Single(i => i.Id == id);

    // ──── The file ────

    [Fact]
    public void AFirstLoad_WritesTheSeed()
    {
        Assert.False(File.Exists(Store.FilePath));
        Assert.Equal(ChecklistStore.Seed, Store.Load());
        Assert.True(File.Exists(Store.FilePath));
        Assert.Equal("2|0|12:30|Walk", File.ReadAllLines(Store.FilePath)[1]);
    }

    [Fact]
    public void TheFile_KeepsTextWithABar_AnItemWithNoTime_AndTicks()
    {
        ChecklistItem[] items = [new("4", "Call A | B", null, true), new("7", "Read", new TimeOnly(21, 5), false)];
        Store.Save(items);
        Assert.Equal(items, new ChecklistStore(Store.FilePath).Load());
        Assert.Equal("4|1|-|Call A | B", File.ReadAllLines(Store.FilePath)[0]);
    }

    [Theory]
    [InlineData("")]
    [InlineData("1|2|09:00|Walk")]       // done isn't 0 or 1
    [InlineData("1|0|9 o'clock|Walk")]   // the time doesn't read
    [InlineData("|0|-|Walk")]            // no id
    [InlineData("1|0|-")]                // no text field
    public void ALineThatDoesntRead_IsSkipped(string line) => Assert.Null(ChecklistStore.Parse(line));

    [Fact]
    public void AChange_WritesOnlyWhenItSaysItChangedSomething_AndIdsAreNeverReused()
    {
        Store.Load();
        var before = File.GetLastWriteTimeUtc(Store.FilePath);
        File.SetLastWriteTimeUtc(Store.FilePath, before.AddMinutes(-5));
        Store.Change(_ => false);
        Assert.Equal(before.AddMinutes(-5), File.GetLastWriteTimeUtc(Store.FilePath));

        Store.Change(items => { items.RemoveAt(2); return true; });
        Assert.Equal(["1", "2"], Store.Load().Select(i => i.Id));
        Assert.Equal("3", ChecklistStore.NextId(Store.Load()));
        Assert.Equal("10", ChecklistStore.NextId([new("9", "x", null, false), new("x", "y", null, false)]));
        Assert.False(File.Exists(Store.FilePath + ".new"));
    }

    // ──── Reminders ────

    [Fact]
    public void Planning_SchedulesTheItemsStillToComeToday_WithDoneSnoozeAndOpen()
    {
        using var session = HeadlessSession.Create();
        var notifier = new HeadlessNotifier(session);
        Actions(notifier).Replan();

        // 09:00 has passed: left alone. 12:30 and 21:00 are today's.
        Assert.Equal(
            [("item-2", Now.Date + new TimeSpan(12, 30, 0)), ("item-3", Now.Date + new TimeSpan(21, 0, 0))],
            notifier.Scheduled.Select(s => (s.Notification.Tag, s.At.DateTime)));
        var reminder = notifier.Scheduled[0].Notification;
        Assert.Equal(("Walk", "Due at 12:30"), (reminder.Title, reminder.Body));
        Assert.Equal(
            [("done", "Done", false), ("snooze", "Snooze 10 min", false), ("open", "Open", true)],
            reminder.Buttons.Select(b => (b.Id, b.Label, b.OpensApp)));
        Assert.Equal(["1", "2", "3"], [.. ChecklistStore.Seed.Select(i => Reminders.ItemId(Reminders.Tag(i.Id))!)]);
        Assert.Null(Reminders.ItemId("something-else"));
    }

    // ──── Presses, wherever they run ────

    [Fact]
    public void Done_OnAReminder_TicksTheItemInTheFile_CancelsItsReminder_AndUpdatesTheWidget()
    {
        using var session = HeadlessSession.Create();
        var notifier = new HeadlessNotifier(session);
        using var widgets = new HeadlessWidgets(session);

        Actions(notifier).Handle(new NotificationButtonPress("item-2", "done"), "the reminder, app closed");

        Assert.True(Item("2").Done);
        Assert.Contains("item-2", notifier.Cancelled);
        Assert.Equal([typeof(TodayWidget)], widgets.Updates);
        Assert.Contains("done: Walk (from the reminder, app closed)", _log);
    }

    [Fact]
    public void Snooze_SchedulesTheReminderTenMinutesOn_AndLeavesTheListAndTheWidget()
    {
        using var session = HeadlessSession.Create();
        var notifier = new HeadlessNotifier(session);
        using var widgets = new HeadlessWidgets(session);

        Actions(notifier).Handle(new NotificationButtonPress("item-1", "snooze"), "the reminder, app closed");

        var (snoozed, at) = Assert.Single(notifier.Scheduled);
        Assert.Equal(("item-1", Now + TimeSpan.FromMinutes(10)), (snoozed.Tag, at));
        Assert.StartsWith("Snoozed until ", snoozed.Body);
        Assert.Equal(3, snoozed.Buttons.Count);
        Assert.False(Item("1").Done);
        Assert.Empty(widgets.Updates);
    }

    [Fact]
    public void ATickOnTheWidget_SetsTheItemAsTheCheckBoxSays_AndItsReminderFollows()
    {
        using var session = HeadlessSession.Create();
        var notifier = new HeadlessNotifier(session);
        var actions = Actions(notifier);

        // Ticked: done, and its reminder cancelled.
        actions.Handle(new WidgetPress(typeof(TodayWidget), "toggle", "3", true), "the widget, app closed");
        Assert.True(Item("3").Done);
        Assert.Contains("item-3", notifier.Cancelled);

        // Unticked: not done, and its reminder scheduled again, since 21:00 is still to come.
        actions.Handle(new WidgetPress(typeof(TodayWidget), "toggle", "3", false), "the widget, app closed");
        Assert.False(Item("3").Done);
        Assert.Equal("item-3", notifier.Scheduled[^1].Notification.Tag);

        // A press that doesn't say turns it over.
        actions.Handle(new WidgetPress(typeof(TodayWidget), "toggle", "3", null), "the widget, app closed");
        Assert.True(Item("3").Done);
    }

    [Fact]
    public void ATickOnTheWidget_WithTheAppClosed_LeavesTheWidgetsUpdateToHultUI()
    {
        using var session = HeadlessSession.Create();
        var notifier = new HeadlessNotifier(session);
        using var widgets = new HeadlessWidgets(session);

        // What TodayWidget.OnAction does. HultUI updates the widget once OnAction ends, so an update
        // here too would be a second one (plan 22 §4, found on the Tab S4).
        TodayWidget.Handle(new WidgetPress(typeof(TodayWidget), "toggle", "3", true), notifier, () => Now);

        Assert.True(Item("3").Done);
        Assert.Contains("item-3", notifier.Cancelled);
        Assert.Empty(widgets.Updates);
        Assert.Contains("done: Read (from the widget, app closed)", _log);
    }

    [Fact]
    public void APressForAnItemThatIsGone_ChangesNothing_AndSaysSo()
    {
        using var session = HeadlessSession.Create();
        var notifier = new HeadlessNotifier(session);
        var actions = Actions(notifier);
        actions.Remove("2");
        Assert.Contains("item-2", notifier.Cancelled);

        actions.Handle(new NotificationButtonPress("item-2", "done"), "the reminder, app closed");
        actions.Handle(new NotificationButtonPress("someone-else", "done"), "the reminder, app closed");

        Assert.Equal(["1", "3"], Store.Load().Select(i => i.Id));
        Assert.Contains("no item 2 on the list (from the reminder, app closed)", _log);
        Assert.Contains(_log, l => l.Contains("isn't a reminder of this app's"));
    }

    [Fact]
    public void AddingATimedItem_SchedulesItsReminder_AndAnEmptyOneIsRefused()
    {
        using var session = HeadlessSession.Create();
        var notifier = new HeadlessNotifier(session);
        var actions = Actions(notifier);

        var added = actions.Add("  Stretch\n and breathe ", new TimeOnly(18, 0));

        Assert.Equal(new ChecklistItem("4", "Stretch and breathe", new TimeOnly(18, 0), false), added);
        Assert.Equal("item-4", Assert.Single(notifier.Scheduled).Notification.Tag);
        Assert.Throws<ArgumentException>(() => actions.Add(" \n ", null));
    }

    // ──── The widget ────

    [Fact]
    public void TheSmallTree_ShowsTheCount_AndWhatsNext()
    {
        var view = HeadlessWidgets.Map<TodayWidget>(TodayWidget.Small);
        Assert.Equal(["Today", "0/3", "Next: 09:00  Water the plants"], view.Texts);

        Store.Change(items => { items[0] = items[0] with { Done = true }; return true; });
        Assert.Equal(["Today", "1/3", "Next: 12:30  Walk"], HeadlessWidgets.Map<TodayWidget>(TodayWidget.Small).Texts);

        Store.Change(items => { for (int i = 0; i < items.Count; i++) items[i] = items[i] with { Done = true }; return true; });
        Assert.Contains("All done", HeadlessWidgets.Map<TodayWidget>(TodayWidget.Small).Texts);
    }

    [Theory]
    [InlineData(35)]
    [InlineData(29)]
    public void TheLargeTree_HasACheckBoxPerItem_ThatTogglesIt_AndATapThatOpensTheApp(int androidLevel)
    {
        Store.Change(items => { items[1] = items[1] with { Done = true }; return true; });

        var view = HeadlessWidgets.Map<TodayWidget>(TodayWidget.Large, androidLevel);

        var checks = view.All().Where(v => v.Layout == "hultui_widget_check").ToList();
        Assert.Equal(["Today", "1/3"], view.Texts.Take(2));
        Assert.Equal(["09:00  Water the plants", "12:30  Walk", "21:00  Read"], checks.Select(c => c.Texts.First()));
        if (androidLevel >= 31)
        {
            Assert.Contains("Checked { Value = True }", checks[1].Calls);
            Assert.Contains("CheckedChange { Action = Background(toggle, 2) }", checks[1].Calls);
        }
        else
        {
            // Android 10 and 11: a drawn box, a tap that says the new state, and the state for TalkBack.
            Assert.Contains("Box { Ticked = True }", checks[1].Calls);
            Assert.Contains("Click { Action = Background(toggle, 2), CheckedAfter = False }", checks[1].Calls);
            Assert.Contains("12:30  Walk, ticked", checks[1].Texts);
        }
        Assert.Contains(view.All(), v => v.Calls.Any(c => c.StartsWith("Click { Action = Open(open, today)", StringComparison.Ordinal)));
    }

    [Fact]
    public void WithMoreItemsThanRows_TheOnesToDoComeFirst_AndALineCountsTheRest()
    {
        Store.Save(
        [
            new("1", "Early", new TimeOnly(7, 0), true),
            new("2", "Walk", new TimeOnly(12, 30), false),
            new("3", "Read", new TimeOnly(21, 0), false),
            new("4", "Call home", null, false),
            new("5", "A very long item that would wrap onto a second line", null, false),
        ]);

        var tree = Assert.IsType<WidgetContainer>(TodayWidget.Build(TodayWidget.Large, Store.Load()));

        var labels = tree.Children.OfType<WidgetCheck>().Select(c => c.Label).ToList();
        Assert.Equal(["12:30  Walk", "21:00  Read", "Call home"], labels);
        Assert.Equal("+2 more", Assert.IsType<WidgetText>(tree.Children[^1]).Text);
        var longOne = TodayWidget.Build(new WidgetSize(110, 400), Store.Load());
        Assert.Contains(((WidgetContainer)longOne).Children.OfType<WidgetCheck>(),
            c => c.Label.Length == TodayWidget.MaxLabel && c.Label.EndsWith('…'));
    }

    [Fact]
    public void EachTreeFitsItsSize_AsTheRowHeightsMeasuredOnOneUiSayIt()
    {
        // WIDGETS.md §13.4: the root's padding, a title row, then a body line or 40 dp per check box.
        Assert.True(24 + 22 + 19 <= TodayWidget.Small.Height);
        Assert.True(24 + 22 + 3 * 40 <= TodayWidget.Large.Height);
        Assert.True(24 + 22 + 2 * 40 + 19 <= TodayWidget.Large.Height);
        Assert.True(TodayWidget.Large.Height <= 194);   // One UI's 2 × 2
    }

    // ──── The running app ────

    [Fact]
    public void TheRunningApp_TakesARemindersDone_AndTheWidgetsTick_OnTheUiThread_AndShowsThem()
    {
        using var session = HeadlessSession.Create(412, 915);
        var notifier = new HeadlessNotifier(session);
        using var widgets = new HeadlessWidgets(session);
        var actions = Actions(notifier);
        var view = new ChecklistApp(actions, canPin: true);
        session.Application.SetRoot(view.Mount());
        using var listening = view.Listen();
        session.PumpFrame();

        actions.Remind("1");
        notifier.Press("item-1", "done");
        session.PumpFrame();
        Assert.True(Item("1").Done);
        Assert.Equal("Done: Water the plants (from the reminder, app open)", view.Status);
        Assert.Contains("1 of 3 done", session.GetByTestId("checklist-count").Resolve().Name);

        widgets.Press(new WidgetPress(typeof(TodayWidget), "toggle", "2", true));
        session.PumpFrame();
        Assert.True(Item("2").Done);
        Assert.Contains("2 of 3 done", session.GetByTestId("checklist-count").Resolve().Name);
        Assert.Equal([typeof(TodayWidget), typeof(TodayWidget)], widgets.Updates);
    }

    [Fact]
    public void ATapOnAReminder_OrTheWidget_OpensTheAppOnWhatItWasFor()
    {
        using var session = HeadlessSession.Create(412, 915);
        var notifier = new HeadlessNotifier(session);
        using var widgets = new HeadlessWidgets(session);
        var actions = Actions(notifier);
        var view = new ChecklistApp(actions, canPin: true);
        session.Application.SetRoot(view.Mount());

        // Held until the app listens, as a tap that started the app is.
        actions.Remind("3");
        notifier.Click("item-3");
        session.PumpFrame();
        using var listening = view.Listen();
        session.PumpFrame();
        Assert.Equal("3", view.ShownItem);
        Assert.Contains("21:00  Read", session.GetByTestId("checklist-shown").Resolve().Name);

        widgets.Open(new WidgetPress(typeof(TodayWidget), "open", "today", null));
        session.PumpFrame();
        Assert.Null(view.ShownItem);
        Assert.Equal("Opened from the widget", view.Status);
    }

    /// <summary>A phone whose font size is 200 % leaves 206 units: Add and every row's Remove were off
    /// the screen's edge. At 130 % an item still has one line, and Remove is never on a line alone.</summary>
    [Theory]
    [InlineData(1.3f, true)]
    [InlineData(2f, false)]
    public void OnAPhoneWithLargerText_EveryButtonIsOnTheScreen(float textScale, bool oneLine)
    {
        using var session = HeadlessSession.Create(412, 915, options: new HeadlessOptions
        {
            TextScale = textScale,
            Monitors = HeadlessMonitors.Row((412, 915)),
        });
        session.Application.SetRoot(new ChecklistApp(Actions(new HeadlessNotifier(session)), canPin: true).Mount());
        session.PumpFrame();
        float width = session.Window.Window.LayoutWidth;
        Assert.Equal(412f / textScale, width, 0.01f);

        var buttons = new List<AccessibilityNode>();
        void Collect(AccessibilityNode node)
        {
            if (node.Role == AccessibilityRole.Button) buttons.Add(node);
            foreach (var child in node.Children) Collect(child);
        }
        Collect(session.Window.AccessibilityTree!);

        Assert.Contains(buttons, b => b.Name == "Add");
        Assert.All(buttons, b => Assert.True(b.BoundingRect.X >= 0 && b.BoundingRect.Right <= width, $"{b.Name}: {b.BoundingRect}"));
        var remind = Assert.Single(buttons, b => b.Name == "Remind me now: Water the plants").BoundingRect;
        var remove = Assert.Single(buttons, b => b.Name == "Remove Water the plants").BoundingRect;
        Assert.Equal(remind.Y + remind.Height / 2, remove.Y + remove.Height / 2, 1f);
        var item = session.Window.FindByAutomationId("checklist-item-1")!.Node.BoundingRect;
        Assert.Equal(oneLine, Math.Abs(item.Y + item.Height / 2 - (remind.Y + remind.Height / 2)) < 2);
    }

    [Fact]
    public void ATickOnTheScreen_ChangesTheFile_AndAChangeMadeWhileClosed_ShowsAtTheNextRefresh()
    {
        using var session = HeadlessSession.Create(412, 915);
        var notifier = new HeadlessNotifier(session);
        var actions = Actions(notifier);
        var view = new ChecklistApp(actions, canPin: false);
        session.Application.SetRoot(view.Mount());
        using var listening = view.Listen();
        session.PumpFrame();

        session.GetByTestId("checklist-item-3").Click();
        session.PumpFrame();
        Assert.True(Item("3").Done);

        // What a receiver does with the app closed: the file changes under the app.
        new ChecklistActions(Store, notifier, () => Now).SetDone("1", true, "the widget, app closed");
        view.Refresh();
        session.PumpFrame();
        Assert.Contains("2 of 3 done", session.GetByTestId("checklist-count").Resolve().Name);
    }
}

[CollectionDefinition("Checklist", DisableParallelization = true)]
public sealed class ChecklistCollection;
