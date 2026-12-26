#!/usr/bin/env bash
set -euo pipefail
[[ ( $# -ge 2 && $# -le 3 ) || ( $# == 5 && ( "$1" == deb || "$1" == arch ) ) ]] || { echo "Uso: $0 deb|arch|appimage pacote.tar.gz [destino] (ou deb|arch pacote.tar.gz destino versao commit para teste de release)"; exit 2; }
kind="$1"; tarball="$(realpath -- "$2")"; out="${3:-$PWD/artifacts}"
repo="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.." && pwd)"
mkdir -p -- "$out"; out="$(cd -- "$out" && pwd)"
work="$(mktemp -d)"; trap 'rm -rf -- "$work"' EXIT
# Input must be the trusted tarball produced by publish-linux.sh.
tar -xzf "$tarball" -C "$work"
src="$work/CourseDownloaderStudio-linux-x64-preview"
test -x "$src/CourseDownloaderStudio.Avalonia"
if [[ $# == 5 ]]; then
    # For validation of new packaging against a previously digest-verified release.
    version="$4"; commit="$5"
    [[ "$version" =~ ^[0-9]+\.[0-9]+\.[0-9]+$ && "$commit" =~ ^[a-f0-9]{40}$ ]]
else
    version="$(bash "$repo/scripts/release-version.sh")"
    commit="$(git -c safe.directory="$repo" -C "$repo" rev-parse HEAD)"
fi
grep -Fxq "Version: $version" "$src/BUILD-INFO.txt" || { echo "Package version does not match checkout" >&2; exit 1; }
grep -Fxq "Commit: $commit" "$src/BUILD-INFO.txt" || { echo "Package commit does not match checkout" >&2; exit 1; }
test -s "$src/THIRD-PARTY-NOTICES.zip" || { echo "Missing third-party notices archive" >&2; exit 1; }
if find "$src" -type f \( -iname "*.dll" -o -iname "*.so" -o -iname "*.so.*" -o -iname "*.pdb" \) -print -quit | grep -q .; then
    echo "Unexpected sidecar library in single-file package" >&2; exit 1
fi
stage="$work/stage"
install -d "$stage/opt/course-downloader-studio" "$stage/usr/bin" "$stage/usr/share/applications" "$stage/usr/share/icons/hicolor/scalable/apps"
cp -a "$src/." "$stage/opt/course-downloader-studio/"
install -m 644 "$repo/packaging/linux/course-downloader-studio.desktop" "$stage/usr/share/applications/"
install -m 644 "$repo/packaging/linux/course-downloader-studio.svg" "$stage/usr/share/icons/hicolor/scalable/apps/"
printf '%s\n' '#!/bin/sh' 'exec /opt/course-downloader-studio/CourseDownloaderStudio.Avalonia "$@"' > "$stage/usr/bin/course-downloader-studio"
chmod 755 "$stage/usr/bin/course-downloader-studio"
ln -s course-downloader-studio "$stage/usr/bin/video-downloader-studio"
case "$kind" in
 deb)
   install -d "$stage/DEBIAN"
   cat > "$stage/DEBIAN/control" <<CONTROL
Package: video-downloader-studio
Version: $version-1
Breaks: course-downloader-studio (<< $version-1)
Replaces: course-downloader-studio (<< $version-1)
Suggests: yt-dlp
Architecture: amd64
Maintainer: Video Downloader Studio contributors
Depends: ffmpeg, libsecret-tools, libx11-6, libxext6, libxrandr2, libxi6, libxcursor1, libice6, libsm6, libfontconfig1, fonts-dejavu-core, libgl1, libc6, libgcc-s1, libstdc++6, libicu78 | libicu76 | libicu74 | libicu72, libssl3t64 | libssl3, libkrb5-3, zlib1g
Description: Video Downloader Studio experimental Avalonia edition
 Linux preview for authorized media and local libraries.
CONTROL
   dpkg-deb --root-owner-group --build "$stage" "$out/video-downloader-studio_${version}-1_amd64.deb"
   ;;
 arch)
   command -v makepkg >/dev/null
   [[ "$(id -u)" != 0 ]] || { echo "Execute makepkg como usuário normal."; exit 2; }
   mv "$stage" "$work/pkg-content"
   cat > "$work/PKGBUILD" <<'PKG'
pkgname=video-downloader-studio
pkgver=__STUDIO_VERSION__
pkgrel=1
pkgdesc='Video Downloader Studio Avalonia preview'
arch=('x86_64')
url='https://github.com/victoralecrim11/video-downloader-studio'
license=('MIT')
depends=('ffmpeg' 'libsecret' 'libx11' 'libxext' 'libxrandr' 'libxi' 'libxcursor' 'libice' 'libsm' 'fontconfig' 'ttf-dejavu' 'libglvnd' 'icu' 'openssl' 'zlib')
provides=("course-downloader-studio=$pkgver")
conflicts=('course-downloader-studio')
replaces=('course-downloader-studio')
optdepends=('yt-dlp: downloads de vídeos públicos do YouTube')
options=('!strip' '!debug')
package() {
  cp -a "$startdir/pkg-content/." "$pkgdir/"
  install -Dm644 "$pkgdir/opt/course-downloader-studio/LICENSE" "$pkgdir/usr/share/licenses/$pkgname/LICENSE"
}
PKG
   sed -i "s/^pkgver=__STUDIO_VERSION__$/pkgver=$version/" "$work/PKGBUILD"
   (cd "$work"; PKGDEST="$out" makepkg --clean --force)
   ;;
 appimage)
   tool="${APPIMAGETOOL:-appimagetool}"; command -v "$tool" >/dev/null
   appdir="$work/CourseDownloaderStudio.AppDir"
   mkdir -p "$appdir/usr/bin"
   cp -a "$src/." "$appdir/usr/bin/"
   cp "$repo/packaging/linux/course-downloader-studio.desktop" "$appdir/"
   cp "$repo/packaging/linux/course-downloader-studio.svg" "$appdir/"
   sed -i 's/^Exec=.*/Exec=CourseDownloaderStudio.Avalonia/' "$appdir/course-downloader-studio.desktop"
   ln -s course-downloader-studio.svg "$appdir/.DirIcon"
   printf '%s\n' '#!/bin/sh' 'exec "$APPDIR/usr/bin/CourseDownloaderStudio.Avalonia" "$@"' > "$appdir/AppRun"
   chmod 755 "$appdir/AppRun"
   args=()
   if [[ -n "${APPIMAGETOOL_RUNTIME_FILE:-}" ]]; then args+=(--runtime-file "$APPIMAGETOOL_RUNTIME_FILE"); fi
   ARCH=x86_64 "$tool" "${args[@]}" "$appdir" "$out/video-downloader-studio-x86_64-preview.AppImage"
   ;;
 *) echo "Formato inválido."; exit 2;;
esac
