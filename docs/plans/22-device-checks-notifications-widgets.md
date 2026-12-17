# Device checks for notifications and widgets

**Status (2026-12-15): the Tab S4 is done (§4, "Results"); the S25, Windows and Linux are still
planned.** Plan 21 built notification buttons and home-screen
widgets, on top of the system notifications (`docs/design/NOTIFICATIONS.md`). Their tests and
scripted checks pass, but some behaviour shows only on real hardware, a real desktop, or with a
person at the device. This plan lists those checks, the devices they need, and what to do with the
results.

## 1. What has been checked already

- **Headless:** `HultUI.Headless.Tests` and the checklist app's 22 tests, on every CI run.
- **Android emulators (API 35 and API 29, Pixel launcher):** the notifications sample's checks, its
  buttons checks (42 and 38), the widgets spike's checks, and the checklist app's 40 checks.
- **Galaxy S25 (One UI, Android 17):** the widgets spike (Release), and the checklist app's 40 checks
  (Debug). Those press reminder buttons in the real shade, and the widget in the real launcher, with
  the app closed and open.
- **Windows:** toasts shown and scheduled, and clicks and button presses sent from another process
  through COM, as the shell sends them. Popups were suppressed during the checks.
- **Linux:** the notifier's tests on Fedora 44 in WSL, against a notification server of the test's
  own on a private bus.

The "Not checked" lists this plan works from: `docs/design/NOTIFICATIONS.md` §12,
`docs/design/NOTIFICATION-BUTTONS.md` §14, `docs/design/WIDGETS.md` (status line and §13) and
`spikes/AndroidHello/README.md` ("Not done yet").

## 2. Devices

| Device | What it is | What it needs |
|---|---|---|
| **Galaxy Tab S4** | One UI 2, Android 10; the slowest device | Plugged in by USB. Plan 20 ran video on it; no notification or widget check has |
| **Galaxy S25** | One UI, Android 17; the user's phone, PIN-locked, normally in dark mode | The user, for the PIN and the by-hand steps |
| **The desk PC** | Windows 11, a 4K screen at 150 % and a 1440p screen at 100 % | A terminal outside the desktop app's package (the MSIX trap) |
| **A Linux desktop** | GNOME and KDE Plasma, both on Wayland | A machine the user picks; one with both sessions is enough |

**Left out:** the Shield TV. Android TV's launchers have no widgets, and no app posts notifications
there yet.

## 3. Rules for real devices

- **Never type a device's PIN.** The user unlocks it.
- **Never run `android-buttons-check.ps1 -Lock` on a real device.** It sets the PIN to 1234 with
  `locksettings` and then clears it. That is for an emulator of the check's own. The lock-screen
  checks below are done by hand.
- **Don't run the notifications sample's `android-check.ps1` on a real device as it is.** It reboots
  the device:
  - plain `adb reboot` skips Android's shutdown, which on Android 10 put the app in standby and held
    its alarm back a day
  - `-GracefulReboot` needs `adb root`, which a retail device refuses
  - a PIN-locked phone stops at "before first unlock", so the steps after the reboot fail

  The reboot checks below are done by hand, from the power menu.
- **Close the app with Home and then `am kill`**, never `am force-stop`, which blocks every
  broadcast, presses included.
- **Time in Release.** Debug runs are for behaviour only.
- **Put things back:** the S25's dark mode, its home screen (the checklist's and the spike's widgets
  are on it), and any battery or notification setting a check changes.

## 4. Galaxy Tab S4 (done 2026-12-15)

**Widgets:**
1. **The spike's numbers** (`spikes/AndroidHello/scripts/widget-check.ps1 -Probes`, Release): the
   cold update time with no activity running (115 ms on the S25), the size One UI 2 reports for a
   2 × 2 and how much it scales the widget, and the bitmap cap (1.5 × the screen's bytes).
2. **The checklist app's 40 checks** (`samples/HultUI.Samples.Checklist/scripts/android-check.ps1`),
   in Debug: the script reads the app's file with `run-as`, which a Release build refuses.
3. **Pinning:** the label on One UI 2's dialog, and the size Android 10 places the widget at (the
   Pixel launcher on API 29 used the minimum, 2 × 1).
4. **Dark mode on Android 10**, never seen: on the emulator neither `cmd uimode night yes` nor
   Settings switched the theme. The widget should take the `values-night` colours.
