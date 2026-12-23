using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Platform;
using HultUI.Core.Primitives;
using Xunit;

namespace HultUI.Headless.Tests;

/// <summary>
/// The desktop's text size draws every window larger (<c>Application.FollowsDesktopTextScale</c>): one
/// that is open keeps its size and lays out in what that leaves, one that opens is made larger, and an
/// app can say no.
/// </summary>
public sealed class DesktopTextScaleTests
{
    private static HeadlessSession Open(float textScale = 1f, int width = 800, int height = 600, params MonitorInfo[] monitors) =>
        HeadlessSession.Create(width: width, height: height, options: new HeadlessOptions { TextScale = textScale, Monitors = monitors });

    private static (float Scale, float Width, float Height) Of(Window window) =>
        (window.DisplayScale, window.LayoutWidth, window.LayoutHeight);

    [Fact]
    public void AnOpenWindow_KeepsItsSize_AndLaysOutInWhatIsLeft()
    {
        using var session = Open();
        var window = session.Window.Window;
        var box = Box.New().FlexGrow(1).Children(TextElement.New("Files"));
        session.Window.SetRoot(box);
        session.PumpFrame();
        int resized = 0;
        window.Resized += () => resized++;
        (float, float, float) toldAt = default;
        session.Application.DesktopSettingsChanged += () => toldAt = Of(window);

        session.SetTextScale(2f);
        session.PumpFrame();

        Assert.Equal((2f, 400f, 300f), Of(window));
        Assert.Equal((2f, 400f, 300f), toldAt);   // the app's handler finds it done
        Assert.Equal((400f, 300f), (box.WindowBorderBox.Width, box.WindowBorderBox.Height));
        Assert.Equal(1, resized);
        Assert.Equal(1f, window.UserScale);   // the app's own zoom is as it was

        session.SetTextScale(1f);
        session.PumpFrame();
        Assert.Equal((1f, 800f, 600f), Of(window));
    }

    [Fact]
    public void AWindowThatOpens_IsLarger_WithAsMuchInIt()
    {
        using var session = Open(textScale: 1.5f);
        session.PumpFrame();
        Assert.Equal((1.5f, 800f, 600f), Of(session.Window.Window));

        var second = session.Application.CreateWindow("Second", 400, 300);
        Assert.Equal((1.5f, 400f, 300f), Of(second));
    }

    [Fact]
    public void AWindowThatOpens_IsNoLargerThanItsScreen()
    {
        var screen = new MonitorInfo("A", "A", new Rect(0, 0, 1280, 1024), new Rect(0, 0, 1280, 984), 1f, IsPrimary: true);
        using var session = Open(2f, 800, 600, screen);
        session.PumpFrame();

        Assert.Equal((2f, 640f, 492f), Of(session.Window.Window));
    }

    [Fact]
    public void AnAppThatSaysNo_OpensAtTheUsualSize()
    {
        using var session = Open(textScale: 2f);
        session.Application.FollowsDesktopTextScale = false;
        session.PumpFrame();

        Assert.Equal((1f, 800f, 600f), Of(session.Window.Window));
        Assert.Equal(2f, session.Application.DesktopTextScale);   // still told
        Assert.Equal(1f, session.Application.CreateWindow("Second", 400, 300).DisplayScale);

        session.SetTextScale(1.5f);
        session.PumpFrame();
        Assert.Equal((1f, 800f, 600f), Of(session.Window.Window));
    }

    [Fact]
    public void SayingNoAndYes_WhileOpen_TakesEffectAtOnce()
    {
        using var session = Open();
        session.Window.SetRoot(TextElement.New("Files"));
        session.PumpFrame();   // on the screen: from here on it keeps its size
        session.SetTextScale(2f);
        session.PumpFrame();

        session.Application.FollowsDesktopTextScale = false;
        Assert.Equal((1f, 800f, 600f), Of(session.Window.Window));
        session.Application.FollowsDesktopTextScale = true;
        Assert.Equal((2f, 400f, 300f), Of(session.Window.Window));
    }

    /// <summary>Two people's wishes, the user's to the desktop and the user's to the app: both count,
    /// within the range the zoom has alone.</summary>
    [Theory]
    [InlineData(1.25f, 1.5f, 1.875f)]
    [InlineData(0.75f, 2f, 1.5f)]
    [InlineData(2f, 2.25f, 3f)]
    [InlineData(0.6f, 0.5f, 0.5f)]
    public void TheAppsZoom_IsMultiplied(float zoom, float textScale, float scale)
    {
        using var session = Open();
        var window = session.Window.Window;
        session.PumpFrame();
        window.UserScale = zoom;
        session.SetTextScale(textScale);
        session.PumpFrame();

        Assert.Equal(scale, window.DisplayScale, 0.0001f);
        Assert.Equal(zoom, window.UserScale);

        session.SetTextScale(1f);
        session.PumpFrame();
        Assert.Equal(zoom, window.DisplayScale, 0.0001f);
    }

    /// <summary>What a pointer hits is where it is drawn.</summary>
    [Fact]
    public void AClick_LandsOnWhatIsDrawnThere()
    {
        using var session = Open();
        int clicked = 0;
        var button = Button.New("Save").OnClick(_ => clicked++);
        session.Window.SetRoot(Flex.Column().Padding(20).Children(button));
        session.PumpFrame();
        session.SetTextScale(1.5f);
        session.PumpFrame();

        var box = button.WindowContentBox;
        session.Window.Click(box.X + box.Width / 2, box.Y + box.Height / 2);
        session.PumpFrame();

        Assert.Equal(1, clicked);
    }

    /// <summary>The same size again, as a phone says with every change of its configuration, lays
    /// nothing out.</summary>
    [Fact]
    public void AnotherSetting_LeavesTheSizeAlone()
    {
        using var session = Open(textScale: 1.5f);
        session.PumpFrame();
        int resized = 0;
        session.Window.Window.Resized += () => resized++;

        session.SetReducedMotion();
        session.PumpFrame();

        Assert.Equal(0, resized);
    }
}
