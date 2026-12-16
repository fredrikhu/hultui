# Buttons on system notifications — design note

**Status (2026-12-13): approved by the user, built (§14), and merged in PR #64.** Also checked on
the S25 through the checklist app (§14, "Checked"). Plan 21 §2. This note extends
`docs/design/NOTIFICATIONS.md`, which left buttons out (its §9).

**The user's decisions (2026-12-13):**
- A press raises a **new event, `ButtonPressed`**. `Activated` stays the tap on the body.
- **Android runs a background press without opening the app**, through a hook the app sets in its
  `[Application]` subclass (§5.3).
- **Every recommendation in §13 is taken:**
  - every press removes the notification
  - `OpensApp` is false by default
  - `NeedsUnlock` is off by default
  - button ids use `A–Z a–z 0–9 . - _`
  - the hook has eight seconds
  - a tag can't start with `hultui-button:`
  - the names are as written

## 1. What it is for

A button does a small thing from the notification itself: "Done", "Snooze", "Skip today", "In bed
now". It doesn't open the app unless it says so.

Organizer, the real user (its own repository and session; read here, never edited), has these
cases. Its reminders come from `NudgePlanner`, keyed by tags such as `task:{id}:{date}`:

| Reminder | Buttons that fit | Today |
|---|---|---|
| Task due, and a snoozed task | Done, Snooze | The tap opens Tasks. `TaskItem.SnoozedUntil` exists, and the planner schedules a reminder from it, but no button sets it yet. |
| Habit cue | Done, Skip today | The tap opens Today. |
| Bedtime | In bed now | The tap opens the app and logs that moment as the night's bedtime. |
| Morning plan, evening check-in, weekly review | None | The tap opens the page. |

Development and checks run on HultUI's own test apps (plan 21 §4): the Notifications sample,
extended, and a new checklist app that is Organizer in miniature.

## 2. The API

In `HultUI.Core.Platform`, next to `SystemNotification`:

```csharp
public sealed record SystemNotification(string Tag, string Title, string Body)
{
    public const int MaxTagLength = 64;
    public const int MaxButtons = 3;

    /// <summary>Buttons under the text, in order; at most MaxButtons. Empty: none.</summary>
    public IReadOnlyList<NotificationButton> Buttons { get; init; } = [];

    // Equality compares Buttons item by item, so a test can compare a shown notification with
    // one it built (a record would compare the list by reference).
}

/// <summary>A button on a notification.</summary>
/// <param name="Id">What ButtonPressed hands back: 1 to 32 characters from A–Z, a–z, 0–9, '.', '-'
/// and '_', unique within the notification, not "default".</param>
/// <param name="Label">The button's text: short, and not empty.</param>
public sealed record NotificationButton(string Id, string Label)
{
    public const int MaxIdLength = 32;

    /// <summary>True: the press brings the app forward, then raises ButtonPressed there, as a tap
    /// on the body does. False (the default): the press runs without opening the app (§4).</summary>
    public bool OpensApp { get; init; }

    /// <summary>Android 12 and later, on a locked phone: the press asks for the unlock first.
    /// Elsewhere it does nothing.</summary>
    public bool NeedsUnlock { get; init; }
}

/// <summary>A press: the notification's tag and the button's id.</summary>
public sealed record NotificationButtonPress(string Tag, string ButtonId);

public interface INotifier
{
    // … everything there today, plus:

    /// <summary>
    /// The person pressed a button: on HultUI's UI thread, where the app is running. A press that
    /// arrives before any handler (one that started the app) is kept, and raised once the first
    /// handler subscribes. A press with OpensApp brings the primary window forward first.
    /// With the app closed, Android runs AndroidNotifications.ButtonPressedWhileClosed instead (§5.3).
    /// </summary>
    event Action<NotificationButtonPress>? ButtonPressed { add { } remove { } }
}
```

**The event has an empty default body**, so an `INotifier` written outside HultUI keeps compiling.
It never raises a press, which is right for a notifier that shows no buttons. HultUI's own
notifiers and `HeadlessNotifier` implement it.

In `HultUI.Platform.Android`, next to `BeforeShowing`:

