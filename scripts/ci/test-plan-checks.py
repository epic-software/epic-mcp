import os
import runpy
import subprocess
import unittest
from pathlib import Path
from unittest.mock import patch

planner = runpy.run_path(str(Path(__file__).with_name("plan-checks.py")))
plan = planner["plan"]
linux = ("web", planner["LINUX"])
windows = ("web", planner["WINDOWS"])
signing = ("signing", None)
smoke = ("smoke", planner["LINUX"])


def run_record(revision, run_id):
    return dict(id=run_id, display_title="CI PR 1 base main", head_sha=revision,
                head_branch="feature", head_repository={"id": 7}, pull_requests=[{"number": 1}])


def job(check, conclusion="success", step_result="success"):
    suite, platform = check
    name, _, step = planner["CHECKS"][suite]
    return dict(name=f"{name} ({platform})" if platform else name, conclusion=conclusion,
                steps=[dict(name=step, conclusion=step_result)])


def receipt(*reused, tree="old-tree"):
    ids = ",".join(map(planner["check_id"], reused))
    return dict(name="changes", conclusion="success", steps=[
        dict(name=f"CI evidence {tree} reused={ids}", conclusion="success")])


class PushSelection(unittest.TestCase):
    def setUp(self):
        self.event = dict(action="synchronize", before="prev", number=1, pull_request={
            "base": {"sha": "main", "repo": {"id": 7}}, "head": {"ref": "feature", "sha": "head", "repo": {"id": 7}}})
        self.runs = [run_record("prev", 2)]
        self.jobs = [receipt()]
        self.all_pr = {linux, windows, signing}
        self.diffs = {"main...head": self.all_pr, "main..tree": set(), "prev..head": {signing},
                      "old-tree..tree": {signing}}

    def select(self, ancestor=True, previous_tree="old-tree", installer_inputs=()):
        def api(path):
            if path.startswith("workflows/"):
                self.assertIn("head_sha=prev", path)
                return {"workflow_runs": self.runs}
            self.assertIn("runs/2/jobs", path)
            return {"total_count": len(self.jobs), "jobs": self.jobs}

        def classify(rev, *, include_package_inputs=False):
            checks = self.diffs[rev].copy()
            if include_package_inputs and rev == "old-tree..tree":
                checks.update(installer_inputs)
            return checks

        with patch.dict(os.environ, GITHUB_RUN_ID="3"), patch.dict(plan.__globals__, {
                "api": api, "ancestor": lambda *_: ancestor,
                "git": lambda *_: previous_tree, "classify": classify}):
            selected, reused = plan(self.event, "tree")
            self.assertFalse(selected & reused)
            return selected

    def test_platforms_are_independent_and_push_always_runs(self):
        self.jobs += [job(linux), job(windows, "failure"), job(signing)]
        self.assertEqual(self.select(), {windows, signing})

    def test_carry_only_explicitly_verified_passes(self):
        self.jobs = [receipt(linux)]
        self.assertEqual(self.select(), {windows, signing})
        self.jobs = []
        self.assertEqual(self.select(), self.all_pr)

    def test_stale_tree_or_incomplete_selector_proves_nothing(self):
        for evidence in (receipt(linux, tree="other"), dict(receipt(linux), conclusion="cancelled")):
            self.jobs = [evidence, job(windows)]
            self.assertEqual(self.select(), self.all_pr)

    def test_skipped_steps_are_not_passes(self):
        self.all_pr.add(smoke)
        self.jobs.append(job(linux))
        self.jobs[-1]["steps"] += job(smoke, step_result="skipped")["steps"]
        self.assertEqual(self.select(), {windows, signing, smoke})

    def test_pending_cancelled_skipped_and_absent_checks_rerun(self):
        for conclusion in (None, "cancelled", "timed_out", "skipped"):
            self.jobs = [receipt(), job(linux, conclusion)]
            self.assertEqual(self.select(), self.all_pr)

    def test_history_is_specific_to_pr_base_head_and_repository(self):
        self.jobs.append(job(linux))
        for override in (dict(display_title="CI PR 1 base old"), dict(pull_requests=[]),
                         dict(pull_requests=[{"number": 2}]), dict(head_repository={"id": 8}),
                         dict(head_sha="older")):
            self.runs = [dict(run_record("prev", 2), **override)]
            self.assertEqual(self.select(), self.all_pr)

    def test_fork_run_without_association_can_prove_only_its_own_pass(self):
        self.event["pull_request"]["base"]["repo"]["id"] = 9
        self.jobs += [job(linux), job(windows, "failure")]
        self.runs[0]["pull_requests"] = []
        self.assertEqual(self.select(), {windows, signing})
        for mismatch in (dict(head_branch="other"), dict(head_repository={"id": 8}),
                         dict(display_title="CI PR 2 base main"), dict(head_sha="older"),
                         dict(pull_requests=[{"number": 2}])):
            with self.subTest(mismatch=mismatch):
                self.runs = [dict(run_record("prev", 2), pull_requests=[]) | mismatch]
                self.assertEqual(self.select(), self.all_pr)
        self.runs = [dict(run_record("prev", 2), pull_requests=[])]
        self.jobs = [receipt(tree="wrong-tree"), job(linux)]
        self.assertEqual(self.select(), self.all_pr)

    def test_merging_main_only_does_not_schedule_upstream_files(self):
        self.diffs["main...head"] = {linux, windows}
        self.diffs["main..tree"] = {linux, windows}
        self.diffs["prev..head"] = {linux, windows, signing, smoke}
        self.diffs["old-tree..tree"] = set()
        self.jobs.append(job(linux))
        self.assertEqual(self.select(), {windows})

    def test_failed_or_unfinished_job_overrides_a_conflicting_receipt(self):
        for conclusion in ("failure", None):
            self.jobs = [receipt(linux), dict(job(linux, conclusion), steps=[])]
            self.assertEqual(self.select(), self.all_pr)

    def test_normal_and_force_push_reverts(self):
        self.diffs["main...head"] = set()
        for fast_forward in (True, False):
            self.assertEqual(self.select(ancestor=fast_forward), {signing})

    def test_missing_before_object_runs_every_platform(self):
        self.assertEqual(self.select(previous_tree=None),
                         {(suite, platform) for suite, (_, platforms, _) in planner["CHECKS"].items()
                          for platform in platforms or (None,)})

    def test_effective_merge_inputs_invalidate_a_branch_pass(self):
        self.jobs = [receipt(windows, linux)]
        self.diffs["old-tree..tree"] = {windows, signing}
        self.diffs["main..tree"] = {smoke}
        self.assertEqual(self.select(), {windows, signing, smoke})

    def test_package_changes_invalidate_an_existing_installer_pass(self):
        installer = ("windows_installer", planner["WINDOWS"])
        self.all_pr.add(installer)
        self.jobs.append(job(installer))
        self.assertIn(installer, self.select(installer_inputs=[installer]))

    def test_open_and_history_failure_fall_back_to_pr_coverage(self):
        self.event["action"] = "opened"
        self.assertEqual(self.select(), self.all_pr)
        self.event["action"] = "synchronize"
        self.runs = [{}]
        self.assertEqual(self.select(), self.all_pr)


