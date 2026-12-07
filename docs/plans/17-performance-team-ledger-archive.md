# Plan 17 ledger archive

Older parts of [the ledger](17-performance-team-ledger.md), moved out on 2026-10-27 so the ledger stays
short. **Search this file (by candidate id, commit or date); do not read it whole.** The orchestrator moves
finished rounds here at the start of each survey (see the brief, "Keeping the ledger short").

## Landed, rounds 1–4

| Round | Commit | Candidate | Before → after |
|---|---|---|---|
| 1 | 46d60d9 | gl-vk-swapchain-rebuild-leak | Not a real VRAM leak (Task Manager bookkeeping; nvidia-smi and DXGI flat). Real cost: ~100 ms first-present stall per chained scRGB MAILBOX rebuild. Destroy-first for scRGB MAILBOX on Windows: resize 112 → 29 ms median, resize CPU 453–480 → 198–206 ms/s, stretched frames during resize 72 % → 0, Task Manager 1,416 → 173 MB per 40 resizes. IMMEDIATE, FIFO, 8-bit keep chaining. |
| 1 | 77686c5 | gl-no-depth-buffer | `SDL_GL_DEPTH_SIZE` 0, stencil 8 kept: GPU per GL window 55.3 → 46.8 MB at 2100×1350 (−15 %), 131.9 → 109.5 MB at 3818×2032 (−17 %); Task Manager, DXGI and nvidia-smi agree (~3 B/px). Start-up unchanged (probe first frame 427.8 → 427.2 ms, Junction 480.7 → 480.5). Junction, Vesper and a stencil-dependent FBO 0 scene byte-identical; a stencil-0 control broke the scene. |
| 1 | 414e192 | paint-text-zero-alloc | Index loops on the text draw path, `PrefixMeasurer` closure moved out, pooled corner `SKPath`. allocKB −10…−96 % on 43 JIT / 44 AOT rows; dense text 18.1 → 0.8 KB/op (AOT 29.8 → 12.5); TextInput keystroke 44.9 → 2.5; render pass ~0.1 KB/frame on text screens; time flat; goldens byte-identical. |
| 1 | 48927cf | runtime-aot-trace-type-name | Element trace names looked up only while recording (internal `FrameTracer.BeginElement`). AOT allocKB −10…−99.6 % on 40 rows, none up: resize 2,000 rows 685.6 → 2.9 KB/op (time −16 %), TextInput typing 59.0 → 2.4 (−10 %), deep nesting 75.5 → 4.8 (−12 %), tiles 7.7 → 0.7; AOT per-frame bytes now equal JIT. JIT flat. HULTUI_TRACE output identical event for event. Junction AOT frame not re-measured. |
| 1 | 96e48c5 | paint-image-zero-copy | `SetImmutable` on hand-over: SkiaImageSource's image shares the bitmap's pixels. Private bytes: Vesper 216 thumbnails 83.6 → 66.3 MB (−21 %), Aperture real library (27 posters) 85.0 → 67.3 MB (−21 %), GL window with 8 × 3840×2400 photos 1001 → 723 MB (−278 MB). Extrapolated up to ~260 MB at Aperture's 400-poster cap. Time and allocKB flat on all 83 suite rows; goldens byte-identical; GL readback exact. Vulkan not checked. |
| 1 | e808b23 | aperture-poster-decode-scale | Aperture artwork requested at layout size × display scale (25 % steps), by the side that decides a cover fit; refetched on scale change with the old picture as stand-in. Real library, 27 pictures: decoded 17.6 → 4.4 MB at 100 % (−75 %), 9.9 MB at 150 % (−44 %), unchanged at 200 %; private 63.8 → 42.9 MB (−33 %) at 100 %, 63.2 → 54.1 (−14 %) at 150 %; Skia mip cache 5.9 → 0 MB. At the 400 cap 258 → 65 / 145 MB. As sharp or sharper (≥1 source px per device px). Same fix for cast, chapters and request-server pictures. |
| 1 | b019c0b, 7096431 | a11y-uia-wrapper-rebase | Every surviving UIA wrapper points at the current tree after each diff; stale wrappers dropped; no per-diff full-tree index. Trees held after 200 toggles 221 → 1 (30–34 MB → 0 retained); ApplyChanges 47–211 → 0.3–1.4 KB per diff; new Windows-only perf rows with the real UIA bridge on a hidden HWND: allocKB −22 / −29 / −30 % (JIT and AOT), label edit min −5.4 %; 0 slower. UIA event stream identical (1,118 events); sibling navigation now current. |
| 1 | 627e6a6, 1f1ca1c, dbfb906, 42948b3, 1d364bd, 89261b3 | runtime-frame-floor (+ layout walk half, hover common ancestor, slider/number-field paint) | Steady and idle frames 0 B (tiles, dense text, tweens 0.6–0.7 → 0.0 KB/op; control screen repaint 1,296 → 0 B); Tab 28.4 → 0.3 KB (AOT 34.1 → 0.3); theme switch −62/−56 %; hover −83 %; component rebuilds −5.6 % alloc, −5 % time; 32 rows ≥10 % down, none up, JIT and AOT; 0 slower. Junction/Vesper AOT frames not re-measured. |
| 1 | 0178784 | text-word-alloc-diet | Word cache looked up in place by a span (kept alternate lookup, per-run font hash), exact glyph arrays, widths without glyphs, LRU node reuse. allocKB −10…−60 % on 17 rows JIT and AOT, none up (text/ellipsis 7,261 → 3,418 KB/op, text/wrap 3,093 → 1,572, richtext/open 18,172 → 11,211, 600-span paragraph 1,924 → 776); 0 slower; text/open −10 %, richtext/open −26 % min; output bit-identical over 1.78 M layouts; goldens byte-identical. |
| 1 | db0a287, ad4e365, 586cd35 | runtime-text-services-per-window | One SkiaTextServices per application (SDL, WinForms, headless; pinned set separate), disposed with the platform; surfaces dispose only services they built. 600 open/close cycles: +4 font streams, +44 KB private, +1 KB managed per cycle → flat. WinForms handle recreation 808 → 3 streams after 200 cycles. New row window/open a second window 0.500 → 0.265 ms min, 262 → 132 KB/op; 0 slower on 86 rows. Windows share bounded caches now (one UI thread only). |
| 1 | 5b439f9 | gl-vk-offscreen-scratch-pool | Scratch purge after the frame that follows a let-go F16 offscreen. GPU memory: 4-size cycle DXGI 215.4 → 154.1 MB (Skia pool 57.1 → 0.1), 40-step drag 458.5 → 242.5 MB (pool 203.0 → 0.1); nvidia-smi agrees. Resize time unchanged on drags and two-size toggles; +0.5 ms on new sizes, +1 ms (3 %) cycling 4 sizes. Unbudgeted alone changes nothing. GL has no such offscreen. Validation 0 messages, positive control 40. Trap: `GetResourceCacheUsage` counts only budgeted resources. |
| 1 | ec24cca | a11y-build-diff-garbage | Exact-length child arrays (leaves share an empty one), index walks, positional pairing until the first difference, one owner-slot lookup per list. Build 230 → 144 B/node; unchanged diff 121.7 KB → 176 B (3,001 nodes). a11y/edit every 10th 568 → 368 KB/op (−35 %), time −9…−10 %; UIA rows −41…−47 % alloc, label edit −8…−12 % time; JIT and AOT; 0 slower. Diff identical vs the old differ over 3,300 random pairs; UIA event stream identical (1,118 events); Linux a11y tests pass. |
| 1 | 1442802 | a11y-uia-reparent-wrapper | An element that moves to another a11y parent keeps its UIA wrapper; AT-SPI sends no cache-remove for a moved object and one children-changed:remove per moved child. Before, navigation to moved elements returned null and their events were dropped (6 of 16 in the reparent script). Other event streams identical (UIA 1,120, AT-SPI 6,886); allocation unchanged. |
| 1 | 618604c | (measurement) | Windows-only perf rows `a11y/tab through 300 fields, UIA` and `a11y/wheel 1,000 rows, UIA`. |
| 1 | 602765c, 858d638 | a11y-focus-state-on-tab | A focus move patches IsFocused on 2 nodes of the applied tree. UIA raises HasKeyboardFocus old/new before the focus event (was: at the next rebuild); AT-SPI answers current focus and drops its late duplicate signals. Allocation unchanged; Tab with UIA 0.351 → 0.350 ms. |
| 1 | d459bc2 | a11y-scroll-bounds-event | Scroll view nodes carry ScrollOffset; UIA raises Vertical/HorizontalScrollPercent on the view (Chromium's mapping, `browser_accessibility_manager_win.cc`) instead of a BoundingRectangle per on-screen node: 846 → 6 events, provider callbacks 11,844 → 84 per 30 notches; bounds and offscreen read live. a11y/wheel 1,000 rows, UIA −54 % min, −62 % median. Node still 136 B (packed states). AT-SPI unchanged (sent nothing before). |
| 1 | 6891682 | layout-truncation-clamp-basis | A MaxLines(1) label in a row starts at min(untruncated width, room), from a pinned MeasureCache entry (no new element bytes). Ellipsis rows −19…−42 % time JIT, −20…−43 % AOT, allocation −21…−52 % (text/ellipsis 4.75 → 3.32 ms, 3,418 → 1,887 KB/op); measurements per step halved; 0 slower. Pixels: ellipsis slack ≤ 0.89 px; zero-room cells draw nothing instead of overlapping. Goldens byte-identical. |
| 1 | 8026815 | layout-truncating-min-zero | A MaxLines(1) label's automatic minimum is 0 (nested boxes too); a label too narrow for its ellipsis draws nothing. Perf flat JIT and AOT. Fixes: Junction Branches name/tag overlap at 1200 px, Junction sidebar repo name/path running past the edge, Junction Tags subjects over the date column, Meridian's Send button off-window with a long URL. Exposed: Meridian's request tab titles and sub-tabs wrap at ≤1100 px and overlap the URL bar (follow-up 11e-fix); Junction's FlexShrink(0) "current" tag still overlaps at 1000 px. Goldens byte-identical. Images in scratchpad `truncation-minzero/`. |
| 1 | 0f56274 | apps-truncation-followups (Meridian) | Request tab titles one line (ellipsis, ≤220 px, narrow to 72 px, strip clips); sub-tabs one line in a sideways-scrolling strip; URL box clips; Chain, Assertions, History, Environments labels fixed. At 1100 px the editor gets its designed 228 px and the response pane fits (before: titles 4–11 lines deep over the URL bar, pane 179 px off-window). Breakpoint left at 1100 (asked the user). |
| 1 | e30ea9f | apps-truncation-followups (Junction) | Branch name cell clips; the name truncates first, then current/base/head/remote tags show whole or not at all; LAST COMMIT heading one line. No overlap at 1000/1200/1400 px. |
| 1 | 8925601, 0b4f9c8 | aperture-hero-scale | Heroes requested at hero box × display scale (25 % steps), by the cover-fit side, rounded up to a 128-device-px step; stand-in on scale change or step; TMDB w1920 above w1280; only the last 4 heroes kept. 150 %: item hero 0.699 → 1.022 source px per device px, request hero 0.639 → 0.958; item page private 62.1 → 67.6 MB (hero 4.2 → 9.0 MB). Resizing 7 steps 96.9 → 66.0 MB (8 heroes → 1); 7 pages 137.6 → 96.8 MB (106.1 before 11f). Request page at 100 % +7.4 MB (w1920, strict rounding kept by the orchestrator). Measured against the real Jellyfin and Seerr. |
| 1 | 42ba594 | meridian-pane-breakpoint | Response pane goes to the bottom below 1320 dip (rail 48 + tree 264 + editor 448 + pane 560); 1100–1319 px windows put the pane at the bottom (at 760 tall: pane 380, editor full width). Ctrl+\ unchanged; plan and README updated. Exposed: the bottom pane is a fixed 380 px, so a 1280×672 window (1080p at 150 %, maximized) leaves ~90 px of sub-editor (follow-up 11g-fix). |
| 1 | 685b835 | junction-branches-compact | Branches/Tags compact below 934 px of content (date only, ↑/↓ and eye headings, icon Checkout named "Checkout"); below 724 px LAST COMMIT/COMMIT move to the tooltip. BRANCH at 1000 px with the sidebar 48 → 165 px, 1200 px 160 → 277, 900 px 0 → 196. Narrow mode also hides the GitLab lock, pipeline glyph and MR chip that live in LAST COMMIT. |
| 1 | 6495969 | meridian-bottom-pane-height | Bottom response pane keeps 380 dip in windows ≥ 736 tall and gives way below, with an editor floor of 316 (chrome + five form rows) and a pane floor of 162 (flex minimums, no rebuild on resize). 1280×672 editor 252 → 316 (header rows 3 → 5), 1100×600 180 → 316, 760×540 120 → 316; 1100×760, 1200×800, 1400×900 unchanged. No splitter (design token; Meridian has no settings file). |
| 1 | 93511b5, 2f2937e | apps-scenario-virtual-selection-walk-a11y + apps-scenario-textarea-highlighted-json | 5 perf-suite rows (94 scenarios now): virtual/selection walk 1,000 rows (+ a11y bridge on, + UIA), text/open and text/wheel highlighted JSON (19,013 lines, 22,968 spans identical to HultUI.Syntax). JIT min 0.466 / 0.534 / 0.565 / 10.74 / 0.939 ms, 108 / 412 / 412 / 10,811 / 14 KB; realize ~10 % and a11y 12–18 % of the walk step (below the app survey's shares: 5 elements per row vs ~14 in Junction). JSON open median ≈ 2× min from GCs. |
| 2 | be88c6c | runtime-sdl-pump-closure | A real SDL loop pass allocates 0 B instead of 88 B (AOT 72). GL idle 5.5 KB/s → 0; GL spinner 3–4 MB/s → 0, no GCs; Vulkan idle 11.7 → 6.2 KB/s (display-colour poll left), spinner 4.45 → 0.41 MB/s (render target per frame left). Test on SDL's dummy driver runs in the normal suite. |
| 2 | fa2fa52, 68fd61b | runtime-paced-wait-spin | SDL on Windows rounded waits down (1 ms → 0); the wait now asks 1 ms more. Spinner 45–49k → 420–447 loop passes/s (224–245 → 2.1–2.2 per frame); UI-thread cycles −39…−57 %; frames/s 200 → 200 on GL and Vulkan, JIT and AOT; live resize still draws inside every step; headless suite flat. Linux/macOS not changed (SDL rounds correctly there per its source). |
| 2 | 845cd16, 21c8384 | vk-minimized-swapchain-lost | A Vulkan window that drew while minimized draws again: 0 → 26–31 frames in the second after restore; resize ErrorNativeWindowInUseKHR → 29–31 frames (F16 MAILBOX, 8-bit, FIFO). Minimized and dirty 252–264 → 47–49 loop passes/s; idle after restore 401–403 → 61. **Minimized windows are no longer drawn** (GL and Vulkan): GL with a 30 Hz change 129 frames per 5 s, 47–56 ms/s → 0 frames, 9–13 ms/s. Validation 0 messages (before: a leaked VkSwapchainKHR); resize stretch 0; suite flat. Video while minimized unverified (step 2b). |
| 2 | a06e152 | media-minimized-playback | 845cd16 stopped serving mpv while minimized: 236–240 drops per 10 s, avsync up to 151 ms, Reel's next file silent until restore (23.9 s), seeks 235–426 ms. A minimized window now serves its video undrawn (`IGpuImageSource.ServiceUndrawn`: setup + SKIP_RENDERING): 0 drops, avsync ≤ 2 ms, next file 589–612 ms, seek 45–48 ms. Audio was never broken. Process CPU at 1080p24 minimized 63–70 → 105–112 Mcyc/s (still below drawing: GL 162–178); mpv's vo thread does its normal per-frame work. |
| 2 | 70b256d, f6220cc | text-textarea-patch-keeps-lines | Same text handed back by a rebuild keeps the line starts (style/width/context/culture changes still re-wrap). New row text/rebuild around highlighted JSON 1.696 → 0.399 ms JIT, 2.051 → 0.424 AOT, 1,414 → 22 KB. Meridian URL keystroke with an 18,884-line response 3.00 → 1.70 ms, 1,612 → 182 KB. Fixed a real bug: row height kept the old font after a font-size patch. |
| 2 | 5c3a63d, 21eb56a | text-textarea-span-scan | Binary search on a running max of End (Meridian's spans overlap; End goes down 1,180 times), one reused list. JSON wheel 0.834 → 0.399 ms JIT, 1.584 → 0.412 AOT (AOT gap closed), 14–16 → 5 KB. Meridian wheel with find open 7.4–8.1 → 1.05–1.13 ms (−86 %). Contract: hand a new span list to change spans. Trap: AOT grid rows move 7–16 % with unrelated code layout (README note). |
| 2 | 35f2097, 5bc0509 | text-shaper-direct | HarfBuzz driven directly, one buffer and font per shaper (in-use guard for shared scratch). text/create 4.24 → 3.26 ms (−23 % JIT, −19 % AOT), 5,792 → 4,317 KB; JSON open −22/−20 %, 10,802 → 6,595 KB; styled bidi ellipsis −16/−17 %, −50 % KB; 6 rows −25…−50 % alloc; TextBench cold/latin −20 %, hebrew −14 %; 0 slower. Bytes per call 936 → 176. Bit-identical vs SKShaper over 72.6 k calls on Windows and 51.3 k on WSL Fedora (Linux lacks Indic/Thai/emoji fonts: compared as notdef there). Handles flat over 10 M calls. |
| 2 | 9661e41, 2a2a0fb | text-shape-cache-byte-bound | Shape/word/layout caches bounded by estimated bytes (24 / 4 / 4 MB; estimates within 6 % of measured), LRU by weight, one entry ≤ half the bound. Retained after close: CSV 23.2 → 4.2 MB, 5,000-block rich text 8.8 → 4.5 MB; 19k-line JSON kept on purpose (~22 MB: the TextArea's keystroke store until measure-lines lands). Hit rates identical on all 95 rows; 0 slower JIT; AOT grid moves are code placement (control build). Correction: the survey's 52/155 MB were probe-held documents; real totals 4–26 MB. |
| 2 | 02632c1, 60a3ef6 | paint-effect-object-cache | Blur filters (≤ 32) and gradient shaders (≤ 256, keyed by content + rect) kept between frames. paint/tiles shadow 7.3 → 0, gradient 11.8 → 0 KB/op, JIT and AOT; 0 slower; goldens byte-identical. |
| 2 | cbef062, 60a3ef6 | paint-blob-builder-reuse | One kept SKTextBlobBuilder: 216 → 136 B per new blob; scroll/jump 10.3 → 6.3 KB/op JIT (13.1 → 9.1 AOT); scroll wheels −17…−33 %; 0 slower. |
| 2 | 059c005 | junction-lane-palette | History lane palette built once per theme, index loops: graph paint 16,224 → 0 B per frame (headless fixture). |
| 2 | 3d64d0b | aperture-postercache-trim-thread | Correctness: the poster cache's evictions are disposed on the UI thread at the next Get (the download thread disposed images the UI could be drawing). ELEMENTS.md: dispose image sources on the UI thread. |
| 2 | b118d89, 1798c1c, 3df45da, 7755670 | paint-selectable-label-paragraph | A selectable/linked label keeps its paragraph and draws from it. Render-pass bytes per hover frame: Junction diff 10.6 → 0.0 KB (AOT 12.2 → 0), Vesper reader 10.9 → 0.0 (AOT 12.6 → 0); wheel −10…−11 KB/frame (rest is VirtualList realization). New rows text/selectable viewer hover 13.8 → 0.4 KB/op, wheel 14.7 → 3.3. Time flat, 0 slower, pixels byte-identical (pixel test over alignments, RTL, ellipsis, spans, selection). |
| 2 | fab3308, 473d482 | test-alloc-first-run-flake | Two causes. Headless: real code — the DevTools peak trackers' ring grew (536 B) while frame times fell; now a fixed 64-sample ring of time slices. Skia: no object at all — `GetAllocatedBytesForCurrentThread` counted the unused rest of the thread's allocation piece retired by a background-GC suspension (heap walk: one free object). All allocation tests now use `tests/Shared/Allocations.cs` (least of up to 8 rounds) with TieredPGO off in 6 test projects. Failed runs over 30 fresh runs per project: Headless 1 → 0, Skia 2 → 0; mutation checks still fail. |
| 2 | 13f0635, a0462dd | layout-grid-linear-tracks | Grid cells bucketed in one pass, origins by prefix sums: grid/create −42 %, resize −54 %, edit −64 % JIT (AOT −61/−72/−78 %, placement control 3–6 %); 1.63 M loop steps per step → a few linear passes; bit-identical (random tests vs the old loops). Grid plan examined, not worth it. |
| 2 | ac51910 | layout-leaves-ignore-offered-height | `IgnoresAvailableHeight` defaults true; VideoElement opts out. controls/expander toggle MeasureSize −72 %, leaf measurements −93 %, row −7 % JIT / −6 % AOT, layout −39/−47 %. Every box identical across all 97 rows and ~556k audited cache hits. |
| 2 | 771b469 | layout-maxlines-setter-dirty | Correctness: MaxLines and Overflow setters mark layout. Perf flat. |
| 2 | 73496c6 | checkbox-size-layout | Correctness: Checkbox, RadioButton and ToggleSwitch sizes from the theme re-lay out. Perf flat. |
| 2 | 1164119, 4195353 | a11y-node-extras | AccessibilityNode 136 → 80 B (rare fields in a side object). allocKB −13…−39 % on 9 a11y rows, JIT and AOT (checkbox UIA 142 → 87, edit every 10th 368 → 259, wheel UIA 425 → 260); 0 slower; events and trees identical. |
| 2 | e3ec82c | a11y-snapshot-stale-fields | Correctness: a UIA wrapper answers its node's current Role/AutomationId (Group → Dialog now 50032). No event change. |
| 2 | 7764b22 | a11y-atspi-snapshot-diet | AT-SPI path built once (TryFormat + span concat; WSL caught boxing on Fedora's .NET), string[] child paths, presized dictionary: ~500 → ~270 B/node; AT-SPI steps −38…−47 % (−44…−51 % with 1164119). Snapshots and signals identical; WSL green. No live AT-SPI client run. |
| 2 | 552401e | a11y-focus-unbuilt-node | Correctness (approved): a focus move onto an element mounted in the same handler is told after the next rebuild — +1 UIA focus and AT-SPI state-changed:focused (FindBar Ctrl+F, mount+focus); GetFocus answers. Perf flat. |
| 2 | fd1655e | a11y-virtual-item-selected | Correctness (approved): list item nodes carry IsSelected; SelectedIndex notifies; a no-scroll move raises IsSelected on the old and new item on both bridges. UIA walk +0.2 KB/op (+2–3 %): one rebuild per move while a reader listens. |
| 2 | f4cd059 | apps-scenario-tween-signal-rebuild | Real-loop suite row via `HeadlessSession.RunLoop` (virtual clock, 1 kHz posts; loop is `Application.RunUntil`): 15.1 rebuilds per frame at baseline. |
| 2 | 790345c | reconcile-blueprint-hashset | No set for a parent with no children: 288 → 80 B per `.Children` call; component edit/reverse −10.7…−11.0 % allocKB and −9…−17 % time (JIT/AOT), tabs −8.4 %, a11y/create −10.5 %; 0 slower. |
| 2 | 3832720, b34e9b4, 2afb3cb | reactivity-tween-tick-per-frame | Animations step once per frame that may be drawn (approved). Row 15.1 → 1.0 rebuilds/frame, −93.7 % KB, −7/−8 % time. Reel (AOT, Vulkan, 11 s): VideoPlayer rebuilds 616–653 → 312–313, 2.1–2.2 → 1.06 per frame, UI-thread 25 → 13 MB, gen-0 1 → 0, frames 511–518. b34e9b4 fixed 3832720 holding drawn tweens to the 16 ms idle wait (120 Hz tween 89 → 121 fps). Minimized auto-hide and toasts run to time. |
| 2 | 1b9043a, b813096 | reactivity-scope-threadstatic | `[ThreadStatic]` reactive scope (approved): 160 → 0 B per effect run; fan-out 94.4 → 16.2 KB/op (−83 %), −6 % JIT; reads off-thread or after an await no longer subscribe; DECISIONS.md updated. |
| 2 | 817081f, 36e5cba | layout-zorder-sorted-allocs | Z-order kept on the child list, filled on first ask, dropped by child-list changes and the ZIndex/Type setters (layout never runs for a handler's ZIndex write). Sticky wheel 3.1 → 1.9 KB/op JIT (−38.7 %), 3.5 → 2.3 AOT; 5,000-row wheel −6.7 % JIT, −12.0 % AOT (placement control ≤ 2.8 %); jump −11.2 % AOT. Junction with a panel open: 1 sort + 52 scans per frame → 0. 0 slower. Child list 32 → 40 B, PositionStyle +8 B. |
| 2 | 50da556 | maxlines-setter-thread | Fix-up of 771b469: setters mark only what is not already marked, so `.MaxLines(1)` on a new label off the UI thread no longer throws in Debug; a laid-out label still re-lays out and is thread-checked. Perf flat. |
| 2 | d8c8955, b46c3a2 | runtime-palette-filter-allocs | Joined text kept while the palette is open, title-only commands matched once, one array sort: palette row 592.5 → 430.3 KB/op JIT (−27.4 %), 651.9 → 424.3 AOT (−34.9 %); min −11.1 % JIT, −7.3 % AOT; Filter 167/357 → 4.7/9.0 KB per query; results identical to the old code. |
| 2 | bac8b8c | runtime-syntax-registry-first-use | `CanHighlight` answers from a 297-extension table checked against the registry. Vesper's first code folder AOT 7.0 → 2.2 ms and 5.3 MB → 761 KB (JIT 32–38 → 4.4 ms); the TextMate registry loads at the first tokenize instead. |
| 2 | fa77d7e, aa923f4, 489c1d8, b7faf63 | text-textarea-measure-lines | Width per hard line measured without layout (`IRenderContext.MeasureTextWidth`, bit-equal; 4 MB width cache with a weight); last frame's line strings reused; shape bound 24 → 8 MB. JSON open −21 % JIT / −20 % AOT (median −35 %), 6,599 → 1,903 KB; typing in 2,000 lines −22 %, 465 → 222 KB; undo-redo −28 %; steady TextArea repaint 2.2 KB → 0; 10,000-line JSON keystroke 1.66 ms even at 8 MB (was 25 ms at 8 MB). Meridian first response frame 12.4 → 5.8 MB. Retained after closing the JSON 9.6 → 4.3 MB. JSON wheel +3.4 KB (lines shaped when drawn). Line starts identical over ~2 M lines. AOT TableView sort +5…7 % unproven placement. |
| 2 | 34f5f5b | gl-vk-resize-duplicate-frames | One live-resize frame per change, not per event: frames per SetWindowPos step 2–3 → 1 on GL, F16 and 8-bit, never 0, never at an old size. GL drag CPU −33 % (AOT −31 %), 8-bit −13…−33 %, F16 flat (driver-side swapchain rebuild); F16 drag submits Skia 278 → 120, host 119 → 40. Held live-resize timer 90 frames/s → 0 with video still drawn (mpv 0 dropped). Resize stretch 0 of ~1,000 samples. |
| 2 | 2170222 | a11y-atspi-active-on-status | Linux bridge active only while org.a11y.Status says AT is on (HULTUI_ACCESSIBILITY=1 overrides). 603-node keystroke with no reader 212.8 KB → 1.54 KB (= no bridge). Live-verified in WSL with pyatspi (off: 1-object tree, 0 events; on: full tree; off/on republishes). |
| 2 | 94cbf6b | a11y-value-for-text | No Value change for nodes that offer text (Chromium-cited): UIA rich text keystroke −16.7 % JIT / −14.0 % AOT; the whole-document ValueValue (1.5 MB BSTR) and AT-SPI accessible-value (~750 KB) gone; Value still readable on request. TextArea unchanged (no text pattern yet). |
| 2 | 01fba5d, 9b32524 | a11y-richtext-text-snapshot | Rich text editor's accessible text made on request (versioned). a11y/type in rich text 2,100 → 54 KB/op, −43 % JIT / −48 % AOT (UIA −39/−46 %). Streams identical. AT-SPI with a reader still builds it per keystroke (its text-changed needs it). |
| 2 | 4673934 | a11y-range-value-events | Range on nodes; UIA RangeValue property changes; AT-SPI Value interface + accessible-value; told at most every 250 ms (Chromium's media timeupdate rate). Progress tick rebuilds 60 → 5 per second, −45 % JIT / −52 % AOT; VideoPlayer seek now announced (0 → 19 per 10 s). Live-verified. |
| 2 | b1e5de9, 08f339a | linux-bridge-sync-context | Correctness (found by the live check): the Linux bridge's connecting constructor hung under HultUI's UI SynchronizationContext. Now connects at once; samples/AtSpiVerify bulk check PASS (also live-verifies 7764b22). |
| 2 | fb4273b | meridian-response-format-on-ui-thread | Prettify, split, line starts and tokenize on the thread pool, cancellable (new response, mode, tab switch, close); plain first above 2,000 lines, colour when spans land. 18,884-line JSON: UI time to text 108.4 → 2.53 ms (−98 %), to colour 4.04 ms; 312 KB response 3.8 → 1.4 ms. Headless JIT. |
| 2 | f5ed435 | syntax-maxlines-uncoloured | Meridian colours responses up to 200,000 lines (JSON ~5.5 µs a line on a worker; 98k lines 0.54 s, 4.7 MB of spans; the 2 M-character cap stops JSON near 100k lines). Merged find list kept between builds: URL keystroke with find open 8.4 → 1.8 ms, 2,945 → 178 KB. Junction/Vesper keep the 20,000 default (already on workers). |
| 2 | d5bb924, 24d3535 | layout-virtuallist-item-rows | Opt-in `.RenderWith((item, selected) => …)` (`ItemRowTemplate`): kept rows whose item (EqualityComparer) and selected state are unchanged; `InvalidateRows()` for anything else; theme object switch re-makes rows. Twin row virtual/selection walk 1,000 item rows: rows per step 19 → 3, 96.8 → 25.7 KB/op (−73.5 %), −6 % JIT / −10 % AOT; layouts −72 %, resolves −40 %; a11y tree and pixels identical to the old template; 0 slower. |
| 2 | 1013999 | junction-history-item-rows | Junction History on item rows (shape key: stats, compact, theme): rows per key 17 → 2.83; realize 0.155 → 0.072 ms JIT, 0.20 → 0.079 AOT; 212 → 41 KB per key (−80 %); frame bytes −53 %, frame time −7 % JIT / −10 % AOT (headless, 80 keys). 16/17 frames byte-identical; the 17th fixes hover lost on a key press. |
| 2 | 52972ad | wsl-shaper-real-fonts | 35f2097 bit-identical on real Linux faces: 116,438 shaper calls, 0 differences, 80 faces, 0 missing glyphs in every script; Text 192/192, goldens 39/39 in WSL. New test that the corpus reaches real glyphs (mutation caught). |
| 2 | 2da5c5c | wayland-minimized-restore | Correctness (found in WSL): after the app minimizes its own window on Wayland, SDL keeps the minimized flag after a restore, so since 845cd16 the window stayed undrawn (0 frames in 15 s). A focus gain after a minimize now ends the minimized state on Wayland. Also verified: 77686c5 on Mesa gets depth 24/stencil 8 anyway (no stencil-only config; no saving, no risk, 48 contexts, 0 failures); Vulkan on lavapipe and Dozen pixel-exact through resizes, validation 0 messages; destroy-first not taken on Linux. WSL Linux suite: 9,917 passed, 0 failed. |
| 3 | 8c0385c | vesper-grid-resize | User report (2026-10-10): after a window resize the thumbnail area kept the old width until a key press. Brief and Thumbnail grids are sized in the build from the window, but a resize rebuilt only for a scale change or a wrapped diff/viewer. Now rebuilds when either pane shows Brief or Thumbnails. Correctness; two headless tests (fail without it). |
| 3 | 2110fe7 | gl-vk-minimized-children-flag | Regression fix (845cd16): a change made while minimized rebuilds the a11y tree once, not every loop pass; the root also keeps paint dirt so the restore draws (a style- or layout-only change while minimized now draws at restore too). One element added while minimized, UIA listening, real window never focused: a11y rebuilds 61/s → 0; GL 2,016 elements 10.8 MB/s → 29 B/s, UI 33.8 → 12 Mcyc/s; Vulkan 10.8 MB/s → 10.7 KB/s (display-colour poll); 5,016 elements 26.8 MB/s → 29 B/s, 69–74 → 21–22 Mcyc/s. `HULTUI_A11Y=0` unchanged. Perf suite 0 slower/faster. MinimizedWindowTests (mutation: 31 builds for 1). |
| 3 | bc7ee2f | gl-vk-undrawn-sources-walk | Regression fix (a06e152): a dirty minimized window walks for GPU sources only while one can exist (process-wide count of live `GpuFrameSink`s and of other `IGpuImageSource`s set on images). Tree visits 122k–447k/s → 0 without video; UI −10…−20 % Mcyc/s; what is served unchanged (a06e152's real-window tests 7/7). Both commits: GL 31–35 → 7.7–8.5 Mcyc/s, Vulkan 33 → 9.6–10.1 while minimized with a change. Perf suite 0 slower/faster (richtext/open min noise, median −1 %). Remaining: the per-pass frame start of a dirty minimized window (~60/s) is step 10's. |
| 3 | c10f176 | apps-scenario-selection-walk-real-loop-a11y | Suite rows `a11y/selection walk beside details, keys 60 ms apart, real loop, {bridge on, UIA}`: one Down key then `RunLoop` on the virtual clock to the next key; 1,000 commits on item rows beside an unchanged details pane; reports a11y trees built per key. Shows fd1655e's regression: 1.0 trees/key → 0.4 after 01ba0c8. |
| 3 | 01ba0c8 | a11y-selection-move-patch | Regression fix (fd1655e): a selection move marks IsSelected on the changed item nodes of the applied tree and hands the bridge a patch (`IAccessibilityBridge.ApplyPatchedProperties`, default = apply as a diff; UIA and AT-SPI override) instead of forcing a rebuild; falls back to a rebuild for no tree, a list mounted in the same handler, count change, composite rows, crossing 2,000. Event streams identical on fd1655e's 12 scripts and two walks, except UIA VerticalScrollPercent 28 → 16 in a 200-item scrolling walk (one per refresh, not per key). Junction History AOT, UIA listening, 80 keys at 60 ms: a11y trees 82 → 50, a11y bytes per key 293.6 → 179 KB (−40 %), UI bytes 553 → 438 KB (−21 %). Walk row 380.6 → 227.6 KB/op, min −8…−15 % JIT/AOT; 0 slower. 9 + 3 tests, 7 mutations caught. |
| 3 | 8488c13 | a11y-undrawn-frame | Found in step 2: 01ba0c8 alone made a refresh coming due between keys its own full repaint (+20 % frame time per key). A frame only accessibility asks for now stops after the a11y phase: not drawn, timed or counted (`PumpFrame`/`RunFrame` return false for it; live resize still draws a clean window with posted work via internal `RenderFrame(drawClean:)`). Junction History net c10f176 → 8488c13: frame time per key −9 % (1.386 → 1.266 ms mean), bytes −21 %, a11y bytes −40 %; drawn frames per key 1.02. Walk median −14 %/−6 % JIT, −11 %/−1 % AOT; 0 slower. With a client listening, coalesced refreshes (scroll trailing edge, range values, attach) no longer repaint. |
| 3 | e781f62 | a11y-atspi-status-serialize | Correctness (2170222): status reads one at a time (`AtSpiStatusReader`), re-read when a change arrived during a read. Live WSL (pyatspi, private bus, bursts of four changes): wrong final state 5/40 and 7/100 → 0/40 and 0/100 (every wrong case: status on, bridge off). 2 mutations caught. |
| 3 | 9fbf68b | a11y-uia-text-value-from-node | Thread safety (94cbf6b/01fba5d): ValueValue and the Value pattern's GetValue for a node with text answer from `Node.Value` (editor: the told text version; terminal: the screen as the tree read it), no live-tree walk on a UIA thread. 2 mutations caught. |
| 3 | d54f62e | a11y-uia-disconnect-on-close | Leak closed (found by 4): Dispose calls `UiaReturnRawElementProvider(hwnd, 0, 0, NULL)` after restoring the window procedure. 150 open/close cycles of a 60-row window, UIA listening: managed 36,693 → 1,289 KB, private 174–177 → 140 MB (`HULTUI_A11Y=0`: 1,185 KB / 139 MB). Perf suite (with 9fbf68b, captures e67a073): 0 slower; heavy-allocation row medians −15…−30 % and a full run 32 → 28 s, likely the suite's own UIA rows no longer leaking sessions (not measured further). |
| 3 | 027e5e0 | apps-junction-prefetch-rebuild | App: a highlight that lands rebuilds only when the build on screen asked for that key (`_highlightShown`, cleared each Build); otherwise cached for Commit/Changes' first frame. History, Down every 500 ms, AOT: builds per key 2.00 → 1.00; a11y off 469.9 → 268.8 KB per key (−43 %), frame 1.96 → 1.13 ms (−42 %); a11y on 1,042 → 573 KB (−45 %), a11y trees 2.00 → 1.06. At 60 ms/key bytes −2…−4 %. HighlightRebuildTests (4 mutations caught). |
| 3 | 93ee590 | apps-junction-diff-flatten-per-build | App: diff rows flattened once per (diff, split, highlight, theme) object and the list on item rows with a `DiffRowShape` (staging context, wrap, pan, code font, theme, find state) + `InvalidateRows`. Changes typing beside a 184-row hunk, a11y off, AOT: 1,217.9 → 233.4 KB per keystroke (−81 %), rows made 39 → 0, frame 1.82 → 1.36 ms (−25 %); a11y on 1,962.8 → 978.6 KB. Commit no-op keys 650.7 → 272.2 KB (−58 %), frame −18 %. Review mode unchanged (rows still made per build). DiffRowKeepTests (9; 11 mutations caught). |
| 3 | c321559 | junction-diff-item-labels | App, a11y correctness: diff rows named for readers ("added, line 12: …", hunk headers, split pairs, threads) instead of a `DiffRow { … }` dump, made on first ask and kept with the rows. Changes typing, a11y on: a11y 744.4 → 31.5 KB per keystroke (−96 %), total 978.7 → 265.4 KB, a11y share 27 → 4–5 %. Step net with a reader: 1,962.8 → 265.4 KB (−86 %), frame −31 %. |
| 3 | 28a2f9e | vesper-item-labels | App, a11y correctness: Vesper's comparison (removed/added/changed/"12 unchanged lines"), viewer ("line N: text") and thumbnail rows (the row's file names) named for readers, cached. One a11y tree of a 400-line comparison 1,093.5 → 40.5 KB (−96 %, headless JIT). ItemLabelTests (5 mutations caught). |
| 3 | 6902403 | apps-scenario-type-beside-diff | Suite rows `input/type beside a 150-line diff, rows {made in Build, kept}` and `a11y/…, bridge on`: made in Build 381 KB/op, 37 rows per key (JIT 0.635 ms) vs kept 19 KB/op (0.519 ms); bridge on 579–653 vs 33–34 KB/op labelled. 108 scenarios; `--verify` passes; full compare 0 slower/faster JIT and AOT. |
| 3 | 0e613b4 | apps-scenario-video-bar-fade | Suite rows `media/video player playing, position 10/s, real loop` and `media/video player bar fade, real loop` (FakeMediaBackend, `RunLoop`, internal `VideoPlayer.Builds`): baseline 1.0 build per report at 409 KB/op, 31 builds per fade at 1,235 KB/op (AOT 395 / 1,191). They run last: placed before `a11y/`, three a11y rows read 20–25 % slower on JIT only (JIT state, README note). |
| 3 | f6f35c2 | reactivity-videoplayer-position-in-place | An OnMount Effect writes the elapsed label and scrubber value through Refs; Build reads Position untracked. Per report 41,095 → 420 B, 1 → 0 builds; suite row 408.8 → 12.4 KB/op (−97 %), min −14 %. RangeValue (≤ 250 ms) and seek announcements, drag and hover preview unchanged. REACTIVITY.md "A value that changes ten times a second", MEDIA.md: read Position untracked in Build. |
| 3 | 36a4bb0 | media-videoplayer-fade-rebuild | The fade level is a plain field; the tween writes it and the live bar's Opacity through a Ref (hidden 0, paused 1, else the level). `_controlsVisible` flips at the same moments. Per fade frame 40,872 → 927 B; suite fade row 31 → 2 builds, 1,238 → 88 KB/op (−93 %). Reel AOT, Vulkan, 10 s 1080p24 with pointer sweep and seeks, step net: VideoPlayer rebuilds 287–291 → 5, UI-thread 12.1 → 1.42 MB a11y off (−88 %), 12.4 → 1.55 MB on (−87 %), quiet frame 13.7 → 2.9 KB, mpv drops 0 → 0. |
| 3 | 0056921 | media-patch-keeps-layout | Canvas, Slider (marks layout when ThumbRadius changes), VideoElement and the player root opt into PatchMarksOwnLayout: a player rebuild that moves nothing costs layout 6 → 0 µs per scrubber-hover move and no empty a11y rebuild 100 ms later. DECISIONS.md updated. Perf compare flat. |
| 3 | 716cd08 | apps-chapters-computed | App: Reel's and Aperture's chapter panels read the playhead through a `Computed<int>` chapter index; the app rebuilds only when a mark is crossed. Panel open, per report: Reel 66,591 → 591 B, Aperture 179,530 → 1,752 B, 1 → 0 builds. REACTIVITY.md shows the pattern. |
| 3 | 3374044, 7607950, 6f7aa0c, 52f7aa6 | apps-playback-pump-out-of-build | App correctness, **broken since each app's first commit** (not plan 17; releases aperture-v1.19.0/reel-v1.4.0 and the previous ones affected): the time-based playback duties ran in the app Build, which barely runs during quiet playback (Aperture 1 build, Reel 0). Aperture's 10 s progress heartbeat and Reel's 15 s resume save never went out: 0 in 25/33 s at 396b639/79bf35f, 54daac5, 34d7dec, 0951288 and 15fae85 → 2 after the fix. State-driven duties (resume seek, tracks, chapters, volume, Ended) worked. Fix: two Effects per player made when the stream opens — state (State, Duration, tracks; Position untracked) and clock (Position + `Application.Time`); nothing left in Build. App builds per 60 s quiet playback 0 → 0. `FakeMediaBackend.HoldOpening/FinishOpening` for load-order tests; 17 mutations caught. REACTIVITY.md "Build is not a clock", MEDIA.md trap. |
| 3 | 1d87428 | text-prefix-table-scratch | `BuildPrefixWidths` builds in two kept lists (runs cleared after each build; segments capped at 4,096 kept) and copies exact arrays out. Bit-identical over 500,000 random strings in 15 scripts × 5 styles. KB/op JIT (AOT within 0.2 %): text/open long document 3,418 → 1,442 (−58 %), richtext/open 11,248 → 10,027 (−11 %), richtext/resize −10 %, text/wrap resize −11 %, wrapped 900-line typing −10 %; time flat on min, medians −6…−22 %; 0 slower. 20,000-line wrapped log open 202.7 → 73.3 MB allocated (−64 %), later opens 125 → 102 ms. TextBench ellipsis-2lines −36 % B/call. |
| 3 | 33017e3 | text-prefix-measure-span | New public `TextPrefixMeasurer(string text, int length)` and `TextLine` overloads (CaretXAt, OffsetAtX, VisualRanges, TryMoveCaretVisually) so merged-cluster lines measure prefixes without cutting substrings; old `Func<string,float>` overloads kept (a literal `null` measurer is now ambiguous; no caller). `MeasureWidth` now caches BiDi-path widths keyed by paragraph direction (TextArea BiDi lines hit the cache too; DECISIONS.md updated). Hover frame with two merged-cluster lines −192 B (JIT 1,464 → 1,272, AOT 1,336 → 1,144); the rest (closures) is expert 2's step 7. Bit-equal prefix widths; 10 mutations caught. Not run on WSL: run the Linux tests in the release phase. |
| 3 | 1982d18 | layout-style-mark-once | `DirtyFlags.StyleSubtree` claim: the style mark walk stops at an element whose subtree is already marked; cleared with Style; a mounted unmarked child joining a claimed parent drops the claim up the chain (`NoteChildJoined` in the three add paths), so marked sets are unchanged. Mark visits: component/edit 44,004 → 18,004, tabs −76 %, a11y/create −54 %, palette −71 %, Junction History −75 %, Branches −64 %, Tags −76 %, Files search 383,482 → 60,731 per key. Every other counter and allocation identical on 110 rows. Time: component/edit keyed 1.458 → 1.246 ms JIT (−15 %), −6 % AOT; unkeyed −9/−10 %; reverse −10/−8 %; 0 slower. Shadow audit: 0 differences over ~4.3 M elements in 10 suites (positive control 2,548). 18 tests, 7 mutations caught. |
| 3 | 473126e | layout-applytheme-layout-on-change | Five leaf controls mark layout in ApplyTheme only when a measured value changed; Expander marks the parts whose written sizes changed (fixes a header keeping 32 px on a 48 px theme); Toast's ApplyTheme no longer calls ReplaceChildren (no Children/a11y rebuild per restyle). Theme rows: layouts 78 → 0, MeasureContent 100 → 0; light/dark 8.7 → 0.0 KB/op, −6 % JIT / −7 % AOT; named scheme 10.9 → 2.2 KB/op, −6 %. THEMES.md control-author paragraph. 14 tests, 17 of 18 mutations caught (the 18th's code removed). |
| 3 | eedbad4 | paint-raw-run-buffer | `AllocateRawPositionedRun` (struct): per new blob 136 → 80 B (AOT and tier-0 JIT; warm JIT kept the class on the stack). AOT KB/op: scroll/jump 9.1 → 6.3 (−31 %), nested 3.0 → 2.2, wheel 2.3 → 1.8, sticky 2.3 → 1.9, selectable viewer wheel 4.0 → 3.3, richtext wheel 1.0 → 0.6; JIT unchanged; 0 slower. (cbef062's "136 B wrapper" was 80 B wrapper + 56 B run buffer.) |
| 3 | af8a9c5 | paint-polygon-pooled-path | `FillPolygon`/`DrawPolyline` reuse the kept SKPath (Rewind); Terminal `BoxDrawing.HalfEllipse` uses a stackalloc span. Per forced frame (JIT = AOT): six Powerline lines 12,880 → 1,744 B; 40 ticked tasks 3,224 → 24 B. Pixels byte-identical (6 shots, scale 1 and 1.5). The kept SKPath is shared by polygons, polylines, corner clips and the canvas context: nothing may hold it across those calls. |
| 3 | c82b964 | paint-cluster-line-measurer | One `TextPrefixMeasurer` per style, cached by style value (≤ 64) on SkiaRenderContext and on TextPipeline (`PrefixMeasurer(style)`, used by PipelineTextParagraph). Hover frame with two merged-cluster lines: JIT 1,272 → 312 B, AOT 1,144 → 312 B (= the ASCII baseline: the lines now cost 0 B); with selection 1,400/1,240 → 312. 0 slower. |
| 3 | 20bd312 | paint-native-blob-handles | Approved (question 11, "as long as headless still works"). Text blobs are native handles through SkiaSharp's C API: `sk_textblob_builder_make`, `sk_canvas_draw_text_blob`, `sk_textblob_unref` **and `sk_textblob_get_bounds`** (a fourth, for TextPaintBounds), resolved from the library SkiaSharp loaded; a missing export throws by name. Released once (cache empty, Dispose, finalizer). KB/op JIT = AOT: scroll/jump 6.3 → 2.4 (−62 %), nested −45 %, sticky −37 %, wheel −33 %, selectable viewer wheel −33 %, richtext wheel 0.6 → 0.2; new blob 80 → 0 B; 0 slower. Condition met: Headless 767, Rendering.Skia 250, 17 golden scenes byte-identical, 27/27 non-outline headless frames identical, GL and Vulkan readback identical, WSL Fedora 10,012 passed / 0 failed. Leak test: 100k blobs < 32 MB (81.9 MB with unref removed). DECISIONS.md records the pin. |
| 3 | 48f6010, 03d0832 | paint-spanned-line-sub-blobs | Each colour stretch draws a kept native sub-blob of only the glyphs whose ink (face box + 1/8 em, 3/8 slanted, + 2 device px) reaches its clip; colour/bitmap/untrusted-box faces draw whole runs. Glyphs per frame −73…−91 % (Junction diff hover 10,650 → 2,763; spans recolor 99,167 → 8,734). Time: Junction diff hover −15/−17 %, wheel −19/−21 %, Vesper reader hover −19/−21 %, wheel −25/−27 %, spans recolor −70/−71 %, spans bold −53/−55 % (JIT/AOT); suite spans recolor −65/−67 %, bold −24/−41 %, rich text rows −9…−14 %; richtext/wheel 0.2 → 1.3 KB/op from a one-time map growth (not presized: ~57 KB per window). Pixels byte-identical (in-process A/B over 8 scripts × 3 scales × 5 transforms, 17 goldens, 27 frames, GPU readback). WSL 10,030 passed / 0 failed. No win yet on variable fonts (Cascadia Mono). |
| 3 | 42d30df | vk-uitests-no-foreground | Test harness: the Vulkan probe UiTests' windows get the in-process SDL hint, `WS_EX_NOACTIVATE` and a foreground watcher that fails the test (exit 5) if one is ever taken. |
| 3 | 1890597 | vk-purge-disposed-image-textures | Sources disposed after a draw are counted (any thread); the Vulkan surface runs its scratch purge after a frame once the count moved, at most once a second, no GPU wait (0.02–0.2 ms). 8 × 3840×2400 photos drawn then disposed: DXGI 391.5 → 213.2 MB (−45 %), Skia purgeable 176 → 0 MB, nvidia-smi +355 → +175 MiB, private 538–586 → 401 MB. Poster-grid churn (27 disposals/s): uploads 25.8/s unchanged (no re-uploads), frame time no slower. GL untouched (driver keeps the memory). |
| 3 | 48bfbdf | vk-swapchain-target-per-frame | One GRBackendRenderTarget + SKSurface per swapchain image for the swapchain's life (`SwapchainTargets`); F16 blit with DrawSurface; host contract `SetSwapchainReleasing` (targets dropped before images go) and `TransitionAcquiredImage` (barrier to COLOR_ATTACHMENT_OPTIMAL: just before the blit on the offscreen path, at once on the direct path; a frame after a GPU source draw wraps per frame as before — a barrier at every acquire slowed mpv's GL draw, 1.25–1.47 vs 0.97–1.14 ms). Idle-animating window: 2,046–2,048 B/frame → 0 (F16 and 8-bit, JIT and AOT), frame min −10…−16 %, median −7…−15 %; vkCreateImageView/Framebuffer per frame 1 → 0. Reel HDR playback 2,580 → 530–552 B/frame (8-bit video unchanged by design), mpv drops 0. Validation (SDK 1.4.357, core + sync) clean on reused-frame captures (40th frame, 3 resizes + minimize, F16/offscreen/scaled/8-bit/FIFO/IMMEDIATE/fixed extent); positive control (no barrier) `VUID-vkCmdDraw-None-09600` ×10 — NVIDIA drew correctly anyway, so the capture UiTest runs under the layer. HDR.md invariant rewritten. |
| 3 | d8183e4, d6d7cac, 1246cc3, 4b46cc9 | vk-drag-swapchain-overallocate | Approved (question 14). maintenance1 on by default on Windows; a drag (first size change inside WM_ENTERSIZEMOVE…EXITSIZEMOVE, seen by a new comctl32 subclass `WindowsSizeMoveWatch` on every Vulkan window incl. Reel's default frame) over-allocates a one-to-one swapchain the window still fits (kept on SUBOPTIMAL) and rebuilds exact at the end; a title-bar move never over-allocates (`SizeMoveTracker`). **MAILBOX only:** under FIFO a one-to-one swapchain hung for good (acquire fence never signals, 3 repros); under IMMEDIATE its first build cost 172–196 ms and showed a stretch — both keep exact rebuilds. `HULTUI_VULKAN_FIXED_EXTENT=1` fixed (60–65 → 6.9 ms/step; `=0` turns maintenance1 off). Surface-format query cached on kept steps; Resize skips the target drop when the host keeps the swapchain. Median ms per drag step JIT/AOT: probe 32.9 → 5.6 / 34.5 → 5.9–7.8; Aperture Home 35.5 → 8.1 / 36.5–38.1 → 8.0–8.1; Reel idle 33.9 → 5.6–7.3 / 33.2–35.2 → 5.8–7.3; p95 36–41 → 7–12.6; builds per drag 80 → 5; release frame 29.6–36.3 ms; Aperture AOT drag CPU 6.6–6.9 → 1.3–1.4 Gcycles. Move: 0 builds before and after. Video drops per drag (Reel AOT): 1080p60 35–36 → 0–2, 1080p120 228–241 → 11–12; release 0 → 0 (60) / 0 → 2–3 (120); A/V desync max 17.5–20 → 10–13 ms (60). GPU memory during a drag 299–318 → 321–322 MB, back to 214 after. Stretch 0/519 and 0/494 sampled (positive control 64/581); mid-drag capture 0 px differ; validation 0 messages incl. maximize/snap/minimize (positive control fired). The 157–163 ms FIXED_EXTENT outlier was the first swapchain replacement after show (190–290 ms on every path). |
| 3 | 52ff0d4 | apps-tooling-generic-framelog | `HULTUI_FRAMELOG` (`1` = stderr, else a file) + `HULTUI_FRAMELOG_SECS`: per-interval passes/frames/ticks, idle and paced waits with early returns, time parked, deadline kinds, posts and wakes by source, inputs, bytes per pass and input, GCs, heap, private bytes, windows. One static readonly bool when off. ENVIRONMENT.md. |
| 3 | 89a6d44, c62248c, b3f7195 | runtime-idle-wakeups | The idle wait runs to the next owned deadline (animations; a11y trailing refreshes 100/250 ms only while a client listens; resize throttle; inspector; Vulkan colour poll only without colour events) or forever; wakes from AccessibilityActionRouter enqueues, AT-SPI status flips (`IAccessibilityActionHost.ActiveChanged`), first WM_GETOBJECT, and any UI-thread work done inside the wait (WebView2, OLE, DispatcherQueue); a non-empty post queue is a deadline due at once (c62248c fixed a lost post). Real windows, JIT and AOT: idle 60.6–60.9 → 0.0 passes/s (all five apps, GL and Vulkan with colour events); Vulkan polled 60.7 → 10.6; minimized 36 → 0.1; minimized dirty 38.2 → 0.7. On time: spinner 120 fps unchanged; a11y layout refresh 102–112 → 100–101 ms (due 100), range 250–265 → 250–252; live resize 1.5 frames/step unchanged; Reel 1080p60/120 0 drops; WSL AT-SPI DoAction 4.9–8.0 → 1.7–3.4 ms. Input post → frame median unchanged, p90 in a background window 0.74–1.11 → 2.49–5.03 ms (watch item). Suite 0 slower, 2 faster; the real-loop selection walk now meets its 100 ms refresh (0.4 → 0.6 trees/key, by design). |
| 3 | 361ee7f | reactivity-animation-deadline | Approved (question 5). `AnimationManager.NextChangeIn`; toast hold, tooltip show delay, VideoPlayer auto-hide and six Terminal timers are delays (`Animate.After`); in the loop a tween's first step is 0 (no jump after idle). A 1 s toast every 3 s: 44.5 → 31.2 passes/s, animation steps 30 → 13.7/s; tooltip every 3 s 12.1 → 2.6 passes/s, delay 486–500 → 500.6–502.6 ms (no longer early). Cost: an extra identical first frame per tween (toast row +4 % time) — step 12 bounds it. |
| 3 | 9bd99b2 | winforms-idle-ticks | The WinForms host's 8 ms timer ticks only when something is due; wakes post a tick. Idle 62.9 → 0 passes/s; spinner 63 fps unchanged; toast every 3 s 64 → 8.1; worker post → frame median 16.2 → 0.6 ms, p90 16.9 → 4.8; toast end ~2 ticks later. |
| 3 | 4e97750 | apps-scenario-loop-wakes | Four `loop/` suite rows: idle 62.6 → 0.2 passes/s, minimized and changed 62.6 → 0.2, toast held 2 s 71.3 → 19.7, tooltip delay 66.4 → 8.0. |
| 3 | e3f823f | gl-uitests-focus-hardening | The in-process GL loop UiTests get `ForegroundGuard` (SDL hint, CBT hook with WS_EX_NOACTIVATE and activation refused, 5 ms watcher). Other GL UiTests (incl. WinFormsHostSampleTests' `EnsureForeground`) still unhardened. |
| 3 | beadb44, c39db6c, 1608999 | runtime-pointer-events-on-demand | PointerMoveEvent made only if something on the pinned path listens; Enter/Leave made at the first listener and shared up the chain (handlers added mid-walk still heard); PaneSplitter/HorizontalPan's idle drag trackers register as passive-and-not-listening (`OnPassive(handler, listening)`, condition on the delegate target so handler entries stay 16 B). B per move incl. the 40 B MouseMoveInput: within an element 104 → 40, hover change 216 → 40; real windows (60 Hz posted moves, HULTUI_FRAMELOG, GL and Vulkan, JIT and AOT) synthetic/Junction/Reel 216 → 40, UI thread 13.0 → 2.4 KB/s; Vesper 216 → 104 (its root move handler); Meridian 418 → 242 JIT. Suite input/hover 0.2 → 0.0 KB/op; 0 slower. |
| 3 | 1a90bae, 3684ce2, 9eb5a27 | reactivity-pointer-rebuild-per-frame (b) | User's answer (b): only PaneSplitter, HorizontalPan, the slider (hover, OnChanged during drag, OnHoverValue → VideoPlayer scrubber) apply the latest position once per frame via internal `PointerFollow`/`IPreFrameHost` (run at the start of RenderFrame, no allocation); release, press, keys, a11y value sets and PanTo flush first, so a drag ends exactly on the pointer (Junction pane 431.6 → 438.0 for a 200 px drag); every other handler keeps every move. 1 kHz moves, real loop: 120-row splitter app 16.1 → 1.0 rebuilds/frame, 10,499 → 655 KB/frame (−94 %); Junction Commit splitter 8.1 → 1.03, 1,782 → 267 KB (−85 %); scrubber hover 15.7 → 0.97, 628 → 43 KB (−93 %); slider drag 10.3 → 1.0, OnChanged 309 → 30. New suite rows (117 rows): splitter drag −57 %/−62 % time JIT/AOT, 63.0 → 4.6 MB/op; slider drag −53/−59 %, 30.8 → 2.1 MB; scrubber hover −6/−9 %, −93 % bytes. REACTIVITY.md "A drag rebuilds once per frame"; ELEMENTS.md. |
| 3 | b907c40 | apps-scenario-toast | Three `loop/` rows over a ~300-element screen built anew: toast (23.0 builds/toast, 5,941 KB/op at first), spinner rebuilt per step (1.0 rebuilds/frame, 7,630 KB/op) vs turned in place (0.0, ~0 KB). 120 rows; `--verify` passes. |
| 3 | d045cc9 | reactivity-toasthost-fade-in-place | Approved (question 3). The fade writes `_opacity` and the mounted toast's Opacity through a Ref; `onChanged` on appear, change and go only; the hold stays a delay. Per toast: builds 23 → 2 in Junction, Meridian and Aperture; Junction 4,505 → 389 KB (−91 %, 6,215 → 959 with the bridge), Meridian 1,544 → 132, Aperture 3,139 → 272. Timing and screen-reader stream unchanged. Suite toast row 5,940.8 → 513.4 KB/op, −16.6 %/−21.9 % time JIT/AOT. |
| 3 | e9ed0e7 | apps-whole-app-tween-rebuilds | App: Junction's remote-op icon motion and spinners write live elements through Refs; Meridian's 150 ms send readout writes its label and stops with its own send (ticks used to stack on repeated sends). Junction fetch 61 → 0 builds per 61 frames, 11.40 → 0 MB (14.18 → 0 with the bridge), still 60 fps; busy spinner 12.84 → 0 MB; AOT 0 B. Meridian repeated sends 11.9–17.9 builds/s → 0, 1,548–2,308 → 1.4 KB/s. Aperture has no such clock. |
| 3 | bec9d63, 0dc4999 | tween-first-step-bounded | The loop's first tween step is min(time since the loop's last step, 1/DisplayHz) (Run and the WinForms host; RunFrame/Tick unchanged); a tween that starts with a delay (tooltip, toast hold, auto-hide; internal `ITween.Delay`) still starts at 0 so it never fires early. A 300 ms tween after idle: 20 → 19 frames, done 316 → 299 ms; toast flash → gone unchanged; the extra identical first frame gone. Allocation identical on every row. AOT TableView 10k sort +4.4…7.1 % in 5/5 pairs, JIT ±0.3 %, attributed to AOT code placement (evidence in the commit). |
| 3 | c306de2, 7d19d75 | text-textarea-incremental-wrap | Line starts kept and patched in place: untouched rows stay, later rows shift by one vectorized add, only touched lines re-wrap; the text-keyed wrap memo is gone; replaced runs matched in order (hash lookup after 8 misses) so new text sharing its ends stays cheap. Fixed an old bug: an edited Arabic line at narrow widths could break unlike a fresh layout (break search started from a carried width). Wrapped 20,000-line log: typing 8,777 → 6,353 KB/key (−28 %; the rest is the new 6.3 MB string), 4.9 → 2.1 ms JIT, 5.0 → 2.4 AOT; held while open 8.63 → 0.34 MB (−8.3 MB). 19k JSON typing 981 → 724 KB (−26 %), 0.92 → 0.77 ms. Suite: 2,000-line typing −7 % KB, −5 %/−2 % min; wrapped 900-line −8 %, −7/−3 %; undo-redo −8 %, −7/−4 %; 0 slower. Equivalence: 1,500 random edits in a test (mixed scripts, widths 37–2,400, font changes), 12 × 2,500 soak, fa77d7e's audit 10.7 M lines 0 different; WSL passes. |
| 3 | d9a3b3e, eb84602, 2643e46 | text-memo-cache-byte-bound | BiDi/styled memos and remembered lines bounded by weight too (10 MB and 12 MB; `LruCache.Reweigh`), `MemoRange` keys hold an entry number so evicted entries are not kept alive; weights within 3–5 % of full-GC measurements. Retained after the texts go: 2,000-char Hebrew/Latin 64.7 → 26.5 MB (−59 %), styled 45.2 → 22.1 (−51 %), 400-char 32.9 → 26.0. The 5,000-block rich document re-open unchanged (31.18 MB). Suite 0 slower; styled ellipsis −2.4 % KB. 2643e46 fixed a flaky memo test (a string gets its memo on its second layout if no other string took its admission slot). |
| 3 | 603f900, 05f5d2d | layout-virtuallist-row-inherit | Approved (question 6). One-argument rows resolve under their list (`ResolveUnder`). Per key: Junction Branches style-pass layout marks 240.7 → 0, layouts 255 → 33.7, ComputeLayout 975 → 478, leaf measures 830 → 205; Tags marks 153 → 0, layouts 166.7 → 30.7; Vesper walk marks 120 → 0, layouts 136.6 → 76.6. Branches/Tags min −4.6/−4.8 %, median −6/−7 % JIT; Vesper flat. Pixels: inherited-style diff over 7 suites + probe walks showed only Box/Image FontSize (unused); 15 headless screens 0 px different (positive control 3,994 px). ELEMENTS.md. |
| 3 | 272c65a, e30cb7e, f9d694e | a11y-item-label-keep | Approved (question 9). Item-rows lists keep `(item, label)` per index while the item is equal and the delegate the same; `InvalidateItems` (InvalidateRows, new Items, theme) and a new delegate clear it; UI thread only (lists over 2,000 are read off-thread). New row `a11y/selection walk 1,000 item rows, bridge on` 274.1 → 112.3 KB/op (−59 %), min −5.0 % JIT / −7.6 % AOT; real-loop walk 278 → 181 KB/op. New public `HeadlessWindow.AccessibilityTreesBuilt`. Contract documented on AccessibleLabel, ItemRowTemplate, InvalidateRows, ELEMENTS.md. |
| 3 | 0971573 | vesper-item-rows | App: Vesper's panes (SelectedIndex = cursor, −1 inactive; `PaneRowState` shape: partner path normalised, size/date/zebra, results, scale, drop target, marks/cut/folder-size snapshots), comparison and viewer on item rows. Pane walk 360 keys: other-name folders 561 → 222 KB/key (−60 %), min −11 % JIT / −16 % AOT (a11y on −60 %, −10.5/−14.6 %); same-name folders −30 %, −9/−14 % (the F3 partner moves each key). Rows made per key 60 → 2.65; leaf measures 3,099 → 174. 23 headless frames byte-identical. KeptRowTests 18, 21 mutations caught. |
| 3 | 5fbce87 | junction-branches-tags-item-rows | App: Branches/Tags TreeNode rows memoized (`RefRowsMemo`: refs identity, query, flat/tree, open-folders generation); item rows with the caret as SelectedIndex; `BranchRowItem(Node, Index, Picked, Role)` from a lazy view so a pick or base/head change remakes only those rows; label delegates in fields. Synthetic repo, headless, JIT and AOT: Branches 756–775 → 212–219 KB/key (−72 %), min −10 %/−13 %; Tags 726–745 → 340–349 (−53 %), min −10 %; rows made 19.3 → 1.7 and 17 → 2.7. 30 frames byte-identical; 24 mutations caught. |
| 3 | 5bf967a | apps-junction-files-virtual | App: the Files tree is a `VirtualListElement<FileTreeRowItem>` (Node, Open, Cursor, Expanded) with visible rows memoized and a path index for the cursor; `RowsAreComposite`. 2,300-file search, Down key: 16.8–17.0 MB → 173–176 KB (−99 %), min 9.9–14.0 → 1.00–1.04 ms (−90 % AOT, −93 % JIT), median −95 %; bridge on 18 MB → 190 KB; elements 14,128 → 257; resolves per key 14,128 → 266; hit visits per move 3,502 → 34; render culls per frame 3,474 → 7. a11y: on-screen nodes identical over 23 states; off-screen rows no longer published (a VirtualList cannot publish them as tree items), no new events. 23 frames byte-identical; 13 mutations caught. |
| 3 | 7ade82f | itemrows-scale-shape | Bug fix (hits 1013999 from round 2, released in junction-v1.20.0, and 93ee590/5fbce87): kept rows were not remade on a display-scale change, and the retired glyph rasters were freed by the next one, so after 150 % and back every icon in Branches rows was gone (1,753 px; History 36 px). `Ui.DisplayScale` added to the four Junction shapes; round trip 0 px. ELEMENTS.md: put the scale in the shape. Framework safety net queued in step 17. |
| 3 | 89a15a7 | aperture-grid-item-rows | App: the poster grid on item rows, `GridRowItem(Row, CursorColumn)` from a lazy view; shape: loaded count, in-place patches, cards per row, artwork landings, display scale. 600 films: Right 359–362 → 130–131 KB/key (−64 %), Down 360 → 196 (−46 %); rows made 6 → 1.1/2.5; time flat (headless raster dominates). 16 frames byte-identical; 10 mutations caught. |
| 3 | 5c2e4d3, b3a2a3a | a11y-patched-props-untold | Approved (question 7). Role, AccessibleName, AccessibleDescription, AccessibleExpanded, AutomationId, Name and the Label of Checkbox/RadioButton/ToggleSwitch notify on change; the differ compares AutomationId (no event; UIA answered the old id before). 13 standard scripts identical; a new script tells each change at its own step (UIA Name, HelpText, ExpandCollapseState; AT-SPI accessible-name, -description, expanded). 26 tests, 9 mutations caught. Allocation identical on 121 rows; 0 slower. |
| 3 | 7cfd00e, de914dc | a11y-role-change | Approved. The differ reports Role first; UIA raises ControlType and LocalizedControlType; AT-SPI sends property-change:accessible-role (not for the application root). Live WSL: a caching client's role now matches after a change in both directions. 6 tests. |
| 3 | e79107c, d6796d3 | a11y-atspi-cache-child-index | Approved. The survey's live check was invalid (its driver cleared the cache). libatspi overwrites a slot on cache-add and reinserts on children-changed:add: before, 6 of 10 insert cases left a wrong cached list. Now removals first, then one children-changed:add per added child in index order (the run ending the parent's children keeps one signal), cache-adds last. Live: 10 of 10 cases match. An `AtSpiClientCache` model reproduces the live results in tests. UIA unchanged. |
| 3 | 8b5ed82, 1aa3e87 → 0a31d93 | a11y-layout-refresh-moved-only (reverted) | Correct (1,155 shadow audits empty) but +16 B per element, +0.5…+1.9 % allocation on element-building rows, a11y/create +5.3 % min JIT, and its own probe paid more bytes than it saved; the common case it helped (whole-app rebuilds per animation frame) was removed by steps 4 and 12. Reverted by the orchestrator per the brief; numbers in DECISIONS.md. |
| 3 | b62f14f, b777b90, 4c49ccc | linux-emoji-colour-fallback | Correctness, pixels changed on purpose. UTS #51 presentation: Emoji_Presentation characters, a pictograph or keycap base + VS16, the first character of a modifier or ZWJ sequence go to the colour emoji face ahead of the primary face; plain ™ © # 1 and ❤/↔ without VS16 stay text; VS15 turns the preference off. New `EmojiPresentation` (Unicode 16.0 tables checked against ICU), new public `IFontCollection.MatchEmoji` (default null), `SkiaFontCollection.MatchEmoji` (fontconfig `und-Zsye`; DirectWrite by family name; colour faces only). Windows: #️⃣ 1️⃣ *️⃣ ™️ ©️ ®️ ↔️ ▶️ ☝🏽 now Segoe UI Emoji; Fedora: 😀 ☕ ⚡ ❤️ now Noto Color Emoji, keycaps/☝🏽/❤️‍🔥 one glyph. Broad text pages byte-identical on both OSes; goldens unchanged. Perf 0 slower/faster (a first version cost +6/+11 % on long-document open and was replaced by a vectorized gate); new row `text/create 2,000 unique emoji labels`. WSL 10,216 passed. |
| 3 | 0517b6d | toasthost-second-flash-opacity | Bug since ToastHost's first commit (546bd05, every Aperture release): a second Flash during a fade kept the fade's level, so the replacement stayed half drawn for its hold. It now rises from its current level to full at the fade-in's pace (same in-place step), holds at 1, fades out normally; 2 owner rebuilds. |
| 3 | 5cc685c | customframe-install-activates | `WindowsCustomFrame.Install`'s SetWindowPos (since 01acd91) gets SWP_NOACTIVATE: a custom-frame window no longer asks for activation while it is made. CustomFrameActivationTests under ForegroundGuard (Borderless fails without the flag; Default is the control). |
| 3 | 6510367 | junction-remoteop-test-flake | Test timing, not e9ed0e7's code: Junction's GitWatcher sometimes reloads after the app's own `.git` writes (2 of 40 starts), landing builds inside the measured window. `Settle` now waits for 700 ms of real time with no build (cap 3 s). 50/50 under two concurrent suite copies. |
| 3 | db3ce12 | itemrows-remake-on-scale | Framework safety net: Window remembers the display scale; on a change it calls internal `Element.OnDisplayScaleChanged()` over the root and overlays before `Resized`, and item-row VirtualLists drop their rows (as on a Theme switch). One float compare per resize. The apps keep the scale in their shapes (one compare per build); Junction's five scale tests pass through the framework alone. |
| 3 | 723077e | aperture-library-paging | Bug since 396b639: pages requested by window height only, so End, arrows and the wheel stopped at the 100th film; a landed page waited for an unrelated rebuild. Now the next page loads when the furthest realized row or the cursor comes within a page of the loaded end; End goes to the last item (up to 1,000 per request); the build reads `_gridPage.Value` so a landed page shows; a second after-frame reveal. 250 and 1,000 films reach the end; End ≤ 3 requests. |
| 4 | 8fe5af5 | runtime-sdl-wake-flag-after-poll | Correctness (89a6d44 with eba3197): `PumpEvents` clears `_wakePending` after `PollAllEvents` (in a finally, Interlocked.Exchange), so a wake landing between the clear and the first poll's OS pump (window messages, live-resize watchers, main-thread callbacks) is no longer swallowed. Dummy-driver test through the real PumpEvents: a wake 50 ms into a 3,000 ms wait ran 3,001 ms before, ~50 ms after. Real window: idle 0.0 passes/s, spinner 199 fps unchanged, 0 lost in 3,000 wake pairs. |
| 4 | 90a0902 | test-frame-pacing-event-precondition | The storm thread spins to a schedule (Stopwatch + SpinWait, 1 ms or four per display interval above 250 Hz) and the precondition scales with the display: at 200.01 Hz 512 → 1,008 events, all 4 FramePacingTests pass under ForegroundGuard. |
| 4 | 94ff249 | tooling-textbench-warmup | The JIT warm-up runs on a second scenario set following the measurement's index sequence, cold rows get a new string per call, warm-up runs ≥3 s then until the compiled-method count is flat for 1 s (cap 30 s), and a health line prints. Methods compiled during measurement 914–960 → 126; run-to-run spread 2× → ≤12 %; cold rows −1…−6 %, resize rows −7…−60 % min (the old warm-up measured them partly at tier 0). Old TextBench captures are not comparable across this change. |
| 4 | 5d99eca, d180e18 | events-noop-input-frames | Every input follows the move rule: a frame when an ordinary handler ran for an event the input dispatched on that event's path (key, press with focus/blur, release with click, ScrollEvent, drag enter/over/leave), hover changed, something marked itself dirty, a drag was active before/after, focus moved, or the keyboard-focus flag flipped; F12 marks the root; the safety net for app handlers stays (HULTUI002). Audit of every owned/passive handler; one miss fixed (Terminal's IME composition clear did not mark). Shadow audit: 69/70 skipped no-op inputs pixel-identical (the 70th a test's off-thread echo). Real windows AOT, UIA listening: frames per key press 2 → 1; frame time per press Junction 2.0 → 1.18 ms (−42…−44 %), Vesper 1.64 → 0.92 (−40…−47 %); no-op wheel notches 16–20 → 0 frames. New rows: key press 1.326 → 0.696 ms JIT (−47.5 %), −45.9 % AOT; 20 no-op wheel notches 5.4 → 0.005 ms. 0 slower. ELEMENTS.md "Which inputs draw a frame". |
| 4 | 4000186, 811d25f | apps-vesper-passive-move-handlers | Vesper's root and pane-row PointerMove handlers and Junction's review rows are passive and listen only while they act; **`Element.OnPassive<TEvent>(Action<TEvent>, Func<bool> listening)` made public** (API addition). Vesper: 60 idle moves along a row 57–60 → 1 frame; 104 → 40 B per move. Tests incl. right-drag mark, Find grip, review drag. |
| 4 | 7f35dca4 | button-isenabled-rebuild | Approved. `ButtonElement.IsEnabled` notifies (the only control with an enabled state). UIA IsEnabled and AT-SPI enabled + sensitive now told for a direct off/on and in a rebuild's own frame; live WSL: a directly disabled button stayed enabled in the client's cache 2/2 → 0/2. Allocation identical on 124 rows. 8 tests. |
| 4 | ef4de655 | atspi-reorder-signal | Approved. One children-changed:add per child out of place in the client's cached list (previous snapshot minus departed children), added children through the same pass, a trailing run keeps one signal. Live WSL: all 7 reorder shapes read the old order before; 17/17 insert and reorder cases match after. Apply after reversing 1,000 children 265.4 → 287.3 KB (999 signals). UIA unchanged. 15 tests on the `AtSpiClientCache` model. |
| 4 | 23c1f187 | atspi-status-subscribe-first | `AtSpiStatusReader.Watch` subscribes to org.a11y.Status, then makes the first read through the same reader (a change during subscription or a slow first read is read again); live WSL 29/29. |
| 4 | e012b59f | a11y-uia-host-reads-off-thread | Every UIA pattern read (value, toggle, range, item selected, list selection, find, scroll, on-demand items) and RaiseScrolled answer from the applied node; new rare node data `ScrollExtent` and `ItemSource` (API additions; `IUiaHostBridge` reads stay, unused). Visits per UIA read on a 1,533-element page 1,494–1,532 → 0; scroll refresh UI-thread reads 2 → 0. Events and trees identical in 18 scripts; pattern answers now match their properties (a switch's Toggle pattern said indeterminate). a11y/create +0.2 KB/op; 0 slower. |
| 4 | 363d69f2, 74437598 | apps-scenario-text-caret | Suite rows: rich text caret walk beside 300 rows (recording, UIA), the walk in 5,000 blocks with a reader reading, typing and a caret walk in a 2,000-line TextArea (UIA); 74437598 kept the walk's editor at 300 px (it had shrunk to 10 px). |
| 4 | b85956e6 | a11y-text-caret-patch | A rich text caret/selection move swaps a new text version onto the applied tree and hands the bridges a TextSelection patch (no tree); AT-SPI reads offsets from the versions. Per key: beside 300 rows recording 78.8 → 1.0 KB, UIA 79.2 → 1.1, AT-SPI 319.3 → 1.2; 5,000 blocks AT-SPI 474.9 → 1.2; trees per move 1 → 0. Caret walk −17.5/−20.4 % JIT, −24.3/−27.6 % AOT. Streams identical in 22 scripts; live WSL 18/18. |
| 4 | 4da01cb7 | richtext-readonly-a11y | Correctness (lead from step 3, confirmed): the editor's ReadOnly setter notifies and the patch swaps in the new version, so a reader's thread no longer answers the old read-only state until another rebuild. |
| 4 | 5edd3450 | a11y-text-caret-shares-text | When only the caret/selection moved (same document, width, theme stamp, scroll, read-only, blocks on screen), the next text shares the last one's text, tables and geometry (internal AccessibleText constructor; at most one share source, dropped once made). 5,000 blocks with a reader reading: 474 → 1.3 KB/key both bridges; walk 1.136 → 0.711 ms (−37.4 %) JIT, −47.6 % AOT. Every shared answer equals a fresh build. |
| 4 | 0ce81399 | a11y-textarea-text-pattern | Approved rule. TextArea offers a versioned text source (lines = drawn rows; character boxes for visible rows ±1); a keystroke is told as UIA TextChanged / AT-SPI text-changed with the characters, never a whole-text Value (still readable on request); caret moves, read-only and re-wraps patched; caret moves with a reader share tables; `AccessibleTextVersion.Characters`. 2,000-line area, 40 keys: BSTR characters 4,869,780 → 0, AT-SPI signal characters 4,869,780 → 40; managed flat. Caret moves now told (0.4 → 1.0 KB/op). Live WSL: the area has a Text interface now, 11/11. BiDi limitation (boxes between caret positions) documented. |
| 4 | 3af6da75 | apps-junction-tags-double-rebuild | A Tags key rebuilds once: builds per key 2 → 1; 406.0 → 231.3 KB/key (−43 %), bridge −41 %; the key's rebuild 0.82 → 0.41 ms. Test: 30 keys, one build each, selection stays in view. |
| 4 | 9dc38f48 | reconcile-moved-host-unmarked | Framework (found while measuring the chrome split): a move made during a component's build no longer marks the old parent at once; the keyed reconcile puts a host back unmarked when its children come out the same (`Element.TryRestoreMoved`), carrying the host's own marks up; anything else is marked as before (`SettleMove`/`FlushPendingMoves`); moves outside a build unchanged. With chrome parts, a11y trees per key at 2/4/8 frames per key 1.00 → 0.33/0.68/1.00 (= pre-split). 7 tests, 5 mutations caught. |
| 4 | abac5577 | apps-junction-components | Approved. Title bar, sidebar (rail + list) and toolbar are `ChromePart`s reading `_chromeRevision`; `MarkDirty`/`Rerender` bump it, view-only paths (`MarkViewDirty`/`RerenderView`: selections, cursors, search and composer fields, find bars, splitters, diff pan) don't; hosts `FlexShrink(0)`, sidebar root `FlexGrow(1)`. Headless KB/key −56…−73 % on six walks (bridge −40…−68 %); chrome builds per key 0; AOT app History 257.5 → 119.0 KB/key, typing 204.5 → 66.1. 15 tests compare each chrome input with a forced full rebuild; 8 mutations caught. 0 px on 21 screens. |
| 4 | 557be070 | junction-review-rows-shape | Review mode keeps the woven list across caret moves (checked against everything the weave reads); caret and range in `DiffRow.Mark`; one stable label delegate. 1,011 → 156.7 KB/key (−84 %), bridge −82 %; rows made per key 31 → 2; time per key min 4.52 → 3.07 ms. |
| 4 | 7c3f2a62 | junction-fixture-quiet-git | `TempRepo` sets `GIT_OPTIONAL_LOCKS=0` and fixtures turn automatic maintenance off: the app rewrote the fixture index in 40/40 starts → 0/40 (0/100 twice); `FixtureQuietTests` 0 of 8 runs beside other classes. The writer behind the remaining 3/11 failures with locks alone is unproven (detached `git maintenance run --auto` is the best guess). `DiffItemLabelTests` reports whether the data generation moved. |
| 4 | be29c0e4, 2a166dc2 | apps-scenario-kept-chrome | Suite rows: list walk beside chrome built with it 173.5 vs in kept parts 35.2 KB/op; selection walk beside kept chrome parts with the bridge 1.0 → 0.6 trees/key (pins 9dc38f48). Full compare 0 slower (bar fade +15 % min = its 52/60 ms noise on rerun). REACTIVITY.md "Keep what a key does not change in a child component". |
| 4 | f5560d9c | media-video-frame-bytes | `GpuFrameSink` makes its GL delegates once, per-frame inputs in fields; Vulkan keeps the SKImage over each source's shared image (keyed by owner, checked against VkImage, size, origin, colour space, alpha; remade on resize, failed lend or `ReleaseFrameTarget`); `GRBackendTexture` disposed at once (GL too); the render context no longer holds renderer-owned wrappers (a dead sink stayed in its table). Reel 1080p24 F16 a11y off, UI-thread B/frame: JIT 454 → 96, AOT 447 → 103; 1080p120 395 → 143; finalizable objects per frame 1 → 0. Content proof (F16 brightness 18 → 142), validation layer loaded and clean. HDR.md "never cache" rule rewritten. 0 slower. |
| 4 | 9bba009e | apps-scenario-vulkan-steady-frame | No headless GPU source, so a gated real-window row: `VulkanProbe --video-frame-bytes` + `VulkanProbeTests.ASteadyVideoFrame_AllocatesAlmostNothing_AndThePictureKeepsChanging`. B/frame F16 395.2 → 35.2 (limit 100), 8-bit 2,820 → 2,331 (limit 2,500), GL 157.3 → 13.3 (limit 100); brightness must climb > 20. |
| 4 | c65b659d | media-modal-loop-video-rate | Internal `LiveFrameRequests`: in Win32's size/move loop, MediaPlayer's and WebViewController's off-thread repaint requests post a registered message; the subclass (now on GL windows too) draws a live frame, skipping within 20 ms of a size change; SDL's timer stops drawing duplicate frames for posted work meanwhile. Reel 1080p120 Vulkan, frames/drops: move 56/49 → 107/0, held drag 128/111 → 240/0, hold 170/115 → 274/3; drag phase 287/11 → 223/11 (duplicates gone, drops unchanged), step time flat. GL move 56/48 → 104/2. THREADING.md, MEDIA.md. |
| 4 | 7f0bc491 | vk-drag-kept-step-remakes | The F16 offscreen is made at the swapchain's allocated size (canvas clipped to the window) and kept with it; **`VulkanFrameTarget.AllocatedWidthPx/AllocatedHeightPx` public** (API addition). 80-step drag: offscreens made (each a sync submit + purge) 81 → 5; step median 5.4 → 4.4 ms (−20 %), drag CPU −17 %; Skia cache peak 52.7 → 55.7 MB. Reel drag step within noise, bytes per frame 2,437 → 1,408. 34 Vulkan UiTests pass under the layer. |
| 4 | f5723a09 | apps-scenario-scrubber-card | Suite row `media/scrubber hover with a preview card, 1 kHz mouse, real loop` (120 stills; the old hover row had no `PreviewFrame`, so never showed a card); README count 133 (121 off Windows). |
| 4 | aff394d9 | reactivity-scrubber-preview-in-place | The hovered position is a plain field; a hover writes the card through Refs (Left, picture Source/SourceRect/AspectRatio, time label); only a card appearing or leaving builds (`Signal<int>`); Build clears the refs when it makes no card. Hover row 420.7 → 22.8 KB/op (−94.6 %), card row 447.9 → 23.5 (−94.8 %), AOT −94.4/−94.6 %; builds per frame 1 → 0; bytes per frame 42,507 → 1,912 (the 16 pointer moves). 21 frames byte-identical, a11y trees identical. 0 slower. |
| 4 | 8a554676 | reel-next-file-stills | Correctness (found in passing): `PreviewFrame`/`PreviewWidth` reached only the first file's player, so from the second file in a folder on (N/P, roll-on) the scrubber had no preview — in every released Reel. Internal `ScrubFrameSource` seam for tests. |
| 4 | e5608447 | reel-still-previews-rebuild | **Public `VideoPlayer.RefreshPreview()`** (API addition; MEDIA.md): asks `PreviewFrame` again for the hovered point and updates the card in place. Reel posts it when a still lands (not `Rerender`); Aperture likewise for trickplay sheets (same gap). Reel, 120 stills: app rebuilds per file 120 → 0; pointer elsewhere 2,042 → 0 B per still (bridge 5,912 → 0); pointer resting on the scrubber: the card never appeared → appears with the first still, 1,116 B per still. |
| 4 | e6d0691b | reactivity-computed-pooled-notify | Computed notifies through a rented snapshot like Signal: per upstream write 128 → 0 B (70.4 → 0 for one change in ten, 160 → 0 with three readers), JIT and AOT. Reel with the chapter panel open −12 % per report. 6 tests (re-entry, dispose, subscribe and unsubscribe mid-notify). 0 slower. |
| 4 | 08f08291 | apps-scenario-wrapped-resize | Suite row `text/resize a wrapped TextArea` (900-line notes, 40 widths); README 134 scenarios. |
| 4 | a81fbfc4 | text-prefix-table-transient | `IRenderContext.MeasureTextPrefixes(text, start, length, style)` (API addition; default measures a substring): the pipeline answers with a view over kept lists, good until the next text call; `FontItemizer` reports runs as ranges. Per op JIT = AOT: wrapped resize 1,028 → 19 KB (−98 %), long document open 1,373 → 372 KB (−73 %), wrapped typing −5 %; 20,000-line log open 65.9 → 6.7 MB, its resize step 69.2 → 6.3 MB. Min −1…−5 %. `text/wrap`/`ellipsis` +6…+12 % in filtered JIT reruns = tiering (PGO off / `DOTNET_TC_CallCountingDelayMs=0` / AOT flat). |
| 4 | 724bb08e | text-paragraph-construct-diet | `PipelineTextParagraph` keeps one exact line array and makes its selection list on first selection draw; styled and BiDi wraps make no ellipsis closure without ellipsis. Selectable viewer wheel 2.2 → 1.6 KB (−27 %), rich text open 5,000 blocks −7.3 %, resize 1,000 −7.0 % (min −4 %); wraps −2…−4 %. 0 slower. |
| 4 | fc9fac95 | text-textarea-mono-ascii-fits | Approved. `IRenderContext.MonospaceAsciiAdvance(style)` (API addition, default 0) proven once per face and size with the shaper (own glyph for all 95 printable ASCII, single and every ordered pair one glyph at the same advance within 1/4096; none with letter spacing); a printable-ASCII line fits unmeasured when (n + 1) × advance ≤ width. Highlighted JSON open 6.23 → 0.57 ms JIT (−91 %), 8.02 → 0.73 AOT, 1,902 → 270 KB; retained 4.38 → 0.17 MB; JSON wheel 7.9 → 9.6 KB/op, +2 % (words shaped at first draw). Proof ~0.5 ms, 219 KB per face and size. ELEMENTS.md: give logs, JSON and code a monospace face. |
| 4 | ca53ab97 | apps-scenario-terminal-json-page | Suite rows `terminal/coloured screen, forced frame` (Cascadia Mono on Windows, runs last) and `text/page down through highlighted JSON in a TextArea` (every step a first draw: the cost side of sub-blobs). |
| 4 | 0c7e90c3 | paint-subblob-variable-fonts | An outline face whose box Skia marks as a guess takes each run's ink extent from its own glyphs (`GetGlyphWidths` at 2048 per 256 glyphs into kept buffers, face slack; map at the sub-blob bound, ~57 KB per context, starts over when full); a spanned line looks up extents once per line. Colour and bitmap faces still whole. Min JIT/AOT: terminal coloured screen −60.4/−60.9 %, selectable viewer hover −48.2/−49.3 %, wheel −47/−49 %, JSON rebuild −15 %, wheel −14 %, open −10/−8 %, page down (first draw) −5/−9 %. Glyphs per frame Cascadia viewer 34,374 → 4,268, terminal 42,445 → 3,549. First draw: 7.0 native blobs per new line vs 1.0, sub-blob map restarts 68× in 389 screens, still faster. Pixels: 160 in-process scenes identical with a 512 MB glyph cache (default cache: A/A itself differs in 12, sub-blobs match one draw), WSL identical; pixel tests accept either of two whole-run draws, up to 3 tries. 0 slower. |
| 4 | 01495ae9 | terminal-row-strings | Each terminal row keeps its last drawn string while its text is the same (`StringBuilder.Equals(span)`); lone characters and the one under the block cursor come from a per-code-point table cleared on font change; `TextFrame` remade only when it moved. Per forced frame: coloured screen 6,048 → 0 B, Powerline 856 → 0, CJK/Hebrew/emoji 2,392 → 0 (2,496 with cursor → 0); suite row 5.9 → 0.0 KB/op JIT and AOT, time flat. 20/20 frames identical. |
| 4 | ed552ac9 | richtext-viewframe-record | `NoteViewFrame` makes a record only when X or Y changed: 40 ticked tasks 24 → 0 B per frame (the editor's last render allocation). |
| 4 | 9b95093a | aperture-hero-scrim-seam | Approved visual fix: `Halide.BackdropScrim` horizontal ends at `Alpha(Bg, 0)` (item page and Discover heroes). Headless read across the scrim edge: a 9-level step → at most 1 (gradient rounding). |
| 4 | 5a5e278e | paint-menu-rows-outside-window | `ContextMenuElement.Render` skips rows and separators wholly outside `ctx.ClipBounds` (layout, hit-test, keys, submenu anchors and a11y unchanged; the edge row still drawn); label heights measured once per text style. 200-item dropdown: text items per frame 202 → 30, label measurements 200 → 0, hover step −13 %; suite `overlay/dropdown open 200 items` −8.4 % JIT, −10.0 % AOT, +0.8 KB per open (the heights array). 20/20 frames identical; WSL Fedora 10,365 pass. |
| 4 | 14b81358 | apps-scenario-reader-pace-walk | Suite rows `a11y/selection walk beside details, keys 500 ms apart, real loop, {bridge on, UIA}`: 1.0 tree/key, 219 KB/op vs 0.6 and 181 at 60 ms (pins a11y-layout-refresh-bounds-only); README 138 scenarios (125 off Windows). |
| 4 | 360e7ea4 | a11y-leaf-property-patch | A leaf's own value (TextInput), toggle, range (at its coalesced refresh), name, description or expanded change remakes that node (found by walking semantic ancestors), compares with `CompareNodes`, swaps it in with `ReplaceChild` and hands the bridges a patch in tree order with selection/caret patches; role, enabled, radio/tab selection, masking, nodes with children, content-named ancestors, > 32 leaves a frame or a pending focus move still rebuild. AT-SPI object fields settable in place. UIA KB/op: TextInput 53.5 → 1.4 (−97 %), checkbox in 500 rows 87.2 → 0.8 (−99 %), label of 1,000 rows 173.7 → 35.8 (−79 %); min −14…−42 % JIT and AOT. AT-SPI TextInput 214.5 → 3.9, checkbox 352.4 → 1.2. Reel playback trees/s 3.05 → 1.05, a11y bytes −57 %. Equivalence: 29/30 stream scripts identical (find bar: 2 BoundingRectangle events lost inside the 100 ms layout wait, accepted coalescing), 53 patched-vs-forced-rebuild tests, FlaUI 14 steps and live AT-SPI 29 commands identical before/after. 0 slower. |
| 4 | 5caf41af | a11y-overlay-open-rebuild | Correctness: a hit-testable overlay opening or closing marks the tree for the next frame. Fixes 360e7ea4's regression (Dropdown/DatePicker are leaves whose `AccessibleExpanded` notification used to force the rebuild that found their list) and an older gap (a plain `ShowOverlay` never reached a reader: 0 trees over open, change, close). |
| 4 | 2dd9d28a | layout-themed-patch-keeps-layout | A patch applies the window's theme to the incoming twin for kinds opting in through `Element.PatchThemesTwin` (Button, Kbd, TextInput, MenuBar, table header/cells/grips) before comparing; those plus SplitterHandle, MenuTitle, table row, sort mark and item-row VirtualList opt into `PatchMarksOwnLayout`; their `ApplyTheme` writes geometry only where it differs and marks layout (also fixes a theme switch without a rebuild and `Style`/`Variant` set on a live button keeping the old box); item-row lists compare row-height offsets. Laid out / MeasureSize per key: Junction Commit 17.7 → 1.1 / 1,273.5 → 84.6, Vesper other names 19.1 → 8.1 / 501 → 285, Meridian URL typing 25 → 0 / 359 → 0; History/Branches/Tags/Files −30…−38 %. AOT Junction Commit frame −6.3 %. ~120 B per themed twin button (tween row +4 % bytes). 0 slower. |
| 4 | a0269f44 | reconcile-restyle-on-change (a) | A patch marks only the patched element (and the way up); the style pass enters a child only if marked or the parent's resolved style changed; a moved or joining child marks where it lands; `Mount()` marks only itself (a fresh box's mount re-marked whole persistent child components: 70 elements per key from Junction's chrome). Resolves per key: Junction History 331 → 59, Commit 319 → 57, Branches 683 → 90, Tags 521 → 76 (−81…−87 %), Vesper −48/−62 %, Meridian History −43 %, Aperture grid −61/−71 %; theme switch still 518. Style phase −72…−87 % on kept-part rows; clears the scaling bar, not the 5 % frame bar (style is 1–2 % of a frame). Proof for both: env-gated layout + style audits over all 28 test projects (style: 0 differences; layout: only pre-existing VirtualList spacers), 51 frames identical across themes/scales/run-time switches; full `HultUI.slnx` and WSL (10,422) pass. THEMES.md, REACTIVITY.md. |
| 4 | 05fd5066 | layout-vesper-partner-row (API) | **Public `VirtualListElement.InvalidateRow(int)`** (API addition; ELEMENTS.md): drops one realized row and that item's kept label, keeps the rest. Suite rows `virtual/partner walk beside 1,000 item rows, every row told` vs `… two rows told`: 0.611 → 0.571 ms (−6.6 %), 105.2 → 39.4 KB/op, rows per step 23 → 6; AOT −9.6 %. 0 slower. |
| 4 | 0bc17393 | layout-vesper-partner-row | Vesper's F3 partner leaves the rows' shape; a move tells the old and new partner rows. Same-name walk −39 % KB JIT, −40 % AOT (target −42 %), rows made 31.6 → 3.5; real AOT app 479.9 → 261.1 KB/key (−46 %), frame 1.374 → 1.280 ms. |
| 4 | 9ff1b50b | vesper-grids-rebuild | Thumbnails on item rows (entries + cursor per row item; shape covers marks, cut, results, drop target, density, icon scale, `ThumbnailCache.Landed`); Brief hands back unchanged cells keyed by path (2 cells made per key, not ~140); a resize rebuilds only when a build would decide differently (trail cut, Brief rows/columns, tiles per row), else the live grid takes the new size (8c0385c holds). Per step: Brief key 759.9 → 237.8 KB (−69 %), Thumbnails Right −50 %, Down −42 % (whole-window build remains), Brief resize 755.5 → 12.5 KB (−98 %), Thumbnails resize 520.6 → 25.7 (−95 %), builds per resize step 1.00 → 0.03/0.05; real AOT app Brief −78 %, Thumbnails −68 % (frame 1.606 → 1.192 ms). 39 frames, layout and a11y dumps identical (A/A identical); WSL 10,435 pass. REACTIVITY.md: handing back elements a key does not change. |
| 4 | 22813021 | sdl-hint-honoured-placement | New `WindowsActivation`: with `SDL_HINT_WINDOW_ACTIVATE_WHEN_SHOWN=0`, a thread CBT hook refuses activation during Maximize/Restore (SDL path), `SetFullscreen`, the `Placement` setter and the custom frame's maximize/restore syscommands; `SWP_NOACTIVATE` on all four full-screen `SetWindowPos` calls (both frames). Hint unset: no hook (real apps unchanged; requests 10 → 8 from SWP_NOACTIVATE). Activations reaching the guard per sequence 10 → 0 (8 refused by the framework). `WindowStateActivationTests` on both frames. |
| 4 | 91c157b1 | uitests-guard | ForegroundGuard on 11 real-window UiTest classes (2 others gated, below); the guard sets the raise hint, passes hints to samples via env and gives their windows `WS_EX_NOACTIVATE`, watches child processes, logs with `HULTUI_UITESTS_GUARD_LOG`. Full `HULTUI_UITESTS=1` run: 122 pass, 0 fail, 14 skip, 0 hand-backs. One foreground take during the step's own run: WebView2's DevTools window (another process) took it ~100 ms before the guard handed it back; that test is now gated. |
| 4 | 079ddd18 | runtime-close-ends-run | Correctness (found by the step): since 89a6d44 a pass that closed the last window then waited forever — an external `WM_CLOSE` (FlaUI, Task Manager) left an idle app running windowless until something woke it; released in junction-v1.21.0, vesper-v1.21.0, meridian-v1.4.0, aperture-v1.20.0, reel-v1.5.0. `if (!IsRunning) break;` before the wait: posted WM_CLOSE never → 0 ms; a11y sample close 1,450 → 79 ms; VirtualList UiTests 5 s (killed) → 0.6 s. `RunLoopTests` assertions. |
| 4 | 855ca5bc | foreground-uitests-opt-in | Approved. `[UiForegroundFact]` needs `HULTUI_UITESTS_FOREGROUND=1` as well: WinFormsHostSampleTests (8), WebViewAccessibilityTests (4) and WebView2's two DevTools tests (one took the foreground, the other can't focus the page under the guard) — 14 facts; only ever run to prove they skip. Testing skill, ENVIRONMENT.md, PACKAGING.md, WINFORMS-INTEROP.md. |

## Landed, round 5

Moved from the ledger at round 7's survey (2026-11-02).

| Round | Commit | Candidate | Before → after |
|---|---|---|---|
| 5 | f523322b | reconcile-restore-moved-into-empty | The no-old-children path tries `TryRestoreMoved` (span + per-thread scratch list; children taken from the build's tree from the end; the parent's pending moves dropped in one pass). Vesper Brief with a reader 300.6 → 230.2 KB/key (−23 %), a11y trees per key 1 → 0, min −5.4 %; Reel app rebuild with a reader 5.8 → 2.0 KB (−66 %); bridge off flat; pending-move searches 222/key (12,569 comparisons) → 0. Streams identical to a forced rebuild every step (UIA + AT-SPI). Declined: an O(1) per-element move-pending counter (+8 B per element, DECISIONS.md). |
| 5 | 609c7543 | findbar-step-double-rebuild | A `FindBar` holds its own search's notices during a step and calls `onChanged` once, reveal set first; opening with a selection builds once, not three times. Per Enter: Vesper reader 518.9 → 416.7 KB (−19.7 %), Junction diff 538.0 → 440.5 (−18.1 %), Meridian response 2,017 → 1,715 (−15 %); builds per step 2 → 1. ELEMENTS.md. |
| 5 | be2ade23 | live-frame-posted-work | Posted work stops being a reason to draw a live frame only for 100 ms after a frame was drawn for a source's request (platform clock): a source that only posts draws 56/124 frames in a move/held drag (0 since c65b659d); Reel 1080p120 keeps 0 drops. THREADING.md, MEDIA.md; headless + guarded real-window tests. |
| 5 | e736b00d, cd829ff8 | text-textarea-a11y-row-xs | Suite row "a11y/type in a 2,000-line TextArea, a reader reading, bridge on"; each row's string cut once, and **default member `IRenderContext.TextCaretXs(lineText, style, Span<float>)`** (API addition; Skia finds the line once, then `CaretXAt` per boundary). 704 → 308.7 KB/op (−56 %), min −25 %; boxes bit-identical (all corpora; Skia 6 styles × 7 line kinds); one ask per row (was 570 per-character asks). |
| 5 | acd69855 | apps-scenario-overlay-reader | Suite rows: context menu walk and command palette typing over 1,000 rows, UIA. |
| 5 | 49cc98d9, 81f9d0cc, a2493355, 6f4ba938 | a11y-overlay-live | Approved. `PrepareOverlays` styles and lays out overlays after root layout, before the a11y phase; overlay Children dirt builds, layout dirt/moves coalesce; hit-testable overlay content gets the observer while open; `FindNodeDown` starts at the overlay's node; a change inside an open overlay rebuilds, diffs and swaps in only that overlay's subtree (`TryRebuildOverlays`); the overlay refresh keeps its own clock (6f4ba938: overlay churn had postponed the window's refresh indefinitely). Overlay toggle/keystroke patch 0.9–1.6 KB, no tree. Palette typing over 2,000 commands, UIA 811.7 → 553.4 KB/key (−32 %), min −13.3 %, trees/key 1 → 0 (at the base the reader heard nothing). Proof: 49/49 probe steps equal a fresh tree on recording/UIA/AT-SPI (base 13–15), FlaUI 24/24 (base 10), live WSL pyatspi 39/39 (base 15), Junction/Meridian palettes 0 stale (base 7/7); staleness audit 0 STALE over 2,660 audits; 50 frames byte-identical. 0 slower. |
| 5 | d8bb6fdd, e0766068 | contextmenu-a11y-selection-geometry | Keyboard/hover selection told as IsSelected (a Down key 0.5–1.1 KB patch, no tree); items placed in `MeasureContent` (same sums as `Render`), so no zero-height boxes. |
| 5 | e3562d12 | atspi-expandable-state | `state-changed:expandable` when expanded goes to/from null; `expanded` only when that bit changes. |
| 5 | b673684e | text-glyphs-on-first-draw | A multi-word run keeps its width and glyph count and makes its glyph array on the first `ShapedRun.Glyphs` read (one field holds the array or the pipeline; count in existing padding, `ShapedRun` stays 56 B; letter-spaced and > 65,535-glyph runs compose at once; UI-thread contract on the property). Per step JIT = AOT: text/wrap 1,367 → 544 KB (−60 %), ellipsis 1,844 → 740 (−60 %), richtext/open 9,259 → 5,737 (−38 %), resize 2,016 → 1,207 (−40 %), 13 rows −8…−28 %; time 0 slower, 5 faster (richtext/open −11.4 %). Held: 5,000-block rich text 24.79 → 10.58 MB open, 10.45 → 4.04 closed. Scroll rows pay first draws (viewer wheel 2.7 → 10.5 KB, richtext/wheel 1.3 → 8.3, scroll/jump +6 % min, never past the bar on both); whole sessions never cost more; Junction walk 12.99 → 12.32 MB. 20,000 layouts bit-identical (10.5M glyphs), 180 frames identical. WSL not run yet. |
| 5 | d307fa3a | text-line-temporaries-scratch | `Itemize` and BiDi lines use kept lists (segments, levels, runs, visual order), let go past 4,096; `ShapeLineText` sizes its run list. On top of b673684e: bidi wrap 534 → 239 KB (−55 %), styled bidi wrap −54 %, emoji labels 6,344 → 4,164 (−34 %), styled wrap −37 %, text/wrap −12 %, others −7…−31 %; flagged rows within ±1 % on rerun. Bit compare and pixels identical. WSL and Junction.Tests not run yet. |
| 5 | 0fefb5dd | text-last-line-view | A wrap's last line fills `BuildPrefixWidths`' kept lists (paragraph's own Han context) instead of a durable PrefixWidths. Per step JIT = AOT: text/wrap 480.8 → 397.3 KB (−17 %), richtext/open 5,280 → 4,631 (−12 %), resize 1,099 → 968 (−12 %); time flat; flagged rows noise on filtered rerun. 20,000-layout dump identical (a ×1.5 width mutation changes 911 layouts, proving coverage); 180 frames identical. Step 3 checks: WSL CrossPlatform 22/22, full `HultUI.slnx` 30/30 (Junction 989/989). |
| 5 | 2019799d | paint-run-ink-extents-dead-keys | The run-keyed extent map is gone: each variable face keeps its glyphs' bounds at size 2048 in 256-glyph 2 KB pages made on need; a run's extent is the union per drawn line, fused with the X-order pass. Bit-identical to a direct Skia read over 1,284 runs; 185 frames identical (512 MB glyph cache, A/A). Retained after a 20,000-line Cascadia document closes: heap 6.45 → 4.10 MB (−36 %), extents 2.294 → 0.010 MB; steady frames 0 B; 0 slower (plain comparisons, not `MathF.Min/Max`, on AOT). |
| 5 | cddf3591, f577a603 | paint-blob-maps-frame-working-set | Suite row `terminal/dense colour screen, unique rows, forced frame` (1600×1000, 6,662 sub-blobs a frame). Kept blobs carry a frame stamp and glyph count; a full map releases only blobs drawn in neither this frame nor the last; next sweep when the map holds twice what the last kept (≥ 2,048); counters skip the pass when nothing is old; hard cap 262,144 glyphs → full clear. Blobs made per steady frame: dense terminal 2,338/5,877/12,520 → 0 (1200×900/1600×1000/4K), Chinese terminal 4,096/8,294 → 0; new row −23.2 % JIT, −22.5 % AOT; 0 slower; +0.3–0.6 KB/op one-time map growth. 190 frames identical; WSL 10,498 pass. |
| 5 | c3d120ad, 643a1616 | layout-patch-keeps-layout-more-kinds | Suite row `input/type beside a large TextArea and checkboxes`. TextArea, Checkbox, RadioButton, ToggleSwitch and RichTextEditor opt into `PatchMarksOwnLayout` + `PatchThemesTwin`; TextArea/RichTextEditor `ApplyTheme` write padding/border only where they differ and mark layout (fixes: a theme switch without a rebuild now lays out a text area's new padding — Meridian's light-theme response drew at the dark padding; a rebuilt switch slides at the theme's `TransitionSeconds`). AOT per key: Meridian URL laid out 10.5 → 1.2, MeasureSize 365 → 47.5, frame −9.6 % reader on / −7.9 % off; Junction summary 10 → 0, 2,142 → 0, frame −5.4 % / −10.8 %, reader bytes −20.6 %. Suite 0 slower. Layout audit over 29 projects: no new differences; 70 scenes identical. |
| 5 | 5b33414d, 7d1cf5ad | layout-virtuallist-offsets-kept | Suite rows `virtual/rebuild beside a 20,000-row RowHeights list` (+ `rows told`). `EnsureOffsets` fills a spare array, swaps only when an offset moved; `KeepUnchangedRows` keeps the computed offsets (no second array after `InvalidateRows`); +1 kept array per RowHeights list. Vesper viewer find typing 1,701.1 → 1,544.8 KB/key (−9.2 %); suite rows 90.3 → 12.2 KB/op (JIT −10.4 %) and 203.4 → 47.1 (AOT −13.6 %). WSL 10,523 pass. The height function still runs O(n) per patch. |
| 5 | 73117ba0 | runtime-gc-loh-threshold | The five AOT apps import `apps/AppRuntime.props`: `RuntimeHostConfigurationOption System.GC.LOHThreshold = 524288` (baked into ILC's knob blob; `--runtimeopt:GCgen0MaxBudget` is silently ignored, so ILC runtimeopts can't be trusted key by key; a `DOTNET_GC*` env var still overrides). Real AOT windows, 3 runs a side: Meridian 89k-character body typing gen-2 GCs 103 → 2, GC pause −48 %, frame p95/p99 1.32/1.80 → 1.02/1.35 ms, CPU −25 %, private +5.8 %, slowest key +1.3 ms; Junction History private −11 % (LOH 34.4 → 12.9 MB); start-up unchanged. `AppRuntimeSettingsTests` linked into the five app test projects. NATIVE-AOT.md "GC settings for an app". Focus guard 0 over 111 launches. |
| 5 | e1ae91de | runtime-gc-gen0-budget (declined) | A `System.GC.Gen0MaxBudget` cap of 6/8/10/12 MB: memory −1…−8.5 % in Vesper/Aperture but Junction History private +11 % at 6 MB (its highlight worker allocates ~6 MB per key; live data promoted), frame p99 and GC pause up at every value. DECISIONS.md. |
| 5 | 06f55d84 | vk-sdr-video-lazy-barrier | The host owes the acquire barrier until Skia's first submit (`GetProcedureAddress` hands Skia a `vkQueueSubmit` trampoline found by queue; the barrier rides at the head of Skia's first batch, or its own submit at Present); `AcquireBarrier` type; every direct-path frame keeps its target. 8-bit video bytes per frame 1080p120 2,030 → 86 B (−96 %), 1080p24 2,056 → 112, UiTest ramp 2,331 → 35 (limit 2,500 → 100); wraps per frame 1 → 0; mpv's GL draw time flat (an eager-barrier control reads +20…+35 %); one `vkQueueSubmit` fewer per frame. Validation core+sync 0 messages (positive control 2 VUIDs ×10); ramp captures brighten. HDR.md. |
| 5 | c17a5401 | vk-drag-kept-target-wraps (8-bit) | On an 8-bit over-allocated swapchain a kept target is wrapped at the allocated size, canvas clipped to the window in device pixels, window size out of its key; F16 keeps window-sized targets (deferred after the survey's GPU errors). 80-step drag: wraps 80 → 12, bytes per step 2,200 → 515 (−76 %), step time flat; 5 mid-drag in-process captures identical (a 64 px clip error shows 184,512 channels). UiTest `--drag` asserts it. No `nvlddmkm` events before/after; 128 guarded launches, 0 foreground takes. |
| 5 | 658543c4 | junction-review-composer-typing | Both editor callbacks go through `DraftEdited` (one `RerenderView` signal write → one view-only build), which keeps the woven rows and remakes only the editor's row (`InvalidateRow`); Create MR description the same. Composer typing 1,367 → 209 KB/char (−85 %; AOT −84 %), time −36 % JIT / −28 % AOT; builds per char 2 → 1, chrome builds 3 → 0, rows made 230 → 1; Create MR −61 %. |
| 5 | 2ed72ad4 | meridian-history-rows | History on item rows `(Entry, Index)` with `SelectedIndex` (no per-row `IndexOf`), one kept label delegate, `FilteredHistory` memoized; the search box no longer calls `MarkDirty` itself. Down 355 → 109 KB/key (−69 %; 2,000 entries −73…−76 %), search 417 → 77 KB/char (−81 %), time −7…−21 %. The selected send is now announced as selected (was unselected). |
| 5 | e0c01a73 | vesper-mark-double-rebuild | Insert builds once (through the cursor move): 646 → 414 KB/key (−36 %), time −9 %. The other one-off doubles declined (DECISIONS.md). |
| 5 | 2ee24b23 | apps-junction-commit-tree-virtualize | The Commit file list is a VirtualList of item rows (header as row 0, `CommitRowHeights` from font line heights, scroll-into-view by summed heights, flattened rows kept per tree/expand state); the highlight landing uses `MarkViewDirty`. 382-row commit Down 2,002 → 142 KB/key (−93 %), time −27 % JIT / −31 % AOT, window elements 1,834 → 345. Off-screen rows leave the a11y tree (as the Files tab). Changes list declined (sticky headers). |
| 5 | 4a3bf397 | apps-junction-view-parts | History's include bar and footer handed back while their inputs are unchanged (`KeptPart`; every History child keyed); `FilteredCommits` returns the log itself with no query. History Down 82.2 → 47.8 KB/key (−42 %), reader −35 %; parts built per key 2 → 0. |
| 5 | 709e3fac | vesper-detail-resize-stale | Approved (not perf): the fit comparison runs in Detail view too, so a resize updates the path trail's truncation; a 4 px step that keeps the trail 2.2 → 9.4 KB. 39 scenes (all step 8 items) identical against a deterministic A/A; WSL passes. |
| 5 | 821fb625 | layout-virtuallist-selection-highlight (API) | Approved. **Public `RowHighlight` record struct and `VirtualListElement<T>.SelectionHighlight` (+ fluent `.SelectionHighlight(...)`)** (API addition; null = old behaviour): drawn by an internal `ScrollViewElement.RenderUnderContent` hook after clip/scroll and before rows, with the same `DrawRoundedRect` a Box uses; rows made with `selected = false`; `SelectedIndex` marks paint. Suite row `virtual/selection walk 1,000 item rows, the list draws the highlight`: rows per step 3 → 1, 25.4 → 16.5 KB/op (−35 %, AOT the same), time −2 %. 11 tests, pixels identical to self-drawn rows. ELEMENTS.md §15 (which rows can't adopt). |
| 5 | a2ee5163 | junction-tags-selection-highlight | Tags list draws the caret (`Neutral900`, `RadiusRow`); rows ignore `selected`. Tags Down 87.4 → 40.6 KB/key (−54 %), reader −54 %, time −6…−15 %; elements per key 45.5 → 1.5. 74 scenes identical (pixels, a11y, focus). History (affordance in the row's flow, selection-dependent hover tint — round 5 question 5) and Vesper's cursor (zebra, partner ring) declined, 803f4750. |
| 5 | 79e46ca2 | events-handler-lists-kept | A patch sheds app handlers in place and keeps the lists, dropping only types nothing listens for (mid-dispatch copy-on-write unchanged): patch 208–328 → 0 B; per key −2…−5 % (Vesper Detail −4.7 %). Under the bar alone; the base for fa73cd91. |
| 5 | fa73cd91 | events-handler-array | Re-opens P4's inline half with rebuild-churn evidence: one `EventHandlerEntry[]` per element (24 B entries: typed delegate, phase/flags, an `EventKind` with a static invoker per event type), the first two handlers in one 72 B array reused by patches, no wrapper closure. Per key JIT/AOT: Vesper Detail −14 %, Meridian URL −13 %, Meridian History −12 %, Junction summary −20 %; first handler 424 → 72 B, second 208/88 → 0. Retained: handled Box 1,005 → 654 B, TextInput 3,912 → 1,856 B, 10,000 rows of two handled boxes −30 %. Dispatch time flat or faster (depth 8 all listen 117 → 88 ns JIT). Suite: 10 rows −19…−35 % allocation, none more, 0 slower (TableView 10k sort +4 % AOT only, unexplained, DECISIONS.md). Order, exact-type match, copy-on-write, live pinning, passive handlers kept. P4 bitmask stays declined. |
| 5 | 70ca3e42 | apps-meridian-components | Title bar, rail, request tree and response pane are kept `Part`s reading `_partRevision` (`MarkDirty`/`Rerender` bump it); editor edits (URL, headers, params, body, assertions, extractions) go through `DocEdited` view-only unless the edit flips the unsaved dot; sub-tabs, URL box, History walk, filters, search and environment values view-only; the response pane's tabs, pretty/raw and find bar rebuild the pane alone (`ResponseDirty`). Headless KB/key (JIT = AOT within 1 KB): URL 237 → 72 (−70 %), with 2,000-line JSON 259 → 72 (−72 %), 200 requests 938 → 72 (−92 %, scaling gone); header/param/body −64…−70 %; History Down −35 %, search −51 %; environment value −33 %; find typing −12 % (window builds per char 1 → 0); patches per key 218 → 54; with a reader −58…−92 %. Time −1…−22 % (frames dominate a key). Suite 0 slower/0 faster ×2; 48 scenes identical (pixels, a11y tree, focus) JIT + AOT. 12 PartTests vs forced full rebuilds, 11/11 mutations caught. |
| 5 | 665a340e | apps-vesper-components | Title bar, rail, command line and per pane the tab strip, path trail (path + result-set pill), column header and footer are kept parts placed through `Part.Place()` from the app's build (a stale part rebuilds right there, so `OnAfterBuild` sees the current field and no part builds before its parent removes it). `MarkViewDirty` compares only what a view-only change can move (active pane, footer marks/filter/cut/decodes, command-line filter/notice/prompt); navigation uses `PaneDirty` (that pane's parts only). Row presses, marks, type-to-find, Tab, Brief scrolling, landings and dialog list walks view-only; sort-column hover rebuilds one header. Fix: a duplicated tab's view/sort set before its build. KB/key (AOT within 2 %): Detail 210 → 34 (−84 %), partner 218 → 44 (−80 %), Brief 199 → 37 (−81 %), Thumbnails 219 → 58 / 257 → 94, Insert/Space 362 → 190 (−47 %), Tab 207 → 105, folder in/out 554 → 273, type-to-find 365 → 209, sort hover 378 → 25 (−93 %), preview 329 → 73; with a reader −31…−80 %. AOT time −7…−21 % (folder I/O flat). Patches per Detail key 169 → 7, resolves 181 → 19. Suite 0/0 ×2; 93 scenes identical (pixels, layout, a11y, focus) JIT + AOT. 11 PartTests, 32/33 mutations caught (survivor a redundant `FlexShrink(0)`). |
| 5 | a1b13b12, 345ebc1c, 4beb3b2b, dd891e0c, e2ba40a0, 0e9b62e4, 89e20787 | a11y-layout-refresh-in-place | (a) nodes keep scroll-space boxes, `BoundingRect` computed up the parents (groundwork); (b) a coalesced layout refresh walks elements against the applied tree by the builder's rules and updates offscreen bits, scroll offsets and moved boxes in place, comparing item labels as a rebuild's diff would, falling back to a build on any id/count mismatch; (c) AT-SPI objects read box and offscreen state from their node; refreshes that keep failing in place build at once for a while (filtered-list row +36 % → flat); new suite row `a11y/filter a list below 1,000 rows`. KB/op JIT: item-row walk 110.7 → 24.5 (−78 %), one-argument walk 338.1 → 251.9 (−25 %; labels still compared, skipping declined in DECISIONS), beside details 500 ms 215.9 → 122.6 (−43 %), wheel UIA 261.4 → 3.3 (−99 %), edit 1 label UIA 35.3 → 0.9; trees per key 1.0/0.6 → 0; time −5.7…−8.5 %; AOT same bytes, −5…−9 %. Probe recording/UIA/AT-SPI: reader walk 98/99/400 → 8.2/8.5/8.9, wheel 43/43/172 → 0.2, Reel-style tick 79/80/310 → ~1.5 (1 tree/s → 0), label edit 174/174/691 → ~2. Junction History 500 ms 63.5 → 51.6 KB/key (−19 %). Audit over 7 suites: 960 in-place refreshes, 0 mismatches; 0 STALE in 2,768; seven event streams byte-identical. Suite 0/0 JIT + AOT. |
| 5 | 06df6ea6, d385bc89, 65a62779, f8ee170c, 65d83d8a, 45bd0c15 | a11y-virtual-items-and-selection | Approved (added events). A list served on demand (over 2,000 items) carries its item count and selected indices on its node and tells changes of them as its own (new public property-name constants `AccessibilityProperties.ItemCount`/`ItemSelection`, additive; `InternalsVisibleTo` for the Windows bridge); UIA raises IsSelected on the `UiaVirtualItem`s, AT-SPI serves the items on request (ChildCount 0 → 3,000, objects made only when asked) and sends `state-changed:selected`. 40 moves over 3,000 items: UIA 0 → 80 IsSelected, AT-SPI 0 → 80, the same items and order as the 1,500-item path; 0 trees per move; 4.0 → 4.7/5.0/5.4 KB per move (recording/UIA/AT-SPI; 1,500-item path 4.4/4.8/5.2). Suite rows `a11y/selection walk over 3,000 item rows {recording, UIA}` 24.4 → 24.7/24.8 KB/op; AOT 0/0; JIT one row flagged (+13 %, no a11y code) reads +0.9 % on 4 filtered pairs. Audit 1,085 in-place refreshes, 0 mismatches. Differences from the small-list path in DECISIONS (relabels not told, no `manages-descendants`, AT-SPI count change = cache-remove + children-changed + cache-add). 14/14 mutations caught; WSL Fedora 95 bridge + 175 Headless a11y pass. |
| 5 | 50d637b3 | sdl-hint-minimize-raise | `Minimize`/`Raise` run under `RefuseIfUnwanted()`: activations reaching the guard 2–3 → 0 with the hint; real apps unchanged. |

## Landed, round 6

Moved from the ledger at round 8's survey (2026-11-03).

| Round | Commit | Candidate | Before → after |
|---|---|---|---|
| 6 | 975840ff | text-line-strings-once | Lines and measures itemize ranges; `MeasureRange` (bit-equal to `MeasureString` of the range, which now calls it) replaces every measured substring (also `SegmentWidth`, `MinContentWidth`, `MeasureBidi`, styled/BiDi pieces); the ellipsized line is one `string.Concat`; `ApplyEllipsis(Func)` split into `TruncatedTail` + `WithLastLine`. KB/op JIT (AOT within 1 %): multi-font ellipsis 2,222.8 → 1,369.5 (−38 %), ellipsis 608.6 → 442.6 (−27 %), wrap 397.3 → 294.1 (−26 %), styled ellipsis −20 %, spans bold −18 %, bidi ellipsis −15 %, styled bidi −12 %, 600-span typing −13 %, 4 more −6…−7 %; 17 rows down, none up. Suite 0/0 JIT + AOT ×2 (one +5.8 % JIT row reads −0.2 % on rerun). 48,000-layout dump hash 7A18AF8DE8E05271 both builds, two 240,000-layout corpora match; a 0.01 % mutation changes 360 layouts. |
| 6 | e17b8db0 | richtext-insert-one-pass | `InsertInline` builds text with one `string.Concat` and spans with `RichSpans.Insert` (counting pass, exact builder, `MoveToImmutable`); same `Add` order; identity kept where the old code returned the block (undo coalescing compares by reference). 600-span typing 514.8 → 327.9 KB/key (−36 %, JIT = AOT), auto-height editor −10 %, other rich typing −4…−5 %. Suite 0/0 ×2 (one +6 % JIT row reads −2 % on rerun). 20,000 random inserts equal to the old slices; 300 extra spans 92,400 → 14,400 B. |
| 6 | 856192a6 | paint-blob-key-by-words-text | `ShapedRun.GlyphsFollowText` (internal; set by ShapeByWords unless `composeNow`; never letter-spaced or RTL; `ShapedRun` stays 56 B) — the run-blob map hashes (face, size, text) and equal flagged texts match without reading glyphs; a miss builds its blob from the words (`ComposeGlyphsInto`) through a context buffer made on first use (≤ 4,096 glyphs); `ComposeDigits` takes a span; `GlyphsDrawn`/`PrefixMeasurer` read `GlyphCount`. On top of step 1, KB/op (JIT = AOT within 1 %): scroll/jump 10.5 → 3.0 (−71 %), scroll wheels −41…−57 %, TextArea resize −34 %, richtext/wheel −27 %, text/wrap 294.1 → 221.4 (−25 %), long TextArea open −16 %, popover open −11 %, ellipsis −10 %; 39 rows down, none up; window/open −3.4 %. Time 0/0 JIT + AOT ×2 (text/wrap min −6.4 % JIT, −2.2 % AOT; hit-only frames within noise). Pixels: 151 rows × 7 frames A/A = A/B (512 MB glyph cache); goldens byte-identical. Not the round 3 side map nor the round 4 cached hash. |
| 6 | bf148c8c | dialog-scrim-button-role | Approved (user, reader-visible). `InferRole` makes no Button of a clickable box with a direct Dialog-role child (`HoldsDialog`); an explicit role still wins. Meridian's in-tree Options backdrop has no node (the card is its parent's child); `Dialog.Show`'s overlay-root scrim is an unnamed UIA Pane / AT-SPI panel with no Invoke; dialog role/name, click-outside, Escape and hit-testing unchanged. Probe per tick, recording/UIA/AT-SPI: dialog 283.5/283.9/1,081 → 1.2/1.4/400 KB, in-tree modal 259.9/260.3/1,058 → 1.0/1.1/1.3, trees 40 → 0, Name events 80 → 40; palette key Name events 2 → 1 (UIA 454.2 → 441.2). Four new suite rows 260 → 0.8–1.2 KB/op, min −18…−22 % JIT, −25…−29 % AOT; suite 0 slower, 4 faster. Audit 0 STALE in 2,749, 0 mismatches. WSL 22 projects pass. |
| 6 | 6620ae34 | sdl-custom-frame-maximized-dpi | Correctness: `MaximizedFrameInset(dpi)` = `GetSystemMetricsForDpi(SM_C?FRAME + SM_CXPADDEDBORDER, GetDpiForWindow)` for NCCALCSIZE, the maximized caption margin and the Alt+Space menu. `MaximizedFrameInsetTests` match `AdjustWindowRectExForDpi` at 96–192 DPI (4/5 fail on the old metrics); `WindowPlacementTests` checks a maximized Borderless client covers the work area on every monitor. Not reproduced on a window: only the 1440p @100 % monitor was attached (system DPI 96); maximize on both monitors, the DPI hop and Snap Layouts on a lower-DPI monitor still to check. Suite 0/0. |
| 6 | e229d93e | gl-thread-walk-after-first-frame | On Windows + NVIDIA (`GL_VENDOR`) after the first GL frame: start and join a no-op thread, mark paint-dirty, present once more; the walk starts after the next swap (a thread before the first frame, glFlush or glFinish don't set it off). AOT Meridian first send's slowest frame 62.6/61.1 → 5.7/3.6 ms (bridge on 61.5 → 2.4); time to first present unchanged (Meridian 226–236, Junction 222–228, Vesper 244–249 ms); the frame ~45 ms after the first waits out the walk (56–69 ms). **Regression:** Junction's first repository frame +115–117 ms instead of +94–97 (its own loading threads used to set the walk off at ~+0.5 s with no frame waiting) → follow-up 4c. `GLDriverThreadWalkTests` (VulkanProbe `--first-thread`: 0.2/0.1 ms after a pool burst; reverted 0.2/56.6). 0 guard events over ~100 windows; no `nvlddmkm` events. Suite 0/0. |
| 6 | f3bd9842 | gl-thread-walk-after-first-frame (4c) | The trigger waits 200 ms after the first frame, then for the window to rest (nothing to draw, no tween, no posted work, not minimized); one new loop deadline `IdleDeadline.DriverThreadWalk`, counted only while ahead. AOT, alternated ×2 vs e6cda69f: Junction first repository frame +153/+116 → +94/+96 ms (the regression gone); Meridian first send slowest frame 2.4–2.8 ms at ~1.07 s and ~0.34 s after start; time to first present flat; the walk now runs at +242–252 ms and no frame in any app waits for it; idle 0 loop passes from ~1.1 s to 15.8 s. 500 ms settle let a 0.34 s send meet the walk (60–64 ms). Still exposed: a request within ~0.3 s of showing, or an app that never rests. Suite 0/0. 0 guard events over 50 launches; 0 `nvlddmkm`/TDR events. |
| 6 | 47a710f0 | vesper-transfer-progress-rebuilds | `Repaint()` goes view-only with the transfer's percent/count in `CmdKey`; throttle on `Application.Time`. Backgrounded copy 209 → 28 KB a tick JIT (206 → 28 AOT, −86 %), 1.31 → 1.13 ms (−13…−14 %); dialog open 282 → 100 KB (−64 %); part builds per tick 11 → 0.04, footers (and free-space queries) 2 → 0. Suite rows `component/worker tick beside kept parts, every part built` vs `…, view only`: 193.0 vs 54.6 KB/op. |
| 6 | 3cffc70f | find-step-current-match-rows (Vesper) | The current match is index + line, out of the rows' shape; `InvalidateRow` on the old and new rows; FindBar on `MarkViewDirty` (reader and Vesper's diff view). Reader Enter 330 → 69 KB (−79 %), rows made 35.5 → 2.5, parts 2 → 0; time over 400 Enters −31 % JIT / −14 % AOT. ELEMENTS.md FindBar note. |
| 6 | 805f7ea4 | vesper-find-results-item-rows | Find results on item rows with `SelectedIndex` (no `IndexOf` per row): 401 hits 405 → 317 KB/key (−22 %), rows 18 → 2.3; with UIA 611 → 331; time −1…−3 % (the win grows with hits). The selected result is now told as selected. |
| 6 | d3ecc880 | vesper-free-label-per-build | Free space cached per folder and listing generation: queries per Insert/type-to-find key 1 → 0 (bytes and time flat locally, ~20 µs a query; the gain is on network shares); not stale after copy, move, delete or refresh. |
| 6 | 295f1f46 | app-modal-cards-dialog-role (Vesper) | Approved (user, question 5). Vesper's overlay cards are `Dialog` named by their title. With UIA, on top of the above: transfer tick 171 → 101 KB, trees 0.78 → 0; find walk 331 → 318, trees 0.10 → 0. |
| 6 | ab58e238 | dialog-focus-when-nothing-focusable | Approved (user, question 5). A dialog with nothing to focus is focusable (`TabIndex -1`) and takes the focus, not the scrim; recording, UIA and AT-SPI (in-process) tests. 10 scenes for the step: pixels and focus identical; a11y differs only as intended (two content-named Buttons → `Dialog "<title>"`, the selected find result told as selected). Suite 0/0 JIT + AOT. |
| 6 | 159c20aa | vesper-marks-in-row-shape | Mark, cut and measured size in a 24 B `PaneRowItem`. Insert 191.4 → 41.5 KB/key JIT (−78 %, min −20 %), AOT 189.1 → 40.5 (−79 %, −12 %); rows 30 → 2.5; Space −83 %; with a reader −79 %. Type-to-find flat (rows matched by index; +1 % with a reader). |
| 6 | 169652b7 | vesper-zebra-row-index | The zebra tint takes the index from the row's item: `IndexOfPath` per full rebuild 59 → ≤ 4; zebra + type-to-find 279.7 → 203.2 KB (−27 %). |
| 6 | 7aaa0ab7 | vesper-own-selection-revisit | Re-opens 803f4750 (DECISIONS.md): Detail lists draw the cursor with `.SelectionHighlight`; rows draw it while zebra is on or a drag hovers a folder in that pane. Detail Down 35.1 → 23.3 KB (−34 % JIT and AOT, min −12 %/−5 %), rows 2.3 → 0.3; F3 partner −26 %. Fix: the context-menu key's box from `CursorRowBox` (the old unscrolled layout box opened the menu below the window in a scrolled list). |
| 6 | 9ba9cf00 | composite-row-kept-cards (Thumbnails) | Rows keyed by place; unchanged tiles handed back into their own row's place. Down 88.3 → 42.9 KB (−51 %), tiles 11 → 3; Right −38 %; Insert 315.7 → 56.3 (−82 %). |
| 6 | c937dadb | vesper-find-result-label | Reader bug fix: results read as their row shows them ("f000.txt, 10 B", "deep.txt, in sub, 2 B"), not `Hit { … }`. Step 6 overall (AOT): Detail −34 %, Insert −81 %, Space −84 %, Thumbnails Down −52 %. 35 scenes × dark/light × zebra off/on identical (pixels, a11y, focus) but the intended find-result names; suite 0/0 ×2. |
| 6 | 0fcca390 | meridian-body-edit-in-place | The body stays one string when its block ends the file; a body keystroke splices it; other edits leave it packed and the reparse reads it without copying; `Chain.Analyze` → `Tokenize` no longer copies the body twice per build; the Assertions tab's stale-banner check compares in place (`SerializesTo`). 89k body typing 1,894 → 237 KB/key (−87 % JIT, −88 % AOT), min −11…−12 %, gen-0 per 240 keys 26 → 3; URL typing with an 89k body 1,129 → 64 (−94 %), assertion typing 1,492 → 76 (−95 %). 16 saved files byte-identical; an old-`SetBody` copy checks 15 documents through 22 edits. |
| 6 | 937bc37f | meridian-history-selection-offscreen | Bug fix: History's arrows scroll the selection into view. Bytes per key past the screen 51 → 76 KB (the on-screen cost); earlier History walk numbers were partly off-screen. |
| 6 | 780aabd5 | meridian-popover-builds | Popovers open/close view-only; a pick builds once (Promote + Flash folded). Method open + pick 636 → 217 KB (−66 %), builds 3 → 2, parts 8 → 0, min −18 % JIT / −10 % AOT; environment −41 %; operator −63 %. |
| 6 | 8a2fed97 | app-modal-cards-dialog-role (Meridian) | Approved (user, question 5). The environment prompt's card is `Dialog "New key"`: a text change with UIA 10.5 → 0.4 KB, trees 1 → 0. No other role-less modal card. Step 7a: 27 scenes identical but the intended History scroll and dialog; suite 0/0 ×2 JIT + AOT. |
| 6 | 921c4676 | span-transparent-keeps-text-colour | Pixel fix (pre-existing bug): a span with a transparent colour no longer recolours the text under it. Merged find tints had painted text in the editor colour where a match started with a token (an unstable sort decided ties) or ran into the next one. Non-overlapping span lists draw exactly as before; goldens byte-identical. |
| 6 | 11b5d962 | textarea-highlight-layer (API) | Approved (user, question 3b). **Public `TextHighlight(int Start, int Length, Color Background)` record struct (12 B; `TextSpan` is 40) and `TextAreaElement.Highlights` (`IReadOnlyList<TextHighlight>?`, fluent `.Highlights(list)`)**: same list by reference costs nothing, a new list marks paint only; each row merges spans and highlights per line by index (a highlight is a background-only span after the selection fill, under the text); nothing copied, 0 B a row, not exposed to readers. New suite rows: find typing 0.725 → 0.460 ms JIT (0.791 → 0.489 AOT), 333 → 54 KB; find Enter 0.657 → 0.391, 305 → 26 KB. ELEMENTS.md. |
| 6 | 5d03ef1e | meridian-find-typing | Spans stay one list across keys; matches go to `Highlights`, kept between builds by search key. 2,000-line response: typing 1,529 → 132 KB/key, min 3.01 → 2.25 ms JIT / 3.09 → 1.87 AOT; Enter 1,458 → 65; 19,000 lines: typing 14,009 → 730 KB, 11.6 → 3.0 ms JIT / 14.1 → 3.4 AOT, Enter 13,414 → 172; gen-2 per 240 keys 24–108 → 0; layouts per key 1 (the find bar), body line passes and shapes 0. |
| 6 | d1456ad6 | junction-files-find-highlights | The same in Junction Files; line starts computed once per file with the text (fixes a selection seed in a match-less file using the previous file's starts). 6,000-line C#: typing 7,089 → 145 KB/key (7.3 → 2.7 ms JIT, 8.4 → 2.9 AOT), Enter 7,023 → 80, repaint with find open 7,140 → 186. Step 7b pixels: suite 159 scenarios A/A = A/B; Meridian/Junction scenes differ only where text now keeps its token colour (921c4676). Suite: no row slower in both runs (TableView 10k sort +5–6 % AOT only, its known placement effect). |
| 6 | 147cba34, bafb74e5 | richtext-table-scroll-depth | User's case (300×10 rich text table, 1200×800): nothing grows with position at e6603691 — wheel 0.608/0.599/0.621 ms top/middle/bottom, cells drawn 261/270/260, 136 B per step; drawing, hit-testing and the a11y range already binary-search (since d098aced). One thing scaled: every frame drew all 301 row-edge grid lines; now only the visible stretch's (313 → 38 rectangles a frame at any depth, bottom wheel −3 %; scaling bar). Four top/bottom twin suite rows. 41 frames A/A = A/B; goldens identical; suite 0/0. |
| 6 | 82063a3b | richtext-table-real-window | Sample only (no src change): `samples/HultUI.Samples.RichTextTable` opens the editor with the 300×10 table, focused, HUD on continuous redraw (F12 cycles). Real-window probe (GL, idle-gated, never took the foreground, WM_CLOSE) flat top to bottom at d098aced AND at the tip, ~3,000 FPS (0.29–0.37 ms; HUD = Stopwatch within 1 %); Debug, the Fluent page's old hosting, and HUD-bounds + focused editor flat too. The user's 600 → 60 curve did not reproduce, so no bisect and no fix; their 1.7 ms at the top was already 5× the probe. Not copied: a focused foreground window, a real pointer (hover hit tests), a11y clients on a focused window, an uncommitted tree. The user ran the sample on both their computers on 2026-10-30: no slowdown on either, closed. |
| 6 | 9a9ed365, da3812eb | palette-virtual-rows | Approved (off-screen rows leave the tree). The palette's list is a VirtualList with `RowHeights`: only rows on screen are elements, keyed by command + index, the selection in the item; the "n more" line scrolls with the rows. An open overlay's list is told in the frame it changes (with a reader listening `PrepareOverlays` realizes its rows first) and a selected state in an overlay builds that overlay's part (over 200 rows 1 tree a change → 0 + 1 part). Suite KB/op JIT (AOT within 1.5 %): filter 2,000 361.2 → 115.8 (−68 %; suite row text is cold; warm over 120 keys 335.0 → 68.5, −80 %), typing UIA 469.5 → 144.7 (−69 %); best min −9…−14 %. Apps KB/step: Junction 300 branches typing 752.8 → 54.4 (−93 %), Down/Up 755.7 → 32.6; Meridian 200 requests 437.5 → 71.6 (−84 %), Down/Up 455.7 → 22.3; reader nodes added/removed 246.5 → 24.1 and 226.1 → 37.1, 0 window trees. Suite 0 slower JIT + AOT at ±10 %; one AOT row in Waiting (input-wheel-noscroll-aot-shift). Pixels: 110 of 116 steps identical, the other 6 an open palette after a window resize (step 9b); goldens identical. Reader: the "n more" line leaves the tree with off-screen rows; **rows now say selected or not** (question 7: kept, user 2026-10-31). 8 reverse edits caught; WSL a11y + palette 168 pass, 28 skipped. |
| 6 | 74ec8afa, 2a8829bd | composite-list-told-on-its-own | Bug fix. The tree build and the in-place refresh ask a scroll view to realize its rows as they reach it (`ScrollViewElement.RealizeForAccessibility`): a mount's rows are in that frame's tree; a change's or scroll's come with the layout refresh, in that frame or within 100 ms in a burst. Reader vs a fresh tree at rest, JIT + AOT, recording + UIA: Junction Commit opened 28 nodes missing → 0, Aperture Library +168 −168 → 0, Files keys +6 −6 → 0, Commit wheel +1 −1 → 0. Bridge off: all walks equal. Price: Aperture wheel 5.18 → 5.42 KB a notch, 8 → 9 trees in 120; composite grid still 20 per 120. `a11y/` + `virtual/` rows nothing slower. Audit 0 STALE in 2,804, 0 walk mismatches, fallbacks 75 → 85 (mostly the new tests). Pixels 161 frames × 3 views A/A 0, A/B 0. 2a8829bd repairs `TheOlderEntryPointsStillReachThePanels`, broken by da3812eb. |
| 6 | 7e7c67cc | overlay-layout-on-window-resize | Bug fix. `OnWindowResized` marks each open overlay for layout (the modal resize path goes through it too); an overlay placed at a point is kept on screen from where it was asked to be, so it goes back when the window grows. On the resize frame: Dialog scrim 800×600 → 1000×700, palette card at 320 tall 440 → 230 px; dialog, palette and menu pixels equal a fresh open at that size. `layout/resize` flat (JIT 1.675 → 1.677, AOT 2.569 → 2.586 ms), bytes equal, other resize rows within 3 %. Full suite for the step: 163 rows, bytes equal, largest rise +3.8 % in code not touched. Windows and Fedora tests green; 21 reverse-edit failures across both fixes. |
| 6 | 7d1da512 | suite row (step 10) | `a11y/type in a rich text editor inside a VirtualList row, bridge on`. With change a5a63066: JIT 0.301 → 0.256 ms, 83.4 → 2.4 KB, trees 1 → 0; AOT 0.294 → 0.245, 83.1 → 2.4. |
| 6 | ff460715 | junction-changes-composer | The composer is a part with its own signal, placed by the view's build. KB/char none / UIA: 1 file 76.8 → 13.6 / 77.4 → 14.1, 200 files 1,320 → 13.6 / 14.1 (−99 %, min −23 / −21 % JIT, −27 / −28 % AOT); window builds 1 → 0. |
| 6 | a5a63066 | junction-review-composer-row-kept | Typing keeps the row and builds nothing: new `RichTextToolbar.IsStale` (a build only when a button would change) and `Window` asks for no tree for an element in a row of an item-publishing list (it has no node; trees stayed at 1 without it). Typing JIT 150.4 → 2.0 / 206.7 → 2.0 KB (min −16 / −20 %), AOT 148.9 → 2.1 / 204.8 → 2.1 (−20 / −20 %); caret 148.9 → 0.4 / 204.8 → 0.4; rows and trees a key 1 → 0. Focus, caret and undo survive; the editor's height is fixed. Reader gap found: question 8. |
| 6 | 89bde772 | junction-branches-selection-highlight | The list draws the pick's tint on a picked caret row and the caret's on any other; `Tinted` in the item covers a pick away from the caret. KB/key 92.8 → 46.5 / 93.5 → 47.0 (−50 %), min −2 / −6 % JIT, −5 / −7 % AOT; rows a key 2.13 → 0.27. |
| 6 | 3efbc7bc | junction-diff-find-shape | The current match is out of the rows' shape, `InvalidateRow` on the old and new rows, FindBar on `MarkViewDirty`. Enter 467.8 → 107.5 / 468.8 → 108.4 KB (−77 %), min −5 / −7 % JIT, −8 / −9 % AOT; rows 36 → 3. Step 10a: 96 scenes × 2 themes identical (pixels, a11y, focus; A/A identical); full suite 0 slower, 1 faster JIT + AOT; Junction.Tests 1,006 pass; 24 reverse edits caught; WSL not run (→ 10b). |
| 6 | e4f295cb | junction-history-list-drawn-selection (API) | Pixels approved. **Public additions `VirtualListElement.HoverHighlight` (`.HoverHighlight(fill, radius)`) and `SelectionOverlay` (`.SelectionOverlay(e)`)**, off by default, next to `SelectionHighlight`: the list draws the hover tint under the pointer's row unless selected, and holds one element over the selected row's end, in a box the pointer goes through; a move repositions it and lays nothing out. History's rows are made unselected with no hover; the affordance is a kept part. KB/key JIT (AOT within 1 KB), none / UIA: Down/Up 39.3 → 16.1 / 39.9 → 16.5 (−59 %), cycles −3…−5 %; Ctrl+arrows −59…−60 %, 1.014 → 0.966 ms; rows a key 2.07 → 0.07. 184 scenes: a11y and focus identical; pixels only on the caret's row (a subject runs to the words and fades over 24 px) and one hover change (a row the caret passes while the pointer stays keeps its tint; before it lost it). |
| 6 | 12408791 | app-modal-cards-dialog-role (Junction) | Approved (question 5). 12 cards in the 9 backdrops are `Dialog`s named by their title (the merge-request panel for its page). A character in a card's field over 1,000 rows with UIA 461.6 → 335.5 KB/key (−27 %), trees 1.33 → 0.05, min −6…−7 %; bridge off equal. Pixels and focus identical; 34 Buttons named after a card's text become 17 Dialogs named by a title. |
| 6 | 5c2a4881 | popover-menu-role | Approved (question 6). **New `AccessibilityRole.Menu`** (appended; UIA Menu, AT-SPI menu 33). A clickable box with a Menu child is no Button (`HoldsDialog` is now `HoldsPopup`); an entry directly in a Menu is selected under the pointer, patched into the applied tree (`A11yPatchKind.Selected`, 0 trees a move); a MenuItem without a menu of its own gets Invoke on UIA, every MenuItem the click action on AT-SPI. Not in `Popover`: neither app uses it, and its keyboard and press rules differ. Junction 16 Buttons → 4 Menus + 8 items, Meridian 48 → 6 + 36. Bytes flat. Pixels and focus identical over 194 scenes. |
| 6 | 3ef6806b, 1d3884dc | junction-issue-list-esc | Bug fix: Esc closes the composer's issue list (-1 is no caret, not the end of the text); one scene differs, the bug's own. 1d3884dc: an AT-SPI test for a menu entry's selection, written by the orchestrator after the step's agent was stopped; reverse edit caught. Step 10b's full suite: 164 rows, JIT and AOT 0 slower, 0 faster, no row moved 2 % in bytes; three AOT `paint/tiles` rows read +5…+7 % once and +0.3…+1.7 % on 3 alternated pairs alone. WSL 22 projects pass. |
| 6 | 0b132d27, fe99b5c2 | virtuallist-sticky-rows (API) | Approved (question 3a). **Public `.StickyRows(Func<T,int,bool>)`**: the list realizes and holds the last sticky row at or above the first visible one until the next pushes it off; paint, hit test, a11y and highlights follow it. Pixel test against a scroll view of `Sticky()` headers at 11 offsets, push-off and fractional included: identical. Suite rows with twins: sticky vs none AOT wheel 0.198 vs 0.189 ms, 20.3 vs 19.9 KB; walk 0.203 vs 0.195 ms, 12.3 vs 11.8 KB; twins flat. |
| 6 | 63f05003, 1b0da91e, 833b345b | junction-changes-virtual | Changes is a composite VirtualList of tagged rows with `RowHeights` and `StickyRows`; selection and folder moves use `RerenderView`; headers keyed so a new count keeps button focus. KB/key AOT (JIT within 1 %), 300 files: Down 3,078 → 317 (−90 %), median 4.80 → 3.60 ms (−25 %); with UIA 3,398 → 369 (−89 %), 5.39 → 3.84 (−29 %); 60 files 978 → 295 (−70 %); Stage 3,308 → 920 KB, min −30 %; reload landing 10.3 → 2.0 MB; elements 3,160 → 571; chrome builds a key 3 → 0. **Wheel at 300 files costs more, the virtualizing trade:** bytes 0.1 → 35 KB (UIA 27 → 55), time +1…+5 %, with UIA a tree every third notch (→ 11b). Suite 168 rows 0/0 JIT + AOT. 386 scenes × 2 themes: 376 identical, 10 Tab scenes have two fewer Tab stops before the composer. Reader: off-screen rows leave the tree (50,078 off-screen nodes gone, none added); Tab no longer reaches off-screen buttons (question 9: kept, user 2026-11-01). Core 5,022, Headless 1,243, Junction 1,041, Fedora a11y 98 pass; 47 reverse edits caught. |
| 6 | 9d8de713, 5dc89b03, 1e451ef4, 7cc8af7e, 2c9336de, 14e7fe7e | junction-review-composer-reader | Approved (question 8). **The row that holds the focus opens:** internal, no API; its elements hang under its item's node while it holds the focus, at most one row, every other row stays its item. `RowsAreComposite` measured and declined (DECISIONS: on-screen rows only, each a button; caret key 134.6 KB and 0.34 trees vs 120.4 and 0; wheel 25.2 KB and 0.33 trees vs 13.2 and 0). Reader: editor with role and name, focus, text and caret readable, text-changed told per key, 0 trees; replies the same. Any focusable in an item row of any list is now told (before, silence), one tree per Tab in the review's selectable diff text. Bridge off: every walk same bytes, time within 2 %, 2 KB a key. UIA JIT / AOT: key 2.0 → 2.7 / 2.1 → 2.7 KB, time +3–4 %; caret 0.4 → 1.0 KB; diff walk and wheel flat; open and close 950 → 1,011 KB a step, 0.5 → 1 trees, slowest step's med +24–39 % (closing builds at once). 5dc89b03: a keystroke in text made on request builds no tree: `a11y/type in rich text beside 300 rows` 86.1 → 8.3 KB, −16…−26 %. Fix on the way: item boxes in mixed-height lists are where rows are drawn (205 offscreen flags corrected). 22 of 23 mutants caught; 0 STALE in 2,920 audits; 392 scenes pixels and focus identical; suite 0 slower, 2 faster JIT + AOT; Fedora passes. Check: Changes' wheel trees are 20 per 120 notches at a notch a frame, like the grid; the 7cc8af7e test pins a held header's focus. |
| 6 | bc60861d | apps-junction-highlight-prefetch | `TokenizeDiff` (internal, HultUI.Syntax, question 10) stops each side at its last shown line, walks unshown lines for state only, and walks the lines both versions start with once. One worker, one waiting slot; a newer selection cancels; a prefetch never takes the worker from the diff on screen; 120 ms rest for the log's prefetch. KB a key all threads, JIT / AOT: History 60 ms 9,794 → 1,636 / 9,839 → 1,637 (−83 %), 500 ms −61 %; Commit files 100 ms 3,853 → 641 (−83 %), 500 ms −21 %; generated repo 17,580 → 3,564 (−80 %). Workers 673 → 47 Mc; GC pause 0.55 → 0.11 ms; GCs per 100 keys 19/4/0 → 7/4/0.8. UI thread up to +4 KB, cycles within 3 %. Colour lands earlier on Tab (336 → 150 ms) and a file key at rest (max 1,212 → 202), later on a held walk's last key (p90 +30–60 ms). Spans byte-identical over 2,081 files, 15 languages, 934,306 spans. |
| 6 | 828b5a0a | junction-commit-diff-flatten | A diff's rows are made as they're asked for; row models hold no colours, so a landing flattens nothing; find, copy, wrap and review make their rows when needed. Commit file key on the UI thread (10884231): 33–100 ms 551–555 → 214–218 KB (−61 %, UIA −56 %), 500 ms 1,248 → 236 (−81 %, UIA −76 %); 8,000-line files 3,240 → 569 (−83 %, UIA −71 %), UI min −31 / −39 %; row records a key 10–35. Step 12: 421 scenes identical (pixels, a11y, focus); suite 171 rows 0/0 JIT + AOT (AOT baseline = step 11b's publish, same source, the baseline tree's publish failed); Junction 1,075, Syntax 78, Meridian 465 on the final code, Vesper 876 and Headless 1,266 before a last Junction-only edit; 28 reverse edits caught. |
| 6 | c16219a9 | suite row (image grid) | `virtual/image grid walk Right` and `Down, 600 cards`, with twins `…, cards handed back` from ec326ebc: Right 48 → 22 KB, Down 114 → 52 KB. |
| 6 | 372de8b6 | aperture-resize-rebuild | A resize builds only when a build would read something new off the window; size reads sit behind one noting method. 4 px step 71.5 → 2.3 KB (−97 %), builds 1 → 0, UIA 71.9 → 2.6; Home 130.0 → 2.3; item page 77.3 → 14.1; time −1…−3 % (raster dominates headless). `WindowFitTests` walks 16 views against a forced build. |
| 6 | ec326ebc | composite-row-kept-cards (Aperture) | A grid row made again keeps the cards that didn't change. Right 115.0 → 87.3 KB (−24 %; UIA −32 %, trees 0.34 → 0), Down 181.9 → 114.1 (−37 %), across a column count 341.5 → 118.9 (−65 %). Fix on the way: after a sort, Right focused a card out of the tree and the next key was lost. A card Tab reached now keeps the keyboard. |
| 6 | eb269c23, 304d677f, 18e548d7, 39198be3, 52ae73c3 | public-part-in-core (API) | Approved (question 3c). **Public `Part(group, build, own, afterBuild)`, `Place(stale)`, `PartGroup.Invalidate()`** in Core (ELEMENTS.md §27). Aperture's title bar and rail on it: Right 87.3 → 49.2 KB (−44 %), Down 114.1 → 75.9 (−33 %), across a column count 118.9 → 80.8 (−32 %), no part built on any. Whole step: Right −57 %, Down −58 %, resize −97 %, across a column count −76 %. Vesper's, Meridian's and Junction's chrome and composer moved onto it with no behaviour change (scenes 35 / 27 / 421); Junction's `KeptPart` stays (a handed-back element the list patches). Suite 173 rows 0/0 JIT + AOT. Core 5,032, Headless 1,266, Aperture 329, Vesper 876, Meridian 465; Junction 1,072 of 1,075 then 31 rerun after the fix: the whole project goes in the full-suite step. Scene limits: Aperture and Meridian have one theme; the A/A control ran for Aperture only. |
| 6 | 1ec00667, 97df2191 | text-lazy-line-runs | A line on the plain or styled path keeps width, metrics and range and makes its runs on the first `TextLine.Runs` read; `TextLine` stays 56 B (one field: runs, a shared `LineSource`, or the line a copy shares with); widths from `MeasureRuns`, bit-equal to shaping; an ellipsized line measured from stack characters; caches charge a line as if its runs were made; `DrawParagraph` tests the clip first. Declined (DECISIONS): BiDi lines, and a styled paragraph's first layout with over 32 spans (600-span typing 2.33 → 2.59 ms lazy). KB/op JIT (AOT within 1 KB): text/wrap 221 → 67 (−70 %), multi-font ellipsis 1,337 → 414 (−69 %), ellipsis −57 %, styled wrap −48 %, shrink 300 overfull rows −38 %, spans bold −35 %, styled ellipsis −34 %, richtext/resize −22 %, richtext/open 4,331 → 3,480 (−20 %); mins multi-font −5/−7 %, richtext/open −6 % AOT. Retained 5,000-block document open 10.51 → 8.12 MB (−23 %), closed 4.03 → 3.43. **Moved to first draw:** wheel rows allocate more (richtext/wheel 6.3 → 8.0 KB, table 0.1 → 1.1); sessions drawing every line: time −3…+2.6 %, bytes −51…+0.9 %. Suite AOT 0/0; JIT two a11y rows +12–13 % read −1.4/−0.3 % on 3 pairs; a11y/click checkbox UIA min +5 % on a two-moded baseline, median flat. 48,000-layout hash unchanged both paths, 240,000-layout corpora match, mutations change 1,427–8,243 layouts; 175 rows × 7 frames identical; goldens identical. Text 281, Skia 337, Headless 1,266, Core 5,032, Markdown 62, Meridian 465, Vesper 876, Junction 1,075, Fedora pass; 21 reverse edits; app walks same bytes. |
| 6 | e7ba92ff, c02447bd, 01e1679a, 944d3566 | a11y-atspi-snapshot-per-diff + apps-scenario-atspi-rows | 15 AT-SPI suite rows (`AtSpiRig`: the bridge in process, signals counted; `InternalsVisibleTo` for PerfSuite). The bridge keeps its objects by element in a concurrent map; each apply walks the tree once, refreshing what changed, making objects only for new nodes, keeping a parent's child list while its children's ids are unchanged; a gone node's object answers UnknownObject and drops its node; each property written whole, arrays replaced, never written over. No API change. KB a step (JIT = AOT): dialog tick 493.8 → 1.1, palette key 967 → 139, filtered list 1,154 → 289, added row 1,085 → 289, kept-tab switch 595 → 441, 1,000 rows made 7,825 → 7,310; apply alone dialog 796.8 → 0.2. Time: `--compare` 0/0 of 190 rows JIT ×2 and AOT; large-tree mins palette −6…−8 %, filter −9…−12 %, added row −5…−8 %; **kept-tab switch +2.5–2.8 % AOT in three sets** (kept on balance; Waiting atspi-kept-tab-retire). Signals: 588,974 suite lines byte-identical; 1,300 test labels identical, 993 of 1,054 app labels (the 61 vary between runs of one build); live pyatspi 39/39. Object audit: the same 34 pre-existing mismatches. Staleness audit 0 STALE in 3,113, 0 walk mismatches over 2,014. Retained over 800 cycles: palette flat (was +8.1 KB); dialog +470 B a cycle in both builds, not the bridge. Bridge 103 Windows and Fedora, Headless a11y 213 Fedora; 5 reverse edits. |

## Landed, round 7

Moved from the ledger at round 9's survey (2026-11-08).

| Round | Commit | Candidate | Before → after |
|---|---|---|---|
| 7 | 1368049e | a11y-bridge-map-one-lock | The objection to c02447bd. `_objects` (AT-SPI) and `_wrappers` (UIA) made with `concurrencyLevel: 1, capacity: 31` (one writer, the UI thread; reads lock-free); `_nativeByElement` (two writers) and `AtSpiServedItems._made` (bus thread) unchanged. Kept-tab switch with AT-SPI, best min of 3 alternated pairs: AOT 0.630 → 0.605 ms (−4.0 %; a11y phase 0.280 → 0.246), JIT 0.508 → 0.475 (−6.4 %): round 6's +2.5–2.8 % won back; AT-SPI add a row and filter −3…−5 %; UIA rows within ±3.5 %. Tests read the lock array: 1 (1,792 under the reverse edit). |
| 7 | 5651839d | shortcut-matches-no-enumerator | Index loops in `Shortcut.Matches` and `RichTextToolbar.StateOf`; `RichDocument.TableAt` answers non-table blocks before boxing its `ImmutableArray` into `RichTable.At` (264 B per `IsStale` with the default bar). AOT KB/key: Vesper Detail 26.4 → 21.2 (−20 %), Brief 34.0 → 28.7 (−16 %), Thumbnails −13 %, partner −13 %, Insert −11 %; Junction review typing 4.1 → 3.7 (−10 %), History −0.6 KB; CPU per key within noise. Allocation tests fail under reverse edits (240 / 32 / 264 B a call) on the JIT test build with TieredPGO off. |
| 7 | 063e24bf | a11y-overlay-owner-slot-leak | Leak closed: `RemoveOverlayAt` calls `AccessibleOwnerSlots.ReleaseTree(content)` under one lock. Not an unmount: `Show` never mounts, so unmounting would stop the component hosts of content shown again. 2,000 menu cycles with AT-SPI: slots 2,000 → 0, heap +46…+198 B a cycle → 0 (flat at 6,719 KB); recording bridge 2,000 → 0; popover, dialog and no bridge 0. Step 1: event streams before/after with ids masked equal (15,978 / 1,334 / 5,146 lines); suite `--compare` 0 slower, 0 faster JIT + AOT ×2 (AOT TableView 10k sort +4.7–6.5 %: placement, JIT flat, no step code in the row); captures 0947205a; Core 5,033, Headless 1,269, Linux bridge 104 (Windows and Fedora), Fedora Headless a11y 260, Vesper 876 pass. |
| 7 | 2512117d | text-find-lazy-line-hits | A find lists a line's hits when a row first asks: a binary search into the sorted hits, kept until the next rerun (`HitsOn` keeps its type). KB/key JIT / AOT: text/find typing 54.0 → 24.9 / 53.4 → 24.2 (−54 %); Meridian response find 132.1 → 60.4 / 131.2 → 59.6 (−54 %); Junction diff find typing 853.9 → 416.7 / 849.7 → 412.5 (−51 %, min −4.7 % JIT); Vesper reader find typing 646.8 → 297.7 / 641.2 → 292.1 (−54 %). Find Enter flat at 25.5; wheels with find open and Junction find Enter within 0.1 KB and 2 % time. |
| 7 | 159cce89 | textarea-touched-rows-sized | A replaced text's touched rows sized once, to a lower bound that can't overshoot (one row per hard line touched; an edit inside a big text allocates under 1 KB). text/open highlighted JSON 268.4 → 86.3 KB (−68 %, JIT and AOT), min −3 %; Meridian resending a 19,000-line JSON 1,792.7 → 1,139.5 KB a send JIT, 1,823.0 → 1,169.8 AOT (−36 %). |
| 7 | 82d872c0 | text-exact-line-arrays | Each layout keeps an exact `TextLine[]` filled from a kept scratch list taken while filling (nested calls get their own); a truncated layout replaces its last line, no second layout (styled, BiDi and `EllipsizeMeasuredLine`). KB/op JIT (AOT within 1 KB): multi-font ellipsis 413.7 → 257.7 (−38 %), styled ellipsis 636.6 → 481.0 (−24 %), bidi and styled bidi ellipsis −9 %, wrap −9 %, styled wrap −7 %, richtext/open 3,483 → 3,263 (−6 %), resize −6 %; no row up; richtext/open JIT min +0.8…+5.4 % over three sets, medians −1.0…+2.2 %, AOT +0.9 % (noise). Retained 5,000-block document 8.12 → 7.93 MB open, 3.43 → 3.38 closed. Step 2: 48,000-layout hash 7A18AF8DE8E05271 and both 240,000-layout corpora F09E9038726E4BD6 on both builds, 0 differ; mutations change 83–41,034 layouts on every path. Suite 0/0 JIT + AOT (captures 10ab67c9). Text 293 (Windows and Fedora), Skia 337, Core 5,037, Headless 1,269, Meridian 465, Vesper 876, Junction 1,075 pass. |
| 7 | 8cb108ae | paint-text-baseline-whole-device-pixel | A blob whose glyphs all sit on the baseline is drawn with its baseline on the whole device pixel its glyphs land on anyway, when the matrix has no skew or perspective and the text is under 128 device px; the matrix read once per push/pop that moves it; the on-baseline flag in the sign bit of the kept blob's glyph count (a separate bool made map entries +8 B: scroll/jump 3.0 → 3.7 KB). Mechanism confirmed in Skia m119 (`TextBlob::Key::Make` keys a direct-mask blob by the fractional part of its mapped origin; `findBlobIndex` scans linearly; direct mask below 162 device px). Real window 1200×800 at 1.5×, AOT, idle-gated, ABBA, table render ms after a 200-notch walk, 0/25/50/75/100 %: GL 0.156/0.251/0.256/0.257/0.271 → 0.142/0.147/0.154/0.162/0.149, Vulkan 0.151/0.240/0.255/0.270/0.287 → 0.158/0.162/0.166/0.167/0.172; frame at 75 % GL 0.437 → 0.338, Vulkan 0.522 → 0.396; JSON TextArea render no longer grows over 200 notches (GL 0.047 → 0.055 before, flat ~0.048 after). Pixels: in-process GPU readback GL and Vulkan at 1.0×/1.5×, 38 states, A/A 0 of 152, A/B 0 of 152; Vulkan PPMs byte-identical; raster identical at 1/1.25/1.5/2×; goldens pass. Suite 0/0 JIT + AOT, bytes unchanged (captures 36b2afa4). 50 guarded launches, 0 foreground takes, no `nvlddmkm`/TDR; the F16 PPM encode at 1.5× held a frame over 1 s twice (the diagnostic capture; the watchdog stopped those runs). Skia 357 (Windows and Fedora), Core 5,037, Headless 1,269 / Fedora 1,146 pass; `BaselineOnPixelTests` caught three reverse edits. DECISIONS.md (Rendering). |
| 7 | 6ecf0b43, ff32baba | virtuallist-item-rows-follow-their-item | Suite rows (filter at the top of a 1,000-commit item-row list; insert above while scrolled 200 rows down; twins whose items carry their place). `KeepUnchangedRows` sends a row whose index now holds another item to `_moving`; `RealizeRow` hands it to the index where an equal item stands in the same selected state, before the template runs. Moved rows keep their mount (focus stays) and take their new place's height and sticky state; still made again: a hovered or pressed row (unless it holds the focus), rows moved in a build that called `InvalidateRow`, `InvalidateRows`, a theme change. The patch sets `SelectedIndex` without dropping rows by old index; `RealizeForAccessibility` realizes a moved focused row. No API change. Filter 19 → 3 rows, 76.6 → 14.8 KB, min −6 % JIT / −9 % AOT; insert 20 → 1 rows, 80.5 → 7.1 KB, −7 % / −12 %; twins flat. Junction's Files, Commit and Tags lists get moves on their own. ELEMENTS.md "Rows follow their item", REACTIVITY.md "Keep the index out of a list's item". |
| 7 | afd9bdff, 74be529f | vesper-rows-follow-their-item | `PaneRowItem` carries `Odd` (zebra parity, only while zebra is on), not the index; with a filter on, `Rows()` keeps the filtered list per listing, side and filter text. Vesper type-to-find, 400 files, AOT: Detail 195.7 → 88.5 KB a key (−55 %; JIT 197.8 → 89.6, median −19 %), min/median 1.163/1.357 → 1.077/1.225 ms, rows made 26.5 → 9.3, elements added/removed 133.7 → 45.3; with UIA 334.9 → 227.7; Brief 195.0 → 180.6 (memo only). Down and Insert flat. Step 4: suite 0 slower JIT + AOT, 1 faster AOT (captures 4d951128); event streams UIA and AT-SPI identical, recording identical but the intended composite-row case (54 removed + 54 added → 48 bounds changes); audit 0 STALE in 3,123, fallbacks 128; 43 Vesper scenes pixels, a11y and focus identical. Core 5,037, Headless 1,277, Vesper 876, Meridian 465, Aperture 329, Linux bridge 104, Junction 1,075, Fedora Headless a11y + VirtualList 285 pass; 6 reverse edits caught. |
| 7 | 5a295dbf, 42e1e963 | layout-virtuallist-row-margins | Suite rows `overlay/command palette Down 2,000` (+ UIA, AT-SPI) and twins `a11y/selection walk 1,000 composite item rows, UIA` (rows draw / the list draws). VirtualList lays a row's margins out inside its place; the palette's rows carry the list padding as margins, no wrapping box per row (folds palette-per-row-box). KB per step JIT = AOT: suite palette Down 21.7 → 19.0, filter 2,000 115.9 → 103.8 (−10 %), Junction palette Down 32.0 → 29.8, type+erase 97.2 → 88.0, Meridian Down 21.5 → 19.6, type+erase 94.9 → 81.6 (−14 %). ELEMENTS.md (VirtualList, `RowHeights`). |
| 7 | 487d3197, d0a9bb3a | layout-palette-drawn-selection | The palette's list draws the choice and the hover tint, rows made unselected; composite rows that set `AccessibleSelected` are told by the list whether they are selected (same IsSelected changes as before); Down sets the mounted list's `SelectedIndex` through its ref and scrolls the row into view instead of building the card. No API change. With (a), KB per step JIT / AOT: suite palette Down 21.7 → 3.9 / 3.9 (−82 %), filter 2,000 −14 %, typing UIA/AT-SPI −12 %, Down UIA/AT-SPI −58 / −57 %; Junction palette Down 32.0 → 3.7 / 3.8 (−88 %; elements 32.2 → 3.9), type+erase −13 %; Meridian Down 21.5 → 0.8 (−96 %), type+erase −19 %. Min times −3…+1 %. Step 5: suite 0 slower JIT + AOT, 1 faster AOT (captures be5873cc); 105 palette scenes (framework light/dark, Junction dark/light, Meridian, Vesper dark/light) A/A identical and A/B 0 px inside the card; reader trees and recording diffs key by key identical; audit 0 STALE. Core 5,037, Headless 1,285, Junction 1,075, Meridian 465, Vesper 876, Linux bridge 104 pass; Fedora Headless a11y/palette/VirtualList 316, bridge 104. |
| 7 | b0fb930f, 10333430 | findbar-step-builds-nothing (API) | Suite twin rows: a find step beside a 3,000-row list, the bar in the view / with `Moved`. **Public additive `FindBar.Moved` (`Action?`)**: when set, a step that moves only the current match (Enter, Shift+Enter, F3, n, p, arrows) runs `Moved` instead of `onChanged`; the bar writes the count into the label on screen (found by automation id, as `FindBarElement` finds its parts) and runs `Service`, so the reveal still happens; without a bar on screen or without `Moved`, the old path. Junction diff and Vesper reader/comparison `InvalidateRow` the two rows the match moved between; Junction Files and Meridian response hand the TextArea a new `Highlights` list. KB per Enter, AOT (JIT within 2 KB): Junction diff 88.0 → 31.5 (−64 %), Meridian response 60.2 → 12.6 (−79 %), Vesper reader 69.1 → 21.1 (−69 %); builds per Enter 1 → 0; median CPU −2…−5 %; typing unchanged. Suite row 170.4 → 8.1 KB (−95 %), min 0.623 → 0.604 ms JIT, 0.658 → 0.609 AOT; suite 0/0 JIT + AOT (captures 118d1aaf). Declined (DECISIONS.md): the bar as its own `Part` (48.8 / 28.6 / 38.4 KB an Enter; the bar's build alone 16 KB), the count as its own `Part` (typing +0.3–0.4 KB), a `Ref` on the count (typing +0.1 KB). 189 find scenes (Junction diff and Files dark/light, Vesper reader and comparison dark/light, Meridian response) A/A and A/B identical: pixels, bridge tree, told changes, focus. Core 5,037, Headless 1,295, Meridian 465, Vesper 876, Junction 1,075, Fedora Headless 1,172 pass; 4 reverse edits. ELEMENTS.md §19. |
| 7 | d7e55bfb, 84e8bbde, f1caba6c, 6c32a04a | a11y-structural-refresh-in-place | Suite rows: image grid Down at 100 ms a key (recording, UIA, AT-SPI) and a composite walk (recording, AT-SPI), with trees per key. The in-place walk takes children added, gone or moved: pairs them as the differ does (by position, then id), builds only the new subtrees and hands the bridge a full diff in the same order; a removed node's parent is a stand-in holding the old children (AT-SPI keeps the old index); `ReplaceChildren` swaps the array in one write; items added at or removed from a list's end and the open row handled. Children-dirty frames use it too. Internal test switch `Window.AccessibilityBuildsEveryRefresh`; no API change. Suite (JIT = AOT within 0.3 KB): grid Down 144.6 → 127.5 KB (−12 %), UIA −11 %, AT-SPI −10 %, trees 1.0 → 0 a key; filter below 1,000 rows 284 → 12.7 (−96 %; AT-SPI −94 %), min −6…−8 %; add a row, AT-SPI −81 %; `--compare` 0/0 (captures f9a695a3). Probes JIT, KB a key: Junction Changes Down UIA 155.6 → 116.6 (−25 %), trees 62 → 0 over 40 keys; wheel at 120 ms 51.3 → 25.9 (−50 %), 60 → 0; a notch a frame 21.5 → 17.7, 18 → 0; Aperture Down 286.1 → 260.4 (−9 %), 38 → 0; bridge off, nodes added/removed and AT-SPI signal counts identical. Audit over 7 suites: 0 STALE in 3,127; 5,450 in-place walks (3,356 structural), 0 WALK-VALUE, 0 WALK-EVENT; fallbacks 135 → 120. Event streams: Linux signals (5,146) and UIA raises (460) identical, Headless diffs by test identical. Core, Headless, both bridges, Aperture, Vesper, Meridian, Junction 1,075 pass; Fedora Headless 1,190, bridge 104; live pyatspi not run (harness gone). ACCESSIBILITY-PLAN.md. |
| 7 | 1e914972 | junction-history-prefetch-on-rest | History loads a commit's detail once the selection has rested 120 ms, acting on the last move's time, not the timer's firing (a first version raced). 60 ms held walk, KB a key: all threads 1,642.8 → 30.1 AOT, 1,643.0 → 30.4 JIT (−98 %); UI 33.2 → 30.1 (−9 %); GCs per 100 keys 11/8/3 → 0/0/0; git processes a key 4 → 0; CPU min −12 %. A key every 500 ms with the UI thread live keeps its loads (5.70 git a key both ways). Tests fixed, not the app: `TagsViewTests.ATagsKeyRebuildsOnce` waits 600 ms of quiet for the watcher's first change (c459c89a), `BranchRootMemoryTests` waits for its git command (136341dd) — both had relied on the prefetch's git processes slowing first frames. |
| 7 | d18af0e9 | junction-createmr-fields | Create MR title builds only when it empties or fills (`MarkViewDirty`; only the primary button reads it), the description only while `IsStale` says the bar would change. KB a key AOT (JIT agrees): title 247.3 → 2.8 (−98.9 %) over History, 282.4 → 2.4 over Changes with 200 files; description 118.2 → 3.1 (−97.4 %), 136.9 → 3.3. RichTextToolbar remarks and ELEMENTS.md: wire `SelectionChanged` through `IsStale`. |
| 7 | 57e5cd66 | junction-issue-list-keys | The composer's issue list moves by writing the composer's revision, not `MarkDirty`: 206.1 → 38.4 KB a key (−81 %) at 1 and 200 files; with a reader 209.7 → 42.0. |
| 7 | 6b069bd5 | junction-composer-skip-build | The composer part records what it shows of the text (issue token, highlighted row, closing reference; both need a '#'); a character builds only when that changes. Off GitLab 14.6 → 2.0 KB (−86 %), on GitLab 16.3 → 2.0 (−88 %), with a reader 2.6 both; a11y 0.5 KB a character, no tree; typing still told. |
| 7 | 89697b3a | junction-renamed-file-colours | Colour bug fix: the diff parser keeps git's `rename from` path in a new `GitFileDiff.RenamedFrom`; `HighlightAsk` reads the old side there (`OldPath` left unset: the review composer sends it to GitLab as `old_path`). Only the four deleted lines' 20 px bands changed in the scene. Step 8a: six scenes dark and light (History, Create MR, issue list, composer on/off GitLab, renamed file) A/A 0 and A/B 0 but the intended bands; suite 0/0 JIT + AOT, no row's bytes moved over 2 % (captures 65d31094); Junction 1,081 ×2, Core 5,042 pass. |
| 7 | 2c889d1b | vesper-brief-marks-per-cell | `BriefKeptCell` holds `Marked` and `Cut`; the Brief grid's state is a new shape-only `ShapeState<T>` (Thumbnails keeps `GridState`). AOT KB a key (400 files, 1240×820): Insert 471.0 → 35.7 (−92 %), min 1.323 → 1.211 ms (−8 %); Space on a file 470.1 → 31.8 (−93 %), on a folder (marked and measured) 469.8 → 31.8; Shift+Down/Up 470.6 → 35.3; times −8…−9 % (JIT −23…−25 %); with UIA Insert 471.5 → 36.2, −11 %, 0 trees both sides. Cells made a key 140 → 1–2. Type-to-find unchanged (180.6 KB): its ~45 cells a key are entries the filter brings on screen, none remade (REACTIVITY.md). 71 scenes (24 new Brief scenes; cut set by reflection — `Clipboard.SetFiles` writes the user's real clipboard) A/A clean, pixels/a11y/focus identical; suite 0/0, no row's bytes moved (captures 22252208); Vesper 878 pass; 2 reverse edits. |
| 7 | 5fdd2c03 | meridian-assertion-banner-key | Bug fix: the stale banner is keyed, so `ReconcilePrefixSuffix` no longer patches assertion row 0 into it; the focused field keeps the keyboard as the banner comes and goes (before: the first key after a send left no focus, the second was lost). Typing with the banner up 114.4 → 114.9 KB a key, time within noise. REACTIVITY.md (Tree Diffing): a child that comes and goes ahead of same-type siblings needs a key. |
| 7 | 5a9cd853 | meridian-prompt-double-build | A submitted environment prompt builds the window once, not twice: 140.0 → 87.1 KB (−38 %, JIT the same), min −4 % AOT. |
| 7 | 870635f0 | meridian-url-typing-skip-build | A URL character builds nothing when it moves nothing shown (Headers, Body, Auth: compare the Params and Chain counts and the stale banner). KB a character AOT: Headers 66.6 → 4.0 (−94 %), min −17 % (JIT −27 %); Body −93 %, Auth −94 %; a full query string −83 %; Params unchanged. REACTIVITY.md: a text field holds its own text, so a key builds only for what else on screen reads it. |
| 7 | 79986646 | meridian-history-list-drawn-selection | Approved (question 4). History's list draws the selection (at 60 % for sends older than today, as the rows' own opacity); rows keep their own hover tint; `hist-row-N` ids kept; the selected send still heard as selected. Down 63.5 → 47.4 KB a key (−25 %), rows made 2 → 0; time over 400 keys AOT min 0 %, median −1 %, with a reader −5 %; JIT −4 / −8 %. Pixels: none for today's sends (3 scenes); older sends (7 scenes) only the selected row, fill 1/255 and glyph edges up to 6/255; one scene keeps a passed row's hover tint (up to 15/255, as Junction History). Step 10: 38 Meridian scenes, a11y and focus identical but the bug's own 3; suite 0/0 JIT + AOT, no allocation moved (captures 5d9f603e); Meridian 468 pass; 4 reverse edits. |
| 7 | 630df13a | syntax-long-line-cap | Approved (question 1). A line over P characters is tokenized on its first P only (never splitting a surrogate pair), the rest plain; the cut line leaves the next line the state it started in (as a line stopped at its budget), so a long line walked only for state isn't tokenized. P internal: 2,000, and 8,000 for `source.json`, `source.json.comments`, `text.xml` (dense 2,000-character lines: JavaScript 79 ms, C# 131; 8,000: JSON 65, XML 40). One line, no budget: JavaScript 32k 16,291 ms / 13.8 MB → 79 ms / 0.9 MB, C# 26,108 → 130 ms, JSON 907 → 65 ms; window budget: JavaScript 4k–32k coloured 2,442–173 → 2,000 characters, C# 1,160–108 → 2,000, 80–130 ms a line instead of 250; diff walk below a 4k/8k/16k line window 821/789/332 → 70/39/21 ms (JavaScript/C#/JSON); Files call over 322 real `node_modules` files with long lines 89.5 → 48–49 s (all-thread bytes +3 %). Slow grammars still meet the window budget at 2,000 (SQL 849 ms, CSS 284, PowerShell 281, C++ 268, Python 246; table of 17 in DECISIONS.md). Spans: 3,206-file corpus, every line ≤ 2,000 with no longer line above identical (1,687,032 lines, 3,922,381 spans); 71 of 80 longer lines and 396 lines below them in one file changed. LongLineTests 6 (5 fail without the cap, 2 under `<=`→`<`); Syntax 84, Meridian 468, Junction 1,080/1,081: a pre-existing one-frame race in `NewWorktreeBranchTests`, fixed by the orchestrator in edb3cf9d (waits for git, as 136341dd). |
| 7 | 272c4256, 7363e56e | context-menu-as-menu | Approved (question 2). Suite row `a11y/menu bar walk over 1,000 rows, UIA`. `ContextMenuElement` defaults to `Role = Menu`; `DropdownElement` sets `List`; item roles from the list's role (`AccessibilityTreeBuilder.ItemRoleOf`). Context menus and menu-bar menus read UIA Menu/MenuItem (50009/50011, were 50008/50007), AT-SPI menu 33 / menu item 35, served menus over 2,000 items too; a Dropdown's popup stays List/ListItem. Items keep Invoke and SelectionItem (Toggle on a checked choice), AT-SPI click and selectable; the menu container keeps Selection, Scroll and ItemContainer only when it publishes items; submenu parents have no ExpandCollapse (Invoke opens them). Selection told by selection, not focus (IsSelected / `state-changed:selected`), patched, 0 trees. Suite 207 rows 0/0 JIT + AOT, no allocation moved (captures a98dfd14); context-menu walk UIA 0.393 → 0.388 ms JIT, 0.5 KB, 0 trees. Event streams: context menu 58 of 104 lines differ, menu bar 86 of 167, dropdown 0 of 103 — every difference a role or control type. Audit 0 STALE in 1,717. Core 5,044, Headless 1,332, Linux bridge 104 (Windows and Fedora), Fedora Headless a11y 265, Fluent 34, Vesper 878, Junction menu tests 62 pass; goldens pass. ACCESSIBILITY-PLAN.md holds a six-step live-reader script (Narrator, NVDA, Orca) for the user. |
| 7 | f235ad34 | a11y-composite-selection-in-place | Takes in step 7's set-aside patch: a composite list's own `SelectedIndex` asks for no tree; a composite row's `AccessibleSelected` is patched in place (as a menu entry's); the in-place walk writes a node's selected state in place, children or not (`Sameness.SelectedMoved`). Suite KB a key JIT = AOT: composite item-row walk bridge on 32.4 → 25.3 (−22 %), UIA 34.3 → 27.1 (−21 %), list-drawn highlight UIA 25.2 → 18.1 (−28 %), AT-SPI 35.2 → 28.0 (−20 %); trees per key with a bridge 1.0 → 0.0. |
| 7 | 0ed59316 | junction-changes-list-drawn-caret (API) | Approved (question 4). Changes' caret and hover tint drawn by its list (`SelectionHighlight`, `HoverHighlight`); **public additive `VirtualListElement.HoverRowFor` (`.HoverHighlight(fill, radius, rows:)`)** so held headers, "No changes" and picks get no tint; rows the caret reaches set `AccessibleSelected(false)` and the list marks the caret's row selected (a reader now hears the caret's row selected; before, no row was). 300 files, KB a key JIT / AOT: no bridge 91.5 → 74.2 / 89.9 → 72.8 (−19 %), UIA 108.3 → 86.2 / 107.2 → 85.2 (−20 %), AT-SPI 112.2 → 87.6 / 111.0 → 86.7 (−22 %); rows made 2.20 → 0.20 a key; trees 0; min cycles −5…−28 %; wheel −2…−3 %. The rest of a caret key is the diff pane redrawing the reached file. |
| 7 | 66c594aa | junction-changes-rows-follow-their-item | `ChangesView` kept while a stage is in flight; items compare tree nodes by value (path, depth, segment, file count, file, folder totals), no index. Stage/unstage one file, KB an operation JIT / AOT: no bridge 2,271 → 1,280 / 2,349 → 1,334 (−44 %), UIA and AT-SPI −42…−43 %; rows made 62 → 5; min cycles −5…−12 %. Step 8b: 108 scene checkpoints dark and light identical but one intended hover case (a row the caret passes under a resting pointer keeps its tint and tooltip, 6 checkpoints per theme); a11y tree identical but rows' selected states (the caret's row selected in 30 of 41); focus, reader focus, Tab order identical; held header keeps focus; audit 0 STALE in 3,129; suite no row past 8 %, no allocation past 1 % (captures 70a0c8a0). Junction 1,082, Core 5,044, Headless 1,339, Fedora Headless a11y 348 pass. REACTIVITY.md, ELEMENTS.md. |
| 7 | e0f76048, 6d89eeee | kept-elements-helper (API) | Approved (question 3). Suite rows `component/shelf walk Right/Down, 5 shelves of 7 cards` (every card made / cards kept / ring moved without a build). **Public `KeptElements<TState>` (HultUI.Core.Components)**: `Begin(build)` (only what the owner's previous build made or handed back can come back — a build can patch a dropped element by position into something else that stays in the window), `TryKeep(key, state, out element, place)` (equal state, still hosted, optional row-place check for virtual-list rows), `Made(key, state, element)` (sets the key, one ref per key that follows the patch), `Live(key)` (the live element, for a change made with no build), `Clear()`, `Count`; entries pruned each time the count doubles. 8 tests; ELEMENTS.md §28, REACTIVITY.md. |
| 7 | 63b01ff6 | aperture-home-cursor-no-build | Aperture Home on `KeptElements`, and a cursor key builds nothing: it moves the ring on the live cards through `Live` (one ring value for the build and the move; checks the owner's latest build drew that view). AOT KB a key (before / cards kept / both): one shelf Right 63.7 / 32.9 / 0.2, Down 65.3 / 31.9 / 0.2, min 0.526 → 0.482 / 0.505 → 0.476 ms; five shelves Right 255.7 / 70.7 / 0.3, Down 249.3 / 69.3 / 0.3, min 0.801 → 0.729 / 0.784 → 0.730; builds a key 1 → 0; UIA same bytes, min −3…−12 %; JIT min −8…−29 %. Suite rows 218.4 → 38.2 → 0.3 KB, cards made 35 → 2 → 0; `--compare` 0/0 JIT + AOT (captures ca83b628). 34 Home scenes: pixels, a11y tree (bounds, offscreen) and focus identical for both routes, A/A identical. Core 5,044, Headless 1,347, Aperture 332 pass; 7 reverse edits. REACTIVITY.md "A key that moves only a ring needs no build". |

## Landed, round 8

Moved from the ledger at round 10's survey (2026-11-09).

| Round | Commit | Candidate | Before → after |
|---|---|---|---|
| 8 | dcf748a7, 32267ef8 | paint-beginframe-keeps-surface-clip | Correctness, the objection to adc8f61b: `SkiaRenderContext.SetCanvas(canvas, baseSaveCount = 1)` and `BeginFrame` restores to that count; the Vulkan surface records `SaveCount` after its 8-bit kept-target and F16 offscreen clips (`WrappedImage.BaseSaveCount`, `_offscreenBaseSaveCount`, reset on `Hold` and a new offscreen); GL and raster still restore to 1. 2400×1600 canvas at 1.5× clipped to 1200×800: after `BeginFrame` save count 1 → 2, device clip 2400×1600 → 1200×800, `ClipBounds` 1601×1068 → 801×535. In-process saves over a 16-step Vulkan drag: a clip 64 px too narrow differs in exactly 64 columns with the fix (142–176k channels 8-bit, 139–173k F16) and in 0 without; shown pixels identical. Suite 0/0 ×2 alternated, allocKB flat, steady frame 0 B; goldens identical. `SurfaceClipThroughBeginFrameTests` (3 cases, reverse edits fail 2 each). Skia 360, Core 5,054, Headless 1,443, VulkanProbe 38 (`HULTUI_UITESTS=1`) pass. |
| 8 | 45bcb0eb, 86ef6220 | a11y-walk-name-without-string | The in-place walk's `Compare` checks a name from content with `NameIs` (the same rules as `ResolveName`, nothing built); folds a11y-walk-unchanged-bytes. Junction Changes at 300 files, KB a step, alternated ×2 (identical), same trees, diffs and events: caret Down tree/UIA/AT-SPI 92.0/94.7/96.8 → 81.6/84.3/86.4 (−11 %), wheel a notch every 120 ms 22.8/25.4/27.4 → 16.2/18.8/20.7 (−24…−29 %), bridge off flat (78.5, 16.6); a walk of the unchanged tree 6.86 → 0.02 KB. New suite row `a11y/selection walk 1,000 composite item rows named by their texts, UIA`: JIT 40.0 → 27.4 KB (−32 %), AOT 39.9 → 27.3, time flat. Suite JIT 0 slower ×2; AOT 1 then 0 (selection-walk rows +6–10 % in render only, rows without a reader too: AOT code layout). Audit 0 STALE, 0 WALK-VALUE/EVENT, fallbacks 125. |
| 8 | f43b4857 | a11y-disabled-menu-item (API) | Approved (question 11). **Public default member `IAccessibleItemSource.ItemIsEnabled(int) => true`**; `ContextMenuElement` answers it; `MatchItems` compares it (enabling an entry in an open menu patches, no tree); items served past 2,000 read it. A dimmed context-menu or menu-bar entry was read as enabled; now UIA IsEnabled false, AT-SPI without enabled/sensitive (not yet heard with a live reader). Menu suite rows bytes flat, times within 3 %. ACCESSIBILITY-PLAN.md, ELEMENTS.md; docfx 0 warnings. Core 5,060, Headless 1,456, Linux bridge 104, Junction a11y 131 pass; Fedora 104 + 297; 11 reverse-edit failures. |
| 8 | b10afe9d | text-richtext-paragraph-shares-lines | A rich text paragraph shares the layout's exact `TextLine[]`, makes its `TextLineBox[]` when `Lines` is first read, `SpansOf` returns an exact array, `RichTable.Normalize` makes no closure per block (`TextLines` documented read-only). KB a step JIT, idle-gated, alternated ×2: richtext/open 5,000 blocks 3,264.6 → 2,596.2 (−20.5 %), resize 1,000 654.7 → 544.1 (−16.9 %); retained with the document open 7.94 → 7.41 MB (−6.7 %). Tests: `AParagraph_SharesItsLayoutsLines_AndMakesTheirBoxesWhenRead` (0 B a line cached, boxes 20 B a line on first read), `Normalize_OfADocumentWithNoTable_AllocatesNothingABlock` (2,160 B without). |
| 8 | 574bd821 | text-richtext-block-layout-slim | `BlockLayout` 152 → 72 B: cell and picture fields in a side object, a text block's style from its paragraph. On top of b10afe9d: open 2,600.9 → 2,245.7 (−13.7 %), resize 544.1 → 473.8 (−12.9 %), retained 7.41 → 7.06 MB. `RichTextLayoutCostTests` width change 328 → 248 B a block. |
| 8 | f41b31b9 | text-richtext-block-list-no-copy | Block layouts in a `List` shifted in place when an edit changes their count: richtext/enter in 5,000 blocks 81.5 → 42.4 (−48.0 %), resize −1.6 %; an Enter test 16 → 8 B a block (the rest is `RichDocument.Blocks`' own copy, declined). Wheel through 5,000 blocks +2.7 / +0.7 % min, inside its base's spread. |
| 8 | 3a638072, a6ba92bf | richtext-short-viewport-jitter | Bug fix: a caret at least as tall as the view scrolls to its top (was 18.6 px off, key after key). Step 3 overall f4bf6777 → 3a638072: JIT open −31.1 % (min −5.7 %), resize −28.8 %, enter −48.2 %; AOT open 3,267.2 → 2,250.2, resize 654.7 → 466.0, enter 81.8 → 42.4, times within 3 %. Suite 214 rows 0/0 ×2 and base/base. 902 in-process frames A/A = A/B, goldens pass; 147 reader trees (2.24 M character bounds) identical. Text 293, Core Rich 135, Skia 360, Headless 492, Junction MR/review 40 pass. |
| 8 | 222f7dd7, d64424e7, 77d5228d | apps-coalesce-landing-builds | Aperture's `PosterCache` and Vesper's `ThumbnailCache` callbacks post at most one build at a time (an `Interlocked` flag cleared before the build reads the cache, so a later landing still builds); framework unchanged; REACTIVITY.md rule. Pictures served after 15–30 ms, idle-gated, alternated ×2 JIT + one AOT pair: Aperture Home 36 posters builds 41 → 15–16, most in a frame 8–10 → 4, 3,614 → 1,825–1,896 KB (−48…−50 %; AOT −51 %); grid 42 posters 46 → 14–15, 10–13 → 3, −39…−42 % (AOT −36 %); Vesper Thumbnails 44 decodes 45 → 2–3, 42–44 → 1–2, −45…−49 % (AOT −42 %). At 60–120 ms: Home 41 → 26 builds, grid 46 → 25. Same pictures at the end (55/58/97), settled frames identical. Tests `PicturesThatLandTogether_BuildTheViewOnce` (42 builds without), `ThumbnailsThatLandTogether_BuildTheViewOnce` (8 without); `PartTests.APictureLanding_BuildsNoPart` waits for every poster. Aperture 333, Vesper 879, Headless 1,459 pass. No suite scenario opens these views (no captures). |
| 8 | 254e84c1 | aperture-grid-cursor-no-build | The library grid's cards on `KeptElements`; `MoveRingWithoutBuild` handles the grid; a move that falls back to a build moves the live ring first (else PageDown twice left two rings: the list keeps an unchanged row); a card made the frame after a build takes focus in a post-frame callback. 600 films, idle-gated JIT ×2 + AOT: Right 49.20 → 0.29 KB a key (AOT 48.70 → 0.29), Down 81.93 → 29.07 (AOT 81.28 → 28.96; rows scrolling in); headless reader Right 49.23 → 0.32, Down 85.54 → 32.69, 0 trees; builds a key 1 → 0; min −3…−8 % JIT, −5…−16 % AOT. Pixels, ring and tree (focus aside) match the base in 7 scenes; focus now lands on the cursor's card (before: nowhere). |
| 8 | 44db08de | apps-aperture-discover-cursor-no-build | Discover's cursor key moves the ring on live cards: along a page 340.2 → 0.35 KB (AOT 337.5 → 0.35), builds 1 → 0, gen-0 GCs 8 → 0, min −9 % JIT, −12 % AOT. Pixels and tree (focus included) match the base. |
| 8 | 4c3f5358, 3840e4fd | aperture-home-cursor-turns-page | Bug fix, Home and Discover (same row code): the cursor turns its shelf's page. Home at 1000 px across a page 0.23 → 13.77 KB (0.125 builds a key, one a page turned; new cards fetch pictures); ring and focus on the cursor's card in every scene (cursors 5–7 had none). Discover: Right onto page 2 16.1 KB, 0.10 builds; Down (a shelf's next page) 105 KB, 0.67 builds (was 340). Also fixed: with a watchlist, moving onto a title card left two rings. Home Right/Down stays 0.26 KB. `component/shelf walk` rows within 2 %, bytes equal. `GridCursorTests`, `DiscoverCursorTests`, `ShelfPageTests` (reverse edits fail); Aperture 342 + 21 skipped, Headless 1,459 pass. REACTIVITY.md: "A key that still builds moves the live ring first". |
| 8 | fc05e56d | aperture-home-build-diet (a) | A Home shelf comes back whole (by row key) when every card on its page came back live and its `HomeShelfState` matches: title, count, page, cards per page, See all, scale, and the row's place among all rows and their number (the prototype missed the place: a row moved below a hidden row kept a stale menu); every child of Home's page keyed. Headless 1440×900, 6 shelves, 36 cards, idle-gated JIT ×2 + AOT: Home build 66.02 → 26.29 KB (−60 %), elements 46 → 4, time flat (AOT 65.61 → 26.44); Home open, posters released one per build 3,368–3,433 → 2,281–2,312 KB (−32 %; AOT −34 %), six per build 1,547 → 1,371 (−11 %); page-turn walk at 1000 px 13.77 → 6.80 KB a key; Right/Down 0.26 KB, no build. |
| 8 | bf8d91ce, 76593033 | aperture-home-build-diet (b) | A card's picture address is memoized by item id, kind, pixel size and sizing side, checked against the item's 3 picture tags, cleared on a new data generation or at 1,024 entries. Home build 26.29 → 11.10 KB (−58 %; −83 % for the step; AOT 26.44 → 11.21); Home open one poster a build 2,260–2,265 → 1,721–1,730 (−24 %), six a build −6.5 %; page-turn walk 6.80 → 5.72. 18 scenes (landings, page turns, Move up, Hide then Move down, Combine, rename, watched, resize, watchlist) identical to a forget-all build and to HEAD: pixels, tree, every row menu, ring, focus. `component/shelf walk` rows flat. `HomeShelfKeepTests` (4: a build with nothing changed makes exactly 4 elements), `CardArtworkUrlTests` (3); reverse edits fail; Aperture 349 + 21 skipped, Headless 1,459 pass. REACTIVITY.md two paragraphs. |
| 8 | 40874003 | vesper-cursor-no-build (Detail) | A plain cursor key sets the mounted list's `SelectedIndex` and scrolls; the F3 partner is checked by name first (`DiffTargetPath` only when the other pane's cursor can pair, still no build); Insert builds through a new `marked` flag. Detail 17.09 → 1.74 KB a key (−90 %; AOT 16.54 → 1.64), headless reader 17.45 → 2.09, 0 trees, builds 1 → 0; with a pairing partner 17.32 → 2.78. |
| 8 | 6d3024c0 | element-restyle (API) | Approved (question 12, 2026-11-08). **Public `Element.Restyle(Action<Element> change)`** (not in the brief): changes a live element's look past its hover, press and focus styles (internal `InteractionStyles.Restyle`); without it a ring set directly on a once-hovered tile vanished when the pointer left (hover restores the look it first captured). `KeptElements` and REACTIVITY.md use it. Three `InteractionStyleTests`. |
| 8 | dc8f9322, 33e44989 | vesper-cursor-no-build (Brief, Thumbnails) | Both grids on `KeptElements`; a cursor key restyles the two live cells or tiles; every pane build first puts restyled cells back and has the thumbnail list remake its rows (Tab, a click or a filter build after keys that built nothing); Brief still builds when a key scrolls and on the key after a page jump. KB a key JIT: Brief Down/Up 31.88 → 1.79, Right/Left 32.20 → 1.74; Thumbnails Right/Left 27.68 → 1.22, Down/Up on screen 31.25 → 1.41, a 30-key scrolling walk 57.51 → 26.33 (the tiles scrolled in); builds 1 → 0, 0 trees with the reader, time −3…−9 %, AOT within 1 KB. 47 scenes × dark/light identical to the base and a full build (three pre-existing or harness differences: an idle hover tooltip, a 0.0005 px tree rect after End, Brief's columns lagging a key after a scroll — in the base too). Insert then Up 21.55 → 13.88; Tab, type-to-find, partner flat; suite shelf and image-grid rows within 4 %. `CursorNoBuildTests` (5), `GridCursorNoBuildTests` (12); 19 reverse edits fail; Vesper 896 + 4 skipped, Core 5,064, Headless 1,459 pass. |
| 8 | 138c0d78 | apps-meridian-history-archive-part | The archived-send panel is its own `Part` (own group and signal); Down/Up/Enter set the live list's `SelectedIndex` and highlight through its ref and write the part's signal; the view rebuilds the panel only when the send, the day or `_partRevision.Peek()` changed; falls back to a view build when no panel is on screen or the list was built from other rows or another day. Headless, 300 sends, idle-gated, base b2b78304, JIT ×2 / AOT pair: History Down/Up 52.05 → 21.64 KB (−58 %; AOT 51.44 → 21.55), with the reader 53.12 → 22.71 (−57 %); search keeping the selection 56.55 → 40.88 (−28 %; AOT −26 %), dropping it 63.66 → 47.98 (−25 %); nothing selected 47.97 flat. A key: window builds 1 → 0, plus 1 panel build; time flat (render dominates). Send, find, method pick flat. 31 scenes with the reader identical to the base and a full build (pixels, tree, focus, texts, list index/scroll/highlight); restore by `r` and the button act on the selected send. No public API. |
| 8 | 9fbde043 | meridian-history-up-after-search (bug) | Pre-existing crash on b2b78304: walk 30 rows down, search down to 20 rows, press Up → `ArgumentOutOfRangeException`. Up clamps the cursor to the rows. HistoryTests `UpAfterASearchThatShortenedTheRows_SelectsTheLastRow`, `AKeyBuildsTheArchiveAlone_AndASearchCharacterBuildsNoArchive`; PartTests check History keys as panel-only builds; 9 reverse edits fail; Meridian 586 + 4 skipped, Headless 1,459 pass. REACTIVITY.md, ELEMENTS.md. |
| 8 | 4f31c37a | paint-meridian-history-faded-row-layers | Approved (question 13; pixels). An older send's row has no `Opacity`: its 5 texts, the method chip's tint and label and its hover tint draw at 60 % of their alpha (`Azimuth.Fade`, `MethodChip` `opacity`); app code only. Real window 1440×900 at 150 %, AOT, idle-gated, one ABAB launch a renderer, medians: layers 29.0–29.4 → 0 a frame; GL wheel 0.912 → 0.614 ms (GPU 0.954 → 0.261), Down 0.971 → 0.702 (GPU 0.902 → 0.269); Vulkan 8-bit wheel 0.898 → 0.681 (GPU 0.607 → 0.084), Down 1.063 → 0.829 (GPU 0.573 → 0.091); F16 wheel 1.063 → 0.816 (GPU 2.208 → 0.494), Down 1.105 → 0.893 (GPU 2.19 → 0.498, one segment; another process on the GPU in the second). Pixels: at rest 18–50k at 1/255, chips ≤ 8/255 (8-bit) / 6 (F16); hovered older row ≤ 5/255 outside its chip, **its chip label up to 13/255 in 55 pixels** (label over tint and faded hover fill); selected ≤ 1/255, selected and hovered ≤ 3, chips ≤ 10; hover and selection fills unchanged. Headless bytes flat JIT + AOT, CPU per step −57…−73 %; 25 History scenes' tree, focus, texts identical. `AnOlderSendFadesItsColours_NotItsRow` (3 reverse edits fail); Meridian 587 + 4 skipped, Headless 1,459 (goldens) pass. 4 guarded launches, 0 foreground takes, no `nvlddmkm` events. |

## Landed, round 9

Moved from the ledger at round 11's survey (2026-11-11).

| Round | Commit | Candidate | Before → after |
|---|---|---|---|
| 9 | 004c39d1, 38d05999, d6f98e7f, 3614d154 | apps-aperture-grid-columns-keep-cards | The objection to 254e84c1. A card goes back while its own row is still a child of the list (`CanTakeCard`, `place: null`, as round 7's `GridCards.TakeBack`); a hovered or pressed card only into its own row. 254e84c1's `place: key` remade every card on a change of columns, though a place moves to another row only then, and that invalidates every row first. Follow-up: across a change of columns the keyboard goes back to the cursor's card after the frame (that card and the first row's last card on a narrowing are still made again). Headless, 600 films, JIT idle-gated ×2: a column change each step 235.6 → 62.5 KB, elements 249 → 58, leaf/text measures 369 → 60 / 110 → 14.5; resize over 40 widths 13.6 → 4.9 KB (round 8 base 6.1); cursor keys unchanged (Right 0.3, Down 21.5, no build); AOT walk `library-resize-4px` 6.4 → 3.2 KB (below round 8's 3.6), CPU within noise. New suite rows (kept image grid across a change of columns: own-row 194 KB / 32.4 cards, kept 32 KB / 3.0); shared rows 0/0 ×2 (captures 3614d154). 254e84c1's 7 scenes + a last-column scene, 96 checkpoints: pixels and tree as HEAD, 32 column changes as a forget-all grid, one ring on the cursor's card, the keyboard on it at all 48 (HEAD 4 of 16). Aperture 356, Headless 1,459 pass; GridRowKeepTests +4, GridCursorTests +3. REACTIVITY.md "A grid whose columns change passes no place". |
| 9 | 8991e37c, 0b294047, d5fa0793 | paint-label-lines-cull | The objection to eb7af475. Both `DrawText` overloads skip lines wholly outside `Canvas.LocalClipBounds` with `DrawParagraph`'s line-height slack (one helper, `LineOutsideClip`, now shared), checked before a line's runs are read; one-line labels read no clip; internal `CullsTextLines` (on) is the tests' pixel reference. Meridian Request tab, 89k-character body, JIT idle-gated ×2: open runs 1,911 → 192, blobs 1,771 → 61, render 538.5 → 13.8 KB (−97 %), step 3,797 → 3,277 KB (−14 %); wheel runs a frame 1,903 → 194 (−90 %), render 0 → 0.61 KB a frame (lines scrolling in, once each); AOT the same counts. New suite row `text/wheel over a 2,000-line plain label in a ScrollView`: min 0.361 → 0.238 ms JIT (−34 %), 0.383 → 0.227 AOT (−41 %), 0.10 → 3.10 KB a step; full suite 217 rows JIT + AOT ×2: 0 slower, 1 faster, allocations identical elsewhere (captures d5fa0793). Pixels: 14 in-process dumps, before/after differ only in the elapsed-time label, as A/A. `LabelLinesCullTests` 27 cases (plain/spanned, translated, 1.5×, rotated, in a layer, cut lines, stacked marks); 4 reverse edits fail; Skia 387, Core 5,064, Headless 1,459 (goldens) pass. |
| 9 | 219f5e38 | frame-restore-keeps-no-sysmenu | Correctness, found by the user's Snap Layouts hover. SDL's WM_WINDOWPOSCHANGED handler calls `WIN_SetWindowResizable` whenever a window leaves maximized or minimized, which rebuilds the style with `STYLE_NORMAL` (includes `WS_SYSMENU`): restore from maximized or minimized, full screen from maximized, a placement moving a maximized window turned 16C70000 into 16CF0000, and Windows then validated the flyout against the standard caption band (a bottom entry missed on both monitors for the window's life). The frame's WndProc answers `WM_STYLECHANGING` (GWL_STYLE) by clearing `WS_SYSMENU` from `styleNew` unless `ShowSystemMenu` is lending it (`_lendingSysMenu`); the lend strips from the current style afterwards. `CustomFrameSystemMenuTests` ([UiTheory], both frames, guarded): after every transition and monitor moves the custom frame has no `WS_SYSMENU` (the default frame keeps it), HTMAXBUTTON at the button's middle and 2 dip above its bottom, HTCAPTION on the title bar, Alt+Space and a caption right-click open the menu; 2 reverse edits fail. UiTests 21/21 (handedBack 0), Platform.SDL3 53, Core 5,064 pass. The user hovered by hand on the 4K and the 1440p after maximize, restore, minimize and monitor moves: "works now in every case". |
| 9 | 35a973cb, 63530216 | dotnet-hover-holds-removed-view | Approved (question 14: re-hit-test). At the end of a frame that changed some tree's children (a build, a list realizing rows while drawing), closed a hit-testable overlay or ran `SetRoot`, the window checks the hovered element is still shown (in the root's tree or an open overlay's; not `IsHosted`, which a closed overlay keeps) and else hit-tests hover again at the last pointer position; the move, the capture release and the pointer leaving go through the same path (internal `PointerState.LeaveRemoved`). Not while a button is held or an OS drag is over the window; not when the pointer is outside. Fixes two old bugs: a move after a removal entered the surviving ancestors again and never left them; a tooltip still in its delay opened for a removed element. Retained heap, Meridian with an imported spec, map row clicked then `1`, pointer at rest, full GC, JIT ×2 / AOT: 50 endpoints 1,517 → 1,268 KB (−16 %; AOT −18 %), 500 7,383 → 5,318 (−28 %), 2,000 28,162 → 20,136 (−28 %); the removed tree no longer survives into gen 2. Per frame: a null check, or one flag read a tree; steady frames 0 B. Suite JIT + AOT ×2: bytes unchanged everywhere; `hover across 1,000 rows` 0.279 → 0.288/0.281 ms JIT, AOT flat; `table/TableView 10k sort` +5–6 % AOT in five pairs, JIT +2/−1 %, all in the build phase that runs none of the changed code — the AOT code-placement row round 7 recorded (±6 %, JIT is the check), accepted (captures 63530216). `HoverAfterRebuildTests` 12 + Meridian `AViewSwitchedUnderAStillPointer_LetsTheMapGo`; 3 reverse edits fail 8/4/2; Core 5,064, Headless 1,471 (goldens), Meridian 588, Vesper 896, Junction 1,082 pass. ELEMENTS.md (hover after a rebuild; enter/leave handlers must keep the element). |
| 9 | a47a57db, 6304b14e, 46a0bb75 | layout-group-drag-label-list | The note on b0ae053b. `CollectGroupLabels` (a new `List` a call) replaced by a static `ForEachGroupLabel(el, token, visit)` with static lambdas (`MarkPaintDirty` on repaint, `EndDrag` on release): no list, nothing holds labels between walks. The scoped walk was declined (it would miss group labels outside the drag's scroll view; a few µs a move); 290 visits a walk stay. Vesper viewer drag, 20,000-line log (290 elements, 37 labels), JIT ×2 + AOT: a drag move 1.16 → 0.04 KB, a frame held below the view 3.74 → 2.62 (−30 %), hover 0.10 flat. New suite rows (400-line viewer, 1,202 elements): `text/selectable viewer drag select` 8.3 → 0.1 KB, min 0.762 → 0.750 ms JIT; `... drag held below the view` 8.6 → 0.4 KB (the rest is new lines' first highlight). Full suite 219 rows, `step-ab.ps1 -Pairs 2`, JIT + AOT: 0 slower, 0 faster, only the new rows' bytes moved, A/A clean (captures 46a0bb75). `GroupSelectionDragTests` (spans both ways, copy, held scroll 7.2/14.85/22.5 px, end in 14 frames); `FrameAllocationTests` (a move allocates only the input, a held frame 0 B; 2,232 / 2,192 B under a reverse edit). Core 5,064, Headless 1,476, Vesper viewer/diff 97, Junction diff/selection 88 pass. |
| 9 | 3c98e1ba, 437d93dc | a11y-patch-diff-lent | The window keeps one `TreeDiff` (`A11yPatchDiff()`) and lends it in `TryPatchA11y` and both branches of `TryRefreshA11yInPlace`, emptied in each caller's `finally` (internal `TreeDiff.Clear()`), only to bridges carrying the internal marker `ITreeDiffBorrower` (UIA and AT-SPI: they loop over the diff during the call and keep no field); the headless bridge and others still get a fresh diff. The suite's `UiaRig`/`AtSpiRig` carry the marker too (HultUI.Core grants `InternalsVisibleTo` to the PerfSuite; six suite `OnAfterBuild` overrides became `protected internal`). Suite, JIT = AOT: `a11y/type in TextInput` UIA/AT-SPI 1.3 → 1.0 KB (−23 %), `click checkbox in 500 rows` UIA 0.8 → 0.5 (−38 %), AT-SPI 0.7 → 0.4 (−43 %), 15 more a11y rows −0.3…−0.4 KB, bridge-off twins flat; full suite `-Pairs 2` JIT + AOT 0/0, A/A clean, only a11y rows' bytes moved, all down (captures 437d93dc). Apps KB a key (tree/UIA/AT-SPI), JIT ×2 identical + AOT: Meridian prompt typing 1.84/1.85/1.91 → 1.57/1.57/1.63 (−15 %), Backspace AOT 0.81/0.81/0.87 → 0.52/0.52/0.58 (−33…−36 %), Vesper Detail cursor AOT −18…−20 %, Meridian History Down −2.5 %. Event streams identical; audit 0 STALE, 0 WALK-VALUE/EVENT, 6,018 walks, fallbacks 125. `A11yLentDiffTests` (real AT-SPI any OS, real UIA on Windows; 8 fail when a fresh diff is forced); four a11y test wrappers carry the marker. Core 5,064, Headless 1,486, Linux bridge 104 (Windows and Fedora), Fedora Headless a11y 217, Meridian 588, Vesper 896 pass. |
| 9 | 3f73e01e, f07de457, 89526196 | text-textarea-mono-ascii-breaks-by-count | Approved (question 16). `WrapLine` calls an internal `BreakByCount` (~25 lines): a wrapped row of printable ASCII in a proven monospace face breaks at floor(width / advance) and walks back to the last space as the search does, falling back to the search within the proof's rounding of a multiple of the advance or when the first n + 1 characters aren't printable ASCII; n ≥ 1 and a finite width guarded. KB to open, cold (warm), JIT ×2 + AOT: Meridian toc.html 8,104.5 → 329.7 (6,862.7 → 181.5), pretty 6,524.4 → 378.1, one line 9,307.7 → 276.8; Junction 1 MB bundle 63,637.0 → 360.5 (62,501.2 → 145.9); index.json 11,821.5 → 5,084.9 (regenerated docs: 74 % of it on non-ASCII lines, still searched); TODO.md 2,652.5 → 1,987.2. Wheel after the open shapes words when first drawn (one-line 83 KB page +363 KB over 20 notches against −1,655 at the open). Rows: 11 corpus runs, both faces, 216–396 widths incl. 196 near-multiples, 37.4 M rows, 0 differ; 48,000-layout hash and both 240,000 corpora unchanged. New suite row `text/open a minified file in a monospace TextArea` (256 K characters on one line): 26.385 → 1.021 ms JIT (−96 %), 28.615 → 1.046 AOT, 9,016.4 → 38.4 KB; full suite `-Pairs 2` JIT + AOT 0 slower, 1 faster, A/A clean (captures 89526196). `TextAreaBreakByCountTests` + 4 in `TextAreaFitsByCountTests` (5 reverse edits fail); Text 293, Core TextArea 76, Headless 1,489 (goldens), Meridian 588, Vesper 896, Junction 1,082; Fedora Headless 1,333, Core TextArea 76 pass. DECISIONS.md (the fits-by-count entry, retitled). |
| 9 | 04238474, 9ff34ba3, 828b8cee | gl-vk-live-resize-stuck-post + vk-interop-check-allocates | (a) A held resize draws for a waiting post once, when the queue's count moves (reset when it drains) — except while a GPU source that signals only by posting may be on screen (an app's own `IGpuImageSource` keeps one post in flight; the count rule alone would freeze it, be2ade23): internal `GpuFrameSink.MaySignalOnlyByPosting` from an internal `asksForLiveFrames` flag that MediaPlayer and WebViewController set. Guarded real windows, JIT ×2 + AOT: a no-op post a step, edge held 1 s: GL 65/64 → 0, Vulkan 8-bit 65 → 0 (one more post 62–64 → 1); frames a step 2 → 1; Meridian's preview on screen held 61–65 → 0, 32 steps 64 → 33 frames; an own posting-only source still drawn every tick (66 → 64). (b) `TryEnableInterop` is `_interopReady ?? EnableInterop()`: Vulkan 8-bit and F16 with a web view 24.0 → 0.0 B a frame (JIT ×2, AOT), allocation ticks 4–5 → 0 over 20,000 frames; GL 0. 64 guarded launches, 0 guard firings, 0 new `nvlddmkm`, no stall over 1 s; idle after a drag 0 frames, 0 wakes. Suite `-Pairs 2` JIT + AOT 0/0, no allocation moved (captures 828b8cee). `ALiveFrame_DrawsForAWaitingPost_Once`, `VulkanInteropCheckTests` (no GPU: 24,000 B per 1,000 calls → 0); Core 5,067, Headless 1,490, Platform.SDL3 54, WebView 73, Media 83, UiTests LiveResizeFrame* + VulkanProbeTests 44/44 pass. THREADING.md, MEDIA.md. |
| 9 | 385be9b5, 5b45442e, 6f16ffef | apps-meridian-typing-builds-nothing + dotnet-meridian-windows-keyring-memo | (a) An Environments cell builds the view only when `doc.Edited` flips; a header value only when the URL box's check fails; the body also when its body type changes (the first character into a request with no body block shows "Body json"). KB a character JIT (AOT), elements, keyring Gets: Environments 3×12 312.2 → 2.3 (304.9 → 2.3), 264 → 0, 10 → 0; 3×40 842.7 → 5.4 (819.8 → 5.4), 676 → 0, 20 → 0; 5×40 1,166.9 → 5.4, 916 → 0, 36 → 0; header 65.1 → 2.1, body 59.3 → 3.8; min a character −9…−23 %; with a reader 2.6–5.9 KB. 6 scenes × 90 steps as built and with a forced build after every key: pixels, tree, focus, caret, text, files on disk identical (A/A identical; the body-type check removed breaks the last scene). (b) `WindowsCredentialKeyring` on `KeyringMemo` (remembers not-found, asks again after a failure, ignores letter case as Credential Manager does; native calls behind an internal `ICredentialStore`); `KeyringMemo` keys entries by their three parts, so a remembered answer allocates nothing on all three stores (the Linux/macOS store files changed mechanically, compiled, not run here: CI's meridian-keyring job checks them). Fake store, 12 secrets × 3 environments, JIT: response-pane drag with the Request tab 59.4 → 0 reads a frame, 57.1 → 47.1 KB (−18 %); a full Environments build 66 → 0 reads. README: the restart rule on every OS. Suite `-Pairs 2` JIT + AOT 0/0, no allocation moved (captures 6f16ffef). Tests: 2 typing tests, 3 `WindowsKeyringMemoTests`, `PartTests`' view-only walk types a variable instead; reverse edits fail; Meridian 593 + 4 skipped, Headless 1,490 pass. REACTIVITY.md. |
| 9 | 622cd1dd, 85142296 | apps-meridian-tree-rows-kept | The objection to 84d4998c. Request and folder rows come back through `KeptElements` keyed by path (request state: method, title, lit, unsaved, first produced variable, uses count, depth, scale; folder: name, depth, scale); every tree-part build calls `Begin`, opening a workspace `Clear()`s, every child keyed. Bug fixed on the way: the folder menu captured the scan's `CollectionFolder`, so a kept row's Delete… would count stale requests — it now looks the folder up by path when picked. Internal `RequestRowsMade`, `ForgetTreeRows()`. Headless UI-thread KB, JIT ×2 identical (AOT within 1 %): a full build 25 requests 327.6 → 127.6, 200 requests 1,587.5 → 132.8 (flat with collection size), elements 1,407 → 117, tree part 1,389.2 → 15.8; a toast 3,180.7 → 272.1; a send (both builds) 3,270.4 → 361.0; opening a request 1,587.6 → 148.2. 29 scenes kept vs forget-all (opens, a send, edit, save, rename/delete through the menus, new request and folder, folder rename, environment switch, toast, hover and focus on a row and its ⋯, History and back, changes on disk, scale 1.5): pixels, tree, focus, elements and every row's menu items identical. Suite `-Pairs 2` JIT + AOT: no regression, no allocation moved (JIT pair 1's three slower rows — two a11y bridge rows, the media bar fade, in its noise line — didn't repeat) (captures 85142296). 3 PartTests (4 reverse edits fail); `AssertPartsAreAFullBuild` forgets kept rows first; Meridian 596, Headless 1,490, Aperture 356, Vesper 896 pass. REACTIVITY.md. |
| 9 | 5a541132, 63b01a86, f63c1067 | vesper-brief-scroll-before-build (+ kept-elements-prune-keeps-this-build) | (Core, bug found in the step) `KeptElements`' prune dropped elements the build in progress had already made (not in the window until the reconcile) once a build made more than 64, so the next key found no live cell and built them all again. (Vesper) Brief applies the scroll it is about to set at build time (`ScrollBriefBeforeBuild`, every `RequestScroll` path: keys, filters, loads), clamped to the columns the build makes; no `ScrollEvent`, no API. Builds and KB a key, base → prune → both, JIT (AOT): Down ×402 40 → 24 → 12 builds (one a scroll), 25.4 → 6.3 → 4.9 KB (24.7 → 4.5); Up 24 → 12 builds, 5.70 → 4.95; Right ×14 333 → 86 KB; type-to-find 251 → 213; page jumps and Home/End now make the columns they show (+1 % net on Home/End). Blank columns in view after a key: Up 11, page keys 18 columns, Home/End 48, Left 11, find 3 → 0 everywhere. Every step equal to a full build (pixels, tree, elements, focus), JIT and AOT; before 3–12 steps a walk differed. Suite `-Pairs 2` JIT + AOT 0/0, no allocation moved (captures f63c1067). `ABuildThatMakesManyCards_KeepsEveryOne` + 4 Brief tests (reverse edits fail); Vesper 898, Headless 1,491, Aperture 356, Meridian 596 pass. ELEMENTS.md: a scroll set from code raises no event. |
| 9 | 94c50951, e95b675b, 181ca6cc, a8eaf23e, ceea8506 | Meridian discovery at scale | The objection to acf881f1. (reader, bug) a map row now tells a reader it is selected (`AccessibleSelected`). (a) A map click builds the view only and hands back every row and group heading through `KeptElements` (key endpoint key; state the endpoint record, selected, scale), line order/keys/counts worked out once per map, kept rows let go on a build without the map. KB a click JIT (AOT the same bytes): 60 endpoints 365.3 → 54.7 (−85 %), 600 2,846.6 → 77.2 (−97 %), 2,000 9,073 → 124.4 (−99 %); elements 333/2,493/8,129 → 55/55/63; part builds 2 → 0; min 6.4 → 2.4 ms at 2,000 (AOT 3.82 → 1.60); ~35 B an endpoint still grows (the list's children); kept rows +0.66 MB at 2,000. (b) The parse reads with `Utf8JsonReader` and a small `JsonDocument.ParseValue` per path item (the brief's premise was wrong for .NET 10: the transcode is 1 B a character; JsonDocument's doubling token table, 1+2+4 MB, is what stays pooled): pool leftover 9,244 → 51 KB; retained with the map open at 2,000 23,028 → 13,755 KB (−9.1 MB, JIT and AOT); import 45.5 → 31.1 MB; parse 8.4 → 7.6 ms; 18 specs × 4 encodings parse equal (broken specs: same message, line, column); a non-object `paths`/`info` now fails cleanly instead of crashing. (c) `PathMatches` splits no strings, `Templatize` makes a string only for an unseen segment, `SaveMap` hands the map to a background writer (latest per file, streamed, same bytes; `Dispose` waits): UI KB a send 504.8 → 6.0 (600), 1,126 → 16.9 (2,000). Pixels of a 12-click walk byte-identical; a click walk equals a full build (pixels, tree, focus). Suite `-Pairs 2` JIT + AOT 0/0, no allocation moved (captures ceea8506). Reverse edits fail; Meridian 647 + 4 skipped, Headless 1,491 pass. REACTIVITY.md, NATIVE-AOT.md (JsonDocument's pooled arrays). |
| 9 | 1c69d82a, 4d116d9c, b89ac174 | webview-hidden-keeps-interop + meridian-dispose-hidden-preview | (a) A hidden WebView2 page gives its capture's GPU memory back in the window's next frame (internal `GpuFrameSink.ReleaseWhileHidden`, run by `Window.RenderFrame` with the context current, only for engines marking themselves `IReleasesGpuWhileHidden`: WebView2 and the fake; CEF unchanged); no capture restart on show (a restart drew black, white, then the old page; left running, the capture delivers the frame on every show); the sink's GL texture kept (0 MB freed on GL); the interop device stays open until dispose and the D3D11 context is flushed after the release (else +7.4 MB a cycle) — rejected parts in DECISIONS.md. Also: a drawn element shows its page again if another element (a rebuild's twin) hid it. Guarded windows, DXGI local, 2160×779 page at 100 % (the 4K was unplugged), GL JIT ×2, Vulkan 8-bit ×1, GL AOT ×1: GL hidden 87.1 → 72.2 MB (−17 %), shown 87.1 flat, flat over 5 cycles; Vulkan hidden 133.7 → 96.6 (−28 %), shown 133.7 → 141.1 (+7.4 MB once from the first hide, flat after: accepted, Vulkan is opt-in); page frame after a show 14–28 ms. (b) Meridian disposes a preview off screen (`IsHosted`) for a minute (a one-shot timer on `Application.Time`): hidden GL 72.2 → 41.6 MB, Vulkan 96.6 → 66.0, `msedgewebview2` 6 → 0; the next "web" toggle's first page frame 247–281 ms. Idle shown or hidden 0 frames, 0 wakes (1 wake at the deadline); steady 0 B; 0 guard firings, 0 new `nvlddmkm`. Suite `-Pairs 2` JIT + AOT: AOT 0/0; JIT pair 1 richtext/open +15 %, text/wrap resize +17 %, two more text/ pairs within noise (captures b89ac174). GpuFrameSinkTests 3, WebViewHiddenGpuTests 3, a WebView2 UiTest, Meridian `AHiddenPreview_IsLetGoAfterAMinute_AndNotBefore` (reverse edits fail); WebView 76, Media 86, Headless 1,491, Meridian 648 + 4 skipped, web view UiTests 25 (+6 foreground-only skipped). WEBVIEW.md, DECISIONS.md, Meridian GUIDE.md. |
| 9 | fd7d7ba7, cae716f7 | apps-tokenize-per-line-bytes | Profiled: a line's bytes are mostly TextMateSharp's (AOT, KB a line: JSON 4.10 of which TextMateSharp 3.68, XML 5.19 / 4.26, HTML 14.71 / 13.96; HTML two thirds Onigwrap capture results), left alone (no fork). HultUI.Syntax's own share was `ColorFor`'s `Theme.Match` per token (58–75 B a token: 8.2 / 12.2 / 3.4 %): a token's colour is now kept per scope-name list (keyed on a copy, capped at 4,096 lists, cleared on `SetTheme`; a text has 15–126 lists). KB a call JIT (AOT): JSON 7,909 → 7,240 (−8.5 %; 8,201 → 7,532), XML 12,362 → 10,803 (−12.6 %; −12.2 %), HTML 51,695 → 49,895 (−3.5 %); time equal or faster (AOT 15.5 → 13.9, 16.8 → 15.6, 100.2 → 97.8 ms). Meridian pretty toggle on big.html, 20 toggles: 55.1 → 53.3–53.6 MB JIT, gen-0 35–36 → 34. Spans: the round 7 step 12 corpus rebuilt (3,206 files, 1,752,925 lines, 4,130,773 spans) identical. Suite `-Pairs 2` JIT + AOT 0/0, no allocation moved (no row reaches HultUI.Syntax) (captures cae716f7). `TokenizeBytesTests` (32 B a token vs 104 with the old match; bar 60); Syntax 86, Meridian 648 + 4 skipped, Junction 1,082 pass. DECISIONS.md. |
| 9 | d3958919, 1a9fac30, 269133ed, 54ef08af, d3cdd4b5 | reader focus in Vesper and Meridian (question 19, app code) | Not perf. Vesper: the pane is a Group named "Left pane, <folder>" (the focused node was null in every view); Tab moves the keyboard focus to the pane it makes active (0 focus events in 10 Tabs before; now the pane, then in Detail its selected cursor item). Cursor keys 0 trees, KB a key unchanged (Detail 1.50/1.68/1.50/1.72 off/tree/UIA/AT-SPI); the folder in the name costs a navigation with a reader 0 → 1 tree (~+20 KB; question 24). Meridian: a prompt or confirm card's Escape gives focus back to its opener; the Request tab keeps focus when its reveal button goes; History's list (named, a Tab stop) takes focus when the view opens and holds it through the walk; 0 trees, KB within 0.5 a step; focus rings now show only on buttons getting focus back after Escape/Enter. Brief and Thumbnails NOT fixed: telling the cursor item with 0 trees needs the window's selected-state patch gate (Window.cs:4659) widened to cells/tiles plus `RowsAreComposite` on the thumbnail list (prototype `r9b15\proto-gate-cells.patch`: 0 trees, flat KB; +~100 nodes a navigation with a reader) — question 25. Audit 0 STALE, 0 WALK-VALUE/EVENT; Vesper fallbacks 55 → 9. PaneReaderFocusTests 2, ReaderFocusTests 5 (reverse edits fail); Vesper 900, Meridian 653, Aperture 356, Headless 1,491 pass; a11y/ rows' bytes unmoved. |
| 9 | ab486515, 349249e3, 843d75f1, a0774d73 | paint-image-fades-itself + vesper-sync-equal-rows-fade-colours | Approved (questions 20 and 21; pixels). (a) A faded image draws its picture at its alpha with no offscreen group (internal `IFadingImageContext` on SkiaRenderContext and RecordingRenderContext; IVT to HultUI.Rendering.Skia; GPU and pixel-stream sources keep their layer). (b) Sync's Equal rows fade their colours, not the row. Real windows, AOT, ABAB+BABA GL and Vulkan 8-bit, F16 ABAB, guarded: Detail layers 26.6 → 0, Down/Up GL 1.147 → 0.827 ms (−28 %), GPU −72 %, Vulkan 8-bit −17 % / −84 %, F16 −18 % / −64 %; Brief 61 → 0, GL 1.458 → 0.824 (−43 %), GPU −84 %, Vulkan −29 % / −91 %, F16 −29 % / −78 %; Sync 26.3 → 0, Down/Up GL 0.833 → 0.516 (−38 %), GPU −77 %, Vulkan −20 % / −82 %, F16 −26 % / −62 %, wheel/hover GL −37/−38 %. Pixels as approved: Detail icons 611/431/8 of 6,976 px ≤ 2/255; Brief 0/0/360 at 1/255; Sync 13.7k/14.1k/8.8k at 1/255 + 3 px at 9/255 on 8-bit; A/A 0; goldens unchanged. New suite row `paint/400 faded icons` 2.971 → 2.283 ms JIT, 2.737 → 2.088 AOT; suite `-Pairs 2` JIT + AOT 0 slower, no allocation moved (captures a0774d73). `OpacityLayerTests` 3, `SyncEqualRowTests` (reverse edits fail); Skia 387, Core 5,067, Headless 1,495, Vesper 901, Aperture 356, Meridian 653 pass; 0 guard firings, 0 `nvlddmkm`. DECISIONS.md (Rendering), ELEMENTS.md (Opacity). |
| 9 | b9f8138d, 51c32a4b, 0ee4e0c6 | a11y-selected-patch-for-cells | Approved (question 25). A selected state is marked in place for a menu entry, a row directly in a composite list, and now any element whose `Role` is `ListItem` that says selected or not both before and after; anything else (a tab, a radio, a button in a set) still builds a tree (narrower than step 15's prototype, which took every element). Vesper: Brief cells and thumbnail tiles are named `ListItem`s (the entry's name, without the mark: a renamed node with children builds a tree), `ShowCursor` sets `AccessibleSelected` with the ring's `Restyle`, the thumbnail list `RowsAreComposite`, dead `ThumbRowLabel`s gone. A reader now hears the item left and the item reached on every Brief/Thumbnails cursor key (before: nothing), and on Tab the pane then its item in all views; 0 trees a key, a Tab or a mark with tree/UIA/AT-SPI; KB a key Brief 2.21–2.33 → 2.49, Thumbnails 1.81–2.06 → 1.96; a navigation with a reader +34/+95 nodes (Brief UIA 237 → 250 KB, Thumbnails 262 → 294), without within 0.5 KB. Audit 0 STALE/WALK-VALUE/WALK-EVENT, fallbacks 10; Aperture grid and Discover, Meridian History/prompt/Request tab event streams identical. Suite `-Pairs 2` JIT + AOT 0/0, all 67 a11y rows' bytes equal (captures 0ee4e0c6). A11yLeafPatchTests + Vesper tests (reverse edits fail 4 / 2 / 1); Core 5,067, Linux bridge 104, Headless 1,501, Vesper 903, Meridian 653, Aperture 356, Junction 1,082 pass. ACCESSIBILITY-PLAN.md, ELEMENTS.md. |
| 9 | a9f32fb4, aa1e1841, d53e4384 | syntax-encoded-tokens-colours | Approved (question 23; colours). Colours from TextMateSharp's encoded tokens (`TokenizeLine2`), a colour id straight to a colour (step 14's per-scope-list cache gone); bold/italic still not from the theme (they would change widths). aa1e1841: TextMateSharp 2.0.4 never applies a theme rule naming a parent scope (it looks for the rule's own scope among the parents too); a grammar whose root scope is a rule's one parent gets its own registry with that parent dropped and the rule last (PowerShell, Less) — no fork, no API. KB a call JIT (AOT): JSON 7,240 → 5,112 (−29.4 %; −28.3 %), XML 10,803 → 8,765 (−18.9 %; −18.2 %), HTML 49,895 → 47,675 (−4.4 %); min JIT JSON 10.3 → 7.2 ms, XML ~11.9 → 10.4, HTML flat; Meridian pretty toggle 20× 53.4 → 51.1 MB JIT, gen-0 34–35 → 32–33. Corpus (3,094 files, 1.75 M lines, per token against the base): Dark+/Light+ change exactly step 14b's 2,388 lines / 9,128 tokens, then aa1e1841 takes back the 61 PowerShell member tokens (2,335 lines, 9,067 tokens; one `$script:` line stays); other themes 0; no JSON/XML/HTML line; states equal. Suite `-Pairs 2` JIT + AOT no regression, no allocation moved (captures d53e4384). `ThemeColourTests` (Dark+ for TS/JS keys, `new`, a C member, PowerShell members in .ps1 and a Markdown fence), `TokenizeBytesTests` 20–32 B a token; reverse edits fail; Syntax 94, Meridian 653, Junction 1,082, Vesper 903, Headless 1,501 pass; no golden changed. DECISIONS.md. |

## Landed, round 10

Moved from the ledger at round 12's survey (2026-11-12).

| Round | Commit | Candidate | Before → after |
|---|---|---|---|
| 10 | 330493de, 0fc9dac5 | a11y-selected-button-patch | The objection to 94c50951 with b9f8138d. A selected state is marked in place also for an element whose app-set `Role` is `Button` and that says selected or not both before and after (`element.Role is ListItem or Button`); an inferred button (`ButtonElement`, a clickable box), a button that starts or stops saying selected, tabs, radios and every other role still build a tree. Meridian map click, KB off / tree / UIA / AT-SPI, JIT: 60 endpoints 58.1 / 92.3 / 92.7 / 92.8 → 58.1 / 58.3 / 58.4 / 58.6; 600 81.5 / 343.6 / 343.9 / 344.1 → 81.5 / 81.8 / 81.8 / 82.0; 2,000 120.8 / 973.5 / 973.9 / 974.0 → 120.8 / 121.0 / 121.1 / 121.3; trees a click 1 → 0. A reader hears the same: ordered UIA raises and AT-SPI signals identical in all 90 reader-mode scenarios (Vesper 48, Meridian 30, Aperture 12); only the 9 map-click rows of 121 moved. Audit 0 STALE in 3,367, 0 WALK-VALUE/EVENT, fallbacks 83 (Junction 62 vs 61 with the rule reverse-edited: run-to-run; no Junction element reaches the clause). Suite `-Pairs 2` JIT + AOT 0/0, no allocation moved, all 67 a11y rows identical (captures 0fc9dac5). `A11yLeafPatchTests` +3 per bridge (a selected button patches; a Tab still builds; a button that starts saying selected builds; reverse edits fail 2/2); Core 5,067, Headless 1,505, Linux bridge 104, Meridian 653, Vesper 903, Aperture 356, Junction 1,082 pass. ACCESSIBILITY-PLAN.md, ELEMENTS.md. |
| 10 | 4c50dba0, 513d97aa, 4a4a863b, 1c08cd70, 1c63cab8, 02a98f58 | dotnet-kept-elements-hold-weakly + apps-refs-hold-last-view | The objection to 622cd1dd. (a) `KeptElements` entries are an internal `WeakElementRef` (a non-generic `WeakReference` implementing IRef, registered by an internal `Element.WithRef(IRef)`, repointed by PatchFrom): 0 managed bytes added a key (same 24 B object as `Ref<Element>`, plus one weak GC handle); `Made` 243.2 B a new key, 88.0 a known one, before and after. (b) Meridian empties `_respTabRef`/`_responseBodyRef` in a build with no response panel and `_urlRef` at each build's start; Aperture empties `_homeShelfCards` after Home's shelves and lets `_gridList` go in another view's build (height kept as `float? _gridViewportHeight`); Vesper's `OnAfterBuild` lets go of the cursor row and Brief's scroll view once unhosted (`_cursorRowL/R` is shared by all three modes; the offset is kept). Retained heap after the switch, full GC, KB JIT (AOT): Meridian 200 requests → History 2,364 → 1,027 (2,161 → 874); 25 requests 933 → 733 (773 → 585); a 239 KB response open → History 12,461 → 10,623 (12,263 → 10,476), held by the old view 1,852 → 5; Aperture Home 5×20 → Settings 1,528 → 1,013 (1,386 → 867), 8×40 1,994 → 1,180 (1,850 → 1,025); grid 600 → Settings 1,666 → 1,292 (1,539 → 1,163); Vesper Brief 400 files → Detail 1,825 → 1,406 (1,664 → 1,253), 3,000 2,646 → 2,214 (2,472 → 2,062); the old view dead after in every row. Bytes a key/build unchanged JIT + AOT. Suite `-Pairs 2` JIT + AOT 0/0, no allocation moved, A/A clean (captures 02a98f58). Retention tests per change (reverse edits fail; Vesper/Aperture also without the kept offset/height); Core 5,067, Headless 1,507, Meridian 654, Aperture 358, Vesper 904, Junction 1,082 pass. REACTIVITY.md "A ref into a view keeps the whole view", ELEMENTS.md §28. |
| 10 | 7aaf9ec5, a36a4ec1 | layout-wheel-latch-holds-removed-view | `WheelGesture` gets internal `Latched` and `Release()`; `NoteStructureForHover` → `NoteStructureChange`: at the end of a frame that changed the root's or an open overlay's children it releases a latched scroller `IsShownInWindow` rejects (before the hover early return); `RemoveOverlayAt` releases a latch inside the closed overlay and `SetRoot` one on the old root (a reused root has no Children flag). Retained KB after a switch, map wheeled, JIT (AOT): Meridian map 60 endpoints 1,122 → 841 (948 → 670), 600 4,314 → 1,815 (4,127 → 1,657), 2,000 14,283 → 6,052 (14,037 → 5,901), equal to the no-wheel walk; Aperture → Settings, grid 600 films 1,566 → 1,300 (1,430 → 1,164), Home 5×20 1,295 → 1,030 (1,158 → 894). Per frame: two null checks when nothing is hovered or latched; one O(depth) walk only in a frame that changed a tree while latched; 0 B. Suite `-Pairs 2` JIT + AOT: no allocation moved; AOT 0/0 both pairs, JIT pair 2 0/0, pair 1's 4 slower rows also in its A/A line (noise in the before run); 16 wheel rows within ~1 % (captures a36a4ec1). ScrollChainingTests +5 (each release reversed alone fails its test; the check after the early return fails the pointer-gone case); Core 5,067, Headless 1,512, Meridian 654, Vesper 904, Aperture 358, Junction 1,082 pass. REACTIVITY.md. |
| 10 | 95dd7a04, 6029a84d, 410aaebd, 6ed46217, fe607c18, f9459523, 8f3f2595 | apps-meridian-runner-rail-reads-every-request | (a) The Runner's rail counts its scopes from the scanned collection (no file read): KB a run JIT (AOT) 200 requests 1,799,085 → 189,878 (1,783,386 → 189,251), 50 123,095 → 19,258 (121,536 → 18,970); GCs at 200 107/19–22/2 → 11/1/1; rail 8,001 → 36.8 KB a build. An unreadable request file is now counted in "N req" / "Run · N req" but still left out of the run ("49 / 49" beside "Run · 50 req"; question 33). (b) Result rows on `KeptElements` keyed by request path, let go on a new run: 200 189,871 → 39,283 (−79 %; AOT 39,729), 50 −50 %, GCs 2/0/0; ~19 MB a run is the sends themselves. (b2) A result builds the Runner's results part alone (own revision): 200 39,286 → 24,302 (AOT 24,975), MeridianApp builds 202 → 2, part builds 404 → 4 plus 202 results-only builds; a run behind another view builds nothing there. All three: **1,799,085 → 24,302 KB a run at 200 (−98.6 %)**, GCs 1/0/0. (c) Chain sub-tab keeps chain nodes per scan, compared by reference: 80 URL keys at 200 requests 3,278 → 117 KB a key chained (−96 %), 2,919 → 74 unchained; CPU 13.5 → 1.3 ms JIT, 8.4 → 1.4 AOT; GCs 15/1 → 0; pixels and trees identical. Checkpoint walks (idle, start, results 1, n/4, n/2, n−1, end, a row expanded/collapsed; 50, 200, 50 with an unreadable file): element and a11y trees as 707dc91b and as a keep-nothing build; unreadable case differs only in the three counts. New suite rows `component/append a row to 200 rows built through the root, every row made` (0.921 ms, 1,494 KB/op) and `…, rows kept` (0.652 ms, 36 KB/op). Suite `-Pairs 2` JIT + AOT 0/0, no allocation moved (captures 8f3f2595). Tests (reverse edits fail): counts vs files incl. unreadable, n results n rows (135 without), window builds only at start and end (17 without), Chain reads once a scan (14 without); Meridian 658 + 4 skipped, Headless 1,512, Core 5,067 pass. REACTIVITY.md. |
| 10 | 0da59c76, 67abdaa3, c7e9e2c7, 771d5c25, 1960987a, aee17ce8 | apps-typing-builds-nothing-junction-aperture + apps-toast-gone-view-only + aperture-backspace-goes-back | KB a character JIT (AOT), elements, builds: Junction prompt over Changes 194.3 → 1.4 (192.9 → 1.4), 172 → 0, 5 → 0; over History 154.7 → 0.6; reword 332.8 → 1.0 (330.7 → 1.0), 320 → 0; add-repo folder 472.4 → 195.0 (468.9 → 192.6), builds 10 → 2, part builds 8 → 0 (the folder check's landing also `MarkViewDirty`: it had built the chrome a second time a character); MR filter 221.8 → 92.3, builds 4 → 1; Aperture issue reply 135.1 → 2.3 (134.5 → 2.3), 137 → 0; report message 99.9 → 0.9 (98.9 → 0.5); with a reader 1.1–2.9 KB, no tree. Toast flash to gone: Junction Changes 365.3 → 226.7 (369.8 → 231.7), part builds 8 → 4; Meridian 25 requests 270.4 → 212.2, 200 279.0 → 215.9; Aperture Home 148.5 → 90.1 (150.4 → 92.4). Bug (question 27 (a)): Backspace in an Aperture text field erases and stays; Escape and Backspace on the page still go back. 10 scenes (161 steps) identical as built, rebuilt and with a forced full build after each step, with and without a reader; equal to 5614fa54 but for the Backspace fix. Suite `-Pairs 2` JIT + AOT 0/0, no allocation moved (captures aee17ce8). Tests (reverse edits fail); Junction 1,085, Aperture 362, Meridian 659, Headless 1,512, Core 5,067, Vesper 904 pass. REACTIVITY.md (toast callback; three typing cases). |
| 10 | e0bf9e52, c549346e, 155fc173 | text-textarea-cluster-walk-whole-line | A searched row finds cluster ends only after its own start and only as far as its search reads, starting from the last end found or the nearest earlier spot between two chars below U+0300 (not CR LF); the search caps each probe lazily (no cluster count up front); one-char clusters skip the call; internal `ClustersByRow = false` keeps the whole-line walk as the reference. KB a key typing into a one-line 89k body, JIT ×2 identical (AOT within 0.4): Consolas emoji 1,216.8 → 192.4, mark 1,215.7 → 191.3; Segoe UI emoji 1,223.3 → 199.0, mark 1,221.1 → 196.7; ASCII/é unchanged. Open cold: 1 MB bundle one line + emoji 16,724.9 → 341.6, + mark 16,711.8 → 328.6, the bundle as is with one emoji 8,560.4 → 369.1; toc.html one line + emoji 16,686.7 → 304.5; index.json 6,179.8 → 4,132.5 (−33 %; warm 4,172.6 → 2,124.2). Rows: r9b6 corpora with 124,437 joiners (emoji, mark, ZWJ family, surrogate pair, space + mark, flags, Hangul, Devanagari, skin tone, keycap, lone surrogate, 40-emoji run), 3 faces/modes, 3,240 widths incl. 196 near-multiples, 42,599,160 rows: base hash = change in 20 of 20 runs, 0 widths differ from the in-build reference; layout hashes 7A18AF8DE8E05271 and F09E9038726E4BD6 unchanged. New suite row `input/type in a one-line JSON body with an emoji`: JIT 2.173 → 0.917 ms (−58 %), AOT 2.256 → 0.910 (−60 %), 1,216.1 → 191.7 KB/op; nothing else moved ×2, A/A clean (captures 155fc173). TextAreaClustersTests Core 4 + Headless 3 (4 reverse edits fail); Text 293, Core TextArea 80, Headless 1,515, Meridian 659, Vesper 904, Junction 1,085; Fedora Headless 1,354, Core TextArea 80 pass. |
| 10 | 98f0dd33, d1bd0645, 142cc908, 191a5ea2, 4277660b, d0e40b28 | apps-vesper-sync-cursor-rebuilds-rows + vesper-sync-cursor-reveal | (a) Sync's rows take their place from the build's loop; (b) Sync keeps its rows (`KeptElements`) and a cursor key moves the ring on live rows, no build; (c) approved (question 29): a cursor key scrolls its row into view. KB a key AOT (JIT), 80 Down/Up keys: 60 files (40 rows) 453.7 → 0.4 (422.6 → 0.4); 300 files (200 rows) 2,568.5 → 0.4 (2,054.2 → 0.4); 3,000 files (2,000 rows, 18,086 elements) 81,102 → 0.4 (47,962 → 0.4); (a) alone 300 → 1,716, 3,000 → 16,444. Builds a key 1 app + 2 parts → 0; GCs per 80 keys at 3,000 files 451/262/66 → 0/0/0 (AOT); min a key at 3,000 32.2 → 1.7 ms JIT ((b) alone 1.22; the reveal draws the rows a scroll brings in). With a reader 0.9–1.0 KB a key, 0 trees; the cursor row's selected state is now told (the row's Button role set by the app). Reveal: after 40 Downs the ringed row is inside the view (719–743 of 111.9–743, scroll 352.9; before 1047.9–1071.9 at scroll 0, off screen). New suite rows `component/cursor key over a plain 200-row list built through the root, every row made` / `…, rows kept`: 1,607 → 50 KB/op, 1.08 → 0.80 ms JIT, AOT within 1 %. Suite `-Pairs 2` JIT + AOT 0/0, no allocation moved, A/A clean (captures d0e40b28). SyncCursorTests 8 (pixels, tree, colours, rings, reader tree vs a keep-nothing build; Show equal on/off, Space, rail and row clicks, rescan, a fallback build; 5 reverse edits fail); Vesper 911 + 4 skipped, Headless 1,515, Core 5,071 pass. REACTIVITY.md, ACCESSIBILITY-PLAN.md. |
| 10 | 862288ba, 4f1c3fd0, 2f898584 | apps-junction-diff-rows-keep-width + apps-junction-view-only-clicks | (a) The width stays in the diff's height shape only while rows wrap or the review is on: split drag 159.3 → 42.0 KB a move (AOT 157.2 → 41.2), elements unmounted 127 → 0, rows made 14 → 0, render 119.5 → 2.2; 4 px resize 32.1 → 20.3 (AOT 32.0 → 20.4); History unchanged. (b) `MarkViewDirty` at every listed site plus the MR search key; part builds a click 4 → 0 in Changes, 3 → 0 elsewhere; KB a click JIT (AOT within 3): staging line 306 → 169, hunk 306 → 170, Clear 296 → 159; dialog open 208 → 71, Escape/Cancel 177 → 40 (a confirm keeps the full build); popover Escape 177 → 40; search keys History 138 → 14, Branches 163 → 40, Tags 157 → 34, Files 168 → 44, MRs 255 → 126; folders Files 187/305 → 63/181, Commit tab 192/200 → 68/76; MR filter Escape 256 → 126. 150 scene steps (widths, pan scrolled and clamped, split, wrap on/off, drag, review, every site, a confirmed new-branch prompt, the MR filter): pixels, reader tree, focus, caret, pan, dialog/popover state identical base = a = b with and without a reader (each side differs from its own forced full build in the same 67 steps on base too: the pan's stale viewport and a tooltip). Suite `-Pairs 2`: no allocation moved; AOT clean; JIT one different slower row per pair with a clean A/A: noise (captures 2f898584). `DiffRowKeepTests` +2 (186 / 5 rows made under a reverse edit), `ChromePartTests.ViewOnlyClicks_BuildTheViewAndNoChrome` (each of nine site groups reverted fails); Junction 1,088, Headless 1,515, Core 5,071 pass. REACTIVITY.md. |
| 10 | 6259c51f, 6946643e, e63d4366 | a11y-focus-find-down | `MoveA11yFocus`, `NotifyPendingA11yFocus` and `Announce`'s lookup find the node with `FindNodeDown` (the element's ancestors), the whole-tree walk only when the path finds nothing; the window keeps the focused element by reference (dropped on `SetRoot` and client detach); internal counter `AccessibilityFocusNodesVisited`. Nodes looked at a focus move: Meridian Tab at 2,000 endpoints (6,073 nodes) 6,072 → 55, 60 endpoints 252 → 55; Vesper Tab 118 / 233 / 225 → 23; Aperture cursor keys 56–115 → 49–76; Junction Tab 93 → 47; a move into an overlay opened in the same handler still falls back (~607 → 248–306). Meridian at 2,000, real UIA, key handling, JIT ×2: min 128.0 / 128.8 → 109.7 / 111.5 µs. New suite rows `a11y/tab among 10 fields after 2,000 rows, UIA` / `AT-SPI`: JIT UIA 0.497 → 0.490 ms min (build 0.168 → 0.148), AOT 0.557 → 0.534 (0.188 → 0.157); AT-SPI build 0.121 → 0.106 JIT, 0.144 → 0.134 AOT. Suite `-Pairs 2` JIT + AOT: none slower in both pairs, no allocation moved (captures e63d4366, timings in its body). Event streams identical in all 129 scenario-modes (Meridian, Vesper, Aperture, Junction; dialog, context menu, popover mounted and focused in one handler, removed row, an ancestor turning semantic (the fallback), list rows, an announcement); KB a step unchanged (one-time ~0.2 KB chain list growth). Audit 0 STALE/WALK-VALUE/WALK-EVENT, fallbacks 83 → 80. `A11yFocusMoveTests` +2 (≤ 22 nodes a move, 4,004 reverted; the fallback tells the bridge); Core 5,071, Headless 1,517, Linux bridge 104, Meridian 659, Vesper 911, Aperture 362, Junction 1,088 pass. ACCESSIBILITY-PLAN.md. |
| 10 | 9cd1c9cd, 078ca93a, 8fba8f7c, d3c2f024, 6572a2a0 | a11y-container-name-in-place | A renamed node with children is walked in place, its children carried over (`CarryChildrenOf`, `AdoptChildren`; the observer routes the change to the walk with `_a11yWalkDue`); a node made again is walked like any node (a leaf that gains children gets them, one that now takes its text loses them; `mustBeLeaf`/`MayChange` gone). Vesper navigation KB tree / UIA / AT-SPI: Detail 1,000 453.0 / 542.0 / 675.7 → 322.6 / 411.6 / 556.9; Brief 1,000 453.1 / 492.5 / 537.0 → 336.2 / 375.6 / 420.3; Thumbnails 1,000 356.7 / 374.4 / 393.1 → 249.9 / 267.6 / 286.2; at 60 files −8…−11 %; trees a navigation 1 → 0; bridge-off within the probe's spread. Junction's Commit count (stage/unstage a file) 670.4 / 675.4 / 678.9 → 622.5 / 627.6 / 631.1, trees 2 → 0 a step. Event streams identical in all 135 scenario-modes; stale checks 0. Audit, all seven suites: fallbacks 80 → 10 (Junction 58 → 1, Vesper 11 → 0, Headless 11 → 9; 078ca93a alone left 73, Vesper archive path buttons gaining an icon); 0 STALE/WALK-VALUE/WALK-EVENT. New suite rows `a11y/rename a pane over 1,000 rows, UIA` / `AT-SPI` (d3c2f024: each step also sets the title the pane shows, since a step that draws nothing makes the suite exit 1): 259 → 0.2 KB, JIT UIA min 0.575 → 0.520 ms, AOT AT-SPI 0.770 → 0.604; suite `-Pairs 2` JIT + AOT 0 slower, only these rows' bytes moved (base 375146d0, 9cd1c9cd's tree with the fixed rows; captures 6572a2a0). In-place scenes (group renamed, renamed with rows changed, nested groups, named scroll view, overlay panel, a tab named by its label, a button gaining/losing an icon) tell what a build tells with 0 trees through the recording bridge, AT-SPI and UIA; AT-SPI keeps its objects, UIA leaves no wrapper on the old node; reverse edits fail. Core 5,072, Headless 1,539, Linux bridge 104, Meridian 659, Vesper 911, Aperture 362, Junction 1,088 pass. ACCESSIBILITY-PLAN.md. |
| 10 | 20a35489, a7b1329e, c391a54f | apps-meridian-map-virtual-list | The Discovery map is a `VirtualList` of item rows (the column's padding and gaps became row margins; `RowHeights` takes heading heights from `TextMeasure`); a click sets the list's `SelectedIndex` through its ref and the endpoint detail is a `Part` of its own (no window build). 60 / 600 / 2,000 endpoints, before → after: elements 321 / 2,481 / 8,109 → 203 / 210 / 210; hit visits a hover move 77.5 / 617.5 / 2,046 → 42.5 / 40.5 / 40.5; a wheel notch 64.6 / 602 / 2,030 → 33.7 / 29 / 29 hit visits, culls 36.5 / 579 / 2,007 → 4.9 / 5.1 / 5.1; culls a drawn frame → 3–4 (0 B); a click JIT 54.8 / 77.3 / 124.0 → 22.2 / 22.2 / 30.6 KB (AOT the same within 0.3), hit visits 226 / 1,847 / 6,131 → 121 / 116 / 116, `ZScans` 76 / 616 / 2,048 → 0 / 0 / 3.7, layout marks 123 / 663 / 2,098 → 24 / 24 / 31, builds 1 → 0; the map's elements 271 / 2,488 / 8,230 → 163 / 169 / 185 KB; AOT heap with the map shown 981 / 4,167 / 14,315 → 890 / 1,220 / 3,982 KB, after leaving 713 / 1,707 / 6,109 → 711 / 1,046 / 3,766; AOT click min 0.710 / 0.849 / 1.577 → 0.721 / 0.720 / 0.732 ms. Worse: JIT click at 60 endpoints ~+14 % (1.17 → 1.33 ms: a selection move in an item-row list lays out every realized row again, 869 measure calls vs 113; AOT within 1.5 %; → Waiting); a wheel notch 0.1 → 7.4 KB (the 1.5 rows it scrolls in; time flat). Reader: every line a ListItem named as the row was (**was a Button: question 34**); items served on demand at 2,000; an off-screen row reached by the reader's scroll, invoke/select selects it; a click with a reader 56.6 / 80.1 / 119.3 → 19.4 / 19.4 / 19.5 KB, no tree; event streams the same but for the role (and served ids at 2,000). Pixels identical but one hover tint (after a long wheel the row under a still pointer is tinted at once: the hover re-hit); two endpoints with the same method and path ("get"/"GET") no longer both show selected. Suite `-Pairs 2` JIT + AOT: no allocation moved, JIT pair 1's one slower row also in A/A, AOT clean (captures c391a54f). New tests (reverse edits fail): rows on screen however long the map, a reader reaches a row off screen, a click moves the selection with no build; Meridian 662 (HttpEngineTests' stalled-server timeout failed once under load, passed 3× alone), Core 5,072, Headless 1,539, Linux bridge 104 pass. ELEMENTS.md "A scroll view of rows becomes a list", REACTIVITY.md. |
| 10 | 6a7cd7e7, a583ec64, cedbe2b3, 2e6a3646 | syntax-markdown-loads-every-grammar | Approved route (question 30 (c)). A Markdown text gets a registry holding only the grammars it can reach (fence info strings: 52 fence rules, 193 terms mirrored from the grammar; '<' or '&' for HTML; `---` for YAML; up to 4 registries kept, cleared on `SetTheme`); shell heredocs, Ruby heredocs and `__END__`, F# `///` and `(**`, HTML `<style>`/`<script>`/on-event attributes scanned the same way; the grammar walk no longer boxes enumerators (3,590 → 37 KB over 78 grammars). Kept KB after the first file, full GC, JIT (AOT within 10): 3-line .md 29,446 → 1,310 (−95.6 %; allocated 82,873 → 3,345); no fences 29,499 → 1,340; 1 fence 29,485 → 1,658; 3 fences 29,605 → 3,930; 18 fences 30,513 → 21,372; repo README.md 29,742 → 4,014; a fence in every language 31,560 → 31,604 (allocated +0.4 %); .rb 29,315 → 1,030, .sh 29,179 → 600, .fs 29,227 → 559. First call README 155 → 58 ms JIT, 121 → 38 AOT; 3-line .md 119 → 9 JIT, 91 → 2.7 AOT; worst case (every language) +0.5 % AOT, +3.7 % JIT (first-use compile). Apps, retained after a full GC: Junction Files showing README.md 31,889 → 6,138 KB JIT (31,745 → 5,992 AOT); Vesper preview of README.md +30,612 → +4,868 KB. Colours: round 9's corpus (3,110 files tokenized, 1,758,209 lines + edge texts) on all 21 themes, 0 lines differ; TokenizeDiff equal on 81,086 lines, SpansForLanguage on 534 fences. Suite `-Pairs 2` JIT + AOT 0/0, no allocation moved (captures 2e6a3646). EmbeddedLanguageTests 10 (tables pinned to the grammar files, scan = each fence rule's expression on 255,024 lines; reverse edits fail); Syntax 104, Junction 1,088, Vesper 911, Meridian 662, Headless 1,539 (goldens) pass. Still shared: Typst (57 grammars), Julia (9.2 MB), PHP, Razor, HTML files. |
| 10 | f9094bf7, c9e36012, e8dd7e59, f00f5a37, 0ccd9977, 922e3bd3, 02b5b232 | junction-diff-pan-viewport + apps-pane-drag-sets-size | (a) Bug: after a build or a resize Junction reads the laid-out diff list after the frame and gives the pan its viewport; HorizontalPan's thumb follows a viewport assigned while the bar is shown (no API, no extra build a resize): one sideways wheel turn at start reaches 361 → 963 of 963 px; after resizes 967/1103, 1103/1203, 1203/1303, 963/1403 → all reached; thumb at start 655.7 → 351.6 px; a 4 px resize 20.3 → 20.4 KB, one extra layout-and-paint frame while the bar shows. (b) A splitter drag sizes the live pane through a `Ref` + `MarkLayoutDirty()` and builds on press and release only (and on a move while the diff wraps, a review is open, or an offset clamps). KB a move JIT (AOT): Meridian 2,000-line body 38.8 → 2.5 (38.6 → 2.5), no response 10.9 → 0.1, pane at the bottom 36.4 → 0.1; Junction Changes split 42.0 → 2.4 (41.2 → 2.4), Commit split 65.2 → 5.5 (64.1 → 5.5); part/window builds a move 1 → 0; the pane follows the pointer exactly. Vesper and Aperture have no splitter. 157 steps compared in-process with a forced full build (every diff row remade): pixels, reader tree, elements, focus, sizes, pan, 0 differ with and without a reader (before (a), 67 of 125 Junction steps differed). Follow-ups: the new refs let go in builds that don't show them (0ccd9977, 922e3bd3). Suite `-Pairs 2` JIT + AOT 0/0, no allocation moved, A/A clean (captures 02b5b232). New tests (DiffScrollTests, HorizontalPanFollowTests ×2, Junction PaneSplitterTests, Meridian ResponseViewerTests; reverse edits fail); Core 5,072, Headless 1,541, Meridian 664, Vesper 911, Aperture 362 pass; Junction 1,089–1,090 of 1,091 (flakes on base too: → step 13b). REACTIVITY.md, ELEMENTS.md, LAYOUT.md. |
| 10 | dbd1a7d2 | junction-view-only-tests-settle (tests) | Cause: on Windows a folder made by TempRepo's copy reports a change the first time anything lists it, so the app's first `git for-each-ref` set off "refs\heads changed" in 25 of 25 fresh copies and the watcher reloaded ~300 ms later inside the counted window (chrome 14 → 21, data generation 0 → 1). `CopyTree` lists every folder of a copy before any watcher exists (0 of 19 copies report after; `FixtureQuietTests` fails 3 of 3 without it); `HostedOnGitLab` settles after the GitLab mark; `ViewOnlyClicks` waits for the watcher's report of its own write. 20 fresh runs each with 28 busy threads: `AFolderOrFilterCharacter` 3/20 (+2/20 instrumented) → 0/20; `ViewOnlyClicks` 0/20 → 0/20 (step 13's ~1 in 4 not reproduced here). Reverse edits of steps 5/8 still fail. `ReviewTests.TheKeyboardReachesTheCommentAgain` left (a different flake: nothing focused after a Tab). Junction 1,092 ×2 (one earlier run 1,091 + that flake), Headless 1,541, Core 5,082 pass. Tests only. |
| 10 | 5154a3e3, 1f6222b3, b7543278, 4e39ed4d, 70c4e045, 90827cc4 | vesper-brief-scrollbar-columns | Approved (question 28 (a); public API). **Public `ScrollViewElement.UserScrolled` (`Action?`)**: "Called after the user moves this view's offset: the wheel, the scrollbar (a track click, each move of a thumb drag), the autoscroll (the middle button held, a selection held past the view's edge) and a VirtualListElement's own scroll keys"; once per move that changed the offset, last in each path; code scrolls (setters, `ScrollBy`, reveals) and moves handed to a `SidewaysScroller` raise nothing; `PatchFrom` carries it; the window's autoscroll goes through an internal `ScrollByUser`; `ScrollEvent` unchanged (scope wider than the brief: question 35). Vesper: Brief listens to `UserScrolled` and makes the columns it scrolls to; returns from another view at the start with columns made for the start (question 36); a folder that fits its pane has nothing to scroll (`FlexGrow` on the content made it ~1.7e38 px wide at 60 files). Blank columns in view, headless 1240×820: track click 400 files 4 of 4 → 0 (0 → 1 build); bar walk 400 / 3,000 / 60 files 15 / 22 / 22 → 0; autoscroll 182 frames 139 / 139 / 111 → 0; return from Detail, Thumbnails, viewer 17 / 17 / 0 → 0; wheel builds 25 → 4; steps not matching a full build 30 → 0 at 400 and 3,000. Brief KB a key Down 5.0 → 4.9, Up 5.2, 12 builds; 3,000 files 6.07, 105 builds. step-ab `-Pairs 1` JIT 0/0, no allocation moved (captures 90827cc4). UserScrolledTests 9, BriefScrollColumnsTests 4, BriefReturnTests 4 (reverse edits fail); Core 5,072, Headless 1,550, Vesper 919, Junction 1,092, Meridian 664, Aperture 362 pass; docfx `--warningsAsErrors` 0. ELEMENTS.md. |
| 10 | 44b24450, 3a55498c, 786de641 | vesper-brief-return-offset | Approved (question 36 (b)). Framework, no new API: while a view has no viewport or no content on an axis, setting `ScrollOffsetX`/`Y` keeps the value (≥ 0) and reads it back; the layout pass applies it once both have a size, clamped, before any held reveal, raising no `UserScrolled`; a later set replaces it, `ScrollBy` adds to it; user input never holds an offset (private `MoveOffsetX/Y`: wheel, bar, autoscrolls, VirtualList keys); `ScrollRangeIntoView` reveals from the held offset, `ScrollRangeIntoViewHorizontal` does nothing before a width; VirtualList's content is its row height. Callers checked (every reveal in Junction, Meridian, Aperture, CommandPalette, Inspector, Vesper; autoscroll carry-over; UIA scroll; a11y horizontal reveal; Locator; PerfSuite); one needed a guard (`ScrollBriefToCursor` before layout). Vesper: leaving Brief stores offset, cursor and result set (`PaneTab.BriefLeft`); the build that makes the new scroll view sets it and builds those columns (`BriefOpenAt`); a cursor moved while away is revealed with the least move; `NavigateTo` clears it. Return walk at 60/400/3,000 files × mid/end × cursor/bar × Detail, Thumbnails, viewer, diff, sync: back at the offset and cursor left 20 → 60 of 60, cursor shown as left 40 → 60 of 60, blank-column steps 0 → 0 of 138, steps differing from a full build 0 → 0; the return build at 400/end 596 → 459 KB. step-ab `-Pairs 1` JIT 0 slower, no allocation moved (captures 786de641). ScrollViewElementTests +6 (replaces `ScrollOffset_ClampsToZeroWhenNoContent`), ScrollOffsetBeforeLayoutTests 3, BriefReturnTests 14; reverse edits fail; Core 5,088, Headless 1,553, Vesper 929, Junction 1,092, Meridian 664, Aperture 362 pass; docfx 0 warnings. ELEMENTS.md §6, REACTIVITY.md. |

## Landed, round 11

Moved from the ledger at round 13's survey (2026-11-12).

| Round | Commit | Candidate | Before → after |
|---|---|---|---|
| 11 | 584d9126, cda5e66b, bcd10942, 0e6bbd4c, 40b3c332, 26589122 | dotnet-11-upgrade (the user, 2026-11-11) | Everything targets .NET 11: one `HultUITargetFramework` (net11.0) in Directory.Build.props used by all 102 projects; a new `global.json` (SDK 11.0.100, latestFeature) that every workflow's setup-dotnet reads; installer, workflow and script publish paths; `wsl-test.sh` exports `DOTNET_ROOT` from the dotnet on PATH; guides and the two skills name .NET 11; `step-ab.ps1 -BaseSdk` and per-side target framework for the AOT wrapper. Fix found by the measurement (40b3c332): .NET 11's optimized JIT boxes `HashCode.Add<T?>` in `TextPipeline.MetricDigest`'s loop (2–3 × 24 B a metric span on every styled layout; 12 JIT rows' allocKB up, styled wrap 74.8 → 225.7 KB) — plain values now, test fails on net11 with the old code (72 B a call). Measured 592064c6 on SDK 10.0.300 / net10.0 against the tree on SDK 11.0.100 / net11.0, whole suite (230 rows), 2 pairs: JIT 0 slower / 0 faster, A/A 0/0, allocKB down on 2 rows (dropdown 38.4 → 36.8, wheel 4.4 → 4.2); AOT A/A 0/0, 2 slower (long TextArea document +13–15 %, wrapped TextArea resize +11 %; → Waiting dotnet11-aot-textarea-long-document), highlighted JSON −15 %; idle 0.2 passes/s, the 17 zero-KB rows still 0. AOT app walks (69 × 2): geometric mean 1.000, KB a key +0.3 %, none > 5 % (Vesper thumbs +4.8 %), builds equal, GCs gen0/1/2 123/17/8 → 121/15/8. Start-up (42 guarded launches, 0 foreground takes): Junction median 258.8 → 255.3 ms, Vesper 280.9 → 275.6, the others ±9 ms; working set flat (Junction 105.5 → 105.6 MB, Aperture 116.3 → 116.2). Exe sizes +0.2…+1.6 % (Junction 23.87 → 24.03 MB). Warnings: build 367 → 359 (SDK 10's ILCompiler NU1903 gone), AOT/trim 0 → 0 (Aperture's Kiota IL2104 1 → 1), docfx 0. Tests: Windows 30 projects, round 10's counts + 1 (Meridian's stalled-timeout flake failed both full runs → Waiting); Fedora 22 projects, 0 failures (Vesper zebra tint once, then 10/10); UiTests 130 pass (2 LiveResizeFrameTests fail in the full run on .NET 10 too → Waiting); mpv 29/29. Harness in this session's scratchpad `r11u\`. |
| 11 | 5e439ac8, 187e981b, 297ccb22, 526e5da2 | text-word-cache-own-table + text-itemize-extends-below-marks (+ text-itemize-primary-glyph-per-char declined) | The objection to cda5e66b. (a) The word shape cache is a `WordCache` of its own (chained buckets, index-linked LRU, LruCache's rules kept) instead of `Dictionary` + `AlternateLookup` + `LinkedList`, which ILCompiler 11 no longer devirtualizes: AOT micro-probe 37.5 → 14.4 ns a lookup (ILC 10: 30.1 → 14.5); bytes kept a word 125.3 → 52.0 (−0.58 MB a pipeline, 8,192 fewer objects), allocated filling 166.6 → 104.0. The width cache stays (595 lookups a step, ~7 µs; DECISIONS.md). (b) `FontItemizer.Extends` skips `GetUnicodeCategory` below U+0300 (identical results, every code point swept). (c) A mask of the primary face's ASCII measured slower by 2–10 % (87 % of 116,260 asks a step repeat; DECISIONS.md). Whole suite, base 90d5070a → 187e981b, 2 pairs, min: AOT open a long document 3.924 → 2.657 ms (−32 %, 23 % below .NET 10's 3.466), wrapped resize 3.317 → 2.351 (−29 %), richtext/open −23 %, wrap 150 −21 %, 0 slower, 9 and 8 faster, A/A 0/0; JIT open 2.795 → 2.204 (−21 %), resize −20 % (pair 2's 8 a11y rows +12–18 % re-run alone: 0 slower, noise). allocKB 11 rows down, 3 up by the table doubling while it fills (section walk 11.8 → 13.0; 11.7 at full size); steady 0 B. AOT samples in the line walk 36,453 → 22,936; lookup cluster 29.8 → 20.2 %; write barriers 2,487 → 111. Corpora unchanged (48k 7A18AF8DE8E05271, 240k F09E9038726E4BD6). Text 302, Core 5,078, Headless 1,553, Vesper 929, Meridian 664, Junction 1,092 pass; WordCacheTests 8 (one a 20,000-op comparison with LruCache), the Extends sweep. |
| 11 | a3a3742e, 5ecf5835, c77ba234, 1e9258d9 | tests that fail by clock or order (meridian-stalled-timeout-early, uitests-liveresize-order, uitests-workareas-before-dpi-aware, meridian-history-test-midnight) | Not perf. (a) Meridian's stalled-timeout bound is 400 − 17 ms (TimerQueue's interrupt clock fires up to one 15.625 ms step early against a Stopwatch, on .NET 10 too): 30/30 under 24 busy threads; the other lower-bound timer tests already have a step of slack. (b1) `GpuImageSourceGLTests` lets its image source go; both LiveResizeFrameTests assert `!GpuFrameSink.MaySignalOnlyByPosting` first (new `InternalsVisibleTo HultUI.UiTests`): both classes in one run 5/7 → 7/7, a leak now fails on a named message. (b2) one shared `Monitors.WorkAreas()` sets the thread per-monitor aware first (unprovable with only the 100 % monitor; 13 tests pass). Guard: handed back 0, never fired. (c) Meridian's History reads `_app.Time.GetLocalNow()` in all 11 places; its tests run at a fixed local noon (Fixtures/HistoryClock); new `JustAfterMidnight_TodayIsTheAppClocks` fails under a reverse edit (3 of 47). Full Windows suite 30 projects 0 failed (Junction 1,092, Vesper 929, Meridian 665, Core 5,078, Headless 1,553, Skia 387, Text 302, Aperture 362); Fedora cross-platform slnf 0 failed; Meridian.Tests alone on Fedora 1 of 669 (NarrowEditorLayoutTests, fonts, fails on the base too → Waiting). |
| 11 | 7d46f48a, e40b7d83, d225ec80 | layout-scroll-forced-height-measure (+ layout-audit-padding-border) | (audit) `HULTUI_LAYOUT_AUDIT=<dir>` (internal `LayoutAudit`, ENVIRONMENT.md): after each outermost pass the tree is laid out again from scratch and every differing box logged, padding, border and margin included. (change) `ScrollsDown` in `LayoutEngine.MeasureSize`: a column with `OverflowY == Scroll` measured at a forced height reuses its unforced measurement at that width (not grids, percentage or min/max heights, aspect ratios); the sideways mirror had 0 calls anywhere (DECISIONS.md). MeasureSize a Meridian map click 869 → 245 (60 endpoints), 941 → 257 (600), 943.9 → 259.9 (2,000), rows flex-measured 912 → 152; suite 49 rows down (6 halved: worker tick 162 → 56, selection walk 407 → 181, key press 191.8 → 91.1), 12 up by 1–2; Junction commit Down 85.5 → 17.3, branches 97.5 → 46.3, files search 518.8 → 261.8; Vesper same names 141.3 → 81.4. Map click time (JIT, idle-gated, alternated ×2, best min) 1.233 → 1.033 ms (−16 %) at 60, −16 % at 600, −19 % at 2,000 (undoes round 10 step 11's +14 %); step-ab whole suite JIT and AOT 0/0, A/A 0/0 (layout phase −5…−20 % on the halved rows, a small share of their frames). Audit across all test projects: 14,833 differing of 4.52 M boxes with the change, 14,843 with it off, the same kinds (VirtualList rows laid out as roots, stale spacers, held-row gaps, test mutations); a deliberate fault gave 6,010 on Core alone. Pixels and map hashes identical. Core 5,081, Headless 1,553, Junction 1,092, Vesper 929, Meridian 665, Aperture 362, Reel 51, Fluent 34 pass; `ScrollForcedHeightMeasureTests` (13 measurements instead of 1 under a reverse edit). |
| 11 | 81bda29a, 99a9915d, 1c7abb1b, ec5cd528, 306a8627 | apps-refs-hold-last-view-rest | Retained KB after a full GC with the other view shown, JIT (AOT): Aperture `_cursorCard` emptied in OnAfterBuild once its card left the window (IsHosted): Home after 3 moves → Settings 1,212 → 948 (1,213 → 951), grid 600 after 5 moves 1,485 → 1,221 (1,517 → 1,239) — the menu key in Settings now passes on instead of opening a menu for a card of the view left; Meridian History empties `_historyListRef`, `_historyFieldRef`, `_historyArchiveRef` in builds that show another view (the archive part rebuilds on a new host when History returns): 200 sends → Requests 1,101 → 784 (1,109 → 793), 2,000 → 1,495 → 1,178, → Discovery 1,115 → 799; Vesper `_thumbVListL/R` let go in LetGoOfLeftViews, height kept as `_thumbListHeight`: 400 files → Detail 1,510 → 1,232 (1,518 → 1,250), 3,000 2,213 → 1,935. Every old view dead after the switch; path search on 11 switches: no holder left. Bytes a key, a build and an idle frame identical. Suite JIT pair 1 6 rows slower, pair 2 0 (noise), AOT 0/0, A/A 0/0, no allocKB moved. Tests +1 an app (each fails reverted): Aperture 363, Meridian 666, Vesper 930, Junction 1,092, Headless 1,553. REACTIVITY.md: a ref holds its view even unread; a ref a part's build sets must not be emptied in every build. |
| 11 | 6aebcfd6, 43a306c6 | a11y-item-rows-offscreen-label (question 38: yes) | The objection to 20a35489. On an item-rows patch the list drops each kept label whose item changed or is past the end; when such an item has no row the patch makes again, it sends a Name change, so the frame walks in place (rows made again keep their old path — the first version's walk on on-screen changes made Junction's Branches checkout fall back to a full build). Meridian, an endpoint seen again off screen: stale frames 90 → 0, walks 0 → 1 (Name ×1), 0 trees, 2,242.1 → 2,218.6 KB; on screen unchanged. Audit, 7 suites: STALE 1 → 0, WALK-VALUE/EVENT 0, fallbacks 10 → 10, walks 7,010 → 7,050. Suite AOT 0/0 both pairs; JIT pair 2 one row (+17 %, the A/A shows −15 %: noise); no allocKB moved. `AChangedItem_IsToldToAReader_OnScreenOrNot_WithNoTreeBuilt` (fails reverted); Core 5,081, Headless 1,556, Accessibility.Linux 104, Vesper 930, Meridian 666, Aperture 363, Junction 1,092 pass. ELEMENTS.md. |
| 11 | 9c584d26, 2e42a707 | apps-meridian-body-formatted-again (question 39: yes, the last 4) | Meridian keeps the last 4 finished bodies (text and colour) by tab, response and pretty/raw, least recently shown out first; dropped when a send or the Runner's "open response" replaces the tab's response, the tab closes, another workspace opens, or `Application.Theme` changes; closing a tab also lets go of its body on screen, the find bar's binding and the loaders' last values. Tab switch HTML + JSON, all threads: to HTML 51,144 → 249 KB (AOT 52,277 → 249), to JSON 6,252 → 183; UI 316 → 214; builds 6 Part + 1 → 4 Part + 1; GCs 34/5/1 and 35/9/2 → 0/0/0; XML 10,839 → 230. Pretty/raw toggle AOT: HTML 27,375 → 89, XML 6,022 → 78, JSON 5,933 → 40; Part builds 2.5–3 → 1; GCs → 0. Typing unchanged. 4 large pretty bodies kept: 4,394–4,641 KB; all freed after closing the tabs. First frame after a switch back is the coloured body (images `r11b6\png\`, sent to the user); settled frames identical. Suite 0/0 JIT and AOT, A/A 0/0. `KeptResponseBodyTests` 8 (each fails reverted); Meridian 674, Headless 1,556 pass. |
| 11 | 9b4d0037, 116ffda3, 509677e7 | reactivity-meridian-map-list-draws-selection (question 40: images first, then (c)) | **Public `RowHighlight.BorderThickness`** (`Thickness?`, init-only, null by default): a per-side ring width, drawn as a box draws a per-side border; the one-width form unchanged (same constructor and Deconstruct, no new overload). The map list draws its selection (Raised fill, Radius1, the 2 px accent — on the **top** edge: `Thickness(2,0,0,0)` is Top, Right, Bottom, Left; the survey misread it as left) and hover. Images base vs after (rest, sel3-hover6, sel3-hover3, sel8-hover3 at 600 endpoints) byte-identical; pixel hashes after 8 clicks identical at 60/600/2,000 over 4 runs. Walk a key at 600/2,000, JIT: 30.6–31.2 → 22.0 KB (−28 %), render 8.4 → 0, rows made 2 → 0, layout visits 70.3 → 20.3, measure misses 49.9 → 37.0; AOT 36.6 → 28.0 (−23 %). Click, idle-gated JIT: 600 endpoints 22.1 → 13.6 KB, min 1.08 → 0.95 ms (−12 %); 2,000 min 1.15–1.24 → 1.01–1.02 (−11 %). Reader tree and events identical (4,071 lines). Suite no allocKB moved, AOT 0/0, JIT one row each way in single pairs (noise). Core 5,084, Headless 1,558, Meridian 674, Vesper 930, Junction 1,092 pass; a public-API test, a per-side pixel test at 1× and 1.5×, `AClickMakesNoRow_HoweverLongTheMap`. ELEMENTS.md; docfx 0 warnings. |
| 11 | dfe03789, 4b301fe7 | syntax-merged-theme (question 26: yes; colours change on purpose) | `MergedOptions`/`MergedTheme` fold a theme and the file it includes into one theme (included rules first, the theme's own after, its GUI colours on top); `RootedOptions` wraps the merged theme (the PowerShell/Less rule still last); a theme with no include is handed over unchanged. Three of 21 themes include another (Dark+, Light+, and High Contrast Light, which the brief missed: 0 lines change). Round 9's frozen corpus (3,094 files, 1,759,787 lines) token by token against the VS Code emulation: Dark+ 974,248 → 0 lines differ (JSON/JSONC/CSS keys #4EC9B0 → #9CDCFE; 13,108 `this`/`self`/`base`/`super` tokens #9CDCFE → #569CD6), Light+ 974,478 → 0, the other 19 unchanged; tokenizer states identical. Still differing from VS Code, out of scope: Monokai 166,353, Quiet Light 63,784, Red 17,264, Dimmed Monokai 6,870 lines (parent-scope rules TextMateSharp never applies). No golden changed. Dark+ load 1.67 → 1.59 ms, 4,519,568 → 4,277,080 B; a further registry 387 → 140 KB (the theme file read once a load); tokenize bytes identical. Suite no allocKB moved; three single-pair slower rows outside Syntax (noise; a stray `find.exe` held a core busy during the timings). ThemeColourTests +7 (6 fail reverted; the no-include case covers all 18); Syntax 111, Headless 1,558, Meridian 674, Junction 1,092, Vesper 930 pass. 30 before/after images (`r11b8\png\`), six sent to the user. DECISIONS.md, THEMES.md. |
| 11 | cdd81053 | tokenize-diff-public (question 10: yes) | **Public** `SyntaxHighlighter.TokenizeDiff(string path, string? oldText, IReadOnlyList<LineRange> oldShown, string? newText, IReadOnlyList<LineRange> newShown, int maxLines, CancellationToken cancellationToken, TimeProvider? clock = null)`, `readonly record struct LineRange(int First, int Last)` (from 1, both ends included; checked by TokenizeDiff, not a constructor, since `default`/`with` would get past it), `readonly record struct TokenizedDiff(IReadOnlyList<TextSpan>[]? Old, IReadOnlyList<TextSpan>[]? New, int LinesWalked)` (`default` = nothing coloured). Both range lists checked first (before line 1, ending before it starts, not after the previous → `ArgumentException` naming the parameter and range; touching allowed; null → `ArgumentNullException`). `InternalsVisibleTo Junction` dropped. XML docs; THEMES.md "Colouring code and diffs"; docfx 0 warnings. TokenizeDiffTests +11 (the reflection test and 7 checks fail reverted); Syntax 121, Junction 1,092 pass. No perf number. |
| 11 | c79430fd, b1efe29b | ondafterbuild-markdirty-dropped (question 41: (a)) | Not perf. REACTIVITY.md (lifecycle table, a paragraph with an example, a link from MarkDirty) and Component.cs's XML docs: a MarkDirty or a write to a signal the build read is dropped in OnBeforeBuild, Build and OnAfterBuild; use `Application.InvokeOnMainThread(MarkDirty)` or `RequestPostFrameCallback(MarkDirty)`; deliberate (Junction's find bar relies on it); a build inside another component's reconcile has its MarkDirty deferred, not dropped. Vesper's `RestorePaneScroll` makes one try (the 4-build counter is a bool); `ClosingTheViewerPutsAThumbnailPaneBackWhereItWas` (with the restore stubbed, the viewer, diff and Thumbnails tests fail); Vesper 931 pass. A Debug-only once-per-type note for a drop inside OnAfterBuild was proposed, not built. |
| 11 | 28766d66, 27ad0ce6 | findbar-count-after-bind (question 45: yes) | Bug, reproduced headlessly (Ctrl+F, a query): Junction a.txt (3 matches) → b.txt (1) showed "1 of 3" for "1 of 1", first frame and settled; Meridian pretty/raw: raw "1 of 2" with 0 hits, pretty "no matches" with 2; Meridian tabs (since step 6's kept bodies) the other tab's "1 of 1". Fix: `FindBar.Service` compares a new internal `TextSearch.Version` with the version the bar was built from and, if it moved, writes the count and its good/bad colour into the bar on screen with no build (nothing while closed); ELEMENTS.md. Builds a key 1.00 in both apps, unchanged; Junction Changes caret 311.6 → 311.8 KB, with the bar open 333.4 → 333.5 KB (count wrong on 10 of 90 keys → 0); Meridian find typing 65.9 → 65.9. Suite 0/0 JIT and AOT, no allocKB moved. 4 tests (FindBarTests, DiffFindTests, ResponseBodyWorkerTests, KeptResponseBodyTests), all fail reverse-edited; Core 5,084, Headless 1,559, Vesper 931, Meridian 676; Junction 1,092 of 1,093 (`ReviewTests.TheKeyboardReachesTheCommentAgain`, the known focus flake, 3/3 alone). |
| 11 | 77950ef4, 29eee198 | suite-document-switch | Two suite rows (`Scenarios.DocumentSwitch.cs`; README; 232 scenarios, 205 off Windows): `component/cursor key over a 200-file list beside its document, text landing a frame later` (a VirtualList of 200 files and a read-only coloured TextArea of 180–420 lines through a KeyedAsyncLoader; the key posted so it lands inside the step's frame) and its twin `…, text in hand`. JIT, two idle-gated runs: landing 1.85/1.84 ms min, 198.4 KB, 2.0 builds; in hand 1.38/1.37 ms, 167.9 KB, 1.0 build — the second build and its frame ≈ 0.47 ms and 30.5 KB a key; AOT 1.86 / 1.42 ms, 198.1 / 167.8 KB; render 94–97 % (the new TextArea's first draw). Per-step checks (build count, a laid-out "Loading…" frame, text, spans, key, one row filled, a quiet next frame), each seen failing when broken. About twice Junction's Files walk a key (86.2 KB, 1.23 builds), since every key here opens an unseen file. Other rows unmoved (JIT 0/0; AOT one outlier row cleared by two more pairs). |
| 11 | (none) | f16-held-drag-post-stall, one diagnostic run (question 37: yes, one run) | **Not reproduced.** The one approved launch (JIT, Vulkan F16, a post waiting at every step) ran clean: exit 0 in 14 s, graceful WM_CLOSE, guards never fired, no dump. It opened on the 4K (scale 1.5, 120 Hz, 1200×800 px), where every survey run including the stall opened on the 1440p (scale 1, 200 Hz, 800×533) — the one visible difference. Step 0 274 ms (268 ms the first over-allocated F16 swapchain build, 1224×816 into 1280×1024); all 80 steps one frame each (median 3.6 ms), acquire, fence wait and present returning at once; 3 bucket builds (30–33 ms) and the exact-size build at the end (30 ms). Held 1 s without a post: 60 timer events, 0 frames; with a post: 63 events, 1 frame 15 ms after it (present SuboptimalKHR, the over-allocated swapchain kept, as designed). 0 `nvlddmkm`/System/Application events. Logging-only probe edits reverse-edited; nothing committed. Files `r11b13\runs\`. |
| 11 | (none) | atspi-aot (question 44: yes) | clang and lld 22.1.8-4.fc44 installed in FedoraLinux-44 (dnf added 21 packages, among them gcc/gcc-c++ 16.2.1, binutils 2.46.1, glibc-devel, make, and upgraded 13 to match: glibc 2.43-2 → 2.43-9, libgcc/libstdc++/libgomp 16.0.1 → 16.2.1, elfutils 0.194 → 0.197). The D-Bus probe publishes as NativeAOT on .NET 11 (linux-x64, 3.0 MB); no trim/AOT warnings from Tmds.DBus.Protocol 0.92.0 or HultUI.Platform.Accessibility.Linux rooted whole. Bytes a signal AOT (two runs) vs JIT: PropertyChange 169/168 vs 179–181, ChildrenChanged 175/180 vs 190, AddAccessible 226 vs 237–240, StateChanged 98/99 vs 101–104 (AOT 3–15 B less); handler side Properties.Get 1,152 vs 1,104 (+4 %, per client query), GetRole 888 vs 896; `CallMethodAsync` 504 both. 16/16 signals arrive and parse, 20/20 calls answer, an unknown path returns UnknownObject. No candidate. WSL probe folders deleted. |

## Landed, round 12

Moved from the ledger at round 14's survey (2026-11-13).

| Round | Commit | Candidate | Before → after |
|---|---|---|---|
| 12 | 8ac198f1, a6ed812b, 085df951 | junction-diff-second-frame | Two causes. (a) The commit file walk's second frame was 35a973cb's hover settle, not the width follow: the OS cursor rests inside the window, each key replaced the diff rows, and `SettleHover` marked the root for paint though nothing in the diff draws hover (headless had no pointer, so 1 frame). The settle now asks for a frame only when an enter/leave handler ran, a `HoverHighlight` list's row hover changed, or DevTools is open (internal `Element.DrawsChildHover`, `PointerState.DrawnHoverChanges`; hover styles already mark their own element). (b) The resize's second frame was f9094bf7's after-frame width follow: Junction's resize handler now gives the pan its viewport before layout (`LeadDiffWidth`: the list's last laid-out width plus what the window gained or lost, after a breakpoint rebuild too); the after-frame follow stays as a check and changed nothing in 18 real and 9 headless size changes. Real window, NativeAOT, a11y on, guarded, idle-gated, alternated ×2 (before = the old behaviour behind a probe switch in the same binary): commit walk frames a key 2.00 → 1.00 (33 and 100 ms pace), UI frame ms a key 2.454 / 2.419 → 1.749 / 1.628 (−29 / −33 %); size changes 2.11 → 1.11 frames a change (38 → 20 per 18), render+flush+present 7.36 / 7.09 → 4.61 / 4.73 ms. Headless 2 → 1 frame a key and a size change; settled pixels identical; the first frame after a size change used to draw the old thumb (106–790 px in the scrollbar band) and now equals the settled frame. step-ab `-Pairs 2` JIT + AOT: AOT 0/0, JIT pair 1 one row (video bar fade +16 %, the same in its A/A: noise), pair 2 clean; no allocation moved (captures 085df951). `HoverAfterRebuildTests` 3, `DiffFrameCountTests` 2 (reverse edits fail but the enter-handler test, which pins existing behaviour); Core 5,084, Headless 1,562, Junction 1,095 pass. ELEMENTS.md, LAYOUT.md, REACTIVITY.md. Probes `r12b1\` (b1-summary.txt). |
| 12 | 6f1fe2e9, 6dc5be30, b34f0250, 1cf6886f | reactivity-junction-watch-chrome + reactivity-meridian-tab-switch-chrome + junction-watch-git-reruns | (a) Junction's `OnExternalChange` starts the summary and worktree loads itself and builds the view only (`RerenderView`); an equal worktree list hands back the old one; `RepoSummary.SameAs` compares by content (the GitLab loaders key on `HostedGen`: unchanged). Per watcher event, UI KB headless History 581.1 → 413.8 (−29 %), builds 10 → 6, parts 7 → 3; README touched with the same content 577.9 → 273.6 (−53 %), 10 → 2 builds, no part; Changes 496.6 → 314.7 (−37 %); real window AOT 815.7 → 646.5. (b) Meridian: a `TabDirty()` revision read only by the tree and response parts for a tab click, opening an open request, and a send's start and end: a switch HTML↔JSON 227.5 → 192.5 KB (−15.4 %), XML↔JSON −16.0 %, builds 5 → 3; a send 369.4 → 299.4 (−19 %), 11 → 7 builds; real window switch 287.5 → 251.4, send 525.6 → 453.5. (c) Junction's watcher tells whether HEAD, a ref, the config or packed refs moved; a working-tree-only event bumps only `DataGen`, a new `RefsGen` keys the log, stats, commit and range detail, tags, reflog, remotes and Files tree, and the summary re-reads only its status: History git runs 14 → 2, all-thread KB 4,268 → 226 (−95 %), UI 413.8 → 162.0; Changes 19 → 11 runs, 5,236 → 1,611 KB; real window all-thread 4,502 → 236 KB, UI 646.5 → 172.1, 14 → 2 git runs. The watcher now also sees git's lock-file renames over HEAD, config and packed-refs (a checkout with no file change, a remote added: missed before) and ignores index renames (`git status` rewrites the index). Final frames and a11y trees byte-identical for (a) and (c) over History, Changes and Commit; (b) equal but for a response-time digit and the temp path (as base vs base). Real window: 2 holds, idle-gated, alternated, 0 foreground takes. step-ab `-Pairs 2` JIT + AOT 0/0, no allocation moved (A/A's video bar fade +15–17 %: noise; captures 1cf6886f). Tests (reverse edits fail): ChromePartTests +2, `PartTests.ATabSwitchOrASend_BuildsNoTitleBarOrRail`, GitWatcherTests, `ExternalChangeTests.AWorkingTreeEvent_ReadsNoLogOrRefs_AndARefMovingDoes`; Headless 1,562, Junction 1,099, Meridian 677 + 4 skipped pass. REACTIVITY.md: three sections (a reload that finds the same hands back what is shown; a change some parts show takes a revision only they read; key each load on what can change it, with the two watcher traps). |
| 12 | aa6b1b29, a80941fd, da84f4a9, 5fabe36b, 93ae7ee6 | a11y-junction-diff-uia-bytes + a11y-resize-walk-debounce (question 47: yes) + a11y-item-added-past-end-offscreen (question 48: yes) | (a) Split, real window (NativeAOT, bigrepo, Junction History then Commit, 33 ms keys): the bridge's 391 KB a key on the UI thread = in-place walk 286.6 KB (633 diff rows as nodes, their labels and Junction's row records), UIA wrappers 85.5 (633 made and dropped a key), the diff's id sets 30.6, raises 0 B (5 a key, 65 provider calls + 65 QIs, 18–20 µs a raise), native 6 B. Cut: a list's item nodes get their UIA wrapper only when asked for, TreeDiff keeps its id sets per thread: 980.0 → 864.4 KB a key (−11.8 %), 100 ms keys 945.0 → 830.9 (−12.1 %); raises and calls the same; frame time 1.8 ms both. The walk is what a reader is given: kept (DECISIONS.md, 5fabe36b). (b) A live resize holds the coalesced layout walk until the size has rested 100 ms. Real drag, 60 steps 16 ms apart, Vesper / Junction / Meridian: walks 12/11/11 → 3/3/1, BoundingRect raises 1,645/599/319 → 428/181/29, provider calls (as many QIs) 21,619/8,567/4,147 → 5,798/3,133/377, time in raises 19.8/9.9/5.6 → 5.4/2.8/0.4 ms (10–15 µs a raise); bytes and frames unchanged. Steps 100 ms apart are each a rest (Vesper 1,596 → 1,524 raises). The walks left are structural (rows coming into view) and still tell bounds (a lead, DECISIONS.md). (c) An item appended below the window is told in the patch's frame by 1 walk, no tree; a list over 2,000 items asks once per append. Event streams base vs HEAD: 117 scenarios identical (UIA mode too; Meridian's 25 MapTab probes time out on both sides). Audit 7 suites: 0 STALE in 3,646, 0 WALK-VALUE/EVENT, fallbacks 10. step-ab `-Pairs 2` (base e2cd4705): AOT 0/0 both pairs, A/A clean; JIT pair 1 one row +10 % (`a11y/add a row to 1,000 rows, AT-SPI`), absent in pair 2 and AOT: noise; allocKB moved only on a11y rows, all down (kept tabs AT-SPI 440.5 → 404.4; captures 93ae7ee6). New tests fail reverse-edited; Core 5,085, Headless 1,572, Linux bridge 104, Vesper 931, Meridian 677, Aperture 363, Reel 51, Fluent 34, Junction 1,099; Fedora Linux bridge 104, Headless a11y/list 363. 4 desktop holds, 0 foreground takes. ACCESSIBILITY-PLAN.md. |
| 12 | 2846433e, d84cc784, 227d0b19, 26c86ed7 | text-fallback-front-cache + text-cjk-rewrap-partial-shaping | (a) A 4,096-slot struct table (128 KB, made at the first fallback question, dropped by `Register`) in front of `SkiaFontCollection.MatchCharacter`, keyed by code point, weight, slant, Han context and UI culture: a hit 86–88 → 5 ns (JIT micro-probe, 3 alternated pairs; an OS miss unchanged ~4 µs); prefix tables over the Japanese document 4.181 → 2.786 ms (−33 %), same 249.7 KB; TODO.md 1.405 → 1.400. (b) A long word a prefix table shapes keeps HarfBuzz's unsafe-to-break flags and pens in the word cache (entry 48 → 56 B); a cut word the cache lacks is read off them at safe cluster starts, never before the character the script was guessed from (HarfBuzz was 18 of the 28 ms of the resize-to-1000 frame): headless resize to 1000 28.1 → 24.7 ms (−12 %; HarfBuzz calls 14,105 → 11,223), to 1320 −19 %, to 1200 −11 %; the rest are the tables' own words (two variants measured and dropped, DECISIONS.md 26c86ed7). Real window, Junction Files on a 79k-char Japanese README, AOT, UI-thread CPU (min; (a) 3 before / 2 after, (b) 2 pairs): (a) open 47.1 → 46.1 ms, resize to 1200 −4.7 %, to 1000 −5.4 %, 40-frame drag 159.4 → 147.8 (−7.2 %; the table answers 96 % of 114,717 lookups); (b) resize to 1000 31.6 → 26.9 (−15 %; calls 14,513 → 11,360), to 1200 −6.4 %, to 1320 −7.8 %, drag −2.2 %. Fixture caveat: ideographs drawn evenly from U+4E00–U+58C3 (more face switches than real Japanese). Hashes 48k 7A18AF8DE8E05271, 240k F09E9038726E4BD6 unchanged; a new CJK wrap corpus (6 documents, 8 styles incl. Yu Gothic UI, Malgun Gothic, YaHei, emoji, kerned Latin) widths 1E6F1A93894D0B6A / rows 6C7FA51792E8EB84 before = after, 0 of 1,344,616 widths differ from the reference path. step-ab (base f115c630) `-Pairs 2`: JIT 0 slower, pair 2 multi-font ellipsis −12 %; AOT 0/0, the same row −9.5 %; A/A 0/0; `text/resize a wrapped TextArea` +3.5 % JIT / +0.8 % AOT (12.2 → 12.5 KB, the cuts; below the bar), text/create rows +12.8 KB (the table once per collection) (captures 227d0b19). Rendering.Skia 398, Text 302, Headless 1,572 (goldens), Junction 1,099 pass; Fedora Rendering.Skia 398; each of 8 reverse edits per change fails. |
| 12 | f228357a, 4c3de7a3 | vk-chrome-8bit-until-hdr (question 49: yes) | A Vulkan window on an HDR display draws through 8-bit unless an HDR video is on screen. HDR = the video's own transfer (PQ or HLG) from mpv's `video-out-params` on its event thread, never the target it draws into (no chicken-and-egg); paused keeps F16; loading keeps what the window had (Reel's next HDR file stays F16); an SDR video and `HULTUI_VIDEO_HDR=0` stay 8-bit; `HULTUI_VULKAN_F16` still wins; GL untouched; internal seams only (`PictureRange.cs`, `HdrPictureFollower`). Rest, real AOT windows (the 4K at 150 %, 120 Hz), idle-gated, alternated ×2, base b85e7476: wakes Aperture 211.7 → 115.9 a second, Reel 214.7 → 116.2 (the nvwgf2umx thread gone; after a grow and restore 249/250 → 115/116); DXGI local/non-local Aperture 228/14 → 69/25 MB, Reel 171/14 → 54/22; private 148 → 106 and 150 → 106 MB; threads 43 → 25; after a grow and restore base kept +25 MB non-local, +22–28 local, +46 private, the new build nothing; loop at rest 0 frames, passes, wakes. The switch: on, a 2.7 ms chained rebuild then 98 ms in the first present, the video's first two frames tone-mapped and the third HDR (~210 ms after the first picture); off, 325 ms in Reel (destroy-first; the 8-bit create 311 ms), 144 ms in the probe. Images (`r12b5\png\`, sent to the user): probe white 255 / grey 128 identical on both swapchains (0 px differ); real chrome white, background and accent identical, Aperture's card surface 22,22,22 → 19,19,22 and glyph edges 1–3 levels (8-bit blends as GL does); the HDR frame after the switch = base's always-F16 frame (0 of 2,188,800 px; scRGB max 5.684 = the 455-nit peak). 0 black captures, 0 stalls > 1 s, 0 device-lost, 0 nvlddmkm, 0 foreground takes, 10 desktop holds. step-ab `-Pairs 2` JIT 0/0 both (a11y rich-text allocation moves also in A/A); AOT pair 1 0/0, pair 2 4 faster that its A/A shows 11–27 % slower: noise (captures 4c3de7a3). New tests fail reverse-edited (swapchain choice, follower rules, the sink telling the surface, mpv's range, a real-window probe row); Vulkan probe 39, MpvGL + GpuFrameSinkGL 4, Platform.SDL3 55, Rendering.Skia 405, Media 87, Media.Backends 28, Aperture 363 + 21 skipped, Reel 51 pass. HDR.md, MEDIA.md. |
| 12 | ee0d144b | meridian-editor-floor-measured (question 46: the measured floor) | Not perf. Meridian's editor floor is the larger of 448 and the measured width of an ordinary request's six sub-tabs (strip padding, gaps, each tab's padding and label, the open tab in medium where wider), measured once through `TextMeasure` and cached by font family, display scale and measure context (`EditorMinWidth`, `ForceBottomWindowWidth` now internal instance properties). Windows (Segoe UI): strip 445.2 (447.0) px, floor 448 → 448, breakpoint 1320 → 1320; Fedora (Noto Sans): strip 463.9 (465.2), floor 448 → 466, breakpoint 1320 → 1338 (the strip's 12 px end padding and the medium tab, beyond the 4.6 px cut); pinned DejaVu floor 484, breakpoint 1356. Images at 1320×760 and 1319×760 pixel-identical before and after on Windows; idle 0 B, a full build 127,562/127,596 B unchanged, 100,000 cached reads 0 B. `In_a_wider_face_the_editors_floor_is_the_sub_tab_strips_width` fails under a reverse edit; PartTests and `ResponseViewerTests.TheRightPaneWidensByItsInnerEdge…` read the floor from the app (the latter failed on Fedora, 662 vs 680). Meridian.Tests 678 + 4 skipped on Windows and on Fedora (`wsl-test.sh`). |

## Landed, round 13

Moved from the ledger at round 15's survey (2026-11-14).

| Round | Commit | Candidate | Before → after |
|---|---|---|---|
| 13 | 8d8c4993, 751cde83, aeba0d12 | reactivity-junction-watch-reftable + reactivity-junction-watch-lock-echo | (a) The objection to b34f0250: GitWatcher also watches `.git/reftable` when it exists; the `tables.list` rename is a ref move, a reftable lock alone is not heard (no new echo). (b) In the refs folder a `*.lock` event or a folder's own Changed is a working-tree event; the reflog panel keys on DataGen (dropping lock events outright left 4 of 53 operations unheard: DECISIONS.md). Watcher probe, 53 real git operations (git 2.53), old, f5e155d4 and new watchers side by side: 0 regressions against either, both backends; reftable ref moves heard as one 5/29 → 29/29, stale operations 29 (old) / 35 (f5e155d4) → 8 (the 8 are index-only and linked-worktree changes all three miss); files backend the same 7 stale, refs reloads for nothing 7 → 5. Headless Junction, 9 outside operations: reftable 7/9 stale → 0, files 0 → 0. Headless no-op background sweep 17 → 5 git runs, UI 253.8 → 23.7 KB, all threads 824.9 → 180.7 KB, 2 → 1 builds and frames; toolbar Fetch with nothing new 28 → 17 runs, UI 1,262 → 1,031 KB (−18 %), all threads 2,223 → 1,607 (−28 %). Real window (NativeAOT, GL, the 4K at 150 %, jrepo clone, idle-gated, alternated ×2, 2 holds, 0 foreground takes): a no-op fetch 14 → 2 git runs, all threads 4,455 → 171 KB, UI 514 → 22 KB, 2 → 1 builds and frames; an outside checkout on reftable 4 runs / 1.65 MB stale → 16 runs / 6.1 MB, the correct full reload; on files unchanged. step-ab (f5e155d4) `-Pairs 2`: JIT 0/0 both pairs (A/A: video bar fade +18 %, a11y edit +10 %), AOT 0/0, no allocKB moved. 5 new tests, each fails under a reverse edit (`[ReftableFact]` skips below git 2.45); Headless 1,572, Junction 1,104 pass. REACTIVITY.md watcher traps (reftable, lock files). |
| 13 | b0afee8b, 66dc7a48 | layout-hover-move-frames | An input's hover clause takes the settle's rule (8ac198f1): `HandleInputEvent` notes `DrawnHoverChanges` at the start of an input, and a changed hover asks for a frame only when that count moved or DevTools is open; hover styles, `HoverHighlight` tints, scrollbars, tooltips and enter/leave handlers still mark their own frames. Headless JIT, both rules in one process, 8 px / 12 px sweeps: Junction 761 moves 290 → 117 frames (−60 %), Vesper 292 moves 161 → 40 (−75 %), Meridian 971 moves 303 → 135 (−55 %); frames that only redrew what was on screen 191 → 2, 129 → 0, 179 → 3. Real windows (NativeAOT, the 4K at 150 %, 120 Hz, moves in-process, idle-gated): Junction (2 launches, order swapped) 244/258 → 129/114 frames, UI-thread cycles 664/699 → 380/355 M (−43/−49 %), diff sweep 42 → 3 frames, History 48 → 17; Meridian 194/180 → 125/140, 270/252 → 206/209 M (−24/−17 %); Vesper (1 launch; the in-hold idle gate skipped the swapped one twice) 108 → 38, 269 → 101 M (−63 %); bytes a sweep unchanged; 0 foreground takes. Stale check 0: the shown frame equals a full render after each of 2,024 sweep moves and 280 move-then-leave moves, both rules, and after 12 keys under a resting pointer in Junction and Vesper. step-ab (66fbdecf) `-Pairs 2` JIT + AOT: 0 slower, A/A clean; "loop/tooltip delay" −49 % both runtimes (JIT 0.489 → 0.250 ms; the move onto a tooltip owner draws no frame of its own), allocKB 2.7 → 2.5. `HoverMoveFrameTests` 5 + Junction `APointerSweepDownTheDiff_DrawsNoFrame`, each fails under a reverse edit; Core 5,085, Headless 1,577 (goldens), Vesper, Meridian, Aperture, Reel, Fluent, Media, Terminal pass; Junction 1,104 of 1,105 (`GitLab.ReviewTests.AReplyAndAResolveGoToTheThread` timed out loading the review under suite load, before any pointer input; 17/17 alone). ELEMENTS.md and the `IsHovered` doc: an element drawing from its own `IsHovered` gets no frame; use `.OnHover` or an enter/leave handler. |
| 13 | f72732d6, 5e509cda, 99eed5e5 | text-cjk-cuts-at-need | A word a prefix table cuts short is read off cuts made once: (a) a cut word with no cuts yet gets them at its first cut; (b) a table's last word cut by the table's end is read off the word to its natural end (≤ 1,024 characters; only from a line start, after a space or a font-run boundary); a row's later probes read the last cuts given with no word-cache lookup; natural-end words are made only while words read again earn more credit than words let go spend (without it a document past the word cache was 10–12 % slower). Real ja/zh READMEs in Junction's Files view (r13-5's `mkreal.py`). Headless NativeAOT, idle-gated, 2 alternated pairs, UI-thread CPU (min), HarfBuzz calls, UI KB: Japanese 1000 px 13.5 → 12.3 ms (−9 %), 2,086 → 1,119 calls, 989 → 777 KB; drag at 1440 272 → 269 ms, 1,854 → 517 calls, 1,468 → 802 KB; drag at 960 359 → 344 ms (−4 %), 11,628 → 3,911 calls, 6.1 → 2.8 MB. Chinese 1000 px 11.9 → 11.7 ms, 3,231 → 1,433 calls; drag at 1440 278 → 281 ms, 2,227 → 591 calls; drag at 960 651 → 337 ms (−48 %), 295,322 → 3,662 calls, 88.6 → 2.0 MB. Real window (the 4K at 150 %, 8 guarded launches in 3 holds, 0 foreground takes): Chinese drag at 960 694 → 381 ms (−45 %), 291,890 → 2,453 calls, 87.7 → 1.4 MB; Japanese drag at 960 390 → 366 ms (−6 %); the 1440 drags and 1000 px within ±2 %. Costs: Chinese, the first width that wraps a line +13 % headless (9.3 → 10.5 ms, +290 KB) and +9 % in the real window, opening the file +4 % (+250 KB); a 154k-character document past the word cache, drags +0.1 %, resizes −2…+7 %; Latin (TODO.md) fewer calls, times within noise. Corpora unchanged (48k 7A18AF8DE8E05271, 240k late and reference F09E9038726E4BD6; CJK wrap 0 of 1,344,616 widths differ, widths 1E6F1A93894D0B6A, rows 6C7FA51792E8EB84; reads off cuts 403,333 → 727,446); goldens byte-identical. step-ab (fc6da24d) `-Pairs 2`: JIT 0/0 both pairs, A/A clean; AOT pair 1 clean, pair 2 one row +11 % (`a11y/tab among 10 fields`, no prefix table, absent elsewhere: noise); `text/resize a wrapped TextArea` 12.5 → 12.2 KB. PrefixCutsTests +4 (five reverse edits fail them; two perf-only mutants stay exact and pass); TextAreaFitsByCountTests' bar relaxed from a twentieth to a third (the search it compares with now allocates 75 KB, not 1,074). Windows Text 302, Rendering.Skia 410, Headless 1,577, Junction 1,105, Vesper 931, Meridian 678; WSL Fedora Rendering.Skia 410, Text 302, Headless 1,403. DECISIONS.md: 26c86ed7's note rewritten with the real-text numbers (99eed5e5). |
| 13 | ff40e46b, 8d83cb63, 7c77cbca, b121275b | reactivity-junction-watch-view-skip + apps-junction-summaryfor-closures + reactivity-junction-own-action-echo | (a) A watcher event builds the view only when the view's last build read the generation the event moved, or a ref moved in the repo on screen (History also builds when the issue-tracker file changes). Headless per event: another repo's save 86.0 → 70.0 KB UI, 2 → 1 builds and frames, a touch there 18.4 → 2.4 KB, 1 → 0; History save 166.4 → 150.8 KB, 5 → 4 builds, 2 → 1 frames, a touch 20.5 → 2.7 KB, 1 → 0; Changes unchanged. Real window (NativeAOT, the 4K at 150 %): a save in the shown repo 205.6 → 187.8 KB UI, 5 → 4 builds, 2 → 1 frames; in another repo 91.1 → 71.9 KB, 2 → 1; touches 21.5 → 1.9 and 19.5 → 1.6 KB, 1 → 0; empty builds 16 → 4 a launch. (c) `SummaryFor` builds its key and closures only when the data generation moved (tracked per loader in a weak table; no API): History Down 29.8 → 27.2 KB a key (−8.7 %), History save 150.8 → 144.8 KB. (b) Built as neither proposed option: `RefreshAll` calls a new `GitWatcher.Forget()` on the shown repo's watcher, which drops what was heard so far (a callback already posted included), since the reload starting then reads it all; no git run added, nothing paused (the fingerprint cost 1–2 git runs and delayed every reload; the pause loses outside changes: DECISIONS.md). A checkout headless 28 → 15 git runs (14 with no watcher), UI 987 → 747 KB (−24 %), all threads 1,975 → 1,288 KB (−35 %), 17 → 15 builds, reftable the same; real window 28 → 17 runs, UI 1,740 → 1,215 KB (−30 %), all threads 10.58 → 6.52 MB (−38 %). Final PNGs and a11y trees as before (History, Changes, after checkouts on both backends); 2 real-window holds, alternated ×2, 0 foreground takes. step-ab (3aab9fb3) `-Pairs 2` JIT + AOT 0/0, no allocKB moved (no Junction rows in the suite). New tests fail with their part reversed; Headless 1,577, Junction 1,111 pass. REACTIVITY.md. (8d83cb63's body says "16 asks for two key moves": it was 16 extra asks over the test's key presses.) |
| 13 | 4059ceef, e6859a9d, ead08f18 | painting-vk-dead-size-stencils + media-mpv-event-wait-forever | (a) A Vulkan window frees the stencils of sizes it no longer shows once its size has rested: 1 s after the last change, and only after a frame drawn since the old targets went, the surface runs `PurgeUnusedResources` with a cutoff just after the targets were let go and never after the last frame began (a cutoff at the last frame, in whole ms, dropped on-screen images when `Window.SaveFrame` had read the frame back in that millisecond); it runs from a new loop deadline, `SurfacePurge`, at the end of SDL3Window's pump, which the modal size loop never reaches; no public API (one InternalsVisibleTo, Rendering.Skia → Platform.SDL3). Aperture signed in, NativeAOT, the 4K at 150 %, 8-bit, idle-gated, alternated (4 launches, then 3 with a wheel pass first), after 18 size changes: stencils 9 (21.77 MB) → 1 (2.78 MB); Skia budget 32.0–34.7 → 11.2 MB; DXGI local / non-local 104.8–109.8 / 30.6–32.1 → 84.0–85.0 / 25.1–26.6 MB; private at rest 200–207 → 181–184 MB, at the end 211–217 → 180 MB. The purge 1.05–1.33 ms plus one loop pass after a run of size changes; re-upload cost: it dropped 11 of 35 image textures (2.58 MB), the next wheel pass uploaded 7 again (2.54 MB), UI thread over those 28 frames 20.6 ms against 20.1–20.4. Frames saved before and after the rest byte-identical, the same in both builds. (b) mpv's event thread waits with no timeout (the only two flags read outside events, `_stopping` and `_traceHwdec`, are followed by `mpv_wakeup`): Reel paused at rest mpv-events 2.34/2.40 → 0.00/0.00 wakes a second, the app's own threads 2.4 → 0, all threads but the harness 128–134 → 126 (all NVIDIA's). (c) vk-format-switch-chained not attempted (→ Waiting). step-ab (af6b1cce) `-Pairs 2`: JIT 0/0 both pairs, no allocKB moved; AOT pair 1 2 faster (icons/mount 600 −22 %, the same in its A/A: noise), pair 2 clean. Tests fail under reverse edits: `AfterSizeChangesRest_TheWindowKeepsOneStencil` (6 stencils without the purge; 2.5 s late without the deadline), two mpv tests (4 wakes in 2 s with the old wait; Dispose 5,011 ms without its wakeup). Validation layer proven loaded by a deliberate fault (20 × `VUID-vkCmdDraw-None-09600`), then 0 messages. Vulkan probe 41, Rendering.Skia 416, Platform.SDL3 55, Media 87, Media.Backends 30, MpvGL 3, Aperture 363 (+21 skipped), Reel 51 pass. 0 foreground takes, 0 nvlddmkm, no stall > 1 s. HDR.md. |
| 13 | ebe605a8, 8ea2403a | layout-vesper-wrap-resize-lead | `LeadWrappedBodyWidth` in Vesper's `OnWindowResized` gives the build the wrapped viewer's and diff's body width as the after-frame check last read it plus what the window gained or lost (it leads only from a width the check saw; the build clears the lead in `OnAfterBuild`); `SettleWrappedRowWidths` stays as the check. Headless JIT, 40 steps of 4 px, the lead off in the same binary as HEAD's path, alternated ×2, per step: viewer 2 → 1 frames and builds, PatchFroms 128 → 64, render visits 394 → 197, 363 → 299 KB (−18 %); diff 2 → 1, 172 → 86, 552 → 276, 502 → 417 KB (−17 %); 1.5× the same counts; AOT 361 → 297 and 499 → 415 KB; wrap off unchanged. Real window (NativeAOT, 1× monitor, steps on the window's own thread 16 ms apart, idle-gated, 1 hold, 0 foreground takes): viewer 2.03 → 1.03 frames, 2 → 1 builds, UI-thread time 3.35 → 2.87 ms (−14 %), 360 → 297 KB; diff 2.03 → 1.03, 4.31 → 3.66 ms (−15 %), 500 → 415 KB. Pixels (viewer and diff, wrap on/off, 1×/1.5×, grows, shrinks, a scale and a height change): settled frames byte-identical to HEAD's 104/104, scroll offsets equal 104/104; the first frame after a size change now equals the settled one 104/104 (HEAD drew stale heights in 2 and 4 of 9 two-frame steps). step-ab (77089634) `-Pairs 2` JIT + AOT 0/0, no allocKB moved (no suite row runs Vesper). `WrapResizeFrameTests` 3 (all fail with the lead removed; the wrong-guess test fails with the check's rebuild removed); Vesper 934 (+4 skipped), Headless 1,577 pass. LAYOUT.md. |
| 13 | 5b9aa58a (docs only) | apps-vesper-nav-uia-share (step 5 (b), measured: nothing to cut) | Real window (NativeAOT Vesper at 2d9cb541 with a probe, the 4K at 150 %, 2 holds, 12 launches, idle-gated, a11y on and `HULTUI_A11Y=0` alternated ×2, UI-thread CPU by `QueryThreadCycleTime`). Expert 8's scene (NavigateTo ×30 at 100 ms, 61 ↔ 28 files, pointer on the list): "other" 31–34 % of the six phases against 1 % off; the bridge 0.59–0.62 ms of the UI thread's 2.38 ms (1.75 off), ~75–80 % of it raises: 51 a navigation (36 Name, 13 BoundingRectangle, 2 StructureChanged), 0.46–0.49 ms CPU; the in-place walk 0.07–0.09 ms (1.5 a navigation, structural, 0 trees); wrapper upkeep ~0.02 ms. Each raise: 13 provider calls and 13 QIs, all on the UI thread (GetProviderOptions 5, host provider 3, fragment root 2, runtime id, native window handle, one Navigate), 0 on worker threads, 0 root asks; our answers < 2 µs of a 13.5–14.4 µs raise, the rest UI Automation's own. Enter into 200 files and Backspace out: 35 raises a navigation (29 Name: the 26 rows that kept their index, the pane, its title, its footer), 0.48–0.52 ms of 2.5–2.7 ms (2.05–2.09 off), 2 walks, 0 trees, bridge bytes 48 KB in / 9 KB out. Viewer open 0.29–0.30 ms over 2 frames, 8 raises, 179 KB (the 300 lines' item nodes and labels a reader is given); close 0.21–0.22 ms, 3 raises, 84 wrappers. Every event is about an element a reader can still reach, none told twice, rows that left raised nothing, each list's change of children one event: nothing cut (DECISIONS.md). |
| 13 | c9c675e4, 18071252, 50d83282, 4b696fb1 | a11y-labels-kept-across-invalidaterows (question 52: option 2) | `InvalidateRows`, a theme switch, a display-scale change and a list dropping sticky rows keep the item labels; new Items or a new label delegate drop them, and a new delegate with labels kept asks for the frame's walk, so a reader hears the new names even when no row is made again; `InvalidateRow` still drops its one label. Apps given a new delegate: Meridian's History at a day change (c9c675e4) and Vesper's Find results, whose label reads `Dir(_findSide)` (18071252); every other caller and delegate reads only the item, uses `RowsAreComposite` rows or the one-argument template. Real window (NativeAOT, only the 1440p at 100 % attached that hour, one hold, idle-gated, before/after/after/before), UI KB with the bridge on: Junction start 3,113.3 → 2,238.1 (−28 %; a11y share 1,249 → 382 KB, walks over 100 KB 5 → 1); a History row-shape change (crossing the compact width) 801.8 → 585.0 in, 692.8 → 470.8 back (−217 KB each). A cross-process UIA client read the same names by hash (Junction's 1,000 items before and after a compact crossing; Meridian's 300 sends). Headless: the 1,000 labels kept through all 4 start rebuilds, the 216.8 KB walk frame gone, rebuild frames byte-identical. Event streams: 117 scenarios identical with f61e77cd. Audit: 0 WALK-VALUE/EVENT, fallbacks 10, STALE 10 — all in Headless `MiddleClickAutoScrollTests` (click handlers added to plain boxes after mount), the same with f61e77cd's VirtualListElement, and RIDE (told on a later frame) in the survey's audit at 9d127a45: not this step (→ step 5 (c)). step-ab (f61e77cd) `-Pairs 2` JIT + AOT 0/0, no allocKB moved, A/A 0/0. Tests fail under reverse edits (labels kept through `InvalidateRows` and a theme or scale change; a new delegate alone tells the new names; Junction's start makes each label once; Meridian follows midnight, Vesper the folder). Core 5,085, Headless 1,580, Linux bridge 104 (Windows and Fedora), Junction 1,112, Vesper 935, Meridian 679, Aperture 363, Reel 51, Fluent 34. ELEMENTS.md ("Item labels a list keeps"), ACCESSIBILITY-PLAN.md, the XML docs. |
| 13 | 6ac6a675, acb63d50 | a11y-handler-added-after-mount (step 5 (c), the audit's 10 STALE) | Not perf. Bisect on `MiddleClickAutoScrollTests` with the audit: HEAD 10 STALE + 40 RIDE "Added BoxElement Button", with b0afee8b's Window.cs change reversed 0 STALE + the same 40 RIDE — step 2 exposed it, did not cause it: the old hover frame was paint-only and walked nothing (readers heard of the rows at the scroll's layout refresh, five frames later, under both rules); it only made the audit skip the frame (the audit looks only at frames with nothing dirty). The older cause: adding a click handler to a mounted box, or a rebuild dropping its last one, marked nothing for accessibility. Fix: `Element.AddEntry` and `CopyAppHandlersFrom` notice a box's first click handler arriving or its last going and notify through an internal `AccessibilityProperties.ClickHandlers`; the window's observer sets `_a11yWalkDue` when `AccessibilityTreeBuilder.ClickDecidesRole` (no role set, not a ButtonElement, no other inferred kind), which asks for a frame that walks in place and draws nothing; no reader, no frame; step 2's rule kept; no public API. Audit, 7 suites, against step 5 (a)'s run: STALE 10 → 0, WALK-VALUE/EVENT 0, Headless RIDE "Added Button" 57 → 17, fallbacks 10 → 11 (the extra in Junction's GitLab ReviewTests, IsEnabled, a different test each run; the new route never ran in Junction's suite: likely noise, no baseline taken). Event streams 117 identical. Real apps: none adds a click handler to an element already in a window (274 sites act on fresh elements); rebuilds in Aperture, Meridian and Vesper add or drop handlers on kept boxes (887, 402, 150 changes) in frames already told. step-ab (374d6b70) `-Pairs 2`: AOT 0/0 both pairs, A/A 0/0; JIT pair 1 0/0, pair 2 one row +11 % (composite selection walk, bridge on; best mins +0.5 %; all five composite-walk rows 7–10 % slow in that run only: drift; A/A icons/mount 600 +26 %). `A11yClickHandlerAfterMountTests` 4 (reverse edits fail); Core 5,085, Headless 1,584, Linux a11y 104, Junction 1,112, Vesper 935, Meridian 679, Aperture 363, Reel 51, Fluent 34. ELEMENTS.md, ACCESSIBILITY-PLAN.md. |
| 13 | d72b43b9, 68fac1ce | gl-sdl-timer-resolution-at-rest (question 53: build it, measured with Steam closed) | Windows only, no public API: SDL's `SDL_TIMER_RESOLUTION` hint is "0" from SDL_Init, "1" before any wait shorter than 32 ms, "0" again one second after the last such wait (a probe confirmed SDL 3.5.0 calls timeBeginPeriod/timeEndPeriod on each change). Machine-wide resolution with Steam closed (the user, one 231 s hold, alternated ×2): no app 15.625 ms (2/2); Junction at rest 1 ms on the old build, 15.625 ms on the new (2/2 each); the new build 1 ms while animating, back to 15.625 ms within 6.5 s. Clock interrupts not shown (NtQuerySystemInformation's summed interrupt count can't separate them: 4,415–6,925 a second either way); 1 ms against 15.625 ms is 1,000 against 64 ticks a second only by Windows' definition. A probe thread sleeping 5 ms: GL apps 171–179 → 62.5–64.3 loops a second; Reel on NVIDIA Vulkan unchanged (~172–178; the driver holds 1 ms). The app's own wakes at rest unchanged (Junction 10.5/10.8 → 10.0/9.9, Reel GL 20.9/20.3 → 19.3, Reel Vulkan 113.6 → 112.6/112.9; the UI thread 0 passes). Frame pacing unchanged on the 1440p at 200 Hz and the 4K at 120 Hz (tween 200.0–200.2 and 120.0–120.2 fps, median 5.00 and 8.1–8.4 ms; a 1,000 Hz event storm and a 16 ms drag the same; the first paced frame after a rest on time, also when the machine's clock has to switch); Reel GL video 0 dropped, 0 delayed. Owned deadlines at rest on GL: a 250 ms tween delay 0.29–0.68 ms late on average → 9.2–12.3 ms (15.05 at most); on Vulkan ~0.5 ms both. step-ab (301420cd) `-Pairs 2`: AOT 0/0 both pairs, no allocation moved, A/A 0; JIT pair 1 one row +1.7 % past the threshold ("component/reverse 1,000 keyed rows"), pair 2 none, A/A 0 (the headless suite never reaches this code). New policy and hint tests (reverse edits fail 3 and 6 of them); SDL3 tests, Headless 1,584, UiTests 25 + 50 real-window ones under the lock, every app suite pass. THREADING.md, ENVIRONMENT.md. 5 holds, 0 foreground takes, 0 nvlddmkm. |

## Landed, round 14

Moved from the ledger at round 16's survey (2026-11-18).

| Round | Commit | Candidate | Before → after |
|---|---|---|---|
| 14 | eb5fa22d, cb6132b4, 03db4ec5, fe17ec88, eade8e12 | text-cjk-natural-end-trim (the review objection to f72732d6 (b)) + text-bidi-textarea-probes + text-word-cache-cjk-cliff (question 56: yes, the admission failed) | Junction's Files view on real gettext READMEs (zh 75,265, ja 79,011, both in one file 154,276, ar 76,025, he 27,913, th 41,708 characters; ACCESSIBILITY-PLAN.md with 208 emoji); NativeAOT probe host, each change behind a switch in the same binary, idle-gated, alternated ×2, UI-thread CPU min. (a) A table's last segment the word cache has is its own answer, and a natural word also ends at the first ASCII letter/digit ↔ other change at or past the table's end: zh resize to 1000 11.4 → 10.6 ms (808 → 555 KB, 1,433 → 1,141 calls), 1200 −7 %, 960 −8 %, drag at 960 1,928 → 1,353 KB; ja 1000 12.1 → 11.2; the 154k file ±1 %; real window zh 1000 13.3 → 11.6 ms (815 → 562 KB), ja 13.7 → 12.2. Slower: zh's frame back at 960 8.7 → 16.7 ms, a gen-1 collection that moved in (8.8 → 9.0 when it lands in the drag). (b) A TextArea's probes of a BiDi line are `MeasureTextWidth(span)` widths, and an unbounded BiDi line skips the break pass: Arabic drag at 1440 5,759 → 460 ms (−92 %; 830.9 → 44.4 MB; 4.37 M → 217k calls), drag at 960 7,014 → 701, open 170 → 98 (−42 %); Hebrew drag at 960 831 → 269 ms, Thai 295 → 152, emoji 83.8 → 79.2; real window Arabic drag 5,810 → 426 ms (841.8 → 32.8 MB). Slower: Thai at 1320 18.0 → 18.7 ms (+4 %, both pairs). Held: full-GC heap Arabic +3 MB (the width cache at its 4 MB bound); real-window Arabic private bytes +28–30 MB outside the GC heap and never resident (Waiting text-bidi-real-window-private). (c) A scan-resistant admission declined (4 variants: the big drag 157 → 184 / 177 / 63 / 76 MB, zh at 960 worse; DECISIONS.md); the bounds raised to 32,768 entries / 16 MB: the 154k file's drag at 1440 1,071 → 451 ms (157.5 MB → 953 KB; 396,885 → 908 calls), at 960 1,411 → 597, a new width −43…−52 %; real window drag 1,090 → 466 ms (156.9 MB → 708 KB); zh's frame back at 960 17.7 → 8.1 ms; TODO.md the same bytes and calls; held: cache 3.4 → 10.5 MB (the 154k file), zh 3.7 → 4.7, ja 4.0 → 6.0; private bytes 44.7 → 42.7 MB headless, 173 → 170 real window. Exact: 48k 7A18AF8DE8E05271, 240k F09E9038726E4BD6, CJK wrap 0 of 1,344,616 widths differ (1E6F1A93894D0B6A / 6C7FA51792E8EB84); 46,997 probe widths and layouts on the four READMEs 0 differ; goldens pass. step-ab (3b021d9e) `-Pairs 2` JIT + AOT 0/0, A/A 0/0; text/create 2,000 labels +192 KB (the cache's slots grow once). Tests fail under reverse edits; Windows Text 303, Rendering.Skia 421, Core 5,086, Headless 1,584, Junction 1,112, Vesper 935, Meridian 679; Fedora Rendering.Skia 421, Text 303 (eade8e12: the BiDi shaper bound 0.75, Noto faces give 0.51). DECISIONS.md. 4 holds, 0 foreground takes. |
| 14 | 4797bfae | junction-commit-detail-whole-patch, part: the parser's markers ordinal (the per-file load waits for question 60) | `ParseUnifiedDiff`'s nine `StartsWith(string)` calls are ordinal: on this sv-SE machine each was an ICU collation lookup (~890,000 on one plan merge; the suite's InvariantGlobalization never paid it), and a culture match is wrong too (a soft hyphen before "diff --git " made a second file). Parse of a whole patch, JIT, pinned, warmed, min / median of 10, alternated ×2: 1cca8178 (8.0 M characters) 203.4 / 208.4 → 20.2 / 21.3 ms (−90 %), 7d7b450b 148.1 → 13.4 ms (−91 %); bytes unchanged. Shared by the Commit tab, Changes, the range compare and conflicts. `DiffParsingTests.MarkersAreMatchedOrdinally_WhateverTheCulture` fails with the old comparisons; Junction.Tests 1,113 pass. |
| 14 | d9a59972, c4c7a3ed, 363b94d3 | junction-commit-detail-whole-patch, the per-file load (question 60: (b) with (d)) | A commit's patch below 262,144 characters is read whole through a pooled buffer; a longer one stops git there, keeps the first file if it is complete, else reads the opening file alone (`-- :(literal)path [old path]`); another file is read on its first visit, the previous file's diff stays on screen until it lands (no "Loading…" frame), and after a file lands the next and previous files are read ahead (AsyncLoader producers, none on the UI thread). Readers of the parsed patch: `BuildCommitBody`, `PrefetchHighlight`, `CurrentDiffTarget` (fullscreen, Ctrl+D's binary refusal), `ComposerPosition` (range detail, still whole). Real window (NativeAOT, the 4K at 150 %, 4 holds, 0 foreground takes), idle-gated, alternated ×2: History walk on jrepo, 20 Downs 400 ms apart, 9.9–10.2 → 1.4–1.9 MB a key on all threads, UI 39.5–40.3 → 37.7–38.3 KB, GCs 14–15/11–12/4 → 2–3/1/0 per 20 keys, git runs 10.7–10.8 → 10.0–10.5 a key, UI time 1.3–1.8 ms either way; a47c1ffe (7.2 M characters, 278 files) key walk 1 frame a key, median 1.8–2.0 ms (before 2.0–2.1; without read-ahead 11 of 22 keys waited 2–3 frames), read-ahead +1.2 % bytes a key (1,969 → 1,993–1,995 KB), git runs 1.50 → 2.33–2.46 a key (each file read once, sooner), no GC added; a click on a far file 34.5–45.9 ms in 2 frames, the old diff kept (before 1.7–12.2 ms, 1 frame); revisits 1.5–6.8 ms; the first diff row 319–335 → 235–248 ms; a small commit (d385bc89) unchanged. HultUI's last 300 commits 628.7 → 115.4 MB on all threads (−82 %), GCs 22/17/8 → 0/0/0, kept up to 32.0 → 1.0 MB. All 948 files of the 47 big commits (jrepo 480) read alone equal their slice of the whole patch. step-ab (f542197b) `-Pairs 2`: AOT 0/0, A/A 0; JIT pair 1 0/0, pair 2 two a11y selection-walk rows +10–19 % (A/A 0; the suite never references Junction: noise). CommitPatchTests 8 (reverse edits of (b) and (d) fail); Junction 1,138, Headless 1,586 pass. |
| 14 | 6b70bcda, 8ba5a95f, eb4e059a, fb330d48, f6d1c32e, f75abdcd | dotnet-junction-watcher-debounce-timer + reactivity-junction-watch-index-staging (question 58: yes) + reactivity-junction-watch-ignored-paths | (b) `GitWatcher` debounces on one re-armed timer, not a CTS + `Task.Run` + `Task.Delay` a event: NativeAOT probe, 1,000 files written 1 ms apart, 9,428–9,456 → 5,817 B a file (a bare FileSystemWatcher 5,814), exceptions 2,765–2,797 → 0, still 1 callback. (c) An index rename is told when its entries changed (path, mode, object id, flags): outside `git add` and `restore --staged` reach Changes (1 callback, 12 git runs); the 53-operation probe 3 fixed (4 of 60) on both backends, 0 regressions, stale 7 → 4 (files) and 8 → 5 (reftable); extra callbacks 15 of 60 in the survey's variant → 1 of 60 (an outside checkout, pull or stash and in-app actions no extra reload; over Changes an outside switch or in-app checkout draws 1 more build and frame, a load the base dropped as superseded now lands). Two follow-ups: `Forget` no longer counts an index write alone as untold (every in-app stage ran a preload, 19 → 22 git runs), and the watcher reads the index's baseline off the UI thread as it starts, kept only if the index is 250 ms older than the watcher (a fresh clone's first `git diff` writes the index even with `GIT_OPTIONAL_LOCKS=0`: `FixtureQuietTests` caught +1 reload and +2–16 git runs on open; start back to 0 callbacks, 25–28 git runs). (a) Events under a folder `git check-ignore` says is ignored ("folder/", no `--no-index`, so a force-added file is still heard) and a folder's own Changed reload nothing. Headless over Changes per build 2 callbacks / 22 git runs / 4 builds / 4 frames / ~2.9 MB → 0 / 1 / 0 / 0 / 0.22 MB, a rebuild → 0 / 0 / 0 / 0 / 0.14 MB, after a touched source file 4/44 → 1/11; real window (NativeAOT, the 4K at 150 %, 2 holds, 8 launches, 0 foreground takes) over Changes a build 2/22/4/4, 153 KB UI, 3.06 MB → 0/1/0/0, 0 KB, 0.26 MB, a rebuild → 0.18 MB; over History 0.41–0.47 → 0.17–0.27 MB; an outside switch over Changes 2 callbacks / 30 git runs → 1 / 19. ReviewTests on 2 cores (affinity 0x3) 5/5 at fb330d48 and at f6d1c32e. step-ab (c6a389d9) `-Pairs 2` JIT + AOT: no row slower in both pairs, 0 allocKB moved (JIT pair 1 virtual/insert +10 %, icons/mount +28 %, not repeated; A/A video bar fade +17 % JIT). Every new test fails under its reverse edit; Junction 1,125, Headless 1,584 pass. REACTIVITY.md (the index trap rewritten, a working-tree section with three traps); GitProcess gains an internal `RunWithStdin` with a timeout. |
| 14 | d577e9db, 0bb00a28, b7adc82b, 3e76c688, 28c2364d, 8c2fb288, b3ac365c | layout-junction-wrap-resize-lead + layout-hover-removed-row-no-frame | (a) With a wrapped diff shown, a resize and a file-list splitter drag hand the build the body's width plus or minus the change, a resize crossing no breakpoint or scale builds only the view, and a height-only resize builds nothing; a wrapped code label's flex basis is its real width, not 0 (3e76c688: each new row was first laid out at zero width, one word a line, ~20 KB a line, which the lead's 400 height measures pushed out of the 4 MB layout cache: Changes with 400 rows splitter +33 % KB before it), and the sign column is held at 16 px only while lines wrap (28c2364d: 3e76c688 moved the code 2–3 px in 54 of 216 unified wrap-off frames). NativeAOT, idle-gated, alternated ×2, per step, before (4a1d593f) → after. Commit view, 200-line prose: 4 px width 2 → 1 frames, chrome parts 6 → 0, PatchFroms 291.7 → 51.2, 540 → 278 KB (−48 %), 6.39 → 4.11 ms (−35 %); splitter 446 → 265 KB, 5.4 → 3.3 ms (−39 %); height-only 180 → 3.2 KB, 0 builds; real window (the 4K at 150 %) 543.9 → 279.0 KB, 4.82 → 3.78 ms, 1 px physical 574 → 279 KB, splitter 2.80 → 2.01 ms (−27 %). Changes, 400 rows: unified width 653 → 382 KB and 7.0 → 5.0 ms, splitter 554 → 351 KB and 6.7 → 4.3 ms, split width 1,062 → 446 KB, splitter 1,064 → 450 KB and 8.0 → 4.6 ms; real window splitter 554 → 351 KB, 3.99 → 3.27 ms, 2 → 1 drawn; ~200 rows −40…−49 % KB, −33…−39 % time. Pixels: 216 settled frames (Commit and Changes 400 rows, unified and split, wrap off and on, widths 1,440 → 760, the 1,406 breakpoint, two heights, scale 1.5 and back) byte-identical to 4a1d593f's (base A/A 216/216); 0 stale against a full render; steps that drew twice 17 → 1 (the splitter release draws twice before and after). (b) A removed row's leave asks for no frame of its own: Meridian's tab switch with the pointer on the map list 2 → 1.5 frames a switch (to Requests 1 frame 4 of 4; back to the map still 2, the new row's tint), same-pixel frames 4 → 0, render visits 263 → 231.5, 1.10 → 0.93 ms headless; 0 stale of 8. step-ab (4a1d593f) `-Pairs 2` JIT + AOT 0/0 (A/A JIT 6 a11y rows slower: noise), after the fix `-Pairs 1` 0/0, no allocKB moved. Tests (DiffFrameCountTests +4, HoverAfterRebuildTests +2, a zero-width-layout spy 8c2fb288) fail under reverse edits but the tint guard; Junction 1,130, Core 5,086, Headless 1,586, Meridian 679, Vesper 935 pass. LAYOUT.md (lead a splitter like a resize; build only what reads the width). 1 hold, 0 foreground takes. |
| 14 | ca77f7d9, 33dd33be, 7a0ed204 | painting-vesper-pointer-up-frame + painting-scrollbar-tween-tail | (a) Vesper's root release handler is passive (it only cancels the context-hold timer, ends a right-button mark, clears `_findResizing`): NativeAOT, alternated ×2, a click 2 → 1 frames (the 20 release frames were all identical to the frame before), UI time 4.0 → 2.1 ms headless at 1.5, 2.4 → 1.3 at 1.0; real window 20 → 10 frames per 10 clicks, 1.59–1.63 → 0.93–0.97 ms a click (the 4K at 150 %), 1.59–1.67 → 1.00–1.01 (the 1440p at 100 %). A right click's release still draws one frame (the mark's rebuild under the held button replaced the hovered row, and the release settles the hover; not checked for identical pixels). (b) `Scrollbar.SetHover`'s tween ends at its target within half a device pixel: a bar visit (on and off) headless 120 Hz × 1.5 30 → 18 frames, Junction 60.8–61.0 → 36.1–36.4 ms, Meridian 33.8–35.0 → 20.2–20.3, Vesper 57.5–57.9 → 34.2–34.8; 200 Hz × 1.0 48 → 28 frames, −41…−44 %; real window (120 Hz; no 200 Hz monitor that day) 31 → ~19 frames, Junction 21.2–21.6 → 13.0–14.8 ms, Meridian 10.4–10.5 → 6.7–7.0, Vesper 18.0–19.6 → 11.3–12.1 on the 4K, the same on the 1440p. Of the 6 frames dropped each way up to 6 were identical, the rest moved an antialiased edge less than half a device pixel in all; every frame still drawn hashes as the uncut frame at its step (72 visits), the last equals the settled frame; at 200 Hz × 1.0 4 identical mid-curve frames stay (17 → 4). Pixels (a): presses identical, 140 forced-frame checks a run, 0 misses. step-ab (dda85a2c) `-Pairs 2`: JIT pair 1 two RowHeights rebuild rows +22–29 % with the same rows +19–25 % in A/A (noise), pair 2 clean; AOT clean; no allocKB moved. Tests (PaneMoveTests +2, ScrollbarHoverTests theory at scales 1/1.5/2) fail under reverse edits; Core 5,086, Headless 1,589 (goldens), Vesper 937, Meridian 679, Aperture 363, Fluent 34, Junction 1,138 pass. 2 holds, 0 foreground takes. |
| 14 | 0fdd59a6, c8b16601, 4b0796b3 | junction-changes-save-same-frame (option (a)) + reactivity-vesper-nav-on-arrival (the slow-local-folder case: question 61) | (a) A watcher event over Changes starts the view's own loads (and the colours) in `Reload` without a build and lets the landing build. NativeAOT, idle-gated, alternated ×2: a save of a text file 2 → 1 frames and builds, UI KB 184.7 → 137.6 headless, 177.3 → 137.1 real window; of a C# file 3 → 1 (today's first frame drew the diff uncoloured), 393 → 154 headless, 375 → 149 real window; the last frame as early or earlier (626/609 → 595/599 ms with the debounce); every headless last frame equals a full build. (b) Vesper's navigation (folder, cursor, marks, history, `PaneDirty`) applies when a local listing lands, or at the 350 ms connecting delay; `IsConnecting` reads the cheap fields before `IsLoading` (which made the build rebuild when a load started: why the survey's half-prototype got worse); the root key handler is passive and asks for its frame itself, except after a navigation key whose navigation waits (an ignored key such as F13 still draws one frame). Real window (the 4K at 150 %, a11y on): frames a navigation 1.90/1.80 → 1.00, mixed frames (the new name over old rows) 0.90/0.80 → 0, window builds 2 → 1, part builds 5 → 4, patched 71 → 62, made 201.5 → 190.5, UI KB 308.5 → 289.2, time to the final frame 9.6/8.1 → 2.5/2.6 ms; a real local folder lands in ~2.5 ms. Shares and archives unchanged (name at 15–17 ms, connecting block at 407–412). A local folder slower than 350 ms (a listing held 700 ms) shows its name at 405–410 ms with the connecting block instead of at 16 ms over the old rows (question 61). Tab changes and pane swaps apply a waiting navigation first. step-ab (3d5e30df) `-Pairs 2`: JIT pair 2 video bar fade +14/+17 % (seen in step 5), AOT pair 2 six shelf-walk rows −25 % with the same six +35 % in A/A: noise; no allocKB moved. ChromePartTests +2 and NavigationArrivalTests 2 fail under reverse edits; Junction 1,140, Vesper 939 (+4 skipped), Headless 1,589 pass; ReviewTests 3/3 on 2 cores. REACTIVITY.md two sections. 2 holds, 0 foreground takes. |
| 14 | 4c6b3658, 0f568ac1 | reactivity-vesper-nav-on-arrival, the slow local folder (question 61: (b)) | A local folder whose rows are not there 50 ms after the key moves the pane: its name over the existing waiting block (spinner, "Connecting to C:", Cancel), the rows landing into it; never the new name over the old rows; a folder that lands within 50 ms keeps its single frame; shares, servers and archives unchanged. Why 50 ms: in a real window (warm cache) 61 files reach their frame in 2.5–2.9 ms, 1,000 in 3.1–6.8, 5,000 in 5.5–8.7, 20,000 in 12.0–17.2, each one frame; 50 ms is 3 frames at 60 Hz. Real window (NativeAOT, idle-gated, alternated ×2): a local navigation still 1.00 frame, 0 mixed, 1 window build, 4 part builds, UI 289.2 → 289.6 KB, last frame 2.8/2.6 → 2.6/2.9 ms; a 700 ms local listing: name and waiting block at 377–378 → 63–66 ms (headless 404–410 → 93–96), rows ~710 ms, 0 mixed; the archive (name 2–3 ms) and the share (name 15–16, block 394–412) unchanged. step-ab (315061d2) 1 pair: JIT video bar fade +13–15 % and seven a11y rows −10…−16 % with no a11y code changed, AOT icons/mount 600 −11/−13 % (seen in step 5's A/A): noise; no allocKB moved. `NavigationArrivalTests.ASlowFolder_ShowsItsNameAndTheWaitingBlock_NeverOverTheRowsItLeaves` fails at 350 ms and without the block; Vesper 939 (+4 skipped), Headless 1,606 pass. REACTIVITY.md. 2 holds, 0 foreground takes. |
| 14 | 9de116fc, dc9a2e99 | layout-hover-follows-scroll (question 59: yes, after before/after images) | A drawn frame in which a scroll view's offset moved (wheel, key, scrollbar, reveal, code, clamp, sticky) hit-tests the resting pointer again before a11y and drawing (`Window.FollowScrollWithHover`, `ScrollViewElement.ContentMoves`, `HitTester.HitTestRealizing`, all internal): leave/enter, hover style, list tint and cursor move in the scroll's own frame. A showing tooltip whose owner scrolled away closes; nothing follows while a press is held (the release asks for the frame that follows) or with the pointer outside the window. Real window (NativeAOT, the 4K at 150 %, 120 Hz, one 113 s hold, alternated ×2, pointer placed in-process): Junction History wheel 1.03 → 1.00 frames a notch, 0.883/0.865 → 0.878/0.863 ms, 8.0 → 8.5/7.9 KB; held key 1.03 → 1.00 frames, 1.022/0.959 → 0.952/0.909 ms; Vesper Detail wheel 1.00 either way, 1.070/1.065 → 1.076/1.046 ms; held key 1.095/1.107 → 1.104/1.129 ms. Headless Junction 1.498/1.492 → 1.473/1.454 ms, +0.3 KB (the date now under the pointer starts its tooltip delay). Row under the pointer hovered 0/4 → 4/4. The old 1.03 was 35a973cb's settle drawing a second frame after a notch recycled the hovered row. Per scroll frame one more hit test of 12–33 visits, 0 B. step-ab (bc7e05f0) 2 pairs: AOT clean; JIT pair 2 video bar fade +15 % (noisy in steps 5–8); no allocKB moved. `HoverFollowsScrollTests` (8): six guards each fail under a reverse edit (7, 2, 1, 1, 1, 1); Core 5,086, Headless 1,614, Junction 1,140, Vesper 939, Meridian 679, Aperture 363, Reel 51, Fluent 34. ELEMENTS.md "Hover follows a scroll under a still pointer". |
| 14 | c7603ad2, 5fc7d747 | a11y-overlay-open-close-part | Opening or closing a hit-testable overlay puts its part under the root or takes it out (`SwapOverlayParts`) in one diff in build order; a walk frame swaps the parts first, and a frame that needs a whole tree still builds one. Two things only the whole build used to tell are told on their own: a popover anchor's expanded state on an element with children (to the walk), and a menu entry whose flyout opens or closes (its menu's part, `PinContextMenuItem`). Real window (NativeAOT, the desktop UIA listener, the 4K at 150 %, 4 holds), before → after, a11y KB / UI-thread frame KB (bridge off): Junction History context menu open 102.3 → 8.6 / 213.4 → 119.8 (113.8), close 99.9 → 0.8 / 100.8 → 1.8 (1.0); palette open 117.0 → 16.3 / 267.7 → 166.1 (150.7), close 101.4 → 1.4 / 101.7 → 1.7 (0.2); Vesper palette open 34.6 → 17.1 / 348.6 → 331.1 (314.0), close 18.7 → 1.6 / 19.1 → 1.9, the recent-folders popover open 22.4 → 5.6 / 56.8 → 42.8, close 17.2 → 0.4, a tab's context menu open 21.1 → 1.7 / 28.0 → 8.4, close 16.9 → 0.4; Meridian palette open 17.9 → 11.3 / 88.5 → 81.9, close 8.0 → 1.4 / 8.3 → 1.8; whole trees 1 → 0 on every open and close. Event streams 117/117 identical; audit (7 suites) 0 STALE, 0 WALK-VALUE/EVENT, 6,809 walks, 10 fallbacks; a cross-process UIA client read the same overlay tree and focus in all three apps. step-ab (f66f6e03) `-Pairs 2`: JIT pair 1 video bar fade +17/+19 % (moved both ways in steps 5–6), pair 2 and A/A clean; AOT clean; no allocKB moved. `A11yOverlayTests`, `A11yLeafPatchTests` compare UIA and AT-SPI against a forced build (5 reverse edits each fail 1–14); Windows Core 5,086, Headless 1,606, Linux bridge 104, Junction 1,140, Vesper 939, Meridian 679, Aperture 363; Fedora Linux bridge 104, Headless 1,426. ACCESSIBILITY-PLAN.md. |

## Landed, round 15

Moved from the ledger at round 17's survey (2026-11-19).

| Round | Commit | Candidate | Before → after |
|---|---|---|---|
| 15 | dddc6f8d (docs only) | text-junction-zh-fractional-drag (step 1, the review objection; measured: a one-time growth, no code change) | Bisected headless on NativeAOT, 1,418 → 1,378 physical px at scale 1.5 (945.3 → 918.7 logical), UI KB a step: all of round 14 52.9, none 42.1; without 03db4ec5 only 29.2, without eb5fa22d only 65.2, without cb6132b4 only 52.9 (BiDi text only). The cost is 03db4ec5's larger bound: the zh README first passes 8,192 words in this drag, so one step allocates 983 KB (960 KB the word cache's slot arrays growing 8,192 → 16,384); the other 39 steps 28.9 KB against 42.1. Whole widths show it too (59.6 → 64.5 KB) when the growth falls inside the measured steps; the survey's whole-width walk had it before them. Real window (NativeAOT, GL, the 4K at 150 %, 1 physical px steps, idle-gated, alternated ×2, 2 holds, 12 launches, 0 foreground takes), round 13's text → now, UI KB and UI-thread ms a step: zh first 40 steps 42.4 / 10.24 → 53.1 / 9.75 (29.1 KB without the growth step), next 40 39.8 / 10.30 → 25.9 / 9.92 (−35 %; GCs 1/1 → 0/0); ja 54.2 / 9.74 → 48.5 / 9.88, next 60.2 / 10.22 → 75.3 / 9.96 (51.3 without its growth step); the 154k file 5,374 KB / 39.4 ms → 69.4 / 17.1, next 5,533 / 40.2 → 117.4 / 17.8 (it grows once more, to 32,768 slots, 1,920 KB). Headless within 0.6 KB a step. A slot table that grows without copying would add a step to every lookup to save ~1 MB once a process: not built. The survey's `R15_OLDTRIM` switch ran the natural-word lookup twice on a miss; fixed in `r15b1\r15b1-probe.patch` before the bisect. DECISIONS.md "A full word cache takes every word" (rounds 14 and 15). No code changed, so no step-ab or test run. |
| 15 | b392375c, 9b8711ed, f48728e9, 386d52da, 7ffaa5ca | painting-release-settle-now (the review objection to 9de116fc and ca77f7d9) + painting-junction-row-press-frames + painting-modifier-key-frames (question 63: (a), each app) + painting-rte-number-labels | (a) A release with nothing marked settles hover or follows the scroll at once and asks for a frame only for a tint, a handler run or DevTools: headless Meridian row-release frames 10 (9 identical) → 1, walk release 6/6 identical → 0, Vesper right-click release 6/6 → 0; NativeAOT UI time Meridian release 1.15–1.21 → 0.18 ms, a whole click 3.39–3.46 → 2.54–2.61 ms (−25 %; its row move +8…+13 %, the release's leftover work moved there), Vesper release 1.86 → 0.01 ms; real window Meridian release frames 10 → 1, 174–177 → 158–164 Mcycles. Hover enter/leave handlers can now run at the release, before any frame. (b) The 14 right-click-only row press handlers are passive (13 Junction, 1 Meridian): History press frames 10 (10 identical) → 0, release frames 10; AOT a press 1.90–2.03 → 0.005 ms, a click 6.07–6.52 → 4.31–4.44 ms; real window 20 → 10 frames for 10 clicks, 186–189 → 158 Mcycles (3 identical press frames left on the Commit view's selectable diff text, round 14's declined case). (c) Each app's root key handler is passive and draws no frame for `KeyChord.IsModifierKey`, no framework change: headless all five apps Shift 5 → 0 frames, Ctrl 5 → 0, a held Shift 16 → 0; AOT a key-down 0.4–7.4 ms → ≤ 0.01 ms; real window Junction, Meridian, Vesper 5 / 5 / 31 → 0 frames both holds, a held Shift 89–102 → 19–20 Mcycles in Junction. (d) Numbered items' labels from a cache: editor click and caret frames 0.78 → 0.00 KB, typing 2.59 → 1.80 KB (AOT the same), time unchanged. Headless at 1.5, 120 Hz; timed runs NativeAOT, idle-gated, alternated, 2 passes of 2 pairs; real window the 4K at 150 %, 120 Hz, UIA listener on, 2 holds of ~122 s, 0 foreground takes, 0 nvlddmkm. Pixels: 0 misses in 451 forced-frame checks (base 176, 0); goldens pass. step-ab (d0cfaa9f) `-Pairs 2`: JIT pair 1 video bar fade +15 % and 2 faster, pair 2 0/0, A/A 0/0; AOT pair 1 six shelf walks +29…+33 %, pair 2 0/0, A/A 0/0; no allocKB moved, no pair-1 row reaches the changed code. Every new test fails under a reverse edit; 9de116fc's and b0afee8b's guards still catch theirs. Windows Core 5,086, Headless 1,617, RichText 62, Fluent 34, Vesper 945, Meridian 680, Aperture 364, Reel 52, Junction 1,143; Fedora Headless 1,437. ELEMENTS.md (a release settles hover; a one-button handler is `OnPassive`; "A root key handler"), REACTIVITY.md's trap names modifier keys. |
| 15 | 1dbeae43, b682c76d, c645e728, 47790f26, 9f7b7015 | reactivity-junction-save-colours-cover (the review objection to 0fdd59a6) + reactivity-junction-reveal-in-frame + reactivity-junction-save-git-set | (a) The early colours ask in `ReloadChangesView` reaches 8 lines past each hunk on both sides (sweep 0/3/8/16/32: 3 misses a line added 5 below a hunk and 4–8-line pastes; 8 covers every one-line edit that joins a hunk, 3 lines of context growing it by at most 7; 16 adds 8 tokenized lines to every in-place save): headless NativeAOT, a save that adds a line, frames, builds and tokenizes 2 → 1, UI 490–552 → 298–309 KB (−40 %), all threads 2,424–2,506 → 1,942–1,991 KB (−20 %), UI time 4.5–5.3 → 3.0–3.2 ms; in-place saves the same frames and UI KB, all threads +3…5 % (65 → 73 lines tokenized); a 12-line paste still 2 tokenizes; real window 3 → 1 frames, 309–358 → 187–208 KB UI, 2,261–2,332 → 1,833–1,880 KB all threads. (b) The Commit tab's and Changes' caret reveal also runs in `OnAfterBuild`, the after-frame call kept as the check: headless AOT frames a key at the edge, Changes (61 files) 2.70–2.75 / 2.00 / 2.00 → 2.00 / 1.00 / 1.00 at 400 / 100 / 33 ms (UI time −20…−45 %), Commit tab 2.90 / 3.00 / 2.05 → 1.90 / 2.00 / 1.15–1.30 (−25…−37 %), builds and KB unchanged; real window Changes 39 → 30 frames for 10 keys, 42–45 → 23 for 20 held, Commit 40 → 30 and 43–51 → 25–32. 47790f26 (Core): `ScrollRangeIntoView` treats a band out of view by less than 0.01 as in view — on Fedora the file list laid out alternately 711 and 711.00006 high, so the check moved it 0.00006 and drew a second identical frame (1 key in 28). (c) A save runs 7 git commands, not 11: each list's two diffs are one (`--raw --numstat`), one `status` a generation is shared by the summary and Changes, HEAD's message is kept while the refs generation stands; a save's rows land ~180 ms sooner (headless 708–802 → 537–588 ms after the write with the debounce, real window 699–831 → 519–590), all threads −4…−6 %, UI KB and time unchanged; outside ref operations 19 → 16 commands. Real window: the 1440p only (100 %, 200 Hz; the 4K was not attached), 3 holds, 0 foreground takes; watcher events and `git status` sometimes came 0.7–1.8 s late on both sides (those saves left out). Watcher probe as the survey (files 29/29, 4 stale, 0 regressions; reftable 29/29, 5 stale, 0 regressions); outside-operations walk 48/48 views equal a load that shares nothing, before and after; every settled frame equals a full build's. step-ab (0b46b11e) `-Pairs 2` JIT + AOT 0/0 both pairs, A/A 0/0, no allocKB moved. Tests fail under reverse edits; Windows Junction 1,147 (at 47790f26 one `GitWatcherTests.ABurstOfEvents` failure, 2 callbacks for 1, then 15/15 on 3 reruns), Headless 1,617, Core 5,087; ReviewTests + ChromePartTests on 2 cores 45/45 four times but in 2.7 / 7.8 / 19.0 / 4.6 min (gaps between the fixture's git pushes; base not run on 2 cores); Fedora Junction 1,146 of 1,147: `DiffRowKeepTests.TheHighlightLanding_MakesTheRowsOnScreenAgainInColour` fails, also at 0b46b11e. REACTIVITY.md: ask early for what will land; reveal in `OnAfterBuild` too; loads at one generation share a command run; keep what an event cannot change. |
| 15 | 0df2fd9c | junction-diffrowkeep-fedora-race (not perf; found by step 3's Fedora run) | `DiffRowKeepTests.Hosted` counted rows 3 frames after the list showed; on Fedora git starts in a few ms, so the colours had landed first (31 plain rows, the tokenize 17–30 ms later); it failed on Windows too when run alone (4 of 4) and at 02bc12a5. An internal `JunctionApp.HighlightHold` (`Task?`, null by default) the tokenize worker waits on after its rest; the test holds the colours, sees plain rows, releases them and sees them made again (a reverse edit fails 6 of 6 on both OSes). Fedora: the slnf 22/22; Junction 1,147, Meridian 680 (+4), Aperture 364 (+21), Reel 52, each alone in a private D-Bus session with an unlocked keyring. |
| 15 | 6138cd52, 37707918, f683ad22, 46d1f653, 51f0f87f | dotnet-junction-commit-pane-keeps-detail + dotnet-junction-patch-buffer-shared-pool (the review objections to c4c7a3ed and d9a59972) + dotnet-junction-git-second-process + junction-ctrl-d-kept-patch | Real window (NativeAOT, guarded, the 1440p only at 100 %, 200 Hz; 4 holds, 16 launches, 0 foreground takes; each change by its own probe switch, alternated ×2). (a) The Commit tab lets go of the last commit's diffs when another detail lands: heap after a full GC back in History 28.13 / 32.17 → 25.27 / 25.47 MB (the 6.04 / 6.06 MB base freed only on the next Commit-tab build is never held), LOH and GC counts the same. (b) `RunUpTo` rents from a pool of its own, not `ArrayPool<char>.Shared`: after 120 History keys heap 17.00 / 19.74 → 15.12 / 18.58 MB, LOH 2.57 / 3.07 → 1.57 MB; a deterministic probe (120 commits on 4 threads) kept 4.9–5.9 → 2.0 MB, allocated 18.5 → 15.6 MB first pass and 13.6 MB both sides warm. (c) The second process was conhost.exe, a child of git.exe (`CreateNoWindow` from a GUI app still gives a console program a hidden console): `ProcessStartInfo.StartDetached` (new in .NET 11, DETACHED_PROCESS) on Windows only (on Unix it starts a new session): 22.1–22.4 → 14.3–14.4 ms a git run (median, −35 %), 2.00 → 1.00 processes a command (868 for 434 → 411 for 411), start-up 52 → 26 processes; stdout, stderr, stdin, exit codes, kill-on-cancel and the job object as before; a run given no stdin reads an empty input instead of the app's. Together: a big-commit walk then History 32.18 → 18.2 MB after a full GC; a 120-key History walk at a reading pace heap 18.4 / 25.0 → 10.1 / 12.0 MB, all threads 143 / 165 → 64 / 70 MB, GCs 12–13/6/4 → 6–7/3–4/3 (mostly (c) by timing: the same 183 detail reads, colour `git show`s 29 / 26 → 6 as fewer details land after the next key). (d) Ctrl+D during a first visit checks the selected file's own diff, or waits for its patch and runs when it lands (two headless tests). Order effect: within each pair the later launch allocated more on its History walk, whichever side it was: alternate sides between holds. step-ab (59555a1c) `-Pairs 2`: no row slower in both pairs on JIT (A/A 3 slower); AOT "a11y/tab among 10 fields after 2,000 rows, AT-SPI" +12–13 % both pairs with the suite's source identical on both sides (noise), A/A clean; no allocKB moved. Five new tests fail under reverse edits; Windows Junction 1,152, Headless 1,617, Core 5,087; Fedora Junction 1,152 twice (alone, private D-Bus, keyring). REACTIVITY.md (a view's kept state goes when its owner is replaced), NATIVE-AOT.md (`ArrayPool<T>.Shared` keeps arrays on every thread). |
| 15 | a16c8f42, 071070a9, 5b9d12dc, 0a7d0981 | reactivity-posted-drain-bound + question 62 (b) (a framework user's report; the user's request) | (a) A drain pass runs at least one posted action, then stops at half of `DisplayHz()` read on the platform's `TimeProvider`; order kept; a throwing action leaves the rest queued; `_liveFrameQueued` is the count left; the WinForms `HostNextFrameIn` path needed no change. (b) Each pass runs in one reactive batch under `AutoBatch`, flushed before animations, layout and render; what the flush's rebuilds post runs in the same pass while the budget lasts; after a throwing action a throwing build in the flush is dropped so the action's exception propagates; a pass started inside an open batch flushes it and sets it aside for the pass (internal `ReactiveRuntime.SetAsideBatches` / `RestoreBatches`, no public API), which also fixes a click handler that runs a nested loop. The report's repro: 100 posts 100 → 1 build (`PostedWorkTests`). New PerfSuite rows (a16c8f42, `Op.Detail`), JIT, idle-gated, 2 runs identical, base → (a) → (b): a burst of 500 with 20 ms builds 1 frame of 10,000 ms with 500 rebuilds → 500 frames of 20 ms → 1 frame and 1 rebuild drawn at 20 ms, UI time 11.75 → 89.5 → 0.17 ms, 106,767 → 235 KB; a 50 ms stream for 2 s with 60 ms builds 1 frame of 2,400 ms (40 rebuilds) → 40 frames → 34 frames of 1 rebuild, longest 60 ms, last change at 2,040 ms; a 5 ms stream with 20 ms builds 1 frame of 8,000 ms (400 rebuilds) → 400 frames, last change still at 8,000 ms → 101 frames, longest 20 ms, last change at 2,020 ms, 85,413 → 22,956 KB. Real window (NativeAOT, the 1440p only at 100 %, 200 Hz, 2 launches a side, 2 holds, 0 foreground takes): a 5 ms stream for 1 s 200 builds in one 4,035 ms frame with a key handled ~3.7 s after its push → 47 builds in 47 frames at 45 fps (median 21.5, longest 37 ms), the key handled 4–7 ms after; a 50 ms stream one 2,460 ms frame → 15.5 fps, the key 8–9 ms after; Aperture Home (7 posters) builds 7/7 → 6/7, frames 4 → 4. tests/ audit: no test reads a rebuild after a posted write; Aperture `PartTests.ABuildALoaderAsksFor_BuildsTheParts` counted two loads landing in one pass (2 builds, 5 part builds → 1 and 3; it asserts the single build now). step-ab (be4c1084) `-Pairs 2`: JIT a 6 µs wheel row (0.0057 → 0.0066 ms) in both pairs and the bar fade in pair 1, AOT the six shelf walks +37 % in pair 2 only, A/A 0/0, no allocKB moved; a filtered re-run of every flagged row 0 slower in all four pairs (noise). Reverse edits fail their tests ((a) 4 tests and the live-frame count; (b) four edits). Windows every project (`dotnet test HultUI.slnx -c Release`, 9 min) pass; UiTests opted in (LiveResizeFrame, SdlLoopPass, FramePacing) 14; Fedora the slnf plus Junction 1,152, Meridian 680, Aperture 364, Reel 52. REACTIVITY.md, THREADING.md, HEADLESS.md, the PerfSuite README. |
| 15 | 6cfc581a, bc2caab5, a6c48598, e01fe92c | layout-vesper-wrap-resize-no-build + layout-junction-wrap-keep-rows + junction-review-cards-resize-stale | NativeAOT probe host, base c5ee06b7 against after, alternated ×2, idle-gated; real window the 4K at 150 %, 120 Hz (2 holds, 0 foreground takes). (a) Vesper's wrapped reader and compare view keep their rows and build nothing on a resize (`FitWrappedRowsInPlace`; with a Brief or Thumbnails grid behind it still builds): headless per 4 px step reader on TODO.md 280.9 → 24.3 UI KB, 6.50 / 6.59 → 6.24 / 6.16 Mcycles, builds 1 → 0, rows made 37 → 0; height-only 61.9 → 2.3 KB; aaa-long.txt 301.6 → 93.1 KB; compare view 698 → 297 and 428 → 137 KB, 12.97 / 13.02 → 11.86 / 11.83 Mcycles; real window reader 280.9 → 24.3 KB, 1 px physical 274 → 17.6, height 79 → 2.7; compare 1 px 673 → 266 KB, 19.24 → 17.15 Mcycles; 1.06 frames a step both sides. (b) Junction's wrapped diff keeps its rows over a width change, and kept rows' code labels get the new flex basis (`RebaseCodeLabels`; the prototype's old basis left a one-token line 688 px past its row, an existing DiffWrapTests case; a zero minimum instead made Changes split worse, 465 → 779 KB): 400 px drag (100 steps, 405 rows) 399.6 / 391.9 → 276.8 / 269.2 KB a step with no layout-cache miss (text measures 9–13 KB a step both sides); headless Commit 279.5 → 152.6 KB (rows 18 → 0), splitter 258.9 → 132.1, split 283 → 190, Changes 437 → 277, Changes split 465 → 371; 1 build, 1 frame a step either way; cycles −2…−7 % except Commit split splitter +6.5 % headless (raster render), −15 % in the real window: kept; real window 282.8 → 154.5 KB, splitter 259 → 132 KB, rows 18 / 11 → 0 (width steps drew 2 frames a step on both sides at 16 ms pacing; not chased). (c) A review's cards are measured again on a resize with lines unwrapped: 0 → 1 view build a resize step while reviewing; the card's row 363.5 px around a 318.3 px card now fits; a splitter step 2 → 1 frames. Pixels: headless 1× and 1.5×, Vesper 132/132 and Junction 146/146 steps a scale byte-identical to base, scroll offsets equal, the first frame equal to the settled one, 0 stale heights. step-ab (c5ee06b7) `-Pairs 2`: JIT 0/0 both pairs (A/A video bar fade −15 %); AOT pair 1 virtual/selection walk +11 %, pair 2 none, A/A none; no allocKB moved. New tests fail under reverse edits; Windows Vesper 947, Junction 1,153 of 1,154 (`TheKeyboardReachesTheCommentAgain`, 3/3 alone), Headless 1,631, Core 5,087; Fedora the slnf (Vesper 929) and Junction 1,154 (private D-Bus). LAYOUT.md. |
| 15 | 9a79076c, c0e935cd | text-wrap-width-range (plain path; the BiDi loop untouched) | A wrapped plain layout is kept for the widths that break it into the same lines, lo and hi taken from `BreakIntoLines`' and `SplitByCharacter`'s own decisions, and a Layout inside that range is answered with it; a memo bounded at 4,096 entries and 16 MB; `KeepsWrapRanges = false` (internal) is the reference. Vesper's wrapped reader, headless NativeAOT, base bf62f410, alternated ×2, idle-gated, 1 frame a step, 1 px steps at 1,440: the 602k-character archive 2,181 → 44 KB (−98 %), 21.9 / 20.8 → 3.6 / 3.6 ms; zh 133 → 31 KB, 5.4 / 5.2 → 3.0 / 3.0 ms; ja 126 → 58 KB, 4.4 / 4.3 → 2.8 / 2.8 ms; TODO.md 19.6 → 13.8 KB, 2.19 / 2.09 → 2.02 / 1.93 ms; 4 px steps archive 2,187 → 111 KB (21.5 → 5.2 ms), zh 138 → 69 KB; the archive's shape-cache misses 1,566 → 3 a step. Real window (the 4K at 150 %, 1 hold, 8 launches, 0 foreground takes): archive 1 physical px 2,179 → 35 KB, 21.5 / 21.1 → 2.9 / 2.6 ms, 4 px 2,182 → 78 KB; zh 1 px 131 → 24 KB, 5.4 / 5.5 → 2.6 / 2.5 ms, 4 px 135 → 50 KB. A whole new width costs the same (archive resize 23.1 / 22.9 → 23.4 / 23.0 ms); opening +22 KB (archive), +87 KB (zh); Junction's Files view and Meridian's response body the same KB in every phase, times within noise. Rows kept a 1 px step: archive 93.8 %, zh 91 %, ja 92 %, ko 92 %, TODO.md 95 %. Retained after a full GC: archive 16.9 → 16.5 MB, zh 13.5 → 13.7 (the memo 5.8 MB, 403 entries, on the archive). Equivalence: 7 documents × 5 styles × 3 modes × 47 drag widths, 5,038,170 layouts, 0 differ; 36,144 kept ranges probed at their ends: 108,432 widths inside answered by the kept layout and equal, 72,288 just past the ends laid out again and equal; in the suite Skia and Text `WrapRangeTests` on a trimmed corpus and `CacheBoundTests` (10 of 12 mutants caught; the 2 survivors redundant). Corpus hashes unchanged (48k 7A18AF8DE8E05271; 240k F09E9038726E4BD6; CJK wrap 0 of 1,344,616, 1E6F1A93894D0B6A / 6C7FA51792E8EB84). step-ab (bf62f410) `-Pairs 2`, rerun from the start after a Windows Update restart: JIT and AOT 0 slower both pairs; faster both runtimes and pairs: text/wrap resize −30…−37 %, richtext/open −45…−53 %, richtext/resize −26…−31 %; A/A JIT none, AOT shelf walks −44 % (noise); layout/cards create 300 +5 % allocKB (2,480 → 2,604, the memo filling in a fresh session; +0.3 % over 200 steps once full). Seven existing tests about breaking at each width opt out with `KeepsWrapRanges = false`. Windows Text 306, Skia 424, Headless 1,631 (goldens), Vesper 947, Meridian 680, Junction 1,154; Fedora the slnf (Text 306, Skia 424, Headless 1,451, Vesper 929), Junction 1,154 and Meridian 680 (+4), each in a private D-Bus session. DECISIONS.md, ELEMENTS.md. |
| 15 | c76804ff (docs), 985553a5, fbc53586 | media-interop-context-release (measured, declined) + media-player-cycle-growth (measured; ours fixed) | Reel on Vulkan, an Aperture-shaped dispose, the 1440p only (100 %, 200 Hz, HDR on); 11 desktop holds, 0 foreground takes, 0 nvlddmkm, no stall over 1 s. (a) Releasing the interop's hidden GL context once the last source gave its image back, 3 launches kept / 4 released: after the dispose private 155.9–158.2 → 147.6–149.7 MB, working set 147.3–149.6 → 147.2–148.3, DXGI local 44.7 → 38.4 MB; the next video slower: interop ready 0 → 29–30 ms, Open → first video frame 70–78 → 96–107 ms, Open → first window frame 63–66 → 86–96. The survey's ~40 MB private / ~17 MB resident was everything libmpv, CUDA and the driver leave after a first video; the context itself holds ~9 MB of commit and < 1 MB resident. Declined (DECISIONS.md c76804ff): ~30 ms on every later video, and a safe release needs every GL user to register first (Aperture makes the next episode's mpv context before the old image is freed). (b) 10 open/dispose cycles, growth a cycle private / working set: Vulkan +1.07 / +1.23 and +1.02 / +1.10 MB, GL +1.70 / +1.97 and +1.36 / +1.39, `gpu-hwdec-interop=no` +0.88 / +0.91; managed heap flat at 2.8 MB, threads 27 → 21, process heaps no trend, GPU memory flat; all of it in one 1 GB reservation beside the GC's range that is NVIDIA's (it does not move with `DOTNET_GCRegionRange`; 31.9 MB on Vulkan / 54.8 on GL before any video); it stops with no player, a fake renderer through our interop path, mpv's software renderer, and a fresh GL context per video: recorded, not ours (DECISIONS.md). Ours, fixed (985553a5): the GL render context kept a wrapper per GPU source and never let it go, so every disposed player's sink stayed reachable; the GL surface now handles `ReleaseFrameTarget` and drops the wrapper at the next frame: managed growth a cycle +0.22 → 0 MB with a fake pixel-frame backend, +0.02 → 0 with mpv; open timings unchanged (first window frame 52–64 → 48–77 ms in one hold). step-ab (9bf34bbb) `-Pairs 2`: JIT 0 slower both pairs (pair 2 one faster, noise), AOT 0/0 both pairs (a11y/selection walk AT-SPI 29.3 → 26.7 KB allocKB both pairs), A/A clean. Two new tests fail under reverse edits (`GpuSourceWrapperReleaseTests`, `GpuFrameSinkGLTests.ADisposedPlayer_IsNotKeptByTheWindow`); Windows Media 87, Media.Backends 30, Platform.SDL3 64, Rendering.Skia 426, Reel 52, Aperture 364 (+21), real-window UiTests (Vulkan probe, GL sink, mpv GL, GPU source GL) 47/47; Fedora the slnf and Aperture and Reel each in a private D-Bus session, 0 failed. |
| 15 | 7ec0da59 | a11y-junction-compact-chrome-unnamed (correctness) | Junction's compact chrome (under 1,406 logical px) keeps its icon-only buttons' names: '' → "Search & commands Ctrl+P", "Overview 1" … "Files 7", "Fetch", "Unified", "Split", "Wrap", and the same bug fixed in Tree/List (Branches, Tags) and "Only main" (History); buttons named by their count alone ('1') → "Changes 4 1", "Pull 1", "Push 1" (the count moved into `ActionButton`, so a running Pull reads "Pulling…" on both sides); every name equals the labelled form's. Name raises a crossing (1,440 ↔ 1,400): History 9 → 0, Commit 11 → 0, Changes 11 → 0, Branches 10 → 0; on the real bridges UIA name raises 9 / 11 → 0, AT-SPI signals 66 → 57 and 72 → 61; structure and bounds raises unchanged; the reader's tree equal to a fresh build after every crossing. Event streams 117/117 identical; 10 headless Junction frames byte-identical. `CompactChromeNameTests` (4 cases) fail under a reverse edit. Windows Junction 1,158, Headless 1,631; Fedora Junction 1,157 of 1,158 — `ReviewTests.AResizeMeasuresTheCardsAgain_WithLinesUnwrapped` (a6c48598's test) fails intermittently on Fedora only (3/3 at dc76ff39, 1/3 at 9a79076c, 2/3 at 7ec0da59: a splitter drag draws 3 frames, 1 expected), older than this step. ACCESSIBILITY-PLAN.md rule. No step-ab (names only). |
| 15 | 9e470e7d, ae2020d2, fa6094f2 | junction-reviewtests-races (tests only; found by steps 6 and 9) | `ReviewTests.AResizeMeasuresTheCardsAgain_WithLinesUnwrapped` (Fedora, 3/3 · 1/3 · 2/3): opening the review fetches the request's head, and the watcher's reload landed 300 ms later inside the first splitter step on Fedora (git starts in a few ms): one build from the drag, then `GitWatcher.OnDue` → `OnExternalChange` and five loaders landing added 2 builds and frames; a6c48598 draws no extra frame. `ACaretMove_MakesTheRowsItMovedBetween_AndKeepsTheRest` (Windows 2 of 6: "20 rows made") and `TheKeyboardReachesTheCommentAgain` (once in step 6): the diff's colours landing (the highlight worker's posted result) remade the rows mid-key (2 rows → 18–22; the control Tab had just focused was in a remade row). Fixes: the shared `Hosted` disposes the watchers before any test body (fa6094f2, replacing 9e470e7d's single-test copy); every test opens the review through a shared `OpenReview` that waits for the review, `HighlightsPending == 0` and no builds for a while (ae2020d2). The class 5/5 on Windows, 5/5 on 2 cores (affinity 0x3), 5/5 on Fedora; before the colours fix 5 of 14 runs failed, under its reverse edit 3 of 6; Junction.Tests 1,158 on Windows and Fedora. `GitWatcherTests.ABurstOfEvents` is a different cause, not reproduced (Waiting). |
| 15 | 732824c3, 09e67a19 | junction-history-highlight-prefetch (question 65: (b); the user looked at before/after images and said "Commit it") | History's rest warms the Commit tab's colours only once the Commit tab has been opened in this session; `PickInitialFile` also skips the prefetch when the detail landed after the selection moved (the key rides in the closure the load already makes, 0 B). Real window, NativeAOT, jrepo, 2 pairs, alternated, idle-gated, all-thread KB a key: 250 ms, 80 keys, Commit tab never opened 541 / 555 → 403 / 403 (−25…−27 %), GCs 3/1/0 → 2/1/0, git 4.04 → 4.00 a key, tokenizes 2 → 0, UI 31.1 → 29.5 KB a key; 400 ms, 60 keys 4,104 / 4,702 → 440 / 440 (−89…−91 %), GCs 16/5/1 and 18/5/1 → 2/1/0, git 5.50 / 5.58 → 4.00, tokenizes 57 / 60 → 0; 250 ms after the tab was opened 1,100 / 1,105 → 924 / 925 (the late-landing skip: 3 of 40 loads); headless JIT 527 → 410, 3,436 / 3,534 → 404, with the tab opened the same both sides (772); 150 ms with the tab opened 37–43 of 80 loads late, tokenizes 14–15 → 1, 693 / 699 → 515 / 507 KB. The survey's 3.13 → 0.90 MB at 250 ms did not reproduce at 95eb37d4 (the prefetch seldom passes its two 120 ms rests at 250 ms now). The first switch to the Commit tab in a session: the first coloured frame 11.4 / 5.9 ms in 1 frame → 96.6 / 95.6 ms in 2 frames (the plain diff at 6.8 / 7.3 ms); later switches 2.5–3.5 ms both sides; coloured frames byte-identical. step-ab (95eb37d4) `-Pairs 2`: no allocKB moved; JIT pair 1 two virtual-list rows −17…−19 %, pair 2 none, A/A none; AOT none both pairs, A/A video bar fade +16/+17 % (noise; the suite does not run Junction). `CommitPrefetchTests` (2) fail under their reverse edits; 6 tests in 3 files that waited for History's colours now open the Commit tab once first; Windows Junction 1,160, Headless 1,631; Fedora Junction 1,160 (private D-Bus). |

## Landed, round 16

Moved from the ledger at round 18's survey (2026-11-22).

| Round | Commit | Candidate | Before → after |
|---|---|---|---|
| 16 | d2ac628a, 454ccb3b | text-wrap-range-one-line-tolerance (correctness; the review objection to 9a79076c against 516378e9) | `WrapRange` also keeps the text's own width T (NaN with a newline), and `KeptWrap` refuses any width where `T <= maxWidth + OneLineFitTolerance`, the one-line fast path's own expression; one float a range, no API. Probe `r16b1\tolcheck` (8 strings × 2 spacings × 4 ε, wrapped once at T − 2/256, then the shape cache cleared): 64/64 asks differ → 0/64; edge sweep (1,984 asks, 49 floats around T − 1/256 and 13 widths from T to T − 0.01, cache cold and warm, bit for bit) 514 → 0; the widths just past the edge still answered by the kept wrap (896). Round 15's real-document equivalence (5,038,170 layouts): 3 → 0 differ — three archive layouts in sans 13 at 667.99976 px with text 668.00195 px wide, 2 lines kept where a fresh layout gives 1: the bug was on real text at the base. Kept answers 1,430,056 → 1,430,053. Corpus hashes unchanged (48k 7A18AF8DE8E05271; 240k F09E9038726E4BD6; CJK wrap 1E6F1A93894D0B6A / 6C7FA51792E8EB84, 0 of 1,344,616). step-ab (5cb3aa84) `-Pairs 2`: AOT 0/0 both pairs, A/A 0; JIT pair 1 six untouched rows slower (grid auto-column, five a11y rows), pair 2 none, A/A none; wrap, resize and rich text rows −3.0…+1.1 %; the two "type in a rich text editor inside a VirtualList row" rows +0.9 KB on JIT only, both pairs (JIT object stack allocation: filtered both 2.4 / 2.0, with `DOTNET_JitObjectStackAllocation=0` both 3.8 / 3.5, 0 of 235 rows moved). `WrapRangeTests.AKeptWrap_LeavesTheWidthsAFloatErrorShort_ToTheOneLine` fails under a reverse edit; Windows Text 311, Skia 457, Headless 1,733 (goldens), Vesper 951 (+4 skipped); Fedora Text 311, Skia 457. No real window (no frame or memory claim). The verdicts are in the captures commit (step-ab copies after the change commit). |
| 16 | 17100a1e, e00e1501, 91fda46a | reactivity-live-frame-sets-aside-batch (the follow-up to 5b9d12dc) + Aperture/Reel fullscreen order (correctness) | (a) `RenderLiveResizeFrame` sets aside the reactive batches open around it, flushes what they held and gives them back (internal `SetAsideBatches`/`RestoreBatches`, as `RunFrameCore`'s nested pass does): a resize made inside posted work or a handler builds in the size message's frame. Real window (NativeAOT Junction, jrepo's 8th commit in the Commit view, wrap on, the 4K at 150 %, 120 Hz, GL, 2 launches a side alternated in one 80 s hold, idle gate passed, 0 foreground takes): posted 6 px steps 1.90 → 0.95 frames a step (40 → 20), held writes 20/20 → 0/20, bytes inside `SetWindowPos` 9.3 → 162.7 KB, UI KB a step 163.5 → 162.7; posted 160 px steps 14 → 7 frames (~1,274 KB both); timer steps (a real drag's context) 0.95 / 0.88 frames and 156–162 KB a step on both sides — a user's own drag unchanged. A build that throws inside the size message: that frame is not drawn, the resize stays pending, the batches are given back; SDL's event watcher logs and swallows it (before, a posted resize's throwing build reached `RunFrame` and `Run`; now it is logged as any live-frame build is), and the next size event draws the new size. (b) Aperture's `SetFullscreen` and Reel's `ToggleFullscreen` write the player's flag and rebuild before `_window.SetFullscreen`, then read `Window.IsFullscreen` back (a refused toggle showed the wrong glyph in Aperture before): the frame drawn inside the toggle shows "Exit full screen" (and back), Aperture builds once a key instead of twice, a toggle stays 2 frames; headless only (never toggled in a real window), through `HeadlessOptions.WindowsFrame`'s `SetFullscreen` now drawing its first frame inside the call. step-ab (3eaf23d9) `-Pairs 2`: JIT and AOT 0 slower, 0 faster both pairs (A/A JIT keyed rows −11 %, two a11y allocKB rows); the posted-burst rows unchanged. Every new test fails under a reverse edit (the no-batch guard passes either way by design); the gated UiTests guard (expert 8's (g)) draws 21 frames for 21 posted steps (reverse edit 21 + 21). Windows Core 5,118, Headless 1,738, Junction 1,161, Aperture 369 (+21), Reel 53, Meridian 680 (+4), UiTests LiveResizeFrame/SdlLoopPass/FramePacing 16/16 (the fullscreen UiTests not run); Fedora the slnf 22/22, Junction 1,161, Aperture 369, Reel 53 (private D-Bus). REACTIVITY.md, THREADING.md, HEADLESS.md (write what the new frame shows before a call that resizes the window, then read `IsFullscreen`). |
| 16 | 11d3c638, ef4e7a6b | a11y-items-on-demand-sooner (question 64: (a), Windows only) | Each bridge reports its eager-items cutoff through an internal `IEagerItemsLimit` (UIA 200, AT-SPI 2,000, any other 2,000); the window reads it when a bridge is installed and builds, patches and refreshes by it; HeadlessUiaReader, UiaRig/AtSpiRig and 25 test wrappers pass on the wrapped bridge's number. Real window (NativeAOT, the desktop listener on, the 4K at 150 %; 5 holds, 24 launches, 0 foreground takes, 0 nvlddmkm; repeat launches identical), UI-thread KB: Junction start 2,212.3 → 1,835.7; Commit → History 600.0 → 270.2; a ref move with History 1,314.7 → 598.8 (−54.5 %; Name raises 1,002 → 3, provider calls 13,186 → 199; kept wrappers / natives 1,086 / 1,038 → 86 / 38); Vesper start 951.5 → 603.5, navigation between two 1,000-file folders 504.7 → 293.7 (the first 1,029.0 → 334.6; raises 1,003 → 3, calls 13,052 → 52), viewer open 1,664.1 → 1,041.4, close 794.7 → 718.3. Slower: a key move in a served list (fresh providers each tell) Vesper's 1,000 files 1.7 → 3.0 KB a key, Junction's History about the same (Waiting a11y-served-item-one-provider-per-tell). A rename of the focused served item is told as one Name change on that item (a real UIA client heard it once), also at a 200 crossing; Vesper 150 ↔ 250 crossings build the tree whole once, focus kept by id with no focus event, 382.7 / 371.2 / 358.2 / 326.6 KB against 438.2 / 412.6 / 335.2 / 362.5, raises 153–154 → 4, calls 2,028–9,695 → 78–106; an open inline editor keeps a 300-item list eager; a 201-entry menu is served. Also fixed: `GetItemLabel` on item rows sized a kept-label array to the whole list on the UI thread (24 KB at every return to History, 480 KB at 20,000 items): internal `IAccessibleItemSource.PeekItemLabel`. Guard (expert 8's (e)): suite row `a11y/insert above 1,000 item rows, UIA` 0 Name raises a step, 0.13 ms, 72 KB (with UIA at 2,000: 1,000 raises, 8.7 ms, 158 KB); the AT-SPI row at 1,999 items 1,999 name signals. Event streams 114/117 identical (the 3 are UIA lists over 200); every AT-SPI stream and list under 200 equal. step-ab (ac6ae140) `-Pairs 2`: JIT 0 slower both pairs, `selection walk 1,000 rows, UIA` −12…−21 %, 252 → 90.3 KB, A/A 2 faster; AOT the walk −14/−17 %, 251.8 → 90.2 KB, pair 2 media scrubber hover +10 % (one pair), A/A 0/0. Negative controls fail as expected; Windows Core 5,119, Headless 1,746, Linux bridge 104, Fluent 38, Vesper 951, Meridian 680, Junction 1,161, UiTests ReaderFocus 3, VirtualListSample 6, AccessibilitySample 8; Fedora the slnf 22/22, Junction 1,161, Vesper 933 (private D-Bus). ACCESSIBILITY-PLAN.md, DECISIONS.md, ELEMENTS.md. Rule broken: a 5th desktop hold (6.6 s) to re-run a fixed UiTest whose first version compared against the desktop's real focused element; that log held a browser tab's title and was deleted. |
| 16 | d19132d8, 9c304777, 0ca09f0c, 2e21f808 | a11y-gate-on-client (question 50: build) + question 66 (a) | (a) A window builds its UIA tree and raises events only once a UIA client asks for its root (WM_GETOBJECT; built at once inside the ask, or by the next frame when asked inside a frame); each window its own gate, never closed. (b) `AccessibilityClients` ("a client listens": WebView2's own tree, a terminal's reader timers, text versions) also waits for that first ask on Windows; Linux unchanged; no public API. Real window (NativeAOT, the 4K at 150 %, idle-gated, alternated; 3 holds, 25 launches, 0 foreground takes, 0 nvlddmkm), 3be3784a → gate with no client asking (a11y bytes, raises, calls, kept wrappers and root asks all 0), UI KB: Junction start 1,835.9 → 1,823.7 (17 raises / 216 calls → 0), Commit → History 270.2 → 258.0 (417 calls → 0), a ref move 593.6 / 598.8 → 587.6 / 592.9, palette view switch ~1,268 → 1,202.3, 10 History Downs ~256 → ~250; Vesper start in 1,000 files 603.5 → 578.8, navigation 293.7 → 293.5, 10 Downs 29.7 → 17.1 (−42 %), 150 ↔ 250 switches −10…−18 %, viewer open 1,040.9 → ~1,016, close 717.8 → ~656.5; Meridian's preview open ~198.5 → 151.9 (13 raises / 144 calls → 0). After step 3 the gate's own share is small on Junction (−0.7 % start, −1 % a ref move) and large on key moves. An out-of-process client asking at ~5 s: the tree built once (203 nodes, 84.8 KB inside the ask), the next 5 Downs told; with Meridian's preview open the ask built the tree (45.1 KB) and the web page read the same (22 elements, heading found), no reload. A focus-only listener receives the same as before: UI Automation asks our root for it (3 asks when it registers with the window there, 4 when the window appears after), 11/11 and 6/6 focus events both sides; only a client that never makes UIA ask (this desk's own listener) gets nothing; Magnifier, the touch keyboard and Voice Access take the same path (reasoned, not run). 0ca09f0c: (b) first made the terminal subscribe to the static `ActiveChanged` event, and terminals left in disposed windows (still `IsHosted`) read their screen on every `Force` flip: 8 rich-text and text-area caret/typing rows +32 KB/op, +11…22 % in step-ab; the terminal now takes the announce place from its tree node, rows back. step-ab (3be3784a → 0ca09f0c) `-Pairs 2`: JIT 0 slower (pair 2 the rich-text-in-list row 2.4 → 3.3 KB, as in step 3), A/A 0/0; AOT 0 slower, 1 faster (−12 %), A/A 0/0; the suite's UIA rows still measure the bridge (UiaRig answers IsActive). Windows Core 5,119, Headless 1,751, Linux bridge 104, Terminal 176, WebView 77, WebView.Engines 140, Fluent 38, Vesper 951, Meridian 680, Junction 1,161, UiTests 32 (+10 foreground-only skipped); Fedora the slnf 22/22. ReaderFocusTests' handlers drop other processes' elements before reading. ACCESSIBILITY-PLAN.md ("The gate on Windows"), DECISIONS.md. **The user's live Narrator check of Meridian's preview (question 66) is open:** `r16b4\live\` (start-meridian.cmd, CHECKLIST.md); the release waits for it. |
| 16 | 0569a17d, 967f1398 | painting-dialog-fade-layer / gl-dialog-fade-window-layer (question 67: (b), approved after the images) | `Dialog.Show` fades the scrim's colour from alpha 0 and the panel's own opacity (to the app's own value, through `Element.Restyle`: set directly, a hover starting mid-fade left the panel stuck at 0.504), not the whole window's scrim by `Opacity`; same 0.12 s timing and easing; the palette, Confirm, Alert and WebView's script dialogs all go through it. Real window (NativeAOT, the change on and off in this tree, first Ctrl+P, 2 launches a side alternated; the 4K at 150 %, 120 Hz; 4 holds, 0 foreground takes, 0 nvlddmkm): Junction GL 2160×1350 DXGI local +18.0 → +8.0 MB, private +41.7 / 41.8 → +14.0 / 14.0 MB, scene end local 64.6 → 54.6 MB (−15 %), private 170.3 → 142.4 (−16 %); Meridian GL +18.0 → +4.0, +39.3 → +6.3, local 63.8 → 49.8 (−22 %), private −23 %; Junction Vulkan +19.0 → +5.0, +20.8 → +7.1, local 88.0 → 74.0 (−16 %); maximized 3800×2100 +32.0 → +8.0, +64.6 → +1.6, local 139.5 → 115.5, private 247.2 → 184.2 (−25 %); a second open +0 either side; working set equal. Pixels (headless, Junction's palette at 2160×1350): only the panel's area, frame 2 (α 0.5) max 35 of 255 (dark 105,056 px > 8, light the whole panel), frame 5 max 22–24, frame 8 max 8–9; the window before and the last frame byte-identical; goldens unchanged. Guard (expert 8's (i)): gated UiTests `DialogFadeGpuMemoryTests` (a `--dialog-fade` mode of `HultUI.UiTests.VulkanProbe`, own process): a 900×690 panel in a 2160×1350 GL window +18.0 MB fails under a reverse edit, +8.0 passes (limit: the panel's layer twice plus 1 MB); Skia's cache 33.4 → 19.4 MB. step-ab (b77ec452) `-Pairs 2`: JIT pair 1 RowHeights 20,000 rebuild +48 / +41 % (A/A +43 / +37 %: noise), pair 2 0; AOT 0 both pairs; A/A 0 both runtimes; `overlay/dialog open` 12.5 → 12.9 KB JIT, 12.3 → 12.7 AOT (the second tween's closures, once an open), time +2.7 % / +4.8 %. `DialogFadeTests` (4) fail under the old fade; Windows Core 5,119, Headless 1,755, Skia 457, Junction 1,161, Vesper 951 (+4), Meridian 680 (+4), Aperture 369 (+21), Fluent 38, the UiTests guard; Fedora the slnf 22/22. ELEMENTS.md (don't fade a window-sized element by its `Opacity`). Still through a window-sized layer: a panel holding a control with unknown paint bounds (checkbox, toggle, dropdown, slider): no current `Dialog.Show` panel has one. |
| 16 | 88bb5465, 4f9416ed | painting-gradient-shader-by-size (question 68 on its one-level pixels) | A gradient's shader is kept by kind, angle, stops and snapped size, made over the box where that size was first drawn; a box drawn elsewhere draws with the canvas moved by the difference (Save, Translate, Restore), a box that has not moved draws with no move (the survey's always-move prototype rounded 4,254 pixels of Aperture's hero one level off at 1.5). Headless (JIT, 20 keys and five window sizes): Junction History key misses 10 → 0 at 1.0, 10 → 2 at 1.5, render bytes 0.17 → 0.00 / 0.02 KB a frame, shaders over the run 16 → 1 / 3; Meridian 10 → 2 / 4; Aperture 10 → 10 (every size new). Real window (NativeAOT, 1 hold, 4 launches alternated, the 4K at 150 %, 0 foreground takes): History 20 Downs misses 20/20 → 3/20, render-phase bytes 0.36 → 0.05 KB a frame; 17 of 20 key frames 0 B (the 3 left: snapped heights a different float at 1.5, each kept after its first draw). Pixels: Junction History 35/35 and Aperture 26/26 frames at 1.0 and 1.5, Meridian 12/12 at 1.5 byte-identical (fractional window sizes included); Meridian at 1.0 4 of 12 frames differ — at two window sizes a welcome rule kept its size and moved, 25 and 14 pixels of that 1 px rule 1 level off (max 1/255); goldens pass (none draws a gradient). step-ab (2187ac6f) `-Pairs 2`: JIT pair 1 RowHeights 20,000 rebuild +26…37 % (A/A +28 / +37 %: noise), pair 2 clean; AOT 0/0 both pairs, A/A 0/0; no allocKB moved. PaintEffectCacheTests +3 tests (5 cases; a moving box one shader at 0 B a frame, the old code 208 B; a moved gradient within 1 level of an in-place shader; an unmoved one byte-identical, the always-move mutant fails); Windows Skia 462, Headless 1,755, Junction 1,161, Aperture 369 (+21), Meridian 680 (+4); Fedora Skia 462, Headless 1,534. |
| 16 | 1bfa64b2, a4ab1857, 7677ac2d | layout-wrapped-first-open-in-frame | A wrapped body measures at its width in its own `OnLayoutChanged` (5961eaf5) once it has a box, not after the frame; Vesper's after-frame width check is gone (the body's hook sees every width change of these full-window bodies), Junction keeps one only for the pan (`FollowDiffWidth`: an unwrapped diff's scrollbar appearing needs a build). The survey's Vesper diagnosis was half wrong: the reader's body spans the window, so each line was already measured once at the right width (TODO.md 252, zh 389, archive 1,521); the 1206 came from the after-frame check firing on the Loading view and rebuilding the window. Headless AOT, 2–4 alternated idle-gated pairs, first open before → after: Vesper reader 14 → 11 builds, 3–4 → 3 frames, TODO.md 2,272.0 → 2,222.6 KB (−2 %; the expected −48 % does not exist); compare view 13 → 10 builds, 4,031.5 → 3,965.0 KB; an open after a resize line measures 502 → 251 (TODO.md), archive 3,040 → 1,520, compare 3,348 → 1,756 (KB within 15, cache hits); real window 14 → 11 builds, 2,269.5 → 2,220–2,232 KB. Junction Commit view first open 7 → 3 builds, 3 → 2 frames, line measures 401 → 201 (1,318 then 808 px → 808 only), frames at wrong heights 1 → 0, UI 2,206–2,215 → 1,812–1,828 KB (−18 %; real window 2,220.6 → 1,798.3); Changes first open 2,323.5 → 2,136.5 KB, 43.5–44.6 → 32.6–33.0 Mcycles; opens after a resize Commit 651 → 452 KB, 17 → 10 Mcycles, Changes 1,446 → 1,208 KB, 27 → 16 Mcycles (real window the same); later opens, resize steps and History keys equal. **Slower: the session's first Commit open in time**, headless 40.3–58.0 → 43.9–46.9 Mcycles (min +9 %), real window 38.5 / 39.4 → 41.4 / 44.1: the rows are now drawn before the markdown colours land, and the colours' frame makes them again (~21 Mcycles; colours held: 34.1–35.3 → 23.9–24.9, −30 %; opened after Changes 26.9–27.6 → 20.3) — kept as a once-a-session trade for −18 % bytes and no wrong-height frame (Waiting junction-colour-landing-remakes-rows). Pixels: frame hashes equal the base's in every series; every settled frame equals a full build's; where the base drew rows at wrong heights the first frame now equals the settled one; find reveals give the same offset and hit. step-ab (efc447b2) `-Pairs 2`: JIT pair 1 virtual/rebuild beside a 20,000-row list +33…47 % (A/A the same rows: noise), pair 2 0/0; AOT 0/0 both pairs, A/A 0/0. New tests fail on the base; Windows Vesper 953 (+4), Junction 1,162, Headless 1,755; Fedora the slnf (Vesper 935 +20), Junction 1,162 (private D-Bus). Real window 2 holds, 0 foreground takes, resize steps from a Win32 timer callback. LAYOUT.md (measure at a width in `OnLayoutChanged`; a list replacing one elsewhere has no box yet). |
| 16 | 3571a1a7, d72913cd | reactivity-junction-wrap-resize-in-place | A width step that crosses no breakpoint (a window resize, a drag step of the file list's splitter) measures Junction's wrapped diff rows at the width it leads to and fits them in place before layout, with no build (`FitWrappedDiffInPlace`, the same fit as step 7's hook; wrap and review cards, unified and split, Commit and Changes); step 7's `OnDiffListLaidOut` stays as the check; a breakpoint, a scale change and the splitter's press, release and keys still build. Headless AOT (2 alternated idle-gated pairs, each series on an empty gen 0), UI KB a step (Mcycles): Commit 6 px 104.8 → 47.4 (8.79 → 8.30) and 95.7 → 38.2, split 99.5 → 42.1 and 92.7 → 35.2, 160 px in a band 121.9 → 63.3, splitter 95.8 → 38.3 and 86.9 → 29.4 (5.93 → 5.55); Changes 6 px 163.5 → 125.6 (9.97 → 9.90) and 152.6 → 114.7, split 193.4 → 155.5, 160 px 228.2 → 188.3, split 160 px 387.3 → 347.4 (−10.3 %), splitter 154.7 → 116.8; view builds 1 → 0 a step, 1 frame either way; Commit time −3…−11 %, Changes ±1.3 %. Real window (NativeAOT, the 1440p only at 100 %, 200 Hz — the 4K was not attached; 2 holds, sides swapped, 0 foreground takes; steps from a Win32 timer callback): Commit 105.3 → 47.9 KB, Changes 164.0 → 126.2, builds 1 → 0, 9.82 → 9.23 and 10.91 → 10.46 Mcycles. The survey's −80…−90 % is not reached: the heights pass itself (200 or 400 rows through `TextMeasure.MeasureWrapped`) is what is left (a lead: keep each row's same-height width range). Pixels: every settled step byte-identical to the base's at 1.0 and 1.5, unified and split, across the breakpoint, every step equal to a full build's, 0 stale-height frames; review open (lines wrapped and unwrapped) 48 of 48 steps equal a forced full build. step-ab (67c07d1f) `-Pairs 2`: JIT pair 1 virtual/rebuild beside 20,000 rows +28…36 % (A/A +29…41 %: noise), pair 2 0/0, the two rich-text allocKB rows 2.4 → 3.3 / 2 → 2.9 (flip both ways in earlier steps); AOT 0/0 both pairs, A/A 0/0. `DiffFrameCountTests` (resize, file-list drag) and `ReviewTests.AResizeMeasuresTheCardsAgain` fail on the base; Windows Junction 1,162, Headless 1,755; Fedora Junction 1,162 (private D-Bus). LAYOUT.md. |
| 16 | 3224213b, 0d624954, 042f159a | apps-junction-big-file-revisit | (a) Syntax: a cancelled `TokenizeDiff` resumes when called again with the same string instances, lines shown, clock and grammar (the progress in a ConditionalWeakTable keyed by the text; `SetTheme` clears it; no API). (b) Junction keeps the two texts of a file whose tokenize a key cancelled (LRU, bound 16 MB: five bigrepo pairs, or one pair at Syntax's 2,000,000-character limit); files that finish before the next key keep nothing. Headless JIT, bigrepo, 400 ms a key, all threads precise, 2 alternated idle-gated pairs: first visits 32.05 / 31.57 → 31.99 / 31.89 MB a key, GCs 27/9/5 and 26/7/5 → 24/4/2 and 22/3/1; revisits 32.39 / 31.95 → 31.13 / 31.20 (−3…−4 %), LOH 2.60 → 1.73 (4 of 12 revisits find their texts), GCs 27/16/6 and 27/6/6 → 21/1/0 and 22/2/1; 12 keys over a pair of unvisited big files 33.6 → 31.0 MB a key (−8 %), LOH 2.61 → 0.43, gen-2 4–6 → 0, colours land after the stop 2,361 / 2,479 → 1,095 / 1,093 ms (−55 %); a stop on a file left part-way once 2,687 / 2,710 → 2,411 / 2,425 ms (−10 %). **Retained heap after a full GC 9.7 → 21.0 MB** (10.9 MB kept texts, within the 16 MB bound) — kept as a bounded trade for the colours and the gen-2 collections. The survey's −29 MB a revisit is not reached: at a steady 400 ms the worker tokenizes until the next key either way; a revisit saves the two re-reads (LOH, git processes) and the gen-2s. Real window (NativeAOT, the 1440p only, 100 %, 200 Hz; 2 holds, sides swapped; a third 0.1 s hold opened no window): first visits 33.2 → 32.0 / 32.2 MB a key, GCs 25/6/3 → 22/3/1; revisits 33.1 → 30.6 (−8 %), GCs 27/7/4 → 21/1/0 and 22/0/0. step-ab (92ed6d7b) `-Pairs 2`: JIT pair 1 one faster a11y row (A/A the same: noise) and the two rich-text allocKB rows, pair 2 0/0, A/A 0 slower; AOT 0/0 both pairs, A/A text/multi-font ellipsis +13 % (noise). Expert 8's suite row (h) not built (the suite runs no Junction or `TokenizeDiff`); HighlightResumeTests' counts guard it. TokenizeDiffResumeTests (16), HighlightResumeTests (3) fail under reverse edits; Windows Junction 1,165, Syntax 137, Headless 1,755; Fedora Junction 1,165 (private D-Bus), Syntax 137 in 3 of 4 runs (the known wall-clock `ACancelledTokenizeStopsAndTheNextOneRuns` once right after a build; 8/8 alone, base 3/3). |
| 16 | 1ff728c0 (docs only) | gl-tween-burst-nonlocal-growth (measured: NVIDIA's pool, levels off; no code change) | 50 scrollbar hover visits in a real window (NativeAOT at HEAD, hover driven in-process, frames a 5-visit block steady at 138–140; the 1440p only, 100 %, 200 Hz, HDR on; 4 holds, 0 foreground takes, 0 nvlddmkm), DXGI nonlocal MB at rest → after 5 / 10 / 20 / 50 visits / after a 30 s rest (working set): Vesper GL 11.6 → 23.6 at every mark (86.1 → 100.2 / 99.4 / 99.7 / 100.4 / 100.4; with `HULTUI_A11Y=0` the same); Junction GL (History) 15.1 → 23.1 at every mark (103.9 → 111.1…112.3); Vesper Vulkan 17.3 → 17.3 / 17.3 / 19.8 / 19.8 / 19.8; Junction Vulkan 18.3 → 18.3 / 20.3 / 20.8 / 20.8 / 20.8 (the rest's +4.5 MB working set is the first gen-0 GC's commit). Other bursts level too: Junction GL palette open/close 15.1 → 23.1 / 25.1 / 25.1…; a toolbar button hover reaches the same 23.1 later; 50 bar visits then 50 palette cycles end at 25.1 (one pool, not one per kind of burst). On GL all of it is resident write-combined private memory (Vesper 3.3 → 15.8 MB at visit 5); Skia's cache flat through all 50 (33 resources / 8.2 MB Vesper, 53 / 9.3 MB Junction); `glFinish` after every frame fills the same pool (+8–11 MB) and a one-frame fence +12, so it is not frames queued ahead of the GPU; the slow +1 MB from visit 10 to 50 is the managed heap's first allocation budget. DECISIONS.md entry with the table and the controls. Not tried: swap interval 1 during tweens. |

## Landed, round 17

Moved from the ledger at round 19's survey (2026-11-24).

| Round | Commit | Candidate | Before → after |
|---|---|---|---|
| 17 | a8aca754, 5986d087, 6298911d | perfsuite-columns-walk-focus (harness) + layout-virtuallist-measure-through-rows | (a) `ColumnsWalk` focuses its list: `virtual/columns cursor walk 100k item rows` renders 26.8 cells, 261.5 KB a step, 0 unrendered steps; a full suite run exits 0 again (`--quick`, all 248 scenarios, and step-ab's full JIT and AOT runs). (b) An internal `ScrollViewElement.MeasuredAsLeaf` (true for VirtualListElement), read by `MeasureSize` and the baseline probe: an ancestor measures a virtual list as a leaf, not through its realized rows, so no visible row is laid out at a width it is never drawn at. Headless (1440×900, 40 steps of 6 px, old and new in one process, alternated ×2), KB a step: resize Commit unwrapped 86.0/67.3 → 31.4/28.2 (asks 429 → 244), Changes unwrapped 77.7/71.1 → 29.5, Changes unwrapped split 145.6/142.3 → 66.5 (asks 835 → 358), Commit wrapped 103.7/95.5 → 63.3 (breaks 123.5 → 87.4), Changes wrapped split 270.7/265.1 → 195.4; splitter steps Commit unwrapped 33.5/28.5 → 13.9, Changes wrapped split 250.5/241.7 → 142.1; expert 5's f9ca0003 split 80.2/71.5 → 24.0 (re-breaks 3,919 → 1,396 per 40 steps, the rows' own 2,538 → 28); History, Vesper's panes, reader and compare view equal; 0 builds. Real window (NativeAOT, the 4K at 150 %, 2 holds, 0 foreground takes, 0 nvlddmkm; timer steps on the UI thread): Commit unwrapped resize 70.5–81.9 → 23.2–37.5 KB, 12.8–13.4 → 8.1–9.3 Mcycles, asks 497 → 317; Changes unwrapped split 143–145 → 60–73 KB, asks 880 → 417; Changes wrapped split splitter 233–236 → 126 KB (16 scenes in 5986d087's body). Audit: 19 sites and the samples (CommandPalette, Vesper's Find and Rename set their height; TableView, InspectorView and the 16 app lists grow in columns whose siblings don't shrink): none needs the old content width; the layout audit over 9 suites, 4.75 M boxes, differs only in the new test and A11yUndrawnFrameTests (a 1 px counter no longer squeezed to 0.77 px by the list's rows: a fix). Pixels: boxes, scroll offsets and frame hashes equal the old rule's in 240 of 240 cases (1.0 and 1.5, wrap on and off, unified and split, 5 views, 3 widths, top and scrolled, caches emptied); goldens pass. step-ab (a8aca754) `-Pairs 2`: JIT 0 slower both pairs (pair 2 one faster, the partner walk −10 %), AOT 0/0 both pairs, A/A 0/0; the partner walk 36.2 → 33.6 KB allocKB on both runtimes. `VirtualListMeasuredAsLeafTests` (2) fail under a reverse edit; Windows `HultUI.slnx` 30 projects, 14,429 passed; Fedora the slnf plus Junction, Meridian, Aperture and Reel each in a private D-Bus session, 26 projects, 13,974 passed. LAYOUT.md, ELEMENTS.md (size a virtual list from outside: FlexGrow or a height, plus stretch or a width). After (b), expert 5's jcommit host: C# fa73cd91 re-breaks 1,129 → 185/142 (far misses 1,062 → 26), 71.8/79.7 → 42.2/39.0 KB (their 4-range memo reached 46.0); f9ca0003 split 4,394 → 1,579 (far 3,658 → 1,094), 99.0/85.2 → 49.1/34.9 KB (memo 52.9/38.3); 1,368 of the 1,396 re-breaks left are the heights pass's (step 8). |
| 17 | 9d427562, 4434e4fa, 82fab1f8 | apps-junction-changes-recolour-same-texts + dotnet-junction-kept-texts-working-set (the review objection to 0d624954) | (a) A working-tree event whose new generation reads the same texts keeps the diff's colours (a 64-bit hash of each text with the Working/Staged highlights) and carries the kept texts: headless bigrepo, 2 alternated pairs, an untracked file or another file's save with a big modified file on screen 288.7 → 9.4 MB all threads, 13,639 → 0 lines walked, the diff uncoloured 475–2,921 ms → never; git processes (8/9) and file reads (1) unchanged; without the Changes view's own load the event's colour bytes 284.6 → 5.9 MB (−98 %); a small file 42 → 0 lines; a real text change still recolours, spans equal a fresh walk's. Real window (AOT) 266 → 9.4 MB an event, uncoloured 2.8 s → 0 frames. (b) Once a walk that kept texts comes to rest, one `GC.Collect(2, GCCollectionMode.Aggressive)` 2 s later on the UI thread gives the memory back (pauses 7.6–12.0 ms, no frame or key in that window). Options in the real window (NativeAOT, bigrepo, expert 8's jbig scene, 2 holds alternated), end-of-scene ws │ after a forced full GC ws/committed/private │ revisit pass MB, gen-2s: kept (0d624954) 202.6 │ 181.6/71.3/192.4 │ 368.5, 0; none (3224213b) 155.7 │ 146.2/35.8/154.8 │ 375.1, 4; **kept + one aggressive GC at rest 134.1 │ 134.7/24.4/144.6 │ 368.1, 0 (kept)**; a compacting gen-2 at rest 180.7 │ 181.3/71.2/191.2 (frees the heap, keeps committed); `GCConserveMemory=5` 175.6 │ 157.3/46.8/167.8 │ 367.6, 2; a 6 MB bound 162.0 │ 149.7/39.3/159.8 │ 374.0, 3; dropping the texts at rest 187.8 │ 170.6/60.2/181.8; UTF-8 texts 183.9 │ 155.6/45.1/165.3 │ 397.0, 2 (1 run). The committed code, hold 3: 134.0 MB at scene end (kept 202.5, none 154.6); after a second 12-key pass and its collection 141.7 (186.6, 163.6), that pass 384.0 MB with 0 gen-2s (none 392.6, 4). Pixels: settled coloured frames after two events byte-identical to a fresh load's. step-ab (bac24a06) `-Pairs 2`, all runs idle-gated: JIT 0/0 both pairs (pair 2 the rich-text a11y rows' allocKB 3.3 → 2.4, the A/A the other way), AOT 0/0 both pairs, A/A 0/0. `HighlightGenerationTests` (3) and an idle-collection test in `HighlightResumeTests` fail under every reverse edit; Windows Junction 1,171, Syntax 137, Headless 1,794; Fedora Junction 1,171 (private D-Bus). Real window 3 holds, 24 launches, 0 foreground takes, 0 nvlddmkm, the 4K at 150 %, 120 Hz. Suite proposal (h) not built (the suite runs no Junction; the Junction test is the guard). DECISIONS.md (the options table), NATIVE-AOT.md (only an aggressive collection gives committed memory back). |
| 17 | af76e21c, d1041575 | syntax-diff-skip-shared-stretches | `TokenizeDiff`'s old-version walk takes a line's end state and spans from the new version's walk when the line has the same text and starts from an equal state (TextMateSharp's `StateStack.Equals` ignores whether a rule's begin matched to the end of its line, which changes how `\G` matches next: the take also compares that, through an `UnsafeAccessor` to an internal member that a test pins); 9 B a line counted in Junction's kept-text `Bytes`. Equality: 0 lines differ, spans bit for bit against d6651c45 and against each version's whole `TokenizeLines`, fresh and cancelled every 20 ms and resumed (1,326 cancels), at -U3 and -U12, on 379 pairs (the 9 survey pairs, 252 files of 1,000+ lines from the last 200 commits, 118 XML/YAML/PowerShell/shell); lines walked over the 200-commit corpus 916,266 → 621,679 (−32 %); bigrepo file00 13,626 → 7,453, 279.8 → 152.9 MB. Headless JIT (bigrepo, 2 idle-gated runs a side alternated): Commit open 297 → 171 MB all threads, GCs 18/2/1 → 10/2/1, colours at 3,042/3,045 → 1,812/1,799 ms; a stop on an unvisited file 300 → 172–174 MB, GCs 18/1/0 → 11/0/0, colours 2,783/2,833 → 1,635/1,587 ms; 12 keys at 400 ms unchanged (~31 MB a key); step 2's idle collection fires once on both sides. Real window (NativeAOT, 1 hold, base/new/base/new, 0 foreground takes, 0 nvlddmkm; **the 1440p only, 100 %, 200 Hz — the 4K was not attached**): Commit open 293.7 → 168.5 MB, GCs 20/4/2 → 11/2/1, colours 2,920/2,873 → 1,607/1,632 ms; a stop on an unvisited file 297.8 → 172.8 MB, colours 3,222 → 1,845/1,838 ms; the whole scene 1,358/1,370 → 1,138/1,134 MB (−17 %); end of scene after the idle collection ws 129.6 → 130.6 MB, heap 25.5 → 26.4 MB (the 9 B a line counted is 0.34 MB of it; ~13 B a line of distinct state objects the kept walks hold is not counted; five bigrepo pairs still fit the 16 MB bound at 13.92 MB counted). Pixels: 67 of 67 settled coloured frames byte-identical (bigrepo's first 3 files and a repo of 4 real pairs, every wheel position). step-ab (d6651c45) `-Pairs 2`, all 8 runs idle-gated: JIT and AOT 0 slower, 0 faster, no allocKB moved, A/A 0/0. 10 new tests fail under reverse edits (never taking 24, text alone 4, only the rules open 3, no end-of-line check 1, no records across a cancel 4; Junction's bytes test without the 9 B); some walked-line counts updated; Windows Syntax 147, Junction 1,172, Headless 1,794; Fedora Syntax 147, Junction 1,172 (private D-Bus). |
| 17 | d97b361e, 786a6fb8 | reactivity-junction-colours-before-rows, route (b) (question 70: the recommendation) | When only a diff's highlight moved, `RecolourKeptRows` sets the new spans on the code labels on screen (each label finds its row and lane through its selection group and index) and `InvalidateRows` is skipped; a label whose spans would change its face (weight, slant, size, family) still has its row made again, and any other shape change still remakes every row; while reviewing, a landing keeps the woven rows as a caret move does (Waiting junction-review-focus-colours settled). Headless JIT, Commit view 1,440×900, alternated ×2: a C# first visit 746.6–824.5 → 492.0–570.3 KB (−31…−34 %), rows made 68 → 34, text measures 499 → 250, 2 builds and 2 frames either way; the landing alone 334.5–347.3 → 79.9–93.7 KB, 0 rows, 0 measures, render phase 272.5–282.8 → 12.6–22.6 KB; wrapped 746.4–945.1 → 519.4–718.9; markdown 763–799 → 507–544; big files 800–848 → 547–606; the first Commit open 1,117.8 → 852.4; Changes' first open 1,792.3 → 1,473.1; a review's landing 436–438 → 216 KB, rows 18 → 0; revisits unchanged (362–393 KB, 1 build, 1 frame). Real window (NativeAOT, 1 hold, 4 launches alternated, the 4K at 150 %, DPI 144, 120 Hz — re-attached during the step; 0 foreground takes, 0 nvlddmkm): first visits 733.1–868.2 → 479.8–613.4 KB (−29…−35 %), rows 68 → 34, render phase 593–718 → 335–461 KB; the first Commit open 1,193.8 → 928.8 / 945.1; Changes' open 1,090.4 → 784.8; revisits 361.4–397.5 unchanged. The ~7.8 KB a remade row is the row template, not paint or the list: 8–10 elements a row (Box 600 B, Text 672 B, a styled Box ~800 B), a selectable code label 1,552 B (six handlers and a menu delegate); `RenderDiffRow` alone 7.4–9.4 KB a row; a keyed row is made in full as a twin, then patched (leads in Waiting). Pixels: 48 of 48 frames byte-identical to the base's (plain and settled, 1.0 and 1.5, wrap on and off, unified and split, 3 stops each); every settled frame equals rows made afresh. step-ab (21cc42d7) `-Pairs 2`: JIT pair 1 0/0, pair 2 8 slower (component and a11y rows), A/A 0/0; AOT pair 1 0/0, pair 2 1 faster, A/A 10 slower; no allocKB moved; the suite's code is identical on both sides (`git diff 21cc42d7 d97b361e -- src samples` empty), and a JIT re-run moved other rows (3/6 and 1/0, A/A 2/10): noise. The four landing cases and the review-focus test fail under a reverse edit, the tab-width test under a recolour-whenever-the-highlight-moved mutant; Windows Junction 1,177, Headless 1,794; Fedora Junction 1,177 (private D-Bus), DiffRowKeepTests and ReviewTests 3 more runs of 3. REACTIVITY.md (recolour the rows on screen in place; don't make a row again for a colour). |
| 17 | 6506ce68, 9dd31b91, fb87a544 | reactivity-junction-view-tabs-part + reactivity-vesper-same-folder-down (r17-8's lead; partly) | (a) Each of Junction's seven view tabs is its own part, lit by a `Computed<bool>(() => View == view)`, so a view switch builds the two tabs whose light moved and not the toolbar (the survey's one-part prototype saved 18.4 KB; this form 2.5× that, with no `SetView` bump and no stale tab; a full chrome build +0.4 KB, +0.3 %; the tabs take no keyboard focus, so their element identity, hover kept, is pinned instead). Headless JIT, a fixed fixture, wide 1,440, KB a switch by key: Overview 101.4 → 54.2 (−46.5 %), History 175.3 → 128.1 (−26.9 %), Tags 141.5 → 94.4 (−33.3 %), Branches −20.6 %, Commit 424.1 → 376.9 (−11.1 %), Changes −8.9 %; by click the same −45…−47 KB; compact 1,200 −31…−33 KB (History −23.9 %, Tags −27.5 %); part builds a switch toolbar 1 → 0, tab parts 0 → 2, frames unchanged. Real window (NativeAOT, the 4K at 150 %, 120 Hz, GL; 3 holds, 8 launches alternated, 0 foreground takes, 0 nvlddmkm; repeat launches within 0.1 KB): wide History 174.0 → 127.1, Tags 140.2 → 93.3, Overview 100.6 → 53.7, Commit 421.5 → 374.6; compact (1,185 logical) History 137.2 → 104.4, Tags 118.9 → 86.2. (b) Vesper with both panes on one folder: `PartnerStays` (40874003, round 8) took the cursor's own file in the other pane for a moving partner, though `DiffPartner` never pairs a file with itself; with the other cursor on a file a key 17.5 → 2.2 KB (−87 %), 1 → 0 builds (headless, 60 files); with the other cursor on ".." or a folder F3 pairs the file with itself, so its ring follows each key and every key still builds (29.5 KB: expert 8's 32.9 KB case) → question 72. Pixels: 56 frames (key and click, wide and compact, 1.0 and 1.5) equal the base's in two alternated runs (a first base run on a fresh fixture differed in Commit/Changes at 1.0 against every later run of either side; the toolbar band matched). step-ab (42065855) `-Pairs 2`: JIT pair 1 2 slower (virtual/rebuild beside 20,000 RowHeights rows, the same 2 as the A/A), pair 2 0 (one a11y rich-text row's allocKB +0.9 KB, that pair alone); AOT 0/0 both pairs and A/A. New tests fail under reverse edits; Windows Junction 1,182, VesperCommander 954 (+4), Headless 1,794; Fedora Junction 1,182 (private D-Bus), the slnf (Vesper 936). |
| 17 | 893de300, 80db8b36, 05820199 | painting-player-bar-fade-layer (question 69: (b)) | (a) A subtree at opacity 0 is skipped when every element in it only paints (internal `Element.RenderOnlyPaints`; scroll views, text fields, selectable labels, video and web views are always drawn): a hidden player bar's frame renders 24 → 7 elements, window-sized alpha-0 layers 1 → 0; 171 of 171 headless Reel frames byte-identical. (b) `SliderElement` reports paint bounds (its box ∪ the track ∪ the thumb square ±(r+4)) and the player bar's glyphs are a private `CanvasElement` subclass reporting their border box +2, so the bar fades through a layer of its own size: 2.189 → 0.152 Mpx a fade frame at 1920×1140, 7.722 → 0.298 at 3778×2044. Real windows (NativeAOT, the 4K at 150 % primary, the 1440p to its left; 4 holds, 0 foreground takes, 0 nvlddmkm), first-fade DXGI local, first-fade private, end local, end private, Skia's cache at the end: Vulkan `ProceduralBackend` +12.0 → +0.0, +13.5 → +0.1, 67.5 → 55.5 (−18 %), 127.0 → 112.6 (−11 %), 18.26 → 7.26 MB; Vulkan with mpv (bands.y4m) +12.0 → +2.0, +14.4 → +3.9, 284.2 → 274.2, 493.0 → 479.4, 16.33 → 5.33; Vulkan 3778×2044 +32.0 → +2.0, +32.2 → +2.8, 194.4 → 164.4 (−15 %), 165.9 → 135.9 (−18 %), 38.26 → 8.26; GL `ProceduralBackend` +12.0 → +2.0, +27 → +3.4, 49.0 → 39.0 (−20 %), 140.8 → 115.6 (−18 %), 24.98 → 13.98; GL with mpv +24.0 → +2.0, +38 → +4, 271.1 → 249.1, private 458 against 482 and 533; nonlocal and working set unchanged. Pixels: 50 of 171 Reel frames differ, all fade frames, only device pixels (1888,1097) and (1888,1098) on the full-screen icon, by 1/255; goldens pass; Junction 74/74, Vesper 73/73, Meridian 27/27 frames (palette fades included) byte-identical. Only the Slider and the player's glyphs got bounds (the other controls' reach not worked out; no app fades one). Guard: gated UiTests `BarFadeGpuMemoryTests` (GL and Vulkan, 1920×1140, a 1920×78 bar; limit the bar's layer twice + 1 MB = 3 MB): +2.0 MB with the change (Skia's cache 13.71 GL / 5.92 Vulkan), +12.0 under the reverse edit (24.71 / 16.92); a second fade +0.0 everywhere. Aperture's player over `FakeMediaLibrary` headless: the layer is the bar's size, nothing drawn once it has gone. step-ab (2ac246b0) `-Pairs 2`: JIT and AOT `anim/signal tween, 1 kHz posts` −72 % (16.65 → 4.71 ms; its faded bar holds a Slider), `media/video player bar fade` −4.5 %; AOT otherwise clean, A/A clean; JIT `virtual/rebuild 20,000-row` +34…+42 % also in its A/A (noise), `grid/edit auto-column` +14 % one pair only; no allocKB moved. New tests fail under reverse edits; Windows Core 5,212, Headless 1,801, Rendering.Skia 462, Media 93, Media.Backends 18 (+12), Reel 53, Aperture 370 (+21), Fluent 38, the UiTests guard; Fedora the slnf with Reel and Aperture each in a private D-Bus session, 24 of 24 assemblies. ELEMENTS.md (one element with unknown paint bounds makes its faded ancestor window-sized). |
| 17 | ead504f7, 97e0b3cb | a11y-atspi-adopt-focus-on-attach (correctness) | On a tree built from nothing (a Linux reader attached, or org.a11y.Status turned on late), `LinuxAccessibilityBridge.ApplyChanges` takes the node the tree marks focused as the holder and its target (the current item) as `_focusedPath`, so the item's object says focused and the list's does not, as after an early attach; a move the window tells in the same frame still goes out once (`_focusUntold`, which covers a field focused before the first tree); after a re-attach a served item that had the focus before the detach is marked unfocused. No signal at the attach itself, as UIA: Orca reads the focused state when it starts (`orca.py _activate_services` → `find_focused_object` → `AXUtilities.get_focused_object`), it does not wait for an event. Signals a move sends with the focus landed before / after the attach (AtSpiRig, headless): cursor walk eager (1,000) 0 / 2 → 2 / 2, selection Down eager 2 / 4 → 4 / 4, cursor walk served (10k, 1M) 0 / 2 → 2 / 2, selection Down served 0 / 2 → 2 / 2. `A11yAtSpiLateAttachTests` (19 cases: late or early status, walk and selection, eager and served, Tab out, a text field, a tree of element rows and an open context menu at the attach, detach and re-attach, a field focused before the first tree): 7 fail with the adopt undone, 2 more with the edge cases undone. step-ab (dffd44be) `-Pairs 2 -Filter a11y/` (only the 21 AT-SPI rows reach the bridge): JIT 0/0 both pairs (one row's allocKB moved in pair 1 and the same way in the A/A), AOT 0/0, no allocKB moved, A/A clean. Windows Linux bridge 104, Core 5,212, Headless 1,820; Fedora the slnf (22 projects) green. ACCESSIBILITY-PLAN.md (a reader that attaches late hears the next move on both bridges). No real window (no desktop Orca). |
| 17 | cb97fd19, f16b83fa | text-heights-pass-height-only (measured first, then built) | Where a height ask's bytes went (base 984b70f7, JIT headless, prose Commit, per 6 px step): the heights pass 42.0 of 63.6 KB, of it 31.0 KB the break (503 `TextLine`s and a `LineSource` for each of 89 rows broken again), layouts and line arrays 9.5, memo puts 0.1, Junction's float[] 0.8; Changes 112 of 138 KB (84.5 the break). `TextMeasure.MeasureWrapped` now asks an internal `IWrappedSizeContext` (`SkiaMeasureContext`), and `TextPipeline.WrappedSize` breaks with the same decisions and adds the lines' widths and heights to the bit without making a line, keeping a size-only width range; a paragraph seen for the first time, or one whose kept layout was drawn (`TextLine.RunsMade`), is laid out as before (without that rule visible rows broke twice: fa73cd91 142 → 229 re-breaks a drag); first opens equal bytes. No public API. Headless JIT, UI KB a step (heights pass): prose Commit 63.6 → 21.7 (42.0 → 2.5), split 72.4 → 21.3, Changes 138.0 → 25.8 (112.0 → 4.1), split 196.5 → 41.1; f9ca0003 18.4 → 10.4 (9.3 → 1.5), split 24.5 → 15.3; fa73cd91 7.7 → 7.4, split 12.7 → 10.4; cycles equal or lower everywhere. Headless NativeAOT (idle-gated): prose Commit 78.7 → 35.2 KB, heights pass 49,494 → 896 B, 10.15/9.96 → 9.60/9.89 Mcycles; f9ca0003 split 33.6 → 23.5 KB (13,696 → 1,144 B; second-sweep re-breaks 1,575 → 1,772, cause not found); fa73cd91 31.9 → 32.1, split 34.4 → 31.0. Real window (NativeAOT, the 4K at 150 %, 120 Hz, GL, HDR on; 2 holds, 3 launches, 0 foreground takes, 0 nvlddmkm; timer steps): prose Commit 70.3/71.1 → 31.8/31.9 KB (heights pass 40 → 2.9), split 77.3/78.1 → 31.2; Changes 131.3/133.4 → 34.0 (101 → 4.4), split 188.6/189.6 → 51.7/51.1; f9ca0003 21.1/19.6 → 18.0/17.7, split 30.1/31.0 → 22.5; fa73cd91 28.1/24.6 → 25.0/22.2; Mcycles flat. Equality: 2,011,835 size asks against the reference layout's size (reallatin, realbig, zh/ja/ko/th, ar/he/emoji; 5 styles × 47 widths) with 402,360 layouts between and 114,500 range-end probes: 0 differ; corpus hashes unchanged (48k 7A18AF8DE8E05271, 240k F09E9038726E4BD6, also with a size asked before each layout); Junction heights, boxes and pixels equal in all 8 scenes. step-ab (984b70f7) `-Pairs 2`: JIT 0 slower both pairs (one faster in pair 1, also in the A/A), two a11y rich-text-in-list rows' allocKB 2.9 → 2.0 / 3.3 → 2.4 on JIT only (stack-allocation placement); AOT 0/0, no allocKB moved, A/A clean. `WrappedSizeTests` (5) fail under reverse edits; Windows Text 311, Skia 467, Headless 1,820 (goldens), Junction 1,182, Vesper 954; Fedora the slnf (22 projects, 11,746 tests); Fedora Junction 1,181 of 1,182 — `JunctionAppHostTests.TheBranchesViewShowsABranchCreatedOnDisk` fails 3 of 3 at the base 984b70f7 too (r17fix). ELEMENTS.md. |
| 17 | 05843505 | junction-linux-ref-in-new-folder (correctness; found by step 8's Fedora run) | Fedora's `JunctionAppHostTests.TheBranchesViewShowsABranchCreatedOnDisk` failed 3 of 3 at 984b70f7 — and also at fb87a544 (3 of 3 alone, 2 of 2 in its class, no D-Bus session), so no round 17 commit caused it; step 5's Fedora pass was a race won under load. `PumpUntilVisible` reads the a11y tree for 20 s; the Branches list held only "main": the summary was read in the first frame, and no reload followed because on Linux inotify watches a new folder only after it hears the folder made, by when git had written `refs/heads/feature/from-a-test` into it, and the refs watcher's filter had no `DirectoryName`, so the folder's own event was dropped too. A real Junction bug on Linux: a `feature/x` branch made in a terminal, a fetch's first slashed branch or a tag in a new folder left the views stale; Windows never affected (10 of 10 at 2-core affinity). Fix (`apps/Junction/Git/GitWatcher.cs`): the refs watcher also asks for folder events, so a folder made or removed under `.git/refs` counts as a ref moving; on Windows one more event inside the same debounce window. `GitWatcherTests.ARefMadeInANewFolder_IsToldAsARefMoving` (two branches and a tag in new folders, then a branch deleted) fails 3 of 3 under a reverse edit on Fedora (nothing heard); the host test and the new test 10 of 10 on Fedora (private D-Bus) and Windows (0x3); `JunctionAppHostTests` + `GitWatcherTests` 30 of 30 on both (twice on Fedora); Junction.Tests 1,183 of 1,183 on both. No step-ab (app watcher only; no suite row reaches it). |

## Landed, round 18

Moved from the ledger at round 20's survey (2026-12-04).

| Round | Commit | Candidate | Before → after |
|---|---|---|---|
| 18 | 9643294b, 7e8984f3 | vesper-file-not-its-own-partner (question 72b: (2)) | `DiffPartner` returns no partner when its fallback would be the cursor's own file; `OpenDiff` returns early there (F3 does nothing, as on a folder), and the ring (`DiffTargetPath`) and `PartnerStays` follow the same rule; the palette's "Compare files (diff)" goes through `OpenDiff`; no a11y text names the partner. Headless (JIT, 10 Downs, alternated ×2), one folder in both panes: the other cursor on ".." 29.2 → 1.2 KB a key, 1 → 0 builds; on a folder the same; F3 there "Files are identical" (2 builds) → nothing, no build. The agent's call, in the same rule: the other cursor on the cursor's own file is a self-pair too, so a walk over that file builds on the key onto it and the key off it (2.0 → 6.5 KB a key over 10 keys, 0.2 builds a key; one line in `DiffPartner` to undo). Unchanged: the other cursor on another file 2.0 KB, two folders 1.2 / 2.0 KB; F3 with a real partner compares, the Missing fallback still opens "Right file missing". Frames byte-identical to the base's in every layout but the self-pair ones (only the ring row, 1,234 px; the self-pair F3 frame shows the panes): `r18b1\frames\selfpair-*-{before,after}.png`. step-ab (0467ec2b) `-Pairs 2` (no suite row runs Vesper; whole suite): AOT 0/0 both pairs, A/A clean; JIT pair 1 0/0, pair 2 11 a11y rows slower (load: both sides run the same suite code; the A/A 3 slower). 9 tests fail with the old fallback restored; Windows VesperCommander 963 (+4), Headless 1,828; Fedora the slnf (Vesper 945, +20). |
| 18 | 0f3134f1, 0908851f, 1a3c4222 | text-wrapped-size-cache-hit-keeps-range (the review objection to cb97fd19) | A size ask answered from the width-keyed `_cache` puts that layout's wrap range back, on the size path only (on Layout's hits the range ping-pongs between a drawn row's two widths); 0908851f reads the range's bytes from the cache entry's weight, so a node grows 8 B, not 16 (0f3134f1 alone read `text/wrap 150 paragraphs resize` 16.8 → 17.3 KB in both pairs; after it 17.0). Headless (JIT / AOT, idle-gated, alternated ×2), the sweep after the return to 1,440, UI KB a step: f9ca0003 split 23.7 / 23.6 → 18.6 / 18.5 (−22 %; size breaks 1,663 → 1,436, full layouts 109 → 7, characters itemized 239,123 → 193,973), unified 19.4 / 19.3 → 16.6 / 16.5 (−14 %; layouts 57 → 0), fa73cd91 split (a third sweep, past the base's one-time cache growth) 32.8 / 32.5 → 21.5 / 21.2 (−34 %), Vesper's zh drag 25.9 → 24.6 (−5 %; characters 434,070 → 364,749, round 17's count). The first sweep unchanged on JIT (33.0 / 52.1 / 37.8 KB; AOT +0.4 within its run-to-run spread); the first return to 1,440 costs 30.6 KB once (the drawn rows' second width is served by the opening layout, whose runs are made then), later returns equal. Real window (NativeAOT, the 4K at 150 %, 120 Hz, HDR on, GL; 2 holds, 8 launches, 0 foreground takes, 0 nvlddmkm): Junction split f9ca0003 after the return 23.6 → 18.6 KB a step (−21 %), the same counts as headless; first sweep 33.0 / 32.6 → 32.6. Equality: 3,980,865 sizes, 796,160 layouts and 114,500 range-end probes against the reference on the real documents with a second drag after the return, 0 differ; corpus hashes unchanged (7A18AF8DE8E05271, F09E9038726E4BD6), also with a size asked before each layout. step-ab (on 0908851f) `-Pairs 2`: JIT pair 1 3 slower (the RowHeights rebuild rows that flip either way, TableView sort +12 %), pair 2 clean; AOT pair 1 `wheel real-loop` +10 % (10 → 11 µs, no text code), pair 2 clean; A/A 0/0 both. 3 new `WrappedSizeTests` assertions fail under reverse edits; Windows Text 324, Skia 473, Headless 1,828, Junction 1,188, Vesper 963; Fedora the slnf (22 projects) and Junction 1,188 (private D-Bus). |
| 18 | 9b30ec4f, d9a8fffb, 8d8ac4a6 | reactivity-aperture-back-lands-where-it-was (the review objection to aa8b0c6c) + question 76 (a) | (a) A grid page keeps its scroll offset and cursor in the `Visit` when it is left, and Back, Forward, Escape, the mouse back button and a rail reopen restore them: the new list's held offset, or the cursor's row when there is none, with the cursor's card made, ringed and focused in the Back's own frame; a build reveals the grid cursor only when the cursor or its row moved (keys and resizes still reveal it), so a wheel is no longer pulled back by a page fetch or a poster landing (without that, mouse users stopped at 480 instead of 2400); a cursor left out of sight comes to the first card on screen on arrival. Headless (JIT, 300 films, 1440×900, alternated ×2): Back lands at 2674 on card-m070, focused (was 0, nothing focused); Back 340.8 → 338.3 KB (336 made either way); the two keys after 279.1 + 75.6 KB, 2 builds, 361 made → 0.4 + 0.4 KB, 0 builds; Escape, Forward and a rail reopen the same (each next key ~278 KB → 0.4); the mouse case (15 notches, a click, mouse back) lands at 2400 (was 0). Real window (NativeAOT, guarded; **the 1440p only, 100 %, 200 Hz — the 4K was not attached**; 2 holds, 6 launches, 0 foreground takes, 0 nvlddmkm): lands at 2360 on card-m063 (was 0), the key after 274.8 KB / 1 build / 289 made → 0.5 KB / 0 builds; the mouse case at 2400. (b) Back and Escape focus the page's cursor card, or its first card on screen: Escape to Home sends one focus event on a live card (was none, the reader left on a gone element); Play's and Resume's accessible names carry the title ("Play Film number 000", "Resume Film number 053, 20 m in"), visible labels unchanged. Frames: Keys 19 of 26 byte-identical to the base's, the rest the landings, Home's ring after Back and after a later rail click (Home keeps the cursor Back gave it) and one rail tooltip a step later (`r18b3\frames\{base,change}-{Keys,Mouse,Reader}\`). Not covered (question 77): a page with no cursor opened by a number key or the palette still leaves the focus on nothing, as at the base. step-ab (6aaf16e1) `-Pairs 2` (no suite row runs Aperture; whole suite): JIT pair 1 3 slower (RowHeights 20,000 rebuild +39–42 %, 400 faded icons +15 %), pair 2 and A/A clean, no allocKB moved; AOT 0 slower both pairs, A/A clean. Every new test fails under its reverse edit; Windows Aperture 435, Headless 1,828; Fedora Aperture 435 (private D-Bus). |
| 18 | b5d33fd3, 69776f8f, adc14de7, a99aa8ee | elements-context-menu-after-patch (correctness) + elements-selectable-label-static-wiring + layout-list-children-without-set | (a) An element's own context menu (TextInput, TextArea, RichTextEditor, selectable labels) is no longer stored in `ContextMenuItems`: the window asks the element through an internal virtual, and `PatchFrom` copies only a menu the app set (an app's null still turns the menu off; the public getter returns what it did). After one rebuild, before: Cut, Copy and Paste off and Select All on the build's copy; after: enabled and acting on the live element (headless clipboard). One delegate fewer a field or label (56 B JIT, 48 B AOT). (b) Selectable labels wire shared static handlers that read `e.CurrentTarget`, in one exact array of six: making a label selectable 880 → 248 B; a selectable label 1,496 → 920 B (JIT), 1,448 → 920 (AOT); −4.0…−6.3 % a wheel notch; a Junction file Down 223.1 → 211.9 KB (−5.0 %). (c) A VirtualList's window move tells kept children by a mark (a bool in padding: no element type grew) and reuses its children array while the row count holds (`VirtualListElement` 1,072 → 1,080 B); TreeDiffer's replace takes the same `ReplaceChildren`; two window moves 2,880 → 0 B; −4.2…−7.3 % a notch. Headless (b)+(c), JIT / AOT, alternated ×2, idle-gated: Vesper reader −12.4 / −12.0 %, compare −10.7 / −10.2 %, Junction Commit unified −9.7 / −9.4 %, split −10.2 / −9.8 %, History −5.0 / −5.1 %. Real window (NativeAOT, the 4K at 150 %, 120 Hz — attached again; 2 holds, 8 launches, 0 foreground takes, 0 nvlddmkm; 1 frame a notch both sides), KB a notch: Junction Commit unified 16.5 → 14.5 (−12.0 %), History −5.3 %, Vesper reader 15.2 → 12.7 (−16.2 %), compare −11.5 %. Pixels: 20 headless frames (wheel, wheel back, a selection drag, the menu open and closed; Junction Commit and History, Vesper's reader and compare) byte-identical, twice. step-ab (e1ba5b31) `-Pairs 2`: JIT and AOT 0 slower, 0 faster both pairs; 31 rows' allocKB down, none up (drag to reorder 8.8 → 4.0 KB, palette Down 3.9 → 3.3, list 100k wheel 27.9 → 26.8); A/A AOT clean, JIT 2 rows (the rich-text-in-list row, noise). Every new test fails under its reverse edit; Windows Core 5,227, Headless 1,832, Text 324, RichText.Markdown 62, Vesper 963, Junction 1,188; Meridian's RunnerView tests flake in full-suite runs at the base too (Waiting meridian-runnerview-build-count-flake); Fedora the slnf and Junction 1,188 (private D-Bus). |
| 18 | ea71cc0a, 5f4d73e5 | a11y-uia-disconnect-off-ui-thread (closes Waiting a11y-client-frame-share) | Each apply hands the providers it let go to one MTA thread for the process, which tells UI Automation they are gone (`UiaDisconnectProvider`) and then does the Detach/Release, in order; a provider made again for the same element first gets its old one told on the calling thread (TellFirst); `Dispose` tells whatever the thread has not taken and spins (no pump, 2 s cap) on any in flight, all before `UiaReturnRawElementProvider(hwnd, 0, 0, 0)`; `HeadlessUiaReader.Disconnected`/`Clear` flush, bare-bridge tests call `FlushDisconnects`. No API, no pixels, AT-SPI untouched. Real window (NativeAOT Junction, the 4K at 150 %, 120 Hz, GL; an out-of-process FlaUI client asking, focus-only and reader-like; measured around `RenderFrame` inside `Application`, alternated ×2, min of 4 frames), UI-thread cycles / wall: the palette close after 10 Downs focus-only 25.71 M / 8.16 ms → 2.62 M / 0.97 ms (−88 % wall), reader-like 28.20 M / 8.94 ms → 2.85 M / 1.01 ms (−89 %), the worker 0.19–0.40 M / 0.06–0.15 ms for 13–14 disconnects; the first palette Down's disconnect 3.1–5.5 ms on the UI thread → 0.11–0.35 ms on the worker; the first Commit open focus-only 9.02 → 7.84 ms (−13 %), reader-like 8.85 → 7.26 (−18 %), a second open 2.03 → 0.95 and 1.77 → 1.02 ms; History Downs unchanged. The client logs show the same events (HasKeyboardFocus 12, IsSelected 50, structure 2/10/8), no errors; 2 holds, 8 launches and the UiTests, 0 foreground takes, 0 nvlddmkm. Aperture not run in a real window. Headless event streams: Aperture history, served items and Fluent nav equal the base's; Vesper's EnterFolder reader tests show the same 3 timing variants on both sides over 7–10 runs. step-ab (ef854a37) `-Pairs 2`: JIT pair 1 0 slower / 8 faster (the A/A 11 faster, AT-SPI rows among them: noise), pair 2 0/0; AOT pair 1 0/1, pair 2 0/0, A/A 1 slower (a UIA rename row +10 %); no allocKB moved (headless never shows the cost). 3 new tests fail under reverse edits (off the UI thread; all told before the root is released at `Dispose`; an old provider told before its re-made one); Windows Core 5,227, Headless 1,835, Junction 1,188, Vesper 963, Aperture 435, UiTests ReaderFocus/AccessibilitySample/VirtualListSample 18 (8 WinFormsHost need the foreground: skipped); Fedora the slnf (22 projects). ACCESSIBILITY-PLAN.md. |
| 18 | db783234, 4a1848a2 | apps-aperture-artwork-retained | Where the bytes live (base, real Jellyfin as the named user, back at Home after 20 item pages): private 327 MB against 148 MB before the walk; decoded pictures 67 MB (210 pictures, 3 heroes 30.5 MB); Skia's GPU cache 84 MB (65 MB textures of live pictures, 60 MB of them off screen; 12 MB upload staging); GC committed 41–44 MB (24–27 after a full GC, heap 7–8); with every picture dropped and Skia purged private 163–170 MB. On NVIDIA Vulkan GPU memory counts in private bytes, ~1 s behind a purge. The survey's O(pages) was overstated: heroes were already capped at 4 (0b4f9c8d); after 20 pages +179 MB, not ~+600. Built: heroes kept by their bytes (always the latest 2, up to 4 while they fit 24 MB, `HeroBytesKept`), and a hero let go is disposed at once on the UI thread (`PosterCache.Drop`; before, it stayed until another download landed). Real window (NativeAOT, Vulkan, the 4K at 150 %, 120 Hz, a 1440×900 window; 3 holds, base and change alternated ×2, 0 foreground takes, 0 nvlddmkm), cache decoded / private / working set / DXGI local MB: after 6 pages 43.1 → 35.2 / 268.4 → 248.0 (−7.6 %) / 228.3 → 216.7 (−5.1 %) / 118.1 → 111.1 (−5.9 %); after 20 pages 67.1 → 57.0 / 341.5 → 317.1 (−7.1 %) / 283.2 → 266.3 (−6.0 %) / 148.9 → 137.7 (−7.5 %); back at Home private 327.3 → 302.5 (−7.6 %; after a full GC 310.2 → 285.3, −8.0 %); nonlocal unchanged; Skia's cache 83.6 → 73.5. Blank frames: a page open 6.5–8.2 frames both sides (the hero blank until it lands, as before); Back to a kept hero 1 both sides, to a hero let go 2 and 4 against 1 (it loads again). Headless (50 pages, 150 %): decoded 72.3 → 52.0 MB, heroes held 4 → 2; 53 of 53 landed heroes byte-identical, the 2 loaded again included. Declined (DECISIONS.md): dropping the decoded copy after upload (−67 MB): no device-loss path, a texture is one window's, raster and capture need the pixels, a decode on demand is 10–35 ms on the UI thread. step-ab (bdeb086c) `-Pairs 2` (no suite row runs Aperture): JIT 0 slower both pairs (11 and 8 faster a11y/virtual rows, the after side both times: run order, identical framework code), A/A 0/0; AOT 0/0 both pairs, A/A 0/0. 2 new tests fail under three reverse edits (a count-only bound, retire instead of drop, `Drop` without dispose); Windows Aperture 437 (+23), Headless 1,835; Fedora Aperture 437 (private D-Bus). |
| 18 | 47392330, 67cc7596, 7bae3d82, 68b1c2bf | reactivity-aperture-parts-build-on-change + question 77 (a) | (a) Each part keeps a value of what it shows and builds from it alone: every app build compares the value now with the one shown (`Place(stale:)`); the title bar's value is server, user and scale; the rail's the lit door, libraries, the request server's user, the three counts and scale, its loaders read untracked for the compare. The view-only flag is gone; the hidden forced `MarkDirty` still invalidates every part (the oracle). No path marks anything, so sign-out/in, a server or user change, libraries, request doors, badges and the light all reach the parts. REACTIVITY.md updated. (b) Each rail door is its own part, made once and kept (fixed doors by name, libraries by slot: nothing made or dropped on a library change or sign-out); the door going dark and the one lighting are built through their `own:` revisions. Headless (JIT, 300 films, 1440×900, alternated ×2, repeats within 0.2 KB), base → (a) → (b) KB: Enter 167.4 → 100.8 → 72.9 (−56 %; part builds 4 → 1 → 1 door); library first open 753.6 → 589.4 → 564.8 (−25 %; 8 → 1 → 2); Forward 78.7 → 61.1 → 32.9 (−58 %); Back/Escape 333.8 → 288.5; number key 336.1 → 293.0; rail reopen 365.4 → 322.8; 0 (Favourites) 59.9 → 14.0; / (Search) 57.8 → 15.2; a paging build while wheeling 237.6 → 139.9 (part builds 4 → 0); sign-out 209.7 → 111.9; sign-in 476.5 → 438.6 (21 door builds, once per sign-in). Lit door, doors and the title bar's user equal to the base at all 183 steps. Real window (NativeAOT, Vulkan Mailbox, HDR on, the 4K at 150 %, 120 Hz; 1 hold, 6 launches, 0 foreground takes, 2 refused activations, 0 nvlddmkm; ~42 KB of probe line included): Enter 180.4 → 118.8 → 86.4 KB (part builds 4 → 1 → 1); library first open part builds 8 → 1 → 2 (KB 1,616–1,678 → 1,253–1,403, noisy with poster landings); Forward 89.9 → 72.2 → 45.3. Question 77 (a): every way into a page (number keys, 0, /, the rail, the title bar's user, page links; Aperture has no command palette) gives the first card the cursor and the keyboard, ringed, and a reader hears it; a click or Tab that took the keyboard while a slow page loaded keeps it (checked after the build: a kept part is not in the window's tree mid-build). +0.0–0.7 KB an arrival; the next key 0.4 KB, 0 builds. Behaviour: the first arrow on a page moves on from card 0, as after Back (18 tests updated). Pixels: (a)+(b) 183 walk frames byte-identical; question 77 9 frames, 3 identical, the arrivals differ only inside the focused card's and the rail button's box (the ring). Reverse edits: Rerender invalidating again 3 fail; rail never stale 6 PartTests + 2 RequestServerHostTests; title bar never stale 3; forced build not invalidating, the oracle 15; whole rail on a light change / dark door not built / a door made per build, the (b) tests; question 77's UIA focus test 4 of 4, the guard 2. step-ab (2d736e72) `-Pairs 2` (no suite row runs Aperture; app-only change): JIT pair 1 2 slower (RowHeights rebuild +38–40 %), pair 2 11 slower on the a11y rows the A/A moves 10–17 %; AOT pair 1 2 slower (a11y tab AT-SPI +16 %, 400 faded icons +25 %), pair 2 and A/A clean: noise, framework code identical. Windows Aperture 448 (+11), Headless 1,835; Fedora Aperture 448 (private D-Bus). |
| 18 | e8b37be9, c706194c | reactivity-aperture-poster-lands-in-place (with r18-8's apps-aperture-artwork-landing-rebuilds-view) | Counted first (headless, base): view builds data/navigation + picture landings: library first open 4 + 8–9 (32 KB each); Home's start 2 + 5–7 (33–330 KB); a film page with cast 2 + 2–3 (84 KB); a series page 3 + 2 (47 KB); a season page 2 + 4 (121 KB); a 404 page 2 + 1 (30 KB). Built: a picture that lands goes into the element that waits for it (cards, heroes, cast faces), keyed by its URL so the reconcile never patches it from another item's; no view build for a landing or a failed fetch. The placeholder glyph is that image element, so nothing shows differently before a picture lands; a hero always has its image element (empty draws nothing). Data builds unchanged (the page's own loads). A landing re-lays only the image and its ancestors (a grid card 9 laid, 10 measured against 20 and 15 for the build it replaces; a hero 10/10, a face 12/16). Side fixes the landing builds had masked (`WindowFitTests`' full-build check): a grid row a taller window brings in asks for the page a build's estimate would load; a full build after a 404 makes the same tree. Headless (JIT, 1440×900, ×2 alternated), KB / builds / made: library first open 1,109–1,150 / 12–13 / 886–921 → 594–600 / 4 / 394–400 (−47 %); a Down bringing a row 145–205 / 1–2 / 120–161 → 59–82 / 0 / 43–45; Home's start 1,236 / 8 / 753 → 865 / 3 / 416; film page with cast 376–378 / 4 / 259 → 210–212 / 2 / 92; series page 154–157 / 4 → 110–112 / 3; season page 441.5 / 5 → 202 / 3; 404 page 70.8 / 3 → 41.6 / 2; one landing alone 31–84 KB / 1 build → 0.2–0.5 KB / 0. Real window (NativeAOT, the 1440p at 100 %, 200 Hz, the 4K not attached; 1 hold, 4 launches, 0 foreground takes, 0 nvlddmkm; ~42 KB probe line included): library first open 1,413–1,424 KB / 19 builds (15 picture) / 1,149–1,155 made / 16–17 frames → 604 / 4 / 388 / 16; ten Downs 1,895 / 16 / 1,219 → 947 / 1 / 339; film page 524–595 / 6–7 / 364–435 / 3–4 frames → 240 / 2 / 80 / 4; Home's start 13–15 builds / 857–898 made → 3 / 416; series page 166–259 → 172 KB (waiting picture boxes matched by key on a data rebuild, ~0.3 KB each). Pixels: 33 of 33 headless frames byte-identical (a distinct picture per item; 24 settled steps, 9 with a picture held back). Guard: the perf suite references no app, so suite proposal (k) is `ArtworkLandingTests` (7 tests, an item page whose pictures land one a frame with no build); GridRowKeepTests and PartTests expect no build; five reverse edits each fail (landing builds the view; no key on the waiting element; picture only by landing; a failure builds; a failed new hero size keeps the stand-in). REACTIVITY.md updated. step-ab (ea2d4eb8) `-Pairs 2` (no suite row runs Aperture): JIT 0/0 both pairs, no allocKB moved, A/A clean; AOT the same. Windows Aperture 455 (+7), Headless 1,835; Fedora Aperture 455 (private D-Bus). |
| 18 | 62377b72, 6a31a0ab | apps-aperture-home-shelf-turn-builds-home | Measured first (headless, 3 shelves of 30): a shelf turn ran one full app build of 66.7 KB, of it the turned shelf 56.3 (7 cards 39.3, heading and row 15.3 with the menu and "See all" 5.6) and the rest of Home 10.4. Built: each library-card shelf on Home is its own `Part`, kept by its row key (one film can sit on two shelves, so not by slot); a page turn (Right/Left past a page end, Up/Down onto another page, the shelf's Next/Previous) writes that part's own signal, so only that shelf builds (0 app builds, 1 shelf build ~50.6 KB) and hands back the menu and "See all". Headless (JIT, 1440×900, ×2 alternated, repeats identical), KB / app builds / made: a Right that turns a page 98.0 / 1 / 61 → 80.2 / 0 / 52 (−18 %); a Down/Up turn with pictures cached 67.0–68.4 → 50.9 (−24…−26 %); with 7 new pictures 93.1–96.7 → 77.0–79.2 (−17…−18 %); after the cursor left another shelf (base remade 2 shelves) 121.4 → 81.1 (−33 %); a Right within a page 0.4 = 0.4; Home's start 680.1 → 686.9 (+1.0 %, 3 host elements); Back to Home from a film page 180.2 → 183.9 (+2.1 %); with 8 shelves a turn −30 %, start +2.8 %, Back −1.3 %. Real window (NativeAOT, Vulkan, the 1440p at 100 %, 200 Hz, the 4K not attached; 1 hold of 86 s, 4 launches, 0 foreground takes, 0 nvlddmkm; ~28.5 KB probe line included), KB / builds / made / frames: a Right that turns 122.9 / 1 / 61 / 3 → 107.4 / 0 / 52 / 3; a Down turn 119.8–122.7 → 104.4–107.2, 3 frames; a cached Down/Up 95.1 → 79.8, 1 frame; a Right within a page 28.7 → 29.0 (the probe line walking 3 more hosts). Pixels: 23 of 23 headless frames byte-identical both pairs. Guard (suite proposal (j); the suite hosts no app): `HomeShelfTurnTests` (4), each failing under its reverse edit (a turn builds only its shelf; the cursor card ringed and focused after a turn; a shelf whose items change shows them; the forced build builds every shelf and equals what the turns left). REACTIVITY.md: a part's own build reads untracked what its owner's build reads; hand focus over only from a build the part ran alone (`afterBuild` also fires for builds `Place` starts inside the owner's build); `Mount()` before `Place(stale:)` when the flag depends on the part's last build. step-ab (d9ff5d6f) `-Pairs 2` (no suite row runs Aperture): JIT pair 1 2 slower (RowHeights 20,000-row rebuild +30…+36 %, the noisy row of steps 3 and 7) and 8 faster, pair 2 0 slower, A/A clean; AOT 0 slower both pairs, A/A clean; no allocKB moved. Windows Aperture 459 (+4; 23 skipped), Headless 1,835; Fedora Aperture 459 (private D-Bus). Main's 05cbcb5e (merged ded8c471, not on this branch) moves Up/Down shelf to shelf with no page turn: after the release merge the real case is Right/Left across a page end and Next/Previous (−18 %); see Waiting release-merge-main-shelf-arrows. |
| 18 | 58a4fc26, 5dd08706 | dotnet-junction-collect-after-big-walk | `HighlightLanded` now also sets `_collectWhenIdle` when a landed walk was big: ≥ 2,000 lines walked or ≥ 32 MB allocated on the worker (`GC.GetAllocatedBytesForCurrentThread` around the walk). Why: real C# (HultUI's own sources) allocates 5.5 KB a line on AOT and JIT; one collection after a walk gave back 3.3 MB of working set at 500 lines, 8.1 at 1,000, 12.8 (−13 %) at 2,000, levelling at ~17.5 from 3,000; below 2,000 lines a walk allocates less than the gen-0 space the window keeps committed anyway (22–30 MB); 32 MB catches files of few long lines, past where the gain stops growing and 4× the 8.3 MB a language's first walk spends loading its grammar. Beyond the brief: the collection also waits until the window has had no input for 2 s (the existing public `Window.InputActivity`), so it never lands in a scroll after a walk. Real window (NativeAOT, guarded, the 1440p at 100 %, 200 Hz, primary, the 4K not attached; 2 holds of 166 and 156 s, 8 launches alternating, 0 foreground takes, 0 nvlddmkm), committed / working set / private MB at rest: after the Commit open (7,453 lines, 161 MB walked) 33.5 / 123.1 / ~120 → 8.4 / 98.0 / 94.2 (working set −20 %); after 3 first visits 40.9 / 133.0 / ~130 → 10.1 / 101.5 / 93.8 (−24 %); after a 4th visit and 7.5 s of wheel 42.1 / 145.2 → 11.3 / 113.7; real C# cut to 100–4,000 lines collected only after the 2,000-, 3,000- and 4,000-line walks (working set after 2,000 lines 131.2 → 108.4). Headless JIT heap / committed / working set at rest: Commit open 15.5 / 28.7 / 100.4 → 5.4 / 5.4 / 77.8; after 3 visits 19.4 / 41.7 / 114.9 → 7.1 / 7.1 / 79.7; the survey's scene ending in 6 revisits at 4 s 46.0 / 59.9 / 134.7 → 29.4 / 25.8 / 103.9 (one collection a rest; none after the cached revisits). jrepo: 0 collections (real window 873 lines, 14.8 MB walked; headless), memory equal. Frame cost: pauses 4.3–6.6 ms, one a rest (5 a launch), ~3.6 s after its key; no frame within 400 ms of any, so no late frame; none while keys or the wheel moved (the one after the wheel 2,029 ms after the last notch). Tests: `HighlightResumeTests` gains a finished 9,000-line walk (nothing collects while the wheel turns, one collection after it stops, none after a one-line file), failing under three reverse edits (no big-walk trigger, no input wait, every walk big); the kept-texts test expects one more collection when its resumed walk is big. NATIVE-AOT.md: start an at-rest collection's wait from the window's last input too; decide by what the work allocated, not what it kept. step-ab (41d663a1) `-Pairs 2` (no suite row runs Junction's walk): JIT pair 1 0/0, pair 2 2 faster (RowHeights rebuild) and one rich-text a11y bytes move, the A/A moving the same rows the other way: noise; AOT 0/0 both pairs, no bytes moved, A/A clean. Windows Junction 1,189, Headless 1,835; Fedora Junction 1,189 (private D-Bus). |
| 18 | d83d41f4, c690d047, b6c37eea | painting-numericupdown-paint-bounds + painting-drag-ghost-layer-bounds (question 73 (b)) | (a) `NumericUpDownElement.PaintBounds`: the border box, the value's ink (`TextPaintBounds` with the same rect, style and one line), the hairline, the step strip and both chevrons plus half their stroke, grown by 1; states checked: at rest, focused, mid-edit, held, shorter than its line, narrower than its strip (the window's focus ring draws after the tree; an edit wider than the field keeps what fits its line; no disabled look, no caret). (b) New internal `ElementRenderer.TreePaintBounds` (the subtree's bounds with the root's own transform and sticky shift) bounds the source ghost (0.7) and a custom DragVisual (0.8). Snapping the layer's origin cannot remove the drag-frame difference (Skia already puts it on a whole device pixel); pinning it at the window's corner made all 32 frames byte-identical but grows the layer toward the window (0.199 Mpx a frame), so it stays as the user accepted. Headless (JIT, ×2 alternated): layer area Vesper rename 1.198 → 0.041 Mpx a frame, 17 of 17 frames byte-identical both pairs; Junction drag 2.916 → 0.026 Mpx a frame, frames before and after the drag identical, 23 of 29 drag frames differ in 2–7 pixels by ≤ 6/255, both pairs alike. Real window (NativeAOT, the 1440p at 100 %, 200 Hz, the 4K not attached; Junction 1440×900, Vesper 1240×820; 2 holds, 16 launches, 0 foreground takes, 0 nvlddmkm), MB first time Skia / DXGI local / private, and DXGI local at the end: Vesper rename GL +4.12 → +0.24 / +8.1 → +0.2 / +11.5–12.1 → +1.4–1.9, end 30.2 → 22.3 (−26 %); Vulkan +4.24 → +0.37 / +5.0 → +1.0 / +5.9 → +1.9, end 43.4 → 39.4 (−9 %); Junction drag GL +6.06 → +0.12 / +14.1 → +2.2 / +24.7–25.2 → +9.8–10.0, end 40.3 → 28.4 (−30 %); Vulkan +6.06 → +0.12 / +6.0 → +0.0 / +6.3 → ≈0, end 44.9 → 38.9 (−13 %). Tests: `OpacityLayerTests.FadedNumberFieldsAreBoundedAndLoseNothing`, `RenameCounterFadeTests` (Vesper), `DragGhostLayerTests` (Headless: layer size, a custom visual, the whole ghost at every edge and corner at 1× and 1.5×, a rotated source), failing under reverse edits (bounds null/unbounded; bounds cut to the element's own box, NUD 53–154 pixels off; the root's transform left out). ELEMENTS.md and DRAG-AND-DROP.md updated. step-ab (485ee1e8) `-Pairs 2` (no suite row fades a number field; `input/drag to reorder 200 rows` draws no frame mid-drag, 0.217 → 0.215 ms): JIT 0/0 both pairs, A/A clean; AOT `input/wheel … real loop` and `text/ellipsis resize` ~+11 % in one pair each, a11y tab rows 10–13 % faster, no bytes moved, A/A clean: noise. Windows Core 5,227, Rendering.Skia 473, Headless 1,845 (goldens unchanged), Vesper 964, Junction 1,189; Fedora Skia 473, Headless 1,621 (+128 skipped), Vesper 946, Junction 1,189 (each app in a private D-Bus session). |
| 18 | 5d11e2f4, 3071d42f | text-bidi-wrap-ranges | `ComputeWrappedBidi` notes the three tests it makes against the width (a line's segments so far, a segment at a line's start, `BidiFitPrefix`'s prefixes), all in logical order; lines are shaped and reordered from where they start and end alone, so any width inside the range gives the same layout to the bit. Kept per text, style and direction (Rtl and Auto never share a range). Not answered: Ellipsis (no range), styled BiDi (spans that change metrics), an unbounded width; layout hits do not put a range back, a size ask answered from the width-keyed cache does (as step 2 on the plain path); no one-line path on BiDi, so a range runs as far as the breaks hold. Headless Vesper reader (both runs identical), KB a step JIT / AOT, BiDi layouts a step, range answers a step: ar 1,440 83.4 / 98.3 → 20.2 / 20.3 (−76 / −79 %), 477 → 2.1, 512; ar 960 120.7 / 135.6 → 48.2 / 48.4 (−60 / −64 %), 477 → 7.6, 502; he 1,440 36.4 / 41.9 → 12.0 / 12.1, 175 → 1.1, 211; he 960 50.2 / 55.6 → 22.7 / 22.8, 175 → 3.2, 205; zh unchanged (24.5 at 1,440, 38.1 at 960). The survey's ~9/~11 KB not reached: the layouts left are exactly the moved-break ones (85 and 304), ~5 KB each to shape new lines. Retained heap flat (ar 14.4 → 14.2 MB, he 7.7 → 7.6). Real window (NativeAOT, the 1440p at 100 %, 200 Hz, the 4K not attached; 1 hold, 4 launches, 0 foreground takes, 0 nvlddmkm): the Arabic reader drag 158.5 → 27.5 KB a step (−83 %), BiDi layouts 19,080 → 85 with 20,475 answered by a range. Equality: step 2's comparison plus Rtl and Auto styles and an up/down walk through the ranges on ar, he, emoji and th: 0 of 4.43 M sizes, 0.89 M layouts, 157 k size probes, 42.7 k BiDi range-end probes and 3.6 M walk layouts differ; corpus hashes unchanged (7A18AF8DE8E05271, F09E9038726E4BD6, also with a size asked first). Pixels: 164 headless reader frames (82 ar, 82 he) byte-identical. Tests: `BidiWrapRangeTests` (5), all failing with the change reversed and each of 5 mutations (direction out of the key, the size path put back, each of the three decision notes) failing at least one; two `CacheBoundTests` on the BiDi memo run with `KeepsWrapRanges = false` (a range now answers their second width). step-ab (121f55ff) `-Pairs 2`: JIT pair 1 "open a long document in a TextArea" +13 % (the A/A shows it too), pair 2 8 a11y rows slower (a filtered a11y re-run 0/0, A/A clean); AOT 0/0 both pairs, A/A clean. allocKB up on 3 rows on both runtimes: "bidi wrap 150 paragraphs resize" +23 % and "rtl wrap 150 Hebrew" +9 % (the suite times 5 steps after a fresh session: the base builds all 150 memos in an untimed step, the change builds each memo the first time its breaks move, inside the timed steps, 15.4 a step; 200+ steps of the same scene −71 % / −73 %); "create 2,000 unique emoji labels" +4 % (each one-line BiDi label keeps a range entry while a fresh session's 4,096-entry range cache fills). Examined, not kept: one-line ranges only for text laid out before removes the +4 % but the real window's Arabic drag goes to 79.3 KB a step instead of 27.5 and the return to 337 KB instead of 56. Kept on the real-app case (Real apps first); see Waiting suite-bidi-rows-fresh-session. Windows Text 324, Skia 478, Headless 1,845 (goldens), Junction 1,189, Vesper 964; Fedora the slnf's 22 projects and Junction 1,189 (private D-Bus). |
| 18 | d8799dbb, 25264ca3 | junction-diff-row-cells-one-label | Measured first: each line number and the sign were a label inside a placing box, and a missing number an empty label in a box (a number or the sign 1,656 B to make). Built: each is a label sized and aligned by itself (984 B); a missing number, and a wrapped context line's blank sign, become a margin on the other number (0 B). Elements a row unified 9 → 5–6 (wrapped 8 → 4), split 11 → 8–9 (wrapped 9 → 6–7); a unified row made and drawn 7.3–8.2 → 5.0–5.2 KB (wrapped 6.5–7.0 → 3.9–4.2), split 9.2–10.0 → 7.8–8.7; text measures unchanged. Headless (JIT, bigrepo unified, ×2 alternated, within 1 KB): first visit 827–864 → 733–770 KB (−11.1 %), revisit 631 → 537 (−14.9 %), ten wheel notches 280 → 231 (−17.4 %; 16.5 → 13.6 KB a row scrolled in), open −7.1 %; a colour landing 175.5 either way (it makes no row); jrepo unified revisit −18.1 %, ten notches −18.5 %; split −3…−13 %; builds, rows made, measures and frames equal everywhere. Real window (NativeAOT, guarded, the 1440p at 100 %, 200 Hz, the only monitor attached; 1 hold of 152.5 s, 6 launches, 0 foreground takes, 0 nvlddmkm; repeats within 0.1 KB): bigrepo unified first visit 810.3 → 712.6 KB (−12.1 %), ten notches 286.9 → 234.2 (−18.4 %), open −6.5 %; split −3.0…−3.8 %; frames and rows made equal. Selection, copy, hit-testing and readers unchanged (code labels, groups and indices untouched; a press on a number begins no selection; a click on a number or an empty number column reaches the row, staging in Changes; a reader hears the row's item label). Pixels: 144 headless frames byte-identical (80 of a generated change: Commit and Changes, unified and split, wrapped and not, 1,400 and 1,000 px, 1× and 1.5×, panned sideways; 64 of bigrepo and jrepo). The layout weighs each item's share of a shrink by its outer size, margins included (unlike CSS): a margin on the shrinking sign gave up 2.7 px instead of 0.8 and moved the code 1.9 px, caught by the pixel comparison; the margins sit on the numbers, which never shrink (LAYOUT.md). REACTIVITY.md: make a row of no more elements than it draws. Found: a wrapped row's numbers are left-aligned and sit on its last visual line (kept and pinned; question 78). New `DiffRowCellTests` fail under their reverse edits (boxes back; no `AlignSelf` or no margins; the sign in the copied text; a number that takes the click; the landing's old `InvalidateRows` path). step-ab (75a93bbf) `-Pairs 2` (no suite row runs Junction): JIT pair 1 1 faster (a11y rename pane, unreachable), pair 2 0/0, A/A clean; AOT 0/0 both pairs, A/A clean; no allocKB moved. Windows Junction 1,203, Headless 1,845; Fedora Junction 1,203 (private D-Bus). |
| 18 | e3831bd3, 734c48e6 | vk-swapchain-two-images (question 74 (c); the HDR run not held: the 4K absent) | `VulkanSwapchainChoice.ImageCount`: on Windows the 8-bit swapchain under MAILBOX built at the window's size takes the surface's minimum, never below 2 (2 here; the surface offers 2..8); every other case keeps minimum + 1 (3 here), capped at the surface's maximum: the drag's over-allocated swapchain keeps 3 (over-allocation is MAILBOX-only; this removes the one-refresh drag waits the user had accepted, and the drag's end rebuilds the exact-size swapchain with 2; the third image costs one bucket only while the drag lasts); FIFO and IMMEDIATE keep 3 (under FIFO with 2 each frame after a present would wait for the refresh; neither measured at 2); F16 and off-Windows keep 3. docs/design/HDR.md Defaults row. Real window (NativeAOT, Vulkan, the 1440p 2560×1440 at 100 %, 200 Hz, HDR on, the only monitor; base and change alternated, DXGI local identical in both pairs): Aperture's sign-in page default 38.86 → 33.23 MB (−14.5 %), maximized-sized 79.17 → 65.48 (−17.3 %); Reel SDR playing default 248.33 → 244.58 (−1.5 %), maximized-sized 299.39 → 285.71 (−4.6 %; Reel alone below the 5 % bar on this monitor, the 4K's survey −7.8 %); frames equal; acquire waits over 1 ms 0 in playback, fades and browsing both sides; modal-loop drags while playing base 3/51, 0/46, 3/54, 1/56 (max 1.4 ms), change 2/50, 4/55, 1/56, 2/46 (max 1.6 ms); a capture of presented frame 600 at 2 images (each reused ~300 times) shows content (mean 158.8, 11 colours in 3,782 samples); 0 foreground takes, 0 nvlddmkm, no stall. The HDR (F16) drag run was not held: the desk showed only the 1440p at the start and before the last hold, and the approval names the 4K; F16 stays at 3 (Waiting f16-two-images-hdr-run). Validation: the layer proven loaded by a deliberate fault (the surface's maximum + 1: `VUID-VkSwapchainCreateInfoKHR-minImageCount-01272` ×2, then the probe crashed 0xC0000005, no TDR); the reused-image capture test passes for 8-bit at 2 (resizes, minimize/restore, a drag) and for IMMEDIATE with the layer's log empty and every image count checked; the 8-bit drag test passes (3 during the drag, 2 at its end); 14 other Vulkan probe tests pass. **Two FIFO probe tests failed** (the capture test's fifo case timed out at 60 s; the minimize/restore fifo case drew 8 frames in the second after restore, 10 needed, at 9 loop passes a second): FIFO keeps 3 on unchanged code, not re-run at the base within 3 holds (Waiting vk-fifo-probe-tests-200hz, before the release). Not run: F16 drag/resize tests (F16 unchanged), a monitor change, device loss. vk-instance-extensions-once not taken (no hold left for its proof). step-ab (a47b9ac3) `-Pairs 2` (no suite row runs Vulkan): JIT pair 1 7 slower (a11y 1,000-row and virtual-rebuild rows; the A/A 11 slower on the same rows: noise), pair 2 0; AOT 0/0 both pairs, A/A 0. 3 new unit tests fail under reverse edits. Windows SDL3 83, Headless 1,845, Media 93, Media.Backends 18 (12 skipped), Reel 53, Aperture 459 (23 skipped); Fedora SDL3 74 (5 skipped; the off-Windows +1 pinned), Headless 1,621, Media 93, Media.Backends 18, Aperture 459 and Reel 53 (private D-Bus); HultUI.UiTests does not build on Linux (NETSDK1100), so no Vulkan test ran there. |

## Landed, round 19

Moved from the ledger at round 21's survey (2026-12-06).

| Round | Commit | Candidate | Before → after |
|---|---|---|---|
| 19 | 15ce0b4b, 6618b3d7 | a11y-served-item-tell-first (the review objection to ea71cc0a) | A raise on an item served on demand waits while the eager item node's provider with its runtime id is not yet told gone: it goes to the disconnect thread behind the tells and every later raise queues behind it until the queue drains (the order before ea71cc0a); raises with nothing to wait for still go out at once; a served item handed to a client is told first on the client's thread; `Dispose` runs what is left, held raises included (`WindowsAccessibilityBridge.cs` only; `UiaDetachedElementTests`, 4 tests that fail under a reverse edit). Real window (the 1440p, 100 %, 200 Hz, NativeAOT, FlaUI client asking), Vesper 3 → 1,001 entries, 12 crossings a side: unreadable focus events 4/12 → 0/12 (`--mode reader`), 7/12 → 0/12 (`--mode ask`); UI-thread tells 0 → 0 (the survey's prototype told 1 in 3 at 4.5 ms); the reader-like client hears all 24 HasKeyboardFocus changes a launch (18–20 before); held crossings' UI-thread a11y 1.55 → 1.13 M cycles median (reader), 0.84 → 0.54 (ask), the held raises 0.24–0.57 M on the disconnect thread. Junction's palette close after 10 Downs: 13–14 disconnects on the worker, 0 on the UI thread, frame cycles unchanged within noise, client logs equal. 12 `HeadlessUiaReader` streams equal; step-ab 0 slower JIT and AOT (A/A moved the same rows). |
| 19 | 3132bead, 02aa5ede, 26a06925 | dotnet-aperture-picture-body-deadline (the review objection to e8b37be9) | One deadline per picture download, 30 s from taking its slot, covering the send and the body (a `CancellationTokenSource` a download; the slowest real download was 563 ms, a 370 KB hero beside seven posters on a 200 kbit/s link ~26 s; a failed picture stays Failed for the session, so a short deadline would cost slow links their pictures); waits whose element left the window, and the older of two waits on one element, are dropped by a post-frame callback asked for from `Waiting()` and `OnAfterBuild`, never inside a build. Junction's markdown pictures get 1 minute (uploads up to 16 MB). Stall probe (8 stalled bodies, then 4 healthy): 12 in flight and 0/4 loaded at 60 s → 0 in flight, 8/8 Failed, 4/4 loaded by 40 s. Headless leak probe heap 1.72 → 41.06 MB (4,887 waits, 4,876 off the tree) → 2.38 → 2.83 MB, 0 waits after the deadline (prune alone 1.36 → 1.86 MB; the ~1 MB more is the probe's 8 stalled reads rooted until the deadline). Healthy runs unchanged (heap 1.35–1.81 vs 1.36–1.79 MB, +0.15 KB a download); real window (the 1440p, NativeAOT, fake library) a library first open 559.8 → 562.5 KB, 10 item pages 3,519 → 3,530 KB, same builds and pictures. step-ab: AOT 0/0; JIT rows that moved flip between pairs with src/ and samples/ unchanged and no app in the suite (noise). 4 tests fail under their reverse edits; Aperture and Junction pass on Windows and Fedora. |
| 19 | acf21785, b55db653 | reactivity-vesper-tab-builds-both-trails | On Tab or a click into the other pane, `LightTrail` recolours each trail's one active-pane element in place (the drive label by a `Ref`, `TextColor` and `MarkStyleDirty`; the result pill by `Restyle`, for its hover tint); when that element is not on screen the trail builds as before (REACTIVITY.md's Vesper paragraph updated). Headless JIT (base/change alternated, repeats identical): Tab 88.8–96.5 → 16.0–16.3 KB (−82…−83 %), trail builds 2 → 0, made 73 → 9; a click into the other pane 124.5–126.1 → 45.9–51.7 KB (−59…−64 %), made 87–92 → 23–28; Tab beside a result set 86.4–86.8 → 28.0 KB (−68 %). Real window (the 1440p, 100 %, 200 Hz, NativeAOT, GL 1240×820) Tab ×20 82.5 → 16.4 KB a Tab (−80 %), made 61 → 9, 1 frame a Tab both sides. Frames byte-identical (SHA-256 after every action; the new test checks each against a full build after Tab, a click, Tab with the pointer on the pill, a pane swap, another folder, a theme change and a narrow window; it fails under three reverse edits). step-ab: AOT 0/0, A/A 0; JIT rows flipped between pairs with no framework file changed (noise). VesperCommander.Tests 965 passed. |
| 19 | d2fa02ee, bb3a632a | gl-vulkan-rest-purge (closes Waiting skia-rest-purge-vulkan) | Once a Vulkan window has drawn no frame for 30 s, one loop deadline purges what the last frame did not draw with (`PurgeUnusedResources` cut off at the start of the last presented frame) and then Skia's scratch (upload staging); GL excluded. Rest 30 s: a purged picture comes back in the frame that shows it (+0.9 ms render for a grid's posters, 6.8 MB; +1.4 ms for an item page, 23.6 MB; no blank frame), and a user reads a page for 60–90 s. Real window (the 1440p, 100 %, 200 Hz, NativeAOT, Aperture fake library), base → change at rest: after a walk Skia 59.91 → 11.78 MB, DXGI local 91.3 → 51.3–55.3 (−39…−44 %), private −16 %; after 6 item pages Skia 45.37 → 19.16, local 66.7 → 55.0 (−17.5 %), non-local 25.4 → 13.4 (−47 %), private −13 %; after a second rest local −53 % / −35 %, private −23 % / −21 %. Back and Forward after the rest: 1 frame each, UI KB as base, the re-upload in that frame (render 0.54 → 1.44 ms grid, 0.15 → 1.53 item). App-thread idle wakes unchanged (0.27–0.85 a second; the purge is one wake a rest). Reel: no purge while playing; paused past the rest frees 0.56 MB of Skia, DXGI unchanged. Frames byte-identical (in-process `Window.SaveFrame`, SHA-256). step-ab: AOT 0/0; JIT pair 2's nine rows not in pair 1 (the suite builds no Vulkan surface: noise). `VulkanProbeTests.AfterARest_TheWindowPurgesOnce_AndDrawsTheSameFrame` (8-bit and F16) and 4 `RestPurgeTests` fail under reverse edits; Fedora slnf 0 failed. |
| 19 | ee20ace5, 119028a0, 964e6dcf | layout-list-row-drop-keeps-ancestors (kept on the scaling bar) + label-focus-no-clipboard (correctness) | (a) A VirtualList's row-state drop marks paint, not the boxes around the list (plus a BoundingRect notification, which keeps a reader's refresh on its coalesced schedule; without it 13 a11y tests failed). Headless per key: Junction Files tree onto a folder layouts 64.8 → 8.0, measures 227 → 0, leaf 176 → 14, content 112 → 6; Commit tree onto a folder layouts 64.5 → 11.9, measures 162 → 1.3; onto a file 105 → 68; the Commit diff Down/Up measures 163 → 108; 0 of 480 frames differ; bytes 0 to −1 KB. Real window (the 1440p, 100 %, 200 Hz, NativeAOT, 2 holds, alternated 4–6×): Files layouts 59 → 8, measures 227 → 0, layout phase 0.09 → 0 ms, UI-thread cycles min −4 % / −6 % (two holds), median −11 %; Commit layouts 32 → 9, measures 242 → 1, cycles min −4 % / −6 %, median −6 %; KB and frames equal. The time minimums sit under the 5 % bar in one hold: kept on the scaling bar (O(the view around the list) of relayout per row change removed; step 6 builds on it). Heights that move still mark layout (`InvalidateHeights`, the patch's height check); a shrink's scroll clamp now happens at draw. step-ab: AOT 0 slower; JIT one AT-SPI rename row +10 % in pair 1 only, pair 2's known RowHeights flake; the rows that drop rows −2.6…−3.6 % min in all four pairs. `VirtualListRowDropLayoutTests` (8, all 4 change paths fail at the base). (b) `Window.OnFocusChanged` hands a selectable label the clipboard on any focus change (from code or a reader's focus request); `MoveFocus`'s own hand-over removed as redundant; `LabelFocusClipboardTests` fail at the base. Windows and Fedora (slnf; Junction, Vesper, Meridian, Aperture each alone) 0 failed. |
| 19 | ebdeae54, 8c623f48 | apps-junction-tree-cursor-rows-only | Junction's Files tree and Commit file tree keep the cursor as the live list's `CurrentIndex`, drawn through `RenderWithState`, set by every build from the cursor path (Blame.cs:55 and Review.cs:1600 still show it); a cursor step moves it on the live list with no build, and a key that moves nothing does nothing; the `Open` flag stays in the items; the least scroll is applied at once. Headless JIT per key: Files onto a folder 53.4 → 8.2 KB, builds 1 → 0, made 44 → 8; back onto the open file 53.5 → 8.3; Down at the end 45.4 → 0.3, made 36 → 0; Commit onto a folder 73.2 → 12.7 KB, made 63.7 → 11.9; folder ↔ open file 72.9–73.2 → 8.9–9.2, made 65 → 9; Down at the end 60.1 → 0.3. Real window (the 1440p, 100 %, 200 Hz, NativeAOT): Files 22 folder keys 52.2 → 7.9 KB a key (−85 %), Commit 12 keys 72.9 → 8.8 (−88 %), builds 1 → 0, 1 frame a key both sides. Frames byte-identical (340); the UIA bridge raises the same events key for key (rows are composite; the cursor drives no accessible state); the keyboard stays where it was. step-ab: AOT 0/0; JIT pair 1's two RowHeights rows (the known flake). `TreeCursorLiveTests` (10; 8 fail under a reverse edit); `ChromePartTests` now check that a key moving nothing builds nothing. Junction.Tests 1,214 on Windows and Fedora. |
| 19 | 7578917c, 3b324619, cf499fa8, 22a71b8e | dotnet-junction-changes-diff-kept-whole (with expert 6) | Junction's Changes data takes d9a59972's cap: each side under 262,144 characters (`WholeChangesChars`) is read whole as before; past it git is stopped, only the files that ended inside are kept, the file shown (or opened on) is read with the load, the rest on first show, and the 2 neighbouring rows are read ahead ("No textual changes" and untracked diffs are made on show past the cap). Raw patch text was rejected (still O(changed characters), 2 B a character as a string); per-file reads only would cost a git run on every first show in small repositories. cf499fa8: `--no-optional-locks` does not stop `git diff` refreshing the index under index.lock (git 2.53), so both reads pass `-c diff.autoRefreshIndex=false`. Headless JIT, start allocation and heap after a full GC: clean equal; docs\ deleted 47.9 → 14.1 MB, heap 14.5 → 3.9, ws 106.0 → 81.4; the big deletion 256.1 → 20.0 MB, heap 86.7 → 4.7, ws 243.5 → 89.7; parsed lines kept 458,215 → 5,120. Real window (the 1440p, 100 %, 200 Hz, NativeAOT, GL, 12 launches alternated): clean equal; docs\ heap 12.7 → 7.1 MB, ws 115.6 → 109.9; src+tests deleted heap 53.0 → 7.6 MB, ws 172.8 → 110.5 (−36 %), all-thread MB by 1.2 s 148.4 → 21.9; AOT start UI +8–16 KB. The Changes view: UI KB and frames equal at open and over a 10-key walk, each diff on its key's first frame; all threads +1.6–2.4 MB over the walk (the read-ahead). step-ab 0/0 JIT and AOT. 9 new `ChangesPatchTests` (three reverse edits fail); Junction.Tests 1,223 green three times on Windows and on Fedora. |
| 19 | c994a2e3, 766493c8, b50b212e, d6205749, 5951ea61, 534eeb98 | text-textarea-wrap-ranges + suite-bidi-rows-fresh-session + the cref nits | (a) A TextArea line keeps the widths its rows hold for, and a resize inside them takes its rows. The design widened the brief's lo/lo+1 range (5× fewer searches but not fewer bytes) to the widths where each row's walk-back lands on the same space; rows with no prefix table (BiDi: ar, he, th, emoji) keep no range. d6205749 fixed the first commit's own regression (a minified open +9…13 %: range work now only in passes that keep ranges); 5951ea61 stops the search helpers capturing loop locals (a JIT slowdown). Equality: 10 documents × 4 styles, 1, 1/3, 1/4 and 0.1 px steps, jumps, returns, range ends, edits: 0 rows differ of 33.98 M (Windows) and 35.65 M (Fedora) plus ~3 M at range ends; lines searched −80 %. Headless JIT, Meridian at 960, the first 40 × 1 px drag: archive 140.8 → 57.9 KB a step (−59 %), 2,928 → 183 lines searched, 298k → 41k characters itemized; TODO 38.4 → 18.6; big 30.3 → 30.2 KB (searches 792 → 70, itemized 285k → 34k); ar unchanged; a second drag over the same widths bytes equal, searches −90 %. Real window (the 1440p, NativeAOT, timer steps framed by WM_ENTERSIZEMOVE): Meridian archive at 960 153.0–156.8 → 66.5 KB (−57 %), UI-thread 29.0 → 8.8 Mcycles a step (−70 %); big 33.3 → 35.2 KB (+6 %) but 45.6 → 11.6 Mcycles (−75 %); Junction ledger 41.8 → 40.3 KB, 9.0 → 5.8 Mcycles (−36 %); typing unchanged or better (3.05 → 2.89 Mcycles a key). (b) The three wrap resize rows drag once, untimed, before timing (their history changes; new baselines in 534eeb98): bidi wrap 159.6 → 11.7 KB, rtl Hebrew 189.3 → 8.6, plain 17.0 → 13.7. (c) The two crefs (docfx 0 warnings). step-ab: JIT and AOT faster on resize a wrapped TextArea (−30…−38 %), rtl −70 %, bidi −20 %; JIT's RowHeights row +36…41 % in both pairs (no changed code reaches it; bimodal, −28 % in an earlier run and its A/A); AOT 0 slower; A/A 0/0. Windows and Fedora suites pass. |
| 19 | 43e92a52, 8fcc00f5 | dotnet-vesper-viewer-walk-cancel-collect | Vesper's viewer and diff colour walks take a token their view cancels on close or a move to another file; after a big walk (≥ 2,000 lines finished, or ≥ 32 MB, finished or cancelled) one `GC.Collect(2, Aggressive)` once 2 s pass with no walk and no input (Junction's 58a4fc26 rule, inside Vesper; NATIVE-AOT.md says so). The walk after a close at 150 ms (headless JIT): 35.7 / 31.5 MB over 628 / 502 ms → 0.0; three flips on all threads 81.1 → 37.7 MB (real window 81.4 → 37.3–37.8). At rest, headless (working set / private / committed): after the open 117.9–118.2 / 72.2 / 30.6 → 92.2–92.5 / 46.1–46.3 / 6.4 (−22 %); after the flips 124.5 / 78.2–78.5 / 35.8 → 92.7–92.9 / 45.7–46.2 / 4.7 (−25 %). Real window (the 4K, 3840×2160 at 150 %, 120 Hz, primary; NativeAOT; 2 holds): after the close 142.3–142.8 / 147.1–147.5 / 30.7 with GC counts frozen → 121.3–121.4 / 125.7–126.8 / 9.5 (−15 %); after the flips 151.5–152.0 / 156.2–157.1 / 37.2 → 122.6–122.7 / 127.2–127.5 / 8.0 (−19 %); colours on a file kept open land as on the base (5,869 of 8,001 lines by 2.4 s); the collection pauses 4.7–5.2 ms, 2.03 s after the last key, no late frame. step-ab: rows that moved are matched in the A/A (the suite runs no Vesper code), allocKB 0 rows. 3 `HighlightWalkTests` fail under 5 reverse edits; VesperCommander.Tests 968 on Windows, 950 on Fedora. |
| 19 | 6af9bd17, 2ee684a1 | a11y-item-renames-unfetched (question 80: (b)) | On UIA a list's item node with no native object yet (no client was given it) gets no Name raise, no wrapper and no native object; the reader's focus target is exempt (it may hold a served item with the same runtime id from before the list crossed to ≤200 items) (`WindowsAccessibilityBridge.cs`, ACCESSIBILITY-PLAN.md). Real window (the 4K, 3840×2160 at 150 %, 120 Hz, NativeAOT Vesper, 151 ↔ 191 entries, 20 moves, alternated ×2 per client, min/median): reader-like client frame 5.91–5.95 / 6.32–6.48 → 1.61–1.63 / 1.77–1.82 ms (−73 %), cycles ~20 → 5.2 M, a11y block 5.4 → 0.7 ms, Name raises 153–154 → 3–4, UI-thread provider calls 12,384 → 834, QIs 13,824 → 924; focus-only frame 2.81–2.91 / 3.10–3.27 → 1.31–1.35 / 1.62–1.71 ms, calls 3,713 → 263; kept wrappers / native objects 262 / 160 → 112 / 10. The client heard the same 21 focus events in order with the same names, equal HasKeyboardFocus, IsSelected, bounds and structure events; only Name events dropped (3,071 → 71). Headless 14 reader streams: 11 equal, 1 equal but 4 dropped renames of rows no client had; Vesper's timing-dependent tests give the same variants. Step 1's case still 0 of 12 lost. step-ab: AOT 0 slower (a UIA checkbox click −16 %); JIT pair 1 the RowHeights rows (bimodal, no bridge); allocKB 0 rows. 4 new tests fail under reverse edits; `AListsItemRenamedUnderTheReadersFocus` now expects only the focused item's rename. |
| 19 | 1cc5725f, 919886b8, 70d4edd6 | painting-mnemonic-cue-frames (kept) + painting-aperture-hero-band (measured, not kept: question 82) | (b) Alt down and up draw a frame only in a window that shows a mnemonic (559aeffb marked every app's root paint-dirty): frames per Alt press 2.0 → 0 when Alt is let go separately, 1.0 → 0 pressed and released before the next frame, in Junction, Vesper, Meridian, Aperture and Reel (headless JIT); a mnemonic on screen still draws its cue; `MnemonicCueTests` fails under both reverse edits; each app's bare-modifier test now presses Alt. (a) Heroes cut to the band their box can show (at 150 % 718 of 1,224 rows; filling the 4K 680 of 2,160; `HeroBytesKept` 24 → 12 MB, the same heroes kept): real Jellyfin, Home after 6 pages, the 4K at 150 %: 1440×900 private −8.2 %, DXGI local −8.6 %; filling the 4K private −9.6 %, DXGI local −6.4 %; but each hero frame differs by one level in ≤0.064 % of its pixels, so it was reverted (DECISIONS.md 919886b8; the patch saved) and asked as question 82. step-ab 0/0 JIT and AOT (A/A noise only). Windows: Core, Headless (goldens unchanged), Aperture, Vesper, Meridian, Reel, Junction pass; Fedora 0 failed. |
| 19 | d3a18814, b7177e38 | reactivity-aperture-keep-back-page (question 79: (b)) | The last Home or library grid left is moved under a holder no window shows (still mounted, so its shelf parts keep their hosts) and goes back into the window before its own build, so what did not change is handed back and what changed while away is patched; dropped on sign-out or sign-in, a scale or theme change, a refresh or a played film (the data generation moves), another library, sort or filter, and another page kept in its place (REACTIVITY.md: the exception to the let-go rule). Headless JIT: Back to Home 294–298 → 15.8 KB, 297 → 7 elements made, shelf builds 6 → 0, frames 2 → 1 (−95 %); Back to a grid 287 → 35 KB, 292 → 32 made (−88 %); the first Back after cursor keys −84…−85 %; Enter +0.5 KB and one element (the holder). Real window (the 4K at 150 %, 120 Hz, NativeAOT, fake library): Back to Home 293.6 → 15.0 KB, 297 → 7 made, 2 → 1 frame; Back to a grid 285.7 → 34.4 KB; working set after the walk 161.5 → 156.0 MB. Retention: 100 open/back cycles over 100 pages, heap on the page equal to the base (5.89 MB), on an item page +0.27–0.28 MB (the one kept page), flat. Frames byte-identical to a full build's Back (kept Home, kept grid, a Home patched by a setting changed while away); Home now also keeps its scroll offset. step-ab 0/0 JIT and AOT. 8 `KeptPageTests` fail under their reverse edits; Aperture 473 on Windows and on Fedora's second run (the first hit a step 2 test race, Waiting postercache-stall-test-race). |
| 19 | fa6f96e2, e0510a76 | junction-keyboard-row-menus (question 81: (a)) | `Window.OpenContextMenu(element)`, which Shift+F10 and the Menu key call, asks a focused list for its keyboard row first (`CurrentIndex`, else `SelectedIndex`; internal `Element.KeyboardContextMenuRow`), then walks up from that row as a right-click does (a composite row opens its own menu); an off-screen row is scrolled in by the least amount and realized, and scrolled back if no menu opens; the menu opens under the row (`ContextMenuAnchor` also uses the selected row); a list with neither index behaves as before. In Junction only History's list holds the focus, so History's commit menu now opens from the keyboard (the same items as a right-click); the Files, Commit and Changes views focus nothing, so the keys still open nothing there (question 83). A reader hears the same events as 783be68f's `OpenContextMenu(row)` (a focus event on the first item; Escape back to the commit). Vesper and Aperture handle the keys first; Meridian's rows have no framework menu. step-ab 0 slower JIT and AOT, A/A 0/0. 9 Headless and 7 Junction tests (`RowMenuKeyTests`), 12 failing under the reverse edit; Windows and Fedora green. FOCUS.md, ELEMENTS.md and ACCESSIBILITY-PLAN.md's live-reader step 5 updated. |

## Round 5 build order

Correctness and round 4 objections first, then value per cost.

1. ~~**Round 4 objections, small framework fixes**~~ LANDED f523322b, 609c7543, be2ade23, e736b00d, cd829ff8, 50d637b3 (6/4/5/3):
   **reconcile-restore-moved-into-empty** (`ReconcileChildren`'s no-old-children path, TreeDiffer.cs:142-147,
   tries `TryRestoreMoved` before adding: a container whose every child was handed back no longer marks its
   parent per child — Vesper Brief with a reader 300.7 → 234.0 KB/key, a11y trees 1.00 → 0; Reel app build
   with a reader −51 %; removes the O(cells × pending moves) `SettleMove` scan; keep bridge-off bytes flat),
   **findbar-step-double-rebuild** (FindBar.Move/ToggleMatchCase/ToggleRegex/Close notify twice: builds per
   find step 2 → 1 in every app; Vesper reader find −25 %; fold Open's up-to-3 notifies),
   **live-frame-posted-work** (c65b659d: a public GPU source outside Media/WebView signals by post and now
   freezes during any size/move loop; suppress the posted-work draw only while live requests arrived
   recently, e.g. 100 ms), **text-textarea-a11y-row-xs** (0ce81399: with a reader each keystroke rebuilds the
   accessible text through per-character `TextCaretX`, O(rows × length²): 709 → 310 KB/key hoisting the row
   string, then a default-member `IRenderContext.TextCaretXs` (API addition) for O(rows × length); suite row
   "a11y/type in a 2,000-line TextArea, a reader reading"), **sdl-hint-minimize-raise** (Minimize/Raise under
   `WindowsActivation.RefuseIfUnwanted`, or the raise hint; test hygiene).
2. ~~**a11y-overlay-live**~~ LANDED acd69855, 49cc98d9, 81f9d0cc, d8bb6fdd, e0766068, e3562d12, a2493355, 6f4ba938 (approved 2026-10-25) (7, correctness) — overlay content gets the window's observer; overlay style
   and layout run before the a11y phase; patches find nodes under overlays; ContextMenuElement tells its
   selection and has item geometry before the tree reads it (all menu items have zero-height rects today);
   AT-SPI `state-changed:expandable`. Today: label/check/text/children changes inside an open overlay build
   0 trees; command palette typing (932 → 924 nodes) never reaches a reader; menu/dropdown moves never told.
3. ~~**Text**~~ LANDED b673684e, d307fa3a, 0fefb5dd (5): **text-glyphs-on-first-draw** (word-cache runs compose their glyph array on first read: text/wrap
   −59 %, ellipsis −59 %, richtext/resize −40 %, open −38 %, 12 rows −8…−59 %; retained rich text 5,000 blocks
   −57 % open, −61 % closed; 20,000 layouts bit-identical; scroll rows pay first draws), **text-line-temporaries-
   scratch** (Itemize's per-call `List<FontRun>` and BiDi temporaries into kept scratch: 7 rows −14…−27 %),
   **text-last-line-view** (a wrap's last line fills scratch instead of a durable PrefixWidths; after the first).
4. ~~**Paint**~~ LANDED 2019799d, cddf3591, f577a603 (2/4): **paint-run-ink-extents-dead-keys** (0c7e90c3's run-keyed extent map keeps dropped runs alive:
   2.29 MB after a 20,000-line Cascadia document closes; per-face glyph-extent table or a field on the run),
   **paint-blob-maps-frame-working-set** (a full blob map clears all 2,048 entries, so a screen needing more
   remakes every blob every frame — dense-colour terminal at 1200×900, Chinese terminal at 1080p, 4K: keep the
   last two frames' blobs, hysteresis, hard cap; suite row `terminal/dense colour screen, unique rows, forced
   frame` at ~1600×1000 first).
5. ~~**Layout**~~ LANDED c3d120ad, 643a1616, 5b33414d, 7d1cf5ad (1/5): **layout-patch-keeps-layout-more-kinds** (TextArea, Checkbox, RadioButton, ToggleSwitch,
   RichTextEditor opt into `PatchMarksOwnLayout`: Meridian URL keystroke lays out the 18,884-line response plus
   9.5 ancestors, Junction Changes typing 10 elements and 1,982 MeasureSize; typing frames −8…−10 %, with a
   reader −20…−27 KB/key; suite row: typing beside a large TextArea and checkboxes), **layout-virtuallist-
   offsets-kept** (a RowHeights list allocates a new `float[n+1]` every patch, twice after `InvalidateRows`:
   O(n) bytes per rebuild → 0; Vesper viewer find typing −9.4 %; suite row beside a 20,000-row list).
6. ~~**runtime-gc-gen0-budget-and-loh-threshold**~~ LANDED 73117ba0 (LOH threshold kept), e1ae91de (gen-0 cap declined) (4) — in the five AOT apps: (a) gen-0 budget capped at 6 MB
   (default 17.3 MB follows L3): working set Junction −10 %, Vesper −9 %, bytes per key unchanged; (b) LOH
   threshold ~512 KB: typing in a 42.5k–256k-character TextArea no longer triggers a gen-2 GC every 14–17
   keys. Each its own commit; time frame p95/p99 and `GC.GetTotalPauseDuration` on app walks and TODO.md
   typing; verify the option is in the shipped exe (`--runtimeopt`).
7. ~~**GPU**~~ LANDED 06f55d84, c17a5401, fb04831d (trace) (3): **vk-sdr-video-lazy-barrier** (8-bit direct path keeps its target after a video frame and submits
   the acquire barrier lazily before Skia's first submit: 2,054 → 112 B per frame, validation clean with a
   positive control; time mpv's render phase), **vk-drag-kept-target-wraps** (8-bit only: 80 → 12 wraps per
   80-step drag, −77 % bytes per step; **F16 deferred** — its prototype coincided with two `nvlddmkm` 153 GPU
   errors and a > 1 s stall: validation run first, never repeat blind), **gl-first-use-flush** (trace only:
   Meridian's first response frame is 98 % flush and 28–30 % of its session frame time, the first palette open
   99.7 %, gone on repeat — likely Skia program compiles/atlas; KHR_debug timestamps or Nsight, then decide).
8. ~~**App double rebuilds and lists**~~ LANDED 658543c4, 2ed72ad4, e0c01a73, 2ee24b23, 4a3bf397, 709e3fac (6/8, app): **junction-review-composer-typing** (1,367 KB per typed
   character: 2 app builds + 3 chrome builds + re-weave → one view-only build keeping rows, −80…−90 %; app fix,
   not the editor's SelectionChanged), **meridian-history-rows** (item rows + no O(n) `IndexOf` per row:
   353 → ~110 KB/key; history search 2 → 1 builds per character), **vesper-mark-double-rebuild** (Insert
   2 → 1 builds, −36 %; fold the one-off doubles), **apps-junction-commit-tree-virtualize** (the Commit file
   tree is a plain ScrollView built whole per key: 2,616 KB/key on a 382-row commit → O(visible rows),
   −60…−70 %; Changes list same shape; highlight landing uses `MarkViewDirty`), **apps-junction-view-parts**
   (History include bar + footer as parts, no `Commits.ToList()` per build: −20…−25 %), and
   **vesper-detail-resize-stale** (approved) (not perf: run 9ff1b50b's fit comparison in Detail too).
9. ~~**layout-virtuallist-selection-highlight**~~ LANDED 821fb625 (API), a2ee5163 (Tags); History and Vesper declined, 803f4750 (approved 2026-10-25: opt in) (1/8) — an opt-in highlight the VirtualList draws under the
   selected rows, so a move makes no rows: Junction History −30 %, Tags −54 %, suite item-row walk −36 %;
   visual API (fill, ring, radius), adopted one list at a time.
10. ~~**events-handler-churn**~~ LANDED 79e46ca2, fa73cd91 (4/1/6; re-opens P4's inline half with new evidence: rebuild churn, not events) —
    (a) a patch reuses the live element's handler lists (patch copy 13.2 → 1.9 KB; Vesper −6.9 %),
    (b) inline handler storage with a typed delegate per entry instead of `Dictionary<Type, List>` + a
    wrapper closure (~320 → 60–100 B per registration estimated, −11…−16 % per key). Prototype (b) first.
11. ~~**apps-meridian-components**~~ LANDED 70ca3e42 (6/8, app) — title bar, rail, request tree, response as parts; URL typing opts
    out: 309–312 KB/keystroke, the tree 120 KB (O(requests)); −50…−70 %.
12. ~~**apps-vesper-components**~~ LANDED 665a340e (6/8, app) — per-pane header/footer, rail, chrome as parts: panes are 71 % of the
    build; −45…−80 % per key.
13. ~~**a11y-layout-refresh-in-place**~~ LANDED a1b13b12, 345ebc1c, 4beb3b2b, dd891e0c, e2ba40a0, 0e9b62e4, 89e20787 (7, large) — a layout-due refresh walks elements against the applied tree
    and updates offscreen bits, scroll offsets and moved rects in place (scroll-space rects), falling back to
    the rebuild on any id/count mismatch: item-row walk with a reader −77 %, wheel UIA −99 %, Junction History
    at a reader's pace −30…−47 %, Reel 1 tree/s → 0. Must reproduce the builder's rules exactly.
14. ~~**a11y-virtual-items-and-selection**~~ LANDED 06df6ea6, d385bc89, 65a62779, f8ee170c, 65d83d8a, 45bd0c15 (7, correctness; added events approved) — lists over 2,000 items:
    AT-SPI serves items on demand (ChildCount 0 today), selection moves raise UIA IsSelected / AT-SPI
    selected (40 moves told 0 times today).

## Round 6 build order

Every step landed but step 8 (runtime-element-layout-state, declined f556f089); the commits are in the ledger's
Landed rows for round 6 (they move here at round 8's survey). Moved here at round 7's survey (2026-11-02).


Ranked by expected win over cost; framework first where an app item and a framework item compete. Each step names the
report lines its brief quotes (`r6-k` = `17-reports/r6-k-<area>.md`).

1. **text-line-strings-once + richtext-insert-one-pass** (5; r6-5 Candidates 1 and 4) — a line, ellipsis and measure cut
   one string or none, `ApplyEllipsis` makes no closure (TextPipeline.cs :2898, :1727, :2948, :660, :526, :2834, :1646,
   :2156); `InsertInline` builds text and spans in one pass (RichEditState.cs:672-679). Prototype KB/step: text/wrap
   391.8 → 293.3 (−25 %), ellipsis −27 %, multi-font ellipsis −38 %, styled ellipsis −25 %, 600-span typing 592 → 515
   (−13 %; insert one-pass alone 591.9 → 433.1, −27 %), bidi ellipsis −9…−10 %; 48,000-layout bit dump identical
   (hash 7A18AF8DE8E05271). Small, no API or pixel change.
2. **paint-blob-key-by-words-text** (2 with 5; r6-2 Candidate 1) — runs from `ShapeByWords` get a flag; the run-blob map
   hashes (face, size, text) and equal flagged texts match without reading glyphs; a miss builds its blob from the
   word segments through a lazily made scratch span. `PROTO_TEXTKEY=2`: text/wrap 397 → 325 KB/op (−18 %, render 72.7 → 0),
   long TextArea open −16.5 %, scroll/jump render −70 %, popover open −12 %; blob/sub-blob makes, runs and glyphs drawn
   identical on 151 rows; `PROTO_VERIFY` 0 mismatches; 39 frames A/A = A/B. Re-measure on top of step 1. Not the
   round 3 side map nor the round 4 cached hash (no map, no growth; `ShapedRun` stays 56 B).
3. **dialog-scrim-button-role** (7; r6-7 Candidate 1;; user: yes) — a clickable box whose direct child has
   the Dialog role is a backdrop, not a Button (`InferRole`, AccessibilityTreeBuilder.cs:654; Meridian's Options
   backdrop MeridianApp.Palette.cs:121). Prototype: dialog label tick UIA 284.2 → 1.8 KB (−99.4 %), trees 40 → 0 per 40
   ticks; in-tree modal 260.4 → 1.2 (AT-SPI 1,058 → 1.4); palette key Name events 2 → 1; 1,134 Headless tests pass.
4. **sdl-custom-frame-maximized-dpi + gl-thread-walk-after-first-frame** (3; r6-3 Candidates 1–2) — (a) a correctness
   bug: inset a maximized custom frame with `GetSystemMetricsForDpi(…, GetDpiForWindow)` (WindowsCustomFrame.cs:424-425,
   :281, :592); fixes the 3 px band on a lower-DPI monitor and the two Borderless WindowStateActivationTests (2,554 vs
   2,560 px; replaces uitests-borderless-maximize-width). (b) on GL after the first present, start and join one no-op
   thread and draw one more frame so NVIDIA's one-time thread walk (13–14k `Thread32Next`, 306k–461k UI `SwitchToThread`)
   lands at start-up, not in Meridian's first send (−43…−75 ms) or the first palette open (up to −160 ms); confirm with
   the import counters, time the extra frame on AOT Meridian/Junction/Vesper, decide on an NVIDIA-only gate.
5. **Vesper: progress and find** (6/8; r6-6 Candidates 2–3, r6-8, r6-1 Leads) — `Repaint()` through `MarkViewDirty`
   with the transfer's percent/count in `CmdKey`, `Application.Time` (CommanderApp.cs:2060-2066: 189.2 → 14.7 KB a tick,
   −92 %); the viewer's find shape without the current match (`ViewerFindShape`, CommanderApp.Viewer.cs:599) and find
   bars on `MarkViewDirty` (prototype Enter 345.1 → 105.3 KB, −69 %; ~−78 % with the bars); find results with item
   rows, no `IndexOf` per row (CommanderApp.Find.cs:403); vesper-free-label-per-build (1 `DriveInfo` per Insert/type-to-find
   key, 2 per folder change and repaint). Suite row: a worker posting `MarkDirty` every 40 ms over kept parts.
6. **Vesper: rows** (6/8 with 1; r6-6, r6-1 vesper-own-selection-revisit, r6-4 Vesper Insert strings) —
   vesper-marks-in-row-shape (Insert 287 KB/key, render 89 %, ~30 rows remade → about −80 %); vesper-own-selection-revisit
   (`PROBE_VSEL`: Detail −28…−32 %, pixels identical with zebra off; zebra on keeps the row-drawn cursor; r6-1 answers
   803f4750's three objections); composite-row-kept-cards for Thumbnails (Down 106.9 KB, render 86.0 → about −70 %); the
   zebra `IndexOfPath` per row (CommanderApp.Pane.cs:940).
7. **Meridian** (8/4/5; r6-4 Candidates 2–3, r6-5, r6-6, r6-8) — meridian-body-edit-in-place (89k body 1,795–1,899 KB/key;
   `ReqDocument.SetBody` 1,205 KB alone, ReqDocument.cs:229-256, :84, :318 → −67…−90 %); meridian-history-selection-offscreen
   (a bug: Down never scrolls the list; scroll into view by `index × RowRun`); meridian-popover-builds (open + pick
   610.7 → ~285 KB; `BuildPopover` row `action(); MarkDirty();` at MeridianApp.Requests.cs:750 with `SetMethod` :388 and
   `SelectEnvironment`; open/close view-only); meridian-find-typing with option b, the user-approved TextArea highlight layer (a: exact merge, 1,528.7 → 615.3
   KB/char; b: a TextArea highlight layer, ~−90 %, also for Junction's `DecorateFileBody`). Suite row: find typing and
   Enter in a 2,000-line highlighted TextArea.
7c. **richtext-table-scroll-depth** (5 with 1; user, 2026-10-27) — three weeks ago the user made a rich text example
    with a 300-row × 10-column table that rendered much slower scrolled down than at the top. The sample is gone:
    rebuild it, count work (layout/measure/shape calls, rows and cells visited, hit tests, a11y) and frame time at the
    top, middle and bottom, find the O(position) cost, fix it if it clears a bar, and pin it with a suite row.
7d. **richtext-table-real-window** (3 with 5; user, 2026-10-27, after step 8) — the user's test (~2026-10-06/07: a
    window with only the editor and the 300×10 table, DevTools overlay on continuous redraw) read 600 FPS at the top,
    ~450 a quarter down, ~300 in the middle, ~150 three quarters, 60 at the bottom (1.7 → 16.7 ms, worse than linear);
    7c's headless rows (CPU raster, editor-only repaint) never saw it. Real-window probe (GL, continuous redraw, FPS +
    frame work at 0/25/50/75/100 %), positive control at d098aced (tables arrived; 882f22b9 47 min later drew only
    clipped blocks — the likely fix), then the tip; find the cause and fix if the tip reproduces; keep the probe as a
    sample the user can scroll. Brief in scratchpad `brief-r6b7d.md`.
8. **runtime-element-layout-state** (declined, see Examined) (4, 1 reviews; r6-4 Candidate 1) — `_layout`, `MeasureCache`, cache constraints and
   `FlexPlan` (228 B) move to an object made on first layout; throwaway rebuild copies (48–87 per key) never get one.
   Expected per key: Meridian History −16…−20 %, Junction summary −17 %, Meridian URL −15 %, Vesper Brief −12 %, Aperture
   Right −11 %; laid-out elements +28 B (Vesper window +13 KB). Time the extra pointer read on `Layout` (render, hit
   testing, AOT); run the layout audit. Phase 2 (−100…−150 B more) only if phase 1 holds.
9. **palette-virtual-rows** (1; r6-1 layout-palette-virtual-rows, r6-6, r6-7 palette evidence; user: off-screen rows leave the tree) —
   CommandPalette's up-to-100 rows (CommandPalette.cs:349-357) become VirtualList item rows keyed by command with
   `RowHeights`. `PROBE_PALROWS`: palette filter over 2,000 335.3 → 52.2 KB/key (−84 %), UIA palette typing 888.8 →
   134.6 (−85 %); Junction palette 264.6 KB/step, −75 %. Replaces palette-row-keys (keying alone measured worse).
9b. **composite-list-told-on-its-own + overlay-layout-on-window-resize** (7 with 1; found by step 9) — two bugs. (a) A
    `RowsAreComposite` list in the window's own tree is never told by itself: its rows were missing from the tree on
    mount and 600 ms after a change, until something else built a tree (Junction Files and Commit, Aperture Library).
    (b) An open overlay is not laid out again on a window resize until something in it changes. Brief in scratchpad
    `brief-r6b9b.md`.
10. **Junction** (6/8; r6-6, r6-8, r6-1) — junction-changes-composer (summary keystroke with 200 changed files 1,324.7 KB,
    1,270 elements → ~15 KB at any count); junction-review-composer-row-kept (155 → ~40 KB/key, with a reader trees 1 → 0;
    `DraftEdited` remakes the row, JunctionApp.Review.cs:498); junction-branches-selection-highlight (Branches Down 92.7 KB,
    render 53.9 → about −50 %, as Tags a2ee5163); the diff's find shape (`DiffFindShape`, JunctionApp.Diff.cs:817; round 5
    measured 440.5 KB an Enter); History's list-drawn selection, pixels approved: affordance overlay at the row end, list-owned hover tint (`PROBE_JSEL` 44.4 → 21.4 KB/key).
    Suite row: typing in a rich text editor inside a VirtualList row with the bridge on. Split for one agent's size:
    10a composer, review row, Branches, diff find, suite row (brief `brief-r6b10a.md`); 10b History selection, Junction's
    9 modal cards as Dialogs (question 5), popover menus as menus in Junction and Meridian (question 6).
11. **virtuallist-sticky-headers + Junction Changes as a VirtualList** (1/8; r6-1 Candidate 1; user: API approved) —
    Changes with 300 files: 3,065 elements, Down 3,020 KB/key, typing 2,713 KB/char; DECISIONS.md "Junction's Changes
    list stays a scroll view, for now" named this trigger. O(changed files) → O(visible rows), −90 % or more at 300 files.
    Also: a Changes cursor key is a full rebuild with chrome (305 KB with 21 files; step 10a) — `SelectChange` could use
    `RerenderView`. Brief in scratchpad `brief-r6b11.md`.
11b. **junction-review-composer-reader** (7 with 8; user, question 8, 2026-11-01) — a reader can reach the comment being
    typed in Junction's review. `RowsAreComposite` while reviewing is the route step 10a named; a5a63066's `InItemRow`
    (an element in a row of an item-publishing list asks for no tree) has to stay right for a list that switches. Keep
    typing's 2 KB/key with no reader; with one, measure what telling the text costs and keep trees a key at 0 if it can.
12. **apps-junction-highlight-prefetch + junction-commit-diff-flatten** (5/8, 6/8; r6-5, r6-8) — tokenize only to the last
    shown hunk line / after the selection rests (JunctionApp.Highlight.cs:93-109; History 9,826 KB/key on all threads vs
    60 on the UI thread, 59/16/1.5 GCs per 100 keys → −50…−90 %); flatten a new file's diff lazily (415-file commit:
    file key 556 KB, build 439, 0.88 whole-file flattens per key → −60…−70 %).
13. **Aperture** (6/8; r6-6, r6-8; user approved a public `Part` in Core) — aperture-resize-rebuild (`OnWindowResize`
    → build only when cards, hero width or artwork step change: 68–72 KB, 63 patches a 4 px step → ~0); composite-row-kept-cards
    (Down render 113.4 KB, 116 unmounts → about −55 %); apps-aperture-components (rail 17.0 + title bar 16.7 KB of every
    grid key: Right −29 %). Suite row: image-grid.
14. **text-lazy-line-runs** (5; r6-5 Candidate 2) — lines keep width, metrics and range and make runs on the first
    `TextLine.Runs` read (lines made vs drawn: text/wrap 450/36, richtext/open 7,838/29; undrawn lines 25–64 % of those
    rows). On top of step 1: text/wrap ~293 → 140 KB, multi-font ~−65 %, richtext open/resize −24…−26 %, ~1 MB retained
    off a 5,000-block document. Medium–large; mind the three eager readers r6-5 names.
15. **a11y-atspi-snapshot-per-diff + apps-scenario-atspi-rows** (7, Linux; r6-7 Candidate 2) — AT-SPI objects kept by id,
    repointed per apply, made only for added nodes (LinuxAccessibilityBridge.cs:246, :814; ~265 B per node per apply).
    Dialog tick 799.5 → ~2 KB, palette 1,338 → ~535, Junction palette AT-SPI apply 116 KB/key (UIA 23). AT-SPI suite rows
    need an `InternalsVisibleTo` for PerfSuite.

Closed from Waiting by the round 6 survey (see Examined): live-frame-requests-public, meridian-history-aot-p90,
apps-tokenize-on-ui-thread, palette-row-keys, a11y-box-selected-patch, a11y-in-place-fallbacks,
uitests-borderless-maximize-width (→ step 4). Folded into the build order: meridian-find-typing, meridian-response-find-step,
meridian-body-edit-bytes, meridian-method-popover-double-build (→ 7), vesper-marks-in-row-shape, vesper-own-selection-revisit
(→ 6), vesper-transfer-progress-rebuilds, vesper-free-label-per-build (→ 5), junction-changes-composer (→ 10),
virtuallist-sticky-headers (→ 11), apps-junction-highlight-prefetch (→ 12), apps-aperture-components (→ 13),
text-lazy-line-runs (→ 14), a11y-atspi-snapshot-per-diff (→ 15), dialog-scrim-button-role (→ 3), gl-driver-thread-walk (→ 4).

## Round 7 build order

Every step landed (step 8 as 8a and 8b); the commits are in the ledger's Landed rows for round 7 (they move
here at round 9's survey). Moved here at round 8's survey (2026-11-03).

Ranked by expected win over cost: the round 6 objection and correctness first, framework before apps. Each step names
the report lines its brief quotes (`r7-k` = `17-reports/r7-k-<area>.md`).

1. **Bridge maps, shortcut enumerator, menu slot leak** (4; r7-4 Review and Candidates 1–3, r7-6 Candidate 1, r7-8
   Candidate 2) — (a) the objection to c02447bd: `LinuxAccessibilityBridge._objects`, `WindowsAccessibilityBridge._wrappers`
   and `_nativeByElement` made with `concurrencyLevel: 1` (one writer, the UI thread; `Count` takes 1 lock, not up to
   2,047): kept-tab switch with AT-SPI −5…−9 % expected, verify on AOT; folds atspi-kept-tab-retire. (b) `Shortcut.Matches`
   (ShortcutMap.cs:207) boxes a 32 B enumerator per shortcut tried, 168 per Vesper key: AOT Detail 26.4 → 21.1 KB/key
   (−20 %), Brief −15 %, Thumbnails −14 %, partner −13 %, Insert −12 %; also `RichTextToolbar.StateOf`/`IsStale`'s
   `foreach`; pin with a Core allocation test (0 B per `Matches`; a counter alone made the JIT stack-allocate it).
   (c) a context menu, submenu or Dropdown popup opened with a bridge keeps its `AccessibleOwnerSlots` slot
   (`Window.RemoveOverlayAt` never unmounts overlay content): 50 → 250 slots over 200 cycles, heap +56…+198 B a cycle;
   popovers and dialogs 0.
2. **Find hits, touched rows, exact line arrays** (5; r7-5 Candidates 1–3) — `TextSearch` lists a line's hits on first
   ask (TextSearch.cs:378-383): find typing in highlighted JSON 54.1 → 24.9 KB/key (−54 %), Meridian 2,000-line find
   typing 132.2 → 60.4 (−54 %); `_touchedStarts` sized up front (TextAreaElement.cs:513-524): highlighted JSON open
   259.4 → 77.3 KB (−70 %); exact `TextLine[]` and no clip layout for an ellipsis (TextPipeline.cs:845, :1552, :2985;
   `WithLastLine` :1789; `EllipsizeMeasuredLine`): styled ellipsis 374.8 → 218.7 (−42 %), multi-font −20 % (~−37 % with
   its ellipsis), text/wrap −9 %, richtext/open −6 %, retained −2.5 %; dump hash 7A18AF8DE8E05271 unchanged.
3. **paint-text-baseline-whole-device-pixel** (2 with 3; r7-2 Candidate 1) — blobs drawn at a whole device-pixel
   baseline when the matrix has no skew or perspective, so Skia's GPU text-blob cache keeps ~1 entry per draw, not one
   per fractional y a shared blob was drawn at. Explains richtext-table-mid-depth-hump (entries scanned a frame
   421 / 1,613 / 2,337 / 2,733 / 1,081 at 0–100 % depth, 21–26 ns each; snapped 253–316); long walks grow 819 → 5,815
   (table) and 170 → 1,217 (JSON TextArea, any scale) without it. Raster A/A = A/B, 0 of 1,330 frames at 1.0× and 1.5×.
   The build confirms the mechanism in Skia's source, A/Bs in-process GL and Vulkan captures (A/A first), times the
   RichTextTable sample at each depth and a TextArea wheel walk in a guarded real window, and reads the matrix once per
   line, not per draw (the prototype made ~206 P/Invokes a frame).
4. **virtuallist-item-rows-follow-their-item** (6 with 1; r7-6 Candidate 5) — `KeepUnchangedRows` hands a let-go row
   back to the index where an equal item now stands, before the template runs: Vesper type-to-find 92.7 → 64.3 KB/key
   (−31 %), rows' render −76 %, unmounts 34.8 → 8.4 a key; UIA 148.4 → 113.9. Vesper keeps zebra parity in the item
   only while zebra is on and memoizes its filtered `Rows()` (CommanderApp.cs:1620, ~7 KB a key). Scaling: a filter,
   insert or stage remakes only rows that enter the window. Junction Changes, Meridian History and the palette adopt
   once their items drop the index (they key automation ids by it).
5. **Palette: row margins + drawn selection** (1 with 7; r7-1 Candidates 1–2) — VirtualList lays a row's margin
   inside its slot, so the palette's rows drop their padding box (CommandPalette.cs:438–457): suite filter 2,000 68.9 →
   56.8 KB (−17.5 %), typing UIA −14.5 %, AT-SPI −13.4 %, Junction palette type+erase −9.5 %; then the list draws the
   selection and hover tint and rows are made unselected: Junction palette Down 32.2 → 14.9 KB (−54 %). Rows still say
   selected (question 7): the list marks the selected composite row's node. New suite row: palette Down with a twin.
   Pixel A/B.
6. **findbar-step-own-part** (6 with 8; r7-8 Candidate 3) — Core's FindBar builds in its own `Part`, so a step and its
   count build the bar, not the view (JunctionApp.FindBar.cs:30 `new(MarkViewDirty)`): Junction diff Enter 87.8 →
   ~36 KB (−59 %; 101 measure misses a step), Meridian response Enter 60.3 → ~14 (−77 %), Vesper reader Enter 69. Suite
   row: a find step beside a 3,000-row list, bar in the view vs its own part.
7. **a11y-structural-refresh-in-place** (7 with 8; r7-7 Candidate 1, r7-8 Candidate 5) — the in-place walk takes
   children added and gone, builds nodes only for new elements and hands the bridge a full diff's order; used for the
   coalesced refresh and for Children-dirty frames (Window.cs:1660; Refresh.cs:252/279; backoff Window.cs:1134).
   Junction Changes 300 Down with UIA: 1.55 trees a key (264 nodes, ~33 KB each), 156 → ~105 KB (−33 %); slow wheel
   1 tree a notch, 51 → ~20 (−60 %); fast wheel 23.4 → ~16; Aperture grid Down with a reader at 100 ms a key 0.99 trees
   a key, a11y 70 % of 111.9 KB. Rebuilding only the changed container was measured too small (−10 %, −2.4 %). Suite
   row `a11y/image grid walk Down, 600 cards, keys 100 ms apart, bridge on`. Medium–large; split if it grows.
8. **Junction** (6/8 with 5; r7-6 Candidates 3, 4, 6; r7-8 Candidates 1, 6; r7-5 junction-leads a) — History's
   detail prefetch waits for the selection to rest (JunctionApp.History.cs:74, JunctionApp.cs:1074): 60 ms held walk
   all threads 1,644 → 29.1 KB a key (−98 %), gen 2 4 → 0 per 100 keys, git 4 → 0 a key; Create MR title builds on
   empty ↔ non-empty only, description on `toolbar.IsStale` (JunctionApp.CreateMergeRequest.cs:323, 329: 256.5 /
   126.3 → ~2 KB a character); issue-list keys write `_composerRevision` (IssueAutocomplete.cs:158–162: 212 → ~34
   KB); the composer writes its revision only when a shown thing changes (JunctionApp.Changes.cs:1206: 13.5 → ~1.2);
   ELEMENTS.md: wire `SelectionChanged` through `IsStale`; a renamed file's old side read at the old path
   (JunctionApp.Highlight.cs:275, colour bug). **(question 4: yes)** Changes' caret drawn by the list (2 rows remade a
   caret key; with a reader ~1 tree a key from the remake; bridge off should fall as History's did).
9. **Vesper Brief** (6; r7-6 Candidate 2, Waiting) — marks and cut in `BriefKeptCell`, out of the Brief state
   (CommanderApp.Views.cs:505, 598): Brief Insert 480.3 → ~35 KB (−93 %; 437 cells made a mark); trace Brief
   type-to-find's 91.8 KB a key (~63 elements made though cells should be handed back).
10. **Meridian** (6/8; r7-6 Candidates 7, 9; r7-8 Candidate 7) — bug: key the assertion stale banner
    (MeridianApp.Chaining.cs:48–58: the first key after a send drops focus, the second goes nowhere); the environment
    prompt's double build; URL typing skips the editor build while Headers, Body or Auth is open, comparing the Params
    and Chain counts and the stale banner (MeridianApp.Requests.cs:338, 448–459: 64.3 → ~7 KB a character); REACTIVITY.md:
    a child that comes and goes ahead of same-type siblings needs a key. **(question 4: yes)** History's drawn
    selection (68.7 KB, 2.5 rows a key → −25…−30 %).
11. **Aperture Home** (6/8; r7-6 Candidate 8, r7-8 Candidate 4) — a Home arrow builds no view, or only the shelf it
    leaves and the one it reaches, cards handed back (ApertureApp.Cursor.cs:117, ApertureApp.Home.cs:84): 64.6–68.1 →
    ~15 KB a key (−78…−95 %; grows with each shelf). Suite row: a cursor walk over 5 shelves of 7 cards. **(question 3:
    yes)** a public kept-elements helper in Core, adopted here first.
12. **syntax-long-line-cap** (5; r7-5 Candidate 4; **(question 1: yes)**) — `LineWalk` (SyntaxHighlighter.cs:441-486)
    tokenizes a long line's first P characters from its start state: tokenizing a line is O(n²) (likely Onigwrap's
    per-search `GetByteCount` over the line); headless a 32k line takes 17 s (JavaScript), 27 s (C#), 0.96 s (JSON); in
    a window it colours 108–4,055 characters for 250 ms of worker time each prefetch.
13. **context-menu-as-menu** (7; r7-7 Needs the user; **(question 2: yes)**) — `ContextMenuElement` in context menus
    and menu-bar menus read as Menu/MenuItem (UIA MenuItem with Invoke; AT-SPI menu, menu item); a Dropdown's popup stays
    a List. No bytes.

Closed from Waiting by the round 7 survey: richtext-table-mid-depth-hump (→ step 3), atspi-kept-tab-retire (→ step 1),
vesper-key-rest-bytes (→ step 1: the shortcut enumerator), palette-per-row-box (→ step 5), context-menu-read-as-list
(→ step 13, question 2), vesper-brief-marks-and-filter-rows (→ steps 4 and 9), meridian-leads (→ step 10),
a11y-textarea-keystroke-tree (fixed by 5dc89b03: 0 trees in 40 keys at 89k characters), vk-startup-preload (Examined).
The junction-leads' find step (→ 6), detail load (→ 8), big-files timing (closed: timing, not a leak), composer and
issue list (→ 8); aperture-leads' Home (→ 11), Down with a reader (→ 7), `Place()` in Junction and Meridian (done).

## Round 8 build order

Every step landed (step 9 measured first, then built as 9b after question 13); the commits are in the
Landed rows for round 8 (moved to this archive at round 10's survey). Moved here at round 9's survey
(2026-11-08).

Ranked by expected win over cost: the round 7 objection first, framework before apps. Each step names the report lines
its brief quotes (`r8-k` = `17-reports/r8-k-<area>.md`).

1. **paint-beginframe-keeps-surface-clip** (2 with 3; r8-2 Review and Candidate 1) — the objection to adc8f61b:
   `SkiaRenderContext.BeginFrame` (SkiaRenderContext.cs:298-317, `RestoreToCount(1)` at :312) runs after the Vulkan
   surface's `BeginFrame` (Window.cs:1856, then :1862) and drops its over-allocation clip (SkiaVulkanRenderSurface.cs:61-72,
   680, 870-883); the cached `_clip` never puts it back. Probe: surface clip 1200×800 at save count 2 → count 1, device
   clip 2400×1600, `ClipBounds` 1601×1068 layout px instead of 800×533. Restore to the save count the surface handed the
   canvas over at (internal `SetCanvas(canvas, baseSaveCount)`; Vulkan passes 2 while it clips); a throwing frame's pushes
   are still undone. Tests: a clipped canvas keeps `DeviceClipBounds` through `BeginFrame`; FrameRobustnessTests pass; the
   VulkanProbe too-narrow-clip check (c17a5401) shows a difference again. Correctness; no time bar expected. Small.
2. **a11y-walk-name-without-string** (7 with 4; r8-7 Candidate 1, r8-4 Candidate 1; folds a11y-walk-unchanged-bytes) —
   the in-place walk's `Compare` (AccessibilityTreeBuilder.Refresh.cs:658, `node.Name != ResolveName(element)`) builds
   every name-from-content string to compare it (`GetContentText`, AccessibilityTreeBuilder.cs:803, 821-844: a
   `StringBuilder` and a string per control named by two or more texts); compare segment by segment instead (prototypes
   `r8-a11y\proto-nameb.patch`, ~40 lines; `r8-dotnet\proto-namecmp.patch`, 49). Junction Changes at 300 files: a walk of
   the unchanged 264-node tree 7.67 → 0.02 KB; caret Down 120 ms apart with tree/UIA/AT-SPI 91.4/94.1/96.3 →
   81.6/84.3/86.5 KB (−10.2…−10.7 %); wheel a notch every 120 ms 22.8/25.4/27.3 → 16.2/18.8/20.7 (−24…−29 %); bridge
   off flat; trees 0, the same diffs and events. Add a suite twin row (composite rows named by 2–3 texts, with a
   reader), check bytes on AOT, rerun the staleness audit. Small, no API or reader change. **(question 11: yes)** adds,
   as its own commit, **a11y-disabled-menu-item** (reader bug, not perf; round 7 step 13): a disabled context-menu or
   menu-bar item is published as enabled because `MakeItemNode` always sets `isEnabled: true`
   (AccessibilityTreeBuilder.cs:558). Fix (r8-7 Waiting): an additive default member `IAccessibleItemSource.ItemIsEnabled(int)`
   (default enabled), `ContextMenuElement` answering `!IsDisabled`, compared in `MatchItems` and the served-item
   providers; small–medium.
3. **Rich text editor blocks** (5; r8-5 Candidates 1–3, Waiting richtext-short-viewport-jitter) — (a) a paragraph keeps
   the layout's exact `TextLine[]` (PipelineTextParagraph.cs:35-47), makes its `TextLineBox[]` on the first `Lines` read,
   `SpansOf` returns an exact array (RichTextEditorElement.Layout.cs:105), and `RichTable.Normalize` makes no closure per
   block (RichTable.cs:97-98): richtext/open 5,000 blocks 3,256.7 → 2,589.2 KB (−20.5 %), resize 656.2 → 543.8
   (−17.1 %), retained with the document open 7.94 → 7.41 MB (−6.7 %); `ParagraphAllocationTests` is rewritten (28 → 0 B
   a line). (b) `BlockLayout` (RichTextEditorElement.Layout.cs:140-176) keeps its table and picture fields in a side object
   made only for cells and pictures and takes a text block's style from its paragraph: on top of (a) open −13.7 %,
   resize −12.9 %, retained −4.7 %. (c) block layouts in a `List` shifted in place (Layout.cs:283-287): richtext/enter in
   5,000 blocks 82.0 → 42.9 KB (−47.7 %). (d) the one-line short-viewport jitter fix (RichTextEditorElement.Render.cs:362-367:
   prefer the top when `caret.Height >= viewport`). Prototypes `r8-text\proto-para2.patch`, `proto-para3.patch`,
   `proto-blocklist.patch`. Internal, no pixel change; each its own commit.
4. **apps-coalesce-landing-builds** (6; r8-6 Candidate 1) — a picture landing posts a build only when none is pending (an
   `Interlocked` flag, as Vesper's `FindRepaint`) at Aperture's `PosterCache` caller (ApertureApp.cs:107) and Vesper's
   `ThumbnailCache` caller (CommanderApp.Views.cs:52); both caches' comments say the caller coalesces (PosterCache.cs:246,
   ThumbnailCache.cs:109). Aperture Home, 36 posters: builds 41 → 16–22, 3,590 → 1,896–2,290 KB (−36…−47 %), at most 8–9
   builds a frame → 2–5; grid, 42 posters: 2,424 → 1,515 (−37 %); Vesper Thumbnails, 160 PNGs: builds 45 → 2–5,
   −40…−46 %, at most 27–28 builds a frame → 1. The same pictures drawn. REACTIVITY.md: a background callback that fires
   once per item posts one build at a time. Small.
5. **Aperture cursor** (6/8; r8-6 Candidates 2 and 5, r8-8 Candidate 1) — (a) the library grid's cursor key moves the
   ring on the live cards through `KeptElements`/`Live` (`MoveRingWithoutBuild`, ApertureApp.Cursor.cs:168): 600 films
   Right 49.4 → 0.3 KB (−99 %), Down 75.7 → 23.2 (−69 %; the rest is rows scrolling in), with UIA 0 trees; focus now
   follows the cursor, as Cursor.cs:17 says it should (today the focused element is empty, the aperture-leads bug). (b)
   Discover the same (`MoveRingWithoutBuild` returns false off Home, Cursor.cs:170; `BuildDiscoverView`, Discover.cs:25,
   the `string.Join` key :77): 334.2/337.6 → ~0.4 KB a key. (c) bug: the Home cursor walks onto another page of its shelf
   and no card shows the ring (1000 px, 4 cards a page: cursors 5–7); turn `_rowPages` to the cursor's page. An Aperture
   cursor test per view.
6. **aperture-home-build-diet** (6; r8-6 Candidate 4) — a Home build with every card kept is 69.6 KB: (a) hand back a
   whole shelf (`KeptElements` keyed by the row) when its heading inputs and its page's cards are unchanged: 69.6 → 30.6
   KB, elements 46 → 4, Home open with landings coalesced 1,897 → 1,583 KB (−17 %); the heading closures capture `row`
   and `all`, so the state must cover what the menu shows. (b) memoize each card's picture `Uri` by item, kind, pixels and
   scale (`JellyfinLibrary.ImageUrl`, JellyfinLibrary.cs:272: 1,136 B a card → 2 B): −20 KB a build more. Medium.
7. **vesper-cursor-no-build** (6; r8-6 Candidate 3) — a plain cursor key builds nothing (`MoveCursor`, CommanderApp.cs:1170):
   Detail sets the mounted list's `SelectedIndex` through its ref and scrolls (17.3 → 2.2 KB, −87 %; UIA 17.7 → 2.6);
   Brief and Thumbnails restyle the two live cells or tiles with `KeptElements.Live` and set `CursorRowRef` (Brief 31.8 →
   0.5, Thumbnails 27.7–31.3 → 0.5, a scrolling 30-key Down walk 57.9 → 1.9; −97…−98 %); build as today on a Shift sweep,
   zebra, a drag hover, an overlay or full shell, a cleared filter or a partner row. Compare names in the partner check
   (`DiffTargetPath` + `IndexOfPath` cost 0.9 KB); trap: `ThumbRow` reads `item.Cursor` (CommanderApp.Views.cs:279) and
   must read the live cursor. Medium.
8. **apps-meridian-history-archive-part** (6/8; r8-8 Candidate 2; round 7 step 10's Left open) — a History key moves the
   list's selection through its ref and builds only the archived-send panel as its own `Part` (MeridianApp.History.cs:188-191;
   `BuildHistoryRealView` is 40.7 KB a call: archive 14.9, list 3.2, filter bar and footer ~22.6): Down 52.8 → ~24 KB
   (−55 %), History search typing ~−30 %. Medium.
9. **paint-meridian-history-faded-row-layers** (2; r8-2 Candidate 2) — measure first: `row.Opacity(0.6)` on sends older
   than today (MeridianApp.History.cs:382) makes every visible row a bounded SaveLayer (ElementRenderer.cs:71-85), 29 a
   frame on Down, wheel and hover (~59 render passes). Time a real GL and Vulkan History wheel frame (guarded window)
   with and without the layers. If they are ≥ 5 % of the frame, ask the user about the pixels (glyph edges ±1–2/255, the
   chip text over its tint); otherwise record it as examined. **(user, only if it clears 5 %)**

Closed from Waiting by the round 8 survey: a11y-walk-unchanged-bytes (→ step 2: the joined names), richtext-short-viewport-jitter
(→ step 3), junction-tags-test-flake (29 tests × 6 under load, 0 failures; round 7's two full suites and CI green since
c459c89a), vesper-coalesce-markdirty (dropped by experts 6 and 8: no double), runtime-element-layout-state phase 2 and
layout-patch-keeps-layout-dropdown-expander (Examined), the held-selection suite scenario (pinned by
`CommitPrefetchTests.AHeldArrow_LoadsOnlyTheCommitItStopsOn`), junction-leads' `ChangesView` lists (66c594aa) and big
files' gen 2 (Examined), aperture-leads' Discover and the grid cursor's focus (→ step 5), junction-changes-leads' perf
parts (Examined). After the survey: a11y-disabled-menu-item (→ step 2, question 11 yes).

## Round 9 build order

Every step landed (step 13 measured first, then built as 13b after questions 20–22; 14 then 14c after
question 23; 15 in part, then 15b after question 25; 16 taken ahead of step 3); the commits are in the
Landed rows for round 9 (moved to this archive at round 11's survey). Moved here at round 10's survey
(2026-11-09).

Ranked by expected win over cost: the review objections first, framework before apps. Each step names the report
lines its brief quotes (`r9-k` = `17-reports/r9-k-<area>.md`).

1. **apps-aperture-grid-columns-keep-cards** (6; r9-1 Review and Candidate 1, r9-8 Review and Candidate 3) — the
   objection to 254e84c1: `GridRow` hands a card back only into the row with its old key (`TryKeep(..., place: key)`,
   ApertureApp.Library.cs:396); round 7's `GridCards.TakeBack` handed it into any row while its old row was still under
   the list. Prototype `place: null` (r9-1 `probe-r9.patch`, `PROBE_GRIDPLACE`): resize walk 14.1 → 5.4 KB a step
   (round 8: 6.1), a step across a column change 236.1 → 63.0 KB (−73 %), elements 249 → 58, text measures 110 →
   14.5; expert 8's AOT walk `library-resize-4px` 6.5 → ~3.7 KB (bisect ecc48f87 3.6, 254e84c1 6.9). Check ring, focus
   and pixels across a column change plus 254e84c1's 7 scenes; add a suite row (kept grid, column change). Small, app.
2. **paint-label-lines-cull** (2; r9-2 Review and Candidate 1) — `SkiaRenderContext.DrawText` (both overloads,
   SkiaRenderContext.cs:815/861) skips lines wholly outside `Canvas.LocalClipBounds` with `DrawParagraph`'s line-height
   slack (:924-935), reading the clip only for labels of more than one line. Meridian Request tab, 89k-character body
   (prototype `PROBE_TEXTCULL`): wheel runs a frame 1,903 → 194 (−90 %); opening the tab render 538.5 → 13.8 KB, step
   3,783 → 3,258 KB (−14 %); pixels identical (A/A control); suite unchanged. Add a suite row (wheel over a 2,000-line
   plain label in a ScrollView). Small, framework, no API or pixel change.
3. **dotnet-hover-holds-removed-view** (4 with 1/6; r9-4 Candidate 2; **question 14: re-hit-test**) —
   `Window._lastHoveredElement` (Window.cs:27/2168) and `PointerState._hoveredElement` (PointerState.cs:16) keep a view
   a build removed alive until the pointer moves: Meridian with an imported spec, pointer at rest, 471 KB of 4.9 MB (50
   endpoints), 4.0 of 12.3 MB (500), 15.5 of 38.3 MB (2,000). After a frame's reconcile, when the hovered element is no
   longer hosted, re-hit-test at the last pointer position (as the drop fix does), firing leave/enter, so the element
   now under a still pointer shows its hover style. Test retention (weak reference) and the hover events. Small, Core.
4. **layout-group-drag-label-list** (1; r9-1 Review b0ae053b and Candidate 2) — `CollectGroupLabels` (Window.cs:2869)
   reuses one scratch list; optionally walks from the drag's scroll view, not the root. Vesper viewer, 20,000-line log
   (290 elements, 37 labels): a drag move 1.2 → 0.0 KB (`PROBE_GROUPLIST`), a frame held past the edge 3.7 → 2.6 KB
   (−30 %); callers `UpdateGroupDrag:2781`, `TickSelectionEdgeScroll:2852`. Add suite row `text/selectable viewer drag
   select`. Small, framework.
5. **a11y-patch-diff-lent** (7; r9-7 Candidate 1) — the window keeps one `TreeDiff` and lends it for patches
   (`TryPatchA11y`, Window.cs:963; the walk's patch and structural diff, :1204/1213) to bridges that let go of it when
   the call returns (UIA and AT-SPI, an internal marker); `HeadlessAccessibilityBridge` keeps `Diffs`, so it and any
   other bridge still get fresh ones. Prototype (`apply-proto-patchdiff.py`, ~280 B a patch): suite `a11y/type in
   TextInput` UIA/AT-SPI 1.3 → 1.0 (−23 %), `click checkbox in 500 rows` UIA 0.8 → 0.5 (−38 %), AT-SPI 0.7 → 0.4
   (−43 %); Meridian prompt typing −15 %, Backspace −26…−28 %, Vesper Detail cursor −9…−12 %; trees 0, staleness equal.
   Rerun the audit. Small, no API or reader change.
6. **text-textarea-mono-ascii-breaks-by-count** (5; r9-5 Candidate 1; **question 16: covered by round 4's approval**) —
   a wrapped row of printable ASCII in a proven monospace face breaks at n = floor(width / advance), then walks back to
   the last space as the search does; falls back to the search within the proof's rounding of a multiple of the
   advance; per row, the first n + 1 characters must be printable ASCII (`WrapLine` → `FindLineBreak`,
   TextAreaElement.cs:814-1139; prototype `proto-wrap-by-count.patch`). Cold open, KB: Meridian 1 MB HTML 8,271.6 →
   330.2 (−96 %), pretty −94 %, 1 MB JSON −74 % (warm −97 %), Junction 1 MB minified bundle 63,637.5 → 360.5
   (−99.4 %), TODO.md −25 %; rows identical to the measured path at every width (13 corpora, up to 7.0 M rows). Guard
   n ≥ 1 and a finite width (the prototype throws on NaN). Add suite row `text/open a minified file in a monospace
   TextArea`. Small, internal.
7. **GL and Vulkan: resize posts and the interop check** (3; r9-3 Candidates 1 and 2) — (a)
   **gl-vk-live-resize-stuck-post**: `RenderLiveResizeFrame` draws a clean frame on every live-resize event while the
   main-thread queue is non-empty (Application.cs:573, :583-586), so a post that can't run until the drag ends (the
   web view's placement flush, WebViewElement.cs:198-202, or any continuation) redraws the same picture every SDL tick:
   a held edge 64–65 frames a second → 0–1, a drag step 2 frames → 1; draw for posted work only when something was
   posted since the last such frame. (b) **vk-interop-check-allocates**: `SdlVulkanHost.TryEnableInterop`
   (SdlVulkanHost.Interop.cs:143-188) makes its lambda's closure (24 B) on every call, the cached return included, and
   `SupportsExternalGL` calls it on every GPU-source draw (SkiaRenderContext.cs:1484, :1693; Window.cs:1580): Vulkan
   8-bit and F16 24 B → 0 a frame with a web view or a video on screen. Guarded real windows (probe host `r9-gl-vulkan\host`).
   Small, no API or pixel change; each its own commit.
8. **Meridian typing builds nothing + Windows keyring memo** (6 with 4; r9-6 Candidate 1, r9-4 Candidates 1 and 4,
   r9-8 Candidate 2; **question 15: yes**) — (a) an Environments value cell (MeridianApp.Environments.cs:341:
   `doc.SetValue(key, v); MarkViewDirty()`) builds only when `doc.Edited` flips: 3 × 12 312.3 → 2.3 KB a key, 3 × 40
   842.9 → 5.4, 5 × 40 1,167.2 → 5.4, keyring reads 10–36 → 0; a header value (Requests.cs:573-578) and the body
   (:678-683) with the URL box's check (870635f0): 65.4 → 2.2, 59.4 → 3.9. (b) `WindowsCredentialKeyring`
   (Keyring.cs:119-133) gets the `KeyringMemo` Linux and macOS have (SecretServiceKeyring.cs:106): 22–66 `CredReadW` a
   key and ~59 a frame dragging the response pane with the Request tab → 0 after the first build. Prototype
   `r9-reactivity\final9.patch` (`R9_ENVFIX`). Small, app; each its own commit.
9. **apps-meridian-tree-rows-kept** (6; r9-6 Review 84d4998c and Candidate 2) — the tree part hands back unchanged
   request rows with `KeptElements`, keyed by path; state: method, display name, active, dirty, first produces entry,
   uses count, depth, display scale. A full build at 25 requests 321.1 → 153.6 KB (−52 %), 200 requests 1,579.2 → 236.1
   (−85 %), elements 1,399 → 199; a toast 654.5 → 315.8 KB; removes the 84d4998c cost (+42…+51 %). Prototype
   `R9_TREEKEEP`. Medium, app.
10. **vesper-brief-scroll-before-build** (6/1; r9-1 Waiting re-rank, r9-6 Candidate 3; was brief-columns-lag-a-key) — a
    Brief key that scrolls sets the scroll before its build (`ScrollBriefToCursor` in `MoveCursor` before
    `MarkViewDirty`; `BriefGeometry` reads `ScrollOffsetX`, Views.cs:612; `OnAfterBuild` scrolls, CommanderApp.cs:842).
    Down ×402: builds 29 → 18 (−38 %), 14.0 → 11.2 KB a key (−20 %); PageDown: blank columns in view after 5 of 6 keys
    → 0. Prototypes `PROBE_BRIEFSCROLL` (r9-1), `R9_BRIEFFIX` (r9-6). Small, app; bug fix.
11. **Meridian discovery at scale** (6 with 4; r9-6 Candidate 4, r9-8 Candidate 1, r9-4 Candidate 3 (a)–(c)) — (a) a map
    row's click (`MarkDirty`, MeridianApp.Discovery.cs:412; every row in a ScrollView, :344-364) moves the selection
    and builds the view only, handing back unchanged rows (`KeptElements` by `endpoint.Key`, or a VirtualList): 600
    endpoints 2,903 KB a click, 60 → ~340 KB (~4.4 KB a row); expected ≥ −80…−95 %. (b) the spill file is parsed from
    bytes (`JsonDocument.Parse(ReadOnlyMemory<byte>)`, no `File.ReadAllText`): 2.0 / 8.0 MB left in `ArrayPool.Shared`
    at 500 / 2,000 operations → 0. (c) `ApiMap.Record`/`SaveMap` per send (97–396 KB, 272–1,106 KB) only if (a) lands.
    Medium, app.
12. **webview-hidden-keeps-interop** (3; r9-3 Candidate 3) — a hidden web view releases its D3D11 interop texture, its
    `WGL_NV_DX_interop2` registration (VisualCapture.cs:343-398) and the sink's GL texture in a frame with the context
    current, and restarts the capture when shown: hidden 90.7 → 68.4 MB GPU (−25 %; Vulkan 146.5 → 124.2), ~−29 MB with
    the sink's texture. Medium. Question 17 answered: Meridian also disposes a preview hidden for about 60 s (all 45.4
    MB and the 6 `msedgewebview2` processes), as its own commit; the release covers that minute.
13. **Faded images and rows in Vesper** (2; r9-2 Candidates 2 and 3) — measure first, as round 8 step 9: Vesper's cut
    icons (`icon.Opacity = 0.45f`, CommanderApp.Pane.cs:991, Views.cs:666) are 26.6 (Detail) / 61 (Brief) / 29.5
    (Thumbnails, whole tiles, Views.cs:419) layers a frame, Sync's Equal rows (Sync.cs:313, `row.Opacity = 0.55f`)
    20–26 with "Show equal" on. Time real GL and Vulkan frames with and without the layers (prototype `PROBE_IMGFADE`:
    an `ImageElement` fades itself, ≤2/255 on icons). If ≥ 5 % of the frame, ask the user about the pixels (framework
    image fade; Vesper fading row and tile colours); otherwise record it as examined. **(user, only if it clears 5 %)**
14. **apps-tokenize-per-line-bytes** (5; r9-8 Candidate 5) — profile first: `SyntaxHighlighter.TokenizeLines` allocates
    ~5 KB a line (JSON 1,993 lines 9,863 KB a call, XML 5.05 KB a line) and 14.6 KB a line for HTML (3,641 lines 53,182
    KB; one line 2,680 KB); a pretty toggle on that HTML is 56,145 KB all threads, 34 gen-0 and 4 gen-1 GCs over 20
    toggles. Keep a change only if the bytes are in HultUI.Syntax (not TextMateSharp) and fall ≥ 10 %; else record it.
15. **Reader focus in Vesper and Meridian** (7; r9-7 Needs the user; **question 19: in the app**) — not perf. (a)
    vesper-reader-focus: Vesper's focused pane is a Box with no role or name, so `IsSemantic` drops it
    (AccessibilityTreeBuilder.cs:717; CommanderApp.Pane.cs:177) and every focus move tells a reader "focus on nothing";
    give the pane a role and name, and the cursor's Brief cell or thumbnail tile `AccessibleSelected` set with the
    `Restyle` call (a patch, 0 trees a key). (b) meridian-focus-lost (from Waiting): the new-request prompt's Escape
    puts focus back on "New request"; the Request tab's "reveal" keeps focus where a keyboard user expects it; History
    walks with an element focused. Check 0 trees a key and the audit. Small, app.
16. **frame-restore-keeps-no-sysmenu** (3, correctness; found by the user's Snap Layouts hover, 2026-11-08; **taken
    next, ahead of step 3**) — a custom-frame window **restored from maximized gets `WS_SYSMENU` back** (style 16C70000
    → 16CF0000) and nothing strips it again: our code only clears it in `Install` (WindowsCustomFrame.cs:188-190) and
    lends it in `ShowSystemMenu` (:581-591), so SDL's restore path rewrites the style. With `WS_SYSMENU`, Windows
    validates the Snap Layouts flyout against the standard caption band (memory `snap-layouts-caption-band`: 45 px at
    150 %, ~31 at 100 %), so a pointer entering the maximize button from below misses on both monitors (button 60 / 40
    px) and stays broken for the window's life. Found with the user's hand checks in Meridian and Vesper: a fresh
    window works and keeps working across monitors (read: no `WS_SYSMENU`, `HTMAXBUTTON` over the whole button, probe
    `r9-snap\hitcol.ps1`); maximize alone is fine; restore breaks it. Clearing `WS_SYSMENU` from outside
    (`r9-snap\strip.ps1`: SetWindowLongPtr + SWP_FRAMECHANGED) made the whole button arm the flyout again (the user).
    Fix: the frame's WndProc answers `WM_STYLECHANGING` (GWL_STYLE) by clearing `WS_SYSMENU` from `styleNew` unless
    `ShowSystemMenu` has lent it. Test (UiTests, guarded real window): after maximize, restore, full screen and back,
    and a monitor move, the style has no `WS_SYSMENU` (fails under a reverse edit); Alt+Space still opens the system
    menu. Synthetic cursor moves don't open the flyout on an inactive window (probes `r9-snap\flyout.ps1`,
    `diff3.ps1`), so the user hovers by hand at the end. Small, framework.

Closed from Waiting by the round 9 survey: brief-columns-lag-a-key (→ step 10), aperture-leads (toasts measured →
apps-toast-gone-view-only; grid Down is the row of cards scrolling in, 26–29 KB a key, which has to be made; Discover's
Down walking a shelf's pages is a UX note), junction-leads' old-side state convergence (Examined).

## Round 10 build order

Every step landed but step 14 (measured and declined, 67185c81); 13b and 15b were added during the round
(15b after question 36). The commits are in the Landed rows for round 10 (moved to this archive at round
12's survey). Moved here at round 11's survey (2026-11-11).

Ranked by expected win over cost: the review objections first, then retention, then the biggest app wins. Each step
names the report lines its brief quotes (`r10-k` = `17-reports/r10-k-<area>.md`).

1. **a11y-selected-button-patch** (7; r10-7 Review and Candidate 1) — the objection to 94c50951 with b9f8138d: mark a
   selected state in place for a Button that says selected or not before and after, as for a ListItem (the clause at
   the observer, Window.cs:4711; prototype `element.Role is ListItem or Button`, `apply-buttonsel.py`). Meridian map
   click KB (off / tree / UIA / AT-SPI): 60 endpoints 58.1 / 92.3 / 92.7 / 92.8 → 58.1 / 58.3 / 58.4 / 58.6; 600
   81.5 / 343.6 / … → 81.5 / 81.8 / …; 2,000 120.8 / 973.5 / 973.9 / 974.0 → 120.8 / 121.0 / 121.1 / 121.3; trees 1
   → 0; events identical. Update `A11yLeafPatchTests` "selected, not an item" (they pin today's rule). Small, no API.
2. **Views held after they leave** (4; r10-4 Review 622cd1dd and Candidates 1–2) — (a)
   **dotnet-kept-elements-hold-weakly**: `KeptElements` holds live elements weakly (an internal `IRef` over
   `WeakReference<Element>` that PatchFrom retargets, internal `WithRef(IRef)`): Meridian Requests → History at 200
   requests 1,350 of 5,770 KB freed (−23.4 %), 25 requests −5.2 %. (b) **apps-refs-hold-last-view**: apps empty their
   `Ref` fields and scratch lists in builds that don't show that view — Meridian `_respTabRef`/`_responseBodyRef`/
   `_urlRef` (+118…+141 KB), Aperture Home `_homeShelfCards`/`_homeShelfRows`/`_homeCards` (−11…−17 %), Vesper
   `_cursorRowL`/`_briefScrollL`/`_briefCellsL` (−6 %), Aperture `_gridList` (−6 %, keep its height as a float). Weak
   reference tests; a guideline (a `Ref` into a view keeps the whole view). Small; each its own commit. **Question 31
   (recommended no) leaves `Ref<T>` as it is.**
3. **layout-wheel-latch-holds-removed-view** (1; r10-1 Candidate 1) — `WheelGesture._latched` (PointerEvents.cs:197)
   holds the last latched scroller until the next wheel anywhere; release it at the end of a frame that changed the
   tree when the scroller is no longer shown (`NoteStructureForHover`, Window.cs:3150, before its no-hover early
   return; also an overlay closing with the latched scroller). Meridian map wheeled then left, heap after full GCs: 60
   endpoints 1,125 → 844 KB, 600 4,317 → 1,819 (−58 %), 2,000 14,287 → 6,056 (−58 %); prototype
   `proto-wheel-latch-gesture.patch`. Weak-reference test; latching tests still pass. Small, framework, no API.
4. **apps-meridian-runner-rail-reads-every-request** (6/8; r10-8 Candidate 2) — the Runner rail counts from the
   scanned tree instead of reading and parsing every `.req` file three times a build (`ScopeRequestsCountFor`,
   Runner.cs:156/160/181/234-241): rail 7,926 → 36 KB a build; a run of 50 121,536 → 18,969 KB (−84 %), 200 1,783,390
   → 189,255 KB (−89 %), GCs 107/17/2 → 11–12/1–2/1. Then keep result rows (one new row a result; ~−99 % estimated).
   Measure the Chain subtab's `AnalyzeAllRequests` (Chaining.cs:239, 316-333) and fix it the same way if it clears a
   bar. Edge: an unreadable request file is counted but still not run. Small–medium, app.
5. **App typing and toasts that build nothing** (6; r10-6 Candidate 1, Waiting re-rank apps-toast-gone-view-only) —
   (a) Junction's prompt (`JunctionApp.Dialog.cs:153/205`) and rebase reword (`Rebase.cs:548`), Aperture's issue reply
   (`ApertureApp.Issues.cs:416`, builds only when "empty" flips) and report message (`Report.cs:187`) build nothing a
   character; Junction's repo modal path (`RepoModalView.cs:187`) and MR list filter (`MergeRequests.cs:385`) build
   the view only. Junction prompt over Changes 194.4 → 1.4 KB a character, History 154.8 → 0.6; Aperture reply 135.1 →
   2.3. (b) a toast's going-away build is view-only (`ToastHost(() => IsShowing ? MarkDirty() : MarkViewDirty())`,
   Junction, Aperture, Meridian): Junction 366.3 → 227.4 KB (−38 %), Aperture −39 %, Meridian −21…−23 %. (c) **bug,
   question 27 (a)**: Aperture's `browse.back` skips Backspace when the target is a `TextInput` or `TextArea`
   (ApertureApp.cs:554; Search and the issue reply went back a page on Backspace since af1546ff). Small, app; each its
   own commit.
6. **text-textarea-cluster-walk-whole-line** (5; r10-5 Candidate 1) — `WrapLine` finds cluster ends only for rows that
   fall to `FindLineBreak`, from a known boundary before the row, not the whole hard line (`ClusterEnds`,
   TextAreaElement.cs:818, :646). Typing into a one-line 89k body with one emoji 1,216.8 → ~191 KB a key (−84 %);
   opening a 1 MB one-line bundle with an emoji 16,724.9 → ~327 KB (−98 %); docfx index.json ~−50 %. Rows identical
   (the `rows` corpora with an emoji or mark inserted, current walk as reference). Add a suite row ("input/type in a
   one-line JSON body with an emoji"). Small–medium, internal.
7. **apps-vesper-sync-cursor-rebuilds-rows** (6; r10-8 Candidate 1; **question 29: yes, reveal**) — Sync's rows get their
   index from the loop, not `VisibleSyncRows().IndexOf(r)` (CommanderApp.Sync.cs:349, :92: O(rows²)): 300 files 2,568.6
   → 1,715.9 KB a key (−33 %); then rows kept (`KeptElements` by path; state selected and direction) and Down/Up without
   a build: ~−95 %. Then the cursor reveal (approved): Sync scrolls to keep the cursor in view. Add the suite row "a cursor key over a plain 200-row list
   rebuilt through the root" with a kept-rows twin. Small + medium, app.
8. **Junction builds less** (6; r10-6 Candidates 2 and 4) — (a) **apps-junction-diff-rows-keep-width**: leave
   `codeWidth` out of the diff's height shape when it neither wraps nor shows a review (`JunctionApp.Diff.cs:519`,
   `InvalidateRows` :525): split drag 159.7 → 42.4 KB a move (−73 %), resize 32.8 → 21.0 KB a step (−36 %); pixel A/B
   at several widths. (b) **apps-junction-view-only-clicks**: `MarkViewDirty` where the chrome reads nothing changed
   (Staging.cs:56/69/72, Dialog.cs:68/82, JunctionApp.cs:1262, :1549–1589, :438/441; also the Escape that clears the MR
   filter, MergeRequests.cs:872, left by step 5): −118.6 KB a click by the part buckets; only sites shown view-only. Small, app; each its own commit.
9. **a11y-focus-find-down** (7; r10-7 Candidate 3) — `MoveA11yFocus` (Window.cs:864) finds the old and new focused
   nodes with `FindNodeDown` (:1046) instead of `FindNodes` over the whole tree (:1318), the whole-tree walk kept as a
   fallback; also `NotifyPendingA11yFocus` and `Announce`'s `FindA11yNode`. Meridian Tab at 2,000 endpoints 6,072 →
   ~58 visits. Scaling only; time it on a reader-on suite row. Small, no behaviour change.
10. **a11y-container-name-in-place** (7; r10-7 Candidate 2) — a node with children takes its own Name/Description
    change in place (the observer, Window.cs:4672; the walk, AccessibilityTreeBuilder.Refresh.cs:237; UIA `UpdateFrom`,
    AT-SPI `Refresh` keyed by ElementId). Vesper navigation with a reader, KB tree/UIA/AT-SPI: Detail 1,000 files 453.2
    / 541.4 / 674.8 → ~322.4 / 410.7 / 544.0 (−19…−29 %), Brief 60 −10…−12 %; also 60 of Junction's 61 audit
    fallbacks. Rerun the audit. Medium, no API or reader change.
11. **apps-meridian-map-virtual-list** (6 with 7; r10-1 Candidate 2) — Discovery's map as a `VirtualList` instead of a
    ScrollView over every row (MeridianApp.Discovery.cs:524–525): at 600 endpoints hit visits a hover move 617.5 → ~30,
    culls a frame 579 → ~30, the map's elements 2,498 → ~100 KB (−58 % of the heap with the map shown). Kept rows move
    into the row template; headings need `RowHeights`; a reader must still hear every row (item nodes; check with the
    audit). Medium, app.
12. **syntax-markdown-loads-every-grammar** (5; r10-5 Candidate 2; **question 30: route (c)**) — the first Markdown,
    Ruby, shell or F# file keeps ~29 MB of every embedded grammar until `SetTheme` (.md +29,444 KB, first call 82,868 KB
    allocated). Route (c), approved: load per text only the fence languages it names (scan fence info strings and
    HTML blocks); tokens equal on round 7 step 12's corpus. No TextMateSharp fork. Medium–large, no API.
13. **apps-pane-drag-sets-size** (6; r10-6 Candidate 3; absorbs Waiting apps-meridian-response-drag-build) — while a
    `PaneSplitter` drag runs, set the live pane's size through a `Ref` and `MarkLayoutDirty()`, build once on release:
    Meridian 2,000-line body 38.9 → 2.5 KB a move (−94 %), Junction Changes split 42.4 → 2.3 (after step 8). Mid-drag
    full-build equality check (Junction's `_diffPan.ViewportWidth`, Meridian's `SetMax`). **Question 32 (no) keeps it
    app-only.** Also (bug, pre-existing, found in step 8): the diff pan's viewport and scrollbar thumb update only on a
    build, and a resize often builds nothing; at start the viewport is the 1298 px window guess against ~700 px on screen,
    so the wheel stops at 361 of ~960 px sideways. Have the pan's viewport follow layout. Small–medium, a drag: rank low
    (the pan bug is worth it alone).
13b. **junction-view-only-tests-settle** (6, tests; found in step 13) — this round's new Junction tests
    `ChromePartTests.AFolderOrFilterCharacter…` (step 5) and `ChromePartTests.ViewOnlyClicks_BuildTheViewAndNoChrome`
    (step 8) fail about 1 run in 4 (also on 8a74a6e0): a file-watcher rebuild (`OnExternalChange` → `Rerender`) lands inside
    the test's "view only" window because `HostedOnGitLab` (ChromePartTests.cs:1022) waits only for the GitLab mark. Add a
    settle step (wait until the watcher's initial change is drained, or count only builds the test caused) so the counts
    are exact under load; 20 runs under a loaded machine with 0 failures. Also look at the known flake
    `ReviewTests.TheKeyboardReachesTheCommentAgain` (memory ci-red-findings) if the same cause. Small, tests only.
15b. **vesper-brief-return-offset** (1 with 6; question 36 (b), 2026-11-11) — Brief comes back from Detail, Thumbnails
    or the viewer/diff/sync at the position it was left at, with its columns made for that offset: a ScrollView applies
    an offset set before its first layout once it has laid out (a fix to the existing setter, no new API), and Brief
    builds its columns for the restored offset (no blank column, no extra build where none is needed). Small, framework +
    app.
14. **paint-text-lines-seek** (2; r10-2 Candidate 1; r10-5 Examined says under the time bar) — measure first: binary
    search for the first line the clip reaches in `DrawText` and `DrawParagraph`, only for labels of ~32 lines or more
    (prototype `PROBE_LINESEEK`): the 2,000-line row 1,999 → 60 line visits a step. Keep only if `step-ab.ps1` shows
    ≥ 5 % on `text/wheel over a 2,000-line plain label in a ScrollView`; else record it as examined. Small, no API.
15. **vesper-brief-scrollbar-columns** (1 with 6; r10-1 Waiting re-rank; **question 28 (a): public API approved**) —
    bug: Brief shows blank columns when scrolled with its scrollbar (the bar sets the offset with no `ScrollEvent`,
    Scrollbar.cs:161/190; Brief makes columns only on one, CommanderApp.Views.cs:586). ScrollView tells listeners when
    the user scrolls with the bar or by autoscroll (a new public callback or event; a scroll set from code still raises
    nothing; existing `ScrollEvent` listeners unchanged); Brief listens beside `ScrollEvent`. Test: a track click and a
    thumb drag over 400 files leave 0 blank columns (r10-1's `vbar` walk: 4 of 4 and 7 of 8 today). Docs (ELEMENTS.md,
    the scroll section); docfx 0 warnings. Also (found in step 2, pre-existing at 70db2ad1): going back to Brief from
    Detail is blank until a key — the new scroll view opens at offset 0 while its columns are made at the old offset.
    Small, framework + app.

Closed from Waiting by the round 10 survey: apps-toast-gone-view-only (→ step 5), apps-meridian-response-drag-build
(→ step 13, now 38.9–39.2 KB a move), vesper-brief-filter-clear-reveal's scrollbar half (→ question 28; the
filter-clear half stays).

## Round 11 build order

Step 0 (the .NET 11 upgrade) went first; steps 1–12 landed (step 1 (c) measured and declined, 526e5da2); steps
13 and 14 were measured with nothing to change. The commits are in the Landed rows for round 11 (moved to this
archive at round 13's survey). Moved here at round 12's survey (2026-11-12).

Ranked by expected win over cost: the review objections first, then the tests CI needs before the release, then
scaling and retention, then app wins, then the approved non-perf steps. Each step names the report lines its brief
quotes (`r11-k` = `17-reports/r11-k-<area>.md`).

1. **AOT text lookups** (5, with 4; r11-5 Candidates 1–3, r11-4 Review and Candidate 1; closes Waiting
   dotnet11-aot-textarea-long-document) — the objection to cda5e66b: ILCompiler 11.0.0 no longer devirtualizes
   `IAlternateEqualityComparer` in `Dictionary.AlternateLookup.FindValue`, so the word shape cache (MeasurementCache.cs
   :50–72, :191) makes 2 `RhpInterfaceDispatch` calls and out-of-line `GetHashCode`/`Equals` a lookup (AOT
   micro-probe 15.3 → 26.6 ns; 38,036 lookups a step × 12.2 ns = 0.46 ms of `text/open a long document`'s +0.52 ms;
   sample share of the lookup cluster 12.2 → 20.0 %). (a) **text-word-cache-own-table**: its own chained table with an
   index-linked LRU, LruCache's rules kept (8,192 entries, 4 MB bound, half the bound per entry, least recently used out,
   Put replaces): prototype `r11-text\proto-words-only.patch` open −27 %, resize −23 %, rich text/wrap/ellipsis/labels
   −6…−17 %, 42 rows none slower; ~124 → 52 B bookkeeping a word. The width cache the same way only if it costs nothing
   extra (595 lookups a step, ~7 µs). (b) **text-itemize-extends-below-marks**: `FontItemizer.Extends` (FontItemizer.cs
   :165, or before the call at :85) returns false below U+0300 without `GetUnicodeCategory` (13.9 % of the line walk;
   identical results, test over U+0000–U+02FF): open −7 %. (c) **text-itemize-primary-glyph-per-char**, measure first:
   `primaryFont.HasGlyph` per character in Itemize is 8.5 % of the walk after (a)+(b); keep only if it clears a bar.
   Corpora 48k/240k unchanged; tests for eviction order, weight bound, re-put, span equals string, growth, slot reuse;
   `step-ab.ps1 -Runtime Jit,Aot`. Medium-small, no API.
2. **a11y-item-rows-offscreen-label** (7; r11-7 Review and Candidate) **(question 38: yes)** — the objection to
   20a35489: in `VirtualListElement.KeepUnchangedRows`, an item whose label a reader was given and that no longer equals
   the item at its index asks the frame's in-place walk. Meridian, an observed endpoint seen again off screen: stale
   frames 90 → 0 (1 in-place walk, 0 trees); on screen unchanged; audit STALE 1 → 0, walks +6/+46/0, 0 mismatches; 0 B
   without a reader. Prototype `r11-a11y\apply-proto2.py` (6 lines); run Junction's audit too (19 lists use
   `RenderWith`). Small, no API.
3. **Tests that fail by clock or order** (4 with 3 and 8; each its own commit; r11-4 Waiting
   meridian-stalled-timeout-early, r11-3 Waiting uitests-liveresize-order and uitests-workareas-before-dpi-aware, r11-8
   Waiting meridian-history-test-midnight) — needed before the release (2-core CI). (a) HttpEngineTests.cs:207 allows one
   clock-interrupt step: `>= 400 ms − 17 ms`, with the reason (TimerQueue counts on the interrupt clock, 15.625 ms steps;
   the 388/399 ms failures; .NET 10 failed the same way). (b) `GpuImageSourceGLTests` (GpuImageSourceGLTests.cs:28–30)
   lets its image go (`image.Source = null` in a `finally`), and the two LiveResizeFrameTests assert
   `!GpuFrameSink.MaySignalOnlyByPosting` first (5/7 → 7/7 in one run); the four early `WorkAreas()` reads set the thread
   per-monitor aware first (WindowPlacementTests.cs:29, :52, WindowStateActivationTests.cs:65,
   CustomFrameSystemMenuTests.cs:47). (c) Meridian's History reads `_app.Time.GetLocalNow()` (11 `DateTimeOffset.Now`
   sites in MeridianApp.History.cs) and its tests set noon (HistoryTests :356–384, :411, :468, :547, :601; PartTests:42;
   ReaderFocusTests:122). Small.
4. **layout-scroll-forced-height-measure** (1; r11-1 Candidate; the measure half of Waiting
   virtuallist-selection-relayout) — a column with `OverflowY == Scroll` measured at a forced height takes its unforced
   measurement at the same width with the height applied (`LayoutEngine.MeasureSize`, ~10 lines; not grids, percentage
   or min/max heights, aspect ratios), so the 4-slot `MeasureCache` stops thrashing (the map list sees 4 widths × 4 forced
   heights a click). MeasureSize a map click 869 → 245 (60 endpoints), 941 → 257 (600), 943.9 → 259.9 (2,000); rows
   flex-measured 912 → 152; Junction commit Down 85.5 → 17.3, branches 97.5 → 46.3, files search 518.8 → 261.8; Vesper
   same-names 141.3 → 81.4; ~60 suite rows fewer, ~10 rise by 1–2; 0 B; pixel and geometry hashes identical; Core 5,078
   and Headless 1,553 pass. The layout-change audit across all suites (with Waiting layout-audit-padding-border's padding
   and border compare and layout-virtuallist-spacer-stale's spacer check), a count test, the sideways mirror case
   checked. Prototype `r11-layout\proto-scroll-forced-height.cs.txt`. Time by step-ab (the map click was JIT +14 % after
   round 10 step 11). Small, no API.
5. **apps-refs-hold-last-view-rest** (4; r11-4 Candidate 2; closes Waiting apps-refs-hold-last-view (unmeasured
   holders)) — Aperture `_cursorCard` (ApertureApp.Cursor.cs:40/212): Library 600 → Settings −265 KB (−6.0 %), Home
   5×20 → Settings −264 KB (−6.6 %); Meridian `_historyListRef` with `_historyFieldRef` and `_historyArchiveRef` (all
   three, or 0 is freed): History → Requests −289 KB (−6.1 %) at 200 sends, −238 KB (−4.7 %) at 2,000; Vesper
   `_thumbVListL/R` (keep the height as a float): −274 KB (−4.3 %) at 400 files. Weak-reference tests; each app its own
   commit. Small, app.
6. **apps-meridian-body-formatted-again** (8 with 6, 4 for retention; r11-8 Candidate) **(question 39: yes, the last 4)** — keep
   the last few finished response views by (tab, response, mode) instead of one job slot (`_respJob`,
   MeridianApp.Response.cs:461–505). Switch back to an HTML tab 51,016 KB on all threads (316 on the UI thread) →
   ~200–316; XML 10,864, JSON 6,252 → the same; pretty HTML toggle 52,125 KB; GCs over 20 switches 35/8/2 → ~0; Part
   builds 3 → 1. Kept views 0.4–1.3 MB each (pretty HTML 1,265 KB), bounded LRU (4 suggested). Small–medium, app.
7. **reactivity-meridian-map-list-draws-selection** (6; r11-6 Candidate; the app half of virtuallist-selection-relayout)
   **(question 40: images first, then (c))** — the map list draws its selection (`.SelectionHighlight(Azimuth.Raised, Azimuth.Radius1)`,
   MeridianApp.Discovery.cs:598; hover to `.HoverHighlight`): KB a click 30.8 → 22.2 at 600 endpoints (−28 %), 26.4 →
   19.6 at 60, probe-free −37 %; rows made 2 → 0, layout visits 70.2 → 20.3. After step 4; measure the two together.
   Small, app (+ a public per-side `RowHighlight` border under 40 (c)).
8. **syntax-merged-theme** (5; approved, question 26) — r11-5's scope: SyntaxHighlighter.cs only (a merged raw theme,
   the include chain flattened, included rules before main rules, GUI colours main over included; an options wrapper in
   `EnsureRegistry` :356; `RootedOptions`/`RootedTheme` :541–617 wrap it), ~50–80 lines; only Dark+ and Light+ change;
   ThemeColourTests +3 (Dark+ JSON key #9CDCFE, `this` #569CD6, a Light+ case); no golden changes; round 9's VS Code
   corpus (`r9b14b\probe`) differences should fall to the explained lines; before/after images with step 14b's harness;
   step-ab on the theme load and a key. Small–medium.
9. **tokenize-diff-public** (5; approved, question 10) — r11-5's scope: `TokenizeDiff` (:205), `LineRange` (:14),
   `TokenizedDiff` (:18) public; `TimeProvider? clock = null`; `LineRange` documented 1-based with both ends included and
   validated (rising, non-overlapping, First ≥ 1); arrays null for a side with no text or nothing shown; keep
   `LinesWalked`; drop `<InternalsVisibleTo Include="Junction" />`; reflection and validation tests; a docs section
   (THEMES.md); docfx 0 warnings. Small.
10. **ondafterbuild-markdirty-dropped** (6; r11-6 Waiting) **(question 41: (a))** — under (a): REACTIVITY.md's
    lifecycle table says a MarkDirty or a write to a signal the build read, from `OnBeforeBuild`, `Build` or
    `OnAfterBuild`, is dropped (use `RequestPostFrameCallback` or `InvokeOnMainThread`); delete Vesper's dead
    `RestorePaneScroll` retry (CommanderApp.cs:305, dead since 44b24450). Never honour a MarkDirty during `Build`
    (Junction's find bar relies on the drop: 0.95 drops a key on Changes). Small.
11. **suite-document-switch** (8; r11-8 Waiting Suite scenarios) — a suite row for a list cursor that swaps a document
    whose text arrives later (Junction Files Down: 86.2 KB a key, 1.23 builds, 149.1 measure misses, 60.8 layout
    visits), with a twin that builds once. Small, tooling.
12. **findbar-count-after-bind** (6; r11-6 Needs the user; **question 45: yes**) — check first: Meridian builds
    `_responseFind.Build()` before the body binds the search (Response.cs:384) and Junction before `BindDiffSearch`
    (Diff.cs:76), and the re-run's "changed" is dropped, so an open bar may show the old "n of m" after a pretty/raw
    switch or a new file. If it reproduces, fix it in FindBar (read the count after the bind). Small, not perf.
13. **f16-held-drag-post-stall** (3; r11-3 Needs the user; **question 37: yes, one run**) — one diagnostic re-run of
    `drag-vk16-post` (JIT, Vulkan F16, a held drag with a post waiting) with every real-window guard: each step logged
    before `SetWindowPos`, `dotnet-dump collect` at the first stall instead of exiting, then stop. Read the dump's UI
    thread: a driver wait in `AcquireNextImage`/`WaitForFences` (no timeout, SdlVulkanHost.cs:1153, :1169), a deadlock,
    or steps that draw nothing. If it doesn't stall, say so and stop (no repeats). A fix, if one is clear, is its own
    step. Small, measured.
14. **atspi-aot** (7; r11-7 Needs the user; **question 44: yes**) — install clang and lld in WSL Fedora (`dnf`), publish
    expert 7's D-Bus probe (`r11-a11y\dbusprobe\`) as NativeAOT on .NET 11, and compare bytes a signal and a client call
    with JIT (PropertyChange 179–181 B, ChildrenChanged 190, AddAccessible 237–240, StateChanged 101–104, Properties.Get
    1,104, GetRole 896). Information unless AOT differs. Small.

Closed from Waiting by the round 11 survey: dotnet11-aot-textarea-long-document (→ step 1), uitests-liveresize-order,
uitests-workareas-before-dpi-aware, meridian-stalled-timeout-early, meridian-history-test-midnight (→ step 3),
virtuallist-selection-relayout (→ steps 4 and 7), apps-refs-hold-last-view (unmeasured holders) (→ step 5),
syntax-merged-theme (→ step 8), tokenize-diff-public (→ step 9), ondafterbuild-markdirty-dropped (→ step 10, question
41), Suite scenarios (→ step 11; round 10's two other patterns landed as rows in its steps 4 and 7),
layout-ordered-children (→ Examined: the map now 40.5–42.5 hit visits a move, apps ≤ 42.5).

## Round 12 build order

All six steps landed (step 4 (b)'s two other variants measured and dropped, 26c86ed7; step 3's walk kept as it
is, 5fabe36b). The commits are in the Landed rows for round 12 (moved to this archive at round 14's survey).
Moved here at round 13's survey (2026-11-12).

Ranked by expected effect in the real apps over cost (the brief's "Real apps first"); no review objection this round.
Each step names the report lines its brief quotes (`r12-k` = `17-reports/r12-k-<area>.md`) and measures its real-app
case in a guarded real window (the desktop lock and harnesses in session 0bab04ae's scratchpad `r12-<area>\`) as well
as by step-ab.

1. **junction-diff-second-frame** (1, with 2 and 8; r12-8 Candidate 3, r12-2 Candidate) — in a real window each key of
   Junction's commit file walk draws a second frame ~3.5 ms after the first (2.00 frames a key with a11y on or off;
   History Down 1.07, Vesper Down 1.02; that frame's render + flush + other ≈ 43–45 % of the key's UI frame time), and
   every discrete size change with a diff shown draws a second full frame (20 frames for 9 size changes against
   Vesper's and Meridian's 10; with the width follow off 14, −28 % text runs). Likely cause, to confirm first: f9094bf7's
   after-frame width follow (`FollowDiffWidthAfterFrame`, JunctionApp.Diff.cs:724) giving the pan its viewport after
   the frame. Fix: the pan gets its width before the frame renders (a framework seam in HorizontalPan if needed; no
   public API without asking). Bars: time on a real-app key (−40 % frame time a key if the frame goes), frames per size
   change. Pixels and the pan's reach as f9094bf7's tests pin them. Small–medium.
2. **Chrome rebuilt for nothing** (6; r12-6 Candidates 1–2 and its lead for expert 8) — separate commits:
   (a) **reactivity-junction-watch-chrome**: `OnExternalChange` (JunctionApp.cs:713) starts the new generation's
   summary and worktree loads and builds the view only (`RerenderView`); an equal worktree list hands back the old one;
   `RepoSummary` compares by content. Per watcher event, UI KB 581.4 → 412.2 (−29 %), unchanged repo 578.2 → 275.2
   (−52 %), Changes view 496.9 → 315.7 (−36 %); builds 10 → 6 / 2; final frame byte-identical (prototype
   `r12-reactivity\final12.patch`, `R12_WATCHVIEW`/`R12_WTEQ`/`R12_SUMEQ`). Check the GitLab loaders that key on
   `DataGen`; ChromePartTests. (b) **reactivity-meridian-tab-switch-chrome**: a tab revision read only by the Tree and
   Response parts (Requests.cs:387, MeridianApp.cs:535; `R12_TABREV`): 227.8 → 192.7 KB a switch (−15.4 %), XML↔JSON
   −16.0 %, top builds 5 → 3; measure a send's two MarkDirty too (MeridianApp.cs:670). (c) **junction-watch-git-reruns**,
   measure first: 14 git runs (251 K chars) an event in History and 19 (391 K) in Changes, 4.4 MB on all threads; a
   working-tree-only event re-reads the log ×2, the selected commit's diff-tree ×3, `remote` ×2 and `for-each-ref` ×2 —
   keep only the reads the event can change. Small–medium, app.
3. **UIA work in real windows** (7, with 4's and 8's leads; r12-7 Candidates, r12-8 Candidate 2, r12-4 Candidate 2) —
   separate commits: (a) **a11y-junction-diff-uia-bytes**, split first: Junction's commit file walk (bigrepo, 33 ms
   keys) 977 KB a key on the UI thread with the bridge against 586 with `HULTUI_A11Y=0` (= headless), "other" 16–17 % of
   frame time against 1.2 %; find what the bridge does per document change (each raise costs 13 provider calls + 13
   QIs; wrapper upkeep) and cut it with reader events identical. (b) **a11y-resize-walk-debounce** **(question 47)**:
   hold the coalesced layout walk until the size has rested 100 ms (Window.cs): BoundingRect raises a resize Vesper
   1,596 → ~125, Junction 625, Meridian 319; ~11 fewer frames a resize; Vesper 20,930 provider calls + 20,930 QIs a
   resize today. (c) **a11y-item-added-past-end-offscreen** **(question 48)**: the 5-line prototype
   (`r12-a11y\rw\all-probe-edits.patch`): told in frame 0 by 1 in-place walk, 0 trees. Audit across the 7 suites; reader
   event streams identical but for what (b) and (c) change on purpose. Small–medium.
4. **text-fallback-front-cache** (5; r12-5 Candidate 1, then Candidate 2 measured first) — (a) a 4,096-slot struct
   table in front of `SkiaFontCollection.MatchCharacter` (SkiaFontCollection.cs:177), keyed by code point, weight,
   slant, Han context and UI culture, cleared in `Register` (patch `r12-text\proto-front-cache.patch`): a hit 93–96 →
   12.2–12.9 ns, a CJK prefix pass −34 %, 0 B; Junction on a Japanese README: open 91,626 lookups (88,734 hits), one
   resize 114,717; corpora unchanged. (b) **text-cjk-rewrap-partial-shaping**, only if bit-identical on the 48k/240k
   corpora and a CJK wrap corpus: read a prefix's width from the run's pen position at safe-to-break boundaries
   (`GlyphInfo.GlyphFlags`) instead of shaping it again (14,105 HarfBuzz calls at a new width); otherwise record the
   numbers. Small (a), medium (b); no API.
5. **vk-chrome-8bit-until-hdr** (3; r12-8 Candidate 1, r12-3 F16 retained memory, r12-4 Candidate 1) **(question 49:
   yes — F16 only while an HDR video plays)** — Aperture and Reel draw through an 8-bit swapchain unless an HDR video is
   playing, and rebuild to F16 when one starts (back to 8-bit when it stops): rest wakes 209 → ~112 a second, swapchain 31.1 → 15.6 MB, and the first resize's kept +50 MB
   private / +26 MB DXGI gone (8-bit returns everything). Medium; pixels (SDR brightness on an HDR display), one
   rebuild a switch.
6. **meridian-editor-floor-measured** (5 with 8; r12-5 Waiting) **(question 46)** — the editor's floor is the larger of
   448 and the sub-tab strip's measured width (MeridianApp.cs:97–103), so `NarrowEditorLayoutTests` passes on Fedora's
   Noto Sans; Windows unchanged. Not perf. Small.

Closed from Waiting by the round 12 survey: terminal-noop-scrollback-wheel and terminal-row-strings-by-content,
vesper-folder-nudge-stale, junction-held-key-bigfiles (→ Examined), a11y-item-added-past-end-offscreen (→ step 3 (c),
question 48), meridian-narrow-editor-fedora-fonts (→ step 6, question 46).

## Round 13 build order

All eight steps done: step 5 (b) measured with nothing to cut (5b9aa58a), step 6 (c) not attempted (back to
Waiting), and step 5 (c) added before the release. The commits are in the Landed rows for round 13 (moved to
this archive at round 15's survey). Moved here at round 14's survey (2026-11-13).

Ranked by expected effect in the real apps over cost (the brief's "Real apps first"); the review objection first. Each
step names the report lines its brief quotes (`r13-k` = `17-reports/r13-k-<area>.md`) and measures its real-app case in
a guarded real window (the desktop lock `Global\HultUI-r13-desktop` and the harnesses in session 17c11f5e's scratchpad
`r13-<area>\`) as well as by step-ab. CJK text work uses r13-5's real Japanese and Chinese fixtures (`mkreal.py`), not
round 12's generated characters.

1. **reactivity-junction-watch-reftable + reactivity-junction-watch-lock-echo** (6; r13-6 REVIEW and Candidates 1–2) —
   separate commits. (a) The review objection to b34f0250: when `.git/reftable` exists, GitWatcher watches it too and
   reads the `tables.list` rename as a ref move: over 53 real git operations on both backends 0 regressions and 0 ref
   moves unheard (today on reftable 10 regressions and 16 unheard); Junction headless 8 of 9 outside operations stale →
   0. (b) A lock file alone, or a folder's own Changed, is a working-tree event (for reftable only the `tables.list`
   rename is a ref move), and the reflog keys on DataGen: a no-op background fetch 17 → 5 git runs, UI 253.2 → 24.0 KB,
   all threads 824.3 → 181.5 KB; the toolbar Fetch with nothing new 28 → 17 runs (−22 % UI, −30 % all threads); real
   window 14 git runs and 4.46 MB → 0 runs and 81.7 KB. Dropping lock events outright lost 4 operations: not that.
   Prototype `r13-reactivity\final13.patch` (`R13_REFTABLE`, `R13_NOLOCK`), watcher probe `fsw\`. Small; no API.
2. **layout-hover-move-frames** (1, with 2; r13-1 Candidate 1, r13-2 Waiting) — an input's hover clause (Window.cs:2828)
   asks for a frame only when `DrawnHoverChanges` moved or DevTools is open, the rule 8ac198f1 gave the settle
   (Window.cs:3198). Headless sweeps: Junction 297 → 109 frames (−63 %), Vesper 161 → 32 (−80 %), Meridian 303 → 127
   (−58 %); 0 stale over 2,009 moves and 160 move-then-leave checks; expert 2: 62 of 62 (Junction) and 77 of 77 (Vesper)
   such frames pixel-identical. Real windows (moves sent in-process): drawn frames Junction 244 → 129, Vesper 108 → 38,
   Meridian 180 → 140; each removed frame is a full repaint (320–544 render visits in Junction). Prototype
   `r13-layout\probe-r13-full.patch` (`PROBE_NOHOVERCLAUSE`). Small; no API, no pixels.
3. **text-cjk-cuts-at-need** (5; r13-5 Candidate 1 and REVIEW) — (a) a word cut short that has no cuts yet gets them at
   its first cut; (b) a table's last word cut by the table's end is read off the word to its natural end (at most 1,024
   characters, only from a start that is the same at every width). Real Japanese / Chinese READMEs in Junction's Files
   view: HarfBuzz calls at 1000 px −50 % / −64 %, a 40-frame drag −74 % / −81 %; at 960 logical px (a 1,440 px window at
   150 %; real window, Chinese) a drag 277,414 calls and 82.8 MB → 2,096 and 1.1 MB; Latin control 137 → 103 calls; the
   first new width +190 KB (natural-end words made once). Bit-identical: the CJK wrap corpus 0 of 1,344,616 widths, 48k
   and 240k unchanged. Update 26c86ed7's DECISIONS.md note. Patch `r13-text\proto-cuts-at-need.patch` (~45 lines in
   TextPipeline.cs). Small; no API, no pixels; the time bar to confirm here.
4. **Junction events build and load less** (6, with 8; r13-6 Candidates 3–4, r13-8 REVIEW) — separate commits: (a)
   **reactivity-junction-watch-view-skip**: a watcher event skips `RerenderView` when the last view build read no
   `DataGen` load (another repo's event; a working-tree event over History, Branches, Tags, Files, Commit or Overview):
   another repo −19 % (touched −87 %), History −9.5 % and 2 → 1 frames (touched −88 %); real window a save 186.1 → 168.0
   KB, 2 → 1 frames, empty builds 13 → 4 a launch (`R13_VIEWDG`). (b) **reactivity-junction-own-action-echo**, measure
   first: an in-app checkout reloads again 300 ms later from the watcher (28 → 14 git runs, −23 % UI, −37 % all threads
   against no watcher); read a refs/HEAD/config fingerprint before the own reload and let a refs event reload only when
   it moved (not prototyped; medium). (c) **apps-junction-summaryfor-closures**: `SummaryFor` builds its closures and
   key only when the key changed, in the app (an AsyncLoader state overload would be public API: not that): −0.8 KB a
   build (History Down 29.3 KB a key, +3.4 % since a6ed812b). Small–medium; no API.
5. **Bridge work the apps don't need** (7, with 8's lead; r13-7 Candidate, r13-8 Candidate 1, r13-1 REAL WINDOW) —
   separate commits: (a) **a11y-labels-kept-across-invalidaterows** **(question 52)**: `InvalidateRows` keeps item
   labels and Meridian's history list passes a new label delegate at a day change (option 2): Junction start with a
   reader −650 KB UI (−21 % of the start frames), each later History row-shape change −217 KB of 547 (−40 %); Branches
   and Tags too. (b) **apps-vesper-nav-uia-share**, split first: in a real window the bridge is 38–40 % of a Vesper
   folder navigation's frame time (1.1 % with `HULTUI_A11Y=0`; bytes only −4 %) and opening the viewer costs +420 KB of
   bridge bytes (0 headless); count raises, calls and walks a navigation with round 12 step 3's probe and cut what a
   reader is not told, reader event streams identical. Small (a), unknown (b).
6. **Vulkan and media at rest** (3, with 2's prototype; r13-2 Candidate, r13-3 Candidate 2 and Waiting) — separate
   commits: (a) **painting-vk-dead-size-stencils**: once a size change has rested, one purge of what was not used since
   (images drawn since are kept): Aperture after 9 sizes 9 stencils (21.8 MB) → 1, GR budget 36.6 → 13.8 MB, private
   188.3 → 163.7 MB; GL is flat (`r13-painting\host`, `PAINT_PURGE`). (b) **media-mpv-event-wait-forever**:
   `mpv_wait_event(_mpv, -1)` (MpvBackend.cs:253; every flag the loop reads already has its `mpv_wakeup`): a paused
   player 2 → 0 wakes a second; a test that Dispose still returns at once. (c) **vk-format-switch-chained**, only if the
   step has room: the HDR → SDR switch rebuilds chained, not destroy-first (311 ms once a transition today). (d) HDR.md:
   after an HDR video the process keeps NVIDIA's DXGI threads and memory **(question 54)**. Small; no API.
7. **layout-vesper-wrap-resize-lead** (1; r13-1 Candidate 2) — Vesper's wrapped viewer and diff lead the body's width by
   the window's delta before layout, as Junction's `LeadDiffWidth` does (`SettleWrappedRowWidths`, CommanderApp.cs:3323,
   from `OnWindowResized` at :3274): a resize step 2 → 1 frames, builds 128 → 64, 373 → 310 KB (−17 %) (`PROBE_VLEAD`);
   the first frame shows correct heights; compare settled pixels. Small, app.
8. **gl-sdl-timer-resolution-at-rest** (3; r13-3 Candidate 1; experts 4 and 8 examined it as not worth it here)
   **(question 53)** — set SDL's `SDL_TIMER_RESOLUTION` hint to "0" before SDL_Init, "1" only while the loop paces
   frames or a tween runs, "0" again after ~1 s with none: the app's own wakes unchanged, NVIDIA Vulkan unchanged (the
   driver holds 1 ms itself); machine-wide clock interrupts 1,000 → 64 a second where nothing else asks for 1 ms (a GL
   app at rest on a quiet laptop). Unmeasurable while Steam holds 1 ms here. Small; Windows only; owned deadlines at
   rest may fire up to 15.6 ms late.

Closed from Waiting by the round 13 survey (→ Examined unless named): hover-move-frames-nothing-shows (→ step 2),
vk-format-switch-chained (→ step 6 (c)), size-change-restore-second-frame, F16 kept drag targets,
meridian-hover-frames-real, a11y-structural-walk-during-resize, aperture-cursor-guard-textarea.

## Round 14 build order

Eight of the nine steps landed; step 8 (media-interop-gl-preload) was measured and reverted (DECISIONS.md
add547de). Step 2 waited for question 60 and step 6 gained a follow-up for question 61 (4c6b3658); the full
suite's Fedora run found a Vesper regression, fixed before the release (02bc12a5). The commits are in the
Landed rows for round 14 (moved to this archive at round 16's survey). Moved here at round 15's survey
(2026-11-14).

Ranked by expected effect in the real apps over cost (the brief's "Real apps first"); the review objection first. Each
step names the report lines its brief quotes (`r14-k` = `17-reports/r14-k-<area>.md`) and measures its real-app case in
a guarded real window (the desktop lock `Global\HultUI-r14-desktop` and the harnesses in session 41943a9b's scratchpad
`r14-<area>\`) as well as by step-ab. Text work uses real text (r13-5's ja/zh, r14-5's ko/th/ar/he/emoji fixtures).

1. **Text: the objection, wrapped BiDi lines and the cache cliff** (5; r14-5 REVIEW and Candidates 1–3) — separate
   commits. (a) **text-cjk-natural-end-trim**, the objection to f72732d6 (b): a table-end segment the word cache already
   has is its own answer (no natural word looked up or made), and a natural word also ends at the first change between
   ASCII letters/digits and other characters at or past the table's end. Headless zh UI KB 1000 808 → 555, 1200 755 →
   640, 960 723 → 532, drag at 960 1,933 → 1,369; ja −12…−23 % at new widths; the 154k-character file ±1 %; no phase
   worse; real window zh 1000 815 → 562 KB. (b) **text-bidi-textarea-probes**: `ComputeWrappedBidi` builds one unbounded
   line with no newline directly (no break-segment pass, no ICU line breaks), and `TextAreaElement.MeasureSubstring`
   measures through `MeasureTextWidth(span)` (TextAreaElement.cs:1188–1196, :1349–1354; TextPipeline.cs:2358;
   SkiaRenderContext.cs:1826). Arabic drag at 1440 830 → 44 MB headless, real window 842.6 → 32.8 MB (−96 %), 4.44 M →
   161k HarfBuzz calls; opening 25.3 → 14.4 MB; Hebrew, Thai and emoji drags −50…−80 %. Prove it with an equivalence
   test of every probe width on the four READMEs; check the end heap (28.3 → 40.0 MB by `GetTotalMemory(false)`). (c)
   **text-word-cache-cjk-cliff, measure first**: a scan-resistant admission once the cache is full (keep only words
   seen twice), which changes no memory; raised bounds (32,768 entries, 16 MB: the big file's drag 157.6 MB → 1.1 MB)
   only if the admission fails (question 56: yes, as its own commit). The report also gives what is left a drag frame
   (question 57). Patch `r14-text\r14-probe-and-variants.patch` (`R14_VAR=12`, `R14_VAR=16`
   with `R14_TAW=1`, `R14_WCAP`/`R14_WMB`, `R14_NAT=0`). Small; no API, no pixels.
2. **junction-commit-detail-whole-patch** (4, with 6; r14-4 Candidate 1, r14-8 Waiting) — `LoadDetail` parses the whole
   commit patch into `GitDiffLine`s though only the selected file's diff is read: the whole patch below 262,144
   characters, the opening file's patch above it (a git run per file's first visit); ordinal `StartsWith` in
   `ParseUnifiedDiff` (4 culture-sensitive calls a line on a Swedish machine; the suite's InvariantGlobalization hides
   them). HultUI's last 300 commits: all-thread bytes 628.7 → 133.7 MB (−79 %), gen 2 GCs 8 → 0, kept while selected up
   to 32 MB → ≤ 1 MB, 253 of 300 commits as today. Real window, jrepo History at a reading pace 9.35–10.3 MB a key on
   all threads (24–26 KB on the UI thread), 3–4 gen 2 GCs per 20 keys. Probe `r14-dotnet\patchprobe\`. Medium, app; no
   API. If the per-file path makes switching files in a big commit visibly slower, stop and ask.
3. **Junction's watcher during a build** (6, with 4; r14-6 Candidate 1, r14-4 Candidate 2) — separate commits. (a)
   **reactivity-junction-watch-ignored-paths**: an event under a folder git ignores (bin/obj, .vs, node_modules) reloads
   nothing; ask `git check-ignore --stdin` for a debounce window's new directories, cached and refreshed when .gitignore
   or info/exclude changes; a tracked file force-added inside an ignored folder is still heard. A build beside Changes
   22–33 git runs, 4–6 frames, 3–4 MB → 0; real window History, three builds 6/6/4 git runs → 2/0/0. (b)
   **dotnet-junction-watcher-debounce-timer**: one re-armed `ITimer` under the existing lock instead of a CTS, a
   `Task.Run`, a `Task.Delay` and a caught exception per event (GitWatcher.cs:135–139, :157–185): AOT 9.4–9.6 → 5.9 KB a
   file written, exceptions 2,690–2,875 → 0 per 1,000 files (a Junction build 267 events, a publish 551). (c)
   **reactivity-junction-watch-index-staging** (question 58: yes): the watcher hears index renames again and answers
   with a status, so terminal or IDE staging (`git add`, `restore --staged`, a staged submodule bump) reaches Changes:
   3 of 53 operations fixed on both backends, 0 regressions; cost 1–2 extra working-tree reloads after an outside
   checkout, pull or stash, and the app's own status heard back once or twice (measure it; `Forget` may cover the
   latter). Prototypes `r14-reactivity\final14.patch` (`R14_SKIPBINOBJ`), `r14-reactivity\fswidx\`,
   `r14-dotnet\watchprobe\`. Medium + small + small; no API.
4. **Junction's wrapped diff leads its width** (1; r14-1 Candidates 1 and 3) — separate commits. (a)
   **layout-junction-wrap-resize-lead**, as ebe605a8 for Vesper: a window resize and a file-list splitter drag hand the
   build the body's laid-out width plus or minus the change (JunctionApp.cs:498, JunctionApp.Diff.cs:675 and :756,
   JunctionApp.Changes.cs:515); a resize crossing no breakpoint and no scale rebuilds only the view; a height-only resize
   builds nothing. Real window 2 → 1 drawn frames a step, 546 → 379 KB; splitter 216 → 49 PatchFroms, 446 → 266 KB
   (−41 %); height-only 180 → 3.2 KB; 18 of 18 led steps equal a full render. (b) **layout-hover-removed-row-no-frame**:
   a removed row's leave is not a drawn hover change (PointerState.cs:100): Meridian's tab switch with the pointer on the
   map list 2 → 1 frames (4 of 4), 0 of 8 stale. Prototype `r14-layout\probe-r14-full.patch` (`PROBE_JLEAD`,
   `ProbeJView`, `PROBE_NOREMOVEDCOUNT`). Small; no API, no pixels.
5. **Frames that draw what is on screen** (2; r14-2 Candidates 1–2) — separate commits. (a)
   **painting-vesper-pointer-up-frame**: Vesper's root `On<PointerUpEvent>` (CommanderApp.cs:776) becomes `OnPassive`:
   every click 2 → 1 frames (real window 20 → 10 per 10 clicks; each frame 448 elements, 213 runs). (b)
   **painting-scrollbar-tween-tail**: `Scrollbar.SetHover`'s tween ends at its target once less than half a device pixel
   is left: frames per scrollbar visit −27 % in Junction and Meridian (8 of 30 at 120 Hz, 13 of 48 at 200 Hz); every
   frame still drawn hashes as now. Probe `r14-painting\probe-r14.patch` (`PAINT_PASSIVE_UP`, `PAINT_BAR`). Small; no
   API, no settled pixels or goldens.
6. **Build once, when the load lands** (6, with 1; r14-1 Candidate 2, r14-6 Candidate 2) — separate commits. (a)
   **junction-changes-save-same-frame**, option (a): `Reload` starts the Changes view's own loads without a build and
   lets the landing build (as `SummaryFor` and `WorktreesFor` already do): a save over Changes 2.25 → ~1 frames; today's
   first frame redraws what is on screen (552 render visits; `PatchFrom` marks paint and style on every patch,
   Element.cs:1796, :1802 — not that). (b) **reactivity-vesper-nav-on-arrival**: Vesper's navigation (folder, cursor,
   marks, history, PaneDirty) applies when a local listing lands, or at the 350 ms connecting delay for a slow folder:
   real window 1.70 → 1.00 frames and 3 → 2 top builds a navigation, no frame with the new title over the old listing
   (`R14_NAVLEAD`, deferring only PaneDirty, made it worse: 1.42 → 1.92). If a slow folder's title would show later than
   today, stop and ask. Medium; app; no API.
7. **a11y-overlay-open-close-part** (7; r14-7 Candidate 1) — a hit-testable overlay's opening builds only its part under
   the root and its closing removes it, when nothing else in the frame needs a build (today `A11yOverlaysChanged` sets
   `_a11yPropertyDirty`, Window.cs:3799–3802, and `TryRebuildOverlays` declines an overlay with no part, :1185–1192):
   Junction palette close ~101 → ~6 KB (−94 %), open −28 %, a context menu close −83 %; O(window nodes) → O(overlay
   nodes). The palette's focus move must still be told; the palette and menu event-stream scenarios stay identical.
   Medium; no API.
8. **media-interop-gl-preload** (3; r14-3 Candidate; question 55: (b), opt-in) — when an app takes
   `HULTUI_GL_PRELOAD`'s opt-in, a Vulkan window with video interop loads the GL driver its hidden context needs on a
   worker after the Vulkan device is made (Reel with a file) or at the first rest (Aperture), joined only by
   `EnableInterop` (SdlVulkanHost.Interop.cs:147–236; `BeginPreload` returns early for Vulkan, SDL3Window.cs:2047);
   Aperture opts in as Reel does (one line); no default change. Open → interop ready 98/93 → 36/45 ms, Open → first
   video 246/229 → 180/189 ms. Measure Reel's first UI frame too (plan 15 §3.1: a preload joined before the window cost
   it ~95 ms). Small–medium; no API.
9. **layout-hover-follows-scroll** (1; r14-1 NEEDS THE USER; question 59: yes, images first) — when content scrolls
   under a resting pointer, hover (the list tint, hover styles) moves to the element now under it, as browsers do: one
   hit test a scroll frame (27–38 visits) before the frame draws, no extra frame. Today hover stays on the row that
   scrolled away (Junction 4 of 4 wheel series, Vesper 3 of 4). Make before/after images from headless frames after a
   wheel series (Junction History, Vesper's list) and return them to the orchestrator for the user **before
   committing**; commit only after the user's look. Small–medium; no API; changes where the tint is drawn during a
   scroll.

Closed from Waiting by the round 14 survey (→ Examined unless named): junction-git-optional-locks,
junction-commit-first-visit-frames, a11y-label-under-named-button, vesper-enter-two-frames (→ step 6 (b)),
junction-commit-detail-whole-patch (→ step 2).

## Round 15 build order

All ten steps were taken: step 1 was measured with nothing to change (dddc6f8d), step 8 (a) was measured and
declined (c76804ff) while step 8 (b) fixed a leak of ours (985553a5), the rest landed; test races fixed on the way
(0df2fd9c, 9e470e7d, ae2020d2, fa6094f2). Landed rows for round 15 (moved to this archive at round 17's survey). Moved
here at round 16's survey (2026-11-18).

Ranked by expected effect in the real apps over cost (the brief's "Real apps first"); the review objections first, then
the user's request. Each step names the report lines its brief quotes (`r15-k` = `17-reports/r15-k-<area>.md`) and
measures its real-app case in a guarded real window (the lock `Global\HultUI-r15-desktop` and the harnesses in this
session's scratchpad `r15-<area>\`) as well as by step-ab. Text work uses real text (r13-5's ja/zh, r14-5's
ko/th/ar/he/emoji/big, r15-5's 602k-character ledger archive `r15-text\fx\reallatin`).

1. **text-junction-zh-fractional-drag** (5; r15-8 REVIEW and Candidate 1) — the objection to round 14's text commits:
   Junction's Files view on the real zh README (75k characters), a 1,440 px window at 150 % (960 logical), 1 physical
   px drag steps: 41.4 / 41.2 → 51.7 / 51.7 KB a step (2 holds, 0.98 frames a step both sides), while ja is −11 % and
   the 154k-character file −98.7 %. Headless at whole layout widths does not show it (zh 38.6 → 36.9): it needs the
   real window's fractional widths (0.667 logical a step). Bisect over eb5fa22d, cb6132b4 and 03db4ec5 with a
   fractional-width probe (expert 8's walk `files-cjk-drag-zh` in `r15-apps\walk\src\R15.cs`, its base tree
   `r15-apps\tree-base`), then fix without losing the round's wins. Small–medium; no API, no pixels.
2. **Frames that draw what is on screen** (2, with 1; r15-2 REVIEW and Candidates 1–4) — separate commits. (a)
   **painting-release-settle-now**, the objection to 9de116fc and ca77f7d9: when nothing is dirty at a release, settle
   hover (`SettleHover`) or follow the scroll (`FollowScrollWithHover`) at once and ask for a frame only when that
   changes something drawn (a list tint, a handler run, DevTools): Meridian's row click 10 release frames (9 identical)
   → 1 headless, real window 10 → 1; Vesper's right-click release 6 identical → 0; 0 misses in 81 forced checks. Hover
   enter/leave handlers then run at input time; run HoverFollowsScrollTests and HoverAfterRebuildTests under reverse
   edits, on Fedora too. (b) **painting-junction-row-press-frames**: the right-click-only `row.On<PointerDownEvent>`
   handlers become `OnPassive` (History.cs:1288, Changes.cs:959 and :1023, Conflicts.cs:129, Branches.cs:523,
   Tags.cs:322, RefTree.cs:225, MergeRequests.cs:493, Sidebar.cs:138 and :196, SidebarWorktrees.cs:123,
   RepoModalView.cs:393, Meridian Files.cs:392): a row click 2 → 1 frames (real window 20 → 10 per 10 clicks). (c)
   **painting-modifier-key-frames** (question 63): a bare modifier key-down or repeat draws no frame (root
   `On<KeyDownEvent>` at JunctionApp.cs:485, MeridianApp.cs:229, ApertureApp.cs:135, ReelApp.cs:89; Vesper's mark at
   CommanderApp.cs:506–511): a shortcut 2 → 1 frames, a held Shift ~30 → 0 frames a second. (d)
   **painting-rte-number-labels**: numbered items' labels from a static cache (RichTextEditorElement.Render.cs:232):
   0.78 → 0 KB a caret frame, typing 3.15 → 2.37 KB. Probe `r15-painting\probe-r15.patch` with `PaintProbe.cs`
   (`PAINT_SETTLE_NOW`, `PAINT_MOD_NOFRAME`, `PAINT_ROWPRESS_PASSIVE`, `PAINT_NUMCACHE`). Small; no API, no settled
   pixels.
3. **Junction saves and keys** (6; r15-6 REVIEW and Candidates 1–2, r15-8 Candidate 2) — separate commits. (a)
   **reactivity-junction-save-colours-cover**, the objection to 0fdd59a6: widen the new side of the early colours ask
   in `ReloadChangesView` (JunctionApp.cs:894–902; Highlight.cs:185–188) so a save that adds lines inside a hunk is
   covered when its rows land: headless 2 → 1 frames, builds and tokenizes, 323–384 → 199–229 KB UI; real window
   3 → 1 frames, 309–358 → 182–213 KB (−41 %); in-place saves unchanged. (b) **reactivity-junction-reveal-in-frame**:
   the Commit tab's and Changes' caret reveal (JunctionApp.cs:1202, :1208) also runs before layout (OnAfterBuild), the
   after-frame call kept as the check: real window 10 keys at the list's edge 43 → 30 frames, 20 held keys 49 → 34. (c)
   **reactivity-junction-save-git-set** (r15-8): a save over Changes runs 11 git commands in two loaders,
   `status --porcelain=v1 -uall` twice (trace `r15-apps\rest\runs\h4-jsave-trace.gittrace.txt`); aim for ~7 (the
   summary's name-status and numstat from one status plus the patches); every save with Changes open. Prototypes
   `r15-reactivity\final15.patch` (`R15_WIDEASK`, `R15_SCROLLNOW`). Small + small + medium; no API.
4. **Junction's memory after a big commit** (4; r15-4 REVIEW and Candidates 1–2, r15-8 Candidate 4) — separate commits.
   (a) **dotnet-junction-commit-pane-keeps-detail**, the objection to c4c7a3ed: drop `_commitPaneShown`
   (JunctionApp.Commit.cs:362, set at :390) when a new detail lands (`PickInitialFile`): after a big-commit walk, back
   in History, the heap after a full GC −6…−12 MB (40.0 → 27.6 MB only once the Commit tab was shown again). (b)
   **dotnet-junction-patch-buffer-shared-pool**, the objection to d9a59972: `RunUpTo` (GitProcess.cs:281–282) rents
   from a private pool, not `ArrayPool<char>.Shared` (~1 MB kept on every pool thread that read a long patch, 512 KB
   of it on the LOH): −3.0…−6.7 MB while browsing; with (a), History after the Commit tab 32.1 → 22.4 MB (−30 %). (c)
   **dotnet-junction-git-second-process**, check first: the job counts 2 processes per git command (22 for 11 traced
   commands), likely conhost.exe for `CreateNoWindow` from a GUI process (GitProcess.cs:89–95); build a console-less
   start only if it drops the second process, else record it. (d) **junction-ctrl-d-kept-patch** (correctness; r15-6,
   r15-4): `CurrentDiffTarget` returns the kept file while a first visit waits (~33–47 ms in a big commit); check
   `CommitDiffFor(detail, _selectedFilePath)` (Ctrl+D's binary refusal, Diff.cs:1581). Prototype
   `r15-dotnet\proto-d.diff` (`R15_PROTO`), `r15-dotnet\poolprobe\`. Small; no API.
5. **reactivity-posted-drain-bound + question 62 (b)** (6, with 4; the user's request, 2026-11-14) — separate
   commits: (a) the bounded drain; (b) a batch around each drain pass under the existing `AutoBatch` switch, a nested
   pass suspending the outer batch (which also fixes a click handler that runs a nested loop), REACTIVITY.md; audit
   `tests/` for code that reads a rebuild's result after a posted write before (b). The report and the checks of
   2026-11-14, moved from Waiting:
   - **reactivity-posted-drain-bound** (6, with 4; a framework user's report, 2026-11-14; **the user: into round 15's build
     order**, its batching half is question 62) — `DrainMainThreadQueue` (src/HultUI/Application.cs:1132–1138) runs
     `while (TryDequeue) action();`, so a post made while it drains runs in the same pass: background work that posts
     faster than the UI thread runs it never leaves the drain, and since `PumpEvents` comes first (:691) no input is
     handled and no frame drawn until the stream stops. The report: a list component and a loader posting every ~50 ms,
     7–9 rebuilds inside one ~2 s frame (500 rebuilds in one 10.6 s frame before the app batched its own posts). Fix: a
     pass runs at least one action, then stops once a budget (about half the display interval, read on the platform's
     `TimeProvider`) is spent; order kept; a throwing action still leaves the pass with the rest queued (nothing catches
     it today); `_liveFrameQueued` = the count left (its doc, :505), not 0. Checked in the code 2026-11-14: the headless
     clock moves only in `PumpFrame` and the idle wait (HeadlessSession.cs:189), so a headless pass drains everything as
     today (a test advances the clock inside actions to reach the budget); the two real-window tests that post and pump
     once post one cheap action (LiveResizeFrameTests.cs:184, SdlLoopPassTests.cs:137); leftovers start the next pass at
     once with nothing dirty (NextDeadline's Posted, :909) and wait out the interval with a dirty window (:851; a
     UI-thread post never wakes that wait), so they run right after the frame; passes with nothing dirty take a 1 ms
     wait every third (:875). Limit: a stream faster than the UI thread still grows the queue, and only batching
     (question 62) lets it catch up. Measure: the report's repro as PerfSuite rows (a list component bumped per posted
     change: a burst of 500; a stream every 50 ms, each action advancing the virtual clock) and a stream into a real
     window. Small; no API, no pixels.
6. **Wrapped resizes keep their rows** (1; r15-1 Candidates 1–2 and Waiting, r15-8 Waiting) — separate commits. (a)
   **layout-vesper-wrap-resize-no-build**: with wrap on, Vesper's reader and compare view keep the visible rows on a
   width step (CommanderApp.Viewer.cs:538–545 sets `remake = true`, `RemakeForFind` calls `InvalidateRows`; the rows
   do not read the width when wrapped) and hand the list new heights from the resize handler (`RebuildViewerHeights` +
   `InvalidateHeights` + `SettleWrappedRowWidths` from `OnWindowResized`, no `MarkDirty` at CommanderApp.cs:3526–3531;
   the compare view CommanderApp.Diff.cs:743–750); a height-only step builds nothing; keep today's `MarkDirty` with a
   Brief or Thumbnails grid behind the full-shell view. Real window TODO.md 4 px 287–289 → 18.5–20.9 KB a step,
   aaa-long.txt 302–307 → 93.6–98.6, height-only 62.7–63.4 → 2.7–4.0; kept rows equal fresh rows 168 of 168. (b)
   **layout-junction-wrap-keep-rows**: Junction's wrapped diff keeps its visible rows on a width-only change
   (JunctionApp.Diff.cs:548–549): real window 280.7–289.0 → 154.7–154.8 KB a step; mind the flex-basis caveat (since
   3e76c688 a kept row keeps its old basis: count over a 400 px drag, or keep rows only while the basis is within a
   few px). (c) **junction-review-cards-resize-stale** (correctness): treat `ReviewRowsActive` like wrap in
   `DiffWrapNeedsRemeasure` (JunctionApp.cs:540–541) and `LeadWrappedDiffSplit` (JunctionApp.Diff.cs:817). Probe
   `r15-layout\probe-r15-full.patch` with `LayoutProbe.r15.cs`. Small–medium; app; no API, no pixels.
7. **text-wrap-width-range** (5; r15-5 Candidate), after step 6 — a wrapped plain layout is kept for the widths over
   which greedy breaking gives the same lines, lo and hi taken from `BreakIntoLines`' and `SplitByCharacter`'s own
   decisions (Size.Width as the bound differs in 1–179 rows), and answers a Layout at any width inside that range.
   Vesper's wrapped viewer on the 602k-character archive allocates 2,402–2,455 KB a step, 2,061–2,176 of it the
   heights (`RebuildViewerHeights` → `TextMeasure.MeasureWrapped` per row, CommanderApp.Viewer.cs:366–392; 1,683
   layouts, the 8 MB shape cache thrashing); zh heights 62–100 KB. Expected: the archive's step ~2.4 → ~0.4 MB, zh
   heights −90 %; any `MeasureWrapped` caller and wrapped labels the layout engine measures again gain too. Prove it
   with an equivalence test over the real documents at many widths (every kept layout bit-equal to a fresh one); plain
   path first. Measure on top of step 6. Patch `r15-text\r15-probe-final.patch` (`TEXT_RANGE=1`). Medium; no API, no
   pixels.
8. **The video interop after playback** (3; r15-3 Candidates 1–2) — (a) **media-interop-context-release**, prototype
   first: once the last video source has given its image back, let go of the interop's hidden GL context and window
   (today they live until `DisposeInterop`, SdlVulkanHost.Interop.cs:961): Reel on Vulkan after an Aperture-shaped
   dispose holds private 172.5–176.9 MB and working set 160.3–161.9 against 110–111 / 112 before any clip, "other"
   private regions 42 → 83 MB (the same with CUDA off); expected at most ~40 MB private and ~17 MB resident (~10 % of
   Aperture's working set); the next video makes it again (44–98 ms in round 14). Keep it only if the share is real.
   (b) **media-player-cycle-growth**, measure first: 10 open/dispose cycles (so far +1.5…+5.2 MB private a cycle,
   process heaps +1.5…+3.6, managed heap flat); fix only a confirmed leak. Host `r15-gl-vulkan\host\`
   (`R15_MODE=cycles`). Small–medium; no API.
9. **a11y-junction-compact-chrome-unnamed** (7; r15-7 Candidate 1) — correctness: Junction's compact chrome names its
   icon-only view tabs, "Search & commands" and Fetch/Pull/Push (`AccessibleName(label)`; JunctionApp.Chrome.cs:372–376,
   :158–163 and the compact `ActionButton`), as the app already does at :639–641: a reader hears 11 named buttons under
   1,406 logical px, and a crossing loses 11 Name raises. Small; app; no pixels.
10. **junction-history-highlight-prefetch** (4, with 5 and 8; r15-4 Candidate 3; question 65) — only if the answer is
   not (a): each History rest tokenizes the opening file's two versions for a Commit tab that is not on screen
   (`PrefetchHighlight`, JunctionApp.Commit.cs:514–531, `rest: true`): a first walk of 120 Downs 250 ms apart 3.13 MB
   a key on all threads against 0.90 on a second walk with the colours cached (−71 %), app GCs 23/6/1 → 6/2/0. Without
   it the first switch to the Commit tab shows its diff uncoloured for up to ~350 ms (images of the switch at 50 and
   400 ms before the commit). Small–medium; app.

Closed from Waiting by the round 15 survey (→ Examined unless named): apps-vesper-wrapped-drag-bytes (→ step 6 (a)),
gl-ui-thread-rest-wakes, text-bidi-real-window-private, mpv-cuda-context-at-rest, vk-format-switch-chained,
text-junction-first-visit-tokenize, junction-files-head-key, apps-junction-ref-move-a11y (→ a11y-item-renames-unfetched,
question 64), reactivity-posted-drain-bound (→ step 5), junction-ctrl-d-kept-patch (→ step 4 (d)),
junction-review-cards-resize-stale (→ step 6 (c)).

## Round 16 build order

All ten steps were taken: step 10 was measured with nothing to change (1ff728c0, NVIDIA's pool), the rest
landed. Landed rows for round 16 (moved to this archive at round 18's survey). Moved
here at round 17's survey (2026-11-19).

Ranked by expected effect in the real apps over cost (the brief's "Real apps first"); the review objections first, then
the user's decided items. Each step names the report lines its brief quotes (`r16-k` = `17-reports/r16-k-<area>.md`) and
measures its real-app case in a guarded real window (the lock `Global\HultUI-r16-desktop`, the harnesses in this
session's scratchpad `r16-<area>\`) as well as by step-ab. **Resize harnesses:** since 5b9d12dc a `SetWindowPos` posted
with `InvokeOnMainThread`, or made from another thread, counts frames a user never gets (r16-1, r16-6); make resize
steps from a Win32 timer callback on the UI thread (`r16-reactivity\start\src\Script.cs`, `dragrelT`) or inside
`SuspendBatching`.

1. **text-wrap-range-one-line-tolerance** (5; r16-5 REVIEW and Candidate) — correctness, the objection to 9a79076c
   against 516378e9: a kept wrap range runs up to the text's own width T (TextPipeline.cs:547–552) while the one-line
   fast path accepts T ≤ width + `OneLineFitTolerance` (:503), and a Layout whose shape-cache entry is gone asks the
   range first (:492), so a label a float error short of its own width wraps again ("SAME DA"): 64/64 asks differ in
   the `tolcheck` probe. Keep T in the `WrapRange` and test the fast path's own expression in `KeptWrap`; a
   WrapRangeTests case that clears the shape cache. Small; no API; restores 516378e9's pixels.
2. **reactivity-live-frame-sets-aside-batch** (6; r16-6 REVIEW and Candidate 1, r16-1, r16-8) — separate commits. (a)
   `RenderLiveResizeFrame` sets aside the open batches, flushes what they held, and restores them, as `RunFrameCore`'s
   nested pass does (internal `SetAsideBatches`/`RestoreBatches`): posted resize steps 1.90 → 0.95 frames a step, 160 px
   steps 2 → 1, the build inside the size message; a user's own drag is unchanged (it runs from `PumpEvents`, outside
   every batch). Prototype `r16-reactivity\probe16.patch` (`HULTUI_PROBE_LIVE_SETASIDE`), `ProbeLiveBatchTests.cs`; with
   expert 8's suite proposal (g) as a gated UiTests guard (a wrapped-row list resized 21 steps from posted work draws 1
   frame a step). (b) App side, a correctness fix: Aperture's `SetFullscreen` (ApertureApp.Player.cs:261–268) and Reel's
   `ToggleFullscreen` (ReelApp.cs:210–215) write the player's fullscreen flag and `Rerender()` before
   `_window.SetFullscreen`, so a toggle's first frame shows the right controls (it draws the old ones today; the toggle
   stays 2 frames because of `ResizePending`). Count from code and headless; never toggle fullscreen on the user's
   monitor. Small; no API.
3. **a11y-items-on-demand-sooner** (7; question 64: (a), Windows only; r16-7 Candidate 2) — a virtual list over 200 items
   is served on demand on Windows; the Linux bridge keeps 2,000 (the value comes from the bridge through an internal
   member or a Window-side value, no API; today one Core const read at AccessibilityTreeBuilder.cs:355, :663 and
   Refresh.cs:242, :318). Real window at head → items200, bridge off in brackets: Junction start 2,220.9 → 1,848.3 KB UI
   (1,837.9), a ref move with History 1,315.5 → 599.0 (−54.5 %; raises 1,002 → 3, calls 13,186 → 199), Commit → History
   600.3 → 270.7, Vesper's navigation between two 1,000-file folders 505.0 → 294.0 (the first 1,013.3 → 319.9), viewer
   open 1,672.8 → 1,041.0. Prototype `...8e8ba33b...\scratchpad\sr-variants\patches\items200-fixed.patch` (applies at
   616c02fa); 12 tests fail at 200 and need lists sized past it or a per-test threshold (r16-7 lists them). Test the
   risks r16-7 names: a served item's focus since the screen-reader fix (5 fresh providers a move; a rename of the
   focused served item is not told, e.g. History's row 0 when a commit lands), a list crossing 200 (a whole-tree build,
   ~1,100 nodes in Junction), a focused row element making a list eager, menus and dropdown popups over 200, Linux at
   2,000. With expert 8's suite scenario (e) as its guard (an insert above 1,000 item rows with UiaRig: 1,000 → 3 Name
   raises). Small–medium; no API, no pixels.
4. **a11y-gate-on-client** (7; question 50: build; r16-7 Candidate 1; **(user)** question 66 for `AccessibilityClients`)
   — build the tree and raise events only after a UIA client asks for the window's root. Real window: 0 root asks in
   16 bridge-on launches; with the gate and no client every number equals bridge-off (Junction start 1,837.9 KB UI
   against 2,220.9; a ref move 588.5 against 1,315.5; Vesper's navigation 293.8 against 505.0; its viewer open 39 % of
   UI bytes). Prototype `sr-variants\patches\gate-fixed.patch` (applies at 616c02fa; 2 headless tests that never ask for
   the root need it asked: `A11yLiveResizeTests.Uia_ALiveResize_RaisesEachMovedElementsBoundsOnce`,
   `A11yLayoutRefreshInPlaceTests.UIA_ARenamedGroup_…`). Test r16-7's risks: an out-of-process client that only
   registers a focus handler (and Magnifier follow-focus, the touch keyboard on a text field, Voice Access), a root ask
   during a frame or a live resize, each window its own gate (dialogs, DevTools). Small–medium; no API, no pixels.
5. **Dialog fade without a window-sized layer** (2 with 3; r16-2 Candidate 1, r16-3 Candidate 1; **(user)** question 67)
   — `Dialog.Show` tweens the full-window scrim's `Opacity` (Dialog.cs:98–100), so 12–15 fade frames draw through a
   window-sized layer whose texture Skia keeps for the window's life: first palette open Junction GL DXGI +18.0 MB
   (64.6 MB at the end), private +40.7…+55.3 MB; maximized 4K +32 MB; Meridian +18 MB; Vesper +12 MB; Vulkan +19 MB.
   The layer-free fade (the scrim's colour tweened, the panel's own opacity in a layer of its paint bounds): DXGI
   +8.0 MB (−15…−22 % of the scene), private −15…−26 %. Probes `r16-painting\probe-r16.patch`
   (`PAINT_DIALOG_FADE=split|none`), `r16-gl-vulkan\pub\kfade`. With expert 8's suite proposal (i) as a gated guard of
   DXGI local after the first `Dialog.Show`. Small (option b) or medium (option e); no API; pixels during the fade.
6. **painting-gradient-shader-by-size** (2; r16-2 Candidate 2) — the gradient shader cache (SkiaRenderContext.cs:602–631)
   is keyed by the canvas rect, so Junction History's "Details →" gradient, which follows the focused row, misses on
   every key: real window 20 of 20 Downs, 0.2 KB a frame (the only render-phase allocation of a History key frame) and
   a native shader each. Key by size, draw translated: 12 → 3 misses over two walks, 0 of 44 frame hashes differ
   (`PAINT_GRAD_LOCAL`). Small; no API, no pixels; update PaintEffectCacheTests' counts.
7. **layout-wrapped-first-open-in-frame** (1; r16-1 Candidate) — a wrapped view's first open measures every line at the
   window's width (`BodyWidth` falls back to `_window.LayoutWidth`, CommanderApp.cs:3659; `RebuildViewerHeights`,
   CommanderApp.Viewer.cs:366), then `SettleWrappedRowWidths` (CommanderApp.cs:3588) rebuilds after the frame: Vesper's
   first wrapped open of TODO.md 14 builds and 2,272.5 KB against 11 and 1,187.0 unwrapped (real window 2,783 against
   1,017–1,090), one frame with wrong heights in 1 of 3 runs; Junction's first wrapped Commit view 7 builds and 2,213 KB
   against 3 and 1,674 (`SettleDiffScrollbar`, JunctionApp.Diff.cs:741). Move the width check into the body's
   `OnLayoutChanged` (5961eaf5) and fit in place on the first measure (as `FitWrappedRowsInPlace` does on a resize).
   Expected: that open −48 % (Vesper), −24 % (Junction); O(document). Not prototyped. Small–medium; app code; no API.
8. **reactivity-junction-wrap-resize-in-place** (6 with 1; r16-6 Candidate 2, lead) — Junction's wrapped diff builds the
   view on every width step (real window, timer steps: 156–164 KB and 1 view build a 6 px or 160 px step) where
   Vesper's reader fits heights in place (10–16 KB, no build). Prototype first; mind the code labels' flex basis
   (`RebaseCodeLabels`, bc2caab5), split mode and review cards; keep it only if it clears the churn bar (~−80…−90 %
   expected) with every settled frame equal to a full build's. Medium; app; no API.
9. **apps-junction-big-file-revisit** (4 with 6; r16-8 and r16-4 WAITING, r16-5) — on big files (bigrepo, ~675 KB each)
   the colour read and tokenize is cancelled by the next key at a 400 ms pace and nothing is kept: revisits 31.95 MB a
   key on all threads (first visits 32.02), GCs 26/9/5 per 12 keys; 2.60 MB a key is LOH strings (the two versions'
   text), the other 92 % the cancelled colour pass; one finished pass 255 MB in 3 s. Keep the tokenizer's progress or
   result for the next visit (the part that clears the churn bar, ~−29 MB a revisit), and the two versions' text if it
   pays. The text pipeline is warm on revisits (r16-5: 0 HarfBuzz calls). Probe `r16-apps\bisect\` (real time) with
   `r16-dotnet\loh\`; with expert 8's suite proposal (h) (all threads with `GC.GetTotalAllocatedBytes(precise: true)`,
   gen counts and LOH bytes on a real clock). Medium; app + Syntax; no API.
10. **gl-tween-burst-nonlocal-growth** (3; r16-3 Candidate 2, measure first) — on GL each burst of tween frames grows
   NVIDIA's resident write-combined memory: scrollbar hover visits Vesper +4.5 / +6.1 / +4.0 MB (DXGI nonlocal 16.0 →
   28.5), Junction +2.0 / +4.0 / +4.0; Vulkan +0.9, nonlocal +0; equal on every build. Run 50 visits in a real window:
   a fix only if it keeps growing (find what Skia or we hand the driver per burst); if it is bounded, record it as the
   driver's pool. Small to measure.

Closed from Waiting by the round 16 survey (→ Examined unless named): a11y-items-on-demand-sooner (→ step 3),
a11y-gate-on-client (→ step 4), apps-junction-big-file-revisit (→ step 9), layout-wide-step-two-frames (a harness
artifact: a `SetWindowPos` from another thread draws 2 frames on a grow step, a posted one inside a batch since
5b9d12dc; on the window's own thread every step draws 1), after-layout-callback (question 51: `Element.OnLayoutChanged`,
5961eaf5, is that hook), a11y-commit-tab-trailing-frame (draws nothing since 8488c132; gone under the gate when no
client asks), junction-chromeparttests-load (no recurrence in rounds 13–16), junction-gitwatcher-burst-test (closed
by ba27c80e: the debounce on a ManualClock, `Forget()` drops the warm-up callback).

## Round 17 build order

Steps 1–8 landed, with the Junction watcher fix 05843505 found on the way; steps 9 and 10 were not taken (the
weekly usage budget) and step 11 stopped before any change for question 72b; all three went back to the ledger's
Waiting at round 18's survey, step 11 as a decided item. The commits are in the ledger's Landed rows for round 17
(moved to this archive at round 19's survey). Moved here at round 18's survey (2026-11-22).

Ranked by expected effect in the real apps over cost (the brief's "Real apps first"); the harness fix first (every
step-ab needs it), then the review objection to 0d624954. Each step names the report lines its brief quotes (`r17-k` =
`17-reports/r17-k-<area>.md`) and measures its real-app case in a guarded real window (the lock
`Global\HultUI-r17-desktop`, the harnesses in session 35903ed7's scratchpad `r17-<area>\`) as well as by step-ab. Resize
steps come from a Win32 timer callback on the UI thread (`dragrelT`).

1. **perfsuite-columns-walk-focus + layout-virtuallist-measure-through-rows** (1; r17-1 REVIEW and Candidate 1, r17-4
   REVIEW, r17-5's lead) — separate commits. (a) First, a harness fix: `ColumnsWalk` (Scenarios.Virtual.cs:127, the
   class at :927) never focuses its list, so `virtual/columns cursor walk 100k item rows` prints "25/25 steps rendered
   nothing", and since 0f72885a every suite run that includes it exits 1 (Program.cs:120), which `step-ab.ps1` (:212)
   refuses: `list.Focus()` after mount (focused: 26.8 cells, 262 KB a step). Check the row renders and a full suite run
   exits 0; (a) is the base for (b)'s step-ab. (b) An ancestor measuring a VirtualList measures it as a leaf, not
   through its realized rows (`LayoutEngine.MeasureSize` :619, an internal virtual on ScrollViewElement): today each
   visible row is laid out at up to three widths it is never drawn at (`RemeasureFlexedCrossSizes` :760 under 8 nested
   `MeasureFlexItems` levels; Junction's code labels at 642 drawn, then 1152, 908, 886). Headless 6 px steps, KB a
   step: Commit unwrapped 66.4–82.9 → 28.2–31.4, Changes unwrapped 70.1–74.8 → 29.5, Commit wrapped 94.0/97.5 →
   62.4/65.7, Changes wrapped 165.5/167.0 → 136.7/136.3, expert 5's f9ca0003 split 71.5–80.2 → 24.0 (re-breaks 3,905 →
   1,396 per 40 steps); real window (AOT, 150 %) Commit unwrapped 70.5/71.9 → 37.5/34.3, Changes 74.8/76.3 → 36.3/36.1.
   Layout boxes and pixels equal in 30 of 30 cases; four suites pass with it on. Behaviour: a VirtualList in a container
   sized from its content loses the width its realized rows gave it (audit: CommandPalette, TableView, InspectorView and
   16 app sites). Prototype `r17-layout\probe-r17.patch`. Run the full suites, the goldens, Meridian and Aperture.
   Afterwards re-count Waiting text-wrap-ranges-per-width's misses and say what is left for it; layout-virtuallist-
   spacer-stale closes if (b) removes the spacer's last reader outside the list. Small; no API, no pixels.
2. **The 0d624954 objection: apps-junction-changes-recolour-same-texts + dotnet-junction-kept-texts-working-set** (4
   with 5; r17-4 REVIEW and Candidate 2, r17-8 REVIEW and Candidate 1) — separate commits. (a) Junction keys a
   working-tree diff's colours by the data generation (JunctionApp.Highlight.cs:285), which every working-tree event
   moves (JunctionApp.cs:887): a save of any file, or a new untracked file, re-reads and re-colours the diff on screen
   from line 1 though its texts did not change, and its colours blink off (bigrepo: 323.6 MB and 13,623 lines,
   uncoloured from 484 to 3,224 ms; Window.cs 27 MB, TextPipeline.cs 6.4 MB), and every kept text becomes unreachable.
   Keep a 64-bit hash of each text with the Working/Staged highlights (repo|mode|path); when the new generation's texts
   hash the same, land the old colours under the new key and carry the kept texts (expected −98…−99 % of the event's
   colour bytes, no uncoloured frames). (b) After a big-file walk Junction holds +48 MB working set since 0d624954
   (ws/private 154.1/163.4 → 202.6/212.2 MB); after a forced compacting full GC heap 12.7 → 23.6, committed 34.5 → 72.8,
   ws 144.9 → 183.1 MB, gen-2s over the scene 9 → 3: the kept LOH strings move when gen-2 runs and leave ~27 MB
   committed free. Measure r17-8's options (UTF-8 or pooled texts, a smaller bound, one aggressive collection when the
   walk goes idle, `System.GC.ConserveMemory`) and r17-4's idle expiry against 3224213b alone, in a real window with
   `gcmem`/`gcfull` (`r17-apps\aotx-*`); keep the one that brings ws within ~10 MB of 3224213b's and keeps the
   revisits' gen-2 win. If none does, stop and bring the trade to the user with the numbers (not needed:
   step 2 landed an aggressive collection at rest). Expert 8's suite proposal (h) as the guard if it can be built without Junction (an AsyncLoader per selection
   of ~30 MB cancelled at 400 ms; committed and ws after a full GC as well as all-thread bytes and gen counts).
   Small–medium; app + Syntax; no API.
3. **syntax-diff-skip-shared-stretches** (4; r17-4 Candidate 1) — `TokenizeDiff`'s old-version walk takes a line's end
   state and spans from the new version's walk when the line has the same text and an equal start state (stage 1 keeps
   each new line's end state, 8 B a line, and a reuse flag; stage 2 tries the expected line, then a hash index of line
   texts, at most 16 tries). Prototype `r17-dotnet\skip\skip-prototype.diff` (CRLF; `git apply --ignore-whitespace`):
   bit-for-bit spans on 9 real pairs, also cancelled every 150 ms and resumed; lines walked bigrepo 13,626 → 7,453
   (285.1 → 156.9 MB), Window.cs @11d3c638 3,156 → 1,668 (14.9 → 8.0 MB), VirtualListElement.cs @0f72885a 3,654 →
   2,064, the ledger archive 7,681 → 4,240; single-hunk diffs gain nothing. Junction headless, a stop on an unvisited
   big file 295.0 → 172.7–175.0 MB all threads, GCs 18/0/0 → 10/0/0; real window Commit open 229.0/258.5 → 169.0 MB. Add
   the 9 B a line kept to Junction's `Bytes`. After step 2. Medium-small; Syntax; no API, no pixels.
4. **reactivity-junction-colours-before-rows, route (b)** (6 with 5; r17-6 Candidate 1, r17-5 and r17-2 on it; Waiting
   junction-review-focus-colours) — when a file's colours land after its rows' first frame, the row shape changes with
   `hl` and `InvalidateRows` makes every row on screen again (JunctionApp.Diff.cs:629–639): a first visit 744.1–822.5
   KB, 2 builds, 2 frames, 68 rows, 514 measures, against a revisit's 365.3–378.4 KB (real window 744.4–817.4 against
   362.5–375.6; the first Commit open 1,202.2–1,221.2 KB). Recolour the realized code labels in place
   (`TextElement.Spans` value-compares and marks only paint for colour-only spans, TextElement.cs:88–103: 0 text
   layouts, r17-5) and skip `InvalidateRows` when the row shape differs only in its highlight; a floor probe that
   skipped the invalidation gave a first visit 474.0–545.6 KB (−36…−40 %). Find out why an invalidated row costs ~7.8 KB
   at paint even when patched in place (keyed rows and no spans: render 263.6–265.4 KB; r17-2: those bytes are rows
   realized in `ScrollViewElement.UpdateContentSize` inside the render pass), its own commit if it pays. Keep a focused
   review control across a landing (junction-review-focus-colours). Probe `r17-reactivity\probe17.patch`
   (`PROBE_KEYROWS`, `PROBE_NOSPANS`, `PROBE_NOINVAL`), `ProbeR17Tests.cs`. Route (a), holding the first frame until
   short colours land, was question 70 (the user: the recommendation, (b) now). After step 3 (it moves when colours land). Small–medium; app; no API;
   the same settled pixels.
5. **reactivity-junction-view-tabs-part** (6; r17-6 Candidate 2; with r17-8's reactivity-vesper-same-folder-down lead) —
   every view switch builds the whole toolbar part (it reads `View`: 52.6–53.1 KB, the tabs 33.8–34.2, the git buttons
   15.9): the seven view tabs in a part of their own (prototype `PROBE_TABSPLIT`, `patch_tabs.py`): headless History
   136.2 → 117.8 KB (−13.5 %), Tags 98.0 → 79.6 (−18.8 %), Overview −12.1 %, Branches −11.5 %, Changes −9.1 %, Commit
   −4.0 %; real window History 134.5–135.2 → 116.3–117.0, Tags 96.9 → 78.7. Try the per-tab form too (tabs read `View`
   untracked and `SetView` bumps the two tabs' revisions: ~24 KB more, History about −31 %, Tags −43 %). Extend
   ChromePartTests; check pixels by frame hashes. In the same step, measure first: with both of Vesper's panes on one
   folder a Down costs 32.9 KB (18 KB in its input) against 2.8 KB (r17-8, not compared with base); a commit only if it
   is ours and clears the churn bar. Small; app; no API.
6. **painting-player-bar-fade-layer** (2 with 3; r17-2 Candidate, r17-3 Candidate 1; question 69: (b), the user 2026-11-19) —
   the video player's control bar fades by its `Opacity` (VideoPlayer.cs:275, :833–870) and holds two Sliders
   (`PaintBounds` null, SliderElement.cs:216) and three Canvas glyphs, so every fade frame draws through a window-sized
   layer that Skia keeps for the window's life: real window Reel (NativeAOT, `ProceduralBackend`) first fade DXGI local
   +12.0 MB, private +13.5 (Vulkan 1920×1140), +32.0 / +22.5 (3778×2044), GL +12.0 / +23.2; with real mpv playing
   (r17-3) Skia's cache 4.27 → 16.27 MB at the first auto-hide. (a) Pixel-identical: skip a subtree whose
   `RenderOpacity` is 0 in `ElementRenderer` (the hidden bar is drawn on every video frame at alpha 0; elements rendered
   a hidden frame 24 → 8, 220 of 220 frames byte-identical). (b) Bounds for the Slider (its content box grown by
   ThumbRadius + 4) and the glyphs (a private `CanvasElement` subclass reporting its border box grown by 2): layer area
   2.19 → 0.152 Mpx; first fade DXGI local +12.0 → +0.0 (Vulkan), +32.0 → +2.0 (3778×2044), +12.0 → +2.0 (GL); scene end
   local −15…−20 %, private −14…−16 %; 4K fullscreen ~48 MB by arithmetic (~96 on F16). Pixels: 50 of 111 fade frames
   differ in 1–2 pixels of the full-screen icon by 1/255 (question 69). Optional in the same step: give Checkbox,
   RadioButton, ToggleSwitch, Dropdown, NumericUpDown, ProgressBar, Spinner, the pickers, Calendar and Expander's part
   their known reach (closes 0569a17d's "unknown paint bounds" note; no app fades one today). Probe
   `r17-painting\probe-r17.patch` with `LayerProbe.cs` (`PAINT_SLIDER_BOUNDS`, `PAINT_SKIP0`), hosts `headless\`,
   `rw\`; r17-3's `rw\` and `fx\bands.y4m` for real mpv. A gated guard like `DialogFadeGpuMemoryTests` for the bar.
   Small; no API.
7. **a11y-atspi-adopt-focus-on-attach** (7; r17-7 Candidate; correctness) — on a tree built from nothing (a Linux reader
   attached, or org.a11y.Status turned on after the app had the focus) `LinuxAccessibilityBridge.ApplyChanges` clears
   `_holderId` (LinuxAccessibilityBridge.cs:340–344) and nothing about the focus is told until it moves; the UIA bridge
   adopts it (WindowsAccessibilityBridge.cs:693–702). AtSpiRig, 1,000 items, the focus landed before the attach: a
   cursor walk sends 0 signals a move (2 when it landed after), a selection Down 2 (4); served lists 0. Adopt the
   focused node as the holder; a Linux bridge test with the focus set before the bridge. Small; no API, no pixels;
   step-ab with `-Filter a11y/` is enough (no other row reaches the code).
8. **text-heights-pass-height-only** (5 with 1; r17-1 Candidate 2, r17-5 EXAMINED; measure first, after step 1) —
   Junction's heights pass asks a full wrapped layout of every row to read one height. The two surveys measured
   different scenes: on 200 rows of real prose (mean 473 characters) the pass is 43–44 KB a Commit step (47 % of its
   bytes, 66 % after step 1) and 105–112 KB a Changes step, with only 4–6 % of the heights moving (r17-1); on the ledger
   commit f9ca0003 8.1 KB a pass (30 %), split 13.7 KB (16 %), C# 1.1 KB (r17-5). Build only the part with no public
   API, an internal height-only ask that allocates nothing, if it clears the churn bar on a real document after step 1;
   a "same line count" width range through `TextMeasure` is public API (not asked). Small–medium; text; no API.
9. **a11y-client-frame-share** (7; r17-8 lead; measure first) — with a UIA client asking for the root, "other" (time
   outside style, layout, render, flush and present) is 26.2 % of Junction's frame time against 3.7 % with none
   (Commit → History 82.8 % against 7.7 %, Commit open 39.9 against 0.2, History Downs 19.3 against 4.4), bytes only
   +2.8–6 %. Count what runs in those frames with a client asking (r17-7: 80 provider calls a key on the UI thread) and
   say what is ours and removable; a fix only if it clears the time bar in timed runs. Medium to measure.
10. **vk-swapchain-two-images** (3; r17-3 Candidate 2; measure first) — a Vulkan window takes 3 swapchain images
   (`minImageCount + 1`, SdlVulkanHost.cs:835): ~19.5 B of DXGI local a pixel against GL's ~13; Reel and Aperture in 4K
   fullscreen hold 3 × 31.6 MB, and two images would save ~32 MB (~8 % of local while playing). Count frames and
   acquire waits in Reel playback and in a timer-step drag with 2 images first, on a maximized window (never fullscreen
   on the user's monitors), mindful of HDR.md:484's image-count hazard; build only if pacing holds. Small code, medium
   risk.
11. **vesper-file-not-its-own-partner** (6; question 72: (b), the user 2026-11-19; step 5's 9dd31b91) — with both panes on
   one folder and the other pane's cursor on ".." or a folder, F3 pairs the cursor's file with the same file in the
   other pane, rings it, and moves the ring with every key, so each key builds the window (29.5 KB a key against 2.2 KB;
   expert 8's real window 32.9 KB). Never pair a file with itself: no ring there, F3 does what it does with no partner.
   First check that F3 with no partner opens the file as usual (if it does not, stop and report); show the ring before
   and after in headless frames. Small; app; no API.
   **Stopped before any change** (r17b11, 2026-11-20): F3 is "Compare files (diff)" (the viewer is Shift+F3); with no
   partner `DiffPartner` (CommanderApp.Diff.cs:254) falls back to `<otherDir>\<name>` and the diff opens in its Missing
   state ("Right file missing", a "Copy left → right" button; `DiffViewTests.WithNothingToPairAgainstTheMissing…`). In
   the self-pair layout that fallback is the cursor's own file, so F3 shows "Files are identical"; the no-partner path
   would call an existing file "not found" and offer to copy it into its own folder. → question 72b.

Steps 9 and 10 (measure-first leads) were not taken in round 17: the weekly usage budget was at 81 % after step 8,
kept for step 11, the full suite and the release. They stay queued for round 18's survey to re-rank.

Closed from Waiting by the round 17 survey (→ Examined unless named): junction-colour-landing-remakes-rows (→ step 4),
a11y-served-item-one-provider-per-tell (r17-7: with the gate a Vesper key is 1.4 KB with no reader asking; with one 2.1
KB, and one provider a tell would save at most ~0.15 KB), vesper-start-focus-event (closed by d19132d8: no reader, no
tree, no event; a reader's first ask adopts the focus with no event), and Suite scenarios (e) (11d3c638's row), (g)
(17100a1e's gated UiTests guard) and (i) (0569a17d's `DialogFadeGpuMemoryTests`); (h) → step 2.

## Round 18 build order

All 14 steps landed (step 12 last, for the 4K; the HDR run of question 74 (c) is owed: the ledger's Waiting
f16-two-images-hdr-run). The commits are in the ledger's Landed rows for round 18 (moved to this archive at round 20's
survey). Moved here at round 19's survey (2026-11-24).

Ranked by expected effect in the real apps over cost (the brief's "Real apps first"); the decided item first, then the
two review objections. Each step names the report lines its brief quotes (`r18-k` = `17-reports/r18-k-<area>.md`) and
measures its real-app case in a guarded real window (the lock `Global\HultUI-r18-desktop`, the harnesses in session
00f54f03's scratchpad `r18-<area>\`) as well as by step-ab. Resize steps that stand for a user's drag are framed by
`WM_ENTERSIZEMOVE`/`WM_EXITSIZEMOVE` (r18-3's `dragrelM`); a bare timer step rebuilds a Vulkan swapchain every step.

1. **vesper-file-not-its-own-partner** (6; question 72b: (2), decided) — with both panes on one folder and the other
   cursor on ".." or a folder, F3 ("Compare files") pairs the cursor's file with itself ("Files are identical"), rings
   it and moves the ring with every key, so each key builds the window (headless 29.5 KB a key against 2.2; real window
   50.8 KB, r18-8). (2): F3 does nothing there, as on a folder, and nothing is ringed; `PartnerStays`
   (CommanderApp.cs:1517) and `DiffTargetPath` (the ring, Pane.cs:807/982) follow the same rule. Round 17's stopped
   brief is `brief-r17b11.md` with `r17b11-*` in session 35903ed7's scratchpad. Small; app; no API.
2. **text-wrapped-size-cache-hit-keeps-range** (5; r18-5 REVIEW and Candidate 1; the review objection to cb97fd19) — a
   size ask answered from the width-keyed `_cache` leaves the row's wrap range at the last drag's far end, so after the
   window returns to a width the view opened at, the next drag breaks every row again (Vesper zh drag: characters
   itemized 364,749 → 434,070, +19 %; prefix tables +26 %). Re-put the layout's range on a size-path hit only (on
   Layout's hits too it ping-pongs: the split view's first sweep 33.0 → 81.8 KB). Prototype `TEXT_SZRESTORE=2`
   (`r18-text\r18-probe.patch`), the second sweep: f9ca0003 split AOT 23.6 → 18.5 KB a step (−22 %; real window 23.6 →
   18.6), unified JIT 19.4 → 16.6, fa73cd91 split 45.6 → 22.8; re-breaks back to round 17's counts. Run round 15's
   real-document equivalence. Small; no API, no pixels.
3. **reactivity-aperture-back-lands-where-it-was** (6; r18-6 REVIEW and Candidate 1; the review objection to aa8b0c6c) —
   Back, Forward, Escape or a rail reopen to a scrolled library grid lands at the top (`LetGoOfGrid` empties
   `_gridList`, so `RevealGridCursor` has no list), though aa8b0c6c and History.cs promise "back where you were
   scrolled"; the first key after costs 279.1 + 75.6 KB, 2 builds, 361 elements. Keep the grid's scroll offset in the
   `Visit` (mouse users too, as documented) and fall back to the cursor's row; make, ring and focus the cursor's card in
   the Back's own frame (PROBE_REVEAL: lands at 2674 with card-m070 focused, the next keys 0.4 KB; PROBE_SCROLLKEEP: the
   mouse case at 2400). Question 76 (a), if answered so, rides along as its own commit. Add a 300-film case to
   ApertureAppHostTests.History. Probe `r18-reactivity\probe18.patch`, `ProbeR18Tests.cs`. Small; app; no API.
4. **elements-context-menu-after-patch + elements-selectable-label-static-wiring + layout-list-children-without-set**
   (1, expert 4 reviews the AOT bytes; r18-1 Candidates 1–3, r18-4's re-rank of elements-selectable-label-lazy-wiring) —
   separate commits. (a) Correctness: `Element.PatchFrom` copies `ContextMenuItems` (Element.cs:1797), and for
   TextInput, TextArea, RichTextEditor and selectable labels that provider is bound to the build's fresh copy, so after
   one rebuild the right-click menu acts on a detached element (Cut, Copy and Paste off; Select All selects the copy).
   Keep an element-owned provider across a patch (a flag set by the wiring), keeping the public getter. (b)
   `WireSelection` (TextElement.cs:280): static handlers that read `e.CurrentTarget`, in one exact 6-entry array: 880 →
   304 B a label (1,552 → 976). (c) `ReplaceChildren` builds a `HashSet` when old × new > 64 (`SetOf`, Element.cs:1523),
   and `SyncVisibleItems` makes a new array at each window move (VirtualListElement.cs:1816): marks or a pooled set, and
   a kept array. Real window (NativeAOT, (b) and (c) together, UI KB a wheel notch): Junction Commit unified 16.7 → 14.7
   (−11.6 %), Vesper reader 15.3 → 12.9 (−15.5 %), compare −10.8 %, History −5.3 %; headless (b) alone −4…−6 % (r18-4: a
   Junction Commit Down −4.3 %), (c) alone −2.8…−5.4 %. Each commit its own numbers; (b) and (c) together clear the
   churn bar. Probe `r18-layout\probe-r18.patch`. Small; no API (a pooled set needs no new Element field).
5. **a11y-uia-disconnect-off-ui-thread** (7; r18-7 Candidate; closes Waiting a11y-client-frame-share) — with a real UIA
   client each `UiaDisconnectProvider` costs 0.56–0.73 ms on the UI thread (the first of a session 3.5–4.0 ms; headless
   never shows it), whatever the client holds. Run the disconnects (and `Detach`/`Release`) for the providers an apply
   lets go on a worker after the frame, drained on `Dispose` before `UiaReturnRawElementProvider(hwnd, 0, 0, 0)`; the
   tests' `ProviderDisconnected` needs a flush. Prototype `ZZ_DISC_ASYNC=1` (`r18-a11y\src18\`): Junction's palette
   close (13–14 disconnects) focus-only client 8.40 → 1.33 ms wall, reader-like 11.12 → 1.16; the first palette Down
   3.48 → 0.12 ms; Commit open −7…−16 %; the client logs show the same events. Aperture's Enter disconnects 19 (~10–14
   ms, extrapolated). The time bar: timed runs with a client asking (r18-7's FlaUI client, `--mode reader`) and step-ab
   `-Filter a11y/`. r18-7's frame-log trap: measure around `RenderFrame` inside `Application`, or by `FrameLog`.
   Small–medium; no API, no pixels.
6. **apps-aperture-artwork-retained** (4 with 2; r18-8 Candidate 1, r18-2's PosterCache lead, Waiting
   aperture-poster-as-hero's cost) — `PosterCache` is bounded by entries (400, PosterCache.cs:80), not bytes, and keeps
   each picture decoded (`SKBitmap`) and as a GPU texture. Real Jellyfin, after 6 item pages: 47 entries, 65.1 MB
   decoded (3 heroes at 2176×1224, 10.2 MB each; a 2000×3000 poster used as a hero, 22.9 MB), private 147 → 331 MB (313
   after a full GC, heap 5.1 MB), working set 144 → 252, DXGI local 81 → 140 MB; O(pages visited). A byte budget for big
   pictures (keep the last 2–3 heroes), and expert 2's answer whether the CPU bitmap can go once uploaded. Measure on
   the real server as the named user (r18-8's `aotp` with `apcache`); only this step's agent signs in. Small–medium;
   app; no API; an evicted hero loads again.
7. **reactivity-aperture-parts-build-on-change** (6; r18-6 Candidate 2) — Aperture's title bar and rail build on every
   `Rerender`, `MarkDirty` and build not marked view-only (17.6 + 31.3 = 49 KB each; Enter 2 + 2 part builds, a library
   first open 4 + 4). Build them only when what they read changes (PROBE_PARTSHAPE: Enter 167.4 → 100.7 KB, −40 %;
   library first open 784.6 → 620.6, −21 %; Forward 78.6 → 61.1, −22 %; part builds Enter 4 → 1), then per-button rail
   parts lit through a `Computed` as 6506ce68 (Enter about −56 %, Forward about −58 %, not prototyped). The prototype
   failed 13 of 120 PartTests and host tests (the oracle's forced full build goes through `MarkDirty`; 2 showed a stale
   rail after sign-out): keep the oracle green. Small–medium; app; no API.
8. **reactivity-aperture-poster-lands-in-place** (6; r18-6 Candidate 3 with r18-8's
   apps-aperture-artwork-landing-rebuilds-view; measure first) — each picture landing calls `RerenderView()`
   (ApertureApp.Cards.cs:339–344) and makes the cards again: a library first open with posters 1,263.0 KB, 12 builds,
   1,039 elements, against 787.6 KB and 4 builds with 404s (real window 1,237.6–1,638.0 KB, 14–21 builds); a failed
   fetch still costs a 32 KB build; an item page open has 6–8 whole-page builds of 92–107 KB (r18-8). Put a landed
   picture into the live cards that show it (as `RecolourKeptRows` does for colours): expected −45 % a first open,
   −45…−50 % a new row. Count data landings against picture landings first (r18-8). `ImageElement.Source` marks layout
   dirty: check the re-measure. Suite proposal (k) as its guard if it can be built. After step 7. Medium; app; no API;
   pixels equal once landed.
9. **apps-aperture-home-shelf-turn-builds-home** (6; r18-8 Candidate 3) — a Down or Up onto a shelf showing another page
   turns that shelf and builds all of Home (ApertureApp.Cursor.cs:243–245, Home.cs:140): real window 128–133 KB and
   2.25–3 frames a Down after walking Right past the first page (a Right within a page 0.7 KB). Each shelf's page as its
   own part: about −75 % a Down. Suite proposal (j) as its guard. After step 7. Small–medium; app; no API.
10. **dotnet-junction-collect-after-big-walk** (4; r18-4 Candidate) — 4434e4fa's one aggressive collection at rest runs
    only after a walk whose texts were kept (`HighlightLanded`, JunctionApp.Highlight.cs:568, through
    `KeepHighlightTexts`), so after a big walk that finished nothing collects: real window bigrepo, after the Commit
    open committed 33.5 MB, working set 134.5; after 3 first visits committed 41.0, working set 144.7, private 155; a
    collection brings the working set to ~120 (−11…−17 %), committed 13.6. Also set `_collectWhenIdle` when a landed
    walk was big (≥ ~2,000 lines or ≥ ~32 MB allocated for it); jrepo's walks keep 0 collections. r18-3: the collection
    costs at most one late frame (a 6–8 ms pause). Extend `HighlightResumeTests`' idle-collection test. Small; app; no
    API.
11. **painting-numericupdown-paint-bounds** (2; r18-2 Candidate 2) + **painting-drag-ghost-layer-bounds** ((user),
    question 73; r18-2 Candidate 1) — separate commits. (a) `NumericUpDownElement.PaintBounds` returns null
    (NumericUpDownElement.cs:342); Vesper's Multi-rename counter row (three of them at `Opacity(0.45f)` by default,
    CommanderApp.Rename.cs:140) draws a layer of the card's clip every frame (1.198 → 0.041 Mpx): real window GL, first
    open Skia +9.13 → +0.50 MB, DXGI local +9.1 → +0.5 (at the end 48.2 → 39.6, −18 %), first-open private +26.4/+27.0 →
    +1.7/+2.4; pixels byte-identical. The border box ∪ the centred value line, grown by 1. (b) The in-window drag ghost
    (`Window.cs:4083`, `:4094`) is an unbounded layer: Junction's repository reorder, real window GL first drag Skia
    +18.25 → +0.50 MB, DXGI local at the end 64.9 → 47.1 (−27 %); 23 of 29 drag frames differ in 2–5 pixels by up to
    6/255 — only on question 73's (b). Probe `r18-painting\probe-r18.patch`. Small; no API.
12. **vk-swapchain-two-images** ((user), question 74; 3; r18-3 Candidate) — on Windows, `minImageCount` images (2 here)
    instead of `minImageCount + 1` (SdlVulkanHost.cs:835): DXGI local Reel SDR playing at 1920×1140 −8.4 MB (−3.1 %),
    maximized-sized −29.9 (−7.8 %); Aperture −16.8…−18.4 %; HDR (F16) −33.8 (−8.3 %) and −179.9 MB (−21.3 %, one pair);
    playback and fades 0 acquire waits over 1 ms; modal-loop drags while a video plays wait up to one refresh in ~40 %
    of frames (3 images: 2 of 57). Build as question 74 says, with `VulkanProbeTests` at 2 images under a validation
    layer proven loaded; keep `+1` off Windows. vk-instance-extensions-once may ride along as its own commit. Small
    code, medium risk.
13. **text-bidi-wrap-ranges** (5; r18-5 Candidate 2) — right-to-left paragraphs have no wrap range, so a drag step lays
    out every one of them again: Vesper's reader on the real README.ar.md, 477 BiDi layouts a step, 98.4–99.6 % with the
    same line starts as before, 90–92 % of the drag's UI bytes (ar 83.4 → ~9 KB a step at 1,440 and 120.7 → ~11 at 960,
    an upper bound; he 82–86 %); real window 97.3 % the same breaks. `ComputeWrappedBidi` tracks the widths its break
    decisions hold for; an equivalence run on realar, realhe and emoji as round 15's. Rare for this user; the scaling
    bar (O(paragraphs) a step). Medium; no API, no pixels.
14. **junction-diff-row-cells-one-label** (6; Waiting, r17b4's lead, r18-6's re-rank; measure first) — a diff row is
    8–10 elements; drawing its number and sign cells as one label each drops 3 elements, ~1.8 KB a made row: by
    arithmetic a first visit −11…−12 %, a revisit −16 %, a row scrolled in −19…−24 %. Measure first; the number columns'
    pixels must stay equal. After step 4. Small; app.

Closed from Waiting by the round 18 survey (→ Examined unless named): text-wrap-ranges-per-width (r18-5: on top of round
17's steps 1 and 8 the 4-range memo moves 33.0/23.7 → 33.1/23.0 KB a step), vk-drag-steps-dropped (r18-3: a timer step
outside the modal loop rebuilds the swapchain every step, a user's drag 1–2 times a drag; timer steps also drop on GL
while a video plays; r18-8's ~30–45 updates a second in a user's drag is inferred, not measured),
window-setroot-component-not-mounted (r18-6: not perf; no root component overrides `OnMount`; a framework gap outside
plan 17), a11y-client-frame-share (→ step 5), elements-selectable-label-lazy-wiring (→ step 4 (b), static wiring
instead), junction-diff-row-cells-one-label (→ step 14), vk-swapchain-two-images (→ step 12),
vesper-file-not-its-own-partner (→ step 1), and Suite scenarios (h) (4434e4fa's test is the guard).

Waiting items closed at round 18's release (moved here at round 19's survey): the Meridian RunnerView flake
(gated in cee9143c, green in CI run 45156444317) and the release merge's shelf arrows (done in 5ea78f1e).

- **meridian-runnerview-build-count-flake** (tests; r18b4; fix before round 18's full suite) — Meridian's RunnerView
  tests fail "N builds of the results for 15 results" in full-suite runs only: 4 of 20 runs at e1ba5b31; with archived
  trees step 4's code 1 of 6 and the base 2 of 6; they pass alone. Results that land within one main-thread drain get
  one build, so the count is a timing race in the test, not a change of this round. CI may hit it. A fix agent makes the
  test deterministic (a gate or a count that does not depend on the drain) before the full suite.
  Round 18 (pre-suite): fixed in cee9143c (`TestHttpServer.Gate` releases one request at a time, each result built
  before the next lands; the reverse edit still fails; 40 of 40 inside a whole-solution run). The old test also passed
  160 of 160 under four loads, so the flake was not seen first; the gate removes the race by construction. Close after
  round 18's CI.
- **release-merge-main-shelf-arrows** (release, fix at round 18's merge; r18b9) — main is 9 commits ahead (framework
  ContextMenu 783be68f, Button/Checkbox mnemonics, Dropdown/DatePicker, TableView sort, Application light/dark, a
  long-range scrollbar; Aperture 05cbcb5e, merged ded8c471: Up and Down move shelf to shelf with no page turn and the
  cursor's card scrolls into view). Step 9 conflicts at the end of `MoveRingWithoutBuild`: resolve to `if (turned...)
  ... else FocusCursorCard(laidOut: true);` (`AfterHomeShelfBuild` already calls `FocusCursorCard()`, which on main also
  scrolls the card into view after the frame). Rewrite `HomeShelfTurnTests`' Down/Up steps and guard (j)'s Down for
  main's arrows (the turn is then Right/Left past a page end and Next/Previous). Check step 4's context-menu-after-patch
  against 783be68f. Run the full suite on the merged tree.
  Round 18 (pre-suite): DONE in 5ea78f1e (three conflicts: `MoveRingWithoutBuild` as above; `FocusCursorCard` keeps
  question 77's handover and main's scroll-to-card; Home.cs keeps step 9's shelf parts with main's `AddCursorShelf`;
  `HomeShelfTurnTests` rewritten for Right/Left and Next/Previous, Down/Up assert no build, all 4 still fail under their
  reverse edits). Step 4 and 783be68f both hold (fa24cae2's keyboard-menu test). main then moved again (74e7ba9c, GPU
  pixel-frame upload): merged by the full-suite agent.

## Round 19 build order

Steps 1–10, 11 (b), 12 and 13 landed; step 10b (the HDR run of question 74 (c)) was measured and declined (F16
keeps 3 images); step 11 (a) was measured and not kept for pixels, then approved as question 82 (b) and became
round 20's step 1. The commits are in the ledger's Landed rows for round 19 (moved to this archive at round 21's survey).
Moved here at round 20's survey (2026-12-04).

Ranked by expected effect in the real apps over cost (the brief's "Real apps first"); the two review objections first.
Each step names the report lines its brief quotes (`r19-k` = `17-reports/r19-k-<area>.md`) and measures its real-app
case in a guarded real window (the lock `Global\HultUI-r19-desktop`, the harnesses in session e91920b9's scratchpad
`r19-<area>\`) as well as by step-ab. Questions 79–81 were answered with the recommendations on 2026-11-24, so steps 10, 12 and 13 go ahead too. Every
Junction fixture is a copy reset with `git reset --hard HEAD` first (shared scratch fixtures have been thinned: Waiting
scratch-fixtures-thinned).

1. **a11y-served-item-tell-first** (7; r19-7 REVIEW and Candidate 1; the review objection to ea71cc0a) — when a list
   crosses from ≤200 items to >200, the eager item providers the apply lets go are told gone on the worker, but in the
   same frame the focus event is raised on a new served `UiaVirtualItem` with the same runtime id
   (`VirtualItemId.ForSlot`); `TellFirst` guards only `ElementRef`, not `NativeVirtualItem`/`NativeVirtualItemSimple`,
   so when the worker's `UiaDisconnectProvider` lands after the raise the client cannot read the focused item
   (COMException ELEMENTNOTAVAILABLE). Real window, Vesper 3 → 1,001 entries with a reader-like client: the focus event
   lost in 4 of 12 crossings. Prototype (`TellFirst` when a served item is made while anything is untold): 0 of 9, but
   it told 1 provider on the UI thread in 1 of 3 crossings (4.5–4.7 ms in that frame); prefer queueing the raise behind
   the tell on the worker. r19-7's client (`r19-a11y\rw\client\`, FOCUS-UNREADABLE) and tree `r19-a11y\tree\`.
   Small–medium; no API, no pixels.
2. **dotnet-aperture-picture-body-deadline** (4, expert 6 reviews; r19-4 REVIEW and Candidate 1, r19-6 REVIEW; the
   review objection to e8b37be9) — `FetchAsync` (PosterCache.cs:369–376) sends with `ResponseHeadersRead` and no token
   and reads the body with `ReadAsByteArrayAsync()` and no token; `HttpClient.Timeout` (20 s, :90) covers the send only.
   A body that stalls after its headers never lands: its slot is held for the session (8 stalls: 0 of 4 healthy pictures
   at 60 s), and since e8b37be9 each `ArtWait` (ApertureApp.Cards.cs:445–466) keeps its waiting element and the detached
   page above it (headless, 160 films, 8 stalled bodies: heap 1.72 → 41.06 MB over 100 open/back cycles and 150 pages;
   4,885 waits for 443 URLs; clearing the off-tree waits 2.18 MB). One deadline that covers the body; drop waits whose
   element left the window only after a frame is drawn (never inside a build: a kept Home shelf's cards are unhosted
   during the app's build), and drop duplicate links. The real server stalled no body in 186 downloads (r19-8): a
   robustness fix kept for the leak bar. Guards: a `PosterCache` test with a stuck body stream; an `ArtworkLandingTests`
   case that leaves pages while pictures stall. `JunctionApp.Markdown.cs:595` (a body read with `CancellationToken.None`
   in `Sync()`) may ride as its own commit. Probes `r19-dotnet\stall\`, `r19-dotnet\aperture\`. Small; app; no API.
3. **reactivity-vesper-tab-builds-both-trails** (6; r19-6 Candidate 1) — a change of the active pane builds both path
   trails (`MarkViewDirty` moves `TrailRevision` for both panes, CommanderApp.Parts.cs:116), though only the drive
   label's colour reads the active pane (CommanderApp.Pane.cs:654–659): recolour the live drive labels instead (a `Ref`,
   `TextColor`, `MarkStyleDirty`). Prototype `PROBE_TRAIL` (`r19-reactivity\probe19.patch`): Tab headless 96.7–107.4 →
   15.9–27.2 KB (−75…−84 %), trail builds 2 → 0; real window AOT 82.8–83.6 → 16.4–17.3 KB (−80 %), made 61 → 9; frames
   byte-identical. One PartTests assertion pins the old behaviour: make it check the live label against a full build.
   The result-set pill (`BuildResultsBreadcrumb`) needs the same or keeps building. Small; app; no API.
4. **gl-vulkan-rest-purge** (3, expert 2 reviews; r19-3 Candidate, r19-2 REAL WINDOW and its comment under WAITING;
   closes Waiting skia-rest-purge-vulkan) — once a Vulkan window has drawn no frame for a rest (a loop deadline like
   `SizeRestPurgeAt`, one wake a rest), purge what the last frame did not draw with: `PurgeUnusedResources` with a
   cutoff no later than the start of the last presented frame (`SizeRestPurge.TakeDue`'s rule), then a scratch-only
   purge (upload staging is freed only by it). Aperture fake library, a 40-Down walk then Back to Home: Skia 59.85 →
   8.93 MB, DXGI local 91.30 → 47.30 MB (−48 %), private 225.4 → 180.5 (−20 %, 2–4 s behind) (r19-3); after 6 item pages
   DXGI local −31 %, staging 12.2 → 0.08 MB, private −12.7 % (r19-2). A redraw re-uploads nothing; Forward re-uploads
   the posters on screen in its one frame (+6.7 MB, no blank frame). GL is excluded (NVIDIA GL gives no DXGI memory
   back). Choose a rest long enough that reading a page does not pay a re-upload on Back (≥10 s suggested); check frames
   after the purge byte for byte and time the re-upload frame. Host `r19-gl-vulkan\start\` (`purge:do|dry`). Small; no
   API, no pixels.
5. **layout-list-row-drop-keeps-ancestors** + **label-focus-no-clipboard** (1; r19-1 Candidate 1 and WAITING) — separate
   commits. (a) `DropGathered` (VirtualListElement.cs:1179–1192) calls `MarkLayoutDirty` when a list lets go of rows
   whose state changed, which resets every ancestor's MeasureCache; since 5986d087 a list's own size never depends on
   its rows, and the next frame's `UpdateContentSize` → `LayoutVisibleChildren` places the dropped rows: mark paint
   only. Prototype (`r19-layout\probe-r19.patch`, `NoDropLayout`): Junction Files tree onto a folder layouts 64.8 → 8.0,
   container measures 227 → 0, leaf 176 → 14, content 112 → 6; Commit file tree onto a folder layouts 64.5 → 11.9,
   measures 162 → 1.3; the real window gives the same counts; 280 frames byte-identical; bytes 0 to −1 KB, so the time
   bar decides (step-ab). (b) Correctness: `Window.OnFocusChanged` (Window.cs:1008–1035) hands the clipboard to text
   inputs only, so a selectable label focused by `Element.Focus()` or a reader's focus request
   (`AccessibilityActionRouter.RequestFocus`) gets none and Ctrl+C or the menu's Copy copy nothing: `if (element is
   TextElement { Selectable: true } label) label.Clipboard = Clipboard;` with r19-1's two tests. Small; no API, no
   pixels.
6. **apps-junction-tree-cursor-rows-only** (6; r19-1 Candidate 2, r19-6 Candidate 2) — Junction's Files tree and Commit
   file tree build the whole view when the cursor steps onto a folder, back onto the open file or past the end
   (`MarkViewDirty`, JunctionApp.Files.cs:584–594, JunctionApp.Commit.cs:953–960): move the ring on the live list
   (`RenderWithState`, `CurrentIndex`, `ScrollRangeIntoView`) instead. Expert 1's Files prototype
   (`r19-layout\probe-r19.patch`, `AppCursor`): a folder step 54.4 → 9.1 KB, 1 → 0 builds (−83 %; −85 % with step 5),
   Down at the end 45.4 → 0.2 KB, 0 of 280 frames differ; real window today 52.6 KB (Files) and 79.9 (Commit) a key.
   Also: keep the `Open` flag (CommitTreeRowItem, Commit.cs:816–818); move the ring when the cursor lands back on the
   open file; a reader hears the new row (raise selection or focus on the live row); keep the keyboard where a build
   left it; keep `_pendingFilesTreeScroll`/`_pendingScrollToSelected`'s least-scroll rule; re-check Blame.cs:55 and
   Review.cs:1600. After step 5. Small; app; no API.
7. **dotnet-junction-changes-diff-kept-whole** (4 with 6; r19-4 Addendum, r19-8 Candidate, r19-3 REAL WINDOW, r19-6
   REVIEW) — the start's full preload (JunctionApp.cs:470 → `PreloadViews` → `EnsureChangesLoaded` → `ReadChanges`,
   JunctionApp.Changes.cs:170–173) runs `GetWorkingDiff` staged and unstaged and keeps every file's parsed diff in
   `ChangesData` (180–244 B a kept line), with Changes not shown. Real window (r19-8, jrepo, a fresh copy a launch):
   clean working set 105.9 MB; 32k changed lines 115.4 (+9 %); 267k 173.0 (+63 %); 783k 332.7 (+214 %); r19-3's 2.46 M
   deleted lines a 640 MB heap and 907 MB working set; headless big deletion heap at rest 86.7 MB, start allocation 256
   MB. Keep the file lists; parse a file's diff when it is shown (or keep the raw patch, ~1 B a character, and parse on
   first show), with d9a59972's cap. First check what reads every file's hunks (counts, search, the review composer,
   line and hunk staging, the "No textual changes" rows, the untracked synthesis). Fixtures `r19-dotnet\fx\jdel-docs`,
   `jdel-big`, `r19-apps\fx\jdel-*`. The load's timing moves: run Junction's tests on Fedora. Medium; app; no API.
8. **text-textarea-wrap-ranges** + **suite-bidi-rows-fresh-session** + the cref nits (5; r19-5 Candidate, WAITING and
   REVIEW) — separate commits. (a) A TextArea resize step searches every wrapped hard line again, though 92–97 % keep
   the same rows: keep for each line the width range its breaks hold for (`FindLineBreak`'s two deciding probes, lo fits
   and lo+1 does not, intersected over its rows; 2 floats a line beside `_lineWidths`) and reuse the rows inside it,
   only where the prefix table is monotonic near lo. Headless, a 1 px 40-step drag: Meridian archive at 960 140.9 →
   ~49.9 KB a step (−65 %), ar 629 → ~144 (−77 %), emoji −54 %, big ja+zh −28 %, TODO.md −23 %, ja −20 %, Junction Files
   on the ledger −42…−56 %; real window Meridian archive 153.3 → ~55.9 (−64 %), Junction 40.3 → ~29.6 (−27 %); itemizing
   ~298k → ~20k characters a step on the archive. An equality corpus against `ClustersByRow`/`FitsByCount = false` on
   the real fixtures. Probe `r19-text\r19-probe-ta-suite.patch`, `TaProbe.cs.r19`. (b) Warm the BiDi and plain wrap
   resize rows with an untimed 40-step sweep 2 px off the timed widths (`DragWidth(i, from: 1042)`) and re-take their
   baselines (bidi wrap 150 40.2 → 11.6 KB, rtl Hebrew 33.8 → 8.5: 5 timed steps then read the 200-step steady state).
   (c) `r19-text\cref-fix.patch`: CS0419 at MeasurementCache.cs:393 and CS1574 at :358. Medium; no API, no pixels.
9. **dotnet-vesper-viewer-walk-cancel-collect** (4; r19-4 Candidate 2) — Vesper's viewer and diff colour walks
   (`StartViewerHighlight`, CommanderApp.Viewer.cs:307–326; CommanderApp.DiffHighlight.cs:46–63) run `TokenizeLines`
   with no token (a cancellable overload exists, SyntaxHighlighter.cs:198), and nothing collects at rest after. Real
   window AOT, an 8,000-line C# file: the open allocates 55.0 MB; at rest after the close working set 133.4–133.6 MB
   (86.1 before), GC counts frozen; three 150 ms flips +81.7 MB; headless one aggressive collection −26 MB working set
   (−22 %). Cancel the walk when the view closes or moves on, and run Junction's 58a4fc26 rule (≥ 2,000 lines or ≥ 32 MB
   allocated, then 2 s with no input) for one aggressive collection, inside Vesper (a shared framework helper would be
   public API: ask). Probe `r19-dotnet\vwalk\`. Small; app; no API.
10. **a11y-item-renames-unfetched** (question 80: (b), decided; 7; r19-7 Candidate 2) — real window, Vesper 151 ↔ 191 entries
    with a reader-like client: 153–154 Name raises, 5.0–5.2 ms of a 6.6–6.7 ms frame (12,300 provider calls plus 13,800
    QIs); focus-only 1.6–2.0 of 4.1–4.4 ms; bridge off 1.35–1.41 ms. Raise no Name change for an item node that has no
    native object yet: the frame to ~1.7 ms (−75 %). After the first navigation 160 native objects persist (the first
    raise makes them), so the rule is "no native yet". UIA only. Small; no API, no pixels; the event stream changes.
11. **painting-aperture-hero-band** + **painting-mnemonic-cue-frames** (2; r19-2 Candidate, r19-7's 559aeffb lead) —
    separate commits. (a) Aperture decodes each hero at the full height of its asked width but draws it `Cover` into a
    box at most 420 logical px tall (`HeroHeightAt`, ApertureApp.Cards.cs:651–659): crop the decoded picture to the band
    its box can show, plus a margin, before it becomes a `SkiaImageSource`. Fixture: a 1408×2112 texture (11.34 MB)
    drawn into 1376×396 (18 % of its rows); real backdrops at 100 % are 1408×793 (r19-8: ~51 % shown); by arithmetic at
    150 % in 1440×900 −4.9 MB a hero × 2 heroes × (pixels + GPU) ≈ −19 MB (−6 % private at Home), maximized on the 4K ≈
    −90 MB. Frames byte-identical (an integer-aligned band); decide whether `HeroBytesKept` then keeps more heroes or
    less memory. Measure on the real server as the named user (only this step's agent signs in). (b) 559aeffb's
    `SetMnemonicCues` marks the root paint-dirty on every Alt down and up in every app (1 frame an Alt press headless, 2
    in a real window) though no app uses `UseMnemonic` or `MenuBar`: repaint only when the window shows a mnemonic
    (question 63's rule: a bare modifier draws nothing). Medium; (a) app, (b) framework; no API.
12. **reactivity-aperture-keep-back-page** (question 79: (b), decided; 6; r19-6 NEEDS THE USER) — only if (b): keep one page
    (Home or a grid) hidden while away, dropped on sign-out and on a scale or theme change: Back about −85 % (~286 KB,
    285–297 elements made). Medium; app; an exception to REACTIVITY.md's let-go rule, written there.
13. **junction-keyboard-row-menus** (question 81: (a), decided; 1; r19-7 REVIEW of 783be68f) — only if (a):
    `FindContextMenuOwner` asks a focused list's current or selected row first, so Shift+F10 and the Menu key open a
    row's menu (Junction's 18). Small; framework; behaviour change with a test.

Closed from Waiting by the round 19 survey (→ Examined unless named): skia-rest-purge-vulkan (→ step 4),
a11y-item-renames-unfetched (→ step 10, question 80), label-focus-no-clipboard (→ step 5 (b)),
suite-bidi-rows-fresh-session (→ step 8 (b)), aperture-postercache-slot-stall (as perf; its correctness half → step 2),
aperture-item-page-first-build (settled by 47392330, 67cc7596 and e8b37be9), vk-fifo-probe-tests-200hz (not reproduced),
and Suite scenarios (f).

## Round 20 build order

Steps 1–4, 6, 7 (a), 8, 9, 10 (a) and 11 landed (step 4 as 4b, the cut after the submit on the direct swapchain
path only); steps 5, 7 (b), 10 (b) and 12 wait for questions 84–87 and were carried into the ledger's Waiting at
round 21's survey. The commits are in the ledger's Landed rows for round 20 (they move here at round 22's survey).
Moved here at round 21's survey (2026-12-06).

### Round 20 build order

Ranked by expected effect in the real apps over cost (the brief's "Real apps first"), after the two decided steps; the
two review objections next. Each step names the report lines its brief quotes (`r20-k` = `17-reports/r20-k-<area>.md`)
and measures its real-app case in a guarded real window (the lock `Global\HultUI-r20-desktop`, the harnesses in this
session's scratchpad `r20-<area>\`; call `SetThreadExecutionState` inside the try that releases the lock: experts 1 and
7 each abandoned the mutex on its argument error) as well as by step-ab. Every Junction fixture is a copy reset with
`git reset --hard HEAD` first (Waiting scratch-fixtures-thinned). Items marked (user) wait for their question; the rest
of their step goes ahead.

1. **painting-aperture-hero-band** (question 82: (b), decided; 2; round 19 step 11 (a)) — from branch
   `claude/q82-hero-band` (ad75ec20, the saved patch on d9eed705, unverified): bring it onto this round's base, re-prove
   it with step-ab, the real Jellyfin numbers (Home after 6 pages, 1440×900 and filling the 4K at 150 %) and the tests,
   and reverse DECISIONS.md's "Aperture keeps a hero's whole picture" entry. Round 19 measured hero pixels 19.3 → 11.4
   MB, DXGI local −6…−9 %, private −8…−10 %; frames differ by 1 level in at most 0.21 % of a hero's pixels (approved).
   Small; app. Landed: c89f81c5 (captures 0eef78e7).
2. **junction-row-menu-lists-focus** (question 83: (a), decided; 1, with 7 for readers; round 19 step 13) — the Files,
   Commit and Changes views and the 14 other lists with row menus (Branches, Tags, the sidebar…) take the focus when
   nothing else holds it, as History does, so Shift+F10 and the Menu key reach their row menus. r20-7: a menu open costs
   5.18 KB a11y, 1 focus and 1 structure event, Down 1.28 KB; the open's 234 KB on all threads is mostly the overlay
   make (r20-6: 156–163 KB, 0 builds). One more Tab stop and a reader focus event when a view opens. Small; app; its own
   commit with tests. Landed: 680542a1 (captures beb5d408): Files, Commit, Changes, Branches and Tags; the rest →
   question 90.
3. **reactivity-aperture-kept-page-evicted-pictures** + **reactivity-aperture-kept-grid-focus** (6, with 4; r20-4 REVIEW
   and Candidate, r20-6 C1 and C3; the review objection to d3a18814) — separate commits. (a) `PosterCache.Trim` disposes
   a kept page's pictures (`DisposeEvicted`, PosterCache.cs:464) and `ShowKeptPage` shows the page with no build, so
   those tiles draw nothing (`DrawImage` returns at a missing bitmap, SkiaRenderContext.cs:1690). Headless, 600 fake
   films, 400 item pages: 42 of 53 kept pictures disposed, 0 asked for again; an un-kept Home asked again for all 11 it
   lost. Real server: the trigger is about 30 film pages (r20-8). Fix per r20-6 C1: find them by `Source is { IsLoaded:
   false }` (not by `Key`, which `ShowPicture` sets to null), the URL from an app-side
   `ConditionalWeakTable<IImageSource,string>` filled where PosterCache makes the picture (no element field: 4cbb3556),
   then for each: `Key = url`, `PictureLook(element, null)`, `_posters.Get(url, null, inPlace: true, out own)`, an
   `ArtWait` registered as `Waiting` does (`WithRef`, `_artWaits`, `AskToPruneArtWaits`), and `ShowPicture` at once if
   `own`. Back stays 13–15 KB plus one landing a lost picture. Guard: a `KeptPageTests` case with a small cache capacity
   (0 disposed sources after landing, requests equal the pictures lost, no build). Not an eviction counter in `IsStale`
   (every Back would build once the cache is full). (b) After a resize while away the kept grid comes back with nothing
   focused (a full build focuses the cursor card): focus the live cursor card after `ShowKeptPage`, or count the columns
   a row in `IsStale`. Small; app; no API; (a) brings back pictures that should have shown. Landed: d1d72d3f (a),
   670a7cfa (b), captures cd8ac3a4.
4. **gl-vulkan-rest-cut-after-submit** (3, with expert 2's probe and credit; r20-2 and r20-3 Candidates; the review
   objection to d2fa02ee) — take the Vulkan rest purge's cutoff at the end of the last frame's own flush and submit,
   rounded down, instead of at Present's start rounded up (`RestPurge.TakeDue`; `_rest.Presenting`,
   SkiaVulkanRenderSurface.cs:565), so the first rest frees the page a keyboard Back left. Aperture grid walk then
   Escape, 4K at 150 %: shipped 102 resources / 21.37 MB, DXGI local 85.36 MB; the cut 58 / 14.46 MB, local 73.36–74.36
   MB, private −11…−13 MB (DXGI local −13…−14 %); no over-purge (6–7 resources made again after the rest on both sides).
   Start from `r20-painting\probe-r20.patch` (`PAINT_RESTCUT=submit`). `RestPurgeTests` pins rounding up and needs its
   intent changed; add a VulkanProbeTests case where Back is the last frame before the rest; measure `SizeRestPurge`
   (the same rule) separately before changing it (`VulkanProbeTests.AfterSizeChangesRest_TheWindowKeepsOneStencil`).
   vk-instance-extensions-once rides along only if Init is touched. Small; framework; no API, no pixels. Landed as 4b:
   50b6d405 (captures 51722432), the cut after the submit on the direct swapchain path only; the first attempt (every
   path) failed the f16-offscreen guard and was reverted.
5. **layout-pan-moves-live-cells** (question 84, user; 1; r20-1 Candidate) — `HorizontalPan.PanTo`
   (HorizontalPan.cs:107) calls `_onChanged()` and the apps' row shapes hold the offset (CommanderApp.cs:3691, 3706,
   3725, 3735; CommanderApp.Viewer.cs:566; CommanderApp.Diff.cs:744; JunctionApp.Diff.cs:692 and :926), so every pan
   step remakes every visible row: real window, Junction commit diff 252–253 KB and 240 made a step, Vesper reader
   290–312 KB and 293 made; headless Vesper compare 487 KB and 506 made; a trackpad swipe at 60–120 events a second is
   15–58 MB/s. Prototype (`r20-layout\probe-r20-final.patch`): `PanTo` sets `Margin.Left = -Offset` on its live cells,
   calls `MarkLayoutDirty()` and `FollowOnScrollbar()`, and skips onChanged: 4.9–9.4 KB and 0 made a step, layouts −44
   %, one hover hit test fewer; SHA-256-identical pixels in four scenes. Untested: an active find bar's reveal, which
   also goes through PanTo. Not prototyped: a paint-time shift like Sticky's, which would also drop the remaining
   layouts and measures. Small–medium; framework and apps; no pixels.
6. **reactivity-junction-blame-keeps-rows** (6; r20-6 C2; the real-app half of grid-tableview-keeps-rows) —
   JunctionApp.Blame.cs:117: the two-argument `RenderWith((l, _) => BlameRow(...))`, `runStart` once a blame result
   (cached by the `lines` reference), and rows made again when the content, `DiffCodeSize` or `CodeFont` changes.
   Headless, blame on Window.cs, 39 rows: folder Right/Left 441.0 → 56.9 KB (−87 %), a filter key 460.5 → 75.5 (−84 %),
   a resize step 205.5 → 77.9 (−62 %); 0 pixels differ. Real window: a tree toggle 435–448 KB and 328–340 made, a 360 px
   drag 1.1–1.4 MB and 820–852 made. About 15 lines; app; the risk is a missed input (stale rows). Landed: 34dc7caa
   (captures 9f21f4e9).
7. **apps-aperture-kept-page-swap** (6, with 8 and 4; r20-8 Candidate (a); after step 3) — `KeepPage` drops the kept
   page before `ShowKeptPage` (`DropKeptPage`, ApertureApp.KeptPage.cs:115), so Back, Forward or the rail between Home
   and a library never reuses it: real server, 4K at 150 %, Back to Home from a library 223.7 KB, Forward 185.7, against
   29.7–51.9 KB for a kept Back. (a) When the page arrived at is the kept one, take it out before keeping the page left
   (still one page): about −80…−88 % on those navigations. (b) (question 85, user) Home kept beside the last grid (two
   pages, about +0.27 MB). Add Suite scenario (l) as its guard (8). Small; app; no API, no pixels. Landed (a): 58d2230e,
   Suite scenario (l) as an Aperture.Tests walk 62536488, captures 5292a6cb; (b) waits for question 85.
8. **reactivity-vesper-markdirty-all-parts** (6; r20-6 C4) — separate commits. (a) The Rename and Options fields call
   `MarkDirty`, which builds every part on every key (CommanderApp.Rename.cs; CommanderApp.Options.cs:112):
   `MarkViewDirty` drops a key 310 → 132 KB (−57 %) with an identical frame; Vesper's Rename preview list
   (`RenderWith(RenameRow)`, Rename.cs:286) rides along if it pays. (b) `OnWindowResized` (CommanderApp.cs:3526) calls
   `MarkDirty` when `WindowFitChanged`: a 360 px detail-view drag costs 778–786 KB, 3 builds, 33 part builds and 477–486
   made (parts about 92 % of a resize build); bump `TrailRevision` and build the view only. Small; app. Landed: bcf61ca3
   (a), 8a9140a8 (b), captures 366d43e0.
9. **text-textarea-fractional-drag-shapes** (5; r20-5 Candidate; diagnose first) — at fractional layout widths (every
   resize at 150 %), a TextArea's first drag with wrap ranges shapes nearly as many words with their cut points as
   searching every line does: Meridian archive at 960, headless, 144.2 KB a step with 2/3 px steps and ranges, against
   57.9 with 1 px steps and 143.1 without ranges; 6,496 of 7,953 HarfBuzz calls are prefix-table segments under
   `MeasurePrefixes`; real window 157.8 against 155.5 KB a step (6.3 MB a drag), UI-thread cycles 18.8 against 45.7 M.
   First log, for each search at fractional widths, which windows shape which words; build only a fix that is not a
   trade (ceiling: −58 % first-drag bytes at 150 %). Medium; no API, no pixels. Landed: 51c6accf (captures c6e740ce);
   the cause was a width near a multiple of the advance, not fractional widths.
10. **a11y-placeholder-name-patch** (7, low; r20-7 Candidate) — the Placeholder setter (4a73919d) notifies Name, but the
    leaf patch requires `AccessibleTextSource is null` (Window.cs OnElementPropertyChanged), which TextInput no longer
    meets since ac61ace7, so with a client a placeholder change rebuilds the whole a11y tree (O(window)): let a Name
    change on an element with a text source take the leaf patch. Not measured; no app changes a placeholder often. (b)
    (question 86, user) caret geometry for single-line fields. Small; framework; no API. Landed (a): 4c0fb610 (captures
    bfca25a9); (b) still waits for question 86.
11. **saveframe-test-read-retry** (4, tests; r20-4 Waiting; was saveframe-request-png-race) — the writer already writes
    `<path>.partial` and moves it into place (`WriteWhole`, Window.SaveFrame.cs:131–138, since da072679), so CI's
    failure (run 45559316130 attempt 1) was the test reading too early: read the bytes with a short retry on
    `IOException`, decode from memory, and assert non-null with a message. Tiny; tests only. Landed: b79a2b2e (tests
    only; made by the orchestrator, no agent).
12. **reel-desktop-no-http-stack** (question 87, user; 4; r20-4 NEEDS THE USER) — only if (a) or (b): keep `HttpClient`
    out of the Windows apps' NativeAOT exes (Reel 10,399,744 → 7,960,064 B, −2.33 MiB; Aperture −79 KiB). Small;
    framework (HultUI.Media.Mpv).

Closed from Waiting by the round 20 survey (→ Examined unless named): saveframe-request-png-race (as product; its test
half → step 11). grid-tableview-keeps-rows stays: its real-app half is step 6.

## Needs the user, rounds 1–4

Round 4 questions, all answered 2026-10-13 (recommendations taken). Recommendations in brackets.

1. **text-textarea-mono-ascii-fits:** may a TextArea treat a printable-ASCII line in a proven
   fixed-pitch face (all 95 printable ASCII one advance, "MM" two) as fitting when (n + 1) × advance ≤
   width, without shaping it — as Junction's diff and Vesper's comparison already do? JSON open −86 %
   bytes, −4.15 MB kept after close, TODO.md −27 %. Risk: a mono face that kerned ASCII past one
   advance across a line would draw it clipped instead of wrapped. [Yes.] → **yes** (2026-10-13).
2. **text-open-measures-every-line (full):** may a TextArea measure only the lines on screen and
   estimate the rest of the scroll extent, refining it as lines are drawn (the scrollbar can shift)?
   [Not now: question 1 covers the apps' cases.] → **not now** (2026-10-13).
3. **Foreground UiTests:** WinFormsHostSampleTests and WebViewAccessibilityTests (12 facts) take the
   foreground on purpose for Tab traversal. Run them only with an explicit opt-in (e.g.
   `HULTUI_UITESTS_FOREGROUND=1`) so a `HULTUI_UITESTS=1` run never takes focus? [Yes, opt-in.] → **opt-in** (2026-10-13).
4. **idle-wake-latency-p90:** close the watch item as OS behaviour (a long-parked thread resumes
   slowly now and then; only ~60 wakes/s would hide it), or run the latency probe once with its window
   focused by hand? [Close it.] → **closed** (2026-10-13).

Reminder: remove the "aperture-survey" devices on jellyfin.home (rounds 2–4) and revoke the API key
when the work is done.


Round 3 questions, all answered (14–15 on 2026-10-10, the rest on 2026-10-11). Recommendations in brackets.

1. **mpv-vo-thread-minimized:** turn the video track off while minimized (`vid=no`; Chromium does
   this for background video)? Reel minimized: process CPU −38…−71 %; at every restore video
   resumes 84–300 ms late (today 5–36 ms), A/V sync off by up to 170 ms for ~1.3 s, a 66–68 ms audio
   stall in 2 of 3 runs. [Keep today's behaviour.] → **keep** (2026-10-11).
2. **Pointer moves once per frame:** (a) every pointer-move handler runs at most once per frame
   that may be drawn, with the last position (as browsers do; a drawing app would lose points
   without a coalesced-points API), or (b) only the splitter, pan, slider and scrubber? [(b).] → **(b)** (2026-10-11;
   first answered (a), changed to (b) the same day).
3. **ToastHost:** `onChanged` runs on appear, change and go only, not per fade step? [Yes.] → **yes** (2026-10-11).
4. **SelectionColor:** with reconcile-restyle-on-change, an app-set `TextElement.SelectionColor`
   would start to show (today the theme overwrites it; no app sets it)? [Yes.] → **yes** (2026-10-11).
5. **Animation clock** (with runtime-idle-wakeups): a tween started between frames starts its clock
   at its first step; frames shift by at most one interval? [Yes.] → **yes** (2026-10-11).
6. **layout-virtuallist-row-inherit:** rows of a one-argument VirtualList inherit text style from
   their list, as item rows and every other child do (0 px changed in every app screen checked)?
   [Yes.] → **yes** (2026-10-11).
7. **Added a11y events:** Name, Description and ExpandCollapse changes made by a rebuild
   (a11y-patched-props-untold); role changes (a11y-role-change); AT-SPI items and selection moves
   of lists over 2,000, on demand only (a11y-virtual-items-and-selection); extra children-changed
   for middle inserts (a11y-atspi-cache-child-index)? [Yes to all four.] → **yes to all four** (2026-10-11).
8. **TextArea:** apply round 2's rule (no whole-text Value change once it offers text: −121,744
   characters per keystroke at 2,000 lines), or keep Chromium's `<textarea>` mapping? [Apply the
   rule.] → **apply the rule** (2026-10-11).
9. **a11y-item-label-keep:** extend the item-rows contract to the a11y label (an equal item keeps
   its label until `InvalidateRows`)? [Yes.] → **yes** (2026-10-11).
10. **a11y-richtext-reader-keystroke:** a large change to the public AccessibleText for long
    documents edited with a reader running (1,974 KB per keystroke at 5,000 blocks)? [Not now.] → **not now** (2026-10-11).
11. **paint-native-blob-handles:** HultUI.Rendering.Skia calls three libSkiaSharp C functions
    directly (scroll/jump −62 % JIT, −74 % AOT; sub-blobs then cost no managed bytes); ties the
    renderer to SkiaSharp's C API at the pinned 3.119.2, as 35f2097 did for HarfBuzz? [Yes, with a
    test that fails if the exports change.] → **yes, as long as headless still works** (2026-10-11)
    (headless rasterizes on the CPU through the same canvas: the headless tests, goldens and WSL
    Linux tests must pass with the native handles).
12. **aperture-hero-scrim-seam:** end the hero's horizontal scrim at 0 % instead of 15 % alpha
    (a visible seam at x 998/999; a deliberate pixel change, not perf)? [Yes.] → **yes** (2026-10-11).
13. **apps-junction-components:** re-open "split Junction into components" (declined 2026-10-06)?
    Junction History key: Build and reconcile 84 % of the bytes, unchanged titlebar, sidebar and
    toolbar 70 % of the Build; Meridian URL key: Build 92 %; Vesper: both panes rebuilt every key.
    [Yes, Junction's chrome first, one app at a time.] → **yes** (2026-10-11).

14. **vk-drag-swapchain-overallocate:** during a window drag, Vulkan windows (Aperture, Reel) keep
    an over-allocated swapchain presented unscaled and rebuild once at the exact size on release
    (resize step 37 → ~9 ms; video playing during a drag costs more CPU while dragging; one ~33 ms
    frame at release; maintenance1 on by default; NVIDIA verified only)? And fix the broken
    `HULTUI_VULKAN_FIXED_EXTENT=1` opt-in rather than remove it? [Yes; fix it.] → **yes, and fix
    the opt-in** (2026-10-10, after asking about 60+ fps video: playback unchanged outside a
    drag; window moves must not trigger it; video proof added to step 9).
15. **vk-8bit-unless-hdr:** 8-bit swapchain unless HDR content (video) is on screen — UI pixels
    change on HDR displays, a format switch when playback starts and stops? [Not now: A gets most of
    the resize gain without a pixel change; revisit for memory.] → **not now** (2026-10-10).

To do for the user when the work is done: remove the "aperture-survey" device registrations on
jellyfin.home (rounds 2 and 3, plus 51 runs of the resize diagnosis) and revoke the API key.

Round 2 questions, answered 2026-10-09 (the user took every recommendation; 11 yes):

1. Gate the Linux bridge on `org.a11y.Status` → **yes**, with an always-on override.
2. List items on demand at any size → **not now** (declined for plan 17 round 2).
3. Drop the Value change for elements with a text pattern → **yes**.
4. Range value events for Slider/ProgressBar → **yes**.
5. Added events for a11y-focus-unbuilt-node and a11y-virtual-item-selected → **yes**.
6. Tweens step once per rendered frame → **yes**.
7. `[ThreadStatic]` reactive scope → **yes**, low priority.
8. Colour Meridian responses over 20,000 lines → **yes, after** tokenizing moves off the
   UI thread.
9. Opt-in VirtualList item-rows API, adopted one list at a time → **yes**.
10. Tab strips that narrow then scroll → **outside plan 17** (not perf).
11. Install Mesa and Noto fonts in WSL Fedora → **yes**.
12. No-op glGetError — moot: 462cb42 showed the driver wait only moves (declined).

13. **wsl-atspi-stack** → **yes** (2026-10-10): installed at-spi2-core 2.60.7, dbus-daemon
    1.16.2, python3-gobject 3.56.3, python3-pyatspi 2.58.2 and gobject-introspection (needed for
    pyatspi's typelibs) in WSL Fedora; `import pyatspi` works. Live AT-SPI checks are now possible.

Note: the round 2 app survey registered a Jellyfin device named "aperture-survey".

Provided 2026-10-07: **Aperture API key file** at `C:\Users\fredr\.secrets\jellyfin-api-key.txt`
(outside the repo; never copy or print its contents). Use with the run-hultui-app driver:
`--app aperture --server http://jellyfin.home:8096 --api-key-file <that path>`. Real-library
measurement (poster grid, artwork decode, a11y on a large library) belongs to the app
workloads expert in the round 2 survey, and to aperture-poster-decode-scale's build. The
user should revoke the key when the work is done.

Answered:

- 1. Flex basis of truncating labels → **clamp** (2026-10-08, after the side-by-side renders):
  candidate layout-truncation-clamp-basis.
- Truncating labels shrinking below their longest word → **yes** (2026-10-08): candidate
  layout-truncating-min-zero.
- 2. Bounds events on scroll → **yes**, one scroll change instead: candidate
  a11y-scroll-bounds-event.
- 3. Stale focus state → **yes**, fix it: candidate a11y-focus-state-on-tab.
- 4. Aperture poster decode size → **yes**: candidate aperture-poster-decode-scale.
- Aperture hero images at 150 % → **yes, make them sharp** (2026-10-08): candidate
  aperture-hero-scale.
- Meridian response-pane breakpoint → **yes, move it to ~1320 px** (2026-10-08): candidate
  meridian-pane-breakpoint.
- Junction Branches compact table at ≤1000 px → **yes** (2026-10-08): candidate
  junction-branches-compact.
- 5. `MarkDirty()` joining an open batch → **no**: it stays synchronous, as REACTIVITY.md
  documents. The guidelines should tell app authors to call it once per handler.

Decided by the orchestrator: idle wake-ups count as a bar (brief updated); a change aimed
at per-frame allocation checks its bytes on AOT too (brief updated).

## Needs the user, round 5

Round 5 questions 1–4 (asked and answered 2026-10-25; question 5 stays open in the ledger). Recommendations in brackets.

1. **layout-virtuallist-selection-highlight:** may a VirtualList draw the selected row's highlight itself, opt
   in per list, so an app's rows no longer show the selection and a selection move makes no rows again? A
   visual API: fill, optional ring, corner radius, drawn under the row. Junction History −30 % bytes per key,
   Tags −54 %, suite item-row walk −36 %. [Yes, opt in, adopted one list at a time like item rows.] → **yes, opt in** (2026-10-25).
2. **a11y-overlay-live:** may the bridges tell changes inside open context menus, dropdown lists, dialogs and
   the command palette (selection moves, name/value and children changes; menu items get real bounds)? New
   UIA and AT-SPI events for changes that are silent today. [Yes.] → **yes** (2026-10-25).
3. **TextArea document as one string** (declined in rounds 3 and 4: a rope changes the public `Text`): new
   evidence — typing above 42,500 characters triggers a gen-2 GC every 14–17 keys at app-sized heaps. [Not
   now: take the LOH-threshold half of runtime-gc-gen0-budget-and-loh-threshold first; revisit chunked
   storage only if documents above ~256k characters matter.] → **threshold first; add option B to Waiting**
   (2026-10-25: keep `Text`/`OnTextChanged`, add a read-only `Document` view and `OnDocumentChanged(TextChange)`;
   options A same API / B additive / C breaking were written up for the user).
4. **vesper-detail-resize-stale** (not perf): in Detail view a resize never rebuilds, so the path trail's
   truncation stays stale until the next key; 9ff1b50b's fit comparison runs only in grid views. Fix it in
   step 8? [Yes, small.] → **yes** (2026-10-25).

Question 5 (answered 2026-10-27 as round 6 question 4; moved here at round 7's survey):

5. **junction-history-row-selection-pixels** (from r5 step 9): Junction History can adopt the list-drawn selection
   (survey −30 % per key) only if two things move out of its rows, which changes pixels: the caret row's "Details →"/
   "Compare →" affordance (it sits in the row's flow, so that row's subject ellipsis comes earlier) and the hover tint
   (unselected rows tint under the pointer, the selected one doesn't). May the affordance become an overlay at the
   row's end and the list own the hover tint? [Ask when convenient; not blocking.] → **yes** (2026-10-27, round 6
   question 4; step 10).

## Needs the user, round 6

Round 6 questions 1–9 (asked 2026-10-27 to 2026-11-01, all answered; question 10 stays open in the ledger).
Recommendations in brackets.

1. **dialog-scrim-button-role** (step 3): dialogs and the command palette stop being read inside a "button" named
   after all their text; a palette keystroke raises one Name event instead of two; Meridian's Options backdrop the
   same. Removes events, adds none. [Yes.] → **yes, fix it** (2026-10-27).
2. **palette-virtual-rows** (step 9): palette rows not scrolled to either leave the reader's tree, as in every other
   VirtualList, or are served as list items (role Button → list item). [Leave the tree, as every VirtualList does; the
   selected row is always on screen.] → **leave the tree** (2026-10-27).
3. **Public API additions:** (a) `VirtualList.StickyRows(...)`, held and pushed off like `Sticky()` (step 11); (b) a
   TextArea highlight layer drawn over `Spans`, so find hands over only its hits (step 7; Junction Files too; the
   alternative is an app-side merge, −60 % instead of ~−90 %); (c) a public `Part` in Core following Vesper's `Place()`
   rule, first used by Aperture (step 13). [Yes to all three, each opt in.] → **yes to all three** (2026-10-27).
4. Round 5 question 5 below, with round 6's numbers (History −50…−52 % per key). → **yes, change the pixels**
   (2026-10-27): the affordance becomes an overlay at the row's end and the list owns the hover tint (step 10).
5. **app-modal-cards-dialog-role** (from step 3): Junction's 9 modal backdrops, Vesper's `Backdrop` and Meridian's
   environment prompt hold cards with no role, so each backdrop is still a Button named after the whole card, with
   the same cost (~260 KB per text change over 1,000 rows with UIA). Give each card `.AccessibleRole(Dialog)` and a
   name: readers then hear a dialog where today they hear a button. Also: a dialog with nothing focusable focuses the
   scrim, now an unnamed pane (was a button reading the dialog's text) — focus the dialog instead. [Yes to both, in
   the app steps 5, 7 and 10.] → **yes, make them dialogs** (2026-10-27).
6. **popover-menu-role** (from step 7a): Meridian's (and Junction's) popover menus are read as Buttons named after every
   row. A menu role with items (like the context menu's) would change what readers hear. [Yes, as the context menu.]
   → **yes, make them menus** (2026-10-27; with step 10, Meridian's half included).
7. **palette-rows-told-selected** (from step 9; not blocking, kept on the branch): the brief said the palette's
   selected row must stay told, but it never was, so step 9 added `AccessibleSelected` on every row. New reader
   behaviour: rows gain SelectionItem and may read "not selected", and selecting a row from assistive technology
   clicks it, which runs the command. Keep it, or take it out? [Keep: a reader then knows which row Enter runs. It's a
   small commit to take out.] → **yes, keep it** (2026-10-31).
8. **junction-review-composer-reader** (from step 10a; not blocking; an existing gap): a reader can't reach the comment
   being typed in Junction's review, because the editor in that list row has no node and the row is read only as "new
   comment". Making the list `RowsAreComposite` while reviewing would fix it but changes what a reader hears, and costs
   a11y work per key. [Yes, fix it: a comment nobody can read back is a real gap.] → **yes, fix it** (2026-11-01;
   step 11b).
9. **junction-changes-offscreen-rows** (from step 11; not blocking, kept on the branch): the off-screen answer you gave
   named the palette and Commit and Files had it earlier, but not Changes by name. Rows off screen now leave the
   reader's tree there too, and Tab no longer reaches a Hidden file's "Watch again" or an off-screen "Stage all" (before,
   Tab landed on something not visible). The held header stays, with its button. [Keep: it's what every other virtual
   list does, and the list scrolls to its selection.] → **yes, keep it** (2026-11-01).

## Needs the user, round 7

Round 7 questions 1–4 (asked 2026-11-02, all answered; question 10 stays open in the ledger).
Recommendations in brackets.

1. **syntax-long-line-cap** (step 12): may a line longer than P characters be coloured only on its first P (P about
   2,000; larger for JSON, which tokenizes ~17× faster)? Today a 32k-character line gets 108–4,055 coloured characters
   for 250 ms of worker time on every prefetch that reaches it, and 15–27 s in headless tests. Lines over ~4k would get
   more colour, lines between P and ~3k less. [Yes. VS Code goes further: no colour at all over 20,000 characters.] → **yes, cap it** (2026-11-02).
2. **context-menu-read-as-list** (step 13): context menus and menu-bar menus are read as a List of ListItems, while
   Junction's and Meridian's popover menus are now Menu and MenuItem. Read them as Menu/MenuItem too (UIA MenuItem with
   Invoke; AT-SPI menu, menu item), and keep a Dropdown's popup a List, as a combo box's is? Readers would hear "menu"
   where they hear "list" today. [Yes. A live NVDA or Narrator check is yours: readers follow menus by focus, and these
   items move by selection.] → **yes, read them as menus** (2026-11-02; the live reader check is the user's).
3. **A public kept-elements helper in Core** (step 11), as `Part` was for parts: Vesper Brief, Vesper Thumbnails and
   Aperture's grid each hand-roll "hand back the unchanged cells" (8 rules in REACTIVITY.md), and Brief's marks slipped
   (437 cells per mark). New public API: key, per-cell state, from the build just before only, live ref, row-place
   check. [Yes, with Aperture Home as its first user; the others adopt it later.] → **yes, add it** (2026-11-02).
4. **List-drawn selection pixels in Meridian History and Junction Changes** (steps 8 and 10), as approved for Junction
   History in round 6: the list draws the selection (and hover tint), so a key remakes no rows. Pixels may change only
   where the selection is drawn. Meridian History −25…−30 % a key; Junction Changes' caret 2 rows a key → 0, and with a
   reader ~1 tree a key fewer. [Yes, as Junction History.] → **yes, both** (2026-11-02).

## Needs the user, round 8

Round 8 questions 11–13 (asked 2026-11-03 and 2026-11-08, all answered; question 10 stays open in the ledger).
Recommendations in brackets.

11. **a11y-disabled-menu-item** (with step 2): disabled context-menu and menu-bar items are read as enabled. The fix
    adds a public default interface member, `IAccessibleItemSource.ItemIsEnabled(int)` (default: enabled), which
    `ContextMenuElement` answers from `IsDisabled`. Additive; no existing implementer has to change. [Yes: a reader bug,
    small.] → **yes, with step 2** (2026-11-03).
12. **element-restyle** (step 7, 6d3024c0; not blocking): step 7's agent added a public `Element.Restyle(Action<Element>
    change)`: it changes a live element's look (a ring, a background) so that its hover, press and focus styles layer over
    the new look. Set directly, the look is lost when a hover or press ends (the style restores what it first captured).
    Vesper needs it from another assembly; `KeptElements.Live` users will too. Keep it public? [Yes: it is the fix for a
    real trap, and REACTIVITY.md now tells authors to use it. The other way is an internal method plus friend access
    for the app.] → **yes, keep it public** (2026-11-08).
13. **paint-meridian-history-faded-row-layers** (step 9 measured, no commit): Meridian History fades older sends with
    `row.Opacity(0.6)`, so every visible row is its own offscreen layer (29 a frame). Real window, 1440×900 at 150 %,
    AOT, idle-gated, ABAB + BABA, medians with → without layers: GL wheel 0.923 → 0.627 ms a frame (−32 %; GPU 0.953 →
    0.261, −73 %), Down −27 %; Vulkan 8-bit wheel 0.906 → 0.685 (−24 %; GPU −86 %), Down −25 %; F16 wheel 1.059 → 0.774
    (−27 %; GPU 2.240 → 0.483, −78 %), Down −20 %. Fading the colours instead (60 % alpha on each text and the chip)
    changes pixels: 8-bit 18–20k pixels by exactly 1/255 (glyph edges) and 2,478 inside the 32 method chips, max 8/255
    (chip text over its tint); F16 49.7k at 1/255 and 19.7k in the chips, max 6/255. May History's faded rows change
    those pixels? [Yes: invisible at 1–8/255, and a fifth to a third of every History frame.] → **yes, fade the colours** (step 9b, 2026-11-08).

## Needs the user, round 9

Round 9 questions 14–25 (asked 2026-11-08 and 2026-11-09, all answered; question 26 stays open in the ledger).

Round 9 questions (asked 2026-11-08; 14–16 from the survey reports as they came in, 17–19 with the merged survey;
20–22 from step 13's measurement, 2026-11-09).
Recommendations in brackets. Asked only if step 13 clears 5 %: faded images (≤ 2/255) and Vesper's faded rows and tiles.

14. **dotnet-hover-holds-removed-view** (r9-4): `Window._lastHoveredElement` and `PointerState._hoveredElement` keep a
    view a build removed alive until the pointer moves (Meridian, imported spec, pointer at rest: 471 KB of 4.9 MB at 50
    endpoints, 15.5 MB of 38.3 MB at 2,000). Should a rebuild under a still pointer re-hit-test hover, so the new element
    under it shows its hover style without a move (as browsers do), or only release the removed elements (no pixel
    change)? [Release only.] → **yes, re-hit-test** (2026-11-08).
15. **dotnet-meridian-windows-keyring-memo** (r9-4, r9-6): give Windows' `WindowsCredentialKeyring` the `KeyringMemo`
    Linux and macOS have (22–66 `CredReadW` calls a key in the Environments table, ~59 a frame dragging the response
    pane with the Request tab). A secret changed outside the app (the CLI, Credential Manager) is then seen only after a
    restart, as on Linux and macOS today. Acceptable? [Yes.] → **yes** (2026-11-08).
16. **text-textarea-mono-ascii-breaks-by-count** (r9-5): break a wrapped row of printable ASCII in a proven monospace
    face by its character count, with the proof round 4 approved for fits by count (fc9fac95: 95 characters, every
    ordered pair within 1/4096 of one advance). Same risk: a face that kerned ASCII past the proof would clip instead of
    wrap. Does that approval cover it? [Yes: same proof, rows identical on every width tested.] → **yes, covered**
    (2026-11-08).
17. **meridian-dispose-hidden-preview** (r9-3; with step 12): Meridian keeps its web preview controller for the app's
    life (`_preview ??=`). Disposing it when it leaves the screen frees all 45.4 MB of the process's GPU memory (90.7 →
    45.3) and the 6 `msedgewebview2` processes (283–315 MB working set, 140–198 MB private); the next "web" toggle then
    starts the browser again (first page frame 395–673 ms after `NavigateToString`, 5 runs). Dispose after a while
    hidden? [Yes, after about 60 s hidden, so a quick toggle back stays instant; step 12 covers that minute.] →
    **yes, after 60 s** (2026-11-08).
18. **6620ae34's window checks** (Open; r9-3): the 4K monitor at 150 % is now attached and primary. `WindowPlacementTests`
    and the Borderless `WindowStateActivationTests` (`HULTUI_UITESTS=1`) show maximized and full-screen windows over the
    desktop, so they need the desk to themselves. Run them now, or at a time you name (while you are away)? The Snap
    Layouts hover stays by hand. [While you are away.] → "later", then **"run the window tests now"** (2026-11-08):
    see Open and the log.
19. **vesper-reader-focus** (r9-7; reader behaviour, not perf, not new in round 8): Vesper's focused pane is a Box with
    no role or name, so `IsSemantic` drops it (AccessibilityTreeBuilder.cs:717; CommanderApp.Pane.cs:177) and every
    focus move tells a reader "focus on nothing"; in Brief and Thumbnails a reader hears nothing as the cursor moves.
    Fix in the app (a role and name on the pane, `AccessibleSelected` on the cursor's cell or tile set with the `Restyle`
    call: a patch, 0 trees), or in the framework (a focusable element is always semantic: trees change in every app)?
    [In the app, as a step after the perf steps, with meridian-focus-lost (Waiting).] → **in the app** (2026-11-08):
    step 15.
20. **paint-image-fades-itself** (step 13 measured, 2026-11-09; framework): a lone `ImageElement` with `Opacity` < 1
    draws its still image once at that alpha instead of in an offscreen layer (as a plain Box already does). Vesper's
    cut icons today: 26.6 (Detail) / 61 (Brief) layers a frame. Real window, AOT, 1240×820 at 100 %, ABAB+BABA: Detail
    GL frame 1.136 → 0.835 ms (−27 %), GPU 0.753 → 0.211 (−72 %); Vulkan 8-bit −16…−18 % / −83…−84 %; F16 −19…−20 % /
    −64 %; Brief GL 1.425 → 0.818 (−43 %), GPU 1.323 → 0.216 (−84 %), Vulkan −29 % / −91 %. Pixels: Detail icons 611 / 431
    / 8 of 6,976 px differ, at most 2/255 (GL / Vulkan / F16); Brief icons 0 / 0 / 360 px, at most 1/255. May faded images
    change by ≤ 2/255? [Yes: invisible, and a sixth to two fifths of those frames.] → **yes** (2026-11-09; step 13b).
21. **apps-vesper-faded-rows: Sync's Equal rows** (step 13): Sync with "Show equal" on fades each Equal row with
    `row.Opacity = 0.55f` (21–26 layers a frame). Fading the row's text and fills to 55 % instead (as Meridian History,
    question 13): Down/Up GL 0.824 → 0.511 ms (−38 %), GPU −77 %; Vulkan 8-bit −21 % / −82 %; wheel and hover GL −36…−37 %,
    Vulkan −18…−22 %, F16 −20…−27 % (GPU −56…−81 %). Pixels: 13.7k–15.4k glyph-edge pixels at 1/255, one pixel at 9/255
    (F16 at most 4/255). May they change? [Yes: as question 13.] → **yes** (2026-11-09; step 13b).
22. **apps-vesper-faded-rows: cut thumbnail tiles** (step 13): a cut tile fades as a whole (`Opacity 0.45`, 29.5–33
    layers a frame). Fading each part instead: GL −26…−27 % frame, GPU −71…−73 %; Vulkan −20 % / −83…−84 %; F16 −15…−17 %
    / −68…−69 %. But the pixels move more: 99.7 % of a cut thumbnail's pixels by a mean of 5/255 (at most 6, F16 9) because
    the tile's dark backing shows through the faded picture; a badge over its kind icon by up to 24/255; kind icons and
    the cursor tile's ring and fill up to 7/255 (19 on F16); names up to 3/255. Leaving the backing out under the picture
    should avoid most of the thumbnail shift (not built or measured). [Build that variant first and measure; if every
    part stays within ~2/255 but the badge, ask again with its numbers.] → **as recommended** (2026-11-09): step 13b
    builds the backing-free variant, uncommitted, with new comparison images; then ask again.
    Step 13b's backing-free variant (`r9b13b\tiles-variant.patch`, uncommitted; images
    `artifacts/r9-fade-compare/tiles-variant-{gl,vk16}.png`, sent 2026-11-09): layers 29.8/32.3 → 0, GL frame −27…−28 %,
    GPU −73…−74 %, Vulkan 8-bit −20 % / −84…−85 %, F16 −19…−20 % / −71 %. Pixels against today (GL / Vulkan 8-bit / F16):
    pictures 37k/37k/4k of 159k px (33k at 1/255), max 7/7/10 only in the half-pixel letterbox rows; badge max 24/24/19;
    kind icon max 7/7/19 (the backing still under it); the cursor tile's fill through the backing 6/6/19, ring max 4;
    names max 3; Vulkan only 17–30 px at 13/255 at the letterbox bars' rounded ends. It does not stay within ~2/255
    apart from the badge. Asked again with these images: commit this variant? [The user's eye: the zooms; my lean is
    yes for the pictures, the kind icons and cursor tile changes are small and only on cut tiles.] → **no: it changes too much**
    (2026-11-09). Cut tiles keep their layer; examined.
23. **syntax-encoded-tokens-colours** (step 14, 2026-11-09): colouring from TextMateSharp's encoded tokens
    (`TokenizeLine2`) would save a further 28 % of the tokenizer's bytes on JSON, 18 % on XML, 4 % on HTML. It matches
    theme rules by parent scope, as VS Code does, so it changes colours on 2,388 of 1,752,346 corpus lines (mostly
    TypeScript/JavaScript, then PowerShell, shell, C++ and Markdown; nothing in Meridian's JSON/XML/HTML response bodies).
    May colours change to VS Code's parent-scope matching? [Show before/after examples of the changed lines first.] →
    **as recommended** (2026-11-09): step 14b makes before/after images; then ask again.
    Step 14b (no commit; switch kept in `r9b14b\switch.patch`; images `artifacts/r9-syntax-compare/01–10`, sent
    2026-11-09): only Dark+ and Light+ change (the themes that include a second theme file); Solarized, Kimbie, One Dark,
    Dracula, Tomorrow Night Blue change 0 lines. Dark+ groups: TS/JS quoted object key 950 lines #9CDCFE → #CE9178
    (the most noticeable: whole key tables), `new` 863 #C586C0 → #569CD6, TSX JSX braces 310 (light blue → each token's
    colour), TS/JS numeric key 103, PowerShell `$x.Member` 54 #DCDCAA → #9CDCFE (away from VS Code: TextMateSharp never
    counts the root scope as a parent), C/C++ `.`/`->` member 52, shell `${…}` 33, smaller JSDoc/Markdown groups. 2,334 of
    2,388 move to VS Code's colour. No JSON/XML/HTML line changes (an HTML body's inline `<script>` changes like TS/JS).
    The agent recommends adopting at least for JSON, XML and HTML (where the bytes are: −28 / −18 / −4 % of the
    tokenizer's bytes) or for every language (cost: the 54 PowerShell lines). Asked again with the images. → **yes, "an
    improvement in my eyes"** (2026-11-09): step 14c adopts it for every language.
24. **vesper-pane-name-folder** (step 15): Vesper's pane is now read as "Left pane, <folder>". Because the walk can't
    patch a name on a node with children, a folder change with a reader on costs one tree (~+20 KB, UIA 209 → 229 KB a
    navigation). A fixed "Left pane" name costs nothing. Keep the folder in the name? [Yes: a reader learns where it
    is; the cost is once per navigation, only with a reader.] → **yes, keep it** (2026-11-09).
25. **a11y-selected-patch-for-cells** (step 15; framework, internal): to tell a reader Vesper's cursor in Brief and
    Thumbnails with 0 trees, the window's selected-state patch (today only for a menu entry or a row directly inside a
    composite list, Window.cs:4659) must also take a cell or tile, and the thumbnail list must publish its rows as
    composite (`RowsAreComposite`). Prototype: the cursor item told by name and selected state, 0 trees, flat KB; +~100
    nodes a navigation with a reader (261 → 280 KB). Question 19 said "in the app"; this needs the framework. Allow it?
    [Yes: internal, no API, and without it Brief and Thumbnails stay silent to a reader.] → **yes** (2026-11-09; step
    15b).

## Needs the user, round 10

Round 10 questions 27–36 (asked 2026-11-09 to 2026-11-11), round 9's question 26 and the earlier question 10, all
answered by 2026-11-11. Moved here at round 11's survey.

Round 10 questions (from the survey, 2026-11-09). Recommendations in brackets.

27. **aperture-backspace-goes-back** (r10-6; bug, not perf, since af1546ff on 2026-10-05): Backspace in a text field
    also goes back: typing "ab" in Search and pressing Backspace leaves "a" and goes to Home; the issue reply does the
    same (`browse.back` = Escape or Backspace, ApertureApp.cs:554; only the cursor keys check for a text field). (a)
    Aperture skips `browse.back`'s Backspace when the target is a `TextInput` or `TextArea` (small, app), or (b) text
    fields mark the keys they consume as handled (changes key routing in every app)? [(a).] → **(a)** (2026-11-09;
    step 5).
28. **vesper-brief-scrollbar-blank-columns** (r10-1; bug): scrolling Brief with its scrollbar shows blank columns (a
    track click 4 of 4 blank, a thumb drag 7 of 8 moves with a blank column, 0 builds). (a) Framework: ScrollView tells
    listeners when the user scrolls with the bar or by autoscroll (a new public callback or event; Brief listens beside
    `ScrollEvent`; a scroll set from code still raises nothing), (b) Brief hides its horizontal scrollbar, or (c) Brief
    makes every column (400 files: 15 columns, ~400 cells a build against 5 columns)? [(a): public API.] → **(a),
    the framework callback** (2026-11-09; step 15).
29. **vesper-sync-cursor-reveal** (r10-8; bug): Sync's cursor leaves the view and nothing scrolls it back (after 40
    Downs in a 26-row view no highlighted row is on screen, `r10-apps\drv\shots\sync40.png`). Reveal the cursor
    (scrolling the user will see)? [Yes, with step 7's kept rows.] → **yes** (2026-11-09; step 7).
30. **syntax-markdown-grammars-route** (r10-5; step 12): the first Markdown/Ruby/shell/F# file keeps ~29 MB of grammars.
    (a) drop the registry after an idle minute (colours kept, the next file pays ~83 MB allocated and colour arrives
    later), (b) limit Markdown's fence languages (other fences uncoloured: a colour change; the 18 common ones still keep
    17 MB), or (c) load per text only the fence languages it names (no colour change, medium–large)? [(c).] →
    **(c)** (2026-11-09; step 12).
31. **ref-lets-go-when-removed** (r10-4; optional, framework): should the public `Ref<T>` let go of its element when the
    element leaves the window? It would fix every app holder at once but changes what `Current` returns to code that
    reads a removed element (Aperture's Library.cs:45 does). [No: fix the apps (step 2) and write the guideline.] → **no**
    (2026-11-09; the user left it to the recommendation).
32. **panesplitter-sizes-pane** (r10-6; optional, public API): should `PaneSplitter` take the pane's element and size it
    during a drag, calling `onChanged` only on press and release? [No: step 13's app refs need no API.] → **no**
    (2026-11-09; the user left it to the recommendation).

33. **meridian-runner-unreadable-count** (step 4, 2026-11-10; behaviour, minor): the Runner's rail now counts from the
    scanned collection, so a request file that can't be read is counted in "N req" and "Run · N req" but still left out
    of the run ("49 / 49" beside "Run · 50 req"); before, the count read every file and left it out. Keep, or mark
    unreadable files apart in the rail (a small follow-up)? [Keep: rare, and the run still reports what it ran.] →
    **keep** (2026-11-11).

34. **meridian-map-rows-list-items** (step 11, 2026-11-10; reader behaviour): the Discovery map is now a virtual list,
    so a screen reader hears each endpoint as a "list item" (selected / not selected) in a list, where before it was a
    "button" among buttons; names are the same, every endpoint is still reachable (items served on demand at 2,000), and
    invoke or select on an item selects it like a click. Round 10's survey had flagged an app-only switch to list items as
    the user's call. Keep the list items, or keep the rows as buttons (a list of Buttons is possible but loses the served
    items and the selected-state patch)? [Keep: a selectable list read as a list is the standard pattern, as Vesper's
    Brief cells were approved as list items in question 25.] → **keep list items** (2026-11-10).

35. **scrollview-userscrolled-scope** (step 15, 2026-11-11; public API): question 28 approved a callback for "the
    scrollbar or autoscroll"; step 15 made `ScrollViewElement.UserScrolled` fire for every user move — the wheel, the
    scrollbar, autoscroll and a VirtualList's scroll keys — so one callback means "the user moved it" (`ScrollEvent` is
    unchanged; Brief listens to `UserScrolled` alone). Keep the wider scope, or narrow it to bar + autoscroll (a small
    change; Brief would listen beside `ScrollEvent`)? [Keep: one meaning, and a listener needn't combine two signals.]
    → **keep it wide** (2026-11-11).
36. **vesper-brief-return-offset** (step 15, 2026-11-11; behaviour): Brief now comes back from Detail, Thumbnails or the
    viewer/diff/sync at the start (offset 0) with its columns made for the start; before, it tried to restore its old
    offset, but the restore landed only after a build and left the pane blank until a key (17 of 21 return steps
    blank). The old position is no longer kept. (a) Keep returning at the start, or (b) restore the old position
    properly as a step 15b (a ScrollView applies an offset set before its first layout once it has laid out — a fix to
    how the existing setter behaves before layout, no new API — and Brief makes the columns for it)? [(b): returning
    where you were is what a file manager should do; small.] → **(b)** (2026-11-11; step 15b).

Round 9 question 26 (from step 14b, 2026-11-09), answered 2026-11-11. Round 9's answered questions 14–25 are in
[the archive](17-performance-team-ledger-archive.md#needs-the-user-round-9). Recommendations in brackets.

26. **syntax-merged-theme** (from step 14b; not perf, not blocking): today and the encoded path both differ from VS Code
    on ~974k corpus lines because TextMateSharp keeps an included theme in a second lookup and the main theme's broader
    rule wins: JSON keys are teal where VS Code shows #9CDCFE (every key in Meridian's JSON bodies), `this` is #9CDCFE
    where VS Code shows #569CD6. Giving it one merged theme would match VS Code. Wanted? [Later, its own step with
    images: it recolours every JSON key.] → **yes** (2026-11-11; Waiting syntax-merged-theme, round 11).


10. **tokenize-diff-public** (from step 12; not blocking): `TokenizeDiff` in HultUI.Syntax tokenizes only the lines a diff
    shows and is `internal`, with Junction as a friend assembly. Another diff view would want it. Make it public? [Yes,
    but later: no second user exists, and a friend assembly costs nothing. Decide when one turns up.] → **yes**
    (2026-11-11; Waiting tokenize-diff-public, round 11).

## Needs the user, round 11

Round 11 questions 37–45 (asked 2026-11-11), all answered on 2026-11-11. Moved here at round 12's survey.

Round 11 questions (from the survey, 2026-11-11). Recommendations in brackets.

37. **f16-held-drag-post-stall** (r11-3): a Vulkan F16 held drag with a post waiting stopped drawing for 1 s once (no
    driver event, focus never taken; never run before; not repeated). Allow **one** diagnostic re-run (JIT, F16, a post;
    each step logged before `SetWindowPos`, `dotnet-dump collect` at the stall instead of exiting, stop at the first
    stall)? If it is a deadlock, an HDR app could freeze during a held resize. [Yes: one guarded run.] → **yes** (2026-11-11; one guarded run, step 13).
38. **a11y-item-rows-offscreen-label** (r11-7; step 2): a reader then hears an item's new label when it changed while
    its row was off screen (today it keeps the old one, "seen 1×", until something rebuilds). Fix it as a bug? [Yes.] → **yes** (2026-11-11; step 2).
39. **apps-meridian-body-formatted-again** (r11-8; step 6): switching back to a request tab or toggling pretty/raw then
    shows the finished, coloured body at once (today an empty body, or the other mode greyed, then uncoloured text,
    then colour). Approve, and how many views to keep (0.4–1.3 MB each)? [Yes; the last 4 (tab, response, mode).] → **yes, the last 4** (2026-11-11; step 6).
40. **meridian-map-selection-look** (r11-6; step 7): the list's own highlight can't draw today's 2 px left-only accent.
    (a) a 2 px accent all round the selected row, (b) no accent, the Raised fill only, or (c) a new public
    `RowHighlight` border width per side (today's look kept)? Images can be made: the headless map at 600 endpoints with
    row 3 selected and hovered, base against the prototype. [Images first; (c) keeps today's look.] → **images first, then (c)** (2026-11-11; the user took the recommendation; step 7 adds a public per-side `RowHighlight` border).
41. **ondafterbuild-markdirty** (r11-6; step 10): (a) document that a MarkDirty from `OnAfterBuild` is dropped and delete
    Vesper's dead retry, or (b) honour it, deferred to the frame's drain with a per-host cap per frame (never during
    `Build`)? Either costs 0 builds in today's apps. [(a).] → **(a)** (2026-11-11; step 10).
42. **syntax-typst** (r11-5): do the apps meet Typst (`.typ`) files? The first one keeps +42 MB of grammars until
    `SetTheme`; the fence-scan route (step 12 of round 10) fixes it with no colour change. [Only if you open Typst files
    in Junction or Vesper; else park.] → **no Typst: skip** (2026-11-11; syntax-shared-registry-rest stays parked).
43. **report-upstream** (r11-4, r11-5, the upgrade): file the two .NET 11 regressions on dotnet/runtime — ILCompiler 11
    no longer devirtualizes `IAlternateEqualityComparer` in `Dictionary.AlternateLookup.FindValue` (a 40-line repro,
    `r11-dotnet\altprobe\`), and JIT 11 boxes `HashCode.Add<T?>` of a nullable struct in a loop (the upgrade's
    probe)? Public posts from your account. [Your call; steps 1 and 40b3c332 work around both.] → **no** (2026-11-11; nothing filed upstream).
44. **atspi-aot** (r11-7): install clang and lld in WSL Fedora to measure AT-SPI on NativeAOT? [No: nothing points to an
    AOT difference.] → **yes** (2026-11-11; install clang and lld in WSL Fedora, step 14).
45. **findbar-count-after-bind** (r11-6; step 12): if an open find bar's "n of m" goes stale after a pretty/raw switch or
    a new file (read in the code, not reproduced), fix it in FindBar? [Yes, after a check; not perf.] → **yes** (2026-11-11; step 12).

## Needs the user, round 12

Round 12 questions 46–51 (asked 2026-11-12), all answered on 2026-11-12 (50 and 51 left Waiting items). Moved
here at round 13's survey.

Round 12 questions (from the survey, 2026-11-12). Recommendations in brackets.

46. **meridian-editor-floor-measured** (r12-5; step 6): Meridian's editor keeps a floor of 448 px tuned to Segoe UI, so
    on Fedora (Noto Sans) the chain sub-tab is cut by 4.6 px and `NarrowEditorLayoutTests` fails there. Take the floor
    from the measured sub-tab strip (on Linux the response pane moves under the editor ~5 px sooner; Windows unchanged),
    or keep 448 and let the test check only the Windows face? [The measured floor.] → **the measured floor** (2026-11-12; step 6).
47. **a11y-resize-walk-debounce** (r12-7; step 3 (b)): during a live resize a reader would be told element bounds once
    the size has rested 100 ms, not every 100 ms of the drag (today they already arrive up to 100 ms late). Vesper
    1,596 → ~125 raises a resize, ~11 fewer frames. Accept this as coalescing? [Yes.] → **yes** (2026-11-12; step 3 (b)).
48. **a11y-item-added-past-end-offscreen** (r12-7; step 3 (c)): a reader then hears items appended below the visible rows
    (Junction History paging, Aperture library paging, a Vesper file that sorts last); today its list stays short until
    something else walks. Fix it as a bug, like question 38? [Yes.] → **yes** (2026-11-12; step 3 (c)).
49. **vk-chrome-8bit-until-hdr** (r12-8, r12-3, r12-4; step 5): Aperture and Reel at rest on an HDR display wake ~207
    times a second (an NVIDIA interop thread at ~96/s exists only with the F16 swapchain) and keep +50 MB private and
    +26 MB GPU memory after their first resize. Draw them through an 8-bit swapchain while no HDR picture is on screen
    and rebuild to F16 when HDR video appears (one rebuild a switch; possibly a visible step in SDR brightness)?
    Before/after images can be read in-process (`HULTUI_VULKAN_CAPTURE` with `HULTUI_VULKAN_F16=0` and `=1`). [Images
    first, then decide.] → **yes** (2026-11-12): the HDR (F16) swapchain only while an HDR video is playing; 8-bit
    otherwise (step 5; the before/after images still go to the user as a check).
50. **a11y-gate-on-client** (r12-7): in 15 real launches no UIA client ever asked for an app's root, so building the tree
    and raising events only after a client asks would remove all bridge work here (Junction's commit file walk −40 % UI
    bytes). The risk: a client subscribed desktop-wide that acts on events alone could miss events. [Not yet: decide
    after a live check with Narrator and NVDA running, which you would run (it could go with the menu check).] → **not
    yet** (2026-11-12): decide after the live reader check (Waiting).
51. **after-layout-callback** (round 12 step 1): Junction's resize now guesses the diff's width before layout (the list's
    last width plus what the window gained or lost), because no public hook runs after layout and before render. Add
    a public `Window.RequestAfterLayoutCallback` (or similar) so an app can set a value from the laid-out tree in the
    same frame, and move Junction to it? [Yes if another app needs it; today the guess is right in every measured
    case, and the after-frame check stays.] → **only if another app needs it** (2026-11-12; Waiting).

## Needs the user, round 13

Round 13 questions 52–54 (asked 2026-11-13), all answered on 2026-11-13 with the recommendations. Moved here at
round 14's survey.

Round 13 questions (from the survey, 2026-11-13). Recommendations in brackets.

52. **a11y-labels-kept-across-invalidaterows** (r13-7; step 5 (a)): a list's `InvalidateRows()` drops every kept reader
    label, so Junction History makes its 1,000 labels again 4 times at start with a UIA client listening (keeping them:
    −650 KB, −21 % of the start frames) and at every later row-shape change (−217 KB of 547). Option 1: an opt-in list
    option or overload that keeps labels (public API). Option 2: `InvalidateRows` keeps labels by contract (the
    documented behaviour in `VirtualListElement.cs:60–66` and ELEMENTS.md changes), and an app whose labels read other
    state passes a new label delegate, as Meridian's history list would at a day change. A reader hears the same names.
    [Option 2: no new API, one app line.] → **option 2, keep by default** (2026-11-13; step 5 (a)).
53. **gl-sdl-timer-resolution-at-rest** (r13-3; step 8): SDL holds Windows' timer at 1 ms for the app's whole life.
    Asking only while frames are paced would let the machine's clock interrupt fall from 1,000 to 64 a second while a GL
    HultUI app rests and nothing else asks (a laptop), with no change in the app's own wakes; experts 4 and 8 count it
    not worth it here, because Steam already holds 1 ms on this machine. Building it needs a measurement with Steam (and
    any browser video) closed for a few minutes, or `powercfg /energy` run as administrator. Build it, with the step
    asking you for those minutes, or decline? [Build it, with a few minutes of Steam closed when the step asks; drop it
    if the count shows nothing.] → **build it, asking for a few minutes with Steam closed** (2026-11-13; step 8).
54. **What an HDR video leaves behind** (r13-3; step 6 (d)): after the first HDR video in a process, NVIDIA keeps its
    DXGI threads (~125 wakes a second more) and ~47 MB more GPU memory until the app closes, even back on 8-bit; only
    rebuilding the Vulkan device (the Skia context, every GPU resource, the mpv interop: large, may not work) could
    return it. Document it in HDR.md, or try the device rebuild? [Document it.] → **document it** (2026-11-13;
    HDR.md f86cb3c8, step 6 (d)).

## Needs the user, round 14

Round 14 questions 55–61 (55–59 asked 2026-11-13 from the survey, 60–61 during the build on 2026-11-14), all
answered with the recommendations (57 asked again on 2026-11-14 with step 1's numbers: not now). Moved here at
round 15's survey.

Round 14 questions (from the survey, 2026-11-13). Recommendations in brackets.

55. **media-interop-gl-preload** (r14-3; step 8): the video interop loads the GL driver inside the first video frame, on
    the UI thread (~50 ms of the first video frame in Reel opened with a film, and Aperture's first playback). Loading
    it on a worker first is outside SDL's documented threading contract (validated on Windows/WGL); today it is
    `HULTUI_GL_PRELOAD`'s opt-in, which Reel takes on Windows. (a) The framework does it by default on Windows for
    Vulkan windows with interop, or (b) it stays opt-in and Aperture opts in as Reel does (one line). [(b)] → **(b):
    opt-in, Aperture opts in as Reel does** (2026-11-13; step 8).
56. **text-word-cache-cjk-cliff** (r14-5; step 1 (c)): a CJK document whose words at one width pass the word cache's
    bounds (8,192 entries, 4 MB) re-shapes the whole document every frame: the 154k-character ja + zh file drags at
    157.6 MB headless and 156.9 MB in a real window. Raising the bounds to 32,768 entries / 16 MB: 1.1 MB and 0.78 MB,
    HarfBuzz calls 397k → 1,087; the cache keeps up to ~12 MB more while and after such a document is shown (Latin text
    fills ~2 MB; the process still ended 6.6 MB smaller). Step 1 (c) first tries a scan-resistant admission that changes
    no memory. If it does not remove the cliff, raise the bounds? [Yes, only if the admission fails.] → **yes, only
    if the admission fails** (2026-11-13; step 1 (c), told to its running agent).
57. **text-open-measures-every-line (full)**, asked again (2026-10-13: not now): may a TextArea measure only the lines
    near the viewport and estimate the rest of the scroll extent, refining it as lines are drawn (the scrollbar thumb can
    shift while scrolling)? Round 14 on real text: with ~40 rows on screen a drag frame makes 1,140–2,734 prefix tables
    and itemizes 131k–169k characters (zh/ja READMEs); the 154k-character file 2,178–5,288 tables and 9,900–13,550
    HarfBuzz calls a frame; an Arabic README 1,846 BiDi probes a frame. It is the root of step 1's costs. Large. [After
    step 1 lands, re-measure what is left and decide then.] → **re-measure after step 1, then decide** (2026-11-13;
    step 1's report gives what is left a drag frame; the question is asked again with those numbers).
    **Asked again 2026-11-14 with step 1's numbers.** Per drag frame after step 1, prefix tables / characters itemized /
    HarfBuzz calls: zh at 1440 1,140 / 131k / 11, at 960 2,734 / 169k / 57; ja 1,038 / 120k / 12 and 2,554 / 166k / 74;
    the 154k-character file 2,178 / 251k / 23 and 5,288 / 335k / 129; Arabic 1,845 BiDi probes and 5,429 calls at 1440,
    4,870 and 9,142 at 960. The shaping is gone; the O(document) itemizing stays: the largest drags now take ~11–12 ms a
    frame (the 154k file 451 ms and Arabic 460 ms per 40 frames, headless AOT), inside a 60 Hz frame. [Not now: what is
    left fits a frame on the largest real documents; keep it Waiting for a document that does not.] → **not now**
    (2026-11-14; Waiting).
58. **reactivity-junction-watch-index-staging** (r14-6): staging from a terminal or IDE (`git add`, `restore --staged`, a
    staged submodule bump) is never heard, so Changes stays stale until the next working-tree event. Hearing index
    renames again (and answering with a status) fixes 3 of 53 real git operations on both backends with 0 regressions,
    at the cost of 1–2 extra working-tree reloads after each outside checkout, pull or stash (2 git runs each over
    History, ~11 over Changes) and the app's own status heard back once or twice. Build it? [Yes: a correctness fix.]
    → **yes** (2026-11-13; step 3 (c)).
59. **Hover after a scroll** (r14-1): when content scrolls under a resting pointer, the list tint and hover styles stay on
    the row that scrolled away until the pointer moves (Junction 4 of 4 wheel series, Vesper 3 of 4). Should hover
    follow the row now under the pointer, as browsers do? One hit test a scroll frame (27–38 visits) before the frame
    draws, no extra frame; it changes where the tint is drawn during a scroll. [Yes, with before/after images from
    headless frames first.] → **yes, with before/after images first** (2026-11-13; step 9: the images go to the user
    before the change is committed).
60. **Junction's commit detail, per-file patches** (step 2): reading only the shown file's patch for a commit over
    262,144 characters cuts History browsing to 2.0–2.9 MB a key on all threads (from 10.4–10.5; GCs 15/12–13/4 →
    3–4/1/0 per 20 keys; over HultUI's last 300 commits 628.7 → 115.4 MB, up to 32 → 1 MB kept) and the first diff row
    of a big commit 323–369 → 193–204 ms. The cost: in such a commit, a file's first visit takes a git run the user
    waits for, 2.2–2.8 ms → 33.4–47.0 ms with a "Loading…" frame (2 frames; a47c1ffe, 278 files, real window AOT);
    revisits unchanged. (a) Keep it so; (b) keep the previous file's diff on screen until the new one lands (no
    "Loading…" frame, the git run stays); (c) once the Commit tab is open on a big commit, read the whole patch in the
    background (switching instant after ~0.2 s, today's bytes); (d) read the next and previous files ahead. [(b) with
    (d): a key walk through the files stays one frame a key, a jump to a far file shows the old diff ~40 ms, and
    History keeps the −75 % bytes.] The change and its 7 tests wait in `r14b2\junction-detail-patch.diff` and
    `CommitPatchTests.cs` (session 41943a9b's scratchpad); step 2's agent resumes with the answer after the step then
    building. → **(b) with (d)** (2026-11-14; step 2 resumes after step 4).
61. **Vesper's slow local folder** (step 6 (b), c8b16601): a navigation now moves the pane when the next folder's rows
    land, or at the 350 ms connecting delay, so no frame shows the new name over the old rows (real window 1.90 → 1.00
    frames a navigation; a real local folder lands in ~2.5 ms). For a local folder slower than 350 ms (a listing held
    700 ms: a very large folder, a sleeping disk, a mapped drive), the name now appears at 405–410 ms with the connecting
    block instead of at 16 ms over the old rows; the block appears when it always did; shares and archives unchanged.
    (a) Keep it so; (b) a local folder also moves the pane at ~50 ms when its rows have not landed (the name and the
    loading state from 50 ms, never over the old rows); (c) revert c8b16601. [(b): a slow folder answers within 50 ms,
    and ordinary navigations keep one frame.] → **(b)** (2026-11-14; step 6's agent resumes after step 7).

## Needs the user, round 15

Round 15 questions 62, 63 and 65 (62 asked 2026-11-14 from a framework user's report, 63 and 65 from the survey on
2026-11-15), all answered with the recommendations. Question 64 stays in the ledger until round 16's build order
names its item. Moved here at round 16's survey.

62. **Batch posted work** (2026-11-14; the other half of reactivity-posted-drain-bound, from a framework user's report):
    each posted action and await continuation runs outside a batch, so N posts that each write a signal a component
    reads are N rebuilds in one pass (the report's repro: 100 posts, 100 builds, expected 1), where an event handler's
    writes coalesce (`ReactiveRuntime.AutoBatch`). Round 8 declined batching the drain (Examined: "an await continuation
    that writes and then reads would see the old tree, in 5 apps"). An audit on 2026-11-14 of apps/, samples/ and src/
    (not tests/) found 0 such sites: posted code ends in a rebuild request with nothing read after it; focus and scroll
    go through pending flags read in `OnAfterBuild` (JunctionApp.cs:1107–1200, CommanderApp.cs:974–1030,
    MeridianApp.cs:344–371, VideoPlayer.cs:306); `AsyncLoader` landings (AsyncLoader.cs:147) and the media, web view and
    terminal applies batch themselves; nothing calls `FlushNow` or `SuspendBatching`; the drain runs before layout and
    render, so a deferred rebuild still lands in the same frame. Limits: `MarkDirty()` rebuilds at once even in a
    batch (ComponentHost.cs:67–92), so only signal writes (`Rerender`, `[Reactive]`) coalesce; a posted action that
    runs a nested loop (a file dialog under the WinForms host, whose timer runs whole frames: HultUIApplicationHost.cs:
    174–184) would hold the batch open across them, as a click handler already can (no app does either). (a) Keep it
    so: apps coalesce their own posts (REACTIVITY.md's rule), the user's app keeps its workaround. (b) Batch every
    drain pass by default under the existing `AutoBatch` switch, a nested pass suspending the outer batch (which also
    fixes the click handler's case), REACTIVITY.md updated; code elsewhere that writes a signal after an await and then
    reads an element that rebuild makes would read the old tree. (c) An opt-in batched post: new public API, nothing
    existing changes. [(b): posts then behave as event handlers do, none of our code breaks, and `AutoBatch = false`
    turns both off.] → **(b)** (2026-11-14; built with reactivity-posted-drain-bound in round 15, as its own commit,
    with the nested-pass guard and REACTIVITY.md; audit `tests/` first).
63. **painting-modifier-key-frames** (r15-2; step 2 (c)): a bare modifier key (Shift, Ctrl, Alt) and every auto-repeat
    of a held one draws a full frame of the same pixels in all five apps: a shortcut such as Ctrl+S draws 2 frames, 1
    of them identical; a held Shift (for a range or multi-select) ~30 identical frames a second; real window 5 Shift →
    5 frames, 1 + 30 repeats → 31. (a) Fix it in each app: the root key handler goes passive and marks unless
    `KeyChord.IsModifierKey` (Vesper's pattern: one line there, a wrapper in the other four), with a guideline in the
    docs; no framework change. (b) Fix it once in the framework's input net (a bare modifier key-down asks for no
    frame): an app elsewhere that draws something on a bare modifier without marking would lose that frame (none of
    the five does). [(a): it keeps the framework's rules.] → **(a)** (2026-11-15; step 2 (c), app level).
65. **junction-history-highlight-prefetch** (r15-4; step 10): each History rest tokenizes the opening file's two
    versions for the Commit tab, which may never be opened: a first walk of 120 Downs at 250 ms costs 3.13 MB a key on
    all threads against 0.90 with the colours cached (−71 %), app GCs 23/6/1 → 6/2/0 (UI-thread bytes the same).
    Without the prefetch the first switch to the Commit tab shows its diff uncoloured for up to ~350 ms. (a) Keep it so;
    (b) prefetch only once the Commit tab has been opened in this session; (c) prefetch after a longer rest (~600 ms);
    (d) never prefetch. Images of the tab switch at 50 and 400 ms can be made from headless frames. [(b): reading
    History alone stops paying, and once the Commit tab is in use it works as today.] → **(b)** (2026-11-15; step 10, images of
    the tab switch to the user before the commit).

## Needs the user, round 16

Round 15's question 64 (answered 2026-11-16, built as round 16's step 3) and round 16's questions 66, 67 (asked
2026-11-18 from the survey, answered with the recommendations; 66's live Narrator check passed 2026-11-19) and 68
(asked at step 6, answered "keep it"). Moved here at round 17's survey.

64. **Long lists with a UIA reader** (r15-7; decide with question 50's live Narrator/NVDA check): a list keyed by index
    that changes its contents renames every item to a reader: a Vesper navigation between two 1,000-file folders makes
    1,003 Name raises and 13,052 provider calls; a Junction ref move with History shown 1,003 raises and 13,184 calls,
    the bridge 59 % of the frame's UI bytes. (a) a11y-items-on-demand-sooner: lists over ~200 items are served on
    demand, which removes all of it (a list crossing 200 builds the whole tree once; AT-SPI needs the Orca check). (b)
    a11y-item-renames-unfetched: items no UIA client fetched raise no Name change (UIA only, smaller; the renaming walk
    stays). [(a), checked with the readers; (b) if (a) is declined.] Live check 2026-11-15: today and items200 sound
    the same to both readers, as neither reads any row a keyboard move reaches (log); decide after
    a11y-keyboard-moves-silent is fixed and the readers check again. → **(a), Windows only** (2026-11-16, after the
    second live check: items200 on the fix reads the same as without it in both readers; Linux keeps 2,000 until Orca).

66. **The gate and "a client listens"** (r16-7; step 4): under the gate (question 50) the bridge builds nothing until a
    UIA client asks for the root, but `AccessibilityClients.Report` still says "listening" whenever the desktop has a
    UIA listener (this machine always has one, which never asks for the root: 0 root asks in 16 launches). Three things
    read that: Meridian's web preview turns on WebView2's own accessibility tree, a terminal arms its reader settle
    timers, and text versions are kept for readers — all for nobody. (a) "A client listens" also waits for the first
    root ask: that work stops on desktops with no reader; web content is described only from the first root ask on.
    (b) Keep it as today: the gate covers our tree only. [(a), with a live Narrator check of Meridian's preview (open
    the preview, then start Narrator; the page should be read).] → **(a)**, with the live Narrator check of Meridian's
    preview (2026-11-18, the user: "I'll go with your recommendations"; step 4).
67. **How a dialog fades in** (r16-2, r16-3; step 5): `Dialog.Show` fades the whole window's scrim through a window-sized
    layer, and on GL Skia keeps its texture for the window's life: the first palette or dialog open costs 12–18 MB of
    GPU memory (32 MB maximized on the 4K) and 30–55 MB of process memory, kept until the window closes; Vulkan +19 MB.
    (a) Keep it so. (b) Fade the two parts separately (the scrim's colour, the panel's own opacity in a layer of its
    size): GPU −10 MB of the 18 (scene −15…−22 %), process −27…−45 MB; during the 120 ms fade (~14 frames) an opaque
    panel's inside is darker by up to 30–35 of 255 at mid-fade over white (identical at the start and the end). (c) No
    fade: −18 MB GPU, −42…−55 MB process, 1 frame per open instead of 12–15. (d) Keep the pixels and free the texture
    after the fade: works on Vulkan only (NVIDIA's GL driver keeps the memory). (e) Keep the pixels exactly with a
    renderer change (an element with opacity that paints only a uniform fill and has smaller children draws the fill
    at α outside and a children-sized layer inside): the same memory as (b), medium, every app's similar overlays gain.
    [(b), after before/after images of the fade at frames 2, 5 and 8 (headless, `PAINT_DUMPDIR`), shown to the user
    before the commit; (e) if the images show a visible difference.] → **(b)**, images of the fade at frames 2, 5 and 8
    to the user before the commit; (e) if they show a visible difference (2026-11-18, the user: "I'll go with your
    recommendations"; step 5).

68. **A gradient's last level** (step 6, 88bb5465, landed): keeping a gradient's shader by its size draws a box that moved
    with the canvas moved by the difference. Every History, Aperture and Meridian frame checked is byte-identical but
    Meridian's 1 px welcome rule at scale 1.0 at two window sizes: 25 and 14 pixels one level off (1 of 255), in 4 of 12
    frames. (a) Keep it (History's key frames 0 B in the render phase, 20 → 3 shaders made). (b) Revert 88bb5465.
    [(a): one level on a 1 px rule is not visible.] → **(a) keep** (2026-11-18, the user: "Q68: keep it").

## Needs the user, round 17

Round 17's questions 69, 70 and 71 (asked 2026-11-19 from the survey: 69 → (b), built as step 6; 70 → the
recommendation, step 4; 71 → the user named the account, kept in memory only) and 72 and 72b (asked at steps 5 and
11; 72b → (2), queued at the head of round 18's build order). Moved here at round 18's survey.

69. **The video player's bar fade** (r17-2, r17-3; step 6 (b)): the player's control bar fades through a window-sized
    layer that Skia keeps for the window's life: in Reel +12 MB of GPU memory at its default size and +32 MB near
    maximized (~48 MB in 4K fullscreen by arithmetic, ~96 MB on an HDR swapchain), private +13…+23 MB. Giving the slider
    and the bar's glyphs their paint bounds shrinks the layer to the bar (−93 % of its area): GPU −12…−30 MB, private
    −14…−16 % a playing window. During the 0.3 s fade-out and 0.15 s fade-in, 1–2 pixels of the full-screen icon are one
    level off (1 of 255) in 50 of 111 frames; every other frame is byte-identical. (a) Keep today's fade. (b) Bounds,
    with the one-level change. [(b): the same kind of change as question 68's.] → **(b)** (2026-11-19, the user). Before/after images of the fade frames
    on request (headless, `PAINT_DUMPDIR`).
70. **Colours before rows** (r17-6; step 4's route (a)): moving to a file in Junction's Commit view draws its diff plain
    and the colours land a few frames later; today every row on screen is then made again (a first visit costs about
    twice a revisit's bytes and 2 frames). (a) Hold the file's first frame until its colours land when the tokenize is
    short: 1 frame, about −50 % bytes a first visit, the diff shows a little later. (b) Draw plain at once and recolour
    the rows in place when the colours land: step 4, no decision needed, −36…−40 %. [(b) now; (a) only if step 4's
    numbers leave a difference worth a later first frame.] → **the recommendation** (2026-11-19, the user). Step 4
    (d97b361e) landed −29…−35 %; (a) would add −25…−32 % and 2 → 1 frames a first visit with the diff shown later by
    the tokenize's time: not built (Waiting junction-colours-before-rows-route-a).
71. **Jellyfin's user** (r17-8): jellyfin.home has 3 users, so an API-key sign-in needs a user name (the host logs
    `signin=NotFound: … has 3 users — name the one to browse as`; this is why round 16's sign-ins returned
    `library=none`). Name the user the surveys should browse as (`START_APERTURE_USER`), or leave Aperture's library
    unmeasured. [A user with a small library, or a test user.] → the user named the account (2026-11-19); it is in
    memory `aperture-jellyfin` and in each brief, not in committed docs (the repository is public).

72. **A file as its own F3 partner in Vesper** (step 5, 9dd31b91): with both panes on the same folder and the other
    pane's cursor on ".." or a folder, Vesper pairs the cursor's file with the same file in the other pane, rings it,
    and moves that ring with every cursor key, so each key builds the window (29.5 KB a key against 2.2 KB; expert 8's
    real window 32.9 KB). Comparing a file with itself shows no difference. (a) Keep it so. (b) Never pair a file with
    itself: no ring there, and F3 does what it does with no partner. [(b), if F3 with no partner opens the file as
    usual; the build agent checks that first and shows the before/after ring.] → **(b)** (2026-11-19, the user; step 11).
72b. **The same, now that F3 is known** (step 11 stopped, 2026-11-20): F3 is "Compare files", and with no partner it
    opens the diff as "Right file missing" with a "Copy left → right" button, so (b)'s condition does not hold; in the
    self-pair layout F3 today shows "Files are identical". Which instead? (1) Drop only the ring there (F3 keeps showing
    "Files are identical"; the ring then no longer always marks what F3 opens). (2) F3 does nothing there, as on a
    folder, and nothing is ringed (the rule stays "a ring marks what F3 compares"). (3) F3 opens the viewer there (new
    behaviour). (4) Keep it as it is. Each of (1)–(3) also removes the per-key build (29.5 → 2.2 KB a key).
    [(2): comparing a file with itself is never useful, and it keeps the ring's meaning.] → **(2)** (2026-11-20, the
    user: "b", the second way): F3 does nothing there, as on a folder, and nothing is ringed.

## Needs the user, round 18

Round 18's questions 73–76 (asked 2026-11-22 from the survey) and 77 (asked at step 3), all answered and built
(73 → (b), step 11; 74 → (c), step 12, the HDR run owed; 75 → (a); 76 → (a), with step 3; 77 → (a), with step 7).
Question 78 stays in the ledger. Moved here at round 19's survey.

Round 18 questions (from the survey, 2026-11-22). Recommendations in brackets. Where Back lands in Aperture (step 3)
is not asked: aa8b0c6c and History.cs already promise "back where you were scrolled"; step 3 keeps the scroll offset.

73. **The drag ghost's layer** (r18-2; step 11 (b)): Junction's repository drag (the sidebar reorder, the only in-window
    drag in the apps) draws its ghost through a window-sized layer that the GPU keeps for the window's life: +18 MB of
    GPU memory at the default size after the first drag (about 48 MB maximized on the 4K, by arithmetic). Bounding the
    ghost's layer removes it (−27 % of the window's GPU memory), but during a drag 23 of 29 frames differ in 2–5 pixels
    at the ghost's edges by up to 6 of 255 (the layer's origin moves; frames before and after the drag are identical).
    (a) Keep today's ghost. (b) Bounds, with that change. [(b): the same kind of change as questions 68 and 69, during a
    drag only.] Before/after images on request (headless, `PAINT_DUMPDIR`).
74. **Two swapchain images on Vulkan** (r18-3; step 12): Reel and Aperture hold 3 swapchain images; 2 save GPU memory
    all session (Reel maximized-sized −30 MB in SDR, about −180 MB in HDR playback; Aperture −17 %) with the same frames
    in playback, but in a window drag while a video plays about 40 % of frames wait up to one refresh (8.5–9.1 ms at 120
    Hz) against 2 of 57 with 3. The HDR (F16) drag with 2 images is unmeasured: it is the HDR held-drag run that needs
    your approval. (a) Keep 3. (b) 2 for the 8-bit swapchain only (SDR video and browsing). (c) (b), and one guarded HDR
    drag run in the build (an HDR clip on the 4K, a maximized-sized window, stopping on any stall over 1 s) to decide
    F16. [(b) now; (c) if you approve the run.]
75. **Keep the page Back returns to in Aperture** (r18-6): Back to Home or a library makes the whole page again (Home
    323 elements, 322 KB; a grid 336, 338 KB). Keeping that one page hidden while away (~330 elements, ~0.3 MB) would
    make Back about −80…−90 %, but goes against REACTIVITY.md's rule that a replaced view is let go (the Meridian leak).
    (a) No. (b) Keep one page. [(a) for now: steps 7–9 shrink Back's builds first; ask again with their numbers if Back
    still matters.]
76. **Aperture with a screen reader** (r18-7; not perf): (1) Escape from a library opened from the rail goes Back to
    Home, whose cursor was never set, so the keyboard focus goes nowhere and the reader stays on a gone element until
    the next arrow; (2) Enter on a card opens its page and the reader hears only "Play, button", not the film. (a) Back
    and Escape focus the page's cursor card, or its first card when there is none, and Play's name carries the title
    ("Play <title>"). (b) Leave both. [(a); a small app change that can ride with step 3.]
    → the user asked for images and the image diff first (2026-11-22): sent the three frames that differ most (f015,
    f021, f029: 7, 4 and 5 pixels, max 6/255, at the ghost's left edge, the status dot and the right edge) at 3× with
    the differing pixels marked, and a whole frame for context (`r18-painting\images\`, `ghost_images.py`). → **(b)**
    (2026-11-22, the user, after the images: "It looks fine after the changes so lets go ahead with it.").
    → **(c)** (2026-11-22, the user: "b and do the test"): 2 images for the 8-bit swapchain, and the one guarded HDR
    drag run in step 12 (an HDR clip on the 4K, a maximized-sized window, modal-loop steps, stop on any stall over 1 s)
    decides F16.
    → **(a)** (2026-11-22, the user): no.
    → **(a)** (2026-11-22; the user's second answer read "75: a", taken as 76: a — correct it if not): it rides with
    step 3 as its own commit.

77. **Aperture: focus on a page opened by a number key or the palette** (step 3, r18b3; not perf): after step 3, Back
    and Escape focus a card, but a page that has no cursor opened by a number key (Digit2) or the command palette from a
    film page still leaves the keyboard focus on nothing, as before step 3 (no focus event; a reader stays on a gone
    element until the next arrow). (a) Focus the page's cursor card, or its first card on screen, on every way into a
    page, as Back and Escape now do. (b) Leave it. [(a): the same rule everywhere; a small app change, its own commit
    with step 7.]
    **Answered (a)** by the user 2026-11-23 ("Yes it should"): its own commit with step 7 (r18b7).

## Needs the user, round 19

Round 19's questions 79–81 (asked 2026-11-24 from the survey), all answered with the recommendations and built
(79 → (b), step 12; 80 → (b), step 10; 81 → (a), step 13). Questions 82 and 83 stay in the ledger until round 20
builds them. Moved here at round 20's survey; 82 and 83 followed at round 21's survey (below 81).

79. **Keep the page Back returns to in Aperture** (r19-6; question 75 asked again with round 18's numbers, as its answer
    said): after round 18's steps 7–9, Back still makes the whole page: Home 285–297 elements, ~286–296 KB; a grid 292,
    ~286–288 KB, the same headless and in the real window. Enter is 13–135 KB, so Back is 70–87 % of an open-and-back.
    Keeping one page (Home or a grid) hidden while away retains ~300 elements (~0.25–0.3 MB) and cuts Back about 85 %,
    but goes against REACTIVITY.md's rule that a replaced view is let go (the Meridian leak). (a) No. (b) Keep one page,
    dropped on sign-out and on a scale or theme change. [(b): one page is bounded, where the rule's leak was not; step
    12.]
    → **(b)** (2026-11-24, the user: "I go with your recommendations for 79-81"): step 12 goes ahead.
80. **Name changes for list items no reader was given** (r19-7; question 64's (b), now measured): with a UIA reader, a
    Vesper navigation between two folders of ≤200 entries raises ~153 Name changes for rows no client ever fetched:
    5.0–5.2 ms of a 6.6 ms frame with a reader-like client, 1.6–2.0 of 4.1–4.4 ms focus-only (1.4 ms with the bridge
    off). (a) Leave it. (b) Raise no Name change for an item that has no native object yet: the frame to ~1.7 ms (−75
    %); a client listening for Name changes on the whole subtree no longer hears renames of rows it never got (NVDA
    ignores them). UIA only. [(b); step 10.]
    → **(b)** (2026-11-24, the user: "I go with your recommendations for 79-81"): step 10 goes ahead.
81. **Keyboard context menus in Junction's lists** (r19-7; 783be68f; not perf): Shift+F10 and the Menu key open nothing
    in Junction: all 18 of its menus are on rows of a focused VirtualList, and `FindContextMenuOwner` walks up from the
    list, never into its current row (Junction moves `SelectedIndex`; `CurrentIndex` stays −1). A keyboard or reader
    user cannot reach any row menu. (a) The framework asks a focused list's current or selected row first. (b) Junction
    gives each list a menu for its selection. (c) Leave it. [(a): every app with row menus gets it; Vesper, Aperture and
    Meridian handle the keys themselves; step 13.]
    → **(a)** (2026-11-24, the user: "I go with your recommendations for 79-81"): step 13 goes ahead.

Questions 82 and 83 (asked at round 19's steps 11 and 13, answered 2026-11-25: 82 → (b), 83 → (a)) were built as
round 20's steps 1 and 2 (c89f81c5, 680542a1) and moved here at round 21's survey.

82. **Aperture's hero pictures cut to the band they show** (round 19 step 11 (a); not kept for pixels): cutting each
    film's backdrop to the rows its box (at most 420 logical px tall) can show saves, on the real Jellyfin at Home after
    6 pages on the 4K at 150 %: in a 1440×900 window hero pixels 19.3 → 11.4 MB, picture textures 33.3 → 25.3, DXGI
    local −8.6 %, private −8.2 %; filling the 4K private −9.6 %, DXGI local −6.4 % (the server never sends a backdrop
    larger than its 1920×1080 original, so the −90 MB estimate did not happen). But frames are not byte-identical: each
    hero frame differs by one level (1 of 255) in 112–4,830 pixels (≤0.064 %), all inside the hero (Skia's sampling
    coordinates round differently on a cut picture; aligning the band to 64 rows or drawing without mipmaps did not
    remove it), and a window narrowed by more than one width step before the new picture lands draws the old band zoomed
    until it does. (a) Keep the whole picture. (b) Cut to the band, with those pixel changes. [(b) if the images look
    the same to you, as with questions 68, 69 and 73: the frames are saved (`r19b11\hero-base\`, `hero-change\`) and can
    be shown with the differing pixels marked; the patch is `r19b11\hero-band.patch` in session e91920b9's scratchpad.]
    → **(b)** (2026-11-25, the user, after seeing the 2 most-changed of 12 frame pairs, differing pixels marked: "The images
    look the same to me so go ahead."): every differing pixel is 1 level in one channel, 0.009–0.206 % of a hero's
    pixels, in rows. Round 20's decided step 1; the patch is on branch `claude/q82-hero-band` (ad75ec20; the Alt hunks
    of the saved tests patch dropped, as 1cc5725f landed them).
83. **Junction's row-menu lists and the keyboard focus** (round 19 step 13; not perf): since fa6f96e2, Shift+F10 and the
    Menu key open a focused list's current row menu, and in Junction that now works in History, the only view whose list
    holds the focus. The Files, Commit and Changes views and the 14 other lists with row menus (Branches, Tags, the
    sidebar…) focus nothing, so their menus are still out of reach from the keyboard and for a reader. (a) Each such
    list takes the focus when nothing else holds it, as History does (one more Tab stop and a reader focus event when a
    view opens). (b) Leave them. [(a): the row menus become reachable without a mouse; an app change in Junction, its
    own commit with tests.]
    → **(a)** (2026-11-25, the user: "Sure go ahead."): round 20's decided step 2.

## Log, 2026-10-07 to 2026-10-25

- 2026-10-07: brief, ledger and `scripts/perf/idle-gate.ps1` written; round 1 survey started.
- 2026-10-07: user removed the round cap and allowed more roles. Split into eight: text
  pipeline out of SkiaSharp, reactivity and reconcile out of layout, accessibility
  bridges out of .NET, and a new app-workloads profiler. Experts 5–8 joined the round 1
  survey late; 1, 2 and 4 were told their narrower scope mid-survey.
- 2026-10-07: session restarted and moved to worktree `distracted-mendel-5071ba`; the eight
  surveys were resumed from their transcripts. All eight reported; no expert satisfied.
  Reports saved in `17-reports/`; survey worktrees removed (probe code kept in the
  scratchpad). Round 1 build started: 12 items, best first.
- 2026-10-08: round 1 build items 1–11e and the truncation app follow-ups landed (see
  Landed). Paused before 11f at the user's request; nothing uncommitted. Two questions open
  for the user (Needs the user). Nothing pushed or merged.
- 2026-10-09: round 1 full suite passed (30 projects, 0 failures); merged into main as
  34d7dec on a detached origin/main (main had 4f24adb/d00cfe1 from another session), suite
  passed again on the merge, pushed d00cfe1..34d7dec, primary fast-forwarded behind the guard.
- 2026-10-09: CI green on 34d7dec (run 37861109308). Round 2 survey started, eight experts.
- 2026-10-09: round 2 surveys in (all eight not satisfied); reports in `17-reports/r2-*`;
  queue re-ranked into 14 build steps; 12 questions for the user; survey worktrees removed.
- 2026-10-09: the user answered all 12 round 2 questions (recommendations taken; WSL install yes). Queued items 15–18.
- 2026-10-09: installed Mesa + Noto fonts in WSL Fedora (user approved); round 2 step 6 next.
- 2026-10-10: round 2 full suite passed (30 projects, 0 failures); merged into main as 0951288, pushed 34d7dec..0951288, primary fast-forwarded.
- 2026-10-10: CI green on 0951288 (run 38072271269); tagged and pushed the five app releases (3 + 2).
- 2026-10-10: all five app releases published with installers (Vesper re-run once: runner not acquired). Round 3 survey started.
- 2026-10-10: round 3 surveys in (all eight not satisfied); reports in `17-reports/r3-*`. Three
  round 2 regressions (845cd16, a06e152, fd1655e) and a UIA closed-window leak lead the queue;
  16 build steps, 13 questions for the user; survey worktrees removed (probe code kept in the
  scratchpad). Paused for a break at the user's request.
- 2026-10-10: two user reports during the pause. Vesper's thumbnail area kept its old width after a
  resize until a key press: fixed 8c0385c (Brief and Thumbnails rebuild on resize). Aperture's Home
  resizes much slower than other apps: an app-workloads diagnosis agent is measuring it (Vulkan F16
  swapchain vs whole-app rebuild per step vs card pictures); result goes into the round 3 build.
- 2026-10-10: Aperture resize diagnosed (`17-reports/r3-aperture-resize.md`): not the start screen —
  every step rebuilds the Vulkan F16 swapchain (92 %, 32 of ~37 ms; Reel the same; GL apps 4.6 ms).
  Drag over-allocation prototyped 37 → 9 ms; joins step 9 if approved (question 14); the
  FIXED_EXTENT opt-in is broken. Questions now 15.
- 2026-10-10: the user took the recommendations on 14 (yes, fix the opt-in) and 15 (not now);
  questions 1–13 still open.
- 2026-10-11: round 3 build resumed. Step 1 landed 2110fe7, bc7ee2f (minimized-window
  regressions). Guideline notes: dispose MediaPlayer and web view controllers when they close (a
  live GpuFrameSink makes a dirty minimized window walk its tree); an app's own IGpuImageSource is
  released by setting Source = null.
- 2026-10-11: step 2 landed (c10f176..e67a073): selection moves patched, not rebuilt (+ a11y-only
  frames draw nothing, 8488c13), AT-SPI status serialized, UIA text value from the node, UIA
  providers released on close. Windows and WSL test projects pass. New waiting item
  a11y-uia-host-reads-off-thread. Guideline notes: `SelectedIndex` costs no a11y rebuild up to 2,000
  items; in tests `PumpFrame()` is false for a frame only accessibility asked for.
- 2026-10-11: step 3 landed (027e5e0..6902403): Junction History one rebuild per key; diff rows
  memoized on item rows; diff, comparison, viewer and thumbnail rows named for readers; two suite
  rows. Guideline notes: rebuild for a background result only if the build on screen read it;
  never derive list rows in Build (memoize by input identity, item rows + shape key, mutation-test
  every shape input); label every record/index list (ToString() dumps cost 744 KB per keystroke);
  removing allocations can move a gen-0 GC into a frame — compare frames without a GC.
- 2026-10-11: step 4 landed (0e613b4..716cd08): Reel playback session −87…−88 % UI-thread bytes,
  VideoPlayer rebuilds 290 → 5 per 10 s. Found: Aperture's and Reel's periodic playback duties
  (heartbeat, resume save) run in the app Build, which rarely runs during quiet playback; queued
  as step 4b (correctness) ahead of step 5. Guideline notes: read fast signals untracked in Build
  and write live elements from an OnMount Effect; read coarse facts through a Computed; keep an
  animation level in a plain field; new suite rows can shift other rows' JIT timings.
- 2026-10-11: step 4b landed (3374044..52f7aa6): Aperture's progress heartbeat and Reel's resume
  save now run during quiet playback; broken since each app's first commit, so the current and
  previous releases have it. Guideline: Build is not a clock — periodic work rides a ticking signal
  and checks `Application.Time`; state-driven work goes in an Effect disposed with what it watches.
- 2026-10-11: step 5 landed (1d87428, 33017e3): prefix tables in kept lists (long document open
  −58 % bytes, 20k-line log −64 %); span prefix measure for merged-cluster lines. **Release phase:
  run the WSL Linux tests** (text change; not run in the step). Guideline notes: build one-off tables
  in capped kept scratch lists and copy exact arrays out; measuring callbacks take text + length;
  a BiDi width cache must key on paragraph direction.
- 2026-10-11: the user answered questions 1–13: recommendations on 1, 3–10, 12, 13; (a) on 2 (every
  pointer-move handler once per frame); yes on 11 as long as headless still works.
- 2026-10-11: the user changed question 2 to (b): only splitter, pan, slider and scrubber coalesce.
- 2026-10-11: step 6 landed (1982d18, 473126e): style marking once per subtree (component edit
  −15 % JIT), theme switches lay out only what changed size. Guideline note (THEMES.md): ApplyTheme
  runs every style pass — mark layout only when a measured size changed, and mark a part whose box
  you wrote. For reconcile-restyle-on-change: `NoteChildJoined` must stay in the three add paths.
- 2026-10-11: step 7 landed (eedbad4, af8a9c5, c82b964): AOT blob building −56 B per blob,
  Powerline/task-tick frames ~0 B, merged-cluster lines 0 B per steady frame. Guideline notes: AOT
  and tier-0 JIT heap-allocate helpers warm JIT keeps on the stack — prefer struct APIs and check
  AOT bytes; pass polygon points as a span; a closure capturing a struct on a draw path costs ~120 B
  per call — cache by value on a shared owner.
- 2026-10-11: step 8 landed (20bd312, 48f6010, 03d0832): native text blob handles (the user's
  headless condition met; a fourth C function, `sk_textblob_get_bounds`, was needed — told to the
  user) and per-stretch sub-blobs (spanned text −15…−70 % time). **Incident:** step 8's GPU probe
  window (Borderless, env var only) took the foreground four times, ~1 s each, while the user was in
  their browser; the brief's focus rule now requires the default frame, the in-process SDL hint and
  a foreground guard.
- 2026-10-11: step 9a landed (42d30df, 1890597, 48bfbdf): Vulkan frees disposed-image textures
  (−178 MB DXGI on 8 photos) and keeps swapchain render targets (2 KB/frame → 0, frame −10…−16 %).
  **Focus, again:** an early 9a probe window (default frame, in-process hint) took the foreground
  twice; its guard handed it straight back and stopped the run. `WS_EX_NOACTIVATE` fixed it over
  several hundred runs; the brief's focus rule now requires it too.
- 2026-10-11: the user reported that when 9a's probe stopped mid-frame, Brave's videos paused for a
  while and recovered; information only (runs continue as they are). Brief: close windows
  gracefully, batch launches, log a timeline, stop on device-lost or stalls over 1 s.
- 2026-10-11: step 9b landed (d8183e4..4b46cc9): drag steps ~35 → 6–8 ms on Vulkan (MAILBOX).
  Incidents, told to the user: the focus guard fired once (21:18, Aperture's custom frame activates in
  its constructor — queued as customframe-install-activates); FIFO one-to-one probes hung (one window
  21:49–22:00 until terminated) → MAILBOX-only rule; **two mid-drag screen captures at ~23:40 grabbed
  the user's browser instead of the probe window** (the driver's HWND_TOPMOST did not raise it); the
  agent viewed one and deleted both. Captures are now in-process only and saved only when the probe's
  marker is on screen; the remaining four are 1618×904 window frames.
- 2026-10-12: the user is away until 18:00 (no load expected). Step 10 landed (52ff0d4..e7947b0):
  idle apps wake 0 times a second (was 61), minimized 0 (was 36–38); deadlines on time; focus guard
  never fired. Decided without asking: bound the tween first step by one interval (step 12), inside
  the approved answer to question 5.
- 2026-10-12: step 11 landed (1a90bae..9eb5a27): a hover move costs only the platform's 40 B input;
  splitters, pans, sliders and the scrubber rebuild once per frame (−85…−94 % bytes per drag frame).
  Focus guard never fired. Guideline notes: hover styles cost nothing per move; a root move handler
  costs 64 B per move window-wide; an app's own move handler that calls MarkDirty still rebuilds per
  move (no public coalescing API).
- 2026-10-12: step 12 landed (b907c40..0dc4999): toasts 23 → 2 app builds; Junction spinners and
  remote-op motion 0 rebuilds; Meridian's send readout no longer stacks; no extra first frame. Added
  step 17 (round 3 fix-ups): the GitLab test-fake race failed twice and would make the full suite
  flaky, a pre-existing toast opacity bug, and the custom-frame activation. Guideline notes: animate
  the element through a Ref; `onChanged` wired to MarkDirty fires on discrete changes only; a readout
  timer writes its label and stops with its owner.
- 2026-10-12: step 13 landed (c306de2..2643e46): TextArea edits re-wrap only touched lines (−8.3 MB
  held on a 20k-line log, typing −26…−28 %), text memos bounded by bytes (worst case −51…−59 %
  retained). Step 14 split: 14a framework parts + Vesper, 14b Junction lists + Aperture grid.
- 2026-10-12: step 14a landed (603f900..0971573): rows inherit from their list (Branches layouts per
  key 255 → 34), kept item labels (−59 % a11y walk), Vesper on kept rows (−60 % per key). Guideline
  notes: a shape field changes only when what is drawn changes (normalise "nothing"); a label lambda
  capturing build state keeps nothing — hold the delegate in a field. Lead: `InvalidateRow(i)` would
  let Vesper's same-name partner remake ~4 rows a key instead of 32.
- 2026-10-12: step 14b landed (5fbce87..89a15a7): Junction Branches −72 %, Tags −53 % per key; Files
  on a virtual list (−99 % per key, −90 % time); Aperture grid −46…−64 %. Found and fixed a released
  bug (junction-v1.20.0): kept History rows lost their icons after a display-scale round trip. Step 17
  gains a framework safety net for it and Aperture's library paging bug (pre-existing). Guideline
  notes: per-row state goes in a value item from a lazy view, not the shape; keep the model objects
  between builds; display-scale glyphs belong in the shape.
- 2026-10-12: step 15 landed (5c2e4d3..d6796d3): rebuild-made name/description/expanded/role changes
  told; AT-SPI child order right in a caching client (10/10 live). Change 4 (skip the bounds refresh
  when nothing moved) reverted by the orchestrator (0a31d93): it cost every element 16 B and slowed
  a11y/create 5 % for a case this round already removed. Two possible new events queued as round 4
  questions (AT-SPI reorder, IsEnabled through a rebuild).
- 2026-10-12: the user started the suggested task for the FakeGitLabHandler race in a separate
  session (step 17 leaves it alone) and asked to pause after round 3 is merged and released.
- 2026-10-12: step 16 landed (b62f14f..4c49ccc): colour emoji on Linux and VS16 symbols on Windows.
  Guideline note: a per-character check in the itemizer must be gated by a vectorized scan.
- 2026-10-13: step 17 landed (0517b6d..723077e): toast replacement opacity, custom-frame activation,
  Junction remote-op test settle, item rows remade on a display-scale change, Aperture library paging.
  Round 3 build complete; full suite next.
- 2026-10-13: full suite on the branch passed (30 projects, 0 failures; Junction 969). origin/main had
  moved (8524328: the user's separate session fixed the GitLab fake race), so the merge was made on a
  detached origin/main (288d4b4), built and the full suite run again on it (30 projects, 0 failures),
  pushed 8524328..288d4b4, primary fast-forwarded behind the guard. CI run 38322327278 started.
- 2026-10-13: CI 38322327278 red on test-linux only: `SpannedLineSubBlobTests.TheCorpus_HasRunsInXOrder_
  AndRunsWhoseXGoesBack` ("122 runs in X order, 0 going back") — the runner has no Devanagari font, so
  no run goes back; a test precondition, not a flake or a code bug (no re-run). Fixed 3c2395e
  (`[DevanagariFontsFact]`, as `[HanFontsFact]`), pushed 288d4b4..3c2395e (fast-forward), primary
  fast-forwarded. CI run 38323118109 started.
- 2026-10-13: CI 38323118109: test-linux green (the font fix worked); the Windows job failed once on
  `Junction.Tests.DiffItemLabelTests.TheLabelsAreMadeOnce` (label remade between two reads — likely
  Junction's watcher reloading after its own git writes, see junction-watcher-self-reload); re-run once
  per the brief: attempt 2 green on all three jobs. Tagged 3c2395e and pushed 3 + 2 tags:
  junction-v1.21.0, vesper-v1.21.0, meridian-v1.4.0, aperture-v1.20.0, reel-v1.5.0; installer runs
  38324218701, 38324219011, 38324219212, 38324271540, 38324271987.
- 2026-10-13: Junction, Vesper, Aperture and Reel released with installers (Junction-Setup-1.21.0.exe,
  VesperCommander-Setup-1.21.0.exe, Aperture-Setup-1.20.0.exe, Reel-Setup-1.5.0.exe). Meridian's run
  failed test-linux on `SpannedLineSubBlobTests.ANewSubBlob_AllocatesNothing` (40.4 B a row against a
  bound of 40: a single-shot read caught a retired ~8 KB allocation context) — re-run once (attempt 2),
  and the bound fixed to 120 on the branch (8e68ff8; the no-presize mutation still fails at 279 B),
  pushed 3c2395e..8e68ff8 to main (fast-forward), CI on it started.
- 2026-10-13: Meridian's installer re-run green; Meridian-Setup-1.4.0.exe published. CI 38326831433
  on 8e68ff8 green on all three jobs. Round 3 closed: Round 4, paused before its survey at the user's
  request.
- 2026-10-13: resumed; the user approved both queued a11y events (AT-SPI reorder signal; IsEnabled
  changed by a rebuild). Round 4 survey started, eight experts.
- 2026-10-13: round 4 surveys in (all eight not satisfied); reports in `17-reports/r4-*`. One review
  objection each from 4 (lost wake since the infinite idle wait) and 6 (Vesper grid resize rebuilds);
  round 3 confirmed in the real apps. 14 build steps, 4 questions; survey worktrees removed.
- 2026-10-13: the user took every recommendation on the 4 round 4 questions (mono-ASCII fits yes;
  estimated extents not now; foreground UiTests opt-in; wake-latency watch item closed). Step 1 landed
  (8fe5af5, 90a0902, 94ff249): lost wake fixed, frame-pacing test at 200 Hz, TextBench warm-up.
- 2026-10-13: step 2 landed (5d99eca..811d25f): a key press draws one frame, not two (−40…−47 % frame
  time per press), no-op wheels draw nothing, Vesper idle moves draw nothing; `OnPassive(handler,
  listening)` public. Guideline notes: a mostly-idle move handler goes in OnPassive with a cached
  listening delegate; any ordinary handler costs a full frame each run (incl. a root KeyDown/PointerUp
  ignoring most input, any KeyUp); a control callback that changes something visible must mark dirty.
- 2026-10-24: step 3 landed after the weekly reset (7f35dca4, ef4de655, 23c1f187, e012b59f): button
  enabled state and AT-SPI reorders told; status subscribed before read; UIA reads from the node (0 visits).
  Windows suites and WSL pass.
- 2026-10-24: step 4 landed (363d69f2..0ce81399): rich text caret moves patch the a11y tree (−99 % per
  key), share text with a reader, read-only reaches readers, and the TextArea text pattern (no
  whole-text Value per keystroke). All suites and WSL pass.
- 2026-10-24: step 5 landed (3af6da75..2a166dc2): Junction keeps its chrome in parts (−56…−73 % per key
  headless, AOT History −54 %), Tags rebuilds once, review caret moves keep the rows (−84 %), a reconcile
  puts a kept host back unmarked (framework), fixtures quiet git. 0 px on 21 screens; all suites pass.
  Guideline notes: a child component's host is a flex item of its own (give it the root's FlexShrink/
  FlexGrow); kept hosts need keyed parents; persistent parts need a signal for the plain state they show,
  with "rebuild the chrome" the default and view-only paths opting out.
- 2026-10-24: step 6 landed (f5560d9c..7f0bc491): a Vulkan video frame allocates 96 B, not 454 (no
  finalizable object per frame); video keeps its rate inside the modal move/size loop (120 fps clip: drops
  49–115 → 0–3); a drag keeps the F16 offscreen (81 → 5 made, step −20 %). Focus guard 0 events over 36
  launches; validation clean. Guideline note: a GPU producer raises repaints off the UI thread through
  `IVideoSink.RequestRepaint`, not its own post, so it keeps its rate inside the modal loop.
- 2026-10-24: step 7 landed (f5723a09..e6d0691b): scrubber hover −94.6 % (card moved in place through
  Refs), `VideoPlayer.RefreshPreview()` (Reel 120 → 0 rebuilds per file; the card now appears under a
  resting pointer), Computed notifies without allocating; Reel's next-file stills bug fixed (every
  released Reel). Guideline notes: a value that follows the pointer is written through Refs, build only
  when an element appears or leaves; clear Refs when a build stops making their element; call
  `RefreshPreview()` when a late still lands. Build trap: restoring a file with PowerShell `Copy-Item`
  keeps its old mtime and MSBuild skips the rebuild — restore with `git show >`/`cp`, then `touch`.
- 2026-10-24: step 8 landed (08f08291..fc9fac95): wrapped resize −98 %, long document open −73 %, 20,000-line
  log open 65.9 → 6.7 MB; paragraphs −7…−27 %; monospace JSON opens −91 % (approved fits-by-count). 21
  scenes pixel-identical (system fonts and DejaVu, A/A control); WSL Fedora passes. Headless only (the
  desktop was in use). Guideline notes: use `FontFamilies.Monospace` for logs, JSON and code in a
  TextArea; a range-overload `IRenderContext` answer is only good until the next text call. Traps:
  filtered default-JIT runs show +6–12 % on barely touched rows (recheck with
  `DOTNET_TC_CallCountingDelayMs=0`, PGO off or AOT); the shaper's float pen drifts over ~9,000
  characters, so proofs shape long strings in pieces.
- 2026-10-24: step 9 landed (ca53ab97, 0c7e90c3): variable fonts (Cascadia, Segoe UI Variable, Noto Sans on
  Linux) draw sub-blobs: terminal coloured screen −60 %, selectable viewer −48 %, JSON −10…−15 %, first
  draw −5…−9 %. All Windows suites and WSL (10,358) pass. Guideline notes: colour spans in any outline
  face draw only what each stretch reaches; colour-emoji and bitmap-strike faces (Calibri, Courier New
  Regular) still draw the whole run per stretch — avoid them for coloured code, logs and terminals. A
  Windows pixel A/B needs an A/A control or a raised glyph cache (DirectWrite remakes masks by history).
- 2026-10-24: step 10 landed (01495ae9..5a5e278e): terminal frames allocate nothing (6 KB → 0), the rich
  text editor's last render allocation gone, Aperture's hero scrim seam fixed, long menus draw only visible
  rows (−8…−13 %). 20 frames identical (A/A identical); Windows suites and WSL (10,365) pass. Guideline
  notes: no new strings in Render — keep the last drawn string and compare against the builder; compare
  values before making a "where am I drawn" record for a bridge thread; for hundreds of choices use a
  filtering list (palette, VirtualList), not a menu; a scrim ending inside a picture fades to 0 %. Test
  traps: an overlay that doesn't fit moves to y = 0, so aim at the popup's `WindowBorderBox`; a stub
  subclassing `NullRenderContext` must re-declare `IRenderContext` for a default-member override to apply.
- 2026-10-24: step 11 landed (14b81358, 360e7ea4, 5caf41af): with a reader, a leaf's value, toggle, range or
  name patches one node (TextInput −97 %, checkbox −99 %, label −79 %; Reel playback a11y bytes −57 %);
  overlays opening/closing reach readers (regression caught in-step, older gap fixed). Streams identical
  in 29/30 scripts plus FlaUI and live AT-SPI; all suites, guarded UiTests and WSL (10,395) pass.
  Guideline notes: a leaf's own value/toggle/range/name change costs ~1 KB and no tree with a reader; a
  name change under a button or tab with no `AccessibleName` rebuilds the whole tree (give such buttons
  an AccessibleName); a text that changes often marks layout and rebuilds once per refresh.
- 2026-10-24: step 12 landed (2dd9d28a, a0269f44): themed controls keep layout across a no-op patch (Junction
  Commit 17.7 → 1.1 laid out per key), a rebuild restyles only what it patched (−81…−87 % resolves on
  Junction walks). Audits clean, 51 frames identical, full solution and WSL pass. Guideline notes: a
  control whose `ApplyTheme` writes its own padding/border/size compares and marks layout on change (and
  with `PatchThemesTwin` touches only itself and its children); writing a part's inherited style from
  `ApplyTheme` needs `part.MarkStyleDirty()` unless it depends only on the theme; a write through a `Ref`
  into kept rows, persistent child components or a control's parts needs `MarkStyleDirty()`. Process: the
  agent wrote to two temporary sibling worktrees with shell commands before a session hook stopped
  Edit/Write there; both removed (checked with `git worktree list`), all later work in this worktree.
- 2026-10-24: step 13 landed (05fd5066, 0bc17393, 9ff1b50b): `VirtualListElement.InvalidateRow(int)`;
  Vesper's partner walk −40 %, Brief key −69 %, grid resize steps −95…−98 % (8c0385c's cost gone, its fix
  kept). 39 frames identical; all suites and WSL pass. Guideline notes: a second highlight that moves
  uses `InvalidateRow(old/new)`, not the shape; handing back live plain elements needs every sibling
  keyed, reuse only from the build just before, a `Ref` per element (it follows a patch to the live one),
  and everything shown in the comparison; window-sized builds record what they decided from the size and
  compare that on resize, writing plain sizes onto the live element.
- 2026-10-25: step 14 landed (22813021, 91c157b1, 079ddd18, 855ca5bc): framework placement honours the
  no-activate hint, every real-window UiTest runs guarded (122 pass, 0 hand-backs), foreground tests
  opt-in; plus a run-loop correctness fix (an external WM_CLOSE now ends an idle app; the bug is in
  every app released since 89a6d44 — candidate for a hotfix release if the user wants one). One ~100 ms
  foreground take by WebView2's DevTools window during the step (now gated). All 14 build steps landed.
  Guideline notes: `ForegroundGuard.Begin()` first in any test that opens a window (`ForSamples()` +
  `LaunchSample()` for sample exes); `SWP_NOACTIVATE` on every Win32 call in a test; windows owned by
  another process can take the foreground, so such tests go behind `HULTUI_UITESTS_FOREGROUND`; pixel
  read-back works from windows kept out of the foreground.
- 2026-10-25: full suite passed on b178ec0d (30 projects, 12,401 passed, 0 failed). Phase `release`: shared
  origin switched to fredrikhu/hultui; the user chose to merge `ci/github-hosted-runners` first.
- 2026-10-25: round 4 released: merge e606e224 pushed to fredrikhu/hultui main after the full suite passed
  on the combined tree (CI branch + round 4: 12,401 passed, 0 failed); primary checkout fast-forwarded behind
  the guard; CI run 40147356739 green on hosted runners. Round 5 survey starts. No app releases (not asked);
  candidates for one: the external-WM_CLOSE fix (079ddd18) and Reel's next-file stills (8a554676).
- 2026-10-25: round 5 survey complete: all eight not satisfied. Objections: 9dc38f48+9ff1b50b restore misses
  all-handed-back containers (6), review composer typing 1,367 KB/char (6), 0ce81399 reader keystroke
  O(rows × length²) (5), c65b659d public GPU source freezes in size/move (4). A probe (expert 3, F16 kept
  drag targets) coincided with two `nvlddmkm` 153 GPU errors and a > 1 s stall at 02:35; stopped, not
  repeated (the same event appears once on 2026-10-23 with no probe). 14-step build order, 4 questions.
  **Paused at the user's request** for repository work; survey worktrees removed.
- 2026-10-25: resumed after the repository work (history rewrite; this branch rebased, main merged as
  7ba04275; four stale mentions of the round 4 merge remapped to e606e224). Round 5 answers: list selection
  highlight yes (opt in), popup a11y events yes, Vesper Detail resize fix yes; TextArea chunked text open
  (the user asked how the public `Text` would look). Step 1 starts.
- 2026-10-25: round 5 step 1 landed (f523322b..50d637b3): the round 4 objections fixed — kept children come back
  unmarked into an empty container (Vesper Brief with a reader −23 %, 0 trees), one build per find step (−15…−20 %),
  posting GPU sources draw during moves again, TextArea reader typing −56 % with `TextCaretXs`, minimize/raise
  refuse activation. All Windows suites and WSL pass; guarded UiTests 120 pass, 2 Borderless maximize-width failures
  pre-existing at 0d7777ef (Waiting). Guideline notes: don't let a FindBar's own search call `MarkDirty` too; for every
  caret position on a line call `TextCaretXs` once.
- 2026-10-25: round 5 step 2 landed (acd69855..6f4ba938): readers now hear changes inside open overlays (menus,
  dropdowns, dialogs, palette) as patches or overlay-only rebuilds; menu items have real bounds; AT-SPI expandable.
  Palette typing with UIA −32 %. Proof 49/49, FlaUI 24/24, live AT-SPI 39/39, audit 0 stale, pixels identical; all
  suites, guarded UiTests (2 known Borderless failures) and WSL pass. New bug found: the dialog scrim reads as a
  Button named from the dialog's text (Waiting). Guideline note: with a reader, a keystroke in a dialog or palette
  costs in proportion to the overlay — keep overlay content small. **Paused at the user's request** after this step.
- 2026-10-25: round 5 step 3 stopped early at the user's request: glyphs on first read (b673684e: text/wrap −60 %,
  rich text held −57 %) and line scratch (d307fa3a: BiDi wraps −55 %) landed; text-last-line-view saved as a patch.
  WSL and Junction.Tests at d307fa3a still to run. Guideline notes: glyph arrays now come with the first draw, so a
  scroll into lines laid out ahead pays a few KB per step (a whole session never more); `ShapedRun.Glyphs` must be read
  on the thread that lays the text out. **Paused** (user).
- 2026-10-25: round 5 step 3 finished after the pause: text-last-line-view kept (0fefb5dd: text/wrap −17 %, rich text
  −12 %); WSL 22/22 and the full Windows solution pass for all three step 3 commits; WIP branch deleted. Testing note:
  a bit-compare needs a large mutation to prove coverage (+0.001 on cut-only widths changed 0 of 20,000 layouts, ×1.5
  changed 911); a row whose bytes don't move never ran the change, so a time difference there is noise.

## Log, 2026-10-26 to 2026-10-27

- 2026-10-26: round 5 step 4 landed (2019799d, cddf3591, f577a603): the extent map no longer keeps dropped runs
  alive (−2.3 MB, −36 % heap after a large Cascadia document), and full blob maps keep the last two frames' blobs
  (dense terminal screens rebuild 0 blobs per frame instead of thousands; −23 % on the new row). WSL passes. Guideline
  notes: a long-lived cache keyed by object identity keeps those objects alive — key per-face data by glyph, not run;
  a bounded cache needs a working-set sweep (frame stamps, skip when nothing is old, doubling hysteresis, hard cap),
  not a full clear; tests that draw thousands of new items in one frame look like one giant screen — draw in frames.
- 2026-10-26: round 5 step 5 landed (c3d120ad..7d1cf5ad): text areas, checkboxes, radios, switches and the rich text
  editor keep layout across a no-op rebuild (Meridian URL typing −8…−10 % frame, Junction summary typing −5…−11 %;
  fixes a stale padding after a theme switch), and RowHeights lists stop allocating offsets per rebuild (−9 % Vesper
  find typing). Audit, pixels, all suites and WSL pass. Guideline note: a control that writes its own box in
  `ApplyTheme` must compare and mark layout, or a theme switch keeps the old box; then both patch flags take the
  layout pass out of every rebuild.
- 2026-10-26: round 5 step 6 landed: the apps raise the GC's large-object threshold to 512 KB (73117ba0; typing in an
  89k-character document: gen-2 GCs 103 → 2, pause −48 %, frame p99 −25 %); the gen-0 cap declined at 6–12 MB
  (e1ae91de: Junction's highlight worker made it cost memory and pauses). Guideline notes: set GC knobs through
  `RuntimeHostConfigurationOption` `System.GC.*`, not ILC runtimeopts, and verify in the exe; measure memory settings
  on heavy real data; frame p99 over ~100 inputs is one frame — use 300+ inputs, per-key work percentiles, total pause.
- 2026-10-26: round 5 step 7 landed: 8-bit video frames keep their target with a lazy acquire barrier (06f55d84:
  −96 % bytes per frame, mpv draw flat, validation clean), 8-bit drags keep their targets (c17a5401: −76 % per step),
  and Meridian's first-use stall traced to NVIDIA's GL driver walking every thread inside a glyph-atlas upload after
  the process gains threads (fb04831d, Waiting: gl-driver-thread-walk; Vulkan has no such stall; a fix would be an
  NVIDIA profile with Threaded optimization off — a user decision — or no thread creation on GL interaction paths).
  No new `nvlddmkm` events; no F16 kept-target drag run. Guideline notes: GL on NVIDIA can stall 50–160 ms on the
  first GL-heavy frame after a process gains threads; time a barrier's placement with an eager control and 3+ batches;
  set clips on kept canvases in device pixels.
- 2026-10-26: round 5 step 8 landed (658543c4..709e3fac): Junction review typing −85 % per character, Meridian History
  −69…−81 %, Vesper Insert −36 %, Junction's commit file list virtualized (−93 % per key, −27…−31 % time), History
  bars kept (−42 %), Vesper Detail resize updates the path trail. Guideline notes: a rich text editor raises
  DocumentChanged and SelectionChanged per keystroke — route both through one signal write; a TextSearch/FindBar made
  with MarkDirty already rebuilds, so don't MarkDirty again in the box's handler; a MarkDirty after a callee that builds
  is a second build; a per-row IndexOf in a one-argument RenderWith makes each key O(n × rows) — use item rows +
  SelectedIndex; a list that can reach hundreds of rows is a VirtualList of item rows (RowHeights from font line
  heights; scroll into view from summed heights). Trap: Python text-mode writes on Windows turn LF into CRLF — use
  `newline=''`.
- 2026-10-26: round 5 step 9 landed: `VirtualListElement.SelectionHighlight` (821fb625; selection walk −35 %) adopted in
  Junction Tags (a2ee5163: −54 % per key); History and Vesper can't adopt without pixel changes (803f4750; round 5
  question 5 asks about History). Guideline notes: a selection shown only as a row background uses
  `.SelectionHighlight(...)` on item rows; keep selection-only affordances and selection-dependent hover tints out of
  rows. Test trap: `HeadlessWindow.CapturePixels()` renders a fresh frame, so a pixel test can't catch a missing paint
  mark — assert `session.PumpFrame()` returns true after the change (HEADLESS.md should say so).
- 2026-10-26: round 5 step 10 landed (79e46ca2, fa73cd91): handlers live in one small array per element with no
  closure each (−12…−20 % per key in Vesper, Meridian, Junction; a handled element retains 35–53 % less; dispatch flat
  or faster). P4's inline-array half built with new evidence; the bitmask stays declined. Guideline notes: handler
  storage costs 0–72 B per element per build now — what remains is the app's own delegate (a capturing lambda costs a
  closure plus a 64 B delegate every build; a non-capturing one nothing); compare AOT micro/row changes against a
  build that leaves the measured code alone (AOT placement moved −1…+6 %).
- 2026-10-26: round 5 step 11 landed (70ca3e42): Meridian's title bar, rail, tree and response pane are kept parts;
  URL typing 237 → 72 KB/key (−70 %), and 938 → 72 at 200 requests (the tree's O(requests) per key is gone);
  48 scenes identical. Guideline notes (now in REACTIVITY.md): a view-only path can flip something a part shows —
  compare before/after and go full only on a flip; a part's own controls can rebuild that part alone through its
  own signal (post-build helpers then run after its builds too); guard a part's build against stale state, since
  outside a handler it can rebuild before the app's rebuild removes it; only parts that never shrank need
  `FlexShrink(0)`. WSL: `NarrowEditorLayoutTests.Tab_titles_and_sub_tabs_stay_on_one_line…` fails on Fedora on
  the baseline 20b185f6 too (not this change) — check it in the full-suite step and on CI's Ubuntu run.
- 2026-10-26: round 5 step 12 landed (665a340e): Vesper's chrome and per-pane header/trail/footer are kept parts,
  placed from the app's build with `Part.Place()`; Detail key 210 → 34 KB (−84 %), Brief −81 %, partner walk −80 %,
  AOT time −7…−21 %; 93 scenes identical. Guideline notes (in REACTIVITY.md): place parts from the parent's build;
  in the view-only path compare only the few inputs such a change can move; split a part by what changes
  together; set what a build shows before asking for the build. Leads to Waiting: marks in row shape, transfer
  progress rebuilds, Vesper own-selection re-examine.
- 2026-10-26: round 5 step 13 landed (a1b13b12..89e20787, seven commits): a layout-only a11y refresh updates the
  applied tree in place; with a reader, scrolling and moving cost ~0 KB (wheel UIA −99 %, item-row walk −78 %,
  Reel 1 tree/s → 0, AT-SPI reader walk 400 → 9 KB/step); 0 mismatches over 960 audited refreshes in seven suites.
  An in-place walk costs 88 % of a build plus diff in time: the win is allocation and bridge work, and a walk that
  keeps failing must stop being tried (e2ba40a0). Guideline note: a refresh that only moves or scrolls things costs
  about 0 KB with a reader; changing a list's item count or structure during layout still rebuilds the whole tree.
- 2026-10-26: round 5 step 14 landed (06df6ea6..45bd0c15): lists over 2,000 items now tell selection moves on both
  bridges (0 → 80 events per 40 moves, matching the small-list path) and AT-SPI serves their items (ChildCount 0 →
  3,000); 0 trees per move. The survey's "7 two-node trees per 40 moves" were coalesced layout refreshes, already
  in place since step 13. The .NET runtime updated mid-step (10.0.13 → 10.0.14): AOT publish then needed
  `--disable-build-servers`. Guideline note: a served item's id packs its list's owner slot — a test must read an
  item's path before unmounting its list. All 14 round 5 build steps landed. User (2026-10-26): after this round's
  release, stop the loop for a reboot, then measure the total improvement of all rounds before round 6.
- 2026-10-26: main (797293ba: async-load retry + held-sheet test fixes from other sessions) merged into the branch
  as 04023efd. Round 5 full suite on it: Windows `dotnet test HultUI.slnx -c Release` 31 projects, 0 failures
  (UiTests skipped by their gate); WSL Fedora slnf 22 projects, 0 failures. Phase → release.
- 2026-10-26: round 5 merged into main as 7d7b450b (detached origin/main merge, tree identical to the tested
  branch, gate held), pushed 797293ba..7d7b450b, primary fast-forwarded behind the guard. CI run 40406538950 red on
  Windows only, two test faults from this round, no product bug: (1) step 13's scroll-view torn-read test never
  wrote a starting set, so a reader that ran before the first write (2-core runner) counted the built tree's values
  as torn (293,354; a 100 ms sleep reproduced 1,314,523 locally; with the start written it passes even with the
  sleep) → d6c26366; (2) step 6's `AppRuntimeSettingsTests` in Meridian.Tests read the CLI's
  `meridian.runtimeconfig.json`, which `ReferenceOutputAssembly="false"` still copies and which is the GUI's file
  on Windows → `Private="false"` on the CLI reference, 80d7c145. Pushed 7d7b450b..80d7c145; CI run 40409675144 green
  (test, test-linux, docs). Guideline notes: a thread test starts from a state its reader accepts; a referenced
  exe's runtimeconfig/deps/apphost are copied unless `Private="false"`. Loop stopped for the user's reboot.
- 2026-10-27: total-improvement comparison after the user's reboot, baseline d7b346c5 vs after (code of 80d7c145),
  idle-gated, pinned, alternated, JIT + AOT (captures 01135543; report `17-reports/total-r1-r5.md`). Perf suite, 83
  shared rows: 0 slower, summed time −25.5 % JIT / −28.7 % AOT, allocation −63…−64 %. Apps: bytes per key −51…−99 % on
  23 walks (−90 % summed), CPU per key −26 % geomean AOT, real-window work per key −24…−64 %, idle 75 → 0 wakes/s,
  memory after a walk −10…−22 %, Meridian 89k-body typing gen-2 127 → 1; start-up unchanged. 56 real-window launches:
  no foreground events, no stalls, no new nvlddmkm events. Baseline worktree removed. Loop still paused for the user.
- 2026-10-27: token economy (user approved items 1–5): the ledger split into this file (56 KB, was 192 KB) and
  `17-performance-team-ledger-archive.md` (rounds 1–4 Landed rows, round 5's build order, rounds 1–4 questions,
  log to 2026-10-25; 218 Landed rows and 83 log entries checked before and after); the brief gained "Keeping token
  use down" (excerpt briefs, quiet commands, 3600 s fallback wake-ups, read once per session) and release step 5
  (each round starts in a fresh context). Round → 6, Phase → survey; round 6 starts in a cleared context.

## Log, 2026-10-27 to 2026-11-02

- 2026-10-27: round 6 survey started in a fresh context; round 5's answered questions 1–4 moved to the archive. The
  eight experts run in their own worktrees, reviewing e606e224..80d7c145.
- 2026-10-27: round 6 survey done (reports a948af20..e0e93278, `17-reports/r6-*`). All eight unsatisfied, no review
  objections; round 5 helped every app walk (−59 % summed over 33). Fifteen build steps ranked; four questions for the
  user. Found two bugs: maximized custom frames inset at the system DPI (step 4), Meridian History never scrolls to its
  selection (step 7). Survey agents: 300–400k tokens each. Phase → build.
- 2026-10-27: the user answered round 6 questions 1–4: all yes (scrim stops being a Button; off-screen palette rows
  leave the tree; StickyRows, a TextArea highlight layer and a public `Part` approved; History pixels may change).
- 2026-10-27: round 6 step 1 landed (975840ff, e17b8db0): measures take ranges, not substrings, and ellipsis makes no
  closure (−13…−38 % on 17 text rows, bit-identical over 48,000 layouts); rich text inserts in one pass (600-span typing
  −36 %). Guideline notes: a lambda capturing parameters costs its closure on every call, used or not — split test and
  action; measure a range, never a substring; build `ImmutableArray`s at exact size with a counting pass and
  `MoveToImmutable` (a doubling builder cost 6.4× the spans); editor rewrites must keep object identity where undo
  compares by reference.
- 2026-10-27: round 6 step 2 landed (856192a6): a run of words finds its text blob by its text, so scrolls and resizes stop
  composing glyph arrays to look up blobs they already have (scroll/jump −71 %, wheels −41…−57 %, text/wrap −25 % on
  top of step 1; pixels and goldens identical). Guideline notes: a cache keyed by something built lazily must not build
  it to look up — key by what it follows from; readers that copy a lazy run's glyphs use `ComposeGlyphsInto`, counters
  `GlyphCount`. Flake seen: Junction `DiffFindTests.EnterWalksTheMatchesAndWraps` (one extra build count) fails 2 of 5
  runs on the base sources too — check it in the full-suite step.
- 2026-10-27: round 6 step 3 landed (bf148c8c): a dialog's backdrop is no Button, so a text change inside a dialog patches
  instead of building the whole tree (260–284 KB → ~1 KB per change, trees 40 → 0; palette Name events 2 → 1). Asked the
  user question 5 (app modal cards without a role). Guideline notes: give a modal card `.AccessibleRole(Dialog)` and a
  name and put it directly in its clickable backdrop; a Button or Tab with no name of its own around other content
  blocks name patches beneath it — name it or keep it small.
- 2026-10-27: the user answered question 5 yes: the apps' modal cards get the Dialog role and a name (steps 5, 7, 10);
  a dialog with nothing focusable focuses the dialog (framework half with step 5).
- 2026-10-27: round 6 step 4 landed (6620ae34, e229d93e): maximized custom frames inset at the window's DPI (unit-tested
  against `AdjustWindowRectExForDpi`; the 4K monitor wasn't attached, so the two-monitor checks are still open), and on
  NVIDIA GL the one-time driver thread walk is set off right after the first frame (Meridian first send 62 → 4–6 ms).
  Junction's first repository frame came ~20 ms later, so the orchestrator sent follow-up 4c: defer the trigger until
  start-up settles. Guideline notes: on NVIDIA GL a slow frame ~45 ms after the first is the driver's once-per-process
  thread walk; when timing a "first action", check whether the process already walked; custom chrome reads frame
  metrics at the window's DPI (`GetSystemMetricsForDpi`).
- 2026-10-27: step 4c landed (f3bd9842): the walk's trigger waits 200 ms and then for the window to rest, so Junction's
  first repository frame is back at +94–96 ms and Meridian's first send stays at 2.4–2.8 ms; no frame waits for the
  walk; idle stays at 0 wakes. Guideline note: one-time work set off on purpose goes at the first rest after start-up,
  not right after the first frame — start-up threads of the app's own may still be loading.
- 2026-10-27: round 6 step 5 landed (47a710f0..ab58e238, six commits): Vesper's transfer tick −86 %, find Enter −79 %, find
  results −22 % (−46 % with UIA), free space no longer queried per key, overlay cards are dialogs, and a dialog with
  nothing to focus takes the focus. Found: find-result items are read as the `Hit` record's `ToString()`
  ("Hit { FullPath = … }") — the orchestrator folds a real item label (the path) into step 6 as a reader bug fix.
  Guideline notes: a worker's progress tick is view-only — put what it moves in the part's compare key, throttle on
  `Application.Time`; keep a find's current match out of the rows' shape and `InvalidateRow` the old and new rows; a
  one-argument `RenderWith` with `IndexOf` per row is O(items × rows) — use item rows with `SelectedIndex`; cache OS
  queries per listing generation, not per build. Step agent: 574k tokens (six items is about the most for one agent).
- 2026-10-27: round 6 step 6 landed (159c20aa..c937dadb): marks live in the row item (Insert −79 %, Space −84 %), the
  zebra tint reads the row's index, Detail lists draw the cursor (−34 %; fixes the context-menu key's box in a
  scrolled list), Thumbnails keep unchanged tiles (−51 % Down), find results read as their rows show them. Guideline
  notes: put state only some rows show in the item, including the row's index — never look the index up in the
  template (O(rows²)); keep item structs small; let the list draw a background-or-ring selection and switch to
  row-drawn (in the rows' shape) while anything else paints that row; position against a row with `ScreenBorderBox`,
  not `Layout.AbsoluteBorderBox`; for card rows, key rows by place and hand a card back only into its own place.
  User asked to pause at 90 % weekly usage; 80 % now.
- 2026-10-27: round 6 step 7a landed (0fcca390..8a2fed97): Meridian body typing at 89k characters −87…−88 % (gen-0 GCs
  26 → 3 per 240 keys; URL and assertion typing with that body −94…−95 %), History scrolls to its selection (a bug),
  popovers open view-only and a pick builds once (−41…−66 %), the environment prompt is a dialog. Question 6 for the
  user (popover menus read as buttons). Guideline notes: a model that re-derives everything per edit is O(document)
  per key — keep big content as one string and splice; don't copy text to count things — compare serialized state in
  place; a popover opening is view-only; when the app, not the list, owns the keys, the app scrolls the list; check
  the selection is on screen before trusting walk numbers. Usage 82 %.
- 2026-10-27: the user answered question 6 yes (popover menus become menus, with step 10) and added step 7c (a 300×10
  rich text table that rendered slower scrolled down).
- 2026-10-27: round 6 step 7b landed (921c4676..d1456ad6): `TextAreaElement.Highlights`; Meridian and Junction find hand
  the body only their matches (2,000-line find typing −91 %, 19,000-line −95 % and 11.6 → 3.0 ms, Junction 6,000-line
  −98 %; gen-2 collections gone). Pixel fix on the way: transparent spans no longer recolour text, so match text keeps
  its token colour. Guideline notes: don't merge transient tints into a document's span list — use `Highlights` and
  keep the spans the same list; memoize the highlight list by query, options, current match and document; compute
  line starts once per document; span arrays copied per key reach the LOH and cost gen-2 GCs. Usage 85 %.
- 2026-10-27: step 7c landed (147cba34, bafb74e5): the user's slow-at-the-bottom rich text table no longer reproduces
  (flat top to bottom); the grid lines were the one thing drawn whole (313 → 38 rectangles a frame); top/bottom twin
  rows pin it. Guideline note: cull every kind of drawn item by the visible stretch, decorations too (grid lines,
  separators, markers); pin with a top/bottom twin and a render-log count. Usage still 85 % (a lean step: 214k tokens).
- 2026-10-27: the user added step 7d (after step 8): their 2026-10-06 test fell 600 → 60 FPS top to bottom in a real
  window with continuous redraw, which 7c's headless rows can't see; a real-window probe with a positive control at
  d098aced settles it.
- 2026-10-28: step 8 (runtime-element-layout-state) measured and declined (f556f089): −12…−16 % bytes a key in
  Junction/Meridian, but the box read off the element cost the 5,000-row wheel +8…+14 % and AOT resize +3…+5 %; source
  back to 9a2dc77e. Guideline notes: a field the layout pass, paint cull or hit test reads for every element stays in
  the element; per-row views belong in `VirtualList`; check an AOT time change against an A/A build. Usage 87 %
  (306k tokens, 3.2 h, most of it idle-gated timing).
- 2026-10-28: step 7d landed as a sample (82063a3b): a real-window probe of the user's 300×10 table is flat top to
  bottom at d098aced and at the tip (~3,000 FPS), so their 600 → 60 curve did not reproduce; a small mid-depth hump at
  the tip (+0.06 ms vs d098aced) went to Waiting. Usage 88 % (180k tokens): loop paused before step 9 under the user's
  90 % rule.
- 2026-10-30: the user ran the sample on both computers: no slowdown on either, so step 7d is closed (which commit
  removed it stays unknown; the probe was already flat at d098aced). Loop resumed at 88 % with step 9. The user then
  lifted the 90 % rule until the week's reset and said to use up the one-off $10 credit.
- 2026-10-31: round 6 step 9 landed (9a9ed365, da3812eb): the command palette's rows on screen are the only elements
  (Junction typing −93 %, Meridian −84 %, suite −68…−69 %, min −9…−14 %; 0 window trees). Found two bugs, now step 9b
  (composite lists aren't told on their own; an open overlay misses a window resize) and question 7 for the user (rows
  told selected). Guideline notes: a virtual list realizes rows in render, after the a11y phase, and the flags end with
  the frame, so what a reader must see needs realizing before that phase; a list's `Padding` moves its scrollbar and
  clip, so put vertical padding in the first and last rows and side padding in a box per row; don't use `SelectedIndex`
  on a composite list (it builds the whole tree), carry the selection in the item; key rows by id + index, since
  position-only keys change a mounted row's name, which builds the whole tree. Usage 90 % (439k tokens).
- 2026-10-31: the user answered question 7: keep the palette rows' selected state.
- 2026-10-31: step 9b landed (2a8829bd, 74ec8afa, 7e7c67cc): a composite list's rows reach a reader without anything else
  building a tree (Junction Commit, Files, Aperture Library now match a fresh tree at rest; bridge off equal), and an
  open overlay is laid out on the frame of a window resize. `input/wheel over a list that cannot scroll` read 8.5–8.6 µs
  AOT after unrelated commits, so step 9's shift was code placement; closed. Guideline notes: app authors have nothing
  to do for composite lists; an overlay never needs `Window.Resized`; `ScrollViewElement.RealizeForAccessibility` is the
  seam for any element that makes its accessible content while drawing; ask for it only where the walk already knows it
  has a scroll view (asking at every element cost `a11y/wheel 1,000 rows, UIA` +5 %). Usage 93 % (546k tokens). Step 10
  split into 10a and 10b.
- 2026-10-31: step 10a landed (7d1da512..319ad084): a composer character builds the composer alone (−82…−99 %, O(files)
  gone), typing a review comment builds nothing (150 → 2 KB, trees 1 → 0), the Branches list draws its selection (−50 %),
  a diff find step remakes 3 rows, not 36 (−77 %). Question 8 for the user. The `EnterWalks…` flake was the repository
  watcher's reload; settled, 10 of 10 pass. Guideline notes: a form is a part with its own signal, placed by the view's
  build, and its compare is tested on the frame the list counts it; before a list takes the highlight, check what else
  moves with the selection (a highlight can change colour); ask whether a key needs a build at all, since an editor
  holds its own state. Usage 96 % (565k tokens).
- 2026-11-01: step 10b landed (e4f295cb..1d3884dc): History's list draws its caret, hover tint and affordance (−59 %, rows
  a key 2.07 → 0.07), Junction's 12 modal cards are dialogs (UIA −27 %, trees 1.33 → 0.05), popover menus are menus, and
  Esc closes the issue list. The plan's usage ran out on 2026-10-31 at ~08:40 with the step's work committed; the agent
  was stopped before its report, so the orchestrator took the numbers from the commit bodies, finished the one
  uncommitted test and re-ran the test projects. Guideline notes: move what needs a row told its selection out of the
  row (`HoverHighlight`, `SelectionOverlay`); give a modal card the Dialog role and a name; a popover of rows gets
  `AccessibilityRole.Menu` with MenuItem rows. Time a key behind a git process in the UI thread's cycles, not wall
  time (a plain History key waits ~90 ms on the prefetch).
- 2026-11-01: the user answered question 8: fix it (step 11b, after step 11).
- 2026-11-01: the user answered question 9: keep it.
- 2026-11-01: step 11 landed (0b132d27..cd34297c): `VirtualList.StickyRows`, and Junction's Changes list on it (Down at 300
  files −90 %, median −25…−29 %; Stage −72 %; 3,160 → 571 elements), selection moves leave the chrome alone. Wheel over
  the list pays for rows made as they scroll in (0.1 → 35 KB, time +1…+5 %), as every virtual list does. Question 9 for
  the user. Guideline notes: a long sectioned list uses tagged rows, `RowHeights` and `StickyRows`; give a sticky row its
  own fill, since the list draws highlights on that fill; a row that holds a focusable control and shows a changing count
  needs a `Key`, or a new count drops the focus; button rows count border as well as padding, so test each row kind's
  height against what it lays out to; compare a virtualized walk by medians, since a min depends on the row it lands on.
  Weekly usage 9 % (607k tokens, 4.1 h, 65 % of a 5-hour window).
- 2026-11-01: step 11b landed (9d8de713..891d2322): the list row holding the focus is read through its elements, so a
  reader reaches the comment being typed, with 0 trees a key and bridge-off walks unchanged; a keystroke in text made on
  request builds no tree (typing in rich text beside 300 rows −90 %). Changes' wheel trees are normal (20 per 120 at a
  notch a frame). Guideline notes: a control in an item row needs no app code, and `RowsAreComposite` is for rows that are
  controls; a row read without focus needs a label saying what it holds; a card with a click handler sets a role, or it
  reads as a button; compare wheel tree counts at the same clock pace. Left open: a draft can't be read with focus
  elsewhere (needs API); `VirtualItemIndexAt` on a served list of mixed heights assumes one height; a list over 2,000
  builds a full-length tree as a row opens and again as it closes. Weekly usage 13 % (582k tokens).
- 2026-11-02: step 12 landed (bc60861d, 828b5a0a, 2e2c814f): a diff tokenizes only what it can show (History −83 %,
  Commit files −83 %, workers −93 %, GC pause −80 %; spans byte-identical over 934,306 spans) and makes its rows as
  they're asked for (Commit file key −61…−83 %). The agent rewrote its commits along the way, so c01cda36 and 3b8c8ebd
  are gone. Guideline notes: cancelled doesn't mean invalid, keep a result that finished; a prefetch yields to what the
  screen waits for, and rests only when nothing says the reader stayed, so a single key stays immediate; row models hold
  no colours, read them at draw time, so a landing touches only visible rows; a lazy `Items` list must be safe off the UI
  thread (over 2,000 items, labels are read on reader threads); a headless clock runs with frames, so a worker's budget
  needs a standing clock there; walk measures need cold reps, a cache hides the first pass; Windows thread and process
  times alias paced bursts, use `QueryProcessCycleTime`. Question 10 for the user. Weekly usage 24 % (641k tokens, but
  11.3 h: three timing chains of 6–7 minute walks).
- 2026-11-02: step 13 landed (c16219a9..fdb96b29): Aperture's resize builds only when a build reads something new (−97 %),
  kept cards and parts take grid keys −57…−58 %, and `Part` is public in Core with Vesper, Meridian and Junction on it.
  Guideline notes (in REACTIVITY.md): put size reads behind one noting method and compare with the last build, and have
  that check do what a build did besides (the cursor reveal); a build a loader asks for is a full one, or a rail badge
  goes stale; a kept element keeps the keyboard; a ref read in `OnAfterBuild` lags a list's rows. Trap: `link.exe` fails
  past MAX_PATH publishing the suite from the scratchpad (native-path properties in `r6b13\pub-suite.ps1`; likely step
  12's publish failure too). Weekly usage 28 % (620k tokens, 2.9 h).
- 2026-11-02: step 14 landed (1ec00667, 97df2191): a text line makes its runs when first read (text/wrap −70 %, multi-font
  ellipsis −69 %, richtext/open −20 %, a 5,000-block document holds −23 %; layouts bit-identical). Kept although sessions
  that draw every line pay up to +2.6 % time (a drawn line itemizes and looks words up twice), as b673684e's lazy glyphs
  were: the suite reads 0 slower on AOT, and sessions that leave lines undrawn use a quarter to a half fewer bytes.
  Guideline notes: anything that reads `TextLine.Runs` makes them, so test visibility first and weigh caches as if the
  runs were made; a hot string helper turned into span overloads that pass a 60 B style by value cost 6–7 % on AOT with
  JIT flat, so keep the hot string path, add a span method beside it, and check AOT on the rows it serves. Leads: the
  extra measure pass for drawn lines could get cheaper (truncated labels from the prefix-width table, a styled piece's
  font lookup cached); a font registered between a layout and its first draw would make that line's runs in the new
  face (apps register fonts at start-up). Weekly usage ~30 % (589k tokens, 2.7 h).
- 2026-11-02: step 15 landed (e7ba92ff..944d3566): the AT-SPI bridge keeps its objects by element (dialog tick 494 →
  1.1 KB, palette −86 %, filter −75 %, large-tree mins −5…−12 %; signals byte-identical). The agent first handed back
  without timing or the staleness audit, leaving an audit run splicing Window.cs in the worktree; it was sent back,
  waited for the run to restore the tree, confirmed it equal to c02447bd, and finished both. One row slower: the
  kept-tab switch +2.5–2.8 % on AOT, kept on balance against the large-tree wins (Waiting). Guideline notes: keep a
  bridge's objects by element and refresh them with a walk that allocates nothing; note what the signals need before
  mutating the objects; replace arrays a reader may hold, never write them in place; prove a bridge change with recorded
  signal streams, masking test noise; a long-lived concurrent map costs a little on mass add and remove. All 15 build
  steps done; the full test suite next. Weekly usage 36 % (553k tokens).
- 2026-11-02: round 6 full suite on f0697757: Windows `dotnet test HultUI.slnx -c Release` 30 projects (every test
  project in the solution), 0 failures (UiTests skipped by their gate), 8 min; WSL Fedora (`scripts/wsl-test.sh`, CI's
  CrossPlatform filter) 22 projects, 0 failures. Neither known flake failed. Warnings only: CS1573 (a `<param>` missing)
  at AccessibilityTreeBuilder.Refresh.cs:130-131. main has not moved since 80d7c145. Phase → release.
- 2026-11-02: round 6 merged into main as ba09f5ea (detached origin/main merge in this worktree, tree identical to the
  tested branch, primary fast-forwarded behind the guard). CI run 41429148272 red, two faults from this round, no product
  bug: (1) docs: docfx with `--warningsAsErrors` rejected `<see cref="ScrollRangeIntoView"/>` in step 11's `StickyRowFor`
  (the method is `ScrollViewElement`'s) → ad99fe46; (2) Windows test: Vesper `PartTests.EveryValueAPartShows_ReachesIt`
  waited only until a folder was queued for measuring; the worker set the total and Done after the last pumped frame on
  the 2-core runner, so the full build read 6.2 K while the footer part showed ≥ 6.2 K → 05b927a8 waits for Done.
  Merged as ca3a177c; CI run 41432647572 green (test, test-linux, docs). Guideline notes: a test that waits for a worker
  waits for its done state, not its start; run `dotnet docfx docfx.json --warningsAsErrors` before a release when public
  doc comments changed. Round → 7, Phase → survey; the loop stops, and round 7 starts in a fresh context.

## Log, 2026-11-02 to 2026-11-03

- 2026-11-02: round 7 survey started in a fresh context. Moved to the archive (counts checked before and after, no
  line lost): round 5's 34 Landed rows, round 6's build order with the survey's closed-from-Waiting note, round 6's
  answered questions 1–9 and round 5's question 5, and the 15 log entries of 2026-10-26 to 2026-10-27. The eight
  experts run in their own worktrees, reviewing e0e93278..ca3a177c (109 commits).
- 2026-11-02: round 7 survey done (reports 97575ddd..da23f29a, `17-reports/r7-*`). GL and Vulkan satisfied (steady
  frames 0 B, idle 0 wakes, 39 guarded windows); the other seven not. One review objection: c02447bd's maps take up
  to 2,047 locks per `Count` (step 1). Round 6 helped every app walk (33 walks −65 %, 47 walks −80 %). The two
  unexplained leads are traced: Vesper's 5–6 KB key rest is the shortcut enumerator (found by experts 4, 6 and 8),
  the table's mid-depth hump is Skia's GPU blob cache keyed by fractional y (expert 2). 13 build steps; four
  questions for the user (long-line colour cap, context menus as menus, a Core kept-elements helper, list-drawn
  selection pixels in Meridian History and Junction Changes). Phase → build.
- 2026-11-02: round 7 step 1 landed (1368049e, 5651839d, 063e24bf; captures 0947205a): the bridges' maps keep one
  lock (kept-tab switch −4.0 % AOT, −6.4 % JIT: round 6's regression won back), shortcut matching and the formatting
  bar allocate nothing (Vesper keys −11…−20 %), and a closed menu gives back its owner slot (leak closed). Guideline
  notes: a `ConcurrentDictionary` one thread writes, whose `Count`/`Keys`/`Values` runs per frame or apply, gets
  `concurrencyLevel: 1`; on per-key paths never `foreach` over an `IReadOnlyList` nor pass a struct collection to an
  interface parameter; overlay content never mounts or unmounts, so what an unmount releases needs an explicit release
  when the overlay closes; AOT TableView 10k sort moves ±6 % with code placement, JIT is the check.
- 2026-11-02: the user answered round 7 questions 1–4: all yes (long lines coloured on their first ~2,000
  characters; context menus and menu-bar menus read as menus, the live reader check theirs; a public kept-elements
  helper in Core, Aperture Home first; list-drawn selection in Meridian History and Junction Changes).
- 2026-11-02: round 7 step 2 landed (2512117d, 159cce89, 82d872c0; captures 10ab67c9): find typing −51…−54 % in every
  app's find, a replaced TextArea text −68 % (Meridian resend −36 %), truncated labels −24…−38 %, retained −2 %; bit
  equality on all three corpora. Process: the step's agent ran `git commit --amend` after the orchestrator had
  committed 3fc577ab, amending the ledger commit; it rebuilt the history (same tree, now b5e91e6b; unpushed commits
  only). From now on briefs say never amend, and the orchestrator doesn't commit while a build agent runs. Guideline
  notes: a per-call result comes from a kept scratch list taken while it is filled (nested calls get their own) and
  keeps an exact array, never the kept list; an index rebuilt every rerun but read only for rows on screen is built on
  first ask; a list dropped above a size and regrown on every big update gets `EnsureCapacity` with a lower bound. Left
  open: `PipelineTextParagraph` copies the layout's lines into its own array (could share the exact array when it adds
  no empty line).
- 2026-11-03: round 7 step 3 landed (8cb108ae; captures 36b2afa4): text blobs draw with their baseline on a whole device
  pixel, so Skia's GPU blob cache no longer grows with the distance scrolled. The 300×10 table after a long walk renders
  flat at 0.14–0.17 ms at every depth on GL and Vulkan (was 0.15 → 0.29 ms), frame −23…−24 % at 75 %; pixels
  identical on GPU and raster. Closes round 6's richtext-table-mid-depth-hump. Guideline notes: text drawn from a shared
  blob should land on a whole device pixel (only glyphs on the baseline, under the atlas limit, on a scale-and-translate
  matrix); pack flags into spare bits of a dictionary value struct, one extra field shows as allocation; use in-process
  readback for many GPU states — `HULTUI_VULKAN_CAPTURE` on an F16 swapchain stalls a frame over 1 s. Left open: no
  1.25× GPU capture (no 125 % monitor; raster covers it); Skia's real cache entry counts aren't reachable from SkiaSharp.
- 2026-11-03: round 7 step 4 landed (6ecf0b43..74be529f; captures 4d951128): item rows a patch moves follow their item
  instead of being made again (suite filter 19 → 3 rows, insert 20 → 1; Vesper type-to-find −55 % a key, median
  −19 %), focus survives a move. Adopted in Vesper; Junction's Files, Commit and Tags get it for free. Left for later:
  Meridian History and the palette build automation ids from the index (`hist-row-N`, documented `palette-row-N`), and
  Junction Changes needs memoized TreeNodes first. Guideline notes: keep the index out of an item and carry only what
  the row shows of its place — an automation id made from the index counts as shown; after a reverse-edit run rebuild
  every test project whose bin holds the mutated assembly (a stale bin showed a false failure); test-based probes run
  in the worktree (scratch trees pass MAX_PATH); `C:\Users\fredr\AppData\Local\Temp` is itself a git repository, so no
  `git apply` inside the scratchpad.
- 2026-11-03: round 7 step 5 landed (5a295dbf..d0a9bb3a; captures be5873cc): VirtualList rows lay their margins out
  inside their place, so the palette drops a box per row; the palette's list draws the choice and tells the chosen
  composite row to a reader; Down moves the choice through the list's ref. Palette Down −82 % (suite), −88 %
  (Junction), −96 % (Meridian); filter and typing −12…−19 %; pixels and reader identical. Guideline notes: give a
  VirtualList row an inset with margins, not a box around it; a list can draw the selection on composite rows — rows
  `AccessibleSelected(false)`, the list tells the selected one; when only the list shows the selection, move it
  through the list's ref instead of rebuilding the owner. Left open: `SelectionOverlay` is placed over the whole place,
  not inside a row's margins (no app uses both).
- 2026-11-03: round 7 step 6 landed (b0fb930f, 10333430; captures 118d1aaf), in another form than planned: a find
  step that moves only the current match builds nothing — new additive public `FindBar.Moved`, the count written into
  the live label, the two rows invalidated (Enter −64…−79 % in Junction, Meridian and Vesper; suite row −95 %). The
  bar as its own `Part` was measured and declined (48.8 / 28.6 / 38.4 KB an Enter). Guideline note: when a key only
  moves a highlight, don't build — write the changed label on the live element and tell the list the two rows that
  changed (REACTIVITY.md's "value that changes ten times a second"); a control in a `Part` still rebuilds every
  element in it (~16 KB for the find bar). Left open: a typed character still builds the whole view (Junction diff
  406 KB a key, mostly rows making new highlights); the terminal and Fluent samples use `Build()` without `Moved`.
- 2026-11-03: round 7 step 7 landed (d7e55bfb..6c32a04a; captures f9a695a3): a layout refresh or a Children-dirty
  frame updates the accessibility tree in place when children come, go or move — 0 whole trees on Junction Changes
  keys and wheels and Aperture's grid (were 1–1.55 a key), filter −96 %, Changes wheel with UIA −50 %, Down −25 %; a
  reader gets the same diff (audit 0 STALE, 0 walk mismatches over 3,356 structural walks; event streams identical).
  Guideline note: a reader no longer costs a whole tree when rows are remade or scroll in; what still builds one is a
  property change no patch takes (a kept composite row's `AccessibleSelected`, a composite list's own `SelectedIndex`);
  tests comparing against a full build use `Window.AccessibilityBuildsEveryRefresh`. Left open (Waiting
  a11y-composite-selection-in-place): composite-list selection still builds a tree (suite composite walk 1.0 a key);
  the walk allocates 6.9–8.2 KB even on Junction's unchanged tree (likely row names from text content); 11 Headless
  tests fail under the audit splice (7 before), all pass without it.
- 2026-11-03: round 7 step 8a landed (1e914972..89697b3a, test fixes c459c89a and 136341dd; captures 65d31094): Junction
  History's held walk −98 % on all threads with 0 git processes and 0 GCs per 100 keys; Create MR typing −97…−99 %;
  issue-list keys −81 %; composer typing −86…−88 %; a renamed file's deleted lines get their colours. Guideline notes:
  a prefetch for a view not on screen waits for the selection to rest, acting on the last move's time; wire an
  editor's `SelectionChanged` through `IsStale`; when typing builds a part, record what the part shows of the text and
  compare against that; a walk host that sleeps the UI thread between keys can't measure timer-based work — pump frames
  through the gap. Usage 72 % weekly after 8a: the remaining steps go smallest-first so the round can release before
  the 90 % pause — 9, 10, 12, 13, then 8b and 11 if usage allows (else they queue for round 8).
- 2026-11-03: round 7 step 9 landed (2c889d1b; captures 22252208): a Vesper Brief mark, Space or range mark makes
  only the cells it changes (−92…−93 % a key, time −8 % AOT). Guideline notes: state only some cells show (a mark, a
  cut) goes in each cell's record, not the shared shape — a set in the shape makes every cell again when one member
  changes; a driver must never send Ctrl+X/C to Vesper (it writes the system clipboard). A small brief cost ~1 % of
  weekly usage (73 % after it).
- 2026-11-03: round 7 step 10 landed (5fdd2c03..79986646; captures 5d9f603e): Meridian's assertion field keeps the
  keyboard after a send (bug fixed), a submitted prompt builds once (−38 %), URL typing on Headers/Body/Auth builds
  nothing (−93…−94 %), History's list draws the selection (−25 %, rows 2 → 0; approved pixels only on older sends'
  selected row). Guideline notes: a child that comes and goes ahead of same-type siblings needs a key; a text field
  holds its own text, so a key builds only for what else reads it; when a row has its own opacity, draw the list's
  highlight at that opacity. Left open: a History key still builds the window because the archive panel shows the
  selected send (making it a part would save ~40 KB a key). Usage 74 % weekly; small briefs cost ~1 % a step.
- 2026-11-03: round 7 step 12 landed (630df13a; test fix edb3cf9d): long lines are coloured on their first 2,000
  characters (8,000 for JSON and XML); a 32k-character JavaScript line 16.3 s → 79 ms headless, a diff walk below long
  lines 821 → 70 ms in a window, a real `node_modules` Files call 89.5 → 48 s. No perf-suite row covers HultUI.Syntax,
  so no captures. Guideline note: app authors need do nothing; lines between P and what the old budget reached get
  less colour; tests that colour a long line get a bounded, deterministic result. Left open: slow grammars (SQL,
  CSS, PowerShell, C++, Python) still meet the window budget at 2,000 — a per-grammar P table is the follow-up.
- 2026-11-03: round 7 step 13 landed (272c4256, 7363e56e; captures a98dfd14): context menus and menu-bar menus read as
  Menu/MenuItem on UIA and AT-SPI; a Dropdown's popup stays a List; bytes and time flat, 0 trees a move. The user's
  live-reader check has a script in ACCESSIBILITY-PLAN.md (if a reader stays silent on a move, moving focus to the
  selected item would need the user's approval). Found, not fixed (Waiting a11y-disabled-menu-item): a disabled menu
  item is published as enabled (the item node always sets `isEnabled: true`).
- 2026-11-03: round 7 step 8b landed (f235ad34, 0ed59316, 66c594aa; captures 70a0c8a0): a composite list's selection
  builds no a11y tree (−20…−28 %, trees 1 → 0 a key); Junction Changes' caret and hover are drawn by its list (−19…−22 %
  a key, rows 2.2 → 0.2; new additive `HoverRowFor`); a stage moves the rows it shifts (−42…−44 %, rows 62 → 5).
  Reader change: Changes now tells the caret's row as selected (as the palette's rows since round 6 question 7).
  Guideline notes: an item holding a remade model object compares by what the row shows; keep a derived view while
  its inputs are unchanged; `HoverHighlight(rows:)` for rows that never tinted themselves. Left open (Waiting
  junction-changes-leads): the diff pane is now a caret key's main cost (~74 KB); a stage with a reader still builds
  one tree; only the caret is told, not a multi-selection's other members; a reader's "select" on a folder row clicks
  it, which opens or closes the folder.
- 2026-11-03: round 7 step 11 landed (e0f76048, 6d89eeee, 63b01ff6; captures ca83b628), the round's last build step:
  public `KeptElements<TState>` in Core hands back the elements a build did not change, and Aperture Home's cursor key
  builds nothing (one shelf 63.7 → 0.2 KB a key, five shelves 255.7 → 0.3, min −7…−9 % AOT); pixels, tree and focus
  identical. Guideline notes: "only from the build just before" needs the owner's build count; a key that changes only
  a ring and the focus can skip the build (change the live element, one ring value for build and move); put shared
  settings in each element's record-struct state, not a separate shape. Left open: Vesper Brief, Thumbnails and
  Aperture's grid onto the helper (later, per the user); a Home build with cards kept still costs ~33 KB a shelf;
  pre-existing: the cursor can walk past a shelf's visible page and then no card shows the ring. Every build step is
  done; Phase → full suite. Usage 80 % weekly.
- 2026-11-03: round 7 full suite on 7fb25921: Windows `dotnet test HultUI.slnx -c Release` 30 projects 0 failures
  (Junction 1,082, Core 5,044, Headless 1,347), Fedora `wsl-test.sh` 22 projects 0 failures, docfx 0 warnings. Then
  main had moved (4b1f0370, another session's app-support merge, 25 commits, 91 files, 14 overlapping) and its own CI
  was red (docs: InvalidCref `MakeCurrent` in HeadlessSession; Windows: 3 ConPTY tests timing out on the runner, passing
  here). Merged main into the branch (a47c1ffe): three conflicts, each two additions kept (the item node's role from
  step 13 and its expanded state from app-support in `MakeItemNode` and its callers; main's `InScrollable` beside the
  internal `MapControlType`). The full suite on the merge: Fedora 22 and Windows 29 projects clean, Headless 2 failures
  — step 13's MenuRoleTests expected Invoke on a submenu's parent, which now expands (round 6's rule) since item nodes
  carry an expanded state — and docfx's main-side cref. Fixed in a3dd69e6 (test, ACCESSIBILITY-PLAN.md, cref → `Enter`):
  Headless 1,443 pass, docfx 0 warnings. Phase → release.
- 2026-11-03: round 7 merged into main as a0761c38 (detached origin/main merge in this worktree, tree identical to the
  tested branch; the push gate held: origin/main 4b1f0370 was in the branch). Primary checkout fast-forwarded behind
  the guard; branch pushed. CI run 41691075588 green: test 22 min, test-linux 6.5 min, docs 1.5 min (main's own run on
  4b1f0370 had been red: the docs cref, fixed in a3dd69e6, and 3 ConPTY tests timing out on the Windows runner, which
  passed this time — a runner flake candidate). Round → 8, Phase → survey; the loop stops, and round 8 starts in a
  fresh context.

## Log, 2026-11-03 to 2026-11-08

- 2026-11-03: round 8 survey started in a fresh context (main had not moved: origin/main a0761c38 is in the branch).
  Moved to the archive (counts checked before and after, no line lost): round 6's 51 Landed rows, round 7's build
  order with the survey's closed-from-Waiting note, round 7's answered questions 1–4, and round 6's 34 log entries
  (2026-10-27 to 2026-11-02). Weekly usage 81 %; asked the user, who chose to run the survey now though it may pass
  the 90 % line. The eight experts run in their own worktrees on 8ba9c889, reviewing da23f29a..a0761c38 (101 commits,
  main's app-support merge 4b1f0370 included).
- 2026-11-03: round 8 survey done (reports 90eff53d..4dc1e4a0, `17-reports/r8-*`). Layout and GL/Vulkan satisfied;
  the other six not. One review objection: adc8f61b (main's app-support) drops the Vulkan surface's drag clip at every
  `BeginFrame` (step 1). Experts 4 and 7 found the same lead independently: the in-place a11y walk builds
  name-from-content strings to compare them (step 2; it was a11y-walk-unchanged-bytes). Round 7 helped the apps: 47
  walks −14 % KB/key (geometric mean 0.60), none worse by more than 2 %; Aperture's walk processes now exit cleanly.
  9 build steps (rich text blocks, picture landings coalesced, cursor keys that build nothing in Aperture and Vesper,
  Aperture Home's build, Meridian History's archive part, a measure-first faded-rows step); one question for the user
  (11: an additive `IAccessibleItemSource.ItemIsEnabled`). Bug found: Aperture Home's cursor walks onto a hidden shelf
  page (step 5). Survey agents 235–375k tokens each; weekly usage 81 → 86 %. Phase → build.
- 2026-11-03: the user answered question 11 yes: disabled menu items get `IAccessibleItemSource.ItemIsEnabled` with
  step 2.
- 2026-11-03: round 8 step 1 landed (dcf748a7; captures 32267ef8): `BeginFrame` restores to the save count the surface
  handed over, so the Vulkan drag clip (c17a5401, 7f0bc491) holds again (`ClipBounds` 1601×1068 → 801×535; a 64 px
  too-narrow clip shows in in-process saves again); suite flat, pixels identical. Guideline notes: a surface that puts
  state on the canvas before the context's `BeginFrame` hands over its base save count, and resets restore to it; to
  prove a clip, compare two in-process saves with a deliberately wrong clip (`--frame-counter` cannot see it);
  VulkanProbeTests skip without `HULTUI_UITESTS=1` and an all-skipped run exits 0. Usage 87 % weekly (~1 % a small step).
- 2026-11-03: the user paused step 2 while its agent was adding tests; the agent was stopped (no commit, 5 files of
  uncommitted work kept in the worktree) and the loop stopped. Usage 87 % weekly.
- 2026-11-08: the weekly limit reset (0 %); the loop resumed at 04:07 local as the user asked. Main had moved 32
  commits (acf881f1: Meridian discovery and runner auth, text selection in scrolled views; none in step 2's files):
  merged as 2a3b30e7. Step 2 resumes from the first agent's uncommitted edits.
- 2026-11-08: round 8 step 2 landed (45bcb0eb, f43b4857; captures 86ef6220): the in-place a11y walk compares a name
  from content without building it (Junction Changes with a reader: caret −11 %, wheel −24…−29 %; new suite row −32 %
  JIT and AOT; audit clean), and disabled menu items are read as disabled through the new default member
  `IAccessibleItemSource.ItemIsEnabled` (question 11). The first agent's diff was complete; the resumed agent measured
  it. Guideline notes: an AOT before/after can move render time on rows the change never runs — split the timing by
  phase before calling a row slower; for a probe, put the old code behind a temporary switch in the same build so old
  and new share one binary. Usage 2 % weekly (~2 % for the step).
- 2026-11-08: round 8 step 3 landed (b10afe9d, 574bd821, f41b31b9, 3a638072; captures a6ba92bf): rich text paragraphs
  share their layout's lines and make line boxes when read, a block layout keeps no cell/picture fields or second
  style, block layouts shift in place, and a caret taller than the view shows its top. Rich open −31 %, resize −29 %,
  Enter −48 % (JIT and AOT), retained −11 %; pixels and reader trees identical. Guideline notes: a collection
  expression `[x]` passed as `IReadOnlyList<T>` is a compiler single-element list, not an array, so `is T[]` fast paths
  miss it; the AOT publish needs the VS Installer folder on PATH (vswhere). Flake seen: Junction
  `ReviewTests.TheKeyboardReachesTheCommentAgain` once under load (passed 5 reruns). Usage 2 % weekly.
- 2026-11-08: round 8 step 4 landed (222f7dd7, d64424e7, 77d5228d): pictures that land together share one build in
  Aperture and Vesper (−36…−51 % of the bytes from opening a view until its pictures are in; at most 1–4 builds a
  frame instead of up to 44). Guideline notes: coalescing breaks tests that count one build per landing — wait for the
  landed state; an out-of-repo AOT probe sets `PublishAot` in its own project (`-p` reaches the source generator:
  NETSDK1207); hash a tightly packed `ReadPixels` buffer with varying text (pid paths, free space) removed — Pillow's
  `getbbox()` on RGBA checks alpha only.
- 2026-11-08: round 8 step 5 landed (254e84c1, 44db08de, 4c3f5358; captures 3840e4fd): Aperture's library grid and
  Discover cursor keys build nothing (−99 % a key; grid Down −65 %, the rest rows scrolling in), the grid's cursor card
  takes focus, and the cursor turns its shelf's page on Home and Discover (a ring and focus where none showed; a
  watchlist double ring fixed too). Guideline notes: a key that still builds moves the live ring first (a kept row
  keeps its old ring); a headless session runs async loads in its pump, so a fake library that waits on a gate hangs
  it — use a failing page. For later (UX): on Discover, Down walks a shelf's own pages, not to the next shelf.
- 2026-11-08: round 8 step 6 landed (fc05e56d, bf8d91ce; captures 76593033): Aperture Home hands back whole shelves
  whose cards all came back and memoizes picture addresses: a Home build 66.0 → 11.1 KB (−83 %), Home open −32…−49 %
  with posters one a build; 18 scenes identical. Guideline notes: hand a container back whole only after asking for
  each child every build and only when all came back live; the kept state covers what the handlers read, not only
  what is drawn (the row menu's captured list and the row's place). Measuring tip: landings at random times move the
  build count ~10 % run to run — release held pictures in fixed batches (driver mode `openb`).
- 2026-11-08: round 8 step 7 landed (40874003, 6d3024c0, dc8f9322; captures 33e44989): a plain cursor key in Vesper's
  Detail, Brief and Thumbnails builds nothing (−90…−96 % a key; a scrolling Thumbnails walk −54 %), 47 scenes
  identical. The agent added a public `Element.Restyle(Action<Element>)` the brief did not ask for (a ring set directly
  on a once-hovered tile was lost when the pointer left): question 12 for the user. Guideline notes: change a live
  element's look with `Restyle`, never by setting it directly; every build resets live restyles first, not only the
  key's own build; rows a list makes in a frame read the live cursor, not their stale item. Lead (Waiting): Brief's
  columns lag one key because a programmatic scroll fires no `ScrollEvent`.
- 2026-11-08: round 8 step 8 landed (138c0d78, 9fbde043): a Meridian History key builds the archived-send panel alone,
  not the window (−58 % a key, −25…−28 % a search character), and a pre-existing crash is fixed (Up after a search
  that shortened the rows threw). Guideline notes: when a list draws its own selection and one panel beside it shows
  it too, make the panel a `Part` rebuilt when the view places it and what it shows changed, and move the list by ref;
  before skipping a build on a key, check the rows on screen are the rows the key walked; clamp a kept cursor at both
  ends after a filter shortens the rows.
- 2026-11-08: round 8 step 9 measured (no commit): Meridian History's faded rows are 29 offscreen layers a frame and
  cost 20–32 % of a real frame on GL, Vulkan 8-bit and F16 (GPU 70–86 %; ~8–10 µs CPU and 18–61 µs GPU a layer).
  Fading the colours changes pixels by 1–8/255, so it is question 13 for the user. 8 guarded launches: guard 0,
  foreground 0, no device-lost, no new `nvlddmkm` event. Guideline notes: `Opacity` on an element with children costs
  one offscreen layer per element — for list rows fade the colours, not the row; a GL timestamp query issued after
  SwapBuffers needs a `glFlush` (else it waits for the next frame's submit: ~49 ms read for ~0.9 ms). The headless
  suite cannot pin GPU or flush costs, so no suite row.
- 2026-11-08: the user answered questions 12 and 13 yes: `Element.Restyle` stays public; Meridian History fades its
  older sends' colours instead of the rows (step 9b).
- 2026-11-08: round 8 step 9b landed (4f31c37a): Meridian History fades an older send's colours, not its row — 29
  layers → 0 a frame, a frame −21…−33 % on GL, Vulkan 8-bit and F16 (GPU −74…−86 %). Pixels change by 1–8/255 as
  approved, except the hovered older row's chip label, up to 13/255 in 55 pixels (told to the user). Every build step
  is done; Phase → full suite. Usage ~11 % weekly.
- 2026-11-08: the user saw before/after crops of the hovered older row (the GET chip's label 47,93,138 → 51,101,150 at
  worst; 68 pixels over 8/255) and kept step 9b as it is.
- 2026-11-08: round 8 full suite on edcca728 (src as 48ca2ded): Windows `dotnet test HultUI.slnx -c Release` 30 projects
  0 failures (Core 5,064, Headless 1,459, Junction 1,082 in 7 m 40 s, Vesper 896, Meridian 587, Aperture 349), Fedora
  `wsl-test.sh` 22 projects 0 failures, docfx `--warningsAsErrors` 0 warnings. origin/main acf881f1 is in the branch.
  Phase → release.
- 2026-11-08: round 8 merged into main as ba6ebe51 (detached origin/main merge in this worktree, tree identical to the
  tested branch; origin/main acf881f1 was in the branch, so the push gate held). Primary checkout fast-forwarded behind
  the guard; branch pushed. CI run 42497326336 queued.
- 2026-11-08: CI run 42497326336 on ba6ebe51 green: test 18 min, test-linux 4 min, docs 2 min, meridian-keyring
  (ubuntu-24.04, macos-15) 1 min each. Round 8 landed 9 steps (17 kept changes, 2 bugs fixed in passing: a Meridian
  History crash after a search, an Aperture Home double ring) and 3 public additions the user approved
  (`IAccessibleItemSource.ItemIsEnabled`, `Element.Restyle`; pixel change in Meridian History). Round → 9, Phase →
  survey; the loop stops, and round 9 starts in a fresh context.

## Log, 2026-11-08 to 2026-11-09

- 2026-11-08: round 9 survey started in a fresh context (session c484f5ac). Main held only round 8's own merge
  ba6ebe51, merged into the branch as d198bf5a (tree unchanged). Moved to the archive by a checked script (every moved
  line found there, no line lost): round 7's 30 Landed rows, round 8's build order with the survey's closed-from-Waiting
  note, round 8's answered questions 11–13, and round 7's 139 log lines (2026-11-02 to its release on 2026-11-03).
  Weekly usage 12 %. The eight experts run in their own worktrees, reviewing 4dc1e4a0..ba6ebe51 (78 commits, main's
  merge 2a3b30e7 with 32 commits from other sessions included).
- 2026-11-08: survey reports in so far: r9-1 layout, r9-4 .NET, r9-2 painting, r9-6 reactivity (all not satisfied).
  The user answered expert 4's two questions early: a rebuild under a still pointer re-hit-tests hover (question 14),
  and Windows memoizes keyring reads as Linux and macOS do (question 15).
- 2026-11-08: r9-5 text in (not satisfied). The user answered question 16: round 4's monospace fits-by-count approval
  covers breaking wrapped ASCII rows by count.
- 2026-11-08: round 9 survey done (reports 15191e2a..ad065c97, `17-reports/r9-*`). No expert satisfied. Review
  objections: 254e84c1 remakes every Aperture grid card on a column change (+131 % resize walk; experts 1 and 8, bisected;
  step 1); from main's merge, the Request tab's plain label draws all lines every frame (step 2), Windows' keyring has no
  memo (step 8), a large spec read as a string (step 11), the tree rows' actions (+42…+51 % a full build; step 9), and the
  edge-scroll tick's per-frame group walk (step 4). Round 8 helped the apps: 49 walks −18 % KB/key (geometric mean
  0.78). Found independently by two or three experts: Vesper Brief's column lag (1, 6; step 10), Meridian Environments
  typing (4, 6, 8; step 8), Discovery clicks (4, 6, 8; step 11). Biggest new leads: a removed view held by the hover
  fields (−10…−40 % of Meridian's heap; step 3), monospace rows broken by count (−74…−99.8 % on a big open; step 6).
  14 build steps; questions 14–16 answered during the survey, 17–19 asked (web preview dispose, window checks on the 4K
  monitor, Vesper reader focus). The 4K monitor at 150 % is now attached and primary. Survey agents 267–373k tokens
  each; weekly usage 12 → 17 %. Phase → build.
- 2026-11-08: the user answered questions 17–19: Meridian disposes a preview hidden for about 60 s (step 12); Vesper's
  reader focus is fixed in the app (new step 15, with meridian-focus-lost from Waiting); the window checks "later",
  then "run the window tests now": 11 of 11 UiTests pass on the 4K at 150 % (primary) and the 1440p at 100 %, run
  in a scratch worktree so step 1's build was untouched. The user saw the windows only on the 1440p (every UiTests
  window is made there first; the 4K cases are brief moves), so a held check (each window 3 s on top, no activation)
  ran while the user watched the 4K: seen there, dpi 144, the Borderless maximized client the work area to the pixel.
  The user's Snap hover found a bug: Meridian on the 4K misses a bottom entry into the maximize button (step 16);
  Vesper works. Probing: Meridian's hit test covers the whole button; synthetic cursor glides (`SetCursorPos`,
  `SendInput`) opened no flyout on an inactive window. Test trap → Waiting uitests-workareas-before-dpi-aware.
- 2026-11-08: round 9 step 1 landed (004c39d1, 38d05999, d6f98e7f; captures 3614d154): Aperture's grid hands its
  cards to their new rows across a change of columns (−73 % a step, elements 249 → 58; resize −64 %, AOT −50 %) and
  keeps the keyboard on the cursor's card (HEAD lost it at 12 of 16 column changes); the objection to 254e84c1 is
  closed. Guideline notes: the row-place check is for rows that keep their place — a grid that reflows checks the
  card's own row is still in the list; leave a hovered or pressed card in its own row (as VirtualList's moved rows);
  a card whose ring moved with no build is made again, so if it held the keyboard ask for it back after the frame.
- 2026-11-08: step 16's cause found with the user's hand checks (Meridian from main in the primary checkout, then
  Vesper): restoring a window from maximized puts `WS_SYSMENU` back, so Windows validates the Snap Layouts flyout
  against the standard caption band and a bottom entry misses on both monitors, for the window's life. Not DPI: a
  fresh window dragged across monitors kept the full button. Clearing the style from outside fixed it (the user saw
  it). Step 16 runs next, ahead of step 3, while the user can hover by hand. The flyout's first frame at the
  monitor's top-left is the Windows shell's (memory snap-layouts-caption-band).
- 2026-11-08: round 9 step 2 landed (8991e37c, 0b294047; captures d5fa0793): a plain label draws only the lines its
  clip reaches — Meridian's Request tab with an 89k body: wheel runs a frame −90 %, open render −97 % (step −14 %);
  new suite row −34 % JIT, −41 % AOT; pixels identical; the objection to eb7af475 closed. Guideline notes: a plain
  label culls by its clip like a selectable one — no need to switch a long read-only text to a TextArea for paint;
  a colour stretch clips its glyphs to their line's box, so stacked marks above a line are cut in spanned text, not
  plain (an existing difference); publish the AOT suite through a wrapper project that sets `PublishAot` (NETSDK1207).
- 2026-11-08: round 9 step 16 landed (219f5e38): a custom-frame window keeps `WS_SYSMENU` off whatever rewrites its
  style (SDL's `WIN_SetWindowResizable` on leaving maximized or minimized), so the Snap Layouts flyout covers the whole
  maximize button after a restore; the user checked by hand on both monitors: "works now in every case". With that,
  6620ae34's window checks (Open since round 6) are all done and the item is closed. Guideline notes: SDL rebuilds a
  window's style on every change out of maximized or minimized, so a frame that needs a style removed must refuse it
  in WM_STYLECHANGING, not only at install; synthetic cursor moves don't open the flyout on an inactive window — a
  hover check is by hand.
- 2026-11-08: round 9 step 3 landed (35a973cb; captures 63530216): a build that removes the hovered element hit-tests
  hover again at the resting pointer (the user's choice, question 14), so the removed view is released — Meridian's
  retained heap −16…−28 % with an imported spec — and the new element under the pointer shows its hover look; two
  old bugs fixed on the way (ancestors entered twice after a removal; a delayed tooltip opening for a removed
  element). Accepted: AOT `TableView 10k sort` +5–6 %, the known code-placement row (JIT flat). Guideline notes: an
  enter or leave handler must not rebuild the element under the pointer into a new one (it would rebuild every frame
  while the pointer rests) — keep the element and change what it shows; hover now follows rows a virtual list
  recycles under a still pointer, a plain scroll view keeps hover on what scrolled away.
- 2026-11-08: the user asked where a step's time goes (agent transcripts, `timingreakdown3.py` in session c484f5ac's
  scratchpad): a perf step 55–70 min — the model's own turns 36 %, tools 29 %, waiting on its own background jobs 26 %;
  per run: full suite `--compare` ~6–7.5 min, filtered capture 0.3–0.9, test project 0.3 (max 3), incremental build
  0.3, AOT publish ~1–1.7, probe/app walk median 0.6 (max 11); survey agents 25–50 min, a cold build 1.2 min in a
  fresh worktree. The user approved a shared step script this round (`scripts/perf/step-ab.ps1`); fewer full-suite
  runs per step (the user's call) and a parallel round with a measurement lock (for round 10) were offered, not taken.
- 2026-11-08: `scripts/perf/step-ab.ps1` added (the user's choice): one call builds the base commit (git archive) and
  the working tree, publishes NativeAOT through a generated wrapper (PublishAot on itself only, NETSDK1207; bin/obj
  under a short %TEMP% path for link.exe), runs before/after alternated behind the idle gate, and prints verdicts,
  moved allocations, an A/A line and the step's own rows; `-Slug` copies the last pair into captures/. Tested on step
  3's rows (f959bd25 → 63530216, JIT + AOT): built in ~40 s a side, AOT TableView 10k sort +7 % again (JIT −1 %).
  Traps fixed on the way: under `pwsh -File` arrays arrive as one string (-Runtime splits on ',', -Show on '|');
  Git Bash's tar reads 'C:' as a host (use System32\tar.exe); format numbers invariant (this machine's culture
  prints decimal commas). The brief's Phase `build` steps 1 and 4 now say to use it; briefs from step 4 on do.
- 2026-11-08: round 9 step 4 landed (a47a57db, 6304b14e; captures 46a0bb75): a selection drag walks its group's labels
  with no list — a drag move 1.16 → 0.04 KB, a held edge frame −30 %, new suite rows 8.3 → 0.1 KB; the note on
  b0ae053b closed. The first step on `step-ab.ps1`: no trouble, ~47 s a full build pair, the gate once waited ~4 min.
  Guideline notes: headless `Application.RunFrame` doesn't advance the clock — clock-driven work (edge scroll, tweens)
  needs `session.PumpFrame(delta)`; a held-drag allocation test holds ~1 px past the edge so most rounds select no new
  line; an interpolated assert message inside an `Allocations` round allocates.
- 2026-11-09: round 9 step 5 landed (3c98e1ba; captures 437d93dc): the UIA and AT-SPI bridges borrow one diff from the
  window for patches and in-place refreshes — reader-on typing −15 %, Backspace −33…−36 % AOT, suite a11y rows
  −23…−43 %; event streams and the audit unchanged. The agent found step 1's
  `GridRowKeepTests.ACardUnderThePointer_IsNotMovedByAChangeOfColumns` failing since step 3: it asserted no card is
  hovered after a change of columns, which question 14 changed on purpose; the orchestrator updated its last assertion
  (the old card let go, only a card under the still pointer hovered), Aperture 356 pass. Guideline notes: a wrapper
  around a real bridge (a test wrapper, a perf rig, a probe) hides the bridge's internal markers, so mark the wrapper
  too or the measurement takes the generic path; `scripts/wsl-test.sh` passes `-c Release` itself (giving it again
  fails `dotnet test`). Process note: a step that changes behaviour other steps' tests pin should run those apps'
  test projects — step 3 ran Meridian, Vesper and Junction but not Aperture.
- 2026-11-09: round 9 step 6 landed (3f73e01e, f07de457; captures 89526196): monospace ASCII rows break by count —
  opening a 1 MB minified file in Junction 63.6 MB → 0.36 MB, Meridian's 1 MB HTML −96 %, the new suite row −96 %
  time; rows identical over 37.4 M rows. Guideline notes: `GetLineStarts` reuses its rows for any width within 0.5 px,
  so a width sweep must invalidate rows before each width (the survey's probe and an old test compared cached rows);
  an allocation test of "no shaping" runs the counted side first, while caches are cold.
- 2026-11-09: round 9 step 7 landed (04238474, 9ff34ba3; captures 828b8cee): a held resize no longer redraws the same
  picture for a post that can't run (held edge 65 → 0 frames a second, 2 → 1 a step, Meridian's preview 64 → 33 frames
  over 32 steps), and the Vulkan interop check allocates nothing (24 → 0 B a frame with a web view or video). The agent
  went beyond the brief for a case the survey missed: a source with one post in flight still draws every tick. Guideline
  note: skipping a redraw for a waiting post is safe only when no source that signals by posting could be waiting on it.
  Rule clarified: "never the F16 kept-target drag" is round 5's kept-target experiment (Waiting); the shipped F16
  offscreen drag UiTest `ADrag_KeepsTheHalfFloatOffscreen_WithItsSwapchain` may run (it did, 0 `nvlddmkm`).
- 2026-11-09: round 9 step 8 landed (385be9b5, 5b45442e; captures 6f16ffef): Meridian's Environments typing 312–1,167
  → 2–5 KB a character with 0 keyring reads, header −97 %, body −94 %, identical in 90 checked steps; Windows keyring
  reads remembered (question 15), a Request-tab drag 59 → 0 reads a frame. Release note: `KeyringMemo`'s key change
  touched the Linux and macOS stores, not run here — the release's CI meridian-keyring jobs (Ubuntu, macOS) must pass.
  Guideline notes: when a typing handler skips its build, check every label that reads the edited document, not only
  the counts; a memo over a store that ignores letter case must ignore it too.
- 2026-11-09: round 9 step 9 landed (622cd1dd; captures 85142296): Meridian's request tree hands back unchanged rows — a
  full build at 200 requests 1,587.5 → 132.8 KB and now flat with the collection's size, a send 3.27 → 0.36 MB, a
  toast −91 %; 29 scenes identical to a forget-all build; the objection to 84d4998c closed; a stale folder-menu record
  fixed. Guideline notes: a kept row's handler captures the key, not the record, and looks the data up when it runs; a
  full-build oracle must forget kept elements first, or it compares kept elements with themselves. (Meridian's tree has
  no folder expand/collapse or drag-move: the brief's list was wrong there.)
- 2026-11-09: round 9 step 10 landed (5a541132, 63b01a86; captures f63c1067): Vesper Brief scrolls before its build — no
  blank columns after any key (was up to 48 on a Home/End walk), a Down walk 40 → 12 builds and 25.4 → 4.9 KB a key, every
  step equal to a full build. On the way the agent found and fixed a Core bug: `KeptElements`' prune dropped elements the
  build in progress had made once it made more than 64. Found, not fixed → Waiting vesper-brief-filter-clear-reveal.
  Guideline note: before trusting a build count, count why each no-build key built (18 of the prototype's builds were
  the prune bug).
- 2026-11-09: round 9 step 11 landed (94c50951..a8eaf23e; captures ceea8506): Discovery's map click −85…−99 % (2,000
  endpoints 9.1 MB → 124 KB a click, elements 8,129 → 63), a large spec −9.1 MB retained and −14 MB to import, a send to a
  tracked URL 1.1 MB → 17 KB on the UI thread; the selected map row is now told to a reader; the objection to acf881f1
  closed. Guideline notes: `KeptElements` holds live elements — forget them on any build that doesn't show them, or a
  hidden view stays alive; large JSON: read it with `Utf8JsonReader` and `ParseValue` per piece, not one `JsonDocument`
  (its token table doubles and stays pooled); probe bins under %TEMP% can lose their NuGet DLLs to a temp cleaner —
  `touch` the bin after each build.
- 2026-11-09: round 9 step 12 landed (1c69d82a, 4d116d9c; captures b89ac174): a hidden web page gives back its capture's
  GPU memory (GL −17 %, Vulkan −28 % while hidden) and Meridian lets a preview hidden for a minute go (GPU 72 → 42 MB
  on GL, the 6 browser processes exit; the next "web" toggle ~0.25 s). Accepted: Vulkan +7.4 MB shown after the first
  hide (one-off, flat; Vulkan is opt-in). The 4K monitor was unplugged during the step (measured at 100 %). Guideline
  notes: measure a GPU release by showing again too (a deferred D3D11 destroy and a reopened WGL device added memory
  on show); sample page frames on show every frame (a sparse sampler missed black frames); mount counts are not "on
  screen" — rebuild twins mount and never unmount; use `IsHosted`.
- 2026-11-09: round 9 step 13 measured (no commit; scratch `r9b13\summary.txt`): Vesper's faded layers cost far more
  than 5 % in every view on GL, Vulkan 8-bit and F16 — Sync Equal rows 18–38 % of the CPU frame and 56–82 % of the GPU,
  cut icons in Detail/Brief 16–43 % / 64–91 %, cut tiles 15–27 % / 68–84 % — so questions 20–22 go to the user (image
  fade ≤ 2/255; Sync rows' glyph edges 1/255; cut tiles ~5/255 with a badge up to 24/255). Real windows at 100 % (only
  the 1440p attached), 5 guarded launches, 0 guard firings, 0 new `nvlddmkm`. Guideline note: a faded image in a list
  is a layer per image; for list rows and tiles fade the colours, and let an image draw at its alpha.
- 2026-11-09: the user asked for images to compare questions 20–22's options: the orchestrator built comparison PNGs
  from step 13's in-process frames (whole frame today vs option, a 3x zoom of the most-changed area, the difference x40;
  controls 0 px) with `r9b13\compare.ps1` (System.Drawing; nothing installed), in `artifacts/r9-fade-compare/` (ignored).
- 2026-11-09: round 9 step 14 landed (fd7d7ba7; captures cae716f7): the tokenizer's bytes are mostly TextMateSharp's; its
  own share, a theme match per token, is now kept per scope list — XML −12.6 %, JSON −8.5 %, HTML −3.5 % a call, spans
  identical over 1.75 M lines. Question 23 for the user: VS Code's parent-scope matching would save 18–28 % more but
  changes colours on 2,388 corpus lines. Guideline notes: under NativeAOT an `EventListener` gets no `GCAllocationTick`
  — split AOT bytes by difference against the library alone; warm up by time even for allocation counts (tier-1 stack
  allocation moved JIT XML by 344 KB); a library call that builds a fresh list each call is worth caching on its key.
- 2026-11-09: round 9 step 15 landed in part (d3958919..d3cdd4b5): Vesper's pane is told to a reader and Tab moves focus
  to the active pane; Meridian's prompt Escape, the Request tab's reveal and History keep or hand back focus; 0 trees a
  key, bytes flat, audit clean (Vesper fallbacks 55 → 9). Brief and Thumbnails need a framework change (question 25);
  the folder in the pane's name costs a tree a navigation with a reader (question 24). Guideline notes: a focusable
  element needs a role or a name; an app key handler that takes Tab must move the focus too; a card the app draws in its
  own tree (not `Dialog.Show`) hands focus back as it closes; a list walked by app-level arrows should hold the focus.
- 2026-11-09: an early full Windows suite on 9330dd38 while the user decides questions 20–25: `dotnet test HultUI.slnx -c
  Release` 30 projects, 0 failures (Core 5,067, Headless 1,491, Junction 1,082 in 8 m 19 s, Vesper 900, Meridian 653,
  Aperture 356, Skia 387, Text 293, WebView 76, Media 86, Platform.SDL3 54). Still to run before the release: Fedora
  (`scripts/wsl-test.sh`), docfx `--warningsAsErrors`, and the suite again if steps 13b/15b land.
- 2026-11-09: Fedora `wsl-test.sh` on the branch: 22 projects, 0 failures (Core 5,066 + 1 skipped, Headless 1,335 + 82,
  Vesper 882 + 20, Skia 387, Text 293, Linux bridge 104); docfx `--warningsAsErrors` 0 warnings, 0 errors (run from the
  repository root, where `docfx.json` is). The round can release as it is; it waits only for questions 20–25.
- 2026-11-09: the user agreed with the recommendations on questions 20–25: 20 and 21 yes (step 13b), 22 build the
  backing-free variant and show new images first, 23 show before/after images first (step 14b), 24 keep the folder in
  Vesper's pane name, 25 yes (step 15b).
- 2026-11-09: round 9 step 13b landed (ab486515, 349249e3, 843d75f1; captures a0774d73): faded images draw at their
  alpha (Vesper Detail −28 %, Brief −43 % a GL frame, GPU −72…−91 %) and Sync's Equal rows fade their colours (−38 % GL,
  GPU −77 %), pixels as approved. The cut-tile backing-free variant stays uncommitted: pictures within ~1/255 but the
  letterbox rows, the badge up to 24/255, kind icons and the cursor tile up to 7 (19 on F16) — question 22 asked again
  with its images. Guideline note: a faded group costs ~0.01 ms CPU and 0.013–0.02 ms GPU a frame each — fade a row's
  colours, keep `Opacity` for lone boxes and images (which now draw at their alpha).
- 2026-11-09: round 9 step 15b landed (b9f8138d, 51c32a4b; captures 0ee4e0c6): a `ListItem`'s selected state is patched
  in place, so Vesper's Brief and Thumbnails tell a reader the cursor item on every key with 0 trees (before: silent).
  Guideline notes: a view that walks its own items with no build gives each item the `ListItem` role and a name and sets
  `AccessibleSelected` with the cursor's restyle; keep what changes often (a mark, a count) out of the name of an
  element with children — a new name there builds the tree.
- 2026-11-09: round 9 step 14b (no commit): images of question 23's colour changes, sent to the user — only Dark+/Light+
  change, 2,334 of 2,388 lines toward VS Code's colour (54 PowerShell lines away), no JSON/XML/HTML line. Found: both
  paths differ from VS Code on ~974k lines (an included theme looked up second) — question 26, for later.
- 2026-11-09: the user answered question 22 no ("changes too much": cut tiles keep their layer) and question 23 yes
  ("an improvement in my eyes": colours from encoded tokens with VS Code's parent-scope matching, step 14c).
- 2026-11-09: round 9 step 14c landed (a9f32fb4, aa1e1841; captures d53e4384): syntax colours come from TextMateSharp's
  encoded tokens with VS Code's parent-scope matching (question 23) — JSON −29 %, XML −19 %, HTML −4 % of the
  tokenizer's bytes, JSON −30 % time — and a theme rule naming a grammar's root scope now applies, so PowerShell members
  keep VS Code's colour too; exactly the expected lines changed. Guideline notes: TextMateSharp's encoded tokens are the
  cheap path; its parent-scope theme rules never apply in 2.0.4 (worked around per grammar); bold/italic from a theme
  would change text measurement, so the highlighter leaves them out. Every build step is done; Phase → full suite.
- 2026-11-09: round 9 full suite on d25210d7: Windows `dotnet test HultUI.slnx -c Release` 30 projects 0 failures (Core
  5,067, Headless 1,501, Junction 1,082 in 8 m 24 s, Vesper 903, Meridian 653, Aperture 356, Syntax 94), Fedora
  `wsl-test.sh` 22 projects 0 failures, docfx `--warningsAsErrors` 0 warnings. origin/main ba6ebe51 is in the branch.
  Phase → release.
- 2026-11-09: round 9 merged into main as 1cca8178 (detached origin/main merge in this worktree; origin/main ba6ebe51 was
  in the branch and the merged tree is identical to the tested one, so the push gate held). Primary checkout
  fast-forwarded behind the guard; branch fast-forwarded to the merge and pushed. CI queued.
- 2026-11-09: CI run 42675929595 on 1cca8178 green: test ~17 min, test-linux ~5 min, docs, meridian-keyring (ubuntu-24.04,
  macos-15; step 8's keyring memo change checked there). Round 9 landed 16 steps (1–12, 13b, 14, 14c, 15, 15b, 16; 14b
  images, 13 measured first) in ~40 commits, fixed bugs on the way (Snap Layouts after a restore, a KeptElements prune,
  hover after a rebuild, a Meridian folder-menu record, a spec that crashed the parser, reader focus in Vesper and
  Meridian), added `scripts/perf/step-ab.ps1`, and changed pixels/colours only as the user approved (questions 20, 21,
  23). Round → 10, Phase → survey; the loop stops, and round 10 starts in a fresh context.

## Log, 2026-11-09 to 2026-11-11

- 2026-11-09: round 10 survey started in a fresh context (session 3484c586). Main had not moved (origin/main
  1cca8178 is in the branch). Moved to the archive by a checked script (every moved line found there, nothing lost):
  round 8's 19 Landed rows, round 9's build order with the survey's closed-from-Waiting note, round 9's answered
  questions 14–25 (26 stays), and round 8's 100 log lines (2026-11-03 to its release). Weekly usage 42 %. The eight
  experts run in their own worktrees on the archive commit, reviewing ad065c97..1cca8178 (81 commits, no main merge).
- 2026-11-09: round 10 survey done (reports 78deca31..9ac82c54, `17-reports/r10-*`, ~2.5 h). GL/Vulkan satisfied;
  the other seven not. Two review objections: 622cd1dd's kept tree rows keep the whole Requests view alive (expert 4,
  step 2) and 94c50951 + b9f8138d: Meridian's map rows are Buttons, so a click with a reader builds the whole tree
  (expert 7, step 1). Round 9 helped the apps (65 walks, geometric mean 0.852, −44 % summed). 14 build steps; questions
  27–32 to the user (none blocks a step's start; 29 and 30 shape steps 7 and 12). 77686c5's Linux half answered (Open).
- 2026-11-09: the user asked for new app releases before the round's build work. Cut on main 1cca8178 (round 9's
  release, CI run 42675929595 green): junction-v1.24.0, vesper-v1.24.0, meridian-v1.7.0, aperture-v1.22.0,
  reel-v1.8.0, annotated (`git tag -a -F`), pushed 3 + 2; installer runs 42692675116 (Vesper), 42692675510 (Junction),
  42692676124 (Meridian), 42692706680 (Reel), 42692710316 (Aperture) started. Step 1 waits for them.
- 2026-11-09: the user answered questions 27–30 as recommended: (27) Aperture skips Backspace as "back" in a text field
  (step 5c); (28) the framework scroll callback, public API (new step 15); (29) Sync reveals its cursor (step 7); (30)
  Markdown loads only the fence languages a text names (step 12). Questions 31 and 32 stay open (recommended no; steps
  2 and 13 go app-only).
- 2026-11-09: installer runs: junction-v1.24.0, vesper-v1.24.0, aperture-v1.22.0 and reel-v1.8.0 green and released;
  meridian-v1.7.0 failed its Windows test job on `Junction.Tests.ComposerPartTests.WhatTheComposerShows_FollowsEveryWayItChanges`
  (the test's own `git commit --amend` hit an `index.lock` held by the app's background git; the same test passed in
  Junction's own installer run on the same commit): a flake; `gh run rerun --failed` once.
- 2026-11-09: the user left questions 31 and 32 to the recommendation: both no (`Ref<T>` unchanged; `PaneSplitter`
  gains no API). Steps 2 and 13 stay app-only.
- 2026-11-09: meridian-v1.7.0 green on the re-run (test, test-linux, installer) and released (Meridian-Setup-1.7.0.exe);
  all five releases published. Round 10 step 1 spawned.
- 2026-11-10: round 10 step 1 landed (330493de; captures 0fc9dac5): a Button with an app-set role that says selected
  before and after is patched in place; Meridian map click with a reader 974 → 121 KB at 2,000 endpoints, 0 trees;
  reader streams identical. Guideline notes: commit before splicing an audit (a reverse `git diff` patch takes
  uncommitted work too); `FindByAutomationId` builds a whole tree per call; to tell a set's selection with no tree, set
  the role (`ListItem` or `Button`) and `AccessibleSelected` on every row from the start. Step 2 spawned.
- 2026-11-10: round 10 step 2 landed (4c50dba0, 513d97aa, 4a4a863b, 1c08cd70, 1c63cab8; captures 02a98f58):
  `KeptElements` holds weakly and the apps let go of refs into a left view: Meridian 200 requests → History 2,364 → 1,027
  KB retained (−57 %), Aperture Home 8×40 → Settings −41 %, Vesper Brief → Detail −23 %, every old view dead after the
  switch; 0 bytes added a kept key. Guideline note: take a test's weak reference in a NoInlining helper (the JIT kept
  the grid alive in the test's own frame). Found: going back to Brief from Detail is blank until a key (pre-existing;
  folded into step 15); three holders left unmeasured (Waiting). Step 3 spawned.
- 2026-11-10: round 10 step 3 landed (7aaf9ec5; captures a36a4ec1): the wheel latch lets go of a scroll view a build
  removed (end of a changed frame, overlay close, `SetRoot`): Meridian map wheeled then left 4,314 → 1,815 KB retained at
  600 endpoints (−58 %), 14,283 → 6,052 at 2,000; Aperture grid and Home → Settings −17…−20 %. Guideline notes: before
  this fix a retention check that wheeled first measured the latch, not the app; a latch-style field must be released at
  frame end, on overlay close and on `SetRoot` (Children flags miss a reused root). Step 4 spawned.
- 2026-11-10: round 10 step 4 landed (95dd7a04, 6029a84d, 410aaebd, 6ed46217, fe607c18, f9459523; captures 8f3f2595):
  Meridian's Runner counts from the scanned tree, keeps result rows and builds its results alone: a 200-request run
  1,799,085 → 24,302 KB (−98.6 %), GCs 107/19–22/2 → 1/0/0; the Chain sub-tab −96…−97 % a URL key. Question 33 (an
  unreadable file now counted in the rail) asked. Guideline notes: counts from a snapshot the app holds; a growing list
  keeps its rows and builds alone; number kept rows' builds by the part's own builds, not the window's. Step 5 spawned.
- 2026-11-10: round 10 step 5 landed (0da59c76, 67abdaa3, c7e9e2c7, 771d5c25, 1960987a; captures aee17ce8): typing in
  Junction's prompt/reword and Aperture's reply/report builds nothing (−98…−99.7 % a character), Junction's folder and
  MR filter build the view only (−59 %), a toast's hide builds the view only (−21…−39 %), and Backspace in an Aperture
  text field no longer goes back (question 27 (a)). Leftovers: the MR filter's Escape (→ step 8b), Aperture's cursor
  guard misses `TextArea` (Waiting). Guideline: a field read only by its action builds nothing, one read for "has text"
  builds when that flips, one the view reads takes `MarkViewDirty`. Step 6 spawned.
- 2026-11-10: round 10 step 6 landed (e0bf9e52, c549346e; captures 155fc173): TextArea finds cluster ends only for the
  rows it searches: typing into a one-line 89k body with an emoji 1,216.8 → 192.4 KB a key (−84 %), opening a one-line
  1 MB bundle with an emoji 16,724.9 → 341.6 KB (−98 %), index.json −33 %; 42.6 M rows identical. Guideline notes:
  per-line work before a row loop is a cliff when most rows take a fast path; a search that needs a total up front can
  often take it lazily. Step 7 spawned.
- 2026-11-10: round 10 step 7 landed (98f0dd33, d1bd0645, 142cc908, 191a5ea2, 4277660b; captures d0e40b28): Vesper
  Sync's cursor key builds nothing and the cursor stays in view (question 29): 2,568.5 → 0.4 KB a key at 300 files,
  81,102 → 0.4 at 3,000, GCs 451/262/66 → 0/0/0, 32.2 → 1.7 ms. Guideline notes: a cursor's look can reach into the row
  (an inherited TextColor write needs `MarkStyleDirty`, a ring's border width `MarkLayoutDirty`); a row with an inferred
  role must set its role for its selected state to be told with no tree; a kept row's handler looks up its place when it
  runs. Tooling: long batches via Bash `run_in_background` with `pwsh -File` (a PowerShell background task reported
  exited while running and a second copy overlapped: timings disturbed, bytes not); leftover `tail -f` watchers from
  agents stopped. Step 8 spawned.
- 2026-11-10: round 10 step 8 landed (862288ba, 4f1c3fd0; captures 2f898584): Junction diff rows keep their width
  (split drag 159.3 → 42.0 KB a move, resize −37 %) and view-only clicks build no chrome (part builds 3–4 → 0; e.g.
  dialog Escape 177 → 40 KB, History search key 138 → 14). Found: the diff pan's viewport updates only on a build, so
  the sideways wheel stops short (pre-existing; folded into step 13). Guideline: keep out of what makes a list's rows
  again anything no row reads; a dialog's open and cancel build the view, its confirm builds everything. Step 9
  spawned.
- 2026-11-10: round 10 step 9 landed (6259c51f, 6946643e; captures e63d4366): a focus move finds its nodes down the
  element's ancestors: Meridian Tab at 2,000 endpoints 6,072 → 55 nodes looked at, 128 → 110 µs min; reader streams
  identical in 129 scenario-modes; audit fallbacks 83 → 80. Notes: the audit's `apply6.py` anchored on `FindById`, now
  gone (re-anchored on `SetRoot` in the r10b9 copy); take timings before committing a change, since commits are never
  amended. Step 10 spawned.
- 2026-11-10: round 10 step 10 landed (9cd1c9cd, 078ca93a, 8fba8f7c, d3c2f024; captures 6572a2a0): a renamed node with
  children is walked in place: Vesper navigation with a reader −18…−29 % at 1,000 files, trees 1 → 0; Junction's Commit
  count trees 2 → 0; audit fallbacks 80 → 10; streams identical in 135 scenario-modes. Guideline notes: naming a
  container after what it shows is now cheap; a perf-suite step must draw or the suite exits 1. New lead in Waiting
  (a label under a name-from-content button). Step 11 spawned.
- 2026-11-10: round 10 step 11 landed (20a35489, a7b1329e; captures c391a54f): Meridian's Discovery map is a virtual
  list and a click builds the detail alone: at 2,000 endpoints elements 8,109 → 210, hit visits a move 2,046 → 40.5,
  culls a frame 2,007 → 4, a click 124.0 → 30.6 KB, AOT 1.577 → 0.732 ms, heap with the map shown 14,315 → 3,982 KB. JIT
  click at 60 endpoints +14 % (selection relayout of realized rows; → Waiting). Rows now read as list items, not
  buttons: question 34 asked. Step 12 spawned.
- 2026-11-10: round 10 step 12 landed (6a7cd7e7, a583ec64, cedbe2b3; captures 2e6a3646): a Markdown, shell, Ruby, F# or
  HTML-embedding text loads only the grammars it can reach (question 30 (c)): kept after a first 3-line .md 29,446 →
  1,310 KB (−95.6 %), Junction Files showing README.md 31,889 → 6,138 KB retained, first call 155 → 58 ms; 0 colour
  changes on 1.76 M lines × 21 themes. Guideline notes: TextMateSharp loads every grammar a grammar names, transitively,
  on the first line, so a cache is keyed by the set a text reaches; a reused larger registry can make a colour-equality
  test pass without testing anything (reset between cases). Step 13 spawned.
- 2026-11-10: the user answered question 34: keep list items (Meridian's map rows).
- 2026-11-10: round 10 step 13 landed (f9094bf7, c9e36012, e8dd7e59, f00f5a37, 0ccd9977, 922e3bd3; captures 02b5b232):
  Junction's diff pan reads its width after layout, so the sideways wheel reaches the end of the longest line (361 →
  963 of 963 px at start); a splitter drag sizes the live pane and builds nothing a move (Meridian 38.8 → 2.5 KB, Junction
  Changes 42.0 → 2.4, Commit 65.2 → 5.5). Found: this round's ChromePartTests (steps 5 and 8) are flaky under load — a
  watcher rebuild lands in their view-only window (base too) → step 13b before the full suite. Guideline notes: what a
  build reads from layout is a frame old (read after the frame, update in place); a `Ref` added for speed is emptied in
  builds that don't show it; compare against a full build in the same process when text changes between runs. Step 13b
  spawned.
- 2026-11-10: round 10 step 13b landed (dbd1a7d2, tests only): a fixture copy gives Junction's watcher nothing to report
  (a fresh copied folder reported a change on its first listing, so the watcher reloaded inside the tests' counted
  window); ChromePartTests 3/20 → 0/20 under load. ReviewTests.TheKeyboardReachesTheCommentAgain stays a known flake
  (memory ci-red-findings updated). Step 14 spawned.
- 2026-11-10: round 10 step 14 measured and declined (67185c81, DECISIONS.md only): the long-label line seek is a real
  3–4 % in every pair, under the 5 % bar; patch kept in the scratchpad. Step 15 spawned.
- 2026-11-11: round 10 step 15 landed (5154a3e3, 1f6222b3, b7543278, 4e39ed4d, 70c4e045; captures 90827cc4): public
  `ScrollViewElement.UserScrolled` (question 28 (a)); Brief shows 0 blank columns after a track click, a thumb drag,
  autoscroll and a return from another view, at 60/400/3,000 files (before 4 of 4, 15–22 of 23, 111–139 of 182, 17 of
  21), every step equal to a full build. Questions 35 (the callback's scope is wider than asked: the wheel and list keys
  too) and 36 (Brief returns at the start, the old offset is not kept) asked. Guideline notes: a view that makes only
  what its offset shows builds on `UserScrolled`, only when the set in view changes; a new scroll view opens at 0 and
  can't take an offset before its first layout; `FlexGrow` on a horizontal ScrollView's content makes it ~1.7e38 px wide;
  `MarkDirty` from `OnAfterBuild` is dropped (Waiting). Every build step done; full suite started.
- 2026-11-11: the user answered questions 35 (keep `UserScrolled` wide) and 36 ((b): restore Brief's old position, step
  15b). An early full Windows suite runs first; 15b follows, then the full suite again.
- 2026-11-11: early full Windows suite on 48906631 (src as after step 15): `dotnet test HultUI.slnx -c Release` 30 projects,
  0 failures (Core 5,072, Headless 1,550, Junction 1,092 in 8 m 35 s, Vesper 919, Meridian 664, Aperture 362, Skia 387, Text
  293, Syntax 104, Linux bridge 104, Terminal.XTermNet 2,254). Step 15b spawned; the full suite runs again after it.
- 2026-11-11: round 10 step 15b landed (44b24450, 3a55498c; captures 786de641): a ScrollView keeps an offset set before
  its first layout and applies it then (no new API); Brief comes back where it was left (60 of 60 return cases at the
  offset and cursor left, 0 blank columns, all equal to a full build). Guideline notes: to reopen a view at a position,
  set the offset on the element the build makes and build its content for it in the same build; never compute a
  least-distance reveal from a width before layout; user-input paths never hold an offset.
- 2026-11-11: the user asked for new app releases after this round too (after the merge into main and green CI). The
  final full suite started.
- 2026-11-11: the user: .NET 11 has just been released; consider it for the next round. Recorded as Waiting
  dotnet-11-upgrade, to go first in round 11 (its own measured step before the survey).
- 2026-11-11: round 10 full suite on 810d802a (src as after step 15b): Windows `dotnet test HultUI.slnx -c Release` 30
  projects, 0 failures (Core 5,078, Headless 1,553, Junction 1,092 in 8 m, Vesper 929, Meridian 664, Aperture 362);
  Fedora `wsl-test.sh` 22 projects, 0 failures (Core 5,077 + 1, Headless 1,384 + 83, Vesper 911 + 20); docfx
  `--warningsAsErrors` 0 warnings, 0 errors. origin/main 1cca8178 is in the branch. The 27 idle MSBuild worker nodes left
  by the runs blocked the user's .NET 11 SDK install ("Files In Use: .NET Host"); `dotnet build-server shutdown` cleared
  them. Phase → release.
- 2026-11-11: round 10 merged into main as e58a3e8b (detached origin/main merge in this worktree, tree identical to the
  tested branch; origin/main 1cca8178 was in the branch, so the push gate held). Primary checkout fast-forwarded behind
  the guard; branch fast-forwarded to the merge and pushed. CI run 42924747474 queued. Release tags drafted for after
  green CI: junction-v1.25.0, vesper-v1.25.0, meridian-v1.8.0, aperture-v1.23.0, reel-v1.9.0 (mpv-natives-ci present).
- 2026-11-11: .NET 11 SDKs installed for round 11: the user on Windows (11.0.100); WSL Fedora 11.0.100 + .NET 10.0.15
  runtimes via Microsoft's script in /usr/local/share/dotnet (the user chose it over Fedora's RC3 package). Upgrade
  traps noted in Waiting dotnet-11-upgrade.
- 2026-11-11: CI run 42924747474 on e58a3e8b green: test, test-linux, docs, meridian-keyring (ubuntu-24.04, macos-15).
  Round 10 landed 16 kept steps (1–13, 13b, 15, 15b; 14 measured and declined) and its public additions the user
  approved (`ScrollViewElement.UserScrolled`; Meridian map rows read as list items). App releases cut on e58a3e8b (the
  user's request): junction-v1.25.0, vesper-v1.25.0, meridian-v1.8.0 (pushed first), aperture-v1.23.0, reel-v1.9.0;
  installer runs 42927197621, 42927198218, 42927198241, 42927201764, 42927202800 started.
- 2026-11-11: installers: junction-v1.25.0, vesper-v1.25.0, aperture-v1.23.0, reel-v1.9.0 green and released;
  meridian-v1.8.0's Windows test job failed on `HistoryTests.AnOlderSendFadesItsColours_NotItsRow` at 00:00:41 UTC (a
  midnight race in the test: `DateTimeOffset.Now` + `IsToday`; passed in CI on the same commit an hour earlier) →
  `gh run rerun --failed` once; the test fix is in Waiting.
- 2026-11-11: meridian-v1.8.0 green on the re-run (attempt 2: test, test-linux, installer) and released
  (Meridian-Setup-1.8.0.exe): all five app releases published. Round 10 landed 16 kept steps (1–13, 13b, 15, 15b; 14
  declined) in ~60 commits: two review objections fixed (a selected Button patched in place; kept rows held weakly),
  retention closed (views let go, the wheel latch), the Runner −98.6 % a run, typing that builds nothing in Junction and
  Aperture, TextArea cluster ends per row (−84 % a key with an emoji), Sync and the Discovery map with no build a key,
  Junction's view-only clicks and pane drags, a reader's focus lookups and renamed containers in place, Markdown loading
  only the grammars it reaches (−95 % kept), and bug fixes the user approved (Aperture Backspace, Brief's blank columns
  and return position, Sync's cursor reveal, Junction's sideways pan); public `ScrollViewElement.UserScrolled`. Round →
  11, Phase → upgrade then survey; the loop stops, and round 11 starts in a fresh context.

## Log, 2026-11-11 to 2026-11-12

- 2026-11-11: the user answered the open questions: 26 **yes** (a merged syntax theme to match VS Code) and 10 **yes**
  (`TokenizeDiff` public), both now Waiting items for round 11's build order (syntax-merged-theme,
  tokenize-diff-public); 33 **keep** (an unreadable request file stays counted in the Runner's rail). Only the live
  screen-reader check of menus stays open for the user.
- 2026-11-11: round 11 step 0, **dotnet-11-upgrade** (expert 4, one build agent, brief in this session's scratchpad
  `brief-r11u.md`): kept, 584d9126..26589122 (Landed). One `HultUITargetFramework` for 102 projects, a `global.json`
  (11.0.100) the workflows read, Fedora's `DOTNET_ROOT` from the dotnet on PATH; one .NET 11 JIT boxing regression
  found and fixed (40b3c332). Suite JIT 0/0, AOT 2 TextArea rows slower (+11…+15 %, mostly the SDK's ILCompiler; →
  Waiting), app walks geomean 1.000, start-up −3…−5 ms, working set flat. Tests: Windows 30 and Fedora 22 projects green
  apart from Meridian's stalled-timeout flake (both Windows full runs; → Waiting, fix before the release). CI must still
  confirm the macOS keyring job, setup-dotnet reading global.json, docfx on an ubuntu runner with only .NET 11, and the
  installers' publish paths (at the round's release). Phase → survey.
- 2026-11-11: round 11 survey started (session ec6d577c, the same fresh context as step 0). Main has not moved
  (origin/main e58a3e8b is in the branch). Moved to the archive by a checked script (every moved line found there,
  nothing lost): round 9's 18 Landed rows, round 10's build order with its closed-from-Waiting note, round 10's
  answered questions 27–36 with round 9's 26 and the earlier 10, and round 9's log (2026-11-08 to 2026-11-09). The
  eight experts run in their own worktrees at 9d82b6af on .NET 11; common brief `brief-r11-survey.md` in this
  session's scratchpad, probes in its `r11-<area>\` folders. Each re-ranks its Waiting items; experts 4 and 5 take
  dotnet11-aot-textarea-long-document, expert 4 also meridian-stalled-timeout-early and a sweep for other .NET 11
  tier-1 JIT allocations.
- 2026-11-11: round 11 survey done (reports fcf631e6..96dafcc5, `17-reports/r11-*`, ~1 h): painting and GL/Vulkan
  satisfied. Review objections: cda5e66b (ILCompiler 11 lost the devirtualization of `Dictionary.AlternateLookup`'s
  comparer — found by experts 4 and 5 apart; the whole AOT TextArea regression) and 20a35489 (an off-screen item's new
  label never reaches a reader). Round 10 helped the apps (69 walks geomean 0.674, −98 % KB a key). Merged into a
  12-step build order (one owner each; virtuallist-selection-relayout split into a framework measure fix, step 4, and
  an app selection change, step 7), 12 Waiting items closed, questions 37–45 asked. The ledger's AOT note was corrected
  twice on the way (the "SDK share" was a .NET 10 servicing artefact, then the cause found). Phase → build.
- 2026-11-11: round 11 step 1 landed (5e439ac8, 187e981b; captures 297ccb22; declined 526e5da2): the word shape cache
  has its own table (NativeAOT 11's lost devirtualization of `AlternateLookup` worked around) and the itemizer skips
  the category lookup below U+0300. AOT long document 3.924 → 2.657 ms (−32 %, below .NET 10), wrapped resize −29 %,
  rich text open −23 %; JIT −20…−21 %; 0 rows slower. For PERFORMANCE.md: `Dictionary.AlternateLookup` with a custom
  comparer is not devirtualized on NativeAOT 11 (2 interface dispatches a lookup); a per-call cache in front of a
  cheap bitset behind one interface call cost more than the call. Next: step 3 (step 2 waits for question 38).
- 2026-11-11: round 11 step 3 landed (a3a3742e, 5ecf5835, c77ba234, 1e9258d9; tests and Meridian's History clock): the
  stalled-timeout bound allows one timer-clock step, the UiTests' GPU image leak is closed and named, the placement
  tests read work areas per-monitor aware, History runs on the app clock with tests at noon. Full Windows suite 0
  failed; Fedora 0 failed apart from a pre-existing Meridian font test (Waiting). Memory ci-red-findings updated.
  Next: step 4 (step 2 still waits for question 38).
- 2026-11-11: round 11 step 4 landed (7d46f48a audit, e40b7d83 change; captures d225ec80): a scroll column measured at
  a forced height reuses its unforced measurement; Meridian map click MeasureSize −72 % and −16…−19 % time; Junction
  commit Down 85.5 → 17.3 measure calls. The layout audit is now committed (`HULTUI_LAYOUT_AUDIT`), with padding,
  border and margin. For the guidelines: prove a layout change with the audit against a run with the change off.
  Next: step 5 (steps 2, 6, 7 and 10 wait for questions 38–41).
- 2026-11-11: the user answered questions 37–45: 37–41 as recommended (one guarded F16 diagnostic run; tell a reader
  an off-screen label change; keep Meridian's last 4 views; map selection images first, then a public per-side
  `RowHighlight` border; document the OnAfterBuild drop), 42 skip Typst, 43 file nothing upstream, 44 install clang
  and lld in WSL Fedora for the AT-SPI AOT check, 45 fix the find bar count if it reproduces. Steps 13 (F16
  diagnostic) and 14 (AT-SPI AOT) added. Order after step 5: 2, 6, 7, 8, 9, 10, 11, 12, 13, 14.
- 2026-11-11: round 11 step 5 landed (81bda29a, 99a9915d, 1c7abb1b, ec5cd528; captures 306a8627): Aperture's cursor
  card, Meridian's three History refs and Vesper's thumbnail lists let go of the view left (−264…−317 KB, −18…−29 % of
  those retained sets; no holder left on 11 switches). Next: step 2.
- 2026-11-11: round 11 step 2 landed (6aebcfd6; captures 43a306c6): a reader hears an item-rows list item's new label
  when its row is off screen (stale 90 → 0 frames; audit STALE 1 → 0). Lead for the next survey: an item added past
  the end off screen (Waiting). Next: step 6.
- 2026-11-11: round 11 step 6 landed (9c584d26; captures 2e42a707): Meridian keeps its last 4 finished response
  bodies; switching back to a big HTML tab 51,144 → 249 KB on all threads and 0 GCs, and the first frame is the
  coloured body. Images sent to the user. Next: step 7 (images first, then the per-side `RowHighlight` border).
- 2026-11-11: round 11 step 7 landed (9b4d0037, 116ffda3; captures 509677e7): public `RowHighlight.BorderThickness`;
  Meridian's map list draws its selection with today's look (images byte-identical, so none sent): −28 % KB a click,
  −11…−12 % click time, 0 rows made. Next: step 8 (merged syntax theme, with images).
- 2026-11-11: the user: the next survey also measures with real windows (headless hides work a real window does) and
  favours the real apps over synthetic rows. Written into the brief: "Real apps first" under What counts, "Real
  windows too" under Phase `survey`, and the merge ranks by expected win in the real apps.
- 2026-11-11: round 11 step 8 landed (dfe03789; captures 4b301fe7): one merged theme, so Dark+ and Light+ colour
  exactly as VS Code over round 9's 1.76 M-line corpus (974k lines each → 0 differ); no golden changed; images sent.
  The agent left a `find.exe` (PID 63688) holding a core; its Stop-Process was denied, so it is the user's to end
  (asked). Next: step 9.
- 2026-11-11: the user ended the stray `find.exe` (PID 63688) left by step 8's agent; the core is free again.
- 2026-11-11: round 11 step 9 landed (cdd81053): `TokenizeDiff`, `LineRange` and `TokenizedDiff` public, the clock
  optional, ranges checked; Junction's friend-assembly line gone. Steps 10 and 12 (both expert 6, both the dropped
  rebuild) go to one agent as separate commits.
- 2026-11-11: round 11 steps 10 and 12 landed (c79430fd, b1efe29b; 28766d66, captures 27ad0ce6): the dropped rebuild
  documented and Vesper's dead retry gone; the find bar's stale count reproduced in Junction and Meridian and fixed in
  FindBar (no build added). Next: step 11.
- 2026-11-11: round 11 step 11 landed (77950ef4; captures 29eee198): two suite rows for a list cursor that opens a
  document whose text lands a frame later, with an in-hand twin (the second build ≈ 0.47 ms and 30.5 KB a key). Next:
  step 13 (one guarded F16 held-drag diagnostic; dotnet-dump 9.0 is already a global tool).
- 2026-11-12: round 11 step 13 (no commit): the one approved F16 held-drag re-run did not stall (clean on the 4K at
  120 Hz; the survey's stall was on the 1440p at 200 Hz). Back to Waiting; another run needs the user's approval.
  Next: step 14.
- 2026-11-12: round 11 step 14 (no commit): AT-SPI on NativeAOT in WSL Fedora (clang and lld installed, as approved;
  dnf also upgraded glibc and the gcc runtime libraries to match): AOT allocates 3–15 B less a signal than JIT, the
  bridge works, no warnings, no candidate. All build steps done; the full suite runs next.
- 2026-11-12: round 11 full suite on f5a63dba (src as after step 14): Windows `dotnet test HultUI.slnx -c Release` 30
  projects, 0 failures (Core 5,084, Headless 1,559, Junction 1,093 in 9 m, Vesper 931, Meridian 676, Aperture 363,
  Syntax 121, Reel 51, Fluent 34; UiTests 25 + 100 skipped, gate off); Fedora `wsl-test.sh` 22 projects, 0 failures
  (Core 5,083 + 1, Headless 1,390 + 83, Vesper 913 + 20); docfx `--warningsAsErrors` 0 warnings, 0 errors. origin/main
  e58a3e8b is in the branch. Phase → release.
- 2026-11-12: round 11 merged into main as 21855d20 (detached origin/main merge in this worktree, tree identical to the
  tested branch; origin/main e58a3e8b was in the branch, so the push gate held). Primary checkout fast-forwarded behind
  the guard; branch reset to the merge and pushed. CI run 43121085428 started (the first on .NET 11).
- 2026-11-12: CI run 43121085428 on 21855d20 green: test (~21 min), test-linux, docs, meridian-keyring (ubuntu-24.04,
  macos-15) — the first CI on .NET 11. Round 11 landed the .NET 11 upgrade (step 0) and 13 build steps (1–12, 14
  measured; 13 a clean diagnostic): AOT text lookups −32 % (below .NET 10), a reader told off-screen item labels,
  clock and order test fixes, a scroll column measured once per width (map click −16…−19 %), views let go (Aperture,
  Meridian, Vesper), Meridian's kept response bodies (51 MB → 0.25 MB a switch back), the map list drawing its
  selection (public `RowHighlight.BorderThickness`), the merged syntax theme (Dark+/Light+ = VS Code), public
  `TokenizeDiff`, the dropped-rebuild rule documented, the find bar's stale count fixed, two document-switch suite
  rows; the layout audit committed (`HULTUI_LAYOUT_AUDIT`). Round → 12, Phase → survey; the loop stops, and round 12
  starts in a fresh context.

## Log, 2026-11-12, round 12

- 2026-11-12: round 12 survey started in a fresh context (session 0bab04ae). Main has not moved (origin/main 21855d20
  is in the branch). Moved to the archive by a checked script (`archive_r12.py`; every moved line found there, nothing
  lost): round 10's 16 Landed rows, round 11's build order with its closed-from-Waiting note, round 11's answered
  questions 37–45, and round 10's 161 log lines (2026-11-09 to its release on 2026-11-11). Housekeeping item closed:
  the VS collector service is stopped and step 14 deleted the WSL probe folders. Attached now: one monitor, the 1440p
  (the 4K is unplugged). The eight experts survey round 11's build, 96dafcc5..21855d20 (50 commits, one merge: round
  11's own into main), in their own worktrees on this commit, in real windows too (the brief's "Real windows too").
- 2026-11-12: round 12 survey done (reports 95c4df5b..bbb2f8be, `17-reports/r12-*`, ~70 min). Layout, painting, GL/Vulkan
  and .NET runtime satisfied; text, reactivity, accessibility and apps not. No review objection: round 11 helped the
  real apps (67 AOT walks geomean 0.964). Real windows: ~95 guarded launches under the desktop lock, 0 foreground
  takes, 0 driver events, 0 screen reads; expert 8's shared AOT publishes in `r12-apps\aot\`. What only the real windows
  showed: Junction's watcher builds its chrome 10 times an event; its commit file walk draws 2 frames a key and pays
  40 % of its UI bytes to the UIA bridge; each raised UIA event costs 13 provider calls + 13 QIs on the UI thread, and
  a resize raises bounds for every moved element; no UIA client ever asked for a root; the Vulkan apps wake ~207/s at
  rest (~96 from the F16 swapchain's driver thread) and keep +50 MB after the first F16 resize. Merged into a 6-step
  build order (one owner each; the second-frame lead and the width-follow candidate folded into step 1; experts 4's
  and 8's bridge leads into step 3), 6 Waiting items closed, questions 46–50 asked (47, 48 shape step 3; 49 step 5; 46
  step 6). For PERFORMANCE.md: make resize steps on the window's own thread (another thread's `SetWindowPos` doubles
  grow frames); FrameLog counts 0 frames inside a live resize (measure resizes with all-thread bytes);
  `HULTUI_TRACE` adds 55–59 MB of working set; headless walks overcount timer-posted "if still loading" rebuilds and a
  headless clock overstates held-key costs; SDL ignores keys posted to an unfocused window (mouse moves are taken);
  OBS's `graphics-hook64.dll` is an implicit Vulkan layer on this machine. Round 13's survey reviews round 12's build,
  bbb2f8be..(round 12's release). Phase → build.
- 2026-11-12: round 12 step 1 landed (8ac198f1, a6ed812b; captures 085df951): two causes of Junction's second frame.
  The hover settle after a build asked for a frame though nothing drew hover (the OS cursor rests in the window; a
  headless host has no pointer, so it never showed); now only when a handler ran or a `HoverHighlight` row changed.
  The resize gives the diff's pan its width before layout. Real window: commit walk 2.00 → 1.00 frames a key and
  −29…−33 % UI time a key; size changes 2.11 → 1.11 frames. Question 51 (a public after-layout hook) asked; lead
  hover-move-frames-nothing-shows to Waiting. For PERFORMANCE.md: a real pointer resting over the window makes every
  rebuild re-hit hover; test frame counts with a pointer. Next: step 2.
- 2026-11-12: the user answered questions 46–51 with the recommendations: 46 the measured floor (step 6), 47 yes (step
  3 (b)), 48 yes (step 3 (c)), 50 not yet (after a live reader check; Waiting), 51 only if another app needs it
  (Waiting); and 49 **yes**: Aperture and Reel use the HDR (F16) swapchain only while an HDR video is playing (step 5).
- 2026-11-12: round 12 step 2 landed (6f1fe2e9, 6dc5be30, b34f0250; captures 1cf6886f): Junction's watcher event builds
  the view only and an unchanged repo no chrome (−29…−53 % UI KB an event); a working-tree event re-reads no log, refs or
  remotes (git runs 14 → 2, all-thread KB −95 % in History; the real window 4,502 → 236 KB); Meridian's tab switch and
  send build no title bar or rail (−15…−19 %). The watcher also sees HEAD/config/packed-refs lock renames it missed.
  meridian-send-markdirty closed (in (b)). For PERFORMANCE.md: key each load on what can change it; a reload that finds
  the same hands back what is shown. Next: step 3.
- 2026-11-12: round 12 step 3 landed (aa6b1b29, a80941fd, da84f4a9; DECISIONS.md 5fabe36b; captures 93ae7ee6): UIA
  wrappers for list items made only when asked for (Junction commit walk −12 % UI KB a key; the walk itself is what a
  reader gets and stays); a live resize tells bounds once it rests (a real 16 ms-paced drag: BoundingRect raises −74…−91 %,
  provider calls −64…−91 %); an item appended below the window is told. 117 event-stream scenarios identical, audit 0
  STALE. For PERFORMANCE.md: drive live-resize work with drag-paced steps (16 ms; steps 100 ms apart are each a rest);
  per-launch frame-time sums vary widely in real windows, trust bytes and counts. Next: step 4.
- 2026-11-12: round 12 step 4 landed (2846433e, d84cc784; captures 227d0b19; DECISIONS.md 26c86ed7): a struct table in
  front of font fallback (a hit 86 → 5 ns; CJK prefix pass −33 %) and cut CJK words read off their run where HarfBuzz
  says the cut is safe (resize to 1000 px −12 % headless, −15 % real window; HarfBuzz calls −20 %); every corpus
  bit-identical (0 of 1.34 M CJK widths differ). For PERFORMANCE.md: rank on AOT (a JIT micro-probe overstated the
  per-hit saving ~5×); real-window resize frames run inside the size message, outside `Window.Performance`'s timer (use
  UI-thread cycles); a cache in front of a lookup must not slow its hits. Next: step 5.
- 2026-11-12: round 12 step 5 landed (f228357a; captures 4c3de7a3): Aperture and Reel draw through 8-bit unless an HDR
  video is on screen (the video's own PQ/HLG transfer decides; paused keeps F16): rest wakes −45 % (212/215 → 116 a
  second), DXGI local −70 %, private −42 MB, nothing kept after a resize; the HDR frame after the switch is
  pixel-identical to always-F16. Images sent to the user (chrome white/background/accent identical; a card surface 3
  levels darker on 8-bit, as GL blends). The 4K at 150 % is attached again. For PERFORMANCE.md: read a picture's range
  from the source, never from the target. Next: step 6.
- 2026-11-12: round 12 step 6 landed (ee0d144b): Meridian's editor floor is the measured sub-tab strip where wider
  (Windows unchanged at 448 / 1320 px; Fedora 466 / 1338); NarrowEditorLayoutTests passes on Fedora. For PERFORMANCE.md
  (testing): app tests that write a font-dependent number should read it from the app. All six build steps done; the
  full suite runs next (`fullsuite-r12.sh`).
- 2026-11-12: round 12 full suite on 25ee8474 (src as after step 6): Windows `dotnet test HultUI.slnx -c Release` 30
  projects, 0 failures (Core 5,085, Headless 1,572, Junction 1,099, Vesper 931, Meridian 678, Aperture 363, Rendering.Skia
  405, Text 302, Syntax 121, Media 87, Reel 51, Fluent 34; UiTests 25 + 101 skipped, gate off); Fedora `wsl-test.sh` 22
  projects, 0 failures (Core 5,084 + 1, Headless 1,398 + 88, Vesper 913 + 20); docfx `--warningsAsErrors` 0 warnings, 0
  errors (~13 min, `fullsuite-r12.sh`). Phase → release.
- 2026-11-12: round 12 merged into main as a355122d (detached origin/main merge in this worktree, tree identical to the
  tested branch; origin/main 21855d20 was in the branch and had not moved, so the push gate held). Primary checkout
  fast-forwarded behind the guard; branch reset to the merge and pushed. CI on a355122d next.
- 2026-11-12: CI run 43269911874 on a355122d: attempt 1 red — the Windows test job failed
  `HighlighterConcurrencyTests.ACancelledTokenizeStopsAndTheNextOneRuns` (the tokenize ran on 387 ms after its cancel,
  bound 1,078 / 4 = 269 ms; the macOS keyring job cancelled with it); round 12 changed no Syntax file and the full local
  suite passed it, so `gh run rerun --failed` once: attempt 2 green (test, test-linux, docs, meridian-keyring on
  ubuntu-24.04 and macos-15). A 2-core-runner timing flake; memory `ci-red-findings` updated. Round 12 landed six steps in
  ~25 commits, measured in real windows as well as headless: Junction draws one frame a key and per size change (the
  hover settle after a build, the diff pan's width before layout; −29…−33 % UI time a key), its watcher builds no chrome
  for an unchanged repo and re-reads no log or refs for a working-tree change (−95 % all-thread bytes an event),
  Meridian's tab switch and send build no title bar or rail (−15…−19 %), UIA wrappers made on demand and a live resize
  telling bounds once it rests (−74…−91 % raises a drag), off-screen appends told to a reader, a font fallback table and
  CJK cuts read off their run (CJK resize −15 % in a real window), Aperture and Reel on 8-bit until an HDR video is on
  screen (rest wakes −45 %, GPU memory −70 %), and Meridian's measured editor floor. Round → 13, Phase → survey; the loop
  stops, and round 13 starts in a fresh context.
- 2026-11-12: the user asked for app releases after round 12: junction-v1.26.0, vesper-v1.26.0, meridian-v1.9.0,
  aperture-v1.24.0, reel-v1.10.0 cut on a355122d (CI green), pushed 3 + 2 (annotated, messages from files). The first
  installer runs on .NET 11's publish paths: Vesper, Meridian, Aperture and Reel green on the first attempt and
  published; Junction's Windows test job failed `HultUI.Headless.Tests.SingleInstanceTests.ABurstOfLaunches_AllArrive`
  (PumpUntil 15 s; no SingleInstance change since e58a3e8b; passed in CI on the same commit) → `gh run rerun --failed`
  once: green, Junction-Setup-1.26.0.exe published. Memory `ci-red-findings` and `release-tagging` updated.

## Log, 2026-11-12 to 2026-11-13, round 13

- 2026-11-12: round 13 survey started in a fresh context (session 17c11f5e; usage 22 % weekly). Main has not moved
  (origin/main a355122d is in the branch). Moved to the archive by a checked script (`archive_r13.py`; every moved line
  found there, nothing lost): round 11's 15 Landed rows, round 12's build order with its closed-from-Waiting note, round
  12's answered questions 46–51, and round 11's 100 log lines (2026-11-11 to its release on 2026-11-12). Both monitors
  are attached (the 4K at 150 % primary, the 1440p to its left). The eight experts survey round 12's build,
  bbb2f8be..a355122d (29 commits, one merge: round 12's own into main), in their own worktrees on this commit, in real
  windows too.
- 2026-11-13: round 13 survey done (reports 6a0fe3fc..20fe770f, `17-reports/r13-*`, ~75 min). .NET runtime satisfied;
  the other seven not. Review objections: b34f0250 (a reftable repository's ref moves read as working-tree events, so
  Junction stays stale after an outside checkout; correctness) → step 1; 26c86ed7's DECISIONS.md note (measured on a
  generated fixture only) → step 3; 6f1fe2e9 and b34f0250 +0.8 KB a Junction build (below the bar) → step 4 (c). Round
  12 helped the real apps (67 walks geomean 1.003 headless; commit walk 1.00 frame a key from 2.00, Vesper navigation
  1.30 from 2.37, Vulkan rest 110–118 wakes a second from 207). Real windows: ~104 guarded launches in ~23 holds of
  `Global\HultUI-r13-desktop`, 0 foreground takes by the apps, 0 driver events, 0 screen reads. One disturbance: expert
  2's first batch dot-sourced `driver.ps1.inc` (not a .ps1 name), so the shell opened it in Visual Studio on the user's
  desktop; the user closed it, the batch failed before any window, and the helper is now `driver.inc.ps1`, checked
  before the lock is taken (my Stop-Process of the waiting batch was refused by the permission check). Merged into an
  8-step build order (one owner each; expert 2's stencil purge and expert 3's mpv wait in one Vulkan step; expert 8's
  `SummaryFor` objection into expert 6's step 4; expert 8's Vesper bridge lead into expert 7's step 5), 7 Waiting items
  closed, 4 added, questions 52–54 asked. For PERFORMANCE.md: an NVIDIA Vulkan device runs four polling threads and
  holds 1 ms timer resolution for its life (a Vulkan app rests at ~112 wakes a second here, a GL app at ~10); SDL holds
  1 ms for the app's life, so exclude probe threads from wake counts (a Sleep(5) loop wakes 170 a second at 1 ms); a
  Vulkan window keeps a stencil for each size it drew at; posted mouse moves count only while the real cursor is inside
  the window; mind the logical width (a 1,440 px window at 150 % is 960 logical); rank text work on real text, not
  generated characters; dot-source only `.ps1` files. Round 14's survey reviews round 13's build, 20fe770f..(round 13's
  release). Phase → build.
- 2026-11-13: round 13 step 1 landed (8d8c4993, 751cde83; captures aeba0d12): Junction's watcher hears a reftable
  repository's refs move (the objection to b34f0250: reftable ref moves heard 5/29 → 29/29, 0 regressions over 53 git
  operations on both backends, headless 7 of 9 outside operations stale → 0), and a ref's lock file alone is a
  working-tree event (a no-op fetch in a real window 14 → 2 git runs, 4,455 → 171 KB on all threads; the toolbar Fetch
  −18 % UI, −28 % all threads). step-ab 0/0 JIT and AOT. For PERFORMANCE.md: many git commands take a ref's lock even
  when they change nothing, so a lock event alone is not a ref move; a no-op reflog move on a detached HEAD only touches
  `.git/HEAD.lock`, which no watcher hears (as before). Next: step 2.
- 2026-11-13: round 13 step 2 landed (b0afee8b; captures 66dc7a48): a pointer move whose hover change nothing draws asks
  for no frame. Headless sweeps −55…−75 % frames (frames that only redrew what was on screen 191 → 2 in Junction); real
  windows Junction −43…−49 % UI-thread cycles a sweep (diff 42 → 3 frames), Vesper −63 %, Meridian −17…−24 %; 0 stale
  over 2,304 checked moves; step-ab 0 slower, the tooltip-delay row −49 %. Junction's
  `ReviewTests.AReplyAndAResolveGoToTheThread` timed out once under suite load (passes alone): watch at the full suite.
  For PERFORMANCE.md: an element that draws from its own `IsHovered` gets no frame on a move, so use `.OnHover` or an
  enter/leave handler; the in-hold idle gate (10 s quiet, 1 min timeout) often fails on this desktop, which idles near
  10 % CPU. Next: step 3.
- 2026-11-13: round 13 step 3 landed (f72732d6; captures 5e509cda; DECISIONS.md 99eed5e5): a CJK word a prefix table
  cuts short is read off cuts made once. On the real Chinese README at 960 logical px a drag 88.6 → 2.0 MB and −48 %
  UI-thread time headless (real window −45 %, 291,890 → 2,453 HarfBuzz calls); Japanese 1000 px −9 %; elsewhere times
  within ±2 % and calls −46…−73 %. Kept with one measured cost: on Chinese the first width that wraps a line +13 %
  headless / +9 % real window (+290 KB) and opening +4 %, once a document. Corpora and goldens unchanged; step-ab 0
  slower but one AOT noise row. For PERFORMANCE.md: check a cache-dependent text change on a document twice the cache's
  size (where it can turn into a loss); time a resize's own frame, not the settle after it (single-frame headless phases
  swing ±7 ms on GC placement). Next: step 4.
- 2026-11-13: round 13 step 4 landed (ff40e46b, 8d83cb63, 7c77cbca; captures b121275b): a Junction watcher event builds
  the view only for a load it re-keys (a save in another repo 2 → 1 builds and frames, a touch 1 → 0; empty builds 16 →
  4 a launch), `SummaryFor` makes its closures only when the key moved (History Down −8.7 % a key), and the app's own
  action is not heard back (`GitWatcher.Forget()` when `RefreshAll` starts: a checkout −30 % UI, −38 % all threads, 28 →
  17 git runs in a real window). step-ab 0/0. For PERFORMANCE.md: what a build reads from disk without a load must be
  checked by the event handler; an app that watches its own writes should forget what was heard when its own full reload
  starts, not pause the watcher or read a fingerprint. Next: step 6 before 5, so question 52 can be answered first.
- 2026-11-13: round 13 step 6 landed (4059ceef, e6859a9d; captures ead08f18): a Vulkan window frees the stencils of
  sizes it no longer shows once its size has rested (Aperture after 18 size changes: stencils 21.8 → 2.8 MB, Skia budget
  −66 %, DXGI local −21 MB, private −20…−37 MB; the purge ~1.2 ms, its re-uploads +0.3 ms over 28 frames), and mpv's
  event thread waits with no timeout (a paused player's own wakes 2.4 → 0 a second). (c), the chained HDR → SDR switch,
  not attempted: back to Waiting. step-ab 0 slower. For PERFORMANCE.md: a probe that wraps the platform loses SDL-only
  loop deadlines (a purge or display-colour poll never wakes it); `TotalProcessorTime` moves in 15.6 ms steps, time the
  UI thread with `QueryThreadCycleTime`. Next: step 7.
- 2026-11-13: round 13 step 7 landed (ebe605a8; captures 8ea2403a): Vesper's wrapped viewer and diff get their body
  width before the build on a resize: 2 → 1 frames and builds a step, −17…−18 % KB, real window −14…−15 % UI-thread
  time; settled frames byte-identical, and the first frame after a size change no longer shows stale heights. step-ab
  0/0. For PERFORMANCE.md: anything a build measures at a laid-out width (wrapped row heights handed to a virtual list)
  should get the led width too, or each size change builds and draws twice. Next: step 5 (b) (5 (a) waits for question
  52).
- 2026-11-13: round 13 step 5 (b) measured, nothing cut (DECISIONS.md 5b9aa58a): in a real window the bridge's share of
  a Vesper navigation (31–34 % of the frame phases; 0.59–0.62 ms of 2.38 ms on the UI thread) is ~75–80 % raises, each
  13 provider calls and 13 QIs that are UI Automation's own work (our answers < 2 µs of a ~14 µs raise); every event
  concerns an element a reader can still reach. Lead vesper-enter-two-frames to Waiting. Every build step left needs the
  user (questions 52–54): asked; the full suite runs meanwhile. For PERFORMANCE.md: with a UIA listener running each
  Name, bounds, structure or focus event costs ~9 µs CPU, IsSelected one call; a list keyed by index renames every row
  it keeps when its contents swap (one raise a row).
- 2026-11-13: the user answered questions 52–54 with the recommendations: 52 option 2 (`InvalidateRows` keeps labels by
  default; Meridian passes a new label delegate at a day change; step 5 (a)), 53 build it, the step asking for a few
  minutes with Steam closed (step 8), 54 document it (HDR.md f86cb3c8, step 6 (d), written by the orchestrator; its
  commit message also claims these ledger lines, which landed in the next commit). Full suite on a38838c0
  (`fullsuite-r13.sh`, ~15 min): Windows `dotnet test HultUI.slnx -c Release` 30 projects, 0 failures (Core 5,085,
  Headless 1,577, Junction 1,111 in 10 m, Vesper 934, Meridian 678, Aperture 363, Rendering.Skia 416, Text 302, Reel 51,
  Fluent 34; UiTests 25 + 102 skipped, gate off); Fedora `wsl-test.sh` 22 projects, 0 failures (Core 5,084 + 1,
  Headless 1,403 + 88, Vesper 916 + 20); docfx `--warningsAsErrors` 0 warnings. It runs again after steps 5 (a) and 8.
- 2026-11-13: round 13 step 5 (a) landed (c9c675e4, 18071252, 50d83282; captures 4b696fb1): a list's `InvalidateRows`
  (and a theme or scale change) keeps its items' reader labels; Meridian's History and Vesper's Find results pass a new
  label delegate when the state their labels read changes. Junction start with the bridge on −28 % UI KB in a real
  window, a History row-shape change −217 KB; a client reads the same names; 117 event streams identical; step-ab 0/0.
  The audit found 10 STALE in Headless `MiddleClickAutoScrollTests` (a click handler added to a mounted box): RIDE in
  the survey's audit, so most likely uncovered by step 2 (a hover move that drew nothing used to carry the walk) → step
  5 (c) before the release. For PERFORMANCE.md: a label must read only its item, or the app passes a new delegate when
  the other state changes; when a framework contract changes, grep every delegate for state it reads beyond the item;
  real-window runs should log the window's DPI and the attached monitors (the 4K was absent for this step's hour).
- 2026-11-13: round 13 step 5 (c) landed (6ac6a675; captures acb63d50): a click handler added to a mounted box (or a
  rebuild dropping its last one) is told to a reader by the next frame; the audit's STALE 10 → 0 across the 7 suites.
  Step 2 only exposed it (its old hover frame walked nothing; the audit skips dirty frames); no real app attaches a
  handler to a live element. Fallbacks 10 → 11 (a Junction GitLab test, a different one each run: watch). step-ab 0
  slower but one JIT drift row. For PERFORMANCE.md (testing): an audit that looks only at clean frames can be moved by a
  change in which frames are drawn; bisect it before blaming the change. Next: step 8.
- 2026-11-13: round 13 step 8 landed (d72b43b9; captures 68fac1ce): SDL's 1 ms timer is held only while the loop paces a
  wait shorter than 32 ms. The step paused once for the user ("NEED THE USER": Steam held 1 ms machine-wide, ~20,800
  interrupts a second); the user closed Steam, and with it closed the machine read 15.625 ms with no app, 1 ms with the
  old Junction at rest and 15.625 ms with the new one; animating it is 1 ms and back within 6.5 s. Own wakes and frame
  pacing unchanged; owned deadlines at rest on GL ~10 ms later (≤ 15.05 ms). Steam may be reopened. The 4K came back
  mid-run as the primary display with the 1440p at 120 Hz. For PERFORMANCE.md: a probe thread or a windowless process
  does not show the process's timer resolution (Windows ignores timer requests from a process with no visible window
  after a few seconds); read whether the machine's clock was raised with NtQueryTimerResolution with Steam closed, not
  an interrupt count. All eight build steps done (5 (b) measured with nothing to cut; 6 (c) back to Waiting); the full
  suite runs next.
- 2026-11-13: round 13 full suite on 8484de5f (`fullsuite-r13.sh`, ~12 min): Windows `dotnet test HultUI.slnx -c
  Release` 30 projects, 0 failures (Core 5,085, Headless 1,584, Junction 1,112, Vesper 935, Meridian 679, Aperture 363,
  Rendering.Skia 416, Text 302, Platform.SDL3 64, Reel 51, Fluent 34; UiTests 25 + 102 skipped, gate off); Fedora
  `wsl-test.sh` 22 projects, 0 failures (Core 5,084 + 1, Headless 1,410 + 88, Vesper 917 + 20); docfx
  `--warningsAsErrors` 0 warnings, 0 errors. origin/main a355122d is in the branch. The user asked for app releases
  after this round's release. Phase → release.
- 2026-11-13: round 13 merged into main as 88f2f69d (detached origin/main merge in this worktree, tree identical to the
  tested branch; origin/main a355122d was in the branch and had not moved, so the push gate held). Primary checkout
  fast-forwarded behind the guard; branch reset to the merge and pushed. CI run 43481808112 on 88f2f69d next; then the
  app releases.
- 2026-11-13: CI run 43481808112 on 88f2f69d red: test-linux, docs and meridian-keyring (ubuntu, macOS) green; the
  Windows test job failed (a) `TimerResolutionHintTests.AWakeBeforeTheHoldIsOut_KeepsOneMillisecond` (step 8's new test,
  expected "1", got "0": the 1 s hold ran out on a slow 2-core runner — a wall-clock test) and (b) 15 of Junction's
  GitLab `ReviewTests` in a row, each `PumpUntil` 20 s with the review never coming up (round 12's CI passed them; two
  round 13 build steps saw one time out once locally under load). Not a known flake: the failed job re-run once (attempt
  2) for data, and a CI-fix agent reproduces both under CI-like conditions (2 cores, loaded), bisects round 13's
  suspects and fixes the causes on the branch. Main is red until the fix lands; app releases wait for green.
- 2026-11-13: CI attempt 2 on 88f2f69d (failed job re-run): the same 15 Junction GitLab `ReviewTests` failed again in
  the same order (deterministic on the hosted runner); the step 8 timer test passed (a timing flake). Passed to the
  CI-fix agent.
- 2026-11-13: round 13 CI fixes landed (05b0e383, c55ee137; captures 36b8dd9c; CI-fix agent, brief `brief-r13ci.md`).
  (a) The step 8 timer test was a wall-clock race (a wake 200 ms in had to beat the 1 s hold on Stopwatch; a runner
  stalling the process ~800 ms lost it): `SdlTimerResolution` reads an injected `TimeProvider` (internal; the public
  constructors pass `TimeProvider.System`), the tests drive a manual clock; the old test failed 5 of 5 here while a
  script suspended the testhost 1.1 s at a time (CPU burners did not reproduce it), after 10 of 10 under the stalls and
  20 of 20 on 2 cores. (b) ReviewTests: `Hosted` asked for the review once the history showed, but the summary holding
  the remotes could still be loading, so `LoadReview` failed at once ("not on GitLab"); folders the setup made report a
  change the first time git lists them, the watcher reloads 300 ms after start, and since 751cde83 that event is a
  working-tree change that restarts the summary but not the log — on a slow 2-core runner the first summary is always
  overtaken. Fix in the test only: `TempRepo.Settle()` lists the setup's folders before the app opens (as `CopyTree`
  already does for copies), and the wait also needs the GitLab mark; 751cde83's rule kept; the app is unaffected (every
  way into a review sits behind a loaded merge request, and a landed summary keeps its value through reloads). Repro:
  ReviewTests alone held to 2 cores (affinity 0x3) failed 4–6 of 17 a run; bisect landed on 751cde83 at once (its rule
  reversed: 0 of 34); after: 170 of 170 under 2 cores with Headless.Tests beside. Here `NtQueryTimerResolution` read
  15.625 ms (Steam not running). Windows `dotnet test HultUI.slnx -c Release` 30 projects pass (SDL3 64, Headless 1,584,
  Junction 1,112); Fedora `wsl-test.sh` 22 projects 0 failures (SDL3 55 + 5, Headless 1,410 + 88, Vesper 917 + 20);
  docfx 0 warnings. step-ab (46705a64) 1 pair: JIT one row slower, AOT one faster, opposite ways on rows the change does
  not reach (noise), no allocKB moved. For memory `ci-red-findings`: a test class red every time on CI from a watcher
  change plus a test that asked for the review before the summary landed — 2-core affinity alone reproduces it;
  wall-clock races reproduce by suspending your own testhost (`NtSuspendProcess`, `scratchpad\r13ci\stall.ps1`), not with
  CPU burners; one Headless test failed once in 10 runs beside ReviewTests as load (name not captured).
- 2026-11-13: round 13's CI fixes merged into main as de1206f5 (detached origin/main merge, tree identical, push gate
  held; primary fast-forwarded; branch moved to the merge and pushed). CI run 43499639788: test-linux, docs and
  meridian-keyring green; Windows test: Junction 1,112 all pass (the ReviewTests fixed), but
  `SdlWindowingPlatformTests.AWakeThePumpTookItself_LeavesTheNextWakeToEndAWait` failed once ("a wait woken 50 ms in ran
  2456 ms", bound < 1,500). That path is unchanged by step 8 when no short wait came before (no hold, one
  `SDL_WaitEventTimeout`), so most likely a runner stall like the timer test's; the failed job re-run once to tell.
- 2026-11-13: CI run 43499639788 on de1206f5 green on attempt 2 (test, test-linux, docs, meridian-keyring on
  ubuntu-24.04 and macos-15); attempt 1's Windows test job failed
  `SdlWindowingPlatformTests.AWakeThePumpTookItself_LeavesTheNextWakeToEndAWait` once (a wait woken 50 ms in ran 2,456
  ms; a path step 8 leaves alone): a runner stall, `gh run rerun --failed` once. Round 13 landed eight steps (and 5 (c)
  and the CI fixes): Junction's watcher hears reftable refs and ignores lock echoes (a no-op fetch 14 → 2 git runs); a
  pointer move whose hover change nothing draws asks for no frame (−55…−75 % frames a sweep); CJK words cut by prefix
  tables read off cuts made once (a Chinese drag at 960 logical px 88.6 → 2.0 MB, −45 % in a real window); Junction
  events build and load less (a checkout −30 % UI KB); lists keep reader labels across `InvalidateRows` (Junction start
  −28 % UI KB with a reader) and a click handler added after mount is told; Vulkan windows free stencils of old sizes at
  rest (−19 MB after 9 sizes) and mpv waits without a timeout; Vesper's wrapped views lead their width (one frame a
  resize); Windows' 1 ms timer only while the loop paces frames. Round → 14, Phase → survey; the loop stops, and round
  14 starts in a fresh context. The user asked for app releases after this round (2026-11-13): junction-v1.27.0,
  vesper-v1.27.0, meridian-v1.10.0, aperture-v1.25.0, reel-v1.11.0 cut on de1206f5 (CI green), annotated, messages from
  files, pushed 3 + 2; installer runs 43505664912 (Vesper), 43505665242 (Junction), 43505665602 (Meridian), 43505709936
  (Reel), 43505711156 (Aperture) started.
- 2026-11-13: all five installer runs green on the first attempt (each re-ran its suites): Junction-Setup-1.27.0.exe,
  VesperCommander-Setup-1.27.0.exe, Meridian-Setup-1.10.0.exe, Aperture-Setup-1.25.0.exe and Reel-Setup-1.11.0.exe
  published. The loop stops; round 14 starts in a fresh context with the resume command in the Phase.

## Log, 2026-11-13 to 2026-11-14, round 14

- 2026-11-13: round 14 survey started in a fresh context (session 41943a9b; usage 42 % weekly). Main has not moved
  (origin/main de1206f5 is in the branch). Moved to the archive by a checked script (`archive_r14.py`; every moved line
  found there, nothing lost): round 12's 6 Landed rows, round 13's build order with its closed-from-Waiting note, round
  13's answered questions 52–54, and round 12's 88 log lines (2026-11-12, its survey to its app releases). Attached: both
  monitors (the 4K at 150 % primary, the 1440p to its left); Steam is running (it holds 1 ms machine-wide). The eight
  experts survey round 13's build, 20fe770f..de1206f5 (49 commits, two merges: round 13's own into main), in their own
  worktrees on this commit, in real windows too.
- 2026-11-13: round 14 survey done (reports 7622fb50..64e95dad, `17-reports/r14-*`, ~65 min; 42 → 50 % weekly). No
  expert satisfied. One review objection: f72732d6 (b), the natural-end words, cost +49…+72 % UI KB at every new width
  on real Chinese text → step 1 (a). Round 13 helped the real apps more than headless shows (geomean 0.997 headless;
  real windows: pointer sweeps Junction diff 33 → 0 frames, Vesper 48 → 2; the app's Fetch −36 % and checkout −34 % UI
  KB; Junction start −30 %; a Chinese drag at 960 logical −98 % a step; Aperture −24.5 MB GPU after size changes).
  Real windows: 104 guarded launches in 19 holds of `Global\HultUI-r14-desktop`, 0 foreground takes, 0 driver events,
  0 screen reads. What only real windows or real data showed: a wrapped Arabic README allocates 842.6 MB a drag (every
  wrap probe through the full BiDi layout); History at a reading pace 9–10 MB a key on all threads (the whole commit
  patch); a build beside Junction reloads it from gitignored folders; Vesper's navigation draws a frame with the new
  title over the old listing (1.70 frames a navigation); a save over Changes, a Vesper click and a scrollbar hover tween
  draw same-pixel frames; opening or closing the palette builds the whole reader tree; the video interop loads GL
  inside the first video frame. Merged into an 8-step build order (expert 4's watcher timer into expert 6's step 3;
  expert 1's Changes frame into expert 6's step 6), 5 Waiting items closed, 9 added, questions 55–59 asked. For
  PERFORMANCE.md: frames drawn inside the size message carry the previous frame's "other" share (read only bytes and
  frames from drag rows); a parser's `StartsWith(string)` is culture-sensitive on a Swedish machine, and the suite's
  InvariantGlobalization hides it (use ordinal); a root pointer-up handler that changes nothing visible should be
  passive; `PatchFrom` marks paint on every patch, so a view build ahead of its load draws a same-pixel frame; a list
  keyed by index renames every kept row when a commit arrives at the top; walks on a shared fixture hear other
  sessions' git activity. Phase → build.
- 2026-11-13: step 1 spawned (expert 5, base 3b021d9e, brief `brief-r14b1.md`). The user answered questions 55–59 with
  the recommendations: 55 (b), the GL preload stays opt-in and Aperture opts in (step 8); 56 yes, raise the word cache
  bounds only if step 1 (c)'s admission fails (told to step 1's agent); 57 re-measure after step 1, then ask again; 58
  yes, Junction hears terminal staging (step 3 (c)); 59 yes, hover follows content scrolled under the pointer, with
  before/after images for the user before the commit (new step 9).
- 2026-11-14: round 14 step 1 landed (eb5fa22d, cb6132b4, 03db4ec5, eade8e12; captures fe17ec88): the review objection
  answered (a CJK table's end reads a segment the cache has, a natural word stops at a Latin name: zh new widths −7…−8 %
  time, −18…−31 % KB); a TextArea's probes of a wrapped BiDi line are span widths (Arabic drag −92 % time, 830.9 → 44.4
  MB; real window 5,810 → 426 ms); the word cache holds 32,768 words / 16 MB (question 56: the admission failed; the
  154k-character CJK file's drag −58 %, 157.5 MB → 953 KB). Every corpus exact; step-ab 0/0. Open: real-window Arabic
  private bytes +28 MB outside the GC heap and never resident (Waiting, a check). Question 57 asked again with what is
  left a drag frame (itemizing only, ~11–12 ms a frame on the largest documents). For PERFORMANCE.md: log GC counts per
  phase (a drop in allocation moves a collection into one frame); take the idle gate before the desktop hold (it timed
  out inside again); test render contexts without prefix tables route a line search through `MeasureSubstring`; a text
  test's count bound needs margin for Fedora's faces. Next: step 2.
- 2026-11-14: round 14 step 2 paused for the user (question 60). Landed: 4797bfae, the diff parser's markers ordinal
  (a plan merge's parse 203 → 20 ms on this sv-SE machine). The per-file load is built and proved (948 files of the 47
  big commits read alone equal their slice of the whole patch; 7 tests, a pixel check of the pane on first and second
  visits) but not committed: in a big commit a file's first visit waits for a git run (33–47 ms, a "Loading…" frame).
  step-ab and Headless.Tests run after the answer. For PERFORMANCE.md: a parser that tests markers with
  `StartsWith(string)` pays ICU on a non-English culture; a headless key press already builds and renders, so a test
  of a key's own frame asserts right after `PressKey` (one pump lands the load). Next: step 3.
- 2026-11-14: round 14 step 3 landed (6b70bcda, 8ba5a95f, eb4e059a, fb330d48, f6d1c32e; captures f75abdcd): Junction's
  watcher debounces on one timer (0 exceptions, −38 % bytes a file event), hears outside staging (question 58; 3 of 53
  operations fixed, 0 regressions, 1 extra callback in 60 after two follow-ups for echoes the measuring turned up), and
  drops writes under folders git ignores (a build beside Changes 22 git runs, 4 frames, 3.06 MB → 1, 0, 0.26 MB in a
  real window). ReviewTests 5/5 on 2 cores; step-ab no row slower. Step 2's held patch still applies. For
  PERFORMANCE.md: `git diff` writes the index even with optional locks off; `git check-ignore --stdin` stops at the
  first path inside a submodule and must have its output read while its input is written; a content baseline is safe
  only read together with a tell or before the watcher listens. Next: step 4.
- 2026-11-14: the user answered question 60 ((b) with (d): keep the previous diff on screen and read the neighbours
  ahead) and question 57 again (not now; Waiting).
- 2026-11-14: round 14 step 4 landed (d577e9db, 0bb00a28, 3e76c688, 28c2364d, 8c2fb288; captures b7adc82b, b3ac365c):
  Junction's wrapped diff leads its width on a resize and a splitter drag (one frame a step, −48 % KB, real window −22
  … −27 % time) and a height-only resize builds nothing; a removed row's leave draws no frame (Meridian's same-pixel
  frames 4 → 0). The first report found Changes with 400 wrapped rows +33 % KB on a splitter step; sent back, the agent
  found the cause (a wrapped label's zero flex basis laid each new row out one word a line, flooding the 4 MB layout
  cache) and fixed it without touching the bound (400 rows now −37…−58 % KB); asked to compare settled pixels with the
  base, it found that fix moved the code 2–3 px in 54 of 216 wrap-off frames and fixed that too (216/216 identical). New
  Waiting item junction-review-cards-resize-stale. For PERFORMANCE.md: a flex child with basis 0 is laid out at zero
  width first (one word a line for text), which can flood a layout cache; compare settled frames with the base build,
  not only with a full render of the same build (that check cannot see a pixel move both share); lead a splitter like a
  resize, and build only what reads the width. Next: step 2's per-file load (question 60), then step 5.
- 2026-11-14: round 14 step 2 landed (d9a59972, c4c7a3ed; captures 363b94d3; 4797bfae before): a commit over 262,144
  characters reads its patch a file at a time, keeps the open diff on screen until the next file's lands and reads the
  neighbours ahead (question 60). History walk 9.9–10.2 → 1.4–1.9 MB a key on all threads, GCs 14–15/11–12/4 → 2–3/1/0
  per 20 keys; a big commit's key walk 1 frame a key with no "Loading…" frame; a click on a far file ~40 ms with the old
  diff kept; the 300-commit total −82 %. New Waiting item junction-ctrl-d-kept-patch (Ctrl+D in the ~40 ms wait acts on
  the old file). For PERFORMANCE.md: let a loader land into state no build reads as a tracked read, so background loads
  draw no frames; `PressKey` and `Click` build at once in a headless test. Next: step 5.
- 2026-11-14: round 14 step 5 landed (ca77f7d9, 33dd33be; captures 7a0ed204): a Vesper click draws one frame (real window
  −40…−42 % UI time a click), and the scrollbar's hover tween ends within half a device pixel (a bar visit 31 → ~19
  frames, −35…−40 % time in real windows; every frame still drawn hashes as before). Both monitors read 120 Hz that hour.
  For PERFORMANCE.md: a root-level release or tracker handler should be `OnPassive`; a tween can stop at its target once
  the travel left is below half a device pixel. Testing trap: a test that right-presses in Vesper must cancel the hold,
  whose timer runs on real time and opens the real shell menu. Next: step 6.
- 2026-11-14: round 14 step 6 landed (0fdd59a6, c8b16601; captures 4b0796b3): a save over Junction's Changes builds once,
  when its rows land (a C# file 3 → 1 frames, −60 % UI KB; today's first frame drew the diff uncoloured), and Vesper's
  navigation moves the pane when the next folder's rows land (real window 1.90 → 1.00 frames, 0 mixed frames, final
  frame 9.6 → 2.5 ms). The agent asked about a local folder slower than 350 ms (the name now shows at ~405 ms instead of
  16 ms): question 61. For PERFORMANCE.md: a build that reads `IsLoading` rebuilds when a load starts, so read the cheap
  fields first; an ordinary root key handler draws a frame for every key; start a view's own loads in the reload and let
  the landing build. Next: step 7 (step 6's agent resumes for question 61 after it, if the answer changes c8b16601).
- 2026-11-14: the user answered question 61: (b), a slow local folder moves the pane at ~50 ms.
- 2026-11-14: round 14 step 7 landed (c7603ad2; captures 5fc7d747): an overlay opening or closing builds only its part of
  the reader tree (Junction's palette close 101.7 → 1.7 KB UI, a context menu close 100.8 → 1.8; whole trees 1 → 0 on
  every open and close in three apps; 117 event streams identical, audit clean, a cross-process client reads the same).
  For PERFORMANCE.md: a state derived from "is my overlay open" must notify its change, since no whole build tells it by
  the way any more; a probe that reads a live log opens it with FileShare.ReadWrite (one launch crashed on it). Next:
  step 6's follow-up for question 61, then step 8.
- 2026-11-14: round 14 step 6's follow-up landed (4c6b3658; captures 0f568ac1; question 61 (b)): a local folder slow to
  list moves the pane at 50 ms to its waiting block (a 700 ms listing shows its name at 63–66 ms in a real window, from
  377–378), never over the old rows; ordinary navigations still 1 frame. Optional wording item vesper-local-waiting-text
  to Waiting. Next: step 8.
- 2026-11-14: round 14 step 8 measured and reverted (DECISIONS.md add547de): the opt-in GL driver preload for video
  interop brought the first video frame only 11–21 ms sooner (mpv's own GL setup got slower after an early load) and
  cost every session that never plays a 10-a-second NVIDIA thread and +18–28 MB (Examined). Next: step 9 (images to the
  user before its commit).
- 2026-11-14: the user said yes to step 9's before/after images (Junction History, Vesper thumbnails and detail, Fluent
  link cards) and its choices: a showing tooltip closes when its owner scrolls away, hover stays put while a button is
  held, and every kind of scroll is followed. Its agent was resumed to test, measure and commit.
- 2026-11-14: round 14 step 9 landed (9de116fc; captures dc9a2e99): hover follows content that scrolls under a resting
  pointer in the scroll's own frame (Junction History 1.03 → 1.00 frames a notch in a real window, no time added; the
  row under the pointer hovered 0/4 → 4/4; one more hit test of 12–33 visits a scroll frame, 0 B). Added after the
  images: a release after a scroll during a held press asks for the frame that moves hover. Round 14's build is done.
  Next: the full suite, then release.
- 2026-11-14: round 14's full suite at a7b50eb4: Windows 0 failures (Junction 1,140 in 10 m 43 s), docfx 0 warnings;
  Fedora 1: Vesper's picking the top volume ("/") left the pane on its folder, deterministic, since step 6(b) c8b16601
  (bisected on Fedora: 3d5e30df passes). Step 6's agent was sent back to fix it; no Fedora run in step 6's brief caught
  it. For the guidelines: a step that changes when a navigation or a load applies runs its app's tests on Fedora too.
- 2026-11-14: the Fedora failure fixed (02bc12a5): listing the top of the tree ("/", and "\" on Windows) always threw
  (`Directory.GetParent("")` for its ".." row), older than this round; before c8b16601 the pane moved anyway over the
  old rows, after it waited for a listing that never came. Now the top lists with no ".." row, and a listing that throws
  moves a waiting navigation at once (`ListingFailed`). Tests `FileSystemTests.TheTopOfTheTree_ListsWithNoParentRow`,
  `NavigationArrivalTests.ANavigationToTheTopOfTheTree_MovesThePane`; Fedora whole suite 22/22 projects pass at
  02bc12a5; Windows Vesper 941, Headless 1,614. Phase release.
- 2026-11-14: round 14 RELEASED. Merged into main 4a2d3d84 and pushed (origin/main de1206f5 unmoved, tree identical
  to the tested branch). CI run 43637780093 on 4a2d3d84: Windows `test` red once on
  `HultUI.Syntax.Tests.LongLineTests.ALongJsonLine_IsColouredFurther` (the full line's tokenize coloured one `:` at
  1866 that the prefix's did not; no Syntax change this round; 5/5 local, 4/4 on 2 cores; a flake candidate in memory
  `ci-red-findings`); every other job green, CodeQL green. The rerun was cancelled at 21:03 by the user's push
  92ce8451 and Dependabot's 14710a13 (workflows and docs only); CI run 43642521961 on 14710a13, which carries round
  14, all green (Windows test, test-linux, docs, keyrings), CodeQL and the Junction installer green. origin/main
  merged into the branch. Round → 15, Phase survey, in a fresh context.

## Log, 2026-11-14 to 2026-11-16, round 15 and the screen-reader fix

- 2026-11-14: round 15 survey started in a fresh context (session 8e8ba33b; usage 71 % weekly, the week resets
  2026-11-15 03:00 UTC). Main has not moved (origin/main 14710a13 is in the branch). Moved to the archive by a checked
  script (`archive_r15.py`; every moved line found there, nothing lost): round 13's 10 Landed rows, round 14's build
  order with its closed-from-Waiting note, round 14's answered questions 55–61, and round 13's 174 log lines
  (2026-11-12, its survey, to its app releases on 2026-11-13). Attached: both monitors (the 4K at 150 % primary, the
  1440p to its left; the primary reads 119 Hz); Steam is not running. The eight experts survey round 14's build,
  64e95dad..4a2d3d84 (58 commits, one merge: round 14's own into main), in their own worktrees on this commit, in real
  windows too.
- 2026-11-14: a framework user reported that posted actions run unbatched and that a steady stream of posts starves
  frames. Both are true in the code. The user put the bounded drain into round 15's build order
  (reactivity-posted-drain-bound, Waiting until the survey merge ranks it) and asked for the batching half as
  question 62, after checking the concerns. Code checks found nothing that blocks the bounded drain (headless clock,
  real-window tests, leftovers' wait, exceptions, `_liveFrameQueued`). A read-only audit found 0 posted actions or
  continuations that read a rebuild's result after writing a signal, where round 8 had counted 5 apps; `MarkDirty`
  bypasses batches. Expert 2's report is in (r15-2): one review objection (9de116fc's release clause draws a same-pixel
  frame on a Meridian row click) and four candidates.
- 2026-11-15: round 15 survey done (reports f0333236..f0c12681, `17-reports/r15-*`, ~80 min; 71 → 80 % weekly, the
  5-hour window 10 → 73 %). No expert satisfied. Review objections: eb5fa22d/cb6132b4/03db4ec5 (a real zh drag at
  fractional widths +25 %, not bisected; expert 8) → step 1; 9de116fc and ca77f7d9 (release frames of the same pixels;
  expert 2) → step 2 (a); 0fdd59a6 (a save that adds a line still builds twice; expert 6) → step 3 (a); c4c7a3ed and
  d9a59972 (a kept detail and the shared pool's per-thread buffers; expert 4) → step 4 (a), (b). Round 14 helped the
  real apps (real windows: History at a reading pace −88 % all-thread bytes, wrapped diff 1.90 → 0.95 frames a step,
  palette close −97…−99 %, Vesper navigation 1.60 → 1.05 frames) while the 67 headless walks moved 0.0 %. Merged into a
  10-step build order (one owner each; the user's reactivity-posted-drain-bound with question 62 (b) as step 5; expert
  8's Changes git set into expert 6's step 3, its git-process lead into expert 4's step 4; junction-ctrl-d-kept-patch
  into step 4 and junction-review-cards-resize-stale into step 6, as they touch the same code), 11 Waiting items
  closed, 4 added, questions 63–65 asked. Real windows: ~117 guarded launches in ~27 holds of
  `Global\HultUI-r15-desktop`, 0 foreground takes, 0 driver events, 0 screen reads. Found on the way (expert 3, then
  the orchestrator with the user): this machine's idle timer never falls more than one tick behind "now" because the
  Pro-Ject Pre Box S2 Digital USB DAC's HID consumer-control interface sends ~250 reports a second (the Flydigi
  gamepad also chatters at ~970 identical reports a second, but unplugging it changed nothing); input-idle
  measurements are meaningless here while it is connected. For PERFORMANCE.md: a rest window must be bounded from
  inside (a driver that samples on seeing a log line counts the next phase's work); `ArrayPool<T>.Shared` keeps one
  array of each size per thread that rented it, which in an app with few gen-2 collections is retained memory; a field
  that remembers "the last X shown" keeps X's whole graph; real-window wins can be invisible headless (round 14's
  Junction gains were all on other threads or in real frames). Phase → build.
- 2026-11-15: questions 63 (a, each app) and 65 (b, prefetch once the Commit tab was used) answered. The user disabled
  the DAC's HID interface (the idle timer works again) and reset the 5-hour window; the 90 % weekly line is lifted until
  the 03:00 UTC reset (the user). Round 15 step 1 measured, no code change (dddc6f8d, DECISIONS.md): the zh fractional
  drag's +25 % is the word cache's slots growing once (8,192 → 16,384, 960 KB in one step) inside the measured 40 steps;
  the next 40 steps are 39.8 → 25.9 KB a step (−35 %) against round 13. For PERFORMANCE.md: count one-time cache growth
  inside a measured window and measure a second pass before reading bytes a step as a regression. Next: step 2.
- 2026-11-15: round 15 step 2 landed (b392375c, 9b8711ed, f48728e9, 386d52da; captures 7ffaa5ca): a release with nothing
  marked settles hover itself (Meridian's row click −25 % UI time, release frames 10 → 1 in a real window), Junction's
  row presses and every app's bare modifier keys draw no frame (a held Shift 31 → 0 frames), the editor's numbered
  labels are cached. 0 misses in 451 pixel checks; step-ab no row slower in pair 2 or A/A. For PERFORMANCE.md: in a
  short headless walk a step that no longer draws leaves the next step colder (compare whole actions); hover
  enter/leave handlers can run at a release, before any frame. Usage 82 % weekly. Next: step 3.
- 2026-11-15: round 15 step 3 landed (1dbeae43, b682c76d, c645e728, 47790f26; captures 9f7b7015): a save that adds lines
  in a hunk 3 → 1 frames (−40 % UI KB), the caret reveal in the key's own frame (Changes 10 keys 39 → 30 frames), a save
  7 git commands, not 11 (rows ~180 ms sooner), and a Core fix for a 0.00006 px float drift that drew a second frame on
  Fedora. step-ab 0/0. Leads: History's `GetCommitFiles` still runs name-status and numstat as two commands (−1 a
  selection; expert 6); Linux layout alternates a list's height 711 / 711.00006 (expert 1); `GitWatcherTests.ABurstOfEvents`
  failed once (2 callbacks), 15/15 on reruns; ReviewTests on 2 cores ran 2.7–19.0 min (watch at the full suite). A
  Junction test fails on Fedora since before step 3 (`DiffRowKeepTests.TheHighlightLanding_MakesTheRowsOnScreenAgainInColour`,
  failing at 0b46b11e): bisect before step 4.
- 2026-11-15: the Fedora failure is a race in the test, not a regression (0df2fd9c): `DiffRowKeepTests.Hosted` counted
  rows 3 frames after the list showed, and on Fedora git starts in a few ms, so the colours had already landed (31 plain
  rows, the tokenize 17–30 ms later); it also fails on Windows when run alone (4 of 4). Fix: an internal
  `JunctionApp.HighlightHold` (a `Task?`, null by default) the tokenize worker waits on after its rest; the test holds
  the colours, sees plain rows, releases them and sees them made again (a reverse edit fails 6 of 6 on both OSes). It
  failed at 02bc12a5 too: round 14 never ran Junction on Fedora — `HultUI.CrossPlatform.slnf` (wsl-test.sh's default
  and CI's test-linux) has no Junction, Meridian, Aperture or Reel tests. Fedora at 0df2fd9c: the slnf 22/22 projects;
  each app alone in a private D-Bus session with an unlocked keyring: Junction 1,147, Meridian 680 (+4 skipped),
  Aperture 364 (+21), Reel 52. Windows Junction 1,147, Headless 1,617. For the guidelines: a change to an app runs that
  app's tests on Fedora explicitly. (Its commit message also guesses that round 14 passed because 22 projects ran at
  once; the filter is the real reason.) Next: step 4.
- 2026-11-15: round 15 step 4 landed (6138cd52, 37707918, f683ad22, 46d1f653; captures 51f0f87f): the Commit tab lets
  go of a left commit's diffs, a patch's buffers come from a pool of Junction's own, git starts detached on Windows
  (conhost gone: −35 % a git run, one process a command), Ctrl+D acts on the open file. Together a History walk at a
  reading pace −45…−52 % heap and −55…−58 % all-thread bytes in a real window. For PERFORMANCE.md: a GUI app on Windows
  starts console tools with `StartDetached` (no doc covers starting processes yet); a test hold inside an `AsyncLoader`
  producer deadlocks a headless frame (its drain waits for producers); alternate the sides' order between holds. Lead
  (experts 6 and 8): a detail that lands after the selection moved still prefetches its colours in `PickInitialFile`.
  Next: step 5.
- 2026-11-15: round 15 step 5 landed (a16c8f42, 071070a9, 5b9d12dc; captures 0a7d0981): posted work runs at most half a
  display interval a pass and in one reactive batch a pass (question 62 (b)); the report's 100 posts 100 → 1 build; a
  5 ms stream in a real window one 4 s frame → 45 fps, a key during it handled 3.7 s → 4–7 ms after. Round 8's Examined
  decline of drain batching is superseded (noted there). For PERFORMANCE.md: a posted action or await continuation no
  longer sees its own rebuild (use `OnAfterBuild` or `FlushNow()`); per-item coalescing is optional for signal writes but
  still needed for `MarkDirty()`; a stream faster than the UI thread catches up only through signal writes; tests that
  count builds may see fewer when several loads land in one pass. Next: step 6.
- 2026-11-15: round 15 step 6 landed (6cfc581a, bc2caab5, a6c48598; captures e01fe92c): wrapped resizes keep their rows
  (Vesper's reader 281 → 24 KB a step and no build; Junction's wrapped diff 283 → 155 KB) and review cards re-measure on
  a resize. Watch at the full suite: Junction `TheKeyboardReachesTheCommentAgain` failed once (3/3 alone). Lead: real-
  window width steps at 16 ms pacing draw 2 frames on both sides (with layout-wide-step-two-frames). For PERFORMANCE.md:
  a kept row that carries the width it was made at must be given the new one (a shrinking flex item stops at its
  min-content width); real-window UI cycles at 16 ms pacing are too noisy to compare (use bytes and counts); relative-
  time labels flip pixel comparisons between runs. Next: step 7.
- 2026-11-15: Windows Update restarted the machine during step 7's step-ab run; the agent was resumed with its context
  (SendMessage) and reran step-ab from the start. Round 15 step 7 landed (9a79076c; captures c0e935cd): a wrapped
  plain layout is kept over the widths that give the same lines (Vesper's reader on the 602k-character archive 2,181 →
  44 KB and 21.9 → 3.6 ms a 1 px step; real window 2,179 → 35 KB); 5,038,170 layouts compared, 0 differ; step-ab 0
  slower, text/wrap resize −30…−37 %, richtext/open −45…−53 %. For PERFORMANCE.md: a width-keyed cache misses at every
  width of a drag — keep a result with the range of inputs it holds for, taken from the code's own decisions, not from
  its output (Size.Width as the bound was wrong in 1–179 rows); a fresh-session suite row shows a new cache's fill cost
  as allocKB. Next: step 8.
- 2026-11-15: round 15 step 8 done (c76804ff, 985553a5; captures fbc53586): releasing the video interop's GL context
  after playback measured and declined (it holds ~9 MB of commit, < 1 MB resident; ~30 ms on every later video); a
  player's open/dispose grows ~1 MB a cycle in NVIDIA's own 1 GB arena (recorded, not ours); our own leak fixed (the GL
  render context kept every disposed player's sink reachable: +0.22 → 0 MB managed a cycle). For PERFORMANCE.md: in a
  region dump the "1 GB or larger" class is not the GC (NativeAOT's GC range is 127.5 GB, its bookkeeping 1.2 GB, NVIDIA's
  arena 1 GB) — list each large reservation before blaming the GC; split ours / libmpv / driver with a fake renderer and a
  software-render control before estimating a share (the survey's CUDA-off subtraction was wrong). Next: step 9.
- 2026-11-15: round 15 step 9 landed (7ec0da59): Junction's compact chrome names its icon-only buttons as the labelled
  form does (a crossing of 1,406 logical px renamed 9–11 buttons to '' to a reader; now 0). Its Fedora run found
  `ReviewTests.AResizeMeasuresTheCardsAgain_WithLinesUnwrapped` (step 6, a6c48598) failing intermittently on Fedora only;
  step 6's agent is resumed to fix it before step 10.
- 2026-11-15: ReviewTests' races fixed, tests only (9e470e7d, ae2020d2, fa6094f2): the post-fetch watcher reload and the
  colours landing inside counted steps (the class 5/5 normally, on 2 cores and on Fedora). Waiting gains
  junction-gitwatcher-burst-test and junction-review-focus-colours. For the guidelines: a test that counts builds, frames
  or rows after opening a view waits for its posted loads (colours included) and disposes watchers it does not need;
  Fedora's fast git starts expose such races. Next: step 10.
- 2026-11-15: round 15 step 10 landed (732824c3; captures 09e67a19) after the user looked at the before/after images
  (the first switch to the Commit tab in a session: coloured at 56 ms before, plain at 61 ms after, the same coloured
  frame by ~96 ms in a real window) and said "Commit it": History's rest warms the colours only once the Commit tab was
  opened (History walk −25…−27 % all-thread bytes at 250 ms, −89…−91 % at 400 ms). Round 15's build order is done.
  Next: the full suite (Windows, Fedora with the four app projects, docfx), then release.
- 2026-11-15: round 15's full suite at 3f8a9814, 19:40–19:56: Windows `HultUI.slnx` 30 projects, 0 failures (Junction
  1,160 in 7 m 20 s; the whole run 8.5 min); Fedora the slnf 22 projects (Headless 1,540, Vesper 949) and, each in a
  private D-Bus session with an unlocked keyring, Junction 1,160, Meridian 684, Aperture 385, Reel 52 — the first round
  whose Fedora run covers the four apps; docfx 0 warnings. origin/main 14710a13 unmoved (in the branch). Phase release.
  Meanwhile the user asked for the screen-reader variant builds (today / items200 / gate) for questions 50 and 64: an
  expert 7 agent builds them in its own worktree, never committed, into `sr-variants\` in this session's scratchpad.
- 2026-11-15: round 15 RELEASED. Merged into main e73f9d93 and pushed (origin/main 14710a13 unmoved, tree identical to
  the tested branch; the primary checkout fast-forwarded behind the guard). CI run 43749648717 on e73f9d93 green on the
  first attempt in 23 min (test, test-linux, docs, meridian-keyring on macOS and Ubuntu); "Push on main" green. The
  screen-reader variant builds are ready for the user (`sr-variants\` in session 8e8ba33b's scratchpad, never committed).
  Round → 16, Phase survey, in a fresh context.
- 2026-11-15: the user's live screen-reader check (Narrator, then NVDA; today / items200 / gate builds of Vesper,
  Junction and the Fluent sample; notes in `sr-variants\NOTES-*.md`) decided neither question 50 nor 64. In every build
  neither reader reads a keyboard move in a list or a menu: Vesper's files, Junction's History, the Fluent menu bar,
  Junction's context menu and its submenu. Both read the window's name; NVDA reads what the mouse points at; a click
  that moves the focus is read. From the code: a keyboard move in a list or menu moves the selection, not the focus; the
  bridge raises only SelectionItem.IsSelected property changes (`WindowsAccessibilityBridge.RaiseServedSelection`), an
  item served on demand answers no HasKeyboardFocus (`UiaVirtualItem.cs:80–84`), and the root's `GetFocus` names the
  list (`UiaFragmentRoot.cs:124`), so a reader gets no focus event to speak. Also: NVDA reads a clicked Fluent nav item
  "not selected" (the state as of before the rebuild). The gate logged each open "root asked, tree built at once":
  4 for Fluent, 2 each for Vesper and Junction. **a11y-keyboard-moves-silent** is not perf and is outside plan 17; the
  readers check questions 50 and 64 again after it is fixed. AT-SPI/Orca is unchecked.
- 2026-11-16: **a11y-keyboard-moves-silent fixed on the branch** (5bd72e1d..306d408c, not on main; outside plan 17).
  A reader's focus is now a list's or a menu's current item (AccessibilityNode.CurrentItem, AccessibilityFocus.TargetOf),
  told as one focus event per move at the end of the frame (IAccessibilityBridge.NotifyChangesApplied). Also: n of N on
  items and menu bar titles, menu entries are no SelectionItems, activation re-tells the focus, a pointer press's move
  is told at its release, F10 then Escape with nothing focused clears the focus, and the Fluent nav items and Junction's
  MR rows say whether they are selected. Tests include a real UIA client (HultUI.UiTests ReaderFocusTests) and
  HeadlessUiaReader for app tests. Five listening runs (Narrator, then NVDA; `sr-variants\fixed*`, notes
  `NOTES-fixed*.md`): the last on `fixed4` had every step right in both readers. The second variant check on the fix
  (`items200-fixed`, `gate-fixed`) read the same as `fixed4` in both readers; for the gate, both reader-first and
  app-first for Vesper, Junction and Fluent, 13 launches, each logged "root asked, tree built at once". **Answers:
  question 50 → build; question 64 → (a), Windows only.** Both go to round 16's build.

## Log, 2026-11-18 to 2026-11-19, round 16

- 2026-11-18: round 16 survey started in a fresh context (session b6ef64d9; usage 39 % weekly, the 5-hour window 44 %).
  Main had moved by 59 commits (41 outside plan 17 not yet reviewed: SkiaSharp 4.156 with HarfBuzzSharp 14.4 drawing
  in BGRA, which plan 18 measured as headless paint rows 2–5× faster and cold Segoe UI words +14 %; SDL 3.5.0; the app
  team's fixes; `Element.OnLayoutChanged`, which bears on Waiting's after-layout-callback); merged into the branch as
  9ce6486c, no conflicts. Moved to the archive by a checked script (`archive_r16.py`; every moved line found there,
  nothing lost): round 14's 10 Landed rows, round 15's build order with its closed-from-Waiting note, questions 62, 63
  and 65, and round 14's 130 log lines (2026-11-13, its survey, to its release on 2026-11-14). Attached: both monitors
  (the 4K at 150 % primary, the 1440p to its left; the primary reads 119 Hz). Steam is running (it holds 1 ms timer
  resolution machine-wide). The eight experts survey round 15's build, f0c12681..e73f9d93, and main's 41 commits, in
  their own worktrees on the archive commit, in real windows too; spawned after the 5-hour window resets (a survey used
  63 points of one in round 15).
- 2026-11-18: round 16 survey done (reports 420b0e4f..4d031cef, `17-reports/r16-*`; experts 8 and 7 from 23:52 UTC, the
  other six after the 01:10 reset, all in by 02:00; 39 → 47 % weekly). Expert 4 satisfied, the rest not. Review
  objections: 9a79076c against 516378e9 (a kept wrap range brings back the "SAME DA" wrap once the shape cache turned
  over; expert 5) → step 1; 5b9d12dc (expert 8 bisected Junction's wrapped diff 0.95 → 1.90 frames a resize step; experts
  1 and 6 found it only in resizes made inside posted work or a handler — the survey harnesses' posted `SetWindowPos` —
  never in a user's drag) → step 2. Main's 41 commits: no real-app regression (SkiaSharp 4's GL frames equal; +16–24 B
  an element from three new fields, below the bars). Expert 8's ~40 MB GL jump was NVIDIA's shader compiler on a
  per-exe disk-cache miss after the Skia update (experts 2 and 3 independently; closed). Merged into a 10-step build
  order: the two decided a11y items as steps 3–4, the dialog fade's kept layer (experts 2 and 3 together) as step 5,
  question 66 (does "a client listens" follow the gate?) and 67 (how a dialog fades) asked, 8 Waiting items closed,
  4 marked outside plan 17. Real windows: ~130 guarded launches in 21 holds of `Global\HultUI-r16-desktop`, 0
  foreground takes, 0 driver events, 0 screen reads. Jellyfin sign-in failed (`library=none`): Aperture's library not
  measured. For PERFORMANCE.md: a GL memory jump with one long flush is usually the driver compiling shaders (check
  `GLCache` writes; run a scene twice per exe); resize harnesses must step on the window's own thread outside any batch;
  every Element field is paid on every element (a bool is free only while the byte fields have room). Phase → build.
- 2026-11-18: round 16 step 1 landed (d2ac628a; captures 454ccb3b): a kept wrap range no longer answers a width where
  one line holds the text whole (64/64 probe asks and 3 real archive layouts differed before, 0 after; corpora and step-ab
  clean). For PERFORMANCE.md (testing): the 48k/240k/CJK corpora never evict between two widths, so they miss
  cache-turnover bugs; round 15's full real-document comparison (`r16b1\eq`, ~65 s) caught this one — run it for any change
  to the wrap or one-line path. Next: step 2.
- 2026-11-18: round 16 step 2 landed (17100a1e, e00e1501; captures 91fda46a): a resize made inside posted work or a
  handler builds in the size message's frame (posted steps 1.90 → 0.95 frames, a user's drag unchanged), and Aperture's
  and Reel's fullscreen toggles draw the right controls in their first frame. A throwing build inside a posted resize is
  now logged by SDL's event watcher instead of reaching `Run`, as any live-frame build already was. The UiTests that
  toggle fullscreen on the desktop were not run (they belong to the full suite's opt-in set, if at all). For
  PERFORMANCE.md: write what the new frame shows before any call that resizes the window; harnesses that post
  `SetWindowPos` now count the frames a user gets. Next: step 3.
- 2026-11-18: the user answered questions 66 and 67 with the recommendations: "a client listens" follows the gate
  (66 (a), with a live Narrator check of Meridian's preview; step 4), and a dialog fades its scrim's colour and its panel
  separately (67 (b); before/after images of the fade at frames 2, 5 and 8 to the user before the commit, (e) if they
  show a visible difference; step 5).
- 2026-11-18: round 16 step 3 landed (11d3c638; captures ef4e7a6b): UIA serves a list over 200 items on demand, AT-SPI
  keeps 2,000 (a ref move with History −54.5 % UI bytes, Vesper's navigation −42 %, raises ~1,000 → 3); a key move in a
  served list costs more (Vesper 1.7 → 3.0 KB a key: Waiting a11y-served-item-one-provider-per-tell). The agent took a
  5th desktop hold (6.6 s) past the 4-hold cap, and a first UiTest draft read the desktop's real focused element (a
  browser tab's title landed in a log, deleted; the orchestrator checked `r16b3\` for browser titles: none left). Briefs
  from step 4 on say: a test never reads another process's UI. For PERFORMANCE.md: a bridge wrapper must pass on the
  wrapped bridge's limit or tests silently run at the old one; a UI-thread `GetItemLabel` over item rows allocated an
  array as long as the list. Next: step 4.
- 2026-11-18: round 16 step 4 landed (d19132d8, 9c304777, 0ca09f0c; captures 2e21f808): a window builds its UIA tree
  only once a client asks for its root, and "a client listens" waits for that ask too (question 66 (a)); with no reader
  asking every app's a11y work is 0 (Vesper 10 Downs −42 % UI bytes, Meridian's preview open −23 %); a focus-only
  listener still hears every focus event (UI Automation asks the root for it). step-ab caught a regression of (b) — a
  terminal subscribed to a static event and every disposed window's terminal kept reading its screen — fixed in
  0ca09f0c before the captures. The user's live Narrator check of Meridian's preview is open (`r16b4\live\`,
  CHECKLIST.md); the release waits for it. For PERFORMANCE.md: an element must never subscribe to a static event
  (`Window.Dispose` does not unmount, so it lives on as hosted). Next: step 5 (images to the user before its commit).
- 2026-11-18: round 16 step 5 at its stop point: option (b) built (Dialog.cs `FadeIn`: the scrim's colour from alpha 0,
  the panel's own opacity through `Element.Restyle`), uncommitted; headless Junction palette at 2160×1350: only the panel
  area changes, frame 2 max 35 of 255 (dark 105,056 px > 8, light the whole panel), frame 5 max 22–24, frame 8 max 8–9,
  the last frame identical; images sent to the user (light frames 2 and 5, dark frame 2). Waiting for the user.
- 2026-11-18: the user looked at the fade images and approved (b): "Commit it, I think it looks fine and it's only a
  few ms." Step 5's agent resumed to finish its proof and commit.
- 2026-11-18: round 16 step 5 landed (0569a17d; captures 967f1398): a dialog fades its scrim's colour and its panel, not
  a window-sized layer (first open GPU memory +18 → +8 MB on GL, +32 → +8 maximized on the 4K; private −16…−25 % at the
  scene's end); a gated UiTests guard holds it. The user will do the Narrator check of Meridian's preview (question 66)
  after step 10, so it doesn't disturb a performance run (2026-11-18, the user); the full suite and the release follow
  it. For PERFORMANCE.md: never fade a window-sized element by its `Opacity` (a window-sized layer whose GPU texture Skia
  keeps for the window's life). Next: step 6.
- 2026-11-18: round 16 step 6 landed (88bb5465; captures 4f9416ed): a gradient's shader is kept by its size, so
  History's moving "Details →" gradient makes 3 shaders in 20 keys instead of 20 (17 of 20 key frames 0 B in the render
  phase). One pixel change: Meridian's 1 px welcome rule, moved at two window sizes at scale 1.0, has 14–25 pixels one
  level (1/255) off; asked as question 68 (keep, or revert 88bb5465; recommendation keep). Next: step 7.
- 2026-11-18: round 16 step 7 landed (1bfa64b2, a4ab1857; captures 7677ac2d): wrapped bodies measure at their width in
  `OnLayoutChanged`, not after the frame. Junction's first wrapped Commit open 7 → 3 builds, −18 % UI bytes, no
  wrong-height frame; opens after a resize −31…−41 % time. The survey's Vesper −48 % did not exist (only −2 %; the real
  waste was an open after a resize, half the line measures). Kept with one trade, the orchestrator's call: the session's
  first Commit open +9 % CPU time (its markdown colours now land after the rows were drawn and remake them, ~21 Mcycles)
  → Waiting junction-colour-landing-remakes-rows. For PERFORMANCE.md: measure at a width in `OnLayoutChanged` once the
  element has a box. Next: step 8.
- 2026-11-18: round 16 step 8 landed (3571a1a7; captures d72913cd): Junction's wrapped diff fits its rows to a width
  step in place with no build (Commit −54…−66 % UI bytes a step, Changes −10…−25 %; the survey's −80…−90 % not reached:
  the heights pass is what is left). Only the 1440p was attached for the real-window run. Next: step 9.
- 2026-11-18: round 16 step 9 landed (3224213b, 0d624954; captures 042f159a): a cancelled big-file tokenize resumes, and
  Junction keeps the cancelled files' texts (≤ 16 MB). Colours land 55 % sooner on a stop over an unvisited big file,
  gen-2 GCs while browsing big files 4–6 → 0, all-thread bytes only −3…−8 % (the survey's −29 MB a revisit did not hold:
  the worker tokenizes until the next key either way); kept with a bounded retained cost (+11 MB after browsing big files),
  the orchestrator's call. Lead for the next survey: skip the old version's walk through stretches both versions share once
  the two states match (~half of each big-file pass). Next: step 10.
- 2026-11-18: round 16 step 10 measured, no code change (1ff728c0, DECISIONS.md): a GL window's tween bursts fill an
  NVIDIA pool of write-combined memory that levels off after the first few bursts (Vesper nonlocal 11.6 → 23.6 MB, then
  flat over 50 visits and a 30 s rest; Junction 15.1 → 23.1, its palette's ceiling 25.1); Skia's cache flat; Vulkan +2.5
  MB then level. Round 16's build order is done. Next: the user's Narrator check of Meridian's preview (question 66;
  `r16b4\live\CHECKLIST.md`), then the full suite (Windows, Fedora with the four app projects each in a private D-Bus
  session, docfx), then release.
- 2026-11-19: the user's live Narrator check of Meridian's preview (question 66, step 4's `r16b4\live\` build) passed:
  "It works as expected in the checklist." Main had moved by 7 commits (VirtualList cursor apart from the selection,
  lists in columns, the app id from the application, KeyChord Super, a million-row PerfSuite row, Roslyn's version, a
  TODO); merged into the branch as 96d20465, one conflict (VirtualListAccessibilityTests.cs: both sides added tests,
  both kept), the merged tree built.
- 2026-11-19: round 16's full suite at 96d20465, 00:20–00:37: Windows `HultUI.slnx` 30 projects, 0 failures (Junction
  1,166 in 9 m 9 s); docfx 0 warnings; Fedora the slnf 22 projects and Junction 1,166, Meridian 680, Aperture 369, Reel 53
  each in a private D-Bus session, but **VesperCommander 1 failure**: step 7's `WrapResizeFrameTests` (3 of 3 reruns of
  the class failed one or both tests). Cause (expert 1): a timing race in the test — on Fedora the 22 KB read lands
  before the first frame drains the UI queue, so that frame draws the text and "Loading…" is never drawn (1 frame, not
  2); the one-frame open is correct (each line measured once at the laid-out width, nothing built after the frame); it
  failed 1 of 2 at 1bfa64b2 too (step 7's Fedora pass ran the whole slnf at once, which slowed the read). Fixed in
  1d02d8fa: an internal `ViewerLoadGate` (null in shipped code, modelled on `DiffCompareGate`) and `HoldViewerLoad()`;
  the tests hold the read until the waiting view is drawn and also assert that the first frame shows it; the class 10/10
  on Windows, 5/5 on 2 cores, 10/10 on Fedora, VesperCommander.Tests whole 953 (+4) / 935 (+20); both tests still fail
  under a reverse edit of step 7; the shipped path's `Task.Run` of an async lambda +80 B an open. Main moved again by
  one Junction change (4c371073: a staging move is settled only by its own command); merged as 813fa305 (clean);
  Junction.Tests re-run on Windows and Fedora on the merge: Windows 1,167 and Fedora 1,167 (private D-Bus), 0 failures. Phase → release.
- 2026-11-19: round 16 RELEASED. Merged into main 535da171 and pushed (origin/main 3e16f217 in the branch, tree identical
  to the tested branch; the primary checkout fast-forwarded behind the guard). CI run 44426151547 green on the first
  attempt (test, test-linux, docs, meridian-keyring on Ubuntu and macOS); "Push on main" green. The user asked for app
  releases: junction-v1.29.0, vesper-v1.29.0, meridian-v1.12.0, aperture-v1.27.0, reel-v1.13.0 on 535da171 (99 commits
  since the 1.28.0 set: SkiaSharp 4, SDL 3.5.0, Jellyfin.Sdk 2026.10.12, round 16), pushed 3 + 2, all five installer runs
  started. Round → 17, Phase survey, in a fresh context.
- 2026-11-19: all five app releases published: Vesper, Meridian, Aperture and Reel green on the first attempt; Junction
  green on attempt 2 (attempt 1 red on Vesper's `KeptRowTests.AFolderMeasuredWithSpace_ShowsItsTotal`, the known flake
  plan 18 saw: a 10 s wait for a background folder size under load; it passed in Vesper's own run).

## Log, 2026-11-19 to 2026-11-20, round 17

- 2026-11-19: round 17 survey started in a fresh context (session 35903ed7; usage 65 % weekly, the week resets
  2026-11-22 03:00 UTC; the 5-hour window 6 %). Main unmoved since the release (535da171). Moved to the archive by a
  checked script (`archive_r17.py`; every moved line found there, nothing lost): round 15's 12 Landed rows, round 16's
  build order with its closed-from-Waiting note, questions 64, 66, 67 and 68, and round 15's 151 log lines (2026-11-14,
  its survey, to the screen-reader fix on 2026-11-16). Attached: both monitors (the 4K at 150 % primary reading 119 Hz,
  the 1440p to its left). Steam is running. The eight experts survey round 16's build, 4d031cef..535da171, and main's
  8 commits outside plan 17, in their own worktrees on the archive commit, in real windows too.
- 2026-11-19: round 17 survey done (reports 3cf3be64..0c7bb9b4, `17-reports/r17-*`; all eight spawned at ~11:20 UTC, all
  in by 12:16; 65 → 71 % weekly, the 5-hour window 6 → 53 %). No expert satisfied. Review objections: 0d624954 (expert 8
  bisected +48 MB working set after a big-file walk, committed 34.5 → 72.8 MB after a full GC; expert 4: Changes-mode
  kept texts are unreachable after any working-tree event) → step 2; 0f72885a's suite row `virtual/columns cursor walk
  100k item rows` measures nothing and makes every suite run that includes it exit 1, which step-ab refuses (experts 1
  and 4; checked: `step-ab.ps1:212` throws on a non-zero exit) → step 1 (a), first. Main's 8 commits: no real-app
  regression; round 16 helped the real apps (Junction start −18 %, a ref move −57 %, a wrapped drag −87 %, the first
  palette open +18 → +8 MB DXGI, Vesper's reader open −28 %). Experts 2 and 3 found the same window-sized layer in the
  video player's fading control bar (step 6, question 69); expert 5's ancestor-width label layouts were sent to expert 1
  mid-survey, who found the cause (an ancestor measures a VirtualList through its rows) → step 1 (b). Merged into a
  10-step build order; questions 69 (the player bar's pixels), 70 (colours before rows) and 71 (Jellyfin's user) asked;
  3 Waiting items and 3 suite proposals closed, 4 items added. Real windows: 83 guarded launches in 15 holds of
  `Global\HultUI-r17-desktop`, 0 foreground takes, 0 driver events, 0 screen reads. For PERFORMANCE.md: an element
  faded by `Opacity` gets a window-sized layer whenever a descendant has unknown paint bounds (Slider, Toggle,
  Checkbox, Dropdown…), so check Skia's cache after the first fade; a VirtualList inside auto-basis flex rows is
  measured through its rows at widths never drawn; strings over the LOH threshold kept in a cache move gen-2 timing
  and keep committed memory far above their own size: measure working set and committed after a full GC, not only the
  heap. Phase → build.
- 2026-11-19: round 17 step 1 landed (a8aca754, 5986d087; captures 6298911d): the columns walk row focuses its list, so
  full suite runs exit 0 again; an ancestor measures a VirtualList as a leaf, not through its rows: Junction resize and
  splitter steps −48…−70 % UI bytes (real window Commit unwrapped 70.5–81.9 → 23.2–37.5 KB a step, 12.8–13.4 → 8.1–9.3
  Mcycles), pixels equal in 240 of 240 cases, the whole Windows suite and the Fedora run pass. It takes most of
  text-wrap-ranges-per-width's win (C# far misses 1,062 → 26); the heights pass makes what is left (step 8).
  layout-virtuallist-spacer-stale closed. For PERFORMANCE.md: size a VirtualList from outside (FlexGrow or a height, plus
  stretch or a width); run the layout audit's floor on the differing tests before blaming a change. Next: step 2.
- 2026-11-19: round 17 step 2 landed (9d427562, 4434e4fa; captures 82fab1f8): the objection to 0d624954 is answered. A
  working-tree event that leaves a diff's texts unchanged keeps its colours (bigrepo 288.7 → 9.4 MB an event, no
  uncoloured frames; real window 266 → 9.4 MB, a 2.8 s blink → none), and one aggressive collection 2 s after a
  text-keeping walk rests gives the memory back: end-of-scene working set 202.6 → 134.1 MB, below the 155.7 MB of the
  build before 0d624954, with 0d624954's revisit win kept (0 gen-2s a revisit pass). Question 72 not needed. The
  orchestrator corrected DECISIONS.md's monitor (the 4K at 150 %, not a 2560×1440 at DPI 144). For PERFORMANCE.md: a
  forced compacting gen-2 frees the heap but keeps committed memory; only `GCCollectionMode.Aggressive` gives it back:
  run it once at rest, between frames. After restoring a reverse edit, rebuild the test project (`--no-build` runs the
  app DLL copied into the test bin). Next: step 3.
- 2026-11-19: round 17 step 3 landed (af76e21c; captures d1041575): a diff's old version takes the lines it shares with
  the new one: −32 % lines walked over the last 200 commits' big files, 0 of 379 pairs differ (fresh and resumed);
  bigrepo Commit open 293.7 → 168.5 MB with colours ~1.3 s sooner in the real window. The desk changed: only the 1440p
  (100 %, 200 Hz) is attached, the 4K is not (read the desk again before each real-window step). For PERFORMANCE.md:
  TextMateSharp's `StateStack.Equals` is not enough to reuse a line's tokens (it ignores a begin that matched to the end
  of its line, which changes `\G` on the next line). Next: step 4.
- 2026-11-19: the user answered: question 69 → (b) (the player bar's bounds, with the one-level change; step 6), 70 → the
  recommendation ((b) now, step 4), 71 → named the Jellyfin account to browse as (kept in memory `aperture-jellyfin` and
  in briefs only: the repository is public).
- 2026-11-19: round 17 step 4 landed (d97b361e; captures 786a6fb8): a file's colours landing recolours the diff rows on
  screen instead of making them again: Junction first file visits −29…−35 % (real window 733.1–868.2 → 479.8–613.4 KB),
  the landing 334.5–347.3 → 79.9–93.7 KB with 0 rows made, a review's landing keeps the focused control (Waiting
  junction-review-focus-colours closed). Question 70's route (a) would add −25…−32 % and one frame less a first visit
  with the diff shown later: not built. The 4K was attached again during the step (read the desk before every hold).
  For PERFORMANCE.md: a virtual row costs ~0.6–0.8 KB an element plus ~0.9 KB a selectable label: keep elements per
  row few. Next: step 5.
- 2026-11-19: round 17 step 5 landed (6506ce68, 9dd31b91; captures fb87a544): each Junction view tab is its own part
  lit through a `Computed`, so a switch builds two tabs, not the toolbar (real window History 174.0 → 127.1 KB, Overview
  100.6 → 53.7, Tags 140.2 → 93.3, Commit 421.5 → 374.6); Vesper with both panes on one folder no longer builds on a
  cursor key while the other cursor is on a file (17.5 → 2.2 KB a key). Question 72 asked (a file ringed as its own
  F3 partner). For PERFORMANCE.md: for a one-of-N selection (tabs, segments) give each item its own part read through
  a `Computed` of the selection, so a change builds only the two items that moved; a Key on a part's root does not
  make its host replace it. Next: step 6.
- 2026-11-19: round 17 step 6 landed (893de300, 80db8b36; captures 05820199): the video player's bar fades through a
  layer of its own size (the Slider and the bar's glyphs report paint bounds; a hidden subtree that only paints is
  skipped): first-fade DXGI local +12 / +24 / +32 MB → +0…+2 MB on Vulkan and GL, with real mpv too; scene-end local
  −4…−20 %, private −11…−18 %; only 2 pixels of the full-screen icon differ by 1/255 during the fade (question 69: (b)).
  The gated UiTests guard needed a 4th hold (the orchestrator allowed it): +2.0 MB with the change, +12.0 under the
  reverse edit, GL and Vulkan. The user answered question 72: (b), never pair a file with itself in Vesper → step 11.
  Lead: `Window.SetRoot(component.Mount())` never mounts the component (its `OnMount` never runs). For PERFORMANCE.md:
  one element with unknown paint bounds makes its faded ancestor window-sized (on GL with mpv it kept 24 MB); number
  every probe launch within a hold (a reused label overwrites its log). Next: step 7.
- 2026-11-20: round 17 step 7 landed (ead504f7; captures 97e0b3cb): a Linux reader that starts after the app now hears
  the next focus move (AtSpiRig: a cursor walk after a late attach 0 → 2 signals a move, eager and served), as the UIA
  bridge did; no signal at the attach (Orca reads the focused state when it starts). For PERFORMANCE.md (testing): a
  served-list probe on synthetic rows sends no selected states and understates selection signals; use real string
  lists. Next: step 8.
- 2026-11-20: round 17 step 8 landed (cb97fd19; captures f16b83fa): a wrapped height ask adds the lines up without making
  a layout (internal, no API): Junction's heights pass 40 → 2.9 KB a Commit step and 101 → 4.4 a Changes step in the
  real window, the prose Commit step 70.3 → 31.8 KB and Changes 131.3 → 34.0 (−55…−74 %); 0 of 2,011,835 sizes differ.
  Together with step 1, a wrapped Junction resize step is now about a quarter of round 16's. Found on the way: Fedora's
  `JunctionAppHostTests.TheBranchesViewShowsABranchCreatedOnDisk` fails 3 of 3 at 984b70f7 (it passed in step 5's Fedora
  run at fb87a544, so step 6 or 7 or the environment): a fix agent bisects it before step 11 (r17fix). For
  PERFORMANCE.md: a height-only text ask must not take a drawn row's layout away (`TextLine.RunsMade`); a zero-allocation
  test of a re-break warms the same widths first. Steps 9 and 10 (measure-first leads) stay queued for round 18's
  survey: the weekly budget is at 81 % with ~2 days to its reset, kept for step 11, the full suite and the release.
- 2026-11-20: the Fedora failure was older than round 17 and a real Linux bug in Junction (05843505): a ref made in a new
  folder (`feature/x`, a tag in a new folder) was never heard, because inotify starts watching a new folder only after
  it hears it made and the refs watcher dropped folder events; it now asks for them. Junction.Tests 1,183 of 1,183 on
  Fedora and Windows. For PERFORMANCE.md (testing): a test that waits on the file watcher can pass on Windows and race
  on Linux; run a Fedora failure alone three times at the last commit known to pass before bisecting. Next: step 11.
- 2026-11-20: round 17 step 11 stopped before any change, as its brief said: F3 is "Compare files", and with no partner
  it opens the diff as "Right file missing" with a copy button, not the file, so question 72's (b) cannot be built as
  asked. Question 72b put to the user with three ways (drop only the ring; F3 does nothing there; F3 opens the viewer)
  [(2)]; step 11 waits (Waiting vesper-file-not-its-own-partner). Round 17's build order is done (8 steps landed, the
  watcher fix, steps 9–10 queued for round 18). Phase → the full suite.
- 2026-11-20: main had moved by 18 commits (plan 19: the digit table with punctuation, right-to-left runs kept whole,
  the pipeline's shaper call counts; Junction's Changes load under index moves; WebView middle-click autoscroll); merged
  into the branch as bfeea6cf, no conflicts (TextPipeline.cs, GitWatcher.cs, JunctionApp.cs, DECISIONS.md auto-merged),
  the merged tree built. Round 17's full suite at bfeea6cf, 02:10–02:28: Windows `HultUI.slnx` 30 projects, 0 failures
  (Junction 1,188 in 10 m 5 s, Core 5,212, Headless 1,822, Text 324, Skia 471); Fedora the slnf (22 projects) and
  Junction 1,188, Meridian 680, Aperture 370, Reel 53 each in a private D-Bus session, 0 failures; docfx 0 warnings, 0
  errors. Phase → release.
- 2026-11-20: round 17 RELEASED. Merged into main 1bd1b956 and pushed (origin/main b727924d in the branch, tree identical
  to the tested branch but the ledger; the primary checkout fast-forwarded behind the guard). CI run 44653899561 green on
  the first attempt (test, test-linux, docs, meridian-keyring on Ubuntu and macOS); "Push on main" green. Round 17 in
  sum: 8 build steps landed, a Junction Linux watcher bug fixed on the way, steps 9–10 queued and step 11 waiting for
  question 72b. Real-app results: a wrapped Junction resize step about a quarter of round 16's (steps 1 and 8), a save
  that leaves a diff's texts as they were keeps its colours (288.7 → 9.4 MB an event), Junction's big-file working set
  202.6 → 134.1 MB, big multi-hunk diffs coloured with 32–45 % fewer lines walked, first file visits −29…−35 %, view
  switches −27…−47 %, the player bar's first fade 12–32 → 0–2 MB of GPU memory. Usage 65 → 85 % of the week. Round → 18,
  Phase survey, in a fresh context after the weekly reset.
- 2026-11-20: the user answered question 72b: (2), "b" — with both panes on one folder, F3 does nothing on a file whose
  only partner is itself (as on a folder) and nothing is ringed. Step 11 goes at the head of round 18's build order as a
  decided item (Waiting vesper-file-not-its-own-partner).

## Log, 2026-11-22 to 2026-11-23, round 18

- 2026-11-22: round 18 survey started in a fresh context (session 00f54f03, after the weekly reset; usage 1 % weekly,
  the 5-hour window 7 %). Main had moved by 5 commits (397d4d73: a control outside the framework can arm text input;
  Aperture's browser-style page history, whole-app keyboard use and New seasons row, aa8b0c6c, 32821b24, e0f1fda7,
  07390651); merged into the branch as 3360c7b3, no conflicts. Moved to the archive by a checked script
  (`archive_r18.py`; every moved line found there, nothing lost): round 16's 10 Landed rows, round 17's build order with
  its closed-from-Waiting note (its untaken steps 9 and 10 copied into Waiting first, with their evidence), questions
  69–72b, and round 16's 123 log lines (2026-11-18, its survey, to the app releases on 2026-11-19). Attached: both
  monitors (the 4K at 150 % primary, 120 Hz; the 1440p at 100 %, 120 Hz, to its left). Steam is running. The eight
  experts survey round 17's build and main's 18 commits outside plan 17 since round 17's survey, in their own worktrees
  on the archive commit b1365f1d, in real windows too (desktop lock `Global\HultUI-r18-desktop`); all eight spawned at
  ~09:45 UTC.
- 2026-11-22: round 18 survey done (reports 1a9cced1..a5ccdffd, `17-reports/r18-*`; all eight spawned at ~09:45 UTC, all
  in by ~10:35; 1 → 8 % weekly, the 5-hour window 7 → 54 %). No expert satisfied. Review objections: cb97fd19 (a size
  ask answered from the width cache leaves a stale wrap range after a return to the opening width; expert 5) → step 2;
  aa8b0c6c (Aperture's Back to a scrolled library lands at the top, against the commit's own promise; expert 6) → step
  3. Round 17 helped the real apps (expert 8: Junction first file visits −22 %, view switches −4…−40 %, bigrepo working
  set at rest 202.4 → 134.9 MB, the player bar's first fade +12 → +2 MB); main's plan 19 merge costs Junction's start
  +7.7 % once a session (low). Expert 7 found round 17's 82.8 % "other" share to be a frame-log trap and the real cost
  of a UIA client: 0.56–0.73 ms a `UiaDisconnectProvider` on the UI thread (step 5). Experts 1 and 4 measured the
  selectable-label wiring apart (−4 % alone headless, −11…−16 % with the children set in the real window): one step,
  separate commits, owner 1. Five Aperture candidates from main's new features (steps 3, 6–9). Merged into a 14-step
  build order headed by the decided step 1; questions 73 (the drag ghost's pixels), 74 (two swapchain images), 75 (keep
  Back's page) and 76 (Aperture with a reader) asked; 8 Waiting items closed, 2 added. Real windows: ~80 guarded
  launches in 17 holds of `Global\HultUI-r18-desktop`, 0 foreground takes, 0 driver events, 0 screen reads; both
  monitors attached throughout. Expert 8 signed in to Jellyfin as the named user. Older scratchpads' publishes have lost
  their DLLs (a cleanup); re-publish. For PERFORMANCE.md: a `SetWindowPos` resize without `WM_ENTERSIZEMOVE` rebuilds a
  Vulkan swapchain every step (stand-ins for a user's drag send the pair); read `Performance` after `EndFrame`, not in
  `FrameRendered`; a picture cache bounded by entries, not bytes, grows with every big picture shown; a component's own
  context-menu provider must survive a patch. Phase → build.
- 2026-11-22: the user answered question 74 → (c) ("b and do the test": 2 images for the 8-bit swapchain, and the
  guarded HDR drag run in step 12), 75 → (a), and 76 → (a) (the message said "75: a" twice; the second taken as 76).
  Question 73: the user asked for the images and the image diff first; the three frames that differ most and a whole
  frame were sent (`r18-painting\images\`). Step 1 is building (agent on `brief-r18b1.md`).
- 2026-11-22: the user answered question 73 → (b) after the images ("It looks fine after the changes so lets go ahead
  with it."): step 11 (b) bounds the drag ghost's layer, with the edge pixels it changes.
- 2026-11-22: round 18 step 1 landed (9643294b; captures 7e8984f3): in Vesper a file is never its own F3 partner, so
  with both panes on one folder and the other cursor on ".." or a folder a cursor key builds nothing (29.2 → 1.2 KB a
  key) and F3 does nothing there, as on a folder (question 72b (2)). The agent also treats the other cursor resting on
  the same file as a self-pair (a walk over it builds twice, 2.0 → 6.5 KB a key over 10 keys). Next: step 2.
- 2026-11-22: the user on step 1's extra call: "keep the self-pair walk as it is" (the other cursor resting on the same
  file stays a self-pair: no ring, F3 does nothing; a walk over it builds on the key onto it and the key off it).
- 2026-11-22: round 18 step 2 landed (0f3134f1, 0908851f; captures 1a3c4222): the objection to cb97fd19 is answered —
  a size ask answered from the width cache puts the layout's wrap range back, so a resize drag after the window returns
  to the width a view opened at no longer breaks every row again (Junction split −21…−22 % a step, real window and
  headless; fa73cd91 −34 %; Vesper's zh drag back to round 17's itemizing). The second commit fixed the first's own
  +0.5 KB on a suite row by reading the range's bytes from the cache entry's weight (8 B a node instead of 16). For
  PERFORMANCE.md: a field added to a long-lived cache entry is paid on every node, so read what the entry already holds
  first; NativeAOT's per-phase UI bytes vary between identical runs, so take exact bytes from JIT and counts from AOT.
  Next: step 3.
- 2026-11-22: round 18 step 3 landed (9b30ec4f, d9a8fffb; captures 8d8ac4a6): the objection to aa8b0c6c is answered —
  Aperture's Back, Forward, Escape, mouse back and rail reopen land where the grid was scrolled, the cursor's card focused
  (the keys after a Back 279.1 + 75.6 KB → 0.4 + 0.4 KB, 0 builds); a wheel is no longer pulled back to the cursor by
  a build; with question 76 (a) Escape to Home focuses a card and Play and Resume name the film for a reader. The desk
  changed: only the 1440p (100 %, 200 Hz) was attached for the real window. Question 77 asked (a page with no cursor
  opened by a number key or the palette). For PERFORMANCE.md: a view that lets go of its elements keeps what its next
  build needs (scroll offset, cursor) in the model; reveal a cursor when it moves, not on every build, or the wheel
  fights it. Next: step 4.
- 2026-11-22: round 18 step 4 landed (b5d33fd3, 69776f8f, adc14de7; captures a99aa8ee): a text field's or selectable
  label's right-click menu acts on the live element after a rebuild (it acted on a detached copy); selectable labels
  wire shared handlers (880 → 248 B to make one); a VirtualList's window move builds no set and no new array. Wheel
  notches in the real window: Junction Commit −12.0 %, History −5.3 %, Vesper's reader −16.2 %, compare −11.5 %;
  step-ab 0 slower on both runtimes, 31 suite rows' bytes down. Found: Meridian's RunnerView tests fail "N builds of the
  results" in 4 of 20 full-suite runs, at the base too (a timing race in the test; CI may hit it) → Waiting
  meridian-runnerview-build-count-flake, to fix before round 18's full suite. For PERFORMANCE.md: an element's own
  wiring uses static handlers that read `e.CurrentTarget` in one exact array; an element's own delegate never goes in a
  public property a patch copies. Next: step 5.
- 2026-11-22: round 18 step 5 landed (ea71cc0a; captures 5f4d73e5): with a screen reader or any UIA client asking, the
  providers a frame lets go are told to UI Automation on a thread of their own: Junction's palette close 8.2–8.9 → ~1.0
  ms wall (−88…−89 %), the first Commit open −13…−18 %, the first palette Down's 3–5.5 ms disconnect off the UI thread;
  the same events reach the client. For PERFORMANCE.md: `UiaDisconnectProvider` costs ~0.6 ms on the UI thread with a
  real client (headless never shows it); a test that reads `ProviderDisconnected` flushes first; compare timing-dependent
  reader event streams across several runs as sets of variants. Next: step 6.
- 2026-11-22: round 18 step 6 landed (db783234; captures 4a1848a2; the declined part in DECISIONS.md): Aperture keeps
  its heroes by their bytes and frees one let go at once: after 20 item pages on the real server private −7.1 %, working
  set −6.0 %, DXGI local −7.5 %; back at Home −7.6 %. The survey's ~+600 MB over 20 pages did not exist (heroes were
  already capped at 4: +179 MB). Dropping the decoded copy after upload (−67 MB) declined: no device-loss path. Lead →
  Waiting skia-rest-purge-vulkan (a rest-time `PurgeUnusedResources`, ~−70 MB at Aperture's Home). For PERFORMANCE.md: on
  NVIDIA Vulkan GPU textures and staging buffers count in private bytes, ~1 s behind a purge; a probe's own output must
  never contain the driver's stop marker (`MEM `). **Paused by the user after step 6 (2026-11-22, "Pause after step 6 and
  resume at midnight"):** a one-time timer re-runs the loop at 2026-11-23 00:00 local. Next: step 7.
- 2026-11-23: round 18 step 7 landed (47392330, 67cc7596, question 77 (a) 7bae3d82; captures 68b1c2bf): Aperture's title
  bar and rail build only when what they show moved, by a value compared on every app build (no call site marks a part;
  the forced-build oracle green), and each rail door is its own kept part. Headless Enter 167.4 → 72.9 KB (−56 %), Forward
  78.7 → 32.9 (−58 %), library first open 753.6 → 564.8 (−25 %), a paging build 237.6 → 139.9; real window Enter 180.4 →
  86.4 KB, part builds 4 → 1. Question 77 (a): every way into a page hands its first card the keyboard (Aperture has no
  command palette; a click or Tab during a slow load keeps the keyboard). For REACTIVITY.md / the guidelines: compare a
  part's value on every build rather than list call sites that mark it; read loaders untracked in the owner's compare; a
  kept part is outside the window's tree during the owner's build (`IsInTree`/`IsHosted` false), so check focus after
  it; make per-item parts once and keep them by slot. Known quirk, unchanged: after a sign-in to another server the rail
  shows the old server's libraries until the new list lands. Next: step 8.
- 2026-11-23: round 18 step 8 landed (e8b37be9; captures c706194c): an Aperture picture that lands goes into the element
  that waits for it, keyed by its URL, with no view build (cards, heroes, cast faces). Headless library first open
  1,109–1,150 → 594–600 KB (−47 %, builds 12–13 → 4), a film page 376 → 211 KB, a season page 441.5 → 202; real window
  library first open 1,413–1,424 → 604 KB, ten Downs 1,895 → 947 KB; 33 of 33 frames byte-identical; step-ab clean both
  runtimes. Suite proposal (k) closed as `ArtworkLandingTests` (the suite references no app). Two side fixes the landing
  builds had masked (a taller window's new grid row asks for its page; a full build after a 404 makes the same tree).
  For the guidelines: builds triggered by landings can hide a missing reader of the window size. Leads → Waiting
  aperture-postercache-slot-stall and reconcile-keyed-match-alloc. Next: step 9.
- 2026-11-23: round 18 step 9 landed (62377b72; captures 6a31a0ab): each Aperture Home shelf is its own part kept by its
  row key, and a page turn builds only that shelf. Headless a Right that turns a page 98.0 → 80.2 KB (−18 %), a cached
  Down/Up turn 67–68 → 50.9 (−24…−26 %), after leaving another shelf 121.4 → 81.1 (−33 %); Home's start +1.0 %, Back to
  Home +2.1 % (3 host elements); real window a Right that turns 122.9 → 107.4 KB; 23 of 23 frames byte-identical;
  step-ab clean both runtimes (JIT pair 1's RowHeights rebuild rows the known noisy row). Suite proposal (j) closed as
  `HomeShelfTurnTests`. Main has moved on by 9 commits (framework ContextMenu, Button, Dropdown, TableView, Application,
  and 05cbcb5e Aperture Up/Down shelf to shelf): Waiting release-merge-main-shelf-arrows records the conflict and the
  tests to rewrite at the release merge. Leads → Waiting part-place-stale-double-build and aperture-poster-card-cost.
  Next: step 10.
- 2026-11-23: round 18 step 10 landed (58a4fc26; captures 5dd08706): Junction's one collection at rest also runs after
  a big colour walk that finished (≥ 2,000 lines or ≥ 32 MB allocated on the worker) and waits for 2 s without input.
  Real window working set at rest after the Commit open 123.1 → 98.0 MB (−20 %), after 3 first visits 133.0 → 101.5
  (−24 %), committed 40.9 → 10.1; jrepo 0 collections; pauses 4.3–6.6 ms, one a rest, no late frame; step-ab clean.
  For PERFORMANCE.md / probes: `GC.GetGCMemoryInfo().TotalCommittedBytes` is as of the last collection, so it reads
  stale or 0 at rest; read working set or private bytes there. Next: step 11.
- 2026-11-23: round 18 step 11 landed (d83d41f4, c690d047 (question 73 (b)); captures b6c37eea): a number field reports
  where it paints, so Vesper's faded counter row fades in its own layer (layer 1.198 → 0.041 Mpx a frame; real window GL
  DXGI local at the end 30.2 → 22.3 MB, −26 %; Vulkan −9 %; pixels byte-identical); the drag ghost fades in a layer of
  its own size (2.916 → 0.026 Mpx a frame; Junction's drag GL 40.3 → 28.4 MB, −30 %; Vulkan −13 %; drag frames differ
  by ≤ 6/255 as the user accepted). step-ab clean. For PAINTING/DRAG-AND-DROP: the drag ghost is a faded group like any
  other, so one element with unknown bounds in a drag source (a Canvas) makes every drag frame window-sized, and Skia
  keeps that texture on GL and Vulkan alike. Next: step 12.
- 2026-11-23: round 18 step 13 landed (5d11e2f4; captures 3071d42f): a right-to-left paragraph keeps a wrap range for
  the widths its breaks hold for. Vesper's Arabic reader drag headless 83.4 → 20.2 KB a step at 1,440 (−76 %), 120.7 →
  48.2 at 960 (−60 %); real window 158.5 → 27.5 KB a step (−83 %), BiDi layouts 19,080 → 85; 0 of millions of sizes and
  layouts differ; 164 frames byte-identical; step-ab time clean. Three suite rows allocate more (+23 % / +9 % on the BiDi
  resize rows, an artefact of 5 timed steps after a fresh session, −71…−73 % over 200 steps; +4 % on 2,000 unique emoji
  labels, a range entry each): kept on the real-app case, Waiting suite-bidi-rows-fresh-session. For PERFORMANCE.md: a
  suite row timing a few steps after a fresh session turns a deferred one-time cost into an allocation increase — check
  a longer run before calling it a regression; headless scenes that resize before the drag can hide first-drag costs
  the real open-then-drag shows. Next: step 14, then step 12.
- 2026-11-23: round 18 step 14 landed (d8799dbb; captures 25264ca3): a Junction diff row's line numbers and sign are
  labels of the row, not labels in boxes, and a missing number is a margin. Unified rows 9 → 5–6 elements, 7.3–8.2 →
  5.0–5.2 KB; real window bigrepo first visit 810.3 → 712.6 KB (−12.1 %), ten notches 286.9 → 234.2 (−18.4 %); split
  −3…−4 %; 144 frames byte-identical; step-ab clean. For LAYOUT.md (written): the layout weighs a shrink share by the
  outer size, margins included, unlike CSS. Question 78 asked (a wrapped row's numbers sit on its last visual line,
  left-aligned; not perf). Next: step 12 (the 4K still absent at 08:34).
- 2026-11-23: round 18 step 12 landed (e3831bd3; captures 734c48e6), the round's last build step: on Windows the 8-bit
  MAILBOX swapchain at the window's size takes 2 images; the drag's over-allocated one, FIFO, IMMEDIATE, F16 and off
  Windows keep 3. On the 1440p (the only monitor) Aperture's sign-in page −14.5 % / −17.3 % DXGI local, Reel SDR −1.5 % /
  −4.6 %; frames equal; drag waits as before (the drag keeps 3). The approved HDR run was not held (the 4K absent all
  step): F16 stays at 3, Waiting f16-two-images-hdr-run. Two FIFO probe tests failed on the 200 Hz HDR display on
  unchanged FIFO code, unproven at the base: Waiting vk-fifo-probe-tests-200hz, to check at the base before the release.
  For the guidelines: `scripts/wsl-test.sh` already passes `-c Release` (passing it again makes `dotnet test` print its
  help, and a grep-filtered log then looks clean while nothing ran); docs/PERFORMANCE.md does not exist — the "For
  PERFORMANCE.md" notes in this log need a home (the plan's guidelines file). Build steps done; next: the pre-suite fixes
  (meridian-runnerview-build-count-flake, vk-fifo-probe-tests-200hz at the base, question 78 if answered), then the
  full suite.
- 2026-11-23: round 18 pre-suite work (one agent): main merged into the branch (5ea78f1e: keyboard context menus,
  mnemonics, Dropdown/DatePicker, TableView sort, light/dark, the long-range scrollbar, Aperture's shelf-to-shelf
  arrows; three conflicts resolved, `HomeShelfTurnTests` rewritten); fa24cae2 proves step 4's own-menu change with
  783be68f's keyboard menus; the Meridian RunnerView flake gated (cee9143c); main's own red Windows test
  (`ScrollbarRegressionTests.ATextArea_DrawsItsBarAsBefore`, CI run 45062007836, the system font's line height) pinned
  to fonts with a baseline from a47b9ac3 (cfc0d30f; Linux unverified). The FIFO probe failures are pre-existing (base
  and HEAD alike). A whole-solution run on the merged tree: 15,134 tests, only the scrollbar test failing (now fixed).
  Found: label-focus-no-clipboard (Waiting). main moved again meanwhile (74e7ba9c, another contributor: a pixel frame
  uploaded once per version on the GPU renderers): the full-suite agent merges it first. Next: the full suite.
- 2026-11-23: round 18 full suite (one agent) at 3135bacc (main's 74e7ba9c merged with no conflicts: a pixel frame
  uploaded once per version on the GPU renderers, beside step 11's `TreePaintBounds` and step 12's image counts),
  11:08–11:26 on an idle machine: Windows `HultUI.slnx -c Release` 30 projects, 0 failures (Junction 1,203 in 9 m 49 s,
  Core 5,305, Headless 1,913, Text 324, Skia 484, Vesper 964, Meridian 680 with the gated RunnerView tests, Aperture 462,
  Reel 53; UiTests 25 passed and 125 skipped without `HULTUI_UITESTS`); Fedora the slnf's 22 projects and Junction 1,203,
  Meridian 680, Aperture 462, Reel 53 each in a private D-Bus session, 0 failures; the pinned scrollbar baseline
  (cfc0d30f) passes on Linux; docfx 0 warnings, 0 errors. One new compiler warning: CS0419 (an ambiguous cref) at
  `src/HultUI.Text/MeasurementCache.cs:393` from 0908851f's new `TryGet` overload (internal; fix in the next round).
  Phase → release.
- 2026-11-23: round 18 RELEASED. Merged into main a92f1c4f and pushed (gated: origin/main 74e7ba9c was in the branch
  and unchanged before the push; the tree identical to the tested 3135bacc outside docs/plans; the primary checkout
  fast-forwarded behind the guard). CI run 45156444317 green on the first attempt (test, test-linux, docs,
  meridian-keyring on Ubuntu and macOS); "Push on main" 45156441081 green; main's Windows red from the scrollbar test
  (run 45062007836) fixed by cfc0d30f. Round 18 in sum: 14 build steps landed (60 commits), the user's pause after step 6
  and resume at midnight, step 12 run last for the 4K (absent; F16 stays at 3 images, the HDR run owed). Real-app
  results: Aperture a film page open −56 % (parts), a library first open −47 % (pictures land in place), Forward −58 %,
  a Home shelf turn −18…−33 %, heroes private −7 %, sign-in page DXGI local −14…−17 % (two images); Junction working set
  at rest after big walks −20…−24 %, diff rows −12…−18 %, the drag ghost's GPU memory −30 % on GL; Vesper's Arabic
  reader drag −83 % a step, the Multi-rename counters' GPU memory −26 % on GL; context menus act on the live element
  after a rebuild; Back in Aperture lands where it was and every way into a page focuses a card. Open: question 78.
  Round → 19, Phase survey; the loop stops here and round 19 starts in a fresh context.

## Log, 2026-11-24 to 2026-11-25, round 19

- 2026-11-24: round 19 survey started in a fresh context (session e91920b9; usage 33 % weekly, the week resets
  2026-11-29 03:00 UTC; the 5-hour window 1 %). Main unmoved since the release (a92f1c4f). Moved to the archive by a
  checked script (`archive_r19.py`; every moved line found there, nothing lost): round 17's 9 Landed rows, round 18's
  build order with its closed-from-Waiting note, two Waiting items the release closed (the Meridian RunnerView flake,
  gated in cee9143c and green in CI; the release merge's shelf arrows, done in 5ea78f1e), questions 73–77 (78 stays),
  and round 17's 116 log lines (2026-11-19, its survey, to question 72b's answer on 2026-11-20). Attached: only the
  1440p (2560×1440 at 100 %, 200 Hz, primary); the 4K is not. Steam is running. The eight experts survey round 18's
  build and main's 8 commits outside plan 17 that the round merged, in their own worktrees on the archive commit, in
  real windows too (desktop lock `Global\HultUI-r19-desktop`).
- 2026-11-24: round 19 survey done (reports 4ad4eba6..2464e2ee, `17-reports/r19-*`, with expert 4's addendum; all eight
  spawned at ~07:55 UTC, all in by ~08:40 UTC; 33 → 40 % weekly, the 5-hour window 1 → 53 %). No expert satisfied. Review
  objections: ea71cc0a (a served list item raised before the worker tells its eager twin gone: a reader loses the focus
  event in 4 of 12 Vesper crossings past 200 entries; expert 7) → step 1; e8b37be9 (a picture body that stalls keeps its
  slot and every page after it; experts 4 and 6; the real server never stalled one, expert 8) → step 2; 783be68f
  (Shift+F10 and Menu open nothing in Junction's lists, not perf) → question 81; 559aeffb (Alt repaints every app's
  root) → step 11 (b). Round 18 helped the real apps (expert 8: Aperture item page from Home −85…−96 %, library first
  open −35…−48 %, a shelf page turn −67 %; Junction first visits −18 %, diff wheel −27 %; Vesper rename GPU −26 %);
  main's 8 commits cost no app anything. Expert 3 found the shared Junction fixture `r14-gl-vulkan\jrepo` with 3,049
  tracked files deleted (checked: `git status` 3,049 D) and Junction keeping that whole diff parsed (640 MB heap):
  forwarded to every running expert; experts 4 and 8 measured it on purpose (+63 % working set at 267k changed lines) →
  step 7. Expert 4's stalled-body finding was forwarded to experts 8 (real server) and 6 (review); expert 1's tree-key
  candidate to expert 6, who took it as owner. Merged into a 13-step build order; questions 79 (keep Back's page,
  question 75 again), 80 (Name raises of unfetched items, question 64's (b)) and 81 (Junction's keyboard row menus)
  asked; 8 Waiting items closed, 3 added. Real windows: 94 guarded launches in 17 holds of `Global\HultUI-r19-desktop`,
  0 foreground takes, 0 driver events, 0 screen reads; only the 1440p attached (100 %, 200 Hz, HDR on). Expert 8 signed
  in to Jellyfin as the named user. For PERFORMANCE.md: on NVIDIA Vulkan a purge's private bytes fall 2–4 s later, and
  GL purges give no DXGI memory back; a time-based Skia purge never frees upload staging (a scratch purge does); a
  download's body read needs its own deadline (`HttpClient.Timeout` covers the send); a disconnect moved off the UI
  thread must still precede a raise on an element with the same runtime id; a list's row drop should not re-lay out the
  view around it; check a shared fixture's `git status` before measuring. Phase → build.
- 2026-11-24: round 19 step 1 landed (15ce0b4b; captures 6618b3d7): the objection to ea71cc0a is answered — a raise on a
  list item served on demand waits on the disconnect thread until the old eager provider with its runtime id is told
  gone, and later raises queue behind it, so a reader never loses the focus event entering a big Vesper folder (4/12 and
  7/12 lost → 0/12 with both client modes, 0 tells on the UI thread, the palette close's disconnects still all on the
  worker); step-ab clean on both runtimes. The agent used a 4th desktop hold (20 s) for the UIA UiTests. For
  PERFORMANCE.md / ACCESSIBILITY-PLAN.md: UI Automation knows an element by its runtime id, so a late
  `UiaDisconnectProvider` also kills a new provider with that id already handed out or raised on — order any deferred
  tell before raises and hand-outs that share its id; raising from the MTA disconnect thread reaches out-of-process
  clients. Testing: PowerShell variable names ignore case; compare timing-dependent reader streams as sets of variants.
  Next: step 2.
- 2026-11-24: the user answered questions 79–81 with the recommendations ("I go with your recommendations for 79-81"):
  79 → (b), keep one Aperture page for Back (step 12); 80 → (b), no Name change for a UIA item no client was given (step
  10); 81 → (a), the framework asks a focused list's current or selected row for its menu (step 13). Round 19 step 2
  landed (3132bead, 02aa5ede; captures 26a06925): the objection to e8b37be9 is answered — a picture download's 30 s
  deadline covers its body, so a stalled transfer frees its slot (8 stalls: 0/4 healthy pictures at 60 s → 4/4 by 40 s),
  and waits whose element left the window go after a frame (the stalled-body leak 41.06 → 2.83 MB heap); healthy runs
  and the real window unchanged; Junction's markdown pictures get a 1-minute deadline. For REACTIVITY.md (written): a
  list of refs kept for a later event drops off-window refs only after a frame, never inside a build, and keeps the
  newest ref per element. For probes: an in-memory stuck stream with no token is collectable, so it under-reports what a
  stalled socket keeps. Next: step 3.
- 2026-11-24: round 19 step 3 landed (acf21785; captures b55db653): a Vesper Tab or a click into the other pane
  recolours the two path trails' active-pane element in place instead of building both trails: Tab −82…−83 % headless
  and −80 % in the real window (82.5 → 16.4 KB a Tab, 61 → 9 elements made), a click −59…−64 %; frames byte-identical;
  step-ab clean. For REACTIVITY.md (written) and the guidelines: when a view-only change moves one colour in a part,
  recolour the live element through a `Ref` rather than build the part, and use `Restyle` where the element has a hover
  style; a test of the hover case hovers before the full-build oracle runs, because the forced rebuild repairs the
  resting look and hides the bug. Next: step 4.
- 2026-11-24: round 19 step 4 landed (d2fa02ee; captures bb3a632a): a Vulkan window that has drawn no frame for 30 s
  purges the GPU textures and upload staging its last frame did not use: Aperture at rest after a walk DXGI local
  −39…−44 % and private −16 %, after 6 item pages local −17.5 %, non-local −47 %, private −13 % (after a second rest
  −35…−53 % and −21…−23 %); Back and Forward re-upload in their one frame (+1–1.4 ms render, no blank frame), frames
  byte-identical, idle wakes unchanged, GL excluded. The agent used 3 app holds plus 7 short holds for the Vulkan
  UiTests and probe tests, past the brief's 3 (0 foreground takes, 0 driver events). Lead for expert 2: the first purge
  keeps what only the frame before the last drew (the page a Back left: 3.1 MB of grid posters, 11.5 MB for an item
  page); it goes at the next rest. For PERFORMANCE.md: a rest measured from Aperture's start crosses its 30 s
  `FirstSeasonLook` frame; after a purge private bytes keep falling in steps for up to ~9 s. Also added to Waiting (from
  the grid comparison session, at the user's request there): grid-tableview-keeps-rows and
  grid-tableview-column-virtualization, for round 20's survey. Next: step 5.
- 2026-11-24: round 19 step 5 landed (ee20ace5, 119028a0; captures 964e6dcf): a VirtualList's row-state change no longer
  re-lays out the view around the list (Junction Files and Commit tree keys: measures 227–242 → 0–1 a key, layouts 59 →
  8 and 32 → 9 in the real window; frames identical), and a selectable label focused from code or by a reader gets the
  clipboard. The orchestrator kept (a) on the scaling bar: its UI-thread minimums were −4 % in one hold and −6 % in the
  other (medians −6…−11 %), under the 5 % time bar in one hold. Lead → Waiting
  layout-list-realize-resets-ancestor-caches (rows made at draw time still reset every ancestor's MeasureCache). The two
  grid leads now cite commit 60b5c233. For PERFORMANCE.md / ACCESSIBILITY-PLAN.md: a reader's refresh schedule rode on
  layout marks — a change that drops a layout mark keeps a BoundingRect notification. Next: step 6.
- 2026-11-24: round 19 step 6 landed (ebdeae54; captures 8c623f48): Junction's Files and Commit trees move the cursor on
  the live list (`CurrentIndex` with `RenderWithState`) instead of building the view: real window a folder key 52.2 →
  7.9 KB (Files, −85 %) and 72.9 → 8.8 (Commit, −88 %), builds 1 → 0; a Down at the list's end 45–60 → 0.3 KB headless;
  frames byte-identical; a reader hears the same events. With step 5, a tree key now makes two rows and lays out 8
  boxes. For PERFORMANCE.md / REACTIVITY.md: a cursor or other state stored in every list item forces a whole-view build
  to move it — keep it in `CurrentIndex` with `RenderWithState`, set it on the live list (check `IsInTree`), and build
  nothing on a key that moves nothing; tests that pin "a key rebuilds the view" can hide keys that moved nothing. Next:
  step 7.
- 2026-11-24: round 19 step 7 landed (7578917c, 3b324619, cf499fa8; captures 22a71b8e): Junction no longer parses and
  keeps every uncommitted change at start: past d9a59972's 262,144-character cap a side keeps the files that fit and
  reads the rest on first show (two rows read ahead). A big deletion's start 256.1 → 20.0 MB allocated and heap 86.7 →
  4.7 MB headless; real window src+tests deleted heap 53.0 → 7.6 MB, working set 172.8 → 110.5 (−36 %); clean
  repositories and the Changes view's open and walk unchanged; step-ab clean. On the way: `git diff` refreshes the index
  under index.lock even with `--no-optional-locks` (git 2.53), so read-only diffs pass `-c diff.autoRefreshIndex=false`
  (cf499fa8); two ChangesPatchTests races fixed before three green runs. The step took ~2 h (three Windows runs of
  Junction.Tests). For PERFORMANCE.md: a preload keeps lists and the first item, not every item's detail; a background
  read-only `git diff` needs `-c diff.autoRefreshIndex=false`. Next: step 8.
- 2026-11-24: round 19 step 8 landed (c994a2e3, 766493c8, b50b212e, d6205749, 5951ea61; captures 534eeb98): a TextArea
  line keeps the widths its rows hold for, so a resize step re-searches only lines whose breaks move: Meridian's archive
  response at 960 −57 % UI KB and −70 % UI-thread cycles a step in the real window, big ja+zh −75 % cycles (bytes +6 %),
  Junction's Files body −36 % cycles; 0 of ~70 M rows differ on Windows and Fedora; the BiDi and plain wrap resize suite
  rows warm before timing (new baselines). The agent fixed its own first-commit regression (a minified open +9…13 %)
  before keeping it. c994a2e3's body names `LruCache.Add` "PutMissing" (534eeb98 corrects it). For PERFORMANCE.md: a
  drag's bytes are first-time cuts and prefix tables at widths new to them — time a second drag and UI-thread cycles
  before crediting bytes; a survey's per-line "same rows" bytes overstate what a skipped search saves; one-time cache
  growth can land in either side's drag, so sum the whole run; a local function that captures a hot loop's locals can
  slow the JIT loop. Next: step 9.
- 2026-11-24: round 19 step 9 landed (43e92a52; captures 8fcc00f5): Vesper's viewer and diff stop their colour walk when
  the view closes or moves on (the walk after a close 31–36 MB → 0), and a big walk gives its memory back once Vesper
  rests 2 s: real window working set at rest after an 8,000-line file −15 %, after three quick flips −19 %, committed
  30.7 → 9.5 MB; one 5 ms pause, no late frame. The desk changed: the 4K (3840×2160 at 150 %, 120 Hz) is attached again
  and primary, with the 1440p beside it. For the guidelines (NATIVE-AOT.md written): a walk whose result nobody will
  take gets a token its view cancels; a 2,198-line file finishes its walk inside 150 ms and so triggers the collection.
  Tooling: CommanderApp.DiffHighlight.cs holds two NUL characters (key separators), so the edit tools refuse it: edit it
  with a script. Next: step 10.
- 2026-11-25: round 19 step 10 landed (6af9bd17; captures 2ee684a1; question 80 (b)): with UIA, a list item no client
  was given raises no rename, so a Vesper navigation between folders of ≤200 entries with a reader-like client is 6.3 →
  1.8 ms a frame (median, −73 %; focus-only −45…−50 %), 12,384 → 834 provider calls on the UI thread; the client hears
  the same focus, selection, bounds and structure events, only the renames of rows it never had are gone (the reader's
  focus target is exempt). For ACCESSIBILITY-PLAN.md (written): on UIA a native object is the "a client has this
  element" signal; tell a client nothing about an element it never got, except the reader's focus. The user (2026-11-25,
  in chat): "Run the HDR test after step 10 but you have to keep the monitor from going to sleep. It's an OLED screen
  with a wash cycle. I don't know when it will wash the pixels but if it does, don't be too surprised." → Waiting
  f16-two-images-hdr-run runs now as step 10b (expert 3, the 4K attached): the display held awake
  (`SetThreadExecutionState` in the driver, the session's keep-awake), no display setting changed (HDR off → stop and
  report), an OLED pixel-refresh mid-run → wait for the 4K, discard and re-run once. Next: step 10b, then step 11.
- 2026-11-25: round 19 step 10b, the user's approved HDR run on the 4K (HDR on, 00:14–00:28 UTC, 2 holds, the display
  held awake, no OLED wash, 0 driver events, 0 foreground takes): two images on the F16 swapchain save 180 MB of DXGI
  local at a maximized size (−21 %) with playback, fades and Reel's drags as good as three (1 of 239 drag frames waited
  over 1 ms), but the probe's f16-mailbox drag test hung at 2 images (killed after 60 s; ~940 ms at 3), so **F16 keeps
  3** and nothing was committed (Examined; Waiting f16-two-images-drag-hang; the old f16-two-images-hdr-run closed). For
  the guidelines: run `ADrag_OverAllocates(f16-mailbox)` before any real-window image-count run on F16 (the probe's
  back-to-back drag found a deadlock the app's timer drags missed); never put a 4K half-float capture inside a stall
  watchdog's window; the probe's `--frame-counter` needs a capture path. Next: step 11.
- 2026-11-25: round 19 step 11 landed in part (1cc5725f; DECISIONS.md 919886b8; captures 70d4edd6): Alt no longer draws
  a frame in a window that shows no mnemonic (2 frames an Alt press → 0 in all five apps). The hero band (a) saves 8–10
  % private and 6–9 % DXGI local on the real Jellyfin at 150 %, but its frames differ by one level in up to 0.064 % of a
  hero's pixels: reverted and asked as question 82 (images on request). The 4K was attached at 150 % throughout; no OLED
  wash; expert 2 signed in to Jellyfin as the named user. For PERFORMANCE.md: cutting a picture that Skia draws from a
  source rectangle changes pixels (sampling coordinates round differently); measure picture sizes on the real server,
  whose originals cap them. Next: step 12.
- 2026-11-25: round 19 step 12 landed (d3a18814; captures b7177e38; question 79 (b)): Aperture keeps the one page Back
  returns to, so Back to Home is 293.6 → 15.0 KB (−95 %) and to a grid 285.7 → 34.4 KB (−88 %) in the real window,
  frames byte-identical, the kept page dropped on sign-out, scale, theme, data changes and another page; +0.27 MB held
  while away, flat over 100 cycles. Found: a step 2 test race on Fedora (a PosterCache test sees a stalled body still
  Pending, not Failed: 1 failure in the first full run, 1 in 3 runs alone) → Waiting postercache-stall-test-race, to fix
  before the full suite. Leads: `_arrivalFocus` holds the last item's page (at the base too); updating a live element's
  kept state after an in-place ring move would remove the first Back's card remakes, but needs framework API. For
  REACTIVITY.md (written): keep a page by moving it under an unattached holder, not by removing it, and put it back
  before its build. Next: step 13.
- 2026-11-25: round 19 step 13 landed (fa6f96e2; captures e0510a76; question 81 (a)): in a focused list, Shift+F10 and
  the Menu key open the current or selected row's menu, anchored under the row, with the reader events of other menus;
  Junction's History commit menu now opens from the keyboard. The brief's premise was wrong for the other views:
  Junction's Files, Commit and Changes views (and the 14 other row-menu lists) hold no focus, so their keys still open
  nothing → question 83. For the guidelines (FOCUS.md written): a list must hold the focus for its row menus to be
  reached from the keyboard, or the app handles the keys itself. The round 19 build order is done (13 steps and step
  10b; step 11 (a) waits for question 82). Next: the pre-suite work (postercache-stall-test-race; main merged if it
  moved; question 82 if answered), then the full suite.
- 2026-11-25: round 19 pre-suite work (one agent): main merged into the branch (c0f88703, no conflicts: a typed date
  field 42c83a20, a time field's seconds e5c16a3c, `IsHitTestVisible` across a patch 1a709404, owned windows / show
  without activation / frame border colour a31a13d1, files on the Windows clipboard 00eb2bbf; each checked against this
  round's steps 4, 5, 11, 12 and 13: no shared state); Core, Headless, SDL3, Skia, Media and Aperture pass on the merged
  tree. postercache-stall-test-race fixed (0e5f71a4: the test waits for all 12 downloads to land through the cache's own
  callback, no clock; Fedora alone 3/20 failed before, 0/20 after; Windows at 2-core affinity 0/20; still fails without
  the body deadline) — closed. Main's CI was red once at a31a13d1 on Junction's
  `CommitPatchTests.AnotherCommitsDetail_LetsTheShownOneGo` (its commit message says it fails the same at 00eb2bbf) and
  green at 1a709404 and 42c83a20: the full suite tells flake from failure. Next: the full suite.
- 2026-11-25: round 19 full suite (one agent) at 5497f65d, main unmoved since 42c83a20: Windows `HultUI.slnx -c Release`
  30 projects, 14,955 passed, 254 skipped, 0 failed (Core 5,312, Headless 1,960, Skia 488, Junction 1,230, Vesper 968,
  Aperture 473, Meridian 680, Reel 53; UiTests 25 passed, 131 skipped without `HULTUI_UITESTS`); Fedora the slnf's 22
  projects and Junction 1,230, Meridian 680, Aperture 473, Reel 53 each in a private D-Bus session, 0 failed (every new
  test of the round ran there but the 10 `[WindowsFact]` `UiaDetachedElementTests`); docfx 0 warnings, 0 errors.
  Junction's `CommitPatchTests.AnotherCommitsDetail_LetsTheShownOneGo` passes in Release (alone 3/3, 2-core 3/3; it
  fails only in Debug, known); main's red CI at a31a13d1 was Aperture's
  `ApertureAppHostTests.AHeroIsAskedForAtTheDevicePixelsItCoversAndAgainWhenTheyOutgrowIt` (a 5 s wait after the held
  backdrop is released, 22 s on the runner; passes here 5/5 at 2-core affinity; likely the picture encoded and decoded
  after the hold on the thread pool, as the sheet flake 535a63e0 fixed): main's test, left for CI to watch. Phase →
  release.
- 2026-11-25: round 19 merged into main 8130a03b and pushed (gated: origin/main 42c83a20 was in the branch and unchanged
  before the push; the tree identical to the tested 5497f65d outside docs/plans; the primary checkout fast-forwarded
  behind the guard). Waiting for CI: runs 45548652936 (CI) and 45548651174 (Push on main).
- 2026-11-25: CI run 45548652936 on 8130a03b: test-linux, docs, meridian-keyring and Push on main green; Windows `test`
  red on round 19's own `KeptPageTests.APageWhoseDataChangedWhileAway_IsBuiltAgain_OrPatched` ("the patched Home draws
  another frame than a full build: 4622 pixels differ in x 657–782, y 841–877"), identical on the re-run: deterministic
  on the windows-2025 runner, not a flake (it passed in the full suite here and on Fedora). A fix agent (expert 6) finds
  what differs there and why on the runner, then fixes it on the branch; the release waits. The fix (one agent, expert
  6): the differing box is the "Marked watched" toast left from the test's first half (2.6 s on the session's virtual
  clock, then a 0.18 s fade); `Rest()` pumps 250 ms of real time, so one more frame a Rest on the runner fades it
  between the two compared frames (reproduced locally with Rest at 265–360 ms: the exact CI message). Step 12 has no
  defect and fonts are not involved. d74c3c78 (test only): the kept page's frame checks wait the toast out, and
  `Pixels()` fails if a toast is in a captured frame; the reverse edit fails; KeptPageTests 8/8 at every Rest from 150
  to 600 ms, at 2-core affinity and a 1 ms timer; Aperture.Tests 473 on Windows, 2-core and Fedora. For the guidelines:
  a frame comparison in a test waits out toasts and other timed overlays, which run on the session's clock while a rest
  pumps by real time.
- 2026-11-25: the fix merged into main 5dffc6c5 and pushed (gated: origin/main 8130a03b unchanged; the tree identical to
  the branch; the primary checkout fast-forwarded behind the guard). Waiting for CI: runs 45559316130 (CI) and
  45559315389 (Push on main).
- 2026-11-25: round 19 RELEASED. Merged into main 8130a03b and pushed (gated); CI run 45548652936 red twice on round
  19's own `KeptPageTests` frame check (a "Marked watched" toast fading between the two compared frames on the slower
  runner), fixed in the test (d74c3c78), merged 5dffc6c5 and pushed; CI run 45559316130 red on attempt 1 on a pre-round
  SaveFrame test race (Waiting saveframe-request-png-race) and green on attempt 2 (test, test-linux, docs,
  meridian-keyring on Ubuntu and macOS); "Push on main" 45559315389 green. Round 19 in sum: 13 build steps and the
  approved HDR run (13 kept, one part measured and asked as question 82, F16 two images declined after a probe hang).
  Real-app results: Aperture Back −88…−95 % (the kept page), GPU memory at rest −17…−44 % on Vulkan, stalled picture
  downloads no longer leak; Vesper a Tab −80 %, a closed viewer's colour walk stopped and its memory given back;
  Junction tree keys −85…−88 %, a big uncommitted change −36 % working set, keyboard row menus in History; Meridian's
  and Junction's TextArea resize −36…−75 % UI-thread time; with a screen reader, Vesper navigation 6.3 → 1.8 ms and no
  lost focus event entering a big folder; Alt draws no frame without a mnemonic. Usage 33 → about 64 % of the week.
  Round → 20, Phase survey; the loop stops here and round 20 starts in a fresh context.
- 2026-11-25: questions 82 and 83 answered. 82 → (b): the user saw the two most-changed frames (round 19 step 11's
  real-window saves, base and change, 1440×900 and filling the 4K, before / after / differing pixels marked, and a 12×
  zoom) and found them the same. The saved patch outlives the scratchpad as branch `claude/q82-hero-band` (ad75ec20,
  local, unverified). 83 → (a). Both head round 20's build order as decided steps 1 and 2.

## Needs the user, rounds 18–21

Answered 2026-12-06 (moved from the ledger the same day). Answers: 78 → (a), 84 → (a) plus a CHANGELOG.md note for
the user's own sideways-scrolling table app, 85 → (a), 86 → (a), 87 → (c), 89 → (b) (done by the orchestrator),
90 → (a) (the sidebar first) and 91 → (a); round 21's steps 8–12. Question 88 stays open in the ledger.

78. **Junction: where a wrapped diff row's line numbers sit** (step 14, r18b14; not perf): today a wrapped row's line
    numbers are left-aligned and sit on the row's last visual line (step 14 kept that and its tests pin it). Most diff
    viewers put them on the first line, right-aligned. (a) Move them to the first visual line, right-aligned (pixels
    change in wrapped rows only). (b) Leave them. [(a) reads like other diff viewers; a small app change, its own commit
    before the release.]
84. **HorizontalPan moves its cells in place** (step 5; r20-1): today each sideways pan step calls the pan's
    `onChanged`, the app builds again and every visible row is remade (Junction's commit diff 252 KB a step, Vesper's
    compare 487 KB; a trackpad swipe 15–58 MB/s). Moving the live cells by their left margin instead costs 5–9 KB a step
    with identical pixels. HorizontalPan is public (HultUI.Core.Builders). (a) Change its behaviour: a pan step moves
    the cells and no longer calls `onChanged`; the apps drop the offset from their row shapes. (b) Keep today's
    behaviour by default and add a public opt-in (for example a constructor flag): new public API. (c) Leave it. [(a):
    every user of HorizontalPan is in this repo and the step changes them all; no new API. (b) if outside users should
    keep the old contract.]
    Round 21 (r21-1): the numbers hold; (a) needs the pan's width setters to re-apply a clamped offset and round
    21's step 7 (Vesper's pan follows a resize). A paint-time shift would be a later, separate question.
85. **Aperture keeps two pages for Back** (step 7 (b); r20-8): step 7 (a) lets Home ↔ a library by Back, Forward or the
    rail reuse the one kept page (about 220 → 30–50 KB). Keeping Home beside the last grid would also make Home cheap
    after film → grid → Back → Back, holding about +0.27 MB more and widening question 79's one-page answer. (a) One
    page (step 7 (a) only). (b) Two pages. [(a) for now: (b) adds one navigation a visit; the team asks again with step
    7's numbers if it shows.]
    Round 21 (r21-6): film → grid → Back → Back still pays 184–185 KB; two pages would make it 17–40 KB.
86. **Caret geometry for single-line fields** (step 10 (b); r20-7): since ac61ace7 a TextInput tells readers its text
    and caret, but not where the caret is, so a magnifier or caret tracker following the caret gets nothing in
    single-line fields (a TextArea gives it). (a) Add it: a small x array a caret key, only while a client listens; no
    API. (b) Leave it. [(a): a magnifier loses the caret in every URL and search field today, and the cost runs only
    with a client.]
    Round 21 (r21-7): unchanged; about 0.3 KB a text version, only while a client reads.
87. **Reel's installer size** (r20-4, r20-3): Reel's NativeAOT exe grew 34 % (7.39 → 9.92 MiB) because d17e5dc9 and
    06f45a54 bring in `HttpClient` (`MpvHttpStream`, `MpvLoopbackProxy`), an https fallback for a libmpv without TLS.
    The project's own Windows libmpv has TLS, so on Windows the path runs only with a self-supplied libmpv. Run time is
    unchanged (working set +0.4–0.6 MB, start equal). (a) Skip it on Windows (`!OperatingSystem.IsWindows() &&` at the
    three call sites, MpvBackend.cs:162 and 258–260): Reel 10,399,744 → 7,960,064 B (−2.33 MiB), Aperture −79 KiB; a
    self-supplied Windows libmpv without TLS loses the fallback. (b) A trim feature switch the Windows apps set: no
    public type, but the switch name becomes a contract. (c) Leave it: disk only. [(c), unless installer size matters to
    you; then (a).]
    Round 21 (r21-3, r21-4): the numbers hold (10,400,768 → 7,961,088 B).
89. **The .NET 11 SDK in WSL Fedora** (Waiting fedora-local-dotnet; r20-8; a request): Fedora's `updates` now ship
    dotnet-sdk-11.0 (11.0.100-1.fc44); WSL still runs the hand-installed SDK through `/usr/local/sbin/dotnet` and
    `/usr/local/bin/dotnet`. It needs sudo: install dotnet-sdk-11.0 with dnf, then remove `/usr/local/share/dotnet` and
    the two links. (a) You run it. (b) The team runs it with sudo in WSL. (c) Leave it. [(a) or (b):
    `scripts/wsl-test.sh` then uses the distribution's SDK.]
90. **Junction's other row menus from the keyboard** (step 2, r20b2; not perf): step 2 gave Files, Commit, Changes,
    Branches and Tags a focused list, so Shift+F10 and the Menu key reach their row menus. The sidebar, the Remotes,
    Reflog, Submodules, Worktrees and merge-request panels and the blame lines also have row menus, but they are plain
    scroll views or a list with no cursor, so the keys have no row to open. (a) Give them a keyboard model (a focusable
    list with a cursor, as the five views now have), one panel at a time, each its own commit with tests. (b) Leave them
    mouse-only. [(a), the sidebar first: it is always on screen; the panels when they are next touched.]
91. **Readers follow the cursor in Junction's Files, Commit and Changes lists** (a11y-composite-row-cursor; r20b2,
    r21-7; reader behaviour, not perf): these lists build their rows from parts (`RowsAreComposite`), so a reader is
    given only the list: a Down raises IsSelected but no focus event, and a screen reader cannot follow the cursor as
    it can in History, Branches and Tags. (a) Expose the cursor's row as an item a reader follows (about 5 raises and
    0.4 KB a key, only while a client listens). (b) Leave it. [(a): keyboard browsing of those views becomes audible,
    and the cost runs only with a reader.]
