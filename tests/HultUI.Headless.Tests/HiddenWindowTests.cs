using HultUI.Core.Animation;
using HultUI.Core.Builders;
using HultUI.Core.Dialogs;
using HultUI.Core.Elements;
using HultUI.Core.Primitives;
using Xunit;
using TextB = HultUI.Core.Builders.Text;

namespace HultUI.Headless.Tests;

/// <summary>
/// <see cref="Window.Hide"/>, <see cref="Window.Show()"/>, <see cref="Application.ExitMode"/> and
/// <see cref="Application.Quit"/> (plan 25, A8; docs/design/DESKTOP-INTEGRATION.md): a hidden window is open
/// and costs nothing, and an application may live on without one.
/// </summary>
public sealed class HiddenWindowTests
{
    private static HeadlessPlatformWindow Platform(HeadlessWindow w) => (HeadlessPlatformWindow)w.Window.PlatformWindow;

    /// <summary>A session whose window counts the frames it draws, after its first.</summary>
    private sealed class Rig : IDisposable
    {
        public HeadlessSession Session { get; } = HeadlessSession.Create(300, 200);
        public Application App => Session.Application;
        public Window Window => Session.Window.Window;
        public BoxElement Box { get; } = HultUI.Core.Builders.Box.New().Width(Dimension.Px(100)).Height(Dimension.Px(50));
        public int Frames;

        public Rig()
        {
            Session.Window.SetRoot(Flex.Column().Children(Box, Canvas.New(_ => Frames++).Width(Dimension.Px(1)).Height(Dimension.Px(1))));
            Session.PumpFrame();
            Frames = 0;
        }

        public int PassesIn(TimeSpan time)
        {
            int passes = 0;
            long start = Session.Time.GetTimestamp();
            Session.RunLoop(() => ++passes > 1 && Session.Time.GetElapsedTime(start) >= time, limit: time);
            return passes;
        }

        public void Dispose() => Session.Dispose();
    }

    // ── Hidden ──

    [Fact]
    public void AHiddenWindow_StaysOpen_DrawsNothing_AndIsDrawnWhenShown()
    {
        using var rig = new Rig();
        rig.Window.Hide();
        Assert.True(rig.Window.IsHidden);
        Assert.True(rig.Window.IsOpen);
        Assert.True(rig.App.IsRunning);
        Assert.False(Platform(rig.Session.Window).IsShown);

        rig.Box.AddChild(TextB.New("added while hidden"));
        for (int i = 0; i < 10; i++) Assert.False(rig.Session.PumpFrame(), "a hidden window drew a frame");
        Assert.Equal(0, rig.Frames);

        rig.Window.Show();
        Assert.False(rig.Window.IsHidden);
        Assert.False(Platform(rig.Session.Window).IsShown);   // not before it is drawn
        Assert.True(rig.Session.PumpFrame(), "nothing was drawn for the window that came back");
        Assert.Equal(1, rig.Frames);
        Assert.True(Platform(rig.Session.Window).IsShown);
        Assert.NotNull(rig.Session.Window.FindByText("added while hidden"));
    }

    [Fact]
    public void ShowingAWindowThatNothingChangedIn_StillDrawsIt()
    {
        using var rig = new Rig();
        rig.Window.Hide();
        rig.Session.PumpFrames(3);
        rig.Window.Show();

        // From the loop, which has to know there is something to draw.
        rig.Session.RunLoop(() => rig.Frames > 0, limit: TimeSpan.FromSeconds(1));

        Assert.True(Platform(rig.Session.Window).IsShown);
    }

    [Fact]
    public void AHiddenDirtyWindow_DoesNotWakeTheLoop()
    {
        using var rig = new Rig();
        rig.Window.Hide();
        rig.Session.PumpFrame();
        rig.Box.AddChild(TextB.New("a refresh in the tray"));

        // The pass that parked and the one after the run's end.
        Assert.Equal(2, rig.PassesIn(TimeSpan.FromSeconds(10)));
        Assert.Equal(0, rig.Frames);
    }

