#!/bin/sh
set -eu

: "${LMM_DATA_ROOT:?LMM_DATA_ROOT must be configured (refusing host fallback)}"
case "$LMM_DATA_ROOT" in
  /*) ;;
  *) echo "LMM_DATA_ROOT must be an absolute Linux path" >&2; exit 2 ;;
esac
export LMM_NEXT_DATA_ROOT="$LMM_DATA_ROOT"
export LMM_DATABASE_PATH="${LMM_DATABASE_PATH:-$LMM_DATA_ROOT/data/LocalMediaManager.db}"
export LMM_CONFIG_DATABASE_PATH="${LMM_CONFIG_DATABASE_PATH:-$LMM_DATA_ROOT/config/app_configs.sqlite}"
export LMM_IMAGE_ROOT="${LMM_IMAGE_ROOT:-$LMM_DATA_ROOT/MediaStorage}"
export LMM_MODEL_ROOT="${LMM_MODEL_ROOT:-/models}"
export TMPDIR="${TMPDIR:-/cache}"
export ASPNETCORE_TEMP="${ASPNETCORE_TEMP:-/cache}"
case "$LMM_MODEL_ROOT" in
  /*) ;;
  *) echo "LMM_MODEL_ROOT must be an absolute Linux path" >&2; exit 2 ;;
esac
mkdir -p "$LMM_DATA_ROOT/data" "$LMM_DATA_ROOT/config" "$LMM_IMAGE_ROOT" /cache /models
# Remove orphaned temporary upload/FFmpeg staging items from prior crashes.
find /cache -maxdepth 1 \( -name 'lmm-*' -o -name 'ASPNETCORE_*' \) -exec rm -rf -- {} + 2>/dev/null || true

if [ -z "${LMM_BRIDGE_TOKEN:-}" ] && [ -n "${LMM_BRIDGE_TOKEN_FILE:-}" ]; then
  token_dir=$(dirname "$LMM_BRIDGE_TOKEN_FILE")
  mkdir -p "$token_dir"
  if [ ! -s "$LMM_BRIDGE_TOKEN_FILE" ]; then
    (
      umask 077
      token_tmp="${LMM_BRIDGE_TOKEN_FILE}.tmp.$$"
      od -An -N32 -tx1 /dev/urandom | tr -d ' \n' > "$token_tmp"
      chmod 600 "$token_tmp"
      mv -f "$token_tmp" "$LMM_BRIDGE_TOKEN_FILE"
    )
  fi
  LMM_BRIDGE_TOKEN=$(cat "$LMM_BRIDGE_TOKEN_FILE")
  export LMM_BRIDGE_TOKEN
fi

if [ "${LMM_DEPLOY_MODE:-}" = "docker" ]; then
  mkdir -p /media-roots
  if [ -z "${LMM_LIBRARY_ROOTS:-}" ]; then
    discovered_roots=""
    for candidate in /media-roots/*; do
      [ -d "$candidate" ] || continue
      base=$(basename "$candidate")
      case "$base" in
        .*|@eaDir|\#recycle) continue ;;
      esac
      if [ -z "$discovered_roots" ]; then
        discovered_roots="$candidate"
      else
        discovered_roots="${discovered_roots},${candidate}"
      fi
    done
    if [ -n "$discovered_roots" ]; then
      export LMM_LIBRARY_ROOTS="$discovered_roots"
      export LMM_MEDIA_AUTHORIZED="1"
    else
      export LMM_LIBRARY_ROOTS=""
      export LMM_MEDIA_AUTHORIZED="0"
    fi
  else
    export LMM_MEDIA_AUTHORIZED="${LMM_MEDIA_AUTHORIZED:-1}"
  fi
elif [ "${LMM_MEDIA_AUTHORIZED:-1}" = "1" ]; then
  mkdir -p /media
fi
touch "$LMM_CONFIG_DATABASE_PATH"

TIMING_DIR="$LMM_DATA_ROOT/data/reports"
TIMING_LOG="$TIMING_DIR/lifecycle-timing.log"
mkdir -p "$TIMING_DIR" 2>/dev/null || true
timing_started=$(date +%s)
printf '%s stage=DATABASE_MIGRATION_START\n' "$(date -u +%Y-%m-%dT%H:%M:%SZ)" >> "$TIMING_LOG" 2>/dev/null || true

if [ ! -s "$LMM_DATABASE_PATH" ]; then
  echo "Initializing database at $LMM_DATABASE_PATH"
  set +e
  dotnet /migration/LocalMediaManager.Migration.dll init
  migration_rc=$?
  set -e
else
  echo "Applying pending database migrations at $LMM_DATABASE_PATH"
  set +e
  dotnet /migration/LocalMediaManager.Migration.dll upgrade --confirm --skip-backup-when-up-to-date
  migration_rc=$?
  set -e
fi

timing_elapsed=$(( ( $(date +%s) - timing_started ) * 1000 ))
printf '%s stage=DATABASE_MIGRATION_END elapsedMs=%s rc=%s database=%s\n' \
  "$(date -u +%Y-%m-%dT%H:%M:%SZ)" "$timing_elapsed" "$migration_rc" "$LMM_DATABASE_PATH" >> "$TIMING_LOG" 2>/dev/null || true
if [ "$migration_rc" -ne 0 ]; then
  exit "$migration_rc"
fi

exec dotnet /app/LocalMediaManager.Bridge.dll
