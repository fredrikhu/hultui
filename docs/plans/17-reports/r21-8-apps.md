SATISFIED: no (one large memory lead: trickplay sheets; one frame lead: no-op keys on Aperture cards)
REVIEW: none. Round 20 holds in real windows on the real server, NativeAOT 6bc153ee against 488c0b5e:
- **Aperture page swaps (58d2230e):** Back 226.1 → 19.7 KB (−91 %), Forward 186.5 → 41.6 (−78 %), rail Home 226.2 → 19.9 (−91 %), rail library 186.5 → 41.5 (−78 %), Back after a 60-Down browse 210.8 → 33.3 (−84 %). Same in both Aperture holds.
- **Hero band (c89f81c5):** hero decoded 7.9 → 4.6 MB (1920×1080 → 1920×634); DXGI local at the film pages −3.75 MB.
- **Kept pictures (d1d72d3f):** 0 pictures lost on either side; real libraries hold 18–19 items, so the cache peaks at 60 entries and never evicts in a walk.
- **Rest (50b6d405):** the purge was equal on both sides (DXGI local 73.36 MB after 30 s on both); private after the rest was 191.7 vs 198.6 MB, and 175.2 vs 180.1 MB at the end.
- **Junction (34dc7caa, 680542a1):** Blame tree toggles 439–452 → 55–68 KB (−85…−88 %); 360 px drags 1,374 → 608 KB (−56 %) and 1,117 → 348 KB (−69 %). Focus stays on the list in every view; at 488c0b5e it was lost from Files on.
- **Vesper (8a9140a8, bcf61ca3):** Detail drags 965 → 347 KB and 972 → 354 KB (−64 %); 12 characters in the rename mask 4,586 → 2,388 KB (−48 %).
- **Meridian (51c6accf):** no change at the tested widths: 1 px drags 539/344 KB, 200 px drags 740/323 KB, on both sides.
- **Main's 4 commits (44962470, 5094e741, 4b51fab0, bdc17f67):** free on the desktop. No app uses TabsElement, exe sizes moved ±6 KB, and Vesper's Tab is 16.4 KB on both sides.