```csharp
public static class AndroidNotifications
{
    public static Func<Context, SystemNotification, DateTimeOffset, bool>? BeforeShowing { get; set; }

    /// <summary>
    /// A press on a button without OpensApp, with no HultUI application running in this process.
    /// Runs on Android's main thread, in a receiver; HultUI ends the receiver when the task
    /// completes, or after 8 seconds. Set it in the app's [Application] subclass's OnCreate.
    /// </summary>
    public static Func<Context, NotificationButtonPress, Task>? ButtonPressedWhileClosed { get; set; }
}
```

In `HultUI.Headless`: `HeadlessNotifier.Press(tag, buttonId)` and `HeldPresses` (§8).

## 3. Rules every platform follows

They go in `NotifierBase`, as the tag rules did, and are tested once on the fake:
- **At most three buttons.** That's Android's limit. Windows takes five, and Linux servers vary.
  A fourth throws `ArgumentException`, as a long tag does.
- **Button ids** are 1 to 32 characters from `A–Z a–z 0–9 . - _`, unique within the notification
  (ordinal comparison). `default` is refused, because Linux uses that key for the body. This
  character set lets every platform put the id in its own argument string without escaping.
- **A label** is not empty. HultUI doesn't cut it; each system shortens a long one its own way.
- **Every press removes the notification.** Windows always does, and a button can't keep it
  there. HultUI does the same on Android and Linux, so a press looks the same everywhere. An app
  that wants something to stay ("Snoozed until 14:10") shows a new notification with the same tag.
- **A scheduled notification keeps its buttons.** They are in Android's list on disk and in
  Windows' scheduled toast.
- **A tag can't start with `hultui-button:`.** That's what Windows' button arguments start with
  (§6). It's a new `ArgumentException` in `SystemNotification.CheckTag`.
- **A press and a tap are separate.** A tap on the body raises `Activated`, as today. A press
  raises `ButtonPressed`. Neither raises the other.

## 4. Where a press goes

| | App running | App closed |
|---|---|---|
| **Android, `OpensApp`** | `HultUIActivity` comes forward (`OnNewIntent`), then `ButtonPressed` | The app starts (`OnCreate`); the press is held until a handler subscribes |
| **Android, background** | `ButtonPressed` on the UI thread; the window stays where it is | `ButtonPressedWhileClosed`, in a receiver with no activity (§5.3) |
| **Windows, `OpensApp`** | The window comes forward, then `ButtonPressed` | COM starts the app; the press is held until a handler subscribes |
| **Windows, background** | `ButtonPressed`; the window stays where it is | COM starts the app **with its window**, as for `OpensApp` (§6) |
| **Linux** | `ButtonPressed`; with `OpensApp`, the window comes forward with the server's token | Nothing: the press reaches no one, as a tap doesn't today |

**"App running"** means a `HultUI.Application` that isn't disposed lives in the process. On
Android, a process can outlive its activity, or start without one for a receiver. In both cases
there is no application, and the hook runs instead.

So **an app handles a press in two places**: a `ButtonPressed` handler where the app runs (every
platform), and, on Android only, the hook for when it doesn't. Both should call the same shared
code: for example, Organizer's "mark the task done", applied to the live store in one case and to
the saved data in the other. A press is never delivered to both.

## 5. Android

### 5.1 Showing

`AndroidNotifier.Post` adds one `Notification.Action` per button, in order:
- **No icon.** Android 7 and later show none on action buttons in the standard layouts (a watch
  shows the label).
- **The intent:**
  - **`OpensApp`:** the app's launch intent, as the body tap uses, with two extras, the tag
    (`org.hultui.notification.tag`) and the button (`org.hultui.notification.button`), and a data
    URI of its own: `hultui-notification:<tag>#<id>`. `Intent.filterEquals` compares data, so each
    (tag, button) gets its own `PendingIntent` instead of the last one's extras.
  - **Background:** `PendingIntent.GetBroadcast` to a new receiver,
    `org.hultui.notifications.ButtonReceiver`, not exported, with the same data URI.

  Both are `Immutable`.
- **Android 12 and later:** `NeedsUnlock` sets `SetAuthenticationRequired(true)`.

The body tap keeps the launch intent with only the tag extra. `spikes/AndroidHello` picks the
Notifications sample by that extra, and it stays on every intent.

### 5.2 A press with `OpensApp`

It has to be an activity intent. From Android 12, an app may not start an activity from a
receiver or a service just after a notification press: the "trampoline" rule.

