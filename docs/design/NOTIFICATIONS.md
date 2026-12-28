# System notifications — design note

**Status (2026-12-12): built (§12).** The user took every recommendation in §11:
- raw WinRT inside `HultUI` on Windows
- the registry keys written on every start and removed by the app's installer
- the D-Bus service on Linux, with the Flatpak portal left until an app ships as a Flatpak
- a `ContentProvider` in the Android package that registers the services in every process
- `AndroidNotifications.BeforeShowing`, set from the app's `[Application]` subclass
- `Permission` and `RequestPermissionAsync` on `INotifier`
- the names and rules as written

Two NativeAOT spikes on Windows (§3) settled which Windows route works before the build.

## 1. What exists today

HultUI's toasts (`ToastElement`, `ToastHost`) live inside a window. The system never sees them,
and they vanish when the app closes. No HultUI app shows a system notification.

Organizer, a HultUI app in its own repository, does this outside HultUI:
- **Windows** (`WindowsToasts.cs`): an app identity (AUMID) registered under HKCU, and WinRT
  toasts through CsWinRT, which makes the app target `-windows10.0.22621.0`. Scheduled toasts
  appear with the app closed. Clicking one does nothing, because there is no COM activator.
- **Linux** (`Notifications.cs`): `notify-send`, an extra package, and timers in the app.
- **Android** (`AndroidReminders.cs`): a channel, `Notification.Builder`, alarms, and two
  receivers in the app. The app declares the exact-alarm permissions itself.

Organizer has checked Android posting and exact alarms on the API 35 emulator. It has never
checked a Windows toast outside a sandbox, an Android alarm firing by itself, or Linux.

## 2. The API

The interface and records go in `HultUI.Core.Platform` and the facade goes in `HultUI`, as with
`ICredentialStore` and `CredentialStore`:

```csharp
public static class Notifications
{
    /// <summary>The platform's notifier. Never null: where there is none, IsSupported is false
    /// and every call does nothing.</summary>
    public static INotifier Default { get; }

    /// <summary>Who the app is to the system. Call once at startup, before the first window.
    /// On Windows this also registers the handler that a click on a toast starts the app
    /// through (§3).</summary>
    public static void Configure(NotificationSetup setup);
}

public interface INotifier
{
    bool IsSupported { get; }
    ScheduleSupport Scheduling { get; }          // read it each time: on Android it can change
    NotificationPermission Permission { get; }
    Task<NotificationPermission> RequestPermissionAsync();
    void Show(SystemNotification notification);
    void Schedule(SystemNotification notification, DateTimeOffset at);
    void Cancel(string tag);                     // shown and scheduled
    void CancelAll();                            // this app's only
    event Action<string>? Activated;             // the tag, on HultUI's UI thread
}

public sealed record SystemNotification(string Tag, string Title, string Body);

public enum ScheduleSupport { None, WhileRunning, WhenClosed, WhenClosedApproximate }

public enum NotificationPermission { Unknown, Allowed, Denied }

public sealed record NotificationSetup
{
    public required string AppId { get; init; }       // "org.hultui.Junction": Windows' AUMID, Linux's desktop entry
    public required string DisplayName { get; init; }
    public string? IconPath { get; init; }            // a PNG, for Windows and Linux
    public Color? AccentColor { get; init; }          // behind Windows' icon; Android's accent
    public string ChannelName { get; init; } = "Notifications";   // Android
    public string? AndroidSmallIcon { get; init; }    // a drawable's name; null: HultUI's bell
}
```

Without `Configure`, HultUI uses the entry assembly's name for both `AppId` and `DisplayName`. On
Windows, a click can start a closed app only if `Configure` runs early (§3).

**Rules every platform follows:**
- **One notification per tag.** Showing or scheduling a tag replaces whatever that tag showed
  or had scheduled.
- **A tag is at most 64 characters**, Windows' limit. A longer tag throws `ArgumentException`.
  Organizer cuts tags to 64 characters, which can turn two tags into one.
- **A time that has already passed shows the notification at once.**
- **A click that arrives before any handler is kept.** If a click started the app, `Activated`
  is held until the first handler subscribes, then posted to the UI thread, as
  `SingleInstance.Listen` does with launches. A click also raises the primary window where the
  platform allows it.
- **Calls work from any thread.**

These rules live in one internal base class that every implementation derives from, the fake
included, so they are tested once.

**`Scheduling` on each platform:**

