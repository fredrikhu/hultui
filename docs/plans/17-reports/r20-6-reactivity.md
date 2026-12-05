# Round 20 survey, expert 6: Reactivity and reconcile

Orchestrator's note: the report gives no yes/no verdict; with four candidates it counts as SATISFIED: no.

**SATISFIED**
- **d3a18814's kept page keeps its Back win.** Back costs 13–15 KB with no build. A full build of the same page costs
  186–221 KB. Two objections are under REVIEW.
- **Main's commits cost nothing on desktop landing or resize.** Details are under REVIEW.

**REVIEW**
- **acf21785:** Tab costs 16 KB. Fine.
- **ebdeae54:** Down in Files costs 0.2 KB and 0 builds. Fine.
- **fa6f96e2:** virtual, with no new field. Shift+F10 costs 156–163 KB and 0 builds, all of it the overlay make. Fine.
- **d3a18814, objection 1 (expert 4's eviction regression):** I agree I own it. It is candidate C1.
- **d3a18814, objection 2:** if the window is resized while the user is away from the grid, the kept grid comes back
  with nothing focused. A full build focuses `card-m043`. Pixels are identical. This is candidate C3.
- **4fa2012d:** runs on theme change or RebuildAll only.
- **511c8a5a, d9c03cc4, 29f7c2ce:** cost something only when used or shown.
- **b9d212fa:** costs only while tweens tick.
- **36e69505, e6ef4a12, f2db76aa:** TableView's `Body` still uses the one-arg `RenderWith(Row)`.
- **22932136:** the TableView grip adds 2 delegates per build. Negligible.
- **4cbb3556 (with f9907e4e):** adds 8 B to every element: box 600→608 B, column 656→664 B, label 752→760 B. Accepted,
  but every new field costs on every element.
- **Aperture's 1cc6e2ff:** one build per width crossing. Behaviour note: the strip shows at 150 % with the default 960
  logical width.
- **Aperture's 7365d636:** gated by `ArrowKeysMoveFocus`.
- **Aperture's 5da715ee:** one `SameEntry` per build.
- **Aperture's d833deb5, 0dcf5844, 867e0768, db1ddd21, a5ddefec:** player and TV paths only. Not on desktop landing or
  resize.

**CANDIDATES**

**C1. reactivity-aperture-kept-page-evicted-pictures (correctness; expert 4 found it)**
- **What.** When the poster cache's count cap pushes out a kept page's pictures, it disposes them. The page comes back
  on Back with no build, and those tiles draw blank. The fix: in `ShowKeptPage`, ask the cache again for every kept
  picture whose source was disposed, and let each one land in place.
- **Correction to the proposed fix.** You cannot find these pictures by `ImageElement.Key`. Every picture that has
  shown has a null Key:
  - `ShowPicture` sets `element.Key = null` (ApertureApp.Cards.cs:612).
  - A card made from a picture already in the cache never gets a Key. `Waiting` sets it only when `ArtInPlace` returns a
    wait (Cards.cs:468).
  - So a search by Key would find 0 of the 42 disposed pictures.
- **Needed instead:**
  - **Detect** a disposed source with `element.Source is { IsLoaded: false }`. `SkiaImageSource.Dispose` sets `_bitmap`
    to null, so `IsLoaded` turns false. No counter is needed.
  - **Find the URL** with an app-side lookup from source to URL, for example a `ConditionalWeakTable<IImageSource,string>`
    filled where PosterCache makes the picture (`PosterCache.UrlOf`). Do not add an element field: every field costs
    on every element (4cbb3556).
  - **Re-ask** for each such element:
    1. Set `Key = url`.
    2. Clear the dead source with `PictureLook(element, null)`, which matches what a waiting make shows.
    3. Call `_posters.Get(url, null, inPlace: true, out own)`.
    4. Register the `ArtWait` the way `Waiting` does: `WithRef`, the `_artWaits` chain, `AskToPruneArtWaits`.
    5. If `own` is true, call `ShowPicture` at once.
- **Fits the landing path (d7eedc4b, e8b37be9):** yes. `Land` needs three things: `wait.Current`,
  `element.Key == key` and `CanTakePicture`. The element is hosted after `ShowKeptPage`, so all three hold. The only
  new step is making a wait outside a build.
- **Keeps the Back win:** yes. Back still skips the build of about 285 elements. The extra cost is one walk of the kept
  page plus, per evicted picture, one download and one in-place landing (9 elements laid out, 10 measured). This
  applies only after the cap has evicted kept pictures, that is, after about 400 newer pictures.
- **Alternatives:**
  - **Dropping the page when any URL left the cache** loses the win in exactly the long sessions it targets. The kept
    pictures are never touched while the user is away, so least-recently-used puts them first in line for eviction.
    Use it only as a fallback.
  - **An eviction counter in `IsStale`:** I agree with expert 4 against it. Every trim would count, including
    evictions of unrelated pictures.
- **Evidence:** expert 4, headless, 600 fake films, 400 item pages. 42 of 53 kept pictures were disposed and 0 were
  re-asked. An un-kept Home re-asked all 11.
- **Real app:** long Aperture sessions that use Back.
- **Expected:** no blank tiles. Back stays at 13–15 KB plus one landing per lost picture.
- **Cost:** small, app-only, about 40 lines plus a headless test (Back gives 0 disposed sources after landing, requests
  equal the number lost, no build). No public API.

**C2. reactivity-junction-blame-keeps-rows (perf, strongest)**
- **What:** three changes to the Blame list (JunctionApp.Blame.cs:117):
  - Use the two-arg template `RenderWith((l, _) => BlameRow(...))`.
  - Compute `runStart` once per blame result, cached by the `lines` reference.
  - Invalidate rows (`InvalidateRows`, or key the list by content) when the content, `DiffCodeSize` or `CodeFont`
    changes. `BlameRow` reads all three.
- **Evidence (headless, jrepo fixture, blame on Window.cs, 39 rows realized; before → after):**

  | Action | KB per action | Elements made |
  |---|---|---|
  | Folder Right/Left | 441.0 → 56.9 (−87 %) | 378 → 48 |
  | Filter key | 460.5 → 75.5 (−84 %) | 393 → 63 |
  | Resize step | 205.5 → 77.9 (−62 %) | 152 → 42 |

  0 pixels differ (jn-px0 vs jn-px1).
- **Real window (AOT, today's main, blame shown):** a tree toggle costs 435–448 KB and 328–340 elements made. A 360 px
  drag costs 1,116–1,374 KB and 820–852 elements made.
- **Expected:** about −85 % per toggle or filter key, about −60 % per drag.
- **Cost:** about 15 lines, app-only. Risk: stale rows if an input is missed. The framework already handles theme and
  scale.
- This is the real-app half of grid-tableview-keeps-rows.

**C3. reactivity-aperture-kept-grid-focus (small; objection 2 on d3a18814)**
- **What:** after a resize while away, the kept grid shows with no focus. Fix it one of two ways:
  - Count the columns per row in `IsStale`. That drops the page; it only saved 220.7 → 186.5 KB there anyway.
  - Or focus the live cursor card after `ShowKeptPage`.
- **Evidence:** headless: kept focus is none; full-build focus is `card-m043`.
- **Cost:** tiny.

**C4. reactivity-vesper-markdirty-all-parts (low)**
- **Rename and Options fields:** they call `MarkDirty`, which rebuilds every part on every key (CommanderApp.Rename.cs,
  Options.cs:112). Using `MarkViewDirty` drops a key from 310 to 132 KB (−57 %), with an identical frame.
- **Detail-view resize:** `OnWindowResized` (CommanderApp.cs:3526) calls `MarkDirty` when `WindowFitChanged` is true.
  Parts are about 92 % of a resize build. Real window: 778–786 KB, 3 builds, 33 part builds and 477–486 elements made
  per 360 px drag. Fix: bump `TrailRevision` only and do a view-only build.
- **Cost:** small, app-only.

**REAL WINDOW**
- **Hold:** 1 hold (h1), 87.2 s, mutex `Global\HultUI-r20-desktop`.
- **Launches:** 4, all NativeAOT: Aperture (fake library), Junction (jrepo), Vesper (left/right fixtures), Meridian
  (shop).
- **Input:** in-process keys only. Drags were Win32 timer steps framed by WM_ENTERSIZEMOVE/EXITSIZEMOVE. Focus taken 0
  times, no screen capture.
- **Desk:** DISPLAY2 3840×2160 at 150 % (primary) and DISPLAY1 2560×1440 at 100 %, both 120 Hz. Steam was running.
- **Idle gate failed:** "NOT idle after 4 min: blocking process: testhost" (another expert's suite). I ran anyway. I
  report counts and bytes only, no timings.
- **Probe line cost subtracted:** AOT `Type.Name` allocates 39–48 KB per mark in Aperture.

**WAITING, RE-RANKED**
1. **grid-tableview-keeps-rows (with 1):** promote the real-app half as C2. Framework half: TableView with nothing
   changed costs 840.4 → 60.2 KB per owner build (927 → 52 made); with one item replaced, 920.6 → 162.9 KB. It still
   has no app user on a hot path. It also needs `InvalidateRows` when columns change, including Frozen. Vesper's
   Rename preview (`RenderWith(RenameRow)`, Rename.cs:286) has few rows and rides with C4. Keep waiting until an app
   adopts TableView.
2. **junction-files-first-open:** real window: 4,082 KB on the UI thread, 3 builds, 211 made, once per session.
   Headless: 479–511 KB. Low.
3. **reconcile-keyed-match-alloc:** still under 10 % of an action:
   - History Down: 1.13 KB of 14.9 KB (7.6 %).
   - Vesper Tab: 1.20 KB of 16.0 KB (7.5 %).
   - Aperture: 0.84–1.75 KB of 13–48 KB.

   Let it ride with the next TreeDiffer change.
4. **aperture-poster-card-cost (with 8):** grid Down costs 40.4 KB per key; kept Back 13–15 KB. Low.
5. **part-place-stale-double-build:** Part.cs is unchanged since round 19. Low.
6. **These four are unchanged with no new number:**
   - junction-colours-before-rows-route-a
   - junction-summary-overtaken-at-start (AsyncLoader untouched)
   - vesper-local-waiting-text (Pane.cs:1194 unchanged)
   - junction-changes-leads (with 7, 8): screen-reader behaviour, not cost.

**EXAMINED, NOT WORTH IT**
- **Meridian URL typing with Params open:** 80–83 KB per key, 1 build, 59–63 made. With Headers (the default tab):
  3.9–4.0 KB and 0 builds. Rare, and the build is small.
- **Junction Files Down:** 0.2 KB, 0 builds.
- **Junction menu Escape:** 0.2 KB.
- **Kept Home after a resize:** keeps its scroll offset, where a full build scrolls the least. Benign.

**NEEDS THE USER:** none. C1–C4 are app-only, add no public API and change no pixels. C1 restores pixels that should
have shown.

**FILES**
- **Worktree clean:** the expert's own worktree (detached at 488c0b5e). Probe patch reversed, the Blame and TableView
  probe edits reversed by hand, six ProbeR20 test files deleted, `git status` clean, build server shut down, no
  processes left.
- **Code read:** `apps/Aperture/Aperture/ApertureApp.Cards.cs` (lines 177, 455–612),
  `apps/Aperture/Aperture/ApertureApp.KeptPage.cs`, `apps/Aperture/Aperture/PosterCache.cs` (lines 450–470),
  `apps/Junction/JunctionApp.Blame.cs`, `apps/VesperCommander/CommanderApp.cs`,
  `apps/VesperCommander/CommanderApp.Rename.cs`, `src/HultUI.Core/Builders/TableView.Render.cs`.
- **Probe and logs:** `C:\Users\fredr\AppData\Local\Temp\claude\s\031310194617\scratchpad\r20-reactivity\`
  - `probe20.patch`, `probe20-apps.patch`
  - `jn-b0-1.txt`, `jn-b1-2.txt`, `jn-px0.txt`, `jn-px1.txt`, `table-1.txt`, `ap-1.txt`, `ap-2.txt`, `vs-1.txt`,
    `vs-2.txt`, `md-1.txt`, `size-1.txt`, `desk-h1.txt`, `gate-h1.txt`, `locks.log`
  - real-window harness in `start\` and `rest\` (`batch20.ps1`, `sum20.py`)
- **Expert 4's probe:** `C:\Users\fredr\AppData\Local\Temp\claude\s\031310194617\scratchpad\r20-dotnet\ap\src\Program.cs`