`HultUIActivity.OnCreate` and `OnNewIntent` already hand the intent to `AndroidNotifier.Tapped`.
That method now also reads the button extra:
1. It removes both extras, so a re-created activity doesn't deliver the press twice. (That holds
   only in the same process; §14 item 1 covers the rest.)
2. It cancels the notification (`Cancel(tag, 1)`). Android removes a tapped notification by itself
   (auto-cancel), but not a pressed one.
3. It raises `ButtonPressed`, held until a handler subscribes.

### 5.3 A background press

`ButtonReceiver.OnReceive`, on Android's main thread:
1. **Removes the notification at once.** The person sees the press land, even if the app's work
   takes a while.
2. **App running in this process:** posts the press to the UI thread through `ButtonPressed`, as a
   tap does, and returns.
3. **App not running, hook set:** calls `GoAsync()`, then the hook. The receiver doesn't block
   while it waits. On Android's main thread, `await` resumes through the looper, so blocking there
   would deadlock the hook. Instead, the receiver finishes the broadcast when the task completes,
   or after **8 seconds**, under the 10 seconds Android allows a receiver. Work still running after
   that may be lost when Android stops the process. A hook that needs the network or longer starts
   a job (`JobScheduler`). From a notification press, Android also lets the app start a foreground
   service.
4. **App not running, no hook:** logs `Notifications: "<tag>" button "<id>" pressed with the app
   closed and no ButtonPressedWhileClosed set; dropped` and returns.

**An exception in the hook** is logged with the tag and button. The notification is already gone.

**A hook that changes the app's data** should also re-plan and update anything that shows that
data (a widget, plan 21 Part B). `Notifications.Default` works in that process, because
`HultUIInitializer` registers it everywhere (NOTIFICATIONS.md §5.4).

**Rejected: holding the press on disk until the app next opens.** The person presses Done and
nothing happens until they open the app, which reads as broken. And it is still the hook's work,
done later.

### 5.4 Scheduled notifications

`NotificationStore` writes a `buttons` array on each entry
(`{"id", "label", "opensApp", "needsUnlock"}`). An entry from today's build has none and reads as
no buttons, so an update loses nothing.

### 5.5 What Android sets and HultUI can't change

- **Three buttons**, in the order given. The shade may show only the first ones on a collapsed
  notification; expanding it shows all of them.
- **A watch** that mirrors the phone's notifications shows the buttons too. A background press
  from a watch reaches the same receiver.
- **Android TV** shows no notification shade with buttons. Nothing here is for TVs.
- **Below Android 12**, `NeedsUnlock` does nothing: a background press runs on a locked phone.
  An `OpensApp` press always asks for the unlock first, because it starts an activity.

## 6. Windows

**The XML** gets an `<actions>` element after `<visual>`, with one `<action>` per button:

```xml
<toast launch="task:42:2026-12-14">
  <visual>…</visual>
  <actions>
    <action content="Done"   arguments="hultui-button:b:done:task:42:2026-12-14"   activationType="background"/>
    <action content="Snooze" arguments="hultui-button:b:snooze:task:42:2026-12-14" activationType="background"/>
  </actions>
</toast>
```

- **The arguments** are `hultui-button:` + `f` (`OpensApp`) or `b` (background) + `:` + the id +
  `:` + the tag. The id has no `:` (§3), so the first two colons after the prefix split the
  string, and the tag may hold colons of its own. The body's `launch` stays the raw tag, so toasts
  scheduled before the update still work after it.
- **Labels and arguments are escaped** with `SecurityElement.Escape`, as the title and body are.
- **A press** reaches the COM activator's `Activate`, which hands `invokedArgs` to
  `ToastActivator.Deliver`, as a tap does. The prefix tells the two apart. `f` brings the window
  forward; `b` doesn't.
- **With the app closed**, Windows starts it through COM (`-HultUINotification -Embedding`) for
  both kinds. An app without a package has no background task for Windows to start instead. The
  app starts as usual, with its window. The press is held until a handler subscribes, as a tap is.
  Starting an app without its window, to handle the press and exit, is left for later (§11).
- **Windows removes the toast** after a press, from the screen and from the notification centre.

## 7. Linux

