# Round 20 survey, expert 3: GL and Vulkan

SATISFIED: no

**Method.** Worktree detached at 488c0b5e (SDK 11.0.100). I published my own NativeAOT scripted host (round 19 step 4's:
`skia`, `save` through in-process `Window.SaveFrame`, frame log) for:
- Aperture (fake library, 300 films) and Reel at 488c0b5e;
- Reel at 5dffc6c5 (the base).

Junction and Vesper ran on expert 8's shared head and base publishes. The real 30 s rest delay throughout
(START_REST_MS unset). Results are counts and bytes only.

REVIEW: no regression on the Windows desktop from round 19's build or main's 120 commits in my area. One objection to
d2fa02ee, raised by expert 2: I agree with it (see CANDIDATES).

**d2fa02ee on the desktop** (Vulkan on the 4K at 150 %, 2 launches):
- **Purges once:** one trace mark, 30.0 s after the last frame. Skia 127.8 MB in 658–660 resources → 14.5 MB in 58.
  DXGI local 186.36 → 74.36 MB (−60 %), non-local 36.56 → 24.56, private 410.0 → 274.6–286.7 MB (−30 %). At 150 % each
  poster's texture is 2.25× the size, so this is about 2.5× round 19's figure on the 1440p.
- **Stays quiet:** app threads wake 0.33–0.70 a second after the purge, against 0.62 before it. A 1.5 s bracket around
  the purge holds 92 UI-thread context switches, all inside the purge itself (6.3–6.6 ms, about 600 resources freed). It
  is one burst, not idle wakes.
- **First frame after it is clean:** a forced frame after the purge is byte-identical to the last one before the rest
  (SHA-256). Forward back to the grid re-uploads in one frame (+74 resources, +14.3 MB, non-local +11 MB of staging) and
  is byte-identical to the grid before the walk.
- **Reel paused past 30 s:** one purge, Skia 5.3 → 4.1 MB, DXGI unchanged. The frame after it is byte-identical. Base
  and head are the same.

**Main's commits, Windows cost** (checked by numbers in real windows, base 5dffc6c5 against head 488c0b5e):
- **c74e0563 (app lifecycle):** adds an SDL event watch that sees every event but returns at once for all but 4 types,
  which Windows never sends. The background gate is one type test a pass; the settle redraw runs only on Android or
  iOS. Junction and Vesper at rest: 0.00–0.20 app wakes a second on both sides. A 21-step width drag in and out: 20
  frames each way on both sides. Drag UI KB: Junction 336.0 / 379.1 head vs 333.6 / 376.2 base; Vesper 378.1 / 379.9 vs
  376.9 / 378.5. DXGI equal.
- **eaedaa35 (no poll sentinel):** guarded by `OperatingSystem.IsAndroid()`; the Windows loop is unchanged (GL rest
  wakes as above).
- **bf54834c (peak-rate pacing):** `PlatformRefreshRate` is null on the desktop, so pacing is unchanged.
- **af2f8aff (film frames, keep awake):**
  - Per video frame it adds 2–3 ancestor walks (`CoversItsWindow`) with no allocation.
  - The swap-interval change is Android only.
  - Reel playing SDR: 241 frames in 8 s on both sides, UI 17.2–17.9 KB per 8 s (about 73 B a frame) head vs 17.5–17.6
    base, app wakes 330–343 a second on both.
  - **Desktop behaviour change (a gain):** `SDL_HINT_VIDEO_ALLOW_SCREENSAVER=1` means a HultUI app no longer holds the
    display awake for its whole life, as SDL's default did. Only a playing film covering at least half its window does.
    That lets the user's OLED sleep.
- **8a328f55, 58452b2f, b1ca82e4, 05dff07a (TV HDR10 and frame-rate match):** behind an Android check or a null
  `HdrOutput` on the desktop. Reel playing a BT.2020 PQ clip on the 4K (F16 swapchain): DXGI local 406.18 MB on both
  sides, 241 frames on both, UI 18.5 vs 18.8 KB.
