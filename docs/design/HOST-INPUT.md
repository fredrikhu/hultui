# Input for a host: UI at a point, and used input — design note

**Status (2026-12-26): approved and built.** This is steps 2.1 and 2.2 of
plan 26, §3 (`docs/plans/26-game-engines.md`). The code is in `src/HultUI/Window.HostInput.cs` and
`HitTester.HasUiAt`. §10 lists where it differs from the note as approved.

A game that shows HultUI has to know two things before it uses a click or a key itself: whether HultUI
has something at that place, and whether HultUI used the key.

## 1. The two calls

Both are methods on `Window`, called on the UI thread.

```csharp
/// Whether a press at this point is the UI's rather than what is behind it.
/// In layout units from the window's top left, as input events are.
public bool HasUiAt(Point position);

/// Handles one input as if the platform had delivered it, and returns whether the UI used it.
public bool SendInput(InputEvent input);
```

- **`HasUiAt`** changes nothing and asks for no frame. Godot's `_HasPoint` needs it: Godot asks before it
  delivers the event.
- **`SendInput`** can answer at once, because `Window` handles input inside the call, not in the next frame.
- **`IPlatformWindow.InputReceived` stays** as it is. A host uses one of the two for an event, never both.

```csharp
public override bool _HasPoint(Vector2 p) => _window.HasUiAt(new(p.X, p.Y));
public override void _GuiInput(InputEvent e) { if (_window.SendInput(Translate(e))) AcceptEvent(); }
```

## 2. `HasUiAt`: when is a point UI?

**Every point in the window is UI while:**
- a modal dialog is open;
- a popup that closes on an outside press is open: a dropdown's list, a menu, a popover. The press has to
  reach HultUI, or the popup stays open. By its code, the prototype has this fault;
- an element holds the pointer past its release, as a table's column edge picked up with a click does.

**Otherwise a point is UI when any element there, at any depth, does one of these.** Boxes that only lay out others
are looked through.

| | Counts | Does not count |
|---|---|---|
| Takes the pointer | A pointer handler, a context menu, a tooltip, a drag source, a field's label. So do HultUI's controls that react to the mouse; a button with no background counts once it has a click handler | A key handler or being focusable, on their own |
| Fills its box | A background or gradient that is not fully transparent, a picture, a canvas, a chart, a progress bar | A border, shadow or outline alone. Text alone. An image with no picture yet. An element at opacity 0, its own or a parent's |
| Scrolls | A scroll view or list with more content than fits | One where everything fits |

- **Why not text alone?** A label is as wide as its column, not as its letters: "Score 100" in a 400-unit
  column is 400 units wide and would block that whole strip. Godot's own `Label` ignores the mouse by default for the
  same kind of use. Text on a panel is covered by the panel, and selectable text and links take the pointer.
- **Why not a border alone?** The player sees the game through it.
- **The box is what counts,** not the pixels: a round button's corners are UI, as they are to HultUI's own presses.
- **To opt out,** set `IsHitTestVisible = false`, as today. A canvas over the whole screen (a crosshair, a
  damage flash) needs it, or it takes every click.
- **Small controls** keep their larger area of 24 × 24.
- **Before the first frame,** and outside the window, nothing is UI.

## 3. `SendInput`: what counts as used?

### 3.1 Pointer

| Input | Used when |
|---|---|
| Press, wheel, move | `HasUiAt` says so for that point, or a press the UI used is still held |
| Release | Its press was used, wherever the pointer is now |
| Finger down | `HasUiAt` says so |
| Finger move, lift, cancel | Its finger down was used |
| Pointer left the window | Never |
| Drop from another program | A target accepted it, as `DropFeedback` says today |

- **The press that closes a popup is used,** and so is its release. A click to leave a menu does not fire a weapon.
- **The wheel is used over any UI,** also over a list that is at its end, so the camera does not zoom when a list
  runs out.
- **A finger that lands on the game is ignored.** `Window` treats the first finger down as the pointer
  and gives a second one nothing. With a thumb on the game's stick, no HultUI button could be tapped.
  `InputReceived` keeps today's behaviour.

### 3.2 Keys

**A key down is used when any of these holds:**
1. A handler set `Handled` or `StopPropagation`, or `PreviewKeyDown` stopped it.
2. `Window` acted on it: it moved the focus, scrolled, copied, opened or closed something, or a menu took it.
3. A modal dialog or a context menu is open. Those take every key.
4. The player is typing: the focus is in a field that takes text, and the key is not one of these:
   Escape, Enter, Tab, Back, a function key, Print Screen, Pause, a media key, or a combination with Ctrl, Alt or
   Super. These are used only by rules 1 to 3. AltGr is typing. While an input method is composing, every key is
   typing: Enter takes its candidate and Escape drops it.

| Other input | Used when |
|---|---|
| Key up | Its first key down was used. A repeat does not change that |
| Text, and an input method's text | The focus takes text, or a dialog or menu is open, or the key was stopped |

- **Why the key up follows its key down:** a player holds W and opens the chat. The game has seen W go down, so it
  must see it come up, or the character keeps walking.
- **Tab does not wrap here.** Past the last element it moves nothing and is not used, so the host can go on to its own
  next control. In a HultUI window Tab still wraps. The same goes for an arrow at the edge when
  `ArrowKeysMoveFocus` is on.
- **An app's own handler must set `Handled`** on a key it acts on, or the game acts on it too. `docs/FOCUS.md` already
  asks for that.
- **A handler that throws** before it marks the key has not used it, when the app's `UnhandledException` lets it go on.

