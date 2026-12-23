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
/// The size and place a real Windows window opens with, both frames: the client area the app asked
/// for, where SDL put it. SDL makes room for a standard caption, which the custom frame gives to the
/// client area, so such a window opened a caption taller and its top that much higher. Run it at more
/// than one display scale: the numbers follow the monitor's.
/// </summary>
[Collection("ui")]
public sealed class WindowFirstSizeUiTests(ITestOutputHelper output)
{
    public static readonly TheoryData<WindowStyle> Styles = new() { WindowStyle.Borderless, WindowStyle.Default };

    [UiTheory]
    [MemberData(nameof(Styles))]
    public void AWindowOpens_WithTheClientSizeAskedFor(WindowStyle style)
    {
        using var guard = ForegroundGuard.Begin();
        using var app = Open(style, 400, 300);
        var window = app.PrimaryWindow;
        float scale = GetDpiForWindow(window.NativeHandle) / 96f;
        (int, int) asked = ((int)MathF.Round(400 * scale), (int)MathF.Round(300 * scale));
        output.WriteLine($"{style} at {scale}: client {Client(window)}, outer {Outer(window)}");

        Assert.Equal(asked, Size(Client(window)));   // before it shows
        FirstFrame(app);
        Assert.Equal(asked, Size(Client(window)));
        Assert.Equal((400f, 300f), (window.LayoutWidth, window.LayoutHeight));

        var second = app.CreateWindow("second", 500, 200, style);
        second.SetRoot(Box.New().FlexGrow(1));
        FirstFrame(app);
        Assert.Equal((500f, 200f), (second.LayoutWidth, second.LayoutHeight));
    }

    /// <summary>The caption goes from above the client area; the client area stays where it is.</summary>
    [UiFact]
    public void TheCustomFrame_OpensWhereTheStandardOneDoes()
    {
        using var guard = ForegroundGuard.Begin();
        var clients = new List<(int, int, int, int)>();
        foreach (var style in new[] { WindowStyle.Default, WindowStyle.Borderless })
        {
            using var app = Open(style, 400, 300);
            FirstFrame(app);
            clients.Add(Client(app.PrimaryWindow));
        }
        output.WriteLine(string.Join(", ", clients));
        Assert.Equal(clients[0], clients[1]);
    }

    /// <summary>In the middle of the display's work area, at a larger text size too, which gives the
    /// window its size, and its place, once more.</summary>
    [UiTheory]
    [InlineData(WindowStyle.Borderless, 1f)]
    [InlineData(WindowStyle.Borderless, 1.5f)]
    [InlineData(WindowStyle.Default, 1f)]
    [InlineData(WindowStyle.Default, 1.5f)]
    public void AWindowCentredOnADisplay_IsCentred(WindowStyle style, float textScale)
    {
        const string variable = "HULTUI_WINDOW_DISPLAY";
        var before = Environment.GetEnvironmentVariable(variable);
        Environment.SetEnvironmentVariable(variable, "0");
        try
        {
            using var guard = ForegroundGuard.Begin();
            using var app = Open(style, 400, 300, textScale);
            FirstFrame(app);

            var (x, y, w, h) = Client(app.PrimaryWindow);
            var area = Monitors.WorkAreas().Single(a => x >= a.X && x < a.X + a.Width && y >= a.Y && y < a.Y + a.Height);
            output.WriteLine($"{style}, text {textScale}: {(x, y, w, h)} on {area}");
            Assert.InRange(x + w / 2f - (area.X + area.Width / 2), -1, 1);
            Assert.InRange(y + h / 2f - (area.Y + area.Height / 2), -1, 1);
        }
        finally { Environment.SetEnvironmentVariable(variable, before); }
    }

    /// <summary>SDL keeps the same size in mind, so nothing it does later brings the caption back.</summary>
    [UiTheory]
    [MemberData(nameof(Styles))]
    public void TheSizeItOpenedWith_IsWhatItGoesBackTo(WindowStyle style)
    {
        using var guard = ForegroundGuard.Begin();
        using var app = Open(style, 400, 300);
        var window = app.PrimaryWindow;
        FirstFrame(app);
        var opened = Client(window);

        window.SetMinimumSize(200, 150);
        Frames(app);
        Assert.Equal(opened, Client(window));

        window.Maximize();
        Frames(app);
        Assert.True(window.IsMaximized);
        window.Restore();
        Frames(app);
        Assert.Equal(opened, Client(window));

        window.SetFullscreen(true);
        Frames(app);
        window.SetFullscreen(false);
        Frames(app);
        Assert.Equal(opened, Client(window));
    }

    /// <summary>What an app does that saves its window's place, one saved a caption taller included.</summary>
    [UiTheory]
    [MemberData(nameof(Styles))]
    public void ASavedPlacement_KeepsItsSize(WindowStyle style)
    {
        using var guard = ForegroundGuard.Begin();
        WindowPlacement saved;
        using (var first = Open(style, 400, 300))
        {
            FirstFrame(first);
            saved = first.PrimaryWindow.Placement!;
        }
        foreach (var placement in new[] { saved, saved with { Y = saved.Y - 31, Height = saved.Height + 31 } })
        {
            using var app = Open(style, 400, 300);
            app.PrimaryWindow.Placement = placement;
            FirstFrame(app);
            Assert.Equal(placement, app.PrimaryWindow.Placement);
            Assert.Equal((placement.X, placement.Y, placement.Width, placement.Height), Outer(app.PrimaryWindow));
        }
    }

    /// <summary>The text size is the test's, not this machine's.</summary>
    private static Application Open(WindowStyle style, int width, int height, float textScale = 1f)
    {
        var platform = new SdlWindowingPlatform(RendererKind.Default, false, TimeProvider.System, _ => new TextSize(textScale));
        var app = new Application(platform, "first size", width, height, style);
        app.SetRoot(Box.New().Background(new Color(40, 80, 120)).FlexGrow(1));
        return app;
    }

    private sealed class TextSize(float scale) : IDesktopPreferences
    {
        public float TextScale => scale;
        public bool ReducedMotion => false;
        public ContrastPreference Contrast => default;
        public void Start() { }
        public bool Update() => false;
        public void Dispose() { }
    }

    private static void FirstFrame(Application app)
    {
        Frames(app);
        Assert.True(IsWindowVisible(app.PrimaryWindow.NativeHandle));
    }

    private static void Frames(Application app)
    {
        for (int i = 0; i < 4; i++) app.RunFrame(TimeSpan.FromMilliseconds(16));
    }

    private static (int, int) Size((int X, int Y, int W, int H) rect) => (rect.W, rect.H);

    /// <summary>The client area, on the screen.</summary>
    private static (int X, int Y, int W, int H) Client(Window window)
    {
        GetClientRect(window.NativeHandle, out var r);
        var origin = new POINT();
        ClientToScreen(window.NativeHandle, ref origin);
        return (origin.X, origin.Y, r.Right - r.Left, r.Bottom - r.Top);
    }

    private static (int X, int Y, int W, int H) Outer(Window window)
    {
        GetWindowRect(window.NativeHandle, out var r);
        return (r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top);
    }

    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }
    [DllImport("user32")] private static extern bool GetWindowRect(nint hwnd, out RECT rect);
    [DllImport("user32")] private static extern bool GetClientRect(nint hwnd, out RECT rect);
    [DllImport("user32")] private static extern bool ClientToScreen(nint hwnd, ref POINT point);
    [DllImport("user32")] private static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32")] private static extern uint GetDpiForWindow(nint hwnd);
    [DllImport("user32")] private static extern int GetSystemMetrics(int index);
}
