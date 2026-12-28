# Graphite spike

**Status, 2026-11-18. Verdict: no-go on SkiaSharp 4.156.** Skia's Graphite backend can draw
everything HultUI's Vulkan renderer draws, and the probe shows it doing so on the production host.
But SkiaSharp's binding drops the three things Graphite would have fixed, the steady frame time is a
wash (27 % faster on paths and images, 49 % slower on dense text, level on the rest), and the first
frame is 60 to 180 ms slower whenever the GPU driver's shader cache is cold. A port would be as
large as the Vulkan renderer was, for no measured gain. Revisit when SkiaSharp binds the missing
pieces ([What would change the answer](#what-would-change-the-answer)).

**Since then.** HultUI has moved to SkiaSharp 4.158.1 (2026-12-12). Its `SkiaSharp.dll` declares no
Graphite type, function or member that 4.156.1's does not (names compared 2026-12-28), so nothing
listed as missing below has been bound. Its C shim was not read again, nor the measurements repeated.

**The probe is not in the repository.** This report was written on a branch that was never merged,
and only the report was brought over (2026-12-28). Where it says `GraphiteProbe`, it means that
branch's `spikes/GraphiteProbe`; [How it was measured](#how-it-was-measured) says what a new one needs.

The question came from plan 18 (`docs/plans/18-major-dependency-upgrades.md`), which named Graphite
"the real upside" of SkiaSharp 4 and left it for a plan of its own, to be decided by measurement.

**Sources read:** SkiaSharp `v4.156.1` (`binding/SkiaSharp/Gpu/Graphite/*`, the generated C API),
its Skia fork `mono/skia` at `712ea097` (`src/c/sk_graphite*.cpp`, `include/gpu/graphite/*`,
`src/gpu/graphite/vk/*`), and the exports of the `libSkiaSharp.dll` in the 4.156.1 package (47
`sk_graphite_*` functions). **Measured on** Windows 11, RTX 4080, NVIDIA 610.88, i7-14700K pinned
to its performance cores, with `GraphiteProbe`.

## The three Ganesh limits

Skia's C++ Graphite API has an answer to each one. SkiaSharp's C shim passes none of them through.

| Limit today (Ganesh) | Graphite in Skia (C++) | Graphite in SkiaSharp 4.156 | Lifted? |
|---|---|---|---|
| **Acquire waits on a fence.** No `GRBackendSemaphore` or `GRFlushInfo`, so nothing can hand Skia the acquire semaphore. | `InsertRecordingInfo::fWaitSemaphores` and `fSignalSemaphores`. | `sk_graphite_insert_recording_info_t` carries only the recording, target surface, translation and clip. `SKGraphiteSubmitInfo` is `Sync`, `MarkBoundary` and `FrameID`. | **No** |
| **A kept target needs the host to put its layout back.** Skia cannot be told the image went to `PRESENT_SRC_KHR`. | `InsertRecordingInfo::fTargetTextureState` (Graphite moves the image to present itself) and `BackendTextures::SetMutableState`. | Neither is bound. `SKGraphiteBackendTexture.CreateVulkan` takes a layout once, at wrap time. | **No** |
| **No persistent program cache**, so start-up compiles shaders. | `ContextOptions::fPersistentPipelineStorage`, and `PrecompileContext` for compiling ahead. | `SKGraphiteContextOptions` has five fields: `DisableDriverCorrectnessWorkarounds`, `GpuBudgetInBytes`, `InternalMultisampleCount`, `RequireOrderedRecordings`, `SetBackendLabels`. | **No** |

**The layout limit was proved, not just read.** The probe keeps one Graphite surface per swapchain
image, as production keeps Ganesh render targets, and needs the host's
`TransitionAcquiredImage` barrier for the same reason. With `--no-transition` the validation layer
reports `VUID-vkCmdDraw-None-09600` 20 times in 60 frames: Graphite expects
`COLOR_ATTACHMENT_OPTIMAL` and the image is `UNDEFINED`. With the barrier, it reports nothing.

**Graphite also submits through the host's `vkQueueSubmit` hook** (`VulkanCommandBuffer.cpp` calls
`vkQueueSubmit`, not `vkQueueSubmit2`), so the acquire barrier rides in Graphite's batch exactly as it
rides in Ganesh's. The same hook could carry the acquire *semaphore* too, on either backend, with no
help from Skia. It is worth the fence's 6 µs a frame (`docs/design/HDR-LOG.md`), so it is a note,
not a follow-up.

## Can it draw what we draw?

Yes, with changes in our code for most items. The probe draws through HultUI's own
`SkiaRenderContext`, so text goes through the text pipeline and `NativeTextBlob`, polygons and
polylines through `NativePath`, and images through `SkiaImageSource`. Each scene was captured on
both backends and compared channel by channel (1280x800, 3,072,000 channels).

| What | Graphite | Evidence |
|---|---|---|
| 8-bit BGRA swapchain | Yes, once the swapchain has `INPUT_ATTACHMENT` usage | Graphite refuses to wrap a colour target without it (`VulkanCaps::getTextureUsage`). Production's usage is `0x17`; the probe's branch added `0x80` through an internal setting on `SdlVulkanHost`, which `main` does not have. |
| Text through `NativeTextBlob` | Yes | `sk_canvas_draw_text_blob` is a canvas call and works on any backend. The dense text scene is **identical: 0 channels differ.** |
| Paths through `NativePath` | Yes | Also canvas calls. The mixed scene (gradients, polygons, polylines, dashed borders, rounded clips, opacity layers, rotations, images) differs only on anti-aliased path edges: 2,897 channels by more than 8, most 118. The two backends render paths differently. |
| Tiles (rounded rects, borders, shadows, text) | Yes | 16 channels differ by more than 2, most 3. |
| scRGB half-float swapchain, 0..1 offscreen, SkSL white-scale blit | Yes | Matches Ganesh to rounding: 16 channels by more than 8, most 12 (Ganesh's capture reads the offscreen, Graphite's the swapchain divided by the white scale). But `DrawSurface` copies: a Graphite snapshot is always a full copy (`Surface::onNewImageSnapshot`), and `SkSurfaces::AsImage`, which is not, is unbound. Wrapping one backend texture as both a surface and an image (`--blit=alias`) avoids the copy; the offscreen's draws then need a recording of their own to run first. |
| mpv's interop image (a shared `VkImage` filled by GL) | Yes, **but upside down** | `GlFill` lends the host's shared image, clears it from the hidden GL context, and draws it: colours and timing match Ganesh. Graphite's wrap functions have no surface origin, so a bottom-left GL frame comes out flipped. The renderer would flip at draw time, or ask producers for top-down frames (mpv has `MPV_RENDER_PARAM_FLIP_Y`). The wrap needs no `VulkanAlloc` for a borrowed image, which the C shim does not pass. |
| Raster images (`SkiaImageSource`) | Only through an image provider | Graphite's default provider draws **no** raster image (`DefaultImageProvider` returns null). SkiaSharp's `SKGraphiteImageCache` is a 256-entry LRU keyed by `UniqueId`, called back from native code on every image draw, and it keeps uploads after the image is disposed. Production's disposed-image purge (`DisposedImagePurge`) would need a provider of our own. |
| `SaveFrame`, the offscreen capture | Not as written | Graphite has no synchronous `ReadPixels` outside Skia's test builds (`Device::onReadPixels`). `SkiaFrameCapture.Copy` would move to `SKGraphiteContext.RequestReadPixels` and a wait. The host's own copy of the swapchain image (`ReadAcquiredImage`) works unchanged, and the probe's captures use it. |

**Validation.** With `VK_LOADER_LAYERS_ENABLE=*validation*` and `VK_LAYER_VALIDATE_SYNC=1`, each
run's log file was created and stayed empty for both backends on tiles, mixed, video, F16 through
`DrawSurface` and F16 through the alias. The `--no-transition` control above is what shows the layer
was loaded and checking layouts. No synchronisation-specific control was run.

## Measurements

Each run is its own process, idle-gated (total CPU under 12 % before it starts), alternating
backends, five rounds of 2,000 steady frames after five warm-up frames. Each frame repaints the whole
1280x800 window with one item changed, as the perf suite's paint rows do. MAILBOX, uncapped: the
acquire waits about 5 µs, so the frames are CPU-bound. The NVIDIA driver's own disk cache is warm.
Medians of the five runs' medians:

| Scene | Swapchain | Backend | Context ms | 1st frame ms | Record ms | Submit ms | Frame ms | p99 ms | B/frame | Private MB |
|---|---|---|---|---|---|---|---|---|---|---|
| tiles | 8-bit | Ganesh | 13.4 | 45.9 | 0.624 | 0.088 | **0.737** | 1.143 | 0 | 106 |
| tiles | 8-bit | Graphite | 10.3 | 47.4 | 0.353 | 0.350 | **0.711** | 1.090 | 104 | 113 |
| text | 8-bit | Ganesh | 13.1 | 38.0 | 0.240 | 0.074 | **0.332** | 0.643 | 0 | 103 |
| text | 8-bit | Graphite | 10.3 | 39.8 | 0.325 | 0.168 | **0.495** | 0.853 | 104 | 108 |
| mixed | 8-bit | Ganesh | 13.1 | 56.4 | 0.517 | 0.092 | **0.629** | 0.973 | 1,092 | 127 |
| mixed | 8-bit | Graphite | 10.6 | 65.1 | 0.245 | 0.208 | **0.462** | 0.752 | 1,821 | 169 |
| tiles | F16 scRGB | Ganesh | 13.1 | 149.5 | 0.681 | 0.161 | **0.866** | 1.263 | 0 | 152 |
| tiles | F16 scRGB | Graphite, `DrawSurface` | 10.7 | 148.8 | 0.435 | 0.385 | **0.839** | 1.237 | 104 | 158 |
| tiles | F16 scRGB | Graphite, alias | 10.4 | 151.0 | 0.461 | 0.391 | **0.858** | 1.235 | 208 | 158 |
| video | 8-bit | Ganesh | 12.9 | 103.1 | 0.683 | 0.083 | **0.770** | 1.152 | 672 | 117 |
| video | 8-bit | Graphite | 10.7 | 103.5 | 0.415 | 0.330 | **0.752** | 1.112 | 776 | 126 |

*Video* is the tiles with a 640x360 GL-filled interop image over them, every frame; its first frame
includes making the hidden GL context (about 104 ms on either backend).

*Record* is from the acquired image to the end of the scene's draw calls; *submit* is the rest of
`Present` (Graphite's snap, insert and submit; Ganesh's flush and submit; the host's present).
*Context* is the Skia context's creation; *1st frame* includes Skia's shader and pipeline work.
The five runs of each row agree within a few per cent.

**Frame time is a wash.** Graphite records draws more cheaply and pays it back at submit, which
includes the snap that turns the recording into GPU work. Net: 27 % faster on the mixed scene, 3 %
faster on tiles, level on F16 and video, and **49 % slower on dense text**. Text is most of what
HultUI windows draw: Aperture's poster grids carry titles, and the GL apps (Junction, Vesper,
Meridian) would meet the same cost if Vulkan ever became the default. The differences are 0.02 to
0.17 ms a frame either way.

**Start-up is worse.** With the driver's cache warm, Graphite's context is about 3 ms cheaper to
make, and its first frame is the same on tiles, text, F16 and video and 9 ms slower on the mixed
scene. **With the driver's cache cold it is 60 to 180 ms slower everywhere but text.** That is a
first launch, a driver update, or a scene the user has not shown before. Measured by pointing the
driver's disk cache at an empty folder for every run (`__GL_SHADER_DISK_CACHE_PATH`, which NVIDIA's
Vulkan driver honours on Windows; `__GL_SHADER_DISK_CACHE=0` does nothing there). Three rounds,
alternating:

