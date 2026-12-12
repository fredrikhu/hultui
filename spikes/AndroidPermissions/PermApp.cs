using HultUI;
using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Primitives;
using SDL;
using Log = Android.Util.Log;
// Android's implicit usings bring Android.App, which has its own Application.
using Application = HultUI.Application;
using Button = HultUI.Core.Builders.Button;

namespace AndroidPermissions;

/// <summary>
/// Asks for permissions through <see cref="Permissions"/> and logs every answer, with the thread it
/// came back on, under the tag <see cref="Tag"/> for scripts/permissions-check.ps1. Buttons do the
/// same by hand.
/// </summary>
internal static class PermApp
{
    public const string Tag = "PermCheck";

    /// <summary>The steps of the launch's <c>-e do</c>, run once the first frame is up.</summary>
    public static string? StartSteps;

    private static Application? s_app;
    private static int s_uiThread;
    private static TextElement? s_status;

    public static void Main()
    {
        using var app = new Application("HultUI permissions", 400, 800);
        s_app = app;
        s_uiThread = Environment.CurrentManagedThreadId;
        s_status = Text.New("").FontSize(14f);
        var root = Flex.Column(gap: 10).Padding(16).Children(
            Text.New("Permissions").FontSize(24f).FlexShrink(0),
            Row("Microphone", AppPermission.Microphone),
            Row("Notifications", AppPermission.Notifications),
            Row("Camera (not declared)", AppPermission.Camera),
            Button.New("Microphone and notifications together").OnClick(_ => Run("both")),
            Button.New("SDL records, then HultUI asks").OnClick(_ => Run("sdl-then-mic")),
            Button.New("App settings").OnClick(_ => Run("settings")),
            s_status);
        app.SetRoot(root);
        if (StartSteps is { } steps) app.Post(() => Run(steps));
        Info("ready");
        app.Run();
        Info("app ended");
    }

    private static HultUI.Core.Elements.BoxElement Row(string label, AppPermission permission) =>
        Flex.Row(gap: 8).Children(
            Text.New(label).FontSize(16f).FlexGrow(1),
            Button.New("Check").OnClick(_ => Check(permission)),
            Button.New("Ask").OnClick(e => { _ = Ask(permission); }));

    /// <summary>Steps from a new intent, onto the UI thread.</summary>
    public static void Post(string steps) => s_app?.Post(() => Run(steps));

