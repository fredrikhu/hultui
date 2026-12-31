# Linux packages (Fedora RPM)

Each app is packaged as an RPM for Fedora, x86_64. One script builds any of them, and CI builds
them on every release tag next to the Windows installer (`.github/workflows/linux-rpm.yml`).

| App | Package | Command | Desktop id |
|---|---|---|---|
| Vesper Commander | `vesper-commander` | `vesper [folder]` | `org.hultui.VesperCommander` |
| Junction | `junction` | `junction [repository…]` | `org.hultui.Junction` |
| Reel | `reel` | `reel [file]` | `org.hultui.Reel` |
| Aperture | `aperture` | `aperture` | `org.hultui.Aperture` |
| Meridian | `meridian` | `meridian` (the command-line runner) | `org.hultui.Meridian` |
| Lattice | `lattice` | `lattice [solution, project, folder or assembly]` | `org.hultui.Lattice` |
| Tempo | `tempo` | `tempo [file or folder…]` | `org.hultui.Tempo` |

## Building one

```bash
packaging/linux/build-rpm.sh vesper 1.2.0        # or junction, reel, aperture, meridian, lattice, tempo
packaging/linux/build-rpm.sh vesper 0.1.0-dev.1  # a prerelease: RPM release 0.dev.1
```

The RPM lands in `packaging/linux/out/`. You need the .NET SDK, plus `clang` and
`zlib-ng-compat-devel` for Native AOT, `rpm-build` and `icoutils`.

## Installing

```bash
sudo dnf install ./vesper-commander-1.2.0-1.fc44.x86_64.rpm
```

Fedora's rpm checks signatures and refuses a package without one. A release RPM is signed when
the repository has the `RPM_SIGNING_KEY` secret. Import its public key, attached to the release
as `RPM-GPG-KEY-hultui.asc`, once:

```bash
sudo rpm --import RPM-GPG-KEY-hultui.asc
```

A package you built yourself is unsigned, and dnf's `--no-gpgchecks` doesn't get past rpm's own
policy (`_pkgverify_level all` on Fedora 45). Either sign it with your own key (`rpmsign
--addsign`, then import your public key as above), or install it with rpm, checking only that the
file is intact:

```bash
sudo rpm -i --define '_pkgverify_level digest' ./vesper-commander-….rpm
```

rpm doesn't fetch dependencies, so install any that are missing first. On a Fedora desktop that
is usually only `mpv-libs` for Reel and Aperture, and `cef` for Meridian's web preview.

## What is in a package, and why

- **The app** goes in `/usr/lib64/<package>/`: the Native AOT executable and the native libraries
  it brings (SDL3, SkiaSharp and HarfBuzzSharp).
  They are private to it. The spec keeps RPM from offering them to other packages, and turns off
  `/usr/lib/.build-id` links, because the five apps carry identical copies and those links would
  make any two of them conflict.
- **Requirements** that RPM can't find by itself are listed in the spec. SDL loads Wayland,
  xkbcommon, EGL and Vulkan at run time, and .NET loads ICU and OpenSSL the same way.
  RPM finds the rest by reading the binaries.
- **Reel and Aperture use Fedora's libmpv** (`mpv-libs`). The LGPL build the Windows installers
  bundle is made on Ubuntu and links Debian's `libbz2.so.1.0`, which Fedora doesn't have. Stock
  Fedora's FFmpeg leaves out some codecs (HEVC among them); RPM Fusion's `ffmpeg-libs` adds them.
- **Meridian's web preview uses Fedora's CEF** (`cef`, in `/usr/lib64/cef`), which is recommended
  rather than required: without it, everything else works and the preview says what is missing.
  The helper CEF starts its child processes from, `hultui-cef-helper`, is in the package.
- **Junction and Aperture check spelling with Enchant** (`enchant2`), which is recommended too: without it, or without a
  dictionary for the user's language (`hunspell-sv` for Swedish), nothing is marked.
- **The desktop entry** is named after the app's id, which the app also gives its window
  (`Application.SetAppMetadata` in each `Program.cs`). The desktop matches the window's Wayland
  `app_id` against it, for the taskbar icon and for passing activation along. With
  `StartupNotify=true`, a launch from the menu or a file manager carries an activation token.
  Vesper's single instance uses it to bring the running window forward.
- **Icons** are the Windows `.ico` files' own hand-drawn sizes, extracted into `hicolor`.
- **AppStream metadata** (`apps/*.metainfo.xml`) is what Discover and GNOME Software show. The
  build adds the version as a release.

The apps' files live in `apps/`, and the shared spec is `hultui-app.spec`.