| Scene | Swapchain | Ganesh context ms | Graphite context ms | Ganesh 1st + 2nd frame ms | Graphite 1st + 2nd frame ms |
|---|---|---|---|---|---|
| tiles | 8-bit | 13.4 | 17.4 | 94 + 1 | **156** + 1 |
| text | 8-bit | 13.3 | 16.8 | 52 + 1 | 54 + 2 |
| mixed | 8-bit | 12.8 | 17.1 | 127 + 21 | **308** + 2 |
| tiles | F16 scRGB | 13.4 | 17.2 (`DrawSurface`), 17.0 (alias) | 204 + 2 | **268** + 2, **273** + 2 |
| video | 8-bit | 13.1 | 16.8 | 158 + 2 | **223** + 2 |

The likely cause, not profiled: Graphite keys each pipeline on the render step and the paint
together, and without extended dynamic state or pipeline libraries (below) it builds more of them,
each compiled in full. The steady frame times of these cold runs match the warm ones.

**Allocations.** Production's steady frames allocate nothing (`FrameAllocationTests`); the probe's
Ganesh runs confirm 0 bytes on tiles, text and F16. Through SkiaSharp, Graphite allocates 104 B a
frame for the managed `SKGraphiteRecording` that `Snap` returns (208 with the alias, which snaps
twice), plus about 90 B per raster image drawn, from the image provider's callback. Both could be
routed around with direct C calls, as `NativeTextBlob` and `NativePath` do. (The mixed scene
allocated 1,092 B a frame on Ganesh too, in HultUI's own drawing of its dashed borders; fixed since,
see `MixedDrawAllocationTests`.)

