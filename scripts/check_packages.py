#!/usr/bin/env python3
"""Checks a folder of packed HultUI packages before anything is published.

    check_packages.py <folder> <version>

The framework packages are every project under src/ but the natives, which have workflows
and versions of their own (docs/PACKAGING.md), the projects inside the templates
(src/HultUI.Templates/content), and a project held back until it is ready, which
says <IsPackable>false</IsPackable> in its project file. A held-back project that packs anyway is a
problem. For each one this checks that exactly one
.nupkg of <version> is there, that it names its licence and carries a README and the icon,
and that its repository commit is the one being built. Two packages are checked for what only a full
release pack puts in them, because a pack without it still succeeds:

- HultUI.Platform.Accessibility.Android and HultUI.Platform.Android need the Android
  workload and -p:HultUIAndroid=true, or the first ships without its Android layer and the
  second does not build at all.
- HultUI.WebView.Cef carries hultui-cef-helper for both Linux RIDs only when both were built
  first (native/cef-helper/build.sh); without one, CefEngine reports itself unavailable.

Nothing but the standard library. Exits non-zero with every problem listed.
"""

import glob, os, re, subprocess, sys, zipfile
import xml.etree.ElementTree as ET

folder, version = sys.argv[1], sys.argv[2]
root = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))

projects = subprocess.run(["git", "ls-files", "src/*.csproj"], cwd=root, capture_output=True,
                          text=True, check=True).stdout.split()
def held_back(project):
    with open(os.path.join(root, project), encoding="utf-8-sig") as f:
        return re.search(r"<IsPackable>\s*false\s*</IsPackable>", f.read(), re.IGNORECASE) is not None

name = lambda p: os.path.splitext(os.path.basename(p))[0]
held = {name(p) for p in projects if held_back(p)}
expected = sorted(name(p) for p in projects if "Natives" not in p and "/content/" not in p and name(p) not in held)
commit = os.environ.get("GITHUB_SHA") or subprocess.run(
    ["git", "rev-parse", "HEAD"], cwd=root, capture_output=True, text=True, check=True).stdout.strip()

def local(tag):
    return tag.split("}", 1)[-1]

problems = []
found = {}
for path in glob.glob(os.path.join(folder, "*.nupkg")):
    with zipfile.ZipFile(path) as z:
        names = z.namelist()
        spec = ET.fromstring(z.read(next(n for n in names if n.endswith(".nuspec"))))
    meta = {local(e.tag): e for e in next(e for e in spec if local(e.tag) == "metadata")}
    pid, ver = meta["id"].text, meta["version"].text
    if pid in found:
        problems.append(f"{pid}: more than one package ({ver} and {found[pid][0]})")
    found[pid] = (ver, names, meta)

for pid in expected:
    if pid not in found:
        problems.append(f"{pid}: not packed")
        continue
    ver, names, meta = found[pid]
    if ver != version:
        problems.append(f"{pid}: version {ver}, expected {version}")
    if "license" not in meta:
        problems.append(f"{pid}: no licence")
    if "readme" not in meta or meta["readme"].text not in names:
        problems.append(f"{pid}: no README")
    if "icon" not in meta or meta["icon"].text not in names:
        problems.append(f"{pid}: no icon")
    repo = meta.get("repository")
    if repo is None or repo.get("commit") != commit:
        problems.append(f"{pid}: repository commit {None if repo is None else repo.get('commit')}, expected {commit}")
    for d in meta.get("dependencies", []):
        for dep in d:
            if dep.get("id").startswith("HultUI") and dep.get("version").strip("[]") != version:
                problems.append(f"{pid}: depends on {dep.get('id')} {dep.get('version')}, not {version}")

for pid in sorted(set(found) - set(expected)):
    problems.append(f"{pid}: held back with IsPackable false, but packed" if pid in held
                    else f"{pid}: not a framework package (a native one belongs to its own workflow)")

def lib_targets(pid):
    return {n.split("/")[1] for n in found.get(pid, (None, [], None))[1] if n.startswith("lib/")}

for pid in ("HultUI.Platform.Accessibility.Android", "HultUI.Platform.Android"):
    if pid in found and not any(t.startswith("net") and "-android" in t for t in lib_targets(pid)):
        problems.append(f"{pid}: no Android build in lib/ (packed without -p:HultUIAndroid=true?)")

if "HultUI.WebView.Cef" in found:
    for rid in ("linux-x64", "linux-arm64"):
        if f"runtimes/{rid}/native/hultui-cef-helper" not in found["HultUI.WebView.Cef"][1]:
            problems.append(f"HultUI.WebView.Cef: no hultui-cef-helper for {rid}")

if problems:
    print("\n".join(problems), file=sys.stderr)
    sys.exit(1)
print(f"{len(expected)} packages at {version}, all complete.")
