# HultUI in game engines: Godot first, then Unity

**Status (2026-12-27): approved, and phase 1 is done: go.** The prototype and its report are in
[`spikes/GodotHello`](../../spikes/GodotHello/README.md). Phase 2 is built, steps 2.1 to 2.6: the package
`HultUI.Godot`, its guide ([GODOT.md](../GODOT.md)), a sample game and a CI job. **It goes out with the next preview,
0.1.0-preview.3,** and says that no AMD card has been tested (§9, 9). Intel's UHD Graphics 770 passed on 2026-12-27.
Phase 3, screen readers, is built too, and heard
with NVDA, Narrator and Orca (§4.6). So is phase 4: drawing with Vulkan (step 4.2), panels in the 3D world (step 4.3), and
drawing with OpenGL (steps 4.4 and 4.5).
Every decision in §9 is made.
Checked against 72097074, which was `origin/main` on 2026-12-26.

Goal: show HultUI's menus, HUDs and tools inside a game, drawn into the game's own picture and fed by its
input, without changing how HultUI's own apps work.

## 0. Summary

- **Hosting HultUI this way needs no framework changes.** A throwaway host drove `Application.RunFrame`
  with its own platform classes and no SDL window. See-through background, input and shutdown all worked
  (§1).
- **Godot first.** Godot 4.8 runs C# on .NET 10 or later, and its C# API offers everything the adapter
  needs. Unity can only follow from Unity 7, which is in beta (§6).
- **Start with a texture drawn on the CPU.** It suits every Godot renderer and needs no native code, and a
  frame where nothing changed costs nothing. At 1080p a scrolling list takes 2.2 ms a frame. At 4K it takes
  about 10 ms, so 4K needs drawing on the GPU (§4.7). The package does that with Direct3D 12 and Vulkan
  (0.2 to 0.3 ms a frame) and with OpenGL (0.3 to 0.5 ms).
- **HultUI itself gets two small public additions:** "is there UI at this point" and "was this input
  used" (§3). Everything else is a new package, `HultUI.Godot`.
- **Screen readers need an adapter of their own (phase 3).** It is built: readers get HultUI's controls through
  Godot's own support for them (§4.6).
- **The prototype works** in the editor and as an exported game, on Windows in all three renderers and on Linux in
  two (Mobile was not tried there).
- **Existing apps:** no change in behaviour. The cost is one more package to build, test and support (§5).

## 1. What was checked

These checks came before the prototype. They ran on a copy of `origin/main`, on an i7-14700K with Windows 11,
without Godot.

| Check | Result |
|---|---|
| Core, Text, Skia, SDL3, Windows accessibility, HultUI and WinForms built for `net10.0` | 0 errors, no source edits. The test suites were not run on it |
| `HultUI.Core` built for `netstandard2.1` (Unity 6) | Fails: `DateOnly`, `ImmutableArray`, `TimeProvider`, `Lock`, `InlineArray` and others are missing |
| A minimal host (its own `IWindowingPlatform` and `IPlatformWindow`, `SkiaRasterRenderSurface`) on .NET 10.0.16 | Draws, takes a click, and can be disposed and started again. The native SDL3 library was never loaded |
| `Theme.Background = Color.Transparent` | Empty pixels have alpha 0, a panel at alpha 200 keeps 200, colours are premultiplied |
| A frame where nothing changed | 0.0002 ms, 0 bytes allocated |
| The Godot calls in §4 | Present in the C# API documentation of Godot 4.7.1, installed on this machine |

**Drawing the whole surface on the CPU,** median of 100 forced repaints. "Panel" is one 600 × 900 panel
with 30 lines of text. "Busy" is panels side by side over the whole screen, each with a shadow (three at
1080p, six at 4K).

| Size | Panel, BGRA | Busy, BGRA | Panel, RGBA | Busy, RGBA |
|---|---|---|---|---|
| 1920 × 1080 | 0.26 ms | 0.48 ms | 0.63 ms | 1.47 ms |
| 3840 × 2160 | 1.85 ms | 2.38 ms | 2.09 ms | 4.28 ms |

**The prototype replaces these numbers for 4K.** The panels above keep their size in pixels, so at 4K they cover
less of the screen. A game's are enlarged with it, and drawing then takes 6 to 8 ms.

## 2. What HultUI already has

`HultUI.WinForms` is the model: HultUI inside a window somebody else owns, driven by somebody else's loop
(`docs/design/WINFORMS-INTEROP.md`).

- **The loop.** `Application.RunFrame(delta)` handles input, animation and drawing once and returns whether
  anything was drawn. Its documentation already names a game loop as a use.
- **The window.** `IWindowingPlatform`, `IPlatformWindow` and `IRenderSurface` are public.
- **Several panels.** One `Application` per process, with one HultUI `Window` for each control.
- **`await`.** `RunFrame` installs no synchronization context, so code after an `await` resumes through the
  engine's own.
- **Gamepad focus.** `Window.ArrowKeysMoveFocus` moves the focus by direction, built for the Android TV
  remote (`docs/design/DPAD-FOCUS.md`).
- **Vulkan on a foreign device.** `SkiaVulkanRenderSurface` takes its device and images from the public
  `IVulkanSurfaceHost`.

## 3. What HultUI has to add

**Both are built:** `Window.HasUiAt` and `Window.SendInput`. The design note is
[`docs/design/HOST-INPUT.md`](../design/HOST-INPUT.md), approved on 2026-12-26. This section is the reasoning from before it.
Where they differ, the note is right: it does not count text or a border on its own as UI.

### 3.1 Is there UI at this point?

A click on empty screen belongs to the game, and a click on a panel to HultUI. `HitTester.HitTest` is
public but leaves out popups and dialogs. The method that includes them, `Window.ElementAt`, is internal.

