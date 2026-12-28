#!/bin/bash
# What Orca says of a HultUI app, on a Windows PC: Orca's own log of each phrase it hands the speech
# synthesizer, in WSL's Fedora, on a virtual display. No sound, no desktop, and nothing installed.
# docs/plans/24-reader-vm.md, section 10.
#
#   wsl -d FedoraLinux-44 --exec bash /mnt/c/<checkout>/scripts/orca/orca.sh setup
#       Once: Orca, Xvfb and what they need from Fedora's repository (21 MiB), unpacked in ~/orca-try.
#   ... orca.sh build [ref]
#       The walk app (scripts/orca/Walk) and the Fluent sample of a branch or commit of the Windows
#       checkout, as scripts/wsl-test.sh takes one. Default: the checkout's own HEAD.
#   ... orca.sh hear <display> <walk|fluent|path> <step>...
#       Starts the app, or the program at a full path (a Godot game exported for Linux, as of
#       scripts/orca/GodotWalk), and Orca on virtual display <display>, does the steps, prints what was said
#       after each. Runs on different displays (91, 92, 93) go side by side. A step is
#         Tab  Alt+Down  Page_Down     a key or a chord, by its X name
#         x5:Tab                       the key five times
#         Tab~volume                   the key until something with "volume" is said, 45 times at most
#         type:123                     the letters, one by one
#
# From Git Bash, prefix MSYS_NO_PATHCONV=1, or /mnt/c/... becomes C:/Program Files/Git/mnt/c/...
set -euo pipefail
here=$(cd "$(dirname "$0")" && pwd)
home=~/orca-try
clone=~/src/hultui-orca
export DOTNET_ROOT=/usr/local/share/dotnet PATH=/usr/local/bin:/usr/bin:/usr/sbin DOTNET_CLI_TELEMETRY_OPTOUT=1

case ${1:-} in
setup)
    mkdir -p "$home/rpms" "$home/schemas"
    cd "$home/rpms"
    dnf download --arch=x86_64 --arch=noarch orca python3-dasbus python3-speechd speech-dispatcher-libs \
        python3-brlapi brlapi python3-louis liblouis \
        xorg-x11-server-Xvfb libXfont2 libXdmcp libfontenc libxkbfile xkbcomp
    rpm -K ./*.rpm                          # Fedora's signatures; stops here if one is wrong
    rm -rf "${home:?}/root" && mkdir "$home/root" && cd "$home/root"
    for package in ../rpms/*.rpm; do rpm2archive - < "$package" | tar xz; done
    cp /usr/share/glib-2.0/schemas/*.xml usr/share/glib-2.0/schemas/*.xml "$home/schemas/"
    glib-compile-schemas "$home/schemas"
    ;;
build)
    win=$(cd "$here/../.." && pwd)
    if [ -f "$win/.git" ]; then             # a worktree: its .git names the repository's folder, as Windows does
        gitdir=$(wslpath -u "$(sed -n 's/^gitdir: //p' "$win/.git" | tr -d '\r')")
    else
        gitdir=$win/.git
    fi
    cd ~                                    # out of the Windows tree, where git fails on a worktree's .git
    repository=${gitdir%/worktrees/*}
    ref=${2:-$(sed 's|^ref: refs/heads/||' "$gitdir/HEAD")}
    git=(git -c 'safe.directory=*')
    [ -d "$clone" ] || "${git[@]}" clone -q --no-checkout "$repository" "$clone"
    cd "$clone"
    "${git[@]}" fetch -q "$repository" "$ref"
    git checkout -q --detach FETCH_HEAD
    git log --oneline -1
    dotnet build samples/HultUI.Samples.Fluent -c Release -v q -nologo
    dotnet build scripts/orca/Walk -c Release -v q -nologo
    ;;
hear)
    export N=$2 HERE=$here ORCA_HOME=$home
    case $3 in
    walk) export APP=$clone/scripts/orca/Walk/bin/Release/net11.0/OrcaWalk ;;
    fluent) export APP=$clone/samples/HultUI.Samples.Fluent/bin/Release/net11.0/HultUI.Samples.Fluent ;;
    /*) export APP=$3 ;;
    *) echo "walk, fluent or a full path, not '$3'" >&2; exit 2 ;;
    esac
    shift 3
    # Orca's files lie over /usr in a mount namespace of this run's own, gone when it ends.
    exec unshare -Urm --kill-child -pf --mount-proc bash "$here/display.sh" "$@"
    ;;
*)
    sed -n '2,/^set /p' "$0" | sed '$d; s/^# \{0,1\}//'
    exit 2
    ;;
esac
