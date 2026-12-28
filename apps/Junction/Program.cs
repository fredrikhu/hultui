using HultUI;
using HultUI.Core.Localization;
using HultUI.Core.Primitives;
using HultUI.Core.Styling;
using Junction;
using Junction.Theme;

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
internal static class JunctionProgram
{
    [STAThread]
    private static void Main(string[] args)
    {
        JunctionLog.Start();

        // Settings load + git-root resolution touch no graphics state, so run them on a
        // worker while the main thread creates the window/GPU context (the bulk of
        // startup). SDL requires the window + event pump on the main thread, so the
        // graphics init itself can't move — but this GL-free work can, and it overlaps
        // almost entirely with the native init below.
        var settingsTask = System.Threading.Tasks.Task.Run(() =>
        {
            var settings = JunctionSettings.Load();
            IEnumerable<string> requestedPaths = args.Length > 0 ? args : settings.RepositoryPaths;
            var repoPaths = requestedPaths
                .Select(RepositoryPathResolver.FindGitRoot)
                .Where(path => path != null)
                .Select(path => path!)
                .Distinct()
                .ToList();

            if (repoPaths.Count == 0)
            {
                var fallback = RepositoryPathResolver.FindGitRoot(Environment.CurrentDirectory)
                               ?? RepositoryPathResolver.FindGitRoot(AppContext.BaseDirectory)
                               ?? ".";
                repoPaths.Add(fallback);
            }

            var activeIndex = args.Length > 0 ? 0 : settings.ActiveRepositoryIndex;
            settings.RepositoryPaths = repoPaths;
            settings.ActiveRepositoryIndex = activeIndex;
            if (args.Length > 0)
                settings.ActiveRepoPath = repoPaths[0];
            settings.Normalize();
            return (settings, repoPaths);
        });

        // The window's Wayland app_id and X11 class: how the desktop finds this app's
        // org.hultui.Junction.desktop (packaging/linux), for its icon and for activation.
        Application.SetAppMetadata("Junction", null, "org.hultui.Junction");

        // The Application ctor creates the SDL window + GL context + Skia GRContext
        // synchronously, on the main thread, concurrently with the settings worker.
        using var app = new Application("Junction", 1440, 900, WindowStyle.Borderless);
        app.Theme = Nocturne.ToHultTheme();
        Strings.Language = "en";   // what the app is written in, for a screen reader's voice
        // Opening a file, a folder or a merge request starts another program: on Wayland its window
        // comes to the front only on a token made from the click that started it, which takes
        // listening for them.
        if (OperatingSystem.IsLinux())
        {
            app.ActivationTokensEnabled = true;
            // The first open would read every installed program's file; a link opens on the UI thread.
            _ = System.Threading.Tasks.Task.Run(() => HultUI.Core.Platform.DesktopApps.Current);
        }

        #if !DEBUG
        // No developer surfaces in a shipped build: the element inspector (Ctrl+Shift+I),
        // the performance HUD (F12), and trace recording (F11) all stay dark. Debug builds
        // keep them, and HULTUI_TRACE still drives the trace capture below either way.
        // HULTUI_DEVTOOLS=1 lights them in a release build, for looking into a shipped
        // installer without rebuilding it.
        app.DevToolsHotkeysEnabled = Environment.GetEnvironmentVariable("HULTUI_DEVTOOLS") == "1";
        #endif

        var window = app.PrimaryWindow;
        // Floor the window size so the chrome never collapses. Below the compact-chrome
        // breakpoint (1140 dip of content) JunctionApp switches the toolbar/breadcrumb to
        // icon-only, which stays legible down to this minimum.
        window.SetMinimumSize(760, 540);
        window.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "junction.png"));

        // Join the worker — usually already finished under the native init, so this
        // blocks for ~0. (Any exception on the worker surfaces here.)
        var (settings, repoPaths) = settingsTask.Result;

        Console.WriteLine($"Opening {repoPaths.Count} repository/repositories:");
        foreach (var path in repoPaths)
            Console.WriteLine($"  {path}");

        // Open where it was closed. Recorded before the app's own teardown, while the native
        // window still exists to be asked.
        window.Placement = settings.WindowPlacement;
        window.Closed += () =>
        {
            settings.WindowPlacement = window.Placement;
            JunctionSettings.Save(settings);
        };

        var junction = new JunctionApp(app, window, settings);
        window.Closed += junction.Dispose;
        app.SetRoot(junction.Mount());

        // Scripted interaction, the same job as HULTUI_TRACE_MS below but for discrete actions:
        // JUNCTION_BENCH="Branches@4000,History@12000,row:5@20000,close@26000" is an input script
        // (HULTUI_INPUT_SCRIPT, docs/ENVIRONMENT.md) with Junction's own steps in it. Each step runs on
        // the main thread at its ms since launch. A view name switches tabs, "row:N" selects the Nth
        // branch row, "tree"/"flat" pick the ref presentation, "expand:all"/"expand:none" open or close
        // every branch folder; the framework's own steps send keys, the wheel, pointer moves, clicks and
        // text through the window's input path ("key:Down*30/80@14000"), "dump:<path>" writes the
        // window's boxes for aiming them, and "close" ends the run (flushing HULTUI_TRACE). Each step is
        // stamped into the trace as a Meta "ScriptStep" event, so captures need no wall-clock
        // correlation, and HULTUI_FRAME_TIMES logs every frame with the step it fell in. Exists because
        // there's no other way to drive an unfocused window: SDL drops posted keyboard/click messages,
        // and the chrome tabs expose no UIA invoke pattern.
        app.InputScriptSteps = junction.BenchStep;
        if (Environment.GetEnvironmentVariable("JUNCTION_BENCH") is { Length: > 0 } benchScript)
            app.StartInputScript(benchScript);

        // Trace-capture hook: with HULTUI_TRACE_MS set, drive continuous frames for that
        // long, then close the window so the normal shutdown flushes HULTUI_TRACE. The
        // window is otherwise dirty-driven (an idle repo view renders a handful of cold
        // startup frames and then stops), which is useless for steady-state GL numbers;
        // a self-re-registering post-frame callback keeps NeedsRender true so Render /
        // Flush / Present are exercised every frame. This is how automation grabs a
        // steady-state GL trace without interaction (SDL3/Wayland doesn't turn
        // SIGINT/SIGTERM into a clean quit, so a signal can't do the flush).
        if (int.TryParse(Environment.GetEnvironmentVariable("HULTUI_TRACE_MS"), out var traceMs) && traceMs > 0)
        {
            var deadline = Environment.TickCount64 + traceMs;
            void KeepRendering()
            {
                if (Environment.TickCount64 >= deadline) { window.Close(); return; }
                window.RequestPostFrameCallback(KeepRendering);
            }
            window.RequestPostFrameCallback(KeepRendering);
        }

        app.Run();
        // A "started" with no "closed" before the next one is a crash, native ones included.
        JunctionLog.Write("closed");
    }
}
