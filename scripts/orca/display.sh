#!/bin/bash
# In a run's own namespace (orca.sh hear): Orca's files over /usr, an empty home, a virtual display and a
# D-Bus session, and in it the accessibility bus, the app, Orca and the keys.
if [ "${1:-}" != in-session ]; then
    root=$ORCA_HOME/root/usr
    for dir in bin lib64 share "$(cd "$root" && echo lib/python3.*/site-packages)"; do
        mount -t overlay overlay -o "lowerdir=$root/$dir:/usr/$dir" "/usr/$dir" || exit 9
    done
    export OUT=$ORCA_HOME/out$N
    rm -rf "$OUT"; mkdir -p "$OUT/home" "$OUT/run"; chmod 700 "$OUT/run"
    export HOME=$OUT/home XDG_RUNTIME_DIR=$OUT/run PATH=/usr/bin:/usr/sbin LANG=en_US.UTF-8
    unset WAYLAND_DISPLAY DISPLAY PULSE_SERVER
    mount -t tmpfs tmpfs /tmp; mkdir -p /tmp/.X11-unix
    Xvfb ":$N" -screen 0 1400x1000x24 -nolisten tcp > "$OUT/xvfb.log" 2>&1 &
    sleep 1.5
    export DISPLAY=:$N GDK_BACKEND=x11 XDG_SESSION_TYPE=x11 GSETTINGS_BACKEND=memory GSETTINGS_SCHEMA_DIR=$ORCA_HOME/schemas
    exec dbus-run-session -- bash "$HERE/display.sh" in-session "$@" 2> "$OUT/session.err"
fi
shift
/usr/libexec/at-spi-bus-launcher --launch-immediately > "$OUT/bus.log" 2>&1 &
sleep 0.7
dbus-send --session --dest=org.a11y.Bus --print-reply /org/a11y/bus org.freedesktop.DBus.Properties.Set \
    string:org.a11y.Status string:ScreenReaderEnabled variant:boolean:true > /dev/null 2>&1
cd "$(dirname "$APP")"
SDL_VIDEODRIVER=x11 HULTUI_RENDERER=software "$APP" > "$OUT/app.log" 2>&1 &
sleep 3
python3 "$HERE/launch.py" "--debug-file=$OUT/orca.log" > "$OUT/orca.out" 2>&1 &
for _ in $(seq 40); do grep -q "Screen reader on" "$OUT/orca.log" 2> /dev/null && break; sleep 0.25; done
sleep 0.5
python3 "$HERE/drive.py" "$OUT/orca.log" "$@"