## 4. What the host still does

- **It chooses when to send keys.** With nothing focused, a key goes to the root element, and Tab focuses the first
  control. A game that wants Tab for its scoreboard sends keys only while its control has the focus.
- **It lets go of a field.** A press on the game does not reach HultUI, so a chat field keeps the focus.
  The host calls `Window.ClearFocus()` if the game wants the keys back.
- **It tells HultUI when the pointer goes to the game,** with `PointerLeftWindowInput`. Otherwise the last button stays lit.
- **It warns about polling.** Godot updates `Input.IsActionPressed` before any control sees the event, so a game that
  polls W still walks while the player types. `HultUI.Godot` can tell the game that a field has the keyboard:
  HultUI calls `StartTextInput` and `StopTextInput` on the host's own `ITextInputHost`. That belongs to step 2.3 and `docs/GODOT.md`.

## 5. The change in HultUI

- **`Window`:** one new partial file with both calls, and small edits in the four places in `Window.cs`
  where a key ends unused or is copied. `MoveFocusInDirection` and `ScrollByUnusedKey` return whether they did something.
- **`Element`:** one internal virtual property, "fills its box". It is true unless a type says otherwise:
  a box looks at its background, an image at its picture; text and the component hosts say no. A new kind of element is
  then UI by default, which is the safe mistake.
- **Selectable text** acts on Ctrl+A and Ctrl+C without marking them. It gets an internal mark that only
  `SendInput` reads. Setting `Handled` there could change apps that check it.
- **Remembered presses** (buttons, fingers, keys) are cleared when the window loses the focus. A release that
  never arrives must not leave the UI holding the mouse.

**Existing apps:** no change in behaviour. The platforms keep using `InputReceived`, no element gets larger, and a frame
does no extra work. A key sets one or two extra fields.

**WinForms:** `HandlesEscape` exists because "the framework does not report whether anything consumed a key".
With `SendInput` the control can pass on an Escape nobody used. That is a later change of its own.

## 6. What was checked

| Check | Result |
|---|---|
| `HostInputTests`: each row of the tables in §2 and §3, in a headless window | **Pass,** 106 tests |
| 20 built-in controls, and bar and flame charts, diagrams and the video player, × 124 keys × none, Shift, Ctrl: a key that changes what is drawn but is not marked | **None left.** Ctrl+A in selectable text was the one found (§5) |
| Terminal and web view: every key they pass on is used | **Pass** |
| 38 faults put in one at a time | **37 make a test fail.** The last changes no answer: a chart's key also opens a tooltip, which counts by itself |
| All test projects on Windows | **Pass** in Release for the two that had failures in a parallel Debug run: four Aperture tests that need Release, and one Windows notification test that then passed three times |
| Cost of `HasUiAt`, 3,041 elements | 0.1 to 0.3 µs, no memory |
| Cost of input through `InputReceived`, before and after | The same in time and memory: move, key, Tab, wheel |
| Godot 4.8 source: `Label` ignores the mouse; key states are updated before the event is delivered | Confirmed |

**Not checked:** a real engine, which is step 2.3; Linux and macOS; line, scatter and histogram charts.

## 7. What was turned down

- **Making `ElementAt` public.** It finds an element anywhere in its box, so a root that fills the screen would take
  every click.
- **Reading the picture.** It misses a button with no background, counts a strong shadow as UI, and waits for the graphics card.
- **Asking apps to mark every layout box `IsHitTestVisible = false`.** One forgotten box gives a dead area that
  nobody can see.
- **An answer on the event, as `DropFeedback` has.** Every input would carry an object that only hosts read.
- **A `LastInputUsed` property.** It is easy to read after the wrong event.
- **Returning the element or the reason.** A host needs yes or no, and a method can be added later.

## 8. Decisions

One yes approves all of them. The first two change what plan 26 §3.1 proposed.

| | Question | Recommendation |
|---|---|---|
| 1 | Is text on its own UI? | **No.** Its box is often much wider than its letters |
| 2 | Is a border on its own UI? | **No.** The player sees the game through it |
| 3 | Who gets the press that closes a popup? | **HultUI.** The game never sees it |
| 4 | Which keys can the game use while the player types? | **Escape, Enter, Tab, function keys and Ctrl, Alt or Super combinations,** when nothing in HultUI used them |
| 5 | Does a modal dialog or an open menu take every key? | **Yes,** as it takes every point |
| 6 | Names | **`HasUiAt` and `SendInput`** |

## 9. Tests

- **`tests/HultUI.Headless.Tests/HostInputTests.cs`** holds the rules, one test per row or case.
- **`tests/Shared/KeyUse.cs`** sends every key to a control and lists the ones that change what is drawn but are not
  marked as used. A new control gets a line in `HostInputTests.Controls`. The charts, diagram and media tests use it too.
- **`InputReceived` is unchanged:** Tab still wraps, and a finger on empty space is still the first finger.

## 10. Where the code differs from the note as approved

- **Boxes that only lay out others are looked through.** The note asked about the one element HultUI would deliver a press to, and
  the ones it is inside. An empty box over a panel would then have made the panel the game's, though the player sees it.
- **An image with no picture yet** is not UI.
- **Print Screen, Pause and media keys** are not typing. **While an input method is composing,** Enter and Escape are.
- **`KeyDownEvent.SuppressText`** counts as use: a handler that drops a key's text has acted on it.
- **Tab cycles in a dialog or a popover,** also from `SendInput`. `MoveFocus` did that already.
- **While the DevTools inspector picks an element,** every point is UI.
