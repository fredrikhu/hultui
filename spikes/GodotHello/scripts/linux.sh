#!/bin/bash
# Run the exported Linux game's probes. From Windows, through WSL:
#
#   MSYS_NO_PATHCONV=1 wsl -d FedoraLinux-44 --exec bash /mnt/c/<checkout>/spikes/GodotHello/scripts/linux.sh <probe> [setting ...]
#
# Settings are run.sh's, and one more: icu=no hides the system's ICU from the game.
# The game is copied to ~/godothello first: a program on /mnt/c starts slowly.
set -euo pipefail
here=$(cd "$(dirname "$0")/.." && pwd)
game=~/godothello
cd ~
mkdir -p "$game"
cp -ru "$here/build/linux/." "$game/"
chmod +x "$game/GodotHello.x86_64"

icu=yes args=()
for a in "$@"; do case $a in icu=*) icu=${a#*=} ;; *) args+=("$a") ;; esac; done
export GAME=$game/GodotHello.x86_64 GODOT=unused

# run.sh writes its settings beside project.godot too; not into the Windows checkout from here.
mkdir -p "$game/project/scripts"
cp "$here/scripts/run.sh" "$game/project/scripts/"

if [ "$icu" = no ]; then
    # A mount namespace of its own, where every libicu*.so is an empty file. Nothing outside it changes.
    exec unshare -rm bash -c '
        for f in $(ls /usr/lib64/libicu*.so* /usr/lib/x86_64-linux-gnu/libicu*.so* 2>/dev/null); do mount --bind /dev/null "$f"; done
        exec bash "$@"' _ "$game/project/scripts/run.sh" "${args[@]}"
fi
exec bash "$game/project/scripts/run.sh" "${args[@]}"
