using Android.App;
using Android.Content;
using HultUI.Core.Platform;
using Log = Android.Util.Log;
using Uri = Android.Net.Uri;

namespace HultUI.Platform.Android;

/// <summary>
/// Android's notifications behind <c>Notifications.Default</c> (docs/design/NOTIFICATIONS.md §5).
/// Registered in every process by <see cref="HultUIInitializer"/>, so a receiver's process has it too.
/// </summary>
/// <remarks>
/// <para><b>Showing</b> is <c>NotificationManager.Notify(tag, 1, …)</c>: Android matches by tag, across
/// processes and runs, so the same tag replaces its notification and <c>Cancel(tag)</c> finds it.</para>
/// <para><b>Scheduling</b> keeps a list on disk (<see cref="NotificationStore"/>) and sets an alarm per
/// tag, aimed at <see cref="AlarmReceiver"/>; <see cref="RestoreReceiver"/> and every activity start set
/// them again (alarms vanish on reboot and force-stop).</para>
/// </remarks>
internal sealed class AndroidNotifier : NotifierBase
{
    /// <summary>The extra a tap's intent carries the tag in.</summary>
    internal const string TagExtra = "org.hultui.notification.tag";
    internal const string ChannelId = "hultui";
    private const string Scheme = "hultui-notification";
    private const int Id = 1;
    private const string LogTag = "HultUI";
    private const string Preferences = "org.hultui.notifications";
    private const string AskedKey = "asked";

    private readonly Context _context;

    public AndroidNotifier(Context context)
    {
        _context = context.ApplicationContext ?? context;
    }

    public override bool IsSupported => true;

    public override ScheduleSupport Scheduling =>
        ExactAlarms(_context) ? ScheduleSupport.WhenClosed : ScheduleSupport.WhenClosedApproximate;

    /// <summary>The tap's intent already brought the activity forward.</summary>
    protected override bool BringsWindowForward => false;

    public override NotificationPermission Permission => PermissionOf(_context);

    /// <summary>Android's question through HultUI.Permissions (docs/design/PERMISSIONS.md): from
    /// Android 13 the system's dialog, shown while an activity is on screen; before it, none. Then
    /// where it stands, read as <see cref="Permission"/> reads it.</summary>
    public override async Task<NotificationPermission> RequestPermissionAsync()
    {
        _context.GetSharedPreferences(Preferences, FileCreationMode.Private)?.Edit()?.PutBoolean(AskedKey, true)?.Apply();
        await Permissions.RequestAsync(AppPermission.Notifications);
        return Permission;
    }

    protected override void ShowCore(SystemNotification notification) => Post(_context, notification, Setup);

    protected override void ScheduleCore(SystemNotification notification, DateTimeOffset at)
    {
        // The list first: an alarm that fires finds its entry, or knows it was cancelled.
        NotificationStore.Put(_context, new(notification, at, Setup));
        SetAlarm(_context, notification.Tag, at);
    }

    protected override void CancelShownCore(string tag) => Manager(_context).Cancel(tag, Id);

    protected override void CancelScheduledCore(string tag)
    {
        NotificationStore.Remove(_context, tag);
        CancelAlarm(_context, tag);
    }

    protected override void CancelAllCore()
    {
        foreach (var entry in NotificationStore.All(_context)) CancelAlarm(_context, entry.Notification.Tag);
        NotificationStore.Clear(_context);
        Manager(_context).CancelAll();
    }

    // ──── What the receivers and the activity call, with only a Context ────

    /// <summary>A scheduled notification's alarm: shows it, unless it was cancelled since or the app's
    /// <see cref="AndroidNotifications.BeforeShowing"/> says it no longer applies.</summary>
    internal static void Fire(Context context, string tag)
    {
        if (NotificationStore.Take(context, tag) is { } entry) ShowIfWanted(context, entry);
    }

    /// <summary>Sets every scheduled notification's alarm again, and shows those that fell due while
    /// there was none (the phone was off, the app force-stopped). After a reboot, an update, exact alarms
    /// allowed, and each activity start.</summary>
    internal static void Restore(Context context)
    {
        try
        {
            var now = DateTimeOffset.UtcNow;
            foreach (var entry in NotificationStore.All(context))
            {
                if (entry.At > now) SetAlarm(context, entry.Notification.Tag, entry.At);
                else if (NotificationStore.Take(context, entry.Notification.Tag) is { } due) ShowIfWanted(context, due);
            }
        }
        catch (Exception e)
        {
            Log.Error(LogTag, "Notifications: the scheduled ones could not be restored: " + e);
        }
    }

