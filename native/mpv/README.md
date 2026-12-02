# A trimmed, LGPL libmpv for HultUI.Media.Mpv

`HultUI.Media.Mpv` ships no native library. This directory builds the one it is
meant to run with: libmpv with the GPL parts left out, the pieces a desktop video
player never uses left out, and its own LGPL FFmpeg, libplacebo and libass linked
in — so an application that ships it takes on LGPL-2.1 obligations and nothing more.

| Component | Version (`versions.env`) | Licence | Role |
|---|---|---|---|
| mpv | v0.41.0, `-Dgpl=false` | LGPL-2.1+ | playback engine, render API |
| FFmpeg | n8.1.2, no `gpl`/`nonfree`/`version3` | LGPL-2.1+ | demuxers, decoders, protocols |
| libplacebo | v7.360.1, GL only | LGPL-2.1+ | mpv's GPU video pipeline |
| libass | 0.17.5 (MSYS2 package on Windows) | ISC | subtitles |
| nv-codec-headers | n12.1.14.0 | MIT | NVDEC and CUDA interop, loaded at run time; both hosts |
| dav1d | host package | BSD-2 | AV1 |
| freetype, fribidi, harfbuzz, zlib, brotli, libpng | host packages | permissive | text and compression |

Any other libmpv — a distribution's, a community build — works with the backend just
the same, but those are GPL. The licence is the whole reason this directory exists.

## What is trimmed, and why

- **GPL code**: mpv's `-Dgpl=false` drops the files never relicensed to LGPL (a few
  legacy outputs and filters). FFmpeg is configured without `--enable-gpl`,
  `--enable-nonfree` and `--enable-version3`, so no x264/x265, no LGPL-3-only bits.
- **Encoding**: FFmpeg's encoders, muxers and devices are off. The player only decodes.
- **Scripting and discs**: no Lua, no JavaScript, no yt-dlp hook, no libarchive, no
  DVD, Blu-ray or CD. A player component does not need them and each is a dependency.
- **Vulkan and shader compilers**: libplacebo and mpv are GL-only. The framework
  renders with GL, and Vulkan plus shaderc is most of a full libmpv's size.
- **Rubberband, zimg, lcms2, uchardet, VapourSynth**: off. Pitch-corrected speed uses
  mpv's own scaletempo2, which stays.
- **Windows**: one self-contained `libmpv-2.dll`; the static runtime and every
  dependency are linked in. Hardware decoding through NVDEC with CUDA interop, which
  is zero-copy and carries ten bits, falling back to D3D11VA/DXVA2 copy-back on
  hardware without NVDEC. CUDA is loaded at run time, so the DLL still loads where
  there is no NVIDIA driver — `objdump -p` must never list nvcuda.dll, and the build fails
  if it does (on Linux, if `readelf` lists libcuda).
- **Linux**: `libmpv.so.2` with FFmpeg, libplacebo and libass inside it; the base
  libraries (freetype, fribidi, harfbuzz, fontconfig, zlib, PipeWire, ALSA, PulseAudio, GL) come
  from the distribution, as any desktop has them. **NVDEC with CUDA interop**, so on
  NVIDIA `hwdec=auto` decodes with no copy through main memory. CUDA is loaded at run
  time, not linked: with no NVIDIA driver it finds nothing and mpv moves on. The driver
  must be 530.41 or newer, the floor set by the header version. No VAAPI yet: its interop
  needs EGL, and FFmpeg would link libva outright.

## Building

Windows, in an MSYS2 **MINGW64** shell (a plain MSYS2 extracted anywhere is enough —
it needs no system install):

```bash
pacman -S --needed base-devel git mingw-w64-x86_64-{toolchain,meson,ninja,pkgconf,nasm,python,python-jinja,libass,dav1d,zlib,freetype,fribidi,harfbuzz,libpng,brotli,bzip2,libiconv}
./build-libmpv.sh
```

Ubuntu 24.04 (the Linux runner):

```bash
sudo apt install -y build-essential git meson ninja-build nasm pkg-config python3 python3-jinja2 autoconf automake libtool \
  libfreetype-dev libfribidi-dev libharfbuzz-dev libfontconfig-dev libdav1d-dev zlib1g-dev \
  libasound2-dev libpulse-dev libpipewire-0.3-dev libgl-dev
./build-libmpv.sh
```

nv-codec-headers are fetched and installed by the script itself, so neither list above
has a package for them.

