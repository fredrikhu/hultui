---
name: testing
description: How to test HultUI code — choosing the right test layer (unit, headless app, real-window UIA), running the suites, hosting a full sample app headlessly, and the gotchas that waste hours (unscrolled layout, session globals, SendKeys is forbidden).
---

# Testing HultUI

The framework has three test layers plus ad-hoc verification. Pick the lowest layer that can observe the behavior; escalate only when the bug lives in a seam the lower layer fakes away.

## Test map

| Project | Layer | Covers |
|---|---|---|
| `tests/HultUI.Core.Tests` | unit | elements, layout, events, reactivity, styling, dialogs, a11y tree — no session, `StubMeasureContext` for text |
| `tests/HultUI.Headless.Tests` | headless integration | HeadlessSession itself + framework behaviors needing real layout/render (e.g. `ScrollIntoViewTests`, `GeometryQueryTests`) |
| `tests/HultUI.Samples.PerfSuite.Tests` | performance gate | every perf-suite scenario's allocated bytes, shaper calls, component builds, elements and frames against `counts.json`; no times. A change that moves them on purpose: `HULTUI_UPDATE_COUNTS=1` (`docs/CI.md`, The performance gate). Release only |
| `tests/HultUI.Samples.TodoList.Tests` | component | sample app logic via direct tree-walk + `EventDispatcher.Dispatch` (no session) |
| `tests/Junction.Tests` | app | `apps/Junction`: pure logic (diff/conflict/patch/graph parsing), `GitRepository` against real temp repos, plus the whole app hosted headless |
| `tests/VesperCommander.Tests` | app | `apps/VesperCommander`: engines (find/sync/rename/diff/archive) plus headless hosting |
| `tests/HultUI.Text.Tests`, `HultUI.Rendering.Skia.Tests`, `HultUI.Platform.SDL3.Tests`, `HultUI.SourceGenerators.Tests`, `HultUI.Platform.Accessibility.Linux.Tests` | subsystem unit | text pipeline, Skia surfaces and scRGB frame paths, Vulkan swapchain choices, reactive generator, AT-SPI constants |
| `tests/HultUI.UiTests` | real window (Windows-only, **opt-in**) | FlaUI/UIA3 launches sample **exes**, proves UIA providers work for real AT clients; also the GPU paths the headless driver never reaches (GL sink, mpv's GL path, the Vulkan renderer and its GL fallback, the software renderer's window and GL's fallback to it). Skipped unless `HULTUI_UITESTS=1`; the few that take the foreground also need `HULTUI_UITESTS_FOREGROUND=1` |

## Running tests

```powershell
# Everything CI runs. The real-window UiTests skip themselves:
dotnet test HultUI.slnx

# Cross-platform subset (what the Linux CI leg runs):
dotnet test HultUI.CrossPlatform.slnf

# One project / one test:
dotnet test tests/HultUI.Headless.Tests
dotnet test tests/HultUI.Core.Tests --filter "FullyQualifiedName~PatchFrom_Preserves"

# The real-window UiTests (Windows, desktop session). Their windows stay out of the foreground:
$env:HULTUI_UITESTS = "1"; dotnet test tests/HultUI.UiTests

# Plus the few that take the foreground on purpose — only on a desktop nobody is using:
$env:HULTUI_UITESTS = "1"; $env:HULTUI_UITESTS_FOREGROUND = "1"; dotnet test tests/HultUI.UiTests

# The video tests (mpv's GL path, the Vulkan probe's video and HDR modes) need a libmpv:
$env:HULTUI_UITESTS = "1"; $env:HULTUI_MPV_PATH = "$env:LOCALAPPDATA\Programs\Reel\libmpv-2.dll"; dotnet test tests/HultUI.UiTests
```

**The video UiTests need `HULTUI_MPV_PATH`.** The test projects carry no libmpv, so without the
variable `MpvGLTests` and the video tests in `VulkanProbeTests` report *skipped*, "libmpv not
found (HULTUI_MPV_PATH)". Point it at a `libmpv-2.dll` (an installed Reel has one). A run
that shows them passed in under a millisecond played nothing: they used to return early that
way. A test that needs a library or runtime gets an attribute that skips without it
(`[VulkanVideoUiFact]`, `[WebView2Tests.WebView2UiFact]`), never an early `return`.

**`HULTUI_UITESTS` is the gate for the real-window suite.** Without it every UiTest
reports as *skipped* — deliberately visible, rather than silently absent the way the old
`--filter "FullyQualifiedName!~HultUI.UiTests"` left them. Don't reintroduce that filter:
the gate is the one mechanism, and a name filter also swallows any future test whose name
happens to contain the string.

**Every window a UiTest opens goes through `ForegroundGuard`**, so a `HULTUI_UITESTS=1` run
never takes focus from someone at the desk. In process, `ForegroundGuard.Begin()` first thing
in the test (on the thread that makes the window: inside `OnSta` for the STA tests): it sets
SDL's no-activate hints, makes the thread's top-level windows `WS_EX_NOACTIVATE` and refuses
their activations with a CBT hook. For a sample exe, `ForegroundGuard.ForSamples()` and
`guard.LaunchSample(exe)`: the hints go in the sample's environment and its windows get
`WS_EX_NOACTIVATE` from outside. Either way a watcher hands the foreground straight back if
this process, a sample or any process it started (WebView2's browser) ever takes it, and the
test fails. `HULTUI_UITESTS_GUARD_LOG=<file>` appends a line per guard: activations refused,
hand-backs, sample windows held. Win32 calls in a test pass `SWP_NOACTIVATE`.

**`HULTUI_UITESTS_FOREGROUND=1` is the second gate**, for tests that need the foreground
itself and cannot keep out of it: `WinFormsHostSampleTests` (Tab traversal needs Win32 focus;
the fixture calls `HostedInput.EnsureForeground`), `WebViewAccessibilityTests` (focus inside the
page; `HWND_TOPMOST` hit tests) and WebView2Tests' two DevTools tests (the browser activates its
DevTools window; F12 needs keyboard focus). They use `[UiForegroundFact]` and skip, saying why,
unless both variables are set. Never set it on a machine someone is using.

**`HULTUI_UITESTS_DISPLAY_SCALE=1` is the third gate**, for `DisplayScaleChangeUiTests`: they
change the scale of the first display (`DisplayScale`, put back on dispose), and every window on
it changes with it. Only in a virtual machine.

- `dotnet build`/`dotnet test` take **one** project per invocation (MSB1008) — run them separately or use the solution.
- MSB3027 "file locked" usually means a previously launched sample app still holds its exe — find and `Stop-Process` it.
- Reference CI: `.github/workflows/ci.yml`, explained in `docs/CI.md` (What runs where). **A pull request does not run an app's tests unless it changes that app**: it builds everything and runs the framework's tests, and `main` runs all of them after the merge. So before a framework change that apps may feel, run those apps' tests here (`dotnet test tests/Junction.Tests -c Release`), or give the pull request the label `full-tests`. `python scripts/ci/select_tests.py plan --base origin/main` prints what a branch will run. GitHub-hosted runners only, never self-hosted.
- **An app's test that finds a framework bug needs a small framework test beside the fix**, one that fails without it and has no app in it (`HultUI.Core.Tests` or `HultUI.Headless.Tests`). Otherwise the next pull request can bring the bug back unseen.

### On Linux, from this Windows machine (WSL)

The `FedoraLinux-44` WSL distro runs the Linux tests locally, no push needed. `scripts/wsl-test.sh`
keeps its own clone at `~/src/hultui-revamped` on WSL's disk (made on first use), fetches from
the Windows checkout, checks out the ref and runs `dotnet test`:

```bash
# A branch or commit of the Windows checkout (a worktree's branch is fine; commit first —
# uncommitted work is not seen). Default ref github/main, default target the slnf CI runs:
MSYS_NO_PATHCONV=1 wsl -d FedoraLinux-44 --exec bash /mnt/c/<checkout>/scripts/wsl-test.sh <branch>
MSYS_NO_PATHCONV=1 wsl -d FedoraLinux-44 --exec bash /mnt/c/<checkout>/scripts/wsl-test.sh <branch> tests/VesperCommander.Tests --filter "FullyQualifiedName~Archive"
```

The whole slnf takes about 90 s there. Traps, each already handled by the script:
- **Git Bash rewrites `/mnt/c/...`** into `C:/Program Files/Git/mnt/c/...` unless
  `MSYS_NO_PATHCONV=1`, and turns `~` into `/c/Users/...`, so `wsl --cd ~` misfires. From
  PowerShell neither applies.
- **`bash -lc '...$VAR...'` through `wsl.exe` loses the quoting**: the variable expands empty
  before it reaches Linux. Put anything with variables in a script file.
- **WSL starts in the Windows working directory**, and in a worktree every git command, even
  `git config --global`, fails with `not a git repository: (null)` on the `.git` file's
  Windows path. `cd ~` first.
- **`/mnt/c` files all show as root's**, so git refuses the Windows checkout as "dubious
  ownership" until it is a `safe.directory`.
- **Never build in `/mnt/c`**: it is slow, and it shares `bin/`/`obj/` with the Windows builds.
- **WSL's PATH is not a Linux desktop's**: it appends the whole Windows PATH and puts `sbin`
  first. The script sets a Fedora user's PATH.
- **Two .NETs on Fedora**: Fedora's packaged one in `/usr/lib64/dotnet` (10.0 only) and the
  .NET 11 SDK from Microsoft's installer in `/usr/local/share/dotnet`, linked as
  `/usr/local/bin/dotnet`, first on the script's PATH. An apphost (testhost, an app a test
  starts) without `DOTNET_ROOT` reads `/etc/dotnet/install_location`, i.e. Fedora's root, and
  finds no net11.0 runtime; the script exports `DOTNET_ROOT` as the folder of the `dotnet` it
  builds with. Remove the second install once Fedora ships the final `dotnet-sdk-11.0`.

