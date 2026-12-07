SATISFIED: yes

Set-up: detached at 6bc153ee (SDK 11.0.100). I made one prototype edit (MpvBackend.cs, for question 87's size check) and reversed it by edit. `git status` is clean. Build servers are shut down, temp config folders are deleted and nothing is left running. Numbers below are bytes and counts only. Headless numbers are JIT; real-window numbers are NativeAOT (expert 8's publishes, read-only).

REVIEW: none. Every commit I checked is free on the desktop, as follows.
- **d1d72d3f (the poster cache's URL table):**
  - It is bounded. Live entries = the cache's 400 + the pictures the kept page still holds: 453 after 800 and after 1,600 film pages.
  - The table's slots grow only between full (gen-2) collections. Evicted pictures die only at gen-2, and a table that fills with no dead entry doubles: 1,024 slots after 853 requests, 2,048 after 3,253. About 20 B a slot, so 40 KB at most.
  - Heap after a full GC: 2.68 → 2.98 MB from page 400 to page 1,600. Most of that is the text caches filling with unique titles, which are bounded.
- **58d2230e (the kept page swap):**
  - 400 Back/Forward swaps between Home and Films: heap after a full GC 1.77 → 1.77 MB. Elements stay at 334 in the window and 100 kept. URL table 53. 27.7–28.2 KB a step.
  - 200 swaps by the rail: flat, 50.2 KB a step.
  - Long keyboard browse, 200 cycles of Down/Right/Enter/Back (782 picture requests, the cache full at 400): heap 2.72 → 2.71 MB from cycle 100 to 200, 22.8–62 KB a step.
- **The other round 20 commits:**
  - 670a7cfa runs only on a column change.
  - 34dc7caa: one closure a build. The row-shape record compares without boxing. Its run-start cache keeps at most one blame beyond the 12 the loaders already keep.
  - bcf61ca3 and 8a9140a8: 0 B (`foreach` over "LR" compiles to an indexed loop).
  - 51c6accf and 4c0fb610 add no allocations; 4c0fb610 runs only while a UIA client listens.
  - 50b6d405: one timestamp read a frame, 0 B.
- **Type sizes, 488c0b5e → today:** Element and Window are unchanged. PosterCache +8 B, RestPurge +8 B, JunctionApp +72 B (once each).
- **Per event, Vesper headless on 1,000 files:** the same as round 20 (move 40/460 B, wheel 9,920 B, Down 1,368 B, a frame at rest 0 B); a click is −20 B. Typing is the same: TextArea 2,596.4 B a character, TextInput 6,003.1 B, Left 624.0 B.
- **Main's commits:**
  - 44962470: one mask test on a Tab key. 4b51fab0's `DragDropEvents.cs` change is doc comments only.
  - **Tabs (5094e741, 4b51fab0, bdc17f67):** no app makes a Tabs strip (`Tabs.New`/`TabsElement` appear in no app). TabsElement is trimmed out of all five AOT exes: its literals "Scroll tabs left" and "All tabs" are absent, while the apps' own literals are found by the same search. The desktop pays 0 at start-up, at rest and per frame.
  - For a future app, headless with the sample's 30-tab working strip: a pointer move along the strip 164 B (1.13 frames); a move inside a header 352 B (0.03 frames); Right in the strip 3.3 KB; Ctrl+Tab 192 B (0 frames); a keyboard move (Ctrl+Shift+PageDown) 19.7 KB; a drag move 145 B; a new tab 40 KB and a close 32.7 KB (the sample rebuilds all 30 tabs); a frame at rest 0 B.
  - No tab handler is left behind. TabsElement has no event subscriptions. 1,000 add/close cycles with the same name keep the heap flat at 983.4 KB.

CANDIDATES: none.

REAL WINDOW:
- **Holds:** 3 holds, 6 launches, 0 foreground takes, 0 nvlddmkm events. Timer resolution 1 ms (Steam). Desk: the 4K OLED (DISPLAY2) 3840×2160 at 150 %, 120 Hz, primary; the 1440p at 100 %, 120 Hz, to its left. Every window opened on the 4K.
  - h1: 18:36:45–18:38:12, waited 280 s. The idle gate failed (mean 31.7 %).
  - h2: 18:47:28–18:48:02, waited 187 s. Gate passed.
  - h3: 18:53:52–18:54:18, waited 299 s. Gate passed.
- **At rest, 0 frames** with HultUI's pointer resting inside: Junction 5 + 5 s, Vesper 5 + 4 s, Meridian 5 + 4 s on 3 launches. With the frame loop's own log on (h2, h3), Meridian's loop passed 0.2–0.5 times a second at rest, and its UI thread woke 0.2/s; Junction's 0.6/s.
- **Reel playing** (a 30 fps 320×180 clip, 8 s): 277 frames.
  - 202 frames allocated 0 B. 56 allocated 112 B (about 8 a second) and 7 allocated 584 B (once a second).
  - Steady state about 43 B a frame (146.7 B with the first 27 KB frame). Under the 0.1 KB target.
- **Scrolling, UI bytes a wheel notch** (each notch is one frame; no smooth scroll):
  - Junction History: 11.5 KB down, 7.9 KB up (rows made); a Down key 19.4 KB.
  - Vesper file list: 12.7 / 11.3 KB.
  - Vesper reader: 20.8 KB. Headless: 21.7 KB on a first pass, 12.1 KB over rows already seen. Allocation samples: elements 62 %, BoxStyle 12 %, the per-row grid template ~9 %.
  - Meridian body editor: 4.3 KB down (lines laid out the first time), 0.80 KB up over lines already laid out. Headless 563–588 B; 18 of 22 allocation samples are strings: the 3 rows that come into view.
- **Not reproduced:** in h1 only, Meridian's UI thread woke 63.7 times a second for the 4 s rest after a 40-notch wheel up, with no frames drawn. The same scene twice more with the frame log on (h2, h3) showed none: the loop passed 0.5–2.2/s and the UI thread did not rank among the waking threads. h1 had no frame log, so the cause is unknown.
- Headless runs showed no gap that the real windows contradicted. Wheel counts per notch match within the AOT allocation spread.

WAITING, RE-RANKED:
- **reel-desktop-no-http-stack** (question 87): the numbers hold exactly.
  - ReelHost.exe at 6bc153ee is 10,400,768 B (+1,024 B since 488c0b5e).
  - With the prototype (`!OperatingSystem.IsWindows() &&` at MpvBackend.cs:162, 258 and 260) it is 7,961,088 B: −2,439,680 B (−2.33 MiB, −23.5 %), the same delta as round 20.
  - Nothing in HultUI.Media, HultUI.Media.Mpv or Reel changed since 488c0b5e. Still waiting for the user.
- **findbar-countonscreen-foreach:** still a nit. FindBar.cs:212 is untouched.
- **textarea-chunked-document:** stays parked. Typing is the same on both sides (2,596.4 / 6,003.1 / 624.0 B); 51c6accf changes line breaks, not storage.

EXAMINED, NOT WORTH IT:
- **The poster cache's URL table** (d1d72d3f): at most 2,048 slots (about 40 KB) after 3,253 pictures; it grows only between gen-2 collections. Under 0.2 % of Aperture's working set.
- **Meridian row strings on a scroll:** about 460 of the 575 B a notch (headless) are new strings for the rows that come into view. Keeping strings for rows outside the view would save them only when scrolling back over the same lines. 0.46 KB a notch, and it adds a cache.
- **The Vesper reader's grid template per row** (`Grid.Of($"{ViewerGutterW()}px 1fr")`, CommanderApp.Viewer.cs:662): parsed for every row made, about 8–9 % of a notch's bytes. Under the 10 % bar. The rest is elements (pooling was declined).
- **Reel's playback updates:** 112 B about 8 times a second plus 584 B once a second, about 1 KB a second in all, about 43 B a frame.
- **Growth per unique tab name:** 1.27 KB a name. Plain labels grow 1.86 KB a name, so it is the text caches (bounded), not Tabs.
- **Blame run-start cache retention** (34dc7caa): one blame beyond the 12 the loaders keep.

NEEDS THE USER: nothing new. Question 87's numbers still hold (see WAITING).

FILES (in `C:\Users\fredr\AppData\Local\Temp\claude\s\321629501168\scratchpad\r21-dotnet\`):
- `ap\` (src\Program.cs, proj\ApProbe.csproj; assembly named Aperture.Tests): `out\swap400.txt`, `out\rail200.txt`, `out\browse200.txt`, `out\pages800.txt`, `out\pages1600.txt`.
- `probe\` (src\Program.cs, TabsProbe.cs, TaScroll.cs, VesView.cs, diff.py; proj\Probe.csproj): `out\sizes-now.tsv`, `out\ev-now.txt`, `out\type-now.txt`, `out\tabs-now.txt`, `out\tabs-same.txt`, `out\labels.txt`, `out\tascroll.txt`, `out\vesview.txt`.
- `start\` (Start.props, src, pub.ps1, proj-gate-Reel): `out\gate\Reel\ReelHost.exe` (the prototype publish), `pub-gate-Reel.log`.
- `rw\`:
  - scripts: `common-d21.ps1`, `batch-h1.ps1`, `batch-h2.ps1`, `batch-h3.ps1`, `sumframes.py`;
  - their output: `batch-h1.txt`, `batch-h2.txt`, `batch-h3.txt`;
  - `runs\h1-*`, `runs\h2-*`, `runs\h3-*` (frames.csv, out.txt, framelog.txt), `runs\h{1,2,3}.jsonl`, `runs\h{1,2,3}-windows.log`;
  - Driver, Gate and TimerRes copies.
- Also: `locks.log`, `gate.log`, and `fx\` (jrepo, coll20, vview, bands.y4m, files1000).
