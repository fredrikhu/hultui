# Packaging

Every `src/` project packs; nothing else does (the root `Directory.Build.props`
turns packing off repo-wide, `src/Directory.Build.props` turns it back on with the
shared metadata). A new package can be held back until it is ready with
`<IsPackable>false</IsPackable>` in its project file; none is now. One version for the whole family, set once as `VersionPrefix` /
`VersionSuffix` in the root props — currently `0.1.0-preview` — for a local pack; a release
takes its version from its tag ([Publishing](#publishing)). Project-to-project
references become exact-version package dependencies automatically.

```bash
dotnet pack HultUI.slnx -c Release -o artifacts/packages
```

packs the 29 framework packages in the solution, plus symbol packages (snupkg). The framework
is 30: `HultUI.Platform.Android` is not in the solution, because it needs the .NET Android
workload, and the solution packs `HultUI.Platform.Accessibility.Android` without its Android
layer for the same reason. A release packs all 30 from `nuget.yml`, with the workload and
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
| `HultUI.Godot` | The Godot host: a HultUI tree as a Godot control ([GODOT.md](GODOT.md)). Its drawing on the graphics card is not tested on AMD, and its description and README say so. Brings `GodotSharp`, whose version is the oldest Godot a game can use. Its `buildTransitive` targets leave SkiaSharp's 125 MB of debug symbols out of the game. First published with 0.1.0-preview.3. |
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
| `HultUI.Icons`, `HultUI.Icons.Files`, `HultUI.Syntax`, `HultUI.Themes` | Satellite libraries. `HultUI.Icons` (the Phosphor set) brings no `HultUI.Syntax`; `HultUI.Icons.Files` (file-type glyphs) does, with TextMateSharp and GregsEx, its regex engine (`docs/ICONS.md`). |
| `HultUI.Templates` | The `dotnet new` templates: an app, and headless tests for one ([The project templates](#the-project-templates)). No assembly. First published with 0.2.0. |
| `HultUI.SourceGenerators` | The generator/analyzers standalone, for Core-only projects. Development dependency; no lib output, no symbols package. |

## Verifying a pack

The proof is consumption, not creation: a scratch console with a `nuget.config`
pointing at `artifacts/packages`, referencing `HultUI` + `HultUI.Headless`, using a
`[Reactive] partial` property, pumping a `HeadlessSession` and querying the
rendered text. That exercises restore, the embedded analyzer, and the runtime in
one page of code. (First verified 2026-08-16.)

`HultUI.Godot` needs a game for that. `scripts/godot/try_package.py` packs it, and in `artifacts/godot`, which takes nothing but
the package from the repository's projects, it runs the tests inside Godot, builds and plays the
sample game, and looks at what an export takes along ([CI.md](CI.md#the-godot-job)).

```bash
python scripts/godot/try_package.py --godot <Godot 4.8, .NET edition>
```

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

## The API check

What a release may break is promised in [Versions and stability](STABILITY.md), and `scripts/check_api.py <folder> <version>`
holds HultUI to it. `nuget.yml` runs it on every pack: each package is compared with the same one of the last release on
nuget.org, by Microsoft's ApiCompat (pinned in `.config/dotnet-tools.json`). New API passes without a word. A type or member
that is gone, a changed signature, a new member in an interface or a renamed parameter fails, and the message has the line
to add if the break is meant.

**When it stops your pull request:**

1. **Keep the old member if you can.** A method with one more parameter is a new overload beside the old one, also when the
   parameter has a default: an app built on the last release calls the old one. A renamed member keeps its old name beside the
   new one. Mark the old one `[Obsolete("Use X")]` only if the next release is a minor version: a new warning stops a build
   that treats warnings as errors.
2. **If it cannot be kept**, add the line to `src/api-breaks.txt` under the last release, and a "Breaking" entry to
   `CHANGELOG.md` that says what to do instead. The next release is then a minor version: the check refuses a patch that
   has a break, listed or not.

Lines under earlier releases stay where they are. They are the record, and nothing reads them again.

To run it at the desk, pack what you changed and everything in between, as in `nuget.yml`, and give the folder `HultUI` too:
it looks there for what the packages refer to.

```bash
dotnet tool restore
python scripts/check_api.py artifacts/packages 0.0.0-ci.1
```

A pack without the Android workload has no Android layer in `HultUI.Platform.Accessibility.Android`, which the check reports
as one missing type. `HultUI.Terminal.XTermNet` is not compared: its API is upstream's.

## The project templates

`src/HultUI.Templates` packs `dotnet new hultui` (an app) and `dotnet new hultui-test` (headless tests for one). Each folder in
its `content/` is a template. The project files there say `HULTUI_VERSION`, and packing puts in the version it packs, so a
template makes a project on the release it came with.

`scripts/try_templates.py <folder> <version>` makes an app and its tests from the packed templates, in a folder with nothing of
the repository, builds them with warnings as errors against the packages in `<folder>`, and runs the tests. `nuget.yml` runs it
on every pack. It is *Verifying a pack* (above) without the hand work, for `HultUI` and `HultUI.Headless`.

The test packages' versions in `hultui-test` are written in its project file, and Dependabot does not look there. Raise them
now and then.

## The documentation site

**<https://fredrikhu.github.io/hultui/>**, on GitHub Pages. It is the guides in this folder, the changelog and an API reference
made from the XML doc comments. `docfx.json` says what goes in, and `docs/template` holds what differs from DocFX's own look.

```bash
dotnet tool restore && dotnet docfx docfx.json --serve
```

The generated API pages land in `docs/api/` and the site in `artifacts/docs`. Both are ignored by git. DocFX is pinned in
`.config/dotnet-tools.json`. CI builds the site on every pull request with `--warningsAsErrors`, so a bad cref or a stale link
breaks the build instead of the site.

**When it is published:** with every release that is no preview. `nuget.yml` starts `docs-site.yml` when the packages are on
nuget.org, and that builds the site from the release's tag. So the site describes what people install. To publish a
correction between releases, run it by hand. The site is then `main` as it is, and says so at the foot of each page:

```bash
gh workflow run docs-site.yml
```

**Not in the API reference:** `HultUI.SourceGenerators` (nothing to call), `HultUI.Templates`, `HultUI.Terminal.XTermNet`
(upstream's API), and the two Android packages, which need the Android workload to build. The [Android](ANDROID.md) guide
covers those.

## Publishing

Packages reach nuget.org from CI only, by tag, never from a desk: a desk's pack names its
sources by local path in the symbol files, and only CI's packs are checked and attested.

| Tag | Workflow | Publishes |
|---|---|---|
| `hultui-vX.Y.Z[-pre]` | `nuget.yml` | the 30 framework packages at `X.Y.Z[-pre]` |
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
6. **Pages**, with "GitHub Actions" as its source (set 2027-01-02). GitHub makes the `github-pages` environment itself, and
   lets only `main` deploy to it.

### A release

**The number** follows the [promise](STABILITY.md). If `src/api-breaks.txt` has a line under the last release, or something
else in `CHANGELOG.md` is marked "Breaking", it is the next minor version (0.3.0). If not, it is a patch (0.2.1), new API or
not. The first release with the promise is 0.2.0.

The tagged commit needs a green full test run on `main`. `docs/CI.md`, Releases, says how that is
checked and how to override it.

1. Check that the commit to release is on `main` and green. The pack job refuses a tag on a
   commit that is not on `main`.
2. Push one tag (never more than three at once: GitHub raises no event for a push of more):
   `git tag hultui-v0.1.0-preview.1 <sha> && git push origin hultui-v0.1.0-preview.1`.
3. Approve the `nuget` environment's deployment when the pack job is done. The documentation site follows by itself.

A version on nuget.org is permanent: it can be unlisted, not deleted, and its number never
reused. So previews count up (`0.1.0-preview.1`, `.2`, …) rather than repeat
`0.1.0-preview`, and a broken one is unlisted and replaced by the next. The first release of
the natives is a tag of each natives workflow too, since the framework release does not
publish them.
