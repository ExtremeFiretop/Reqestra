#!/usr/bin/env python3
"""Transfer a local release commit/tag from a read-only build plan to gated publication.

The build and test jobs use GITHUB_SHA. Only generated release metadata may
change in the proposed commit. Never push a stale plan or replace an existing tag.
"""
from __future__ import annotations

import argparse
import json
import re
import subprocess
from pathlib import Path

GENERATED = {"CHANGELOG.md", "version.json"}
TAG = re.compile(r"v(\d+)\.(\d+)\.(\d+)")
SHA = re.compile(r"[0-9a-f]{40}")
BRANCHES = {"develop", "master"}


def git(root, *args):
    return subprocess.check_output(["git", *args], cwd=root, text=True).strip()


def check(condition, message):
    if not condition:
        raise ValueError(message)


def latest_tag(refs):
    tags = [(tuple(map(int, m.groups())), name, oid)
            for name, oid in refs.items()
            if (m := TAG.fullmatch(name.removeprefix("refs/tags/")))
            and name.startswith("refs/tags/")]
    if not tags:
        return None
    _, name, oid = max(tags)
    return [name, oid]


def local_refs(root):
    return dict(line.split(" ", 1)[::-1] for line in
                git(root, "for-each-ref", "--format=%(objectname) %(refname)",
                    "refs/tags").splitlines())


def remote_refs(root):
    return dict(line.split("\t", 1)[::-1] for line in
                git(root, "ls-remote", "--refs", "origin").splitlines())


def validate_identity(source, branch, tag):
    check(SHA.fullmatch(source), "Invalid source commit")
    check(branch in BRANCHES, "Only develop/master may be released")
    check(TAG.fullmatch(tag), "Invalid semantic release tag")


def validate_commit(root, source, commit, tag):
    check(SHA.fullmatch(commit), "Invalid planned commit")
    check(commit != source, "Expected a generated release commit")
    subprocess.run(["git", "merge-base", "--is-ancestor", source, commit],
                   cwd=root, check=True)
    changed = set(git(root, "diff", "--name-only", "--no-renames", "-z", source, commit).split("\0")) - {""}
    check(changed <= GENERATED,
          "Release plan changes source that was not built/tested: " + repr(changed - GENERATED))
    document = json.loads(git(root, "show", f"{commit}:version.json"))
    check(document["version"] == tag[1:], "Planned version.json/tag mismatch")


def plan(root, output, source, branch, tag, prior_tag):
    validate_identity(source, branch, tag)
    ref = f"refs/tags/{tag}"
    commit = git(root, "rev-parse", f"{ref}^{{commit}}")
    check(commit == git(root, "rev-parse", "HEAD"), "Release tag is not at planned HEAD")
    validate_commit(root, source, commit, tag)
    refs = local_refs(root)
    tag_object = refs.pop(ref)
    previous = latest_tag(refs)
    check((previous[0] if previous else "") == (f"refs/tags/{prior_tag}" if prior_tag else ""),
          "Semantic tag baseline changed during planning")
    if previous:
        check(tuple(map(int, TAG.fullmatch(tag).groups())) >
              tuple(map(int, TAG.fullmatch(previous[0].removeprefix("refs/tags/")).groups())),
              "Planned release must be newer than previous tag")
    output.mkdir(parents=True, exist_ok=True)
    git(root, "bundle", "create", str(output / "release.bundle"), ref, f"^{source}")
    manifest = {"source": source, "branch": branch, "tag": tag, "commit": commit,
                "tag_object": tag_object, "previous_tag": previous}
    (output / "plan.json").write_text(json.dumps(manifest, indent=2) + "\n", encoding="utf-8")
    print(f"PASS: local release plan {tag} at {commit}; no remote write")


def promote(root, directory, source, branch, tag):
    validate_identity(source, branch, tag)
    p = json.loads((directory / "plan.json").read_text(encoding="utf-8"))
    check((p["source"], p["branch"], p["tag"]) == (source, branch, tag),
          "Release plan does not belong to this run")
    ref, branch_ref = f"refs/tags/{tag}", f"refs/heads/{branch}"
    refs = remote_refs(root)
    # An exact retry is safe; never move a tag or overwrite a newer branch.
    retry = refs.get(branch_ref) == p["commit"] and refs.get(ref) == p["tag_object"]
    if not retry:
        check(refs.get(branch_ref) == source, "Branch advanced; start a new build")
        check(ref not in refs, "Release tag already exists; start a new build")
        check(latest_tag(refs) == p["previous_tag"], "Release tag baseline advanced; start a new build")
    else:
        check(latest_tag(refs) == [ref, p["tag_object"]], "Newer release exists; refuse stale retry")
    bundle = directory / "release.bundle"
    git(root, "bundle", "verify", str(bundle))
    git(root, "fetch", "--no-tags", str(bundle), f"{ref}:{ref}")
    check(git(root, "rev-parse", ref) == p["tag_object"], "Tag object mismatch")
    check(git(root, "rev-parse", f"{ref}^{{commit}}") == p["commit"], "Commit mismatch")
    validate_commit(root, source, p["commit"], tag)
    if not retry:
        # Explicit leases plus the ancestry check forbid rewinding a branch or
        # replacing a tag. GitHub applies the two ref updates atomically.
        git(root, "push", "--atomic", f"--force-with-lease={branch_ref}:{source}",
            f"--force-with-lease={ref}:", "origin", f"{p['commit']}:{branch_ref}", f"{ref}:{ref}")
    print(f"PASS: release {tag} published to Git refs" + (" (exact retry)" if retry else ""))



def verify_promoted(root, directory, source, branch, tag):
    """Read-only guard for a delayed Docker publisher; never promote Git refs."""
    validate_identity(source, branch, tag)
    p = json.loads((directory / "plan.json").read_text(encoding="utf-8"))
    check((p["source"], p["branch"], p["tag"]) == (source, branch, tag),
          "Release plan does not belong to this run")
    check(SHA.fullmatch(p["commit"]) and SHA.fullmatch(p["tag_object"]),
          "Invalid planned release object")
    refs = remote_refs(root)
    check(refs.get(f"refs/tags/{tag}") == p["tag_object"],
          "Native release tag not promoted or changed; refuse Docker publication")
    check(refs.get(f"refs/heads/{branch}") == p["commit"],
          "Branch advanced since native release; refuse stale Docker publication")
    print(f"PASS: native release {tag} is still current on {branch}; no remote write")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("mode", choices=("plan", "promote", "verify-promoted"))
    parser.add_argument("--directory", type=Path, required=True)
    parser.add_argument("--source", required=True)
    parser.add_argument("--branch", required=True)
    parser.add_argument("--tag", required=True)
    parser.add_argument("--previous-tag", default="")
    args = parser.parse_args()
    try:
        root = Path(__file__).resolve().parents[1]
        if args.mode == "plan":
            plan(root, args.directory.resolve(), args.source, args.branch, args.tag, args.previous_tag)
        elif args.mode == "promote":
            promote(root, args.directory.resolve(), args.source, args.branch, args.tag)
        else:
            verify_promoted(root, args.directory.resolve(), args.source, args.branch, args.tag)
    except (ValueError, KeyError, OSError, subprocess.CalledProcessError) as exc:
        parser.exit(1, f"ERROR: {exc}\n")


if __name__ == "__main__":
    main()