**Memory.** 5 to 9 MB more private memory on the simple scenes and video, 42 MB more on the mixed
one. The source of the 42 MB was not isolated.

## What a port would take

The probe's `GraphiteSurface` (about 400 lines) covers the frame, kept targets, the scRGB offscreen
and the interop. Production would also need:

- **Host:** `INPUT_ATTACHMENT` in the swapchain usage, checked against each platform's
  `supportedUsageFlags` (only this NVIDIA driver was checked).
- **Renderer:** a flip for bottom-left GPU frames; an image provider of our own, tied to
  `SkiaImageSource` disposal; asynchronous readback for `SaveFrame` and `PresentCapturing`; the
  scratch and size-rest purges rewritten, since SkiaSharp's Graphite context offers only
  `FreeGpuResources`, `PerformDeferredCleanup` and `CurrentBudgetedBytes`; the gamma-2.2 and scaled-space
  paths; resizes and over-allocated drag swapchains; direct C calls to keep frames allocation-free.
- **Tests:** the Vulkan UI tests, goldens and allocation tests for a second Vulkan backend.

None of it removes the fence, the host's layout barriers or the start-up compiles.

## What would change the answer

Measure again when SkiaSharp (or a native shim of our own beside libSkiaSharp) binds:

1. **`VulkanBackendContext::fVkExtensions` and `fDeviceFeatures2`.** SkiaSharp's
   `sk_graphite_context_make_vulkan` leaves both null, so Graphite sees a bare Vulkan device: no
   extended dynamic state (more pipeline variants), no graphics pipeline libraries (slower cold
   compiles), no driver properties for its correctness workarounds. So these numbers are Graphite
   without the features it would use on this GPU, and this change is the one most likely to move
   them, start-up first.
