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

if [ ! -s "$LMM_DATABASE_PATH" ]; then
  echo "Initializing database at $LMM_DATABASE_PATH"
  dotnet /migration/LocalMediaManager.Migration.dll init
else
  echo "Applying pending database migrations at $LMM_DATABASE_PATH"
  dotnet /migration/LocalMediaManager.Migration.dll upgrade --confirm
fi

exec dotnet /app/LocalMediaManager.Bridge.dll
