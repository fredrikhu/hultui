# Continuous integration

Every workflow in `.github/workflows/` runs on **GitHub-hosted runners**. The repository is
public, and a self-hosted runner attached to a public repository runs whatever code reaches a
workflow on it, on a machine that keeps its state between jobs. So **do not register a
self-hosted runner on this repository**, not even for one job.

Until 2026-10-24, when the project lived in the private `fredrikhu/hultui-revamped`, CI ran on
two self-hosted runners: the development machine and an Ubuntu container on Proxmox. That
setup guide is in the history: `git show 65ff6ae6:docs/SELF-HOSTED-RUNNERS.md`.

## The workflows

| Workflow | Runs on | Jobs | Proves or produces |
|---|---|---|---|
| `ci.yml` | push to `main`, a pull request into `main`, by hand | `plan`, `windows`, `windows-apps`, `junction` (four parts), `test-linux`, `meridian-keyring` (Linux, macOS), `android`, `docs`, `godot`, `test`, `report-red-main` | the solution builds on both OSes, and its tests pass (which ones: the next section); Meridian's secrets in the real Linux and macOS keyrings; the Android spike's and Aperture's APKs, smoke-tested on an emulator (`scripts/android-smoke.ps1`); the DocFX site with warnings as errors; `HultUI.Godot` from its package, inside Godot |
| `<app>-installer.yml` (Junction, Vesper, Meridian, Aperture, Reel, Lattice, Tempo) | an `<app>-vX.Y.Z` tag, by hand | `test` (Junction: four parts, and `test-framework`), `test-linux` (Junction, Meridian, Lattice, Tempo), `installer`, `rpm` | the app's tests and those of the framework libraries it stands on (Releases), a NativeAOT build, an Inno Setup installer, and a Fedora RPM (`linux-rpm.yml`, built in a Fedora container, signed when `RPM_SIGNING_KEY` is set; `packaging/linux/README.md`); a GitHub release on a tag with both |
| `aperture-android.yml` | an `aperture-android-vX.Y.Z` tag, by hand from `main` | `build`, `sign` | Aperture's Release APK, smoke-tested on an emulator (`scripts/android-release-smoke.ps1`), then signed with the release key in the `android-release` environment; a GitHub release on a tag (`docs/ANDROID.md`, Releases) |
| `nuget.yml` | a `hultui-vX.Y.Z` tag, a pull request into `main` that touches what goes into a package, by hand | `pack`, `publish` (tag only, in the `nuget` environment), `docs-site` (tag only) | the 30 framework packages, checked by `scripts/check_packages.py`, their API compared with the last release (`scripts/check_api.py`), and an app made from the templates (`scripts/try_templates.py`); on a tag, published to nuget.org through Trusted Publishing with build provenance (`docs/PACKAGING.md`, Publishing) |
| `docs-site.yml` | started by `nuget.yml` when a release that is no preview is published, by hand from `main` | `build`, `deploy` (in the `github-pages` environment) | the documentation site, on GitHub Pages (`docs/PACKAGING.md`, The documentation site) |
| `mpv-natives.yml` | an `mpv-natives-v*` tag, by hand | `windows`, `linux`, `android`, `package`, `nuget` (tag only) | the trimmed LGPL libmpv for both OSes, proved by the backend tests, and for Android (arm64, x86_64, checked by its build), and `HultUI.Media.Mpv.Natives`; on a tag, that package on nuget.org |
| `cef-natives.yml` | a `cef-natives-v*` tag, by hand | `pack`, `nuget` (tag only) | `HultUI.WebView.Cef.Natives.<rid>` for linux-x64 and linux-arm64, proved by the engine tests; on a tag, those packages on nuget.org |
| `release-gate.yml` | called by every workflow above that releases on a tag | `check` | the tagged commit has a green full run of `ci.yml` (Releases) |
| `cef-helper.yml` | a change to `native/cef-helper/**`, a `cef-helper-v*` tag, by hand | `build` | `hultui-cef-helper` for both Linux RIDs, and `HultUI.WebView.Cef` |

"By hand" is `workflow_dispatch`:

```bash
gh workflow run ci.yml --ref <branch>
```

