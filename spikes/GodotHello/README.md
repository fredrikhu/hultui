# Godot spike (plan 26, phase 1)

**Result (2026-12-26): go. HultUI runs inside a Godot 4.8 game on .NET 11, on Windows and Linux, with no change
to HultUI.** It draws exactly the pixels it draws in memory, and takes mouse, keyboard, text and gamepad.
Drawing on the processor is fast enough at 1080p and not at 4K. **Drawing on the graphics card, with Direct3D 12, costs
0.2 ms a frame at 4K.** What this changes in [plan 26](../../docs/plans/26-game-engines.md) is listed below.

![HultUI over a 3D scene, Direct3D 12](results/windows-d3d12.png)

The spike is not in the solution and CI does not build it.

## The plan's six questions

| # | Question | Answer |
|---|---|---|
| 1 | Does a `net11.0` game run in the editor and exported? | **Yes, on Windows and Linux.** The editor builds it, and the exported game carries its own .NET 11 |
| 2 | What does the upload cost? | **More than the drawing when the whole picture is sent:** 2.5 ms at 1080p, 8.5 ms at 4K, by either route. Sending only changed tiles: 0.9 and 3.5 ms for a scrolling list |
| 3 | Is the text the same as HultUI's own? | **Yes.** No pixel differs in Forward+ and Mobile, and by at most 1 of 255 in Compatibility. With HDR 2D, see-through panels blend differently |
| 4 | Is the frame time even while a list scrolls over a 3D scene? | **Yes.** At 120 Hz: median 8.33 ms and 99 % under 9.0 ms, against 9.3 ms with the list still |
| 5 | Does an exported game find ICU on Linux, and how much does it grow? | **Yes** on Fedora, and both of Steam's Linux runtimes contain it. HultUI and its libraries add **27 to 28 MB** |
| 6 | Which driver does a new project use on Windows? | **Direct3D 12,** since Godot 4.6, by Godot's own documentation |

## Drawing and upload

i7-14700K, RTX 4080, Windows 11, Release build of HultUI, medians of 600 frames. Other programs used about 7 of
the 28 threads. "List" scrolls the inventory in every frame. "All" changes every pixel in every frame. "Upload"
is the whole cost for the frame, measured against the same frames without it.

| Size | Driver | Changing | Draw | Upload, whole picture | Upload, tiles |
|---|---|---|---|---|---|
| 1920 × 1080 | Direct3D 12 | list | 1.3 to 1.5 ms | 2.5 ms | **0.9 ms** |
| 1920 × 1080 | Direct3D 12 | all | 1.6 to 1.8 ms | 2.4 ms | **1.5 ms** |
| 1920 × 1080 | Vulkan | list | 1.0 ms | 1.8 ms | **0.8 ms** |
| 1920 × 1080 | OpenGL | list | 1.0 to 1.1 ms | 1.9 ms | **0.8 ms** |
| 3840 × 2160 | Direct3D 12 | list | 6.2 to 6.5 ms | 8.5 ms | **3.5 ms** |
| 3840 × 2160 | Direct3D 12 | all | 7.6 to 8.3 ms | 8.2 ms | **4.9 ms** |

- **An unchanged UI costs nothing:** no drawing and no upload in 30 frames.
- **`ImageTexture.Update` and `RenderingDevice.TextureUpdate` cost the same** (2.4 ms each at 1080p), so there
  is no reason to keep the second, which Compatibility does not have.
- **Tiles win even when everything changes.** The picture is cut into 256 × 256 tiles, each a layer of one
  `Texture2DArray`. A tile is compared with what Godot has and sent only when it differs. It is one draw call
  and works in every renderer.
- **4K costs 10 to 13 ms a frame** while something moves, of the 16.7 ms there are at 60 Hz. Plan 26 §1 said
  1.9 to 2.4 ms for drawing; its panels were not enlarged for 4K, and a game's are.

## Drawing on the graphics card (Direct3D 12)

Tested later the same day, with `route=gpu`. HultUI's Skia paints on Godot's own Direct3D 12 device and queue, into a
texture made by the spike, and Godot copies that into the one it shows. `Direct3DSurface.cs` is all of it.

**The game's thread, per frame,** both routes measured in the same session:

| Size | Changing | Processor, tiles | Graphics card |
|---|---|---|---|
| 1920 × 1080 | list | 2.1 ms | **0.2 ms** |
| 3840 × 2160 | list | 8.9 ms | **0.2 ms** |
| 3840 × 2160 | all | 12.3 ms | **0.2 ms** |

