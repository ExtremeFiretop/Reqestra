#!/usr/bin/env python3
"""Fail if #109 release publish output/assembly version metadata is inconsistent."""
from __future__ import annotations

import argparse
import json
import re
from pathlib import Path

# Import the same validator without duplicating the semver contract.
import importlib.util

ROOT = Path(__file__).resolve().parents[1]
_spec = importlib.util.spec_from_file_location("reqestra_release_version", ROOT / "scripts/prepare-release-version.py")
_module = importlib.util.module_from_spec(_spec)
import sys
sys.modules[_spec.name] = _module
_spec.loader.exec_module(_module)
parse_version = _module.parse_version


def verify(root: Path, rid: str, release: str) -> list[str]:
    version = parse_version(release)
    errors: list[str] = []
    if rid not in {"win-x64", "win-x86", "linux-x64", "linux-arm", "linux-arm64", "osx-x64"}:
        return [f"Unsupported release RID: {rid}"]

    app = root / "src/Ombi"
    updater = root / "src/Ombi.Updater"
    suffix = ".exe" if rid.startswith("win-") else ""
    for label, file in (
        ("application executable", app / rid / ("Ombi" + suffix)),
        ("updater executable", app / rid / "updater" / ("Ombi.Updater" + suffix)),
    ):
        if not file.is_file():
            errors.append(f"Missing {label}: {file}")

    for label, directory, name in (("application", app, "Ombi"),
                                   ("updater", updater, "Ombi.Updater")):
        assembly_info = directory / "obj" / "Release" / "net10.0" / rid / f"{name}.AssemblyInfo.cs"
        if not assembly_info.is_file():
            errors.append(f"Missing {label} compiled AssemblyInfo: {assembly_info}")
            continue
        content = assembly_info.read_text(encoding="utf-8-sig")
        for attribute in ("AssemblyVersion", "AssemblyFileVersion"):
            needle = f'{attribute}Attribute("{version.assembly}")'
            if needle not in content:
                errors.append(f"{label}: expected {needle} in {assembly_info}")
        # SourceLink may append +<commit> to the informational version.
        informational = re.search(r'AssemblyInformationalVersionAttribute\("([^"]+)"\)', content)
        if not informational or not (informational.group(1) == version.full or
                                      informational.group(1).startswith(version.full + "+")):
            errors.append(f"{label}: informational version does not begin with {version.full}")

    version_file = app / rid / "version.json"
    if not version_file.is_file():
        errors.append(f"Missing published version.json: {version_file}")
    else:
        try:
            actual = json.loads(version_file.read_text(encoding="utf-8-sig")).get("version")
            if actual != version.full:
                errors.append(f"Published version.json expected {version.full}, got {actual!r}")
        except (ValueError, OSError) as ex:
            errors.append(f"Invalid published version.json: {ex}")
    return errors


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--rid", required=True)
    parser.add_argument("--version", required=True)
    parser.add_argument("--root", type=Path, default=ROOT)
    args = parser.parse_args()
    try:
        failures = verify(args.root, args.rid, args.version)
    except ValueError as ex:
        parser.exit(1, f"ERROR: {ex}\n")
    if failures:
        for message in failures:
            print("ERROR:", message)
        return 1
    print(f"PASS: {args.rid} application/updater assemblies and release metadata match {args.version}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