A dispatch of an installer workflow builds a `0.1.0-ci.<run>` installer as an artifact and
publishes no release. So does a dispatch of `aperture-android.yml`, whose signed APK needs the
same approval as a release, and only from `main`. A dispatch of a natives workflow publishes to that workflow's rolling
`*-ci` prerelease.

## What runs where

The apps' tests are most of the time CI takes, and most pull requests change no app. So a pull
request runs only the app tests it could break directly, and `main` runs everything after the merge.

| | Pull request | `main`, or a run by hand |
|---|---|---|
| Build of `HultUI.slnx`, apps and samples included | always, Windows and Linux | always, Windows and Linux |
| Framework tests: every test project but `tests/<App>.Tests`, so the samples' tests too | all, Windows and Linux | all, Windows and Linux |
| An app's tests, `tests/<App>.Tests` | when the pull request changes that app | all |
| `meridian-keyring`, `android`, `docs`, `godot` | always | always |

On Linux, "all" is the test projects in `HultUI.CrossPlatform.slnf`.

**A pull request runs an app's tests** when it changes a file in `apps/<App>` or
`tests/<App>.Tests`, a file those projects link from elsewhere (`tests/Shared`,
`apps/AppRuntime.props`), something the tests read from the repository at run time
(`RUNTIME_INPUTS` in the script below), or another app that the app references. A change in `src/`
alone runs no app's tests: an API break shows in the build, a change in behaviour on `main`.

**A pull request runs every test** when it changes a shared build file (`Directory.*.props` and
`.targets`, `global.json`, the solution and its filters, `ci.yml`, `scripts/ci/`), or has the label
**`full-tests`**. Use the label for a framework change that you expect the apps to feel. Adding it
starts a new run, and so does adding any other label.

`scripts/ci/select_tests.py` decides this in the `plan` job. To see what a branch will run:

```powershell
python scripts/ci/select_tests.py plan --base origin/main
```

A new app needs no change to CI: a folder `apps/<App>` with tests in `tests/<App>.Tests`, both in
`HultUI.slnx`, is an app, and any other test project is a framework one.

### The jobs of ci.yml

- **`plan`** chooses the tests, and runs the CI scripts' own (`scripts/ci/test_ci.py`).
- **`windows`** builds the solution and runs the framework's tests. **`windows-apps`** runs the
  chosen apps' tests, all but Junction's.
- **`junction`** runs Junction.Tests in four parallel parts, when the plan has Junction in it. Its
  tests cannot run side by side in one process, and take 19 minutes one after another.
  `tests/Junction.Tests/ci-shards.json` names the classes of the first three parts, balanced on
  time. The fourth runs every class not named there, so a new class is never missed. When one
  part takes much longer than the rest, move classes between the lists.
