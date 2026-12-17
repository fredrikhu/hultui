# Runtime permissions — design note

**Status (2026-12-12): built.** See §9.

A HultUI app on Android had no way to ask for a runtime permission (the microphone, notifications,
the camera). Each app overrode `OnRequestPermissionsResult` in its own activity and picked request
codes it hoped SDL would not use. Organizer did this in `MainActivity.RequestPermissionAsync`, and
Aperture asks for notifications with request code 4101. `HultUI.Permissions` checks and requests
permissions on every platform and says what happened.

## 1. The API

```csharp
public enum AppPermission { Microphone, Notifications, Camera }

public enum PermissionStatus { Granted, Denied, Blocked, NotDeclared }

public static class Permissions
{
    public static PermissionStatus Check(AppPermission permission);
    public static PermissionStatus Check(string androidPermission);
    public static Task<PermissionStatus> RequestAsync(AppPermission permission);
    public static Task<PermissionStatus> RequestAsync(string androidPermission);
    public static bool OpenAppSettings();
    public static bool OpenAppSettings(AppPermission permission);
}
```

- **`Check`** never asks. Any thread.
- **`RequestAsync`** asks where the system can, and says where the permission stands afterwards.
  `Granted`, `NotDeclared` and old-Android notifications come back at once, with no question.
  `Blocked` is still sent to Android, which answers at once when the permission is blocked, and
  shows the question when the person reset it in the settings since.
- **The string overloads** take an Android permission's own name
  (`"android.permission.ACCESS_FINE_LOCATION"`), for anything the enum does not cover. They return
  `Granted` on the desktop. The names of the enum's members (`android.permission.RECORD_AUDIO`,
  `POST_NOTIFICATIONS`, `CAMERA`) are those members, with the same version rules. Any other name is
  passed to Android as is: ask for what the device's Android version knows (on Android 10, ask for
  `READ_EXTERNAL_STORAGE`, not `READ_MEDIA_IMAGES`).
- **`OpenAppSettings`** opens the page where the person turns a permission on. On Android, the
  app's info page, or its notification settings for `Notifications`. On Windows, the privacy page
  for the microphone or the camera, or the notifications page. It returns false where there is no
  page: an unpackaged desktop app has none of its own, and Linux has none.

A typical caller:

```csharp
switch (await Permissions.RequestAsync(AppPermission.Microphone))
{
    case PermissionStatus.Granted: StartListening(); break;
    case PermissionStatus.Blocked:
        ShowMessage("The microphone is off for this app.", "Open settings",
            () => Permissions.OpenAppSettings(AppPermission.Microphone));
        break;
    default: ShowMessage("Speech needs the microphone."); break;   // Denied: ask again later
}
```

## 2. Where it lives

The same pattern as `CredentialStore`:
- **The facade:** the public static `Permissions` in `HultUI`, next to the internal
  `IPermissionPlatform`.
- **The desktop:** `DesktopPermissions`, the built-in platform.
- **Android:** `HultUIActivity` makes `AndroidPermissions` in `OnCreate`, then registers it from
  `RegisterServices` through the internal `Permissions.UsePlatform`.
- **A headless session:** its windowing platform answers through the internal
  `IPermissionSource`, so each session has its own. The facade asks the application the calling
  code runs for (`Application.ForCallingCode`, the rule `InvokeOnMainThread` already used).

## 3. The statuses

| Status | Meaning | What the app does |
|---|---|---|
| `Granted` | The app has it. | Use it. |
| `Denied` | The app does not have it, and asking shows the question. | Ask when the person does something that needs it. |
| `Blocked` | The system will not ask again (Android), or a privacy switch is off (Windows). | Say how to turn it on; offer `OpenAppSettings`. |
| `NotDeclared` | The app's manifest leaves it out (Android). Android refuses it without asking. | A bug in the app: add `[assembly: UsesPermission(...)]`. HultUI logs it. |

## 4. Android

**Through SDL.** The question is asked with `SDL_RequestAndroidPermission`, not with request codes
of HultUI's own. The SDL in ppy.SDL3-CS 2026.1002.1 is 3.5.0. Read from its Java
(`SDLActivity.requestPermission`, `onRequestPermissionsResult`) and its C
(`src/core/android/SDL_android.c`):
- **Request codes:** SDL numbers every permission request in the process with one atomic counter,
  starting at 0. Its own requests share that counter, so no request of HultUI's can meet one of
  SDL's. This is why HultUI builds on it.