- **88eb8e9d (picture range from the output's parameters):** base read SDR, then HDR 10 ms later; head reads HDR once.
  Swapchain builds stay at 2 on both sides (8-bit, then F16).
- **mpv network commits:**
  - On Windows, d17e5dc9, 06f45a54, 3a7075b9 and 6aabfba2 add only one `protocol-list` read per player. Their https
    and HLS paths take only https URLs whose FFmpeg lacks TLS.
  - This libmpv's FFmpeg is a mingw build whose binary names schannel (likely its TLS). Aperture's server is plain
    http.
  - 85b5660f is Android only.
  - Cost: Reel's exe grows 7.40 → 9.93 MB (the HTTP and TLS stack). Private bytes at open: 456.6–457.0 MB head vs
    454.6–457.2 base, so within noise.
- **b3fcf7c1 (activation tokens):** Linux only. One static null read a poll; no app turns tracking on.
- **a31a13d1 (owned windows):** `ShowWithoutActivation` is off by default and no app sets it. My guard still held: 0
  foreground takes in 15 launches.
- **3ebf0cf1 (placement):** `MonitorFromWindow` replaces `GetDpiForWindow`. A second `SetWindowPos` happens only when a
  saved placement lands on another monitor.
- **ed9be797, d9bb9eca (GL ES path):** the GL ES attributes and interface, and Vulkan→GL, are Android only.
- **62f1341a (`RegisterFont`):** an empty list walk per window.

CANDIDATES:
- id: gl-vulkan-rest-cut-after-submit (expert 2's find; I agree)
  - what: cut the rest purge at the end of the last frame's own flush and submit, rounded down, instead of at Present's
    start rounded up (`RestPurge.TakeDue`; `_rest.Presenting` at SkiaVulkanRenderSurface.cs:565).
  - evidence:
    - **Expert 2** (Aperture, Vulkan, 4K at 150 %, Back as the last frame, 3 launches a side): the shipped first rest
      leaves 102 resources / 21.37 MB and DXGI local 85.36 MB. The fixed cut leaves 58 / 14.46 MB, local 73.36–74.36,
      private −11 to −13 MB.
    - **Mine:** when the last frame is a paint-only frame 20 s after Back, the shipped cut already reaches exactly 58 /
      14.46 MB and local 74.36 (2 launches). The frames after that state were byte-identical. So the fix's end state is
      one I have already checked.
    - **Mechanism:** with rounding up, Skia's cut lands up to 1 ms before Present starts. The previous page's pictures
      become purgeable in the last frame's own flush or submit, inside that millisecond or after it, so the first rest
      keeps them. No second rest comes until another frame is drawn.
  - real app: Aperture: browse the grid or an item page, press Back, leave the app. That is the most common way to
    stop. About 7 MB of Skia and 11–12 MB of DXGI local stay held for as long as the app rests.
  - expected: the retained-memory bar: DXGI local −13 to −14 %, private −11 to −13 MB (about −4 %).
  - cost: small; no API, no pixel change.
    - **Risk:** none to the frame after the purge. The last frame's own resources are still held by its in-flight
      command buffer when its submit ends. They become purgeable only at the purge's own completion check
      (`performDeferredCleanup` checks async work first, then cuts at now − ms), 30 s past any cut in [submit end,
      submit end + 1 ms). Nothing calls Skia on that surface between a frame's submit and the next frame (a probe's
      `SaveFrame` readback would). Expert 2 saw the same 6–7 resources re-made on both sides.
    - **GL:** unaffected (GL has no rest purge).
    - **`SizeRestPurge`:** uses the same rule. Measure it separately before changing it;
      `VulkanProbeTests.AfterSizeChangesRest_TheWindowKeepsOneStencil` guards it.
    - **Tests:** `RestPurgeTests` pins rounding up and needs an update. Add a VulkanProbeTests case where Back is the
      last frame before the rest.
    - **Owner:** expert 3 (the code and both test files are GL/Vulkan's), with expert 2's `r20-painting\probe-r20.patch`
      as the start and credit to expert 2.

REAL WINDOW:
- **Desk, every hold:** both monitors attached, HDR on both, SDR white 240 nits.
  - All 15 launches ran on the 4K OLED primary (DISPLAY2, 3840×2160, 150 %, 120 Hz).
  - The 1440p (DISPLAY1, 100 %, 120 Hz) was unused.
  - Timer 1/0.5/15.625 ms (Steam). The cursor was outside every window and no pointer was posted.
- **Holds:** 4 holds, 15 launches, 0 foreground takes, 0 nvlddmkm events, no stall, the display kept awake during each
  hold.
  - h1: 158.6 s held after a 188 s wait.
  - h2: 134.7 s after 286 s.
  - h3: 195.2 s after 114 s.
  - h4: 87.0 s after 249 s.
  - The gate failed at 17–23 % CPU in h1–h3 and passed in h4.
- **NVIDIA wakes:** Vulkan 111–127 a second at rest and 283–383 while playing; GL 10.5–12.9 at rest. App threads 0.0–0.7
  at rest.
- **Reel paused:** the UI thread wakes 3.4–7.4 times a second for the first 25 s of a pause, then 0.27–0.55. Base and
  head are the same, and NVIDIA's ~120 a second dwarfs it.
- **Vesper head in h3** showed +54 MB private and +59 MB working set from its first sample. An NVIDIA GLCache write (117
  KB) landed at its start: a one-time shader compile on a cache miss. Re-run in h4 (head, base, head): 102.7 / 103.6 /
  102.7 MB private at 3 s and 112.6 / 113.5 / 112.5 MB at the end, so the same.

WAITING, RE-RANKED:
- f16-two-images-drag-hang: unchanged lead. Not run, as required. No main commit touched the F16 image count
  (SkiaVulkanRenderSurface changed by 11 lines: `TrimMemory` and an `internal` flag). Today's F16 playback at default
  size: local 406.18 MB.
- f16-held-drag-post-stall: not run (not allowed); no new evidence.
- vk-instance-extensions-once: unchanged. `HasInstanceExtension` (SdlVulkanHost.cs:532) still enumerates per call, and
  no main commit touched Init. 7.1–7.4 ms is below the bar; it can ride with the rest-cut step only if Init is touched.
- gl-threaded-optimization-profile: information only. The desktop GL path is unchanged (the GL ES branch is Android
  only); Junction and Vesper GL drag frames and bytes equal base.
- Suite (a): low. Vulkan's NVIDIA ~111–127 wakes a second against the app's 0.3–0.7.

EXAMINED, NOT WORTH IT:
- **Reel exe +2.53 MB (HTTP and TLS stack, from MpvHttpStream and MpvLoopbackProxy):** disk only. Private at open
  differs by ≤2 MB, and the window-to-picture time for SDR is 133 vs 131–137 ms. Dropping it from the desktop build
  would need a feature switch, and the Windows path is deliberate.
- **The purge's 92-switch burst:** one-time, inside a 6.3–6.6 ms purge.
- **Reel's early-pause wakes (3.4–7.4 a second for 25 s):** NVIDIA Vulkan's ~120 a second dominates; the same as base.
- **88eb8e9d's later HDR read:** HDR became known 184 ms after the window was ready vs 161 ms on base (one launch each,
  inside mpv). There is no extra swapchain build; it is a correctness fix.

NEEDS THE USER:
- none. (FYI: af2f8aff's screen-saver change means desktop apps now let the display sleep unless a film plays.)

FILES (in `C:\Users\fredr\AppData\Local\Temp\claude\s\031310194617\scratchpad\r20-gl-vulkan\`):
- **Host:**
  - `start\src\Script.cs`, `start\src\Program.cs`, `start\src\FakeFixture.cs` (r19b4's), `start\Start.props`,
    `start\pub.ps1`.
  - Publishes: `aot\Aperture\ApertureHost.exe` and `aot\Reel\ReelHost.exe` (488c0b5e), `aot-base\Reel\ReelHost.exe`
    (5dffc6c5).
- **Driver:**
  - `rw\common20.ps1`: lock `Global\HultUI-r20-desktop`, the gate, `deskhdr.ps1`, keep-awake.
  - `rw\Driver.cs` (adds `KeepAwake`), `rw\Driver13.cs`, `rw\Gate.cs`, `rw\TimerRes.cs`, `rw\Hdr.cs`.
  - `rw\scenes20.ps1`, `rw\hold1.ps1` through `rw\hold4.ps1`.
  - Analysis: `rw\anb4.py`, `rw\an20.py`, `rw\cmpframes.py`.
- **Data:**
  - `rw\runs\h1-*` through `rw\runs\h4-*`: `.out.txt`, `.startup.txt`, `.frames.csv`, `.png` saved frames, `h*.jsonl`,
    `h*-windows.log`.
  - `rw\h1.log` through `rw\h4.log`, `locks.log`, `gate.log`.
  - `fx\slide50.y4m`.
  - Diffs: `d-window.diff`, `d-platform.diff`, `d-mpvbackend.diff`.
- **State:** the worktree is clean at 488c0b5e. Build servers are shut down. The jrepo copy and temp config folders are
  deleted. Nothing of mine is running.
- **For PERFORMANCE.md:** compare GL memory per exe only after a second launch; a GLCache write at start marks a
  shader-compile launch (+54 MB here).
