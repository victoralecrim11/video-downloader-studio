#!/usr/bin/env bash
# Keep transient registry/authentication failures separate from package/signature failures.
set -euo pipefail
for image in docker.io/library/archlinux:base-devel docker.io/library/debian:13 docker.io/library/ubuntu:24.04 docker.io/library/ubuntu:26.04 docker.io/library/fedora:44; do
  success=false
  for attempt in 1 2 3 4; do
    echo "Pulling $image (attempt $attempt/4)"
    if timeout 240 docker pull "$image"; then
      docker image inspect "$image" >/dev/null
      success=true
      break
    fi
    if (( attempt < 4 )); then sleep "$((15 * attempt))"; fi
  done
  if [[ "$success" != true ]]; then
    echo "Registry download failed after four attempts: $image" >&2
    exit 1
  fi
done
