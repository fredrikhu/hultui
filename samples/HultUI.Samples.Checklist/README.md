# HultUI checklist

A small app that uses a reminder's buttons and a home-screen widget on the same list (plan 21 §4.2).
It is a test app of HultUI's own: Organizer in miniature, with no server.

- **The list.** Items, each with an optional time, kept in one file: `checklist.txt` in the app's
  files folder on Android, `%LOCALAPPDATA%\HultUI checklist` on Windows, `~/.local/share/HultUI checklist`
  on Linux. A process with no activity reads and writes the same file.
- **A reminder for each item still to come today**, with Done and "Snooze 10 min", which run in the
  background, and Open, which opens the app on the item.
- **A "Today" widget** (Android) in two sizes: the count and what's next when small, and a check box per
  item when large. A tick runs in the background; a tap anywhere else opens the app.

## Where the code is

| File | What it does |
|---|---|
| `ChecklistStore.cs` | The items and the file: one line per item, `id|done|HH:mm or -|text`, written to a `.new` file and moved over |
| `Reminders.cs` | The reminder for an item, and when to schedule, cancel or leave it |
| `ChecklistActions.cs` | Every change to the list, whoever makes it: the screen, a reminder's button, the widget. Each one saves the file, plans the item's reminder and updates the widget |
| `TodayWidget.cs` | The widget's trees, and what a press does with the app closed (`OnAction`) |
| `ChecklistApp.cs` | The screen, and the presses and taps that reach the running app (`Listen`) |
| `ChecklistScript.cs` | Words that drive the app from a script, for the device checks |
| `Program.cs` | The desktop app |
| `../HultUI.Samples.Checklist.Android` | The Android app: package `org.hultui.samples.checklist`, the widget's receiver and provider XML, and the hook for a reminder's press with the app closed (`ChecklistApplication`) |

A press goes to the running app's handlers when the app runs (`INotifier.ButtonPressed`,
`Widgets.Pressed`), and to `ChecklistApplication`'s hook or `TodayWidget.OnAction` when it doesn't.
Both call the same `ChecklistActions.Handle`, so the list, the reminder and the widget change the same
way either way.

## Run it

Desktop:

```powershell
dotnet run --project samples/HultUI.Samples.Checklist
```

Android (Debug, for the checks: they read the file with `run-as`):

```powershell
dotnet build samples/HultUI.Samples.Checklist.Android -c Debug -p:HultUIAndroid=true -p:EmbedAssembliesIntoApk=true
```

Then install `bin/Debug/net11.0-android/org.hultui.samples.checklist-Signed.apk`. The screen's "Add the
widget" asks the launcher to place the widget; it is also in the widget picker under "HultUI checklist".

## Script words

The desktop's `--run` and Android's `-e run "…"` (Debug only) take these words, in order
(`ChecklistScript`):

| Word | What it does |
|---|---|
| `reset` | the seed list, every reminder cancelled and planned again |
| `quiet` | cancel every reminder, shown or scheduled; the list stays |
| `add TEXT [HH:mm]` | add an item; an underscore in TEXT is a space |
| `done ID`, `undo ID` | tick or untick an item |
| `remind ID [SECONDS]` | show the item's reminder now, or after SECONDS |
| `pin` | ask the launcher to add the widget |
| `list` | write the list to the log |

The log is logcat tag `Checklist` on Android, and standard output plus `hultui-checklist.log` in the
temp folder on the desktop.

## Tests and checks

- **Headless tests:** `tests/HultUI.Samples.Checklist.Tests`, 22 of them: the file, the reminders, the
  presses wherever they run, the widget's trees at both sizes and at Android 10 and 12+, and the running
  app taking presses from a reminder and the widget.
- **Device checks:** `scripts/android-check.ps1` presses the reminders in the real shade and the widget
  in the real launcher, and reads the file and the app's screen. Its 40 checks cover plan 21 §4.2:
  - Done in the shade with the app closed: done in the file, ticked on the widget, shown at the next open.
  - A tick on the widget with the app closed: that item's reminder is cancelled.
  - Both with the app open: the screen changes at once, in the same process.
  - Open, a tap on the reminder and a tap on the widget start the app on what they were for; Snooze
    runs in the background.

  **All 40 passed on 2026-12-13** on the API 35 emulator (Pixel launcher), the API 29 emulator (Pixel
  launcher, drawn check boxes) and a Galaxy S25 (One UI, API 37).

```powershell
pwsh samples/HultUI.Samples.Checklist/scripts/android-check.ps1 -Serial emulator-5590 -Apk <...-Signed.apk>
```

A launcher can show another app's widget with the same text (the spike's checklist), so the script finds
the widget's views by their resource ids, which carry the app's package.
