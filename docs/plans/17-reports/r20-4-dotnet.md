# Round 20 survey, expert 4: .NET runtime

SATISFIED: no

Set-up: detached at 488c0b5e (SDK 11.0.100). The base is a `git archive` of 5dffc6c5 in my folder (`r20-dotnet\base`),
built with `-p:EnableSourceLink=false`. My Reel base publish is byte-identical to expert 8's (7,745,024 B). I made one
prototype edit in the worktree and reversed it by edit; `git status` is clean. Build servers are shut down, temp config
folders are deleted and nothing is left running. Numbers below are bytes and counts only. Headless numbers are JIT.

REVIEW: one objection, to **d3a18814**: the kept page shows blank pictures after the poster cache's count cap disposes
them (candidate 1). Its retained memory is bounded: one page. Every other commit I checked is free on the desktop, as
follows.

- **Round 19's build:**
  - **3132bead:** each picture download gets one `CancellationTokenSource(TimeSpan)`, disposed, about 0.15 KB. The
    prune runs as a post-frame callback, asked for by each app build while waits are left. It uses a cached delegate
    and reuses its HashSet and List: 0 B at rest. It is safe on NativeAOT.
  - **43e92a52:** the `InputActivity` handler costs one delegate call and 0 B per input event. Each idle check (after a
    big walk only) costs one `Task.Delay` + `ContinueWith` + closure, about 0.3 KB.
  - **d3a18814 retention:**
    - The app holds at most one page, because `KeepPage` drops the old one first.
    - It is dropped on sign-in or sign-out (Connect.cs:170, ApertureApp.cs:750, `ResetHistory`) and on a scale change
      (`OnWindowResize`).
    - It is dropped on a theme change (`IsStale`, at the next build) and on a refresh or a played film (the data
      generation moves).
  - **7578917c / 3b324619 / cf499fa8:** fine. Per-file diffs read on show stay in the load's dictionary
    (JunctionApp.Changes.cs:340) until the next load. That is O(files viewed), and any reload resets it.