class DependencyRouting(unittest.TestCase):
    def test_shared_test_inputs(self):
        for path, suites in {
            ".editorconfig": {"dotnet", "integration", "smoke", "installer_package"},
            "src/Epic.Database.Migrations/Program.cs": {
                "dotnet", "integration", "smoke", "installer_package", "linux_installer", "windows_installer"},
            "tests/Fixtures/Epic.CompositionHost/Epic.CompositionHost.csproj": {"dotnet", "integration"},
            "tests/Fixtures/Epic.CompositionHost/Program.cs": {"integration"},
            "tests/Epic.UnitTests/test.cs": {"dotnet", "integration"},
            "tests/Epic.ContractTests/test.cs": {"dotnet", "integration"},
            "src/web-app/tests/browser/published-index.smoke.ts": {"web", "smoke"},
            "src/web-app/playwright.published.config.ts": {"web", "smoke"},
            "scripts/browser/start-mcp-app.mts": {"web", "integration", "smoke"},
        }.items():
            with self.subTest(path=path):
                data = subprocess.check_output(["bash", "scripts/ci/select-checks.sh"],
                                               input=path.encode() + b"\0")
                flags = dict(line.split("=") for line in data.decode().splitlines())
                self.assertEqual({key for key, value in flags.items() if value == "true"}, suites)


if __name__ == "__main__":
    unittest.main()
