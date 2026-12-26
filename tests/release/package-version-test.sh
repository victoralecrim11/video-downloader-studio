#!/usr/bin/env bash
set -euo pipefail
repo="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/../.." && pwd)"
work="$(mktemp -d)"; trap 'rm -rf -- "$work"' EXIT
mkdir -p "$work/repo/scripts" "$work/repo/src/CourseDownloader.Desktop" "$work/repo/src/CourseDownloader.Avalonia" "$work/repo/packaging/linux"
cp "$repo/scripts/"{release-version,package-linux}.sh "$work/repo/scripts/"
cp "$repo/packaging/linux/"{course-downloader-studio.desktop,course-downloader-studio.svg} "$work/repo/packaging/linux/"
cd "$work/repo"
git init -q
git -c user.name=Fixture -c user.email=fixture@example.invalid commit --allow-empty -qm fixture
commit="$(git rev-parse HEAD)"
win=src/CourseDownloader.Desktop/CourseDownloader.Desktop.csproj
linux=src/CourseDownloader.Avalonia/CourseDownloader.Avalonia.csproj
printf '<Project>\n  <Version>7.8.9</Version>\n</Project>\n' > "$win"
cp "$win" "$linux"
test "$(bash scripts/release-version.sh)" = 7.8.9
sed -i 's/7.8.9/7.8.10/' "$linux"
if bash scripts/release-version.sh >/dev/null 2>&1; then echo 'Accepted mismatched versions'; exit 1; fi
cp "$win" "$linux"
root="$work/CourseDownloaderStudio-linux-x64-preview"
mkdir "$root"
printf '#!/bin/sh\nexit 0\n' > "$root/CourseDownloaderStudio.Avalonia"
chmod +x "$root/CourseDownloaderStudio.Avalonia"
fixture(){ printf 'Version: %s\nCommit: %s\n' "$1" "$2" > "$root/BUILD-INFO.txt"; tar -C "$work" -czf "$work/fixture.tar.gz" "$(basename "$root")"; }
reject(){ if bash scripts/package-linux.sh deb "$work/fixture.tar.gz" "$work/out" >"$work/log" 2>&1; then echo 'Accepted invalid package metadata'; exit 1; fi; grep -F "$1" "$work/log"; }
fixture 7.8.8 "$commit"; reject 'Package version does not match checkout'
fixture 7.8.9 wrong; reject 'Package commit does not match checkout'
fixture 7.8.9 "$commit"; reject 'Missing third-party notices archive'
python3 - "$root/THIRD-PARTY-NOTICES.zip" <<'PY'
import sys, zipfile
with zipfile.ZipFile(sys.argv[1], "w") as archive:
    archive.writestr("LICENSE", "Synthetic fixture, not for distribution")
PY
fixture 7.8.9 "$commit"
if command -v dpkg-deb >/dev/null; then
 bash scripts/package-linux.sh deb "$work/fixture.tar.gz" "$work/out"
 test "$(dpkg-deb -f "$work/out/video-downloader-studio_7.8.9-1_amd64.deb" Version)" = 7.8.9-1
 test "$(dpkg-deb -f "$work/out/video-downloader-studio_7.8.9-1_amd64.deb" Architecture)" = amd64
 test "$(dpkg-deb -f "$work/out/video-downloader-studio_7.8.9-1_amd64.deb" Package)" = video-downloader-studio
 dpkg-deb -f "$work/out/video-downloader-studio_7.8.9-1_amd64.deb" Breaks | grep -F "course-downloader-studio (<< 7.8.9-1)"
 dpkg-deb -c "$work/out/video-downloader-studio_7.8.9-1_amd64.deb" | grep -F "video-downloader-studio -> course-downloader-studio"
 depends=$(dpkg-deb -f "$work/out/video-downloader-studio_7.8.9-1_amd64.deb" Depends)
 for dep in 'libicu78 | libicu76 | libicu74 | libicu72' 'libssl3t64 | libssl3' libkrb5-3 zlib1g libstdc++6 ffmpeg libsecret-tools; do grep -Fq "$dep" <<< "$depends"; done
 bash scripts/package-linux.sh deb "$work/fixture.tar.gz" "$work/review" 7.8.9 "$commit"
 test -s "$work/review/video-downloader-studio_7.8.9-1_amd64.deb"
 if bash scripts/package-linux.sh deb "$work/fixture.tar.gz" "$work/review" 7.8.8 "$commit"; then echo 'Accepted mismatched release version'; exit 1; fi
else
 echo 'dpkg-deb unavailable: native DEB assertion skipped'
fi
echo 'PASS: synchronized version and mismatched archive metadata rejection'
