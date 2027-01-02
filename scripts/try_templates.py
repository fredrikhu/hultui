#!/usr/bin/env python3
"""Makes projects from the packed `dotnet new` templates and uses them as a developer would.

    try_templates.py <folder> <version>

<folder> holds the packages nuget.yml packed, HultUI.Templates among them, and <version> is what they were packed as. In
a new folder, with nothing of the repository beside them, this makes an app and its tests, the app once more with --aot,
and builds them with warnings as errors against those packages. The tests run: they click in the app and audit it. The
names are ones that are no C# identifiers, because a template has to make a namespace of whatever it is given.

Nothing stays behind: the templates are installed in the new folder, and so are the packages. Nothing but the standard
library and the .NET SDK.
"""

import os, subprocess, sys, tempfile
from pathlib import Path


def run(command, folder):
    done = subprocess.run(command, cwd=folder, capture_output=True, text=True, encoding="utf-8", errors="replace", timeout=600)
    if done.returncode:
        sys.exit(f"FAILED ({done.returncode}): {' '.join(map(str, command))}\n{(done.stdout + done.stderr)[-6000:]}")
    return done.stdout


def main(packages, version):
    packages = Path(packages).resolve()
    templates = packages / f"HultUI.Templates.{version}.nupkg"
    cache = Path(os.environ.get("NUGET_PACKAGES", Path.home() / ".nuget" / "packages"))
    with tempfile.TemporaryDirectory(prefix="hultui-templates-") as scratch:
        scratch = Path(scratch)
        # HultUI from <folder> and nowhere else, so a package that is missing there is not taken from nuget.org unseen.
        (scratch / "nuget.config").write_text(f"""<configuration>
  <config><add key="globalPackagesFolder" value="{scratch / 'cache'}" /></config>
  <fallbackPackageFolders>{f'<add key="cache" value="{cache}" />' if cache.is_dir() else ''}</fallbackPackageFolders>
  <packageSources>
    <clear />
    <add key="here" value="{packages}" />
    <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />
  </packageSources>
  <packageSourceMapping>
    <packageSource key="here"><package pattern="HultUI" /><package pattern="HultUI.*" /></packageSource>
    <packageSource key="nuget.org"><package pattern="*" /></packageSource>
  </packageSourceMapping>
</configuration>
""", "utf-8")
        new = lambda *arguments: run(["dotnet", "new", *arguments, "--debug:custom-hive", str(scratch / "hive")], scratch)
        new("install", str(templates))
        new("hultui", "-n", "my-app.2", "--no-restore")
        new("hultui-test", "-n", "my-app.2.Tests", "--no-restore")
        new("hultui-test", "-n", "checks", "--app", "my-app.2", "--no-restore")
        new("hultui", "-n", "Native", "--aot", "--no-restore")
        # The app is built with them.
        for tests in ("my-app.2.Tests", "checks"):
            out = run(["dotnet", "test", tests, "-warnaserror", "--nologo"], scratch)
            if "Passed!" not in out:  # it succeeds when it finds no test, too
                sys.exit(f"FAILED: no test ran in {tests}\n{out[-6000:]}")
        run(["dotnet", "build", "Native", "-c", "Release", "-warnaserror", "--nologo"], scratch)
    print(f"The templates at {version} make an app, its tests pass, and so does the build for native AOT.")


if __name__ == "__main__":
    main(*sys.argv[1:])
