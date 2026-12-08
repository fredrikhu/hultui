using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Graphics.Drawables;
using Android.OS;
using Android.Util;
using Aperture.Core.Downloads;

namespace Aperture.Android;

/// <summary>
/// The download service (docs/design/OFFLINE-DOWNLOADS.md §4): a foreground service of type
/// <c>dataSync</c> that runs while the queue has work it can do on its own, so Android keeps the
/// process, and with it the queue, alive with the screen off, Aperture in the background, or its
/// window swiped away. It downloads nothing itself: the queue runs in the process as on the desktop,
/// and this shows its notification ("Downloading · 42 %", with Pause; a tap opens the Downloads page).
///
/// <para>Started from the queue's word (<see cref="Show"/>), and stopped by itself once that word is
/// "nothing waits" or a wait only the viewer can end (sign in, make room, open Aperture), which it
/// leaves behind as a plain notification. Not sticky: after the process dies, the queue continues
/// when Aperture next opens.</para>
/// </summary>
[Service(Exported = false, ForegroundServiceType = ForegroundService.TypeDataSync)]
public sealed class DownloadService : Service
{
    private const int NoticeId = 4101;
    private const int LastWordId = 4102;
    private const string Channel = "downloads";
    private const string ActionPause = "org.hultui.aperture.PAUSE_DOWNLOAD";
    private const string Tag = "ApertureDownloads";

    private static readonly object Gate = new();
    private static DownloadNotice? _notice;
    private static DownloadService? _running;
    private static bool _starting;

    /// <summary>The queue's latest word, from any thread: starts the service for work, updates its
    /// notification, or has it stop.</summary>
    internal static void Show(Context context, DownloadNotice? notice)
    {
        DownloadService? running;
        bool start = false;
        lock (Gate)
        {
            _notice = notice;
            running = _running;
            if (notice is { Ongoing: true } && running is null && !_starting) start = _starting = true;
        }
        if (start)
        {
            try
            {
                context.StartForegroundService(new Intent(context, typeof(DownloadService)));
            }
            catch (Java.Lang.Exception ex)
            {
                // Android 12 and later refuse a start from the background; the queue still runs while
                // the process does, and the service starts at the next word from the foreground.
                lock (Gate) _starting = false;
                Log.Warn(Tag, "The download service could not start: " + ex.Message);
            }
            return;
        }
        if (running is not null) running.Apply();
        else if (notice is { Ongoing: false }) Notices(context)?.Notify(LastWordId, Build(context, notice));
    }

    public override IBinder? OnBind(Intent? intent) => null;

    public override StartCommandResult OnStartCommand(Intent? intent, StartCommandFlags flags, int startId)
    {
        if (intent?.Action == ActionPause)
        {
            AndroidDownloads.Pause();
            return StartCommandResult.NotSticky;
        }
        DownloadNotice notice;
        lock (Gate)
        {
            _running = this;
            _starting = false;
            notice = _notice ?? new DownloadNotice("Downloads", "Starting", null, false, true);
        }
        // Android wants the service in the foreground within seconds of the start, whatever the queue
        // said meanwhile; Apply then stops it again if that was "nothing waits".
        Notices(this)?.Cancel(LastWordId);
        StartForeground(NoticeId, Build(this, notice), ForegroundService.TypeDataSync);
        Apply();
        return StartCommandResult.NotSticky;
    }

    /// <summary>
    /// Android 15 and later give a <c>dataSync</c> service six hours a day. At the limit the queue holds
    /// where it is, and continues when Aperture is next opened; the service has to stop at once.
    /// </summary>
    public override void OnTimeout(int startId, ForegroundService fgsType)
    {
        Log.Info(Tag, "Android's daily allowance for downloads ran out; they continue when Aperture opens");
        AndroidDownloads.Suspend();
        var status = ApertureAndroid.Queue()?.Status() ?? new DownloadQueueStatus(null, null, 1, DownloadWait.Suspended);
        lock (Gate) _notice = DownloadNotice.For(status);
        Apply();
    }

    public override void OnDestroy()
    {
        lock (Gate) if (_running == this) _running = null;
        base.OnDestroy();
    }

    /// <summary>Shows the latest word, or stops for it.</summary>
    private void Apply()
    {
        DownloadNotice? notice;
        lock (Gate)
        {
            notice = _notice;
            if (notice is not { Ongoing: true })
            {
                if (_running != this) return;
                _running = null;
            }
        }
        var notices = Notices(this);
        if (notice is { Ongoing: true })
        {
            notices?.Notify(NoticeId, Build(this, notice));
            return;
        }
        StopForeground(StopForegroundFlags.Remove);
        if (notice is not null) notices?.Notify(LastWordId, Build(this, notice));
        StopSelf();
    }

    private static NotificationManager? Notices(Context context) =>
        context.GetSystemService(NotificationService) as NotificationManager;

    private static Notification Build(Context context, DownloadNotice notice)
    {
        var notices = Notices(context);
        if (notices?.GetNotificationChannel(Channel) is null)
            notices?.CreateNotificationChannel(new NotificationChannel(Channel, "Downloads", NotificationImportance.Low)
            {
                Description = "Films and episodes on their way to this device",
            });

        var open = new Intent(context, typeof(MainActivity))
            .PutExtra(ApertureAndroid.OpenExtra, ApertureAndroid.OpenDownloads)
            .AddFlags(ActivityFlags.SingleTop);
        var builder = new Notification.Builder(context, Channel)
            .SetSmallIcon(notice.Downloading ? global::Android.Resource.Drawable.StatSysDownload
                : global::Android.Resource.Drawable.StatSysDownloadDone)
            .SetContentTitle(notice.Title)
            .SetContentText(notice.Text)
            .SetContentIntent(PendingIntent.GetActivity(context, 0, open, PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent))
            .SetOnlyAlertOnce(true)
            .SetShowWhen(false)
            .SetOngoing(notice.Ongoing)
            .SetAutoCancel(!notice.Ongoing)
            .SetCategory(notice.Ongoing ? Notification.CategoryProgress : Notification.CategoryStatus);
        if (notice.Downloading)
        {
            builder.SetProgress(100, notice.Percent ?? 0, notice.Percent is null);
            var pause = PendingIntent.GetService(context, 1,
                new Intent(context, typeof(DownloadService)).SetAction(ActionPause),
                PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent);
            builder.AddAction(new Notification.Action.Builder(
                Icon.CreateWithResource(context, global::Android.Resource.Drawable.IcMediaPause), "Pause", pause).Build());
        }
        // Android 12 and later hold a new service's notification back for ten seconds unless asked not to.
        if (OperatingSystem.IsAndroidVersionAtLeast(31))
            builder.SetForegroundServiceBehavior((int)NotificationForegroundService.Immediate);
        return builder.Build()!;
    }
}