**The prototype reads the picture instead:** a pixel HultUI drew at more than 96 of 255 is UI. That handles popups
and dialogs, but misses a button with no background, and is not possible once the picture is on the GPU.

**Making `ElementAt` public is not enough.** An element is hit anywhere in its box, so a root that fills
the screen would take every click. The note has to settle a rule. Proposed: a point is UI when the element
there, or one it is in, takes the pointer or draws a background, a border, text or a picture there. An open
modal dialog takes every point. `IsHitTestVisible = false` still opts an element out.

### 3.2 Was this input used?

Sending an `InputEvent` returns nothing today. The game must know whether Escape closed a HultUI menu or
should open the pause menu. `Window` already works this out for the arrow keys, from
`ElementEvent.Handled` and `StopPropagation`. Proposed: a public method on `Window` that takes an
`InputEvent` and returns whether it was used. Typing in a text field always counts as used.
From outside, the prototype sees everything but a key that scrolls, which `Window` handles after the last handler.

`HultUI.WinForms` has the same gap: its control cannot tell the form whether Escape was used
(`HandlesEscape`). It can use the same answer later, in a change of its own.

## 4. The Godot adapter

### 4.1 Package

- **`src/HultUI.Godot`,** with one public control, `HultUIControl : Control`, and a root factory, as in
  WinForms. It references `HultUI` and the `GodotSharp` package (MIT licence).
- **Godot 4.8 or later.** Version 4.7 is built on .NET 8.
- **.NET 11 at first.** The game's project targets `net11.0`, which works in the editor and exported. It must be
  written out: the editor changes a value it cannot read to `net10.0`. A `net10.0` build of HultUI waits for
  Unity (§9, 1).
- **A class derived from the control may override anything** without calling the base: `_Ready`, `_Input`,
  `_Notification` and the rest. Games attach their own class to a scene, and a forgotten base call would be a dead
  menu. So the control listens to its own signals, and a hidden child node hears what comes without one.
- **A naming trap.** Inside the namespace `HultUI.Godot`, the name `Godot` means that namespace and not the
  engine. The package's own code writes `global::Godot`.
- **A game names this one package.** It passes on what is inside HultUI's, the `[Reactive]` generator and the analyzers,
  which a package keeps to itself by default.

### 4.2 Frame

- One hidden node calls `RunFrame` once in each `_Process`, for every control in the game. It runs last, so what
  the game changed shows in the same frame, and it runs while the game is paused.
- Animations go by real time and not by Godot's: with `Engine.TimeScale` at 0 a pause menu still moves.
- Everything runs on Godot's main thread, the only thread that may touch a HultUI tree.
- A window that was drawn hands its pixels to its texture. One that was not costs no copy and no upload.
- The last control to leave the scene tree does not end the application. It ends with the game, so
  changing scene does not build it again. HultUI's `Application.Quit` ends the game.
- A control taken out of the scene keeps its tree and what was typed in it. Freeing the control lets go of them.
- A control nobody can see is hidden to HultUI too, and draws nothing.

### 4.3 Picture

- **Channel order.** Skia draws fastest in BGRA; RGBA cost 1.1 to 3 times as much (§1). Godot's `Image` has
  only RGBA. So the adapter uploads BGRA bytes labelled as RGBA, and a small canvas shader swaps red and
  blue. That shader also blends premultiplied colours.
- **Tiles.** Sending the whole picture costs more than drawing it: 2.5 ms at 1080p, 8.5 ms at 4K. So it is cut into
  tiles of 256 × 256, each a layer of one `Texture2DArray`, and only a tile that changed is sent: 0.9 and 3.5 ms
  for a scrolling list. This works in all three renderers. Over 256 tiles, at 8K, they are 512 pixels wide.
- **Measured in the package** (step 2.3, i7-14700K, Vulkan, the prototype's page, what a changed frame costs the game's
  thread in all):

  | Size | One line of text | A list scrolls | Everything |
  |---|---|---|---|
  | 1920 × 1080 | 1.6 ms | 1.6 ms | 2.3 ms |
  | 3840 × 2160 | 6.1 ms | 6.8 ms | 10.0 ms |

  With other programs busy it is up to 2.1 and 2.9 ms at 1080p, and 10 and 14 ms at 4K. A frame without a change costs
  nothing. **A small change costs almost as much as a large one,** because HultUI draws the whole picture again for
  either. So a hovered button should cost about 6 ms at 4K too. With Direct3D 12 and Vulkan, drawing on
  the card takes that away (§4.7).
- **On the pixel.** Godot draws a control on a whole unit of its parent, and reports the place it was put at instead
  (`gui/common/snap_controls_to_pixels`). The adapter works out the drawn place itself, or text would be a pixel off
  between two units.
- **Its own canvas item,** under the control's: the control's material, `_Draw` and children are free for the game.
- **An old texture goes at once.** A C# `Variant` with a texture in it holds that until the garbage collector runs. The
  shader's parameters are set with one, so every size a control had stayed on the card for a while. In about one run in
  seven on Linux, Godot found a texture as it quit that was never freed (found and fixed in step 4.2).
  `Modulate` and `SelfModulate` fade and tint it. What the game draws in `_Draw` is behind the UI, its children in front.
- **The background** is the game unless `TransparentBackground` is off. `Window` has an internal switch for it
  (`IsSeeThrough`), so every theme works as it is.
- **Sharp text.** The texture has the size the control covers in the picture Godot draws, after the stretch
  transform and any camera or parent scale. `DisplayScale` follows from the same number.
