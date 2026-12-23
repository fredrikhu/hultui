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
/// What an open window does when the scale of its display changes, both frames: it keeps its size in
/// layout units, so its content neither gains nor loses room. SDL and HultUI each give the window a new
/// size then, and SDL works both out with a standard caption, which the custom frame does not have: such
/// a window grew by two captions at each change.
/// </summary>
[Collection("ui")]
public sealed class DisplayScaleChangeUiTests(ITestOutputHelper output)
{
    public static readonly TheoryData<WindowStyle> Styles = new() { WindowStyle.Borderless, WindowStyle.Default };

    [UiDisplayScaleTheory]
    [MemberData(nameof(Styles))]
    public void AnOpenWindow_KeepsItsSizeInUnits(WindowStyle style)
    {
        using var guard = ForegroundGuard.Begin();
        using var display = new DisplayScale();
        display.Set(100);
        using var app = Open(style);
        var window = app.PrimaryWindow;
        Settle(app, 1f);
        Say("opened", window);

        foreach (int percent in new[] { 150, 100, 125, 175, 100 }.Where(p => p <= display.Most))
        {
            display.Set(percent);
            Settle(app, percent / 100f);
            Say($"{percent} %", window);
            Assert.Equal((400f, 300f), Units(window));
        }
    }

    /// <summary>The custom frame's alone: SDL holds a standard one at the minimum of the scale before, so
    /// it grows in units when the scale goes down.</summary>
    [UiDisplayScaleTheory]
    [InlineData(WindowStyle.Borderless)]
    public void AWindowAtItsMinimum_StaysAtIt(WindowStyle style)
    {
        using var guard = ForegroundGuard.Begin();
        using var display = new DisplayScale();
        display.Set(100);
        using var app = Open(style);
        var window = app.PrimaryWindow;
        window.SetMinimumSize(400, 300);
        Settle(app, 1f);
        Say("opened", window);

        foreach (int percent in new[] { 150, 100 })
        {
            display.Set(percent);
            Settle(app, percent / 100f);
            Say($"{percent} %", window);
            Assert.Equal((400f, 300f), Units(window));
        }
    }

    [UiDisplayScaleTheory]
    [MemberData(nameof(Styles))]
    public void AMaximizedWindow_FillsTheWorkArea(WindowStyle style)
    {
        using var guard = ForegroundGuard.Begin();
        using var display = new DisplayScale();
        display.Set(100);
        using var app = Open(style);
        var window = app.PrimaryWindow;
        Settle(app, 1f);
        window.Maximize();
        Settle(app, 1f);
        Say("maximized", window);

        display.Set(150);
        Settle(app, 1.5f);
        Say("150 %", window);
        Assert.True(window.IsMaximized);
        var area = Monitors.WorkAreas()[0];
        Assert.Equal((int)area.Width, Client(window).W);
        if (style == WindowStyle.Borderless) Assert.Equal((int)area.Height, Client(window).H);
    }

    /// <summary>A window that is not at its own size while the scale changes comes back at the pixel
    /// size it had, with either frame: smaller in units, but of the same shape, with no caption added.</summary>
    [UiDisplayScaleTheory]
    [InlineData(WindowStyle.Borderless, true)]
    [InlineData(WindowStyle.Borderless, false)]
    [InlineData(WindowStyle.Default, true)]
    [InlineData(WindowStyle.Default, false)]
    public void AMaximizedOrMinimizedWindow_ComesBackInTheSameShape(WindowStyle style, bool maximized)
    {
        using var guard = ForegroundGuard.Begin();
        using var display = new DisplayScale();
        display.Set(100);
        using var app = Open(style);
        var window = app.PrimaryWindow;
        Settle(app, 1f);
        if (maximized) window.Maximize(); else window.Minimize();
        Settle(app, 1f);

        display.Set(150);
        Settle(app, 1.5f);
        window.Restore();
        Settle(app, 1.5f);
        Say(maximized ? "back from maximized" : "back from minimized", window);
        Assert.True(window.LayoutWidth >= 200, $"{Units(window)}");
        Assert.Equal(300f / 400f, window.LayoutHeight / window.LayoutWidth, 3);
    }

