#!/usr/bin/env python3
"""Packs HultUI.Godot and uses it as a game would: from the package, in a folder that has nothing else of HultUI.

    try_package.py [--godot PATH] [--folder FOLDER] [--only pack|tests|sample|export ...] [--opengl]

pack    HultUI.Godot and every HultUI package it needs, as a release would, under a version no release has.
tests   The tests inside Godot (tests/HultUI.Godot.EngineTests) against that package, without a display. With --opengl also
        those of drawing on the graphics card, in Godot's Compatibility renderer. That needs a display, and on Linux a card
        in software and a screen in memory will do: xvfb-run -a.
sample  The sample game (samples/HultUI.Samples.Godot), built with the package and played (play_sample.gd).
export  What Godot takes from .NET when it exports the sample, for Windows and Linux: HultUI's libraries for that system,
        and none of Skia's 125 MB of debug symbols. It needs neither Godot nor its export templates.

HultUI.Godot is held back from releases (IsPackable in its project), so this is where its package is looked at. CI runs it
in its `godot` job. The Godot is --godot, or GODOT, or `godot` on the path: 4.8, the .NET edition (get_godot.py). FOLDER,
artifacts/godot unless given, is emptied first. NuGet's own cache is read and not written, so nothing of this stays behind.
"""
import argparse, os, re, shutil, subprocess, sys, time, zipfile
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
TESTS, SAMPLE = "tests/HultUI.Godot.EngineTests", "samples/HultUI.Samples.Godot"
MARK = ".hultui-try-package"
# What Godot says when something is wrong, though it goes on.
COMPLAINTS = re.compile(r"^(?:ERROR|WARNING|SCRIPT ERROR|USER ERROR): .*|.*(?:leaked|still in use at exit|was never freed).*", re.M)


def run(command, cwd=ROOT, env=None, limit=600):
    """What it printed; the script ends when it fails."""
    done = subprocess.run([str(c) for c in command], cwd=cwd, env=env, capture_output=True, text=True, encoding="utf-8",
                          errors="replace", timeout=limit)
    out = done.stdout + done.stderr
    if done.returncode:
        sys.exit(f"FAILED ({done.returncode}): {' '.join(map(str, command))}\n{out[-6000:]}")
    return out


def needed():
    """The projects HultUI.Godot is made of, itself last."""
    order = []

    def add(project):
        for reference in re.findall(r'<ProjectReference Include="([^"]+)"', project.read_text("utf-8-sig")):
            other = (project.parent / reference.replace("\\", "/")).resolve()
            # The generator travels inside HultUI's package.
            if other not in order and "SourceGenerators" not in other.name:
                add(other)
        order.append(project)

    add(ROOT / "src/HultUI.Godot/HultUI.Godot.csproj")
    return order


def pack(folder, version):
    for project in needed():
        run(["dotnet", "pack", project, "-c", "Release", "-o", folder / "packages", "--nologo", "-v", "q",
             f"-p:Version={version}", "-p:IsPackable=true"])
    with zipfile.ZipFile(folder / "packages" / f"HultUI.Godot.{version}.nupkg") as package:
        names = set(package.namelist())
        spec = package.read("HultUI.Godot.nuspec").decode("utf-8-sig")
    for name in ("lib/net11.0/HultUI.Godot.dll", "lib/net11.0/HultUI.Godot.xml", "buildTransitive/net11.0/HultUI.Godot.targets",
                 "README.md", "icon.png"):
        if name not in names:
            sys.exit(f"FAILED: the package has no {name}")
    # One file outside a framework's folder, and NuGet gives the package to a net10.0 game, with nothing in it for the game.
    if loose := [name for name in names if name.startswith(("build", "lib/")) and "/net11.0/" not in name]:
        sys.exit(f"FAILED: the package would restore for any framework: {loose}")
    if not re.search(r'<dependency id="HultUI" version="[^"]+" include="All"', spec):
        sys.exit("FAILED: the package keeps HultUI's generator and analyzers from the game")
    print(f"pack: {len(needed())} packages at {version}")


def lay_out(folder, version):
    """The sample and the tests, in the places they have in the repository, and nothing else of it."""
    files = subprocess.run(["git", "ls-files", "-z", "--cached", "--others", "--exclude-standard", TESTS, SAMPLE, "tests/Shared"],
                           cwd=ROOT, check=True, capture_output=True).stdout.decode("utf-8").split("\0")
    for name in filter(None, files):
        if (ROOT / name).is_file():
            (folder / name).parent.mkdir(parents=True, exist_ok=True)
            shutil.copyfile(ROOT / name, folder / name)
    # Both projects take the package when they are given its version, and HultUI's projects when not.
    (folder / "Directory.Build.props").write_text(
        f"<Project>\n  <PropertyGroup>\n    <HultUIVersion>{version}</HultUIVersion>\n  </PropertyGroup>\n</Project>\n", "utf-8")
    (folder / "Directory.Build.targets").write_text("<Project />\n", "utf-8")
    cache = run(["dotnet", "nuget", "locals", "global-packages", "--list", "--force-english-output"]).split("global-packages: ")[1].strip()
    read = f'<fallbackPackageFolders><add key="cache" value="{cache}" /></fallbackPackageFolders>' if Path(cache).is_dir() else ""
    (folder / "nuget.config").write_text(f"""<configuration>
  <config><add key="globalPackagesFolder" value="{folder / 'cache'}" /></config>
  {read}
  <packageSources>
    <clear />
    <add key="here" value="{folder / 'packages'}" />
    <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />
  </packageSources>
</configuration>
""", "utf-8")


