"""#109: standard-library regression checks for tool-free .NET 10 release metadata."""
from __future__ import annotations

import importlib.util
import json
import tempfile
import unittest
from pathlib import Path
import sys

ROOT = Path(__file__).resolve().parents[2]


def load_module(alias: str, filename: str):
    spec = importlib.util.spec_from_file_location(alias, ROOT / "scripts" / filename)
    module = importlib.util.module_from_spec(spec)
    sys.modules[spec.name] = module
    spec.loader.exec_module(module)
    return module


PREPARE = load_module("reqestra_version_prep_test", "prepare-release-version.py")
VERIFY = load_module("reqestra_version_verify_test", "verify-release-metadata.py")


class ReleaseVersionTests(unittest.TestCase):
    def test_supported_semver_and_prerelease_separate_assembly_number(self):
        for value, semver, assembly in (
            ("4.72.4", "4.72.4", "4.72.4.0"),
            ("4.73.0-rc.1", "4.73.0", "4.73.0.0"),
            ("4.73.0+build.5", "4.73.0", "4.73.0.0"),
        ):
            with self.subTest(value=value):
                parsed = PREPARE.parse_version(value)
                self.assertEqual((parsed.full, parsed.semver, parsed.assembly),
                                 (value, semver, assembly))

    def test_rejects_bad_or_unsafe_versions(self):
        for value in ("", "4.72", "v4.72.4", "4.72.4; echo danger", "4.72.4\nEVIL=1",
                      "4.72.4-rc..1", "04.72.4", "4.72.4-01", "65535.1.1",
                      "4.72.4 ", "4.72.4+bad space"):
            with self.subTest(value=value), self.assertRaises(ValueError):
                PREPARE.parse_version(value)

    def test_prepare_replaces_stale_workspace_version_and_exports_msbuild_props(self):
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            version_file, env = root / "version.json", root / "github-env.txt"
            version_file.write_text('{"version": "4.72.3", "channel": "develop"}\n')
            result = PREPARE.prepare_release("4.72.4", version_file, env)
            self.assertEqual(result.assembly, "4.72.4.0")
            self.assertEqual(json.loads(version_file.read_text()),
                             {"version": "4.72.4", "channel": "develop"})
            self.assertEqual(env.read_text(),
                             "RELEASE_SEMVER=4.72.4\nRELEASE_FULLVER=4.72.4\n"
                             "RELEASE_ASSEMBLY_VERSION=4.72.4.0\n")

    def test_invalid_input_does_not_write_version_or_env(self):
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            version_file, env = root / "version.json", root / "env.txt"
            version_file.write_text('{"version": "4.72.3"}\n')
            with self.assertRaises(ValueError):
                PREPARE.prepare_release('4.72.4\nHACK=1', version_file, env)
            self.assertEqual(json.loads(version_file.read_text())["version"], "4.72.3")
            self.assertFalse(env.exists())

    def test_missing_version_json_fails_closed(self):
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            with self.assertRaises(FileNotFoundError):
                PREPARE.prepare_release("4.72.4", root / "version.json", root / "env")

    def mock_publish_tree(self, root: Path, rid: str, version="4.72.4"):
        suffix = '.exe' if rid.startswith('win-') else ''
        for location, base in (
            (root / 'src/Ombi'/rid, 'Ombi'),
            (root / 'src/Ombi'/rid/'updater', 'Ombi.Updater'),
        ):
            location.mkdir(parents=True, exist_ok=True)
            (location / (base + suffix)).write_text('dummy executable')
        for project, basename in (('Ombi', 'Ombi'), ('Ombi.Updater', 'Ombi.Updater')):
            obj = root/'src'/project/'obj'/'Release'/'net10.0'/rid
            obj.mkdir(parents=True, exist_ok=True)
            (obj / f'{basename}.AssemblyInfo.cs').write_text(
                f'[assembly: System.Reflection.AssemblyVersionAttribute("4.72.4.0")]\n'
                f'[assembly: System.Reflection.AssemblyFileVersionAttribute("4.72.4.0")]\n'
                f'[assembly: System.Reflection.AssemblyInformationalVersionAttribute("{version}+sha123")]\n')
        (root/'src/Ombi'/rid/'version.json').write_text(json.dumps({'version':version}))

    def test_validates_both_assembly_attributes_and_published_version(self):
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            for rid in ('win-x64', 'linux-arm64'):
                self.mock_publish_tree(root, rid)
                self.assertEqual(VERIFY.verify(root, rid, '4.72.4'), [])

    def test_rejects_wrong_updater_stamp_or_stale_version_json(self):
        with tempfile.TemporaryDirectory() as temp:
            root, rid = Path(temp), 'win-x64'
            self.mock_publish_tree(root, rid)
            updater = root/'src/Ombi.Updater/obj/Release/net10.0/win-x64/Ombi.Updater.AssemblyInfo.cs'
            updater.write_text(updater.read_text().replace('4.72.4.0', '3.0.0.0', 1))
            version = root/'src/Ombi/win-x64/version.json'
            version.write_text('{"version":"4.72.3"}')
            errors = VERIFY.verify(root, rid, '4.72.4')
            self.assertTrue(any('updater' in s and 'AssemblyVersion' in s for s in errors), errors)
            self.assertTrue(any('Published version.json' in s for s in errors), errors)

    def test_rejects_missing_published_binary(self):
        with tempfile.TemporaryDirectory() as temp:
            root, rid = Path(temp), 'win-x86'
            self.mock_publish_tree(root, rid)
            (root/'src/Ombi'/rid/'updater/Ombi.Updater.exe').unlink()
            errors = VERIFY.verify(root, rid, '4.72.4')
            self.assertTrue(any('Missing updater executable' in s for s in errors), errors)


if __name__ == '__main__':
    unittest.main()
