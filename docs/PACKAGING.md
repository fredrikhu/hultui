# Packaging

Every `src/` project packs; nothing else does (the root `Directory.Build.props`
turns packing off repo-wide, `src/Directory.Build.props` turns it back on with the
shared metadata). A new package can be held back until it is ready with
`<IsPackable>false</IsPackable>` in its project file. `HultUI.Godot` is, until its drawing is
tested on an AMD and an Intel graphics card ([below](#a-package-held-back)). One version for the whole family, set once as `VersionPrefix` /
`VersionSuffix` in the root props — currently `0.1.0-preview` — for a local pack; a release
takes its version from its tag ([Publishing](#publishing)). Project-to-project
references become exact-version package dependencies automatically.

```bash
dotnet pack HultUI.slnx -c Release -o artifacts/packages
```

packs the 27 framework packages in the solution, plus symbol packages (snupkg). The framework
is 28: `HultUI.Platform.Android` is not in the solution, because it needs the .NET Android
workload, and the solution packs `HultUI.Platform.Accessibility.Android` without its Android
layer for the same reason. A release packs all 28 from `nuget.yml`, with the workload and
`-p:HultUIAndroid=true`. The two natives packages are not framework packages: each has its own
workflow and version.

Each package carries `src/PACKAGE-README.md` as its README, not the repository's: nuget.org
shows it with no repository around it, so its links are absolute. `HultUI.Media.Mpv` and the
natives packages carry their own. Every package carries `src/icon.png`, the HultUI icon at
128 px, which `scripts/generate-hultui-icons.py` draws ([Brand](BRAND.md)).

| Package | What it is |
|---|---|
| `HultUI` | The everything-included meta package. The `[Reactive]` source generator and the HULTUI analyzers ship *inside it* under `analyzers/` — install one package, everything works. |
| `HultUI.Core` | Zero-dependency core: elements, layout, reactivity, events, styling. |
| `HultUI.Text` | Text layout, UAX #14/#9 via platform ICU. |
| `HultUI.Rendering.Skia` | SkiaSharp renderer. |
| `HultUI.Platform.SDL3` | Windowing/input/clipboard/dialogs. |
| `HultUI.Platform.Accessibility.Windows` / `.Linux` / `.Android` | UIA, AT-SPI and TalkBack bridges. The Android one is platform-neutral (net11.0) plus a net11.0-android layer, which a pack includes only with `-p:HultUIAndroid=true`. |
| `HultUI.Platform.Android` | HultUI on Android 10 and later: `HultUIActivity`, the activity an app derives from, and the platform's services (Keystore secrets, runtime permissions, Back, TalkBack). `net11.0-android` only; needs the Android workload to build (`docs/ANDROID.md`). |
| `HultUI.WinForms` | The WinForms host: mount a HultUI tree as a `System.Windows.Forms.Control`. The only `net11.0-windows` package, and the only one not in the cross-platform solution filter. |
| `HultUI.Godot` | **Held back.** The Godot host: a HultUI tree as a Godot control ([GODOT.md](GODOT.md)). Brings `GodotSharp`, whose version is the oldest Godot a game can use. Its `buildTransitive` targets leave SkiaSharp's 125 MB of debug symbols out of the game. |
| `HultUI.Headless` | Headless testing host — consumers test their apps with it. |
| `HultUI.Media` | Video playback without a decoder: the backend contract, the reactive `MediaPlayer`, `VideoElement`, `VideoPlayer`, and a fake backend for tests. A decoder is a separate package. |
| `HultUI.Media.Mpv` | The libmpv backend. Bindings and `MpvBackend` only; the native library is the consumer's, per its README. |
| `HultUI.Media.Mpv.Natives` | The trimmed LGPL libmpv itself, under `runtimes/<rid>/native/`. **Not in the solution**: it packs only after `native/mpv/build-libmpv.sh` has produced the binaries, from the `mpv natives` workflow, and errors otherwise. |
| `HultUI.WebView` | A web page as an element, without a browser: the engine contract, the reactive `WebViewController`, `WebViewElement`, and a fake engine for tests. An engine is a separate package (WebView2 on Windows, CEF on Linux — `docs/design/WEBVIEW.md`). |
| `HultUI.WebView.WebView2` | The Windows engine: Edge WebView2 in visual hosting, captured into the page's frames. Hand-written COM, NativeAOT-clean. Brings `WebView2Loader.dll` (Microsoft's package, native assets only); the WebView2 Runtime is the user's (Windows 11 ships it). |
| `HultUI.WebView.Cef` | The Linux engine: CEF rendered off-screen through its C API, with hand-written P/Invoke. CEF itself is the system's or `HultUI.WebView.Cef.Natives` (one package per RID, not in the solution, like the mpv natives). |
| `HultUI.Terminal` | A terminal emulator as an element, with no natives: `TerminalController` (the emulator, the connection and the reader and writer threads between them, signals for the title, state and scrollback), `TerminalElement`, `StreamConnection` over any two streams, and a fake connection for tests. Brings `HultUI.Terminal.XTermNet`. A local shell needs a pseudoconsole: `HultUI.Terminal.Pty` (`docs/design/TERMINAL.md`). |
| `HultUI.Terminal.Pty` | A local program under a pseudoterminal as a terminal connection: `PtyConnection` and `PtyLaunch` (the program found on `PATH`, the default shell). ConPTY on Windows, forkpty on Linux, through Porta.Pty (MIT), which brings Microsoft's out-of-band ConPTY (`conpty.dll` and both `OpenConsole.exe` hosts, which an x64 app on ARM64 needs) and its fork/exec shims. NativeAOT-compatible. |
| `HultUI.Terminal.Ssh` | A shell on another machine over SSH, as a terminal connection, through SSH.NET (MIT) and SshNet.Agent: host keys checked against OpenSSH's `known_hosts`, password, key file, agent and keyboard-interactive sign-in. SSH.NET is pinned to an exact version, because the remote exit code is read from one of its internals. |
| `HultUI.RichText.Markdown` | Markdown (CommonMark plus GitLab's strikethrough and task lists) to and from HultUI's `RichDocument`, through Markdig. |
| `HultUI.Terminal.XTermNet` | The terminal emulator engine behind `HultUI.Terminal`: XTerm.NET (MIT) built from `external/XTerm.NET`, upstream at a pinned commit plus HultUI's patches (`docs/design/TERMINAL.md`). Its own assembly name, so it never collides with the stock `XTerm.NET.dll`; carries upstream's licence under `licenses/XTerm.NET/`. |
| `HultUI.Charts` | Bar, line, scatter, histogram, flame graph and sparkline charts, as elements built in `Build()` over the app's own rows (`docs/CHARTS.md`). Depends on `HultUI.Core` alone. NativeAOT-clean. First published with 0.1.0-preview.2. |
| `HultUI.Diagrams` | Nodes in nested frames with routed edges, on a surface that pans, zooms, collapses and drills down (`docs/DIAGRAMS.md`). Brings `Msagl` 1.2.1 (MIT, netstandard2.0, no dependencies of its own) for placement inside a frame and for edge routing. NativeAOT-clean. First published with 0.1.0-preview.2. |
| `HultUI.Icons`, `HultUI.Icons.Files`, `HultUI.Syntax`, `HultUI.Themes` | Satellite libraries. `HultUI.Icons` (the Phosphor set) brings no `HultUI.Syntax`; `HultUI.Icons.Files` (file-type glyphs) does, with TextMateSharp and Onigwrap (`docs/ICONS.md`). |
| `HultUI.SourceGenerators` | The generator/analyzers standalone, for Core-only projects. Development dependency; no lib output, no symbols package. |

## Verifying a pack

The proof is consumption, not creation: a scratch console with a `nuget.config`
pointing at `artifacts/packages`, referencing `HultUI` + `HultUI.Headless`, using a
`[Reactive] partial` property, pumping a `HeadlessSession` and querying the
rendered text. That exercises restore, the embedded analyzer, and the runtime in
one page of code. (First verified 2026-08-16.)

## A package held back

`HultUI.Godot` is packed and used in CI, and published nowhere. `scripts/godot/try_package.py` packs it with
`-p:IsPackable=true`, which wins over the line in the project file. In `artifacts/godot`, which takes nothing but the
package from the repository's projects, it then runs the tests inside Godot, builds and plays the
sample game, and looks at what an export takes along ([CI.md](CI.md#the-godot-job)).

```bash
python scripts/godot/try_package.py --godot <Godot 4.8, .NET edition>
```

To publish it, take `<IsPackable>false</IsPackable>` out of its project file. Correct the number of packages on this page and in
[CI.md](CI.md), and the sentence in [GODOT.md](GODOT.md) that says it is not published. `nuget.yml` packs and checks it with
the others as it is.

What a pack must contain is checked by `scripts/check_packages.py <folder> <version>`, which
`nuget.yml` runs on every pack: each framework package (not one held back) there exactly once, at that version, with
its licence, its README and the commit it was built from, and the two things a pack can quietly
lack, the Android builds and `hultui-cef-helper` for both Linux RIDs. On Windows the helpers
fail the check, since they are built on Linux.

## Before a release

A green build is not the same as a tested release here, and the gap is deliberate
rather than accidental — so it has to be closed by hand.

**1. The suites CI runs.**

```bash
dotnet test HultUI.slnx -c Release
```

The real-window tests in `HultUI.UiTests` report as *skipped* in this run. That is
the gate working, not a problem, but it means this command proves nothing about a
hosted control.

**2. The suites CI does not run.**

```bash
dotnet test tests/HultUI.UiTests/HultUI.UiTests.csproj -c Release -e HULTUI_UITESTS=1 -e HULTUI_UITESTS_FOREGROUND=1
```

These launch real sample windows and drive them through UI Automation, exactly as a
screen reader does — which is why they are gated, and why they are easy to forget. They
are the only coverage of accessibility, of pointer and keyboard input reaching a hosted
tree, and of Tab moving into, through and back out of one. With `HULTUI_UITESTS=1` alone
their windows stay out of the foreground; the hosted-control tests need it (Tab follows
Win32 focus), so they also need `HULTUI_UITESTS_FOREGROUND=1`, and that run cannot share a
machine with someone using it.

**3. Drag and drop, by hand.** Run `samples/HultUI.Samples.WinFormsHost`, open its
*Drag and drop* tab, and check both directions: drop files from Explorer onto the drop
zone (including dragging over it and away again without releasing, which is the cancel
path), then drag the button out to Explorer and confirm a file lands.

This one is not automatable, and the reason is worth knowing rather than assuming it
is laziness: OLE drag-and-drop runs a nested modal loop driven by the physical mouse,
and posted messages — which is how every other interaction here is driven, precisely
so the tests do not fight for the input queue — never enter it. It is also not
hypothetical. The first hand-test of the outbound direction found that it never
started at all: the input translator holds mouse capture so a drag keeps receiving
moves after leaving the control, and OLE will not take a capture someone else holds.
Nothing automated would have caught that.

**4. Keyboard layout, if you have one to hand.** The WinForms backend names keys by
physical position, translating virtual keys back through their scan code, so that a
key binding means the same thing there as in a HultUI window. `KeyMapTests` guards the
table and runs in CI, but the layout independence itself cannot be tested without
changing the machine's active layout. On an AZERTY or QWERTZ install, confirm that a
binding follows the key's position rather than its printed letter.

**5. The pack, consumed.** See *Verifying a pack* above.

## The documentation site

`docfx.json` builds the guides in this folder plus an API reference harvested
from the XML doc comments — fourteen of the seventeen packable projects, listed
explicitly — into `artifacts/docs`. The generated API pages land in `docs/api/`, which is ignored;
nothing generated is committed.

```bash
dotnet tool restore && dotnet docfx docfx.json --serve
```

DocFX is pinned in `.config/dotnet-tools.json`, so the version is the same
everywhere. CI runs the same command with `--warningsAsErrors` and uploads the
site as an artifact — a bad cref or a stale link breaks the build instead of the
site. Three packages are absent from the API reference. `HultUI.SourceGenerators`
is a build-time analyzer with no runtime surface for a consumer to call;
`HultUI.WinForms` targets `net11.0-windows`, which will not build on the Linux
runner this job uses; `HultUI.Themes` is an omission rather than a decision, and
worth adding.

## Publishing

Packages reach nuget.org from CI only, by tag, never from a desk: a desk's pack names its
sources by local path in the symbol files, and only CI's packs are checked and attested.

| Tag | Workflow | Publishes |
|---|---|---|
| `hultui-vX.Y.Z[-pre]` | `nuget.yml` | the 28 framework packages at `X.Y.Z[-pre]` |
| `mpv-natives-vX.Y.Z[-pre]` | `mpv-natives.yml`, its `nuget` job | `HultUI.Media.Mpv.Natives` |
| `cef-natives-vX.Y.Z[-pre]` | `cef-natives.yml`, its `nuget` job | `HultUI.WebView.Cef.Natives.linux-x64` and `.linux-arm64` |

**Licences.** MPL-2.0 (`LICENSE`), set as `PackageLicenseExpression` in
`src/Directory.Build.props`. The packages built from third-party code set their own:
`HultUI.Media.Mpv.Natives` (LGPL-2.1-or-later), `HultUI.WebView.Cef.Natives` (BSD-3-Clause,
carrying CEF's licence and Chromium's credits as `CEF-LICENSE.txt` and `CEF-CREDITS.html`),
`HultUI.Terminal.XTermNet` (MIT).

The natives have versions of their own because they change rarely, nothing depends on them at
an exact version (an app adds them beside `HultUI.Media.Mpv` or `HultUI.WebView.Cef`), and the
CEF ones are 300 MB a release.

**How a publish works.** nuget.org's Trusted Publishing: no API key is stored anywhere. The
publishing job asks GitHub for a token naming the repository, the workflow file and the `nuget`
environment, and nuget.org exchanges it, once, for a key that lasts an hour. The job runs no
repository code: it downloads the packages the pack job made and checked, records their build
provenance (`gh attestation verify <file>.nupkg --repo fredrikhu/hultui` checks one), and pushes
them all in one run, because they depend on each other at exact versions. A version already on
nuget.org is skipped, so a run that failed partway can be run again. The symbol packages go to
nuget.org's symbol server with them, and the Source Link inside points at the tagged commit.

A pull request that touches what goes into a package, and a run by hand, pack and check
everything without publishing (version `0.0.0-ci.<run>`), so a change that breaks packing shows
before a release does.

### One-time setup

On nuget.org:

1. **An account**, with two-factor sign-in, under the name the packages should list as owner.
2. **Three Trusted Publishing policies** (account menu → Trusted Publishing), one per workflow
   file, each with repository owner `fredrikhu`, repository `hultui`, environment `nuget`, and
   the workflow file `nuget.yml`, `mpv-natives.yml` or `cef-natives.yml`.
3. **The `HultUI.` prefix reserved**
   ([ID prefix reservation](https://learn.microsoft.com/nuget/nuget-org/id-prefix-reservation)),
   so nobody else can publish a package whose name starts with it.

On GitHub (Settings of `fredrikhu/hultui`):

4. **The `nuget` environment**, as `android-release` is set up: a required reviewer, and
   deployment tags `hultui-v*`, `mpv-natives-v*` and `cef-natives-v*` only.
5. **The repository variable `NUGET_USER`**: the nuget.org account name. A variable, not a
   secret: it is public on every package page anyway.

### A release

The tagged commit needs a green full test run on `main`. `docs/CI.md`, Releases, says how that is
checked and how to override it.

1. Check that the commit to release is on `main` and green. The pack job refuses a tag on a
   commit that is not on `main`.
2. Push one tag (never more than three at once: GitHub raises no event for a push of more):
   `git tag hultui-v0.1.0-preview.1 <sha> && git push origin hultui-v0.1.0-preview.1`.
3. Approve the `nuget` environment's deployment when the pack job is done.

A version on nuget.org is permanent: it can be unlisted, not deleted, and its number never
reused. So previews count up (`0.1.0-preview.1`, `.2`, …) rather than repeat
`0.1.0-preview`, and a broken one is unlisted and replaced by the next. The first release of
the natives is a tag of each natives workflow too, since the framework release does not
publish them.

## Still open

- **Hosting the docs site.** CI builds it and keeps it as an artifact; deploying it (GitHub
  Pages is the obvious target, and the workflow needs `pages: write`) is a separate, deliberate
  step.
- **Stability statement.** Everything is `0.x` previews; nothing is API-stable yet, and the
  version says so.