5. **Landscape:** Android 10 sends a portrait and a landscape size. Turning the tablet should show
   the landscape tree with no call to the app.
6. **The drawn check boxes with TalkBack:** they read "ticked" and "not ticked", and a double tap
   ticks one.

**Notifications:**
7. **The buttons checks** (`android-buttons-check.ps1`, without `-Lock`): the 38 that passed on the
   API 29 emulator.
8. **A background button on the lock screen**, if the tablet has a lock. `NeedsUnlock` is ignored
   before Android 12, so this records what Android 10 does with a press there.
9. **Notifications turned off in Settings.** Before Android 13 there is no question to ask, so
   `Permission` should read `Denied`, a shown notification should not appear, and
   `Permissions.OpenAppSettings(AppPermission.Notifications)` should open the app's page.
10. **A reboot from the power menu:** a reminder due during it shows after the boot, and one due
    later fires on time.
11. **App standby on Android 10**, which can hold back an exact alarm (item 10 in
    `docs/design/NOTIFICATIONS.md` §12): with the checklist in the "rare" bucket
    (`am set-standby-bucket <package> rare`), how late a reminder comes.

### Results (2026-12-15)

The SM-T830: Android 10 (API 29), One UI 2, 1600 × 2560 at 360 dpi, full-disk encryption, a
pattern lock, dark mode on. Release builds for times; Debug where a script needs `run-as`. Scripted
steps ran over USB; the by-hand steps were the user's, with the logs read over `adb`.

1. **The spike's numbers** (Release):
   - **A cold update** (process start to `updateAppWidget`): **1.75 s** through a background
     broadcast, `am broadcast`'s default (`Application.OnCreate` at 1.34 s, ten runs). **0.83 s**
     through a foreground one, as a launcher's press sends (`OnCreate` at 0.65 s, six runs).
     Android 10 starts a process for a background broadcast in its limited CPU group. The S25 takes
     0.12 s. A receiver may take 10 s.
   - **A running app:** built in 14 to 38 ms.
   - **The bitmap cap:** 24,576,000 bytes, which is 1.5 × the screen's 1600 × 2560 × 4.
   - **Nesting:** the tenth container is refused, as on every device so far.
   - **A 144 px Skia poster:** 217 ms cold, 5 to 6 ms warm.
   - **The checks:** 12 of 12 at 2 × 2. At 2 × 1 the poster check failed, because only the large
     tree has the poster (item 3).
2. **The checklist app** (Debug): **all 40 passed** with the widget at 2 × 2 (the pin check on the
   first run, the other 39 on the second). At 2 × 1, 10 failed: the widget showed only the next
   item, so there was nothing to tick. The script now stops and says to resize the widget.
3. **Pinning:**
   - The dialog's button reads **"Add"**.
   - One UI 2 placed the widget at its minimum, **2 × 1**, and reported **198 × 148 dp**. Resized by
     hand, it reported 311 × 322 dp.
   - **One UI 2 reports one size, not a range:** min and max were the same every time.
4. **Dark mode works.** The widgets showed their `values-night` colours in dark mode and their
   light ones in light mode.
   - `cmd uimode night no` does nothing on One UI 2: it still reads "yes". The user switched it in
     the quick panel.
   - **A theme change calls the app:** One UI 2 sends `APPWIDGET_UPDATE_OPTIONS`, so each widget's
     app is called (and started, if closed), and HultUI rebuilds.
5. **Landscape:**
   - **One UI 2 sends the new size on each turn** (`APPWIDGET_UPDATE_OPTIONS`): the widget that was
     311 × 322 dp in portrait became 491 × 180 dp. HultUI rebuilt it in 17 ms. There is no portrait
     and landscape pair, so the app is called every time.
   - **180 dp is below both apps' large trees (190 dp).** In landscape the checklist showed its
     small tree ("Today 0/3" and the next item) and the spike its medium one, with most of each
     widget empty.
