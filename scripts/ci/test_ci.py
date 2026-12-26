"""Tests of the CI scripts and of ci.yml's shape. Run: python -m unittest discover -s scripts/ci"""

import json, re, sys, tempfile, unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).parent))
import main_runs, results, select_tests
from select_tests import ROOT, Repo, plan, shard_filter

ALL = ["Aperture", "Junction", "Lattice", "Meridian", "Reel", "Tempo", "VesperCommander"]
LINUX = ["Lattice", "Tempo", "VesperCommander"]
REPO = Repo()


def of(*files, event="pull_request", labels=()):
    return plan(REPO, event, labels, list(files))


class Plans(unittest.TestCase):
    """The dry runs: which jobs a change gets."""

    def assertRuns(self, result, apps, linux):
        self.assertEqual(sorted(result["why"]), apps)
        self.assertEqual(result["windows_apps"], [a for a in apps if a != "Junction"])
        self.assertEqual(result["linux_apps"], linux)
        self.assertEqual("junction" in result["skips"], "Junction" not in apps)
        self.assertEqual("windows-apps" in result["skips"], not result["windows_apps"])

    def test_the_apps_are_the_seven(self):
        self.assertEqual(REPO.apps, ALL)

    def test_framework_only(self):
        self.assertRuns(of("src/HultUI.Core/Elements/Element.cs", "tests/HultUI.Core.Tests/ElementTests.cs",
                           "samples/HultUI.Samples.Grid/Program.cs"), [], [])

    def test_docs_only(self):
        self.assertRuns(of("docs/CI.md", "README.md", "CHANGELOG.md"), [], [])

    def test_one_app(self):
        for app in ALL:
            linux = [app] if app in LINUX else []
            self.assertRuns(of(f"apps/{app}/Some/File.cs"), [app], linux)
            self.assertRuns(of(f"tests/{app}.Tests/SomeTests.cs"), [app], linux)

    def test_framework_and_an_app(self):
        self.assertRuns(of("src/HultUI.Core/Elements/Element.cs", "apps/Junction/JunctionApp.cs"), ["Junction"], [])

    def test_shared_build_files_run_everything(self):
        for file in ("Directory.Build.props", "Directory.Build.targets", "src/Directory.Build.props",
                     "Directory.Packages.props", "apps/AppRuntime.props", "global.json", "HultUI.slnx",
                     "HultUI.CrossPlatform.slnf", ".github/workflows/ci.yml", "scripts/ci/results.py",
                     ".github/actions/test-results/action.yml"):
            self.assertRuns(of("docs/CI.md", file), ALL, LINUX)

    def test_the_label_runs_everything(self):
        self.assertRuns(of("docs/CI.md", labels=["bug", "full-tests"]), ALL, LINUX)
        self.assertRuns(of("docs/CI.md", labels=["bug"]), [], [])

    def test_main_and_a_run_by_hand_run_everything(self):
        for event in ("push", "workflow_dispatch"):
            self.assertRuns(plan(REPO, event, [], None), ALL, LINUX)

    def test_a_linked_file_runs_the_apps_that_link_it(self):
        self.assertRuns(of("tests/Shared/Allocations.cs"), ["Junction", "Meridian"], [])
        self.assertRuns(of("tests/Shared/AppRuntimeSettingsTests.cs"), ALL, LINUX)
        self.assertRuns(of("tests/Shared/MarkedScene.cs"), [], [])

    def test_what_tests_read_from_the_repository(self):
        self.assertRuns(of("samples/HultUI.Samples.PerfSuite/captures/run.json"), ["Tempo"], ["Tempo"])

    def test_an_app_whose_tests_look_for_the_repository_says_what_they_read(self):
        reads = {a for a in ALL for f in (ROOT / "tests" / f"{a}.Tests").rglob("*.cs")
                 if "obj" not in f.parts and "HultUI.slnx" in f.read_text("utf-8-sig")}
        self.assertEqual(reads, set(select_tests.RUNTIME_INPUTS),
                         "add the files they read to RUNTIME_INPUTS in select_tests.py")

    def test_references_between_apps_are_followed(self):
        with tempfile.TemporaryDirectory() as folder:
            root = Path(folder)
            def write(path, text):
                (root / path).parent.mkdir(parents=True, exist_ok=True)
                (root / path).write_text(text, "utf-8")
            reference = lambda path: f'<Project><ItemGroup><ProjectReference Include="{path}" /></ItemGroup></Project>'
            tests = lambda app: ('<Project><ItemGroup><PackageReference Include="Microsoft.NET.Test.Sdk" />'
                                 f'<ProjectReference Include="..\\..\\apps\\{app}\\{app}.csproj" /></ItemGroup></Project>')
            write("apps/A/A.csproj", reference(r"..\..\src\Core\Core.csproj"))
            write("apps/B/B.csproj", reference(r"..\A\A.csproj"))
            write("apps/C/C.csproj", reference(r"..\B\B.csproj"))
            for app in "ABC":
                write(f"tests/{app}.Tests/{app}.Tests.csproj", tests(app))
            write("HultUI.slnx", "<Solution>" + "".join(
                f'<Project Path="tests/{a}.Tests/{a}.Tests.csproj" />' for a in "ABC") + "</Solution>")
            write("HultUI.CrossPlatform.slnf", '{"solution": {"projects": []}}')
            repo = Repo(root)
            self.assertEqual(sorted(repo.affected(["apps/A/X.cs"])), ["A", "B", "C"])
            self.assertEqual(sorted(repo.affected(["apps/B/X.cs"])), ["B", "C"])
            self.assertEqual(sorted(repo.affected(["apps/C/X.cs"])), ["C"])
            self.assertEqual(sorted(repo.affected(["src/Core/X.cs"])), [])