Sources are cloned into `work/src` at the pinned tags, built into `work/prefix`, and
the result lands in `out/<rid>/` with a `LICENCE-REPORT.txt` that `licence-report.sh`
writes from the configured trees, followed by the library's runtime dependencies. The
report fails the build if any GPL switch is found on, or if the installed nv-codec-headers
are not the pinned ones. `JOBS=n` sets parallelism; `MPV_WORK` and `MPV_OUT` move the
directories.

A kept `work/` is reused stage by stage, but only for what was built from the same tag and
options — each stage records that in `work/prefix/stamps/`. A clone that is not at its pinned
tag stops the build with a message rather than being built from: after a `versions.env` bump,
delete that clone (or all of `work/`). The script also checks for its toolchain before it
starts, so running it from Git for Windows' bash, which passes the host check, fails at once
instead of twenty minutes in.

To use the result: `HULTUI_MPV_PATH=out/win-x64/libmpv-2.dll dotnet test
tests/HultUI.Media.Backends.Tests`, or pack it — `src/HultUI.Media.Mpv.Natives` picks up
whatever `out/` holds and puts it under `runtimes/<rid>/native/`.

In CI, `.github/workflows/mpv-natives.yml` runs this on GitHub-hosted Windows and Ubuntu runners,
proves each library with the backend tests (`HULTUI_MPV_EXPECT_LGPL=1`), and packs.
Binaries move between jobs as assets of a GitHub release through
`scripts/release-transport.sh` (shared with the CEF helper workflow) — a dispatch run fills the rolling `mpv-natives-ci`
prerelease, a `mpv-natives-v*` tag fills its own release, `.nupkg` included.

## Android (plan 20 phase 5)

`build-libmpv-android.sh <abi>` cross-builds the same trimmed LGPL libmpv with the Android NDK,
on Linux (WSL is fine; never in `/mnt/c`): one self-contained `out/android-arm64/libmpv.so` (phones)
or `out/android-x64/libmpv.so` (the emulator), each with its `LICENCE-REPORT.txt`.

```bash
sudo dnf install meson ninja-build nasm cmake autoconf automake libtool python3-jinja2 gawk   # Fedora
ANDROID_NDK_HOME=~/android/android-ndk-r27c ./build-libmpv-android.sh arm64-v8a
ANDROID_NDK_HOME=~/android/android-ndk-r27c ./build-libmpv-android.sh x86_64
```

What differs from the desktop build, all in the script's header:
- **Nothing from the host.** dav1d, freetype, fribidi, harfbuzz and libass are built from the tags
  in `versions.env` too, and the NDK's static libc++ is linked in (libplacebo has C++). The library
  needs only Android's own: libc, libm, libdl, libz, libandroid, libEGL, libmediandk. The build fails
  if it needs anything else, or leaves a C++ runtime symbol to the loader.
- **MediaCodec.** FFmpeg's MediaCodec decoders (`--enable-jni --enable-mediacodec`) and mpv's
  AImageReader interop (`android-media-ndk`, zero-copy into GL ES). FFmpeg needs the app's Java VM;
  `HultUI.Media.Mpv` hands it over through `av_jni_set_java_vm`, which the library exports (the
  build checks it), from `JNI_GetCreatedJavaVMs` on Android 12 and later and from the activity
  before that.
- **Audio** through AAudio, AudioTrack the fallback.
- **Subtitles:** libass has no font provider (no fontconfig on Android). `HultUI.Media.Mpv` gives it
  the system's Roboto; fonts a file embeds work as anywhere.
- **The NDK** is pinned (`ANDROID_NDK_REVISION`, r27c), and so is the lowest Android it runs on
  (`ANDROID_API`, 29: Android 10).
- **16 KB pages.** The library links with `-Wl,-z,max-page-size=16384`, so its load segments are
  aligned for devices with 16 KB memory pages, which may refuse a library aligned for 4 KB (the
  APK build's XA0141 warning). r27c still aligns for 4 KB by default; r28 would not need the flag.
  The build fails if a load segment is aligned otherwise, or if a writable segment starts on a
  page that RELRO touches, which the loader makes read-only.

The natives package puts the two under `runtimes/android-arm64/native/` and
`runtimes/android-x64/native/`, which a .NET Android build puts in the APK's `lib/<abi>/`.
On the emulator (`spikes/AndroidHello`, `-e sample video`) H.264 and AV1 at 1080p play at their
30 fps, through MediaCodec (`mediacodec-copy`: the emulator's GL lacks what the zero-copy interop
needs), with AAudio, and ASS subtitles draw.

## Complete corresponding source

The LGPL asks that a recipient of the binary can get its source. It is: the upstream
repositories at the tags in `versions.env`, plus the two scripts here, which are the
whole of the modification (there are no patches). `THIRD-PARTY-NOTICES.md` in the
natives package says the same to whoever receives it.
