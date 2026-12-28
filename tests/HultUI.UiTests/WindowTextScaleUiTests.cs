using System.Runtime.InteropServices;
using HultUI.Core.Builders;
using HultUI.Core.Platform;
using HultUI.Core.Primitives;
using HultUI.Core.Rendering;
using HultUI.Core.Styling;
using HultUI.Platform.SDL3;
using Xunit;
using Xunit.Abstractions;

namespace HultUI.UiTests;

/// <summary>
/// The desktop's text size on real Windows windows, both frames: how large a window opens, what an
/// open one does, and the smallest size it may have. What SDL's dummy driver cannot show
/// (WindowTextScaleTests, HultUI.Platform.SDL3.Tests): that the custom frame does not add a caption's
/// height each time a size is set, that the whole frame stays on the screen, and what a maximized
/// window goes back to. The text size is the test's, not this machine's.
/// </summary>
[Collection("ui")]
public sealed class WindowTextScaleUiTests(ITestOutputHelper output)
{
    public static readonly TheoryData<WindowStyle> Styles = new() { WindowStyle.Borderless, WindowStyle.Default };

    private readonly TextSize _text = new();

    [UiTheory]
    [MemberData(nameof(Styles))]
    public void AWindowOpens_AsMuchLargerAsTheText(WindowStyle style)
    {
        using var guard = ForegroundGuard.Begin();
        _text.TextScale = 1.5f;
        using var app = Open(style, 400, 300);
        FirstFrame(app);

        float perUnit = app.PrimaryWindow.DisplayScale;
        Assert.Equal((400f, 300f), Units(app.PrimaryWindow));
        Assert.Equal(((int)MathF.Round(400 * perUnit), (int)MathF.Round(300 * perUnit)), Client(app.PrimaryWindow));
        app.FollowsDesktopTextScale = false;
        Assert.Equal(perUnit / 1.5f, app.PrimaryWindow.DisplayScale, 0.001f);
    }

    [UiTheory]
    [MemberData(nameof(Styles))]
    public void AWindowThatWouldBeLargerThanTheScreen_OpensInsideIt(WindowStyle style)
    {
        using var guard = ForegroundGuard.Begin();
        _text.TextScale = 2.25f;
        using var app = Open(style, 1600, 1000);
        FirstFrame(app);

        AssertInsideAWorkArea(app.PrimaryWindow);
    }

    [UiTheory]
    [MemberData(nameof(Styles))]
    public void AnOpenWindow_KeepsItsSizeAndPlace(WindowStyle style)
    {
        using var guard = ForegroundGuard.Begin();
        using var app = Open(style, 400, 300);
        var window = app.PrimaryWindow;
        var units = Units(window);
        window.SetMinimumSize(200, 150);
        FirstFrame(app);
        var before = Outer(window);
        Assert.Equal(units, Units(window));   // the limit added no caption

        _text.TextScale = 2f;
        _text.Changed();
        app.RunFrame(TimeSpan.FromMilliseconds(16));

        Assert.Equal(before, Outer(window));
        Assert.Equal((units.W / 2, units.H / 2), Units(window));
    }

    [UiTheory]
    [MemberData(nameof(Styles))]
    public void AnOpenWindow_SmallerThanItsNewMinimum_GrowsOnTheScreen(WindowStyle style)
    {
        using var guard = ForegroundGuard.Begin();
        var area = Monitors.WorkAreas()[0];
        using var app = Open(style, 400, 300);
        var window = app.PrimaryWindow;
        window.SetMinimumSize(360, 260);
        FirstFrame(app);
        var at = Outer(window);
        // In the lower right corner, where growing takes it off the screen.
        window.Placement = at with { X = (int)(area.X + area.Width) - at.Width, Y = (int)(area.Y + area.Height) - at.Height };
        app.RunFrame(TimeSpan.FromMilliseconds(16));

        _text.TextScale = 1.5f;
        _text.Changed();
        app.RunFrame(TimeSpan.FromMilliseconds(16));

        output.WriteLine($"{style}: {at} became {Outer(window)} on {area}");
        Assert.Equal((360f, 260f), Units(window));
        AssertInsideAWorkArea(window);
    }

    /// <summary>What an app does that saved its window's place, and opens at a larger text size.</summary>
    [UiTheory]
    [MemberData(nameof(Styles))]
    public void ASavedPlacement_KeepsItsSize_AndAMinimumThatIsLargerStaysOnTheScreen(WindowStyle style)
    {
        using var guard = ForegroundGuard.Begin();
        var area = Monitors.WorkAreas()[0];
        _text.TextScale = 1.5f;
        using var app = Open(style, 400, 300);
        var window = app.PrimaryWindow;
        window.SetMinimumSize(100, 100);
        var saved = new WindowPlacement((int)area.X + 50, (int)area.Y + 60, 640, 480, false);
        window.Placement = saved;
        FirstFrame(app);
        Assert.Equal(saved, Outer(window));

        window.SetMinimumSize(400, 300);
        window.Placement = saved with { Width = 200, Height = 200, X = (int)(area.X + area.Width) - 200, Y = (int)(area.Y + area.Height) - 200 };
        app.RunFrame(TimeSpan.FromMilliseconds(16));
        AssertInsideAWorkArea(window);
        Assert.Equal((400f, 300f), Units(window));
    }

