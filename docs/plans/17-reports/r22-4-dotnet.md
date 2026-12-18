# Round 22 survey, expert 4: .NET runtime

Measured on 08dc19a8 (main e0a88fe8 merged in as dfba377b, plus the archive move) against c66b655b (round 21's
release).

SATISFIED: no

## REVIEW

c66b655b → 08dc19a8. NativeAOT real apps. Real-window numbers come from my own start-up hosts, both trees, 2 runs a
side. Headless numbers are JIT, 400-cycle loops.

- **Exe size, base → new:** Junction 25,991,680 → 26,102,272 (+0.43 %); Vesper 23,097,856 → 23,322,112 (+0.97 %);
  Meridian 21,215,744 → 21,431,808 (+1.02 %); Aperture 18,812,928 → 20,029,952 (+6.47 %, offline downloads); Reel
  10,195,968 → 10,317,824 (+1.20 %). Two native libraries grew in every app with the Skia 4.158.1 bump:
  libHarfBuzzSharp +459,776 B, libSkiaSharp +91,688 B.
- **Features an app never uses add nothing to its exe.** These markers are absent from all five exes: WindowsNotifier's
  own P/Invokes, LinuxNotifier, WidgetMapper, Permissions, SecretService, DesktopEntry, MimeDatabase, WaylandFileDrag.
  PowerCreateRequest appears only in new Aperture. The InputScript and FrameTimes code is in every exe because
  Application roots it; its ctor work is cheap environment reads.
- **Start-up allocations at first frame (AOT):** Junction 2.17–2.28 MB on both trees; Vesper +6 KB; Meridian +8 KB;
  Reel equal. **Aperture: 1.175 → 1.544 MB (+0.37 MB, +31 %)**, handles +26, private bytes +1.0–1.9 MB. JIT agrees:
  the DesktopDownloads ctor costs 79 KB, the ApertureApp ctor +131–155 KB, and retained heap rises 822 → 940–948 KB.
  App builds and part builds are unchanged (2/3 and 19). See candidate 5.
