using System.Diagnostics;
using System.Runtime.InteropServices;
using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Platform.SDL3;
using Xunit;
using Xunit.Abstractions;

namespace HultUI.UiTests;

/// <summary>
/// <see cref="TrayIcon"/> in Windows' own tray (plan 25, A8; docs/design/DESKTOP-INTEGRATION.md §4): the menu the
/// system draws, read from its handle while it is open, and a click and presses as the task bar and the
/// keyboard send them.
/// </summary>
[Collection("ui")] // one Application per process, and SDL is process-global
public sealed class TrayIconUiTests(ITestOutputHelper output)
{
    private const uint WM_TRAYICON = 0x0401, WM_LBUTTONUP = 0x0202, WM_CONTEXTMENU = 0x007B, WM_KEYDOWN = 0x0100, MN_GETHMENU = 0x01E1;
    private const int VK_RETURN = 0x0D, VK_ESCAPE = 0x1B, VK_DOWN = 0x28, VK_RIGHT = 0x27;

    [UiFact]
    public void TheSystemsMenu_IsTheApps_AndItsPressesRunInTheLoop()
    {
        using var guard = ForegroundGuard.Begin();
        using var app = new Application(new SdlWindowingPlatform(), "tray", 300, 200) { ExitMode = ExitMode.OnQuit };
        app.SetRoot(Box.New());
        var told = new List<string>();
        app.UnhandledException += e =>
        {
            told.Add($"{e.Source}: {e.Exception.Message}");
            e.Handled = true;
        };
        var ran = new List<string>();
        bool sound = true;
        int clicks = 0;
        Assert.True(TrayIcon.IsSupported);
        using var tray = new TrayIcon("no such file.png", "HultUI tray test")
        {
            Activated = () => clicks++,
            Menu = () =>
            [
                new() { Label = "Open & look", Action = () => ran.Add("open") },
                new() { Label = "Not now", IsDisabled = true },
                new() { Label = "Sound", IsChecked = sound, Action = () => sound = !sound },
                ContextMenuItem.Separator(),
                new() { Label = "Pause", Children = [new() { Label = "One hour", Action = () => ran.Add("one hour") }, new() { Label = "A day" }] },
                new() { Label = "Fail", Action = () => throw new InvalidOperationException("failed") },
            ],
        };
        for (int i = 0; i < 3; i++) app.RunFrame(TimeSpan.FromMilliseconds(16));
        nint hwnd = TrayWindow();

        // A click: the app's own, and no menu.
        SendMessageW(hwnd, WM_TRAYICON, 0, (nint)WM_LBUTTONUP);
        Assert.Equal(0, clicks);   // posted
        app.RunFrame(TimeSpan.Zero);
        Assert.Equal(1, clicks);

        Assert.Equal("Open && look | Not now (off) | Sound (on) | --- | Pause [One hour | A day] | Fail",
            Open(app, hwnd, VK_DOWN, VK_DOWN, VK_DOWN, VK_RETURN));   // Windows' arrow stops at a disabled item too
        Assert.Equal((false, 0), (sound, ran.Count));
        Assert.Equal("Open && look | Not now (off) | Sound | --- | Pause [One hour | A day] | Fail",
            Open(app, hwnd, VK_DOWN, VK_DOWN, VK_DOWN, VK_DOWN, VK_RIGHT, VK_RETURN));
        Assert.Equal(["one hour"], ran);
        Open(app, hwnd, VK_DOWN, VK_RETURN);
        Assert.Equal(["one hour", "open"], ran);
        Open(app, hwnd, VK_ESCAPE);
        Assert.Equal(2, ran.Count);

        Open(app, hwnd, VK_DOWN, VK_DOWN, VK_DOWN, VK_DOWN, VK_DOWN, VK_RETURN);
        Assert.Equal(["PostedWork: failed"], told);

        // No Activated: a click opens the menu.
        tray.Activated = null;
        Open(app, hwnd, WM_LBUTTONUP, [VK_DOWN, VK_RETURN]);
        Assert.Equal(3, ran.Count);

        tray.Dispose();
        Assert.Equal(0, FindTrayWindow());
    }

