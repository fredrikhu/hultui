# Animations

HultUI includes a tween-based animation system for smoothly transitioning element properties over time. Animations are created with the `Animate` factory, configured with a fluent builder, and managed centrally so they step automatically once per frame (see [When a tween steps](#when-a-tween-steps)).

---

## Quick Example

```csharp
using HultUI.Core.Animation;
using HultUI.Core.Builders;
using HultUI.Core.Primitives;

var box = Box.New().Width(Dimension.Px(0)).Height(60).Background(new Color(99, 102, 241));

Animate.Width(box, Dimension.Px(0), Dimension.Px(300))
    .Duration(0.6f)
    .Ease(Easing.EaseOutBack)
    .Start();
```

The box expands from 0 to 300px over 0.6 seconds with an overshoot easing.

---

## Creating Animations

All animations start with a static method on `Animate` and end with `.Start()`:

```csharp
Animate.Property(target, from, to)
    .Duration(seconds)    // default: 0.3s
    .Delay(seconds)       // default: 0s
    .Ease(easing)         // default: Easing.EaseOutCubic
    .OnComplete(callback) // optional
    .Start();             // returns TweenHandle
```

### Layout Properties

These mark the element's layout dirty each frame, triggering relayout:

```csharp
Animate.Width(element, Dimension.Px(0), Dimension.Px(300))
Animate.Height(element, Dimension.Px(40), Dimension.Px(200))
Animate.Padding(element, Thickness.Zero, new Thickness(16))
Animate.Margin(element, Thickness.Zero, new Thickness(8))
Animate.Gap(element, 0f, 16f)
```

### Visual Properties

These mark the element's paint dirty each frame, triggering repaint without relayout:

```csharp
Animate.Opacity(element, 0f, 1f)
Animate.Background(boxElement, Color.White, Color.Black)
Animate.BorderColor(boxElement, oldColor, newColor)
Animate.CornerRadius(boxElement, new CornerRadius(0f), new CornerRadius(16f))
```

### Generic Value

Animate any value with a custom setter:

```csharp
// Float
Animate.Value(0f, 100f, v => myLabel.Content = $"{v:F0}%").Start();

// Color
Animate.Value(Color.Red, Color.Blue, c => myBox.BackgroundColor = c).Start();

// Custom type with custom lerp
Animate.Value(startVal, endVal, MyType.Lerp, v => Apply(v)).Start();
```

---

## Easing Functions

The `Easing` class provides standard easing curves:

| Function | Description |
|----------|-------------|
| `Easing.Linear` | Constant speed |
| `Easing.EaseInQuad` | Accelerate (quadratic) |
| `Easing.EaseOutQuad` | Decelerate (quadratic) |
| `Easing.EaseInOutQuad` | Accelerate then decelerate |
| `Easing.EaseInCubic` | Accelerate (cubic) |
| `Easing.EaseOutCubic` | Decelerate (cubic) -- **default** |
| `Easing.EaseInOutCubic` | Accelerate then decelerate (cubic) |
| `Easing.EaseInExpo` | Exponential acceleration |
| `Easing.EaseOutExpo` | Exponential deceleration |
| `Easing.EaseOutBack` | Overshoot then settle |
| `Easing.EaseOutElastic` | Elastic oscillation |

Custom CSS-style cubic bezier:

```csharp
var custom = Easing.CubicBezier(0.25f, 0.1f, 0.25f, 1.0f);
Animate.Opacity(box, 0f, 1f).Ease(custom).Start();
```

---

## When a tween steps

`Application.Run` steps every running tween once per frame it may draw, by all the time since
the last step — what a browser's `requestAnimationFrame` does. A tween that writes a signal a
`Build()` reads, or calls `MarkDirty()`, therefore rebuilds that component once per frame
drawn, however many events wake the loop in between.

Until plan 17 the loop stepped them on every pass, and every event that ends the loop's wait
is a pass: a 1,000 Hz mouse, a worker posting to the UI thread, a playing video's frames.
With an event every millisecond a fade rebuilt its component 15 times for each frame drawn
(the perf suite's `anim/signal tween, 1 kHz posts, real loop` row: now 1.0, and 5.4 MB of
garbage a fade is 0.3), and Reel rebuilt its player 2.2 times for each frame drawn while the
bar faded over a film (now 1.08; 25 MB of garbage in 11 s is 12).

What follows from it:

- A tween's setter and `OnComplete` run at most once per display interval: 16.7 ms at
  60 Hz, 5 ms at 200 Hz.
- A tween on screen is drawn at the display's rate, with or without events between frames:
  between its frames the loop waits for the next one. (A tween that wrote a signal used to
  be drawn at ~60 frames a second on a faster display when nothing else woke the loop: its
  zero-time step between frames changed nothing.)
- **A tween's first step is at most one display interval.** The loop waits for its next
  deadline, which can be minutes away when nothing moves, so a tween started between frames
  (a hover transition, by a pointer event after a long idle) is not stepped by all the time
  since the last step: its first step, with the next frame it may draw, is that time but at
  most one interval, and its frames come at most one interval off its start. Its first frame
  shows that much of it, not its start value: from plan 17's step 10 to step 12 the first step
  was 0, which for a tween whose step marks something dirty drew one frame more, identical to
  the one before, and put every frame after it an interval late (a 300 ms tween after idle:
  20 frames and done 316 ms after its start, now 19 and 299 ms). A tween that starts with a
  delay (a timer: a tooltip's show delay, a toast's hold) starts its clock at its first step:
  nothing is drawn while it waits, and credited an interval it would end up to an interval
  early. `Application.RunFrame` and `AnimationManager.Tick` step a new tween by the delta they
  are given, as before: a host or a test that passes the time since its last call keeps its
  meaning.
- **A timer is a delay.** A tween that only waits — the tooltip's show delay, a video
  player's auto-hide, a toast's hold, a terminal's cursor blink — is
  `Animate.Value(0f, 1f, _ => { }).Delay(seconds).Duration(0f).OnComplete(…)`: while every
  tween waits out a delay the loop sleeps until the first one is out and steps once, then.
  The same wait written as a `Duration` with a setter that changes nothing steps every
  frame interval until it ends: a 2 s toast's hold was 118 steps for its 20 frames.
- A window with nothing to draw still steps a running tween, at most every 16 ms (no sooner
  than the idle wait used to come round): a **minimized** window, which is not drawn at all.
  A minimized player's bar still hides on time and a toast still comes and goes; the first
  frame after the restore draws where they ended.
- While every window is **hidden** (`Window.Hide`), a tween steps only when something else wakes the loop, by the
  time that has passed: an app in the tray sleeps. It ends where it would have.
- A host that drives `Application.RunFrame` from its own loop (a game loop) steps them once
  per call, by the delta it passes: call it once per frame it means to draw. A headless
  `PumpFrame()` is one such call; `HeadlessSession.RunLoop` runs the real loop on the
  virtual clock, events between frames included, and its deadlines.

Once per frame is still a rebuild per frame. An animation that only moves, fades or turns
something is cheaper on the element itself (`Animate.Opacity`, a `Transform`, a
`SpinnerElement`, which repaint without a rebuild) than through a component's `Build()`.

---

## Cancellation

`.Start()` returns a `TweenHandle` you can use to cancel an animation mid-flight:

```csharp
TweenHandle handle = Animate.Opacity(box, 0f, 1f).Duration(1f).Start();

// Later...
handle.Cancel();
```

This is especially useful for hover animations where enter and leave can interrupt each other:

```csharp
TweenHandle hoverAnim = default;

box.On<PointerEnterEvent>(_ =>
{
    hoverAnim.Cancel();
    hoverAnim = Animate.Background(box, normal, hover).Duration(0.15f).Start();
});

box.On<PointerLeaveEvent>(_ =>
{
    hoverAnim.Cancel();
    hoverAnim = Animate.Background(box, hover, normal).Duration(0.25f).Start();
});
```

---

## Repeating and Looping

```csharp
Animate.Value(0f, 1f, v => { _phase = v; MarkPaintDirty(); })
    .Duration(1.2f)
    .Ease(Easing.Linear)
    .Loop()          // forever; shorthand for Repeat(0)
    .Start();

Animate.Opacity(dot, 0.3f, 1f).Duration(0.5f).Repeat(3).Yoyo().Start();
```

| Builder | Meaning |
|---|---|
| `.Repeat(int times)` | run the tween `times` times over; zero or less means forever |
| `.Loop()` | `Repeat(0)` |
| `.Yoyo(bool = true)` | every second cycle runs backwards, so a repeat eases to and fro instead of snapping back to the start; only meaningful with a repeat |

The delay applies once, before the first cycle. The cycle index and the phase within it
are **derived from elapsed time, never accumulated per cycle**: a frame almost never
lands on a cycle boundary, and a restart that dropped the overshoot would make every
cycle a frame longer than the last — a spinner built that way visibly slows down and
drifts out of step. A finished repeat holds its end value; a running loop never renders
the terminal frame at all.

### A looping tween outlives anything that forgets it

`AnimationManager` is **process-global**: one static list, ticked once per frame by the
application, with no notion of which element or window a tween belongs to. A loop keeps
ticking after the element that started it has been replaced by a rebuild, removed from
the tree, or dropped with its whole root by `SetRoot`, and its callback keeps writing
into a corpse. Two rules for an element that drives its own animation:

1. **Start it from `Render`, not from the constructor or `OnMounted`.** `OnMounted`
   means "got a parent", which the freshly built twin of a rebuild also gets — and the
   twin is thrown away by reconciliation a moment later. Only what is painted is on
   screen.
2. **Check `IsHosted` on every tick and cancel when it goes false.** `Element.IsHosted`
   walks to the root and asks whether a window is showing it; a twin's root has no host,
   and a swapped-out root or removed subtree has had its host cleared. Removal runs
   `OnUnmounted` on every element in the removed subtree, but neither the twin nor a root
   dropped by `SetRoot` is ever unmounted, so the tick is the only notice those get.
   Two exits the tick cannot see: an overlay's close and a window's close unmount nothing
   and keep the tree's host, so `IsHosted` still says yes. The framework's own looping
   elements (the spinner, the indeterminate progress bar, a combo box's busy ring) are told
   by the window; an app's own looping element in an overlay or a second window is stopped
   by the code that closes it. (While a closed overlay fades, `IsHosted` says no; do not count on it, as
   not every overlay fades.)

This is what the framework's own `SpinnerElement` and indeterminate `ProgressBarElement`
do:

```csharp
private TweenHandle _tween;   // default(TweenHandle) is safe to Cancel()

public override void Render(IRenderContext ctx)
{
    Start();
    // ...
}

private void Start()
{
    if (_spinning) return;
    _spinning = true;
    _tween = Animate.Value(0f, 1f, v =>
        {
            if (!IsHosted) { Stop(); return; }
            _phase = v;
            MarkPaintDirty();
        })
        .Duration(PeriodSeconds).Ease(Easing.Linear).Loop().Start();
}

private void Stop() { _tween.Cancel(); _spinning = false; }

protected override void OnUnmounted() => Stop();
```

**In tests, cancel every loop you start.** The manager is shared and `Reset` is internal;
a headless session resets it on dispose, but a plain unit test that starts a `Loop()` and
returns leaves it ticking through every test that follows. Hold the handle and cancel
it. A tween that stands in for a timer should count steps off the tween's own elapsed
value rather than detecting wrap-around, because a coarse headless pump can skip a
whole cycle between ticks.

`Animate.CancelAll(element)` exists but is a placeholder that does nothing; do not rely
on it.

---

## Enter and exit

`.Enter` and `.Exit` say how an element comes and how it goes:

```csharp
Card(item).Enter(Motion.Fade(0.12f)).Exit(Motion.Fade(0.12f))
```

**Exit keeps the picture, not the element.** The element is unmounted and out of the tree at once, as without an
exit. Its picture stays at its last place and fades. So while it fades:

- nothing in it can have the focus, be pressed or be found by a screen reader;
- its siblings have its space already, and it fades over them;
- it moves, scrolls and is cut with the parent it was in.

**Enter fades the picture in.** The element takes presses and the focus from its first frame.

| When | What plays |
|---|---|
| the element joins or leaves a parent that is on screen | its own `Enter` or `Exit`, and none of what is inside it |
| a component without either | that of the root its `Build` returns |
| it moves to another parent | nothing |
| the window's first content, or a new root | nothing: it just appears |
| a list's rows (`VirtualList`), a tab's page, an expander's content, a toast | nothing: these come and go by themselves. What is inside a row, page or content does play |
| an overlay opens or closes (`ShowOverlay`) | those of its content |
| a user who asked for less motion | nothing, and no picture is kept |

**Coming back.** When an element with the same key and type comes back under the same parent while its old
picture fades, the picture goes and the new element's enter starts from there. So give what comes and goes a
`Key`, as in any list. One that is removed in the middle of its enter fades out from where it was.

**What the picture shows** is what the element last was. Dispose of an image or a player when you like: a picture
that can no longer be drawn just goes.

**The framework's own popups** leave with `Motion.Fade(0.12f)`: dialogs, the command palette, popovers, menus, and
the lists of dropdowns, combo boxes and date pickers. A dialog gives the keyboard back at once. What it or a popover shows
stands still while it fades: a component in it that is to build again does so when it has gone.
`Window.CloseOverlays` and a resize of the window leave no picture.

**In tests**, `OverlayContents` is empty as soon as an overlay has closed. A capture taken in the next 0.12 seconds
still has its picture in it: pump past it, or start the session with `HeadlessOptions.ReducedMotion`.

Only fades are there. To animate a size or a place as something goes, keep it in the tree until your
tween's `OnComplete` removes it.

---

## Less motion

Some people get dizzy or ill from things that move, and ask the desktop for less: "Animation effects" off
on Windows, "Reduce animation" on GNOME, "Remove animations" on Android. HultUI follows it, also when it
changes while the app runs. An app does nothing for it.

| What | For a user who asked for less motion |
|---|---|
| a tween | goes to its end at once, with no frame between, and calls `OnComplete` |
| one with a `Delay` | waits it out first, so a timer keeps its time |
| a tween under way when the user asks | goes to its end with the next frame |
| a repeated one | goes to where its last cycle ends |
| an endless one of an element's property (`Animate.Opacity(…).Loop()`) | rests at the value it goes to |
| an endless `Animate.Value` that names no element | goes on: it may be a clock, and it has no end to go to |
| a spinner, an indeterminate progress bar, a combo box's busy ring | stands still and fades slowly down and up |
| `.Enter` and `.Exit` | the element is there, or gone, at once |
| a GIF (`SkiaAnimatedImageSource`) | stands on its first frame until the app calls `Play()`: give it a button |
| a flame graph's zoom, a diagram's camera and moves | jump, unless told otherwise with `ReducedMotion(false)` |

What follows the user's own hand is not a tween and stays: scrolling, dragging, a fling after the finger
has left. So does the text cursor's blink.

**`.Essential()` keeps a tween.** Use it where the steps are what the user is there to see, or where the
tween counts time rather than moves something:

```csharp
// A hold-to-confirm button's ring shows how long there is left.
Animate.Value(0f, 1f, v => _held = v).Duration(1.5f).OnComplete(Confirm).Essential().Start();
```

- **A timer is a delay** (see above). One written as a `Duration` with a setter that does nothing ends
  at once for these users, unless it is `.Essential()`.
- **An animation of your own**, not made with a tween, asks `Animate.ReducedMotion`. So does one that
  should show something else instead of only jumping.
- **Two tweens that start each other in `OnComplete`** to pulse keep their pace: each still completes
  when it would have. Jumping to and fro at every frame would be a flicker. `Loop().Yoyo()` is the
  better way to pulse.
- **`Application.DesktopReducedMotion`** is the same answer, for an app that offers a setting of its own.
- **In tests:** `HeadlessOptions.ReducedMotion` and `HeadlessSession.SetReducedMotion()`
  ([HEADLESS.md](HEADLESS.md)). A headless session does not ask the computer it runs on.

---

## Chaining Animations

Use `OnComplete` to sequence animations:

```csharp
Animate.Width(box, Dimension.Px(60), Dimension.Px(300))
    .Duration(0.4f)
    .OnComplete(() =>
    {
        Animate.Background(box, oldColor, newColor)
            .Duration(0.3f)
            .Start();
    })
    .Start();
```

---

## Staggered Animations

Use `Delay` to stagger multiple elements:

```csharp
for (int i = 0; i < items.Length; i++)
{
    Animate.Opacity(items[i], 0f, 1f)
        .Duration(0.4f)
        .Delay(i * 0.08f)
        .Start();
}
```

---

## Animations in Components

When animating elements created in `Build()`, remember that the tree differ patches existing elements rather than replacing them. To force a fresh element (so the animation runs on a new instance), include a changing value in the element's key:

```csharp
[Reactive] public partial int TriggerCount { get; set; }

public override Element Build()
{
    var gen = TriggerCount;
    var box = Box.New().Width(0).Height(60);
    box.Key = $"expandBox-{gen}";
    Animate.Width(box, Dimension.Px(0), Dimension.Px(300)).Duration(0.5f).Start();
    return box;
}
```

Without the key suffix, the differ patches the existing box and the animation targets a discarded element. See [Reactivity Guide -- Keys and Animations](REACTIVITY.md#keys-and-animations).

---

## Key Imports

| Namespace | What it provides |
|-----------|-----------------|
| `HultUI.Core.Animation` | `Animate`, `Easing`, `TweenBuilder<T>`, `TweenHandle` |