| Platform | Value | Shows while the app is closed | App code can run first |
|---|---|---|---|
| Windows | `WhenClosed` | Yes: Windows keeps scheduled toasts, across reboots too | No |
| Android, exact alarms allowed | `WhenClosed` | Yes: an alarm and HultUI's receiver | Yes: an optional hook (§5.5) |
| Android, exact alarms not allowed | `WhenClosedApproximate` | Yes, within minutes (longer in Doze) | Yes |
| Linux | `WhileRunning` | No: there is no system scheduler, so a timer in the app | The app is running |
| Anything else | `None` | — | — |

**`Permission` on each platform:**
- **Windows:** `Allowed` or `Denied` from the user's settings for the app. It is `Unknown` until
  Windows has seen the app's first toast (§3). Windows has no prompt, so `RequestPermissionAsync`
  only reads the value.
- **Android:** see §5.7.
- **Linux:** `Allowed` when a notification server answers on the session bus. GNOME's per-app
  switch can't be read.

## 3. Windows: raw WinRT inside `HultUI`

Both routes were spiked under NativeAOT (scratch projects, .NET SDK 11.0.101, `win-x64`, popups
suppressed, registry keys removed afterwards):

| | CsWinRT projection (Organizer's route) | Raw WinRT in `HultUI` |
|---|---|---|
| How | A separate project targeting `net11.0-windows10.0.22621.0` | `RoGetActivationFactory`, plus `[GeneratedComInterface]` declarations of the 15 interfaces used. Plain interop, as in `WindowsCredentialStore` |
| NativeAOT publish | No warnings | No warnings |
| Show, schedule, list scheduled, remove scheduled, remove a shown toast by tag | Pass | Pass |
| Exe size | 3.85 MB | 2.35 MB |
| What a referencing app must change | Target `-windows10.0.x`, and multi-target to keep its Linux build | Nothing |

**Recommended: raw WinRT in `HultUI`.** Both routes survive NativeAOT. Only this one keeps apps on
plain `net11.0`. The cost is about 300 lines of interface declarations, whose IIDs and method
order come from the Windows SDK header `windows.ui.notifications.h`.

**The spikes also showed:**
- **Showing a toast needs no process-wide AUMID.** Organizer calls
  `SetCurrentProcessExplicitAppUserModelID`. That call also changes how the taskbar groups the
  app's windows, so a pinned shortcut and the running window would show as two buttons. HultUI
  won't call it unless clicks turn out to need it. The build checks that. If clicks do need it,
  the app's installer must give its shortcuts the same id (Inno Setup's `AppUserModelID`).
- **`ToastNotifier.Setting` fails with `0x80070490` (element not found) for an AUMID Windows has
  never seen.** On later runs it read `Enabled`, even before that run's toast. So `Permission`
  starts as `Unknown`.
- **A toast reached the Action Center** (its history count was 1). Popups were suppressed, so
  seeing one on screen is left for the build.

**Registration.** `Configure` writes this on every start, so the exe path stays current, even
for a dev build:
- `HKCU\Software\Classes\AppUserModelId\<AppId>`:
  - `DisplayName`
  - `IconUri` (`IconPath`)
  - `IconBackgroundColor` (`AccentColor`)
  - `CustomActivator`: a CLSID derived from `AppId` as a name-based UUID, so it is the same on
    every machine and every run
- `HKCU\Software\Classes\CLSID\{that CLSID}\LocalServer32` = `"<exe>" -HultUINotification`

**A toast** is `ToastGeneric` XML with the title and body escaped. Its `launch` attribute holds
the tag, its `Group` is fixed (`hultui`), and its `Tag` is the tag.

**A click:**
- **With the app running,** COM calls HultUI's `INotificationActivationCallback.Activate` on a
  COM thread. HultUI posts the tag to the UI thread, raises the primary window (`Window.Raise`),
  and raises `Activated`.
- **With the app closed,** COM starts `"<exe>" -HultUINotification`. The app starts as usual.
  `Configure` registers the class object (`CoRegisterClassObject`, `REGCLS_MULTIPLEUSE`), COM
  delivers the click, and HultUI holds it until a handler subscribes. COM gives up if the class
  object isn't registered soon enough, so `Configure` belongs before the first window.
- **NativeAOT:** the callback and its class factory are `[GeneratedComClass]` types exposed
  through `StrategyBasedComWrappers`. Nothing is generated at run time.
