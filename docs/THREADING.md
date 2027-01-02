# Threading model

**One thread owns the element tree and the reactive graph.** HultUI takes no
locks anywhere in its hot paths, and that is a deliberate consequence of this
rule rather than an oversight — see
[DECISIONS.md](DECISIONS.md). Everything below follows from it.

## The rule

Build elements, read and write `[Reactive]` properties and `Signal<T>`, mutate
element properties, and touch a `Window` — all on the UI thread. That is the
thread that constructed the `Application`, and the one its frame loop runs on.

Everything else — file I/O, HTTP, git, parsing, whatever your app does that
takes milliseconds — belongs on a background thread, and its *results* come back
to the UI thread before they touch any state.

## Getting back onto the UI thread

Two mechanisms, and most code needs neither explicitly:

**`await` already does it.** The application installs a
`SynchronizationContext` on the UI thread, so any `await` reached from UI-thread
code resumes on the UI thread, on the next frame. This is why the ordinary shape
just works:

```csharp
async Task LoadAsync()
{
    var text = await File.ReadAllTextAsync(path);   // runs off-thread
    Content = text;                                 // back on the UI thread
}
```

The exception is `ConfigureAwait(false)`, which explicitly opts out of that
resumption — correct inside library I/O, wrong immediately before touching UI
state.

**`Application.InvokeOnMainThread(action)`** queues work to run on the next
frame, for callbacks that never had a UI-thread context to return to: a
filesystem watcher, a native callback, a `Task.Run` continuation, a timer from
another library.

Both wake the loop. Between frames the application parks in the platform's wait
until the next deadline the loop owns — an animation's next step, the trailing
edge of a coalesced accessibility refresh, a throttled resize, the DevTools
inspector's refresh, a display-colour poll of a Vulkan window without
display-colour events, a Vulkan window's one purge a second after its size last
changed — or, with none, until something arrives. Posting from
another thread ends that wait through `IWindowingPlatform.Wake`, so the work runs
within a frame of being posted. Posting from the UI thread itself does not wake
anything while the loop runs that code: it is drained in the same pass.

