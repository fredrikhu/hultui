#!/bin/bash
# Run one probe of the spike in a real window, or without one.
#
#   GODOT=/path/to/Godot_console.exe scripts/run.sh <probe> [setting=value ...] [-- engine arguments]
#
# probe    selftest, picture, upload, pace, first (what appears for the first time) or icu.
# setting  driver=vulkan|d3d12|opengl3   method=forward_plus|mobile|gl_compatibility
#          size=1280x720  stretch=canvas_items|viewport|disabled  hdr=yes  route=image|device|tiles|gpu
#          ui=3840x2160  change=list|all (upload only)  resizes=600  out=/path/prefix (picture only)
#          fault=yes (with --gpu-validation)  clipboard=yes (selftest: overwrites the clipboard)  headless=yes
#
# The window opens without taking the focus. POSITION (default 100,100) says where on the desktop.
# GAME runs an exported game in place of the project.
set -euo pipefail
here=$(cd "$(dirname "$0")/.." && pwd)
probe=$1; shift

method=forward_plus driver="" size=1280x720 stretch=canvas_items hdr=no headless=no user=() engine=()
while [ $# -gt 0 ]; do
    case $1 in
        method=*) method=${1#*=} ;;
        driver=*) driver=${1#*=} ;;
        size=*) size=${1#*=} ;;
        stretch=*) stretch=${1#*=} ;;
        hdr=*) hdr=${1#*=} ;;
        headless=*) headless=${1#*=} ;;
        route=*|ui=*|out=*|clipboard=*|change=*|fault=*|resizes=*) user+=("--$1") ;;
        --) shift; engine+=("$@"); break ;;
        *) echo "unknown setting $1" >&2; exit 2 ;;
    esac
    shift
done

# Godot takes most project settings only from files: override.cfg beside project.godot wins over it. One run at a
# time, as they share that file.
args=(--rendering-method "$method" --resolution "$size" --position "${POSITION:-100,100}" --windowed)
[ -n "$driver" ] && args+=(--rendering-driver "$driver")
[ "$headless" = yes ] && args=(--headless --max-fps 60)
{
    echo "[display]"
    echo "window/stretch/mode=\"$stretch\""
    echo "window/size/no_focus=true"
    echo "[rendering]"
    echo "viewport/hdr_2d=$([ "$hdr" = yes ] && echo true || echo false)"
} > "$here/override.cfg"
trap 'rm -f "$here/override.cfg"' EXIT

if [ -n "${GAME:-}" ]; then
    cp "$here/override.cfg" "$(dirname "$GAME")/override.cfg"
    timeout "${LIMIT:-100}" "$GAME" "${args[@]}" "${engine[@]}" -- "--probe=$probe" "${user[@]}"
else
    timeout "${LIMIT:-100}" "$GODOT" --path "$here" "${args[@]}" "${engine[@]}" -- "--probe=$probe" "${user[@]}"
fi