Fedora's minimal image differs from CI's Ubuntu runner in what it has installed:
- **Fonts:** it has no monospace face (`monospace` resolves to Noto Sans) and nothing for
  Hebrew. Install DejaVu (`dejavu-sans-fonts dejavu-sans-mono-fonts dejavu-serif-fonts`), which
  Ubuntu gets with fontconfig, plus `google-noto-sans-cjk-fonts` for `[HanFontsFact]`.
  Otherwise about nine Skia, Headless and Terminal font tests fail. CI's `test-linux` also
  installs Noto (core, CJK, colour emoji), so its Devanagari and emoji tests run there.
- **7-Zip:** Fedora ships `7zip`, and CI's `test-linux` installs it, so Vesper's 7-Zip paths run in both.
- **No `awk`** in the minimal image.

## Choosing a layer

- **Element/layout/event logic** → Core.Tests. Build elements directly, dispatch with `EventDispatcher.Dispatch(new ClickEvent(), target)`, measure text with `StubMeasureContext` (7px/char, 14px lines). Target-phase dispatch runs *all* handlers in registration order; `StopPropagation` breaks the loop.
- **Anything needing a laid-out frame, focus, input funnel, scrolling, animations, or a11y queries** → HultUI.Headless. Full guide: `docs/HEADLESS.md`. Runs on any CI runner, no display.
- **Sample-app behavior** → host the whole app headlessly (below), or tree-walk like TodoList tests if no layout is needed.
- **"Does a real screen reader / UIA client see it?"** → HultUI.UiTests with FlaUI. Windows only, launches real windows (kept out of the foreground by `ForegroundGuard`) — run locally with `HULTUI_UITESTS=1`, never in CI.
- **Does the GPU renderer draw, or fall back?** → HultUI.UiTests. `VulkanProbeTests` and `SoftwareRendererTests` run `tests/HultUI.UiTests.VulkanProbe` as its own process (the renderer is chosen once per process, and the Vulkan loader reads `VK_*` fault-injection variables at start) and checks a `HULTUI_VULKAN_CAPTURE` frame; `MpvGLTests` covers mpv on a window, where the UI thread renders. The headless driver draws through a raster surface, and mpv's headless path renders on its own thread, so neither can see these.
- **Perf/GL** → real window with tracing (`HULTUI_TRACE=<path>`, `SDL_WINDOW_ACTIVATE_WHEN_SHOWN=0`), or `samples/HultUI.Samples.Benchmark --auto|--profile`, or the live **F12 HUD** (below). Never use the real window for *correctness* checks, except of the GPU paths above.