**A pass runs posted work for at most half a display interval.** Each pass of the
loop runs what was posted in the order it was posted, before animations, layout and
drawing: at least one action, then more until the queue is empty or the pass has spent
half the display's interval on the platform's clock (8.3 ms at 60 Hz, 4.2 ms at 120 Hz).
What is left waits for the next pass, which comes right after the frame: at once when
nothing needs drawing, after what is left of the interval when something does (a post
from another thread ends that wait early; one from the UI thread does not). An action
that throws ends the pass there, and what was posted after it runs in the next one, unless the
application handles the exception ([ERRORS.md](ERRORS.md)): then the rest runs on in order.
Until plan 17's round 15 a pass ran everything, posts made while it ran included, so a
worker that posted faster than the UI thread ran its work held the thread there: no
input was handled and no frame drawn until the stream stopped (a framework user's list,
rebuilt on each change a loader posted, drew one frame of 10.6 s for a burst of 500).
Now frames keep coming and input is handled while a stream lasts: a burst of 500 such
posts, at 20 ms a rebuild, is 500 frames of 20 ms instead of one of 10 s (the PerfSuite's
`loop/500 posts …` row). The budget alone does not make the UI thread faster: a stream
that posts more work than the thread can run grows the queue, and its last change lands as
late as it would have. What lets such a stream catch up is that a pass's posted work runs
in one reactive batch ([REACTIVITY.md](REACTIVITY.md#automatic-batching-of-event-handlers)):
however many posts a pass runs, the signal writes in them cost one rebuild, so a pass empties
what came in during the last one. A change every 5 ms for 2 s into a list whose build takes
20 ms is a frame every 20 ms with one rebuild each, the last change drawn 20 ms after the
stream ends; with the budget alone it was one rebuild a frame for 8 s, and before both, one
frame of 8 s holding 400 rebuilds (the PerfSuite's `loop/a post every 5 ms …`). Work that rebuilds with
`MarkDirty()` in each post still pays a build a post: coalesce those posts
([REACTIVITY.md](REACTIVITY.md#a-background-callback-that-fires-once-per-item-posts-one-build-at-a-time)).
A host's own loop (HultUI.WinForms) gets the same: work a frame left is run by its next
tick, which is due at once when nothing needs drawing.

The loop used to park 16 ms at a time: about 60 passes a second in every idle
window (37–38 minimized), each looking again at whatever had been set aside for
later. An idle window now passes once and waits (measured in plan 17, round 3).
What that changes for an application:

- **A flag set off the UI thread is not seen until the next wake.** Hand results
  to the UI thread with `InvokeOnMainThread` or an `await`, not by writing a field
  that a `Build` or a frame reads; the loop no longer comes round to read it.
- **Something set aside for later must name when it is due.** A timer is a tween
  with a delay (`Animate.Value(0f, 1f, _ => { }).Delay(s).Duration(0f).OnComplete(…)`):
  the loop wakes once for it. A tween with a `Duration` and a setter that changes
  nothing steps every frame interval until it ends (see
  [ANIMATIONS.md](ANIMATIONS.md#when-a-tween-steps)).
- **A callback the wait itself runs on the UI thread** — a WebView2 event, an OLE
  drop, a WinRT `DispatcherQueue` item, a `WM_GETOBJECT` from a screen reader — comes
  with no event of SDL's to end the wait. What it changes wakes the loop anyway:
  every element and signal mutation, a tween started, a post-frame callback and a
  post made while the loop is parked wake it (`UIThread` sees the loop parked). A
  native callback that only sets a flag of its own must call
  `Application.InvokeOnMainThread`, which then wakes it too.

`HULTUI_FRAMELOG` (see [ENVIRONMENT.md](ENVIRONMENT.md)) prints, among the rest,
what each idle wait waited for and what woke the loop.

Rendering is paced to the display (`Window.RefreshRate`, from the platform; 60 Hz
when unknown). The swap interval is 0, because a vsync'd swap blocks the modal
resize loop, so the loop itself holds a dirty window back until one interval has
passed since the last render. Meanwhile it parks in the platform's wait for what is
left of the interval: an animating window costs two or three passes of the loop a
frame. (On Windows SDL used to cut every such wait a millisecond short and a 1 ms
wait to nothing, so the loop spun through the end of every interval: ~240 passes a
frame at 200 Hz.) Events are pumped and handled on every iteration
regardless, so a 1000 Hz mouse updates hover a thousand times a second and is
drawn at the display's rate; a posted video frame is drawn on the next interval.
The DevTools HUD shows the measured rate next to the display's, and
`FramePacingTests` (real window) holds a tween to it, with and without an event
every millisecond. An application can opt out with
`app.FramePacing = FramePacing.Unlimited`, which renders whenever anything is
dirty, as fast as the GPU returns; the DevTools continuous-redraw mode (F12
twice) does the same on its own, so the throughput figure it exists to show is
not capped. Neither touches the swap interval: this is the loop's pacing, not
the driver's vsync.

**Timer resolution (Windows).** The wait for what is left of an interval lasts a
few milliseconds, and Windows times waits in ticks of 15.6 ms unless the process
asks for finer ones (`timeBeginPeriod`): at 15.6 ms a tween would draw about 64
frames a second on any display. SDL asks for 1 ms by default, from `SDL_Init` for
the life of the process, and where nothing else asks (a laptop with no video
playing) that alone keeps the machine's clock at 1,000 interrupts a second
instead of 64 while an app sits open at rest. So the platform asks for it only
while the loop paces frames (`SdlTimerResolution`): a wait shorter than 32 ms asks
before it starts, so the first paced frame after a rest is on time, and a rest
gives it back a second after the last such wait. At rest an event or a wake ends
a wait at once whatever the resolution, but a deadline the loop owns (a caret's
blink, a tooltip's delay, an accessibility refresh) may come up to one tick late:
a tween's 250 ms delay at rest fired 9–12 ms late on average and 15 ms at most,
against under 1 ms while 1 ms was held. Frame pacing measured the same both ways
(tweens, a 1,000 Hz event storm, a drag, video; 120 and 200 Hz).
`SDL_TIMER_RESOLUTION` in the environment overrides all of it, as it does any SDL
hint. NVIDIA's Vulkan driver asks for 1 ms itself for as long as its device
lives, so a Vulkan window there keeps 1 ms anyway.

**A minimized window is not drawn.** Its frame runs up to the drawing — actions
from assistive technology, style, layout and the accessibility tree stay current
— and stops there with the paint dirt kept, so the first frame after the restore
draws what changed; the restore's own event wakes the loop. Meanwhile the loop
parks as an idle one does, and does not come round for the window at all until the
restore or until something else arrives. Before, GL drew every frame
of an animation or a video nobody could see, and a Vulkan window, whose minimized
surface on Windows has no area, retried a frame every display interval (220 to
400 passes a second at 200 Hz). So a `Window.RequestPostFrameCallback` made
while a window is minimized runs after the restore, not on the next pass, and
nothing that must keep going while minimized should be driven by frames. A
forced frame, `RunFrame(forceRender: true)`, still draws. The minimized state is
SDL's, which the real-window test checks on Windows only.

**A hidden window is treated the same** ([`Window.Hide`](MULTI-WINDOW.md#hiding-a-window)):
`Show` brings the frame that draws what changed, and reveals the window after it. A
forced frame draws and does not reveal it.

A video in a minimized window keeps playing, because the window still serves its GPU
image sources without drawing them (`IGpuImageSource.ServiceUndrawn`): on each pass
it is dirty, it takes the frame mpv has waiting (`MPV_RENDER_PARAM_SKIP_RENDERING`)
and lets a new player set up as a draw would. Without that, mpv, whose render thread
is the UI thread, waited 200 ms for every frame and dropped it, and a player opened
while minimized never loaded: in Reel the next file in a folder stayed silent until
the window was restored.

```csharp
watcher.Changed += (_, e) => Application.InvokeOnMainThread(() => Files = Reload());
```

One thread must not post: a thread the UI thread waits for during a frame. On
Windows a frame can render inside SDL's event watcher (that is how the window
repaints during a live resize, and `Maximize`/`Restore` resize synchronously,
so the watcher fires under whoever called them; such a frame sets aside the batch
of the posted action or handler that made the call, so it shows what that wrote
and what `Resized` handlers write, [REACTIVITY.md](REACTIVITY.md#automatic-batching-of-event-handlers)).
SDL holds its watcher lock for
the duration, and `Wake` is an `SDL_PushEvent`, which waits for that lock. If the
frame then waits for a thread that is inside `InvokeOnMainThread`, both wait
forever. A native decoder whose render call waits for its own callback thread is
the known case (`HultUI.Media` hops such requests through the thread pool); a
plain producer that only publishes and posts is fine, because nothing in a frame
waits for it.

Inside Win32's modal size/move loop (a window dragged by its edge or its title
bar, or held still mid-drag) a post waits for the loop to end. So a GPU source's
repaint request (`MediaPlayer`'s, `WebViewController`'s) is also answered from
inside the loop: the request posts the window a message, a `PostMessage`, which
never waits and so is safe from the decoder's own thread; the loop dispatches it
and the window draws. A 120 fps clip shows its 120 frames a second while its
window is moved or a drag is held, on GL and Vulkan (before: about 64, SDL's
live-resize timer, and mpv dropped half). Not within 20 ms of a new size, whose
own frame took the newest picture. A GPU source of your own that only posts (an
`IGpuImageSource` that never asks) is still drawn there for its waiting post, at
the timer's rate, about 64 frames a second: the window leaves posted work undrawn
only while a source has asked for a frame in the last 100 ms. Until round 5 of
plan 17 such a source froze for the whole move or held drag. With no such source
on screen, a waiting post (an `await` continuation, the web view's placement) is
drawn once, at the first event after it was posted: it changes nothing by waiting,
and SDL's timer drew the same picture again for it 64 times a second (round 9).

Any wait on the UI thread inside a frame (`Parallel.For`, `Task.Wait`, a contended
`lock`) can pump messages on Windows, and during a live resize those raise the
watcher's resize events. A window never draws a frame inside one of its own:
`Window.RenderFrame` returns at once while it runs, and the live-resize frame
asked for from inside it is left for the drag's next event (the resize stays
pending). Nor is its surface resized under it: the new size is only noted, and
read once the frame is over. And a frame that throws is only one bad frame: the next one starts from
the canvas's base save count, so a clip or layer the throw left pushed does not
hold every later frame inside it.

The converse holds too: a frame must not wait for a thread that is waiting for
that frame. mpv's core waits, for up to 200 ms after every load and seek, for the
UI thread to draw the first frame. So the mpv backend never makes a synchronous
libmpv call on the UI thread, and it takes a frame it cannot size yet rather than
leaving it. Each of those used to wait out mpv's timeout. mpv's render API states
the rule under "Threading" in `render.h`.

## What happens when you get it wrong

Nothing visible, at first — which is the problem. A background write to a
signal does not throw; it corrupts the reactive graph or the dirty-flag walk,
and the symptom appears frames later somewhere unrelated.

`HultUI.Core.Threading.UIThread` turns that class of bug into an immediate
exception that names the operation and both threads:

```
Signal<T>.Value was called from a thread-pool thread (managed thread 12);
HultUI owns the element tree and the reactive graph on the UI thread (managed
thread 1) and takes no locks, so this would corrupt state silently rather than
fail here. Marshal the mutation back with Application.InvokeOnMainThread(...),
or drop the ConfigureAwait(false) so the continuation resumes on the UI thread.
```

The guard is **on in Debug builds and off in Release**. It costs one static
bool read when off, and ~0.65 ns when on — below the framework benchmark's noise
floor, so `UIThread.Enforce = true` in a Release diagnostic build is a supported
way to chase a production-only report.

It is also *inert until an application binds a thread*: `UIThread.Bind()` is
called by `Application`'s constructor and `Unbind()` on disposal. Pure layout or
reactivity unit tests that never start an application are never checked, because
there is no UI thread for them to violate.

## The app lifecycle

On a phone the app leaves the screen and comes back. Home, the app switcher and the screen
lock all send it to the background, and the system may end it there without another word.
`Application` says so with `LifecycleState` and four events, all raised on the UI thread, at
the moment the platform reports them (the design: `docs/design/APP-LIFECYCLE.md`):

| Event | When | Do |
|---|---|---|
| `EnteringBackground` | The app is leaving the screen. `LifecycleState` already reads `Background`. | Save state, quickly. It is the last moment the app can count on. |
| `EnteredForeground` | The app is back, before its first frame. | Refresh what may be stale. |
| `LowMemory` | The system wants memory back. HultUI has already emptied its text caches (and, on screen, Skia's GPU caches); a full, compacting collection follows the handlers. On Android it comes on most trips to the background. | Drop what can be loaded again. |
| `Terminating` | The system is ending the app, where it says so. Best effort. | Nothing to rely on: save in `EnteringBackground`. |

While the app is in the background **nothing is drawn**, but **the UI thread keeps running**.
Posted work, timers, `await` continuations and network replies run as usual and may change
the tree; the frame waits for the return. A running tween steps only when something else wakes
the loop, and lands where it would have. On the return every window is drawn twice, because
Android does not show the first frame drawn into its new surface. A playing `MediaPlayer`
pauses as the app leaves, and stays paused on the return.

On Windows and Linux none of this happens: `LifecycleState` is always `Foreground`, and the
events are never raised. A minimized desktop window is not the background; it is
`Window.Deactivated` and the window's minimized state, and the app keeps running and playing.

## When the graphics driver restarts

Windows restarts a graphics driver that stopped answering, an update replaces it while apps run, and a
GPU that hung is reset. Everything an app had on the GPU is gone then: its textures, its swapchain, the
OpenGL context or the Vulkan device itself. **A HultUI window notices, makes new graphics and draws itself
again**, with OpenGL and with Vulkan, in an SDL window and in a WinForms control. The element tree, its state,
the focus and what was typed are not on the GPU, so nothing of them is lost, and the app is not told: there is
nothing for it to do. A line on stderr says that it happened.

While the driver is away there is nothing to draw on. The window keeps its last picture, or is black, as
the system leaves it; input, timers and posted work go on. The window tries again after 0.1 s, then ever less often, up to
every 5 s, until the driver is back. A window whose graphics are lost again within 5 s of coming back
waits the same way, so a GPU that fails at every frame is not asked sixty times a second. The renderer stays the
one the window started with.

What the framework brings back by itself:

| What | How |
|---|---|
| Everything drawn by elements: boxes, text, icons, images, charts | Drawn again. Images are uploaded again from the copy in memory. |
| A video (`MediaPlayer` with mpv) | Goes on where it was. A paused one shows the frame it stood at, an ended one its last. The sound plays on meanwhile. |
| A web page (WebView2 and CEF) | The page itself lives in the engine's own process and is not loaded again: its picture is fetched again. |

**If your app draws GPU content of its own**, it has to make that again, because only the app knows how:

- **An `IGpuFrameRenderer`** (behind a `GpuFrameSink`) gets `ReleaseGL`, and then `PrepareGL` in the new context with
  another `getProcAddress`, and is asked to `Render`. Forget every GL name and every entry point in `ReleaseGL`, and draw the current frame again at the next
  `Render` even if nothing new has come: the target is new and empty.
- **An `IGpuImageSource`** gets `GraphicsLost(surface)`, with the lost context still current. Forget what was made there, and make it again
  in the next `TryRenderFrame`. One that is out of the window's tree at that moment is not told. It sees that it is given another surface than the
  one it made its objects on, and then forgets them without deleting them: the same numbers may be someone else's textures in the new context.

```csharp
public bool TryRenderFrame(IExternalGLSurface surface, out GpuFrame frame)
{
    if (!ReferenceEquals(surface, _madeOn)) { _texture = 0; _madeOn = surface; }
    if (_texture == 0) surface.RunExternalGL(() => _texture = MakeTexture(surface.GetProcAddress));
    frame = new GpuFrame(_texture, Width, Height, BottomLeftOrigin: false);
    return true;
}

public void GraphicsLost(IExternalGLSurface surface) => _texture = 0;
```

Anything made on a device of the app's own (Direct3D, CUDA, a second OpenGL context) is the app's to check: a restart takes those too.

**To try it**, call `Window.SimulateGraphicsLoss()`, or start the app with `HULTUI_INPUT_SCRIPT=lose-graphics@3000`,
which loses them after 3 s without a change to the app. The window then goes through the same steps, and everything it made
on the GPU is really gone. It works in a `HeadlessSession` too, where a source of your own is told as in a real
window.

What it cannot do:

- OpenGL tells an app about a restart only if its driver has `GL_ARB_robustness` or the GLES extension, and the context asked for it. HultUI asks. With a driver that has neither the
  window stays black, or the driver ends the process, as before. `HULTUI_GL_RESET_NOTIFICATION=0` stops it asking. A window that draws
  asks at most four times a second, and once when it comes to rest, since an answer takes NVIDIA's driver up to 0.2 ms of the UI thread.
- After an *update* of an OpenGL driver on Windows, a running process may keep the old driver's library and get no new context until the app is
  started again. The window keeps trying. An update has not been tried, with either renderer.
- Inside Godot the drawing is done by Godot, which decides what happens.

## Hosting the tree yourself

A custom pump that owns the element tree without an `Application` should call
`UIThread.Bind()` on its own thread before building any UI, and `Unbind()` when
it tears down — otherwise the guard stays inert and cross-thread mutations go
back to being silent.

## Testing

`HeadlessSession` runs the whole framework on the calling thread with a virtual
clock, so tests are single-threaded by construction and deterministic. Work that
would normally hop to the thread pool is queued and drained by `PumpFrame`
instead, which is what makes async loading testable at all — see
[HEADLESS.md](HEADLESS.md).
