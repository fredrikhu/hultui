# Device checks for notifications and widgets

**Status (2026-12-13): planned, nothing run.** Plan 21 built notification buttons and home-screen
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

## 4. Galaxy Tab S4 (first: nothing has run on it)

**Widgets:**
1. **The spike's numbers** (`spikes/AndroidHello/scripts/widget-check.ps1 -Probes`, Release): the
   cold update time with no activity running (115 ms on the S25), the size One UI 2 reports for a
   2 × 2 and how much it scales the widget, and the bitmap cap (1.5 × the screen's bytes).
2. **The checklist app's 40 checks** (`samples/HultUI.Samples.Checklist/scripts/android-check.ps1`),
   in Release.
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
13. **The checklist app's 40 checks in Release** (they ran in Debug).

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

1. **The Tab S4** (§4): about half a day, mostly scripted.
2. **The S25 with the user** (§5 items 1, 2, 5 to 13): about an hour and a half. Then Doze overnight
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
