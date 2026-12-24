using System.Diagnostics;
using System.Runtime.InteropServices;
using HultUI.Core.Builders;
using HultUI.Core.Platform;
using HultUI.Core.Primitives;
using HultUI.Core.Styling;
using HultUI.Platform.SDL3;
using Xunit;
using Xunit.Abstractions;

namespace HultUI.UiTests;

/// <summary>
/// <see cref="Window.Hide"/> and <see cref="Window.Show()"/> on a real window, both frames (plan 25, A8;
/// docs/design/DESKTOP-INTEGRATION.md §2): the state it comes back in, that nothing done to it meanwhile
/// shows it, the windows it owns, and an application with no window at all waiting without a spin.
/// </summary>
[Collection("ui")] // one Application per process, and SDL is process-global
public sealed class HiddenWindowUiTests(ITestOutputHelper output)
{
    public static readonly TheoryData<WindowStyle> Styles = new() { WindowStyle.Borderless, WindowStyle.Default };

    private static readonly TimeSpan Frame = TimeSpan.FromMilliseconds(16);

    private sealed class Rig : IDisposable
    {
        private readonly ForegroundGuard _guard = ForegroundGuard.Begin();
        public readonly Application App;
        public readonly Window Window;
        public readonly nint Hwnd;
        public readonly Rect Area = Monitors.WorkAreas()[0];
        public WindowPlacement Normal => new((int)Area.X + 80, (int)Area.Y + 80, 800, 600, false);

        public Rig(WindowStyle style)
        {
            App = new Application(new SdlWindowingPlatform(), "hidden window", 640, 480, style);
            App.SetRoot(Box.New().Background(new Color(40, 80, 120)).FlexGrow(1));
            Window = App.PrimaryWindow;
            Hwnd = Window.NativeHandle;
        }

        public void Run(int frames = 4)
        {
            for (int i = 0; i < frames; i++) App.RunFrame(Frame);
        }

        /// <summary>Hides it, looks at it for some frames, and shows it.</summary>
        public void HideAndShow(Action? whileHidden = null)
        {
            Window.Hide();
            Assert.True(Window.IsHidden);
            Assert.False(IsWindowVisible(Hwnd));
            Run();
            if (whileHidden is not null)
            {
                whileHidden();
                Assert.False(IsWindowVisible(Hwnd), "it showed");
                Run();
            }
            Assert.False(IsWindowVisible(Hwnd), "a frame showed it");
            Window.Show();
            Assert.False(IsWindowVisible(Hwnd), "shown before it was drawn");
            Run();
            Assert.False(Window.IsHidden);
            Assert.True(IsWindowVisible(Hwnd));
            Assert.False(IsCloaked(Hwnd));
            Assert.False(IsIconic(Hwnd));
        }

        public void Dispose()
        {
            App.Dispose();
            _guard.Dispose();
        }
    }

    [UiTheory]
    [MemberData(nameof(Styles))]
    public void TheWindow_ComesBackAsItWas(WindowStyle style)
    {
        using var rig = new Rig(style);
        var window = rig.Window;
        window.Placement = rig.Normal;
        rig.Run();

        rig.HideAndShow();
        Assert.Equal(rig.Normal, window.Placement);

        window.Maximize();
        rig.Run();
        Assert.True(IsZoomed(rig.Hwnd));
        rig.HideAndShow();
        Assert.True(IsZoomed(rig.Hwnd), "not maximized any more");
        Assert.Equal(rig.Normal with { Maximized = true }, window.Placement);

        window.SetFullscreen(true);
        rig.Run();
        var full = OuterRect(rig.Hwnd);
        rig.HideAndShow();
        Assert.True(window.IsFullscreen);
        Assert.Equal(full, OuterRect(rig.Hwnd));
        window.SetFullscreen(false);
        rig.Run();
        Assert.True(IsZoomed(rig.Hwnd));

        // Minimized from maximized: open, as it was before.
        window.Minimize();
        rig.Run();
        Assert.True(IsIconic(rig.Hwnd));
        rig.HideAndShow();
        Assert.True(IsZoomed(rig.Hwnd));

        window.Restore();
        rig.Run();
        Assert.Equal(rig.Normal, window.Placement);
        window.Minimize();
        rig.Run();
        rig.HideAndShow();
        Assert.False(IsZoomed(rig.Hwnd));
        Assert.Equal(rig.Normal, window.Placement);
    }

    [UiTheory]
    [MemberData(nameof(Styles))]
    public void WhatIsDoneToAHiddenWindow_ShowsWithIt_AndNotBefore(WindowStyle style)
    {
        using var rig = new Rig(style);
        var window = rig.Window;
        window.Placement = rig.Normal;
        rig.Run();

        rig.HideAndShow(window.Maximize);
        Assert.True(IsZoomed(rig.Hwnd), "not maximized");
        rig.HideAndShow(window.Restore);
        Assert.Equal(rig.Normal, window.Placement);

        var moved = rig.Normal with { X = rig.Normal.X + 60, Width = 700 };
        rig.HideAndShow(() => window.Placement = moved);
        Assert.Equal(moved, window.Placement);
        rig.HideAndShow(() => window.Placement = rig.Normal with { Maximized = true });
        Assert.True(IsZoomed(rig.Hwnd), "not maximized by its placement");
        Assert.Equal(rig.Normal with { Maximized = true }, window.Placement);

        rig.HideAndShow(() => window.SetFullscreen(true));
        Assert.True(window.IsFullscreen);
        rig.HideAndShow(() => window.SetFullscreen(false));
        Assert.False(window.IsFullscreen);
        Assert.True(IsZoomed(rig.Hwnd), "not maximized after full screen");

        rig.HideAndShow(window.Minimize);
    }

