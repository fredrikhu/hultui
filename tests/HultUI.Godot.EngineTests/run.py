#!/usr/bin/env python3
"""Builds and runs the tests of HultUI.Godot inside Godot: one Godot for each class of tests, all at the same time.

    python run.py [--godot PATH] [--filter NAME] [--window [SETTINGS ...]]

Without --window Godot runs with no display: most of the tests, and all a computer without a graphics card can run. With
it a window opens, and the tests that look at pixels run too. On Windows that is on a desktop of its own which nobody sees
(alone.py), and so are the tests that use the clipboard, the pointer and the system's dialogs; --here opens it on this
one, where it never takes the focus, without those tests. Each SETTINGS is a run of its own, of settings with commas
between; "" is Godot's own way:

    driver=vulkan|d3d12|opengl3|opengl3_es|opengl3_angle  method=forward_plus|mobile|gl_compatibility (for opengl3)
    size=1000x700  stretch=canvas_items|viewport|disabled  hdr=yes
    gpu=no         HultUI draws in memory, also where it could on the graphics card
    thread=separate|safe|unsafe  the thread Godot draws on
    card=1         the graphics card, by Godot's number: with driver=d3d12 the last is Windows' own, in software
    shared=yes     driver=vulkan on a card with a single queue, where HultUI would draw in memory: a card in software
    rules=yes      under what checks the use of the graphics API, and a test fails that breaks a rule. driver=d3d12: Windows'
                   debug layer ("Graphics Tools"). driver=vulkan: Khronos' validation layer, of the Vulkan SDK.
                   driver=opengl3: the driver itself, NVIDIA's and Mesa's

    python run.py --filter Picture --window "" driver=d3d12 method=gl_compatibility,driver=opengl3 hdr=yes

The Godot is --godot, or GODOT, or `godot` on the path: 4.8, the .NET edition.
"""
import argparse, os, re, shutil, subprocess, sys, tempfile
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path

HERE = Path(__file__).resolve().parent
# What Godot says as it quits about what was never freed.
LEAKS = re.compile(r"leaked|still in use at exit|was never freed|ObjectDB instances", re.I)
# What Godot complains of, but for the exceptions a test throws to see what they do, and for the refresh that a screen in
# memory does not have (Xvfb), which is told not to be waited for.
COMPLAINTS = re.compile(r"^(?:ERROR|WARNING|SCRIPT ERROR|USER ERROR): (?!.*the test's own|Could not set V-Sync mode).*", re.M)

# What Vulkan's loader tells of its own work, and the one rule Godot 4.8 breaks itself, also where HultUI draws in memory:
# in two frames it copies to the same buffer, with nothing between.
CHATTER = re.compile(r"^Vulkan Debug Report: .*\n.*\n?", re.M)
GODOTS_OWN = re.compile(r"^ERROR: Vulkan Debug Report: .*\n.*WRITE_AFTER_WRITE hazard detected\. vkCmdCopyBuffer .* writes to VkBuffer "
                        r".*\n(?:.*\n)?? +at: .*\n?", re.M)


def run(args, name, settings, place):
    s = dict(x.split("=", 1) for x in settings.split(",") if x)
    engine = ["--headless"]
    if args.window is not None:
        engine = ["--rendering-method", s.get("method", "forward_plus"), "--resolution", s.get("size", "1000x700"),
                  "--position", f"{60 + place * 40},{60 + place * 40}", "--windowed"]
        # A desktop nobody sees has no refresh to wait for, and a frame that waits for one stops the game.
        engine += ["--disable-vsync", "--max-fps", "120"]
        if "driver" in s:
            engine += ["--rendering-driver", s["driver"]]
        if "thread" in s:
            engine += ["--render-thread", s["thread"]]
        if "card" in s:
            engine += ["--gpu-index", s["card"]]
        if s.get("rules") == "yes":
            engine += ["--gpu-validation"]
        # Godot tells readers nothing while it finds none, and UI Automation asking is none to it.
        if name.startswith("Reader"):
            engine += ["--accessibility", "always"]
    user = [f"--filter={name}", f"--limit={args.limit}"] + [f"--{k}={s[k]}" for k in ("hdr", "stretch", "gpu", "rules", "shared") if k in s]
    user += ["--verbose=yes"] * args.verbose + ["--alone=yes"] * (args.window is not None and not args.here)
    # Its own settings folder: the editor settings and the saves of whoever works here are not ours.
    with tempfile.TemporaryDirectory(prefix="hultui-godot-", ignore_cleanup_errors=True) as home:
        env = dict(os.environ, APPDATA=home, LOCALAPPDATA=home, XDG_DATA_HOME=home, XDG_CONFIG_HOME=home)
        if s.get("rules") == "yes":
            # Also what the card may do at once; and not only the first ten of a kind.
            env["VK_KHRONOS_VALIDATION_VALIDATE_SYNC"] = "true"
            env["VK_KHRONOS_VALIDATION_ENABLE_MESSAGE_LIMIT"] = "false"
        # No test has a sound, and Godot complains where there is nothing to play one.
        command = [args.godot, "--path", str(HERE), "--audio-driver", "Dummy", *engine, "--", *user]
        if args.window is not None and not args.here:
            import alone
            code, out = alone.run(command, env, args.limit + 30)
        else:
            try:
                ran = subprocess.run(command, env=env, capture_output=True, text=True, encoding="utf-8", errors="replace",
                                     timeout=args.limit + 30)
            except subprocess.TimeoutExpired as e:
                return name, settings, 3, f"{e.stdout or ''}\nTIMEOUT: Godot did not quit"
            code, out = ran.returncode, ran.stdout + ran.stderr
    out = out.replace("\r\n", "\n").strip()
    if s.get("rules") == "yes":
        out = GODOTS_OWN.sub("", CHATTER.sub("", out))
    if code == 0 and "TESTS OK" not in out:
        out, code = out + "\nFAILED: the game ended before its tests did", 1
    if s.get("thread") == "separate":
        return name, settings, code, out    # Godot complains of itself there, and leaks, with an empty project too
    if code == 0 and LEAKS.search(out):
        out, code = out + "\nFAILED: Godot found something that was never freed", 1
    if code == 0 and (complaint := COMPLAINTS.search(out)):
        out, code = out + f"\nFAILED: Godot complained: {complaint[0]}", 1
    return name, settings, code, out


