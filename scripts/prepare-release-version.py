#!/usr/bin/env python3
"""Prepare #109 release metadata using only Python and native .NET SDK properties.

GitHub publish jobs check out the triggering revision, not necessarily the version
commit created by the preceding versioning job. The generated release version is
authoritative; update this job's local version.json before publishing, but do
not commit it. Export validated MSBuild properties through GITHUB_ENV.
"""
from __future__ import annotations

import argparse
import json
import re
from dataclasses import dataclass
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
RELEASE_PATTERN = re.compile(
    r"^(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)"
    r"(?:-([0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*))?"
    r"(?:\+([0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*))?$"
)


@dataclass(frozen=True)
class ReleaseVersion:
    full: str
    semver: str
    assembly: str


def parse_version(value: str) -> ReleaseVersion:
    match = RELEASE_PATTERN.fullmatch(value)
    if not match:
        raise ValueError(f"Invalid release version: {value!r}")
    parts = [int(s) for s in match.group(1, 2, 3)]
    # The CLR assembly version components must be UInt16-safe.
    if any(part > 65534 for part in parts):
        raise ValueError("Assembly version components must be 0–65534")
    prerelease = match.group(4)
    if prerelease and any(x.isdigit() and len(x) > 1 and x.startswith("0")
                          for x in prerelease.split(".")):
        raise ValueError("Numeric prerelease identifiers cannot have leading zeros")
    core = ".".join(str(p) for p in parts)
    return ReleaseVersion(full=value, semver=core, assembly=f"{core}.0")


def prepare_release(version: str, version_file: Path, github_env: Path) -> ReleaseVersion:
    parsed = parse_version(version)
    if not version_file.is_file():
        raise FileNotFoundError(f"Missing version.json: {version_file}")
    data = json.loads(version_file.read_text(encoding="utf-8-sig"))
    if not isinstance(data, dict) or not isinstance(data.get("version"), str):
        raise ValueError("version.json must contain a string 'version' field")
    previous = data["version"]
    data["version"] = parsed.full
    version_file.write_text(json.dumps(data, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")
    # Values are strictly single-line semver strings, never arbitrary workflow expressions.
    with github_env.open("a", encoding="utf-8") as env:
        env.write(f"RELEASE_SEMVER={parsed.semver}\n")
        env.write(f"RELEASE_FULLVER={parsed.full}\n")
        env.write(f"RELEASE_ASSEMBLY_VERSION={parsed.assembly}\n")
    print(f"Prepared release {parsed.full} (assembly {parsed.assembly}); "
          f"workspace version.json was {previous} (no source commit)")
    return parsed


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--version", required=True)
    parser.add_argument("--version-file", type=Path, default=ROOT / "version.json")
    parser.add_argument("--github-env", type=Path, required=True)
    args = parser.parse_args()
    try:
        prepare_release(args.version, args.version_file, args.github_env)
    except (ValueError, OSError, json.JSONDecodeError) as ex:
        parser.exit(1, f"ERROR: #109 release version preparation failed: {ex}\n")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