    [Fact]
    public void ALoopingAnimation_DoesNotWakeTheLoop_WhileEveryWindowIsHidden()
    {
        using var rig = new Rig();
        float at = 0;
        var tween = Animate.Value(0f, 1f, v => at = v).Duration(1f).Loop().Start();
        try
        {
            rig.Session.PumpFrames(2);
            var other = rig.Session.CreateWindow("other", 100, 100);
            other.SetRoot(HultUI.Core.Builders.Box.New());
            rig.Session.PumpFrame();

            rig.Window.Hide();
            rig.Session.PumpFrame();
            Assert.True(rig.PassesIn(TimeSpan.FromSeconds(2)) > 50, "the visible window's animations stopped");

            other.Window.Hide();
            rig.Session.PumpFrame();
            Assert.Equal(2, rig.PassesIn(TimeSpan.FromSeconds(10)));

            float before = at;
            rig.Window.Show();
            rig.Session.PumpFrames(5);
            Assert.NotEqual(before, at);
        }
        finally { tween.Cancel(); }
    }

    [Fact]
    public void HiddenBeforeItsFirstFrame_AWindowNeverAppears_UntilShown()
    {
        using var session = HeadlessSession.Create(200, 200);
        session.Window.SetRoot(TextB.New("in the tray"));
        session.Window.Window.Hide();

        session.PumpFrames(3);
        Assert.False(Platform(session.Window).IsShown);

        session.Window.Window.Show();
        session.PumpFrame();
        Assert.True(Platform(session.Window).IsShown);
    }

    [Fact]
    public void AForcedFrame_DoesNotShowAHiddenWindow()
    {
        using var rig = new Rig();
        rig.Window.Hide();

        rig.App.RenderDirtyWindows(force: true);

        Assert.False(Platform(rig.Session.Window).IsShown);
    }

    // ── Coming back ──

    [Fact]
    public void Show_BringsTheWindowToTheFront_OnceItIsDrawn()
    {
        using var rig = new Rig();
        List<string> told = [];
        rig.Window.Activated += () => told.Add("activated, " + (Platform(rig.Session.Window).IsShown ? "shown" : "not shown"));
        rig.Window.Deactivated += () => told.Add("deactivated");

        rig.Window.Hide();
        rig.Session.PumpFrame();
        rig.Window.Show();
        rig.Session.PumpFrames(2);

        Assert.Equal(["deactivated", "activated, shown"], told);
    }

    [Fact]
    public void Show_WithoutActivation_LeavesTheKeyboard()
    {
        using var rig = new Rig();
        rig.Window.ShowWithoutActivation = true;
        int activated = 0;
        rig.Window.Activated += () => activated++;

        rig.Window.Hide();
        rig.Session.PumpFrame();
        rig.Window.Show();
        rig.Session.PumpFrames(2);
        rig.Window.Show();   // not hidden: nothing

        Assert.True(Platform(rig.Session.Window).IsShown);
        Assert.Equal(0, activated);
        Assert.Equal(0, Platform(rig.Session.Window).RaiseCount);
    }

    [Fact]
    public void Show_OnAWindowOnScreen_RaisesIt()
    {
        using var rig = new Rig();
        rig.Window.Show();
        Assert.Equal(1, Platform(rig.Session.Window).RaiseCount);
    }

    /// <summary>What <see cref="SingleInstance"/>'s documentation has an app do with a second launch, and
    /// what a click on a notification does.</summary>
    [Fact]
    public void Raise_ShowsAHiddenWindow_WithItsToken()
    {
        using var rig = new Rig();
        rig.Window.Hide();
        rig.Session.PumpFrame();

        rig.Window.Raise("a-token");
        rig.Session.PumpFrame();

        Assert.False(rig.Window.IsHidden);
        Assert.True(Platform(rig.Session.Window).IsShown);
        Assert.Equal("a-token", Platform(rig.Session.Window).LastRaiseToken);
    }

    [Fact]
    public void AClickOnANotification_ShowsAHiddenWindow()
    {
        using var rig = new Rig();
        var notifier = new HeadlessNotifier(rig.Session);
        string? clicked = null;
        notifier.Activated += tag => clicked = tag;
        rig.Window.Hide();
        rig.Session.PumpFrame();
        notifier.Show(new("done", "Done", "It is"));

        notifier.Click("done");
        rig.Session.PumpFrames(2);

        Assert.Equal("done", clicked);
        Assert.False(rig.Window.IsHidden);
        Assert.True(Platform(rig.Session.Window).IsShown);
    }

