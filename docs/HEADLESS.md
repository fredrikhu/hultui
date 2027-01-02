# Headless Testing

`HultUI.Headless` runs a full HultUI application with no window, GL context, or display — rendering into a CPU Skia surface, driven by a manually pumped frame loop with virtual time. Tests launch an app, click, type, query, and assert, then run identically on a developer machine and a display-less CI runner (Windows or Linux).

The same `Application`, `Window`, elements, and components run headless as on screen; only the platform backend is swapped. Nothing in app code changes.

---

## Quick Start

```csharp
using HultUI.Headless;
using HultUI.Core.Accessibility;
using HultUI.Core.Builders;

[Fact]
public void ClickingIncrementsCounter()
{
    using var session = HeadlessSession.Create(width: 400, height: 300);

    int count = 0;
    var label = Text.New("Count: 0");
    var button = Button.New("Increment");
    button.OnClick(_ => { count++; label.Content = $"Count: {count}"; });
    session.Window.SetRoot(Flex.Column(gap: 8).Children(button, label));
    session.PumpFrame();   // layout + first render

    session.Window.FindByRole(AccessibilityRole.Button, "Increment")!.Click();
    session.PumpFrame();

    Assert.NotNull(session.Window.FindByText("Count: 1"));
}
```

---

## The Pump

Nothing happens between pumps. `PumpFrame()` runs one iteration of the same loop `Application.Run` uses:

1. advance virtual time (default: one 60 Hz frame),
2. drain main-thread work — `Application.InvokeOnMainThread` and `await` continuations, in
   the order posted. A pass of the real loop runs posted work for at most half a display
   interval on the platform's clock and leaves the rest for the next pass
   ([THREADING.md](THREADING.md)); the session's clock does not move inside a pass, so a pump
   runs everything posted, unless the work itself moves the clock (`AdvanceTime`), which is how a
   test reaches the budget,
3. tick animations by the virtual delta,
4. render every open window that needs a frame,
5. clean up closed windows.

`PumpFrame` returns whether anything rendered, and **respects dirty tracking**: an idle UI renders nothing. A change that doesn't repaint on screen won't repaint headless either, so missing-dirty-flag bugs fail tests instead of hiding. Pass `forceRender: true` to render regardless.

Input injection (`Click`, `TypeText`, …) is synchronous — handlers have run when the call returns — but the *visual* result needs a pump. Assert on state immediately, on rendering after `PumpFrame()`.

```csharp
session.PumpFrame(TimeSpan.FromMilliseconds(450));  // explicit delta
session.PumpFrames(30);                             // n default frames
session.AdvanceTime(TimeSpan.FromSeconds(2));       // clock only, no frame
```

### The real loop, on virtual time

A pump is one pass of the loop that always may render, so it cannot show what the loop does
between frames. `RunLoop(until)` runs `Application.Run`'s own loop instead, until the
condition holds (asked once per pass) or no window is open. Where the real loop parks the
thread, between frames and while it waits out the display's interval, virtual time moves on,
so a second of it takes milliseconds and repeats exactly. Windows render at 60 Hz.

