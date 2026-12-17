using ChecklistSample;
using HultUI;

// ─────────────────────────────────────────────────────────────────────────────
// The checklist app on the desktop (plan 21 §4.2): the list, and a reminder with
// Done, Snooze and Open for each timed item. The widget is Android's: here the
// Widgets calls do nothing.
//
// The list is a file in the user's local app data folder. Every change and press
// goes to standard output and to %TEMP%\hultui-checklist.log ($TMPDIR on Linux),
// so a script sees a press that started the app (Windows starts it for a press on
// a toast's button while it is closed).
//
// Scripted, with no window: `--run reset remind 2`, then exit
// (ChecklistScript lists the words).
// ─────────────────────────────────────────────────────────────────────────────

Notifications.Configure(Reminders.Setup);
var rest = Notifications.RemoveLaunchArguments(args);

var log = Path.Combine(Path.GetTempPath(), "hultui-checklist.log");
ChecklistLog.Sink = line =>
{
    Console.WriteLine(line);
    try { File.AppendAllText(log, $"{DateTimeOffset.Now:O} pid {Environment.ProcessId} {line}\n"); }
    catch (IOException) { }
};
ChecklistStore.Default = new ChecklistStore(Path.Combine(
    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HultUI checklist", "checklist.txt"));
var actions = new ChecklistActions(ChecklistStore.Default, Notifications.Default);

if (rest is ["--run", .. var words])
    return ChecklistScript.Run(words, actions) ? 0 : 2;

using var app = new Application("HultUI checklist", 480, 720);
var view = new ChecklistApp(actions, canPin: false);
app.SetRoot(view.Mount());
using var listening = view.Listen();
actions.Replan();
app.Run();
return 0;
