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
case "$LMM_MODEL_ROOT" in
  /*) ;;
  *) echo "LMM_MODEL_ROOT must be an absolute Linux path" >&2; exit 2 ;;
esac
mkdir -p "$LMM_DATA_ROOT/data" "$LMM_DATA_ROOT/config" "$LMM_IMAGE_ROOT" /cache /models
if [ "${LMM_MEDIA_AUTHORIZED:-1}" = "1" ]; then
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
  dotnet /migration/LocalMediaManager.Migration.dll upgrade --confirm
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