def tests(folder, godot, opengl):
    command = [sys.executable, folder / TESTS / "run.py", "--godot", godot]
    print(run(command, cwd=folder).rstrip())
    if opengl:
        # On Windows OpenGL ES is ANGLE's, where HultUI draws in memory.
        drivers = ["opengl3"] + ["opengl3_es"] * (sys.platform != "win32")
        settings = [f"method=gl_compatibility,driver={d},rules=yes{t}" for d in drivers for t in ("", ",thread=separate")]
        for name in ("CardTests", "BesideTests"):
            print(run([*command, "--no-build", "--jobs", "2", "--filter", name, "--window", *settings], cwd=folder).rstrip())


def sample(folder, godot):
    run(["dotnet", "build", folder / SAMPLE, "-c", "Debug", "--nologo", "-v", "q"], cwd=folder)
    home = folder / "home"
    home.mkdir(exist_ok=True)
    out = run([godot, "--headless", "--path", folder / SAMPLE, "--script", ROOT / "scripts/godot/play_sample.gd"], cwd=folder,
              env=dict(os.environ, APPDATA=str(home), LOCALAPPDATA=str(home), XDG_DATA_HOME=str(home), XDG_CONFIG_HOME=str(home)),
              limit=100)
    if "SAMPLE OK" not in out or COMPLAINTS.search(out):
        sys.exit(f"FAILED: the sample game\n{out[-6000:]}")
    print(f"sample: {len(re.findall('^ok ', out, re.M))} checks passed")


def export(folder):
    for system, natives in (("win-x64", ["libSkiaSharp.dll", "libHarfBuzzSharp.dll"]), ("linux-x64", ["libSkiaSharp.so", "libHarfBuzzSharp.so"])):
        out = folder / "export" / system
        # As Godot's editor calls it (GodotTools, ExportPlugin).
        platform = {"win-x64": "windows", "linux-x64": "linuxbsd"}[system]
        run(["dotnet", "publish", folder / SAMPLE, "-c", "ExportRelease", "-r", system, "--self-contained", "true", "--nologo", "-v", "q",
             f"-p:GodotTargetPlatform={platform}", "-o", out], cwd=folder)
        files = {f.name: f.stat().st_size for f in out.rglob("*") if f.is_file()}
        missing = [n for n in ["HultUI.Godot.dll", *natives] if n not in files]
        symbols = [n for n in files if n.endswith(".pdb") and ("Skia" in n or "HarfBuzz" in n)]
        listed = (out / "HultUI.Samples.Godot.deps.json").read_text("utf-8")
        if missing or symbols or re.search(r"lib(Skia|HarfBuzz)Sharp\.pdb", listed):
            sys.exit(f"FAILED: exported for {system}: missing {missing}, debug symbols {symbols or 'named in the .deps.json'}")
        # What it would be without HultUI: .NET itself, Godot's own and the game's.
        hultui = sum(size for name, size in files.items()
                     if re.match(r"(lib)?(HultUI\.(?!Samples)|Skia|HarfBuzz|SDL3|Tmds|Vortice)", name) or name in ("HultUI.dll",))
        print(f"export: {system}: HultUI and its libraries are {hultui / 1e6:.1f} MB of {sum(files.values()) / 1e6:.0f}")


def main():
    p = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    p.add_argument("--godot", default=os.environ.get("GODOT") or shutil.which("godot"))
    p.add_argument("--folder", type=Path, default=ROOT / "artifacts/godot")
    p.add_argument("--only", nargs="+", choices=["pack", "tests", "sample", "export"], default=["pack", "tests", "sample", "export"])
    p.add_argument("--opengl", action="store_true")
    args = p.parse_args()
    sys.stdout.reconfigure(encoding="utf-8")
    if not args.godot and {"tests", "sample"} & set(args.only):
        p.error("no Godot: give --godot or set GODOT")
    folder = args.folder.resolve()
    if folder.exists() and any(folder.iterdir()) and not (folder / MARK).exists():
        p.error(f"{folder} holds something this script did not put there")
    shutil.rmtree(folder, ignore_errors=True)
    folder.mkdir(parents=True, exist_ok=True)
    (folder / MARK).touch()

    version = f"0.0.0-try.{int(time.time())}"
    pack(folder, version)
    lay_out(folder, version)
    if "tests" in args.only:
        tests(folder, args.godot, args.opengl)
    if "sample" in args.only:
        sample(folder, args.godot)
    if "export" in args.only:
        export(folder)
    print("OK")


if __name__ == "__main__":
    main()
