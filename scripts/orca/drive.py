"""drive.py <orca.log> <step>...: gives the app's window the focus, presses the steps' keys, and prints what
Orca said after each. The steps are described in orca.sh. Without a window manager the focus is X's own to set,
and XTEST's keys go through the X server, as a keyboard's do, so Orca sees them too."""
import ctypes
import re
import sys
import time
from ctypes import POINTER, byref, c_char_p, c_int, c_uint, c_ulong, c_void_p

LOG = sys.argv[1]
X = ctypes.CDLL("libX11.so.6")
XTEST = ctypes.CDLL("libXtst.so.6")
X.XOpenDisplay.restype = c_void_p
X.XDefaultRootWindow.restype = c_ulong
X.XDefaultRootWindow.argtypes = [c_void_p]
X.XQueryTree.argtypes = [c_void_p, c_ulong, POINTER(c_ulong), POINTER(c_ulong), POINTER(POINTER(c_ulong)), POINTER(c_uint)]
X.XFetchName.argtypes = [c_void_p, c_ulong, POINTER(c_char_p)]
X.XSetInputFocus.argtypes = [c_void_p, c_ulong, c_int, c_ulong]
X.XRaiseWindow.argtypes = [c_void_p, c_ulong]
X.XStringToKeysym.restype = c_ulong
X.XKeysymToKeycode.argtypes = [c_void_p, c_ulong]
X.XSync.argtypes = [c_void_p, c_int]
XTEST.XTestFakeKeyEvent.argtypes = [c_void_p, c_uint, c_int, c_ulong]
display = X.XOpenDisplay(None)

MODIFIERS = {"Alt": "Alt_L", "Ctrl": "Control_L", "Shift": "Shift_L"}
# The keys' own names, which Orca says too.
ECHO = {"tab", "left alt", "left shift", "left control", "return", "space", "escape", "backspace", "delete",
        "down", "up", "left", "right", "home", "end", "page down", "page up"}


def windows():
    root, parent, children, count = c_ulong(), c_ulong(), POINTER(c_ulong)(), c_uint()
    X.XQueryTree(display, X.XDefaultRootWindow(display), byref(root), byref(parent), byref(children), byref(count))
    for i in range(count.value):
        name = c_char_p()
        X.XFetchName(display, children[i], byref(name))
        if name.value:
            yield name.value.decode(), children[i]


_read = 0


def said():
    """The phrases logged since the last call."""
    global _read
    with open(LOG, encoding="utf-8", errors="replace") as log:
        text = log.read()
    new, _read = text[_read:], len(text)
    phrases = re.findall(r"SPEECH OUTPUT: '(.*?)' ?(?:\{|$)", new, re.M | re.S)
    return [p.replace("\n", "\\n") for p in phrases if p.lower() not in ECHO]


def heard(least=0.35, most=2.5):
    """What is said from now until nothing new has come for a while."""
    time.sleep(least)
    phrases, end, quiet = said(), time.time() + most, time.time()
    while time.time() < end and time.time() - quiet < 0.35:
        time.sleep(0.05)
        if more := said():
            phrases += more
            quiet = time.time()
    return phrases


def press(chord):
    codes = [X.XKeysymToKeycode(display, X.XStringToKeysym(MODIFIERS.get(k, k).encode())) for k in chord.split("+")]
    if 0 in codes:
        sys.exit(f"no such key: {chord}")
    for code in codes:
        XTEST.XTestFakeKeyEvent(display, code, 1, 0)
    X.XSync(display, 0)
    time.sleep(0.04)
    for code in reversed(codes):
        XTEST.XTestFakeKeyEvent(display, code, 0, 0)
    X.XSync(display, 0)


app = next(((n, w) for n, w in windows() if n not in ("orca", "xdg-desktop-portal-gtk")), None)
if app is None:
    sys.exit("the app has no window: see app.log beside Orca's log")
X.XRaiseWindow(display, app[1])
X.XSetInputFocus(display, app[1], 1, 0)
X.XSync(display, 0)
print(f"{app[0]}: {heard()}")

for step in sys.argv[2:]:
    if step.startswith("type:"):
        for letter in step[5:]:
            press("space" if letter == " " else letter)
            time.sleep(0.12)
        print(f"{step}: {heard()}")
    elif times := re.fullmatch(r"x(\d+):(.+)", step):
        for _ in range(int(times[1])):
            press(times[2])
            print(f"{times[2]}: {heard()}")
    elif "~" in step:
        key, words = step.split("~", 1)
        for _ in range(45):
            press(key)
            phrases = heard()
            print(f"{key}: {phrases}")
            if any(words.lower() in p.lower() for p in phrases):
                break
        else:
            sys.exit(f"'{words}' was never said")
    else:
        press(step)
        print(f"{step}: {heard()}")