## Headless quick reference

```csharp
using var session = HeadlessSession.Create(width: 400, height: 300);
session.Window.SetRoot(root);
session.PumpFrame();                        // layout + first render — nothing happens between pumps

session.Window.GetByText("Save").Click();   // input is synchronous; visuals need a pump
session.Window.PressKey(KeyCode.Tab, KeyModifiers.Shift);
session.Window.TypeText("hello");           // into the focused element
session.PumpFrame(TimeSpan.FromMilliseconds(600));  // virtual time: tooltips, animations, dbl-click window
```

- Queries (`GetByText`, `FindByRole`, `FindByAutomationId`) read a fresh a11y snapshot — every query doubles as an accessibility check. Re-query after interacting; snapshot props are frozen.
- **`Find`/`FindByText` silently drop a matching node whose element cannot be resolved** — including the recycled rows of a `VirtualList`. A row visible in `DumpAccessibilityTree()` can still come back null. When asserting on virtualized content, walk `window.AccessibilityTree` yourself (see `JunctionAppHostTests.Contains`). `FindByText` is also exact-match: a row's accessible name is its children concatenated (`"subject, author, hash"`), so substring matching is usually what you want.
- **`AsyncLoader` is deterministic under a session**: its producers run at the top of the next `PumpFrame` and the value applies in that same frame — one pump per load stage (a tree → selection → content chain is three pumps), no `PumpUntil`, no load-sensitivity. Producers do *not* run inline during `Load` (tried; broke code that needs the value on a later frame). One frame's producers run concurrently on the pool (off the test thread, as in an app) and their values apply in request order.
- `PumpUntil`/`PumpUntilCompleted` are the *only* real-time escape — use exactly at boundaries the session does not control (raw `Task.Run`, git subprocesses posting back via `InvokeOnMainThread`). **`PumpFrame()` does not wait**, so a `for` loop of them advances almost no wall-clock and that kind of background work never finishes — a debug probe built that way reported a "permanently stuck loader" that was simply never given time. Wait with `PumpUntil`, or pump with a real sleep.
- Render regressions: `HeadlessOptions.DeterministicRecording()` → assert on `window.RenderLog` text baselines (readable, git-diffable). `FixedMetricsMeasureContext` makes them cross-OS.
- `Assert.Empty(window.AuditAccessibility())` for names, contrast, target size and keyboard access in the state on screen (`docs/HEADLESS.md` → Accessibility Audit). A new built-in control or state goes in `AccessibilityGalleryTests`, which fails until it is there.
- `window.CapturePixels()` for pixels, but **never** pixel-exact text asserts across OSes (system fonts differ) — unless the session is `HeadlessOptions.Golden()`: then `GoldenImage.Match(window, "name")` compares against `Golden/name.png` beside the test, byte-identical on Windows and Linux. `HULTUI_UPDATE_GOLDENS=1` writes baselines; look at each PNG before committing. See `docs/HEADLESS.md` → Golden Images.

