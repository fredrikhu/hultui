#!/usr/bin/env python3
"""Decides which test projects a CI run needs (.github/workflows/ci.yml, docs/CI.md).

    select_tests.py plan   [--event E] [--labels JSON] (--base REF | --files F...)
    select_tests.py slnf   <out.slnf> --set framework|apps|both --os windows|linux [--apps "A B"]
    select_tests.py filter <App> <shard>

plan    prints what a run does for a change, and writes the jobs' outputs to GITHUB_OUTPUT.
        At the desk it is the dry run:  python scripts/ci/select_tests.py plan --base origin/main
slnf    writes a solution filter with the test projects of one job.
filter  prints the `dotnet test --filter` for one part of an app's tests (ci-shards.json).

The rules:
  * An app is a folder in apps/ with tests in tests/<App>.Tests. Every other test project in
    HultUI.slnx is a framework test, and always runs.
  * A pull request runs an app's tests when it changes the app, its tests, a file those projects
    link from elsewhere (tests/Shared, apps/AppRuntime.props), or another app it references.
    A change in src/ alone runs none: main does, after the merge.
  * A shared build file, the label full-tests, or any event but a pull request runs everything.

Nothing but the standard library. Tests: python -m unittest discover -s scripts/ci
"""

import argparse, json, os, re, subprocess, sys
import xml.etree.ElementTree as ET
from pathlib import Path, PurePosixPath

ROOT = Path(__file__).resolve().parents[2]
SOLUTION = "HultUI.slnx"
LINUX_FILTER = "HultUI.CrossPlatform.slnf"
FULL_LABEL = "full-tests"
SHARDS_FILE = "ci-shards.json"

# A change to one of these can break any project, so it runs every test.
SHARED_BUILD_FILES = [
    r"(.*/)?Directory\.[^/]*\.(props|targets)",
    r"apps/[^/]*\.(props|targets)",
    r"(.*/)?(global\.json|nuget\.config|\.editorconfig|\.globalconfig)",
    r"[^/]*\.(slnx|slnf)",
    r"\.github/workflows/ci\.yml",
    r"\.github/actions/.*",
    r"scripts/ci/.*",
]

# What an app's tests read from the repository at run time, which no project file says.
# Lattice.Tests asks MSBuild about its own app's project; Tempo.Tests reads captured runs.
RUNTIME_INPUTS = {
    "Lattice": [],
    "Tempo": ["samples/HultUI.Samples.PerfSuite/captures/"],
}


