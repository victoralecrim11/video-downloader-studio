#!/usr/bin/env python3
"""Derive a deterministic patch version from main's first-parent history."""
import argparse
import pathlib
import re
import subprocess

ROOT = pathlib.Path(__file__).resolve().parent.parent
ANCHOR = "3c8530a945bda5c6bc8b19ccdcd64d459f24e155"
BASE = (1, 1, 1)
PROJECTS = ("Directory.Build.props", "src/CourseDownloader.Desktop/CourseDownloader.Desktop.csproj",
            "src/CourseDownloader.Avalonia/CourseDownloader.Avalonia.csproj")
# Commits from changelog.yml only record a version that is already published.
CHANGELOG_COMMIT = "^Changelog-Release: "
PATTERN = re.compile(r"(<(?:Version|AppVersion)>)([0-9]+\.[0-9]+\.[0-9]+)(</(?:Version|AppVersion)>)")

def version_for(history, anchor=ANCHOR, base=BASE):
    if anchor not in history:
        raise ValueError("Release anchor missing from first-parent history; fetch full main history")
    distance = history.index(anchor)
    # The first automation merge is the initial 1.1.1 release.
    patch = base[2] + max(0, distance - 1)
    if patch > 65534:
        raise ValueError("Patch exceeds assembly version range; establish a new version epoch")
    return f"{base[0]}.{base[1]}.{patch}"

def release_history(root=ROOT):
    return subprocess.check_output(
        ["git", "-C", str(root), "rev-list", "--first-parent", "--invert-grep", f"--grep={CHANGELOG_COMMIT}", "HEAD"],
        text=True).splitlines()

def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--apply", action="store_true")
    args = parser.parse_args()
    version = version_for(release_history())
    if args.apply:
        projects = []
        for path in PROJECTS:
            file = ROOT / path
            content = file.read_text(encoding="utf-8")
            matches = PATTERN.findall(content)
            if len(matches) != 1:
                raise ValueError(f"Expected one numeric Version in {path}")
            if matches[0][1] not in (".".join(map(str, BASE)), version):
                raise ValueError(f"Unexpected version baseline in {path}; review release epoch")
            projects.append((file, PATTERN.sub(lambda m: m[1] + version + m[3], content)))
        for file, content in projects:
            file.write_text(content, encoding="utf-8")
    print(version)

if __name__ == "__main__":
    main()