    /// <summary>The tap's tag, if <paramref name="intent"/> is a tap on a notification: handed to the
    /// notifier, which keeps it until a handler subscribes. Taken off the intent, so a re-created
    /// activity doesn't deliver it twice.</summary>
    internal static void Tapped(Intent? intent)
    {
        if (intent?.GetStringExtra(TagExtra) is not { } tag) return;
        intent.RemoveExtra(TagExtra);
        Log.Info(LogTag, $"Notifications: tapped \"{tag}\"");
        if (Notifications.Default is AndroidNotifier notifier) notifier.OnActivated(tag);
    }

    internal static string TagOf(Uri data) => data.SchemeSpecificPart ?? "";

    private static void ShowIfWanted(Context context, NotificationStore.Entry entry)
    {
        bool wanted = true;
        if (AndroidNotifications.BeforeShowing is { } hook)
        {
            try
            {
                wanted = hook(context, entry.Notification, entry.At);
            }
            catch (Exception e)
            {
                // Shown anyway: a reminder lost to a bug in the check is worse than one too many.
                Log.Error(LogTag, $"Notifications: BeforeShowing failed for \"{entry.Notification.Tag}\": {e}");
            }
        }
        if (wanted) Post(context, entry.Notification, entry.Setup);
        else Log.Info(LogTag, $"Notifications: \"{entry.Notification.Tag}\" dropped by BeforeShowing");
    }

    private static void Post(Context context, SystemNotification notification, NotificationSetup setup)
    {
        var manager = Manager(context);
        // Made each time: idempotent, and it takes a renamed channel.
        manager.CreateNotificationChannel(new NotificationChannel(ChannelId, setup.ChannelName, NotificationImportance.Default));
        var builder = new Notification.Builder(context, ChannelId)
            .SetSmallIcon(SmallIcon(context, setup))
            .SetContentTitle(notification.Title)
            .SetContentText(notification.Body)
            .SetStyle(new Notification.BigTextStyle().BigText(notification.Body))
            .SetAutoCancel(true)
            .SetContentIntent(TapIntent(context, notification.Tag));
        if (setup.AccentColor is { } c) builder.SetColor(c.A << 24 | c.R << 16 | c.G << 8 | c.B);
        manager.Notify(notification.Tag, Id, builder.Build());
    }

    /// <summary>The app's own small icon by name (resource ids change between builds; a list saved
    /// before an update must still find it), else HultUI's bell, else the app's icon.</summary>
    private static int SmallIcon(Context context, NotificationSetup setup)
    {
        var resources = context.Resources!;
        if (setup.AndroidSmallIcon is { Length: > 0 } name)
        {
            int own = resources.GetIdentifier(name, "drawable", context.PackageName);
            if (own == 0) own = resources.GetIdentifier(name, "mipmap", context.PackageName);
            if (own != 0) return own;
        }
        int bell = resources.GetIdentifier("hultui_notification", "drawable", context.PackageName);
        return bell != 0 ? bell : context.ApplicationInfo!.Icon;
    }

    /// <summary>The app's launch intent with the tag: an extra to read, and a data URI of its own, so
    /// each tag gets a pending intent of its own rather than the last one's extras.</summary>
    private static PendingIntent TapIntent(Context context, string tag)
    {
        var launch = context.PackageManager!.GetLaunchIntentForPackage(context.PackageName!)
            ?? throw new InvalidOperationException("The app has no launcher activity for a tap to open.");
        launch.SetData(UriOf(tag));
        launch.PutExtra(TagExtra, tag);
        return PendingIntent.GetActivity(context, 0, launch, PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent)!;
    }

    private static Uri UriOf(string tag) => Uri.FromParts(Scheme, tag, null)!;

    private static PendingIntent? AlarmIntent(Context context, string tag, PendingIntentFlags flags)
    {
        var intent = new Intent(context, typeof(AlarmReceiver)).SetData(UriOf(tag));
        return PendingIntent.GetBroadcast(context, 0, intent, flags | PendingIntentFlags.Immutable);
    }