- **`Notify`'s actions array** gets one pair per button after `default`: the button's id, then its
  label (`["default", "Open", "done", "Done", "snooze", "Snooze"]`). The ids are keys of their
  own; `default` is refused (§3).
- **HultUI keeps each notification's buttons** with the id-to-tag map it keeps today, so
  `ActionInvoked(id, key)` becomes (tag, button), along with whether the button opens the app.
- **`ActivationToken`** arrives just before `ActionInvoked`, as for a tap. It brings the window
  forward for an `OpensApp` press and is dropped for a background one.
- **A server without the `actions` capability** gets no actions, as today. The notification
  shows without buttons, and nothing is raised.
- **The server closes the notification** after an action, unless the `resident` hint is set.
  HultUI doesn't set it, which follows §3's rule.
- **With the app closed**, a press reaches no one, as a tap doesn't today (NOTIFICATIONS.md §4).

## 8. Headless

```csharp
public sealed class HeadlessNotifier : INotifier
{
    /// <summary>The person presses a button on the tag's notification: ButtonPressed on the
    /// session's UI thread at its next frame, or held until a handler subscribes. The
    /// notification goes, as a pressed one does.</summary>
    /// <exception cref="InvalidOperationException">Nothing with that tag shows, or it has no
    /// button with that id.</exception>
    public void Press(string tag, string buttonId);

    /// <summary>How many presses wait for a handler.</summary>
    public int HeldPresses { get; }
}
```

The hook isn't run headless. It needs an Android `Context`. An app keeps it thin: open the saved
data, call shared code. The shared code is what its tests cover.

## 9. Tests and checks

**`NotificationTests`** (on the fake, through the shared base):
- a fourth button, an empty or 33-character id, an id with a space or a colon, `default`, two
  buttons with one id, and an empty label: each throws
- a tag starting `hultui-button:` throws
- a press is raised on the UI thread; a press before any handler is held, then raised
- a press removes the notification; `Activated` isn't raised by a press, nor `ButtonPressed` by a
  tap
- a scheduled notification's buttons are there once it shows
- two notifications built alike are equal, buttons included

**`WindowsNotifierTests`** (Windows only, popups suppressed):
- the XML: `<actions>`, escaping (`&`, `<`, `"` in a label), and both activation types
- the argument encoding both ways, with a tag that holds colons
- a scheduled toast carries the actions
- a press from another process through `CoCreateInstance` and `Activate` reaches `ButtonPressed`
  on the UI thread, as the tap test does now

**`LinuxNotifierTests`** (the private bus):
- the actions array
- `ActionInvoked` with a button key raises `ButtonPressed`; with `default`, `Activated`
- a server without `actions` gets no button keys
- the token comes with an `OpensApp` press only

**Android, by script** (emulators on API 35 and API 29; NOTIFICATIONS.md's AVD traps apply). The
shade is opened with `cmd statusbar expand-notifications`, and a button is pressed at its bounds
from `uiautomator dump`:
- **The Notifications sample** (`spikes/AndroidHello -e sample notifications`), with "Show with
  buttons" and `--run` words for buttons:
  - an `OpensApp` press with the app closed starts it, and the press shows in the sample's log
  - the same with the app running, through `OnNewIntent`
  - a background press with the app running raises the event with the app left in the
    background
  - a press removes the notification
  - a scheduled notification keeps its buttons after a reboot (`svc power reboot` on API 29)
  - `NeedsUnlock` asks for the unlock on API 35's lock screen
- **The checklist app** (plan 21 §4.2), for the hook:
  - Done in the shade with the process gone (`am kill`) marks the item done in its file, seen at
    the next open
  - "Snooze 10 min" schedules a new reminder ten minutes on, which then shows
  - with no hook set, the press is logged as dropped

**By hand on the S25:** a press on each kind, on the lock screen too.

**Windows by hand** (`windows-check.ps1`): a background press on a toast with the sample closed
starts it, and the sample logs the press.

## 10. What Organizer would change

Organizer isn't edited here. Its own session would, once this is merged:
1. **`NotifierReminders.Schedule`** sets `Buttons` from the nudge's kind (§1's table). The choice
   belongs in Organizer.Core, next to `NudgePlanner`. Buttons don't change tags, so nothing already
   scheduled moves.