class Repo:
    """The solution's test projects, and what each app's projects refer to."""

    def __init__(self, root=ROOT):
        self.root = Path(root)
        solution = ET.parse(self.root / SOLUTION).getroot()
        self.tests = [p.get("Path") for p in solution.iter("Project")
                      if p.get("Path").startswith("tests/") and self._runs_tests(p.get("Path"))]
        self.linux = json.loads((self.root / LINUX_FILTER).read_text("utf-8-sig"))["solution"]["projects"]
        self.linux = [p.replace("\\", "/") for p in self.linux]
        self.app_tests = {}
        for project in self.tests:
            name = PurePosixPath(project).stem
            app = name.removesuffix(".Tests")
            if app != name and (self.root / "apps" / app).is_dir():
                self.app_tests[app] = project
        self.apps = sorted(self.app_tests)
        self._links = {app: self._outside_links(app) for app in self.apps}

    def _runs_tests(self, project):
        """Not the programs some tests start, which are in tests/ too."""
        return "Microsoft.NET.Test.Sdk" in (self.root / project).read_text("utf-8-sig")

    def folders(self, app):
        return [f"apps/{app}/", f"tests/{app}.Tests/"]

    def _outside_links(self, app):
        """Paths outside the app's own folders that its project files name. A glob counts as
        the folder it starts in."""
        links = set()
        for folder in self.folders(app):
            for project in (self.root / folder).rglob("*.csproj"):
                if {"bin", "obj"} & set(project.relative_to(self.root).parts):
                    continue
                for element in ET.parse(project).getroot().iter():
                    if element.tag in ("PackageReference", "Using"):
                        continue
                    for value in (element.get("Include"), element.get("Project")):
                        for path in (value or "").split(";"):
                            path = path.strip().replace("\\", "/")
                            if not path.startswith(".."):
                                continue
                            path = path.split("*")[0]
                            full = os.path.normpath(project.parent / path)
                            link = os.path.relpath(full, self.root).replace(os.sep, "/")
                            if not any(link.startswith(own) for own in self.folders(app)):
                                links.add(link)
        return links

    def referenced_apps(self, app):
        """The other apps this one's projects refer to, directly or through another app."""
        found, todo = set(), [app]
        while todo:
            for link in self._links[todo.pop()]:
                for other in self.apps:
                    if other != app and other not in found and any(link.startswith(f) for f in self.folders(other)):
                        found.add(other)
                        todo.append(other)
        return found

    def _changes(self, app, path):
        """Whether a change to this path is a change to the app itself or its tests."""
        if any(path.startswith(f) for f in self.folders(app) + RUNTIME_INPUTS.get(app, [])):
            return True
        # Linked files, but not src/: a framework change does not run the app's tests.
        return any(path == link or path.startswith(link.rstrip("/") + "/")
                   for link in self._links[app] if not link.startswith("src/"))

    def affected(self, files):
        """App -> why its tests run, for the apps these changed files affect."""
        direct = {}
        for app in self.apps:
            hit = next((f for f in files if self._changes(app, f)), None)
            if hit:
                direct[app] = hit
        why = dict(direct)
        for app in self.apps:
            for other in sorted(self.referenced_apps(app) & direct.keys()):
                why.setdefault(app, f"refers to {other}")
        return why

    def projects(self, which, system, apps=()):
        """The test projects of a job: the framework's, the named apps', or both."""
        chosen = [p for p in self.tests if system == "windows" or p in self.linux]
        of_app = {self.app_tests[a] for a in apps}
        every_app = set(self.app_tests.values())
        return [p for p in chosen
                if (p in of_app and which in ("apps", "both"))
                or (p not in every_app and which in ("framework", "both"))]

    def shards(self, app):
        file = self.root / "tests" / f"{app}.Tests" / SHARDS_FILE
        return json.loads(file.read_text("utf-8"))["shards"] if file.exists() else None


def shared_build_file(files):
    return next((f for f in files for p in SHARED_BUILD_FILES if re.fullmatch(p, f, re.IGNORECASE)), None)


def plan(repo, event, labels, files):
    """What a run does. files is None for everything but a pull request."""
    if event != "pull_request":
        full = f"a {event} run tests everything"
    elif FULL_LABEL in labels:
        full = f"the pull request has the label {FULL_LABEL}"
    elif shared := shared_build_file(files):
        full = f"{shared} is a shared build file"
    else:
        full = None
    why = {app: "full run" for app in repo.apps} if full else repo.affected(files)
    sharded = [app for app in repo.apps if app in why and repo.shards(app)]
    if set(sharded) - {"Junction"}:
        raise SystemExit(f"{sharded}: ci.yml has a job for Junction's shards only")
    windows_apps = [a for a in repo.apps if a in why and a not in sharded]
    on_linux = [a for a in repo.apps if a in why and repo.app_tests[a] in repo.linux]
    return {
        "full": full,
        "why": why,
        # The jobs this run leaves out. The last job fails if any other one was skipped.
        "skips": ([] if windows_apps else ["windows-apps"]) + ([] if sharded else ["junction"]),
        "windows_apps": windows_apps,
        "junction_shards": list(range(1, len(repo.shards("Junction") or [0]) + 2)),
        "linux_apps": on_linux,
    }


def describe(repo, result, files):
    count = lambda which, system, apps=(): len(repo.projects(which, system, apps))
    apps, shards = result["windows_apps"], result["junction_shards"]
    rows = [
        ("windows", f"build {SOLUTION}, test {count('framework', 'windows')} framework projects"),
        ("windows-apps", "test " + ", ".join(apps) if apps else "skipped"),
        ("junction", "skipped" if "junction" in result["skips"] else f"test Junction in {len(shards)} parts"),
        ("test-linux", f"build {SOLUTION}, test {count('framework', 'linux')} framework projects"
                       + "".join(f", {a}" for a in result["linux_apps"])),
        ("meridian-keyring, android, docs, godot", "always"),
        ("test", "always: passes only if all of the above did"),
    ]
    lines = [f"Full run: {result['full']}." if result["full"]
             else f"Pull request with {len(files)} changed file(s): "
                  + ("no app affected." if not result["why"] else "apps affected: "
                     + "; ".join(f"{a} ({w})" for a, w in result["why"].items()) + ".")]
    lines += ["", "| Job | Does |", "|---|---|"] + [f"| `{job}` | {does} |" for job, does in rows]
    return "\n".join(lines)


