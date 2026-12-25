using HultUI;
using HultUI.Core.Localization;
using HultUI.Core.Styling;
using VesperCommander;
using VesperCommander.Theme;

/// <summary>
/// The entry point is explicit, and STA, rather than top-level statements.
///
/// <para>Windows hands a .NET main thread the MTA apartment by default, and OLE refuses to
/// initialise on one — <c>OleInitialize</c> answers RPC_E_CHANGED_MODE. Everything that runs
/// through OLE is then unavailable for the life of the process: dragging files out to another
/// application above all, but the shell's own dialogs and menus are happier here too. Every
/// Windows desktop framework marks its entry point this way; the attribute is inert on Linux
/// and macOS, where SDL owns the thread on its own terms.</para>
/// </summary>
internal static class VesperProgram
{
    [STAThread]
    private static int Main(string[] args)
    {
        // Elevated worker mode: this process was re-launched with administrator/root rights to
        // perform one batch of file operations (see Elevation). It must run before anything else
        // — no window, no settings, no single-instance handshake — and exit with the outcome.
        if (args.Length >= 2 && args[0] == Elevation.WorkerFlag)
            return Elevation.RunWorker(args[1]);

        // The folder this launch wants to open: a directory argument, else the working directory.
        // A remote argument is taken without checking — Directory.Exists on an unreachable host
        // costs up to 21 seconds, and nothing is on screen yet to say why. The pane resolves it
        // and shows its own offline state. A local argument is checked as before: microseconds,
        // and it keeps "a file path falls back to the working directory" working.
        // A local one is made full here: it may be handed to a copy started somewhere else.
        var startPath = args.Length > 0 && PathProbe.IsRemote(args[0]) ? args[0]
            : args.Length > 0 && Directory.Exists(args[0]) ? Path.GetFullPath(args[0])
            : Directory.GetCurrentDirectory();

        // Single instance (Windows and Linux, when the option is on): a second launch hands its folder
        // to the running window, which opens it as a tab and comes forward, and exits. When the
        // running copy does not take it — hung, or closing — this launch opens a window of its own
        // rather than drop it.
        using var instance = (OperatingSystem.IsWindows() || OperatingSystem.IsLinux()) && SettingsStore.Load().SingleInstance
            ? SingleInstance.Claim("VesperCommander")
            : null;
        if (instance is { IsFirst: false } && instance.Forward([startPath]))
            return 0;

        // The window's Wayland app_id and X11 class: how the desktop finds this app's
        // org.hultui.VesperCommander.desktop (packaging/linux), for its icon and for activation.
        Application.SetAppMetadata("Vesper Commander", null, "org.hultui.VesperCommander");

        // The Application ctor creates the SDL window + GL context + Skia GRContext
        // synchronously on the main thread. Borderless: Vesper draws its own chrome
        // (the Nocturne shell is a rounded, bordered card).
        using var app = new Application("Vesper Commander", 1240, 820, WindowStyle.Borderless);
        app.Theme = Nocturne.ToHultTheme();
        Strings.Language = "en";   // what the app is written in, for a screen reader's voice
        // Enter, F4 and "Open with" start programs: on Wayland a program's window comes to the front
        // only on a token made from the key or click that started it, which takes listening for them.
        if (OperatingSystem.IsLinux())
        {
            app.ActivationTokensEnabled = true;
            // The first open or menu would read every installed program's file on the UI thread.
            _ = Task.Run(() => HultUI.Core.Platform.DesktopApps.Current);
        }

        #if !DEBUG
        // No developer surfaces in a shipped build: the element inspector (Ctrl+Shift+I),
        // the performance HUD (F12), and trace recording (F11) all stay dark. Vesper also
        // owns Ctrl+Shift+C for "copy as path", so leaving the framework's chords live has
        // already cost one binding once. Debug builds keep the lot, and HULTUI_DEVTOOLS=1
        // lights them in a release build for looking into a shipped installer.
        app.DevToolsHotkeysEnabled = Environment.GetEnvironmentVariable("HULTUI_DEVTOOLS") == "1";
        #endif

        var window = app.PrimaryWindow;
        // Floor the window so the two panes + preview never collapse below usability.
        window.SetMinimumSize(880, 560);

        var commander = new CommanderApp(app, window, startPath);
        window.Closed += commander.Dispose;
        app.SetRoot(commander.Mount());

        // Later launches' folders open as tabs, on the UI thread — including any that arrived
        // while this window was being built.
        if (instance is { IsFirst: true })
            instance.Listen(launch =>
            {
                // The launch's token is what lets the window come forward on Wayland.
                if (launch.Args.Count > 0) commander.OpenPathAsTab(launch.Args[0], launch.ActivationToken);
            });

        app.Run();
        return 0;

    }
}