    private static void SetAlarm(Context context, string tag, DateTimeOffset at)
    {
        var alarms = Alarms(context);
        var pending = AlarmIntent(context, tag, PendingIntentFlags.UpdateCurrent)!;
        long when = at.ToUnixTimeMilliseconds();
        if (ExactAlarms(context)) alarms.SetExactAndAllowWhileIdle(AlarmType.RtcWakeup, when, pending);
        else alarms.SetAndAllowWhileIdle(AlarmType.RtcWakeup, when, pending);
    }

    private static void CancelAlarm(Context context, string tag)
    {
        if (AlarmIntent(context, tag, PendingIntentFlags.NoCreate) is not { } pending) return;
        Alarms(context).Cancel(pending);
        pending.Cancel();
    }

    /// <summary>Whether exact alarms may be set: always before Android 12; from it, when the app has
    /// <c>SCHEDULE_EXACT_ALARM</c> granted or <c>USE_EXACT_ALARM</c>.</summary>
    private static bool ExactAlarms(Context context) =>
        !OperatingSystem.IsAndroidVersionAtLeast(31) || Alarms(context).CanScheduleExactAlarms();

    private static NotificationPermission PermissionOf(Context context)
    {
        if (Manager(context).AreNotificationsEnabled()) return NotificationPermission.Allowed;
        // From Android 13 notifications are off until the person allows them: not asked yet reads Unknown.
        if (OperatingSystem.IsAndroidVersionAtLeast(33)
            && context.CheckSelfPermission(global::Android.Manifest.Permission.PostNotifications) != global::Android.Content.PM.Permission.Granted
            && context.GetSharedPreferences(Preferences, FileCreationMode.Private)?.GetBoolean(AskedKey, false) != true)
            return NotificationPermission.Unknown;
        return NotificationPermission.Denied;
    }

    private static NotificationManager Manager(Context context) =>
        (NotificationManager)context.GetSystemService(Context.NotificationService)!;

    private static AlarmManager Alarms(Context context) =>
        (AlarmManager)context.GetSystemService(Context.AlarmService)!;
}

/// <summary>Android's part of notifications that app code sets: a check before a scheduled one shows
/// (docs/design/NOTIFICATIONS.md §5.5).</summary>
public static class AndroidNotifications
{
    /// <summary>
    /// Asked in the alarm's receiver before a scheduled notification is posted; false drops it. For a
    /// change made elsewhere while the app was closed (a habit marked done on another device and synced).
    /// Runs on Android's main thread, in a process that may have no activity, within a receiver's time
    /// limit: keep it short. Set it in the app's <c>[Application]</c> subclass's <c>OnCreate</c>, which
    /// Android runs before any receiver. An exception shows the notification anyway.
    /// </summary>
    public static Func<Context, SystemNotification, DateTimeOffset, bool>? BeforeShowing { get; set; }
}

/// <summary>A scheduled notification's alarm. Fixed Java name: an alarm set before an update finds it
/// after one.</summary>
[BroadcastReceiver(Name = "org.hultui.notifications.AlarmReceiver", Exported = false)]
internal sealed class AlarmReceiver : BroadcastReceiver
{
    public override void OnReceive(Context? context, Intent? intent)
    {
        if (context is null || intent?.Data is not { } data) return;
        AndroidNotifier.Fire(context, AndroidNotifier.TagOf(data));
    }
}

/// <summary>Sets the scheduled notifications' alarms again after a reboot, an update, or exact alarms
/// being allowed. Exported for the system's broadcasts; anyone else's only sets them again.</summary>
[BroadcastReceiver(Name = "org.hultui.notifications.RestoreReceiver", Exported = true)]
[IntentFilter([Intent.ActionBootCompleted, Intent.ActionMyPackageReplaced,
    "android.app.action.SCHEDULE_EXACT_ALARM_PERMISSION_STATE_CHANGED"])]
internal sealed class RestoreReceiver : BroadcastReceiver
{
    public override void OnReceive(Context? context, Intent? intent)
    {
        if (context is null) return;
        Log.Info("HultUI", $"Notifications: restoring after {intent?.Action}");
        AndroidNotifier.Restore(context);
    }
}
