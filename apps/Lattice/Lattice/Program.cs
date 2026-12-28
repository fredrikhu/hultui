using HultUI;
using HultUI.Core.Localization;
using Lattice;

internal static class LatticeProgram
{
    // STA: the file dialogs and a file dragged in from Explorer are OLE, which wants it.
    [STAThread]
    private static void Main(string[] args)
    {
        var path = args.FirstOrDefault(a => !a.StartsWith('-'));
        var settings = new LatticeSettings();

        // One window: a second launch (a solution opened from Explorer) hands its path to the first.
        using var instance = OperatingSystem.IsWindows() || OperatingSystem.IsLinux()
            ? SingleInstance.Claim("Lattice")
            : null;
        if (instance is { IsFirst: false } && instance.Forward(args))
            return;

        Application.SetAppMetadata("Lattice", null, "org.hultui.Lattice");

        using var app = new Application("Lattice", 1400, 860);
        app.Theme = LatticeApp.ThemeFor(settings.Data);
        Strings.Language = "en";   // what the app is written in, for a screen reader's voice

#if !DEBUG
        app.DevToolsHotkeysEnabled = Environment.GetEnvironmentVariable("HULTUI_DEVTOOLS") == "1";
#endif

        var window = app.PrimaryWindow;
        window.SetMinimumSize(720, 460);
        window.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "lattice.png"));
        window.Placement = settings.Data.WindowPlacement;

        var lattice = new LatticeApp(app, window, settings);
        window.Closed += () =>
        {
            lattice.Cancel();
            settings.Data.WindowPlacement = window.Placement;
            settings.Save();
        };
        app.SetRoot(lattice.Mount());
        if (path is not null) lattice.Open(path);

        if (instance is { IsFirst: true })
            instance.Listen(launch =>
            {
                var forwarded = launch.Args.FirstOrDefault(a => !a.StartsWith('-'));
                if (forwarded is not null) lattice.Open(launch.FullPath(forwarded));
                window.Raise(launch.ActivationToken);
            });

        app.Run();
    }
}