    [UiDisplayScaleTheory]
    [MemberData(nameof(Styles))]
    public void AFullScreenWindow_CoversTheDisplay(WindowStyle style)
    {
        using var guard = ForegroundGuard.Begin();
        using var display = new DisplayScale();
        display.Set(100);
        using var app = Open(style);
        var window = app.PrimaryWindow;
        Settle(app, 1f);
        window.SetFullscreen(true);
        Settle(app, 1f);
        Say("full screen", window);
        var covers = Client(window);

        display.Set(150);
        Settle(app, 1.5f);
        Say("150 %", window);
        Assert.Equal(covers, Client(window));
    }

    /// <summary>A drag to a display at another scale: Windows asks first for the size the window will have
    /// there, and goes on dragging one of that size. The answer is the size that keeps the client area.</summary>
    [UiTheory]
    [MemberData(nameof(Styles))]
    public void TheSizeForAnotherScale_KeepsTheClientArea(WindowStyle style)
    {
        using var guard = ForegroundGuard.Begin();
        using var app = Open(style);
        var hwnd = app.PrimaryWindow.NativeHandle;
        uint now = GetDpiForWindow(hwnd), next = now == 144 ? 96u : 144u;
        GetWindowRect(hwnd, out var outer);
        var (width, height) = Client(app.PrimaryWindow);

        var size = new SIZE { Width = outer.Right - outer.Left, Height = outer.Bottom - outer.Top };
        Assert.Equal(1, SendMessageW(hwnd, 0x02E4 /* WM_GETDPISCALEDSIZE */, (nint)next, ref size));

        var frame = new RECT();
        const uint overlapped = 0x00CF0000;   // WS_OVERLAPPEDWINDOW
        AdjustWindowRectExForDpi(ref frame, overlapped, false, 0, next);
        int above = style == WindowStyle.Borderless ? 0 : -frame.Top;
        Assert.Equal((width + frame.Right - frame.Left, height + above + frame.Bottom), (size.Width, size.Height));
    }

    private static Application Open(WindowStyle style)
    {
        var platform = new SdlWindowingPlatform(RendererKind.Default, false, TimeProvider.System, _ => null);
        var app = new Application(platform, "display scale", 400, 300, style);
        app.SetRoot(Box.New().Background(new Color(40, 80, 120)).FlexGrow(1));
        return app;
    }

    /// <summary>Frames until the window has the scale and has been the same for half a second.</summary>
    private static void Settle(Application app, float scale)
    {
        var window = app.PrimaryWindow;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var (last, since) = (Outer(window), TimeSpan.Zero);
        while (window.DisplayScale != scale || clock.Elapsed - since < TimeSpan.FromMilliseconds(500))
        {
            Assert.True(clock.Elapsed < TimeSpan.FromSeconds(15), $"still at {window.DisplayScale}, waiting for {scale}");
            app.RunFrame(TimeSpan.FromMilliseconds(16));
            Thread.Sleep(10);
            if (Outer(window) is var outer && outer != last) (last, since) = (outer, clock.Elapsed);
        }
    }

    private void Say(string what, Window window) =>
        output.WriteLine($"{window.Style} {what}: units {Units(window)}, client {Client(window)}, outer {Outer(window)}");

    private static (float W, float H) Units(Window window) => (window.LayoutWidth, window.LayoutHeight);

    private static (int W, int H) Client(Window window)
    {
        GetClientRect(window.NativeHandle, out var r);
        return (r.Right - r.Left, r.Bottom - r.Top);
    }

    private static (int X, int Y, int W, int H) Outer(Window window)
    {
        GetWindowRect(window.NativeHandle, out var r);
        return (r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top);
    }

    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct SIZE { public int Width, Height; }
    [DllImport("user32")] private static extern bool GetWindowRect(nint hwnd, out RECT rect);
    [DllImport("user32")] private static extern bool GetClientRect(nint hwnd, out RECT rect);
    [DllImport("user32")] private static extern uint GetDpiForWindow(nint hwnd);
    [DllImport("user32")] private static extern bool AdjustWindowRectExForDpi(ref RECT rect, uint style, bool menu, uint exStyle, uint dpi);
    [DllImport("user32")] private static extern nint SendMessageW(nint hwnd, uint message, nint wParam, ref SIZE size);
}