    /// <summary>
    /// Runs comma-separated steps: <c>check</c> (all three), <c>mic</c>, <c>notifications</c>,
    /// <c>camera</c>, <c>location</c> (an undeclared raw name), <c>both</c> (the microphone and
    /// notifications at once), <c>twice</c> (the microphone twice at once), <c>finish-mic</c> (asks for
    /// the microphone, then ends the activity with the question open), <c>sdl-mic</c> (SDL opens a
    /// recording device itself), <c>sdl-then-mic</c> (that, and HultUI asks 300 ms later),
    /// <c>mic-then-sdl</c> (HultUI asks, SDL records 1.5 s later, under HultUI's question),
    /// <c>sdl-and-mic</c> (both at once), and <c>settings</c>.
    /// </summary>
    public static void Run(string steps)
    {
        foreach (var step in steps.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            Info($"step {step}");
            switch (step)
            {
                case "check":
                    Check(AppPermission.Microphone);
                    Check(AppPermission.Notifications);
                    Check(AppPermission.Camera);
                    break;
                case "mic": _ = Ask(AppPermission.Microphone); break;
                case "notifications": _ = Ask(AppPermission.Notifications); break;
                case "camera": _ = Ask(AppPermission.Camera); break;
                case "location": _ = AskRaw("android.permission.ACCESS_FINE_LOCATION"); break;
                case "both":
                    _ = Ask(AppPermission.Microphone);
                    _ = Ask(AppPermission.Notifications);
                    break;
                case "twice":
                    _ = Ask(AppPermission.Microphone);
                    _ = Ask(AppPermission.Microphone);
                    break;
                case "finish-mic":
                    // The task RequestAsync returns, not Ask's: it completes even if the app's loop has
                    // ended, while the code after Ask's UI-thread await runs only if the loop is still
                    // running then (one API 29 run saw the loop end 1 ms after the answer).
                    Info($"request Microphone: asking (now {Permissions.Check(AppPermission.Microphone)})");
                    Permissions.RequestAsync(AppPermission.Microphone).ContinueWith(
                        t => Info($"finish-mic: task completed: {t.Result}"), TaskScheduler.Default);
                    Task.Delay(2500).ContinueWith(_ => MainActivity.Current?.RunOnUiThread(() =>
                    {
                        Info("finish-mic: finishing the activity with the question open");
                        MainActivity.Current?.Finish();
                    }));
                    break;
                case "sdl-mic": SdlRecord(); break;
                case "sdl-then-mic":
                    SdlRecord();
                    Task.Delay(300).ContinueWith(_ => s_app?.Post(() => _ = Ask(AppPermission.Microphone)));
                    break;
                case "mic-then-sdl":
                    _ = Ask(AppPermission.Microphone);
                    Task.Delay(1500).ContinueWith(_ => SdlRecord());
                    break;
                case "sdl-and-mic":
                    // SDL asks from its thread and HultUI from the UI thread at once: one of the two is
                    // cancelled by Android, as one question shows at a time.
                    SdlRecord();
                    _ = Ask(AppPermission.Microphone);
                    break;
                case "app-then-mic":
                    // The app's own RequestPermissions, and HultUI's request in the same turn of Android's
                    // main thread: the activity is still in front, so HultUI asks, and Android cancels it.
                    MainActivity.Current?.RunOnUiThread(() =>
                    {
                        MainActivity.Current.RequestPermissions(["android.permission.RECORD_AUDIO"], 77);
                        _ = Ask(AppPermission.Microphone);
                    });
                    break;
                case "settings":
                    Info($"open settings: {Permissions.OpenAppSettings(AppPermission.Microphone)}");
                    break;
                default: Info($"unknown step {step}"); break;
            }
        }
    }

    private static void Check(AppPermission permission) => Say($"check {permission} = {Permissions.Check(permission)}");

    private static async Task<PermissionStatus> Ask(AppPermission permission)
    {
        Info($"request {permission}: asking (now {Permissions.Check(permission)})");
        // A plain await on the UI thread: the code after it runs there. (After ConfigureAwait(false) it
        // would run on the thread pool: .NET never inlines such a continuation on a thread with a
        // synchronization context, which HultUI's UI thread has.)
        var status = await Permissions.RequestAsync(permission);
        Say($"request {permission} = {status} (ui thread {Environment.CurrentManagedThreadId == s_uiThread})");
        return status;
    }

    private static async Task AskRaw(string name)
    {
        var status = await Permissions.RequestAsync(name);
        Say($"request {name} = {status} (check {Permissions.Check(name)})");
    }

    /// <summary>
    /// SDL's own recording, which asks for RECORD_AUDIO itself and waits for the answer on the calling
    /// thread: on a worker, so the UI goes on.
    /// </summary>
    private static unsafe void SdlRecord()
    {
        new Thread(() =>
        {
            if (!SDL3.SDL_InitSubSystem(SDL_InitFlags.SDL_INIT_AUDIO))
            {
                Info($"sdl: audio did not start: {SDL3.SDL_GetError()}");
                return;
            }
            Info("sdl: opening the default recording device");
            var device = SDL3.SDL_OpenAudioDevice(SDL3.SDL_AUDIO_DEVICE_DEFAULT_RECORDING, null);
            if (device == 0)
            {
                Info($"sdl: recording refused: {SDL3.SDL_GetError()}");
                return;
            }
            Info($"sdl: recording device {device} open");
            SDL3.SDL_CloseAudioDevice(device);
        }) { IsBackground = true, Name = "sdl-record" }.Start();
    }

    private static void Say(string line)
    {
        Info(line);
        s_app?.Post(() => { if (s_status is not null) s_status.Content = line; });
    }

    private static void Info(string line) => Log.Info(Tag, line);
}
