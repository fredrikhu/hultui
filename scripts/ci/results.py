#!/usr/bin/env python3
"""Reads the test results of a CI run (.github/workflows/ci.yml, docs/CI.md).

    results.py collect <job> <out.json> --status STATUS (--slnf F | --project DIR)
    results.py check   <folder of collected summaries>

collect  sums up the .trx files `dotnet test --logger trx` left in tests/*/TestResults: the
         counts of each project, and what failed. In a job that passed so far, a project with no
         results is an error, so a suite cannot drop out of a run unseen.
check    is the run's last word, the required check `test`: it fails unless every job it needs
         passed. NEEDS is the workflow's toJSON(needs). A job that failed, was cancelled, or was
         skipped without the plan saying so counts as failed. It also prints the test counts.

Nothing but the standard library. Tests: python -m unittest discover -s scripts/ci
"""

import argparse, json, os, sys
import xml.etree.ElementTree as ET
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
NS = {"t": "http://microsoft.com/schemas/VisualStudio/TeamTest/2010"}


def short(text, lines=3, width=300):
    kept = [line.strip() for line in (text or "").splitlines() if line.strip()][:lines]
    return " ".join(kept)[:width]


def read_trx(file):
    """(passed, failed, skipped, [failure]) of one results file."""
    root = ET.parse(file).getroot()
    passed = failed = skipped = 0
    failures = []
    for result in root.iterfind(".//t:UnitTestResult", NS):
        outcome = result.get("outcome")
        if outcome == "Passed":
            passed += 1
        elif outcome == "NotExecuted":
            skipped += 1
        else:
            failed += 1
            message = result.findtext("t:Output/t:ErrorInfo/t:Message", "", NS)
            failures.append({"test": result.get("testName"), "message": short(message) or outcome})
    summary = root.find("t:ResultSummary", NS)
    if summary is not None and summary.get("outcome") == "Failed" and not failures:
        # The test process died: its last test has no result, so say what the run said.
        errors = [e.text for e in summary.iterfind("t:RunInfos/t:RunInfo[@outcome='Error']/t:Text", NS)]
        failures.append({"test": "(the test process)", "message": short("\n".join(filter(None, errors))) or "failed"})
    return passed, failed, skipped, failures


def collect(job, status, projects, root=ROOT):
    """The summary of a job, and the projects that should have results but do not."""
    suites, failures, missing = [], [], []
    for project in projects:
        name = Path(project).name
        files = sorted((root / project / "TestResults").glob("*.trx"))
        if not files:
            missing.append(name)
        for file in files:
            passed, failed, skipped, failed_tests = read_trx(file)
            suites.append({"project": name, "passed": passed, "failed": failed, "skipped": skipped,
                           "total": passed + failed + skipped})
            failures += [{"project": name, **f} for f in failed_tests]
            if not passed + failed + skipped:
                missing.append(name)
    return {"job": job, "suites": suites, "failures": failures}, missing if status == "success" else []


def check_needs(needs):
    """What is wrong with the jobs' results; nothing when the run passed."""
    may_skip = json.loads(needs["plan"].get("outputs", {}).get("skips") or "[]")
    return [f"{job}: {need['result']}" for job, need in needs.items()
            if need["result"] != "success" and not (need["result"] == "skipped" and job in may_skip)]


def read_summaries(folder):
    return [json.loads(f.read_text("utf-8")) for f in sorted(Path(folder).rglob("*.json"))]


def counts_table(summaries):
    keys = ("passed", "failed", "skipped", "total")
    rows = [(s["job"], [sum(suite[k] for suite in s["suites"]) for k in keys]) for s in summaries]
    lines = ["| Job | Passed | Failed | Skipped | Total |", "|---|---:|---:|---:|---:|"]
    lines += [f"| {job} | " + " | ".join(map(str, n)) + " |" for job, n in rows]
    if len(rows) > 1:
        lines.append("| **All** | " + " | ".join(str(sum(n[i] for _, n in rows)) for i in range(4)) + " |")
    return "\n".join(lines)


def failures_list(summaries, limit=50):
    found = [(s["job"], f) for s in summaries for f in s["failures"]]
    lines = [f"- `{f['test']}` ({f['project']}, job {job})\n  `{f['message'].replace('`', chr(39))}`"
             for job, f in found[:limit]]
    if len(found) > limit:
        lines.append(f"- … and {len(found) - limit} more")
    return "\n".join(lines)


def say(text):
    print(text)
    if summary := os.environ.get("GITHUB_STEP_SUMMARY"):
        with open(summary, "a", encoding="utf-8") as f:
            f.write(text + "\n\n")


def main(argv):
    if hasattr(sys.stdout, "reconfigure"):
        sys.stdout.reconfigure(encoding="utf-8")
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    commands = parser.add_subparsers(dest="command", required=True)
    p = commands.add_parser("collect")
    p.add_argument("job")
    p.add_argument("out")
    p.add_argument("--status", required=True, help="the job's status so far")
    which = p.add_mutually_exclusive_group(required=True)
    which.add_argument("--slnf", help="the solution filter the job tested")
    which.add_argument("--project", help="the one test project the job tested")
    p = commands.add_parser("check")
    p.add_argument("folder")
    args = parser.parse_args(argv)

    if args.command == "collect":
        if args.project:
            projects = [args.project]
        elif Path(args.slnf).exists():
            listed = json.loads(Path(args.slnf).read_text("utf-8"))["solution"]["projects"]
            projects = [str(Path(p).parent) for p in listed]
        else:
            projects = []   # the job failed before it chose any
        summary, missing = collect(args.job, args.status, projects)
        Path(args.out).write_text(json.dumps(summary, indent=1), "utf-8")
        say(counts_table([summary]))
        if summary["failures"]:
            say(failures_list([summary]))
        if missing:
            raise SystemExit(f"::error::no test results from {', '.join(missing)}")
    else:
        summaries = read_summaries(args.folder)
        say(counts_table(summaries))
        if any(s["failures"] for s in summaries):
            say(failures_list(summaries))
        wrong = check_needs(json.loads(os.environ["NEEDS"]))
        if wrong:
            raise SystemExit("::error::not passed: " + ", ".join(wrong))
        say("Every job passed.")


if __name__ == "__main__":
    main(sys.argv[1:])
