"""Select PR checks by platform and reuse passes verified against the prior merge tree."""
import json
import os
import subprocess
import sys
from pathlib import Path
from typing import NamedTuple
from urllib.parse import urlencode

LINUX = "ubuntu-latest"
WINDOWS = "windows-latest"
BOTH_PLATFORMS = (LINUX, WINDOWS)


class Suite(NamedTuple):
    job: str
    platforms: tuple[str | None, ...]
    test_step: str


# Linux web and smoke share a job. Each has its own test step to verify.
SUITES = {
    "dotnet": Suite("dotnet", BOTH_PLATFORMS, "Test .NET solution"),
    "integration": Suite("integration", BOTH_PLATFORMS, "Prepare packages and test published hosts"),
    "web": Suite("node", BOTH_PLATFORMS, "Test browser workflows"),
    "smoke": Suite("node", (LINUX,), "Render a diagram in the published Index"),
    "windows_installer": Suite("installer", (WINDOWS,), "Test installer and source update"),
    "linux_installer": Suite("installer", (LINUX,), "Test installer and source update"),
    "signing": Suite("signing", (None,), "Check signing scripts, installer pins and sandbox boundary"),
    "policy": Suite("release-policy", (None,), "Test release version and publication policy"),
}


def platform_checks(suites):
    checks = set()
    for suite in suites:
        for platform in SUITES[suite].platforms:
            checks.add((suite, platform))
    return checks


def selected_suites(paths=b"", *, release=False):
    command = ["bash", "scripts/ci/select-checks.sh"]
    if release:
        command.append("--release")
    output = subprocess.check_output(command, input=paths)
    flags = dict(line.split("=") for line in output.decode().splitlines())
    return {name for name, enabled in flags.items() if enabled == "true"}


def suites_in_diff(revision):
    command = ["git", "diff", "--name-only", "--no-renames", "-z", revision, "--"]
    return selected_suites(subprocess.check_output(command))


def actions_api(path):
    repository = os.environ["GITHUB_REPOSITORY"]
    command = ["gh", "api", f"repos/{repository}/actions/{path}"]
    return json.loads(subprocess.check_output(command, timeout=20))


def git(*args):
    return subprocess.check_output(["git", *args], text=True).strip()


def is_ancestor(older, newer):
    return subprocess.run(["git", "merge-base", "--is-ancestor", older, newer]).returncode == 0


def check_id(check):
    suite, platform = check
    return f"{suite}@{platform}" if platform else suite


def previous_run_id(event):
    pr = event["pull_request"]
    head = pr["head"]
    before = event["before"]
    number = event["number"]
    title = f"CI PR {number} base {pr['base']['sha']}"
    is_fork = head["repo"]["id"] != pr["base"]["repo"]["id"]
    current_run_id = int(os.environ["GITHUB_RUN_ID"])

    query = urlencode(dict(event="pull_request", head_sha=before, branch=head["ref"], per_page=100))
    response = actions_api("workflows/ci.yml/runs?" + query)
    for run in sorted(response["workflow_runs"], key=lambda run: run["id"], reverse=True):
        if run["id"] >= current_run_id or run["display_title"] != title:
            continue
        if run["head_sha"] != before or run["head_branch"] != head["ref"]:
            continue
        if (run.get("head_repository") or {}).get("id") != head["repo"]["id"]:
            continue
        # GitHub can omit PR associations for forks. Any association it does
        # supply must agree with the PR number recorded in the run title.
        associations = run["pull_requests"]
        if not associations and not is_fork:
            continue
        if all(item["number"] == number for item in associations):
            return run["id"]
    return None


def carried_passes(planner_job, tree):
    """Return None for unverifiable evidence, or the IDs the planner carried forward."""
    if planner_job.get("conclusion") != "success":
        return None

    prefix = f"CI evidence {tree} reused="
    receipts = [
        step["name"].removeprefix(prefix)
        for step in planner_job["steps"]
        if step["conclusion"] == "success" and step["name"].startswith(prefix)
    ]
    if len(receipts) != 1:
        return None
    return set(receipts[0].split(",")) if receipts[0] else set()


