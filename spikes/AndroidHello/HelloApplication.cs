using Android.App;
using Android.Runtime;
using HultUI;
using HultUI.Platform.Android;
using HultUI.Samples.Notifications;
using Log = Android.Util.Log;

namespace AndroidHello;

/// <summary>
/// The spike's <c>[Application]</c>: what Android runs first in every process, a receiver's too. The
/// notifications sample's setup, so a notification posted from a receiver looks like the app's, and
/// its hook for a press on a button with the app closed (docs/design/NOTIFICATION-BUTTONS.md §5.3),
/// which runs the sample's shared press code after a short await, as an app's saving would.
/// </summary>
/// <remarks>A file <c>files/no-button-hook</c> (<c>run-as … touch files/no-button-hook</c>) leaves
/// the hook unset, for the check that such a press is logged and dropped.</remarks>
[Application]
public sealed class HelloApplication(nint handle, JniHandleOwnership ownership) : global::Android.App.Application(handle, ownership)
{
    public override void OnCreate()
    {
        // The widgets spike: how much of a receiver's cold start is the runtime and HultUI's provider.
        Log.Info(HelloApp.Tag, $"process: Application.OnCreate at {HelloWidget.SinceStart} ms after the process started (pid {Environment.ProcessId})");
        base.OnCreate();
        Notifications.Configure(NotificationsDemo.Setup);
        if (File.Exists(Path.Combine(FilesDir!.AbsolutePath, "no-button-hook")))
        {
            Log.Info(HelloApp.Tag, "notifications: no ButtonPressedWhileClosed set");
            return;
        }
        AndroidNotifications.ButtonPressedWhileClosed = async (context, press) =>
        {
            Log.Info(HelloApp.Tag, $"notifications: button {press.Tag} {press.ButtonId}, app closed, pid {Environment.ProcessId}");
            // An app's work here reads and writes its saved data; the await resumes on Android's main
            // thread through its looper, which the receiver left free.
            await Task.Delay(300);
            NotificationsDemo.HandlePress(press, Notifications.Default, line => Log.Info(HelloApp.Tag, "notifications: closed, " + line));
        };
    }
}
