using Android.App;
using Android.Content;
using Android.Database;
using Android.OS;
using Android.Provider;

namespace HultUI.Platform.Android;

/// <summary>
/// Android's side of <c>Application.DesktopReducedMotion</c>, <c>DesktopContrast</c> and
/// <c>DesktopTextScale</c>: read as the activity is made and again when one changes, and handed to
/// HultUI's windows (<see cref="global::HultUI.Platform.SDL3.PushedDesktopPreferences"/>).
/// <list type="bullet">
/// <item>"Remove animations" sets the animator duration scale to 0, as the developer options and the
/// battery saver of some phones can; its content observer tells of a change.</item>
/// <item>The contrast (Android 14 and later) runs from -1 to 1, 0 the standard: anything above it is
/// asking for more.</item>
/// <item>The font size is the configuration's; the activity is told of a change
/// (<see cref="HultUIActivity.ConfigurationChanges"/>).</item>
/// </list>
/// On Android's UI thread throughout.
/// </summary>
internal sealed class AndroidDesktopPreferences
{
    private readonly Activity _activity;
    private readonly AnimatorScaleObserver _observer;
    private readonly ContrastListener? _contrast;

    public AndroidDesktopPreferences(Activity activity)
    {
        _activity = activity;
        _observer = new AnimatorScaleObserver(this);
        if (Settings.Global.GetUriFor(Settings.Global.AnimatorDurationScale) is { } uri)
            activity.ContentResolver?.RegisterContentObserver(uri, false, _observer);
        if (OperatingSystem.IsAndroidVersionAtLeast(34) && activity.MainExecutor is { } executor
            && UiMode is { } uiMode)
            uiMode.AddContrastChangeListener(executor, _contrast = new ContrastListener(this));
        Read(activity.Resources?.Configuration);
    }

    private UiModeManager? UiMode => _activity.GetSystemService(Context.UiModeService) as UiModeManager;

    /// <summary>Reads all three and hands them over.</summary>
    public void Read(global::Android.Content.Res.Configuration? configuration)
    {
        bool still = Settings.Global.GetFloat(_activity.ContentResolver, Settings.Global.AnimatorDurationScale, 1f) == 0f;
        bool contrast = OperatingSystem.IsAndroidVersionAtLeast(34) && UiMode is { Contrast: > 0f };
        global::HultUI.Platform.SDL3.PushedDesktopPreferences.Push(still, contrast,
            configuration is { FontScale: > 0f and var scale } ? scale : 1f);
    }

    public void Destroyed()
    {
        _activity.ContentResolver?.UnregisterContentObserver(_observer);
        if (OperatingSystem.IsAndroidVersionAtLeast(34) && _contrast is not null)
            UiMode?.RemoveContrastChangeListener(_contrast);
    }

    private sealed class AnimatorScaleObserver(AndroidDesktopPreferences owner) : ContentObserver(new Handler(Looper.MainLooper!))
    {
        public override void OnChange(bool selfChange) => owner.Read(owner._activity.Resources?.Configuration);
    }

    [System.Runtime.Versioning.SupportedOSPlatform("android34.0")]
    private sealed class ContrastListener(AndroidDesktopPreferences owner) : Java.Lang.Object, UiModeManager.IContrastChangeListener
    {
        public void OnContrastChanged(float contrast) => owner.Read(owner._activity.Resources?.Configuration);
    }
}