- **Colour.** Every pixel matches HultUI's own software drawing. With `rendering/viewport/hdr_2d` on, Forward+ and
  Mobile blend in linear light, so see-through panels look more see-through than in a HultUI window, as Godot's own
  controls do. `docs/GODOT.md` has to say so.

### 4.4 Input

| Godot | HultUI | Note |
|---|---|---|
| `_HasPoint` | §3.1 | Where there is no UI, the control does not claim the mouse |
| `_GuiInput`, mouse and wheel | `MouseButtonInput`, `MouseMoveInput`, `MouseWheelInput` | HultUI's left button is 0, Godot's is 1 |
| `_GuiInput`, touch | `TouchInput` | |
| `InputEventKey` | `KeyInput`, `TextInputInput` | HultUI names keys by position: `PhysicalKeycode`. Text comes from `Unicode` |
| `AcceptEvent` | §3.2 | Called only when HultUI used the event |
| `InputEventPanGesture` | `MouseWheelInput` | Two fingers on a touchpad, on Wayland and macOS |
| Gamepad | `KeyInput` | By the project's `ui_` actions: D-pad and left stick are arrows, A is Enter, B is Escape. See below |
| `NotificationOsImeUpdate`, `ImeGetText` | `TextEditingInput` | The control sets `WindowSetImeActive` and `WindowSetImePosition` |

**Emulated input is skipped.** Godot repeats a touch as a mouse, and a mouse as a touch where a project asks for it.
HultUI takes both kinds itself, so it would act twice.

**A press in the game takes the keys back** from a HultUI field, as a click beside a chat field should. Godot itself
leaves the focus where it was. A game that polls `Input.IsActionPressed` sees every key all the same, before any control
does: `HultUIApplicationHost.IsTyping` says when to leave them.

**The gamepad goes by Godot's own actions,** `ui_up` to `ui_menu`, as Godot's controls do. A project that confirms with
another button, or pages with a shoulder button, has HultUI follow. A new project has the D-pad and the left stick for
the arrows, but **no button for `ui_accept` and `ui_cancel`**. While it has none, A and B are those two for HultUI; Godot's
own buttons then hear neither.
- **One push of the stick is one step.** It counts from the action's dead zone, and ends a little below it, or a stick that
  trembles there would step twice. A push that crossed into the control goes no further. The game sees the stick come
  back to rest, and not what a menu used.
- **Held down,** an arrow or a paging button repeats after half a second, 20 times a second, by real time. Godot repeats only
  a keyboard's keys.
- **`ArrowKeysMoveFocus` is on only while the gamepad is used** and the control has Godot's focus. Otherwise HultUI keeps
  something focused, against the control that has it, and draws in every frame. The first key, click or touch ends it.
- **A text field** the gamepad reaches waits for A, or for the first key typed.
- **The game says where the player begins:** it calls `GrabFocus()` as it shows a menu, as for a menu of Godot's.
- **The keyboard's arrows do not walk a HultUI menu;** Tab does, as in every HultUI app. Godot's own menus do take the arrows,
  so a player may expect it. Not decided: whether a game should be able to turn that on.
- **Not checked:** a real gamepad. The tests hand Godot the events one would send.

**Focus across the edge.** Tab, or an arrow HultUI did not use, moves on to Godot's next control, and
Godot's focus enters HultUI from the side it came from. By Tab that is the first or the last element. By an arrow, of the
keyboard or the gamepad, it is the one nearest to the control the focus was on. On the way out Godot chooses, by the whole
control's rectangle: one that covers the screen has nothing beside it, unless the game sets `FocusNeighborRight` and
its like. `Window.MoveFocus` and `FocusEdge` do this for
WinForms today, and in the prototype. The control also compares the two focuses in every frame: a dialog that finishes
closing gives HultUI's focus back to its button, wherever Godot's is by then.

### 4.5 Services

- **Clipboard:** text both ways. Godot can read a picture but not write one, and has no HTML or files.
- **File dialogs:** `DisplayServer.FileDialogShow`, the system's own.
- **Pointer shape:** the control's `MouseDefaultCursorShape`. `_GetCursorShape` is asked only when the mouse moves.
  Godot has no shape for "none": the pointer is hidden through `Input.MouseMode`, unless the game has set that itself.
- **Popups:** they stay inside their control and are cut off at its edge, as in WinForms. A game should use
  one full-screen control for its menus and HUD, not many small ones.
- **Not offered:** tray icon, custom title bar, window placement. The game owns its window.
- **Not there yet:** the desktop's reduced motion, contrast and text size, files dropped on the window, pointer
  pictures of the app's own, and the on-screen keyboard. The inspector, a window of its own, is refused with a message.
- **Not checked:** video (`HultUI.Media`) and web views (`HultUI.WebView`).

### 4.6 Screen readers

- **HultUI's Windows bridge stays off here.** It answers for a window by hooking its messages, and Godot has its own
  screen reader support for that same window, through AccessKit. The adapter's window does not implement
  `IWin32WindowHandle`, so HultUI does not pick that bridge.
- **Godot carries the tree.** `AccessibilityServer.CreateSubElement` makes elements that are not nodes, with role, name, value,
  bounds, focus and actions. HultUI's lie under the control's own.
- **`GodotAccessibilityBridge` is fed by the tree every bridge gets.** As a frame changes something it works out what each
  element has to say (`GodotNodeMapper`, plain values, so plain tests cover it). In Godot's
  `NotificationAccessibilityUpdate` it tells only what differs from last time. Actions go back through HultUI's action router.
- **The engine ends the game over a tree that is wrong:** a child named twice, one never told, the focus on an element that is not
  there. The fake Godot of the tests refuses the same, and a random test drives the bridge against it.
- **Announcements have no call of their own.** One is a line in the tree that is there for 5 s, marked as one whose changes are
  read. One made as the focus moves waits for the next update, or the focus would cut it off.