`eventEvery` ends every wait after that much virtual time, as arriving events do (a 1,000 Hz
mouse, a worker posting to the UI thread, a video's frames), and `onEvent` runs at each one:
post from it with `Application.InvokeOnMainThread`, as a worker would.

```csharp
int rebuilds = 0, frames = 0;                    // counted by the test's component and a Canvas
session.RunLoop(() => done, eventEvery: TimeSpan.FromMilliseconds(1),
    onEvent: () => Application.InvokeOnMainThread(post));
Assert.True(rebuilds <= frames + 1);             // a tween's writes: once per frame drawn
```

An idle loop waits for its next deadline — an animation's next step, a delay that ends, a
coalesced accessibility refresh — and, owning none, for an event or a wake: with no event
source nothing can arrive, so that wait runs to just past `limit`, the condition is asked once
more, and the run throws if it still does not hold. A condition that waits for something only
time brings (a toast going) therefore needs that something to be a deadline — a delayed tween,
as a timer is — and not a value a pass would happen to notice. Work queued by `AsyncLoader`
wakes the loop, as a real producer's post does.

A run past `limit` (default 60 s of virtual time) throws `TimeoutException`. Two window
settings shape it: `window.RefreshRate = 120` paces it as on a 120 Hz display (0, the
default, is taken as 60), and `window.Minimized = true` stands in for the OS minimizing the
window, which then draws nothing (its animations still run) until it is set back.
`window.AskToClose()` stands in for the system asking the window to close (Alt+F4, the title
bar's close): the next pump hands it on, and `Window.CloseRequested` is asked as on a real
platform.

## Virtual Time

The session clock only moves when you move it. Everything time-dependent is driven by it:

- **Animations / tooltip delays** advance by the pumped delta. A 1 s tween completes after exactly 1 s of pumped virtual time — machine speed is irrelevant.
- **Double-click detection** (400 ms window) reads the session clock: two `Click`s with no `AdvanceTime` between them are always a double-click; `AdvanceTime(401 ms)` between them never is.

```csharp
window.MoveMouse(50, 30);                          // hover starts tooltip timer
session.PumpFrame(TimeSpan.FromMilliseconds(600)); // past ShowDelay (0.5 s)
Assert.NotEmpty(window.OverlayContents);           // tooltip is open
```

- **A dialog, popover or menu that has closed** is out of `OverlayContents` at once, but fades for 0.12 s in what
  `CapturePixels` and `RenderLog` hold ([ANIMATIONS.md](ANIMATIONS.md#enter-and-exit)). Pump past it, or use
  `HeadlessOptions.ReducedMotion`.

**`AsyncLoader` is deterministic under a session.** Its thread-pool hop becomes a queue the pump drains at the top of each frame: a load requested during frame N's build runs its producer at the start of frame N+1 and its value is applied in that same frame — one frame later, every run, regardless of machine load. So a chain of loads needs exactly one `PumpFrame()` per stage (tree → selection → content is three pumps), and no `PumpUntil`. The producer is *not* run inline during `Load` — that was tried and broke code that depends on the value arriving on a later frame. The producers a frame drains run concurrently on the thread pool, as they would in an app (an app opening five views waits for the slowest load, not all five in a row), and the drain waits for all of them; their values are applied in the order the loads were requested, not the order they finished. A producer is therefore never on the test thread: one that touches UI state fails headless as it would in the app.

**The one escape from determinism:** `PumpUntil(condition)` / `PumpUntilCompleted(task)` pump repeatedly with a *real-time* timeout (default 5 s), yielding briefly between pumps so background work the session does not control (raw `Task.Run`, real I/O posting back with `InvokeOnMainThread`) can finish. Use them exactly at those boundaries; keep everything else — `AsyncLoader` included — on explicit pumps.

The corollary: a bare `for (…) session.PumpFrame();` loop is **not** a way to wait *on raw background threads*. It yields nothing and advances almost no wall-clock, so a `Task.Run` producer may not have finished by the last iteration — which reads as data that never arrives. Passing a `TimeSpan` advances *virtual* time for animations and timers; it does not give background threads real time either. Wait with `PumpUntil`, or sleep between pumps.

## Input Driver

All coordinates are layout units — the space element bounds live in.

An element-targeted click aims at `Element.WindowBorderBox`, not at the layout box. A scroll
view does not move its children's boxes; it offsets them when painting and hit-testing, so the
centre of a laid-out box inside a scrolled view is not where that element is on screen. A
click that misses hits nothing and reports nothing, so getting this wrong shows up as a test
that passes with its handler never having run — scroll the target into view, then click it.
Inside a popover the overlay's own place is added too, which `ScreenBorderBox` (the space the
element's pointer events arrive in) leaves out. When a test needs the point itself rather than
the click, read `WindowBorderBox` too.

```csharp
window.Click(element);                    // center of laid-out bounds, less ancestor scroll
window.Click(x, y, MouseButton.Right);
window.DoubleClick(element);
window.Drag(from, to, steps: 8);          // fires drag threshold + per-move events
window.Wheel(x, y, 0, -3);                // negative deltaY scrolls down
window.PressKey(KeyCode.Tab, KeyModifiers.Shift);
window.TypeText("hello");                 // into the focused element
// A key as SDL describes it on a QWERTZ keyboard: the layout's character, which Ctrl key,
// and the text it typed (empty: none). Text that is not empty is also sent after the key.
window.PressKey(KeyCode.Y, KeyModifiers.Ctrl, layoutKey: 'z', modifierKeys: ModifierKeys.CtrlLeft, text: "");
```

`PressKey` without those leaves them unknown (0, `None`, null), which is what the WinForms
host gives; code that reads them must fall back, and a test of that code should cover both.

Fingers have a driver of their own (`docs/design/POINTER-IDENTITY.md`). A finger is a number
the test picks, from `TouchDown` to `TouchUp` or `TouchCancel`:

```csharp
window.Tap(element);                      // down and up at the element's centre, as Click aims
window.Tap(x, y);
window.TouchDown(0, x, y);                // the first finger down is the primary pointer
window.TouchMove(0, x + 12, y);           // past the 8 DIP slop: the release clicks nothing
window.TouchDown(1, x2, y2);              // a second finger: to the capture holder, or nowhere
window.TouchUp(1);
window.TouchCancel(0);                    // the system took it: PointerCancel, no PointerUp, no click
```

Gestures run on virtual time (`docs/design/GESTURES.md`):

```csharp
window.Swipe(from, to, TimeSpan.FromMilliseconds(50));   // 10 moves, a frame pumped before each
session.PumpFrames(180);                                 // let the fling run out
window.LongPress(element);                               // held 600 ms, then lifted
```

A finger follows the touch rules, not the mouse's: its release clicks only within 8 DIP of its
press (and then the element it pressed, even if the wobble crossed onto a child or off one), a
double tap is two taps within 300 ms and 32 DIP, hover ends at the release, and no tooltip
opens. Time the double tap with `PumpFrame(TimeSpan)` between the taps, as for a double click.

A pen has one too ([PEN.md](PEN.md)). The driver says whether the tip touches, and a `PenState` what the pen measures besides:

```csharp
window.PenMove(x, y);                     // in the air: a hover
window.PenDown(x, y, new PenState { Pressure = 0.2f });
window.PenMove(x + 10, y, new PenState { Pressure = 0.8f, TiltX = 30 });
window.PenUp();                           // still over the window: PenLeave takes it away
window.PenTap(element);                   // over it, down, up and away
window.PenTap(element, MouseButton.Right);   // the button on its barrel
window.PenCancel();                       // the system took it in the middle of a stroke
```

Events enter through the same single funnel as real SDL input, so hit-testing, capture, hover enter/leave, focus-on-click, drag thresholds, and click synthesis all exercise production code paths. `window.Clipboard` and `window.TextInputHost` are in-memory recorders — Ctrl+C lands in `Clipboard.Text`, and `TextInputHost.IsTextInputActive` asserts the IME was armed on focus. `TextInputHost.StartCount` and `StopCount` count the starts and stops, for a test that the input method is not restarted, and `CompositionClearCount` the compositions cancelled. A window's `RequestActivationToken` answers `headless-activation-1`, `-2`, … and `ActivationTokenRequests` lists what each was for.

What a host asks of the window, such as a game that shows it over its own picture, is asked on the window itself.
`SendInput` takes the place of the driver for that input: do not send the same one both ways.

```csharp
Assert.False(window.Window.HasUiAt(new Point(390, 290)));   // the game's
bool used = window.Window.SendInput(
    new InputEvent.KeyInput(KeyCode.Escape, KeyModifiers.None, IsDown: true, IsRepeat: false));
```

A new control that takes keys gets a line in `HostInputTests.Controls`: that test sends every key to every control and
fails for one that changes what is drawn and is not marked as used (`tests/Shared/KeyUse.cs`).

By default text always arrives, armed or not, which a real window does not do: SDL sends no
text while text input is off, and a key typed then reads `Text == ""`. A test of what is armed
sets `window.RequireArmedTextInput = true`; then
`TypeText`, a key's text, `Compose` and `CommitText` arrive only while text input is armed, as
on a real window. The input method has two calls of its own:

```csharp
window.RequireArmedTextInput = true;
window.Compose("ni");                     // the preedit so far: one TextEditingEvent
window.Compose("nihao", 0, 5);            // with the segment being converted
window.Compose("");                       // the composition ends (a commit or a cancel)
window.CommitText("你好");                 // the commit: one TextInputEvent, no key
```

System notifications have a fake of their own: `new HeadlessNotifier(session)`, handed to the app
in place of `Notifications.Default`. It keeps the real rules (one notification per tag, a past
time shown at once, a click held until a handler subscribes), moves scheduled ones to `Shown` as
the session's clock passes them, `Click(tag)` raises `Activated` at the next frame, and
`Press(tag, buttonId)` raises `ButtonPressed` there. [NOTIFICATIONS.md](NOTIFICATIONS.md) has an
example.

A `TrayIcon` needs no fake handed in: the session has a tray of its own.

```csharp
var tray = Assert.Single(session.TrayIcons);
Assert.Equal("Junction, 3 changes", tray.Tooltip);
tray.Click();                             // Activated
tray.Press("Pause", "One hour");          // opens the menu and presses an item, here in a submenu
session.PumpFrame();                      // what they run is posted, as on a desktop

session.TrayIsSupported = false;          // GNOME: TrayIcon.IsSupported is false, and no icon shows
```

`Press` throws for an item that is not there or is disabled, and `OpenMenu()` gives the items to look
at. A hidden window (`Window.Hide`) draws nothing here either: `PumpFrame` returns false for it.

## Queries

Queries read a fresh **accessibility-tree snapshot** per call — the same tree a screen reader walks. What a test can find is exactly what assistive technology can find, which makes every query a soft accessibility check: an unnamed, role-less element is invisible to both.

```csharp
window.GetByText("Save");                              // throws with a tree dump if absent
window.FindByRole(AccessibilityRole.Checkbox)?.IsToggled;
window.FindByAutomationId("search-box");
window.FindAll(n => n.Role == AccessibilityRole.ListItem);
window.DumpAccessibilityTree();                        // debugging
```

A handle pairs the snapshot (`Name`, `Value`, `Role`, `Bounds`, `IsToggled`, …) with the live element. Interactions (`handle.Click()`) inject input at the element's *current* position; snapshot properties are frozen at query time — re-query after interacting.

### Locators and expectations

A Playwright-style layer over the same tree, on **virtual** time. A locator is lazy — it
resolves against the current tree every time it is used — and belongs to its window, hence its
session:

```csharp
using static HultUI.Headless.HeadlessExpect;

session.GetByRole(AccessibilityRole.Button, "Save").Click();       // name: case-insensitive substring
session.GetByLabel("Email").Fill("a@b.c");                          // select all + type
session.GetByTestId("search-box").Press(KeyCode.Enter);             // AutomationId
session.GetByRole(AccessibilityRole.ComboBox).SelectOption("Beta");
session.GetByRole(AccessibilityRole.Checkbox, "Remember me").Check();
var rows = session.GetByRole(AccessibilityRole.Group);
rows.Filter("Beta").GetByRole(AccessibilityRole.Button, "Delete").Click();   // chained, within
rows.First / rows.Nth(2) / rows.Count / rows.All() / rows.Resolve();

Expect(session.GetByText("Saved")).ToBeVisible();                   // pumps until true
Expect(rows).ToHaveCount(2);
Expect(session.GetByLabel("Email"), TimeSpan.FromSeconds(1)).ToHaveValue("a@b.c");
```

- **Matching.** `GetByRole(role, name?, exact?)` and `GetByText(text, exact?)` match a name (or,
  for text, a value) as a case-insensitive, whitespace-normalised substring; `exact: true` is
  ordinal equality. `GetByLabel` finds a control (field, checkbox, combo, slider, button) whose
  label matches (`Field.New(label, control)`, `LabelFor`), also when the control has a name of its own, or
  whose accessible name does, or the first control after a matching label among its siblings, for the
  "label, then field" row where nothing ties the two. A screen reader does not hear that last kind.
  Only the **nearest** label before a control counts, matching or not: an error line such as
  "Enter the user name and the password." does not label the password field or the button
  after it. A hint between a label and its field hides the field from that label; point the
  label at the field with `LabelFor`. Buttons, and checkboxes, radios and switches with text of their
  own, match only by their own name, never by a label before them.
  `GetByTestId` is the `AutomationId`. The window's root node is searched too. On a
  `HeadlessWindow` the text form is `GetByText(text, exact)` — the one-argument
  `GetByText(text)` is still the eager query above.
- **Nodes without an element are found too.** A virtual list's rows are `ListItem` nodes the
  list makes (its realised row elements are not in the tree), and an element's described
  content (`IAccessibleContentSource`) is nodes as well. A locator matches them like any node;
  the `HeadlessElement` it gives pairs the node with the element that owns it (the list), and a
  click goes to the node's own place. The eager queries above skip such nodes — use a locator
  to find a row, or to check that a name is nowhere in the window.
- **Strict.** An action, or an assertion on one element, that matches several fails at once
  with `Strict mode violation`, listing each match (role, name, bounds). `ToHaveCount` is the
  one that is not strict.
- **Actions wait.** `Click`, `Fill`, `Press`, `Hover`, `Check`/`Uncheck`, `SelectOption` pump
  frames until exactly one element matches and it is visible (non-empty bounds, not offscreen),
  enabled and *stable* — the same bounds on two frames in a row — then act through the input
  driver above (a click at the centre of `WindowBorderBox`). An element whose centre a scroll
  view hides — partly or wholly scrolled away, a list row below the fold — is scrolled into
  view first, and one bigger than the view is clicked at the centre of its visible part, so a
  click never lands on whatever lies under a clipped centre. So every action costs at least one
  frame of virtual time; a test of double-click timing uses the driver directly. A timeout says
  what it was waiting for (`element is disabled: Button "Send" bounds=…`).
  `SelectOption` drives a `Dropdown` the way a person does: a click to open, Home, Down, Enter.
- **Expectations** (`HeadlessExpect.Expect(locator, timeout?)`): `ToBeVisible`, `ToBeHidden`,
  `ToBeEnabled`, `ToBeDisabled`, `ToBeChecked(bool = true)`, `ToHaveText` (name, else value,
  whitespace normalised), `ToContainText`, `ToHaveValue` (a field's text, a dropdown's choice),
  `ToHaveCount`. Each asks before every frame and fails with `LocatorAssertionException`:
  what was expected, what was found, and the matches.
- **Timeouts are virtual.** Default 5 s of the session's clock (`session.LocatorTimeout`), or
  per call. A wait for a 1.5 s timer takes 1.5 s of virtual time and milliseconds of real time;
  a wait never sleeps, so it does not cover raw background threads — that is still
  `PumpUntil`'s job.
- **Synchronous first.** The `…Async` forms run in place and return a finished (or faulted)
  task; the pump belongs on the test thread.
- **Several sessions.** A locator pumps only its own session; `session.GetByX` searches the
  primary window, `window.GetByX` another.

To test the accessibility *pipeline* itself (the per-frame build/diff that feeds UIA/AT-SPI), install a recording bridge:

```csharp
var bridge = window.InstallAccessibilityBridge();
session.PumpFrame();               // full tree arrives as the first diff
label.Content = "changed";
session.PumpFrame();               // property change arrives as a diff
Assert.NotEmpty(bridge.Diffs);
```

To hear what a Windows screen reader is told (Windows only), install the real UI Automation bridge on a
hidden window of its own: every event it raises is kept in order, and it answers as a client asks.

```csharp
using var reader = HeadlessUiaReader.Install(window);
window.PressKey(KeyCode.Down);
session.PumpFrame();
Assert.Equal([VirtualItemId.For(list.Id, 3)], reader.FocusEvents());   // one focus event a move
Assert.Equal(true, reader.IsSelected(reader.GetFocus()!.Value));       // and its state, read now
```

## Display-List Snapshots

Recording captures the drawing calls a frame issues, as text — a snapshot baseline you can actually read:

```csharp
using var session = HeadlessSession.Create(300, 160,
    options: HeadlessOptions.DeterministicRecording());
session.Window.SetRoot(BuildCard());
session.PumpFrame();

Assert.Equal(expected, session.Window.RenderLog.ToString().TrimEnd('\n'));
```

```
BeginFrame 300x160 scale=1 clear=#FFFFFF
  DrawText "Title" (20,20 260x24) size=20 font=sans-serif weight=Bold color=#000000
  DrawRoundedRect (20,60 260x43.2) r=8 fill=#4F46E5
  DrawText "Click me" (32,72 236x19.2) size=16 font=sans-serif weight=Bold color=#FFFFFF
EndFrame
```

This covers the regressions semantic assertions miss — layout shifts, draw order, colors, clipping — while a failing diff says *what* changed instead of handing you two images. Text baselines also delta-compress in git, unlike PNGs. Clips and transforms bracket their children via indentation, so nesting is visible.

Recording decorates the real render context rather than replacing it: the frame still renders, so `CapturePixels()` keeps working alongside it. Cost is about 2.4× the frame time, paid only when enabled.

Beyond whole-log comparison, the log is queryable:

```csharp
window.RenderLog.Named("DrawText");           // ops by name
window.RenderLog.Contains("#4F46E5");         // substring across ops
window.RenderLog.Clear();                     // scope the log to the next frame
window.RenderLog.Ops;                         // RenderOp { Name, Args, Depth }
```

**Determinism.** `DeterministicRecording()` also swaps in `FixedMetricsMeasureContext`, which derives text geometry from font size alone (0.5× width, 1.2× height) instead of real font data. Baselines then match across operating systems — at the cost of positions no longer reflecting real rendering. Use it for layout/paint regression baselines committed to a repo that CI runs on another OS. Use plain `new HeadlessOptions { RecordDrawCalls = true }` to keep real metrics when a test is pinned to one platform.

**Numbers, dates and times follow the machine's culture**, as they do in the app: a number field shows "1.5" on one computer and "1,5" on another, and a time field has AM/PM or not. A test that says what one shows sets `CultureInfo.CurrentCulture` first and puts it back after. HultUI's own use `[UseCulture("")]` (`tests/Shared/UseCultureAttribute.cs`), where `""` is the invariant culture: a decimal point and 24 hours. Give a golden image's controls a `Culture`.

**Element attribution is not implemented** — ops carry no element identity, so "what did *this* element draw?" means matching on coordinates or text.

**A selectable or linked label logs as `DrawParagraph`, not `DrawText`.** It keeps the paragraph it hit-tests clicks against and draws from it, so its op reads `DrawParagraph "text" at x,y width=w …` with the content box's corner and width. A query for a selectable label's text asks for both: `Named("DrawText").Concat(Named("DrawParagraph"))`.

## Pixels

```csharp
using var image = window.CapturePixels();   // SKImage, layout size × scale
```

The image is in Skia's native byte order, **BGRA** on Windows, Linux and macOS (`SkiaRasterRenderSurface.PixelColorType`), because Skia's CPU rasterizer is only fast into that order (into RGBA a frame cost two to eight times as much; docs/DECISIONS.md, 2026-11-17). Read a colour with `image.PeekPixels().GetPixelColor(x, y)`, or `ReadPixels` into an RGBA bitmap; don't index its bytes as RGBA. Comparing two frames' bytes for equality is fine in either order.

Sessions support DPI testing: `HeadlessSession.Create(scale: 2f)` or `window.SetScale(1.5f)`.

## Accessibility Audit

```csharp
Assert.Empty(session.Window.AuditAccessibility());
```

`AuditAccessibility()` checks what the window shows now against the parts of WCAG 2.2 AA a program can measure. A finding names the element, what was measured, the limit and what to do:

```text
TextContrast: The text "Draft" in Label "Draft" at (24, 24, 34 x 21.3) has 2.84 to 1 (#999999 on #FFFFFF). At 16 px it needs 4.5 to 1.
```

| Rule | Finds | WCAG |
|---|---|---|
| `Name` | A control or picture with no name, and a dropdown or picker named only by what is chosen in it | 4.1.2, 1.1.1 |
| `LabelInName` | A control whose `AccessibleName` leaves out the text it shows | 2.5.3 |
| `TextContrast` | Text under 4.5 to 1, or 3 to 1 from 24 px (18.66 px in bold) | 1.4.3 |
| `ControlContrast` | A field's outline or fill, the box and tick of a checkbox, a slider's track, an icon alone in a button: under 3 to 1 | 1.4.11 |
| `TargetSize` | A target under 24 × 24 px with another target too close: a 24 px circle on its centre touches the other's box, or the circle of another small one. Not a link in a text, which is as tall as its line | 2.5.8 |
| `Keyboard` | A click handler that takes no focus, a link in text that Tab does not reach (`IsFocusable = false` on its label), a scroll view with a negative `TabIndex` and nothing in it to focus | 2.1.1 |
| `WindowTitle` | No title, or the framework's own | 2.4.2 |

**It looks at one state.** Open the menu, move the mouse over the row or focus the field first, and audit again. Try each theme the app has.

**Contrast is measured on pixels.** The audit draws the window again on a surface of its own, with and without its text. Opacity, gradients, pictures and highlights count as they show. Soft edges do not: a letter is compared in its full colour, as WCAG defines it. Pressing is measured the same way, by asking the window what a press beside the control would hit, so an enlarged pointer area counts (ELEMENTS.md, "Small targets").

**What is left out.** While a modal dialog is open, only the dialog is checked. Disabled controls need a name and nothing else. So does whatever a popup covers.

**Leaving something out yourself.** Give the reason. An exemption names a rule, an element with all that is in it, or both:

```csharp
session.Window.AuditAccessibility(
    new AuditExemption("a logo: WCAG leaves logotypes out")
    { Rule = AccessibilityRule.TextContrast, Element = e => e.AutomationId == "logo" });
```

**What it cannot tell you:**

- Whether a name is a good one, the order of the focus is sensible, or a click handler's keyboard twin works.
- Whether the focus shows, which takes two frames to see. `AccessibilityGalleryTests` has a test of that to copy.
- The contrast and size of what a control paints itself and does not tell a screen reader about: a number field's arrows, a time picker's parts, a scroll view's own scrollbars.
- That a list's rows can be reached, where the focus is in a field and a key handler above the list moves its `SelectedIndex`. The audit takes the handler's word for it.

An audit takes 2 to 4 ms for a 480 × 360 window, and 20 to 40 ms for an app's at 1400 × 900. HultUI's own controls are audited in every state and theme by `AccessibilityGalleryTests`. It lists what is still wrong with them, and the step of the plan that puts it right.

## Simulated Monitors

A session has no desktop unless it is given one. `HeadlessOptions.Monitors` simulates monitors, so multi-monitor code — `Application.Monitors`, `Window.MoveToMonitor`, `Application.MonitorsChanged` — runs, and renders, on a machine with one screen:

```csharp
var desk = HeadlessMonitors.Row(taskBar: 48, (1920, 1080), (2560, 1440), (1440, 2560));
using var session = HeadlessSession.Create(options: new HeadlessOptions { Monitors = desk });
var images = session.CreateWindow("Images");
images.Window.MoveToMonitor(session.Monitors[2], MonitorFit.Fullscreen);
using var frame = images.CapturePixels();                    // 1440 × 2560: the portrait monitor

session.SetMonitors(HeadlessMonitors.Row((1920, 1080)));      // unplug two
session.PumpFrame();                                          // MonitorsChanged fires here
```

- **Placement is applied.** With monitors, a placement is fitted to the work areas and moves and resizes the surface; maximized fills the monitor's work area, full screen its bounds, and the window takes the monitor's `Scale`. Bounds are pixels, as on Windows. Without monitors, placement is only recorded, as before.
- **Hot-plug like an OS.** `SetMonitors` moves windows off a monitor that went (onto the nearest remaining one), re-fills maximized and full-screen ones, and raises `MonitorsChanged` from the next `PumpFrame`'s event pump — not from inside `SetMonitors`.
- **Windows-like windows, opt-in.** `HeadlessOptions.WindowsFrame = new()` makes the windows behave as HultUI's SDL3 window does on Windows, so placement code that breaks on real monitors breaks headless too: `Placement` is the outer rectangle, and a borderless window's content (`HeadlessWindow.ContentBounds`) is inset by the invisible resize borders round its sides and bottom (`ResizeBorders`, default Windows 11's: 8 px at 100 %, 11 at 150 %); `Maximize`/`Restore` of a borderless window are posted and land on the next pump, while a placement set on a shown maximized window restores it at once and moves it (as `SDL3Window` does since 2026-11-17: the posted restore landed after the move and undid it); a move onto a monitor at another scale changes the window's scale and raises `Resized` on the next frame; `SetFullscreen` on a shown window draws its first frame at the new size inside the call, as the custom frame's `SetWindowPos` does on Windows, and the next frame raises `Resized` and draws again (since plan 17's round 16: what an app writes after the call is missing from that first frame, as on a real window); `HeadlessWindow.Moved` is raised from the pump after a move, and `HeadlessWindow.MoveByUser` stands in for the person dragging the window. See `HeadlessWindowsFrame`.
- **The desktop's colour scheme.** `HeadlessOptions.ColorScheme` is the light or dark preference the session starts with (`NoPreference` by default), what `Application.DesktopColorScheme` reads; `session.SetColorScheme(ColorScheme.Dark)` changes it and raises `Application.DesktopSettingsChanged` from the next `PumpFrame`'s event pump, as a desktop change is. Setting the value it already has raises nothing.
- **The desktop's other preferences** go the same way: `HeadlessOptions.ReducedMotion`, `Contrast` and `TextScale` are what the session starts with (the usual by default, whatever the computer the tests run on says), and `session.SetReducedMotion()`, `SetContrast(new(true))` and `SetTextScale(1.5f)` change them. After `SetReducedMotion()` tweens go to their end, as on a real desktop ([ANIMATIONS.md](ANIMATIONS.md#less-motion)). A text size draws the windows larger, as there ([THEMES.md](THEMES.md#the-desktops-text-size)): one that has not drawn a frame grows, up to its simulated monitor's work area, and one that has keeps its pixels and lays out in fewer units. `UserScale` is the app's own and stays 1.
- `HeadlessMonitors.Row` stands monitors side by side, top edges aligned, the first primary (with the optional task bar); `HeadlessMonitors.Create` makes one anywhere, at any scale.
- **The app lifecycle.** A session starts in the foreground.
  - `session.EnterBackground()` raises `Application.EnteringBackground` at once, on the test thread, as SDL does on Android. Until `session.EnterForeground()`, `PumpFrame` draws nothing and returns false, while posted work still runs.
  - `EnterForeground()` raises `Application.EnteredForeground`. The next two pumps each draw the whole window, as on Android, where the first frame after a return does not show.
  - `session.SignalLowMemory()` empties the text caches, then raises `Application.LowMemory`.
  - See [THREADING.md](THREADING.md#the-app-lifecycle) and `AppLifecycleTests`.
- **Android's bars.** `window.SetSafeArea(new Thickness(Top: 24, Right: 0, Bottom: 48, Left: 0))`
  simulates the status bar and the gesture bar:
  - `Window.SafeAreaChanged` is raised at once.
  - The next pump lays the root out inside the safe area (unless `Window.LaysOutInSafeArea` is
    off), and keeps overlays inside it.
  - `PressKey(KeyCode.Back)` is Android's Back; set the internal `Application.SystemBack` to
    see whether it reached the system.
- **Android's soft keyboard.** `window.SetKeyboardInset(120)` simulates a keyboard 120 layout units
  high over the window's bottom edge; `SetKeyboardInset(0)` hides it:
  - `Window.KeyboardInsetChanged` is raised at once.
  - The next pump lays the root out above it (unless `Window.LaysOutAboveKeyboard` is off), keeps
    overlays above it, and scrolls the focused field above it.
  - The kind of field focused is in `window.TextInputHost.Kind`, and `Multiline` says whether it
    asked for several lines; `StartCount` counts the starts, switches included. Focus alone shows no
    keyboard headless: set the inset.
  - See [ANDROID.md](ANDROID.md), `SafeAreaTests` and `BackKeyTests`.

**Without golden options, do not assert pixel-exact text across OSes.** Fonts come from the system (`SKFontManager.Default`), so glyphs and text metrics differ between Windows and Linux. Assert on behavior, semantics, and your own drawing — or use golden images, below, which pin the fonts.

## Golden Images

A golden image is a frame compared against a PNG committed next to the test:

```csharp
using var session = HeadlessSession.Create(480, 360, options: HeadlessOptions.Golden());
session.Window.SetRoot(MyPanel());
session.PumpFrames(2);
GoldenImage.Match(session.Window, "my-panel");   // Golden/my-panel.png beside this .cs file
```

**Making and accepting baselines.** Run with `HULTUI_UPDATE_GOLDENS=1`: a missing baseline is written from the frame, and one that differs beyond the tolerance is rewritten (one within it is left alone, so tolerated noise never churns the repo). Look at every PNG in the diff before committing it — a baseline is only as right as the frame it was made from. Without the variable, a missing baseline fails.

**On a mismatch** the test throws `GoldenImageMismatchException`, naming how many pixels differ, by how much at most, and where, and writes three files to `bin/<config>/<tfm>/golden-failures/` (`HULTUI_GOLDEN_FAILURES` overrides): `<name>.actual.png`, `<name>.expected.png`, and `<name>.diff.png` — differing pixels red over a faded copy of the baseline, near-misses within tolerance pale orange. A later pass deletes them. CI uploads the folder as the `golden-failures-windows`/`-linux` artifact when a run fails.

**Why the frames match across OSes.** `HeadlessOptions.Golden()` sets `PinnedText`:

- **Pinned fonts.** Every family name — `Segoe UI`, `sans-serif`, one nobody has — resolves to DejaVu Sans (regular, bold, oblique, bold oblique) and `monospace` to DejaVu Sans Mono, embedded in `HultUI.Headless` (`SkiaFontCollection.Pinned`). Nothing falls back to an installed font: a character DejaVu lacks (CJK, emoji) draws as the missing-glyph box on every machine. Measurement uses the same faces, so layout matches too — the font file decides the metrics and HarfBuzz's advances, not the OS.
- **Text as outlines.** Even from one font file, DirectWrite (Windows) and FreeType (Linux) shade glyphs differently — thousands of pixels over a few lines, hinted or not. `SkiaRasterRenderSurface.TextAsOutlines` draws each glyph's outline through Skia's own path rasteriser instead, which comes out byte for byte the same. The outlines themselves are read by HarfBuzz from the font file, not through those two backends, whose outlines differ slightly too (an oblique t, an Å): enough, with Skia m156, to move pixels (docs/DECISIONS.md, 2026-11-17). Every golden in `tests/HultUI.Headless.Tests/Golden/` renders to identical PNG bytes on Windows and Linux. To check that, delete the baselines in a Linux checkout, run with `HULTUI_UPDATE_GOLDENS=1` and look at `git status`: a pass alone only proves the frames are within tolerance.

**Tolerance.** `GoldenTolerance.Default` lets any channel of a pixel be 2 apart and no pixel beyond that — room for Skia's SIMD paths to round a blend differently on another CPU, none for a moved edge or a changed colour (a 1 px change to the button corner radius moves ~200 pixels by up to 98). Pass `new GoldenTolerance(Channel: 4, Pixels: 20)` to loosen one test, or `GoldenTolerance.Exact`.

**Traps:**
- **`Match` refuses a window without pinned text** — a baseline from system fonts would fail on the other OS. `Match(SKImage, name)` takes any image and does not check.
- **Baselines are found from `[CallerFilePath]`**, so the source tree must be on the machine running the tests, built without a `PathMap` that rewrites source paths (`ContinuousIntegrationBuild` does). Names are one portable file name: letters, digits, `-`, `_`, `.`.
- **Unhinted, unpinned-looking text is expected.** Outlines carry no hinting, and DejaVu is not the app's font. A golden pins *what changed*, not what a user sees; for the real look, use the `/run-hultui-app` driver.
- **Settle animations first.** Pump enough virtual time for transitions (an expander opening, a toggle sliding) to finish, and keep a focused text input out of a golden or pin the caret's blink phase — the frame is whatever the clock says.
- **Keep scenes small.** Each baseline is a binary blob in git history forever; a few hundred pixels square, under 25 KB each, is the scale `ControlGoldenTests` uses.

## Test Isolation

A session is a whole application: its own main-thread queue, `SynchronizationContext`, tweens, `AsyncLoader` queue and clock. Process-wide state (`Application.Current`, the animation list, the thread's `SynchronizationContext`, the UI-thread binding) follows the session the test drives, so:

- **create and dispose a session per test** (`using var session = …`),
- **disable test parallelization** in the assembly — sessions are driven from one thread at a time:

```csharp
[assembly: CollectionBehavior(DisableTestParallelization = true)]
```

`Dispose` resets everything — its animations are cancelled, `Application.Current` clears, and the previous `SynchronizationContext` (xunit's own, under xunit) is restored. A session a test failed to dispose does not stop the next one being created; it stays alive beside it, and nothing of it reaches the new one.

`HeadlessSession.Created` is raised on the creating thread for every new session. Test infrastructure uses it to find a test's sessions without each test handing them over — to save each window's frame and accessibility tree when the test fails, for instance. Such a hook works on the test's thread in the middle of the test, so it has two more things to look at: `session.IsEntered` (the session the test has entered last, to enter again when it is done with the others) and `window.IsDrawingFrame` (true for code running inside a frame — a build or draw callback that threw — where no other frame can be drawn, so `CapturePixels` draws nothing and `Window.SaveFrame` waits for a later one).

### Sessions side by side

Two (or more) sessions may be alive at once — two desks of one system, each signed in as a different user. A session's pumps, `RunLoop`, input, `SetRoot` and `CreateWindow` *enter* its application: `Application.InvokeOnMainThread`, `await` continuations, new tweens and `AsyncLoader` loads from code on that thread go to it. Work that code starts carries it along (it flows with the `ExecutionContext`), so a worker started by session A posts to A even while the test drives B. Each session's frames step only its own tweens and drain only its own queue; disposing one leaves the other running.

```csharp
using var a = HeadlessSession.Create();
using var b = HeadlessSession.Create();
a.Window.SetRoot(DeskA());                 // enters A
b.Window.SetRoot(DeskB());                 // enters B
a.Enter();                           // before calling A's app code directly
storeA.SignIn("reader-a");
b.PumpUntil(() => b.Window.FindByText("Locked by reader-a") is not null);
```

Call `session.Enter()` before a test calls one session's app code directly (a store, a component's constructor); `session.Application.Post(action)` posts to a session whatever is current. Work started with no session entered (a `Thread` of its own, a callback that does not flow the `ExecutionContext`) goes to the session entered last, as does work started by a session since disposed. Only headless applications run side by side: a real window beside any other application still throws.

It does not stop work already on another thread. What the framework posts back for it — an `AsyncLoader` retry still waiting out its backoff, a pooled load — goes to the application that started it, so the next session neither wakes for it nor runs it (it once did: a failed load's retry, 0.5 s after its test ended, woke whichever test came next). A test's own `Task.Run` that posts with `Application.InvokeOnMainThread` reaches whichever session is current when it lands: wait for it before the test returns. For the same reason a session's wake count (`Platform.WakeCalls`) takes wakes from any thread: assert that a call asks for no wake where the wake is asked for (`AccessibilityActionRouter.WakesAsked`), never as an unchanged count across a real sleep.

## CI

Headless tests need no display server, GPU, or GL — a stock `ubuntu-latest`/`windows-latest` runner works as-is, golden images included (they bring their own fonts). The repo's `test-linux` job in `.github/workflows/ci.yml` is the reference setup ([CI](CI.md)). A headless session never loads the SDL3 native library (there's a test asserting exactly that).