2. **`ContextOptions::fPersistentPipelineStorage`**, and `PrecompileContext`.
3. **`InsertRecordingInfo::fTargetTextureState`, `BackendTextures::SetMutableState` and the
   semaphores.** With them Graphite would move the image to `PRESENT_SRC_KHR` and signal the present
   semaphore in its own submit, and could be told the image's layout at acquire, so the host's
   present-transition submit and its acquire barrier could both go.
4. **`SkSurfaces::AsImage`**, for the offscreen blit without the alias.

If 1 and 2 bring Graphite's text and first frame level with Ganesh, the port becomes a question of
those gains against the work above. Until then, Ganesh stays.

## How it was measured

A new probe needs what this one had:

- **The production host, not a copy of it.** The probe built an `SdlVulkanHost` and drew with HultUI's
  `SkiaRenderContext`, through `InternalsVisibleTo` in `HultUI.Platform.SDL3` and
  `HultUI.Rendering.Skia`, with `INPUT_ATTACHMENT` added to the swapchain's usage.
- **One process a run**, pinned to the performance cores, started only when the machine is idle, the
  two backends alternating. Warm: 5 rounds of 2,000 frames. Cold: 3 rounds of 1,000 frames, each with
  `__GL_SHADER_DISK_CACHE_PATH` set to a new empty folder.
- **Windows that never take the foreground.** SDL's activate-when-shown hint was off, the window got
  `WS_EX_NOACTIVATE` before it was shown, and a watcher ended the run with exit code 5 if it came to the
  front. None did.
