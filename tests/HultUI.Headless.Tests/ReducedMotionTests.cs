using HultUI.Core.Animation;
using HultUI.Core.Builders;
using HultUI.Core.Components;
using HultUI.Core.Elements;
using HultUI.Core.Primitives;
using HultUI.Core.Styling;
using Xunit;

namespace HultUI.Headless.Tests;

/// <summary>
/// A desktop that asks for less motion (docs/ANIMATIONS.md, "Less motion"), and one that starts to while
/// the app runs: no frame between a motion's start and its end, every completion runs, a timer keeps
/// its time, and what says "busy" pulses where it is.
/// </summary>
public sealed class ReducedMotionTests
{
    private static readonly HeadlessOptions Reduced = new() { ReducedMotion = true };

    /// <summary>A box that notes the opacity it is drawn at, frame by frame.</summary>
    private static (Element Host, BoxElement Box, List<float> Drawn) Watched()
    {
        var box = new BoxElement();
        var drawn = new List<float>();
        return (Box.New().Children(box, Canvas.New(_ => drawn.Add(box.Opacity)).Width(Dimension.Px(1)).Height(Dimension.Px(1))), box, drawn);
    }

    [Fact]
    public void TheApplication_ReadsItBeforeItsFirstFrame()
    {
        using var session = HeadlessSession.Create(options: Reduced);
        Assert.True(session.Application.DesktopReducedMotion);
        Assert.True(Animate.ReducedMotion);

        using var usual = HeadlessSession.Create();
        Assert.False(usual.Application.DesktopReducedMotion);
        Assert.False(Animate.ReducedMotion);   // each session has its own
    }

    [Fact]
    public void AMotion_IsDrawnAtItsEndOnly_AndCompletes()
    {
        using var session = HeadlessSession.Create(options: Reduced);
        var (host, box, drawn) = Watched();
        int completed = 0;
        box.Opacity = 0f;
        session.Window.SetRoot(host);
        session.PumpFrame();
        drawn.Clear();

        session.Application.Post(() => Animate.Opacity(box, 0f, 1f).Duration(0.5f).OnComplete(() => completed++).Start());
        session.PumpFrames(5);

        Assert.All(drawn, o => Assert.Equal(1f, o));
        Assert.NotEmpty(drawn);
        Assert.Equal(1, completed);
    }

    private sealed class Entering : Component
    {
        public readonly List<float> Drawn = [];
        public override Element Build()
        {
            var (host, box, drawn) = Watched();
            drawn.Clear();
            box.Opacity = 0f;
            Animate.Opacity(box, 0f, 1f).Duration(0.5f).Start();
            return Box.New().Children(host, Canvas.New(_ => Drawn.Add(box.Opacity)).Width(Dimension.Px(1)).Height(Dimension.Px(1)));
        }
    }

    /// <summary>A build comes after the frame's tweens were stepped, so its first frame would show the
    /// start.</summary>
    [Fact]
    public void AMotionABuildStarts_IsAtItsEndInThatFrame()
    {
        using var session = HeadlessSession.Create(options: Reduced);
        var page = new Entering();
        session.Window.SetRoot(page.Mount());
        session.PumpFrames(3);

        Assert.NotEmpty(page.Drawn);
        Assert.All(page.Drawn, o => Assert.Equal(1f, o));
    }

    [Fact]
    public void TurnedOnWhileTheAppRuns_WhatMovesGoesToItsEnd_InThatFrame()
    {
        using var session = HeadlessSession.Create();
        var (host, box, drawn) = Watched();
        int completed = 0;
        box.Opacity = 0f;
        session.Window.SetRoot(host);
        session.PumpFrame();
        Animate.Opacity(box, 0f, 1f).Duration(1f).Ease(Easing.Linear).OnComplete(() => completed++).Start();
        session.PumpFrame(TimeSpan.FromMilliseconds(250));
        Assert.Equal(0.25f, box.Opacity, 0.01f);
        drawn.Clear();

        session.SetReducedMotion();
        session.PumpFrames(3);
        Assert.NotEmpty(drawn);
        Assert.All(drawn, o => Assert.Equal(1f, o));
        Assert.Equal(1, completed);

        // And off again: the next one moves.
        session.SetReducedMotion(false);
        session.PumpFrame();
        Animate.Opacity(box, 0f, 1f).Duration(1f).Ease(Easing.Linear).Start();
        session.PumpFrame(TimeSpan.FromMilliseconds(500));
        Assert.Equal(0.5f, box.Opacity, 0.01f);
    }

    [Fact]
    public void ASwitch_AndAnExpander_AreAtOnceWhereTheyGo()
    {
        using var session = HeadlessSession.Create(options: Reduced);
        var toggle = ToggleSwitchElement.New();
        var expander = Expander.New("More", Box.New().Height(100).FlexShrink(0));
        session.Window.SetRoot(Flex.Column().Width(300).Children(toggle, expander));
        session.PumpFrame();
        float closed = expander.Layout.AbsoluteBorderBox.Height;

        toggle.IsOn = true;
        expander.IsExpanded = true;
        session.PumpFrames(2);

        Assert.Equal(1f, toggle.KnobPosition);
        Assert.Equal(1f, expander.Progress);
        Assert.InRange(expander.Layout.AbsoluteBorderBox.Height, closed + 100, closed + 130);   // and its padding
    }

