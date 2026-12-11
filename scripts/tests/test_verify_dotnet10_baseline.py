"""Regression tests for the static .NET 10 servicing guard (stdlib only)."""
from __future__ import annotations

import importlib.util
import shutil
import tempfile
import unittest
import xml.etree.ElementTree as ET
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
        paths = [ROOT / "global.json", ROOT / "src/dockerfile", ROOT / "scripts/dotnet-security-baseline.json"]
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

    def test_rejects_legacy_web_authentication_package(self):
        # Modify the named reference rather than assuming a fixed monthly patch.
        project = self.root / "src/Ombi/Ombi.csproj"
        tree = ET.parse(project)
        refs = [ref for ref in tree.iter("PackageReference")
                if ref.get("Include") == "Microsoft.AspNetCore.Authentication.JwtBearer"]
        self.assertEqual(len(refs), 1)
        refs[0].set("Version", "8.0.5")
        tree.write(project, encoding="utf-8")
        errors, _ = MODULE.validate(self.root)
        self.assertTrue(any("#107" in x and "JwtBearer" in x for x in errors), errors)

    def test_rejects_legacy_jwt_dependency(self):
        self.replace("src/Ombi.Api.External/Ombi.Api.External.csproj", 'System.IdentityModel.Tokens.Jwt" Version="8.23.0"', 'System.IdentityModel.Tokens.Jwt" Version="7.1.2"')
        errors, _ = MODULE.validate(self.root)
        self.assertTrue(any("#107" in x and "System.IdentityModel.Tokens.Jwt" in x for x in errors), errors)

    def test_rejects_legacy_newtonsoft_reference(self):
        self.replace("src/Ombi.Api/Ombi.Api.csproj", 'Newtonsoft.Json" Version="13.0.3"', 'Newtonsoft.Json" Version="13.0.1"')
        errors, _ = MODULE.validate(self.root)
        self.assertTrue(any("#107" in x and "Newtonsoft.Json" in x for x in errors), errors)

    def test_preserves_identity_ef_stack_for_item_108(self):
        errors, notices = MODULE.validate(self.root)
        self.assertFalse(errors, errors)
        self.assertTrue(any("Microsoft.AspNetCore.Identity.EntityFrameworkCore 8.0.5" in x for x in notices))

    def test_rejects_reverted_target_framework(self):
        self.replace("src/Ombi/Ombi.csproj", "net10.0", "net8.0")
        errors, _ = MODULE.validate(self.root)
        self.assertTrue(any("unexpected framework" in x for x in errors))

    def test_rejects_pinned_ci_sdk(self):
        self.replace(".github/workflows/pr.yml", "dotnet-version: '10.0.x'", "dotnet-version: '10.0.404'")
        errors, _ = MODULE.validate(self.root)
        self.assertTrue(any("servicing-track" in x for x in errors))

    def test_accepts_additional_serviced_dotnet_runner(self):
        # A future runner must not require another hard-coded total-count edit.
        workflow = self.root / ".github/workflows/build.yml"
        workflow.write_text(workflow.read_text() + """
  future-updater-platform-test:
    runs-on: ubuntu-latest
    steps:
      - uses: actions/setup-dotnet@v6
        with:
          dotnet-version: '10.0.x'
""", encoding="utf-8")
        errors, _ = MODULE.validate(self.root)
        self.assertFalse(errors, errors)

    def test_rejects_updater_sdk_step_without_version(self):
        workflow = self.root / ".github/workflows/build.yml"
        workflow.write_text(workflow.read_text() + """
  unconfigured-updater-test:
    runs-on: ubuntu-latest
    steps:
      - uses: actions/setup-dotnet@v6
""", encoding="utf-8")
        errors, _ = MODULE.validate(self.root)
        self.assertTrue(any("explicit SDK selection" in error for error in errors), errors)

    def test_rejects_reintroduced_net5_sdk(self):
        self.replace(".github/workflows/build.yml", "dotnet-version: '10.0.x'", "dotnet-version: '5.0.x'")
        errors, _ = MODULE.validate(self.root)
        self.assertTrue(any("#109" in x or "servicing-track" in x for x in errors), errors)

    def test_rejects_removal_of_explicit_version_stamping(self):
        self.replace(".github/workflows/build.yml", '"-p:FullVer=${RELEASE_FULLVER}"', '"-p:NotFullVer=${RELEASE_FULLVER}"')
        errors, _ = MODULE.validate(self.root)
        self.assertTrue(any("#109" in x and "FullVer" in x for x in errors), errors)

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
