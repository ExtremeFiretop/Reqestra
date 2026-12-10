"""#110: guard only the eight direct references flagged by .NET 10 NU1510.

These are the exact project/package pairs observed in the successful v4.72.3
CI Build unit-test and publish logs. Framework-supplied assemblies must not be
retained as redundant direct PackageReference entries. This is a *static* guard;
NuGet restore and the full CI build are the acceptance gates for package graphs.
"""
from __future__ import annotations

import json
import shutil
import tempfile
import unittest
import xml.etree.ElementTree as ET
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]

# One mapping per distinct NU1510 warning; do not extrapolate to other packages.
REDUNDANT = {
    "src/Ombi/Ombi.csproj": (
        "Microsoft.Extensions.Configuration.CommandLine",
        "Microsoft.Extensions.Http",
        "Microsoft.Extensions.Logging.Debug",
        "System.Security.Cryptography.Csp",
    ),
    "src/Ombi.Core/Ombi.Core.csproj": ("System.Diagnostics.Process",),
    "src/Ombi.Schedule/Ombi.Schedule.csproj": ("System.Diagnostics.Process",),
    "src/Ombi.Helpers/Ombi.Helpers.csproj": ("System.Security.Claims",),
    "src/Ombi.HealthChecks/Ombi.HealthChecks.csproj": ("System.Collections",),
}


def removed_reference_errors(root: Path) -> list[str]:
    errors = []
    for relative_path, packages in REDUNDANT.items():
        project = ET.parse(root / relative_path).getroot()
        frameworks = [node.text for node in project.iter() if node.tag in {"TargetFramework", "TargetFrameworks"}]
        if frameworks != ["net10.0"]:
            errors.append(f"{relative_path}: requires single-target net10.0; got {frameworks}")
        present = {node.get("Include") for node in project.iter("PackageReference")}
        for package in packages:
            if package in present:
                errors.append(f"{relative_path}: #110 redundant NU1510 reference returned: {package}")
    return errors


def package_versions(root: Path, relative_path: str) -> dict[str, str]:
    project = ET.parse(root / relative_path).getroot()
    return {node.get("Include"): node.get("Version") for node in project.iter("PackageReference")}


class Nu1510CleanupTests(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.TemporaryDirectory()
        self.addCleanup(self.tmp.cleanup)
        self.root = Path(self.tmp.name)
        for relative_path in REDUNDANT:
            dst = self.root / relative_path
            dst.parent.mkdir(parents=True, exist_ok=True)
            shutil.copyfile(ROOT / relative_path, dst)

    def test_exact_eight_warned_references_are_absent(self):
        self.assertEqual(sum(map(len, REDUNDANT.values())), 8)
        self.assertEqual(removed_reference_errors(self.root), [])

    def test_reintroducing_any_warned_reference_fails(self):
        for relative_path, packages in REDUNDANT.items():
            target = self.root / relative_path
            original = target.read_bytes()
            for package in packages:
                with self.subTest(project=relative_path, package=package):
                    target.write_bytes(original.replace(
                        b"</ItemGroup>",
                        (f'<PackageReference Include="{package}" Version="4.3.0" />\n'
                         '</ItemGroup>').encode(),
                        1,
                    ))
                    errors = removed_reference_errors(self.root)
                    self.assertTrue(any(package in error and relative_path in error for error in errors), errors)
                    target.write_bytes(original)

    def test_retargeting_a_project_requires_new_nuget_review(self):
        target = self.root / "src/Ombi.Core/Ombi.Core.csproj"
        contents = target.read_bytes()
        self.assertIn(b"net10.0", contents)
        target.write_bytes(contents.replace(b"net10.0", b"net8.0", 1))
        self.assertTrue(any("single-target net10.0" in error for error in removed_reference_errors(self.root)))

    def assert_serviced(self, actual: str):
        minimum = json.loads((ROOT / "scripts/dotnet-security-baseline.json").read_text(encoding="utf-8"))["runtime"]
        self.assertRegex(minimum, r"\A10\.0\.[0-9]+\Z")
        self.assertRegex(actual, r"\A10\.0\.[0-9]+\Z")
        self.assertGreaterEqual(int(actual.rsplit(".", 1)[1]), int(minimum.rsplit(".", 1)[1]))

    def test_framework_and_provider_compatibility_references_preserved(self):
        app = package_versions(self.root, "src/Ombi/Ombi.csproj")
        core = package_versions(self.root, "src/Ombi.Core/Ombi.Core.csproj")
        self.assert_serviced(app["Microsoft.AspNetCore.Authentication.JwtBearer"])
        self.assert_serviced(app["Microsoft.AspNetCore.Mvc.NewtonsoftJson"])
        self.assertEqual(app["Pomelo.EntityFrameworkCore.MySql"], "8.0.2")
        self.assertEqual(app["Microsoft.EntityFrameworkCore.Design"], "8.0.5")
        self.assertEqual(core["Microsoft.EntityFrameworkCore.Sqlite"], "8.0.5")

    def test_updater_required_dependencies_remain_serviced(self):
        updater = package_versions(ROOT, "src/Ombi.Updater/Ombi.Updater.csproj")
        self.assert_serviced(updater["System.ServiceProcess.ServiceController"])
        self.assert_serviced(updater["Microsoft.Extensions.Configuration.CommandLine"])
        self.assert_serviced(updater["Microsoft.Extensions.Logging.Debug"])


if __name__ == "__main__":
    unittest.main()
