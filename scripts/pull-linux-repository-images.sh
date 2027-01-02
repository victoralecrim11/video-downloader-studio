#!/usr/bin/env bash
# Keep transient registry/authentication failures separate from package/signature failures.
set -euo pipefail
pull() {
  local image=$1 attempt
  for attempt in 1 2 3 4; do
    echo "Pulling $image (attempt $attempt/4)"
    if timeout 240 docker pull --quiet "$image"; then
      docker image inspect "$image" >/dev/null
      return 0
    fi
    if (( attempt < 4 )); then sleep "$((15 * attempt))"; fi
  done
  echo "Registry download failed after four attempts: $image" >&2
  return 1
}
pids=()
for image in docker.io/library/archlinux:base-devel docker.io/library/debian:13 docker.io/library/ubuntu:24.04 docker.io/library/ubuntu:26.04 docker.io/library/fedora:44; do
  pull "$image" & pids+=($!)
done
failed=0
for pid in "${pids[@]}"; do wait "$pid" || failed=1; done
exit "$failed"
