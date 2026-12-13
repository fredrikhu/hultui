using HultUI;
using HultUI.Core.Platform;
using HultUI.Samples.Notifications;

// ─────────────────────────────────────────────────────────────────────────────
// System notifications: show, schedule, cancel, and hear about clicks.
//
// Configure comes first, before the Application: on Windows it registers the
// app (its name, icon, and the handler a click starts it through), and a click
// on a toast while the app is closed starts it with "-HultUINotification
// -Embedding". RemoveLaunchArguments takes those off for an app that reads its
// arguments as files.
//
// To check a click that starts the app: schedule in one minute, close the app,
// and click the toast when it comes. The app starts and lists the click.
//
// Scripted checks, with no window: `--run schedule later 60 show now`, then
// exit. Every click and every press on a button is also appended to
// %TEMP%\hultui-notifications-sample.log ($TMPDIR on Linux), so a script sees
// one that started the app.
// ─────────────────────────────────────────────────────────────────────────────

Notifications.Configure(NotificationsDemo.Setup);
var rest = Notifications.RemoveLaunchArguments(args);
var notifier = Notifications.Default;

if (rest is ["--run", .. var words])
    return NotificationsDemo.Run(words, notifier, Console.WriteLine) ? 0 : 2;

var clickLog = Path.Combine(Path.GetTempPath(), "hultui-notifications-sample.log");
void LogClick(string tag) =>
    File.AppendAllText(clickLog, $"{DateTimeOffset.Now:O} pid {Environment.ProcessId} activated {tag} (args: {string.Join(' ', args)})\n");
void LogPress(NotificationButtonPress press) =>
    File.AppendAllText(clickLog, $"{DateTimeOffset.Now:O} pid {Environment.ProcessId} pressed {press.Tag} {press.ButtonId} (args: {string.Join(' ', args)})\n");

using var app = new Application("HultUI notifications", 760, 600);
app.SetRoot(NotificationsDemo.Mount(notifier, LogClick, LogPress));
app.Run();
return 0;