- **Main's commits, sizes.** Measured with the sizes probe, base → now:
  - every `Element` +8 B (f9907e4e's `_textInput`), for example Box 600 → 608 B and Text 672 → 680 B;
  - `TextInputElement` 760 → 792 B, `SliderElement` 672 → 688 B;
  - `Window` 1,064 → 1,376 B (once per window), `Application` 192 → 224 B, `FocusManager` 40 → 48 B;
  - pointer events +8 B each (22932136: PointerMove and PointerDown 64 → 72 B; Up, Enter, Leave and Click 56 → 64 B).
- **Main's commits, per event.** Headless Vesper on 1,000 files, UI-thread bytes per event plus one frame, base → now:

  | Event | Base | Now |
  |---|---|---|
  | Mouse move inside a row | 40 B | 40 B (only the input record) |
  | Mouse move across rows | 457.4 B | 460.2 B |
  | Wheel notch | 9,860 B | 9,920 B |
  | Click on a row | 18,694 B | 18,866 B (+0.9 %) |
  | Down key | 1,368 B | 1,368 B |
  | Frame at rest | 0 B | 0 B |

- **Typing** (927ce762, f9907e4e, 4cbb3556, 6138728f), bare window: a character typed in a TextArea 2,596 B, in a
  TextInput 6,003 B, Left in a TextArea 624 B, all equal on both sides.
  - `ResolveTextInput` runs on a focus, overlay or root change, not per key.
  - `PushTextInputArea` runs per frame but returns at a null check: no app sets `AcceptsTextInput`.
  - A text input restart (SDL stop and start) happens only on a focus move into a field.
- **Aperture by keyboard** (the D-pad commits), headless with 160 films, base → now:
  - Right, Left, Up and Down: 0.30 KB and 1 frame each, both sides.
  - Enter: 48.97 → 49.58 KB.
  - Back: 34.98 → 36.57 KB (+4.5 %).
  - All under the bar. `ArrowKeysMoveFocus` is off on the desktop.
- **b3fcf7c1:** Linux-only paths. On Windows the cost is a null check of `WaylandActivation.Current` per pump.
- **62f1341a:** no app calls `RegisterFont`.
- **c74e0563:** the SDL event watch costs one reverse P/Invoke per SDL event, 0 B, and returns at a type test. The
  low-memory aggressive GC and the lifecycle events never fire on the Windows desktop.
- **876df927:** two Signals per player; event-driven.
- **af2f8aff:** one HashSet per window; the SDL screensaver hint (behaviour only).
- **b9d212fa, 66a039f6, 4fa2012d, 3ebf0cf1:** nothing per frame.
- **mpv network path (d17e5dc9, 06f45a54):** not engaged on Windows.
  - The project's Windows libmpv has TLS. I queried the installed Reel's `libmpv-2.dll`: `mpv_initialize` = 0, and
    `protocol-list` includes https and tls. The mingw FFmpeg build finds schannel on its own.
  - Aperture's server is plain http anyway.
  - `MpvHttpStream` reads straight into mpv's buffer (0 B a read) and allocates a 64 KB scratch per forward skip
    (MpvHttpStream.cs:230). It runs only on Android or Linux without TLS.
  - Its binary cost on Windows is under NEEDS THE USER.
- **AOT exe sizes, 5dffc6c5 → 488c0b5e (expert 8's publishes):**

  | App | Base (B) | Now (B) | Change |
  |---|---|---|---|
  | Junction | 26,020,864 | 26,232,832 | +207 KiB (+0.8 %) |
  | Vesper | 22,937,088 | 23,158,784 | +217 KiB (+1.0 %) |
  | Meridian | 21,082,624 | 21,294,592 | +207 KiB (+1.0 %) |
  | Aperture | 18,715,648 | 19,125,760 | +401 KiB (+2.2 %) |
  | **Reel** | 7,745,024 | 10,399,744 | **+2,593 KiB (+34.3 %)** |

CANDIDATES:
- id: dotnet-aperture-kept-page-evicted-pictures
  what: When the poster cache's count cap disposes a kept page's pictures, Back or Home shows that page with those
  tiles blank, and nothing asks for the pictures again.
  evidence:
  - **Cause:** `PosterCache.Trim` pushes the LRU-oldest entries out and disposes them (`DisposeEvicted`,
    PosterCache.cs:464).
    - The kept page's cards are handed back without a build, so their `ImageElement`s keep the disposed
      `SkiaImageSource`.
    - `DrawImage` returns at a missing bitmap (SkiaRenderContext.cs:1690), so the tile draws nothing.
  - **Headless probe** (600-film fake library, 1 new cache entry per item page): Films grid, Right, Enter (the grid is
    kept, 43 pictures), then item pages through `Navigate`.
    - The cache reached 400 entries after 350 pages. After 400 pages, 42 of the 43 kept pictures were disposed.
    - `Navigate(KeptRoute)` then showed the kept page (`PagesShownAgain` 1): 53 images, 42 with a disposed source, 0
      new requests. After more frames it was still 42.
  - **Control:** Home left un-kept and built again after 450 pages. 11 of its 27 pictures were disposed meanwhile; when
    shown again, 0 were disposed and 11 were asked for again. Only the kept page is affected.
  real app:
  - Aperture, browsing away from a kept Home or grid (following cast or similar titles), then Home or Back.
  - On the real server an item page added about 8 entries (r18-8: 47 entries after 6 item pages). That puts the trigger
    at roughly 45–50 item pages. This is an estimate; expert 8 could confirm on the real server.
  expected: Fixes a regression, frames that should draw but don't: 42 of 53 blank tiles → 0. It keeps the kept page's
  win (Back 285.7 → 34.4 KB) for every picture still cached.
  cost: small, Aperture only, no API.
  - Pixel impact: the pictures come back.
  - Preferred fix: in `ShowKeptPage`, ask the cache again for each kept picture element whose URL it no longer holds
    (`ImageElement.Key` is the URL, as `PruneArtWaits` uses), and let it land in place like any wait.
  - Or: drop the page when any of its URLs left the cache (about 43–60 lookups a Back).
  - Not recommended: an eviction counter in `IsStale`. Once the cache is full, every Back would build again.
  - Guard: a `KeptPageTests` case with a small cache capacity.

REAL WINDOW:
- **Hold 1** (lock `Global\HultUI-r20-desktop`):
  - 00:32:28–00:32:56 local, held 28.5 s, waited 560.3 s for the lock.
  - The idle gate failed (mean 22.8 % CPU while other experts were building); timings are not reported anyway.
  - Desk: the 4K OLED (DISPLAY2) 3840×2160 at 150 %, 120 Hz, primary; the 1440p (DISPLAY1) at 100 %, 120 Hz, to its
    left. Steam running, timer at 1 ms.
- **Launches:** 6 plain launches of Reel on NativeAOT with no clip, alternated base / now / gate / gate / now / base.
  The windows opened at default placement (the primary); position not logged.
  - All exited 0 on WM_CLOSE; 0 foreground takes; 0 nvlddmkm events.
- **What the real window showed:**
  - The 2.5 MiB bigger exe costs +0.4–0.6 MB of working set at start: base 108.0 / 108.3, now 108.6 / 108.7, gate
    108.1 / 108.1 MB.
  - Private bytes did not move: 100.8 / 101.5, 100.4 / 100.4, 101.2 / 101.5 MB.
  - Bytes allocated by 4 s: 3.89 / 3.91 / 3.89 MB. Heap 3.9 MB, 25 threads and 0 GCs on every launch.
  - Nothing else beyond the headless runs. The event-path numbers are headless only, because posted moves count only
    while the real cursor is in the window.

WAITING, RE-RANKED:
- findbar-countonscreen-foreach: still a nit. FindBar.cs:212 still loops `foreach` over `bar.Children`; the file is
  untouched in 5dffc6c5..488c0b5e.
- saveframe-request-png-race: closed as a product issue.
  - The writer never writes in place: `WriteWhole` (Window.SaveFrame.cs:131–138) writes `<path>.partial` and moves it
    into place, and has since da072679.
  - What is left is test-only, not perf. `SKBitmap.Decode(path)` returned null right after `File.Exists`, most likely a
    brief open failure (a scanner holding the fresh file).
  - Fix in the test: read the bytes with a short retry on `IOException`, decode from memory, and assert non-null with a
    message.
- textarea-chunked-document: stays parked. Typing bytes are unchanged (TextArea 2,596 B a character, TextInput 6,003 B,
  both sides). Main's TextArea edits (22932136, 6138728f, 66a039f6, 62f1341a) touch input and fonts, not storage.
- scratch-fixtures-thinned: still true. `r19-apps\fx\jrepo` has 1,881 of 3,355 files; `r19-dotnet\fx\jrepo` is whole
  (3,355). A `git archive` base in your own folder builds fine with `EnableSourceLink=false`.

EXAMINED, NOT WORTH IT:
- **Element +8 B** (f9907e4e): about 1.3 % an element; Vesper click +0.9 %, Aperture Back +4.5 %. Merging the rarely
  set references (`_textInput`, `_transform`, `_contextMenuItems`, `_accessibleDescription`, `_position`, `_gridItem`)
  into one side object would save up to about 40 B (about 6 %) an element. That is under the 5 % retained and 10 %
  churn bars per field; not measured.
- **The mpv network path at runtime on Windows:** not engaged (see REVIEW).
- **The c74e0563 event watch:** 0 B, one transition per SDL event; noise by `perf-p4-p5-measured`.
- **Reel's exe growth as a start-up or memory item:** +0.4–0.6 MB working set, private bytes unchanged. It clears no
  bar; binary size only (NEEDS THE USER).

NEEDS THE USER:
- **Reel's NativeAOT exe grew 34 % (+2.53 MiB, 7.39 → 9.92 MiB)** because d17e5dc9 and 06f45a54 pull `HttpClient`
  into the binary (`MpvHttpStream`, `MpvLoopbackProxy`). The code is dead on Windows.
  - Prototype: `!OperatingSystem.IsWindows() &&` at the three call sites (MpvBackend.cs:162, 258–260). Reel
    10,399,744 → 7,960,064 B (−2.33 MiB, −23.5 %; +210 KiB over the base, like the other apps). Aperture −79 KiB.
  - Start-up memory is unchanged within 0.5 MB.
  - Behaviour cost: a self-supplied Windows libmpv without TLS would lose the https fallback. The project's own Windows
    libmpv has TLS.
  - Alternative: a trim feature switch that the Windows apps set. No public type, but the switch name becomes a
    contract.
  - Decision: is 2.3 MiB off Reel's installer worth that?

FILES (in `C:\Users\fredr\AppData\Local\Temp\claude\s\031310194617\scratchpad\r20-dotnet\`):
- `probe\` (src\Program.cs, proj-now, proj-base, diff.py): `out\sizes-{base,now}.tsv`, `out\sizes-diff.txt`,
  `out\ev-{base,now}.txt`, `out\type-{base,now}.txt`.
- `ap\` (src\Program.cs, proj-now, proj-base; assembly named Aperture.Tests): `out\ap-steps-{base,now}.txt`,
  `out\ap-evict-now.txt`, `out\ap-evicthome-now.txt`.
- `start\`: Start.props, src copied from `r20-apps\start-x`, `pub.ps1`, `proj-{base,gate}-{Reel,Aperture}`,
  `out\base\Reel`, `out\gate\Reel`, `out\gate\Aperture`, `pub-*.log`.
- `rw\`: `common-d.ps1`, `batch-h1.ps1`, `batch-h1.txt`, `runs\h1.jsonl`, `runs\h1-windows.log`, and the Driver, Gate
  and TimerRes copies.
- Also: `mpvproto.ps1` and `out\mpvproto.txt` (the libmpv protocol list), `locks.log`, `gate.log`, `base\` (the 5dffc6c5
  tree), `fx\files1000`.
