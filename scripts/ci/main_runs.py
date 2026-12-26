#!/usr/bin/env python3
"""Asks GitHub about the full test runs on main (docs/CI.md).

    main_runs.py issue <folder of collected summaries>
    main_runs.py release-gate [--override] [--wait MINUTES]

issue         opens the issue that says main is red, or updates the open one: what failed, at
              which commit, and what was merged since the last green run. ci.yml runs it when a
              full run on main has failed. Its token needs actions: read and issues: write.
release-gate  fails unless the commit checked out is on main and a full run of ci.yml passed on
              it. The release workflows run it on a tag (release-gate.yml). While a run of that
              commit is going it waits. --override lets the release through, with a warning.

A run is green when its `test` job and every other job but the optional macOS keyring one passed.
Uses the gh CLI (GH_TOKEN), git, and the standard library. --dry-run prints the issue instead.
Tests: python -m unittest discover -s scripts/ci
"""

import argparse, json, os, subprocess, sys, time

from results import failures_list, read_summaries

WORKFLOW = "ci.yml"
OPTIONAL_JOBS = ("meridian-keyring (macos",)
MARKER = "<!-- ci: main is red -->"
TITLE = "The full test run on main fails"


def gh(path, method="GET", **fields):
    command = ["gh", "api", "--method", method, path]
    if fields:
        command += ["--input", "-"]
    done = subprocess.run(command, input=json.dumps(fields) if fields else None,
                          capture_output=True, text=True, encoding="utf-8")
    if done.returncode:
        raise SystemExit(f"::error::gh api {method} {path}: {done.stderr.strip()}")
    return json.loads(done.stdout) if done.stdout.strip() else None


def git(*args):
    return subprocess.run(["git", *args], check=True, capture_output=True, text=True, encoding="utf-8").stdout.strip()


def required(jobs):
    return [j for j in jobs if not j["name"].startswith(OPTIONAL_JOBS)]


def is_green(jobs):
    """Whether the run's jobs passed. A skipped one is fine: `test` fails if it should have run."""
    return (any(j["name"] == "test" and j["conclusion"] == "success" for j in jobs)
            and all(j["conclusion"] in ("success", "skipped") for j in required(jobs)))


def is_full(run):
    """A pull request's run tests less, and may be a fork's."""
    return run["event"] in ("push", "workflow_dispatch")


def jobs_of(repo, run_id):
    return gh(f"repos/{repo}/actions/runs/{run_id}/jobs?per_page=100")["jobs"]


# ── The issue ──

def last_green(repo, sha, run_id):
    """The newest green full run of an earlier commit of main, or None."""
    earlier = set(git("rev-list", sha).splitlines())
    runs = gh(f"repos/{repo}/actions/workflows/{WORKFLOW}/runs?branch=main&status=completed&per_page=100")
    for run in runs["workflow_runs"]:
        if (run["id"] != run_id and is_full(run) and run["conclusion"] != "cancelled"
                and run["head_sha"] in earlier and run["head_sha"] != sha and is_green(jobs_of(repo, run["id"]))):
            return run
    return None


def plain(text):
    """A commit title as text: it must not notify anyone or open a comment."""
    return text.replace("@", "@\u200b").replace("<", "&lt;")


def issue_body(repo, sha, run_url, summaries, jobs, green, merges):
    web = f"https://github.com/{repo}"
    failed = [j for j in required(jobs) if j["conclusion"] not in ("success", "skipped", None) and j["name"] != "test"]
    lines = [MARKER, f"The full test run on `main` failed at {sha} ([run]({run_url})).", "", "### Failing tests", "",
             failures_list(summaries) or "No test reported a failure: see the failed jobs.", "", "### Failed jobs", ""]
    for job in failed:
        steps = [s["name"] for s in job.get("steps", []) if s["conclusion"] in ("failure", "cancelled")]
        lines.append(f"- [{job['name']}]({job['html_url']}): {job['conclusion']}"
                     + (f" at “{steps[0]}”" if steps else ""))
    if green:
        lines += ["", "### Merged since the last green run", "",
                  f"Last green: {green['head_sha']} ([run]({green['html_url']}), "
                  f"[changes]({web}/compare/{green['head_sha'][:12]}...{sha[:12]})).", ""]
    else:
        lines += ["", "### Latest merges", "", "No earlier green run found.", ""]
    lines += [f"- {commit} {plain(title)}" for commit, title in merges]
    lines += ["", "Close this once a run on `main` is green. For a framework bug that an app's test found, "
              f"add a small framework test with the fix ([docs/CI.md]({web}/blob/main/docs/CI.md))."]
    return "\n".join(lines)[:65000]


