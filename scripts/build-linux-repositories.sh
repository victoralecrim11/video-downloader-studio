#!/usr/bin/env bash
# Only run against verified stable-release files. Never copy signing material to the site.
set -euo pipefail
[[ $# == 5 ]] || { echo "usage: $0 assets version commit fingerprint site" >&2; exit 2; }
assets=$(realpath "$1"); version=$2; commit=$3; fingerprint=${4^^}; site=$(realpath -m "$5")
[[ $version =~ ^[0-9]+\.[0-9]+\.[0-9]+$ && $commit =~ ^[a-f0-9]{40}$ && $fingerprint =~ ^[A-F0-9]{40}$ ]]
[[ -n "${GNUPGHOME:-}" && -d "$GNUPGHOME" ]]
[[ ! -e "$site" ]] || { echo "site output already exists" >&2; exit 1; }
repo=$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)
key=$(gpg --batch --with-colons --list-secret-keys "$fingerprint" | awk -F: '$1=="fpr"&&!seen++{print $10}')
[[ "$key" == "$fingerprint" ]]
arch="$site/arch/x86_64"; apt="$site/apt"; rpm_dir="$site/fedora/x86_64"
mkdir -p "$arch" "$apt" "$rpm_dir"
gpg --batch --armor --export "$fingerprint" > "$site/studio.asc"
gpg --batch --export "$fingerprint" > "$site/studio.gpg"
printf '%s\n' "$fingerprint" > "$site/FINGERPRINT.txt"
printf '%s\n' "$version" > "$site/VERSION.txt"
touch "$site/.nojekyll"
sign(){ gpg --batch --yes --local-user "$fingerprint" --digest-algo SHA256 --detach-sign "$1"; }
archpkg="$arch/video-downloader-studio-$version-1-x86_64.pkg.tar.zst"
if [[ "${STUDIO_REPO_VALIDATION_ONLY:-0}" == 1 ]]; then
    docker run --pull=never --rm -v "$repo:/source:ro" -v "$assets:/assets:ro" -v "$arch:/output" -e VERSION="$version" -e COMMIT="$commit" archlinux:base-devel bash -euc '
      pacman -Syu --noconfirm --needed ffmpeg libsecret libx11 libxext libxrandr libxi libxcursor libice libsm fontconfig ttf-dejavu libglvnd icu openssl zlib
      useradd -m builder
      install -d -o builder -g builder /home/builder/output
      runuser -u builder -- bash /source/scripts/package-linux.sh arch /assets/video-downloader-studio-linux-x64.tar.gz /home/builder/output "$VERSION" "$COMMIT"
      cp /home/builder/output/*.pkg.tar.zst /output/
    '
    if tar --zstd -xOf "$assets/video-downloader-studio-linux-x64.pkg.tar.zst" .PKGINFO | grep -Fx 'pkgname = course-downloader-studio' >/dev/null; then
        mkdir -p "$site/legacy"
        old="$site/legacy/course-downloader-studio-$version-1-x86_64.pkg.tar.zst"
        install -m644 "$assets/video-downloader-studio-linux-x64.pkg.tar.zst" "$old"
        sign "$old"
    fi
else
    install -m644 "$assets/video-downloader-studio-linux-x64.pkg.tar.zst" "$archpkg"
fi
info=$(tar --zstd -xOf "$archpkg" .PKGINFO)
grep -Fx 'pkgname = video-downloader-studio' <<< "$info"
grep -Fx 'replaces = course-downloader-studio' <<< "$info"
grep -Fx 'conflict = course-downloader-studio' <<< "$info"
grep -Fx "pkgver = $version-1" <<< "$info"
grep -Fx 'arch = x86_64' <<< "$info"
sign "$archpkg"
# repo-add reads the package's detached signature; the signing key never enters Docker.
docker run --pull=never --rm -v "$arch:/repo" archlinux:base-devel bash -euc 'cd /repo; repo-add video-downloader-studio.db.tar.gz *.pkg.tar.zst; for f in video-downloader-studio.db video-downloader-studio.files; do cp -L "$f" "$f.copy"; mv -Tf "$f.copy" "$f"; done; chmod a+r *'
sign "$arch/video-downloader-studio.db"; sign "$arch/video-downloader-studio.files"
gpgv --keyring "$site/studio.gpg" "$archpkg.sig" "$archpkg"
gpgv --keyring "$site/studio.gpg" "$arch/video-downloader-studio.db.sig" "$arch/video-downloader-studio.db"
deb="$apt/video-downloader-studio_${version}-1_amd64.deb"
if [[ "${STUDIO_REPO_VALIDATION_ONLY:-0}" == 1 ]]; then
    # Candidate packaging on old approved payload; never publish these test packages.
    bash "$repo/scripts/package-linux.sh" deb "$assets/video-downloader-studio-linux-x64.tar.gz" "$apt" "$version" "$commit"
else
    install -m644 "$assets/video-downloader-studio-linux-amd64.deb" "$deb"
fi
dpkg-deb -f "$deb" Depends | grep -F 'libicu78 | libicu76 | libicu74 | libicu72' >/dev/null
[[ "$(dpkg-deb -f "$deb" Package)" == video-downloader-studio && "$(dpkg-deb -f "$deb" Version)" == "$version-1" && "$(dpkg-deb -f "$deb" Architecture)" == amd64 ]]
# An APT transitional package allows existing installations to upgrade without losing data.
transition=$(mktemp -d)
mkdir -p "$transition/DEBIAN"
cat > "$transition/DEBIAN/control" <<CONTROL
Package: course-downloader-studio
Version: $version-1
Architecture: amd64
Maintainer: Video Downloader Studio contributors
Depends: video-downloader-studio (= $version-1)
Section: oldlibs
Description: Transitional package for Video Downloader Studio
 Safe migration to video-downloader-studio; no application files.
CONTROL
dpkg-deb --root-owner-group --build "$transition" "$apt/course-downloader-studio_${version}-1_amd64.deb"
rm -rf "$transition"
if [[ "${STUDIO_REPO_VALIDATION_ONLY:-0}" == 1 ]] && [[ "$(dpkg-deb -f "$assets/video-downloader-studio-linux-amd64.deb" Package)" == course-downloader-studio ]]; then
    fixture=$(mktemp -d); mkdir -p "$site/legacy"
    dpkg-deb -R "$assets/video-downloader-studio-linux-amd64.deb" "$fixture"
    sed -i "s/^Version: .*/Version: $version-0/" "$fixture/DEBIAN/control"
    dpkg-deb --root-owner-group --build "$fixture" "$site/legacy/course-downloader-studio-old.deb"
    rm -rf "$fixture"
fi
(cd "$apt"; apt-ftparchive packages . > Packages; gzip -n -c Packages > Packages.gz)
release=$(mktemp)
(cd "$apt"; apt-ftparchive -o APT::FTPArchive::Release::Origin="Video Downloader Studio" -o APT::FTPArchive::Release::Label="Video Downloader Studio" -o APT::FTPArchive::Release::Architectures=amd64 release .) > "$release"
mv "$release" "$apt/Release"
gpg --batch --yes --local-user "$fingerprint" --digest-algo SHA256 --clearsign -o "$apt/InRelease" "$apt/Release"
gpg --batch --yes --local-user "$fingerprint" --digest-algo SHA256 --armor --detach-sign -o "$apt/Release.gpg" "$apt/Release"
gpgv --keyring "$site/studio.gpg" "$apt/InRelease"
bash "$repo/scripts/package-fedora.sh" "$assets/video-downloader-studio-linux-x64.tar.gz" "$version" "$commit" "$rpm_dir"
rpmfile="$rpm_dir/video-downloader-studio-$version-1.x86_64.rpm"
rpm -qp --obsoletes "$rpmfile" | grep -F 'course-downloader-studio'
rpmsign --define "__gpg /usr/bin/gpg" --define "_gpg_name $fingerprint" --define "_gpg_digest_algo sha256" --addsign "$rpmfile"
rpmdb=$(mktemp -d); trap 'rm -rf "$rpmdb"' EXIT
rpm --dbpath "$rpmdb" --initdb
rpm --dbpath "$rpmdb" --import "$site/studio.asc"
rpm --dbpath "$rpmdb" --checksig "$rpmfile"
createrepo_c "$rpm_dir"
gpg --batch --yes --local-user "$fingerprint" --digest-algo SHA256 --armor --detach-sign "$rpm_dir/repodata/repomd.xml"
gpgv --keyring "$site/studio.gpg" "$rpm_dir/repodata/repomd.xml.asc" "$rpm_dir/repodata/repomd.xml"
printf '<!doctype html><meta charset="utf-8"><title>Video Downloader Studio</title><h1>Video Downloader Studio %s</h1><p>Signed x86_64 packages: Arch, Debian/Ubuntu, Fedora.</p><p>Consult the project documentation and verify the key fingerprint before installing.</p>\n' "$version" > "$site/index.html"