    /// <summary>Opens the menu as the task bar asks for it, reads it from another thread while the system's own
    /// loop runs it, sends it the keys, and runs what was posted.</summary>
    private string Open(Application app, nint hwnd, params int[] keys) => Open(app, hwnd, WM_CONTEXTMENU, keys);

    private string Open(Application app, nint hwnd, uint how, params int[] keys)
    {
        string seen = "";
        Exception? failure = null;
        uint pid = (uint)Environment.ProcessId;
        var reader = new Thread(() =>
        {
            try
            {
                var clock = Stopwatch.StartNew();
                nint popup;
                while ((popup = Popup(pid)) == 0)
                {
                    if (clock.Elapsed > TimeSpan.FromSeconds(5)) throw new TimeoutException("no menu opened");
                    Thread.Sleep(5);
                }
                seen = Describe(SendMessageW(popup, MN_GETHMENU, 0, 0));
                foreach (int key in keys)
                {
                    PostMessageW(hwnd, WM_KEYDOWN, key, 0);
                    Thread.Sleep(60);
                }
            }
            catch (Exception e)
            {
                failure = e;
                PostMessageW(hwnd, WM_KEYDOWN, VK_ESCAPE, 0);
            }
        });
        reader.Start();
        SendMessageW(hwnd, WM_TRAYICON, 100 << 16 | 100, (nint)how);   // returns when the menu closes
        reader.Join();
        Assert.Null(failure);
        output.WriteLine(seen);
        for (int i = 0; i < 2; i++) app.RunFrame(TimeSpan.Zero);
        return seen;
    }

    private static string Describe(nint menu)
    {
        const uint MF_BYPOSITION = 0x400, MF_GRAYED = 1, MF_CHECKED = 8, MF_SEPARATOR = 0x800;
        var items = new List<string>();
        for (int i = 0; i < GetMenuItemCount(menu); i++)
        {
            var text = new char[200];
            int length = GetMenuStringW(menu, (uint)i, text, text.Length, MF_BYPOSITION);
            uint state = GetMenuState(menu, (uint)i, MF_BYPOSITION);
            nint sub = GetSubMenu(menu, i);
            if (sub == 0 && (state & MF_SEPARATOR) != 0) items.Add("---");
            else items.Add(new string(text, 0, length)
                + (sub == 0 && (state & MF_CHECKED) != 0 ? " (on)" : "") + ((state & MF_GRAYED) != 0 ? " (off)" : "")
                + (sub != 0 ? $" [{Describe(sub)}]" : ""));
        }
        return string.Join(" | ", items);
    }

    private static nint TrayWindow()
    {
        nint hwnd = FindTrayWindow();
        Assert.NotEqual(0, hwnd);
        return hwnd;
    }

    private static nint FindTrayWindow() => Find("SDL_TRAY", (uint)Environment.ProcessId);

    private static nint Popup(uint pid) => Find("#32768", pid) is var h && h != 0 && IsWindowVisible(h) ? h : 0;

    private static nint Find(string cls, uint pid)
    {
        for (nint h = 0; (h = FindWindowExW(0, h, cls, null)) != 0;)
        {
            GetWindowThreadProcessId(h, out uint owner);
            if (owner == pid) return h;
        }
        return 0;
    }

    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern nint FindWindowExW(nint parent, nint after, string cls, string? name);
    [DllImport("user32")] private static extern uint GetWindowThreadProcessId(nint hwnd, out uint pid);
    [DllImport("user32")] private static extern nint SendMessageW(nint hwnd, uint message, nint w, nint l);
    [DllImport("user32")] private static extern bool PostMessageW(nint hwnd, uint message, nint w, nint l);
    [DllImport("user32")] private static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32")] private static extern int GetMenuItemCount(nint menu);
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern int GetMenuStringW(nint menu, uint item, char[] text, int size, uint flags);
    [DllImport("user32")] private static extern uint GetMenuState(nint menu, uint item, uint flags);
    [DllImport("user32")] private static extern nint GetSubMenu(nint menu, int position);
}
