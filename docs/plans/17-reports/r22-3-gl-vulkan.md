# Round 22 survey, expert 3: GL and Vulkan

Measured on 08dc19a8 (main e0a88fe8 merged in as dfba377b, plus the archive move).

SATISFIED: no

**Method.** I worked in my worktree, detached at 08dc19a8 (SDK 11.0.101), and left it clean at that commit; the
prototype was taken back out by reverse edit.

- **Own probe host:** `ReelHost`, a NativeAOT build of Reel as its `Program.Main` builds it: Vulkan, display-colour
  events, the real mpv backend through `HULTUI_MPV_PATH`, round 21's guards in process. It adds input-script steps
  `probe.*`, `gc.*` (aggressive GC), `purgeat.*` and `done`. Each writes Skia's cache (resource count and MB), private
  bytes, working set, threads, handles and DXGI local/non-local.
- **Other apps:** expert 8's shared hosts and launcher.
- **Clips:** 3 generated 640×360 y4m clips, 4 s each. Named `.mkv` so Reel's playlist lists them.
- Counts and bytes only.

REVIEW: none. Round 21's build touched no GL, Vulkan or media code. Main's commits in my area that I checked and found
free on the desktop:

- **3f673f41 / 6adc1e63 (SkiaSharp 4.158.1, cdecl):**
  - On x64 cdecl is the platform default, so the code is the same.
  - Reel playing (Vulkan): median UI bytes a frame 0 B, the same as round 21.
  - Reel with no clip: DXGI local 45.55 MB (round 21: 45.6). The rest purge goes 11 → 6 resources (round 21: 9 → 6).
  - GL apps at rest match round 21 (see REAL WINDOW).
  - Size only: libSkiaSharp is +92 KB (13,138,744 → 13,230,432 B) and libHarfBuzzSharp +460 KB (2,187,104 → 2,646,880
    B), about +0.55 MB an install.
- **848be0b2 (notifications):**
  - No desktop app configures or uses `Notifications`; only Aperture.Android does.
  - Start-up pays only `Notifications.ApplicationStarted()`: one lock and null fields. It never makes the notifier, so
    no COM/WinRT activation, no registry write and no thread.
  - At rest the app threads wake 0.13–0.30 a second.
