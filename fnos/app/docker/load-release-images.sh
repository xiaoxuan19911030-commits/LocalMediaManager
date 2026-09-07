#!/bin/bash
set -eu

image_root="${TRIM_APPDEST}/docker/images"
bundle="${image_root}/release-images.tar.gz"
metadata="${image_root}/release-images.env"

fail() {
  message="$1"
  printf '%s\n' "$message" >&2
  if [ -n "${TRIM_TEMP_LOGFILE:-}" ]; then
    printf '%s\n' "$message" > "$TRIM_TEMP_LOGFILE"
  fi
  exit 1
}

[ -s "$bundle" ] || fail "Bundled Docker image archive is missing."
[ -s "$metadata" ] || fail "Bundled Docker image metadata is missing."
command -v docker >/dev/null 2>&1 || fail "Docker CLI is unavailable during package installation."
command -v sha256sum >/dev/null 2>&1 || fail "sha256sum is unavailable during package installation."

server_image=$(sed -n 's/^SERVER_IMAGE=//p' "$metadata")
edge_image=$(sed -n 's/^EDGE_IMAGE=//p' "$metadata")
source_revision=$(sed -n 's/^SOURCE_REVISION=//p' "$metadata")
bundle_sha256=$(sed -n 's/^BUNDLE_SHA256=//p' "$metadata")

[ -n "$server_image" ] || fail "Bundled Server image metadata is invalid."
[ -n "$edge_image" ] || fail "Bundled Remote Edge image metadata is invalid."
case "$source_revision" in
  [0-9a-f][0-9a-f][0-9a-f][0-9a-f][0-9a-f][0-9a-f][0-9a-f][0-9a-f][0-9a-f][0-9a-f][0-9a-f][0-9a-f][0-9a-f][0-9a-f][0-9a-f][0-9a-f][0-9a-f][0-9a-f][0-9a-f][0-9a-f][0-9a-f][0-9a-f][0-9a-f][0-9a-f][0-9a-f][0-9a-f][0-9a-f][0-9a-f][0-9a-f][0-9a-f][0-9a-f][0-9a-f][0-9a-f][0-9a-f][0-9a-f][0-9a-f][0-9a-f][0-9a-f][0-9a-f][0-9a-f]) ;;
  *) fail "Bundled Docker image revision is invalid." ;;
esac

actual_bundle_sha256=$(sha256sum "$bundle" | awk '{print $1}')
[ "$actual_bundle_sha256" = "$bundle_sha256" ] || fail "Bundled Docker image archive checksum mismatch."

docker load --input "$bundle" >/dev/null || fail "Bundled Docker images could not be loaded."

for image in "$server_image" "$edge_image"; do
  actual_revision=$(docker image inspect --format '{{ index .Config.Labels "org.opencontainers.image.revision" }}' "$image" 2>/dev/null) || fail "Bundled Docker image is unavailable after import: $image"
  [ "$actual_revision" = "$source_revision" ] || fail "Bundled Docker image revision mismatch: $image"
done

printf 'Bundled Docker images loaded; revision=%s\n' "$source_revision"
