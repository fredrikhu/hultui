using Android.App;
using HultUI.Platform.Android;

namespace AndroidHello;

/// <summary>
/// The spike's activity, on HultUI.Platform.Android's <see cref="HultUIActivity"/>, which does
/// what this file used to: SDL's entry, the focus highlight, the platform's services
/// (docs/design/ANDROID-PLATFORM.md §2). What is left is reading the spike's experiment switches.
/// </summary>
[Activity(Label = "HultUI spike", MainLauncher = true, Exported = true, Theme = HultUIActivity.DefaultTheme,
    ConfigurationChanges = HultUIActivity.ConfigurationChanges, LaunchMode = HultUIActivity.LaunchMode)]
public class MainActivity : HultUIActivity
{
    protected override void OnCreate(Bundle? savedInstanceState)
    {
        // Spike switches, from `adb shell am start -S ... -e renderer software -e rebind 0`. -S stops
        // a running spike first; without it the running one comes back and these are not read.
        HelloApp.Renderer = Intent?.GetStringExtra("renderer");
        HelloApp.Rebind = Intent?.GetStringExtra("rebind") != "0";
        HelloApp.RedrawAfterMs = int.TryParse(Intent?.GetStringExtra("redraw"), out int ms) ? ms : 0;
        HelloApp.BlockOnPause = Intent?.GetStringExtra("block") != "0";
        HelloApp.Ticker = Intent?.GetStringExtra("ticker") != "0";
        // A tap on one of the notifications sample's notifications starts the spike with no switches:
        // the sample then, so the tap reaches its handler.
        HelloApp.Sample = Intent?.GetStringExtra("sample")
            ?? (Intent?.HasExtra("org.hultui.notification.tag") == true ? "notifications" : null);
        // Once per start from the command line: not again when Android rebuilds the activity from the
        // intent that first started it (its process ended in the background, or it came back from the
        // recent apps), which would run them a second time.
        bool first = savedInstanceState is null
            && (Intent?.Flags & Android.Content.ActivityFlags.LaunchedFromHistory) is null or 0;
        HelloApp.RunWords = first ? Intent?.GetStringExtra("run") : null;
        HelloApp.AskOnStart = first && Intent?.GetStringExtra("ask") == "1";
        // The video sample (plan 20 phase 5): a file to play, and mpv's switches as environment
        // variables, "HULTUI_MPV_HWDEC=mediacodec-copy;HULTUI_MPV_LOG=info".
        HelloApp.VideoFile = Intent?.GetStringExtra("file");
        foreach (var pair in (Intent?.GetStringExtra("env") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
            if (pair.Split('=', 2) is [var key, var value]) Environment.SetEnvironmentVariable(key, value);
        // The widgets spike (HelloWidget): a tap on the widget that started the app, and `-e widget pin`,
        // which asks the launcher to put the widget on the home screen once the activity is in front.
        if (first) LogWidgetOpen(Intent);
        bool pin = first && Intent?.GetStringExtra("widget") == "pin";
        base.OnCreate(savedInstanceState);
        if (pin) new Android.OS.Handler(Android.OS.Looper.MainLooper!).PostDelayed(() => HelloWidget.RequestPin(this), 1500);
        // `-e widget pin-checklist`: the same through HultUI's Widgets.RequestPin (ChecklistWidget).
        if (first && Intent?.GetStringExtra("widget") == "pin-checklist")
            new Android.OS.Handler(Android.OS.Looper.MainLooper!).PostDelayed(
                () => Android.Util.Log.Info(HelloApp.Tag, $"checklist: RequestPin {HultUI.Widgets.RequestPin<ChecklistWidget>()}"), 1500);
    }

    protected override void OnNewIntent(Android.Content.Intent? intent)
    {
        LogWidgetOpen(intent);
        base.OnNewIntent(intent);
    }

    private static void LogWidgetOpen(Android.Content.Intent? intent)
    {
        if (intent?.GetStringExtra(HelloWidget.OpenExtra) is { } what)
            Android.Util.Log.Info(HelloApp.Tag, $"widget: opened the app from {what}, {HelloWidget.SinceStart} ms after the process started");
    }

    /// <summary>Runs on SDL's thread once the surface exists.</summary>
    protected override void RunApp() => HelloApp.Run();
}
