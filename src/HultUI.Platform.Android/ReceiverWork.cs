using Android.Content;
using Log = Android.Util.Log;

namespace HultUI.Platform.Android;

/// <summary>
/// An app's work in a receiver, with no HultUI application running in the process: a notification
/// button's <see cref="AndroidNotifications.ButtonPressedWhileClosed"/> (docs/design/NOTIFICATION-BUTTONS.md
/// §5.3) and a widget's <c>OnAction</c> (docs/design/WIDGETS.md §5.3). The receiver never blocks waiting:
/// on Android's main thread an <c>await</c> resumes through this thread's looper, so blocking would
/// deadlock the work. It calls <c>GoAsync()</c> and ends the broadcast when the task does, or after
/// <see cref="Time"/>, under the 10 seconds Android gives a receiver.
/// </summary>
internal static class ReceiverWork
{
    /// <summary>How long the work has before the receiver ends.</summary>
    internal static readonly TimeSpan Time = TimeSpan.FromSeconds(8);

    private const string LogTag = "HultUI";

    /// <param name="receiver">The receiver whose broadcast this is, on Android's main thread.</param>
    /// <param name="work">The app's work; an exception, thrown or in its task, is logged.</param>
    /// <param name="what">For the log: "Notifications: ButtonPressedWhileClosed for …".</param>
    /// <param name="then">After the work, failed or not, before the broadcast ends: a widget's update.
    /// Not run when the work outlives <see cref="Time"/>.</param>
    internal static void Run(BroadcastReceiver receiver, Func<Task?> work, string what, Action? then = null)
    {
        var pending = receiver.GoAsync();
        int finished = 0;
        void Finish()
        {
            if (Interlocked.Exchange(ref finished, 1) == 0) pending?.Finish();
        }
        Task task;
        try
        {
            task = work() ?? Task.CompletedTask;
        }
        catch (Exception e)
        {
            task = Task.FromException(e);
        }
        // Neither continuation needs this thread: the broadcast is finished from the pool.
        task.ContinueWith(t =>
        {
            if (t.Exception is { } e) Log.Error(LogTag, $"{what} failed: {e.InnerException ?? e}");
            if (then is not null && Volatile.Read(ref finished) == 0)
            {
                try
                {
                    then();
                }
                catch (Exception e2)
                {
                    Log.Error(LogTag, $"{what}: what follows it failed: {e2}");
                }
            }
            Finish();
        }, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
        Task.Delay(Time).ContinueWith(_ =>
        {
            if (!task.IsCompleted)
                Log.Warn(LogTag, $"{what} still runs after {Time.TotalSeconds:0} s; the receiver ends, and Android may stop the process");
            Finish();
        }, TaskScheduler.Default);
    }
}