    [Fact]
    public void Maximized_AndFullScreen_ComeBackAsTheyWere_AndMinimizedComesBackOpen()
    {
        using var session = HeadlessSession.Create(300, 200, options: new HeadlessOptions
        {
            Monitors = [new("1", "One", new Rect(0, 0, 1920, 1080), new Rect(0, 0, 1920, 1040), 1f, true, 60)],
        });
        session.Window.SetRoot(TextB.New("content"));
        session.PumpFrame();
        var window = session.Window.Window;

        void HideAndShow()
        {
            window.Hide();
            session.PumpFrames(2);
            window.Show();
            session.PumpFrames(2);
        }

        window.Maximize();
        session.PumpFrame();
        HideAndShow();
        Assert.True(window.IsMaximized);

        window.SetFullscreen(true);
        session.PumpFrame();
        HideAndShow();
        Assert.True(window.IsFullscreen);
        window.SetFullscreen(false);
        session.PumpFrame();

        session.Window.Minimized = true;
        session.PumpFrame();
        HideAndShow();
        Assert.False(session.Window.Minimized);
        Assert.True(Platform(session.Window).IsShown);
    }

    // ── What is open in it ──

    [Fact]
    public void Hide_ClosesMenus_AndLeavesDialogs()
    {
        using var rig = new Rig();
        var answer = Dialog.Confirm(rig.Window, "Discard the draft?", "It was not saved.");
        rig.Window.OpenMenu([new ContextMenuItem { Label = "Copy" }], new Point(10, 10));
        rig.Session.PumpFrame();
        Assert.Equal(2, rig.Session.Window.OverlayContents.Count);

        rig.Window.Hide();
        Assert.Single(rig.Session.Window.OverlayContents);   // at once, not as the window loses the keyboard
        rig.Session.PumpFrame();
        rig.Window.Show();
        rig.Session.PumpFrames(30);

        Assert.Single(rig.Session.Window.OverlayContents);   // the dialog's
        Assert.False(answer.IsCompleted);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WhatHasLeft_IsNotSeenAgain(bool whileHidden)
    {
        using var rig = new Rig();
        var gone = Box.New().Width(Dimension.Px(20)).Height(Dimension.Px(20)).Exit(Motion.Fade(0.5f));
        rig.Box.AddChild(gone);
        rig.Session.PumpFrame();

        if (whileHidden) rig.Window.Hide();
        rig.Box.RemoveChild(gone);
        Assert.Equal(1, rig.Window.LeavingPictures);
        if (!whileHidden)
        {
            rig.Window.Hide();
            Assert.Equal(0, rig.Window.LeavingPictures);
        }
        rig.Window.Show();
        Assert.Equal(0, rig.Window.LeavingPictures);
    }

    [Fact]
    public void AnOwnedWindow_IsHiddenWithItsOwner_AndComesBackWithIt()
    {
        using var rig = new Rig();
        var tool = rig.Session.CreateWindow("tool", 100, 100);
        var closed = rig.Session.CreateWindow("hidden by itself", 100, 100);
        int frames = 0;
        tool.SetRoot(Canvas.New(_ => frames++).Width(Dimension.Px(1)).Height(Dimension.Px(1)));
        closed.SetRoot(TextB.New("hidden by itself"));
        tool.Window.Owner = closed.Window.Owner = rig.Window;
        rig.Session.PumpFrame();
        closed.Window.Hide();
        frames = 0;

        rig.Window.Hide();
        Assert.True(tool.Window.IsHidden);
        rig.Session.PumpFrames(3);
        Assert.Equal(0, frames);

        rig.Window.Show();
        rig.Session.PumpFrame();
        Assert.False(tool.Window.IsHidden);
        Assert.Equal(1, frames);
        Assert.True(closed.Window.IsHidden);   // it was hidden before
    }

    [Fact]
    public void AnOwnedWindowThatIsGivenAnotherOwner_IsDrawnAgain()
    {
        using var rig = new Rig();
        var tool = rig.Session.CreateWindow("tool", 100, 100);
        int frames = 0;
        tool.SetRoot(Canvas.New(_ => frames++).Width(Dimension.Px(1)).Height(Dimension.Px(1)));
        tool.Window.Owner = rig.Window;
        rig.Session.PumpFrame();
        rig.Window.Hide();
        rig.Session.PumpFrame();
        frames = 0;

        tool.Window.Owner = null;
        rig.Session.PumpFrame();

        Assert.Equal(1, frames);
    }

    [Fact]
    public void AHiddenWindow_CanClose_AndEndsTheApplication()
    {
        using var rig = new Rig();
        int closed = 0;
        rig.Window.Closed += () => closed++;
        rig.Window.Hide();
        rig.App.Post(rig.Window.Close);

        rig.Session.RunLoop(() => false, limit: TimeSpan.FromSeconds(1));

        Assert.Equal(1, closed);
        Assert.False(rig.App.IsRunning);
    }

    // ── ExitMode and Quit ──

    [Fact]
    public void ByDefault_TheLastWindowEndsTheApplication()
    {
        using var rig = new Rig();
        Assert.Equal(ExitMode.OnLastWindowClosed, rig.App.ExitMode);
        rig.Window.Close();
        Assert.False(rig.App.IsRunning);
    }

    [Fact]
    public void OnQuit_TheLoopRunsOnWithoutAWindow_IdleUntilItIsAsked()
    {
        using var rig = new Rig();
        rig.App.ExitMode = ExitMode.OnQuit;
        rig.Window.Close();
        rig.Session.PumpFrame();
        Assert.True(rig.App.IsRunning);
        Assert.Empty(rig.App.Windows);

        Assert.Equal(2, rig.PassesIn(TimeSpan.FromSeconds(10)));

        // A new window, from the tray say.
        var again = rig.Session.CreateWindow("again", 100, 100);
        again.SetRoot(TextB.New("again"));
        rig.Session.PumpFrame();
        Assert.True(Platform(again).IsShown);
        Assert.Same(again.Window, rig.App.PrimaryWindow);

        int closed = 0;
        again.Window.Closed += () => closed++;
        rig.App.Post(rig.App.Quit);
        rig.Session.RunLoop(() => false, limit: TimeSpan.FromSeconds(1));
        Assert.Equal(1, closed);
        Assert.False(rig.App.IsRunning);
    }

    [Fact]
    public void Quit_ClosesEveryWindow_WithoutAskingIt()
    {
        using var rig = new Rig();
        var second = rig.Session.CreateWindow("second", 100, 100);
        List<string> told = [];
        rig.Window.CloseRequested += r => { told.Add("asked"); r.Cancel(); };
        rig.Window.Closed += () => told.Add("first closed");
        second.Window.Closed += () => told.Add("second closed");

        rig.App.Quit();
        rig.App.Quit();

        Assert.False(rig.App.IsRunning);
        Assert.Equal(["first closed", "second closed"], told.Order());
    }

    [Fact]
    public void Quit_FromAnotherThread_EndsTheLoop()
    {
        using var rig = new Rig();
        rig.App.ExitMode = ExitMode.OnQuit;
        int closed = 0;
        rig.Window.Closed += () => closed++;
        bool asked = false;

        rig.Session.RunLoop(() => false, eventEvery: TimeSpan.FromMilliseconds(5), onEvent: () =>
        {
            if (asked) return;
            asked = true;
            HultUI.Testing.OtherThread.Run(rig.App.Quit);
        }, limit: TimeSpan.FromSeconds(5));

        Assert.False(rig.App.IsRunning);
        Assert.Equal(1, closed);
    }

    /// <summary>Quit from a callback the loop's own wait ran, which ends nothing by itself.</summary>
    [Fact]
    public void Quit_FromInsideTheWait_EndsTheLoop()
    {
        using var rig = new Rig();
        rig.App.ExitMode = ExitMode.OnQuit;
        bool asked = false;
        long start = rig.Session.Time.GetTimestamp();

        rig.Session.RunLoop(() => false, TimeSpan.FromMilliseconds(5), () =>
        {
            if (asked) return;
            asked = true;
            rig.App.Quit();
        }, TimeSpan.FromSeconds(5), eventsEndWaits: false);

        Assert.False(rig.App.IsRunning);
        Assert.InRange(rig.Session.Time.GetElapsedTime(start).TotalSeconds, 0, 1);
    }

    // ── Progress ──

    [Fact]
    public void Progress_IsKeptBetweenItsEnds_AndHandedToThePlatform()
    {
        using var rig = new Rig();
        var platform = Platform(rig.Session.Window);
        Assert.Null(rig.Window.Progress);

        rig.Window.Progress = 0.4;
        Assert.Equal(0.4, platform.Progress);
        rig.Window.Progress = 7;
        Assert.Equal((1.0, 1.0), (rig.Window.Progress, platform.Progress));
        rig.Window.Progress = -1;
        Assert.Equal((0.0, 0.0), (rig.Window.Progress, platform.Progress));
        rig.Window.Progress = null;
        Assert.Null(platform.Progress);
        Assert.Throws<ArgumentException>(() => rig.Window.Progress = double.NaN);
    }
}