def check_passed(check, jobs, carried):
    suite_name, platform = check
    suite = SUITES[suite_name]
    job_name = f"{suite.job} ({platform})" if platform else suite.job
    job = jobs.get(job_name)
    was_carried = check_id(check) in carried

    if not job or job["conclusion"] == "skipped":
        return was_carried
    if job["conclusion"] != "success":
        return False

    results = [step["conclusion"] for step in job.get("steps", []) if step["name"] == suite.test_step]
    # The job can succeed after running only the other half of the Linux node job.
    return results == ["success"] or (was_carried and results == ["skipped"])


def verified_passes(event, previous_tree, candidates):
    run_id = previous_run_id(event)
    if run_id is None:
        return set()

    response = actions_api(f"runs/{run_id}/jobs?filter=latest&per_page=100")
    jobs = {job["name"]: job for job in response["jobs"]}
    if len(jobs) != response["total_count"]:
        return set()
    carried = carried_passes(jobs.get("changes", {}), previous_tree)
    if carried is None:
        return set()

    verified = {check for check in candidates if check_passed(check, jobs, carried)}
    if verified:
        names = ", ".join(sorted(map(check_id, verified)))
        print(f"Verified passes from run {run_id}: {names}", file=sys.stderr)
    return verified


def plan(event, tree):
    pr = event["pull_request"]
    base = pr["base"]["sha"]
    head = pr["head"]["sha"]
    # A rename on the base can give a file different paths on the PR branch
    # and in the merged checkout where the tests actually run.
    required_suites = suites_in_diff(f"{base}..{tree}") | suites_in_diff(f"{base}...{head}")
    required = platform_checks(required_suites.intersection(SUITES))
    if event["action"] != "synchronize":
        return required, set()

    before = event.get("before")
    try:
        if not before:
            raise ValueError("Missing pre-push revision")
        previous_tree = git("merge-tree", "--write-tree", base, before)
        # Compare on the same base to exclude upstream-only edits and retain PR reverts.
        changed_suites = suites_in_diff(f"{previous_tree}..{tree}")
    except (subprocess.SubprocessError, ValueError):
        print("Cannot reconstruct the pre-push tree, selecting all PR checks", file=sys.stderr)
        return platform_checks(SUITES), set()

    affected = platform_checks(changed_suites.intersection(SUITES))
    required.update(affected)
    if not is_ancestor(before, head):
        return required, set()

    # A package change invalidates a prior installer pass if this PR needs
    # installer coverage. It doesn't schedule installers for every host edit.
    if "installer_package" in changed_suites:
        affected.update(platform_checks(("linux_installer", "windows_installer")))
    candidates = required - affected
    if not candidates:
        return required, set()
    try:
        reused = verified_passes(event, previous_tree, candidates)
    except (subprocess.SubprocessError, OSError, ValueError, KeyError, TypeError) as error:
        print(f"CI history unavailable, running all selected checks: {error}", file=sys.stderr)
        reused = set()
    return required - reused, reused


def outputs(selected):
    def platforms(*suites):
        return sorted({platform for suite, platform in selected if suite in suites})

    return {
        "dotnet_os": platforms("dotnet"),
        "integration_os": platforms("integration"),
        "web_os": platforms("web"),
        "node_os": platforms("web", "smoke"),
        "installer_os": platforms("windows_installer", "linux_installer"),
        "smoke": ("smoke", LINUX) in selected,
        "signing": ("signing", None) in selected,
        "policy": ("policy", None) in selected,
    }


if __name__ == "__main__":
    if os.environ["GITHUB_EVENT_NAME"] == "pull_request":
        event = json.loads(Path(os.environ["GITHUB_EVENT_PATH"]).read_text())
        tree = git("rev-parse", "HEAD^{tree}")
        selected, reused = plan(event, tree)
        print(f"tree={tree}")
        print("reused=" + ",".join(sorted(map(check_id, reused))))
    else:
        selected = platform_checks(selected_suites(release=True))
    for key, value in outputs(selected).items():
        print(f"{key}={json.dumps(value)}")