## Hosting a full sample app headlessly

The reliable way to verify keyboard-driven flows in a real app (proven on the Junction palette-scroll bug). No test project needed for a one-off — a scratchpad console referencing `HultUI.Headless` + the sample csproj suffices; promote to a test if it covers a framework feature.

```csharp
using var session = HeadlessSession.Create(1200, 800);
var app = new JunctionApp(session.Application, session.Application.PrimaryWindow, settings);
session.Window.SetRoot(app.Mount());
session.PumpFrame();

session.Window.PressKey(KeyCode.K, KeyModifiers.Ctrl);   // open palette
session.PumpFrame();
// Assert on live elements: el.Layout.AbsoluteBorderBox, scroll.ScrollOffsetY, …
// Private Ref<T> fields the app doesn't expose: read via reflection.
```

## Reading the F12 perf HUD

**F12** on any running sample cycles the HUD: enabled → enabled + continuous redraw (forces a frame every loop, so FPS reflects raw throughput) → off. It splits each rendered frame into timed spans plus a residual; all seven time rows sum to the frame total.

| Row | Wraps | Notes |
|---|---|---|
| Style | `StyleResolver.Resolve` | only runs when style-dirty |
| Layout | `LayoutEngine.PerformLayout` | only runs when layout-dirty |
| Render | `BeginFrame` clear + `ElementRenderer.RenderTree` | **command recording only** — no pixels yet |
| Flush | `Canvas.Flush()` (`ctx.EndFrame`) | GPU rasterizes/submits the recorded display list; usually the bulk of the frame |
| Present | `Surface.Present` + `SwapBuffers` | near-free with vsync off |
| Overlay | element-count walk + the HUD's own draw | **observer tax** — nonzero only while the HUD is open |
| Other | `Frame − Σ(above)` | residual: `ClearAllFlags` tree walks, caption-height, action-router drain |
| Elements | full-tree count | HUD-only walk |

