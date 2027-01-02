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
| `Run()` returns | After that | About five seconds |

- **`SessionEnding` is an event of its own, not `CloseRequested` with a reason.** The documented way to live in the tray is to cancel
  `CloseRequested` and hide. Asked that way, every such app would keep Windows from shutting down, and hide its window on the way.
- **After "Shut down anyway" an app that blocked is asked once more, with `CanBlock` false.** That is where a draft is saved. An app whose
  work is still being waited for is not asked again, or it would start the same save twice.
- **`Block` and `WaitFor` throw once the handlers have returned.** An `async` handler that decides after an `await` would otherwise
  lose work in silence.
- **A handler that throws, and work that fails, block.** What they were about to keep may be unsaved.
- **`Terminating`** was there for Android. It now means the same everywhere: the system ends the app.

## 3. Windows: a hidden window on a thread of its own

`WindowsSessionEnd` (`src/HultUI.Platform.SDL3`) makes one hidden top-level window on its own thread. Windows asks that window like
any other, and it answers for the app. The app's own windows say yes at once.

**Why not take the messages on the UI thread.** Windows ends the process as soon as its windows return from `WM_ENDSESSION`. On the UI
thread, all that the app does at its end would have to happen inside that message: no loop runs, so no `await` comes back, and
what follows `Run()` never does. With a thread of its own, the UI thread's loop goes on as always and the other thread keeps
Windows waiting.

- **The question** waits for the app's answer for as long as it takes. Windows allows that, and shows its screen with the reason after
  five seconds. It waits taking messages, since "Shut down anyway" may arrive inside the question.
- **A forced question** (`ENDSESSION_CRITICAL`) is answered at once: Windows gives a second. The app is asked all the same, and what it
  waits for is waited for when the session ends.
- **The end** is held until the app has closed its windows, and then up to five seconds for the process to go by itself.
- **The reason** (`ShutdownBlockReasonCreate`) is what lets a hidden window block at all. Windows ends an app without a visible window
  that says no and gives none.

## 4. Linux: SIGTERM

`TerminationSignal` registers for SIGTERM and ends the app as above, with `CanBlock` false. It cannot be refused, so the reason is
`CloseApp`: the signal does not say who sent it. A second SIGTERM ends the process at once, so an app that hangs can be ended.

Not built: GNOME and KDE can ask an app before a logout (the desktop portal's `Inhibit`, and its session monitor). An app there cannot block yet.
