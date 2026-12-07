SATISFIED: yes

**Method.** Worktree detached at 6bc153ee (SDK 11.0.100). I re-published round 20 step 4's NativeAOT scripted host for Aperture (fake library, 300 films) and Reel. It has `START_REST` and a new `purgeat` step: a purge cut after the last frame's FrameRendered, rounded down, with no frame drawn. It shows what any later cut could still take. Junction, Vesper, Meridian and Reel (no clip) ran on expert 8's shared publishes. Junction's "before" side was round 20's shared publish at 488c0b5e. Everything below is counts and bytes.

REVIEW: none. No objection to round 20's build or to main's 4 commits.
- **50b6d405, direct path: holds.** Aperture on 8-bit, 40 Downs on the Films grid, then Escape, 2 launches. First rest: Skia 658–660 res / 127.8 MB → 58 / 14.46 MB. DXGI local 186.36 → 74.36 MB (round 20: change 71.36–74.36, base 85.36–86.36). Private 388–389 → 275–277 MB.
  - `purgeat` after the rest takes nothing more (58 → 58).
  - The forced frame after it re-makes +7 res / 0.12 MB, the same as round 20. No frame at rest.
- **Aperture commits (c89f81c5, d1d72d3f, 670a7cfa, 58d2230e) on the GPU:** peak before the purge 658–660 / 127.8 MB, local 186.36, equal to round 20. The end state is identical, so the swapped kept page adds nothing to what the rest keeps. Frames: Digit2 13–18, 40 Downs 114, Escape 1.
- **44962470, Junction (no Tab binding of its own), head vs base, 2 launches a side alternated, 10 keys each:**

  | key | frames (head / base) | UI bytes a key (head / base) |
  |---|---|---|
  | Tab | 10 / 10 | 216 / 192 B |
  | Ctrl+Tab | 10 / 10 | 136 / 192 B |
  | Shift+Tab | 10 / 10 | 216 / 192 B |

  - Ctrl+Tab no longer moves the focus but still draws one frame a key. That is the input safety net (Junction's ordinary key handler runs), the known events-noop-input-frames rule, not this commit.
  - The phases are the same. No extra frame; free on the desktop.
  - Vesper binds Ctrl+Tab itself, so it is unaffected.
- **Tabs (5094e741, 4b51fab0, bdc17f67):** no app shows a Tabs strip (`Tabs.New` appears only in samples and the PerfSuite).
  - NativeAOT trims the control out of all five exes: "TabsElement" has 0 type-name hits in each, against 1 for VirtualListElement. That means 0 bytes, 0 frames and 0 events on the desktop.
  - 4b51fab0's `DragDropEvents.cs` change is doc comments only.
- **Reel playback, steady state:** median UI bytes a playing frame 0 B, the same as round 20 head and base. 30 fps clip: 90–93 frames in 3 s (one a video frame).

CANDIDATES: none clears a bar (see EXAMINED).

REAL WINDOW:
- **Desk, every hold:** both monitors attached, HDR on both, SDR white 240 nits.
  - All launches ran on the 4K OLED primary (DISPLAY2, 3840×2160, 150 %, 120 Hz). The 1440p (100 %, 120 Hz) was unused.
  - Timer 1/0.5/15.625 ms (Steam). The cursor was outside every window; no pointer was posted.
- **Holds:** 3 holds, 15 launches, 0 foreground takes, 0 nvlddmkm events, no stall or device-lost, the display kept awake.
  - h1: 168.3 s held after 0 s wait (gate failed, mean 29.5 %).
  - h2: 160.5 s after 262.8 s (gate failed, 37.2 %).
  - h3: 60.0 s after 117.9 s (gate passed).
- **Offscreen path (the lead), Aperture with `HULTUI_VULKAN_F16=1`** (scRGB at white scale 3, so the half-float offscreen), the same walk and Escape, 2 launches, identical:
  - The first rest leaves 104 res / 43.61 MB (from 667 / 150.26).
  - `purgeat` then takes 44 res / 6.91 MB more (→ 60 / 36.70). DXGI local 280.42 → 272.42 MB (−2.9 %).
  - The next frame re-makes +8 res / 0.19 MB (direct: +7 / 0.12), so no picture on screen was lost.
  - Only this forced mode shows it. By default the offscreen runs only while an HDR picture is on screen. A Back out of a player rebuilds the swapchain to 8-bit and draws the owed frame direct, so it takes the after-submit cut (SkiaVulkanRenderSurface.cs:565–598; SdlVulkanHost.cs:191–203, 1188–1194).
  - Reel paused on the PQ-tagged clip (F16 + offscreen): the purge 18 / 23.0 → 10 / 20.78 MB. `purgeat` → 8 / 20.78 MB (2 resources, <0.01 MB). SDR paused: 15 / 5.27 → 4 / 4.08, and `purgeat` takes nothing.
- **Rest, five apps** (after start, and after a short walk):
  - App threads wake 0.0–0.25 a second.
  - NVIDIA GL (Junction, Vesper, Meridian) 10.6–11.3 a second; Vulkan 8-bit (Aperture, Reel) 111–118 a second.
  - With F16 (forced, or a PQ picture paused): NVIDIA 207–218 a second, and the app 0.5 a second.
  - Aperture's 21–31 s window: 6.5 a second, one frame (139 KB). That is its known 30 s FirstSeasonLook frame and thread-pool work.
  - No frame at rest in any other app.
- **GPU memory at rest (DXGI local):**

  | app and state | local MB | notes |
  |---|---|---|
  | Junction, after 30 History Downs | 46.6 → 46.8 | non-local 19.4 → 25.4 |
  | Vesper | 39.1 | non-local 16.5 → 20.5 |
  | Meridian | 45.8 | |
  | Reel, no clip | 45.6 | its rest purge 9 → 6 res |
  | Reel, SDR paused | 261.3 | |
  | Reel, PQ paused | 404.6 | |
  | Aperture, 30 Downs, before the purge | 158.4 | after: 74.4 (h1) |

- **Pacing:** Junction and Vesper draw 1 frame a Down; Aperture's grid 2.85 a Down (its scroll); Reel 1 a video frame. No surplus frames.
- **Start-up** (one launch each, information only, no ranking):
  - First frame shown at 323–480 ms (Aperture 323–735, Reel 406–617).
  - GL apps: SDL_CreateWindow ~200 ms, which holds the GL driver load.
  - Vulkan apps: SDL_CreateWindow ~90 ms, then instance, device and surface ~148–154 ms; swapchain 9–10 ms; the first frame phase 33–53 ms.
  - Unchanged in shape since round 20.
- **F16 first present:** a forced-F16 window's first present takes 260–308 ms (8-bit: 4 ms). The first launch of a new exe also flushes for 231 ms (a per-exe pipeline compile; 15 ms on the next launch).
  - Reel's switch to scRGB on the PQ clip: first present after the switch 107 ms (round 20: 144).

WAITING, RE-RANKED:
- **gl-threaded-optimization-profile:** information only. No commit since round 20 touched the desktop GL path. GL apps rest at 10.6–11.3 NVIDIA wakes a second.
- **f16-held-drag-post-stall:** not run (not allowed). No commit touched F16 or the resize path; no new evidence.
- **vk-instance-extensions-once:** unchanged. `HasInstanceExtension` (SdlVulkanHost.cs:532) still enumerates on each of its calls in Init (lines 485–499). 7.1–7.4 ms is below the 10 ms bar. 50b6d405 did not touch Init; keep it for whenever Init is next touched.
- **f16-two-images-drag-hang:** unchanged lead; not run. F16 still builds x3 (today's trace: "1920x1140 x3 R16G16B16A16Sfloat"; 8-bit x2).
- **scratch-fixtures-thinned (with expert 8):** still true.
  - Round 19's `r19-apps\fx\jrepo` has 845 of 2,726 tracked files deleted; round 19's `r19-dotnet` jrepo is whole. Round 20's scratchpad (1 day old) is intact: `r20-apps\fx\jrepo` has 0 deleted, and its publishes keep their files.
  - New: a `git clone --no-hardlinks <fixture> <your folder>` gives a whole working copy from the object store (2,726 files, clean). It is simpler than copy-then-reset.
- **Question 87 (Reel's installer size):** the numbers hold. The Reel exe is 10,400,768 B (q87: 10,399,744), and the call sites are unchanged (MpvBackend.cs:162, 258).

EXAMINED, NOT WORTH IT:
- **A per-path rest cut for the half-float offscreen (the lead):**
  - Forced F16 only: −44 res / −6.91 MB Skia, DXGI local −8 MB (−2.9 %), below the 5 % bar.
  - Default use (a paused HDR clip): 2 resources, <0.01 MB.
  - A Back out of HDR already ends on a direct frame, so there is no real-app case.
  - A cut after the offscreen's flush cannot be told apart from the blit's submit at Skia's 1 ms granularity (round 20's guideline).
  - If it is ever wanted: SkiaSharp 4 has `GRContext.CheckAsyncWorkCompletion()`. Called at a frame's begin, it would let the frame before last's resources go before Present's start on both paths.
- **Pre-warming the F16/DXGI present path to remove the 107–308 ms first F16 present:** it is NVIDIA's DXGI path setup, and it stays for the process's life (HDR.md). Every launch would pay it: NVIDIA wakes 116 → 210 a second, and +143 MB local in a paused PQ Reel against SDR. The hitch lands once, when a film opens, inside mpv's own open time.
- **Ctrl+Tab still drawing a frame in Junction:** the input safety net through Junction's ordinary key handler (archive: events-noop-input-frames; modifier keys fixed in round 15). This belongs to painting/reactivity, not GL/Vulkan.
- **+24 B a plain Tab or Shift+Tab key, head vs base (216 vs 192 B):** round 20's list focus (680542a1) or 44962470. Noise-level.

NEEDS THE USER:
- none.

FILES (in `C:\Users\fredr\AppData\Local\Temp\claude\s\321629501168\scratchpad\r21-gl-vulkan\`):
- **Host:** `start\src\Script.cs` (with the `purgeat` step), `start\src\Program.cs`, `start\src\FakeFixture.cs`, `start\src\SafeOut.cs`, `start\Start.props`, `start\pub.ps1`, `start\pub-aot.log`. Publishes: `aot\Aperture\ApertureHost.exe` and `aot\Reel\ReelHost.exe` (6bc153ee, START_REST).
- **Driver:** `rw\common21.ps1` (the lock taken in `Invoke-Hold`; keep-awake inside the try that releases it), `rw\Driver.cs`, `rw\Driver13.cs`, `rw\Gate.cs`, `rw\TimerRes.cs`, `rw\Hdr.cs`, `rw\hold1.ps1`, `rw\hold2.ps1`, `rw\hold3.ps1`.
- **Analysis:** `rw\an21.py`, `rw\perframe.py`, `rw\an-h1.txt`, `rw\an-h2.txt`.
- **Data:** `rw\runs\h1-*`, `rw\runs\h2-*`, `rw\runs\h3-*` (`.out.txt`, `.startup.txt`, `.frames.csv`, `h*.jsonl`, `h*-windows.log`); `rw\h1.log` through `rw\h3.log`; `locks.log`; `gate.log`.
- **Fixtures and diffs:** `fx\slide50.y4m`, `fx\jrepo` (a clean clone); `d-50b6d405.diff`.
- **State:** the worktree is clean at 6bc153ee. Build servers are shut down and the temporary config folders deleted. Nothing of mine is running.