    /// <summary>What waits is not motion: a tooltip still takes its time to come.</summary>
    [Fact]
    public void ATooltip_StillWaits()
    {
        using var session = HeadlessSession.Create(options: Reduced);
        var button = Button.New("Save").Tooltip("Save the file");
        session.Window.SetRoot(Box.New().Children(button));
        session.PumpFrame();

        session.Window.MoveMouse(button.WindowBorderBox.X + 5, button.WindowBorderBox.Y + 5);
        session.PumpFrame(TimeSpan.FromMilliseconds(100));
        Assert.Empty(session.Window.OverlayContents);
        session.PumpFrame(TimeSpan.FromSeconds(1));
        session.PumpFrame();
        Assert.NotEmpty(session.Window.OverlayContents);
    }

    private sealed class Toasting : Component
    {
        public readonly ToastHost Toasts;
        public Toasting() => Toasts = new ToastHost(MarkDirty);
        public override Element Build() => Toasts.Build() is { } strip ? Box.New().Children(strip) : Box.New();
    }

    [Fact]
    public void AToast_IsWholeAtOnce_StaysItsTime_AndIsGoneAtOnce()
    {
        using var session = HeadlessSession.Create(options: Reduced);
        var page = new Toasting();
        session.Window.SetRoot(page.Mount());
        session.PumpFrame();

        page.Toasts.Flash("Saved");
        session.PumpFrames(2);
        Assert.Equal(1f, page.Toasts.Opacity);
        session.PumpFrame(TimeSpan.FromMilliseconds(1000));
        Assert.True(page.Toasts.IsShowing);
        session.PumpFrame(TimeSpan.FromMilliseconds(1000));
        session.PumpFrames(2);
        Assert.False(page.Toasts.IsShowing);
    }

    /// <summary>A stepper held down counts by a tween: time, not motion.</summary>
    [Fact]
    public void AHeldStepper_StepsAtItsPace()
    {
        static double Held(HeadlessOptions options)
        {
            using var session = HeadlessSession.Create(options: options);
            var number = NumericUpDownElement.New(0).Width(160);
            session.Window.SetRoot(Box.New().Children(number));
            session.PumpFrame();
            var box = number.WindowBorderBox;
            session.Window.MouseDown(box.X + box.Width - 10, box.Y + box.Height / 4);
            for (int i = 0; i < 60; i++) session.PumpFrame();
            session.Window.MouseUp(box.X + box.Width - 10, box.Y + box.Height / 4);
            return (double)number.Value!;
        }

        double usual = Held(new HeadlessOptions());
        Assert.True(usual > 1);
        Assert.Equal(usual, Held(new HeadlessOptions { ReducedMotion = true }));
    }

    // ──── What says "busy" ────

    private static HeadlessOptions Recording(bool reduced)
    {
        var options = HeadlessOptions.DeterministicRecording();
        options.ReducedMotion = reduced;
        return options;
    }

    /// <summary>Where the marks of one frame are, and the colours they have.</summary>
    private static (string Where, string Colours) Marks(HeadlessSession session, TimeSpan after)
    {
        session.Window.RenderLog.Clear();
        session.PumpFrame(after);
        var marks = session.Window.RenderLog.Named("DrawRoundedRect").Select(o => o.Args.Split('#', 2)).ToList();
        return (string.Join(' ', marks.Select(m => m[0])), string.Join(' ', marks.Select(m => m[^1])));
    }

    public static TheoryData<string> BusyMarks => ["spinner", "progress bar"];

    [Theory, MemberData(nameof(BusyMarks))]
    public void ABusyMark_StandsStill_AndPulses(string which)
    {
        using var session = HeadlessSession.Create(300, 200, options: Recording(reduced: true));
        Element mark = which == "spinner" ? Spinner.New() : ProgressBar.New().Indeterminate();
        session.Window.SetRoot(Box.New().Padding(20).Children(mark));
        session.PumpFrame();

        var whole = Marks(session, TimeSpan.Zero);
        var half = Marks(session, TimeSpan.FromSeconds(BusyPulse.Seconds / 2));
        var again = Marks(session, TimeSpan.FromSeconds(BusyPulse.Seconds / 2));

        Assert.NotEqual("", whole.Where);
        Assert.Equal(whole.Where, half.Where);
        Assert.Equal(whole.Where, again.Where);
        Assert.NotEqual(whole.Colours, half.Colours);
        Assert.Equal(whole.Colours, again.Colours);
    }

    /// <summary>One that turns when the user asks for less motion pulses from whole, not from wherever its
    /// turn had come to: that would be a flash.</summary>
    [Fact]
    public void ATurningSpinner_StartsToPulse_WhenTheUserAsks_AndTurnsAgainAfter()
    {
        using var session = HeadlessSession.Create(300, 200);
        var spinner = Spinner.New();
        session.Window.SetRoot(Box.New().Children(spinner));
        session.PumpFrame();
        session.PumpFrame(TimeSpan.FromMilliseconds(450));
        Assert.InRange(spinner.Phase, 0.45f, 0.6f);

        session.SetReducedMotion();
        session.PumpFrame();
        Assert.InRange(spinner.Phase, 0f, 0.02f);
        session.PumpFrame(TimeSpan.FromSeconds(1));
        Assert.InRange(spinner.Phase, 0.48f, 0.54f);   // of two seconds

        session.SetReducedMotion(false);
        session.PumpFrame();
        session.PumpFrame(TimeSpan.FromMilliseconds(450));
        Assert.InRange(spinner.Phase, 0.45f, 0.6f);    // of 0.9
    }
}