- **91046887 (films taken off by SetRoot or an overlay's close):**
  - Every app calls `SetRoot` once at start, and neither Reel nor Aperture plays a film in an overlay. Their films
    leave by unmount, as before.
  - The new release walk is two field checks when nothing claims; one walk over the claimants otherwise.
- **79877fbd (mpv proxy):** one pending read per proxied HLS request. Nothing per frame.
- **91ad73a3 (HULTUI_WINDOW_DISPLAY):** one environment read at window creation.
- **97b9160a (Wayland file drags, reasoned only):**
  - Windows pays one static null check a pump.
  - On Wayland, once Vesper arms it, a second pointer's motion events dispatch to empty handlers inside the pump. SDL
    already wakes for those motions, so there is no extra wake.
  - The reader thread lives only during a drag.
- **Smaller ones:**
  - 405d0479: `InvokeOnMainThread` does the same pattern match as before.
  - 16baa660: no app uses the dotted underline.
  - f7165081: a null check a pass when unset.
  - e7a5f540 / 1caf8101: one empty loop per file load.

CANDIDATES:

- id: media-scrub-source-leaks-mpv
  what: Reel's scrubber-still source, `MpvFrameSource.OpenAsync`, makes a new mpv core with `mpv_create` for every
  file opened and never destroys the previous one, so each file change leaks a whole paused mpv instance for the
  process's life.
  evidence:
  - Code: MpvFrameSource.cs:42 overwrites `_handle` with no `mpv_terminate_destroy`. `ScrubPreviewCache.Start`
    (ScrubPreviewCache.cs:99–119) calls `_source.OpenAsync` on the same source for every file. `Stop()` only cancels;
    `Close()` runs only in `Dispose`. Present since 9104f055 (2026-09-25).
  - Walk: real Vulkan window on the 4K. 12 N/P keys 2 s apart, then the folder rolls on twice: 14 file changes, 15
    files opened. Readings after an aggressive GC, at rest:

    | reading | base (08dc19a8) | prototype fix | change |
    |---|---|---|---|
    | threads | 87 | 31 | −56 (4 a file) |
    | handles | 632 | 562 | −70 (5 a file) |
    | working set | 413.9 MB | 277.5 MB | −136.4 MB (−33 %) |
    | private bytes | 643.0 MB | 511.2 MB | −131.8 MB (−20 %) |
    | DXGI local | 273.3 MB | 275.3 MB | the same |

  - Repeats: hold 1's base run ended the same (87 threads, 426 MB working set, 646 MB private). Per file, threads rise
    4 and working set about 10 MB.
  - Thread list at rest on base: mpv's `core`, `demux`, `worker` and `vo` ×16 each, against ×2 with the fix. They
    sleep, so there are no extra wakes: 121.8 against 122.5 a second.
  - About 9.4 MB private a leaked instance, about one second of this raw clip's packets (30 × 345.6 KB = 10.4 MB),
    which matches mpv's 1 s demuxer readahead.
  - Each leaked core keeps its file open. An exclusive open at rest failed on clip1 and clip2 (not playing) on base,
    and only on clip3 (playing) with the fix. A user cannot delete or move a watched episode while Reel runs.
  real app: Reel playing a folder of episodes. Every file change leaks one instance: N or P, PageUp or PageDown past a
  chapter end, a file's end rolling on, Ctrl+O, or a second launch handing over its file. A season watched in one
  evening is 10–20 files: 40–80 threads and about 100–200 MB working set on this small clip. A compressed 4K film adds
  a paused software HEVC decoder per instance (`hwdec=no`, reference frames at about 25 MB each); not measured, because
  this machine has no encoder to make such a clip.
  expected: Retained memory: a leak closed in open/close cycles. Here −20 % private and −33 % working set after 14
  files, growing with every file, plus 4 threads and 5 handles a file. Rest wakes do not change.
  cost: small, no API, no pixels. Prototype: in `OpenAsync`, `Close()` before `mpv_create`, under one lock shared with
  `GrabAsync`'s body. The lock is needed because the cancelled run may still be inside a grab on the old handle (the
  same race exists today; it seeks the new handle). A grab notices cancellation within 50 ms (`Pump`). Optionally
  document on `IScrubFrameSource` that a second open replaces the first. A test needs libmpv: there are no
  MpvFrameSource tests today. A Reel test through the `ScrubFrameSource` seam would only pin the call pattern.

REAL WINDOW:

- **Desk, every hold:** both monitors attached, HDR on both, SDR white 240 nits. All launches ran on the 4K OLED
  primary (3840×2160, 150 %, 120 Hz); the 1440p was unused. Timer 1/0.5/15.625 ms (Steam). No pointer steps; the real
  cursor stayed outside.
- **Holds:** 3 holds, 10 launches, 0 foreground takes, no device-lost, TDR or stall.
  - h1: 118 s after 0 s wait, gate passed.
  - h2: 156 s after 0 s wait, gate passed.
  - gl-h3 (shared launcher): 160 s after 516 s wait, gate passed.
- **Rest, five apps, against round 21:**

  | app | DXGI local MB | NVIDIA wakes/s | app thread wakes/s | frames at rest |
  |---|---|---|---|---|
  | Junction, after 30 History Downs | 46.74 → 47.32 (round 21: 46.6 → 46.8) | 10.1 | 0.20 | 0 |
  | Vesper | 39.14 (round 21: 39.1) | 9.8 | 0.30 | 0 |
  | Meridian | 45.77 (round 21: 45.8) | 9.5 | 0.13 | 0 |
  | Aperture, sign-in page, Vulkan | 57.36 | 111.2 | 0.14 | 0 |
  | Reel, no clip | 45.55 (round 21: 45.6) | 111.4 | 0.47 | 0 |

  - Junction non-local 19.88 → 25.36 MB after the walk (round 21: 19.4 → 25.4); Vesper non-local 16.53 → 18.03 MB.
  - Pacing: Junction draws 1 frame a Down (30 for 30), Vesper 1 a Down (20 for 20, median 0 B a frame).
