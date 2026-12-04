# Round 20 survey, expert 8: App workloads

SATISFIED: no

**Method.** I published the five apps on NativeAOT at 488c0b5e into `r20-apps\aot\` and wrote READY.txt before any
hold. All five exit 0 with 0 IL warnings.

I also published two bases from detached worktrees (since removed):
- `base` at 5dffc6c5, round 19's release: all five apps.
- `pre19` at e3b7302b, round 19's survey base: Aperture, Junction, Vesper and Meridian.

Every launch was a guarded real window on the 4K. Aperture signed in to the real Jellyfin with the key-file path only.
Byte figures are UI-thread KB counted from frames only (see the note at the end of REAL WINDOW). Pairs of runs were
alternated between holds.

REVIEW:
- **Round 19 helped the real apps (pre19 → aot).**
  - **Aperture Back, real server** (d3a18814): Back to Home from a film page 229.9 → 51.9 KB (−77 %, the first Back
    after cursor keys). A second time 216.0 → 29.7 KB (−86 %). Back to a library's grid from a film 185.1 → 42.2 KB
    (−77 %).
    - It does not help Home ↔ a library. Back to Home from a library stays 219–257 KB on all builds, and Forward to the
      library 183–200 KB → candidate 1.
    - The Landed −95 % (fake library) is −77…−86 % here.
  - **Picture deadline** (3132bead): healthy runs unchanged. 56 of 56 cache entries decoded on every side, no picture
    failed.
  - **Rest purge** (d2fa02ee), real server at 4K: DXGI local 100.4 → 81.4 MB (−19 %), non-local 55.6 → 25.1 (−55 %),
    private 245.3 → 195.6 (−20 %), working set 213.9 → 183.4 (−14 %). Skia's cache went from 69.9 MB in 201 resources
    to 18.5 MB in 91. pre19 stays at 99.4 / 54.6 / 243.4.
  - **Vesper Tab** (acf21785), with 11- and 12-segment trails: 92.1 → 16.0 KB a Tab (−83 %), 1 frame each.
  - **Vesper viewer close** (43e92a52, 3,757-line C# file): 3 s after the close, working set 154.4 → 133.9 MB,
    committed 29.5 → 9.9, heap 16.1 → 9.8. pre19 does not collect.
  - **Junction start with src\ and tests\ deleted** (7578917c):
    - all-thread MB by 1.2 s: 148.4 → 21.9;
    - GCs by then: 9/8/2 → 1/0/0;
    - heap after a full GC: 53.1 → 7.7 MB;
    - working set 185.0 → 122.3 (−34 %), private 195.9 → 135.1 (−31 %).
  - **Junction trees** (ebdeae54): Files folder keys 8 KB each. Files 22 Downs 2,714 → 2,237 KB (files shown
    included). Commit 12 Downs 2,204 → 1,053 KB.
  - **Meridian TextArea resize** (c994a2e3), real 59,744-character body (136 long lines), 21-step drags: shrink 914.2 →
    937.9 KB (+2.6 %), grow back 301.0 → 324.2 (+7.7 %). base equals aot. UI cycles: shrink 253 → 260 M, grow 263 →
    230 M (single samples). There is no gain at this size; the range bookkeeping costs about 1.1 KB a step. That is an
    observation for expert 5, under the bars.
- **Main's 120 commits cost the desktop apps almost nothing (base → aot).**
  - Equal on both sides: working set at rest (Junction 119.9 / 120.0, Vesper 94.6 / 94.7, Meridian 95.9 / 95.9,
    Aperture 213.9 / 213.8 after the walk, Reel 253.0 / 253.3), DXGI (Aperture 100.42 both, Reel 262.33 both), idle
    wakes, start-up shares, and frames per step.
  - **Objection (small): f9907e4e's `Element._textInput` adds 8 B to every element.** A JIT probe gives `Box.New` 600 →
    608 B and `Text.New` 672 → 680 B (+1.3 %); 1ff0d3b6's bool fits the padding.
    - Every build pays it. The figures repeat to the KB in two holds: Vesper +0.5…0.7 % a step (Tab 318.6 → 320.9 KB,
      viewer PageDown 2,982 → 2,998), Junction +0.4…0.7 %, Aperture navigations +1…1.5 %.
    - It is below every bar. For expert 6 or 1 if a rare-field holder is ever made.
  - **Free on the desktop, checked:**
    - b3fcf7c1: Linux only; a null check on Windows.
    - c74e0563: an SDL event watch, one reverse P/Invoke per event that returns at once, no allocation.
    - af2f8aff: desktop apps now let the display sleep unless a film plays (they all held it awake before); no cost.
    - d17e5dc9, 06f45a54, 3a7075b9, 6aabfba2: Reel's exe grows 7.39 → 9.92 MB (+34 %, System.Net.Http). The
      HttpClient and the proxy are lazy, so a local file pays nothing: working set +0.3 MB, start-up shares equal,
      playing wakes 615 / 632 a second.
    - Aperture's D-pad commits (f9422cd0, 463bac09, 5d696d9c, 7365d636, 5da715ee, f6d84347) are gated on
      `ArrowKeysMoveFocus`, off on the desktop: shelf Rights cost 0.2 KB a key on all builds.
    - Also free: 1cc6e2ff, db1ddd21, 867e0768, d833deb5, 0dcf5844, 876df927 (player only) and 5cc043c3.

CANDIDATES:
- id: apps-aperture-kept-page-home-and-grid (owner 6; with 4 for the eviction interaction)
  what: The page kept for Back is dropped whenever another page is kept (`KeepPage` → `DropKeptPage`,
  ApertureApp.KeptPage.cs:115, before `ShowKeptPage`). So Back, Forward or the rail between Home and a library never
  reuses a page. Fix it either by:
  - (a) a swap: when the page arrived at is the kept one, take it out before keeping the page left. Still one page.
  - (b) Home kept beside the last grid: two pages.
  evidence: Real server, 4K at 150 %, frames only, 1 frame each.
  - aot Back to Home from a library: 223.7 / 223.5 KB. Forward to the library: 185.7 / 185.6. pre19 and base are the
    same (219–236 and 183–200).
  - After library → film → Back (42.2 KB, kept), the next Back to Home is 220–257 KB.
  - The kept Backs measured in the same walks: 29.7–51.9 KB to Home, 40.3–42.2 to a grid.
  real app: Aperture, returning to Home after visiting a library, or switching Home ↔ a library by Back, Forward or the
  number keys: several times a session.
  expected: −80…−88 % UI bytes on those navigations (about 220 → 30–50 KB). (a) covers the toggles; (b) also covers
  Home after film → grid.
  cost: small for (a), small–medium for (b).
  - (b) keeps about +0.27 MB more (one more page) and widens question 79's one-page limit: NEEDS THE USER.
  - Both raise exposure to expert 4's disposed-picture regression: fix that first.
  - No API, no pixel change.

REAL WINDOW:
- **Desk:** at every hold the 4K was primary (3840×2160, 150 %, 120 Hz) with the 1440p at 100 %, 120 Hz to its left.
  - All windows opened on the 4K: Aperture, Junction and Meridian 2182×1406 physical (1455 logical); Vesper 1240×820
    logical; Reel 1942×1196 physical.
  - Timer resolution 1 ms (Steam). The OS cursor was outside the windows.
  - The idle gate failed before every hold (mean 18.6–24.3 %, the other surveys).
- **Holds:** h1 224 s (waited 0 s), h2 186 s (80 s), h3 193 s (287 s), h4 182 s (296 s).
- **Safety:** 23 launches, all ok. 0 foreground takes, 0 nvlddmkm events, no screen reads. The host's CBT hook refused 2
  activations in one launch (h1 base Aperture), with no take. The display was kept awake during holds; there were no
  stalls. Aperture's config folders are deleted, and no file contains the user name.
- **Only the real window showed:**
  - Home ↔ library rebuilds on the real server.
  - The real-server rest purge sizes above.
  - The first launch of the aot Meridian exe cost +58 MB working set and private, with a 383 KB NVIDIA GLCache entry
    written during that launch. The second launch is equal (95.9 / 95.9 MB), so it is the shader cache and I excluded
    it.
- **Expert 4's eviction check** (the orchestrator's message): **not run.** It came while my 4th and last hold was
  queued, and no planned hold had 30+ film pages.
  - Real-server cache counts for the estimate: Home 21 entries (9.5 MB); 33 after one film page (+12); 56 (35.2 MB)
    after a second film page, a library and Back/Forward.
  - At ~12 entries a film page, the 400 cap is crossed after about 30 film pages, sooner with library scrolling. That
    is earlier than expert 4's 45–50.
- **Frame shares (aot, frames after start):**

  | App and scenes | render | flush | present | layout | other | style |
  |---|---|---|---|---|---|---|
  | Aperture (Vulkan) | 36–38 % | 38–40 % | 16–17 % | 3–4 % | 2–5 % | 0.1 % |
  | Junction | 53 % | 33 % | 6 % | 4 % | 5 % | – |
  | Vesper (Tab + viewer) | 47–48 % | 32–33 % | 8–10 % | 0.4 % | 10–11 % | – |
  | Meridian (body walk) | 48 % | 43 % | 5 % | 2.5 % | – | – |
  | Reel, playing | 51 % | 13 % | 33 % | – | – | – |

- **Start-up shares (to the first frame):**
  - GL apps: window 48–62 %, first frame 23–27 %, before SDL 12–22 %.
  - Aperture: GPU 34–37 %, first frame 20–25 %, window 20 %, before SDL 16–19 % (this includes the sign-in).
  - Reel: GPU 48 %, window 20 %, before SDL 15 %, other 14 %.
- **Idle wakes a second** (probe threads excluded), equal on all builds:
  - Aperture at rest 111–113: NVIDIA's Vulkan threads ~97 + 10 + 4; the app's own threads ~0.5.
  - GL apps 11–13 (the driver's one thread).
  - Reel paused 120, playing 615–632.
- **Working set by area (aot):**
  - **Aperture after the walk:** working set 213.8 MB, private 246.8. Of that:
    - GC committed 23.2 (heap 9.8);
    - decoded pictures 35.2 (56 images; 2 heroes, 1920×1080 and 2176×1224, 18.1 MB);
    - DXGI local 100.4, non-local 55.6;
    - the rest, ~150 MB, is native (Skia, the Vulkan driver's private bytes, code).
  - **Junction:** 122.3 MB after a full GC (heap 7.7); 187.7 after the four-view walk (heap 32.6).
  - **Vesper:** 94.7 at rest; 155.5 with the viewer open; 135.0 after the close.
  - **Meridian:** 95.9 idle; 124.1 after the body walk.
  - **Reel:** 253.3 working set, private 476.0, DXGI local 262.3.
- **Other real-app numbers (known costs, no new candidate):**
  - Meridian, typing into the 59,744-character body: 129.6 KB a key, 1 frame (textarea-chunked-document, parked).
  - Meridian's Body tab first open: 1,631 KB.
  - Junction Changes onto deleted files: ~330–580 KB plus ~65 KB in 2 frames a key, like a Commit first visit
    (junction-colours-before-rows-route-a).
  - Vesper viewer PageDown: 300 KB a page (Examined: row recycling).
- **Harness note:** round 19's `sum19.py` added a key's handling bytes to the frames' bytes, which already include
  them. Its step totals counted handler-heavy steps twice: Vesper Tab ×20 reads 638.8 KB there against 320.9 KB from
  frames only. The Landed rows quote frames.

WAITING, RE-RANKED:
- **Suite (a):** low. App threads ~0.5 wakes a second against NVIDIA's ~111.
- **Suite (d):** low. Meridian's real body showed no wrap-range gain at 60k characters.
- **Suite (j) and (k):** already closed in round 18 (ArtworkLandingTests and the HomeShelfTurn tests).
- **New suite (l):** an Aperture fake library walked Home → library → film → Back → Back, and Home ↔ library by
  Back/Forward ×2, counting elements made a Back. It would guard candidate 1.
- **aperture-poster-card-cost:** low, no new number. The real Home's first shelf turned no page in 14 Rights (0.2 KB a
  key, 9.6–15.1 KB in all).
- **aperture-signin-user-message:** still reproduces (ApertureResult.cs:46).
- **junction-review-old-path:** still reproduces. JunctionApp.Review.cs:1187 uses `d.OldPath ?? c.File`, and `OldPath`
  is never set (`RenamedFrom` at GitRepository.cs:2477). Outside plan 17.
- **junction-leads (remaining):** unchanged. No Junction code commit since round 19 besides 5cc043c3's icon import.
  Outside plan 17.
- **aperture-poster-as-hero group:** none of the heroes decoded on the real server was a poster (1920×1080 and
  2176×1224 backdrops).
  - tmdb fallback and the GitLab glyphs: no source change (44bb21d9 touched only test comments).
  - Both Meridian items still reproduce: MeridianApp.cs is untouched since round 19 (MinWindowWidth 760 at :146).
- **fedora-local-dotnet:** its condition is met. Fedora's `updates` now has dotnet-sdk-11.0 11.0.100-1.fc44. The
  installed rpm is dotnet-sdk-10.0-10.0.112, and both links are still in place (`which dotnet` gives
  /usr/local/sbin/dotnet). See NEEDS THE USER.

EXAMINED, NOT WORTH IT:
- Reel's +2.53 MB exe: nothing at run time for a local file (see REVIEW).
- Meridian aot's +58 MB on its first launch: the per-exe GL shader cache; equal on the second launch.
- Vesper's Tab with deep trails: 16.0 KB a Tab, as Landed (16.4); the long trails do not defeat it.

NEEDS THE USER:
- **fedora-local-dotnet:** in WSL, install dotnet-sdk-11.0 from `updates`, then remove `/usr/local/share/dotnet` and the
  two links (`/usr/local/bin/dotnet`, `/usr/local/sbin/dotnet`). This needs sudo; I changed nothing.
- **Candidate 1 (b):** keep Home beside the last grid (two pages, about +0.27 MB). This widens question 79's one-page
  answer; variant (a) keeps one page and needs no decision.

FILES (all in `C:\Users\fredr\AppData\Local\Temp\claude\s\031310194617\scratchpad\r20-apps\`):
- Publishes: `aot\` (with READY.txt), `base\`, `pre19\`. Hosts and publish scripts in `start-x\`, with logs `pub-*.log`
  and `publish-*.log`.
- Holds: `rest\common20.ps1`, `scenes20.ps1`, `batch20.ps1`. Analysis: `sum20.py` (frames only), `wakes20.py`,
  `startup20.py`.
- Output: `rest\runs\h1..h4*` (`.out.txt`, `.frames.csv`, `.startup.txt`, `h*.jsonl`, `h*-windows.log`),
  `rest\runs-h1..h4.log`, `locks.log`, `gate.log`.
- Element size probe: `elsize\`, `elsize-base\`, `elsize-aot\`.
- Fixtures: `fx\` (`jrepo` reset, `bigrepo`, `vview`, `coll20` from `mkcoll.ps1`, `bands.y4m`).
- State: my worktree is clean at 488c0b5e. The base worktrees are removed and build servers are shut down. None of my
  processes are running; the VesperHost running from `aot\` started after my last hold, so another expert's.