- **Threads at rest:** equal on both trees, except Meridian +1. The extra thread is the "Meridian keyring" worker
  (BackgroundKeyring, PR #60). It sleeps on a BlockingCollection with 0 wakes.
- **Tab reveal (8869e7a7):** +156 B a Tab (272 → 428 B), no extra frames. Shift+Tab is unchanged.
- **TextInput atomic runs and Select/InsertText:** typing is equal (6,003 B a key). Left costs +41 B, Backspace +164
  B. TextArea typing is equal (2,596 B).
- **91046887 (SetRoot release):** costs one field check and one count check when nothing asked. Free.
- **Rest:** after scripted sweep, wheel, keys and Tab, Vesper draws 0 frames at rest and its allocated MB stays flat at
  3.68 for 6 s. All ten start-up launches drew 1 frame through 8 s of rest. The only allocation was 6–7 KB in 5 s, the
  host's own sampling, on both trees. The 0.1 KB-a-frame target holds because there are no frames.
- **Aperture downloads at rest after a season:** 0 ticks, 0 frames, 0 pool work items, 40 B on the UI thread, timers
  back to 1, keep-awake released. Clean.
- **HttpClient deadlines:** body reads have a 60 s stall deadline on each read, subtitles and pictures 30 s, HLS
  segments 3 min. **The file request itself has none** (candidate 4).

## CANDIDATES

1. **aperture-downloads-page-builds-every-card**
   - What: while a download runs, BuildDownloadsView (ApertureApp.Downloads.cs:398–464) rebuilds a StillCard for every
     finished download once a second, plus on every state move. The cards sit in a wrap Flex.Row with no
     virtualization, and DownloadedItems() runs on every build.
   - Evidence (headless, fake library, paced 20 MB/s): one build plus its frame costs 124.9 KB at 12 records, 576 KB at
     62 and 1,933.6 KB at 212, about 9.1 KB a card. UI-thread bytes per 12 s phase go from 3.0 MB to 55.5 MB (≈4.6
     MB/s; gen0 6, gen1 1).
   - Real app: Aperture's Downloads page, for anyone with tens of downloads. The code is shared ApertureApp code;
     Android not measured.
   - Expected: rebuild only the in-progress rows and keep finished cards as a cached part. At 212 records, ≈−98 % of
     the per-second build.
   - Cost: medium.
2. **aperture-downloads-tick-snapshot**
   - What: OnDownloadsChanged → DownloadsChangedOnUi (157–210) runs on every progress tick (4.2–4.5 a second) on every
     page. Each tick runs Catalog.Snapshot() (clones every record, ~200 B each), builds ShownStates (string.Join of
     every record's id:state) and calls Any.
   - Evidence: 4,206 B a tick at 12 records, 20,574 at 62, 70,982 at 212 (≈310 KB/s at 212). Home's UI bytes per 12 s
     phase: 423 KB at 0–12 records → 4.34 MB at 200–212.
   - Expected: the queue keeps a state version that changes on state moves only, and the UI compares it. O(1) a tick,
     ≈−95 % on Home at 212.
   - Cost: small.
3. **aperture-desktop-status-for-noop-progress**
   - What: DownloadQueue.Tell computes ShowProgress(Status()) twice a second on the worker. Status() is a full Snapshot
     (2.6 KB at 12 records, 42.6 KB at 212). On desktop, DesktopDownloads.ShowProgress throws it away.
   - Expected: −85 KB/s on the worker at 212. Pass a lazy Status, or skip it when the platform shows nothing. This is
     an app-internal interface, not a HultUI package API.
   - Cost: small. It can ship with candidate 2.
4. **aperture-download-send-no-deadline** (robustness bug)
   - What: FetchFileAsync (DownloadQueue.cs:639) calls `_http.SendAsync(request, ResponseHeadersRead, ct)` with no
     deadline, and HttpClient.Timeout is infinite (line 55).
   - Evidence: in a probe with StallTimeout set to 2 s, a server that never sends headers leaves the download Running at
     0 bytes after 20 s (requests=2, headersHeld=1).
   - Real effect: a hung server or proxy holds a queue slot at "0 %" until the app restarts.
   - Fix: a linked CTS with CancelAfter around SendAsync, mapped to DownloadFailure.Network so it retries like a stall.
   - Cost: small.
5. **aperture-downloads-lazy-start**
   - What: Program.cs:79 builds the whole downloads stack at launch even for someone who never downloads: queue,
     HttpClient, and NetworkChange availability and address subscriptions.
   - Evidence: AOT +0.37 MB at first frame, +26 handles, +1–1.9 MB private; JIT +118–126 KB retained heap. The 0.37 MB
     is not broken down yet; that is step one.
   - Expected: those numbers disappear for someone with no downloads. Still read the catalog at start so the
     "downloaded" marks show.
   - Cost: medium, because it has to fit around resuming interrupted downloads at start.
6. **combobox-setroot-pending-completion** (framework lead; no app uses ComboBox today)
   - Evidence, 400 cycles: unmount and overlay close cancel a pending completion (+707 and +99 B a cycle, 1 tree alive,
     no animation). **SetRoot does not cancel.** With a slow source: +88 B a cycle, but the busy-ring Loop tween stays
     active until the source answers, so the loop wakes at frame rate (Application.cs:1265). With a source that ignores
     the token: **+4,454 B a cycle, 400 of 400 trees kept alive, and the animation runs forever.**
   - Fix: cancel when the element leaves the window, check IsInTree in OnBusyDelayElapsed, and add WaitAsync(ct) on the
     source's task.
   - Cost: small. No API change.

## REAL WINDOW

- Desk: DISPLAY2 3840×2160 at 150 %, 120 Hz, primary; DISPLAY1 2560×1440 at 100 %, 120 Hz, on the left.
- Holds: 2 of 4. dotnet-h1: gate passed after 14 s, waited 157.4 s for the lock, held 86.5 s. dotnet-h2: gate after
  10 s, waited 48.9 s, held 134.4 s.
- Launches: 23, all exit 0, result ok. **Foreground takes: 0.** Timer resolution was 1/0.5/15.625 throughout.
- Nothing else: no TDR, device-lost or stall, no notification (fake library, no downloads in real windows), no screen
  capture, no fullscreen or HDR switch.
- Order effect: the first launch of an exe name in a session has +8 to +58 MB working set (the driver's per-exe
  cache). Hold 2's reversed order shows the trees equal; compare matched pairs.
- Vesper, AOT, with the frame log: wheel 10.1–12.0 KB a notch-frame, Down 1.22 KB a key, Tab 15.9 KB a Tab, pointer
  sweep 0.5 KB a move. All match headless and are equal on both trees.

## WAITING, RE-RANKED

- **findbar-countonscreen-foreach:** unchanged nit. FindBar.cs has not been touched since c66b655b; the foreach is
  still at line 212.
- **textarea-chunked-document (with 5):** stays parked. TextArea typing is 2,596.4 B a key on both trees;
  TextAreaElement's changes (touch, Android keyboard) cost nothing a key.
- **meridian-rest-wake-burst:** not reproduced in 2 more real-window runs (AOT MeridianHost, front door, 40 notches
  down then 40 up, 6 s of marks), one of them with the frame log off as in round 21. After the wheel the UI thread woke
  3–4 times in 1.5 s, then 1–3 a second, which are the host's own marks. The GL driver stayed at ~10/s, as at plain
  rest. 0 frames throughout. That is 0 of 4 repeats since the one sighting. Suggest closing it unless it shows again.

## EXAMINED, NOT WORTH IT

- Exe growth of 0.4–1.2 % in the apps without new features; the native-library growth is the Skia/HarfBuzz
  dependency.
- Meridian's keyring thread: 1 thread, 0 wakes, +8 KB at start.
- Vesper's Tab (16.9 KB) and wheel (9.6 KB) costs are equal on both trees.
- Download worker bytes: 7.6–8.2 KB a MB unpaced at 0–12 records (≈0.5 KB a 64 KB read: linked CTS, CancelAfter and
  the Update closure), 18.4–18.9 KB a MB at 200–212. Catalog.Save costs 5.9 KB at 0 records and 41.9 KB at 200, every
  5 s.
- Retained memory after a season of 12 downloads: +365 KB (≈31 KB a download, including kept page trees and text
  caches), +697 KB with 200 seeded records. It does not grow at rest, so it is not a leak.
- The Vulkan apps' ~110 rest wakes (NVIDIA driver threads): equal on both trees and already in the ledger.
- ComboBox overlay close: cancels correctly.

## NEEDS THE USER

Only candidate 4 changes behaviour: a server that sends no headers would then fail and retry like a stalled body. This
looks like a plain bug fix, so the orchestrator may treat it as one. No candidate adds public API or changes pixels.

## FILES

All under `C:\Users\fredr\AppData\Local\Temp\claude\s\844325398871\scratchpad\r22-dotnet\`:

- `pub.ps1`, `sizes.txt`, `markers.ps1`, `progdiff.txt` (exe sizes and markers)
- `probe\src\Program.cs`, `Downloads.cs`, `ApStart.cs`, `probe\proj-base\Probe.csproj`, `probe\proj-new\Probe.csproj`
  (headless probes); outputs in `out\` (dl*, apstart.txt, ev/type/tab/combo outputs)
- `dhost\src\Program.cs`, `dhost\src\Guards.cs`, `dhost\pubhosts.ps1`, `dhost\out\<side>\<App>\` (AOT start-up hosts)
- `rw\hold1.ps1`, `rw\hold2.ps1`, `rw\ana1.ps1`, `rw\ana1-h1.txt`, `rw\ana1-h2.txt`, `rw\holds.log`, `rw\dotnet-h*.out`,
  `*.samples.txt`, `*.frames.csv`
- `fx\files1000`, `fx\jr` (fixtures)

Cleanup: build servers shut down, the base worktree `S22\r22-dotnet\b` removed, the agent worktree clean at 08dc19a8.
No processes of mine running; VesperHost pid 52788 is not mine and was left alone. Nothing committed or pushed.
