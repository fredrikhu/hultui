# Round 22 survey, expert 2: SkiaSharp painting

Measured on 08dc19a8 (main e0a88fe8 merged in as dfba377b, plus the archive move).

SATISFIED: no

REVIEW: none. I found no regressions. I checked main's commits in my area and each one is free on the desktop:

- **3f673f41 / 6adc1e63 (SkiaSharp 4.158.1, cdecl):** our paint call sites are unchanged. The only code change is
  the calling convention of eight function pointers, which is the x64 default. I ran the full suite (JIT, 261 rows)
  on one tree, switching only the package versions (4.158.1 against 4.156.1): **0 of 261 rows' allocKB moved**.
  - Every `paint/` row allocates 0.0 KB/op on both versions.
  - Three rows differed. The a11y rich-text-in-VirtualList pair reads 3.3/2.9 against 2.4/2.0, but it flips between
    exactly these values in committed captures on 4.156.1 (69d4606e, 82899736, 8931be28, a74f4408).
    `richtext/open 5,000 blocks` moved 1928.3 → 1922.3 KB, inside its own ±8 KB.
  - I did not count per-frame native calls: there is no hook for that.
- **paint/400 faded icons** (round 21's "slower in 2 of 5 pairs"): today's code does not explain it. Headless at
  1440×900, 150 %, a frame is:
  - 400 image draws at alpha (`TryDrawImage`), 0 opacity layers, 1 clip, 1 translate, 0.00 KB.
  - The path is unchanged since round 9.
  - It is render-time noise on a 400-image CPU raster row (mipmapped linear sampling from an RGBA source onto a BGRA
    surface).
- **8157f2da (record-only frames):** opt-in. Only `samples/HultUI.Samples.GridComparison` sets `RecordOnly`, so the
  suite's render rows still rasterize as before. A desktop frame pays one bool test in BeginFrame, Present and Resize.
- **Brand icon (19693ff4, 93c9fd05, 2fa277e4, d073613d):** `src/icon.png` is the NuGet package icon only (`None
  Pack=true`, never copied to output). My NativeAOT Aperture publish holds only the app's own `aperture.png`. No app
  file changed. Nothing is decoded at start-up and nothing is retained.
- **a804f261 (TextInput atomic runs):** a plain field pays one null check per mapping. Headless, 120-character field:
  - Caret moves: 0.19 KB (runs) against 0.23 KB (plain).
  - The same draw calls a frame (2 DrawText, 1 DrawRect caret, 1 clip).
  - With runs, each edit pays the run function plus the map: typing 8.79 against 4.41 KB, Backspace 5.05 against 0.78
    KB. The suite row reads 8.2 against 0.7.
  - No app sets runs.
- **16baa660 (dotted underline):** one DrawRect per dot, so O(width) calls for each dotted run. By DrawDots' formula
  (not counted) that is about 11 calls for a `\xHH` escape at 150 %, about 220 a frame for the suite's 20-run field.
  No app uses it.
- **11cd2259 (ComboBox):** no app uses it. Headless: open/close 31.8 KB, Down in the open 500-entry list 3.0–3.5 KB
  and 11 DrawText a frame. The Spinner's dot loop moved to a shared painter with the same calls.
- **Round 21's b1ee48fa holds in a real GPU window** (REAL WINDOW below). The rest of round 21's build does not touch
  the paint path.

CANDIDATES:

- id: painting-aperture-sheets-drop-when-bar-hides (owner 8 with 2)
  what: Aperture drops its 2 kept trickplay sheets once the player's bar is hidden, so no preview card can show. It
  uses its existing `DropSheets()` from an effect on the public `VideoPlayer.ControlsVisible`. Today the sheets stay
  decoded and as GPU textures for the rest of the film.
  evidence:
  - Real window, NativeAOT, Vulkan, 2 launches a side in 2 holds, identical GPU numbers.
  - While the player shows after a scrub, today and drop-when-the-card-goes (my host called the app's own
    `DropSheets`):

    | Reading | Today | Dropped |
    |---|---|---|
    | DXGI local | 112.42 MB | 74.92 MB (−37.5, −33 %) |
    | DXGI non-local (upload staging) | 52.06 MB | 28.06 MB (−24, −46 %) |
    | Skia cache | 69 resources / 75.72 MB | 61 / 16.47 MB |
    | Private, +1 s | 261 MB | 224 MB |
    | Private, +5 s (GC) | 252 MB | 176 MB |

  - Each sheet is one unmipped 3200×1440 texture (17.58 MiB). The first upload adds about 24 MB of staging that stays
    while the player shows.
  real app: Aperture, any film where the user hovers the seek bar to find a scene; the film then plays on for up to 2
  hours. A playing film's window holds about 270–406 MB local (r17-3, r20-3), so −37.5 MB local is about 9–14 %, plus
  −24 MB non-local and −35 MiB decoded.
  expected: clears the retained-memory bar (≥5 % GPU and working set) for the rest of every scrubbed film.
  cost: small, app only (about 15 lines and a test). No API change, no pixel change.
  - Trade-off: hovering the bar again after it hid fetches and decodes one sheet (34 ms on the LAN per b1ee48fa); the
    card waits a frame or two.
  - Build note: with the drop, after Back about 6.5 MB local (likely the fake 1920×804 picture's texture) stayed until
    the end of the run (+38 s, rest purge not reached). Without the drop it went in Back's first frame. Check what
    Back's after-submit cut keeps once the sheets went earlier.

REAL WINDOW:

- **Setup:**
  - Desk: 4K 3840×2160 at 150 %, 120 Hz, primary at (0,0); 1440p at 100 %, 120 Hz at (−2560,314). Timer
    1/0.5/15.625 ms (Steam).
  - Host: my own NativeAOT Aperture at 08dc19a8 over a FakeMediaLibrary with a FakeMediaBackend (no stream, no mpv).
    One 149-minute film with Jellyfin's default trickplay: 320×144 stills, 10×10 a sheet, 9 sheets of 3200×1440 JPEG
    served in-process. Window 1440×900 logical, Vulkan, HULTUI_A11Y=0.
  - Input: the pointer was moved through `Window.InjectInput` (the input script's own path); Back was a click on
    `player-back`.
  - Present path: **8-bit direct** in every reading (no offscreen). Rest purge delay 30 s.
  - Holds: 2 holds (101.6 s and 111.5 s; waits 0 and 98 s), 4 launches, idle gate passed both times, 0 foreground
    takes, 0 refused activations, no system notification possible (no downloads, no server).
- **Today (b1ee48fa):**
  - The paused player reads local 74.92, non-local 36.56, Skia 27.84 MB. The first sheet drawn adds 17.58 MB of
    texture and about 24 MB of staging.
  - After a hover over all 9 sheets: Skia 75.72 MB with 2 sheet textures, local 112.42, non-local 52.06, private 291.
  - Three moves inside one sheet upload nothing (+3 resources, +0.15 MB).
  - After Back, at +0.15 s: Skia 61/10.64 MB, local 68.36, non-local 28.06. Both sheet textures and the staging are
    freed by the first frame after Back; nothing more changed by +38 s.
- **Before b1ee48fa, emulated** (the preview's kept list emptied after each ask):
  - Each sheet +17.58 MB Skia and +18.75 MB local. After the hover: Skia 94/210.17 MB, local 243.67, private 512.
  - After Back nothing was freed through +38 s. Aperture's own frame at about 30 s app time re-armed the rest purge
    past the run's end.
  - So b1ee48fa saves −131 MB local while the player shows and −175 MB after Back. Shared with expert 3, who cites
    these numbers.
- Headless cannot show any of this: textures, staging and DXGI counts exist only in a GPU window.

WAITING, RE-RANKED:

- **painting-controls-paint-bounds:** still not worth building.
  - Apps still have 9 `.Opacity(` calls, none new (`git log -S Opacity` over main's range: no hits).
  - New since round 21: Aperture's "Download on mobile data" ToggleSwitch (ApertureApp.Downloads.cs:723) is never
    disabled, so it never fades and draws no layer.
  - ComboBox, atomic runs and the dotted underline are used by no app.
- **aperture-poster-as-hero / aperture-tmdb-size-fallback / junction-narrow-gitlab-glyphs** (with 8): code unchanged.
  - The TMDB size fallback is unchanged (RequestModels.cs:411–441).
  - The only GitLab file touched, JunctionApp.GitLabAccounts.cs (e8b5bf8a, a11f6f8c), changed only the activation
    token and the keyring note text, not glyphs.
  - Real hero sizes are expert 8's to re-check.

EXAMINED, NOT WORTH IT:

- **Cutting each preview still out of its sheet on the CPU** (to upload 0.18 MB a still instead of a 17.6 MB sheet):
  the drop above takes the GPU and the decoded bytes with no pixel risk. A cut leaves the CPU sheets in place, uploads
  on every new still during a scrub, and may change edge texels (source-rect sampling).
- **Dotted underline drawn as one call a run:** about 220 DrawRect a frame on the suite row, but no app draws it.
- **ComboBox list painting:** 3 KB and 11 DrawText a Down; no app uses it.
- **Atomic runs' +4.4 KB an edit:** by design (one function call and map an edit); no app uses runs.

NEEDS THE USER:

- none

FILES (in `C:\Users\fredr\AppData\Local\Temp\claude\s\844325398871\scratchpad\r22-painting\`):

- **SkiaSharp A/B:** `skab.log`; `skab\caps\Jit-before-1-145936.json` (4.158.1), `skab\caps\Jit-after-1-145936.json`
  (4.156.1, csproj reversed for the run, now restored; worktree clean); `cmpalloc.py`, `rowhist.py`.
- **Headless counts:** `hl\` (Program.cs, Hl.csproj), `hl-runs.txt`.
- **Real window:** host `trick\` (Program.cs, Trick.cs, SafeOut.cs, Trick.csproj; publish in `trick\pub\`); holds
  `rw-h1.ps1`, `rw-h2.ps1`; logs `rw\holds.log`, `rw\launches.log`, `rw\painting-h1-1-ApertureTrick-today.out`,
  `rw\painting-h1-2-ApertureTrick-keepall.out`, `rw\painting-h2-1-ApertureTrick-droponhide.out`,
  `rw\painting-h2-2-ApertureTrick-today.out` (with their `.frames.csv` and `.samples.txt`).
- **Diffs read:** `a804-ti.diff`, `11cd-spin.diff`, `b1ee.diff`.