    [UiTheory]
    [MemberData(nameof(Styles))]
    public void AMinimumLargerThanTheScreen_IsTheScreen(WindowStyle style)
    {
        using var guard = ForegroundGuard.Begin();
        _text.TextScale = 2.25f;
        using var app = Open(style, 1200, 900);
        app.PrimaryWindow.SetMinimumSize(1600, 1200);
        FirstFrame(app);

        AssertInsideAWorkArea(app.PrimaryWindow);
    }

    /// <summary>The least height a user can drag the window to: SDL's had a caption in it that the
    /// custom frame does not have.</summary>
    [UiTheory]
    [MemberData(nameof(Styles))]
    public void TheMinimum_IsWhatTheAppAskedFor_AsWindowsIsTold(WindowStyle style)
    {
        using var guard = ForegroundGuard.Begin();
        _text.TextScale = 1.5f;
        using var app = Open(style, 400, 300);
        var window = app.PrimaryWindow;
        window.SetMinimumSize(200, 150);
        FirstFrame(app);

        var outer = Outer(window);
        SetWindowPos(window.NativeHandle, 0, outer.X, outer.Y, 10, 10, 0x0014 /* SWP_NOZORDER | SWP_NOACTIVATE */);
        app.RunFrame(TimeSpan.FromMilliseconds(16));

        // A window has whole pixels: 150 units at a scale of 2.25 are 337.5 of them. The hair over
        // half a pixel is for the float.
        float halfPixel = 0.51f / window.DisplayScale;
        var (width, height) = Units(window);
        Assert.Equal(200f, width, halfPixel);
        Assert.Equal(150f, height, halfPixel);
    }

    [UiTheory]
    [MemberData(nameof(Styles))]
    public void AMaximizedWindow_StaysMaximized_AndGoesBackToItsSizeOrTheMinimum(WindowStyle style)
    {
        using var guard = ForegroundGuard.Begin();
        using var app = Open(style, 400, 300);
        var window = app.PrimaryWindow;
        window.SetMinimumSize(360, 260);
        FirstFrame(app);
        window.Maximize();
        app.RunFrame(TimeSpan.FromMilliseconds(16));
        app.RunFrame(TimeSpan.FromMilliseconds(16));
        var maximized = Outer(window);
        Assert.True(window.IsMaximized);

        _text.TextScale = 1.5f;
        _text.Changed();
        app.RunFrame(TimeSpan.FromMilliseconds(16));
        Assert.True(window.IsMaximized);
        Assert.Equal(maximized, Outer(window));

        window.Restore();
        for (int i = 0; i < 4; i++) app.RunFrame(TimeSpan.FromMilliseconds(16));
        output.WriteLine($"{style}: restored to {Outer(window)}, {Units(window)} units");
        Assert.False(window.IsMaximized);
        Assert.Equal((360f, 260f), Units(window));
        AssertInsideAWorkArea(window);
    }

    /// <summary>The desktop, as far as the platform asks it.</summary>
    private sealed class TextSize : IDesktopPreferences
    {
        private float _told = 1f;

        public Action? Wake { get; set; }
        public float TextScale { get; set; } = 1f;
        public bool ReducedMotion => false;
        public ContrastPreference Contrast => default;

        public void Start() => _told = TextScale;
        public void Changed() => Wake?.Invoke();
        public bool Update() => _told != (_told = TextScale);
        public void Dispose() { }
    }

    private Application Open(WindowStyle style, int width, int height)
    {
        var platform = new SdlWindowingPlatform(RendererKind.Default, false, TimeProvider.System, wake => { _text.Wake = wake; return _text; });
        var app = new Application(platform, "text size", width, height, style);
        app.SetRoot(Box.New().Background(new Color(40, 80, 120)).FlexGrow(1));
        return app;
    }

    private static void FirstFrame(Application app)
    {
        app.RunFrame(TimeSpan.FromMilliseconds(16));
        app.RunFrame(TimeSpan.FromMilliseconds(16));
        Assert.True(IsWindowVisible(app.PrimaryWindow.NativeHandle));
    }

    private void AssertInsideAWorkArea(Window window)
    {
        var o = Outer(window);
        output.WriteLine($"{o} on {string.Join(", ", Monitors.WorkAreas())}");
        // The standard frame's left, right and bottom resize borders are outside what is seen of it.
        DwmGetWindowAttribute(window.NativeHandle, 9 /* DWMWA_EXTENDED_FRAME_BOUNDS */, out var seen, 16);
        Assert.Contains(Monitors.WorkAreas(), a => seen.Left >= a.X && seen.Top >= a.Y
            && seen.Right <= a.X + a.Width && seen.Bottom <= a.Y + a.Height);
    }

    private static (float W, float H) Units(Window window) => (window.LayoutWidth, window.LayoutHeight);

    private static (int W, int H) Client(Window window)
    {
        GetClientRect(window.NativeHandle, out var r);
        return (r.Right - r.Left, r.Bottom - r.Top);
    }

    private static WindowPlacement Outer(Window window)
    {
        GetWindowRect(window.NativeHandle, out var r);
        return new WindowPlacement(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top, window.IsMaximized);
    }

    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }
    [DllImport("user32")] private static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int w, int h, uint flags);
    [DllImport("user32")] private static extern bool GetWindowRect(nint hwnd, out RECT rect);
    [DllImport("user32")] private static extern bool GetClientRect(nint hwnd, out RECT rect);
    [DllImport("user32")] private static extern bool IsWindowVisible(nint hwnd);
    [DllImport("dwmapi")] private static extern int DwmGetWindowAttribute(nint hwnd, int attribute, out RECT value, int size);
}