CANDIDATES:
- id: painting-aperture-trickplay-sheets (owner 2, app code; expert 2's lead)
  what: The player's trickplay sheets go into the shared PosterCache at full size and stay there after the player closes.
  evidence: Real server: 18 films, 17 with stills, all of them one 320 px set (320×144, tiles 10×10, one still every 10 s). A 149-minute film has 893 stills = 9 sheets of 3200×1440, 17.6 MB each when decoded. A headless sweep through the app's own TrickplayFrame (ApertureApp.Preview.cs:71; 18 positions, 2 passes, every sheet landed) took the cache from 20 to 29 entries (+158.2 MB decoded) and private memory from 57.0 to 213.4 MB. After leaving the player (3 s and a full GC), private was still 206.4 MB with all 9 sheets in the cache. Only Dispose freed them (24.2 MB). The cap counts entries (400), not bytes. The only Drop calls are for heroes (ApertureApp.Cards.cs:888–889).
  real app: Every scrub along the scrubber. A whole-film sweep keeps about 158 MB for the rest of the session; a partial scrub keeps 17.6 MB per sheet it touched. A real window also uploads each drawn sheet to the GPU (not measured: hold 4's real-window read found no cursor card).
  expected: Drop the player's sheet URLs when it closes: about −150 MB private after leaving. Keep at most the playhead's sheet and its neighbours while playing: a 53 MB peak instead of 158.
  cost: small, app code, no API, no pixel change. A re-scrub after reopening downloads the sheets again; their download size was not measured.
- id: reactivity-aperture-pressable-passive (owner 6, app code)
  what: Every key on a focused card draws a frame, including keys that change nothing.
  evidence: Ui.cs:144–154 registers PressOnKey with `el.On(...)`, an ordinary KeyDown handler, so the input safety net (Window.cs:4194) marks paint dirty for every key that reaches it. In a grid of 18–19 cards, 50 Downs drew 51 frames and 60 Downs drew 60 frames (7.7 KB), although most Downs were at the grid's end and moved nothing. Each frame costs about 0.1 KB plus a 4K present.
  real app: Every arrow key held at an edge of the grid or shelf, on every page with cards.
  expected: No-op keys draw 0 frames, about −47 of 50 frames in that walk. Bytes barely change; the gain is the frames and presents.
  cost: small (OnPassive, or mark only when it handles the key), no API, no pixels.
- id: text-junction-changes-walk-allocs (owner 5; expert 7's lead, split as asked)
  what: A Down in Changes on a working tree costs 3.5 MB on all threads; about 85 % is TextMateSharp's colour walk on the worker.
  evidence: Hold 4 used a jrepo copy with 21 Elements files over 300 lines, each with 3 hunks. 10 Downs, 1.3 s apart: all threads 35.1 MB (AOT) and 35.3 MB (JIT), UI 0.41 MB a Down, 2 frames and 2 builds a Down (the selection, then the colours). The JIT host's GC allocation ticks over 10 Downs split it as follows.
    - **Worker, 3.04 MB a Down:** the colour walk is about 2.6 MB (TextMateSharp StateStack, Onigwrap result, region and capture types, Int32[] tokens 874 KB). File texts and diff strings are about 0.38 MB (12 %).
    - **UI, 0.41 MB a Down:** rows, elements and style 270 KB (66 %; BoxElement 104, TextElement 52, BoxStyle 31, FlexItem[] 31); text layout 96 KB (23 %); diff rows 31 KB (8 %). No a11y type was sampled (under about 10 KB a Down).
    - **Deleted files** (the whole old side shown): worker 4.1 MB a Down; one Down on a large file took 23.5 MB.
    - **Memory:** private 143.5 → 161.3 MB over the 10 Downs, gc 3/1/0.
    The walk already shares the common prefix and takes converged lines (SyntaxHighlighter.cs:293–328; round 9 closed convergence at −17 %). What is left is TextMateSharp 2.0.5's allocation per walked line.
  real app: Every Down in Changes, which is the most frequent Junction action with a dirty tree. It is worker-thread and gen0 cost, not UI frame time.
  expected: Pooling Onig results and token buffers could take most of the 2.6 MB. That needs a patched or vendored TextMateSharp. Low priority; GC count only.
  cost: large (third-party code). A smaller UI-side lever for owner 6: when colours land, update the rows' spans in place instead of a second row build (about 200 KB a Down; measure first).
- id: reactivity-junction-list-down-builds (owner 6, lead, measure first)
  what: A Down in Branches, Tags or History builds the whole view.
  evidence: Branches 162.6 KB for 4 Downs (40.6 KB a key, +4 builds); Tags 35.5 KB a key (+4 builds); History 25 KB a key on the UI thread (+40 builds for 40 Downs) plus about 400 KB on all threads (the commit detail load). Files has no build on a Down (49.8 KB for 6 Downs).
  real app: Browsing branches, tags and history by keyboard.
  expected: If the cursor lives in the list, as in Files, about −80 % a key.
  cost: medium, app code, no API.
- id: reactivity-meridian-breakpoint-focus (owner 6, app bug, not perf)
  what: Crossing ForceBottomWindowWidth (about 1,330 logical px) rebuilds the layout and the body editor loses keyboard focus.
  evidence: MeridianApp.cs:127 and the rebuild at :248–263; reproduces on both builds in a real window.
  real app: Resizing or snapping the window while typing.
  expected: Focus is kept.
  cost: small, app code.

REAL WINDOW:
- **Desk:** 4K OLED primary 3840×2160, 150 %, 120 Hz, with the 1440p (100 %, 120 Hz) to its left. Windows on the 4K at 2182×1406; Vesper 1882×1286, Reel 1942×1196.
- **Holds:** 4 (184.4, 183.7, 205.3 and 105.6 s held; waited 121, 527, 59.4 and 0.0 s). 16 launches, 0 foreground takes, 0 nvlddmkm events, cursor outside every window, timer at 1 ms (Steam).
- **Changes (lead 2):** the real window does 3.5 MB on all threads a Down against expert 7's 54.7 KB headless. The gap is the worker's colour walk and the second (colour) build, which headless counts of UI bytes miss. My holds had no UIA client, so the per-node a11y bytes (a11y-text-view-node-bytes) are left to expert 7's rig; the tick sample saw no a11y allocations.
- **Trickplay read (lead 1):** hold 4's real-window read found no cursor card (the scene moved no cursor), so the geometry and the sweep were measured headlessly against the real server instead (no window, no desktop).
- **Frame-time shares (aotx):**
  - Junction walk: render 33 %, flush 56 %, present 5 %, layout 4 %.
  - Changes Downs: render 63 %, flush 28 %.
  - Aperture: render 38 %, flush 38 %, present 17 %.
  - Vesper: render 35 %, flush 49 %.
  - Meridian: render 35 %, flush 55 %.
  - Reel: render 43 %, present 43 %.
- **Where users' bytes go, per action:**
  - Junction Changes Down: 3.5 MB on all threads.
  - Vesper viewer: PageDown 288 KB a press (new lines shaped), a held Down 10.8 KB, a wheel notch 20.7 KB, opening a 3,757-line file 909 KB on the UI thread and 31.2 MB on all threads.
  - Meridian: 130 KB a key typed into a 59,744-character body of long lines (in line with round 19's work).
  - Aperture: a film page 715 KB; shelf Rights 1.2 KB a key.
- **Working set:**
  - Junction: private 124 MB at rest, 178 MB after the walk.
  - Aperture: private 149.7 MB at Home, 175–208 MB after a walk.

WAITING, RE-RANKED:
- junction-review-old-path: still reproduces (JunctionApp.Review.cs:1187 `d.OldPath ?? c.File`; GitFileDiff.OldPath is never set). App bug, not perf.
- junction-leads (remaining): unchanged; 0 tests name SelectConflict. Tests, not perf.
- aperture-poster-as-hero: still no poster hero on the real server (backdrops only). c89f81c5's band also caps a poster hero's rows. Low.
- aperture-tmdb-size-fallback: unchanged; no commit touches Requests. Not exercised.
- junction-narrow-gitlab-glyphs: unchanged; no GitLab commit.
- meridian-pane-choice-not-persisted: still reproduces (MeridianApp.cs:148, flipped at :351, never saved).
- meridian-min-width-wraps: still reproduces (MinWindowWidth 760, MeridianApp.cs:146).
- fedora-local-dotnet (q89): still stands. `updates` lists dotnet-sdk-11.0 11.0.100-1.fc44, but it is not installed. /usr/local/share/dotnet and both links are still there, and `dotnet` resolves to /usr/local/sbin/dotnet (11.0.100).
- aperture-signin-user-message: still reproduces (ApertureResult.cs:46).
- Suite scenarios: keep (a), (d)–(f). New proposals:
  - (g) An Aperture.Tests guard: N no-op arrow keys at a grid's end draw 0 frames.
  - (h) Leaving the player drops its trickplay sheets: cache entries return to the count before.
  - (i) A perf scenario for a Changes Down on a dirty tree that counts worker bytes too.
  - (j) A Meridian test that crossing the breakpoint keeps the editor's focus.
- junction-files-first-open: unchanged, low. Real window 4,002 KB (aotx) and 4,019 KB (pre), 5 frames, once a session.
- aperture-poster-card-cost: close. Shelf Rights are 1.2 KB a key, and Back is 19.7 KB now that pages are kept.
- scratch-fixtures-thinned: low. Round 20's r20-apps jrepo still has 0 of 2,726 tracked files deleted; this round's fixtures were made fresh.

EXAMINED, NOT WORTH IT:
- **Re-proposing old/new walk convergence for Changes:** already in SyntaxHighlighter (prefix shared, LineTaker); round 9 measured −17 % lines.
- **Decoding trickplay sheets at the drawn width** (264 of 320 px): −31 % bytes but resampled pixels; dropping sheets on close gains more.
- **Long browses evicting kept pictures:** unreachable on the real libraries (60 of 400 entries).
- **Vesper viewer PageDown at 288 KB:** about 4.8 KB per newly shown line, consistent with shaping new lines; nothing app-side.

NEEDS THE USER:
- q89 (fedora-local-dotnet): still needs sudo in WSL. Nothing new.

FILES (under `C:\Users\fredr\AppData\Local\Temp\claude\s\321629501168\scratchpad\r21-apps\`):
- `rest\runs\h1-*` … `h4-*` (out, frames, startup, h*.jsonl, windows logs), `rest\an-h1-ap.txt`, `an-h1-reel.txt`, `an-h2-jn.txt`, `an-h2-vs.txt`, `an-h2-mer.txt`, `an-h3-ap.txt`, `locks.log`, `gate.log`
- `rest\runs\h4-2-jnc-jit.frames.csv.ticks.csv`, `rest\runs\h4-4-jnd-jit.frames.csv.ticks.csv`, `rest\ticks21.py`
- `trickx\Program.cs`, `trickx\trick-run1.txt` (the headless trickplay probe)
- `start-x\src\Script.cs`, `start-x\src\TickListener.cs`, `rest\batch21.ps1`, `rest\scenes21.ps1`, `rest\mkdirty.ps1`
- Publishes: `aot\` (READY, read-only), `aotx\`, `pre\`, `jit\Junction`

Housekeeping: the worktree is clean at 6bc153ee; nothing committed. Build servers are shut down, and no host or probe process is left running. The Aperture user name and library titles appear in no output above.
