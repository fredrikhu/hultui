using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Primitives;
using HultUI.Core.Rendering;
using Xunit;
using TextB = HultUI.Core.Builders.Text;

namespace HultUI.Headless.Tests;

/// <summary>
/// What a window does when its graphics are lost (Window.Graphics.cs; docs/THREADING.md, When the
/// graphics driver restarts): it tells the GPU image sources, asks its platform for new graphics, now and
/// then later and later, and draws itself again. The losing itself is the platforms', and is tried in real
/// windows (HultUI.UiTests, LostGraphicsTests).
/// </summary>
public class LostGraphicsTests
{
    private static (HeadlessSession Session, HeadlessPlatformWindow Platform) Shown(Element? root = null)
    {
        var session = HeadlessSession.Create(400, 300);
        session.Window.SetRoot(root ?? Box.New().Background(Color.FromHex("#FF0000")));
        session.PumpFrames(2);
        // Past the five seconds after which a loss is a new one.
        session.AdvanceTime(TimeSpan.FromSeconds(10));
        session.PumpFrames(2);
        return (session, (HeadlessPlatformWindow)session.Window.Window.PlatformWindow);
    }

    /// <summary>How long until the loop's next deadline that is a try for new graphics, in ms.</summary>
    private static double NextTry(HeadlessSession session)
    {
        long at = long.MaxValue;
        var kind = IdleDeadline.None;
        session.Window.Window.NextDeadline(ref at, ref kind);
        Assert.Equal(IdleDeadline.Graphics, kind);
        return (at - session.Time.GetTimestamp()) * 1000.0 / session.Time.TimestampFrequency;
    }

    [Fact]
    public void AfterALoss_TheWindowHasNewGraphics_AndIsDrawnOnce()
    {
        var (session, platform) = Shown();
        using var _ = session;
        Assert.False(session.PumpFrame(), "the window was not at rest");

        session.Window.Window.SimulateGraphicsLoss();

        Assert.True(session.PumpFrame(), "nothing was drawn on the new graphics");
        Assert.False(platform.GraphicsLost);
        Assert.Equal(1, platform.RestoreTries);
        Assert.False(session.PumpFrame(), "drawn again for nothing");
    }

    /// <summary>The platform can find the loss with nothing in the window changed: a display event had it look.</summary>
    [Fact]
    public void ALossTheWindowDidNotCause_IsMadeGoodToo()
    {
        var (session, platform) = Shown();
        using var _ = session;
        platform.SimulateGraphicsLoss();
        Assert.True(session.PumpFrame());
        Assert.False(platform.GraphicsLost);
    }

    /// <summary>A driver being installed is gone for seconds: the window asks less and less often, draws
    /// nothing, and lets the loop sleep between, but still takes input and lays itself out.</summary>
    [Fact]
    public void WhileThereIsNoDriver_ItTriesLaterAndLater_AndDrawsNothing()
    {
        int clicks = 0;
        var label = TextB.New("one");
        var (session, platform) = Shown(Flex.Row().OnClick(_ => { clicks++; label.Content = "a good deal longer"; }).Children(label));
        using var _ = session;
        platform.RestoresToRefuse = 7;
        session.Window.Window.SimulateGraphicsLoss();

        Assert.False(session.PumpFrame());
        int tries = 1;
        foreach (int wait in new[] { 100, 250, 500, 1000, 2000, 5000, 5000 })
        {
            Assert.Equal(tries, platform.RestoreTries);
            Assert.InRange(NextTry(session), wait - 1, wait);
            session.PumpFrame(TimeSpan.Zero);
            session.PumpFrame(TimeSpan.Zero);
            Assert.Equal(tries, platform.RestoreTries);   // not before its time
            if (tries == 2)
            {
                float width = label.Layout.Width;
                session.Window.Click(5, 5);
                session.PumpFrame(TimeSpan.Zero);
                Assert.Equal(1, clicks);
                Assert.True(label.Layout.Width > width, "no layout without graphics");
            }
            bool drew = session.PumpFrame(TimeSpan.FromMilliseconds(wait));
            tries++;
            Assert.Equal(tries == 8, drew);
        }
        Assert.Equal(8, platform.RestoreTries);
        Assert.False(platform.GraphicsLost);
        Assert.False(session.PumpFrame());
    }