- **Testing without the shell:** a test process calls `CoCreateInstance` on the CLSID, then
  `Activate`, which is what the shell does. A real click is checked by hand.

**Cancelling:**
- `Cancel(tag)` calls `RemoveFromSchedule` for each scheduled toast with that group and tag, and
  `History.Remove(tag, group, AppId)` for a shown one.
- `CancelAll` removes every scheduled toast in the group and calls `History.Clear(AppId)`.

**Who removes the registry keys.** Recommended: **the app's installer.** HultUI's apps install
per user with Inno Setup (`PrivilegesRequired=lowest`). An app that notifies adds a few lines to
its `.iss`:
- `[Registry]` entries with `dontcreatekey uninsdeletekey` for the AUMID key
- a short `[Code]` step that reads `CustomActivator` and deletes that CLSID's key

HultUI's docs give these lines. A portable or dev run leaves the keys behind. That's harmless,
because the next run rewrites them.

## 4. Linux: D-Bus, no `notify-send`

HultUI calls `org.freedesktop.Notifications` on the session bus through `Tmds.DBus.Protocol`. That
library is already in HultUI's dependencies through the AT-SPI bridge, which ships under
NativeAOT; `HultUI` now references it directly. HultUI opens one connection per process, on first
use. If there is no session bus, `IsSupported` is false.

- **Showing:** `Notify(DisplayName, replaces_id, IconPath ?? "", title, body, ["default", "Open"], hints, -1)`.
  - `replaces_id` is the id the tag got last time, so the same tag replaces the old notification.
  - The hints are `desktop-entry` = `AppId` and a normal `urgency`.
  - The body is escaped (`&`, `<`, `>`) only when `GetCapabilities` lists `body-markup`. The
    spec says a server without that capability shows text as it is, so escaping would show a
    literal `&amp;`.
- **A click:** `ActionInvoked(id, "default")`, mapped back to its tag and posted to the UI thread.
  `NotificationClosed` drops the mapping.
- **Raising the window:** on Wayland, a window comes forward only with an activation token. The
  server sends one (`ActivationToken`, spec 1.2) just before `ActionInvoked`. The build checks
  whether SDL can use a token it is handed. If it can't, a click still raises `Activated`, and
  the compositor decides whether the window comes forward (GNOME shows that the app "is ready").
  Passing the token otherwise would mean HultUI speaking `xdg_activation_v1` itself. That's left
  for later.
- **Scheduling:** a timer in the app. It wakes at the due time or every minute, whichever comes
  first, and compares the wall clock. .NET's timers run on a clock that stops while the computer
  sleeps, so a timer alone would fire late by the length of the sleep.
- **Cancelling:** `CloseNotification(id)`, and the timer is stopped.
- **After the app exits,** its notifications stay in the server's list, but clicking one reaches
  nothing. Plain `Notify` can't start an app.
- **Flatpak:** inside a sandbox, `org.freedesktop.Notifications` is reachable only with
  `--talk-name=org.freedesktop.Notifications`. The portal (`org.freedesktop.portal.Notification`)
  needs no such grant and can start a closed app from its desktop file. No HultUI app ships as a
  Flatpak today. Recommended: the D-Bus service only, with the portal added when an app ships as
  a Flatpak (§11, question 3).

## 5. Android

The implementation goes in `HultUI.Platform.Android`. `HultUIActivity.RegisterServices` registers
it through an internal `Notifications.UsePlatform`, as it does the Keystore store.

### 5.1 Showing

HultUI calls `NotificationManager.Notify(tag, 1, …)`. Android matches notifications by tag, even
across processes. The id is not a hash of the tag, because .NET seeds string hashes differently
in each process. The builder sets:
- **The small icon:** `AndroidSmallIcon`, looked up by name (`Resources.GetIdentifier`). It's
  looked up by name because resource ids can change between builds, and the saved setup must
  survive an update. Without it, HultUI's own bell is used: a white-on-transparent vector drawable
  in the package.
- **The look:** the accent colour, title, text and `BigTextStyle`, and auto-cancel.
- **A tap:** the app's launch intent, with the tag as an extra and a data URI for each tag, so
  each notification gets its own `PendingIntent`.

The channel (id `hultui`, named `ChannelName`, default importance) is created on first use.

### 5.2 Scheduling with the app closed