Each row shows the last frame's value plus a rolling 5s peak. Reading them:

- **Render ≠ GPU work.** Render is Skia *recording* draw commands; the actual rasterization is **Flush**. A frame that looks cheap in Render can be Flush-bound under GPU contention — don't conflate them.
- **The HUD measures itself.** `Overlay` can be your biggest row, and it vanishes in production. The app's real per-frame cost is `Render + Flush + Present + Other`; subtract Overlay before quoting a number.
- **One-frame lag on the tail rows.** Flush/Present/Overlay/Other close *after* the HUD draws, so they display the *previous* frame's value — inherent (a span can't show its own result), and consistent across those four.
- Counters live in `src/HultUI.Core/DevTools/PerformanceCounters.cs`; HUD layout in `DevToolsOverlay.RenderPerformanceHud`. A new row = a `Begin/End` span pair (or a computed residual) + a rolling peak + one `Line(...)`, and bump `hudH`.

## Gotchas (each of these has burned a session)

1. **Layout is UNSCROLLED.** `Layout.AbsoluteBorderBox` is content-space; `ScrollOffsetY` is a render-time translate. Scroll-into-view math must NOT add the current offset (doing so makes up-scroll silently never fire). Use the framework helpers `ScrollViewElement.ScrollIntoView(child)` / `ScrollRangeIntoView(top, height)` — tested by `ScrollIntoViewTests`.
2. **One session at a time.** A HeadlessSession owns process-global state (`Application.Current`, animation list, ReactiveRuntime, SynchronizationContext). Every session-using assembly needs `[assembly: CollectionBehavior(DisableTestParallelization = true)]` and per-test `using var session`.
3. **Never drive the real window with SendKeys.** `SetForegroundWindow` from a background shell often fails to raise the SDL window, so keystrokes leak into whatever the user is actually using; SDL also drops posted keydowns to unfocused windows. There is no safe headful keyboard path — use headless `PressKey`. Real windows are for perf traces and read-only UIA.
4. **`TimeSpan.FromSeconds` rounds to ms** — use `FromTicks` for exact frame deltas.
5. **Bare `Text` inside `HultUI.*` namespaces** binds to the `HultUI.Text` namespace — add `using Text = HultUI.Core.Builders.Text;` *inside* the namespace.
6. **Raw-string baselines carry the source file's line endings** (autocrlf ⇒ CRLF on Windows, LF on Linux CI). Normalise with `ReplaceLineEndings("\n")`; `RenderLog.ToString()` and a11y dumps always emit `\n`.
7. **`PatchFrom` on `TextInputElement`** preserves caret/selection only when text is unchanged — rebuild-heavy UIs rely on this; there are regression tests in `TextInputElementTests`.
8. **Flex rows inside a scrolled column** need `FlexShrink(0)` in tests only if you built them before 2026-07-18's shrink fix — new tests use `Height(h).FlexShrink(0)` for explicit fixed rows (see `ScrollIntoViewTests.BuildList`).
9. **An element's box is not what the text drew.** A stretched `TextElement` always fills its cell, so `Layout.AbsoluteBorderBox.Width` tells you nothing about how much text was laid out — a test asserting "the line reaches the cell edge" against it passes even when the line stops a third of the way in. The laid-out extent is in `TextElement._lines` (`TextLineBox[]`, populated when the label is `Selectable`), or assert at the `TextPipeline` level with a stub font of fixed character width (`TextPipelineTests`).
11. **"Allocates nothing" tests measure with `Allocations.Least` / `PerCall`** (`tests/Shared/Allocations.cs`, linked into each project that has one), never one bare `GC.GetAllocatedBytesForCurrentThread` round. One round fails now and then on a one-off, mostly on the first run after a build: a buffer growing to its high-water mark, or a GC suspension retiring the thread's ~8 KB allocation piece, whose unused rest the counter then reports as allocated with no object behind it (seen in the parallel Skia suite, up to 7.7 KB). A project that links the helper also sets `<TieredPGO>false</TieredPGO>`: with PGO, tier-1 code puts a boxed enumerator or closure on the stack and the extra rounds stop seeing a real per-frame allocation. Negative control: a `foreach` over `Children` in `ScrollViewElement.UpdateScrollExtent` must fail the Headless frame tests at 40 B a frame.
10. **A view that replaces (not layers over) the tree can be keyboard-dead.** `Ref<T>.Current` is never cleared on unmount and `Element.Focus()` accepts a detached element, so `myRef.Current?.Focus()` after a rebuild that dropped the element focuses a corpse — keys then dispatch to a one-element parent chain and never reach the root handler. Test any full-screen mode by pressing the key that *leaves* it, and then a plain key to prove the restored tree got the keyboard back (`DiffViewTests`). This is invisible to a test that only asserts the view opened.
12. **No tight limit on real time.** CI runs every framework test project side by side on 4 cores, so any thread can stand still for a second. "Done within 500 ms", or a `Thread.Sleep(50)` before looking, fails there now and then, and one flaky test holds up every merge. See *Tests that hold on a busy machine*.

