# Round 20 survey, expert 2: SkiaSharp painting

SATISFIED: no

REVIEW: one objection, to round 19's d2fa02ee (the rest purge's cutoff loses a sub-millisecond race; candidate below).
Everything else I reviewed is free on the desktop, with the numbers:

- **1cc5725f (Alt draws only where a mnemonic shows):** correct. Every frame draws the whole tree, there is no subtree
  picture cache, and culled or alpha-0 labels are invisible, so `MnemonicsDrawn` is exact.
  - Real windows: a bare Alt drew 0 frames in Aperture on Vulkan (45→45 and 43→43) and in Junction on GL (30→30).
- **d2fa02ee from the painting side:** at 4K and 150 %, a 2182×1406 window on Vulkan.
  - Item pages (6 opened, Back to Home), first rest: Skia 79.0→12.4 MB, DXGI local 114.5→78.4 MB (−31 %), non-local
    48.6→24.6 MB (−49 %), private 268→193 MB.
  - Grid walk: local 186.4→85.4 MB.
  - Frames after a purge: a paint-only frame re-makes 6–7 resources (0.10–0.12 MB of buffers) and 0 pictures.
  - Forward to the page that was purged uploads in its one frame, with no blank frame. Item page: +42.3 MB Skia (the
    2176×2160 hero plus staging), local +18.1 MB, non-local +24.0 MB. Grid: +14.1 MB Skia.
- **e6ef4a12 and f2db76aa (wide tables):**
  - Paint path per frame: one O(1) `ListHeaderHost.Of` per scroll view; `RenderOverSticky` runs only for sticky
    elements; a frozen cell's highlight costs one clip, translate and rect, only on the hovered or selected row. No app
    uses `.Sticky`, a list `Header` or `TableView` frozen columns.
  - Headless at 488c0b5e against round 19: Junction commit open 214.1 vs 213.4 KB a frame. The Junction wheel is
    identical: 2.136 / 0.206 KB a frame, 5.6 / 0 blobs. Vesper reader wheel 0.02 KB a frame. 0 unbounded layers.
- **62f1341a (an app's own fonts):** no app calls `RegisterFont`. Per window it loops over an empty list.
- **4fa2012d (overlays restyled on a theme switch):** runs only on a theme switch. Junction on GL, real window, 10
  switches: +48 Skia resources but +0.05 MB (icon rasters), DXGI local flat at 46.62 MB, 0 layers.
- **a31a13d1 (owned windows, frame border colour):** no app uses `FrameBorderColor`, `Owner` or
  `ShowWithoutActivation`. The DWM call happens only when the property is set. The harness guard still holds: 0
  foreground takes in 9 launches.
- **b1a9d153 (focus box, dropdown focus):** the dropdown's focus on open draws in the open's own frame.
- **8a328f55, 58452b2f, b1ca82e4 (TV HDR10):** on the desktop `HdrOutput` is null.
  - Per frame on GL: one field store (`_pictures.BeginFrame`) and `_released.IsEmpty`. `HdrMetadataDrawn` is called
    only for HDR-range GPU sources.
  - Per window, once: 2 dictionaries, a queue and a follower, under 1 KB.
  - Junction's GL Skia cache stayed at 15.5 MB and DXGI flat.
- **d9bb9eca (GL ES path):** GLES and Vulkan→GL apply only under `OperatingSystem.IsAndroid()`.
- **c74e0563 (lifecycle, low memory):** `TrimMemory` runs only on SDL's low-memory event, which SDL never sends on
  Windows. The lifecycle watch returns at once for every other event.
- **Note for experts 1/6, below every bar:** Junction's theme-switch frame went 201.7→214.5 KB in the render phase
  (+12.8 KB). That is mostly the VirtualList realizing rows inside `UpdateContentSize`, and a theme switch is rare.

CANDIDATES:
- id: painting-rest-purge-cutoff
  what: Take the Vulkan rest purge's cutoff at the end of the last frame's own flush and submit, rounded down, instead
  of at Present's start rounded up. Then the first rest also frees what only the frame before the last drew (the page a
  keyboard Back left).
  evidence:
  - Mechanism: `SkiaRenderContext.EndFrame`'s `Canvas.Flush()` (Window.cs:3267) flushes and submits, and Skia notices
    there that the frame before the last has finished. It then lets go of that frame's pictures, typically under 1 ms
    before `_rest.Presenting(presenting)`. Present's own flush and submit take 3–4 µs.
  - `RestPurge.TakeDue` rounds up, so the cutoff lands up to 1 ms before the stamp. Whether those pictures go is a race.
  - In-process cutoffs at rest showed it. The released set sits between the shipped cutoff (rounded up) and the stamp
    rounded down. The shipped purge leaves 102 resources / 21.37 MB; the next cutoff gives 58 / 14.46 MB, DXGI local
    85.36→77.36 MB.
  - Aperture grid walk (40 Down, then Escape to Home), 3 launches a side over 2 holds, sides alternated: shipped first
    rest 102 / 21.37 MB, DXGI local 85.36 MB, late private 286.7–290.3 MB. With the variant (`PAINT_RESTCUT=submit`):
    58 / 14.46 MB, local 73.36–74.36 MB, private 275.7–278.5 MB.
  - Item pages: the race went the other way in 1 launch a side (DXGI equal; the later cut frees 14 buffers, 0.30 MB).
    Round 19 step 4's desk lost it in both scenarios: local 54.98 at the first rest against 43.30 MB at the second,
    −21 %.
  - No over-purge: in all 4 variant launches the paint-only frame after the rest re-made 6–7 resources and 0.10–0.12
    MB, the same as on the shipped side.
  real app: Aperture on the desktop, browsing by keyboard, then Back (Escape, Backspace or Alt+Left) and leaving the app
  at rest. Today the page left (6.9 MB Skia for the grid's on-screen posters at 150 %, 11.5 MB for an item page on
  round 19's desk) waits for a second rest after another frame. A mouse Back followed by hover frames may already free
  it; that was not measured.
  expected: retained GPU memory at rest after a keyboard Back: DXGI local −11…−12 MB (−13…−14 %), Skia −6.9 MB, private
  −11…−13 MB (about −4 %). This clears the ≥5 % GPU-memory bar in the walk case.
  cost: small: where `_rest.Presenting` is stamped and the rounding in `RestPurge.TakeDue`. `SizeRestPurge` has the
  same rule.
  - RestPurgeTests pins rounding up; one test there fails when the cutoff is rounded down, so its intent must change.
  - Residual risk: a GPU that finishes the last frame before Present's own submit check would have that frame's
    pictures re-uploaded on the next frame (no blank frame). It happened 0 times in 4 launches.
  - No API change and no pixel change: purged pictures come back from their kept pixels, as d2fa02ee's byte-identical
    frames show.

REAL WINDOW:
- **Desk:** the 4K OLED at 3840×2160, 150 %, 120 Hz, primary, HDR on (SDR white 240, peak 455). Vulkan used an 8-bit
  2160×1350 Mailbox swapchain with no offscreen. The 1440p was attached at 100 % and 120 Hz to the left. Steam was
  running; timer resolution 1 / 0.5 / 15.625 ms.
- **Holds:** 2 holds (waited 245 s and 283 s, held 144 s and 161 s), 9 launches: 8 Aperture on Vulkan with the fake
  library, 1 Junction on GL with the clean fixture. 0 foreground takes, 0 nvlddmkm events. The display was kept awake.
  The gate failed both times (mean CPU 36 % and 22 %), so the numbers are counts only. A first attempt stopped on a
  script error before taking the lock and opened no window.
- **What the real window showed:** the cutoff race above, which a headless run cannot show because it has no GPU
  purge.
  - Aperture: about 1 bounded layer a frame, of about 2,500 px (the disabled page buttons), 0 unbounded.
  - Junction GL: 0 layers. Skia 15.5 MB at 150 % against 9.3 MB on round 19's 100 % desk (a bigger window target and
    stencil). Alt drew 0 frames.