class Projects(unittest.TestCase):
    def test_every_test_project_is_in_exactly_one_windows_job(self):
        framework = REPO.projects("framework", "windows")
        apps = REPO.projects("apps", "windows", [a for a in ALL if a != "Junction"])
        junction = [REPO.app_tests["Junction"]]
        self.assertEqual(sorted(framework + apps + junction), sorted(REPO.tests))

    def test_a_full_linux_run_tests_the_whole_filter(self):
        self.assertEqual(sorted(REPO.projects("both", "linux", LINUX)), sorted(REPO.linux))


class Shards(unittest.TestCase):
    def setUp(self):
        self.shards = REPO.shards("Junction")
        sources = [f.read_text("utf-8-sig") for f in (ROOT / "tests/Junction.Tests").rglob("*.cs") if "obj" not in f.parts]
        self.classes = set()
        for text in sources:
            namespace = re.search(r"^namespace ([\w.]+)", text, re.M)
            if namespace:
                self.classes |= {f"{namespace[1]}.{c}" for c in re.findall(r"class (\w+)", text)}

    def test_each_class_is_named_once_and_exists(self):
        named = [f"Junction.Tests.{c}" for part in self.shards for c in part]
        self.assertEqual(len(named), len(set(named)))
        self.assertEqual(set(named) - self.classes, set(), "renamed or removed: take it out of ci-shards.json")

    def test_every_test_is_in_exactly_one_part(self):
        parts = [shard_filter(REPO, "Junction", n) for n in range(1, len(self.shards) + 2)]
        def runs(part, name):   # as vstest reads the filter: ~ is contains, without case
            if "!~" in part:
                return all(t.split("!~")[1].lower() not in name.lower() for t in part.split("&"))
            return any(t.split("~")[1].lower() in name.lower() for t in part.split("|"))
        for c in self.classes | {"Junction.Tests.ANewClassTests", "Junction.Tests.New.ChromePartTests"}:
            self.assertEqual(sum(runs(part, f"{c}.SomeTest") for part in parts), 1, c)


class LastJob(unittest.TestCase):
    def needs(self, skips="[]", **changed):
        needs = {job: {"result": "success", "outputs": {}} for job in
                 ("plan", "windows", "windows-apps", "junction", "test-linux", "android")}
        needs["plan"]["outputs"] = {"skips": skips}
        for job, result in changed.items():
            needs[job.replace("_", "-")]["result"] = result
        return results.check_needs(needs)

    def test_passes_when_all_passed(self):
        self.assertEqual(self.needs(), [])

    def test_a_skip_needs_the_plans_word(self):
        self.assertEqual(self.needs('["junction"]', junction="skipped"), [])
        self.assertEqual(self.needs(junction="skipped"), ["junction: skipped"])
        self.assertEqual(self.needs('["junction"]', windows_apps="skipped"), ["windows-apps: skipped"])

    def test_failed_and_cancelled_fail_it(self):
        for result in ("failure", "cancelled"):
            self.assertEqual(self.needs('["junction"]', junction=result), [f"junction: {result}"])
            self.assertEqual(self.needs(windows=result), [f"windows: {result}"])

    def test_a_failed_plan_fails_it(self):
        self.assertIn("plan: failure", self.needs("", plan="failure", junction="skipped"))


