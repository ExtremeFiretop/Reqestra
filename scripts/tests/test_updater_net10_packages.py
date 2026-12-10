"""Prevent restoring .NET 8 Microsoft package references in the standalone updater."""
import json
import unittest
import xml.etree.ElementTree as ET
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
UPDATER = ROOT / "src/Ombi.Updater/Ombi.Updater.csproj"
EXPECTED = {
    "Microsoft.Extensions.Configuration",
    "Microsoft.Extensions.Configuration.Abstractions",
    "Microsoft.Extensions.Configuration.CommandLine",
    "Microsoft.Extensions.Configuration.FileExtensions",
    "Microsoft.Extensions.DependencyInjection",
    "Microsoft.Extensions.Logging",
    "Microsoft.Extensions.Logging.Console",
    "Microsoft.Extensions.Logging.Debug",
    "System.ServiceProcess.ServiceController",
}


class UpdaterNet10PackageTests(unittest.TestCase):
    def assert_serviced(self, actual: str):
        minimum = json.loads((ROOT / "scripts/dotnet-security-baseline.json").read_text(encoding="utf-8"))["runtime"]
        self.assertRegex(minimum, r"\A10\.0\.[0-9]+\Z")
        self.assertRegex(actual, r"\A10\.0\.[0-9]+\Z")
        self.assertGreaterEqual(int(actual.rsplit(".", 1)[1]), int(minimum.rsplit(".", 1)[1]))

    def test_accepts_policy_floor_and_newer_stable_servicing(self):
        minimum = json.loads((ROOT / "scripts/dotnet-security-baseline.json").read_text(encoding="utf-8"))["runtime"]
        patch = int(minimum.rsplit(".", 1)[1])
        for candidate in (minimum, f"10.0.{patch + 1}", f"10.0.{patch + 100}"):
            with self.subTest(candidate=candidate):
                self.assert_serviced(candidate)

    def test_rejects_stale_prerelease_and_wrong_framework_versions(self):
        minimum = json.loads((ROOT / "scripts/dotnet-security-baseline.json").read_text(encoding="utf-8"))["runtime"]
        patch = int(minimum.rsplit(".", 1)[1])
        for candidate in (f"10.0.{patch - 1}", minimum + "-rc.1", "8.0.999", "11.0.0", "invalid"):
            with self.subTest(candidate=candidate), self.assertRaises(AssertionError):
                self.assert_serviced(candidate)

    def test_updater_targets_dotnet_10_with_serviced_microsoft_packages(self):
        root = ET.parse(UPDATER).getroot()
        self.assertEqual(root.findtext(".//TargetFramework"), "net10.0")
        versions = {item.get("Include"): item.get("Version")
                    for item in root.iter("PackageReference")}
        self.assertTrue(EXPECTED.issubset(versions), EXPECTED - versions.keys())
        for package in EXPECTED:
            with self.subTest(package=package):
                self.assert_serviced(versions[package])
        # Other direct dependencies are intentionally not moved in this
        # isolated patch. EF Core remains a separate provider migration.
        self.assertFalse(any(name.startswith("Microsoft.EntityFrameworkCore") for name in versions))


if __name__ == "__main__":
    unittest.main()
