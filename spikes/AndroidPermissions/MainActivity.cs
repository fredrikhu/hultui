using Android.App;
using Android.Content;
using HultUI.Platform.Android;

namespace AndroidPermissions;

/// <summary>
/// The checks' activity. <c>-e do &lt;steps&gt;</c> on <c>am start</c> runs steps once the app is up
/// (a fresh launch, or a new intent to the running one): see <see cref="PermApp.Run(string)"/>.
/// </summary>
[Activity(Label = "HultUI permissions", MainLauncher = true, Exported = true, Theme = HultUIActivity.DefaultTheme,
    ConfigurationChanges = HultUIActivity.ConfigurationChanges, LaunchMode = HultUIActivity.LaunchMode)]
public class MainActivity : HultUIActivity
{
    internal static MainActivity? Current;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        Current = this;
        PermApp.StartSteps = Intent?.GetStringExtra("do");
        base.OnCreate(savedInstanceState);
    }

    protected override void OnNewIntent(Intent? intent)
    {
        base.OnNewIntent(intent);
        if (intent?.GetStringExtra("do") is { } steps) PermApp.Post(steps);
    }

    protected override void RunApp() => PermApp.Main();
}
