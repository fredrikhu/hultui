using HultUI.Core.Platform;
using HultUI.Core.Rendering;
using HultUI.Core.Styling;
using SDL;
using Xunit;
using static SDL.SDL3;

namespace HultUI.Platform.SDL3.Tests;

/// <summary>
/// The desktop's text size on the real window class: what it does to the window's own size, and to the
/// smallest one. On SDL's dummy video driver, whose one screen is 1024 x 768 at a scale of 1. What
/// Windows' frames add is in HultUI.UiTests.
/// </summary>
[Collection(SdlDummyDriver.Collection)]
public sealed unsafe class WindowTextScaleTests : IDisposable
{
    private readonly SdlWindowingPlatform _platform;
    private readonly bool _anyWindowBefore = SDL3Window._anyWindowCreated;

    public WindowTextScaleTests()
    {
        SDL_SetHint(SDL_HINT_VIDEO_DRIVER, "dummy");
        Assert.True(SDL_Init(SDL_InitFlags.SDL_INIT_VIDEO), SDL_GetError());
        _platform = new SdlWindowingPlatform(RendererKind.Software, false, TimeProvider.System, _ => null);
    }

    public void Dispose()
    {
        _platform.Dispose();
        SDL3Window.ShutdownSDL();
        SDL3Window._anyWindowCreated = _anyWindowBefore;   // AppMetadataTests want a process with none
    }

    private SDL3Window Open(int width, int height) =>
        (SDL3Window)_platform.CreateWindow("text size", width, height, WindowStyle.Default);

    private static (int, int) Pixels(SDL3Window window) => (window.PixelWidth, window.PixelHeight);
    private static (float, float) Units(SDL3Window window) => (window.LayoutWidth, window.LayoutHeight);

    private static (int, int) Least(SDL3Window window)
    {
        int w, h;
        SDL_GetWindowMinimumSize(SDL_GetWindowFromID(window.WindowId), &w, &h);
        return (w, h);
    }

    [Fact]
    public void BeforeItShows_TheWindowGrowsWithTheText()
    {
        using var window = Open(400, 300);

        window.TextScale = 1.5f;

        Assert.Equal((600, 450), Pixels(window));
        Assert.Equal((400f, 300f), Units(window));
        Assert.Equal(1.5f, window.DisplayScale);
        Assert.Equal(1f, window.UserScale);
    }

    [Fact]
    public void ItGrowsNoLargerThanTheScreen_AndGoesBackToWhatWasAsked()
    {
        using var window = Open(800, 600);

        window.TextScale = 2f;
        Assert.Equal((1024, 768), Pixels(window));
        Assert.Equal((512f, 384f), Units(window));

        window.TextScale = 1f;   // the app says no, after the window was made
        Assert.Equal((800, 600), Pixels(window));
    }

    [Fact]
    public void OnceShown_ItKeepsItsSize()
    {
        using var window = Open(400, 300);
        window.EnsureShown();
        window.ResizePending = false;

        window.TextScale = 2f;

        Assert.Equal((400, 300), Pixels(window));
        Assert.Equal((200f, 150f), Units(window));
        Assert.True(window.ResizePending);   // laid out again
    }

    [Fact]
    public void TheMinimumSize_GrowsWithTheText_AndTakesTheWindowAlong()
    {
        using var window = Open(400, 300);
        window.SetMinimumSize(300, 200);
        window.EnsureShown();
        Assert.Equal((300, 200), Least(window));

        window.TextScale = 2f;

        Assert.Equal((600, 400), Least(window));
        Assert.Equal((600, 400), Pixels(window));
        Assert.Equal((300f, 200f), Units(window));

        window.TextScale = 1f;
        Assert.Equal((300, 200), Least(window));
        Assert.Equal((600, 400), Pixels(window));
    }

    /// <summary>A window that cannot be made as small as its screen has its edges outside it.</summary>
    [Fact]
    public void TheMinimumSize_IsNeverLargerThanTheScreen()
    {
        using var window = Open(400, 300);
        window.EnsureShown();
        window.SetMinimumSize(900, 600);
        Assert.Equal((900, 600), Least(window));

        window.TextScale = 2f;

        Assert.Equal((1024, 768), Least(window));
        window.SetMinimumSize(0, 0);
        Assert.Equal((0, 0), Least(window));
    }

    [Fact]
    public void TheMinimumSize_OfAWindowLargeEnough_LeavesItAlone()
    {
        using var window = Open(640, 480);
        window.EnsureShown();
        window.ResizePending = false;

        window.SetMinimumSize(300, 200);

        Assert.Equal((640, 480), Pixels(window));
        Assert.False(window.ResizePending);
    }

    /// <summary>Not on Windows, where a placement is the native window's and this driver has none.</summary>
    [Fact]
    public void APlacedWindow_KeepsTheSizeItWasGiven_InsideItsScreen()
    {
        if (OperatingSystem.IsWindows()) return;
        using var window = Open(400, 300);
        window.Placement = new WindowPlacement(500, 350, 500, 400, false);

        window.TextScale = 1.5f;
        Assert.Equal((500, 400), Pixels(window));

        window.SetMinimumSize(400, 300);   // 600 x 450 at this size of text
        Assert.Equal((600, 450), Pixels(window));
        Assert.Equal(new WindowPlacement(1024 - 600, 768 - 450, 600, 450, false), window.Placement);
    }
}

/// <summary>
/// The same on the drivers of a Linux desktop, with a window that is never shown. On X11 the text size is
/// in the display's scale already (GNOME writes it into <c>Xft.dpi</c>), so it must not count again. Only
/// where the machine has such a desktop: WSL does, CI's Linux does not.
/// </summary>
[Collection(SdlDummyDriver.Collection)]
public sealed class WindowTextScaleOnLinuxTests
{
    [Theory]
    [InlineData("x11", "DISPLAY", 1f)]
    [InlineData("wayland", "WAYLAND_DISPLAY", 1.5f)]
    public void TheTextSize_CountsOnce(string driver, string display, float factor)
    {
        if (!OperatingSystem.IsLinux() || string.IsNullOrEmpty(Environment.GetEnvironmentVariable(display))) return;
        bool anyWindowBefore = SDL3Window._anyWindowCreated;
        SDL_SetHint(SDL_HINT_VIDEO_DRIVER, driver);
        if (!SDL_Init(SDL_InitFlags.SDL_INIT_VIDEO)) return;   // the variable names a display that is not there
        try
        {
            using var platform = new SdlWindowingPlatform(RendererKind.Software, false, TimeProvider.System, _ => null);
            using var window = (SDL3Window)platform.CreateWindow("text size", 400, 300, WindowStyle.Default);
            Assert.Equal(driver, window.WindowSystem);
            float before = window.DisplayScale;

            window.TextScale = 1.5f;

            Assert.Equal(before * factor, window.DisplayScale, 0.001f);
            Assert.Equal(factor, window.TextScale);
            Assert.Equal((400f, 300f), (window.LayoutWidth, window.LayoutHeight));
        }
        finally
        {
            SDL3Window.ShutdownSDL();
            SDL3Window._anyWindowCreated = anyWindowBefore;
        }
    }
}
