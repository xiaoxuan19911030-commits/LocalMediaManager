#!/bin/sh
set -eu

TOKEN_DIR=/run/localmediamanager
TOKEN_FILE="$TOKEN_DIR/bridge-token"
mkdir -p "$TOKEN_DIR"

# A first install may create an empty data directory. During an upgrade,
# however, an existing backup alongside a missing database means the package
# was pointed at the wrong or incomplete data volume. Refuse to start so a
# migration cannot silently create a new empty library and discard the user's
# MovieId based ratings, favorites and tags.
DATABASE_PATH="${LMM_DATABASE_PATH:-/data/data/LocalMediaManager.db}"
BACKUP_ROOT="$(dirname "$DATABASE_PATH")/backups"
if [ ! -f "$DATABASE_PATH" ] && find "$BACKUP_ROOT" -type f \( -name 'lmm-backup-*.zip' -o -name 'LocalMediaManager.db' \) -print -quit 2>/dev/null | grep -q .; then
  echo "Persistent database is missing while backups exist; refusing startup for data-safety recovery" >&2
  exit 78
fi

if [ ! -s "$TOKEN_FILE" ]; then
  umask 077
  od -An -N32 -tx1 /dev/urandom | tr -d ' \n' > "$TOKEN_FILE"
  chmod 600 "$TOKEN_FILE"
fi
LMM_BRIDGE_TOKEN=$(cat "$TOKEN_FILE")
if [ -z "$LMM_BRIDGE_TOKEN" ]; then
  echo "Bridge token initialization failed" >&2
  exit 1
fi
export LMM_BRIDGE_TOKEN
exec /entrypoint.sh
