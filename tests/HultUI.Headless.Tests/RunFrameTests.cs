using HultUI.Core.Animation;
using HultUI.Core.Builders;
using HultUI.Core.Primitives;
using Xunit;

namespace HultUI.Headless.Tests;

/// <summary>
/// <see cref="Application.RunFrame"/> is the seam a host with its own message loop
/// drives — a WinForms or WPF application embedding HultUI, a game loop. These tests
/// pin the contract that host down: what a frame does, what it reports, and when
/// <see cref="Application.IsRunning"/> tells the host to stop.
///
/// <para>They deliberately call <c>Application.RunFrame</c> rather than
/// <c>session.PumpFrame</c>, because the point is the API a host sees rather than
/// the session wrapper around it.</para>
/// </summary>
public class RunFrameTests
{
    private static readonly TimeSpan Frame = TimeSpan.FromTicks(TimeSpan.TicksPerSecond / 60);

    [Fact]
    public void RunFrame_RendersWhenDirty_AndReportsIt()
    {
        using var session = HeadlessSession.Create();
        session.Window.SetRoot(Box.New().Background(Color.Red));

        Assert.True(session.Application.RunFrame(Frame));    // first frame: root dirty
        Assert.False(session.Application.RunFrame(Frame));   // idle UI: nothing to render
    }

    [Fact]
    public void RunFrame_Force_RendersAnIdleWindow()
    {
        using var session = HeadlessSession.Create();
        session.Window.SetRoot(Box.New().Background(Color.Blue));
        session.Application.RunFrame(Frame);

        Assert.False(session.Application.RunFrame(Frame));
        Assert.True(session.Application.RunFrame(Frame, forceRender: true));
    }

    [Fact]
    public void RunFrame_DrainsWorkPostedFromOtherThreads()
    {
        using var session = HeadlessSession.Create();
        session.Window.SetRoot(Box.New());

        bool ran = false;
        Application.InvokeOnMainThread(() => ran = true);

        Assert.False(ran);
        session.Application.RunFrame(Frame);
        Assert.True(ran);
    }

    /// <summary>
    /// A host owns its own idle policy: an idle frame returns at once rather than parking the
    /// thread the way <c>Run</c> does. <c>Run</c> parks in the platform's wait, and here a wait is
    /// virtual time moving on, so none may have passed. A sleep moves no virtual time, so the
    /// frames are timed as well: the middle one of twenty, because a busy machine can hold up any
    /// one of them, and a sleep holds up them all.
    /// </summary>
    [Fact]
    public void RunFrame_DoesNotWait()
    {
        using var session = HeadlessSession.Create();
        session.Window.SetRoot(Box.New());
        session.Application.RunFrame(Frame);
        long start = session.Time.GetTimestamp();

        var took = new double[20];
        for (int i = 0; i < took.Length; i++)
        {
            long began = System.Diagnostics.Stopwatch.GetTimestamp();
            Assert.False(session.Application.RunFrame(Frame));
            took[i] = System.Diagnostics.Stopwatch.GetElapsedTime(began).TotalMilliseconds;
        }

        Assert.Equal(start, session.Time.GetTimestamp());
        Array.Sort(took);
        Assert.True(took[took.Length / 2] < 5,
            $"most idle frames took {took[took.Length / 2]:0.0} ms or more — RunFrame is waiting somewhere");
    }

    [Fact]
    public void IsRunning_GoesFalseWhenTheLastWindowCloses()
    {
        using var session = HeadlessSession.Create();
        session.Window.SetRoot(Box.New());
        Assert.True(session.Application.IsRunning);

        session.Window.Window.Close();
        session.Application.RunFrame(Frame);   // the frame that reaps it

        Assert.False(session.Application.IsRunning);
    }

    [Fact]
    public void IsRunning_IgnoresTheDevToolsWindow()
    {
        // The inspector must not keep a closed application alive: once the app's own
        // windows are gone there is nothing left to inspect.
        using var session = HeadlessSession.Create();
        session.Window.SetRoot(Box.New());
        session.Application.OpenInspector();
        session.PumpFrame();
        Assert.True(session.Application.IsInspectorOpen);

        session.Window.Window.Close();
        session.Application.RunFrame(Frame);

        Assert.False(session.Application.IsRunning);
    }

    [Fact]
    public void RunFrame_AfterDispose_Throws()
    {
        var session = HeadlessSession.Create();
        session.Window.SetRoot(Box.New());
        var app = session.Application;
        session.Dispose();

        Assert.Throws<ObjectDisposedException>(() => app.RunFrame(Frame));
    }

    [Fact]
    public void RunFrame_TicksAnimationsByTheDeltaItIsGiven()
    {
        using var session = HeadlessSession.Create();
        session.Window.SetRoot(Box.New());
        session.PumpFrame();

        float value = -1f;
        Animate.Value(0f, 100f, v => value = v).Duration(1f).Ease(Easing.Linear).Start();

        // A host supplies its own delta. Two exactly-representable half seconds
        // land on 50 then 100 only if RunFrame passes that delta straight through
        // rather than measuring a clock of its own.
        session.Application.RunFrame(TimeSpan.FromSeconds(0.5));
        Assert.Equal(50f, value);

        session.Application.RunFrame(TimeSpan.FromSeconds(0.5));
        Assert.Equal(100f, value);
        Assert.False(AnimationManager.HasActiveAnimations);
    }

    /// <summary>The loops over the application's windows ended the application with "Collection was
    /// modified" when a handler they ran opened one.</summary>
    [Fact]
    public void AHandlerMayOpenAWindow_FromAWindowsEvent_AndFromInsideAFrame()
    {
        using var session = HeadlessSession.Create(200, 100);
        session.Window.SetRoot(Box.New());
        session.PumpFrame();
        var app = session.Application;
        var window = session.Window.Window;
        void Open() => app.CreateWindow("Another", 100, 100).SetRoot(Box.New());

        window.Activated += Open;
        session.Window.Activate();
        session.PumpFrame();
        window.Resized += Open;
        session.Window.SetClientSize(210, 110);
        window.PlatformWindow.LastResizeRenderTick = 0;
        session.PumpFrame();
        window.RequestPostFrameCallback(Open);
        session.PumpFrame();
        Assert.Equal(4, app.Windows.Count);
    }
}
