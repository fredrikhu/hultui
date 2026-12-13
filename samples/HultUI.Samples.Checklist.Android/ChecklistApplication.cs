using Android.App;
using Android.Runtime;
using HultUI;
using HultUI.Platform.Android;
using Log = Android.Util.Log;

// Reminders (docs/design/NOTIFICATIONS.md §5.2): HultUI's package asks for none of these itself.
// Android 13 and later ask the person before a notification shows ("Allow reminders" in the app);
// exact alarms let a reminder come at its minute with the app closed, and the boot permission
// brings scheduled ones back after a restart.
[assembly: UsesPermission("android.permission.POST_NOTIFICATIONS")]
[assembly: UsesPermission("android.permission.SCHEDULE_EXACT_ALARM")]
[assembly: UsesPermission("android.permission.RECEIVE_BOOT_COMPLETED")]

namespace ChecklistSample.Android;

/// <summary>
/// What Android runs first in every one of the app's processes, a receiver's with the app closed
/// too: where the list is, where the log goes, who the app is to the notification system, and what
/// a press on a reminder's button does with the app closed (docs/design/NOTIFICATION-BUTTONS.md §5.3).
/// A press on the widget with the app closed runs <see cref="TodayWidget.OnAction"/>, which finds the
/// list here as well.
/// </summary>
[Application(Label = "HultUI checklist", Icon = "@mipmap/checklist")]
public sealed class ChecklistApplication(nint handle, JniHandleOwnership ownership)
    : global::Android.App.Application(handle, ownership)
{
    /// <summary>The logcat tag the device checks read.</summary>
    public const string LogTag = "Checklist";

    public override void OnCreate()
    {
        base.OnCreate();
        ChecklistLog.Sink = line => Log.Info(LogTag, line);
        ChecklistStore.Default = new ChecklistStore(Path.Combine(FilesDir!.AbsolutePath, "checklist.txt"));
        Notifications.Configure(Reminders.Setup);
        AndroidNotifications.ButtonPressedWhileClosed = (context, press) =>
        {
            new ChecklistActions(ChecklistStore.Default, Notifications.Default).Handle(press, "the reminder, app closed");
            return Task.CompletedTask;
        };
    }
}
