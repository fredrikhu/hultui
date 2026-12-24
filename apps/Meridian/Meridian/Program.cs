using HultUI;
using HultUI.Core.Localization;
using HultUI.Core.Styling;
using Meridian;
using Meridian.Theme;

internal static class Program
{
    // WebView2, the response pane's web preview on Windows, refuses any apartment but a
    // single-threaded one. Inert elsewhere.
    [STAThread]
    private static void Main()
    {
        // The window's Wayland app_id and X11 class: how the desktop finds this app's
        // org.hultui.Meridian.desktop (packaging/linux), for its icon and for activation.
        Application.SetAppMetadata("Meridian", null, "org.hultui.Meridian");

        // The Application ctor creates the SDL window + GL context + Skia GRContext
        // synchronously, on the main thread.
        using var app = new Application("Meridian", 1440, 900, WindowStyle.Borderless);
        app.Theme = Azimuth.ToHultTheme();
        Strings.Language = "en";   // what the app is written in, for a screen reader's voice

#if !DEBUG
        // No developer surfaces in a shipped build (inspector, perf HUD, trace hotkeys), unless
        // HULTUI_DEVTOOLS=1 asks for them — for looking into a shipped installer.
        app.DevToolsHotkeysEnabled = Environment.GetEnvironmentVariable("HULTUI_DEVTOOLS") == "1";
#endif

        var window = app.PrimaryWindow;
        // The bottom response pane's height floors are sized to fit this (MeridianApp.EditorMinHeight).
        window.SetMinimumSize(MeridianApp.MinWindowWidth, MeridianApp.MinWindowHeight);
        window.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "meridian.png"));

        var meridian = new MeridianApp(app, window);
        window.Closed += meridian.Dispose;
        app.SetRoot(meridian.Mount());

        app.Run();
    }
}