- **HultUI keeps its own list.** Alarms vanish on reboot and on force-stop. So HultUI writes each
  scheduled notification, with the setup, to `FilesDir/hultui/notifications.json` before it sets
  the alarm. AOSP keeps an app's alarms across an update, but HultUI restores them then anyway,
  because restoring twice does no harm.
- **The alarm:** a `PendingIntent.GetBroadcast` aimed at HultUI's alarm receiver, with the tag in
  the intent's data URI, so `Cancel(tag)` can rebuild the same intent. There's no request-code
  counter as in Organizer.
  - If the app may set exact alarms, HultUI uses `SetExactAndAllowWhileIdle` and `Scheduling`
    is `WhenClosed`. Below API 31 that's always allowed. From API 31 it depends on
    `CanScheduleExactAlarms()`.
  - Otherwise HultUI uses `SetAndAllowWhileIdle`, and `Scheduling` is `WhenClosedApproximate`.
- **The alarm receiver** (not exported) reads the list. If the entry is gone, it was cancelled,
  so nothing is posted. Otherwise the hook runs (§5.5), then the receiver posts the notification
  and removes the entry. It needs only a `Context`: no activity, no SDL and no `RegisterServices`.
- **The restore receiver** (exported, for system broadcasts) listens for `BOOT_COMPLETED`,
  `MY_PACKAGE_REPLACED`, and `SCHEDULE_EXACT_ALARM_PERMISSION_STATE_CHANGED` (sent when exact
  alarms become allowed). It sets every entry's alarm again. An entry that fell due while the
  phone was off is shown at once. Every `HultUIActivity` start does the same, which covers a
  force-stop.
- **The permissions are the app's.** The package adds none:
  - `POST_NOTIFICATIONS`, asked at run time from API 33 (§5.7).
  - `RECEIVE_BOOT_COMPLETED`. Without it the boot broadcast never arrives, and alarms come back
    only when the app next opens.
  - For exact timing, `SCHEDULE_EXACT_ALARM` or `USE_EXACT_ALARM`. Google Play restricts
    `USE_EXACT_ALARM`, and `SCHEDULE_EXACT_ALARM` is off by default for new installs on
    Android 14 and later.
- **Limits HultUI can't lift:**
  - A force-stop cancels the alarms until the next launch. So does swiping the app away on some
    manufacturers' builds.
  - In Doze, Android lets an app's exact alarms fire only every few minutes.
  - On Android 10 and 11, app standby holds back alarms for an app the person hasn't used lately
    (§12, item 10).

### 5.3 The receivers in the app's manifest

HultUI would be the first package to put components into apps' manifests. .NET for Android also
generates manifest entries from `[BroadcastReceiver]` attributes in assemblies the app
references, and packages such as Plugin.LocalNotification and Shiny rely on that. The first build
checks the merged manifest (`obj/…/AndroidManifest.xml`). If the receivers are missing, the
package ships an `AndroidManifest.xml` instead, which .NET has merged into apps since .NET 7.

The receivers get fixed Java names (`org.hultui.notifications.AlarmReceiver` and
`…RestoreReceiver`) instead of .NET's hashed defaults. Then an alarm set before an update still
finds its receiver afterwards.

Every HultUI Android app gets the receivers, Aperture included, but in an app that doesn't
notify they do nothing:
- No alarms are ever set.
- Without `RECEIVE_BOOT_COMPLETED`, the boot broadcast never arrives.
- After an update, `MY_PACKAGE_REPLACED` starts the process briefly; the receiver finds no list
  and returns.

### 5.4 A process with no activity

Android may start a process just to run a receiver. HultUI's receivers need only a `Context`.
App code in such a process, though, would find `Notifications.Default` empty, because no activity
registered it. Organizer's six-hourly re-plan receiver is one example.

Recommended: **a small `ContentProvider` in the package** that registers the platform's services
in every process, as AndroidX's startup library does. Android creates providers before
`Application.OnCreate` and before any receiver runs. The Keystore store moves there too, since it
needs only `FilesDir`. `HultUIActivity` keeps registering what needs an activity: Back, autofill
and TalkBack. (§11, question 4)

### 5.5 "Is this still relevant?"

The cross-platform answer is **cancel by tag**: the app re-plans when its data changes, as
Organizer's `ReminderPlanner` does 2 s after a change.

That can't cover a change made elsewhere while the app is closed. For example, a habit is marked
done on the desktop and synced while the phone's app isn't running. Android can run app code
before posting, so it gets an optional hook:

