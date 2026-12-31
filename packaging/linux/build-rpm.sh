#!/usr/bin/env bash
# Builds the Fedora RPM of one HultUI app.
#
#   packaging/linux/build-rpm.sh <app> [version]
#
#   app      vesper | junction | reel | aperture | meridian | lattice | tempo
#   version  1.2.0, or a prerelease such as 0.1.0-ci.42 (default 0.0.0-dev)
#
# Publishes the app with Native AOT for linux-x64, stages it the way it installs (the app in
# /usr/lib64/<package>/, a command in /usr/bin, the desktop entry, AppStream metadata and
# icons under /usr/share), then has rpmbuild package that tree (hultui-app.spec).
# The RPM lands in packaging/linux/out/.
#
# Needs the .NET SDK, clang and zlib headers (Native AOT), rpmbuild, and icotool (icoutils).
set -euo pipefail

app=${1:?"usage: $0 <vesper|junction|reel|aperture|meridian|lattice|tempo> [version]"}
version=${2:-0.0.0-dev}

root=$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)
here=$root/packaging/linux

cli_project=""
requires="" requires2="" recommends="" recommends2=""
case $app in
  vesper)
    pkg=vesper-commander; id=org.hultui.VesperCommander; exe=VesperCommander; command=vesper
    project=apps/VesperCommander/VesperCommander.csproj; ico=apps/VesperCommander/Assets/vesper.ico
    # Archives other than zip go through 7-Zip; "Retry as root" through pkexec; an smb:// server's
    # shares are listed by Samba's smbclient.
    recommends="7zip"; recommends2="polkit, samba-client" ;;
  junction)
    pkg=junction; id=org.hultui.Junction; exe=Junction; command=junction
    project=apps/Junction/Junction.csproj; ico=apps/Junction/Assets/junction.ico
    requires="/usr/bin/git"
    # Checks the spelling of commit messages and merge requests, with the dictionaries of the
    # languages installed. Without it nothing is marked.
    recommends="enchant2" ;;
  reel)
    pkg=reel; id=org.hultui.Reel; exe=Reel; command=reel
    project=apps/Reel/Reel.csproj; ico=apps/Reel/Assets/reel.ico
    # Fedora's own libmpv (mpv-libs). The LGPL build the Windows installer ships is made on
    # Ubuntu and links Debian's libbz2.so.1.0, which Fedora does not have.
    requires="libmpv.so.2()(64bit)" ;;
  aperture)
    pkg=aperture; id=org.hultui.Aperture; exe=Aperture; command=aperture
    project=apps/Aperture/Aperture/Aperture.csproj; ico=apps/Aperture/Aperture/Assets/aperture.ico
    requires="libmpv.so.2()(64bit)"
    # Checks the spelling of a report and of a reply to one.
    recommends="enchant2" ;;
  meridian)
    # /usr/bin/meridian is the command-line runner, as meridian.exe is on Windows; the window
    # is started from the desktop entry.
    pkg=meridian; id=org.hultui.Meridian; exe=Meridian; command=meridian
    project=apps/Meridian/Meridian/Meridian.csproj; ico=apps/Meridian/Meridian/Assets/meridian.ico
    cli_project=apps/Meridian/Meridian.Cli/Meridian.Cli.csproj
    # The web preview runs on Fedora's CEF (/usr/lib64/cef); its helper comes in the package.
    # Recommended, not required: without it, responses still show, and the preview says what's missing.
    recommends="cef" ;;
  lattice)
    # Asks `dotnet msbuild` where a project builds only when nothing is under its bin folder, and
    # lets the user pick the assemblies when that fails too, so the SDK is not a dependency.
    pkg=lattice; id=org.hultui.Lattice; exe=Lattice; command=lattice
    project=apps/Lattice/Lattice/Lattice.csproj; ico=apps/Lattice/Lattice/Assets/lattice.ico ;;
  tempo)
    pkg=tempo; id=org.hultui.Tempo; exe=Tempo; command=tempo
    project=apps/Tempo/Tempo/Tempo.csproj; ico=apps/Tempo/Tempo/Assets/tempo.ico ;;
  *) echo "unknown app '$app': vesper, junction, reel, aperture, meridian, lattice or tempo" >&2; exit 2 ;;
esac

# RPM's Version may not hold a '-': 1.2.0 is release 1, and 0.1.0-ci.42 is 0.1.0 at release
# 0.ci.42, which sorts before the 0.1.0-1 it leads up to.
if [[ ! $version =~ ^([0-9]+\.[0-9]+\.[0-9]+)(-([0-9A-Za-z.-]+))?$ ]]; then
  echo "not a version: '$version'" >&2; exit 2
