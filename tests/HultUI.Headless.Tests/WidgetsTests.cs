using HultUI.Core.Widgets;
using HultUI.Testing;
using Xunit;

namespace HultUI.Headless.Tests;

/// <summary>
/// <see cref="Widgets"/> through its headless fake (docs/design/WIDGETS.md §7): what an app's updates
/// and pin requests reach, presses and taps raised on the UI thread and held until a handler subscribes,
/// and <see cref="HeadlessWidgets.Map{T}"/>, what Android would get for a content.
/// </summary>
[Collection("Widgets")]
public sealed class WidgetsTests
{
    private sealed class TodayWidget : WidgetContent
    {
        public override IReadOnlyList<WidgetSize> Sizes => [new(110, 50), new(160, 190)];

        public override WidgetNode Build(WidgetSize size) =>
            Widget.Column(
                    Widget.Text("Today").Style(WidgetTextStyle.Title),
                    size.Height >= 190
                        ? Widget.Check("Walk", true, WidgetAction.Background("toggle", "walk"))
                        : Widget.Text("1 of 3 done").Color(WidgetColor.Muted))
                .OnTap(WidgetAction.Open("today"));
    }

    private sealed class DeepWidget : WidgetContent
    {
        public override IReadOnlyList<WidgetSize> Sizes => [new(110, 50)];

        public override WidgetNode Build(WidgetSize size)
        {
            WidgetNode node = Widget.Text("deep");
            for (int i = 0; i < 10; i++) node = Widget.Row(node);
            return node;
        }
    }

    private sealed class NoSizesWidget : WidgetContent
    {
        public override IReadOnlyList<WidgetSize> Sizes => [];
        public override WidgetNode Build(WidgetSize size) => Widget.Text("x");
    }

    private static WidgetPress P(string name, string? argument = null, bool? isChecked = null) => new(typeof(TodayWidget), name, argument, isChecked);

    [Fact]
    public void WithNoPlatform_EveryCallDoesNothing()
    {
        Assert.Null(Widgets.Platform);
        Widgets.Update<TodayWidget>();
        Assert.False(Widgets.RequestPin<TodayWidget>());
        Assert.False(Widgets.IsPressedHandled);
    }

    [Fact]
    public void UpdatesAndPinRequests_AreRecorded_AndAPinAnswersAsTheLauncherWould()
    {
        using var session = HeadlessSession.Create();
        using var widgets = new HeadlessWidgets(session);

        Widgets.Update<TodayWidget>();
        Widgets.Update<DeepWidget>();
        Assert.True(Widgets.RequestPin<TodayWidget>());
        widgets.CanPin = false;
        Assert.False(Widgets.RequestPin<TodayWidget>());

        Assert.Equal([typeof(TodayWidget), typeof(DeepWidget)], widgets.Updates);
        Assert.Equal([typeof(TodayWidget), typeof(TodayWidget)], widgets.PinRequests);
    }

    [Fact]
    public void APress_RaisesPressed_OnTheUiThread_AtTheNextFrame()
    {
        using var session = HeadlessSession.Create();
        using var widgets = new HeadlessWidgets(session);
        int uiThread = Environment.CurrentManagedThreadId;
        var presses = new List<(WidgetPress Press, int Thread)>();
        void OnPressed(WidgetPress press) => presses.Add((press, Environment.CurrentManagedThreadId));
        Widgets.Pressed += OnPressed;
        try
        {
            Assert.True(Widgets.IsPressedHandled);
            // From another thread, as Android's main thread is to HultUI's.
            OtherThread.Run(() => widgets.Press(P("toggle", "walk", true)));
            Assert.Empty(presses);

            session.PumpFrame();
            Assert.Equal([(P("toggle", "walk", true), uiThread)], presses);
        }
        finally
        {
            Widgets.Pressed -= OnPressed;
        }
        Assert.False(Widgets.IsPressedHandled);
    }

    [Fact]
    public void ATapThatOpenedTheApp_IsHeld_UntilTheFirstHandlerSubscribes()
    {
        using var session = HeadlessSession.Create();
        using var widgets = new HeadlessWidgets(session);
        var opened = new List<WidgetPress>();
        void OnOpened(WidgetPress press) => opened.Add(press);

        widgets.Open(P("today"));
        session.PumpFrames(3);
        Assert.Equal(1, widgets.HeldOpens);

        Widgets.Opened += OnOpened;
        try
        {
            session.PumpFrame();
            Assert.Equal([P("today")], opened);
            Assert.Equal(0, widgets.HeldOpens);
        }
        finally
        {
            Widgets.Opened -= OnOpened;
        }
    }

    [Fact]
    public void OneFakeAtATime_AndDisposing_PutsWidgetsBack_DroppingWhatIsHeld()
    {
        using var session = HeadlessSession.Create();
        var widgets = new HeadlessWidgets(session);
        Assert.Throws<InvalidOperationException>(() => new HeadlessWidgets(session));
        widgets.Press(P("add"));
        Assert.Equal(1, widgets.HeldPresses);

        widgets.Dispose();
        Assert.Null(Widgets.Platform);
        Assert.Equal(0, widgets.HeldPresses);
        using var next = new HeadlessWidgets(session);
        Assert.NotNull(Widgets.Platform);
    }

    [Fact]
    public void Map_ShowsWhatAndroidWouldGet_ForEachSize_AndLevel()
    {
        var large = HeadlessWidgets.Map<TodayWidget>(new(160, 190));
        var small = HeadlessWidgets.Map<TodayWidget>(new(110, 50));
        var old = HeadlessWidgets.Map<TodayWidget>(new(160, 190), androidLevel: 29);

        Assert.Equal("hultui_widget_root", large.Layout);
        Assert.Equal(["Today", "Walk"], large.Texts);
        Assert.Equal(["Today", "1 of 3 done"], small.Texts);
        var check = large.All().Single(v => v.Layout == "hultui_widget_check");
        Assert.Equal(["Text { Value = Walk }", "Checked { Value = True }", "CheckedChange { Action = Background(toggle, walk) }"], check.Calls);
        var drawn = old.All().Single(v => v.Layout == "hultui_widget_check");
        Assert.Contains("Click { Action = Background(toggle, walk), CheckedAfter = False }", drawn.Calls);
        Assert.Equal(["Today", "Walk", "Walk, ticked"], old.Texts);
        Assert.Contains("Click { Action = Open(today) }", large.Children[0].Calls);
        Assert.Equal(3, large.Depth);
    }

    [Fact]
    public void Map_RefusesWhatADeviceWould()
    {
        var deep = Assert.Throws<ArgumentException>(() => HeadlessWidgets.Map<DeepWidget>(new(110, 50)));
        Assert.Contains("DeepWidget nests 10 rows, columns and stacks", deep.Message);
        var sizes = Assert.Throws<ArgumentException>(() => HeadlessWidgets.Map<NoSizesWidget>(new(110, 50)));
        Assert.Contains("NoSizesWidget lists 0 sizes", sizes.Message);
    }
}

/// <summary>Tests that replace <see cref="Widgets"/>' static platform run alone.</summary>
[CollectionDefinition("Widgets", DisableParallelization = true)]
public class WidgetsCollection;
