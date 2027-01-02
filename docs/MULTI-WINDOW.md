# Multi-Window Support

HultUI applications can open multiple windows from a single event loop. All windows share the application's theme and animation system, but have independent element trees, layout, and rendering.

---

## Quick Example

```csharp
using HultUI;
using HultUI.Core.Builders;
using HultUI.Core.Primitives;

using var app = new Application("Main Window", 800, 600);
app.Theme = Theme.Dark;
app.SetRoot(Text.New("Primary window").Padding(24));

// Open a second window
var secondary = app.CreateWindow("Inspector", 400, 300);
secondary.SetRoot(Text.New("Secondary window").Padding(24));

secondary.Closed += () => Console.WriteLine("Inspector closed");

app.Run();  // runs until all windows are closed
```

---

## Creating Windows

The `Application` constructor creates the primary window. Use `CreateWindow` for additional windows:

```csharp
// Primary window (created automatically)
using var app = new Application("My App", 800, 600);

// Additional windows
var settings = app.CreateWindow("Settings", 400, 300);
var preview = app.CreateWindow("Preview", 600, 400);
```

Each window gets its own element tree via `SetRoot`:

```csharp
app.SetRoot(new MainView().Mount());           // primary window
settings.SetRoot(new SettingsView().Mount());   // settings window
preview.SetRoot(new PreviewView().Mount());     // preview window
```

---

## Window Lifecycle

### Closing

Windows can be closed by the user (clicking the OS close button) or programmatically:

```csharp
window.Close();
```

Listen for the close event to clean up state:

```csharp
window.Closed += () =>
{
    // window is closing -- update your state
    isWindowOpen = false;
};
```

### Event Loop

`app.Run()` drives all windows from a single event loop. It continues until every window is closed or the application quits. Closed windows are automatically disposed and removed from the window list.

- **`app.Quit()`** ends the application from any thread. Every open window closes and raises `Closed`. Neither `CloseRequested` nor `SessionEnding` is asked, so ask about unsaved work first.
- **`app.ExitMode = ExitMode.OnQuit`** keeps `Run()` going without a window, for an app that lives in the tray. `PrimaryWindow` throws while there is none, and `CreateWindow` makes a new one. The default is `OnLastWindowClosed`.

### When Windows signs out or shuts down

Windows asks each app first. `app.SessionEnding` is that question, on the UI thread:

```csharp
app.SessionEnding += request =>
{
    if (!document.IsDirty) return;
    if (request.CanBlock) request.Block($"{document.Name} has changes that are not saved.");
    else document.SaveDraft();   // "Shut down anyway": the last chance
};
app.SessionEndCancelled += AskToSave;   // "Cancel": the user is back
```

An app that can save without asking has Windows wait for it instead:

```csharp
app.SessionEnding += request =>
{
    if (document.IsDirty) request.WaitFor(document.SaveAsync(), $"Saving {document.Name}.");
};
```

- **Say nothing and the session may end.** An app with no handler never holds Windows up.
- **`Block(reason)`** lets the user decide. Windows shows the reason beside the app's name, with "Shut down anyway" and "Cancel". Keep it to one short sentence.
- **`WaitFor(work, reason)`** holds the shutdown until the task is done, while the app goes on running. Windows shows the reason after five to nine seconds. Work that fails blocks, as `Block` does, and its exception goes to `Application.UnhandledException`. Later than about four seconds it cannot block any more: `SessionEnding` is then raised again with `CanBlock` false.
- **The user can still end it.** "Shut down anyway" leaves an app that blocked about a second, and ends one that waits for a save at once. Write files so that a half-written one is never left: to a new file, then `File.Move` over the old. An installer waits about 35 seconds.
- **Both must be called before the handler's first `await`.** Later they throw: the system has its answer by then.
- **`request.Reason`** says which it is: `ShutDown`, `SignOut`, or `CloseApp`, an installer that needs this app closed.
- **`CloseRequested` is not raised.** An app that answers that by hiding in the tray would keep Windows from shutting down.

Then the app ends: `app.Terminating` is raised, every window closes with its `Closed`, and `Run()` returns. What an app saves in `Closed` is saved, as when the user closes it. Code after `Run()` has about five seconds, or what is left of the one second after "Shut down anyway". None of this needs a window: an app that lives in the tray is asked too.

**On Linux** a desktop ends its apps with SIGTERM and does not ask. `SessionEnding` is raised all the same, with `CanBlock` false and the reason `CloseApp`, and then the app ends in the same way. A second SIGTERM ends the process at once.

**In a WinForms form** none of it is raised: the form's `FormClosing` is, with `CloseReason.WindowsShutDown`. On Android save in `EnteringBackground`.