2. **`OrganizerApp`** subscribes to `ButtonPressed` next to `Activated`:
   - **Done:** what a tick on Today does (`TaskLogic`'s completion, or a habit's log)
   - **Snooze:** sets `SnoozedUntil`; the re-plan after every change schedules it
   - **Skip today:** the habit's skip
   - **In bed now:** `LogBedtime(h, night, now)`, as `BedtimeClicked` does, without opening Today
3. **`OrganizerApplication.OnCreate`** sets `AndroidNotifications.ButtonPressedWhileClosed` to a
   new `AndroidReminders.Pressed`. That's the part with real work. Today `OpenStore` reads the
   saved data with an `InMemoryCredentialStore` ("nothing here talks to the server"), so a write
   there needs one of:
   - saving locally, to sync at the next open
   - opening the store with `CredentialStore.Default`, which works in every process, and syncing
     at once

   That's Organizer's call. After the change, `Replan` drops the evening check-in or schedules the
   snooze.
4. **On the desktop**, the toasts get the same buttons with no other change. A background press
   with Organizer closed opens it (§6).
5. **Tests:** `HeadlessNotifier.Press` in `Organizer.App.Tests`, beside the existing click tests.

## 11. Not covered by this note

- **Replies:** a text field in the notification (Android `RemoteInput`, Windows `<input>`)
- **Button icons**, Windows' button styles (`hint-buttonStyle`), images, progress bars
- **A button that keeps its notification** (§3; Windows can't)
- **Windows: starting a closed app without its window** to handle a background press, then
  exiting (§6)
- **Android's system-made "smart" actions** (an address's map, for one), which Android may add on
  its own. HultUI leaves Android's default.
- **Telling the app that a notification was dismissed**, as before (NOTIFICATIONS.md §9)

## 12. Size

About **seven days**:
- **The API, the rules, the fake and their tests:** about one day.
- **Windows:** about one day: the XML, the arguments, the activator's parse, the tests.
- **Linux:** about half a day.
- **Android:** about two and a half days: the actions, the receiver and the hook, the store's
  buttons, and the emulator runs on API 35 and API 29.
- **The test apps and the docs:** about two days: the sample's buttons and scripts, the checklist
  app's notification half, a "Buttons" section in `docs/NOTIFICATIONS.md`, and §10 as the
  hand-over.

## 13. Questions for the user

Answered on 2026-12-13: the recommendation on each.

1. **Dismissal (§3).** Every press removes the notification, as Windows forces (recommended)? Or a
   `Dismisses` switch that works on Android and Linux only?