```csharp
// HultUI.Platform.Android
public static class AndroidNotifications
{
    /// <summary>Asked in the alarm's receiver before a scheduled notification is posted;
    /// false drops it. Runs on Android's main thread, in a process that may have no activity,
    /// within a receiver's time limit: keep it short.</summary>
    public static Func<Context, SystemNotification, DateTimeOffset, bool>? BeforeShowing { get; set; }
}
```

The app sets it in its `[Application]` subclass's `OnCreate`, which Android runs in every process
before any receiver:

```csharp
[Application(Label = "Organizer", Icon = "@mipmap/organizer")]
public sealed class OrganizerApplication(IntPtr handle, JniHandleOwnership owner)
    : Android.App.Application(handle, owner)
{
    public override void OnCreate()
    {
        base.OnCreate();
        AndroidNotifications.BeforeShowing = (context, n, at) => Reminders.StillRelevant(context, n.Tag, at);
    }
}
```

The other option is a receiver that the app subclasses. The hook is recommended instead. With a
subclass, HultUI would have to find the app's class to aim its alarms at, and the restore logic
would be split between the package and the app. (§11, question 5)

### 5.6 A tap

A tap starts `HultUIActivity` (single task) or brings it back: `OnCreate` on a cold start,
`OnNewIntent` on a warm one. The activity reads the tag extra and removes it, so a re-created
activity can't deliver it twice. Then it hands the tag to `Notifications`, which holds it until a
handler subscribes.

### 5.7 Permission

- **API 33 and later:** `RequestPermissionAsync` shows Android's dialog through `HultUIActivity`
  (`RequestPermissions` and `OnRequestPermissionsResult`). Android shows the dialog at most
  twice. After that the call returns `Denied` at once, and the app can point the user to
  Settings.
- **Below API 33:** there's no dialog. `Permission` is `Allowed` unless the user turned the app's
  notifications off (`AreNotificationsEnabled`).

## 6. Testing: `HeadlessNotifier`

The fake goes in `HultUI.Headless`. Apps take an `INotifier` in their constructor and default to
`Notifications.Default`, as they do with `ICredentialStore`.

```csharp
public sealed class HeadlessNotifier(HeadlessSession session) : INotifier
{
    public IReadOnlyList<SystemNotification> Shown { get; }       // one per tag, the latest
    public IReadOnlyList<(SystemNotification Notification, DateTimeOffset At)> Scheduled { get; }
    public IReadOnlyList<string> Cancelled { get; }               // every tag cancelled, in order
    public bool IsSupported { get; set; } = true;
    public ScheduleSupport Scheduling { get; set; } = ScheduleSupport.WhenClosed;   // test each platform's branch
    public NotificationPermission Permission { get; set; } = NotificationPermission.Allowed;
    public NotificationPermission PermissionAfterRequest { get; set; } = NotificationPermission.Allowed;
    public void Click(string tag);    // Activated on the session's UI thread, as a real click
}
```

A scheduled notification moves to `Shown` once the session's clock passes its time
(`HeadlessSession.AdvanceTime`).

**Tests:**
- **The fake and the shared rules** (`HultUI.Headless.Tests`):
  - a tag replaces itself
  - cancel removes both shown and scheduled notifications
  - a due notification shows as time passes
  - a click raises `Activated` on the UI thread
  - a click before any handler is kept
  - a long tag throws
  - a past time shows at once
- **Windows** (runs on Windows only, with a test `AppId`, popups suppressed, keys removed
  afterwards): the spike's round trip, and the activator through `CoCreateInstance`.
- **Linux:** a fake notification server on a private bus (`dbus-daemon --session`) checks the
  calls, the tag-to-id mapping and the signals. A real Wayland session checks how it looks.
- **Android:** a script in `spikes/AndroidHello/scripts`, on API 35 and API 29. It covers:
  - show, schedule and cancel
  - a schedule with the app swiped away
  - `adb reboot`
  - `adb install -r`
  - exact against approximate timing, switched with
    `appops set <package> SCHEDULE_EXACT_ALARM deny`
  - a tap reaching `Activated`, seen in logcat

## 7. Sample

`samples/HultUI.Samples.Notifications` has a button for each call: show, schedule in 10 seconds
and in 1 minute, cancel a tag, cancel all, and ask for permission. It also shows `Scheduling` and
`Permission`, and logs each `Activated`. `spikes/AndroidHello` runs it on Android, as it runs the
Fluent sample.

