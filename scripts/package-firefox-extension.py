#!/usr/bin/env python3
"""Generate the Firefox MV3 variant from the shared Chromium source (unsigned)."""
import json
import pathlib
import shutil
import sys

ROOT = pathlib.Path(__file__).resolve().parents[1]
SOURCE = ROOT / "extensions" / "course-downloader-capture"
FIREFOX_ID = "video-downloader-capture@victoralecrim11.github.io"


def build(destination: pathlib.Path):
    if destination.exists():
        raise SystemExit("Output already exists: " + str(destination))
    shutil.copytree(SOURCE, destination, ignore=shutil.ignore_patterns("*.test.cjs"))
    manifest_path = destination / "manifest.json"
    manifest = json.loads(manifest_path.read_text(encoding="utf-8"))
    manifest["background"] = {
        "scripts": ["network-diagnostics.js", "media-types.js", "course-structure.js", "worker.js"],
        "persistent": False,
    }
    manifest["browser_specific_settings"] = {
        "gecko": {"id": FIREFOX_ID, "strict_min_version": "128.0"}
    }
    manifest_path.write_text(json.dumps(manifest, indent=2) + "\n", encoding="utf-8")
    for script in manifest["background"]["scripts"]:
        if not (destination / script).is_file():
            raise SystemExit("Missing background script: " + script)


if __name__ == "__main__":
    if len(sys.argv) != 2:
        raise SystemExit("Usage: package-firefox-extension.py OUTPUT_DIR")
    build(pathlib.Path(sys.argv[1]))