**The graphics card itself** (RTX 4080, 4K) needs about 0.3 ms to paint, hand-over included, and 0.07 to 0.08 ms for
Godot's copy. At 120 Hz a scrolling list runs with a median of 8.35 ms and no frame over 9.9 ms.

**What was checked**

- **Picture:** Godot shows exactly the pixels Skia painted, in Forward+, Mobile and HDR 2D (within 1), at three scales, in
  the editor's build and an exported release game, and on Windows' software renderer (within 1).
- **Input:** all 27 checks of `selftest` pass, in the editor's build and exported.
- **Resizing:** 600 sizes in a row leave no memory behind. Skia keeps up to 268 MB of old textures for later, so the
  spike lets go of those unused for two seconds.
- **Without Direct3D 12** (Vulkan, OpenGL) the control goes back to drawing on the processor.

The spike reaches three internal methods of `SkiaRenderContext` (`SetCanvas`, `SetPipeline`, `SetGpuContext`) through
`UnsafeAccessor`. A real surface belongs in `HultUI.Rendering.Skia`, where they are at hand.

**What is not solved**

- **The copy cannot be left out.** Godot makes its textures typeless, and Skia asks for a render target view without
  naming a format, which costs the game its device. The other way round, Godot's debug builds, the editor's among them,
  refuse to show a texture they did not allocate.
- **The first time something appears is slow.** The first dialog takes 27 ms, against 5 ms on the processor, and later ones
  0.5 ms. Skia makes its shaders as it meets them. Painting a hidden page while the game loads should move that, untested.
- **Reading the picture for "is there UI here" waits 0.35 ms** for the card at each question, and probably longer when the
  game keeps the card busy. HultUI has to answer that itself (plan 26 §3.1).
- **Skia breaks two rules of Direct3D 12,** by Windows' debug layer: it asks for a handle a heap does not have, and it uses
  four of its own textures before clearing them. The second can show as wrong pixels on some cards. Neither renderer
  here showed any. AMD and Intel cards are not tested.
- **Godot has to draw on the main thread,** as projects are set up. With a separate render thread every call would have to
  move there.

## The picture

`picture` reads Godot's frame back with and without the UI, lays HultUI's own pixels over the second and compares.

| Renderer | Solid pixels, largest difference | See-through pixels, largest difference |
|---|---|---|
| Forward+ on Direct3D 12 and Vulkan, Mobile | 0 | 0 |
| Compatibility | 0 | 1 |
| Window 1.07 and 1.25 times the design size | 0 | 0 |
| Stretch mode `viewport` | 0 | 0 |
| Linux, OpenGL and Vulkan | 0 | 1 and 0 |
| HDR 2D, Forward+ and Mobile | 0 | 1 from linear blending, **up to 54 (mean 15) from HultUI's own window** |
| HDR 2D, Compatibility | 0 | 1 |

- **With HDR 2D on, see-through panels look more see-through,** because Godot mixes in linear light
  ([picture](results/windows-d3d12-hdr2d.png)). Godot's own controls change in the same way. Text on a solid
  ground is not affected.
- **The shader must read raw bytes.** Godot decodes `TEXTURE` from sRGB when HDR 2D is on, which is wrong for
  premultiplied colours. A sampler of its own without `source_color` gets the bytes as they are.
- **Compatibility does not blend in linear light,** even with HDR 2D on. Forward+ and Mobile do.
- **The comparison is with HultUI's software renderer.** HultUI's own windows draw with OpenGL by default, whose
  text edges were not compared.

## Input, focus and life time

`selftest` sends input through Godot's own path. Its 27 checks all pass on Windows (Direct3D 12 and
OpenGL windows, headless, three scales) and Linux (headless).

- **Clicks** between the panels reach the game and Godot's own controls. An open dialog takes them all.
- **Keys** HultUI does not use (F5, Escape with nothing open) reach the game. Text typed in a field does not, also
  when the field was reached by Tab.
- **Tab and Shift+Tab** cross between Godot's controls and HultUI in both directions.
- **The gamepad's** D-pad moves the focus and A presses.
- **`await`** after a dialog resumes on Godot's thread.
- **A control removed and made again** works, as in a change of scene.

## What it changes in the plan