## 8. What Organizer would change

Organizer isn't edited here. To move onto the API, it would:
1. **At startup**, call
   `Notifications.Configure(new() { AppId = "HultUI.Organizer", DisplayName = "Organizer", IconPath = …, AccentColor = … })`
   in `Organizer.Desktop/Program.cs` and in the Android head. Keeping its current AUMID means its
   existing registry key is reused, and HultUI adds `CustomActivator` to it.
2. **On the desktop:**
   - Delete `WindowsToasts.cs`, and the `Notifier` and `NotifySend` classes.
   - Drop the Windows target from `Organizer.Desktop.csproj`, so it is plain `net11.0`
     everywhere.
   - Make `DesktopReminders` a thin `IReminderSink` over `INotifier`. `Schedule` cancels the
     tags no longer planned and schedules the rest. Its timers go, because Linux's
     `WhileRunning` is HultUI's now. Its relevance check at fire time is covered by
     `ReminderPlanner`, which re-plans while the app runs.
3. **On Android:**
   - Delete `Post`, the alarm code, `NudgeReceiver` and `BootReceiver`.
   - Make `AndroidReminders` call `INotifier`.
   - Replace the assembly-level `[Application]` attribute with an `[Application]` subclass that
     sets `AndroidNotifications.BeforeShowing` to `NudgePlanner.IsRelevant`. It rebuilds the
     nudge from the tag and the time; tags such as `habit:{id}:{day}` already hold the kind and
     the target.
   - Keep the six-hourly re-plan (`KeepPlanning`), because planning is app logic. Its receiver
     calls `Notifications.Default`, which works in that process (§5.4).
4. **In `MainActivity`:** the `POST_NOTIFICATIONS` request becomes
   `Notifications.Default.RequestPermissionAsync()`. The manifest permissions stay, including
   `USE_EXACT_ALARM`. They are Organizer's choice, and it isn't on Google Play.
5. **Clicks (new):** `Activated` opens the nudge's habit or task. Nothing else is needed for
   them: `MainActivity` already derives from `HultUIActivity`, which reads a tap, and the
   desktop's `Program.Main` reads only `--data`, so the arguments a toast's click adds
   (`-HultUINotification -Embedding`) do no harm.
6. **Tags:** check the snooze keys (`task:{id}:snooze:…`) against the 64-character limit.
   `habit:{id}:{day}` is 53 characters.
7. **No installer:** Organizer has none, so its registry keys stay after the app is removed.
   That's harmless.

## 9. Not covered by this note

- Buttons, replies, images, progress bars, and per-notification sounds. Buttons have a note of
  their own since 2026-12-13: `docs/design/NOTIFICATION-BUTTONS.md`.
- More than one Android channel
- Repeating schedules: the app schedules each time itself
- Telling the app that a notification was dismissed
- macOS, where `IsSupported` is false
- The Flatpak portal (§4), and bringing the window forward on Wayland with the server's token

## 10. Size

About three weeks:
- **The API, the rules, the headless fake and its tests:** about two days.
- **Windows:** about four days: the interfaces, registration, the COM activator, integration
  tests, and a real click.
- **Linux:** about two days: the D-Bus client, the timer, the private-bus tests, and a check in a
  Wayland session.
- **Android:** about five days: the list, the receivers, the provider, permission, and the
  emulator runs on API 35 and API 29 (reboot, update, swiped away).
- **The sample and the docs:** about one day.

## 11. Open questions for the user

1. **The Windows route (§3).** Raw WinRT inside `HultUI` (recommended), or a separate CsWinRT
   project that makes apps target `-windows10.0.x`?
