# Round 22 survey, expert 8: app workloads

Measured on 08dc19a8 (main e0a88fe8 merged in as dfba377b, plus the archive move).

SATISFIED: no (the expert gave no yes/no line; its candidates clear bars. The section below headed "Satisfied" is
what round 21 did for the real apps.)

**Setup.** NativeAOT guarded hosts in a real window on the 4K screen at 150 %. Timer resolution 1 ms (Steam holds it).
4 holds, the cap: h0test, hA, hB and hC. 0 foreground takes, the gate passed every time and the display stayed on. The
worktree is clean at 08dc19a8, the build servers are shut down and no process is left. The shared hosts and READY.txt
were delivered earlier; a note on the extended hosts in `aotx\` was appended. Aperture signed in to the real server
once. Downloads were off for that run, so the season download used the fake library only. No system notification
showed.

## Satisfied (round 21 in real apps)

- **Aperture after leaving the player (real server):**
  - The cache went 51 → 53 entries while scrubbing (2 sheets kept), and back to 51 after leaving.
  - GPU local memory went 710.6 MB → 172.5 MB on leaving → 94.7 MB at rest (the item page had 87.7 MB). The mpv and
    CUDA threads are gone.
  - 8 Rights that cannot move in the library grid draw 0 frames (0.9 KB).
- **Junction:** History Down 0.4–0.55 KB input a key, 0 builds, 1 frame. Tags Down about 0.1 KB a key, 0 builds.
- **Vesper:** Ctrl+T, Ctrl+Tab and Ctrl+W each cost 2 builds and 5 parts (round 21: 12 → 5). An unwrapped reader
  resize builds nothing: 66.6 KB a step on the first drag, then 28.8–30.6 KB a step.
- **Meridian:** opening a tab from the palette and Ctrl+W each cost 1 build and 2 parts (round 21: 4 → 2).
- **Vesper resize with a reader listening:** a UIA client in its own process, a11y on. UI bytes per drag match the
  a11y-off run to 0.1 KB (1,332.0 / 575.9 / 612.4 / 575.9 KB per 20-step drag; wrapped 51.9 / 51.0 MB). The client got
  38–62 bounds events per 20-step drag, about once per drag at rest, not once per step.

## REVIEW (main's commits on the desktop)

- **Brand icon** (19693ff4, 93c9fd05, 2fa277e4, d073613d): touches only docs/brand, scripts and the package icon. The
  apps pay nothing.
- **Exe growth vs round 21:** Junction +144 KB, Vesper +199 KB, Meridian +170 KB, Reel +78 KB, mostly the Linux code
  compiled in. Start-up shares are still within round 20's ranges, and wakes at rest are unchanged (GL apps 10.3–10.7
  a second, Vulkan apps 112–113).
- **`_app.Post` (eea0d076, 9f0d2d1e):** free.
- **Meridian keyring (41ccc3fa):** one parked thread with 1 context switch in the whole run and 0 wakes at rest.
- **Meridian folder defaults (3c7fe85d):** `ReadFolderDoc` checks the file on disk (`new FileInfo`) for each folder
  level, on every editor build and on each URL character. That costs nothing measurable on a local disk. On a network
  share it would cost a round trip per level. Not measured.
- **Aperture season download (fake library: 3 × 40 MB):**
  - Season page: 1 view build and 1 frame a second, about 88 KB a second on the UI thread.
  - Home: builds only when an episode finishes. Each finished episode shows an in-app toast (15 + 23 frames, 17 KB
    once), not a system notification.
  - Working set +4 MB, 0 GCs, 3.4 MB allocated for 120 MB downloaded.
  - Wakes 360–382 a second against 112–131 at rest. The extra ~250 a second are on thread-pool threads shared with the
    in-process test server, so they cannot be split.
- **Frame shares in steady walks:** Junction keys render 50 %, flush 35 %, present 12 %, layout 2 %; Vesper keys
  render 36 %, flush 51 %, layout 7 %; Meridian typing render 64 %, flush 26 %; Aperture Home and library keys render
  28 %, flush 53 %, present 15 %; Aperture playing render 78 %; scrub render 49 %, present 21 %. Junction's render
  share is 50 % against round 21's 33 %, but the walks differ, so it cannot be tied to the SkiaSharp 4.158.1 update
  (3f673f41).
- **Start-up shares to the first frame** (before SDL / window / GPU / first frame): Junction 13 / 63 / – / 22 %,
  Vesper 12–13 / 59–61 / – / 25–26 %, Meridian 24 / 55 / – / 20 %; Aperture fake 12 / 27 / 48 / 11 %, Aperture real
  13 / 14 / 25 / 46 % (the first frame waits for the server's Home); Reel empty 19 / 26 / 43 / 10 %.

## CANDIDATES

1. **vesper-wrapped-reader-resize-all-lines** (1, with 5)
   - What: `RebuildViewerHeights` measures every line's wrapped height on every width step (`WrappedHeight` for each
     line).
   - Evidence: a 1 MB markdown with 6,021 lines and wrap on costs 2.55–2.65 MB a step on the UI thread (51–53 MB per
     20-step drag, both holds). Unwrapped it costs 29 KB a step. The W toggle costs 13.2–13.5 MB once. Junction's
     `RebuildDiffHeights` uses the same pattern.
   - Real app: Vesper's F3/Shift+F3 reader with W on, a big log or document, then a resize or snap.
   - Expected: only rows on or near the screen are measured, so a step costs what those rows cost (about −90 % on big
     files).
   - Cost: medium, because the scroll position must stay anchored while estimated heights settle. NEEDS THE USER if
     the scrollbar thumb can shift.
2. **junction-branches-folder-steps-build** (6)
   - What: a Down onto a folder row, and onto the leaf right after it, still builds the view. `MoveBranchSel` takes
     the live path only when the cursor is a leaf already on the picked branch.
   - Evidence: in a clone with 244 branches (243 in `origin/` folders), 20 of 20 Downs built: 40.4 KB a key, against
     History's 0.5 and Tags' 0.1.
   - Real app: every repository whose remote branches show in folders.
   - Expected: 40 → under 1 KB a step.
   - Cost: small to medium (the old pick's mark must still clear).
3. **reel-stills-decoder-threads** (3, alongside expert 3's per-file leak)
   - What: `MpvFrameSource` sets `hwdec=no` and no `vd-lavc-threads`, so every stills core starts 16 FFmpeg frame
     threads.
   - Evidence: below, under the Reel lead.
   - Expected: 1–2 threads per stills core, about 20 → 5 threads per file. Each still is decoded on its own, so the
     extra threads buy nothing.
   - Cost: one option line.
4. **vesper-reader-pan-frame-bytes** (1/2, measure first)
   - Evidence: an unwrapped pan step allocates 65 KB in the frame in a real window (layout 24 %, render 41 %), with 0
     builds and 0.24 KB of input. Round 21's headless figure was 6.0 KB.
   - Next step: find which pass allocates.
5. **junction-files-down-preview-builds** (6, measure first)
   - Evidence: 30 Files Downs gave 28 view builds, about 101 KB a Down (17.9 KB input + 83 KB frame), as each preview
     landed. 23.3 MB were allocated across all threads.
   - Expected: the preview's landing builds only the preview.
6. **aperture-sheet-loh-gen2** (4, low)
   - What: `PosterCache.cs:437` reads each sheet with `ReadAsByteArrayAsync` and then copies it into an `SKData`. That
     puts ~16 MB of large-object-heap arrays into each scrub pass.
   - Evidence: GC counts went 1/0/0 → 4/3/3 → 8/7/7, i.e. 3 full (gen2) collections per pass. The rest of the walk had
     0.
   - Expected: 0 gen2 per pass. The managed heap is only 3–4 MB, so each collection is small.
7. **aperture-player-memory** (3, measure first)
   - Evidence: playing a 1080p SDR file with nvdec over the LAN adds +576 MB GPU local memory and +931 MB private.
   - The demux thread woke 26,523 times in the first 8 s, filling mpv's default forward cache. HultUI sets no
     `demuxer-max-bytes`, so the defaults are 150 MiB forward and 50 MiB back.
   - 40 s after leaving, private is still +78 MB over the item page. The managed heap is 3.6 MB, so this is native
     memory.
   - A different cache size changes buffering: NEEDS THE USER.

**Expert 3's Reel lead, scaled:** 8 copies of the repo's 8-bit HEVC clip (1024×256), looped, N pressed 7 times.

- Per file: +20 threads (16 `av_hevc_df*` decoder threads + core, demux, vo, worker), +24 handles and +20.7 MB working
  set.
- Over the 8 files: threads 56 → 196, working set 265.7 → 410.4 MB, handles 613 → 781. 9 mpv cores were alive at the
  end.
- Expert 3's y4m clip has no decoder threads, which explains its +4.
- Estimate, not measured: frame pools grow with frame size, so about +85 MB per 1080p file and about +600 MB per 4K
  10-bit file. A season played through would hold that per episode until Reel closes.

## REAL WINDOW

- The desk did not change between holds: 4K at 150 % 120 Hz primary, 1440p at 100 % on the left.
- An OBS graphics hook (`graphics-hook64.dll`) is loaded into the Vulkan hosts and adds 2 threads.
- Resize frames driven by a timer do not appear in `HULTUI_FRAME_TIMES` (the TDRAG counter has them). A timer drag's
  missing frame rows are not "no frame".

## WAITING, RE-RANKED

1. **reactivity-meridian-breakpoint-focus:** still reproduces. Crossing 1,300 logical px with the 602k-character body
   focused costs 1 build and 5 parts, and the focus goes from `body-editor` to nothing. A key typed afterwards
   produces 1 input, 0 frames and 0 KB: it is lost. Build it, with suite scenario (j) as its test.
2. **a11y-reader-check-r21-findings,** by how often a user meets each:
   - (2) "new line" in one-line fields: every first character typed into an empty field in four apps (Meridian's URL,
     Aperture's search, Vesper's command line and filters, Junction's filters). Highest.
   - (4) Junction's lists named as panes, (6) Changes rows reading the status letter first, (5) Files rows always
     "level 1": on every entry and every row, Junction only. High.
   - (7) sidebar "unselected" noise and (8) the flat "1 of 155" set: every sidebar move. Medium.
   - (1) the reader's highlight left behind after a click-away menu close: mouse plus Narrator users only. Menu call
     sites: Aperture 46, Vesper 12, Junction 1, Meridian 1. Low.
   - Password fields: Aperture's sign-in and Junction's GitLab token, about once per account. Low.
   - (3) "Menu bar, menu bar": no app uses MenuBar (0 references), only the Fluent sample. Lowest.
3. **junction-wrap-off-line-numbers,** today's numbers: Commit open costs 1,238 KB and 3 builds, and a PageDown in the
   file list costs 39 KB a key. The walk did not scroll a diff body. The build step should check: 1 frame per key and
   per wheel notch on a wrap-off diff; UI KB per scroll step and per Commit open within ±5 %; W draws 1 frame, builds
   nothing extra and moves no row; fixed row height when unwrapped; reader order unchanged; the staging checkbox sits
   on the first line of a tall wrapped row.
4. **junction-sidebar-keyboard-followups:** no commit has touched the sidebar files since 5afb6092. Rank it with (7)
   and (8).
5. **junction-files-first-open:** 4,680 KB, 3 frames, 3 builds, once a session (round 20: 4,082). Low.
6. **aperture-signin-user-message:** still reproduces (ApertureResult.cs:46).
7. **junction-review-old-path:** still reproduces (JunctionApp.Review.cs:1187; `OldPath` is never set,
   GitRepository.cs:2452, `RenamedFrom` at :2477).
8. **aperture-poster-as-hero group:** no change. meridian-pane-choice-not-persisted still reproduces
   (MeridianApp.cs:157, flipped at :360, never saved).
9. **junction-leads:** `SelectConflict` is now at JunctionApp.Changes.cs:1764 and still has no test.
10. **scratch-fixtures-thinned:** still true. Round 21's runs, csproj files, `fx\coll` and `fx\left` are now empty.
    Every fixture was rebuilt in the expert's own folder.
11. **Suite scenarios:** (j) stays open, since the bug reproduces. (a) and (d) stay low. New proposals: (m) Branches
    Downs over folder rows build 0 times (with candidate 2); (n) a wrapped reader resize on a file of 1 MB or more
    stays bounded by the rows on screen (with candidate 1); (o) a fake season download builds at most once a second on
    its page, not at all on Home between episodes, and shows no system notification; (p) Reel's threads and handles
    stay flat over N × 8 files.

## EXAMINED, NOT WORTH IT

- **Meridian typing in a 602k-character body:** 1,178.7 KB per character, one full copy of the text. This scales
  linearly from round 20's 89k → 238 KB. It belongs to textarea-chunked-document, which the user parked until a real
  body passes 256k; this fixture is synthetic.
- **Meridian body-editor drags:** 9–13 KB a step without crossing the breakpoint. Round 21's text fix (643f20dd) is on
  the response pane, which this walk did not reach.
- **Aperture's second scrub pass** fetches the sheets again (16 MB). By design, since only 2 are kept.
- **Junction memory:** private after the walk is 177 MB (round 21: 178).

## NEEDS THE USER

- Candidate 1: wrapped heights estimated outside the screen, so the scrollbar thumb may move.
- Candidate 7: the player's buffer size.
- reactivity-meridian-breakpoint-focus is a plain bug fix with no look change; listed only so the user sees it is
  still open.

## FILES

Everything under `C:\Users\fredr\AppData\Local\Temp\claude\s\844325398871\scratchpad\r22-apps\`:

- `runs\` — outputs and logs, including `holds.log` and `launches.log`.
- `holdA.ps1`, `holdB.ps1`, `holdC.ps1` — the hold scripts.
- `harness\` — `launch.ps1`, `Driver22.cs`, `wakes.ps1`, `frames.ps1`, `probes.ps1`, `startup.ps1`, `uialisten.ps1`.
- `host\src\` — the host sources.
- `aotx\Aperture`, `aotx\Meridian` — the extended hosts.
- `fx\` — fixtures: `jrepo`, `vview`, `coll`, and the 8-file HEVC folder `season`.

The real-server dumps and config, and the fake downloads, were deleted. Nothing in the runs folder contains the user
name or a library title.