- **`test-linux`** builds the solution and runs the framework's tests and the chosen apps'.
- **`godot`** uses `HultUI.Godot` as a game does ([below](#the-godot-job)).
- **`test`** is the last word. It fails unless every job before it passed: a failed, cancelled or
  timed-out job fails it, and so does one that was skipped without the plan saying so. It runs
  whatever happened before it, because GitHub counts a *skipped* required check as passed. Its
  page has the test counts of the run and the tests that failed. The macOS keyring job is optional
  and not part of it.
- **`report-red-main`** runs when a full run on `main` fails (below).

`main`'s ruleset requires `test`, `test-linux`, `android`, `docs` and
`meridian-keyring (ubuntu-24.04)`. Keep those names, and never filter `ci.yml` by path: a required
check that does not report blocks every merge.

### The godot job

`HultUI.Godot` is a package for games, and its real tests need a Godot. The job gets Godot 4.8 (98 MB, from Godot's release
on GitHub, checked against the hash in `scripts/godot/get_godot.py`) and runs `scripts/godot/try_package.py`, which:

1. packs `HultUI.Godot` and the HultUI packages it needs;
2. runs the tests inside Godot (`tests/HultUI.Godot.EngineTests`) against that package, in a folder of their own that
   takes nothing but the package from the repository's projects;
3. builds the sample game with it and plays it to its end through Godot's input;
4. publishes the sample as a Godot export does, for Windows and Linux, and looks at what comes along.

With `--opengl` step 2 also opens Godot's Compatibility renderer, on a screen in memory (Xvfb) with Mesa's card in software,
and runs the tests of drawing there: `CardTests` and `BesideTests`, in OpenGL and OpenGL ES, on Godot's main thread and on one
of its own. The other tests that need a display are run at the desk, and so is drawing with Direct3D 12 and Vulkan
(`run.py --window` in the tests' folder). The parts that need no Godot are ordinary framework tests,
`tests/HultUI.Godot.Tests`.

To run the job at the desk:

```powershell
python scripts/godot/try_package.py --godot "C:\path\to\Godot_v4.8-stable_mono_win64_console.exe"
```

**A newer Godot** is one change to `VERSION` and the hashes in `get_godot.py` and to every project that names it.
`scripts/ci/test_ci.py` checks that they agree. It raises the oldest Godot a game can use, so Dependabot does not propose it.

### The performance gate

`tests/HultUI.Samples.PerfSuite.Tests` runs every scenario of the
[performance suite](https://github.com/fredrikhu/hultui/blob/main/samples/HultUI.Samples.PerfSuite/README.md) but those of Windows' UI Automation, and compares what
four steps of each do with `counts.json` beside it. It is a framework test project like any other, so it runs in every pull
request, on Windows and Linux, and takes about 20 seconds alone, up to
a minute beside the other suites.

**It compares counts, never times.** A hosted runner is too noisy to time anything, and these are the same on Windows and
Linux, at a desk and on a runner:

| Count | Must be |
|---|---|
| `bytes` allocated on the UI thread | within 0.5 % or 128 bytes, whichever is more |
| `shaped`: strings handed to the text shaper | equal |
| `builds`: component builds | equal |
| `elements` made | equal |
| `frames` drawn | equal |
| `figure`: what the scenario itself counts, such as rows made or accessibility trees built | equal |

**Doing less fails too.** A gain that nobody records can be lost again unseen. When a change is meant, more or less, record it
and commit the file. Its diff shows what the pull request does to each scenario:

```powershell
$env:HULTUI_UPDATE_COUNTS = "1"; dotnet test tests/HultUI.Samples.PerfSuite.Tests -c Release; $env:HULTUI_UPDATE_COUNTS = $null
```

Add `--filter "DisplayName~text/wrap"` for some of the scenarios; the others keep their lines. A new scenario has no line, and
fails until it is recorded.

- **It says nothing about time.** A slower algorithm that allocates and builds as much passes. For time, compare captures
  of the suite at the desk (its README, Captures and comparing them).
- **A .NET update can move the bytes** with nothing changed here, as setup-dotnet takes the newest 11.0 SDK. The failure names
  the .NET the counts were recorded on and the one that ran.
- **Release only.** A Debug build skips it. The test process runs without tiered compilation, so that the bytes do not depend on
  how far the JIT has got.
- **Four processors, on any machine.** .NET's concurrent collections allocate for each processor, and SkiaSharp makes one for
  every canvas, so opening a window took 0.6 % more on a PC of 28. `counts.runsettings` beside the tests tells the process it has
  the four of GitHub's runners. `dotnet test` on the project reads it; a test fails if a run goes without.

### Runs on main

One full run on `main` goes at a time, and a newer merge does not cancel it. The next one waits.
GitHub keeps only the newest waiting run of a concurrency group, so when a third merge comes, the
second one's run is cancelled before it starts, and the third's, which contains the second, covers
it. Every commit is so covered by a finished run of its own or of a later commit. To test a commit
whose run was cancelled this way, re-run it, or `gh workflow run ci.yml --ref <tag or branch>`.
Neither takes the place of a waiting run.

**When a full run on `main` fails**, CI opens the issue "The full test run on main fails", or
updates it while one is open: the failing tests, the failed jobs, the commit, and what was merged
since the last green run. A failure of the macOS keyring job alone opens none. Fix `main` or
revert, and close the issue when a run is green.

**When an app's test finds a framework bug**, add a small framework test with the fix: one that
fails without the fix, in the framework's own test projects (usually `HultUI.Core.Tests` or
`HultUI.Headless.Tests`), with no app in it. Pull requests do not run the app's test for a change in
`src/`, so only the framework test keeps the bug from coming back through the next one. Run it once
without the fix, to see it fail.

### Running an app's tests locally

```powershell
dotnet test tests/Junction.Tests -c Release
```

The same for `Aperture`, `Lattice`, `Meridian`, `Reel`, `Tempo` and `VesperCommander`. For one class,
add `--filter "FullyQualifiedName~DiffFindTests"`. One of CI's parts of Junction.Tests, as CI runs it:

```powershell
dotnet test tests/Junction.Tests -c Release --filter (python scripts/ci/select_tests.py filter Junction 1)
```

Two parts at once on one machine need a `TEMP` folder each, because the tests keep Junction's
settings there. Everything CI runs on Windows is `dotnet test HultUI.slnx -c Release`, and on Linux
`dotnet test HultUI.CrossPlatform.slnf -c Release` (from Windows: `scripts/wsl-test.sh`).

## The images

The jobs name `windows-2025`, `ubuntu-24.04` and (`meridian-keyring` alone) `macos-15`, not `-latest`. A `-latest` label moves to a
new image on GitHub's schedule, and the apt package names in these workflows are Ubuntu
24.04's (the `t64` names, `7zip`). Moving to a newer image is a change to every workflow at
once, made on purpose.

What the jobs add to the image:

| Job | Adds | Why |
|---|---|---|
| every job that runs `dotnet` | `actions/setup-dotnet` with `global-json-file: global.json` | the repository's `global.json` asks for SDK 11.0.100 with `rollForward: latestFeature`, which setup-dotnet turns into the newest 11.0 SDK; the same file picks the SDK on every machine, so CI and a desk build alike |
| `test-linux` | `fonts-dejavu-core fonts-noto-cjk fonts-noto-core fonts-noto-color-emoji 7zip libenchant-2-2 hunspell-en-us hunspell-en-gb hunspell-sv libvulkan1 mesa-vulkan-drivers vulkan-validationlayers libegl1 libgl1 libgles2 libgl1-mesa-dri` | see the next section |
| `test-linux` | `-p:EnableWindowsTargeting=true` on the build | the projects that target `net11.0-windows` compile on Linux only with it |
| `test-linux`, `cef-natives` | `sysctl kernel.apparmor_restrict_unprivileged_userns=0` | Ubuntu 24.04 forbids an unconfined program a user namespace, so Chromium's sandbox cannot start: the CEF engine tests time out and `CefSandboxTests.OnThisMachine_TheSandboxCanStart` fails. The old runner, a Proxmox container, had its host's 0. Not something to ask of a user (`docs/design/WEBVIEW-LINUX-BRIEF.md`), but a hosted VM is thrown away after its job |
| `meridian-keyring` Linux | `gnome-keyring libsecret-1-0 dbus-daemon`, then a private `dbus-run-session` with `gnome-keyring-daemon --unlock` | a Secret Service with an unlocked login keyring, for Meridian's `PlatformKeyringTests` (`MERIDIAN_KEYRING_TESTS=1`) and HultUI's `CredentialStoreTests` in Junction.Tests (`HULTUI_KEYRING_TESTS=1`) |
| `meridian-keyring` macOS | a throwaway `meridian-ci.keychain`, unlocked and made the default | the runner's login keychain may be locked, and a locked one asks a person |
| `ci.yml` `android` | the Android workload; the SDK packages it targets (`-t:InstallAndroidDependencies`); the image's JDK 21 as `JavaSdkDirectory`; libmpv for both Android ABIs from `mpv-natives-ci`; `ffmpeg` if missing; a KVM udev rule; an API 35 x86_64 emulator (`google_apis`, `pixel_6`) through `reactivecircus/android-emulator-runner` | the APKs build as at the desk (Debug, assemblies embedded). The smoke test plays a clip that ffmpeg makes, because the trimmed libmpv has no lavfi |
| `aperture-android` `build` | as `ci.yml` `android`, plus libmpv's Android licence reports | a Release APK (trimmed, both ABIs), checked by `scripts/android-release-smoke.ps1` on the same emulator |
| `aperture-android` `sign` | nothing: the image's newest build tools (`apksigner`, `zipalign`) | re-signs the tested APK; restores and compiles nothing, so no package code runs beside the key |
| installers | Inno Setup, when the image lacks it | the step falls back to `choco install innosetup` |
| `mpv-natives` Windows | an MSYS2 MINGW64 toolchain and the packages `native/mpv/README.md` lists | through `msys2/setup-msys2` |
| `mpv-natives` Linux | the apt list in `native/mpv/README.md` | |
| `mpv-natives` Android | the build tools, gawk, and the NDK `versions.env` pins | installed with the image's `sdkmanager`; not yet run (plan 20 phase 5) |
| `godot` | Godot, through `scripts/godot/get_godot.py`; `xvfb`, Mesa's OpenGL and the X libraries Godot loads | not in the image; a screen in memory and a card in software, to draw with OpenGL |
| `cef-natives` | `bzip2`, both `binutils` (a `strip` per RID), CEF's runtime libraries, Mesa | `native/cef/build.sh`, and the engine tests on the packed CEF |
| `cef-helper` | `gcc-aarch64-linux-gnu` | to cross-compile the linux-arm64 helper |

The Windows image already has what NativeAOT needs (Visual Studio with the C++ workload),
Python, `gh`, Git for Windows and 7-Zip.

## Tests that skip on a missing font or tool

Some tests need something a machine may not have, and skip rather than fail, naming what to
install:

| Attribute | Needs | Linux package |
|---|---|---|
| `[HanFontsFact]` | a font with Han ideographs | `fonts-noto-cjk` |
| `[DevanagariFontsFact]` | a font that shapes Devanagari | `fonts-noto-core` |
| `[ColourEmojiFact]`, `[ColourEmojiTheory]` | a colour emoji face | `fonts-noto-color-emoji` |
| `[SevenZipFact]` (Vesper) | a `7z` on the path | `7zip` |
| `[SystemDictionaryFact]` (`SpellCheckerTests`) | the system's spell-checker with American, British or Swedish; on Windows, that language in its settings | `libenchant-2-2`; `hunspell-en-us`, `hunspell-en-gb`, `hunspell-sv` |
| `[EachCard]` (`HultUI.Rendering.Skia.Tests`) | a graphics card with Vulkan or OpenGL, or one in software; Windows always has one. `vulkan-validationlayers` makes the tests check the rules of Vulkan too. OpenGL through GLX runs only where there is an X server | `mesa-vulkan-drivers`; `libegl1 libgl1 libgl1-mesa-dri` |
| `[MpvFact]` | libmpv (`HULTUI_MPV_PATH`) | none: `mpv-natives.yml` points the backend tests at the build |
| `[CefFact]` | a usable CEF (`HULTUI_CEF_DIR`) | none: `cef-natives.yml` points the engine tests at the packed CEF |

So a run that reports more skipped tests than the last one is usually a runner missing a
package. `cef-natives.yml` fails on purpose when its CEF tests skip, because a package proved
by skipped tests is not proved.

Golden images do not depend on installed fonts: `HultUI.Headless` bundles the DejaVu files they
draw with.

The UI-automation tests in `HultUI.UiTests` open real windows and need a GPU. They skip unless
`HULTUI_UITESTS` is set, and no workflow sets it.

## Rules for a public repository

- **Triggers.** Pushes (which need write access), tags, `workflow_dispatch`, and `pull_request`
  for `ci.yml` and `nuget.yml`'s `pack` job alone, so Dependabot's weekly pull requests
  (`.github/dependabot.yml`) are tested, and packed, before they merge. `nuget.yml`'s `publish`
  job runs for a `hultui-v*` tag only. `pull_request` gives a run for a fork or for Dependabot a read-only token
  and no secrets. Keep the repository setting that asks for approval before a first-time
  contributor's workflows run. No `pull_request_target` and no `workflow_run`: both run with
  this repository's token on code someone else chose.
- **Issues.** `ci.yml`'s `report-red-main` job has `issues: write`, on `main` only. It updates only an
  issue that GitHub Actions opened itself, and commit titles go in with their `@` disarmed.
- **Token.** The repository default is read-only (Settings → Actions → General → Workflow
  permissions). Every workflow declares `contents: read` at the top. Only a job that publishes a
  release declares `contents: write`, and only the steps that publish get `GH_TOKEN`. The
  natives builds compile a dozen upstream projects with no token in their environment. Only the
  jobs that publish to nuget.org declare `id-token: write` (for nuget.org's Trusted Publishing,
  and the build provenance), and `docs-site.yml`'s `deploy`, with `pages: write`, for GitHub Pages. They check out nothing.
  `nuget.yml`'s `docs-site` job has `actions: write`, to start `docs-site.yml` on `main`: the site's environment,
  `github-pages`, takes a deployment from `main` only.
- **Checkout.** Every `actions/checkout` sets `persist-credentials: false`, so the token is not
  left in `.git/config` for later steps. Nothing after checkout needs git credentials.
- **Tag names.** A tag's version is checked against `X.Y.Z[-suffix]` before it reaches a
  command line, and it reaches one through an environment variable, not `${{ }}` inside a
  script.
- **Actions.** GitHub's own (`actions/*`) are used by major version. A third-party action is
  pinned to a full commit SHA with the version in a comment, as `msys2/setup-msys2` is.
- **Secrets.** One environment holds the only secrets: `android-release`, with Aperture's Android
  signing key (`ANDROID_KEYSTORE_BASE64`, `ANDROID_KEYSTORE_PASSWORD`). Only `aperture-android.yml`'s
  `sign` job names it. That job builds and fetches nothing but the APK the `build` job tested, so
  no restored package or upstream code runs where the key is. The environment admits only `main`
  and `aperture-android-v*` refs, so a pull request's branch cannot reach it, and it waits for the
  owner's approval. Adding a secret anywhere else, above all to a workflow that builds fetched
  upstream code, is a decision to make carefully, not a convenience.
- **Publishing to nuget.org.** No secret at all: the `nuget` environment holds none. Its jobs
  (`nuget.yml` `publish`, and the `nuget` jobs of the natives workflows) get a one-hour nuget.org
  key by Trusted Publishing, which nuget.org grants only to this repository, the policy's
  workflow file and this environment. Like `android-release`, the environment admits only its
  release tags (`hultui-v*`, `mpv-natives-v*`, `cef-natives-v*`) and waits for the owner's
  approval, and the jobs run nothing but `dotnet nuget push` on packages an earlier job made.
- **Artifacts.** In a public repository, anyone can download them. Nothing secret goes in.
- **Timeouts.** Every job has `timeout-minutes`, well above its normal time, so a hang ends
  instead of running for GitHub's default of six hours.

## Releases

Pushing `<app>-vX.Y.Z` (for example `junction-v1.22.0`) runs that app's installer workflow, which
creates the GitHub release with `GITHUB_TOKEN` and attaches the installer, then the RPM.
Pushing `hultui-vX.Y.Z` (for example `hultui-v0.1.0-preview.1`) runs `nuget.yml`, which publishes
the framework packages to nuget.org once the `nuget` environment's deployment is approved, and
`mpv-natives-v*` and `cef-natives-v*` publish the natives the same way (`docs/PACKAGING.md`,
Publishing).

- **A release needs a green `main`.** The tagged commit must be on `main`, and a full run of `ci.yml`
  must have passed on that commit; the macOS keyring job does not count. The job `green-main`
  (`release-gate.yml`) checks it before anything is published, and waits up to an hour while a run
  of the commit is still going. If the commit has no run of its own, because a later merge took its
  place, start one and then re-run the release's failed jobs:

  ```bash
  gh workflow run ci.yml --ref junction-v1.22.0
  ```

- **To release without a green `main`**, for example because the failing test is another app's, start
  the release workflow by hand on the tag, with the override:

  ```bash
  gh workflow run junction-installer.yml --ref junction-v1.22.0 -f release_without_green_main=true
  ```

  This skips only the check. The workflow's own tests still have to pass, and the run shows a warning
  that the check was skipped. Every release workflow takes it, `nuget.yml` and the natives included.

- **An installer workflow runs its own app's tests, not the whole solution's**: the app's suite, and
  of the framework's `HultUI.Headless.Tests` (real render passes) and suites of libraries the
  app builds on. On Linux, Junction's and Meridian's run those framework suites only. The green
  run on `main` covers the rest, so a release forced past the check has had no other tests.
  Junction.Tests runs in the same parts as in `ci.yml`: when their number in
  `tests/Junction.Tests/ci-shards.json` changes, change `shard:` in `junction-installer.yml` too
  (`scripts/ci/test_ci.py` fails until you do).

- **Push at most three tags in one `git push`.** For a larger push GitHub fires no push events
  at all, so no release workflow starts. If that happens, start each one from its tag:

  ```bash
  gh workflow run junction-installer.yml --ref junction-v1.22.0
  ```

- **The natives releases did not move with the repository.** Aperture's and Reel's installers
  download libmpv from this repository's `mpv-natives-ci` prerelease, so that release has to
  exist here first: `gh workflow run mpv-natives.yml` creates it. The same holds for
  `cef-natives-ci` and `cef-helper-ci`.

## Cost and speed

Standard GitHub-hosted runners are free and unmetered for a public repository. For a private
one, minutes count against the account's allowance, and Windows minutes count double.

Hosted runners start from a clean image every time, so each job restores NuGet packages and
the natives builds fetch their sources again. They are also slower than the development
machine the old Windows runner was, and a private repository's standard runners have half the
cores of a public one's (2 against 4). Measured on the first runs, 2026-10-24, with the
repository still private:

| Job | Hosted, private (2 cores) | Self-hosted before |
|---|---|---|
| `ci.yml` `docs` | 2 min | |
| `ci.yml` `test` (Windows) | 25.5–26 min: build 4, tests 21–22 | |
| — of which `Junction.Tests` | 15–17 min | about 3.5 min |
| — `HultUI.Rendering.Skia.Tests`, `VesperCommander.Tests`, `HultUI.Text.Tests` | 2.5–4.5, 1–3.5, 2.5 min | |
| `ci.yml` `test-linux` | 8.5 min: tests 8 (one run of the same job in `junction-installer.yml`, which ran the whole filter until 2026-12-26, took 21) | |
| `<app>-installer.yml` `installer` | 3–4 min: NativeAOT publish, Inno Setup (on the image) | |
| Vesper, Aperture, Reel `test` | 2.5–5.5 min | |
| `mpv-natives.yml` | 22 min: Windows 21 (MSYS2 1.5, build 18), Linux 13, package 1 | |
| `cef-natives.yml` | 7 min | |
| `cef-helper.yml` | 2 min | |

Until 2026-12-26 one Windows job ran every test, in pull requests too: 21 to 31 minutes, 19 of them
Junction.Tests, against 6 to 8 for `test-linux` and `android`. That is why app tests now have jobs of
their own (What runs where). The first run after the change, a full one:

| Job | Minutes | Of which tests |
|---|---|---|
| `windows` | 8.2 | 3.2 (build 3.8) |
| `windows-apps` | 6.0 | 3.8 |
| `junction`, four parts | 5.5 to 9.2 | 3.9 to 7.2, before the parts were balanced again |
| `test-linux` | 7.3 | 3.8 (build 3.0) |
| `android` | 6.7 | |
| `docs`, `meridian-keyring` (Linux) | 2.1, 1.6 | |
| **From the start to `test`** | **9.6** | |

A pull request that changes no app has no `windows-apps` and no `junction`, so it waits for `windows`:
8 to 9 minutes.

A free account runs at most 20 jobs at once, 5 of them on macOS. A full run is 13 jobs, up to 11
of them at the same time, which is why only one goes on `main` at a time.

## Traps

- **A `run:` step in `pwsh` passes or fails on its last command only.** Two `dotnet test`
  lines in one step used to pass when the first failed and the second passed. Check
  `$LASTEXITCODE` between commands, as the Aperture and Reel test steps do.
- **A job whose `runs-on` matches no runner waits** — for up to a day — rather than failing.
  That is how the first push to this repository looked: its jobs still asked for
  `[self-hosted, windows, x64]`.
- **The MSYS2 toolchain is always today's.** `msys2/setup-msys2` with `update: true` installs
  the current packages, and MSYS2 builds `mingw-w64-crt` from upstream's git. The old runner's
  MSYS2 had stayed at crt r375; the first hosted run got r532, which moved `__mingw_fe_dfl_env`
  into `libmingw32.a` and broke the static `libmpv-2.dll` link (worked around in
  `native/mpv/build-libmpv.sh`). A native build that fails at a link step with nothing changed
  here is most likely the toolchain moving: compare the `pacman` versions in the log.
- **Ubuntu 24.04 limits user namespaces.** See the `sysctl` row above: without it, every CEF
  engine test times out after ten seconds with "CEF is not running", which looks like a hang,
  not a missing permission.