class Workflow(unittest.TestCase):
    """ci.yml, read as text: the runner's Python may have no YAML parser."""

    def setUp(self):
        text = (ROOT / ".github/workflows/ci.yml").read_text("utf-8")
        parts = re.split(r"^  ([\w-]+):\n", text.split("\njobs:\n")[1], flags=re.M)
        self.jobs = dict(zip(parts[1::2], parts[2::2]))
        self.names = {re.search(r"^    name: (.+)$", body, re.M)[1] if re.search(r"^    name: ", body, re.M) else job
                      for job, body in self.jobs.items()}

    def test_the_last_job_needs_every_other_but_the_optional_one(self):
        needs = re.search(r"^    needs: \[(.+)\]$", self.jobs["test"], re.M)[1].split(", ")
        self.assertEqual(set(self.jobs) - set(needs), {"test", "report-red-main", "meridian-keyring-macos"})
        self.assertRegex(self.jobs["test"], r"(?m)^    if: always\(\)$")

    def test_the_checks_mains_ruleset_requires_are_there(self):
        self.assertLessEqual({"test", "test-linux", "android", "docs", "meridian-keyring (ubuntu-24.04)"}, self.names)

    def test_every_release_workflow_has_the_gate(self):
        for file in (ROOT / ".github/workflows").glob("*.yml"):
            text = file.read_text("utf-8")
            if re.search(r"^    tags:", text, re.M):
                self.assertIn("uses: ./.github/workflows/release-gate.yml", text, file.name)
                self.assertIn("release_without_green_main:", text, file.name)

    def test_every_installer_tests_its_app_before_it_builds(self):
        for app in REPO.apps:
            file = next(f for f in (ROOT / ".github/workflows").glob("*-installer.yml")
                        if f"tests/{app}.Tests" in f.read_text("utf-8"))
            jobs = file.read_text("utf-8").split("\njobs:\n")[1]
            tests = set(re.findall(r"^  (test[\w-]*):$", jobs, re.M))
            needs = re.search(r"^  installer:\n    needs: \[(.+)\]$", jobs, re.M)[1].split(", ")
            self.assertEqual(set(needs), tests | {"green-main"}, file.name)

    def test_every_godot_project_names_the_godot_that_ci_gets(self):
        # The package's GodotSharp is the oldest Godot a game can use, and a game's own must not be older.
        version = re.search(r'^VERSION = "(.+)"$', (ROOT / "scripts/godot/get_godot.py").read_text("utf-8"), re.M)[1]
        full = version if version.count(".") == 2 else version + ".0"
        package = (ROOT / "src/HultUI.Godot/HultUI.Godot.csproj").read_text("utf-8")
        self.assertEqual(re.findall(r'Include="Godot[\w.]*" Version="([^"]+)"', package), [full, full])
        for folder in ("tests/HultUI.Godot.EngineTests", "samples/HultUI.Samples.Godot"):
            project = next((ROOT / folder).glob("*.csproj")).read_text("utf-8")
            self.assertIn(f'<Project Sdk="Godot.NET.Sdk/{full}">', project, folder)
            minor = ".".join(version.split(".")[:2])
            self.assertIn(f'config/features=PackedStringArray("{minor}"', (ROOT / folder / "project.godot").read_text("utf-8"), folder)

    def test_junctions_installer_runs_every_part(self):
        text = (ROOT / ".github/workflows/junction-installer.yml").read_text("utf-8")
        parts = json.loads(re.search(r"^        shard: (\[.+\])$", text, re.M)[1])
        self.assertEqual(parts, list(range(1, len(REPO.shards("Junction")) + 2)))