def report(repo, sha, run_id, folder, dry_run):
    run_url = f"https://github.com/{repo}/actions/runs/{run_id}"
    green = last_green(repo, sha, run_id)
    log = git("log", "--first-parent", "--format=%h%x09%s", *([f"{green['head_sha']}..{sha}"] if green else ["-20", sha]))
    merges = [line.split("\t", 1) for line in log.splitlines()]
    summaries = read_summaries(folder)
    body = issue_body(repo, sha, run_url, summaries, jobs_of(repo, run_id), green, merges)
    if dry_run:
        print(body)
        return
    # Only this workflow's own issue: in a public repository anyone can write the marker.
    mine = gh(f"repos/{repo}/issues?state=open&creator=github-actions%5Bbot%5D&per_page=100")
    number = next((i["number"] for i in mine if MARKER in (i["body"] or "") and "pull_request" not in i), None)
    if number:
        gh(f"repos/{repo}/issues/{number}", "PATCH", body=body)
        tests = sum(len(s["failures"]) for s in summaries)
        gh(f"repos/{repo}/issues/{number}/comments", "POST",
           body=f"Still red at {sha}: {tests} failing test(s), [run]({run_url}). The description above is up to date.")
        print(f"Updated issue {number}")
    else:
        print(f"Opened issue {gh(f'repos/{repo}/issues', 'POST', title=TITLE, body=body)['number']}")


# ── The release gate ──

def judge(runs):
    """green, wait or red for a commit, from [(run, jobs)] of its full runs."""
    if any(is_green(jobs) for _, jobs in runs):
        return "green"
    return "wait" if any(run["status"] != "completed" for run, _ in runs) else "red"


def release_gate(repo, sha, tag, override, wait):
    if override:
        print(f"::warning::{tag} is released without checking for a green full test run on main (override).")
        return
    if gh(f"repos/{repo}/compare/main...{sha}")["status"] not in ("behind", "identical"):
        raise SystemExit(f"::error::{tag} is on {sha}, which is not on main.")
    deadline = time.monotonic() + wait * 60
    while True:
        found = gh(f"repos/{repo}/actions/workflows/{WORKFLOW}/runs?head_sha={sha}&per_page=100")["workflow_runs"]
        runs = [(run, jobs_of(repo, run["id"])) for run in found if is_full(run)]
        verdict = judge(runs)
        if verdict == "green":
            print(f"A full test run passed on {sha}.")
            return
        if verdict == "red" or time.monotonic() > deadline:
            break
        print("A full test run of this commit is still going; asking again in a minute.", flush=True)
        time.sleep(60)
    seen = ", ".join(f"{run['html_url']} ({run['conclusion'] or run['status']})" for run, _ in runs) or "none"
    raise SystemExit(
        f"::error::No green full test run on {sha}, so {tag} is not released. Runs: {seen}. "
        f"Test it with: gh workflow run {WORKFLOW} --ref {tag}. Then re-run this workflow's failed jobs. "
        "To release anyway, see docs/CI.md, Releases.")


def main(argv):
    if hasattr(sys.stdout, "reconfigure"):
        sys.stdout.reconfigure(encoding="utf-8")
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    commands = parser.add_subparsers(dest="command", required=True)
    p = commands.add_parser("issue")
    p.add_argument("folder")
    p.add_argument("--dry-run", action="store_true")
    p = commands.add_parser("release-gate")
    p.add_argument("--override", action="store_true")
    p.add_argument("--wait", type=int, default=60)
    args = parser.parse_args(argv)
    repo = os.environ["GITHUB_REPOSITORY"]
    if args.command == "issue":
        report(repo, os.environ["GITHUB_SHA"], int(os.environ["GITHUB_RUN_ID"]), args.folder, args.dry_run)
    else:
        # The commit itself: an annotated tag has an object of its own.
        release_gate(repo, git("rev-parse", "HEAD"), os.environ["GITHUB_REF_NAME"], args.override, args.wait)


if __name__ == "__main__":
    main(sys.argv[1:])