def changed_files(base):
    """The files between base and HEAD, both names of a renamed one."""
    out = subprocess.run(["git", "diff", "--name-only", "--no-renames", "-z", base, "HEAD"],
                         cwd=ROOT, check=True, capture_output=True).stdout.decode("utf-8")
    return [f for f in out.split("\0") if f]


def merge_base(ref):
    return subprocess.run(["git", "merge-base", ref, "HEAD"], cwd=ROOT, check=True,
                          capture_output=True, text=True).stdout.strip()


def shard_filter(repo, app, shard):
    """The filter for one part. Parts 1..n name their classes, the last takes every class they do
    not name, so a test is in exactly one part however the lists age."""
    shards = repo.shards(app)
    name = lambda c: f"{app}.Tests.{c}."
    if not 1 <= shard <= len(shards) + 1:
        raise SystemExit(f"{app} has parts 1 to {len(shards) + 1}, not {shard}")
    if shard <= len(shards):
        return "|".join(f"FullyQualifiedName~{name(c)}" for c in shards[shard - 1])
    return "&".join(f"FullyQualifiedName!~{name(c)}" for part in shards for c in part)


def write_slnf(repo, out, projects):
    out = Path(out).resolve()
    if out.parent != repo.root:
        raise SystemExit(f"{out}: a solution filter's paths are relative to it, so write it in {repo.root}")
    if not projects:
        raise SystemExit("no test projects selected")
    out.write_text(json.dumps({"solution": {"path": SOLUTION, "projects": projects}}, indent=2) + "\n", "utf-8")
    print(f"{out.name}: {len(projects)} projects")
    print("\n".join("  " + p for p in projects))


def main(argv):
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    commands = parser.add_subparsers(dest="command", required=True)
    p = commands.add_parser("plan")
    p.add_argument("--event", default="pull_request")
    p.add_argument("--labels", default="[]", help="the pull request's label names, a JSON list")
    p.add_argument("--base", help="diff HEAD against its merge base with this")
    p.add_argument("--files", nargs="*", help="changed files, instead of a diff")
    p = commands.add_parser("slnf")
    p.add_argument("out")
    p.add_argument("--set", choices=["framework", "apps", "both"], required=True)
    p.add_argument("--os", choices=["windows", "linux"], required=True)
    p.add_argument("--apps", default="", help="app names, separated by spaces")
    p = commands.add_parser("filter")
    p.add_argument("app")
    p.add_argument("shard", type=int)
    args = parser.parse_args(argv)
    repo = Repo()

    if args.command == "filter":
        print(shard_filter(repo, args.app, args.shard))
    elif args.command == "slnf":
        write_slnf(repo, args.out, repo.projects(args.set, args.os, args.apps.split()))
    else:
        files = args.files
        if args.event == "pull_request" and files is None:
            if not args.base:
                parser.error("plan needs --base or --files for a pull request")
            files = changed_files(merge_base(args.base))
        result = plan(repo, args.event, json.loads(args.labels or "[]") or [], files)
        text = describe(repo, result, files)
        print(text)
        if summary := os.environ.get("GITHUB_STEP_SUMMARY"):
            with open(summary, "a", encoding="utf-8") as f:
                f.write(text + "\n")
        if output := os.environ.get("GITHUB_OUTPUT"):
            with open(output, "a", encoding="utf-8") as f:
                f.write(f"skips={json.dumps(result['skips'])}\n"
                        f"windows_apps={' '.join(result['windows_apps'])}\n"
                        f"junction_shards={json.dumps(result['junction_shards'])}\n"
                        f"linux_apps={' '.join(result['linux_apps'])}\n")


if __name__ == "__main__":
    main(sys.argv[1:])
