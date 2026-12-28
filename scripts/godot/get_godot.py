#!/usr/bin/env python3
"""Puts the Godot that HultUI.Godot is tested with (docs/GODOT.md) into a folder, and prints where the program is.

    get_godot.py FOLDER

It is the .NET edition, from Godot's own release on GitHub, and nothing is unpacked that is not the file whose hash is
below. A folder that has it already is left as it is. VERSION is also the one the projects name (scripts/ci/test_ci.py
checks that), so a new Godot is one change to all of them, with the hashes of its release page.
"""
import hashlib, os, sys, urllib.request, zipfile
from pathlib import Path

VERSION = "4.8"
# The zip, its hash, and the program in it.
FILES = {
    "linux": ("mono_linux_x86_64", "f470bda737ca82c46049b8a94886f56242652b3d65e3dae40606a34a53d60324", "mono_linux.x86_64"),
    "win32": ("mono_win64", "b541d52f0da14d4e568d1bea2a60f3d3d35fd3598d9ccf18c831ba5b276dadf6", "mono_win64_console.exe"),
}


def main():
    folder = Path(sys.argv[1]).resolve()
    name, digest, program = FILES[sys.platform]
    stem = f"Godot_v{VERSION}-stable_"
    path = folder / f"{stem}{name}" / f"{stem}{program}"
    if not path.exists():
        folder.mkdir(parents=True, exist_ok=True)
        archive = folder / f"{stem}{name}.zip"
        url = f"https://github.com/godotengine/godot/releases/download/{VERSION}-stable/{archive.name}"
        print(f"Fetching {url}", file=sys.stderr)
        with urllib.request.urlopen(url, timeout=60) as answer, open(archive, "wb") as file:
            while piece := answer.read(1 << 20):
                file.write(piece)
        with open(archive, "rb") as file:
            found = hashlib.file_digest(file, "sha256").hexdigest()
        if found != digest:
            archive.unlink()
            sys.exit(f"{archive.name}: its SHA-256 is {found}, expected {digest}")
        with zipfile.ZipFile(archive) as z:
            z.extractall(folder)
        archive.unlink()
        # A zip opened this way loses the right to run.
        os.chmod(path, 0o755)
    print(path)


if __name__ == "__main__":
    main()
