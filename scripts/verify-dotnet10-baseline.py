#!/usr/bin/env python3
"""Fail closed on accidentally reverting Reqestra's .NET 10 release baseline.

This is deliberately a static guard, not a NuGet support or vulnerability verdict.
EF Core 8/provider 8 dependencies remain temporarily in the project until Pomelo
has an officially supported EF Core 10 release and migration tests are complete.
"""
from __future__ import annotations

import json
import re
import sys
import xml.etree.ElementTree as ET
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
WORKFLOWS = (
    ".github/workflows/build.yml",
    ".github/workflows/pr.yml",
    ".github/workflows/automation-tests.yml",
)


def validate(root: Path = ROOT) -> tuple[list[str], list[str]]:
    errors: list[str] = []
    notices: list[str] = []
    project_files = sorted((root / "src").glob("*/*.csproj"))
    if len(project_files) < 20:
        errors.append(f"Expected >=20 C# projects; found {len(project_files)}")

    try:
        security = json.loads((root / "scripts/dotnet-security-baseline.json").read_text(encoding="utf-8"))
        runtime_floor = security["runtime"]
        sdk_floor = security["sdk"]
        if not re.fullmatch(r"10\.0\.\d+", runtime_floor) or not re.fullmatch(r"10\.0\.\d+", sdk_floor):
            raise ValueError("invalid security baseline")
        minimum_patch = int(runtime_floor.split(".")[-1])
    except (OSError, ValueError, KeyError, TypeError) as ex:
        errors.append(f"Invalid runtime security policy: {ex}")
        return errors, notices

    legacy_packages: list[str] = []
    # #107: the web/auth/serialization stack is on the supported .NET 10 line.
    # The EF Core + Identity EF integration versions intentionally remain at 8.x
    # pending provider compatibility and live migration tests tracked under #108.
    # These checks guard *direct* package references; only NuGet restore/audit can
    # inspect transitive dependency resolution and vulnerability advisories.
    for project in project_files:
        try:
            doc = ET.parse(project).getroot()
        except ET.ParseError as ex:
            errors.append(f"{project.relative_to(root)}: invalid XML ({ex})")
            continue
        frameworks = [e.text for e in doc.iter() if e.tag in ("TargetFramework", "TargetFrameworks")]
        if not frameworks or any(x != "net10.0" for x in frameworks):
            errors.append(f"{project.relative_to(root)}: unexpected framework(s) {frameworks}")
        for package in doc.iter("PackageReference"):
            name, version = package.get("Include", ""), package.get("Version", "")
            if name.startswith(("Microsoft.", "System.")) and version.startswith("8.0."):
                legacy_packages.append(f"{project.relative_to(root)}: {name} {version}")
            if (name.startswith(("Microsoft.AspNetCore.", "Microsoft.Extensions."))
                    and name != "Microsoft.AspNetCore.Identity.EntityFrameworkCore") or name == "System.ServiceProcess.ServiceController":
                match = re.fullmatch(r"10\.0\.(\d+)", version)
                if not match or int(match.group(1)) < minimum_patch:
                    errors.append(f"{project.relative_to(root)}: #107/#112 expected serviced {runtime_floor}+ for {name}, got {version}")
            if name == "System.IdentityModel.Tokens.Jwt":
                match = re.fullmatch(r"8\.(\d+)\.(\d+)", version)
                if not match or (int(match.group(1)), int(match.group(2))) < (23, 0):
                    errors.append(f"{project.relative_to(root)}: #107 expected JWT 8.23.0+ for {name}, got {version}")
            if name == "Newtonsoft.Json":
                match = re.fullmatch(r"13\.0\.(\d+)", version)
                if not match or int(match.group(1)) < 3:
                    errors.append(f"{project.relative_to(root)}: #107 expected Newtonsoft.Json 13.0.3+ for MVC compatibility, got {version}")

    try:
        sdk = json.loads((root / "global.json").read_text(encoding="utf-8-sig"))["sdk"]
        if not re.match(r"^10\.0\.\d+$", sdk["version"]):
            errors.append(f"global.json must select a .NET 10 SDK, got {sdk['version']}")
        if re.fullmatch(r"10\.0\.\d+", sdk["version"]) and int(sdk["version"].split(".")[-1]) < int(sdk_floor.split(".")[-1]):
            errors.append(f"global.json SDK is below approved security baseline {sdk_floor}")
        if sdk.get("rollForward") not in ("latestMinor", "latestFeature"):
            errors.append("global.json must permit serviced .NET 10 SDK roll-forward")
    except (OSError, ValueError, KeyError) as ex:
        errors.append(f"Cannot read global.json SDK policy: {ex}")

    # The release workflow has a third .NET SDK setup for its new native updater
    # Windows/Linux/macOS matrix. Keep the original jobs as a minimum baseline;
    # additions are valid only when every SDK selection remains serviced .NET 10.
    minimum_sdk_steps = {
        ".github/workflows/build.yml": 3,
        ".github/workflows/pr.yml": 2,
        ".github/workflows/automation-tests.yml": 2,
    }
    for rel in WORKFLOWS:
        try:
            source = (root / rel).read_text(encoding="utf-8")
        except OSError as ex:
            errors.append(f"Missing workflow {rel}: {ex}")
            continue
        sdk_steps = re.findall(r"uses:\s*actions/setup-dotnet@[^\s]+", source)
        if len(sdk_steps) < minimum_sdk_steps[rel]:
            errors.append(f"{rel}: expected at least {minimum_sdk_steps[rel]} .NET setup steps, got {len(sdk_steps)}")
        if any(not step.endswith("@v6") for step in sdk_steps):
            errors.append(f"{rel}: .NET setup actions must use v6")
        sdk_versions = re.findall(r"dotnet-version:\s*['\"]?([^'\"\s]+)", source)
        if len(sdk_versions) != len(sdk_steps):
            errors.append(f"{rel}: expected an explicit SDK selection for each of {len(sdk_steps)} setup-dotnet steps, got {sdk_versions}")
        if any(version != "10.0.x" for version in sdk_versions):
            errors.append(f"{rel}: every setup-dotnet step requires servicing-track .NET 10 SDK 10.0.x")
        if "actions/checkout@v2" in source:
            errors.append(f"{rel}: obsolete checkout@v2")

    workflow = (root / WORKFLOWS[0]).read_text(encoding="utf-8")
    # #109: do not reinstall out-of-support .NET 5 or the recursive project-rewriter.
    if re.search(r"dotnet-version:\s*['\"]?5\.0", workflow):
        errors.append("#109: release workflow must not install the .NET 5 SDK")
    if "dotnet-setversion" in workflow or re.search(r"\bsetversion\s+-r\b", workflow):
        errors.append("#109: obsolete dotnet-setversion release tooling remains")
    for requirement in ("Prepare Release Version Metadata", "prepare-release-version.py",
                        "Verify Release Version Metadata", "verify-release-metadata.py"):
        if requirement not in workflow:
            errors.append(f"#109: missing release versioning component {requirement}")
    publishes = [line.strip() for line in workflow.splitlines()
                 if line.strip().startswith("run: dotnet publish ")]
    app = [line for line in publishes if "publish Ombi.csproj " in line]
    updater = [line for line in publishes
               if "publish -c Release -r " in line and "/updater" in line]
    for label, commands in (("application", app), ("updater", updater)):
        if len(commands) != 1:
            errors.append(f"Expected exactly one {label} release publish command")
            continue
        command = commands[0]
        for flag in ('"-p:SemVer=${RELEASE_SEMVER}"', '"-p:FullVer=${RELEASE_FULLVER}"',
                     '"-p:Version=${RELEASE_FULLVER}"',
                     '"-p:AssemblyVersion=${RELEASE_ASSEMBLY_VERSION}"',
                     '"-p:FileVersion=${RELEASE_ASSEMBLY_VERSION}"'):
            if flag not in command:
                errors.append(f"#109: {label} missing explicit version property {flag}")
        for flag in ("--self-contained true", "-p:PublishSingleFile=true", "-r ${{ matrix.os }}"):
            if flag not in command:
                errors.append(f"{label}: missing self-contained release flag {flag}")
    if "Verify Packaged Updater" not in workflow:
        errors.append("Missing packaged updater verification step")

    docker = (root / "src/dockerfile").read_text(encoding="utf-8")
    for image in ("mcr.microsoft.com/dotnet/sdk:10.0", "mcr.microsoft.com/dotnet/aspnet:10.0"):
        if image not in docker:
            errors.append(f"Docker must use supported .NET 10 image family: {image}")

    if legacy_packages:
        notices.append(f"Deferred: {len(legacy_packages)} Microsoft/System package references remain at 8.0.x")
        notices.extend(f"  {s}" for s in legacy_packages)
    return errors, notices


def main() -> int:
    errors, notices = validate()
    for line in notices:
        print(f"NOTICE: {line}")
    if errors:
        for line in errors:
            print(f"ERROR: {line}", file=sys.stderr)
        return 1
    print("PASS: .NET 10 targets, serviced ASP.NET Core packages, CI SDKs and self-contained releases")
    return 0


if __name__ == "__main__":
    sys.exit(main())
