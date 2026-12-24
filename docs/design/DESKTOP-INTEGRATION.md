# Desktop integration: hidden windows, the tray, task bar progress

Plan 25, step 3.3 (`docs/plans/25-feature-gaps-and-wcag-aa.md`, A8). How an app lives in the tray, and
what each platform gives it. The app's side is in [MULTI-WINDOW.md](../MULTI-WINDOW.md).

## 1. The API

```csharp
app.ExitMode = ExitMode.OnQuit;                  // Run() ends on app.Quit(), not with the last window
using var tray = new TrayIcon(iconPath, "Junction") { Menu = TrayItems, Activated = window.Show };
window.Progress = 0.4;                           // null: none
```

| Member | What it does |
|---|---|
| `Window.Hide()`, `Show()`, `IsHidden` | Off the screen and the task bar, and back |
| `Application.ExitMode`, `Quit()` | When `Run` ends. The default stays `OnLastWindowClosed` |
| `TrayIcon(iconPath, tooltip)` | The icon. `Dispose` takes it away; so does the application's end |
| `TrayIcon.IsSupported` | Whether this desktop shows one now |
| `TrayIcon.Menu`, `Activated`, `Tooltip`, `SetIcon` | Its menu, its click, its text, its picture |
| `Window.Progress` | 0 to 1 on the window's task bar button, or null |

Not in it, because no app has asked: an indeterminate or failed progress (Windows only), a middle click, a
badge, balloon tips (`Notifications` has those), and global hotkeys (section 6).

## 2. A hidden window

**It is open.** Its elements, its state and its dialogs stay, and `Run` goes on under either exit mode.
`Closed` is not raised.

- **No frame.** It is treated as a minimized window: a frame stops before drawing and keeps its paint for the
  next show. When every window is hidden, animations wait as they do in the background, so a looping spinner
  does not wake the app 60 times a second. While another window shows, they step for that one.
- **Hiding** closes what a click outside would close (menus, lists, tooltips), in the windows it owns too. A
  dialog stays.
- **`Show()`** draws first and reveals after, as the first show does, so an old picture never flashes. The
  window comes back as it was, maximized or full screen, in front and with the keyboard. One that is minimized
  comes back open. On a window that is not hidden it does what `Raise()` does, so `Activated = window.Show` is
  right in both cases. `ShowWithoutActivation` holds for every show.
- **`Raise()` shows a hidden window.** `SingleInstance`'s documented pattern ends in
  `window.Raise(launch.ActivationToken)`: a second start has to bring back the window, in apps that were
  written before there was a `Hide`. A click on a notification does the same.
- **Hidden before the first frame**, the window never appears until it is shown: how an app starts in the tray.
- **An owned window** hides with its owner and comes back with it.
- **Android, and a control in a WinForms form:** `Hide` does nothing. The one's only window is the app, the
  other's is the form's.

## 3. The end of the application

`IsRunning` was "no quit, and one of the app's windows is open". With `ExitMode.OnQuit` it is "no quit".
`Quit()` does what Cmd+Q does: every open window closes with `Closed`, and `CloseRequested` is not asked, since
the app has decided. It may be called from any thread.

With no window left, SDL's wait has nothing to wait on and looks at its queue every millisecond. The platform
therefore keeps one hidden helper window of its own for as long as the app has none.

## 4. The tray

The platform side is an optional interface of the windowing platform (`ITrayPlatform`, internal), so the
headless platform has a fake one (`HeadlessSession.TrayIcons`) that runs the same code above it.

- **The menu is asked for each time it opens** (`Func<IReadOnlyList<ContextMenuItem>>`, as `ContextMenu` takes),
  so it is never out of date. The desktop draws it: labels, separators, submenus, check marks and disabled items
  show. Icons, glyphs, shortcut hints and the danger colour do not, and mnemonics are left out.
- **Presses are posted work.** An item's action and `Activated` run on the UI thread in the loop's next pass, in
  a batch, and what they throw goes to `Application.UnhandledException`. The menu function runs inside the
  system's call, where nothing may be thrown on: what it throws is told the same way, and the last menu shows.
- **A tooltip is required.** It is the icon's name to a screen reader. On Linux, SDL ends the process when the
  desktop reads an icon without one.
- **Not supported is not an error.** The icon is made and shows nothing. An app that hides its last window must
  look at `IsSupported` first, or nobody can bring the window back.