In a headless test, `session.AskToEndSession()` asks and returns the answer, `CancelSessionEnd()` turns back and `EndSession()` ends it ([HEADLESS.md](HEADLESS.md)). How it works is in [design/SESSION-END.md](design/SESSION-END.md).

### Hiding a window

`window.Hide()` takes a window off the screen and the task bar. It stays open, with everything in it, and `Run()` goes on. `window.Show()` brings it back:

```csharp
window.CloseRequested += request =>
{
    if (!TrayIcon.IsSupported) return;   // nobody could bring it back: let it close
    request.Cancel();
    window.Hide();
};
```

- **It costs nothing.** A hidden window draws no frames. While every window is hidden, animations wait too, so the app sleeps until something arrives. With another window on screen, animations go on for that one.
- **It comes back as it was**, maximized or full screen, once it has been drawn. A minimized one comes back open. What the app does to it meanwhile (`Maximize`, `Placement`, `SetFullscreen`) shows when it does.
- **`Show()` brings it to the front** with the keyboard, also when it was not hidden. With `ShowWithoutActivation` it leaves the keyboard where it is, and does nothing to a window that is on screen.
- **`Raise()` shows a hidden window too**, so a second launch ([single instance](#single-instance)) and a click on a notification bring it back with no code of their own.
- **Menus, lists and tooltips close; a dialog waits.** The windows it owns are hidden with it, and come back with it.
- **Start hidden** by calling `Hide()` before `Run()`: the window never appears.
- **Android, and a control in a WinForms form:** nothing happens, and `IsHidden` stays false.

### The tray

`TrayIcon` puts the app's icon in the notification area of Windows' task bar, or among a Linux panel's status icons:

```csharp
using var tray = new TrayIcon(Path.Combine(AppContext.BaseDirectory, "junction.png"), "Junction")
{
    Activated = window.Show,
    Menu = () =>
    [
        new() { Label = "Open Junction", Action = window.Show },
        new() { Label = "Fetch in the background", IsChecked = settings.Fetch, Action = ToggleFetch },
        ContextMenuItem.Separator(),
        new() { Label = "Quit", Action = app.Quit },
    ],
};
```

- **The menu is asked for each time it opens**, so it says what is true now. It takes the same `ContextMenuItem` as the app's own menus. The desktop draws it: labels, separators, submenus, check marks and disabled items show; icons, shortcut hints and the danger colour do not.
- **Actions run on the UI thread** in the loop's next pass, as posted work. What one throws goes to `Application.UnhandledException` ([ERRORS.md](ERRORS.md)).
- **The tooltip is the icon's name** to a screen reader, so it cannot be empty. Change it with `tray.Tooltip`, and the picture with `tray.SetIcon(path)`.
- **Put what `Activated` does in the menu too.** Some Linux desktops open the menu on any click.
- **While Windows shows the menu**, the app's windows draw nothing and posted work waits. Keep the menu function quick.
- **Keep the icon in a variable** and dispose it when it should go. The application takes it away as it ends.

| | `TrayIcon.IsSupported` |
|---|---|
| Windows | Always true |
| Linux | True while a panel shows status icons: KDE Plasma and most small panels do, GNOME only with an extension. It can change while the app runs, and an icon made earlier then appears |
| Android, before there is an `Application`, a WinForms host | False: the icon can be made and shows nowhere |

### Task bar progress

`window.Progress` shows how far along a long piece of work is on the window's task bar button: 0 to 1, or null for none.

```csharp
window.Progress = done / (double)total;
window.Progress = null;   // finished
```

Windows shows it. On Linux it goes out as Unity's launcher signal, which Plasma and some docks show, for the app as a whole and by its [app id](#the-app-id). A screen reader reads it as part of the task bar button ("40 percent complete") and says nothing as it changes, so show a `ProgressBar` in the window too.

### Global hotkeys

HultUI has none: a key that works while another program has the keyboard needs separate code for Windows, X11 and each Wayland desktop's portal, and the portal asks the person itself. An app that runs on Windows only can register one with Windows, on a thread of its own that waits for it:

```csharp
new Thread(() =>
{
    // Ctrl+Alt+J. False: another program has it.
    if (!RegisterHotKey(0, 1, MOD_CONTROL | MOD_ALT | MOD_NOREPEAT, 'J')) return;
    while (GetMessageW(out var message, 0, 0, 0) > 0)
        if (message.Id == WM_HOTKEY) app.Post(window.Show);
}) { IsBackground = true }.Start();

const uint MOD_ALT = 1, MOD_CONTROL = 2, MOD_NOREPEAT = 0x4000, WM_HOTKEY = 0x0312;
[StructLayout(LayoutKind.Sequential)]
struct Message { public nint Window; public uint Id; public nint W, L; public uint Time; public int X, Y, Private; }
[DllImport("user32")] static extern bool RegisterHotKey(nint window, int id, uint modifiers, uint key);
[DllImport("user32")] static extern int GetMessageW(out Message message, nint window, uint first, uint last);
```

Windows lets the program whose hotkey was pressed come to the front, so `window.Show` works.

### Checking State

```csharp
window.IsOpen       // true if window is open and not disposed
window.IsMaximized  // true if maximized (useful for custom chrome)
window.IsHidden     // true from Hide() to Show(), and while its owner is hidden
```

### Owned windows

A window can belong to another: a tool window, an inspector, a detail view that follows the main window's selection. Give it an `Owner`:

```csharp
var details = app.CreateWindow("Details", 500, 600);
details.Owner = app.PrimaryWindow;
details.ShowWithoutActivation = true;   // opens beside the main window without taking its keys
details.SetRoot(new DetailsView(selection).Mount());
```

- **It stays above its owner** and is hidden while its owner is minimized or hidden, coming back with it. On Windows the owner is the system's own (`GW_OWNER`), set through SDL's window parent.
- **It closes when its owner closes, first.** Each owned window raises its own `Closed` while its owner is still open, so an app can save its state — whether it was open, where it was — from either window's handler. Closing an owned window leaves its owner as it was.
- **Set it before or after the window shows**, and `null` makes it a window of its own again. A window cannot own itself, through any number of windows, nor belong to another application's window: both throw. `OwnedWindows` lists what a window owns.

`ShowWithoutActivation` makes showing the window leave the keyboard where it is. It is read when the window first shows, after its first frame, so set it before then, and at each `Show()` after a `Hide()`. The window can be activated afterwards like any other: a click does. On Windows the activation the show asks for is refused on the calling thread, whatever `SDL_WINDOW_ACTIVATE_WHEN_SHOWN` says; elsewhere SDL's hint is set for that one show.

Under a `HeadlessSession` the owner list and the closing order are the framework's and behave the same; the owner, `ShowWithoutActivation` and `FrameBorderColor` (see [CUSTOM-CHROME.md](CUSTOM-CHROME.md)) reach the headless platform window, which records them.

### Title

The title passed at creation is not fixed — assigning `Window.Title` re-titles the window the OS is already showing, so it can track whatever the window currently has open:

```csharp
window.Title = $"{Path.GetFileName(folder)} — Vesper Commander";
```

A borderless window has one too. No caption paints it, but the task bar, Alt+Tab and every window switcher read it — so an app with custom chrome should still keep it current, and draw its own caption text from the same string. Assigning the value it already has is a no-op all the way down to the platform, which makes it safe to set once per build rather than tracking a separate invalidation path.

### The app id

On Linux the desktop finds an app's icon, name and launcher entry through its id: the Wayland `app_id` and the class of the X11 `WM_CLASS`. Without one, SDL uses the executable's name. Name the app once, before the first `Application`, and ship `identifier.desktop` with `StartupWMClass=identifier`. A window keeps the id it was made with, so setting it after a window exists throws. The `SDL_APP_ID` environment variable still overrides it, for packagers.

```csharp
Application.SetAppMetadata("Example", "1.0.0", "com.example.App");
using var app = new Application("Example", 1280, 800);
// Wayland: xdg_toplevel.set_app_id("com.example.App")
// X11:     WM_CLASS = ("example", "com.example.App")
```

### Placement

`Window.Placement` is where the window is and whether it is maximized: a `WindowPlacement` record to save as the app closes and give back as it starts, so the window opens where the person left it. Store it with the app's settings (it serializes through a source-generated `JsonSerializerContext` like any other property):

```csharp
window.Placement = settings.WindowPlacement;          // before app.Run(); null does nothing
window.Closed += () =>
{
    settings.WindowPlacement = window.Placement;      // the native window still exists here
    settings.Save();
};
```

- **Set it before `Run`.** The window is hidden until its first frame, so it opens in place instead of appearing at its default size and jumping. A maximized placement is maximized before that frame — on Windows the window is shown cloaked, drawn at its maximized size, then revealed — so the first thing on screen is the finished window.
- **The bounds are the restored ones.** A maximized, minimized or full-screen window reports the rectangle it goes back to, so un-maximizing after a restart lands where it did before. A window Aero Snap arranged reports where it is, since that is where it was last seen.
- **The numbers belong to the platform.** Windows uses the outer window rectangle in physical pixels; SDL elsewhere uses its window coordinates. Wayland takes the size and the maximized state but never a position — a client does not place its own windows there. Save and restore; do not compute with them. To place windows by their edges — a tile, the halves of a display — use `Window.VisiblePlacement`: the same record by what is seen of the window, without the invisible resize borders Windows keeps outside its left, right and bottom (8 px at 100 %, 11 at 150 %). Two windows given a work area's halves that way meet edge to edge; by `Placement` they left a gap of two borders, and fitting kept them off the work area's edges.
- **A changed desktop is handled.** Bounds are fitted to the monitors there are now (`WindowPlacement.FitTo`): a window whose monitor is gone is centred on the nearest one, one hanging off an edge slides back, one larger than its monitor shrinks to it. A window counts as reachable while 100 px of its top edge, with the 32 px caption band below it, is on some monitor — a custom title bar out of reach cannot be dragged back.
- **Headless and hosted windows.** Under a `HeadlessSession` the placement is recorded and read back, not applied, so an app's save-and-restore wiring is testable without a desktop; the maximized flag is applied. A WinForms-hosted control returns null: its form owns its placement.

### Monitors

`Application.Monitors` lists the desktop's monitors as `MonitorInfo` records: `Bounds`, `WorkArea` (less the task bar), `Scale` and `Dpi`, `Orientation` (portrait when taller than wide), `IsPrimary`, `RefreshRate`, a stable-while-connected `Id` and a `Name`. They are in the same desktop units as `WindowPlacement` — physical pixels on Windows, SDL window coordinates elsewhere — and in no particular order: `MonitorInfo.InReadingOrder` sorts them left to right.

```csharp
var monitors = MonitorInfo.InReadingOrder(app.Monitors);
var images = app.CreateWindow("Images", 1600, 1000);
images.MoveToMonitor(monitors[1]);                          // maximized over its work area
viewer.MoveToMonitor(monitors[2], MonitorFit.Fullscreen);   // the whole monitor, no chrome
app.MonitorsChanged += Rearrange;                           // a monitor plugged, unplugged, rotated
```

- **`Window.MoveToMonitor(monitor, fit)`** maximizes the window on the monitor (`MonitorFit.Maximized`, the default), covers it (`Fullscreen`), or centres it at its current size (`Centered`). It is built on `Placement`, so the restored bounds land on the monitor too, and it works before `Run` to open a window in place.
- **`Window.Monitor`** is the monitor the window's placement overlaps most; `MonitorInfo.For(rect, monitors)` answers the same for any rectangle.
- **`Window.Moved` and `Window.DisplayChanged`** tell an app that the window moved, and that it went to another display, so nothing has to poll `Placement`. Both are raised on the UI thread at one point in the frame, before posted work runs, once however many moves the platform reported since the last frame: a drag raises `Moved` about once a frame. `DisplayChanged` comes after `Moved` and `Window.Monitor` already names the new display. A move onto a monitor at another scale raises `Resized` as well. Wayland gives windows no position, so it raises `DisplayChanged` but never `Moved`, and `Window.Monitor` cannot follow the window there. On Windows the system runs a title-bar drag, and its moves may arrive together when the drag ends. A WinForms-hosted control raises neither.
- **`Application.MonitorsChanged`** fires on the UI thread from the event pump, once per batch of display events; `Monitors` already holds the new list. The OS has moved windows off a monitor that went — an app that arranged windows by monitor re-arranges them here.
- **Headless.** `HeadlessOptions.Monitors` gives a session a simulated desktop (`HeadlessMonitors.Row((1920, 1080), (2560, 1440), (1440, 2560))`); placements then move and resize the window's surface, so each window can be captured at its monitor's size, and `HeadlessSession.SetMonitors` simulates a hot-plug. A placement somewhere else raises `Moved` from the next pump, and one on another monitor `DisplayChanged`. See [HEADLESS.md](HEADLESS.md).

### Single instance

`SingleInstance` keeps one running copy of an app per person: a later launch hands its command line to the copy already running and exits. Claim before building anything, listen once the app exists:

```csharp
using var instance = SingleInstance.Claim("Reel");
if (!instance.IsFirst && instance.Forward(args)) return;   // handed over

using var app = new Application("Reel", 1280, 760);
// ...
instance.Listen(launch =>                                  // runs on the UI thread
{
    if (launch.Args.Count > 0) player.Open(launch.FullPath(launch.Args[0]));
    window.Raise();
});
app.Run();
```

- **Nothing is dropped.** The first copy listens from `Claim`, before it has a window, and keeps launches until `Listen`; a file manager opening ten selected files starts ten processes at once, nine of them while the first is still starting. `Forward` returns true only once the running copy has the message; false (it did not answer within 3 s) means carry on as a window of its own.
- **A hidden window is shown.** `Raise` does it, so an app in the tray needs nothing more.
- **Paths are the launch's.** The working directory travels with the arguments; `launch.FullPath(arg)` resolves against it, not the running copy's.
- **`Raise` works on Windows.** A background process may not take the foreground; the forwarding launch, which the person just started, grants its right to the running copy before sending. Wayland has no equivalent.
- **Per person, and per session on Windows.** The claim is a locked file in the user's temp folder (`$XDG_RUNTIME_DIR` on Linux) and the channel a named pipe only the same user can open from either end. The claim goes when the process ends, however it ends.
- **Give each app its own id.** Tests should claim a fresh one (a GUID): a fixed id would hand their launches to the real app if it is running.

### Starting other programs

On Wayland, and on X11 with focus-stealing prevention, a program an app starts opens behind it unless the app hands it an activation token made from the person's key or click. Turn on `ActivationTokensEnabled` once, ask the window for a token in the handler that starts the program, and give it to the program with `ActivationTokens.ApplyTo` (both `XDG_ACTIVATION_TOKEN` and `DESKTOP_STARTUP_ID`, or neither). For a program started over D-Bus (`org.freedesktop.Application`), put it in the platform data as `activation-token` and `desktop-startup-id`. A token is good once.

```csharp
using var app = new Application("Files", 1280, 800) { ActivationTokensEnabled = true };

// In the Enter handler, on the UI thread:
string? token = app.PrimaryWindow.RequestActivationToken("org.gnome.TextEditor");
var start = new ProcessStartInfo("/usr/bin/gnome-text-editor", [path]) { UseShellExecute = false };
ActivationTokens.ApplyTo(start.Environment, token);
Process.Start(start);
```

- **Null is normal.** Windows and macOS have no tokens; on X11 a window has none before its first key or click, and on Wayland none before the first key or click after `ActivationTokensEnabled` was set. `ApplyTo` with null still removes the variables, so the program does not inherit the token this app was started with, which its own first window has used.
- **Why a switch.** The compositor wants the serial of the person's latest key or click, which SDL keeps to itself, so on Wayland HultUI listens to the seat with a keyboard and pointer of its own. An app that starts no programs pays nothing.

---

## Shared State Between Windows

Use reactive signals to share data across windows. When a signal changes, any component that reads it -- in any window -- rebuilds automatically:

```csharp
var selectedColor = new Signal<Color>(Color.White);

// Main window reads the signal
app.SetRoot(new MainView(selectedColor).Mount());

// Picker window writes to the same signal
var picker = app.CreateWindow("Color Picker", 280, 300);
picker.SetRoot(new ColorPicker(selectedColor).Mount());

// When ColorPicker updates selectedColor.Value,
// MainView rebuilds automatically
```

---

## Shared Theme

All windows use the application's theme. Changing the theme updates every window:

```csharp
app.Theme = Theme.Dark;  // all windows re-render with dark theme
```

There is no per-window theme override -- the theme is application-wide.

---

## Per-Window Resources

Each window has its own:

| Resource | Access |
|----------|--------|
| Clipboard | `window.Clipboard` |
| Performance counters | `window.Performance` |
| DevTools overlay | `window.DevTools` (F12 per window) |
| Element tree | `window.SetRoot(element)` |

Text is not per window. Every window of an application, the DevTools inspector's included, draws and measures with one set of text services: the fonts, the HarfBuzz shaper and the text caches. A new window opens with the fonts resolved and the caches warm, and closing one frees nothing another needs; the platform gives the set back when the application is disposed. A window that built its own used to keep about 150 KB of managed memory beside the others for the same text, and leaked its HarfBuzz fonts when it closed (+44 KB of native memory per window over 600 open/close cycles). The set is used on the UI thread only, like the rest of the tree.

The DevTools inspector is application-wide rather than per-window: one panel, re-targeted with `app.OpenInspector(window)`. Its own window is flagged `IsDevToolsWindow`, so it is excluded from inspection and does not keep `Run()` alive after your windows close. See [DEVTOOLS.md](DEVTOOLS.md).

---

## Window List

Access all windows via the application:

```csharp
app.PrimaryWindow           // the first window
app.Windows                 // IReadOnlyList<Window> of all windows
```

---

## Key Imports

| Namespace | What it provides |
|-----------|-----------------|
| `HultUI` | `Application`, `Window` |
| `HultUI.Core.Reactivity` | `Signal<T>`, `Computed<T>` for cross-window state |