6. **The drawn check boxes with Voice Assistant** (One UI 2's TalkBack):
   - **Touch:** it read "12:30 Walk, not ticked, double tap to activate".
   - **A double tap ticked the item:** the app's log has all three of the user's taps.
   - **It said nothing after the double tap,** only its click sound. The likely cause: an update
     empties the list and adds new rows, so the row Voice Assistant had focused goes away.
7. **The buttons checks** (Debug, without `-Lock`): **all 37 passed.** A Release build fails one,
   "the press was logged as dropped": the script turns the hook off with `run-as`.
8. **The lock screen** (the pattern): the notifications' text showed. **Done ran without the
   pattern** on a plain notification and on one whose Done has `NeedsUnlock`, with the app closed,
   and both notifications went. Android 10 has no unlock-first button, so `NeedsUnlock` does
   nothing there, as `docs/NOTIFICATIONS.md` says.
9. **Notifications off in Settings:**
   - `Permission` read **Denied**.
   - A notification shown then was not posted.
   - `RequestPermissionAsync()` returned **Denied at once**, with no question.
   - HultUI's settings intent (`APP_NOTIFICATION_SETTINGS` with the package) opened the app's own
     "App notifications" page.
10. **A reboot from the power menu:**
    - **Full-disk encryption unlocks the person's storage at boot,** without the pattern
      (`onUnlockUser` at 23:06:00, right after `LOCKED_BOOT_COMPLETED`).
    - **`BOOT_COMPLETED` came a minute later,** at 23:07:02. HultUI restored the schedule then and
      posted the three notifications that fell due during the reboot at once, on the lock screen,
      before any unlock.
    - **One due 6 minutes later came on time,** to the second.
    - Both widgets were updated at boot, the checklist in 945 ms.
11. **App standby held nothing back.**
    - **The setup:** the spike in "rare" (bucket 40), and the tablet reporting itself unplugged
      (`dumpsys battery unplug`), because standby is off while a device charges.
    - **The result:** two exact notifications, due 2 minutes apart, both came on time, within 3 s.
    - **Why:** the tablet runs standby's quotas (`app_standby_quotas_enabled=true`; "rare" gets 1
      alarm an hour), but `dumpsys alarm` never listed the app in its alarm history, and held
      neither back.
    - Put back with `dumpsys battery reset` and `am set-standby-bucket <package> active`.

**Found along the way:**
- **Two check scripts assumed a 2 × 2 widget.** `widget-check.ps1` now skips the poster when the
  widget is too short for its large tree. The checklist's `android-check.ps1` stops and says to
  resize the widget. Both were checked in portrait (all passed) and in landscape (the new messages
  came). Run them in portrait: their page search swipes one way only, and in landscape One UI
  put the spike's widget on a page the other way.
- **The checklist sample updated its widget twice per press** with the app closed, about 10 ms
  each. `ChecklistActions.Report` updated it, and HultUI updated it again after `OnAction`.
  **Fixed (2026-12-17):** `TodayWidget.OnAction` makes its `ChecklistActions` with
  `updateWidget: false`, so only HultUI's update runs; a test covers it. On the Tab S4 the
  checklist's check then passed 39 of 39, and a tick with the app closed logged one update.
- **The guide is wrong about Android 10's sizes.** `docs/WIDGETS.md` says Android 10 and 11 report
  a range and get a portrait and a landscape tree. One UI 2 reports one size and sends a new one on
  each turn and theme change (items 3 to 5).
- **Nothing is said after a double tap** on a drawn check box (item 6). A fix is a design question:
  rows that stay across updates, or something that announces the new state.
  **Fixed (2026-12-17) by announcing it:** rows can't stay before Android 12, whose `addView` always
  inflates a new child. After a press, the next update says the box's new text as an accessibility
  announcement (`docs/design/WIDGETS.md` §13.2). On the Tab S4, Voice Assistant then said
  "21:00 Read, ticked" with the app closed and "12:30 Walk, ticked" with it running.

## 5. Galaxy S25

**Notifications (with the user, for the PIN):**
1. **The lock screen:** with a reminder showing, Done runs without unlocking, and Open asks for the
   PIN first, then opens the app on that item. The sample's "Show with a locked button" asks first,
   then runs the press. Also note what One UI shows when its lock-screen setting hides content.
2. **A reboot before the first unlock:** a reminder due 2 minutes out, then a reboot, left locked
   past that time. HultUI's restore receiver waits for `BOOT_COMPLETED`, which Android sends only
   after the first unlock, so the reminder should show only then. If it does, the guide says so.
3. **Overnight Doze:** a reminder set for the morning, the phone left still with the screen off. Note
   how late it came. `SetExactAndAllowWhileIdle` may fire up to a few minutes late in Doze.