- **Long content is told in part.** Of a list that serves its items, those in view, one each way and the current one. Of a long
  text, the 100 lines around the caret and as many each way.
- **What Godot has no word for:** a password field, a table with columns, a field's "invalid", and a combo box that is no text
  field. They are a text field, a list, the error's text alone, and a button with "combo box" as its role's words.
- **Linux gets less, and in another way** (`IGodotElements.ThroughAtSpi`). What AccessKit hands on to AT-SPI there:

  | AccessKit | So the bridge |
  |---|---|
  | An element with a role in words of its own has the role "extended", which Orca says nothing for | gives none such words |
  | Only a number and a text have a value | puts a dropdown's value in its name, as Godot's own dropdown does |
  | Nothing says what is open | puts "Expanded" or "Collapsed" in the description |
  | A list has the number of the set it is in, and Orca counts the list by that | puts each list in an element with the list's number |
  | A field's change is the letters that are new: "1" for a time from 30 minutes to 31 | says the new value of a time field too. On Windows that is a spin button, as in HultUI's own bridge |

- **Tab goes round** where the control is the only one that takes the focus: Godot leaves it where it is. Found with Orca.
- **NVDA gives up on a window that starts slowly,** Godot's own controls too ([godotengine/godot#125827](https://github.com/godotengine/godot/issues/125827)):
  it says the title and no more until the player goes to another window and back. The VM, which has no graphics card, starts every game slowly,
  so each check there begins with that. Nothing in HultUI can mend it.
- **Godot tells readers only when it finds one** (`--accessibility auto`). On Windows it looks for Narrator and for the system's flag,
  which NVDA sets. The bridge asks once a second, and has no other cost without a reader.
- **Speed with a reader** (Direct3D 12, about 2,250 elements): the first frame takes 45 ms, once. After it, a changed line of text
  costs 0.03 ms more, a key in a text of 2,000 lines 0.1 ms, and a button that comes or goes 0.5 ms.

### 4.7 GPU drawing, for 4K

**When.** The rule was a real screen that spends more than 2 ms of a frame on drawing and upload, an eighth of a
frame at 60 Hz. With tiles, a scrolling list is at that limit at 1080p (2.2 ms) and far over it at 4K (10 to 13 ms,
whether a list or everything changes). A menu that stands still costs nothing at any size.

| Renderer | Route | State |
|---|---|---|
| Forward+ or Mobile on Direct3D 12 | Skia paints on Godot's device and queue into a texture of ours, and Godot copies it into its own | **Built (step 2.4):** `SkiaDirect3DContext` and `SkiaCardRenderSurface` in `HultUI.Rendering.Skia`, `GodotCard` in the package |
| Forward+ or Mobile on Vulkan | The same, with one copy more: Skia paints into a texture Godot never sees | **Built (step 4.2):** `SkiaVulkanContext`, with the same surface and the same class in the package |
| Compatibility (OpenGL) | Skia paints in an OpenGL context of our own into a texture that Godot shows as it is, with no copy | **Built (step 4.5):** `SkiaOpenGLContext`, with the same surface and the same class in the package |

**Measured in the package** (step 2.4, i7-14700K, RTX 4080, the page of §4.3, what a changed frame costs the game's thread
in all, both ways on the same day):

| Size | On the card | In memory: one line of text | In memory: a list scrolls | In memory: everything |
|---|---|---|---|---|
| 1920 × 1080 | 0.2 to 0.3 ms | 1.6 ms | 1.7 ms | 2.6 ms |
| 3840 × 2160 | 0.2 to 0.3 ms | 6.2 ms | 7.0 ms | 11.0 ms |

On the card it is the same whatever changes. By the prototype's measurement the card itself needs 0.3 ms to paint at 4K
and under 0.1 ms to copy.

**With Vulkan it costs the same** (step 4.2, the same computer): 0.2 ms at both sizes, whatever changes.

