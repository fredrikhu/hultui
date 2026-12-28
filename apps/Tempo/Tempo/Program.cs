using HultUI;
using HultUI.Core.Localization;
using Tempo;

internal static class TempoProgram
{
    // STA: the file dialogs and a file dragged in from Explorer are OLE, which wants it.
    [STAThread]
    private static void Main(string[] args)
    {
        var paths = args.Where(a => !a.StartsWith('-')).ToList();
        var settings = new TempoSettings();

        // One window: a second launch (a file opened from Explorer) hands its paths to the first,
        // so runs opened one at a time can still be compared.
        using var instance = OperatingSystem.IsWindows() || OperatingSystem.IsLinux()
            ? SingleInstance.Claim("Tempo")
            : null;
        if (instance is { IsFirst: false } && instance.Forward(args))
            return;

        Application.SetAppMetadata("Tempo", null, "org.hultui.Tempo");

        using var app = new Application("Tempo", 1280, 800);
        app.Theme = TempoApp.ThemeFor(settings.Data);
        Strings.Language = "en";   // what the app is written in, for a screen reader's voice

#if !DEBUG
        app.DevToolsHotkeysEnabled = Environment.GetEnvironmentVariable("HULTUI_DEVTOOLS") == "1";
#endif

        var window = app.PrimaryWindow;
        window.SetMinimumSize(640, 420);
        window.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "tempo.png"));
        window.Placement = settings.Data.WindowPlacement;
        window.Closed += () =>
        {
            settings.Data.WindowPlacement = window.Placement;
            settings.Save();
        };

        var tempo = new TempoApp(app, window, settings);
        app.SetRoot(tempo.Mount());
        if (paths.Count > 0) tempo.Open(paths);

        if (instance is { IsFirst: true })
            instance.Listen(launch =>
            {
                var forwarded = launch.Args.Where(a => !a.StartsWith('-')).Select(launch.FullPath).ToList();
                if (forwarded.Count > 0) tempo.Open(forwarded);
                window.Raise(launch.ActivationToken);
            });

        app.Run();
    }
}
