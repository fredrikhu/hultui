#!/usr/bin/env python3
"""Compares the public API of packed HultUI packages with the release before them.

    check_api.py <folder> <version>

<folder> holds the packages nuget.yml packed, <version> is what they were packed as. For every
package the same one of the release before is downloaded from nuget.org, and Microsoft's ApiCompat
(the tool is pinned in .config/dotnet-tools.json) lists what an app built on that release would no
longer find: a type or member gone, a changed signature, a renamed parameter. New API is never
reported.

A break that is meant is listed in src/api-breaks.txt, under the release it breaks with, and told
to people in CHANGELOG.md. One that is not listed fails, and so does a line there that is no break
any more. In a patch release (0.2.1 after 0.2.0) a break fails whether it is listed or not:
docs/STABILITY.md promises that there is none.

The release before is the highest version of HultUI on nuget.org below <version>, or the highest
of all for a build that is not a release (0.0.0-ci.N). A package it did not have is new, and
skipped. HultUI.Terminal.XTermNet is somebody else's API and not covered.

Nothing but the standard library and the tool. Exits non-zero with every problem listed.
"""

import glob, json, os, re, shutil, subprocess, sys, tempfile, time, urllib.error, urllib.request, zipfile
import xml.etree.ElementTree as ET
from concurrent.futures import ThreadPoolExecutor

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
BREAKS = os.path.join(ROOT, "src", "api-breaks.txt")
FEED = "https://api.nuget.org/v3-flatcontainer"
NOT_OURS = {"HultUI.Terminal.XTermNet"}


def precedence(version):
    """Sorts versions as NuGet does: 0.1.0-preview.9 < 0.1.0-preview.10 < 0.1.0."""
    core, _, pre = version.partition("+")[0].partition("-")
    parts = [(0, int(p), "") if p.isdigit() else (1, 0, p.lower()) for p in pre.split(".")] if pre else []
    return [int(p) for p in core.split(".")], not pre, parts


def release_before(version, published):
    below = published if version.startswith("0.0.0-") else [v for v in published if precedence(v) < precedence(version)]
    return max(below, key=precedence, default=None)


def is_patch(version, before):
    """Whether <version> may hold no break at all: 0.2.1 after 0.2.0, but not 0.3.0, nor one preview after another."""
    return "-" not in before and precedence(version)[0][:2] == precedence(before)[0][:2]


def read_breaks(text):
    """{release: {(package, rule, member)}} of src/api-breaks.txt."""
    breaks, release = {}, None
    for number, line in enumerate(text.splitlines(), 1):
        if not line.strip() or line.startswith("#"):
            continue
        if heading := re.fullmatch(r"\[(\S+)\]", line.strip()):
            release = breaks.setdefault(heading[1], set())
            continue
        parts = line.split(maxsplit=2)
        if release is None or len(parts) != 3:
            raise ValueError(f"src/api-breaks.txt:{number}: expected '[release]' or 'package rule member', got '{line.strip()}'")
        release.add((parts[0], parts[1], parts[2].strip()))
    return breaks


def problems(version, before, found, listed):
    """What is wrong with the breaks <found> since <before>, given the ones <listed> for it."""
    show = lambda entries: "".join(f"\n    {' '.join(e)}" for e in sorted(entries))
    out = []
    if found and is_patch(version, before):
        out.append(f"{version} is a patch release after {before}, and breaks it (docs/STABILITY.md). Undo the break, or release it as "
                   f"the next minor version:{show(found)}")
    elif found - listed:
        out.append(f"These break an app built on {before}. Keep the old member beside the new one if it can be kept. If not, list the "
                   f"break in src/api-breaks.txt under [{before}] and tell people what to do in CHANGELOG.md:{show(found - listed)}")
    if listed - found:
        out.append(f"src/api-breaks.txt lists these under [{before}], but they are no breaks. Take them out:{show(listed - found)}")
    return out


def download(url):
    for attempt in range(4):
        try:
            with urllib.request.urlopen(url, timeout=60) as response:
                return response.read()
        except urllib.error.HTTPError as error:
            if error.code == 404:
                return None
            if attempt == 3:
                raise
        except (urllib.error.URLError, TimeoutError):
            if attempt == 3:
                raise
        time.sleep(2 ** attempt)


def package_id(path):
    with zipfile.ZipFile(path) as z:
        spec = ET.fromstring(z.read(next(n for n in z.namelist() if n.endswith(".nuspec"))))
    return next(e.text for e in spec.iter() if e.tag.endswith("}id"))