WAITING, RE-RANKED:
- **painting-controls-paint-bounds:** still not worth building for apps.
  - Apps still have 9 `.Opacity(` calls, none new since round 19. No app uses `Dialog.FadeIn` (the apps' dialogs do not
    fade).
  - New: 29f7c2ce makes a disabled `ToggleSwitch` fade itself through `RenderOpacity` at 0.45, with `PaintBounds =>
    null`. Every frame it is on screen, not only during a fade, it draws a window-sized layer.
  - Headless, 1440×900 at 150 %: 1 disabled switch is 1 layer of 2.92 Mpx a frame (the whole 2160×1350 window); 6 are
    17.5 Mpx a frame; enabled switches draw 0 layers. On GL Skia keeps such a texture for the window's life.
  - Only Vesper uses `ToggleSwitch`, and never disabled. If a piece is built first, `ToggleSwitch`'s own bounds (the
    track plus its 3 px ring, plus the label's ink) is the small one.

EXAMINED, NOT WORTH IT:
- **Later cutoffs on item pages:** the shipped purge already freed page 6. The rest is 14 buffers (0.30 MB), DXGI 0.
- **Junction GL Skia cache across 10 theme switches, 10 commit moves and PageDown:** +0.05 MB.
- **Text blobs on the wheel:** unchanged from round 19 (Junction Commit 5.6 / 0 a frame; Vesper reader 2 / 0).

NEEDS THE USER:
- none

FILES (in `C:\Users\fredr\AppData\Local\Temp\claude\s\031310194617\scratchpad\r20-painting\`):
- **Probe:** `probe-r20.patch` (apply at 488c0b5e) and `LayerProbe.cs` (goes in `src\HultUI.Core\Rendering\`). The
  probe was reversed afterwards; the worktree is clean at 488c0b5e and the build server is shut down.
- **Real-window host:** `start\src\Script.cs` (new steps `cuts`, `layers`, `jthemes`), `start\pub.ps1`, publishes in
  `aot-change\`.
- **Harness:** `rw\common20.ps1`, `rw\hold1.ps1`, `rw\hold2.ps1`. Logs: `rw\h1.log`, `rw\h2.log`, `rw\runs\h1-*`,
  `rw\runs\h2-*`, `locks.log`, `gate.log`.
- **Headless:** `headless\` (new `Toggles` app and `repaint` walk), `headless.ps1`, `runs\hl-*.out.txt`, fixture
  `fx\jrepo`.
