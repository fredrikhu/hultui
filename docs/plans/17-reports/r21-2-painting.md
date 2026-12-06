SATISFIED: no

REVIEW: none. Each commit below was checked on today's code (6bc153ee, detached; the worktree is clean again).
- **c89f81c5 (hero band) holds.** I re-ran round 20 step 1's headless hero probe at 6bc153ee against round 20's saved change and base runs: 46 scenes (7 windows and scales, 5 picture shapes, resizes across steps).
  - Against the change: frames are byte-identical (0 of 142.6 M colour bytes differ) and the kept hero bytes match (1440×900 @150 %: 5.96–11.94 MiB; 2560×1400 @150 %: 9.96–19.92 MiB).
  - Against the base: every differing pixel is 1 level off and inside the hero (0.001–0.051 % of a hero's bytes). The one exception is the approved zoomed stand-in while a two-step narrowing loads.
  - Re-cuts on resize: the hero asks once per 128-px width step crossed. A height-only or within-step resize asks nothing.
  - d1d72d3f's `AskAgain` asks with band 0, but only for kept Home or Library pages. Those never hold a hero (heroes exist only on Detail and Discover pages), so no whole hero is fetched again.
- **50b6d405 frees what it should after a keyboard Back.** Real window, both walk launches: Skia 658/127.82 → 58/14.46 MB, DXGI local 186.36 → 74.36 MB, non-local 36.56 → 24.56 MB. Six item pages: 109/36.62 → 58/12.14 MB, local 91.11 → 78.36 MB. These equal round 20's change side.
  - In-process cuts at flush1, submit, end and rendered, then a scratch purge, free 0 more.
  - The paint-only frame after the rest re-makes 7 resources (0.12 MB), then 10 (0.22 MB): no over-purge.
- **Main's Tabs commits (5094e741, 4b51fab0, bdc17f67) cost the desktop nothing.** No app builds a `TabsElement`: `Tabs.New` appears only in samples/PerfSuite and samples/Tabs, and Vesper's pane tabs are its own Box chips. 4b51fab0's `DragDropEvents.cs` change is comments only.
  - Headless sample strip (40 keyed tabs with icons, tooltips, close buttons, menus, moves, a scrolling strip with `LabelWidth`; 1440×900 @150 %):
    - Hover: 444 moves drew 118 frames (157 without icons; these are hover-state frames).
    - Render bytes: 0.00–0.03 KB a frame in every phase.
    - Opacity layers: 0 in hover, tooltip, wheel, keyboard, shrink and drop.
    - Drag: 1 frame a move, 0.2 KB a move; the ghost is a bounded 8.6 kpx layer a frame. The drop costs 24.9 KB.
    - Ctrl-free Right on the open tab: 4.0 KB a switch. Wheel: 1.8 frames and 0.7 KB a notch.
- **44962470** adds one modifier test per Tab key.
- **Round 20's other commits** (58d2230e, d1d72d3f, 670a7cfa, 680542a1, 34dc7caa, bcf61ca3, 8a9140a8, 51c6accf, 4c0fb610) show nothing on the paint path.

CANDIDATES:
- id: painting-aperture-trickplay-sheets
  what: Aperture keeps every trickplay sheet the scrubber preview ever asked for, decoded, in the count-bounded poster cache (400 entries), and still keeps them after the player closes. Keep only the latest 2 sheets of the film playing and drop all of them on `StopPlayback`, as `LetGoOfHeroes` already does for heroes.
  evidence:
    - Code: `PosterCache` is capped by count (`capacity = 400`, PosterCache.cs:104) and decodes every image whole to BGRA (`Decode`).
    - `TrickplayFrame` (ApertureApp.Preview.cs:78) asks a whole sheet through `_posters.Get`. Nothing ever drops a sheet: no `Drop` or `Retire` for sheets, and `StopPlayback` (ApertureApp.Player.cs:222) leaves them.
    - The preview card draws the sheet through `SourceRect` (VideoPlayer.cs:836), so a GPU window uploads the whole sheet as one texture.
    - Probe (`HL_MODE=trick`, headless, JIT): a 162-min film with Jellyfin's default trickplay (320-wide stills, 10×10 a sheet, one every 10 s: 972 stills, 10 sheets of 3200×1800 = 21.97 MiB each), previewed every 30 s from start to end:

      | Phase | Today | Prototype (keep 2) |
      |---|---|---|
      | Scrub, sheets held | 10, 219.7 MiB decoded | 2, 43.9 MiB |
      | Scrub, private | 31 → 269 MiB | 31 → 77 MiB |
      | Scrub back, sheet downloads | 0 | 8 |
      | Player left | 10 sheets, 219.7 MiB, private 269 | 0 sheets, private 36.5 |
      | After 100 / 200 / 300 more posters, private | 317 / 372 / 426 MiB | 92 / 152 / 208 MiB |
      | After 400 posters, private | 258 MiB (sheets pushed out) | 252.5 MiB |

  real app: Aperture's player, pointer moved along the scrubber to find a scene. Every film session with a scrub is a case. A sweep over a 2-hour film touches 8–10 sheets, 130–220 MiB decoded (16–22 MiB each). That stays for the rest of the session, since a 300-film grid walk asks only 322 posters. The GPU holds one texture per sheet drawn while the player shows, because a playing film never rests; this part is reasoned, not measured.
  expected: retained memory. Today a scrub leaves 219.7 MiB decoded when the player closes; with the prototype, 0 (about −218 MiB private at every later point, far past the ≥5 % bar). While playing: 219.7 → 43.9 MiB.
  cost: small. About 25 lines of app code; the prototype is in `proto-trickplay.patch`. No API change, no pixel change. Trade-off: scrubbing back over a dropped sheet downloads and decodes it again (8 downloads end to end); the card waits a frame or two, as on a first ask.
  - Expert 8 should read a real film's `TrickplayInfo` on the user's server first: the sheet geometry above assumes Jellyfin's defaults.

REAL WINDOW:
- **Desk:** the 4K OLED (3840×2160 at 150 %, 120 Hz, primary, HDR on, SDR white 240 nits) and the 1440p at 100 %, 120 Hz, to its left. Vulkan drew straight onto an 8-bit 2160×1350 MAILBOX swapchain, with no offscreen. Steam was running; timer resolution 1 / 0.5 / 15.625 ms.
- **Holds:** 1 hold (waited 161 s, held 121 s) with 4 launches: Aperture on NativeAOT with my probe, Vulkan, a fake library of 300 films, rest shortened to 10 s. 0 foreground takes, 0 nvlddmkm events. The idle gate failed (mean CPU 30 %), so these are counts only.
- **What the real window showed and headless cannot:** the rest-purge numbers under REVIEW above.
- **Layers:** 18–26 bounded layers over about 136 frames (2,500 px each, the disabled pager buttons), 0 unbounded. Paint-only frames allocate 0 KB in the render phase.
- **Item-page resize:** a framed 40-step drag from 2182 to 1582 px and back asked 10 heroes and cut each once (5 steps each way). Two size-rest purges (54.4 → 21.7 MB and 55.6 → 24.9 MB). Private went 175.5 → 301.3 MB during the drags and back to 179.4 MB at rest. Same fetch count as before c89f81c5.

WAITING, RE-RANKED:
- **painting-controls-paint-bounds:** still not worth building.
  - Apps still have 9 `.Opacity(` calls, and no change since 488c0b5e touches opacity or `PaintBounds` in src or apps.
  - The only faded subtree whose content changed (Vesper's Rename counter row) holds `NumericUpDown`s, which have bounds.
  - The new Tabs strip draws 0 opacity layers; its drag ghost is bounded (8.6 kpx a frame).
  - Aperture in the real window: 0 unbounded layers in 4 launches.

EXAMINED, NOT WORTH IT:
- **The half-float offscreen's rest still on the old cut:** that path runs only while an HDR picture shows (scRGB with SDR white above 1; `HdrPictureFollower` goes back to 8-bit otherwise), so it rests only over a paused HDR film. There it keeps only what the frame before the last drew and the last did not: at most one sheet texture (22 MiB) when the pointer has just left the scrubber. A cut after the submit already over-purged pictures still on screen on this path (round 20's failed first attempt).
- **Asking heroes only when a resize drag ends:** 10 fetches for a there-and-back drag over 5 steps, about +126 MB private for a moment. Not a regression, and resizing an item page is rare.
- **Render-phase bytes in Aperture's grid walk** (about 20 KB a frame, about 7.7 KB per new card): by round 20's attribution this is the VirtualList making rows inside the render phase, not drawing (expert 6's area). Paint-only frames allocate 0 KB.
- **Tabs paint cost:** see REVIEW; no app pays it.

NEEDS THE USER:
- none

FILES (in `C:\Users\fredr\AppData\Local\Temp\claude\s\321629501168\scratchpad\r21-painting\`):
- **Probes:** `probe-r21.patch` (apply at 6bc153ee, plus `LayerProbe.cs` into `src\HultUI.Core\Rendering\`) and `proto-trickplay.patch` (the prototype); both are reversed in the worktree.
- **Headless:** `hl\` (`Program.cs` with a request counter, `TabsProbe.cs`, `TrickProbe.cs`, projects `today\` and `proto\`), `hl.ps1`.
  - Hero runs: `hero-today\`, `hero-cmp-change-today.txt`, `hero-cmp-base-today.txt`.
  - Tabs: `runs-tabs-1.txt`, `runs-tabs-2.txt`.
  - Trickplay: `runs-trick-base.txt`, `runs-trick-base2.txt`, `runs-trick-proto.txt`.
- **Real window:** `start\` (host source, with resize steps framed by WM_ENTERSIZEMOVE/WM_EXITSIZEMOVE), `aot-change\Aperture\`, `rw\common21.ps1`, `rw\hold1.ps1`, `rw\h1.log`, `rw\runs\h1-*`, `locks.log`, `gate.log`.
