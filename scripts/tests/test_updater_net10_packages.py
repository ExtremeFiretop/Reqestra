"""Prevent restoring .NET 8 Microsoft package references in the standalone updater."""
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
    def test_updater_targets_dotnet_10_with_serviced_microsoft_packages(self):
        root = ET.parse(UPDATER).getroot()
        self.assertEqual(root.findtext(".//TargetFramework"), "net10.0")
        versions = {item.get("Include"): item.get("Version")
                    for item in root.iter("PackageReference")}
        self.assertTrue(EXPECTED.issubset(versions), EXPECTED - versions.keys())
        for package in EXPECTED:
            with self.subTest(package=package):
                self.assertEqual(versions[package], "10.0.15")
        # Other direct dependencies are intentionally not moved in this
        # isolated patch. EF Core remains a separate provider migration.
        self.assertFalse(any(name.startswith("Microsoft.EntityFrameworkCore") for name in versions))


if __name__ == "__main__":
    unittest.main()
