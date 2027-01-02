# Pen input: design note

**Status (2027-01-02): built.** Fredrik asked for it without an app in this repository that needs it: others build
on HultUI. It finishes what [POINTER-IDENTITY.md](POINTER-IDENTITY.md) left open ("pens stay as mice for
now"). For an app's use of it, see [PEN.md](../PEN.md).

## 1. The API

`PointerEvent.Pen`, one nullable record, and not six numbers on every event as the web has them:

- A mouse event says that there is no pen, and `?? 0.5f` is the app's choice, not ours.
- An event grows by one reference. The record is made once for each report of the pen and shared by every event it
  makes.

The names and ranges are the web's (`pressure`, `tiltX`, `tiltY`, `twist`, `tangentialPressure`). The eraser is
not: the web gives it a button of its own (5), and a button element then does not hear a click with
that end. Here it is the left button with `IsEraser`, so nothing but a surface to draw on has to know.

The platform layer sends `InputEvent.PenInput`, which has the pen's state whole. A point and its pressure are
never in two inputs.

## 2. In the window (`Window.Pen.cs`)

A pen is the primary pointer and goes through the mouse's paths, with its ID, its type and its state in
`PointerContext`. So every control works with it, and no control was written for it. Its ID is its own for as
long as the window lives (from 2^20 on, above every finger's), so an app can keep a tool for each pen.

What differs from the mouse is in [PEN.md](../PEN.md). Why:

- **One press at a time.** A mouse can hold the left button and click the right. A hand that squeezes the barrel
  while it draws does not mean to, and the release would end the capture, and with it the stroke.
- **The palm.** A tablet with a touchscreen reports the palm before the tip. Windows and Android reject most
  palms themselves; what gets through is called off when the tip comes down. A finger after that goes
  to the capture holder as a second finger does, because pinching with one hand while drawing with the other is a
  thing that apps do.
- **A pen in the air over a finger at work** is not heard: a hand that taps often holds the pen.
- **A second pen** waits until the first has let go.
- **A mouse's move while a pen presses** is dropped. It would go to what the pen holds, and a line be drawn to the mouse. A
  press is not: if the pen's release was ever lost, the mouse would be dead until the pen came back.

`Window.PenScrolls` makes the tip a finger: the same input goes to `Window.Touch.cs` as finger number
`PenFinger`, and its events are stamped `Pen` all the same. The controls' own touch rules (focus at the tap and not at the press, a
slider that gives a vertical drag to the list) ask `PointerEvent.ActsAsTouch`, not the type.

## 3. SDL: Linux, Android and macOS (`PenEvents`)

SDL takes one report of the tablet apart: an event for the place, one for each axis that changed, one for the
tip. Passed on so, each point would have the pressure of the one before. `PenEvents` puts them together
again, by looking at the head of SDL's queue: an axis event there, for the same pen and of a kind this report has
not had, belongs to it. SDL pushes the events of one report in one go, so nothing is waited for. Their
timestamps do not help: X11 and Android push 0, which SDL makes the time of each push.

- The order is not the same everywhere. Wayland tells the tip before the axes, the others after.
- Android takes a pen away with its tip down and no `PEN_UP`, and SDL then never says that the next stroke
  begins. Its pressure does.
- `PEN_UP` also comes in the air, when the pen is turned over.

**X11** (`X11Pen`). Two things are wrong in what SDL tells there, and both are put right:

- **The place is one report late.** The X server tells a pen's move twice: as the tablet's own event, and as
  the pointer's. It puts the place of the move before into the first, and only a part of a pixel of the new one
  (`ProcessDeviceEvent` in its `exevents.c`). SDL reads that one for a pen, though it knows of this for a mouse.
  So a hook before SDL drops the first and gives the second the tablet's number.
- **The tilt is a fraction** of the axis and not in degrees. Its end is 64 degrees in the wacom driver, in
  the libinput driver and in Xwayland. Look at `X11_XInput2NormalizePenAxes` when SDL is updated: if it has
  come to say degrees, `X11Pen.TiltRange` has to go.

**SDL's mouse for the pen stays on** (`SDL_HINT_PEN_MOUSE_EVENTS`), and its events are dropped by their `which`.
SDL uses that mouse itself: to know which window the pointer is over, and to show the cursor.
`SDL_HINT_PEN_TOUCH_EVENTS` is off as before.

## 4. Windows (`WindowsPen`)

There the window's own `WM_POINTER` messages are read, and SDL's pen events only say when what was read is
heard. SDL leaves out two things:

- **The points between.** While an app draws a frame, Windows gathers the pen's moves into one message and keeps the
  points behind it (`GetPointerPenInfoHistory`). SDL takes the last one. At 60 frames a second a pen that reports
  200 times loses two of three points, and a fast curve has corners.
- **The barrel's button with the tip.** Windows marks such a contact as a second button's. SDL takes only
  the first button's for a touch, so it tells of a button in the air and a tip that never came down. A driver that
  lets the button click in the air tells Windows of the same kind of contact.

The place is the tablet's own, finer than a pixel, put on the display it covers. Where that is more than two pixels
from Windows' answer (a turned display, a window Windows scales), Windows' is used.

**The mouse speaks while it lies still** (`MouseBesideAPen`). SDL takes the mouse's capture for the pen's press and lets go of it as the tip
lifts, and Windows then says where the mouse is: a move to its place, or a leave. That ended the pen's hover, or took it to
the mouse. So while the pen is the pointer, the mouse is heard when the cursor is not where it was as the pen came, or when it
presses.

`HultUIControl` in a WinForms form reads the same messages with the same code. It does not pass them on, or
Windows would make a mouse of them.

## 5. How it was tried

**No real pen has been tried, on any system.** Nobody here has one.

- **X11:** a made-up tablet on a real X server, with no screen. Xorg with its `dummy` display and its `inputtest`
  input driver, which takes a device's reports through a socket. The driver was changed to have the axes in the
  wacom driver's order (place, pressure, tilt), because SDL reads them wrongly when others come between. Strokes
  point by point, also with 100 ms a frame, taps, both barrel buttons, the eraser as a device of its own, a mouse after the
  pen, and a wacom pen lifted away. This is how the two faults above were found.
- **Windows:** a pen that Windows makes up (`PenInputUiTests`), in a virtual machine, into a window and into a WinForms form, with
  the mouse lying outside the window and in it: a stroke with the app busy, every point with its pressure and tilt, a right
  press with the barrel's button, and the eraser. The mouse's part in §4 was found so. Windows refuses a made-up pen's reports
  when they come with no pause, and does not tell of one turned over within its reach.
- **Wayland, Android and macOS:** SDL's source, and tests with SDL events in the order it has there.

## 6. What was not built

- **Handwriting into a text field** (Windows' handwriting panel in the field, Android's stylus handwriting). Each
  system has its own interface for it, and each needs the field's place and text.
- **Tilt on Android.** SDL does not read it. It is in Android's `MotionEvent`, which `HultUI.Platform.Android`
  could read as it does other things SDL leaves out.
- **Pens in a Godot game and in a web view.** Both have an input path of their own. Godot tells
  pressure and tilt with its mouse moves; CEF and WebView2 take a pen's events.
- **Predicted points**, which draw a little ahead of the pen. Windows and Android can guess them.
- **Dragging a custom title bar with a pen on Linux.** SDL does not ask its hit test for a pen.
- **Wintab.** Only drivers set not to use Windows Ink need it.
