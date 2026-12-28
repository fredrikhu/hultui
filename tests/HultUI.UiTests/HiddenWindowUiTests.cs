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

    public enum State { Normal, Maximized, FullScreen, FullScreenFromMaximized, Minimized, MinimizedFromMaximized }

    public static TheoryData<WindowStyle, State> StylesAndStates()
    {
        var data = new TheoryData<WindowStyle, State>();
        foreach (var style in new[] { WindowStyle.Borderless, WindowStyle.Default })
            foreach (var state in Enum.GetValues<State>()) data.Add(style, state);
        return data;
    }

    /// <summary>A window on screen in the state.</summary>
    private static Rig In(State state, WindowStyle style)
    {
        var rig = new Rig(style);
        rig.Window.Placement = rig.Normal;
        rig.Run();
        if (state is State.Maximized or State.FullScreenFromMaximized or State.MinimizedFromMaximized)
        {
            rig.Window.Maximize();
            rig.Run();
        }
        if (state is State.FullScreen or State.FullScreenFromMaximized) rig.Window.SetFullscreen(true);
        if (state is State.Minimized or State.MinimizedFromMaximized) rig.Window.Minimize();
        rig.Run();
        Assert.Equal(state is State.Maximized, IsZoomed(rig.Hwnd));
        Assert.Equal(state is State.FullScreen or State.FullScreenFromMaximized, rig.Window.IsFullscreen);
        Assert.Equal(state is State.Minimized or State.MinimizedFromMaximized, IsIconic(rig.Hwnd));
        return rig;
    }

    [UiTheory]
    [MemberData(nameof(StylesAndStates))]
    public void TheWindow_ComesBackAsItWas_AndAMinimizedOneOpen(WindowStyle style, State state)
    {
        using var rig = In(state, style);
        var window = rig.Window;
        var rect = OuterRect(rig.Hwnd);

        for (int i = 0; i < 2; i++)
        {
            rig.HideAndShow();
            bool maximized = state is State.Maximized or State.MinimizedFromMaximized;
            Assert.Equal(maximized, IsZoomed(rig.Hwnd));
            if (window.IsFullscreen) Assert.Equal(rect, OuterRect(rig.Hwnd));
            else Assert.Equal(rig.Normal with { Maximized = maximized }, window.Placement);
            Assert.Equal(state is State.FullScreen or State.FullScreenFromMaximized, window.IsFullscreen);
        }

        window.SetFullscreen(false);
        rig.Run();
        Assert.Equal(state is State.Maximized or State.MinimizedFromMaximized or State.FullScreenFromMaximized, IsZoomed(rig.Hwnd));
        window.Restore();
        rig.Run();
        Assert.Equal(rig.Normal, window.Placement);
    }

    public enum Change { Maximize, Restore, Place, PlaceMaximized, FullScreen, Minimize }

    public static TheoryData<WindowStyle, State, Change> StylesStatesAndChanges()
    {
        var data = new TheoryData<WindowStyle, State, Change>();
        foreach (var style in new[] { WindowStyle.Borderless, WindowStyle.Default })
            foreach (var state in new[] { State.Normal, State.Maximized, State.FullScreenFromMaximized, State.MinimizedFromMaximized })
                foreach (var change in Enum.GetValues<Change>())
                    // Maximizing or restoring a full-screen window is nothing a hidden one does differently.
                    if (state != State.FullScreenFromMaximized || change is not (Change.Maximize or Change.Restore)) data.Add(style, state, change);
        return data;
    }

    [UiTheory]
    [MemberData(nameof(StylesStatesAndChanges))]
    public void WhatIsDoneToAHiddenWindow_ShowsWithIt_AndNotBefore(WindowStyle style, State state, Change change)
    {
        using var rig = In(state, style);
        var window = rig.Window;
        var moved = rig.Normal with { X = rig.Normal.X + 60, Width = 700 };
        bool full = state is State.FullScreenFromMaximized;
        rig.HideAndShow(() =>
        {
            switch (change)
            {
                case Change.Maximize: window.Maximize(); break;
                case Change.Restore: window.Restore(); break;
                case Change.Place: window.Placement = moved; break;
                case Change.PlaceMaximized: window.Placement = moved with { Maximized = true }; break;
                case Change.FullScreen: window.SetFullscreen(!full); break;
                case Change.Minimize: window.Minimize(); break;
            }
        });

        bool nowFull = change switch { Change.FullScreen => !full, Change.Minimize => full, _ => false };
        Assert.Equal(nowFull, window.IsFullscreen);
        bool maximized = change switch
        {
            Change.Maximize or Change.PlaceMaximized => true,
            Change.Place => false,
            Change.Restore => state is State.MinimizedFromMaximized,   // to what it was, as on screen
            _ => state is not State.Normal && !nowFull,
        };
        Assert.Equal(maximized, IsZoomed(rig.Hwnd));
        if (nowFull) return;
        var bounds = change is Change.Place or Change.PlaceMaximized ? moved : rig.Normal;
        Assert.Equal(bounds with { Maximized = maximized }, window.Placement);
    }

    /// <summary>The same placements with the window on screen, where they went wrong as well.</summary>
    [UiTheory]
    [InlineData(WindowStyle.Borderless, State.FullScreenFromMaximized, false)]
    [InlineData(WindowStyle.Borderless, State.FullScreenFromMaximized, true)]
    [InlineData(WindowStyle.Borderless, State.MinimizedFromMaximized, false)]
    [InlineData(WindowStyle.Borderless, State.MinimizedFromMaximized, true)]
    [InlineData(WindowStyle.Default, State.FullScreenFromMaximized, false)]
    [InlineData(WindowStyle.Default, State.FullScreenFromMaximized, true)]
    [InlineData(WindowStyle.Default, State.MinimizedFromMaximized, false)]
    [InlineData(WindowStyle.Default, State.MinimizedFromMaximized, true)]
    public void APlacementOnScreen_HoldsFromFullScreenAndMinimized(WindowStyle style, State state, bool maximized)
    {
        using var rig = In(state, style);
        var placement = rig.Normal with { X = rig.Normal.X + 60, Width = 700, Maximized = maximized };
        rig.Window.Placement = placement;
        rig.Run(8);
        Assert.False(IsIconic(rig.Hwnd));
        Assert.False(rig.Window.IsFullscreen);
        Assert.Equal(maximized, IsZoomed(rig.Hwnd));
        Assert.Equal(placement, rig.Window.Placement);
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
        QueryThreadCycleTime(GetCurrentThread(), out ulong before);
        var clock = Stopwatch.StartNew();
        platform.WaitForEvents(1000);
        QueryThreadCycleTime(GetCurrentThread(), out ulong after);
        double used = (after - before) / 1e6;
        output.WriteLine($"waited {clock.ElapsedMilliseconds} ms, used {used} million cycles");
        Assert.InRange(clock.ElapsedMilliseconds, 900, 3000);
        // SDL without any window looks once a millisecond, about 1 % of a core. In cycles: a thread's time
        // is counted in ticks of 15 ms, which a thousand short looks slip between.
        Assert.True(used < 5, $"the wait used {used} million cycles");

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
    [DllImport("kernel32")] private static extern bool QueryThreadCycleTime(nint thread, out ulong cycles);
}
