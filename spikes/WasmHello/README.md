# Browser spike (WebAssembly)

**Result (2026-12-27): it works. The Fluent sample runs unchanged in Edge, on .NET 11, drawn by Skia on a WebGL 2
canvas.** Mouse, wheel, keyboard, text, copy, paste and resizing work. A first visit downloads **4.5 MB**, and a
scrolling list costs **1.5 ms a frame**. HultUI itself needed two small changes, both in how it reaches Skia.

![The Fluent sample in Edge, on WebGL](results/edge-webgl.png)

The spike is not in the solution and CI does not build it. It needs the workload `wasm-tools`.

**Paused on 2026-12-27 until .NET 12,** which replaces the runtime these numbers come from. See
[Picking it up on .NET 12](#picking-it-up-on-net-12).

## The questions

| Question | Answer |
|---|---|
| Does Skia draw on a WebGL canvas from HultUI? | **Yes,** on the graphics card, with `SkiaGLRenderSurface` and no copy |
| How big is the download? | **4.5 MB** interpreted, **7.0 MB** compiled ahead of time, with Brotli and three fonts |
| How fast does it start? | **0.5 to 1.0 s** to the first frame, from this computer's own server, with an empty cache |
| Is the frame time good enough? | **Yes.** 1.2 to 1.7 ms interpreted and 0.6 to 0.7 ms compiled, of the 8.3 ms there are at 120 Hz |
| Is compiling ahead of time worth it? | **Not for this sample on this computer.** It shapes text 6 times faster, but adds 2.6 MB and does not start sooner. A slow computer may say otherwise |

## Download

What a first visit fetches (`scripts/sizes.mjs`, Brotli 11):

| Part | Interpreted | Ahead of time |
|---|---|---|
| Native code: the runtime, Skia and HarfBuzz | 2.23 MB | 5.17 MB |
| HultUI | 0.51 MB | 0.35 MB |
| .NET libraries | 0.67 MB | 0.51 MB |
| SkiaSharp, HarfBuzzSharp, Markdig | 0.13 MB | 0.09 MB |
| .NET scripts, the page and the sample | 0.16 MB | 0.15 MB |
| Fonts (DejaVu Sans, Bold, Mono) | 0.76 MB | 0.76 MB |
| **Total** | **4.46 MB** | **7.03 MB** |

Without compression it is 14.7 and 28.8 MB. Compiled ahead of time, all .NET code is part of the native file. The
libraries stay, for their descriptions of types. A publish takes 0.5 to 1.5 minutes interpreted and 3 minutes compiled.

## Speed

i7-14700K, RTX 4080, Windows 11, Edge 159 without a window at 120 Hz, canvas 1250 × 705. Each start is a new browser
with an empty cache, and three were made. The files came from this computer, so **a network's time is not in here**: 4.5 MB
takes 0.7 s at 50 Mbit/s, and 7.0 MB takes 1.1 s.

| On the canvas | Interpreted | Ahead of time |
|---|---|---|
| First frame shown, list | 0.49, 0.50, 0.90 s | 0.54, 0.70, 0.71 s |
| First frame shown, Fluent sample | 0.75, 0.78, 0.96 s | 0.81, 0.93, 1.01 s |
| A frame while a list of 10,000 rows scrolls, median | 1.2 to 1.7 ms | 0.6 to 0.7 ms |
| The same, 95 % are under | 2.3 to 3.8 ms | 0.9 to 1.3 ms |
| The same at 3810 × 2065, median (one run) | 1.6 ms | 0.8 ms |
| A frame with nothing to do | under 0.1 ms, nothing drawn | under 0.1 ms, nothing drawn |
| Memory of the WebAssembly program | 38 to 46 MB | 46 MB |

- **The times are the page's thread.** What the graphics card needs is not in them. In every run 99 % of the frames came
  within 9.8 ms of the one before. The slowest single frame took 11.1 ms (compiled, 3810 × 2065).
- **The very first run took 1.46 s** (interpreted, Fluent sample), right after a build. It is not in the table.
- **The interpreted files were sent uncompressed** and the compiled ones with Brotli. One later run of the interpreted
  list with Brotli fits the table: 0.53 s to the first frame, 1.1 ms a scrolled frame.

The same work drawn in memory, in the browser and on a desktop .NET (`Bench.cs`, medians, one run in the browser, two
on the desktop):

| | Interpreted | Ahead of time | Desktop |
|---|---|---|---|
| Change page in the Fluent sample | 6.0 ms | 2.1 ms | 1.0 ms |
| Scroll the list by a notch | 1.4 ms | 0.9 ms | 0.4 ms |
| Shape 1,000 new words | 19.8 ms | 3.0 ms | 3.3 ms |

## What works

Seen in the desktop app's browser (Chromium), in the interpreted build:

- Clicking through the sample's pages, and scrolling with the wheel.
- Typing, with å, ä and ö, and selecting with Shift and the arrow keys.
- Copy, paste and composing text, **with events made by a script**, not a real clipboard or input method.
- Resizing the page.

The interpreted and the compiled build draw the same picture: no pixel differs.

## What it changed in HultUI

- **`LinkedSkia.cs` is new.** HultUI finds eight of Skia's functions by name when it runs. A browser build has one
  native program, linked beforehand, that holds only the functions declared in C#. So they are declared, and
  `NativeTextBlob` and `NativePath` use the declarations in a browser. Desktop and Android go the old way.
- **`SkiaGLRenderSurface`** asks Skia for its WebGL interface in a browser.

`HultUI.Rendering.Skia.Tests` (633), `HultUI.Headless.Tests` (4,784) and `HultUI.Text.Tests` (371) pass with it on
Windows. No test runs in a browser.

## What a real browser target still needs

1. **Accessibility.** The canvas is one empty element to a screen reader. HultUI's tree has to be mirrored in hidden
   HTML elements. This is the largest piece.
2. **Line breaking.** ICU is not there, so lines break at spaces only. That is wrong for Chinese, Japanese and Thai. The
   browser has no line breaker to ask either: `Intl.Segmenter` knows words and sentences.
3. **Fonts.** A browser gives Skia none. An app has to bring its own, and fetch large ones (Chinese, emoji) when a text
   needs them.
4. **Clipboard and files.** HultUI reads the clipboard at once and a page may only do so later. Ctrl+V works, as the
   page's paste event brings the text. A Paste entry in a menu does not, and needs an asynchronous way in `IClipboard`.
   There are no file dialogs.
5. **One thread.** .NET 12 plans no threads in the browser either. Work an app puts in the background holds up the page.
6. **Desktop parts.** The compiler names 51 places in HultUI that call something a browser does not have, all in side
   features such as `Process` and `SingleInstance`. They need a guard or an attribute.
7. **Window buttons.** The sample still draws minimise, maximise and close.

## Picking it up on .NET 12

.NET 12 replaces Mono with CoreCLR in the browser ([plan](https://github.com/dotnet/runtime/issues/134337),
[breaking changes](https://github.com/dotnet/runtime/issues/137891)). This is from those issues on 2026-12-27, when
.NET 12 was an alpha. The spike has not been built on it.

1. **Check that SkiaSharp links.** Publishing with SkiaSharp 4.157 fails on `emwgpuDelete`, as the scripts its package
   adds to the link are left out ([issue 138764](https://github.com/dotnet/runtime/issues/138764), with a workaround).
   This spike uses 4.158.1.
2. **Replace `RunAOTCompilation` with `PublishReadyToRun`.** The first is ignored. The second is planned as the default
   for a release build.
3. **Measure everything again.** All sizes and times here are Mono's. CoreCLR's interpreter was about 8 times slower than
   Mono's in an early test on a desktop ([issue 122464](https://github.com/dotnet/runtime/issues/122464)), so the
   interpreted column will probably not hold. A precompiled download is probably nearer to the 7.0 MB one.
4. **Look for `Marshal.GetFunctionPointerForDelegate`,** which throws there. HultUI has it only in its Vulkan code.
   SkiaSharp and HarfBuzzSharp were not checked.

## Traps

- **A second publish can keep an old table of native calls.** It then stops with `aot-runtime-wasm.c:188 <disabled>` at
  a call that is new since the first one. `runtime.o` was not compiled again. Delete `obj/Release/net11.0/wasm` first.
- **That message names nothing.** A release build leaves the text out. The signature it wanted (`VIIFFI`) could be read
  from the program's memory.
- **`<file>.br` beside a file wins.** Change a published file, and the server still sends the old one until its `.br` and
  `.gz` are gone.
- **A headless browser takes its picture at the load event,** often before HultUI's first frame. `?shot` holds that event
  back.

## Not checked

- Firefox, Safari, any phone, and a slower computer than this one. Interpreted code is the first thing to feel that.
- A real input method, a touch screen, the real clipboard and a slow network.
- What the graphics card needs per frame.
- An app that does work of its own in the background.

## Running it

From the repository's folder, in Git Bash:

```bash
dotnet workload install wasm-tools
rm -rf spikes/WasmHello/obj/Release/net11.0/wasm
dotnet publish spikes/WasmHello -c Release          # add -p:RunAOTCompilation=true to compile ahead of time
SITE=spikes/WasmHello/bin/Release/net11.0/publish/wwwroot

python spikes/WasmHello/scripts/serve.py $SITE      # then open http://localhost:8391/ or /?show=list
python spikes/WasmHello/scripts/measure.py $SITE "?measure=1&show=list" --times 3
python spikes/WasmHello/scripts/measure.py $SITE "?measure=bench"
node spikes/WasmHello/scripts/sizes.mjs $SITE
dotnet run --project spikes/WasmHello.Desktop -c Release
```