- **Reel after a film:** NVIDIA's `nvcuda64` adds 2 threads at about 10 wakes a second and keeps them while a player
  exists: 122 against 112 a second with no clip.
- **Trickplay (expert 2's numbers, with expert 3):** b1ee48fa holds on the GPU (Vulkan direct path; details in
  r22-2).
  - With the player shown after hovering all 9 sheets, DXGI local is 112.42 MB, against 243.67 with the fix emulated
    away.
  - One 3200×1440 sheet is a 17.58 MiB texture (+18.75 MB local).
  - Back frees both sheets and their staging on the next frame (local 68.36 MB), with no rest purge needed. No
    candidate.

WAITING, RE-RANKED:

- **gl-threaded-optimization-profile:** information only. The desktop GL surface is unchanged since round 20; GL apps
  rest at 9.5–10.1 NVIDIA wakes a second.
- **f16-held-drag-post-stall:** not run (not allowed). No commit touched F16 or the resize path (SdlVulkanHost.cs and
  SkiaVulkanRenderSurface.cs unchanged since 50b6d405).
- **vk-instance-extensions-once:** unchanged. `HasInstanceExtension` at SdlVulkanHost.cs:532 still enumerates on each
  call at lines 485–499. Its 7.1–7.4 ms is below the 10 ms bar; keep it for when Init is next touched.
- **f16-two-images-drag-hang:** not run (its drag never run); unchanged lead.
- **Suite scenarios (a), an idle Vulkan window's wakes:** keep, low. Reel and Aperture rest at 111.2–112.1 a second,
  NVIDIA's four polling threads, the same as round 21's 111–118. Still useful only as a gated UiTests guard.

EXAMINED, NOT WORTH IT:

- **nvcuda64's 2 threads at about 10 wakes a second after a film:** NVIDIA's CUDA runtime, loaded while a player
  exists (mpv's `auto-safe` hwdec probing or the zero-copy path). They stay with the player and app code cannot unload
  them.
- **A per-file thread or GPU leak in MpvBackend itself:** none. With the scrub-source fix, threads (31) and handles
  (562) return to start-up levels, and DXGI local is flat at about 275 MB over 14 file changes.

NEEDS THE USER:

- none.

FILES (in `C:\Users\fredr\AppData\Local\Temp\claude\s\844325398871\scratchpad\r22-gl-vulkan\`):

- **Host:** `reelhost\ReelHost.csproj`, `reelhost\Program.cs`.
- **Publishes:** `aot\Reel\ReelHost.exe` (base), `aot\ReelFix\ReelHost.exe` (the prototype).
- **Prototype:** `proto-mpvframesource-close.patch` (taken back out of the worktree).
- **Clips:** `mky4m.py`, `fx\clips\clip{1,2,3}.mkv` (y4m); fixture repository `fx\jrepo`.
- **Driver:** `rw\common22.ps1`, `rw\Driver22.cs` (a timed pump for round 21's `Driver.cs`), `rw\hold1.ps1`,
  `rw\hold2.ps1`, `rw\hold3.json`, `rw\an22.py`.
- **Logs:** `rw\h1.log`, `rw\h2.log`, `rw\locks.log`, `rw\runs3\holds.log`.
- **Data:** `rw\runs\h1-*`, `rw\runs\h2-*` (`.out.txt`, `.samples.txt`, `.frames.csv`, `.gpu.txt`, `.stderr.txt`) and
  `rw\runs3\gl-h3-*`.
- **State:** the worktree is clean at 08dc19a8, and the build servers are shut down. Nothing of mine is running.