class Trx(unittest.TestCase):
    TRX = """<TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010"><Results>
      <UnitTestResult testName="A.Passes" outcome="Passed" />
      <UnitTestResult testName="A.Skips" outcome="NotExecuted" />
      <UnitTestResult testName="A.Fails(x: 1)" outcome="Failed"><Output><ErrorInfo>
        <Message>Assert.Equal() Failure\nExpected: 1\nActual: 2\nmore</Message></ErrorInfo></Output></UnitTestResult>
      </Results><ResultSummary outcome="Failed" /></TestRun>"""
    DIED = """<TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010"><Results>
      <UnitTestResult testName="A.Passes" outcome="Passed" /></Results><ResultSummary outcome="Failed"><RunInfos>
      <RunInfo outcome="Error"><Text>Test host process crashed</Text></RunInfo></RunInfos></ResultSummary></TestRun>"""

    def collected(self, trx, status="success"):
        with tempfile.TemporaryDirectory() as folder:
            if trx:
                (Path(folder) / "tests/A.Tests/TestResults").mkdir(parents=True)
                (Path(folder) / "tests/A.Tests/TestResults/1.trx").write_text(trx, "utf-8")
            return results.collect("windows", status, ["tests/A.Tests"], Path(folder))

    def test_counts_and_failures(self):
        summary, missing = self.collected(self.TRX, "failure")
        self.assertEqual(summary["suites"], [{"project": "A.Tests", "passed": 1, "failed": 1, "skipped": 1, "total": 3}])
        self.assertEqual(summary["failures"], [{"project": "A.Tests", "test": "A.Fails(x: 1)",
                                                "message": "Assert.Equal() Failure Expected: 1 Actual: 2"}])
        self.assertEqual(missing, [])

    def test_a_dead_test_process_is_a_failure(self):
        summary, _ = self.collected(self.DIED, "failure")
        self.assertEqual(summary["failures"][0]["message"], "Test host process crashed")

    def test_a_suite_without_results_is_an_error_only_when_the_job_passed(self):
        self.assertEqual(self.collected(None)[1], ["A.Tests"])
        self.assertEqual(self.collected(None, "failure")[1], [])


class RedMain(unittest.TestCase):
    JOBS = [{"name": "windows", "conclusion": "failure", "html_url": "https://x/1",
             "steps": [{"name": "Build solution", "conclusion": "success"},
                       {"name": "Run the framework's tests", "conclusion": "failure"}]},
            {"name": "test", "conclusion": "failure", "html_url": "https://x/2"},
            {"name": "meridian-keyring (macos-15)", "conclusion": "cancelled", "html_url": "https://x/3"},
            {"name": "report-red-main", "conclusion": None, "html_url": "https://x/4"}]

    def test_the_issue_says_what_failed_and_what_was_merged(self):
        summaries = [{"job": "windows", "suites": [], "failures": [
            {"project": "A.Tests", "test": "A.Fails", "message": "Expected `1`"}]}]
        green = {"head_sha": "a" * 40, "html_url": "https://x/green"}
        body = main_runs.issue_body("o/r", "b" * 40, "https://x/run", summaries, self.JOBS, green,
                                    [("1234567", "Fix it for @someone (#7)")])
        self.assertTrue(body.startswith(main_runs.MARKER))
        for part in ("b" * 40, "`A.Fails` (A.Tests, job windows)", "Expected '1'", "[windows](https://x/1): failure at",
                     "Last green: " + "a" * 40, "- 1234567 Fix it for", "(#7)"):
            self.assertIn(part, body)
        self.assertNotIn("macos", body)
        self.assertNotIn("@someone", body)

    def test_green_ignores_the_macos_job_alone(self):
        passed = [{"name": n, "conclusion": "success"} for n in ("test", "windows", "docs")]
        macos = {"name": "meridian-keyring (macos-15)", "conclusion": "cancelled"}
        self.assertTrue(main_runs.is_green(passed + [macos]))
        self.assertFalse(main_runs.is_green(passed + [{"name": "test-linux", "conclusion": "failure"}]))
        self.assertFalse(main_runs.is_green(passed + [{"name": "test-linux", "conclusion": None}]))
        self.assertFalse(main_runs.is_green([{"name": "docs", "conclusion": "success"}]))

    def test_the_gates_verdicts(self):
        green, red = [{"name": "test", "conclusion": "success"}], [{"name": "test", "conclusion": "failure"}]
        done, going = {"status": "completed"}, {"status": "in_progress"}
        self.assertEqual(main_runs.judge([(done, red), (done, green)]), "green")
        self.assertEqual(main_runs.judge([(done, red), (going, [])]), "wait")
        self.assertEqual(main_runs.judge([(done, red)]), "red")
        self.assertEqual(main_runs.judge([]), "red")
        self.assertFalse(main_runs.is_full({"event": "pull_request"}))


if __name__ == "__main__":
    unittest.main()