## Polling hides bugs that only an idle app has

`PumpUntil(() => { session.PumpFrame(); return tree.Contains("…"); })` keeps rebuilding until the content shows up. That is exactly what a **stuck** UI needs to un-stick itself, so a test written this way passes while the real app hangs.

It happened: a pane whose data arrived but whose view never re-rendered (the loader wasn't subscribed) looked fine under every polling test, and only showed up as "stays on *Loading…* until I switch tabs". The idle app produces no rebuilds; the test produced dozens.

So when the thing under test is **whether an update propagates**, assert the mechanism, not the eventual pixels:

- assert the state that proves the wiring (a tracked signal incremented, a handler ran, a subscription exists) — that is a single deterministic check, not a race;
- or pump a *bounded* number of frames after the async work has demonstrably landed, so nothing else can nudge the UI;
- keep `PumpUntil` for genuinely waiting on async completion, which is what it is for.

Same shape as gotcha 2: incidental rebuilds also come from a `GitWatcher` firing, a toast timer, or hover — none of which the idle app is doing while the user stares at a spinner.

## Tests that hold on a busy machine

What to use instead of a limit on the clock, best first:

- **Virtual time**: `session.Time` moves only when the test moves it. But `PumpUntil` passes one frame of it per turn, for as long as a background thread keeps it waiting: a test of a timer waits with `PumpFrame(TimeSpan.Zero)` (`Term.EmitInNoTime`).
- **An event**: hold the slow side until the fast side has answered, and assert that it did (`HighlighterConcurrencyTests`, `AnUnreadInput_DoesNotBlockTheCaller`). In place of a sleep before "nothing was sent", send a mark down the same queue and wait for it (`Term.Settle`): the sleep also passes when the wrong thing is only late.
- **The code's own limit, made longer**: an internal field the test sets (`LinuxDesktopPreferences.FirstAnswer`), so that a lost wake takes 20 s and a busy machine never does.
- **The least, or the middle one, of several rounds**, where the claim is about time itself (`RunFrame_DoesNotWait`). A bug slows them all, a busy machine only some.

A limit that only ends a hang is fine: 10 s or more. To see such a failure here, run the test on one core shared with six busy processes, which end by themselves:

```powershell
$core = [IntPtr](1 -shl 20)          # one core; children inherit it, so use a shell of its own
(Get-Process -Id $PID).ProcessorAffinity = $core
$busy = 1..6 | % { Start-Process pwsh -PassThru -WindowStyle Hidden '-NoProfile', '-Command', '$w=[Diagnostics.Stopwatch]::StartNew(); while($w.Elapsed.TotalSeconds -lt 300){}' }
1..5 | % { dotnet vstest tests/<project>/bin/Release/net11.0/<project>.dll '/TestCaseFilter:FullyQualifiedName~<test>' }
$busy | % { if (-not $_.HasExited) { $_.Kill() } }   # by handle: others' busy processes are not yours
```

Build first, without the load. A whole suite run this way once finds the tests nobody suspected: `Term.Settle` was found so.

## Assert against what is actually rendered

a11y dumps carry the *rendered* string, not your source literal. Section headers upper-case their labels (`SectionHeader` → `"HIDDEN"`, `"INCOMING · THEIRS"`), so `Contains("Hidden")` silently never matches. Dump the tree once and grep it before writing the assertion. Likewise, reflection into a sample app: `[Reactive]` members are **properties**, so `GetField("View")` returns null — use `GetProperty`.

## Sample-app fixtures: git will merge your test data

Building a repo for a conflict or multi-hunk test, two edits placed a line or two apart come back as **one** region — git coalesces nearby changes. Two tests asserted "2 hunks" and got 1 until the edits were separated by ~12 untouched lines. If a fixture must produce N distinct hunks or conflict regions, space the edits out and assert the count before relying on it.

## Verify like you mean it

When a test guards a fixed bug, run a **negative control**: temporarily reintroduce the bug and confirm the test fails with the same signature as the original report (e.g. re-adding `+ cur` to the scroll clamp fails 3 of 4 ScrollIntoView tests — down-scroll still passes, matching "down works, up broken"). Then revert. A regression test that never failed proves nothing.

The control also tells you how much of the suite actually covers the bug, which is the real signal. Reverting `ForceRebuild` to its untracked form failed 2 of 4 re-tracking tests — and revealed a second symptom nobody had reported (stale subscriptions causing *spurious* rebuilds). Swapping the list's chord check for a naive "any modifier" failed **1 of 11** keyboard tests: without that single NumLock case the regression would have shipped looking green.