    /// <summary>The real loop, which parks between the tries, and a loss from the input script, as one
    /// tries an app without changing it.</summary>
    [Fact]
    public void TheLoop_WakesForEachTry()
    {
        using var session = HeadlessSession.Create(400, 300);
        session.Window.SetRoot(Box.New());
        session.PumpFrames(2);
        var platform = (HeadlessPlatformWindow)session.Window.Window.PlatformWindow;
        platform.RestoresToRefuse = 3;
        session.Application.StartInputScript("lose-graphics@1000");
        int passes = 0;

        session.RunLoop(() => { passes++; return platform.RestoreTries == 4; }, limit: TimeSpan.FromSeconds(10));

        Assert.False(platform.GraphicsLost);
        double ms = session.Time.GetTimestamp() * 1000.0 / session.Time.TimestampFrequency;
        Assert.InRange(ms, 1000 + 100 + 250 + 500, 1000 + 100 + 250 + 500 + 60);
        Assert.InRange(passes, 4, 40);
    }

    /// <summary>A GPU that goes down with every frame is not started again at the display's rate.</summary>
    [Fact]
    public void LostAgainAtOnce_ItWaitsBeforeItTriesAgain_AndLongAfterwardsItDoesNot()
    {
        var (session, platform) = Shown();
        using var _ = session;
        var window = session.Window.Window;
        window.SimulateGraphicsLoss();
        Assert.True(session.PumpFrame());
        window.SimulateGraphicsLoss();
        session.PumpFrame();   // a second one can be the same restart still going on: at once
        Assert.Equal(2, platform.RestoreTries);
        window.SimulateGraphicsLoss();
        Assert.False(session.PumpFrame(TimeSpan.Zero));
        Assert.Equal(2, platform.RestoreTries);
        Assert.InRange(NextTry(session), 1, 250);
        Assert.True(session.PumpFrame(TimeSpan.FromMilliseconds(250)));

        session.AdvanceTime(TimeSpan.FromSeconds(6));
        window.SimulateGraphicsLoss();
        Assert.True(session.PumpFrame(TimeSpan.Zero));
        Assert.Equal(4, platform.RestoreTries);
    }

    [Fact]
    public void AMinimizedWindow_LeavesItToItsRestore()
    {
        var (session, platform) = Shown();
        using var _ = session;
        session.Window.Minimized = true;
        session.Window.Window.SimulateGraphicsLoss();
        session.PumpFrames(3);
        Assert.Equal(0, platform.RestoreTries);

        session.Window.Minimized = false;
        Assert.True(session.PumpFrame());
        Assert.False(platform.GraphicsLost);
    }

    // ── GPU image sources ──

    /// <summary>A surface whose OpenGL runs nothing anyone could see.</summary>
    private sealed class GLSurface(IRenderSurface raster) : IRenderSurface, IExternalGLSurface
    {
        public bool Inside;
        public IRenderContext RenderContext => raster.RenderContext;
        public IMeasureContext MeasureContext => raster.MeasureContext;
        public void Resize(int widthPx, int heightPx, float scaleFactor) => raster.Resize(widthPx, heightPx, scaleFactor);
        public bool BeginFrame() => raster.BeginFrame();
        public void Present() => raster.Present();
        public void Dispose() { }
        public bool SupportsExternalGL => true;
        public Func<string, nint> GetProcAddress { get; } = _ => 0;
        public void RunExternalGL(Action action)
        {
            Inside = true;
            try { action(); }
            finally { Inside = false; }
        }
    }

    private sealed class Producer(GLSurface surface) : IGpuFrameRenderer
    {
        public readonly List<string> Calls = [];
        public void OnModeDecided(GpuSinkMode mode) => Calls.Add(mode.ToString());
        public void PrepareGL(Func<string, nint> getProcAddress) => Calls.Add(surface.Inside ? "prepare" : "prepare outside");
        public bool TryGetFrameSize(out int width, out int height)
        {
            width = height = 0;
            return false;
        }
        public bool RendersBottomUp => true;
        public bool Render(Func<string, nint> getProcAddress, in GpuFrameTarget target, int width, int height) => false;
        public void ReleaseGL() => Calls.Add(surface.Inside ? "release" : "release outside");
    }

