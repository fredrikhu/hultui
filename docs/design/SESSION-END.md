# The end of the session — design note

Windows signs out, shuts down or restarts, an installer closes the app, a Linux desktop logs out. What an app is told,
what it can do about it, and why it is built the way it is. Built 2027-01-02. How to use it is in
[MULTI-WINDOW.md](../MULTI-WINDOW.md#when-windows-signs-out-or-shuts-down).

## 1. What was wrong

SDL does not pass on Windows' two messages (`WM_QUERYENDSESSION`, which asks, and `WM_ENDSESSION`, which tells), and
HultUI did not look for them. Windows got its yes from `DefWindowProc` and ended the process. No
`CloseRequested`, no `Closed`: unsaved work was gone without a question, and so was what the apps here save on a close,
such as the window's place.

On Linux it was the same, though the code said otherwise. SDL takes SIGTERM only where no one has it, and the .NET runtime has. A
process sent SIGTERM ended at once with exit code 143 and nothing raised (tried 2027-01-02). Now it raises everything and ends with 0.

## 2. What the app sees

| | When | What the app can do |
|---|---|---|
| `Application.SessionEnding` | The system asks | Nothing (the session may end), `WaitFor` a task, or `Block` with a reason |
| `Application.SessionEndCancelled` | The user chose "Cancel", for this app or another | Ask about its unsaved work |
| `Application.Terminating` | The session ends | Save what belongs to no window |
| `Window.Closed`, each window | Right after | As when the user closes it |
| `Run()` returns | After that | About five seconds, or one after "Shut down anyway" |

- **`SessionEnding` is an event of its own, not `CloseRequested` with a reason.** The documented way to live in the tray is to cancel
  `CloseRequested` and hide. Asked that way, every such app would keep Windows from shutting down, and hide its window on the way.
- **After "Shut down anyway" an app that blocked is asked once more, with `CanBlock` false.** That is where a draft is saved. An app whose
  work is still being waited for is not asked again, or it would start the same save twice.
- **`Block` and `WaitFor` throw once the handlers have returned.** An `async` handler that decides after an `await` would otherwise
  lose work in silence.
- **A handler that throws, and work that fails, block.** What they were about to keep may be unsaved. Work that fails later than about four
  seconds cannot block any more (§3), and raises `SessionEnding` once more with `CanBlock` false.
- **`Terminating`** was there for Android. It now means the same everywhere: the system ends the app.

## 3. Windows: a hidden window on a thread of its own

`WindowsSessionEnd` (`src/HultUI.Platform.SDL3`) makes one hidden top-level window on its own thread. Windows asks that window like
any other, and it answers for the app.

**Why not take the messages on the UI thread.** Windows ends the process as soon as its windows return from `WM_ENDSESSION`. On the UI
thread, all that the app does at its end would have to happen inside that message: no loop runs, so no `await` comes back, and
what follows `Run()` never does. With a thread of its own, the UI thread's loop goes on as always and the other thread keeps
Windows waiting.

### What Windows does

Microsoft's pages leave most of this out. Measured on 2027-01-02 in a Windows 11 virtual machine (26H2), with a plain Win32 program and with
HultUI:

| | |
|---|---|
| A question (`WM_QUERYENDSESSION`) held for over 5 s | The screen appears. "Shut down anyway" ends the process after 40 ms, and so does a late yes, after 25 ms |
| An end (`WM_ENDSESSION`) held with a reason text on the window that holds it | Windows waits: 20 s and more. The screen appears after 5 s. The text may come as late as 4 s in |
| The same with no text, or with the text on another window | The process is ended after 5 s |
| "Shut down anyway" while the end is held | The process is ended after 50 ms |
| "Shut down anyway" after the app blocked | About a second in all, from the forced question to the process's end |
| "Cancel" while the end is held | No window is told. `GetSystemMetrics(SM_SHUTTINGDOWN)` goes back to 0 after 25 ms, and the process lives on |
| A no from a window without a reason text | Ignored where the app has a hidden window, also when another of its windows has the text |
| Nobody clicks for 60 s | Windows cancels, and locks the computer |
| An installer (Restart Manager) | Waits 5 s for the question, then 35 s for the end. 5 s into the end it sends every window `WM_CLOSE`, hidden ones too. After the 35 s it gives up with error 351 |

### What follows from it

- **The question is answered within four seconds.** An app that waits for work gets a yes, and the work is waited for in the end, with the app's
  reason text. Held longer, the question would cost the app its save at the first click. The price: from then on the app cannot block. Work that
  fails in the end raises `SessionEnding` once more with `CanBlock` false, so the app still gets to keep a draft.
- **An app too busy to hear the question blocks**, with the text "Still working." (`HultUIStrings.SessionEndBusy`): nobody knows whether it has
  something to lose.
- **The end is held until the app has closed its windows**, and then up to five seconds for the process to go by itself. An app that takes
  over four seconds and gave no reason gets "Still working." too, or Windows would end it a second later.
- **A "Cancel" in the end** is found by looking at `SM_SHUTTINGDOWN` ten times a second. The app stays open and gets `SessionEndCancelled`.
- **`WM_CLOSE` does nothing while the end is held.** It is the installer's, and taken for the user's it closed an app in the middle of its save.
  The app closes its windows itself when it is done.
- **A forced question** (`ENDSESSION_CRITICAL`, after "Shut down anyway") is answered at once. The app is asked all the same, and what it waits
  for is waited for when the session ends.
- **A block always has a text**, `HultUIStrings.SessionEndNotSaved` where a handler threw or work failed.

### One line on Windows' screen

The screen lists the window that refused, and every other window on screen. Refused for by the hidden window alone, an app is there twice: once with
its reason, once without. So each window on screen refuses for itself (`WindowsSessionEnd.AppWindows.cs`), on the UI thread, and the hidden
one is then not asked.

That runs the app's `SessionEnding` handlers inside a window message, which Windows may deliver in the middle of the app's own work: a wait
on a lock takes messages on an STA thread. So a window asks only while the UI thread is in SDL's wait or poll with nothing of the app's under way
(`SDL3Window.AtRest`). Otherwise, and for an app in the tray, it leaves the question to the hidden window, which brings it to the
loop. That window has the app's title and icon.

An app that holds the end for over five seconds is still listed twice: its windows are on screen, and the hidden one waits. So is one whose
save fails within the first four seconds. Hiding the windows for that time would leave one line, but they would have to be brought back after a
"Cancel", maximized or not.

The screen with "Cancel" comes up to nine seconds into a save: four for the question, and Windows' own five for the end.

## 4. Linux: SIGTERM

`TerminationSignal` registers for SIGTERM and ends the app as above, with `CanBlock` false. It cannot be refused, so the reason is
`CloseApp`: the signal does not say who sent it. A second SIGTERM ends the process at once, so an app that hangs can be ended.

Not built: GNOME and KDE can ask an app before a logout (the desktop portal's `Inhibit`, and its session monitor). An app there cannot block yet.