    [UiTheory]
    [MemberData(nameof(Styles))]
    public void HiddenBeforeItsFirstFrame_ItNeverShows_UntilAsked(WindowStyle style)
    {
        using var rig = new Rig(style);
        // Which is cloaked, not hidden, until the first frame.
        rig.Window.Placement = rig.Normal with { Maximized = true };
        rig.HideAndShow();
        Assert.True(IsZoomed(rig.Hwnd));
        Assert.Equal(rig.Normal with { Maximized = true }, rig.Window.Placement);
    }

    [UiFact]
    public void OwnedWindows_GoAndComeWithTheirOwner_ButForOneThatWasHiddenItself()
    {
        using var rig = new Rig(WindowStyle.Default);
        var owned = new List<Window>();
        for (int i = 0; i < 3; i++)
        {
            var tool = rig.App.CreateWindow($"tool {i}", 200, 100);
            tool.SetRoot(Box.New().Background(new Color(120, 80, 40)).FlexGrow(1));
            tool.Owner = rig.Window;
            owned.Add(tool);
        }
        rig.Run();
        Assert.All(owned, o => Assert.True(IsWindowVisible(o.NativeHandle)));
        owned[1].Hide();   // SDL's own hide of an owner stops at this one

        rig.Window.Hide();
        rig.Run();
        Assert.All(owned, o => Assert.False(IsWindowVisible(o.NativeHandle)));

        rig.Window.Show();
        rig.Run();
        Assert.Equal([true, false, true], owned.Select(o => IsWindowVisible(o.NativeHandle)));
        owned[1].Show();
        rig.Run();
        Assert.True(IsWindowVisible(owned[1].NativeHandle));
    }

    [UiFact]
    public void AnApplicationWithoutAWindow_WaitsForTheSystem_AndWakes()
    {
        using var guard = ForegroundGuard.Begin();
        var platform = new SdlWindowingPlatform();
        using var app = new Application(platform, "no window", 300, 200) { ExitMode = ExitMode.OnQuit };
        app.SetRoot(Box.New());
        app.RunFrame(Frame);
        app.PrimaryWindow.Close();
        app.RunFrame(Frame);
        Assert.True(app.IsRunning);
        Assert.Empty(app.Windows);

        platform.WaitForEvents(1);
        platform.PumpEvents(null);
        var before = ThreadTime();
        var clock = Stopwatch.StartNew();
        platform.WaitForEvents(1000);
        var used = ThreadTime() - before;
        output.WriteLine($"waited {clock.ElapsedMilliseconds} ms, used {used.TotalMilliseconds} ms");
        Assert.InRange(clock.ElapsedMilliseconds, 900, 3000);
        // SDL without any window looks once a millisecond, which is about 1 % of a core and more on battery.
        Assert.True(used < TimeSpan.FromMilliseconds(5), $"the wait used {used.TotalMilliseconds} ms");

        platform.PumpEvents(null);
        var wake = Task.Run(async () => { await Task.Delay(100); platform.Wake(); });
        clock.Restart();
        platform.WaitForEvents(10_000);
        Assert.True(clock.ElapsedMilliseconds < 5_000, "the wake did not end the wait");
        wake.Wait();

        // And a window again.
        var window = app.CreateWindow("again", 300, 200);
        window.SetRoot(Box.New());
        for (int i = 0; i < 3; i++) app.RunFrame(Frame);
        Assert.True(IsWindowVisible(window.NativeHandle));
    }

    private static TimeSpan ThreadTime()
    {
        GetThreadTimes(GetCurrentThread(), out _, out _, out long kernel, out long user);
        return TimeSpan.FromTicks(kernel + user);
    }

    private static WindowPlacement OuterRect(nint hwnd)
    {
        GetWindowRect(hwnd, out var r);
        return new(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top, false);
    }

    private static bool IsCloaked(nint hwnd) =>
        DwmGetWindowAttribute(hwnd, 14 /* DWMWA_CLOAKED */, out int cloaked, sizeof(int)) == 0 && cloaked != 0;

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    [DllImport("user32")] private static extern bool GetWindowRect(nint hwnd, out RECT rect);
    [DllImport("user32")] private static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32")] private static extern bool IsZoomed(nint hwnd);
    [DllImport("user32")] private static extern bool IsIconic(nint hwnd);
    [DllImport("dwmapi")] private static extern int DwmGetWindowAttribute(nint hwnd, int attribute, out int value, int size);
    [DllImport("kernel32")] private static extern nint GetCurrentThread();
    [DllImport("kernel32")] private static extern bool GetThreadTimes(nint thread, out long created, out long exited, out long kernel, out long user);
}
