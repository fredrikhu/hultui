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
  dialog stays. What is fading away (`Exit`) goes at once, and what left meanwhile is not seen at the next show.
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

## 5. What each platform does

| | Hide and show | Tray | Progress |
|---|---|---|---|
| Windows 11 | Seen, with both frames: from normal, maximized, full screen and minimized (`HiddenWindowUiTests`). Hidden, with an animation that never ends: no frame and no processor time in 5 s | Seen: the icon, the menu with a submenu, a check mark and a disabled item, a click, the same by keyboard (Win+B, then Enter or Shift+F10), and the icon back after Explorer restarted (`TrayIconUiTests`) | Seen at 40 % and 80 %. It is there again after a hide |
| Linux | SDL's own hide and show. Not looked at on a real desktop | Checked against a panel of the tests' own on a private D-Bus (`LinuxTrayTests`). Not looked at on a real desktop | Sent as Unity's launcher signal. Not looked at |
| Android | `Hide` does nothing | `IsSupported` is false | Kept, shown nowhere |
| WinForms host | `Hide` does nothing | `IsSupported` is false: a form has `NotifyIcon` | Kept, shown nowhere |
| Headless | As a real window | `HeadlessSession.TrayIcons` | Kept |

"Seen" is in the reader VM (Windows 11, 26100). NVDA and Narrator were heard there too: the icon and its menu read
as a native program's do, and the progress is read on the task bar button (`docs/plans/24-reader-vm.md`, 7.10).

SDL (3.5.0, `ea7a2da`) has the tray and progress functions in all six native libraries we ship. What it does with them:

### Windows

- **Showing is the only way to maximize or restore** a window there, so a change to a hidden one is made cloaked
  (`KeepHidden`): shown to the window manager alone, without activation, and hidden again.
- **SDL gives a window its state back as it shows**, the one it had when it was hidden. A change that is itself what
  shows the window is undone by that, so `KeepHidden` shows the window as it is first and changes it after. Without
  this a window maximized while hidden came back restored, and a minimized one never came back.
- **A left click** asks our callback whether the menu is to open; a right click and the menu key go to another.
  We fill the menu in both, just before Windows opens it.
- **The menu runs a loop of its own** (`TrackPopupMenu`), so the app's loop stands still while it is open.
- **SDL puts the icon back** when Explorer has restarted, and gives the menu the light or dark look.
- **Without a picture** the icon is the program's own.

### Linux

SDL speaks the desktop's own protocols: `StatusNotifierItem` for the icon and `com.canonical.dbusmenu` for the
menu. Seven things in it that `SdlTray` and `LinuxTrayPanel` are built around:

- **No panel is fatal to more than the tray.** SDL looks for the panel once, as an icon is made, and closes the
  D-Bus connection it shares with the rest of SDL when there is none. So SDL is asked for an icon only while
  `LinuxTrayPanel` sees a panel.
- **A busy panel is no panel to it.** It waits 300 ms for the panel's answer, on our UI thread, and then makes no icon.
  A desktop that is starting can take longer. So after that `SdlTray` asks the panel itself, off the UI thread and
  without a limit, and tries again once it has answered: up to six times, with longer waits between them.
- **A panel that starts again** gets no icon from SDL, so ours is made anew.
- **An icon without a tooltip** ends the process as the panel reads it. That is why the tooltip is required.
- **Disabled and checked** are left out of the flags an entry is made with, and have to be set after.
- **The label's pointer** is kept, not its text, so it has to live as long as the entry.
- **Single entries in a submenu** cannot be taken out safely. A menu of another shape is appended whole, and the
  old one's top rows are removed after.

An entry that says the same is not told again: a panel may answer each change by asking for the whole menu.

**Known limits.** Plasma opens the menu on a left click, because SDL says that an icon with a menu is only a menu.
A menu that was empty is asked for again at a click, not when the panel would open it. Middle clicks and the
wheel do nothing.

## 6. Global hotkeys: no

SDL has none, and each system needs code of its own:

- **Windows:** `RegisterHotKey`, first come first served.
- **X11:** a grab on the root window, for every state of Caps Lock and Num Lock.
- **Wayland:** the `GlobalShortcuts` portal, where the person picks the key, and which not every desktop has.

No app here needs one. [MULTI-WINDOW.md](../MULTI-WINDOW.md#global-hotkeys) shows the Windows route, on a thread of
its own: a hotkey without a window is a message to the thread that asked for it, and SDL's loop would drop it.
The route was tried in the reader VM: Ctrl+Alt+J showed a hidden window, in front and with the keyboard.