4. **One UI's sleeping apps:** with the checklist in "Deep sleeping apps" (Settings › Battery ›
   Background usage limits), whether a reminder fires and whether a widget press works. The guide
   gets the answer.
5. **Exact alarms on a new install:** what `Scheduling` reads before and after "Alarms & reminders"
   is allowed. On the API 35 emulator it read `WhenClosedApproximate`, then `WhenClosed`.
6. **The permission question:** after notifications are turned off, `RequestPermissionAsync` shows
   Android's question. After two refusals it returns `Denied` at once, and `OpenAppSettings` opens
   the right page.

**Widgets:**
7. **The largest font and screen zoom** (Settings › Display): every tree of the checklist's and the
   spike's widgets, and whether any is cut off. Note the heights, as `docs/WIDGETS.md` gives them at
   the default size.
8. **Wallpaper colours:** after a new colour palette, the widget takes the new system colours
   (`values-v31`), with or without an update from the app.
9. **TalkBack on the real check boxes** (Android 12 and later): it reads the item and whether it is
   ticked, and a double tap ticks it.
10. **Two Today widgets:** both update, and removing one leaves the other working.
11. **A widget stack** (One UI): the Today widget stacked with another; its size and its presses.
12. **A reboot, then the unlock:** the widget shows the current list, and its first press works.
13. **Dropped:** the checklist app's 40 checks in Release. The script reads the app's file with
    `run-as`, which a Release build refuses, so they run in Debug only.

## 6. The desk PC (Windows)

Use the sample published in Release (`dotnet publish samples/HultUI.Samples.Notifications -c Release
-r win-x64`), as `windows-check.ps1` does, and run it from a normal shell. The clicks
can be made by the user or by Claude with computer use, which sends real mouse input.
1. **A click on a toast's body**, with the app running (`Activated` on the UI thread) and closed
   (the app starts and gets `Activated`).
2. **Buttons pressed with the mouse:** a background button with the app running and closed
   (`ButtonPressed`, not `Activated`), and an `OpensApp` button.
3. **From the Notification Center:** a click on a toast after its banner has gone.
4. **Do not disturb:** a shown and a scheduled toast go to the Notification Center with no banner,
   and a click there still works.
5. **Settings › System › Notifications:** the app shows with its name and icon. Turned off there,
   `Permission` reads `Denied`, and a toast doesn't show.

## 7. The Linux desktop

On GNOME and on KDE Plasma, both on Wayland, with the notifications sample:
1. **Show:** the title, body, icon and app name.
2. **The same tag** replaces the notification, and a cancel removes it.
3. **Three buttons** show and raise `ButtonPressed`.
4. **A click** raises `Activated` and brings the window to the front.
5. **A dismissal** is reported.
6. **A schedule over sleep:** one due while the computer sleeps shows within a minute of waking
   (`WhileRunning`).
7. **A notification left after the app quit:** what each desktop does with a click on it. HultUI
   can't start the app from there.

## 8. Order and time

1. **The Tab S4** (§4): done 2026-12-15, in about two hours with the user.
2. **The S25 with the user** (§5 items 1, 2, 5 to 12): about an hour and a half. Then Doze overnight
   (item 3), and sleeping apps (item 4) whenever it's convenient.
3. **Windows** (§6): about an hour.
4. **Linux** (§7): about an hour per desktop, once there's a machine.

## 9. What to do with the results

- **Record each result here**, with the date and the build (Debug or Release).
- **Update the notes' lists:** move each item from "Not checked" to "Checked" in the design notes
  above, and add new traps to the guides (`docs/NOTIFICATIONS.md`, `docs/WIDGETS.md`).
- **A bug gets its own PR**, with a headless test where one can catch it.

## 10. Other widget work left

Not device checks, but still open from plan 21:
- **Organizer's hand-over** (plan 21 step 7). `docs/design/WIDGETS.md` §9 says what Organizer
  would change. Organizer's own session builds its widget, so this step is handing that over.
- **A decision:** whether to add a headless check that a tree fits the size it claims
  (`docs/design/WIDGETS.md` §13.4). It would be new API, so it needs a design note the user
  approves.

Left out of this version on purpose (`docs/design/WIDGETS.md` §10): scrolling lists, a
configuration screen, different content per placed widget, generated previews, a colour per part,
lock-screen widgets and desktop widgets.
