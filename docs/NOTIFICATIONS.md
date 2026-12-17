# System notifications

`Notifications.Default` shows the system's own notifications: toasts on Windows, the desktop's
notification server on Linux, and Android's notifications. An app can show one now, schedule one
for later, take one down by its tag, and hear when the person clicks one or presses one of its
buttons. The design and its reasons are in [`design/NOTIFICATIONS.md`](design/NOTIFICATIONS.md)
and, for buttons, [`design/NOTIFICATION-BUTTONS.md`](design/NOTIFICATION-BUTTONS.md); the sample is
`samples/HultUI.Samples.Notifications`. Android's home-screen widgets, whose ticks and buttons work
the same way, are in [WIDGETS.md](WIDGETS.md).

```csharp
Notifications.Configure(new() { AppId = "org.hultui.Junction", DisplayName = "Junction", IconPath = icon });
using var app = new Application("Junction");

var notifier = Notifications.Default;
notifier.Activated += tag => OpenBuild(tag);    // on the UI thread
notifier.Show(new("build:42", "Build finished", "main is green"));
notifier.Schedule(new("standup", "Stand-up", "In five minutes"), DateTimeOffset.Now.AddMinutes(25));
notifier.Cancel("standup");
```

## What each platform does

| | Windows | Linux | Android |
|---|---|---|---|
| Shows through | Toasts, kept in Action Center | `org.freedesktop.Notifications` on D-Bus | `NotificationManager` |
| `Scheduling` | `WhenClosed` | `WhileRunning` | `WhenClosed`, or `WhenClosedApproximate` without exact alarms |
| A click | Starts or focuses the app | Brings the window forward (Wayland's activation token) | Opens the app |
| `Permission` | The user's setting for the app | `Allowed` when a server answers | `POST_NOTIFICATIONS` (Android 13 and later) |
| A press on a button, app closed | Starts the app, with its window | Reaches no one | The app's hook runs, or the app starts for `OpensApp` |

Where none of these is there, `IsSupported` is false and every call does nothing.

## The rules

- **A tag names a notification.** Showing or scheduling a tag replaces whatever has it, shown or
  scheduled. `Cancel(tag)` takes it down wherever it is. A tag is 1 to 64 characters; anything
  else throws `ArgumentException`. Use your own key (`build:42`, `habit:<id>:<date>`), not a hash.
- **A time that has passed shows at once.**
- **`Activated` is raised on the UI thread**, with the tag. A click that started the app is kept
  until the first handler subscribes, so subscribe at startup, before or after the first window.
- **Calls don't throw for the platform's failures.** A notification that could not be shown is
  written to stderr once in full, then in a line.
- **Scheduling `WhileRunning` (Linux) needs the app running.** There is no system scheduler for
  notifications on the Linux desktop. The app's own timer wakes at least once a minute and reads
  the wall clock, so one that fell due while the computer slept shows within a minute of waking.

## Buttons

A notification takes up to three buttons. A press raises `ButtonPressed` with the tag and the
button's id, and removes the notification:

```csharp
notifier.ButtonPressed += press =>   // on the UI thread
{
    if (press.ButtonId == "done") Tasks.Complete(press.Tag);
    else if (press.ButtonId == "snooze") Tasks.Snooze(press.Tag, TimeSpan.FromMinutes(10));
};
notifier.Schedule(new SystemNotification("task:42", "Water the plants", "Due now")
{
    Buttons = [new("done", "Done"), new("snooze", "Snooze"), new("open", "Open") { OpensApp = true }],
}, due);
```

- **A button doesn't open the app** unless `OpensApp` is set. Where the app runs, `ButtonPressed` is
  raised and the window stays where it is. With `OpensApp`, the window comes forward first, as for
  a click.
- **An id** is 1 to 32 characters from `A–Z a–z 0–9 . - _`, unique within the notification, and not
  `default`. **A label** isn't empty. A fourth button, or an id or label that breaks these, throws
  `ArgumentException`.
- **Every press removes the notification**, on every platform. To keep something on screen
  ("Snoozed until 14:10"), show a new notification with the same tag.
- **A press is not a click.** A click on the body raises `Activated`; a press raises
  `ButtonPressed`. A press that started the app is held until the first handler subscribes.
- **Scheduled notifications keep their buttons.**
- **A tag can't start with `hultui-button:`**, which Windows' button arguments use.
- **`NeedsUnlock`** asks for the unlock first on a locked Android 12 or later phone. Elsewhere it
  does nothing.

With the app closed, a press reaches the app as the table above says. On Windows, a press on any
button starts the app with its window, then raises `ButtonPressed`. On Android, see
[the hook](#a-press-with-the-app-closed-android).

## Setup: `Configure`

Call `Notifications.Configure` once, before the first window. Without it, the entry assembly's
name is both the id and the name.

- **`AppId`**: a reverse-DNS name, no spaces, at most 128 characters. Windows registers the app
  under it; Linux sends it as the `desktop-entry` hint, so name the app's `.desktop` file after it
  (`org.hultui.Junction.desktop`) for the desktop to show its icon and settings.
- **`DisplayName`**, **`IconPath`** (a PNG; Windows and Linux) and **`AccentColor`** (the icon's
  background on Windows, the notification's colour on Android).
- **`ChannelName`** and **`AndroidSmallIcon`**: Android's channel name, and a drawable's name for
  the status bar (white on transparent). Without one, HultUI's bell.

## Windows

`Configure` registers the app for the current user: its name, icon, and the class a click starts
it through (`HKCU\Software\Classes\AppUserModelId\<AppId>` and `HKCU\Software\Classes\CLSID\{…}`).
It also takes clicks for this process from then on. That is why it comes before the first window:
a click on a toast while the app is closed starts it, and Windows waits only a short while.

**The command line.** A click that starts the app runs it with `-HultUINotification -Embedding`.
An app that reads its arguments as files takes those off first:

```csharp
var files = Notifications.RemoveLaunchArguments(args);
```

**Uninstalling.** Remove the two keys. In an Inno Setup script, with the app's id:

```pascal
[Code]
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var Clsid: String;
begin
  if CurUninstallStep = usUninstall then
  begin
    if RegQueryStringValue(HKCU, 'Software\Classes\AppUserModelId\org.hultui.Junction', 'CustomActivator', Clsid) then
      RegDeleteKeyIncludingSubkeys(HKCU, 'Software\Classes\CLSID\' + Clsid);
    RegDeleteKeyIncludingSubkeys(HKCU, 'Software\Classes\AppUserModelId\org.hultui.Junction');
  end;
end;
```

Toasts work under NativeAOT, with no Windows App SDK and no CsWinRT.

## Android

`HultUI.Platform.Android` registers the notifier in every process the app runs, receivers'
included. A scheduled notification is an alarm and an entry in the app's files; HultUI sets the
alarms again after a reboot, an update, and at each start (a force-stop removes them).

**The manifest.** HultUI's package adds the receivers and no permissions. The app declares what
it uses:

```xml
<uses-permission android:name="android.permission.POST_NOTIFICATIONS" />
<!-- Scheduled notifications after a reboot, before the app is next opened: -->
<uses-permission android:name="android.permission.RECEIVE_BOOT_COMPLETED" />
<!-- Exact times; without it, within minutes (Scheduling is WhenClosedApproximate): -->
<uses-permission android:name="android.permission.SCHEDULE_EXACT_ALARM" />
```

From Android 14, `SCHEDULE_EXACT_ALARM` is off for a new install until the person allows it in
the settings ("Alarms & reminders"). Google Play restricts `USE_EXACT_ALARM` to alarm and calendar
apps.

**What Android holds back.** HultUI can't lift these:
- **A force-stop** removes the alarms until the app is next opened. So does swiping the app away
  on some manufacturers' builds.
- **Doze** lets an app's alarms fire only every few minutes.
- **App standby, on Android 10 and 11,** can hold back even an exact alarm for an app the person
  hasn't used lately: by minutes, by hours, or by a day for an app Android thinks was never used.
  How much varies by device: a Galaxy Tab S4 (One UI 2) held back neither of two exact alarms in
  its "rare" bucket. From Android 12, an exact alarm the app is allowed is exempt.
- **After a reboot,** HultUI sets the alarms again when Android sends `BOOT_COMPLETED`. With
  full-disk encryption, as on older devices, that comes at boot, before the person unlocks: the
  Galaxy Tab S4 showed the notifications missed during a reboot on its lock screen. With
  file-based encryption, which phones launched with Android 10 or later have, it waits for the
  first unlock.

**Still wanted?** An app can check a scheduled notification just before it shows, for a change
made elsewhere while the app was closed. Set the hook in the app's `[Application]` class, which
Android runs before any receiver:

```csharp
[Application]
public sealed class OrganizerApplication(IntPtr handle, JniHandleOwnership owner)
    : Android.App.Application(handle, owner)
{
    public override void OnCreate()
    {
        base.OnCreate();
        AndroidNotifications.BeforeShowing = (context, notification, at) => Reminders.StillRelevant(context, notification.Tag);
    }
}
```

**Permission.** From Android 13, `RequestPermissionAsync` shows Android's question, through
`Permissions.RequestAsync(AppPermission.Notifications)` ([PERMISSIONS.md](design/PERMISSIONS.md)).
Android asks at most twice; after that it returns `Denied` at once, and
`Permissions.OpenAppSettings(AppPermission.Notifications)` opens the app's notification settings.

**A tap** opens the app's launcher activity (`HultUIActivity`), which hands the tag to
`Activated`. So does a press on a button with `OpensApp`, which hands the press to
`ButtonPressed`.

### A press with the app closed (Android)

A button without `OpensApp` doesn't start an activity. Android 12 and later don't let an app open
one from a receiver after a press. Where a HultUI application runs in the process, even in the
background, the press is its `ButtonPressed`. Where none does, HultUI runs the app's hook, set in
the same `[Application]` class:

```csharp
public override void OnCreate()
{
    base.OnCreate();
    Notifications.Configure(Setup);   // so a notification posted from here looks like the app's
    AndroidNotifications.ButtonPressedWhileClosed = async (context, press) =>
    {
        var store = await Store.OpenAsync(context);      // the app's saved data
        Reminders.Apply(store, press);                   // the same code ButtonPressed calls
        Reminders.Replan(store, Notifications.Default);
    };
}
```

- **It runs on Android's main thread**, in a receiver, in a process that may have no activity. The
  notification is already gone.
- **It has eight seconds.** HultUI ends the receiver when the task completes, or then; work still
  running may be lost when Android stops the process. For the network, or anything longer, start a
  job (`JobScheduler`).
- **Without a hook**, the press is logged and dropped.
- **Keep it thin:** open the saved data and call the code `ButtonPressed` calls. The shared code is
  what tests cover; the hook needs an Android `Context` and isn't run headless.

## Testing

Take an `INotifier` in the constructor, default it to `Notifications.Default`, and hand tests a
`HeadlessNotifier` from `HultUI.Headless`. It follows the same rules, runs scheduled ones on the
session's clock, and lets a test click:

```csharp
using var session = HeadlessSession.Create();
var notifier = new HeadlessNotifier(session);
var app = new MyApp(session.Application, notifier);

session.AdvanceTime(TimeSpan.FromMinutes(5));
Assert.Equal(["standup"], notifier.Shown.Select(n => n.Tag));
notifier.Click("standup");
session.PumpFrame();   // Activated runs here

notifier.Press("task:42", "done");
session.PumpFrame();   // ButtonPressed runs here
```

`HeldClicks` and `HeldPresses` count what waits for a handler.
