using System.Runtime.InteropServices;
using HultUI.Core.Platform;
using HultUI.Core.Rendering;
using SDL;
using Xunit;
using static SDL.SDL3;

namespace HultUI.Platform.SDL3.Tests;

/// <summary>
/// The desktop's preferences on their way to the app: a change ends the loop's wait and is told once from
/// the pump. And Windows' own, read from the desktop the tests run on, which no test changes; that
/// a change there arrives was seen in a virtual machine (plan 25, step 2.8).
/// </summary>
[Collection(SdlDummyDriver.Collection)]
public sealed class DesktopPreferencesTests : IDisposable
{
    public DesktopPreferencesTests()
    {
        SDL_SetHint(SDL_HINT_VIDEO_DRIVER, "dummy");
        Assert.True(SDL_Init(SDL_InitFlags.SDL_INIT_VIDEO), SDL_GetError());
    }

    public void Dispose()
    {
        PushedDesktopPreferences.Push(false, false, 1f);
        SDL_Quit();
    }

    [Fact]
    public void AChange_EndsTheWait_AndIsToldOnceFromThePump()
    {
        using var platform = new SdlWindowingPlatform(RendererKind.Default, false, TimeProvider.System, wake => new PushedDesktopPreferences(wake));
        platform.Preferences!.Start();
        var told = new List<(bool, bool, float, int)>();
        platform.Changed += () => told.Add((platform.ReducedMotion, platform.Contrast.IsHigh, platform.TextScale, Environment.CurrentManagedThreadId));
        platform.PumpEvents(null);
        Assert.Empty(told);

        var other = new Thread(() =>
        {
            Thread.Sleep(100);
            PushedDesktopPreferences.Push(true, false, 1f);
            PushedDesktopPreferences.Push(true, true, 1.3f);
        });
        other.Start();
        platform.WaitForEvents(10_000);
        other.Join();
        Assert.False(platform.ReducedMotion);   // the app sees it from the pump on, not under its feet
        platform.PumpEvents(null);
        platform.PumpEvents(null);
        Assert.Equal([(true, true, 1.3f, Environment.CurrentManagedThreadId)], told);

        PushedDesktopPreferences.Push(true, true, 1.3f);   // the same again
        platform.PumpEvents(null);
        Assert.Single(told);
    }

    [Fact]
    public void Windows_IsReadAsItIs()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var preferences = new WindowsDesktopPreferences(() => { });

        int animations = 1;
        Assert.True(SystemParametersInfoW(0x1042, 0, ref animations, 0));
        Assert.Equal(animations == 0, preferences.ReducedMotion);
        // The settings page writes the size here as a percentage, and nothing when it was never moved.
        int percent = Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Accessibility", "TextScaleFactor", null) as int? ?? 100;
        Assert.Equal(percent / 100f, preferences.TextScale, 0.001f);
        Assert.Equal(preferences.Contrast.IsHigh, preferences.Contrast.Colors is not null);
    }

    /// <summary>The broadcasts reach a window nobody sees, and a broadcast that changed nothing of ours
    /// (Windows sends them for much else) tells the app nothing.</summary>
    [Theory]
    [InlineData(0x001A)]   // WM_SETTINGCHANGE
    [InlineData(0x0015)]   // WM_SYSCOLORCHANGE
    [InlineData(0x031A)]   // WM_THEMECHANGED
    public void Windows_ABroadcast_CallsBack(int message)
    {
        if (!OperatingSystem.IsWindows()) return;
        int called = 0;
        var preferences = new WindowsDesktopPreferences(() => called++);
        _ = (preferences.ReducedMotion, preferences.Contrast, preferences.TextScale);
        preferences.Start();
        Assert.NotEqual(0, preferences.Window);
        Assert.Equal(0, GetParent(preferences.Window));   // top level: broadcasts go to no other
        Assert.False(IsWindowVisible(preferences.Window));

        called = 0;
        SendMessageW(preferences.Window, (uint)message, 0, 0);
        Assert.Equal(1, called);
        Assert.False(preferences.Update());
        SendMessageW(preferences.Window, 0x0400, 0, 0);    // WM_USER: not one of them
        Assert.Equal(1, called);

        nint window = preferences.Window;
        preferences.Dispose();
        Assert.False(IsWindow(window));
    }

    [DllImport("user32")] private static extern bool SystemParametersInfoW(uint action, uint param, ref int value, uint update);
    [DllImport("user32")] private static extern nint SendMessageW(nint window, uint message, nint wParam, nint lParam);
    [DllImport("user32")] private static extern nint GetParent(nint window);
    [DllImport("user32")] private static extern bool IsWindowVisible(nint window);
    [DllImport("user32")] private static extern bool IsWindow(nint window);
}
