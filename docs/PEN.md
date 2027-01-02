# Pen input

A pen is a pointer, as the mouse and a finger are. Every control works with one. An app that draws also
gets how the pen is held: how hard it presses, how it leans, which end is down and which buttons are held.

```csharp
canvas.OnPointerDown(e =>
{
    if (!e.IsPrimary || e.Button != PointerEvent.LeftButton) return;
    e.CapturePointer();                       // every move until it lifts comes here
    Begin(e.LocalPosition, e.Pen?.Pressure ?? 0.5f);
});
canvas.On<PointerMoveEvent>(e =>
{
    if (e.IsPrimary && drawing) Continue(e.LocalPosition, e.Pen?.Pressure ?? 0.5f);
});
canvas.OnPointerUp(e => { if (e.IsPrimary) End(); });
canvas.OnPointerCancel(e => { if (e.IsPrimary) TakeBack(); });
```

`samples/HultUI.Samples.Pen` is a whole page to draw on.

## What an event says

`PointerEvent.Pen` is a `PenState` on every event a pen makes, moves and hovers among them, and null for the
mouse and a finger. `PointerType` is `Pen`.

| `PenState` | |
|---|---|
| `IsInContact` | The tip touches. False while the pen is held over the surface |
| `Pressure` | 0 to 1. 0 in the air |
| `TiltX`, `TiltY` | Degrees from upright, -90 to 90: to the right, and towards the user |
| `Twist` | Turned round its own length, 0 to 360 |
| `TangentialPressure` | The wheel or slider of an airbrush, 0 to 1 |
| `IsEraser` | The eraser end is down, or pointing down |
| `Buttons` | The buttons held on the barrel |

What a pen does not measure is 0. A pen with no pressure sensor presses 0.5, and that is a good value for
the mouse and a finger too: `e.Pen?.Pressure ?? 0.5f`.

A pen held still that presses harder sends moves, all at one place.

**The eraser** presses `LeftButton`, so a button is clicked with either end of the pen. A surface to draw on
asks `e.Pen is { IsEraser: true }`.

## What it does as the pointer

A pen hovers, clicks, drags and selects as the mouse does. A few things are a hand's rather than a mouse's:

- **A tap may wobble.** A press and release within 8 units is a click. Two taps within 16 units and 400 ms
  are a double click.
- **Hover ends when the pen is lifted away.** In the air over the window it hovers, and the cursor and
  tooltips follow.
- **It has one press at a time.** A barrel button squeezed in the middle of a stroke does not end the stroke:
  the next move says so in `Buttons`.
- **The palm is ignored.** Fingers on the window are cancelled when the tip comes down. One that lands while
  the pen presses is not primary: it clicks and scrolls nothing, and reaches only the element that holds the pointer,
  with `IsPrimary` false. So a surface that looks at `IsPrimary` needs nothing more.
- **A mouse that moves during a stroke** is not heard. One that presses a button takes the pointer, and the stroke is cancelled.
- **A stroke can be taken away** by the system, or by a pen gone out of reach. Then there is a `PointerCancel` and no
  `PointerUp`.

**The barrel's buttons** press what the platform says, and a right click opens the context menu:

| | Click with |
|---|---|
| Windows | The button held as the tip comes down: the right button |
| Linux | The first button: the middle one. The second: the right one. Each on its own, in the air too |
| Android, macOS | The first button: the right one. The second: the middle one. In the air too |

## Scrolling with a pen

On Android the tip scrolls what it is dragged over, flicks it, and opens the context menu when it is held still,
as a finger does and as Android's own apps have it. On a desktop it selects and drags as the mouse does.
`Window.PenScrolls` says which, for one window:

```csharp
app.PrimaryWindow.PenScrolls = true;
```

An element that captures the pointer on its press gets the whole stroke either way.

## Platforms

| | Pressure | Tilt | Twist | Eraser | Hover |
|---|---|---|---|---|---|
| Windows | yes | yes | yes | yes | yes |
| Linux, Wayland | yes | yes | yes | yes | yes |
| Linux, X11 | yes | yes | no | yes | yes |
| Android | yes | no | no | yes | yes |

What the pen or the tablet cannot measure is missing everywhere.

**No real pen has been tried yet, on any system.** It is built on what each system says of its pens, and tried with made-up
ones ([design/PEN.md](design/PEN.md), §5). If yours does something else, please report it, with the system, the tablet and what
`samples/HultUI.Samples.Pen` shows.

- **Windows:** the tablet's driver has to use Windows Ink. It is a switch in the driver's settings ("Use
  Windows Ink" in Wacom's), on by default. Without it the pen is a mouse to every app that
  does not read Wacom's own interface, and HultUI does not. Every point the tablet sent is heard, however long the last frame took.
  The same goes for a control in a WinForms form (`HultUIControl`).
- **A web view, and a UI in a Godot game,** get a pen as the mouse.

## Testing

The headless window has a pen ([HEADLESS.md](HEADLESS.md)):

```csharp
window.PenDown(x, y, new PenState { Pressure = 0.2f });
window.PenMove(x + 10, y, new PenState { Pressure = 0.8f, TiltX = 30 });
window.PenUp();
window.PenTap(button);
window.PenTap(row, MouseButton.Right);    // the barrel's button
window.PenLeave();                        // out of reach: the hover ends
```

A host that makes its own input sends `InputEvent.PenInput` (`Window.SendInput`).

How it is built, and why: [design/PEN.md](design/PEN.md).
