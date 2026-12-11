"""Test release planning/promotion against disposable local Git repositories."""
from __future__ import annotations

import importlib.util
import json
import os
import re
import subprocess
import tempfile
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
SPEC = importlib.util.spec_from_file_location("promotion", ROOT / "scripts/release-promotion.py")
P = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(P)


class ReleasePromotionTests(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.TemporaryDirectory()
        self.addCleanup(self.tmp.cleanup)
        self.root = Path(self.tmp.name)
        self.remote = self.root / "remote.git"
        self.work = self.root / "work"
        self.plan_dir = self.root / "plan"
        self.promoter = self.root / "promoter"
        subprocess.run(["git", "init", "--bare", "-q", str(self.remote)], check=True)
        self.work.mkdir()
        P.git(self.work, "init", "-q", "-b", "develop")
        P.git(self.work, "config", "user.name", "Release test")
        P.git(self.work, "config", "user.email", "test@example.invalid")
        P.git(self.work, "remote", "add", "origin", str(self.remote))
        (self.work / "version.json").write_text('{"version":"4.75.1"}\n')
        (self.work / "CHANGELOG.md").write_text("baseline\n")
        (self.work / "app.txt").write_text("tested code\n")
        self.commit("Initial source")
        P.git(self.work, "tag", "-a", "v4.75.1", "-m", "v4.75.1")
        self.source = P.git(self.work, "rev-parse", "HEAD")
        P.git(self.work, "push", "-q", "origin", "develop", "v4.75.1")
        P.git(self.work, "clone", "-q", "--branch", "develop", str(self.remote), str(self.promoter))
        self.tag = "v4.75.2"

    def commit(self, message):
        P.git(self.work, "add", ".")
        P.git(self.work, "commit", "-qm", message)

    def make_plan(self, *, change_code=False, wrong_version=False, tag=None):
        tag = tag or self.tag
        version = "4.75.9" if wrong_version else tag[1:]
        (self.work / "version.json").write_text(json.dumps({"version": version}) + "\n")
        (self.work / "CHANGELOG.md").write_text("release notes\n")
        if change_code:
            (self.work / "app.txt").write_text("untested code\n")
        self.commit("chore(release): " + tag)
        P.git(self.work, "tag", "-a", tag, "-m", tag)
        P.plan(self.work, self.plan_dir, self.source, "develop", tag, "v4.75.1")
        return P.git(self.work, "rev-parse", "HEAD")

    def promote(self):
        P.promote(self.promoter, self.plan_dir, self.source, "develop", self.tag)

    def refs(self):
        return P.remote_refs(self.work)

    def test_plan_no_remote_mutation_then_atomic_promotion(self):
        before = self.refs()
        commit = self.make_plan()
        self.assertEqual(self.refs(), before)
        self.promote()
        self.assertEqual(self.refs()["refs/heads/develop"], commit)
        self.assertEqual(self.refs()["refs/tags/v4.75.2"], P.git(self.work, "rev-parse", "refs/tags/v4.75.2"))
        self.assertEqual(P.git(self.promoter, "rev-parse", "refs/tags/v4.75.2^{commit}"), commit)
        self.assertEqual(P.git(self.promoter, "show", commit + ":app.txt"), "tested code")

    def test_exact_retry_is_idempotent(self):
        self.make_plan()
        self.promote()
        before = self.refs()
        self.promote()
        self.assertEqual(self.refs(), before)

    def test_untested_code_change_rejected(self):
        before = self.refs()
        with self.assertRaisesRegex(ValueError, "not built/tested"):
            self.make_plan(change_code=True)
        self.assertEqual(self.refs(), before)

    def test_source_rename_into_generated_path_is_rejected(self):
        (self.work / "CHANGELOG.md").unlink()
        (self.work / "app.txt").rename(self.work / "CHANGELOG.md")
        (self.work / "version.json").write_text('{"version":"4.75.2"}')
        self.commit("invalid release")
        P.git(self.work, "tag", self.tag)
        with self.assertRaisesRegex(ValueError, "not built/tested"):
            P.plan(self.work, self.plan_dir, self.source, "develop", self.tag, "v4.75.1")

    def test_version_tag_mismatch_rejected(self):
        with self.assertRaisesRegex(ValueError, "version.json/tag mismatch"):
            self.make_plan(wrong_version=True)

    def test_branch_advance_rejected(self):
        self.make_plan()
        # Simulate a different push without publishing the locally planned tag.
        P.git(self.work, "checkout", "-q", "-b", "next", self.source)
        (self.work / "app.txt").write_text("next source\n")
        self.commit("next fix")
        P.git(self.work, "push", "-q", "origin", "HEAD:refs/heads/develop")
        before = self.refs()
        with self.assertRaisesRegex(ValueError, "Branch advanced"):
            self.promote()
        self.assertEqual(self.refs(), before)

    def test_existing_tag_rejected(self):
        self.make_plan()
        P.git(self.work, "push", "-q", "origin", self.source + ":refs/tags/" + self.tag)
        before = self.refs()
        with self.assertRaisesRegex(ValueError, "tag already exists"):
            self.promote()
        self.assertEqual(self.refs(), before)

    def test_newer_release_on_other_branch_rejected(self):
        self.make_plan()
        P.git(self.work, "push", "-q", "origin", self.source + ":refs/tags/v4.76.0")
        before = self.refs()
        with self.assertRaisesRegex(ValueError, "baseline advanced"):
            self.promote()
        self.assertEqual(self.refs(), before)

    def test_retry_after_newer_release_rejected(self):
        self.make_plan()
        self.promote()
        P.git(self.work, "push", "-q", "origin", self.source + ":refs/tags/v4.76.0")
        before = self.refs()
        with self.assertRaisesRegex(ValueError, "Newer release"):
            self.promote()
        self.assertEqual(self.refs(), before)

    def test_wrong_source_manifest_rejected(self):
        self.make_plan()
        manifest = self.plan_dir / "plan.json"
        p = json.loads(manifest.read_text())
        p["source"] = "0" * 40
        manifest.write_text(json.dumps(p))
        with self.assertRaisesRegex(ValueError, "does not belong"):
            self.promote()

    def test_docker_guard_rejects_unpromoted_plan_without_writes(self):
        self.make_plan()
        before = self.refs()
        with self.assertRaisesRegex(ValueError, "not promoted"):
            P.verify_promoted(self.promoter, self.plan_dir, self.source, "develop", self.tag)
        self.assertEqual(self.refs(), before)

    def test_docker_guard_accepts_promoted_plan_without_writes(self):
        self.make_plan()
        self.promote()
        before = self.refs()
        P.verify_promoted(self.promoter, self.plan_dir, self.source, "develop", self.tag)
        self.assertEqual(self.refs(), before)

    def test_docker_guard_rejects_advanced_branch(self):
        self.make_plan()
        self.promote()
        (self.work / "app.txt").write_text("next source\n")
        self.commit("next fix")
        P.git(self.work, "push", "-q", "origin", "HEAD:refs/heads/develop")
        before = self.refs()
        with self.assertRaisesRegex(ValueError, "Branch advanced"):
            P.verify_promoted(self.promoter, self.plan_dir, self.source, "develop", self.tag)
        self.assertEqual(self.refs(), before)

    def test_docker_guard_rejects_changed_tag(self):
        self.make_plan()
        self.promote()
        P.git(self.work, "push", "-q", "origin", "+" + self.source + ":refs/tags/" + self.tag)
        before = self.refs()
        with self.assertRaisesRegex(ValueError, "tag not promoted or changed"):
            P.verify_promoted(self.promoter, self.plan_dir, self.source, "develop", self.tag)
        self.assertEqual(self.refs(), before)

    def test_docker_guard_rejects_wrong_run(self):
        self.make_plan()
        self.promote()
        before = self.refs()
        with self.assertRaisesRegex(ValueError, "does not belong"):
            P.verify_promoted(self.promoter, self.plan_dir, "0" * 40, "develop", self.tag)
        self.assertEqual(self.refs(), before)

    def test_atomic_push_failure_never_publishes_tag(self):
        self.make_plan()
        # A server-side rejection of the branch update must reject both refs.
        hook = self.remote / "hooks" / "update"
        hook.write_text('#!/bin/sh\n[ "$1" != refs/heads/develop ]\n')
        if os.name == "nt":
            self.skipTest("POSIX hook executable semantics")
        hook.chmod(0o755)
        before = self.refs()
        with self.assertRaises(subprocess.CalledProcessError):
            self.promote()
        self.assertEqual(self.refs(), before)


class WorkflowGateTests(unittest.TestCase):
    def setUp(self):
        text = (ROOT / ".github/workflows/build.yml").read_text(encoding="utf-8")
        self.workflow = text
        self.jobs = dict(re.findall(r"^  ([\w-]+):\n((?:(?!^  \w[\w-]*:\s*$).*(?:\n|$))*)", text.split("\njobs:\n", 1)[1], re.M))

    def needs(self, job):
        match = re.search(r"^\s+needs: \[([^\]]+)\]", self.jobs[job], re.M)
        return {v.strip() for v in match.group(1).split(",")} if match else set()

    def test_intel_platform_gate_preserved(self):
        self.assertIn("os: [ubuntu-latest, windows-latest, macos-15-intel]", self.jobs["updater-platform-tests"])
        self.assertNotIn("continue-on-error", self.jobs["updater-platform-tests"])

    def test_builds_independent_of_platform_tests(self):
        self.assertEqual(self.needs("versioning"), {"build-ui", "unit-test"})
        self.assertEqual(self.needs("publish"), {"build-ui", "versioning"})
        self.assertEqual(self.needs("docker-build"), {"unit-test", "versioning"})
        self.assertEqual(self.needs("verify-native-artifacts"), {"publish"})

    def test_native_builds_and_tests_gate_native_publication(self):
        self.assertEqual(self.needs("release"), {"build-ui", "unit-test", "updater-platform-tests", "versioning", "publish", "verify-native-artifacts"})
        self.assertIn("success()", self.jobs["release"])
        self.assertIn("group: reqestra-release-versioning-v2", self.jobs["release"])

    def test_builds_cannot_publish(self):
        self.assertIn("git-push: 'false'", self.jobs["versioning"])
        self.assertIn("skip-git-pull: 'true'", self.jobs["versioning"])
        self.assertIn("push: false", self.jobs["docker-build"])
        self.assertIn("outputs: type=oci", self.jobs["docker-build"])
        for job, text in self.jobs.items():
            if job != "release":
                self.assertNotIn("contents: write", text)
                self.assertNotIn("action-gh-release", text)
            if job != "docker-publish":
                self.assertNotIn("packages: write", text)
                self.assertNotIn("skopeo copy", text)

    def test_verification_precedes_release_side_effects(self):
        release = self.jobs["release"]
        for marker in ("Verify all final release archives", "check-upstream"):
            self.assertLess(release.index(marker), release.index("release-promotion.py promote"))
        self.assertLess(release.index("release-promotion.py promote"), release.index("action-gh-release"))
        self.assertIn("verify-runtime-security.py archive", self.jobs["publish"])
        self.assertIn("verify-runtime-security.py release", self.jobs["verify-native-artifacts"])


    def test_docker_publication_independent_of_native_release_timing(self):
        self.assertEqual(self.needs("docker-publish"), {"docker-build", "release", "versioning"})
        self.assertNotIn("docker-build", self.needs("release"))
        self.assertNotIn("docker-publish", self.needs("release"))
        # Native publication must not depend on Docker indirectly either.
        pending = list(self.needs("release"))
        visited = set()
        while pending:
            job = pending.pop()
            if job in visited:
                continue
            visited.add(job)
            pending.extend(self.needs(job))
        self.assertTrue({"docker-build", "docker-publish"}.isdisjoint(visited))
        self.assertNotIn("docker-oci", self.jobs["release"])
        self.assertIn("group: reqestra-docker-publication-", self.jobs["docker-publish"])
        self.assertNotIn("reqestra-release-versioning-v2", self.jobs["docker-publish"])

    def test_docker_publication_rechecks_integrity_and_promoted_refs(self):
        docker = self.jobs["docker-publish"]
        for marker in ("sha256sum -c", "check-upstream", "verify-promoted"):
            self.assertLess(docker.index(marker), docker.index("skopeo copy"))
        self.assertIn("--all --preserve-digests", docker)
        self.assertEqual(docker.count("verify-promoted"), 2)
        self.assertLess(docker.rindex("verify-promoted"), docker.rindex("skopeo copy"))
        self.assertNotIn("release-promotion.py promote", docker)


if __name__ == "__main__":
    unittest.main()
