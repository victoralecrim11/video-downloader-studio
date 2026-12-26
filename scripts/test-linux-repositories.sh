#!/usr/bin/env bash
set -euo pipefail
[[ $# == 2 ]] || exit 2
site=$(realpath "$1"); version=$2
[[ $version =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]]
# No insecure signature exceptions: each isolated client trusts only the test repository key.
docker run --pull=never --rm -v "$site:/repo:ro" -e VERSION="$version" archlinux:base-devel bash -euc '
  pacman-key --init
  pacman-key --populate archlinux
  pacman-key --add /repo/studio.asc
  pacman-key --lsign-key "$(cat /repo/FINGERPRINT.txt)"
  printf "\n[video-downloader-studio]\nSigLevel = Required TrustedOnly\nServer = file:///repo/arch/x86_64\n" >> /etc/pacman.conf
  if [[ -d /repo/legacy ]] && compgen -G "/repo/legacy/*.pkg.tar.zst" >/dev/null; then
    pacman -Syu --noconfirm
    pacman -U --noconfirm /repo/legacy/*.pkg.tar.zst
    pacman -Q course-downloader-studio
    pacman -Syu --noconfirm
    if pacman -Qq | grep -Fx course-downloader-studio >/dev/null; then echo "Legacy package not replaced"; exit 1; fi
  else
    pacman -Syu --noconfirm --needed video-downloader-studio
  fi
  test "$(pacman -Q video-downloader-studio)" = "video-downloader-studio $VERSION-1"
  test "$(video-downloader-studio --version)" = "$VERSION"
  test "$(course-downloader-studio --version)" = "$VERSION"
  video-downloader-studio --verify-package
'
for image in debian:13 ubuntu:24.04 ubuntu:26.04; do
  docker run --pull=never --rm -v "$site:/repo:ro" -e VERSION="$version" -e TEST_IMAGE="$image" -e DEBIAN_FRONTEND=noninteractive "$image" bash -euc '
    install -m644 /repo/studio.gpg /usr/share/keyrings/studio.gpg
    printf "deb [arch=amd64 signed-by=/usr/share/keyrings/studio.gpg] file:/repo/apt ./\n" > /etc/apt/sources.list.d/studio.list
    apt-get update
    if [[ -f /repo/legacy/course-downloader-studio-old.deb ]]; then
      apt-get install -y --no-install-recommends /repo/legacy/course-downloader-studio-old.deb
      apt-get dist-upgrade -y --no-install-recommends
      test "$(dpkg-query -W -f "\${Version}" course-downloader-studio)" = "$VERSION-1"
    else
      apt-get install -y --no-install-recommends video-downloader-studio
    fi
    test "$(dpkg-query -W -f "\${Version}" video-downloader-studio)" = "$VERSION-1"
    test "$(video-downloader-studio --version)" = "$VERSION"
    test "$(course-downloader-studio --version)" = "$VERSION"
    video-downloader-studio --verify-package
    for command in ffmpeg ffprobe secret-tool; do command -v "$command"; done
    if [[ "$TEST_IMAGE" == ubuntu:26.04 ]]; then
      test "$(dpkg-query -W -f "\${db:Status-Status}" libicu78)" = installed
    fi
  '
done
docker run --pull=never --rm -v "$site:/repo:ro" -e VERSION="$version" fedora:44 bash -euc '
  cat > /etc/yum.repos.d/studio.repo <<CONF
[video-downloader-studio]
name=Video Downloader Studio
baseurl=file:///repo/fedora/x86_64
enabled=1
gpgcheck=1
repo_gpgcheck=1
gpgkey=file:///repo/studio.asc
CONF
  dnf -y install video-downloader-studio
  test "$(rpm -q --qf "%{VERSION}-%{RELEASE}" video-downloader-studio)" = "$VERSION-1"
  test "$(video-downloader-studio --version)" = "$VERSION"
  test "$(course-downloader-studio --version)" = "$VERSION"
  video-downloader-studio --verify-package
'
echo "PASS: signed repository installation on Arch, Debian 13, Ubuntu 24.04, Ubuntu 26.04 and Fedora 44"