1. **Tiles are the way to upload** (§4.3), for every renderer. The other two routes go.
2. **4K needs the GPU** (§4.7). 1080p is at the 2 ms limit while a list scrolls, at 2.2 ms. Direct3D 12 comes first,
   because new projects use it, and it works.
3. **"Is there UI here" can be read from the picture** (§3.1): a pixel HultUI drew at more than 96 of 255 is UI.
   It handles dialogs, popups and round corners. It misses a button with no background, and is slow once the picture
   is on the GPU, so the public call is still needed. (Built since: `Window.HasUiAt`. The spike does not use it yet.)
4. **"Was this used" can mostly be seen from outside** (§3.2): a handler on the root is the last to see a key, and a
   change of focus shows the rest. From reading `Window`, it misses a key that scrolls: that happens after the last
   handler, so the game would get it too. The public call is still needed. (Built since: `Window.SendInput`.)
5. **`ArrowKeysMoveFocus` must follow the gamepad.** While it is on, HultUI makes sure something always has the focus
   and takes it back from Godot. The spike turns it on when the gamepad is used, and off for the keyboard, the mouse
   and when the control loses the focus.
6. **HultUI can take its focus while Godot's is elsewhere:** a dialog that finishes closing gives it back to its
   button. The control has to settle that in every frame.
7. **Without ICU the text is better than the plan said.** Chinese and Japanese still wrap, but a line can start with
   a full stop.

## Traps

- **The editor rewrites the target framework.** A value it cannot read, such as `$(HultUITargetFramework)`, becomes
  `net10.0`, and the build fails with NU1201. Write `net11.0` out.
- **An export with a failed C# build exits with 0.** Look for `ERROR` in what it prints.
- **SkiaSharp and HarfBuzzSharp add 125 MB of debug symbols** to an exported Windows game. The target
  `LeaveOutNativeSymbols` in `GodotHello.csproj` leaves them out.
- **`Viewport.GetFinalTransform` is wrong for the size of the texture** in the stretch mode `viewport`: it counts the
  enlarging of the finished picture. Use the stretch transform.
- **Godot moves the focus by Tab only inside one tree of controls.** Controls directly under a `CanvasLayer` are
  separate trees.
- **Godot repeats a touch as a mouse event** with device -1. The control skips those.
- **`--gpu-validation` finds faults that Godot does not print.** The probes read them from the debug layer themselves;
  `fault=yes` makes one on purpose, to prove that they would show.
- **SkiaSharp adds its own reference to a Direct3D 12 texture** and drops it again. Adding one for it leaks the texture.

## Not checked

- A real keyboard, IME, gamepad and touch screen. The code for them is there, and the input above was made by the
  program.
- An HDR screen, macOS, and Linux outside WSL. WSL's graphics are not a player's, so nothing was timed there.
- More than one HultUI control at a time.
- Drawing with Direct3D 12 on an AMD or Intel card, or on a slower one than an RTX 4080.
- Screen readers: nothing is announced yet, as planned (phase 3).

## Running it

In the Godot 4.8 editor, open `project.godot` and press Play. From Git Bash:

```bash
export GODOT="/c/Program Files/GoDot/Godot_v4.8-stable_mono_win64_console.exe"
dotnet build spikes/GodotHello/GodotHello.csproj -p:Optimize=true
spikes/GodotHello/scripts/run.sh selftest headless=yes
spikes/GodotHello/scripts/run.sh picture driver=d3d12 route=tiles hdr=yes
spikes/GodotHello/scripts/run.sh upload driver=d3d12 route=tiles ui=3840x2160 change=all
spikes/GodotHello/scripts/run.sh picture driver=d3d12 route=gpu resizes=600
```

`scripts/run.sh` lists every setting. `scripts/linux.sh` runs an exported Linux game in WSL, and `icu=no` hides ICU
from it.

| File | What |
|---|---|
| `HultUIControl.cs` | The control: picture, pointer, keys, focus, IME, pointer shape |
| `HultUIHost.cs` | The one application and its frame |
| `GodotPlatform.cs` | HultUI's platform interfaces |
| `UiTexture.cs` | The three upload routes and the shader |
| `Direct3DSurface.cs` | Drawing on the graphics card with Direct3D 12 |
| `GodotKeys.cs` | Keys, buttons and the gamepad map |
| `Pages.cs`, `Main.cs` | The HultUI page, and the game around it |
| `Probe*.cs` | The measurements above |
