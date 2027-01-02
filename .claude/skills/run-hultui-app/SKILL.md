---
name: run-hultui-app
description: Run, drive, and screenshot the HultUI desktop apps — Junction, Vesper Commander, Meridian, Aperture, Reel — and the Fluent and terminal samples. Use when asked to run one of them, look at a UI change, take a screenshot, check how something renders, or interact with the app rather than its tests.
---

Renders a HultUI app off-screen and writes PNGs of what it drew, via
`.claude/skills/run-hultui-app/driver.cs`. The driver mounts the real app in a
`HeadlessSession` — the same element tree, layout, input dispatch and Skia renderer the
window uses — against a CPU surface, so a captured frame is the app's own pixels.

All paths below are relative to the repo root.

**Do not screenshot the real window.** `dotnet run --project apps/Junction` puts an SDL
window on the user's desktop and there is no safe way to drive or capture it — see
[Gotchas](#gotchas). The driver is the path.

## Prerequisites

The .NET SDK, already required to build this repo. Nothing else — no display, no GPU.

```bash
dotnet --version   # 11.0.100 since the .NET 11 upgrade (global.json)
```

The driver is a .NET file-based app: the `#:project` lines at the top of `driver.cs` pull in
`HultUI.Headless`, the three app projects and the Fluent sample, so `dotnet run` builds what
it needs. First run takes ~40s; later ones are a few seconds.

## Run (agent path)

Start with no steps. You get a frame plus the accessibility tree, which is how you find out
what is on screen and what its names are:

```bash
dotnet run .claude/skills/run-hultui-app/driver.cs -- --app junction --repo . --out /tmp/shots
```

Then add steps. They run in order, left to right:

```bash
dotnet run .claude/skills/run-hultui-app/driver.cs -- --app junction --repo /tmp/demo --out /tmp/shots \
  key:Digit4 'waitfor:Stage all' shot:changes 'drag:598,400,768,400' shot:changes-wide \
  key:Digit3 settle:1500 shot:commit
```

**Then read the PNG.** A frame you did not look at proves nothing.

### Options

| Option | Meaning |
|---|---|
| `--app junction \| vesper \| meridian \| aperture \| reel \| tempo \| fluent \| hebrew \| player \| procedural \| terminal` | Which app to mount. Default `junction`. `tempo` is the benchmark viewer: `--open <path>` (once per file or folder) reads results off the UI thread, so `waitfor:` something in them before a shot; `--dark false` opens it light. `aperture` is the Jellyfin client — with `--server` it browses a real one, without it a fixture library. `reel` is the local player; `--media <file>` opens one at once, and without it the window shows its invitation. `fluent` is `samples/HultUI.Samples.Fluent`, the WinUI-look sample; `hebrew` is a settings page in Hebrew for `--rtl`; `player` is `samples/HultUI.Samples.VideoPlayer` (libmpv; give it `--media <file>`); `procedural` is `samples/HultUI.Samples.ProceduralVideo`, frames from an algorithm. `terminal` is `samples/HultUI.Samples.Terminal`, a terminal on an in-process demo shell, focused: `type:help` then `key:Enter` runs a command, and its output arrives from the shell's threads, so `settle` before a shot. Both get frames from a worker thread in real time, so `settle` between shots, and `HULTUI_MEDIA_NOHIDE=1` keeps the bar from fading. |
| `--repo <path>` | Junction: the repository to open. Defaults to the git root of the working directory. |
| `--gitlab` | Junction: borrow the signed-in GitLab accounts from the user's real settings (tokens stay in the OS credential store), so the merge-request panel, pipeline glyphs and marks render against the real instance. |
| `--spell` | Check spelling with the machine's own checker, as in a window: on Linux the languages come from `LANG`, and Enchant and a dictionary must be installed (`libenchant-2-2 hunspell-en-us`). |
| `--rtl` | The app as its mirror image, as in Hebrew or Arabic (docs/RIGHT-TO-LEFT.md). Works for every app, translated or not. |
| `--theme <id>` | Junction: open in a colour scheme from `ThemeCatalog` (`dracula`, `gruvbox-dark`, `solarized-light`, ...). Default `nocturne`. |
| `--dir <path>` / `--dir2 <path>` | Vesper: the left and right panes' folders. Meridian: `--dir` opens a collection — without one it is an empty shell with nothing to drive. |
| `--out <dir>` | Where PNGs land. Created if missing. Default `shots`. |
| `--size 1400x900` | Window size in layout units. |
| `--text-size 200` | The desktop's text size, in per cent. The window opens that much larger, with as much in it. |
| `--screen 1920x1040` | The work area of the screen it opens on, in pixels. With `--text-size`, the window stops there, and what is in it has less room: 200 % on a 1080p screen leaves 960 × 520 units. |
| `--dark true\|false` | Fluent sample only: which mode to open in. Default dark. |
| `--accent 0-5` | Fluent sample only: which Windows accent preset. 0 blue, 1 purple, 2 teal, 3 green, 4 orange, 5 red. |
| `--server <url>` | Aperture: the Jellyfin to browse, e.g. `http://jellyfin.home:8096`. Without it the app mounts a fixture library — every surface renders, but the artwork is placeholders. |
| `--api-key-file <path>` / `APERTURE_API_KEY` | Aperture: an API key from the server's Dashboard → API Keys, which is how the driver signs in without a password. An API key browses; it does not carry watch state, so playback reports are accepted and not recorded. |
| `--jellyfin-user <name-or-id>` | Aperture: which user to browse as, when the server has more than one. |
| `--open <path>` | Tempo: a BenchmarkDotNet report, artifacts folder, perf-suite capture or folder of them to open. Give it once per path. |
| `--media <file>` | Player sample only: the file to open. `HULTUI_MPV_PATH` must point at a `libmpv-2.dll`; frames arrive on the software path from a worker thread, so `settle` before a shot. |

### Steps

| Step | Does |
|---|---|
| `shot:<name>` | Writes `<out>/<name>.png`. |
| `boxes:<name>` | Writes `<out>/<name>.boxes`: every element's box, one a line, to compare a run with `--rtl` against one without. |
| `dump` | Prints the accessibility tree — the fastest way to find a target. |
| `key:<KeyCode>[+Ctrl][+Shift][+Alt]` | e.g. `key:Digit4`, `key:Down+Shift`, `key:F+Ctrl`. Names come from `KeyCode`. |
| `type:<text>` | Types into whatever has the keyboard, as text input rather than synthesized key presses. Anything driven by a search box needs this — the filter runs off `OnTextChanged`, which a `key:` step never raises. Quote a step containing spaces. |
| `click:<x>,<y>` or `click:@<text>` | `@` finds an element by its accessible name and clicks its centre — or, when the name belongs to a *virtual* item (a context-menu row, a row of a virtual list), the centre of the rectangle the accessibility tree reports for it. Those have no element to resolve, which is why `FindByText` alone used to come back empty for something plainly on screen. |
| `rclick:<x>,<y>` or `rclick:@<text>` | The same with the right button, for a context menu. |
| `drag:<x1>,<y1>,<x2>,<y2>` or `drag:@<text>,<dx>[,<dy>]` | Press, move, release as separate events. |
| `autoscroll:<x>,<y>,<dy>[,<ms>]` or `autoscroll:@<text>,<dy>[,<ms>]` | Middle-button autoscroll: presses at the anchor, parks the pointer `dy` away, runs frames for `ms` (default 600), releases. `drag` cannot show this — the pointer's distance from the anchor is a *speed*, so the scrolling happens between input events, and a press-move-release with no frames in between leaves the view exactly where it was. |
| `wheel:<x>,<y>,<notches>` | Turns the wheel at a point. Negative scrolls down. Reaches anything below the fold. |
| `hover:<x>,<y>[,<ms>]` or `hover:@<text>[,<ms>]` | Parks the pointer and runs frames (default 400ms), for anything that only exists under it — a hover fill, a tooltip, the scrollbar's expansion. `click` moves the pointer too, but it also presses. |
| `waitfor:<text>[,<seconds>]` | Pumps until an element with that name appears. Default 30s. |
| `settle[:<ms>]` | Pumps frames for that long. Default 1200ms. |
| `frames:<n>` | Pumps exactly `n` frames of virtual time (16.7 ms each). `settle` races the clock — it pumps as fast as the CPU allows for a wall-clock span, so a 1.7 s toast is gone inside `settle:250`; anything timed (a toast, a tween mid-flight) wants `frames`. |
| `size:<w>x<h>` | Resizes the client area mid-run, then settles. |

Two more that were run while writing this:

```bash
# Vesper, both panes pointed somewhere, then Shift+↓ marking
dotnet run .claude/skills/run-hultui-app/driver.cs -- --app vesper --dir /tmp/demo/src/core --out /tmp/shots \
  key:Down key:Down+Shift key:Down+Shift shot:vesper-marked

dotnet run .claude/skills/run-hultui-app/driver.cs -- --app meridian --out /tmp/shots shot:meridian

# Meridian on a collection, holding the middle button over the body editor for 900ms
dotnet run .claude/skills/run-hultui-app/driver.cs -- --app meridian --dir /tmp/coll --out /tmp/shots \
  'click:@POST Long' 'click:@Body json' shot:top autoscroll:350,500,60,900 shot:bottom

# The Fluent sample, light mode, both of the pages worth looking at
dotnet run .claude/skills/run-hultui-app/driver.cs -- --app fluent --dark false --size 1280x860 \
  --out /tmp/shots 'click:@Personalization' shot:personalization \
  'click:@Controls gallery' shot:gallery
```

### Measuring a frame, not eyeballing it

Alignment and hairline questions do not survive a visual check — a doubled divider three
pixels apart reads as one line at a glance. Scan a row and print where the colour changes.
This is how the splitter's smeared second line was found:

```powershell
Add-Type -AssemblyName System.Drawing
$bmp = New-Object System.Drawing.Bitmap "C:\Users\fredr\AppData\Local\Temp\shots\changes.png"
$prev = $null
for ($x = 260; $x -lt 900; $x++) {
  $c = $bmp.GetPixel($x, 400)
  $hex = "{0:X2}{1:X2}{2:X2}" -f $c.R, $c.G, $c.B
  if ($prev -ne $null -and $hex -ne $prev) { "x=$x  $prev -> $hex" }
  $prev = $hex
}
$bmp.Dispose()
```

## Run (human path)

The real app, on the user's desktop. Useful to hand back to them; useless to you.

```bash
dotnet run --project apps/Junction -- /path/to/repo
```

Set `XDG_CONFIG_HOME` (and `VESPER_CONFIG_DIR` for Vesper) to a scratch directory first, or
it opens and rewrites the user's real settings.

## Gotchas

- **An AsyncLoader producer runs inline here.** Under the headless session the producers
  queued by a build run at the top of the next frame, on the pump thread — not on the
  thread pool. A producer that polls, sleeps or waits on a person freezes the driver for
  as long as it takes (a five-minute sign-in wait is a five-minute `settle`), and nothing
  it publishes mid-flight is ever drawn. Keep a producer to one request and let a timer
  own the waiting.
- **Never capture the real window.** `SetForegroundWindow` from a background shell routinely
  fails to raise an SDL window, so a screen grab at the window's rectangle returns whatever
  is sitting on top of it — the user's own screen, not the app. Synthesized input has the
  same failure: it lands wherever focus actually is. `.claude/skills/testing/SKILL.md` says
  the same about keyboard input; it goes for pixels too.
- **Isolate the config before mounting anything.** All the apps read real settings on startup
  and write them back, so an unguarded run reorders the user's Junction workspaces or leaves
  their file manager showing whatever folder the driver visited. Junction reads
  `XDG_CONFIG_HOME`, Vesper reads `VESPER_CONFIG_DIR`. The driver sets both to a temp
  directory before constructing anything — keep it that way. Meridian persists nothing but
  secrets, and the driver hands it an in-memory keyring, so a value set while driving never
  reaches the machine's real one.
- **Vesper ignores the folders passed to its constructor.** They are a seed; the app then
  restores the panes from its saved session, so it shows wherever it was last left. The
  driver calls the private `NavigateTo` for both panes after mounting, which is what the
  Vesper tests do too.
- **Resize with `size:`, not with a second run.** A fresh process at the new width measures
  everything correctly and shows nothing; the bugs worth finding are the ones where a
  relayout reuses something measured at the old width. Junction's wrapped diff drew every
  row over its neighbour that way, and only a resize *within* one session reproduced it.
- **`settle` pumps frames; it does not sleep.** Work lands on the UI thread when the session
  pumps, so a wall-clock wait with no pumping finishes with the loaders exactly where they
  were.
- **Prefer `waitfor:` over `settle:` for anything git-backed.** Junction's Changes and Commit
  tabs come from subprocesses; a fixed number of frames is a race that passes on an idle
  machine and captures a "Loading…" pane on a busy one.
- **A 1px line centred in an even-width box lands on a half pixel** and rasterises two pixels
  wide at half intensity. Next to a crisp border it reads as a rendering fault. Scan the row
  (above) rather than trusting your eye.
- **`@` targets are scroll-aware, and were not always.** A scroll view does not move its
  children's layout boxes — it offsets them when painting and hit-testing — so the centre of
  an element's box is not where it is on screen inside a scrolled view. The driver subtracts
  every ancestor scroll offset before clicking; before it did, a `click:@Something` after a
  `wheel:` step landed a third of a page away and silently did nothing. If you write another
  helper that turns an element into a point, do the same.
- **Not everything has an accessible name.** The pane splitter is a bare box with a cursor and
  no label, so `@` cannot find it — take a `shot`, read the x off it, and drag by coordinates.
- **`@` reaches a virtualised list's rows, but not always the controls inside them.** A
  `VirtualListElement` exposes its *items* (one `ListItem` per item, named from the item)
  rather than the elements it realized for them, so the row itself is `@`-able — clicks on a
  name with no element fall back to the rectangle the tree reports — while a button or a
  field *inside* a row stays invisible to `@` and to `dump`. Junction's review composer,
  thread replies and Resolve buttons live there: take a `shot` and click by coordinates. A
  list whose rows are composite sets `RowsAreComposite` and then publishes the real controls
  (Aperture's poster grid does), which is the way out if you own the list.
- **Junction's view keys are Digit1–Digit6**: Overview, History, Commit, Changes, Branches,
  Tags.
- **`/tmp` in the Bash tool is not `/tmp` in PowerShell.** Git Bash maps it to
  `%LOCALAPPDATA%\Temp`, so a driver run that writes to `/tmp/shots` leaves its PNGs in
  `C:\Users\<you>\AppData\Local\Temp\shots` as far as the PowerShell tool is concerned. Pass
  the Windows path when handing a file between the two.

## Troubleshooting

| Symptom | Fix |
|---|---|
| `nothing on screen reads "X"` | Run with no steps, or insert `dump`, and read the tree. The accessible name is often not the visible label. |
| Frame shows "Loading…" or an empty pane | Add `waitfor:<text>` for something that only exists once loaded, rather than more `settle`. |
| `unknown step '…'` | Steps are `verb:arg`. Quote any step containing a space: `'waitfor:Stage all'`. |
| Junction opens the wrong repository | `--repo` defaults to the git root of the working directory; pass it explicitly. |
| Vesper shows a folder you did not ask for | Its saved session won. Confirm `VESPER_CONFIG_DIR` is being set before the app is constructed. |
