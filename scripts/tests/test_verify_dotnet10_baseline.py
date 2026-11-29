"""Regression tests for the static .NET 10 servicing guard (stdlib only)."""
from __future__ import annotations

import importlib.util
import shutil
import tempfile
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
SPEC = importlib.util.spec_from_file_location(
    "dotnet10_baseline", ROOT / "scripts/verify-dotnet10-baseline.py"
)
MODULE = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(MODULE)


class DotnetServicingBaselineTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        self.root = Path(self.temp.name)
        paths = [ROOT / "global.json", ROOT / "src/dockerfile"]
        paths += list((ROOT / "src").glob("*/*.csproj"))
        paths += [ROOT / x for x in MODULE.WORKFLOWS]
        for path in paths:
            dest = self.root / path.relative_to(ROOT)
            dest.parent.mkdir(parents=True, exist_ok=True)
            shutil.copyfile(path, dest)

    def replace(self, rel, old, new):
        p = self.root / rel
        contents = p.read_bytes()
        self.assertIn(old.encode(), contents)
        p.write_bytes(contents.replace(old.encode(), new.encode(), 1))

    def test_known_release_baseline_passes_but_reports_legacy_packages(self):
        errors, notices = MODULE.validate(self.root)
        self.assertFalse(errors, errors)
        self.assertTrue(any("8.0.x" in x for x in notices))

    def test_rejects_reverted_target_framework(self):
        self.replace("src/Ombi/Ombi.csproj", "net10.0", "net8.0")
        errors, _ = MODULE.validate(self.root)
        self.assertTrue(any("unexpected framework" in x for x in errors))

    def test_rejects_pinned_ci_sdk(self):
        self.replace(".github/workflows/pr.yml", "dotnet-version: '10.0.x'", "dotnet-version: '10.0.404'")
        errors, _ = MODULE.validate(self.root)
        self.assertTrue(any("two servicing-track" in x for x in errors))

    def test_rejects_publish_without_self_contained_flag(self):
        self.replace(".github/workflows/build.yml", "--self-contained true", "--self-contained false")
        errors, _ = MODULE.validate(self.root)
        self.assertTrue(any("self-contained release" in x for x in errors))

    def test_rejects_docker_runtime_downgrade(self):
        self.replace("src/dockerfile", "dotnet/aspnet:10.0", "dotnet/aspnet:8.0")
        errors, _ = MODULE.validate(self.root)
        self.assertTrue(any("Docker" in x for x in errors))


if __name__ == "__main__":
    unittest.main()