def main():
    p = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    p.add_argument("--godot", default=os.environ.get("GODOT") or shutil.which("godot"))
    p.add_argument("--filter", default="", help="part of a test's name")
    p.add_argument("--window", nargs="*", metavar="SETTINGS")
    p.add_argument("--here", action="store_true", default=sys.platform != "win32", help="the window on this desktop")
    p.add_argument("--jobs", type=int, default=4, help="Godots at a time")
    p.add_argument("--no-build", action="store_true")
    p.add_argument("--verbose", action="store_true")
    p.add_argument("--limit", type=int, default=100, help="seconds for each")
    args = p.parse_args()
    sys.stdout.reconfigure(encoding="utf-8")
    if not args.godot:
        p.error("no Godot: give --godot or set GODOT")

    if not args.no_build:
        built = subprocess.run(["dotnet", "build", str(HERE / "HultUI.Godot.EngineTests.csproj"), "-c", "Debug", "-v", "q",
                                "--nologo"], capture_output=True, text=True, encoding="utf-8", errors="replace")
        if built.returncode:
            print("\n".join(sorted({l for l in built.stdout.splitlines() if "error" in l})))
            return 2

    classes = {}
    for f in sorted(HERE.glob("*Tests.cs")):
        text = f.read_text("utf-8")
        tests = [f"{f.stem}.{t}" for t in re.findall(r"\[EngineTest[^\]]*\]\s*public async Task (\w+)", text)]
        # A run for each class, of its own tests: those with a reader need Godot started in another way.
        if asked := [t for t in tests if args.filter.lower() in t.lower()]:
            classes[f.stem] = f"{f.stem}." if len(asked) == len(tests) else ",".join(asked)
    if not classes:
        p.error(f"no test is called {args.filter}")
    # A measurement, for when it is asked for.
    if "speed" not in args.filter.lower():
        classes = {c: f for c, f in classes.items() if not c.endswith("SpeedTests")}
    # Without a window, not those of which every test needs one.
    if args.window is None:
        classes = {c: f for c, f in classes.items()
                   if any("Window = true" not in a for a in re.findall(r"\[EngineTest([^\]]*)\]", (HERE / f"{c}.cs").read_text("utf-8")))}
        if not classes:
            p.error("every one of those tests needs --window")
    work = [(name, s) for s in (args.window or [""]) for name in classes.values()]
    if len(work) > len(set(work)):
        work = sorted(set(work))
    with ThreadPoolExecutor(args.jobs) as pool:
        done = list(pool.map(lambda w: run(args, *w[1], w[0]), enumerate(work)))
    for name, settings, code, out in done:
        lines = out.splitlines()
        if not args.verbose:
            keep = (".NET ", "TESTS ") if code == 0 else ("",)
            lines = [l for l in lines if l.strip() and l.startswith(keep) and not l.startswith(("Godot Engine v", "ok "))]
        print(f"== {name or 'all'} {settings}".rstrip(), *lines, sep="\n   ")
    bad = sum(code != 0 for _, _, code, _ in done)
    if all("TESTS OK: 0 passed" in out for *_, out in done):
        print("FAILED: every test was skipped")
        return 1
    print(f"{'OK' if not bad else 'FAILED'}: {len(done) - bad} of {len(done)} runs passed")
    return 1 if bad else 0


if __name__ == "__main__":
    sys.exit(main())