2. **The registry keys (§3).** HultUI writes them on every start and the app's installer removes
   them (recommended; HultUI's docs give the `.iss` lines). Or nobody removes them?
3. **Flatpak (§4).** The D-Bus service only for now (recommended), or the portal as well, now?
4. **Android processes (§5.4).** A `ContentProvider` in the package that registers
   `Notifications.Default` and the Keystore store in every process (recommended)? Or apps call a
   register method in their own receivers?
5. **The Android hook (§5.5).** `AndroidNotifications.BeforeShowing`, set from the app's
   `[Application]` subclass (recommended)? A receiver the app subclasses? Or no hook yet?
6. **Permission (§2, §5.7).** `Permission` and `RequestPermissionAsync` on `INotifier`
   (recommended), or apps ask Android themselves, as Organizer does?
7. **Names and rules (§2).**
   - Names: `Notifications`, `INotifier`, `SystemNotification`, `ScheduleSupport`,
     `NotificationPermission` and `NotificationSetup`. The record is not `Notification`, because
     that name collides with `Android.App.Notification` under Android's implicit usings.
   - A tag over 64 characters throws.
   - A time that has passed shows the notification at once.
   - A click raises the primary window.

## 12. Built (2026-12-12)

On branch `claude/notifications`, with these changes against the note, each for a reason found
while building it:

1. **Windows drops a scheduled toast for an app id it has never seen.** Windows dropped the first
   scheduled toast of an app id that had never shown a toast: it was never shown, and never
   reached the Action Center. An app id that had shown one got it on time. So when `Configure`
   can't read the app's setting (`0x80070490`, §3), it introduces the app: a toast with its
   popup suppressed, removed at once. After that, `Permission` reads `Allowed` from the start,
   not `Unknown`. The opt-in test `AScheduledToast_ForANewAppId_ReachesActionCenter` failed
   without this and passes with it.
2. **COM adds `-Embedding` to the command line.** A click that starts the app runs
   `"<exe>" -HultUINotification -Embedding`. `Notifications.RemoveLaunchArguments(args)` takes
   both off for an app that reads its arguments as files.
3. **A click needs no process-wide AUMID.** COM finds the app through `CustomActivator` alone,
   so HultUI never calls `SetCurrentProcessExplicitAppUserModelID`, and taskbar grouping is
   untouched.
4. **Linux brings the window forward with the server's token.** HultUI's Wayland window already
   took a token (`Window.Raise(token)`, through `xdg_activation_v1`), so the token the server
   sends before `ActionInvoked` goes there. §4 left this for later.
5. **Linux reconnects.** A call that finds the connection closed (the bus or the server
   restarted) connects again and makes the call once more. The tag-to-id map is dropped then,
   since the ids were the old server's. A connection that failed is tried again by the next
   call, so a server that starts after the app still gets notifications.
6. **Linux's `Permission` waits at most two seconds, off the caller's thread.** It connects
   if no connection is there. The connection was first made on the caller's thread, so on
   HultUI's UI thread its continuations waited for a frame while the getter blocked it. A
   test found it: it deadlocked, and now passes.
7. **Android's permission request goes through `HultUI.Permissions`.** That API
   (docs/design/PERMISSIONS.md) was built in parallel and merged first, with its own question
   in `HultUIActivity`. HultUI doesn't get two ways to ask, so `RequestPermissionAsync` calls
   `Permissions.RequestAsync(AppPermission.Notifications)`, then reads `Permission`. §5.7's
   own `RequestPermissions` call in the activity wasn't built.
8. **The receivers come from attributes.** .NET for Android put `[BroadcastReceiver]` and
   `[ContentProvider]` entries from the package into the app's merged manifest, with their fixed
   Java names and the provider's authority (`${applicationId}.hultui-initializer`) filled in. No
   package `AndroidManifest.xml` was needed (§5.3).
9. **`spikes/AndroidHello` now targets API 29**, plan 20's minimum, as the package does, so it
   runs on the API 29 emulator.
10. **On Android 10, app standby can hold back an exact alarm; from 12 it can't.** After
    `adb reboot` on API 29, the boot broadcast restored the alarm, but it didn't fire: Android
    had put it a day out (`whenElapsed=+23h59m`). The app was in standby's "never used" bucket
    (50, reason "default"). `adb reboot` restarts the device without Android's own shutdown,
    which is when Android saves an app's recent use, so the app had lost it. A reboot through
    that shutdown (`svc power reboot`, as the power menu does) kept the app active, and the
    alarm fired on time. On API 35, an exact alarm allowed by permission
    (`exactAllowReason=permission`) is exempt from standby, so `adb reboot` passed there.
    HultUI can't lift standby. `setAlarmClock` is exempt, but it puts an alarm icon in the
    status bar and shows as the phone's next alarm. `docs/NOTIFICATIONS.md` says what Android
    holds back.

**What is in:**
- **In `HultUI.Core`:** `INotifier`, `SystemNotification`, `ScheduleSupport`,
  `NotificationPermission` and `NotificationSetup` (`Platform/INotifier.cs`).
- **In `HultUI`:**
  - `Notifications` (`Default`, `Configure`, `RemoveLaunchArguments`), the shared rules in
    `NotifierBase`, and held clicks
  - `WindowsNotifier` and its interop (`WindowsToasts.Interop.cs`): 15 WinRT interfaces, the COM
    activator, registration and the introduction
  - `LinuxNotifier`, on `Tmds.DBus.Protocol` (now a direct reference)
  - `Application` tells `Notifications` when it has started, for held clicks
- **In `HultUI.Platform.Android`:** `AndroidNotifier`, `NotificationStore`,
  `AndroidNotifications.BeforeShowing`, the two receivers, `HultUIInitializer` (the provider,
  which also registers the Keystore store now), HultUI's bell, and tap handling in
  `HultUIActivity` (`OnCreate` and `OnNewIntent`).
- **In `HultUI.Headless`:** `HeadlessNotifier`.
- **The sample:** `samples/HultUI.Samples.Notifications`, with a button for each call and a
  `--run` mode that makes calls from words for scripts. `spikes/AndroidHello` runs it with
  `-e sample notifications`, and a tap on one of its notifications opens it.
- **Docs:** `docs/NOTIFICATIONS.md`, an app's guide, in the site's table of contents, and a
  paragraph in `docs/HEADLESS.md`.

**Buttons** came later, with a note of their own: `docs/design/NOTIFICATION-BUTTONS.md`, built
2026-12-13 (its §14).
- **Tests' private bus:** `PrivateBus` moved from Junction's tests to `tests/Shared`, so both
  test projects use one.

**Tests** (`HultUI.Headless.Tests`, 25):
- **`NotificationTests`** (11): the rules, on the fake.
- **`WindowsNotifierTests`** (5, Windows only): the toast XML's escaping, the activator's CLSID,
  show/schedule/cancel against Windows with popups suppressed, a click from another process
  through COM reaching `Activated` on the UI thread, and the opt-in delivery test (item 1).
- **`LinuxNotifierTests`** (9, Linux only; they need `dbus-daemon`): against a notification
  server of the test's own on a private bus: what `Notify` carries, one notification per tag,
  cancel, a click and its token, a dismissal, the schedule on a manual clock (with a clock that
  jumps), no server and then one, no bus, and the `Permission` deadlock (item 6).

**Checked by hand:**
- **Windows** (`samples/…/scripts/windows-check.ps1`, NativeAOT exe, from a terminal outside the
  desktop app's package): a scheduled toast arrived with the app closed and stayed in the
  Action Center; a click made as the shell makes one started the closed app, which raised
  `Activated` in about 0.6 s. A click on the running app is the COM test above.
- **Linux:** the tests above on Fedora 44 (WSL).
- **Android** (`samples/…/scripts/android-check.ps1`, on `spikes/AndroidHello`; every check
  passed on the API 35 emulator after `adb reboot`, and on API 29 after `svc power reboot`, item
  10):
  - With `POST_NOTIFICATIONS` revoked, `Permission` read `Unknown`; `RequestPermissionAsync`
    showed Android's question, and after Allow it answered `Allowed` (API 35, after the
    permissions branch merged).
  - `Scheduling` reads `WhenClosedApproximate` without exact alarms allowed (API 35, a new
    install), with an inexact alarm, and `WhenClosed` once allowed, with an exact one. On API 29
    it is always `WhenClosed`.
  - Show, the same tag replaced (one record), cancel one tag.
  - A notification scheduled 25 s out showed with the app's process gone; a cancelled one never
    did.
  - A tap in the shade started the closed app and raised `Activated`; a tap on the running app
    raised it through `OnNewIntent`; a tapped notification went.
  - After a reboot: one that fell due while the device was off showed after the boot, and one
    due after it got its alarm again and showed on time, with the app never opened.
  - After `adb install -r`: the alarm was set again and fired on time.

**Not checked:**
- **A click on a real toast on screen.** Popups were suppressed during the checks, because a
  full-screen app was in front. The COM path the check uses is the one the shell uses.
- **A real Linux desktop.** The tests use a server of their own. How GNOME or KDE shows the
  notification, and whether the window comes forward, needs a Wayland session.
- **Doze**, and standby on a device that holds alarms back. On the Galaxy Tab S4 (One UI 2,
  Android 10), notifications off read `Denied`, and the "rare" bucket held back neither of two
  exact alarms 2 minutes apart (plan 22 §4, items 9 and 11).
