"""Opens a published page in Edge without a window, on the graphics card, and prints what the page measured.

    python scripts/measure.py <publish>/wwwroot "?measure=1" [--times 3] [--shot picture.png]

Each time is a new browser with an empty cache. With --shot it takes a picture of the page instead.
"""
import argparse
import os
import shutil
import subprocess
import sys
import tempfile
import time

EDGE = r"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe"
HERE = os.path.dirname(os.path.abspath(__file__))

parser = argparse.ArgumentParser()
parser.add_argument("site")
parser.add_argument("query", nargs="?", default="?measure=1")
parser.add_argument("--times", type=int, default=1)
parser.add_argument("--shot")
parser.add_argument("--port", type=int, default=8392)
parser.add_argument("--seconds", type=int, default=50, help="how long to wait for a result")
parser.add_argument("--size", default="1280,800")
options = parser.parse_args()

log = tempfile.NamedTemporaryFile("w+", suffix=".log", delete=False, encoding="utf-8")
server = subprocess.Popen([sys.executable, os.path.join(HERE, "serve.py"), options.site, str(options.port)],
                          stdout=log, stderr=subprocess.STDOUT)


def results():
    with open(log.name, encoding="utf-8") as file:
        return [line.strip() for line in file if line.startswith("RESULT")]


try:
    time.sleep(0.7)
    for i in range(options.times):
        profile = tempfile.mkdtemp(prefix="wasmhello-")
        command = [EDGE, "--headless=new", "--no-first-run", "--disable-extensions", "--use-angle=d3d11",
                   "--ignore-gpu-blocklist", f"--user-data-dir={profile}", f"--window-size={options.size}",
                   "--enable-logging=stderr"]
        if options.shot:
            command += [f"--screenshot={os.path.abspath(options.shot)}", "--timeout=9000"]
            options.query += ("&" if options.query.startswith("?") else "?") + "shot=1"
        else:
            command += ["--remote-debugging-port=0"]   # Without it a headless browser ends once the page has loaded.
        command.append(f"http://localhost:{options.port}/{options.query}")
        before = len(results())
        browser = subprocess.Popen(command, stdout=subprocess.DEVNULL, stderr=subprocess.PIPE, text=True,
                                   encoding="utf-8", errors="replace")
        end = time.time() + options.seconds
        while time.time() < end and browser.poll() is None and len(results()) == before:
            time.sleep(0.2)
        if browser.poll() is None:
            browser.terminate()
        said = browser.communicate(timeout=20)[1]
        if len(results()) > before:
            print(results()[-1])
        elif options.shot:
            print("picture:", options.shot, os.path.isfile(options.shot))
        else:
            print("no result")
        # What the page wrote; a message of the runtime's can be several lines.
        ours = False
        for line in said.splitlines():
            if ":CONSOLE" in line:
                ours = "chrome-extension:" not in line and '\\"kind' not in line and '"kind' not in line
            elif line.startswith("["):
                ours = False
            if ours:
                print("  ", line[:600])
        time.sleep(0.5)
        shutil.rmtree(profile, ignore_errors=True)
finally:
    server.terminate()
    server.wait()
    log.close()
    os.unlink(log.name)