fi
rpm_version=${BASH_REMATCH[1]}
pre=${BASH_REMATCH[3]}
rpm_release=1
if [[ -n $pre ]]; then rpm_release="0.${pre//-/.}"; fi

work=$here/out/work/$pkg
stage=$work/stage
lib=$stage/usr/lib64/$pkg
rm -rf "$work"
mkdir -p "$lib" "$stage/usr/bin" "$here/out"

echo "── Publishing $exe $version (linux-x64, Native AOT)"
dotnet publish "$root/$project" -c Release -r linux-x64 "-p:Version=$version" -o "$work/publish" -nologo
cp -a "$work/publish/." "$lib/"
if [[ -n $cli_project ]]; then
  dotnet publish "$root/$cli_project" -c Release -r linux-x64 "-p:Version=$version" -o "$work/cli" -nologo
  mkdir -p "$lib/cli"
  cp "$work/cli/meridian" "$lib/cli/meridian"
fi
# Symbols and API docs stay out, as they do in the Windows installers.
find "$lib" \( -name '*.pdb' -o -name '*.xml' -o -name '*.dbg' \) -delete
# NuGet hands the native libraries over as rwxr--r--; everything gets the usual modes.
find "$lib" -type d -exec chmod 0755 {} +
find "$lib" -type f -exec chmod 0644 {} +
find "$lib" -type f -exec sh -c 'for f; do if head -c4 "$f" | grep -q ELF; then chmod 0755 "$f"; fi; done' sh {} +

if [[ -n $cli_project ]]; then
  ln -s "../lib64/$pkg/cli/meridian" "$stage/usr/bin/$command"
else
  ln -s "../lib64/$pkg/$exe" "$stage/usr/bin/$command"
fi

install -Dm0644 "$here/apps/$id.desktop" "$stage/usr/share/applications/$id.desktop"
install -Dm0644 "$root/LICENSE" "$stage/usr/share/licenses/$pkg/LICENSE"

# AppStream metadata, with this build as its release.
metainfo=$stage/usr/share/metainfo/$id.metainfo.xml
install -Dm0644 "$here/apps/$id.metainfo.xml" "$metainfo"
sed -i "s|</component>|  <releases>\n    <release version=\"$version\" date=\"$(date -u +%F)\"/>\n  </releases>\n</component>|" "$metainfo"

# The icons are the Windows .ico's own hand-drawn sizes, each to its hicolor folder; sizes the
# theme has no folder for (20, 40) are left out. Where an .ico holds a size twice, the deepest
# colour wins.
mkdir -p "$work/ico"
icotool -x -o "$work/ico" "$root/$ico"
for size in 16 22 24 32 48 64 96 128 256 512; do
  # icotool names them <name>_<index>_<w>x<h>x<depth>.png.
  best=$(for f in "$work/ico"/*_"${size}x${size}x"*.png; do
           if [[ -e $f ]]; then d=${f##*x}; echo "${d%.png} $f"; fi
         done | sort -n | tail -1 | cut -d' ' -f2-)
  if [[ -n $best ]]; then
    install -Dm0644 "$best" "$stage/usr/share/icons/hicolor/${size}x${size}/apps/$id.png"
  fi
done
[[ -f $stage/usr/share/icons/hicolor/256x256/apps/$id.png ]] || { echo "no 256 px icon in $ico" >&2; exit 1; }

# The first paragraph of the AppStream description is the package's.
description=$(sed -n 's|.*<p>\(.*\)</p>.*|\1|p' "$here/apps/$id.metainfo.xml" | head -1)
summary=$(sed -n 's|.*<summary>\(.*\)</summary>.*|\1|p' "$here/apps/$id.metainfo.xml" | head -1)

defines=(
  --define "_topdir $work/rpmbuild"
  --define "app_pkg $pkg"
  --define "app_version $rpm_version"
  --define "app_release $rpm_release"
  --define "app_summary $summary"
  --define "app_description $description"
  --define "app_id $id"
  --define "app_command $command"
  --define "app_stage $stage"
)
if [[ -n $requires ]]; then defines+=(--define "app_requires $requires"); fi
if [[ -n $requires2 ]]; then defines+=(--define "app_requires2 $requires2"); fi
if [[ -n $recommends ]]; then defines+=(--define "app_recommends $recommends"); fi
if [[ -n $recommends2 ]]; then defines+=(--define "app_recommends2 $recommends2"); fi

echo "── Packaging $pkg-$rpm_version-$rpm_release"
rpmbuild -bb "$here/hultui-app.spec" "${defines[@]}"
find "$work/rpmbuild/RPMS" -name '*.rpm' -exec cp {} "$here/out/" \; -print
