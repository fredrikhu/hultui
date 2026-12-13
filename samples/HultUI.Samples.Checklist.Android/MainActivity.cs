using Android.App;
using Android.Content;
using Android.OS;
using HultUI;
using HultUI.Core.Styling;
using HultUI.Platform.Android;
using Application = HultUI.Application;

namespace ChecklistSample.Android;

/// <summary>The app's activity: <see cref="HultUIActivity"/> runs <see cref="RunApp"/> on SDL's thread
/// once the surface exists. One activity per task, so a reminder's Open, its body or the widget's tap
/// comes back to the running app rather than starting a second one.</summary>
[Activity(Label = "HultUI checklist", Icon = "@mipmap/checklist", MainLauncher = true, Exported = true,
    Theme = HultUIActivity.DefaultTheme, ConfigurationChanges = HultUIActivity.ConfigurationChanges,
    LaunchMode = HultUIActivity.LaunchMode)]
public class MainActivity : HultUIActivity
{
    private static string? s_runWords;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
#if DEBUG
        // `adb shell am start -n org.hultui.samples.checklist/<activity> -e run "reset remind 2"`: the
        // device checks' steps (ChecklistScript), once per start from the command line. Not again when
        // Android rebuilds the activity from the intent that first started it.
        bool first = savedInstanceState is null
            && (Intent?.Flags & ActivityFlags.LaunchedFromHistory) is null or 0;
        s_runWords = first ? Intent?.GetStringExtra("run") : null;
#endif
        base.OnCreate(savedInstanceState);
    }

    protected override void RunApp()
    {
        using var app = new Application("HultUI checklist", 412, 915, WindowStyle.Borderless);
        var actions = new ChecklistActions(ChecklistStore.Default, Notifications.Default);
        var view = new ChecklistApp(actions, canPin: true);
        app.SetRoot(view.Mount());
        using var listening = view.Listen();
        actions.Replan();
        if (Interlocked.Exchange(ref s_runWords, null) is { } words)
            app.Post(() => ChecklistScript.Run(words.Split(' ', StringSplitOptions.RemoveEmptyEntries), actions));
        app.Run();
    }
}