def moniker(framework):
    """net11.0-windows7.0 as ApiCompat wants it named: .NETCoreApp,Version=v11.0+Windows,Version=7.0."""
    version, platform, platform_version = re.fullmatch(r"net(\d+\.\d+)(?:-([a-z]+)([\d.]*))?", framework).groups()
    return f".NETCoreApp,Version=v{version}" + (f"+{platform.capitalize()},Version={platform_version}" if platform else "")


def unpack_libraries(packages, folder):
    """Every package's assemblies in one folder per target framework, and where ApiCompat shall look references up: .NET's
    own assemblies, and HultUI's. Without them it cannot follow a base type or an interface into another assembly."""
    for path in packages:
        with zipfile.ZipFile(path) as z:
            for name in z.namelist():
                if re.fullmatch(r"lib/net\d[^/]+/[^/]+\.dll", name):
                    target = os.path.join(folder, name.split("/")[1])
                    os.makedirs(target, exist_ok=True)
                    with z.open(name) as source, open(os.path.join(target, os.path.basename(name)), "wb") as out:
                        shutil.copyfileobj(source, out)
    dotnet = os.path.dirname(os.path.realpath(shutil.which("dotnet")))
    references = []
    for framework in sorted(os.listdir(folder)):
        plain = framework.split("-")[0]
        folders = [os.path.join(folder, f) for f in dict.fromkeys((framework, plain)) if os.path.isdir(os.path.join(folder, f))]
        folders += sorted(glob.glob(os.path.join(dotnet, "packs", "Microsoft.NETCore.App.Ref", "*", "ref", plain)))[-1:]
        references.append(f"{moniker(framework)}|{','.join(folders)}")
    return references


def compare(pid, now, before, references_now, references_before, scratch):
    """The breaks ApiCompat finds in one package, as (package, rule, member)."""
    report = os.path.join(scratch, f"{pid}.xml")
    command = ["dotnet", "apicompat", "package", now, "--baseline-package", before,
               "--enable-rule-cannot-change-parameter-name",
               "--noWarn", "CP0003",  # the assembly version, lower in a build that is not a release
               "--generate-suppression-file", "--suppression-output-file", report]
    for reference in references_now:
        command += ["--package-assembly-references", reference]
    for reference in references_before:
        command += ["--baseline-package-assembly-references", reference]
    run = subprocess.run(command, cwd=ROOT, capture_output=True, text=True)
    if run.returncode:
        raise RuntimeError(f"{pid}: ApiCompat failed\n{run.stdout}{run.stderr}")
    if not os.path.exists(report):
        return set()
    return {(pid, s.findtext("DiagnosticId"), s.findtext("Target")) for s in ET.parse(report).getroot()}


def main(folder, version):
    packages = {package_id(p): p for p in glob.glob(os.path.join(folder, "*.nupkg"))}
    if "HultUI" not in packages:
        sys.exit(f"No HultUI package in {folder}")
    before = release_before(version, json.loads(download(f"{FEED}/hultui/index.json"))["versions"])
    if before is None:
        print("No release before this one: nothing to compare with.")
        return
    with open(BREAKS, encoding="utf-8") as f:
        listed = read_breaks(f.read()).get(before, set())

    with tempfile.TemporaryDirectory() as scratch:
        def fetch(pid):
            content = download(f"{FEED}/{pid.lower()}/{before}/{pid.lower()}.{before}.nupkg")
            if content is None:
                return None
            path = os.path.join(scratch, f"{pid}.{before}.nupkg")
            with open(path, "wb") as f:
                f.write(content)
            return path

        ids = sorted(set(packages) - NOT_OURS)
        with ThreadPoolExecutor(8) as pool:
            old = {pid: path for pid, path in zip(ids, pool.map(fetch, ids)) if path}
        now_references = unpack_libraries(packages.values(), os.path.join(scratch, "now"))
        old_references = unpack_libraries(old.values(), os.path.join(scratch, "before"))
        with ThreadPoolExecutor(os.cpu_count()) as pool:
            found = set().union(*pool.map(
                lambda pid: compare(pid, packages[pid], old[pid], now_references, old_references, scratch), old))

    if wrong := problems(version, before, found, listed):
        sys.exit("\n\n".join(wrong))
    new = [pid for pid in ids if pid not in old]
    print(f"{len(old)} packages compared with {before}: {len(found) or 'no'} breaks, all listed." +
          (f" New, not compared: {', '.join(new)}." if new else ""))


if __name__ == "__main__":
    main(*sys.argv[1:])
