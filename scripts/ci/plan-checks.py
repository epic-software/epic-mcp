"""Plan each platform independently and reuse successful, unchanged PR checks."""
import json
import os
import subprocess
import sys
from pathlib import Path
from urllib.parse import urlencode

LINUX = "ubuntu-latest"
WINDOWS = "windows-latest"
PLATFORMS = (LINUX, WINDOWS)
# A Linux node job can run web, smoke, or both. Verify the actual test step.
CHECKS = {
    "dotnet": ("dotnet", PLATFORMS, "Test .NET solution"),
    "integration": ("integration", PLATFORMS, "Prepare packages and test published hosts"),
    "web": ("node", PLATFORMS, "Test browser workflows"),
    "smoke": ("node", (LINUX,), "Render a diagram in the published Index"),
    "windows_installer": ("installer", (WINDOWS,), "Test installer and source update"),
    "linux_installer": ("installer", (LINUX,), "Test installer and source update"),
    "signing": ("signing", (), "Check signing scripts, installer pins and sandbox boundary"),
    "policy": ("release-policy", (), "Test release version and publication policy"),
}


def classify(revision=None, *, include_package_inputs=False):
    command = ["bash", "scripts/ci/select-checks.sh"]
    paths = b""
    if revision is None:
        command.append("--release")
    else:
        paths = subprocess.check_output(["git", "diff", "--name-only", "--no-renames", "-z", revision, "--"])
    flags = dict(line.split("=") for line in subprocess.check_output(command, input=paths).decode().splitlines())
    if include_package_inputs and flags["installer_package"] == "true":
        flags.update(windows_installer="true", linux_installer="true")
    return {(suite, platform) for suite, (_, platforms, _) in CHECKS.items()
            if flags[suite] == "true" for platform in platforms or (None,)}


def api(path):
    data = subprocess.check_output(["gh", "api", f"repos/{os.environ['GITHUB_REPOSITORY']}/actions/{path}"],
                                   timeout=20)
    return json.loads(data)


def ancestor(older, newer):
    return subprocess.run(["git", "merge-base", "--is-ancestor", older, newer]).returncode == 0


def git(*args):
    return subprocess.check_output(["git", *args], text=True).strip()


def check_id(check):
    suite, platform = check
    return suite + ("@" + platform if platform else "")


def proven_checks(event, before, previous_tree, candidates):
    """Use only the last CI run on the exact pre-push revision.

    Its planner records the tested tree and any passes it carried forward.
    Missing jobs provide no evidence on their own.
    """
    pr = event["pull_request"]
    title = f"CI PR {event['number']} base {pr['base']['sha']}"
    query = urlencode(dict(event="pull_request", head_sha=before, branch=pr["head"]["ref"], per_page=100))
    runs = api("workflows/ci.yml/runs?" + query)["workflow_runs"]
    # Fork runs can lack a PR association. In that case the PR-specific title,
    # head repository/branch/SHA and matching tree receipt still have to agree.
    is_fork = pr["head"]["repo"]["id"] != pr["base"]["repo"]["id"]
    matching = [run for run in runs if run["id"] < int(os.environ["GITHUB_RUN_ID"])
                and run["head_sha"] == before and run["head_branch"] == pr["head"]["ref"]
                and run["display_title"] == title
                and (run.get("head_repository") or {}).get("id") == pr["head"]["repo"]["id"]
                and (bool(run["pull_requests"]) or is_fork)
                and all(item["number"] == event["number"] for item in run["pull_requests"])]
    if not matching or not candidates:
        return set()
    run = max(matching, key=lambda row: row["id"])
    jobs = api(f"runs/{run['id']}/jobs?filter=latest&per_page=100")
    by_name = {job["name"]: job for job in jobs["jobs"]}
    if len(by_name) != jobs["total_count"]:
        return set()
    changes = by_name.get("changes", {})
    if changes.get("conclusion") != "success":
        return set()
    prefix = f"CI evidence {previous_tree} reused="
    receipts = [step["name"][len(prefix):] for step in changes["steps"]
                if step["conclusion"] == "success" and step["name"].startswith(prefix)]
    if len(receipts) != 1:
        return set()
    carried = set(receipts[0].split(","))
    proven = set()
    for check in candidates:
        suite, platform = check
        name, _, step = CHECKS[suite]
        job = by_name.get(f"{name} ({platform})" if platform else name, {})
        results = [s["conclusion"] for s in job.get("steps", []) if s["name"] == step]
        if job.get("conclusion") == "success" and results == ["success"]:
            proven.add(check)
        elif check_id(check) in carried and (not job or job["conclusion"] == "skipped"
                                             or (job["conclusion"] == "success" and results == ["skipped"])):
            # A different platform or the other half of the node job may have run.
            proven.add(check)
    if proven:
        print(f"Verified passes from run {run['id']}: " + ", ".join(sorted(map(check_id, proven))), file=sys.stderr)
    return proven


def plan(event, tree):
    pr = event["pull_request"]
    base, head = pr["base"]["sha"], pr["head"]["sha"]
    # Jobs check out GitHub's merge tree. Its paths can differ from the branch
    # paths, for example when the base branch renamed a directory.
    required = classify(f"{base}..{tree}") | classify(f"{base}...{head}")
    before = event.get("before")
    if event["action"] != "synchronize":
        return required, set()
    try:
        # Reconstruct the prior merge against the current base. A historical
        # receipt must match this exact tree before its passes can be reused.
        previous_tree = git("merge-tree", "--write-tree", base, before) if before else None
        if not previous_tree:
            raise ValueError("Missing pre-push revision")
        # Both trees use the current base, so upstream-only paths disappear
        # while actual PR edits and reverts (including force pushes) remain.
        merged_push = f"{previous_tree}..{tree}"
        required |= classify(merged_push)
    except (subprocess.SubprocessError, ValueError):
        print("Cannot reconstruct the pre-push tree, selecting all PR checks", file=sys.stderr)
        return {(suite, platform) for suite, (_, platforms, _) in CHECKS.items()
                for platform in platforms or (None,)}, set()
    if not ancestor(before, head):
        return required, set()
    affected = classify(merged_push, include_package_inputs=True)
    candidates = required - affected
    if candidates:
        try:
            reused = proven_checks(event, before, previous_tree, candidates)
            return required - reused, reused
        except (subprocess.SubprocessError, OSError, ValueError, KeyError, TypeError) as error:
            print(f"CI history unavailable, running all selected checks: {error}", file=sys.stderr)
    return required, set()


def outputs(selected):
    def platforms(*suites):
        return sorted({platform for suite, platform in selected if suite in suites})
    return {
        "dotnet_os": platforms("dotnet"), "integration_os": platforms("integration"),
        "web_os": platforms("web"), "node_os": platforms("web", "smoke"),
        "installer_os": platforms("windows_installer", "linux_installer"),
        "smoke": ("smoke", LINUX) in selected, "signing": ("signing", None) in selected,
        "policy": ("policy", None) in selected,
    }


if __name__ == "__main__":
    if os.environ["GITHUB_EVENT_NAME"] == "pull_request":
        tree = git("rev-parse", "HEAD^{tree}")
        selected, reused = plan(json.loads(Path(os.environ["GITHUB_EVENT_PATH"]).read_text()), tree)
        print(f"tree={tree}")
        print("reused=" + ",".join(sorted(map(check_id, reused))))
    else:
        selected = classify()
    for key, value in outputs(selected).items():
        print(f"{key}={json.dumps(value)}")