2. **The default for `OpensApp` (§2).** False, so a button runs without opening the app unless it
   says so (recommended: that's what buttons are for)? Or true?
3. **`NeedsUnlock` (§2, §5.5).** Off by default, as Android's own default is (recommended)? Or on
   by default for background presses?
4. **Button ids (§3).** 1–32 characters from `A–Z a–z 0–9 . - _` (recommended)? Or any text, which
   each platform would then escape?
5. **The hook's cut-off (§5.3).** Eight seconds (recommended)?
6. **The reserved tag start (§3, §6).** A tag starting `hultui-button:` throws (recommended)? Or
   the body's launch argument gets a format of its own, with a fallback for toasts scheduled before
   the update?
7. **Names.** `NotificationButton`, `NotificationButtonPress`, `INotifier.ButtonPressed`,
   `SystemNotification.Buttons` and `MaxButtons`, `AndroidNotifications.ButtonPressedWhileClosed`,
   `HeadlessNotifier.Press` and `HeldPresses`.

## 14. Built (2026-12-13)

Built as written, with these changes, each for a reason found while building it:

1. **A rebuilt activity no longer delivers an old tap or press again.** On the emulator, `am kill`
   of the app in the background, then Open in the shade, showed the notification again. Android
   rebuilt the activity with the intent that first started it, extras and all, and then handed the
   new one to `OnNewIntent`. Removing the extras (§5.2) holds only in the process that removed
   them. So `HultUIActivity.OnCreate` hands its intent to `Tapped` only when the activity isn't
   restored from saved state and wasn't reopened from the recent apps
   (`IsFirstDelivery`). This was true of taps before buttons too. The spike's `-e run` words
   follow the same rule, since they ran twice for the same reason.
2. **A blank label is refused**, not only an empty one: a label of spaces shows an empty button.
3. **Windows drops arguments that start with `hultui-button:` but don't parse**, with a line on
   stderr, so they never reach `Activated` as a tag.
4. **The hook was checked through `spikes/AndroidHello`**, not the checklist app (plan 21 §4.2),
   which wasn't built yet. The spike got an `[Application]` class, `HelloApplication`, that
   configures the sample and sets `ButtonPressedWhileClosed`: after an `await`, it runs the
   sample's shared press code, `NotificationsDemo.HandlePress`. A file `files/no-button-hook`
   leaves the hook unset.
5. **`HeldActivations` became `HeldActivations<T>`**, one for clicks and one for presses, so a
   press waits for a `ButtonPressed` handler and a click for an `Activated` one.
6. **`SystemNotification` copies the button list**, so changing it afterwards changes nothing, and
   prints its buttons, so a test's failure shows them.

**Checked:**
- **Headless:** 8 new tests in `NotificationTests`, and the whole `HultUI.Headless.Tests` suite
  (2,478) on Windows.
- **Windows:** 4 new tests in `WindowsNotifierTests`, including a press from another process
  through COM, background and `OpensApp`. Windows takes toasts with actions, shown and scheduled.
  `windows-check.ps1` gained a closed-app press: a background press on a toast started the
  published sample, which logged `ButtonPressed` and not `Activated`.
- **Linux:** 3 new tests in `LinuxNotifierTests`, on Fedora 44 in WSL with a private bus: 12 of 12.
- **Android:** `samples/HultUI.Samples.Notifications/scripts/android-buttons-check.ps1`, on
  emulators: 42 checks on API 35 (with `-Lock`) and 38 on API 29, all passed. It presses buttons
  in the real shade: background and `OpensApp`, with the app in the background and closed; Snooze
  through the handler and through the hook; the hook's `await`; no hook; a scheduled notification's
  buttons read back from disk; `NeedsUnlock` behind the PIN on API 35. By hand on API 35, after
  item 1: Open with the app swiped out of the recent apps, a fresh task, reached `ButtonPressed`
  through `OnCreate`.
- **The checklist app** (plan 21 §4.2, `samples/HultUI.Samples.Checklist`), later the same day: its
  reminders have Done, Snooze and Open (`OpensApp`), and its `[Application]` class sets
  `ButtonPressedWhileClosed`. Its `scripts/android-check.ps1` presses them in the real shade, with
  the app closed and with it open, and all 40 of its checks passed on the API 35 and API 29
  emulators and the Galaxy S25 (One UI, API 37).
- **The Galaxy Tab S4** (One UI 2, API 29), 2026-12-15: all 37 of `android-buttons-check.ps1`'s
  checks without `-Lock`, and the checklist's 40. On its lock screen (a pattern), Done ran without
  the unlock, with `NeedsUnlock` too, as Android 10 has no unlock-first button. Plan 22 §4.

**Not checked yet:**
- The S25's lock screen: `NeedsUnlock` was checked behind a PIN only on the API 35 emulator, and
  the checklist's buttons don't use it.
- A real toast's buttons pressed with the mouse (the checks call `Activate` as the shell does).
- A real Linux desktop's server (GNOME, Plasma).

**What is in:**
- **`HultUI.Core`:** `NotificationButton`, `NotificationButtonPress`, `SystemNotification.Buttons`
  and `MaxButtons`, the reserved tag start in `CheckTag`, and `INotifier.ButtonPressed` with an
  empty default.
- **`HultUI`:** the rules and held presses in `NotifierBase`; Windows' actions and their arguments;
  Linux's action pairs.
- **`HultUI.Platform.Android`:** the actions, `ButtonReceiver`, `ButtonPressedWhileClosed`, the
  buttons in `NotificationStore`, and `HultUIActivity.IsFirstDelivery`.
- **`HultUI.Headless`:** `HeadlessNotifier.Press` and `HeldPresses`.
- **The sample:** "Show with buttons", "Schedule with buttons", "Show with a locked button", the
  words `show-buttons`, `schedule-buttons` and `show-locked`, and presses in its log.
- **Docs:** a "Buttons" section and the Android hook in `docs/NOTIFICATIONS.md`; a line in
  `docs/HEADLESS.md`.