**On graphics built into the processor** (2026-12-27, the same computer's Intel UHD Graphics 770, driver 32.0.101.7088, for the
whole frame at no fixed rate, so with the card's own time):

| Size | Direct3D 12, on the card | Direct3D 12, in memory | Vulkan, in memory |
|---|---|---|---|
| 1920 × 1080 | 0.7 to 0.9 ms | 2.0 to 3.5 ms | 3.6 to 5.3 ms |
| 3840 × 2160 | 2.8 to 4.1 ms | 7.0 to 15 ms | 6.7 to 15 ms |

- **Every test passes there,** with Direct3D 12 and Vulkan, and nothing in HultUI's drawing had to change. The shaders take
  2 to 2.5 s, with one frame of 14 to 17 ms meanwhile.
- **With Vulkan a game's HultUI stays in memory on it:** the card has a single queue. The tests drew on the card all the same
  (`shared=yes`), where nothing loads beside them. It would take 2.2 ms at 1080p and 9 at 4K, so 4K loses little.
- **Godot itself breaks one rule there** with Direct3D 12 (1334, by Windows' debug layer), also where HultUI draws in memory: it
  loads textures on a queue that only copies, and they are not in the state for that. The tests leave that one message out.

- **The copy has to stay in Godot 4.8.** Skia loses the device when it paints into a texture Godot made, and Godot's
  debug builds refuse to show one Godot did not make.
- **Memory is the fallback, and the start.** A control is drawn in memory until the shaders are made, and again when the
  card gives no texture or an error, with one warning in Godot's output. It changes over between two frames, and keeps
  what the player typed. With Direct3D 12 and Vulkan the same goes for a game whose project gives Godot a render thread of
  its own: Godot allows calls to its `RenderingDevice` on that thread only.
- **A switch for the game:** `HultUIApplicationHost.UseGraphicsCard`, on unless set, at any time. It is for a player whose
  card shows something wrong.
- **The shaders are made while the game loads,** by a thread of low priority that paints a page nobody sees: 212 of them.
  It takes about 2 seconds, and 6 the first time on a computer. The game keeps its pace meanwhile, but for one frame of
  14 ms. The first dialog then takes 13 ms, where the prototype took 27. In memory it takes 17: what is left is .NET running
  that code for the first time. Drawn after it, the pages of all 4,776 headless tests need at most 7 shaders more.
- **Three faults of Skia's (m158) are worked around,** each one that Windows' debug layer calls an error: stencil buffers
  that do not fit their target, textures it draws into without clearing them first, and small versions of a picture that it
  makes with a texture whose state it has lost track of. One message is left (1315), about an address Skia asks for and does
  not use.
- **Still pictures** go to the card once for the game, with their smaller versions, and leave it ten seconds after the last
  frame that shows them.
- **A lost device** ends HultUI's drawing there with the warning, and the game goes on. Godot 4.8 itself shows nothing after
  that, with HultUI on the card or not.

**What Vulkan asks for beyond that,** read in Godot 4.8's source and checked with Khronos' validation layer:

- **A second texture between the two.** All who use a Vulkan image have to agree on its layout. SkiaSharp neither says in
  which one Skia left an image nor takes a wish, and Godot begins with "nothing in it yet" for an image that is new to it.
  So Skia paints into one image, HultUI copies that to another, and Godot copies that one into its own. The copy takes the
  card 0.04 ms at 4K, and 35 MB for a full screen.
- **The second one lies in memory row by row.** What Godot begins with may lose a picture that the card keeps compressed,
  and it compresses none of those. HultUI hands the first picture over once more in the next frame, and from then on
  nothing depends on it.
- **One thread at a time in the queue.** Vulkan leaves that to its users, and Godot's own lock is out of reach. So Godot's
  main thread submits everything. While another makes the shaders, the main one submits for it, once in a frame and fewer
  than 40 times in all.
- **Not on a card with a single queue.** There Godot loads on the queue it draws with, from whichever thread loads. HultUI
  finds out by Godot's own rule for picking one, and stays in memory. Intel's UHD Graphics 770 is like that, and Mesa's
  software card.
- **On a lost card** Godot 4.8 ends the game, with HultUI or without.

**Direct3D 12 first.** New Godot projects have used it on Windows since 4.6, by Godot's own documentation. Older
projects keep Vulkan, and Linux uses it.

**OpenGL last, after Vulkan.** Projects that choose Compatibility use it, and by default so do games on a computer with
neither Vulkan nor Direct3D 12. Drawing on the CPU stays as the fallback.

**The prototype's answer for OpenGL is go** (step 4.4, 2026-12-27, [report](../../spikes/GodotHello/README.md#drawing-on-the-graphics-card-opengl)):

- **A changed frame costs 0.4 ms** at 1080p and at 4K, against 2.1 to 2.6 ms and 8.7 to 12 ms in memory (RTX 4080).
- **A context of our own, not Godot's.** Skia and Godot would change the same settings in one. Two contexts keep them apart
  and share the texture. The change to ours and back takes 0.11 ms of the 0.4. Painting in Godot's own context saves that,
  but it has to read and put back more than 100 settings, and it leaves the shaders to be made in the game's own frames.
- **Godot's own drawing does not change by one bit** in 24 frames that use textures, meshes, shaders, lights and blending
  while HultUI paints.
- **It works where Godot has a render thread of its own,** which the two other ways leave to memory. Godot 4.8 itself can
  crash in that arrangement, by a fault of its own that the report describes. Godot calls it experimental.
- **In memory stay** ANGLE, which Godot takes for some older cards, and macOS.
- **Not known:** what the change of contexts costs with AMD's and Intel's drivers, and Wayland. Intel's OpenGL is not
  tested: with the screens on an NVIDIA card beside it, Windows gave both Skia's tests and Godot that one's.

**In the package** (step 4.5) it is as the prototype had it, on Windows (WGL) and Linux (GLX and EGL, and OpenGL ES there).
A changed frame costs the game's thread 0.3 to 0.5 ms at both sizes, and 0.2 to 0.3 where Godot has a render thread. The shaders
take 0.2 to 1.1 s. The game keeps its pace meanwhile, but for one frame of 30 ms in one of five starts. What building it
showed:

- **Skia has a turn.** `SkiaCardRenderSurface.BeginFrame()` begins it and `Present()` ends it. Everything else that calls Skia
  takes one for itself, also when a surface or a picture goes. After a frame that threw, `HandBack()` ends it.
- **With a render thread, two textures in turn.** HultUI paints one while Godot shows the other, and takes the other only when
  Godot's thread has come to the frame that let go of it. Otherwise it paints the first again. Neither thread waits.
- **A game may load a picture inside a canvas's drawing.** Godot then works in our context, and Skia does not know what that
  changed: a picture vanished, or a whole frame. So Skia forgets what it believes before it hands a frame to the card. The
  change also met a fault of Mesa's software driver with GLX, which ends the program when it shows a surface that has no
  window. Ours is told that nothing is drawn to it.
- **But with OpenGL ES it cannot read one back there.** Godot draws the picture for that, with an object that contexts do not
  share. The guide says to read it before.
- **SkiaSharp gives nothing back** when its context is disposed: 9 textures, 4 buffers and 14 programs stayed behind in the
  game's. It is told to first.
- **Three of the marks that order the two contexts' work** no test misses on the drivers tried here: these keep the order by
  themselves. OpenGL does not promise it, so the marks stay.

### 4.8 Shipping a game

- **Size:** HultUI and its libraries add 25 MB to a Windows game and 27 MB to a Linux one. SkiaSharp and HarfBuzzSharp
  also bring 125 MB of debug symbols on Windows, which the package keeps out of the game, exported or not.
- **That is a targets file in the package, and its folder matters.** Outside a folder named after a framework, NuGet takes
  the package as fit for every one. A `net10.0` game then restores without a word and finds no HultUI. In
  `buildTransitive/net11.0` it gets NU1202, which says what is wrong.
- **Linux uses the system's ICU.** Fedora has it, and so do both of Steam's Linux runtimes. Without it HultUI still
  works: Chinese and Japanese wrap, but a line can start with a full stop, and right-to-left text is ordered by a
  simpler rule.
- **In the editor** the control is an empty rectangle and does not run HultUI. A game that is played runs in
  its own process, so reloading scripts in the editor is not a problem.

### 4.9 Panels in the 3D world

`HultUIPanel3D` (step 4.3) is a `MeshInstance3D`, so the game has its mesh, layers and visibility range in the editor.

- **Inside it is a control over the whole viewport** with nothing to see, on a layer under all others. Godot asks it whether a
  point is its own, and it answers with the ray through the camera. So hover, drags, the pointer's shape, the focus, the
  keyboard, the gamepad and screen readers go the way they do for any control, and a HUD comes first.
- **Not by Godot's picking through physics.** That comes after `_UnhandledInput`, only with the physics' steps and not with a
  caught mouse, and it cannot say that HultUI used a click.
- **The point is found on the mesh's own triangles** (`PanelShape`), by its texture coordinates. A drag past the edge goes on in
  the plane of the last triangle.
- **The player moves and the mouse does not:** once a frame each panel in view compares the ray with the last one.
- **A caught mouse's motion goes on to the game.** Under a control's usual filter the player's view would stop dead at a panel.
- **The shader takes the mean of what a pixel of the screen covers,** up to 64 reads. Godot has no smaller versions of a picture
  that changes, and with one read text shimmers from far away.
- **Out of view nothing is drawn.** The window counts as minimized, and an open menu stays open.
- **For screen readers** the panel is where three of its corners are seen, four times a second at most.

Two findings changed controls as well. With a render thread of its own, Godot looks into an image it was handed only later,
and all tiles of a picture went through one: a picture drawn in memory could show one tile in several places. Each has its own
now. And an empty `CanvasLayer` costs Godot 0.015 ms a frame in Compatibility, so a panel's is taken out of the drawing.

## 5. Impact on the rest of HultUI

| Area | Impact |
|---|---|
| **Existing apps** | None at run time. No app references the new package, and the two additions in §3 only add |
| **Frame loop, rendering, text** | Unchanged. The surface for a host's device is a new class beside the others. The shared `SkiaRenderContext` asks it for a still picture's texture; every other surface draws the picture as before |
| **Public API** | Two additions on `Window`. The host interfaces in §2 get a second real user, so changing them costs more |
| **CI** | The package builds with the solution on Windows and Linux. The job `godot` runs its tests inside Godot (§8) |
| **NuGet** | One more package, which follows Godot's releases as well as ours |
| **Accessibility** | A fourth bridge to keep in step when the tree gains something new |
| **.NET** | Unchanged until Unity. Then the shared packages build twice and cannot use what is only in .NET 11 without a fallback |

## 6. Unity, a later phase

**Why it waits.** Unity 6, including the 6.7 LTS, runs on Mono with .NET Standard 2.1, where HultUI does not
compile. Unity 7.0 moves the editor and the desktop player to CoreCLR and .NET 10, which is the only target
it offers. Its manual lists 7000.0 as a beta, and a third-party blog expects the release in early 2027.

**What carries over from Godot:** both additions in §3, the frame design, the CPU texture, the input table
and what phase 3 teaches about readers.

**What is different:**

- **A `net10.0` build is required.** Unity 7 will not load an assembly built for .NET 11. The build itself
  works today (§1). Its tests and the performance suite have to run on it too.
- **Playing happens inside the editor's process.** Unity 7 no longer resets static fields between runs. The
  adapter must dispose the application when play stops, and HultUI's statics must not block a code reload.
- **The `[Reactive]` generator** is built against Roslyn 4.14. Whether Unity's compiler loads it is unknown.
- **GPU drawing needs a small C or C++ plugin** to reach Unity's device. Skia has no Direct3D 11 backend, so
  such projects stay on the CPU.
- **Screen readers:** Unity's `AccessibilityHierarchy` covers Android, iOS, Windows and macOS, for the main
  window only. Linux is not listed.
- **CI needs a Unity licence.**
- **Desktop only at first.** What phones, consoles and the web get in Unity 7 is not clear from what was read.

**Start when** Unity 7.0 is released and the Godot package has shipped. Read this section again first: most
of it rests on beta documentation.

## 7. Order of work

Size counts changed lines with tests, as in plan 25: **S** under 300, **M** 300 to 1,000, **L** over 1,000.
Each row is one PR.

### Phase 1: prototype (done 2026-12-26: go)

| Step | What | Needs | Size |
|---|---|---|---|
| 1.1 | `spikes/GodotHello`: one control on the CPU texture with mouse, keyboard and text, showing a settings page, a 1,000-row list and a dialog | – | M |
| 1.2 | The report: the answers below, and go or no-go | 1.1 | S |

**What it had to answer** (answers in its report):

1. Does a `net11.0` game run in the Godot 4.8 editor and as an exported game, on Windows and Linux?
2. What does the upload cost at 1080p and 4K, by each of the two routes?
3. Is text as sharp, and are its edges the same, as in HultUI's own window, in all three renderers, with
   HDR 2D off and on, and with the game window stretched?
4. Does frame time stay even while a list scrolls over a running 3D scene?
5. Does an exported game find ICU on Linux, inside Steam's runtime too, and how much does the game grow?
6. Which driver does a new Godot 4.8 project use on Windows?

**No-go** if question 1 fails and a `net10.0` build does not help, or if text cannot be made to look right.

### Phase 2: the package

| Step | What | Needs | Size |
|---|---|---|---|
| 2.1 | Design note: UI at a point, and used input. **Done, approved 2026-12-26: [HOST-INPUT.md](../design/HOST-INPUT.md)** | 1.2 | S |
| 2.2 | Both in `Window`, with headless tests. **Done 2026-12-26** | 2.1 approved | M |
| 2.3 | `HultUI.Godot`: control, frame, texture, mouse, touch, keyboard, IME, clipboard, dialogs, pointer shape. **Done 2026-12-26,** with Tab in and out of the control; not packed before 2.6 | 2.2 | L |
| 2.4 | Drawing on the GPU with Direct3D 12: the prototype's route as a surface of its own, and shaders made while the game loads (§4.7). **Done 2026-12-26, but for the test on an AMD card** (Intel: 2026-12-27) | 2.3 | M |
| 2.5 | Gamepad map, and focus in and out of the control with it (§4.4). **Done 2026-12-26** | 2.3 | M |
| 2.6 | Sample game (`samples/HultUI.Samples.Godot`), `docs/GODOT.md`, the CI job, packaging. **Done 2026-12-26.** Ready to publish since 2026-12-27, with AMD named as untested (§9, 9) | 2.3, 2.4 | M |

### Phase 3: screen readers

| Step | What | Needs | Size |
|---|---|---|---|
| 3.1 | The bridge: tree, focus, actions, announcements. **Done 2026-12-26** | 2.3 | L |
| 3.2 | NVDA and Narrator in the reader VM, Orca through its harness, and the findings fixed. **Done 2026-12-26** ([24](24-reader-vm.md), 7.13 and 10.1) | 3.1 | M |

### Phase 4: Vulkan, OpenGL and 3D

4.1, drawing with Direct3D 12, is now step 2.4.

| Step | What | Needs | Size |
|---|---|---|---|
| 4.2 | Drawing on the GPU with Vulkan (§4.7). **Done 2026-12-27, but for the test on an AMD card** | 2.4 | M to L |
| 4.3 | Panels in the 3D world: the texture on a mesh, with the pointer given as a point on it (§4.9). **Done 2026-12-27, but for a try in virtual reality** | 2.3 | M |
| 4.4 | Drawing on the GPU with OpenGL, for Compatibility: a prototype and its report, then go or no-go. **Prototype done 2026-12-27: go** (§4.7) | 4.2 | M for the prototype |
| 4.5 | OpenGL in the package: `SkiaOpenGLContext` with the contexts of Windows and Linux, `GodotCard`, tests in Compatibility on both, the guide's table. **Done 2026-12-27, but for the test on AMD and Intel cards** (§4.7) | 4.4 | M |

### Phase 5: Unity

| Step | What | Needs | Size |
|---|---|---|---|
| 5.1 | A `net10.0` target for the shared packages, with tests and performance runs on it | Unity 7.0 released | M |
| 5.2 | Prototype and report, as in phase 1 | 5.1 | M |
| 5.3 | A plan of its own for the package | 5.2 | S |

## 8. Verification

| Layer | What it covers | Where |
|---|---|---|
| **Headless HultUI tests** | §3's two additions | The normal suites |
| **Plain unit tests** | Key, button and gamepad maps, tiles, file filters (`tests/HultUI.Godot.Tests`). Written over plain values, because Godot's own objects need a running engine | The normal suites |
| **Inside Godot, `--headless`** | The control in a real scene tree: input to handler, focus, disposal, scene change (`tests/HultUI.Godot.EngineTests`) | `run.py` there, on Windows and Linux; CI's `godot` job on Linux |
| **The package, as a game uses it** | In a folder that has only the package: the tests inside Godot, the sample game played to its end through Godot's input, and what an export takes along (`scripts/godot/try_package.py`) | CI's `godot` job; the same command at the desk |
| **Skia beside a host** | Direct3D 12, Vulkan and OpenGL: the surface against the one that draws in memory, the shaders made ahead, what is given back, and no rule of the API broken by the account of Windows' debug layer, Khronos' validation layer or the OpenGL driver (`SkiaCardRenderSurfaceTests`) | The normal suites: on Windows' software card, on Mesa's in CI's `test-linux`, and on each card the computer has |
| **OpenGL inside Godot** | Godot's own picture stays the same to the last bit while HultUI paints, pictures the game loads meanwhile, two windows, a drawing that throws (`BesideTests`, `CardTests`), with and without a render thread | `run.py --window`; CI's `godot` job on Linux, with a screen in memory and Mesa's card |
| **Real window** | The same tests, and pixels in each renderer (a panel's too, straight on and from far away), HDR 2D, clipboard, IME on and off, file dialogs, frame time | `run.py --window`, by hand. On Windows the window opens on a desktop of its own that nobody sees |
| **Screen readers, without one** | What each element says, and what is told when, against a fake Godot that refuses what the real one does (`tests/HultUI.Godot.Tests`). In a hidden window, what a real UIA client finds, does and hears (`ReaderTests`) | The normal suites; `run.py --window --filter ReaderTests`. Speed: `--filter ReaderSpeed` |
| **Screen readers** | What NVDA and Narrator say (`scripts/reader-vm/checks/godot.json`), and Orca | The reader VM and the Orca harness |

Godot's headless mode draws nothing, so pixels are checked in a window: each against what HultUI drew. No input method
has composed in a real field yet: the tests hand the control what one would say.

**On another make of card,** four commands test what steps 2.4, 4.2 and 4.5 have left. The first runs on every card of the
computer. For the next two, `card=1` picks one by Godot's number, and `shared=yes` draws on a card with a single queue.
`rules=yes` needs Windows' "Graphics Tools" feature for Direct3D 12, and the Vulkan SDK for Vulkan:

- `dotnet test tests/HultUI.Rendering.Skia.Tests -c Release --filter SkiaCard`
- `python tests/HultUI.Godot.EngineTests/run.py --window driver=d3d12 driver=d3d12,rules=yes driver=d3d12,hdr=yes`
- `python tests/HultUI.Godot.EngineTests/run.py --window driver=vulkan driver=vulkan,rules=yes driver=vulkan,hdr=yes`
- `python tests/HultUI.Godot.EngineTests/run.py --window method=gl_compatibility,driver=opengl3,rules=yes method=gl_compatibility,driver=opengl3,thread=separate`

## 9. Decisions

**The first eight were approved on 2026-12-26.** 8 came from the prototype. 9 was decided on 2026-12-27.

| # | Question | Recommendation |
|---|---|---|
| 1 | **.NET:** should HultUI also build for `net10.0` now, so games need not target `net11.0`? | **Not until Unity.** One line in the game's project is cheaper than building and testing everything twice. Sooner if the prototype fails question 1 |
| 2 | **Platforms:** which come first? | **Windows and Linux on the desktop.** Godot calls C# on Android and iOS experimental and has none on the web. macOS needs a Mac |
| 3 | **Godot version:** also support 4.7? | **No, 4.8 or later** |
| 4 | **Release:** publish before screen readers work? | **As a preview after phase 2,** with the gap stated in its description. Not called stable before phase 3 |
| 5 | **Drawing:** CPU first? | **Yes.** GPU only by the rule in §4.7 |
| 6 | **Home:** this repository or its own? | **This one,** beside `HultUI.WinForms`. A change to a host interface then breaks the build at once |
| 7 | **Start:** now or later? | **Phase 1 now** that plan 25 is built. It touches nothing the other plans do |
| 8 | **4K:** when does drawing on the GPU come? | **Right after step 2.3.** The test took away most of the risk and the work, and 1080p gains too: 0.2 ms instead of 2. Drawing on the CPU stays as the fallback |
| 9 | **AMD:** publish before such a card is tested? | **Yes, and say so** in the package's description, its README and the guide. It draws on the card there as on others. A game can turn that off, and the test follows when there is a card |

## 10. Risks

1. **Drawing on other cards.** Tested on an NVIDIA RTX 4080, on Intel's UHD Graphics 770 (not with OpenGL) and on two in
   software: Windows' own with Direct3D 12, and Mesa's with Vulkan and OpenGL on Linux. The layers that check find no broken
   rule of HultUI's but one that does no harm. AMD is not tested, nor Intel's separate cards (Arc). If one shows something wrong, `UseGraphicsCard` turns the drawing on the card off, for that make or for all.
2. **Slower computers.** All timings are from a fast desktop processor. On one half as fast, 1080p would take over 4 ms
   while something moves.
3. **Announcements in Godot.** The live-element route may be read late or twice. Phase 3 tries it first.
4. **Two release schedules.** Godot changes its C# API and its minimum .NET, as 4.8 did.
5. **Unity 7 slips or changes.** Nothing before phase 5 depends on it.

## Sources

Repository files are named where they are used. The Godot member names come from `GodotSharp.xml` of Godot
4.7.1. External pages, read on 2026-12-25 and 2026-12-26:

- Godot 4.8, C# basics (.NET 10, no web export):
  <https://docs.godotengine.org/en/4.8/tutorials/scripting/c_sharp/c_sharp_basics.html>
- Godot, C# platforms: <https://docs.godotengine.org/en/stable/tutorials/scripting/c_sharp/index.html>
- Godot 4.8, `AccessibilityServer`: <https://docs.godotengine.org/en/4.8/classes/class_accessibilityserver.html>
- Godot 4.8, `Image`: <https://docs.godotengine.org/en/4.8/classes/class_image.html>
- Godot 4.8, `RenderingDevice`: <https://docs.godotengine.org/en/4.8/classes/class_renderingdevice.html>
- Godot 4.8, project settings: <https://docs.godotengine.org/en/4.8/classes/class_projectsettings.html>
- Godot, plugin host project:
  <https://raw.githubusercontent.com/godotengine/godot/master/modules/mono/glue/GodotSharp/GodotPlugins/GodotPlugins.csproj>
- GodotSharp package: <https://www.nuget.org/packages/GodotSharp>
- Estragonia, Avalonia inside Godot over Vulkan (MIT): <https://github.com/MrJul/Estragonia>
- Unity, "Path to CoreCLR, 2026: Upgrade Guide":
  <https://discussions.unity.com/t/path-to-coreclr-2026-upgrade-guide/1714279>
- Unity, "CoreCLR, Scripting, and Serialization Update", June 2026:
  <https://discussions.unity.com/t/coreclr-scripting-and-serialization-update-june-2026/1723299>
- Unity 6.7, rendering from native plugins:
  <https://docs.unity.com/en-us/engine/6000.7/manual/programming-environment/plug-ins/native-plugin-interface/low-level-native-plugin-rendering-extensions>
- Unity, `AccessibilityHierarchy`:
  <https://docs.unity.com/en-us/engine/current/script-reference/unityengine/accessibility/accessibilityhierarchy>
- Third-party blog on the Unity 7 beta (its dates are not confirmed by Unity's own pages):
  <https://ai-game.dev/blog/unity-7-beta-coreclr-csharp-14>