- **SDL's own requests:**
  - SDL's audio recording (AAudio and OpenSL ES) asks for `RECORD_AUDIO` itself, and its camera
    asks for `CAMERA` itself.
  - Recording busy-waits on the calling thread for the answer.
  - An SDL recording device opened while another question is open is refused: Android cancels
    SDL's request, and SDL takes that for a no. Checked on the emulator (§7). An app that records
    through SDL asks through `Permissions` first.
- **Which thread calls back:**
  - Android's main thread, after a question.
  - The calling thread, at once, inside the call, when Android answers without a question. That
    happens when the permission is already granted, or when Android cancels the request because
    one is open.
  - HultUI therefore calls SDL on Android's main thread. Everything in `AndroidPermissions`
    except `Check` runs there.
- **What SDL reports:** a yes or a no. An empty result (Android's cancellation) arrives as a no.
  HultUI tells the two apart by when the no comes: a no that arrives inside the call is a
  cancellation.

HultUI does not override `OnRequestPermissionsResult`. SDL's own override forwards every result to
SDL, which ignores numbers it did not give out.

**One question at a time.** Android shows one question at a time. A request made while one is open
is cancelled at once, with an empty result. So:
- Requests wait in a queue.
- Two requests for one permission share one question.
- A request that Android cancels anyway waits, then is asked again. This happens when another
  question was open (SDL's own, or the app's own `RequestPermissions`). The request is asked again
  when the activity is back in front, or after a second if the other question never showed.
- After three cancellations the request says where the permission stands.

**Only in front.** A request waits until the activity is resumed:
- From the background, Android may never show the question. The activity would then keep its
  "a request is open" mark and cancel every later request.
- While a question is open, the activity is paused under it, so the queue moves on only after
  Android has answered.

**Denied or Blocked.** Android says only granted or not. The rest is worked out here.
- **With a rationale:** Not granted, with `shouldShowRequestPermissionRationale` true, is `Denied`.
  The person said no once.
- **Without a rationale:** either the person was never asked, or Android will never ask again. That
  happens after two refusals from Android 11, or after "Don't ask again" on Android 10.
  - Android does not say which.
  - HultUI keeps a record of each permission the person said no to, in the app's
    `hultui.permissions` preferences. Android keeps its own record across runs, so this one is kept
    across runs too.
  - `Check` says `Blocked` when that record is set, and `Denied` when it is not.
- **After a request that gets a no:**
  - With a rationale now: `Denied`.
  - With a rationale before the request: `Blocked`. This was the second no.
  - With the record set: `Blocked`.
  - With an answer in under 500 ms: `Blocked`. No one could have read and answered a question that
    fast, so Android answered by itself. It took 45 ms on the emulator.
  - Otherwise, `Denied`: a question showed and was closed with no choice (Back, or a tap outside).
    Android asks again next time, and the record is cleared. Android 10's question ignores Back,
    so there it stays open until the person chooses.
- **A granted permission** clears the record.

Whether a question showed cannot be seen from the activity. Android starts its question's activity
even when it answers by itself, so the app's activity pauses and loses its window's focus either
way. This was measured on API 35, and it is why the time is used instead.

What this gets wrong:
- **A permission blocked before HultUI kept its record**, for example by an older build that asked
  some other way. If Android's question activity starts cold (its process asleep) and its answer
  takes over 500 ms, the first request after that says `Denied`. The next one says `Blocked`.
- **A permission whose flags were reset outside the app** (`pm clear-permission-flags`).
  `Check` says `Blocked` until the app asks again. The request shows the question, and its answer
  corrects the record.

**Notifications before Android 13.** There is no `POST_NOTIFICATIONS` before Android 13.
`Notifications` is `Granted` there, with no question and no `SdkInt` check in the app. It is
`Blocked` when the person turned the app's notifications off in the settings
(`NotificationManager.areNotificationsEnabled`).

**Not in the manifest.** `AndroidPermissions` reads the permissions the manifest requests once
(`PackageManager.GetPackageInfo(..., GetPermissions)`). A permission that is not there is
`NotDeclared`, and HultUI logs one error line per permission under the tag `HultUI`:
`Permissions: android.permission.CAMERA is not in this app's manifest, so Android refuses it without
asking. Add [assembly: UsesPermission("android.permission.CAMERA")] to the app.`
It returns a status and does not throw, in every build: a check that throws in Debug only would
fail in the app, not in the build.

**The activity going.** `HultUIActivity.OnDestroy` completes every open request, before SDL ends the
app's loop. On Android 10 an activity finished under an open question is destroyed only once the
question closes, so its requests complete then. Each gets the status `Check` gives then (usually `Denied`), and a log line. Android
delivers no result to an activity that is gone, so a request open then would otherwise wait for
ever. A process that dies takes its waiting code with it.

**Threads.** The question runs on Android's main thread. The task `RequestAsync` returns completes
on HultUI's UI thread:
- **The UI thread posts the result.** The facade posts the result to the application the caller
  runs for, with `Application.PostUnlessGone`.
- **A plain `await` on the UI thread** resumes on the UI thread.
- **After `ConfigureAwait(false)`, code runs on the thread pool.** .NET never inlines such a
  continuation on a thread that has a synchronization context, and HultUI's UI thread has one.
- **No app code runs on Android's main thread.**
- **The task never hangs on the app.** If the application is disposed before it runs the post
  (the activity destroyed with a question open), the result is handed over on the disposing
  thread instead.
- **Code after a UI-thread `await` needs the loop.** It is itself a post to the UI thread. If the
  loop has ended by then, that code never runs, as in any UI framework: on API 29 the loop once
  ended 1 ms after HultUI settled the request. Code that must run as the activity goes belongs
  after `ConfigureAwait(false)`, or in a `ContinueWith` on the default scheduler.

## 5. Windows and Linux

**Windows.** No question exists for an unpackaged desktop app. Settings → Privacy & security keeps
three switches for the microphone. Each is a `Value` string, `Allow` or `Deny`, under
`Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\microphone`:
- **`HKLM\…\microphone`:** the device's switch ("Microphone access").
- **`HKCU\…\microphone`:** the person's switch for apps ("Let apps access your microphone").
- **`HKCU\…\microphone\NonPackaged`:** the person's switch for desktop apps ("Let desktop apps
  access your microphone").

Any one at `Deny` makes `Microphone` `Blocked`. Otherwise, or where a switch was never set, it is
`Granted`. The camera is the same under `webcam`.
- **Checked on this machine (2026-12-12):** all six values exist and read `Allow`.
- **The keys under `NonPackaged`** (`C:#Program Files#…#app.exe`) hold only `LastUsedTimeStart` and
  `LastUsedTimeStop`. They record use, not consent.
- **Not checked:** a switch turned off. Turning one off changes the person's privacy settings, so
  it was not done. The mapping is covered by unit tests against an injected reader.
- **Packaged apps:** an MSIX-packaged app has its own key and Windows' own prompt; that is not
  covered.

`Notifications` is `Granted`. Once HultUI shows notifications, `ToastNotifier.Setting` can say
whether they are off for the app. That belongs with that work.

**Linux.** Everything is `Granted`. A desktop app has no such permission. Under Flatpak the portals
ask the person themselves when the app opens the device. `OpenAppSettings` returns false.

## 6. Tests: `HeadlessPermissions`

Every `HeadlessSession` has `session.Permissions`, which `Permissions` answers from while the
session's app runs. Sessions side by side each answer for themselves.

```csharp
session.Permissions[AppPermission.Microphone] = PermissionStatus.Denied;
session.Permissions.EnqueueAnswer(PermissionStatus.Denied);    // Don't allow
session.Permissions.EnqueueAnswer(PermissionStatus.Blocked);   // Don't allow, the last time
// the app asks twice: Denied, then Blocked; a third request asks nothing
Assert.Equal(2, session.Permissions.Questions.Count);
Assert.Equal([AppPermission.Microphone], session.Permissions.SettingsOpened);
```

- **Unset, every permission is `Granted`**, as on the desktop. A test that never thinks of
  permissions sees no question.
- **A request for a `Denied` permission** shows a question, which takes the next scripted answer.
  With no answer scripted, the question is answered "Don't allow". `Granted`, `Blocked` and
  `NotDeclared` come back at once.
- **The permission takes the answer as its status.**
- **`HoldQuestions = true`** keeps questions open until `Answer(status)`, for a test of what the app
  shows meanwhile. The app's `await` goes on at the session's next pump.
- **`HasSettings = false`** makes `OpenAppSettings` return false.
- **Android names and enum members are one permission:**
  `session.Permissions["android.permission.RECORD_AUDIO"]` is `Microphone`.

`tests/HultUI.Headless.Tests/PermissionsTests.cs` (20 tests) covers:
- the fake
- the UI-thread hop, for a request from the UI thread and from a worker
- the no-hang rule, for an answer after the session is disposed, and for one posted just before it
- sessions side by side
- the Windows switches

## 7. Device checks

`spikes/AndroidPermissions` is a small HultUI app with Android 10 as its minimum. It declares
`RECORD_AUDIO` and `POST_NOTIFICATIONS`, and leaves out `CAMERA` on purpose.
- **`am start -e do <steps>`** runs the steps that `PermApp.Run` lists, and logs each answer under
  the tag `PermCheck`.
- **`scripts/permissions-check.ps1 -Serial <emulator>`** drives it:
  - It installs the app.
  - It answers Android's question by its buttons' resource ids from `uiautomator dump`.
  - It clears the app between checks (`pm clear`).
  - It prints PASS or FAIL for each check.

Run it on an emulator only: it answers whatever question is on screen.

## 8. Organizer

Organizer (`C:\Users\fredr\source\repos\fredrikhu\Organizer`) should change these files. Organizer
itself was not edited.

- **`src/Organizer.Android/MainActivity.cs`:**
  - Delete `FirstRequest`, `s_waiting`, `s_nextRequest`, `HasPermission`, `RequestPermissionAsync`
    and the `OnRequestPermissionsResult` override.
  - In `OnResume`, keep the ask-once-per-install preference for the first-launch notifications
    question. Replace its body with
    `if (Permissions.Check(AppPermission.Notifications) == PermissionStatus.Denied && !asked) { remember; _ = Permissions.RequestAsync(AppPermission.Notifications); }`.
    Drop the `SdkInt >= Tiramisu` check: below Android 13 `Check` says `Granted`.
  - `Permissions` waits until the activity is in front, so this works from `OnResume` as it is.
- **`src/Organizer.Android/AndroidVoice.cs`:** in both `RunAsync` and `BeginAsync`, replace
  `await activity.RequestPermissionAsync(Manifest.Permission.RecordAudio)` with
  `await Permissions.RequestAsync(AppPermission.Microphone)`, and switch on the status.
  - **`Blocked`:** "The microphone is off for Organizer. Turn it on in Settings", with a button that
    calls `Permissions.OpenAppSettings(AppPermission.Microphone)`.
  - **`Denied`:** the current message.
  - **`NotDeclared`:** cannot happen (the manifest declares it).

  The `MainActivity` parameter is then needed only for `RunOnUiThread` and the recognizer.
- **`src/Organizer.Android/OrganizerAndroid.cs`:** set
  `RequestNotificationPermission = async () => await Permissions.RequestAsync(AppPermission.Notifications) == PermissionStatus.Granted`,
  with no `SdkInt` check.
  - Better: change `HostServices.RequestNotificationPermission` to return `PermissionStatus`.
    `Settings.SetRemindersAsync` can then tell blocked notifications ("turn them on in Settings",
    with `OpenAppSettings(AppPermission.Notifications)`) from a single no.
  - The desktop host can then drop the delegate: `Permissions` says `Granted` there.
- **Tests (`Organizer.App`):** a headless test can now cover the reminders toggle's denied and
  blocked paths through `session.Permissions`, with no fake host delegate.

Aperture's `ApertureAndroid.AskForNotifications` (request code 4101) is the same case in this
repository. It can become `_ = Permissions.RequestAsync(AppPermission.Notifications)`, with its
once-a-run guard. That change is left for Aperture's own work.

## 9. Built (2026-12-12)

**What is in:**
- **`HultUI`:**
  - `AppPermission`, `PermissionStatus` and `Permissions` (`src/HultUI/Permissions.cs`).
  - The internal `IPermissionPlatform`, `IPermissionSource` and `DesktopPermissions`.
  - `Application.ForCallingCode`, which `InvokeOnMainThread` now uses.
  - `Application.PostUnlessGone`: a post that runs at `Dispose` if the loop never gets to it.
- **`HultUI.Platform.Android`:**
  - `AndroidPermissions`.
  - `HultUIActivity`'s `OnResume`, `OnPause` and `OnDestroy` overrides, and the registration in
    `RegisterServices`.
  - `AllowUnsafeBlocks`, for SDL's callback.
- **`HultUI.Headless`:** `HeadlessPermissions` and `HeadlessSession.Permissions`.
- **Tests:** `tests/HultUI.Headless.Tests/PermissionsTests.cs`, 20 tests, all passing. The whole
  `HultUI.Headless.Tests` suite passed (2,392), and `HultUI.slnx` builds in Release.
- **Device checks:** `spikes/AndroidPermissions` and its script.

**Checked on the API 35 emulator** (a Pixel 6 AVD), every check passing:
- **First question:** a fresh install checks `Denied` (microphone and notifications) and
  `NotDeclared` (camera). Allow gives `Granted`, on the UI thread.
- **`pm revoke` of a granted permission:** back to `Denied`.
- **Don't allow once:** `Denied`, and `Check` agrees.
- **Don't allow a second time** (`permission_deny_and_dont_ask_again_button`): `Blocked`, and
  `Check` agrees.
- **The next request:** `Blocked`, with no question, answered in under 100 ms.
- **A blocked permission after `pm revoke`:** still `Blocked`. Android keeps "don't ask again", and
  indeed shows no question, so `Check` agrees with it.
- **`pm clear`:** back to `Denied`.
- **A question closed with Back:** `Denied`, `Check` says `Denied`, and the next request shows the
  question again.
- **Notifications:** Allow gives `Granted`.
- **The camera, and an undeclared raw name (`ACCESS_FINE_LOCATION`):** `NotDeclared`, with the log
  line and no question.
- **The microphone and notifications at once:** two questions, one after the other, both `Granted`.
- **The microphone twice at once:** one question, and both requests answered.
- **The activity finished with the question open:** the task `RequestAsync` returned completed
  `Denied`, and HultUI logged it.
- **SDL's own recording request:** answered (Allow), and the device opened. `Check` then says
  `Granted`.
- **SDL asking first and HultUI asking 300 ms later:** HultUI's request waited behind SDL's
  question, then was `Granted` with no second question. SDL's device opened.
- **HultUI asking first and SDL under its question:** HultUI's request was `Granted`, and SDL's
  device was refused. That is SDL's limitation, noted in §4.
- **The app's own `RequestPermissions` and HultUI's in the same turn:** Android cancelled HultUI's.
  It was asked again after the other question, and was `Granted` with no second question.

**Checked on the API 29 emulator** (Android 10, a Pixel 3 AVD), with the same script, every check
passing. Where Android 10 differs:
- **Notifications:** `Granted` at once, with no question and no `SdkInt` check in the app.
- **The second question** shows "Deny" and "Deny & don't ask again" side by side. The latter gives
  `Blocked`. The next request is `Blocked`, with no question, answered in under 100 ms.
- **Back does not close the question.** The request rightly stays open until the person chooses.
- **An activity finished under the question** stays until the question closes. It is then
  destroyed, and the task `RequestAsync` returned completes `Denied`. In one run the app's loop
  ended 1 ms later, so code after a UI-thread `await` never ran (§4). The device app first checked
  that code, and the check failed; it now checks the task itself.
- **SDL's own recording request,** and HultUI's request behind it: as on API 35.

**On Windows**, a console app on the facade with no HultUI application reads this machine's registry:
`Granted` for all three. A raw Android name is `Granted`, and `OpenAppSettings()` returns false.
`OpenAppSettings(Microphone)` was not run: it would open Settings on the desktop. Linux's values
come from the unit tests, which CI's Linux job runs.

**Found while building**, and changed against the first draft:
1. **Window focus does not tell whether a question showed.** The first draft took "the window kept
   its focus" for "no question showed". On API 35 a blocked request still paused the activity and
   took its focus, so it read as a question closed with Back (`Denied`). The answer's time is used
   instead (§4).
2. **A cancelled request was asked again at once**, inside the same loop, and gave up after three
   tries in 3 ms. It now waits for the activity's next resume, or a second.
3. **`ConfigureAwait(false)` does not come back on the UI thread** (§4). The device app first
   checked the thread after one and read "ui thread False".
4. **Android 10's question ignores Back, and a finished activity waits under it.** The script
   answers the question there.
