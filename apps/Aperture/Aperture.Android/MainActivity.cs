using Android.App;
using Android.Content;
using HultUI.Platform.Android;

// A Jellyfin server on the LAN is usually plain http:// (plan 20 §2, Network): Android 9 and later
// refuse cleartext unless the app allows it. The address is the user's to give, so it is allowed
// everywhere rather than for named hosts. The banner is what an Android TV's home screen shows for
// the app (320×180, drawn from the icon and the wordmark: Resources/drawable-xhdpi/banner.png).
[assembly: Application(Label = "Aperture", Icon = "@mipmap/aperture", Banner = "@drawable/banner",
    UsesCleartextTraffic = true)]

// The network. A Debug build has it without asking: .NET for Android adds INTERNET there for its
// debugger. A Release build gets only what the app asks for, and without this every connection
// fails (the first release build, 2026-12-02); android-release-smoke.ps1 checks it.
[assembly: UsesPermission(global::Android.Manifest.Permission.Internet)]

// One APK for phones, tablets and TVs: a TV has no touch screen, and Google Play and the TV's own
// installer take an app that asks for one as not for TVs; Leanback is there on a TV and nowhere else.
[assembly: UsesFeature("android.hardware.touchscreen", Required = false)]
[assembly: UsesFeature("android.software.leanback", Required = false)]

namespace Aperture.Android;

/// <summary>Aperture's activity: HultUIActivity runs <see cref="ApertureAndroid.Run"/> on SDL's
/// thread once the surface exists. The Leanback launcher filter puts it on an Android TV's home
/// screen, which lists only apps that have one (the Shield's is leanback-only). One activity per
/// task (<see cref="HultUIActivity.LaunchMode"/>): returning from the launcher resumes the film.</summary>
[Activity(Label = "Aperture", Icon = "@mipmap/aperture", MainLauncher = true, Exported = true,
    Theme = HultUIActivity.DefaultTheme, ConfigurationChanges = HultUIActivity.ConfigurationChanges,
    LaunchMode = HultUIActivity.LaunchMode)]
[IntentFilter([Intent.ActionMain], Categories = [Intent.CategoryLeanbackLauncher])]
public class MainActivity : HultUIActivity
{
    protected override void OnCreate(Bundle? savedInstanceState)
    {
#if DEBUG
        // `adb shell am start -S -n org.hultui.aperture/... -e demo 1`: a made-up library, no server.
        // Without -S (stop first), a running Aperture comes back as it was and these are not read.
        ApertureAndroid.Demo = Intent?.GetStringExtra("demo") == "1";
        // `-e env "K=V;K=V"`: environment variables for the run, as the spike takes them, for the
        // diagnostics HultUI reads there (HULTUI_MPV_LOG, HULTUI_FRAMELOG). CoreCLR on Android reads
        // no debug.mono.env. Quote the value for the device's shell, or its `;` ends the command.
        string env = Intent?.GetStringExtra("env") ?? "";
        foreach (var pair in env.Split(';', StringSplitOptions.RemoveEmptyEntries))
            if (pair.Split('=', 2) is [var key, var value]) Environment.SetEnvironmentVariable(key, value);
        // What those diagnostics write to stderr, which nothing reads on Android, into logcat.
        if (env.Length > 0) Console.SetError(new LogcatWriter());
#endif
        base.OnCreate(savedInstanceState);
    }

    protected override void RunApp() => ApertureAndroid.Run();
}
