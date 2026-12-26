#!/usr/bin/env python3
"""Fingerprint exact restored dependency evidence and distribution policy.
A fingerprint is not an approval; the maintainer must review the evidence.

.NET runtime packs (and ILLink) follow the patch the CI runner restores, so a
servicing update from Microsoft (10.0.15 -> 10.0.16) would otherwise require a
new approval on every build. For those packs only, the fingerprint keeps the
major.minor version and their license/notice texts, and ignores the patch
number and the volatile package.nuspec (version and commit). A new package,
a new major/minor, a different license or a changed notice still changes it.
"""
import argparse
import hashlib
import json
import pathlib
import re

RUNTIME_PACK = re.compile(
    r"^microsoft\.(netcore|aspnetcore|windowsdesktop)\.app\.(runtime\.[a-z0-9-]+|ref)$"
    r"|^microsoft\.net\.illink\.tasks$")
PATCH = re.compile(r"^([0-9]+\.[0-9]+)\.[0-9]+$")

def stable_version(package, version):
    match = PATCH.match(version)
    return match[1] if match and RUNTIME_PACK.match(package.lower()) else version

def evidence_entries(directory):
    """Yield (relative name, bytes) with runtime-pack patch versions folded."""
    inventory = json.loads((directory / "inventory.json").read_text(encoding="utf-8"))
    for record in inventory if isinstance(inventory, list) else []:
        if isinstance(record, dict) and isinstance(record.get("package"), str) and isinstance(record.get("version"), str):
            record["version"] = stable_version(record["package"], record["version"])
    yield "inventory.json", json.dumps(inventory, sort_keys=True, ensure_ascii=False).encode("utf-8")
    entries = {}
    for file in sorted(directory.rglob("*")):
        if not file.is_file() or file.name == "inventory.json" and file.parent == directory:
            continue
        parts = list(file.relative_to(directory).parts)
        if len(parts) >= 3 and RUNTIME_PACK.match(parts[0].lower()):
            parts[1] = stable_version(parts[0], parts[1])
            if file.name.lower() == "package.nuspec":
                continue
        name = "/".join(parts)
        if name in entries:
            raise ValueError(f"Two restored versions fold into {name}; review the evidence")
        entries[name] = file.read_bytes()
    yield from sorted(entries.items())

ROOT = pathlib.Path(__file__).resolve().parent.parent
POLICY = (
    "LICENSE", "Directory.Build.props", "docs/THIRD-PARTY.md", "docs/licenses",
    "scripts/release-license-fingerprint.py", ".github/workflows/prepare-release.yml",
    "scripts/collect-license-evidence.py", "scripts/publish-linux.sh",
    "scripts/publish-single-file.ps1", "scripts/publish-portable.ps1",
    "scripts/package-linux.sh", "scripts/package-fedora.sh", "scripts/package-firefox-extension.py", "scripts/build-linux-repositories.sh", "scripts/fetch-stable-linux-assets.sh", "packaging/linux",
    ".github/workflows/course-studio-ci.yml",
    ".github/workflows/course-studio-linux.yml",
    "src/CourseDownloader.Desktop/CourseDownloader.Desktop.csproj",
    "src/CourseDownloader.Avalonia/CourseDownloader.Avalonia.csproj",
    "src/CourseDownloader.Core/CourseDownloader.Core.csproj",
)

def fingerprint(windows, linux):
    digest = hashlib.sha256()
    def add(name, content):
        digest.update(name.encode("utf-8") + b"\0")
        digest.update(hashlib.sha256(content).digest())
    for platform, directory in (("windows", windows), ("linux", linux)):
        if not (directory / "inventory.json").is_file():
            raise ValueError(f"Missing {platform} inventory")
        for name, content in evidence_entries(directory):
            add(platform + "/" + name, content)
    for name in POLICY:
        root = ROOT / name
        if not root.exists():
            raise ValueError(f"Missing policy input: {name}")
        for file in sorted(root.rglob("*")) if root.is_dir() else [root]:
            if not file.is_file():
                continue
            content = file.read_bytes()
            if file.suffix in (".csproj", ".props"):
                content = re.sub(rb"<(Version|AppVersion)>[0-9]+\.[0-9]+\.[0-9]+</\1>", lambda m: b"<"+m[1]+b">CI</"+m[1]+b">", content)
            add("policy/" + file.relative_to(ROOT).as_posix(), content)
    return digest.hexdigest()

if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("windows", type=pathlib.Path)
    parser.add_argument("linux", type=pathlib.Path)
    args = parser.parse_args()
    print(fingerprint(args.windows, args.linux))