    private sealed class OwnSource(Action? told = null) : IGpuImageSource
    {
        public readonly List<IExternalGLSurface> Lost = [];
        public Size IntrinsicSize => new(4, 4);
        public bool IsLoaded => true;
        public string? AlternateText => null;
        public bool TryRenderFrame(IExternalGLSurface surface, out GpuFrame frame)
        {
            frame = default;
            return false;
        }
        public void GraphicsLost(IExternalGLSurface surface)
        {
            Lost.Add(surface);
            told?.Invoke();
        }
    }

    /// <summary>
    /// Every source that drew on the lost graphics hears of it, once, while the platform still has the old
    /// context: those in the window's tree and over it, and a sink wherever it is, which a page of the app
    /// that is not showing may hold. One that throws does not keep the others, or the window, from going on.
    /// </summary>
    [Fact]
    public void TheSources_AreToldOnce_BeforeTheNewGraphics()
    {
        var thrown = new List<Exception>();
        var own = new OwnSource(() => throw new InvalidOperationException("an app's mistake"));
        var image = ImageElement.New(own);
        var root = Box.New().Children(image);
        var (session, platform) = Shown(root);
        using var _ = session;
        session.Application.UnhandledException += e =>
        {
            thrown.Add(e.Exception);
            e.Handled = true;
        };
        var surface = new GLSurface(platform.Surface);
        platform.SurfaceStandIn = surface;
        var (shown, away) = (new Producer(surface), new Producer(surface));
        using var shownSink = new GpuFrameSink(new PixelFrameSink(), shown);
        using var awaySink = new GpuFrameSink(new PixelFrameSink(), away);
        var (shownImage, awayImage) = (ImageElement.New(shownSink), ImageElement.New(awaySink));
        root.AddChild(shownImage);
        root.AddChild(awayImage);
        try
        {
            // A minimized window serves them with its OpenGL, which a raster one's draw never does.
            session.Window.Minimized = true;
            session.PumpFrame();
            Assert.Equal(["Gpu", "prepare"], shown.Calls);
            root.RemoveChild(awayImage);

            session.Window.Window.SimulateGraphicsLoss();
            session.PumpFrame();

            Assert.Equal([surface], own.Lost);
            Assert.Equal("an app's mistake", Assert.Single(thrown).Message);
            Assert.False(platform.GraphicsLost);
            // Served again at once, minimized or not: a producer may be waiting for it.
            Assert.Equal(["Gpu", "prepare", "release", "prepare"], shown.Calls);
            Assert.Equal(["Gpu", "prepare", "release"], away.Calls);
            root.AddChild(awayImage);
            session.PumpFrame();
            Assert.Equal(["Gpu", "prepare", "release", "prepare"], away.Calls);
        }
        finally
        {
            image.Source = null;
            platform.SurfaceStandIn = null;
        }
    }

    /// <summary>Between the old graphics and the new ones a source is not served: with no surface it would
    /// settle on its pixels for good.</summary>
    [Fact]
    public void WhileThereIsNoDriver_ASourceIsLeftAlone()
    {
        var root = Box.New();
        var (session, platform) = Shown(root);
        using var _ = session;
        var surface = new GLSurface(platform.Surface);
        platform.SurfaceStandIn = surface;
        platform.RestoresToRefuse = 1;
        var producer = new Producer(surface);
        using var sink = new GpuFrameSink(new PixelFrameSink(), producer);
        session.Window.Minimized = true;
        root.AddChild(ImageElement.New(sink));
        session.Window.Window.SimulateGraphicsLoss();

        session.PumpFrame(TimeSpan.Zero);
        session.PumpFrame(TimeSpan.Zero);
        Assert.Empty(producer.Calls);
        session.PumpFrame(TimeSpan.FromMilliseconds(100));
        Assert.Equal(["Gpu", "prepare"], producer.Calls);
        platform.SurfaceStandIn = null;
    }
}
